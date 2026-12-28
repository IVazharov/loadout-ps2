using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Loadout.Drives;

namespace Loadout.Updates;

/// <summary>Why a release or a file could not be fetched from GitHub, in words for the user.</summary>
public class GitHubDownloadException : Exception
{
    public GitHubDownloadException()
    {
    }

    public GitHubDownloadException(string message)
        : base(message)
    {
    }

    public GitHubDownloadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// A downloaded file that isn't the one GitHub gives: <see cref="FileName"/>, and whether its size was wrong
/// (<see cref="BySize"/>, when it didn't download whole) or its SHA-256.
/// </summary>
public sealed class GitHubFileCheckException : GitHubDownloadException
{
    public GitHubFileCheckException()
    {
        FileName = string.Empty;
    }

    public GitHubFileCheckException(string message)
        : base(message)
    {
        FileName = string.Empty;
    }

    public GitHubFileCheckException(string message, Exception innerException)
        : base(message, innerException)
    {
        FileName = string.Empty;
    }

    public GitHubFileCheckException(string fileName, bool bySize, string message)
        : base(message)
    {
        FileName = fileName;
        BySize = bySize;
    }

    public GitHubFileCheckException(string fileName, bool bySize, string message, Exception innerException)
        : base(message, innerException)
    {
        FileName = fileName;
        BySize = bySize;
    }

    public string FileName { get; }

    public bool BySize { get; }
}

/// <summary>GitHub has nothing at the address asked (404), as for a project that isn't there or isn't public.</summary>
public sealed class GitHubNotFoundException : GitHubDownloadException
{
    public GitHubNotFoundException()
    {
    }

    public GitHubNotFoundException(string message)
        : base(message)
    {
    }

    public GitHubNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>GitHub's answer is bigger than Loadout reads, as a list of releases with very many files each.</summary>
public sealed class GitHubTooBigException : GitHubDownloadException
{
    public GitHubTooBigException()
    {
    }

    public GitHubTooBigException(string message)
        : base(message)
    {
    }

    public GitHubTooBigException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>A file of a release on GitHub: its name, address and size, and the SHA-256 GitHub gives for it, null when it gives none.</summary>
public sealed record GitHubAsset(string Name, Uri Url, long Size, string? Sha256);

/// <summary>
/// Reading a release from GitHub's releases API and downloading its files, each checked against the size and the
/// SHA-256 GitHub gives for it, or for a file GitHub gives none for, those Loadout carries. NHDDL and Neutrino, and the
/// apps Loadout puts on the PS2, come this way.
/// </summary>
public static class GitHubReleases
{
    // The largest answer of the API Loadout reads.
    private const int MaxJsonBytes = 4 << 20;

    /// <summary>The largest file Loadout downloads from a release.</summary>
    public const long MaxDownloadBytes = 32 << 20;

    /// <summary>The address of a repository's release: its latest when <paramref name="tag"/> is null, else the one with that tag.</summary>
    public static Uri ReleaseUrl(string repository, string? tag)
    {
        ArgumentException.ThrowIfNullOrEmpty(repository);
        return new Uri("https://api.github.com/repos/" + repository + "/releases/" + (tag is null ? "latest" : "tags/" + Uri.EscapeDataString(tag)));
    }

    /// <summary>A release, as GitHub's API gives it. <paramref name="what"/> names it in a failure, such as "NHDDL's release".</summary>
    public static async Task<JsonDocument> GetJsonAsync(HttpClient http, string clientVersion, Uri url, string what, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        using var request = Request(clientVersion, url, "application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await SendAsync(http, request, cancellationToken).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength is > MaxJsonBytes)
        {
            throw new GitHubTooBigException(Unreadable(what).Message);
        }

        try
        {
            // Counted as they come: GitHub needn't say how many there are.
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var read = new MemoryStream();
            var buffer = new byte[1 << 16];
            for (int got; (got = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0;)
            {
                read.Write(buffer, 0, got);
                if (read.Length > MaxJsonBytes)
                {
                    throw new GitHubTooBigException(Unreadable(what).Message);
                }
            }

            read.Position = 0;
            return await JsonDocument.ParseAsync(read, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            throw new GitHubDownloadException(Unreadable(what).Message, ex);
        }
        catch (IOException ex)
        {
            throw new GitHubDownloadException("The connection to GitHub broke off. Try again.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw NotInTime(ex);
        }
    }

    /// <summary>
    /// The release's files that GitHub gives a SHA-256 for, which are the only ones Loadout downloads unless it
    /// carries a file's SHA-256 itself.
    /// </summary>
    public static IReadOnlyList<LoaderAsset> Assets(JsonElement release) =>
        [.. AllAssets(release).Where(file => file.Sha256 is not null).Select(file => new LoaderAsset(file.Name, file.Url, file.Size, file.Sha256!))];

    /// <summary>
    /// The release's files with an address over HTTPS and a size, those GitHub gives no SHA-256 for too (their
    /// <see cref="GitHubAsset.Sha256"/> is null).
    /// </summary>
    public static IReadOnlyList<GitHubAsset> AllAssets(JsonElement release)
    {
        var assets = new List<GitHubAsset>();
        foreach (var file in Files(release))
        {
            if (Text(file, "name") is { } name
                && Uri.TryCreate(Text(file, "browser_download_url"), UriKind.Absolute, out var url)
                && url.Scheme == Uri.UriSchemeHttps
                && file.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes))
            {
                var digest = Text(file, "digest");
                var sha256 = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && digest.Length == 7 + 64
                    ? digest[7..].ToLowerInvariant()
                    : null;
                assets.Add(new GitHubAsset(name, url, bytes, sha256));
            }
        }

        return assets;
    }

    /// <summary>The names of all the release's files, those without a SHA-256 too.</summary>
    public static IReadOnlyList<string> AssetNames(JsonElement release) =>
        [.. Files(release).Select(file => Text(file, "name")).OfType<string>()];

    /// <summary>Downloads a file of a release and checks its size and SHA-256 against GitHub's.</summary>
    public static Task<byte[]> DownloadAsync(HttpClient http, string clientVersion, LoaderAsset asset, CancellationToken cancellationToken) =>
        DownloadAsync(http, clientVersion, asset, pinned: false, cancellationToken);

    /// <summary>
    /// Downloads a file of a release and checks its size and SHA-256 against the asset's: GitHub's, or when
    /// <paramref name="pinned"/>, those Loadout carries for a file GitHub gives no SHA-256 for. An asset without a
    /// SHA-256 (<see cref="LoaderAsset.Sha256"/> null) is checked by its size only, as for an app's
    /// file GitHub gives none for. A file of another size or SHA-256 throws <see cref="GitHubFileCheckException"/>.
    /// </summary>
    public static async Task<byte[]> DownloadAsync(HttpClient http, string clientVersion, LoaderAsset asset, bool pinned, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.Size is <= 0 or > MaxDownloadBytes)
        {
            throw new GitHubDownloadException(asset.Name + " is of an unlikely size, so it wasn't downloaded.");
        }

        var says = pinned ? "the file Loadout knows" : "GitHub says";
        using var request = Request(clientVersion, asset.Url, "application/octet-stream");
        using var response = await SendAsync(http, request, cancellationToken).ConfigureAwait(false);
        var bytes = new byte[asset.Size];
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await stream.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            if (await stream.ReadAsync(new byte[1], cancellationToken).ConfigureAwait(false) != 0)
            {
                throw new GitHubFileCheckException(asset.Name, bySize: true, asset.Name + " was larger than " + says + ", so it wasn't used.");
            }
        }
        catch (EndOfStreamException ex)
        {
            throw new GitHubFileCheckException(asset.Name, bySize: true, asset.Name + " was shorter than " + says + ", so it wasn't used.", ex);
        }
        catch (IOException ex)
        {
            throw new GitHubDownloadException("The connection to GitHub broke off. Try again.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw NotInTime(ex);
        }

        if (asset.Sha256 is { } sha256 && !string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new GitHubFileCheckException(
                asset.Name, bySize: false, asset.Name + " doesn't match the SHA-256 " + (pinned ? "Loadout carries" : "GitHub gives") + " for it, so it wasn't used.");
        }

        return bytes;
    }

    /// <summary>A text field of a JSON object, or null when it has none.</summary>
    public static string? Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static List<JsonElement> Files(JsonElement release) =>
        release.ValueKind == JsonValueKind.Object && release.TryGetProperty("assets", out var files) && files.ValueKind == JsonValueKind.Array
            ? [.. files.EnumerateArray()]
            : [];

    private static HttpRequestMessage Request(string clientVersion, Uri url, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("LoadoutPS2", clientVersion));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        return request;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new GitHubDownloadException("GitHub didn't answer. Check that this PC is online.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw NotInTime(ex);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        response.Dispose();
        throw response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
            ? new GitHubDownloadException("GitHub is limiting requests from this network for now. Try again in an hour.")
            : response.StatusCode == HttpStatusCode.NotFound
            ? new GitHubNotFoundException("GitHub answered with an error (404). Try again later.")
            : new GitHubDownloadException("GitHub answered with an error (" + (int)response.StatusCode + "). Try again later.");
    }

    private static GitHubDownloadException NotInTime(Exception ex) => new("GitHub didn't answer in time. Check that this PC is online.", ex);

    private static GitHubDownloadException Unreadable(string what) => new("GitHub's answer about " + what + " could not be read.");
}
