using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Loadout.Archives;
using Loadout.Updates;

namespace Loadout.Drives;

/// <summary>
/// A loader's version as NHDDL and Neutrino name theirs: <c>v1.2.2</c>, or a build after a release as
/// <c>git describe</c> gives it, <c>v1.8.0-35-g7b6e14b</c> (35 changes after 1.8.0, so newer than it).
/// </summary>
public sealed partial record LoaderVersion(int Major, int Minor, int Patch, int Commits, string Text) : IComparable<LoaderVersion>
{
    public static LoaderVersion? Parse(string? text)
    {
        var match = text is null ? null : VersionPattern().Match(text.Trim());
        if (match is not { Success: true })
        {
            return null;
        }

        int Group(int index) => match.Groups[index].Success ? int.Parse(match.Groups[index].Value, CultureInfo.InvariantCulture) : 0;
        return new LoaderVersion(Group(1), Group(2), Group(3), Group(4), match.Value.TrimStart('v'));
    }

    public int CompareTo(LoaderVersion? other) =>
        other is null ? 1
        : Major != other.Major ? Major.CompareTo(other.Major)
        : Minor != other.Minor ? Minor.CompareTo(other.Minor)
        : Patch != other.Patch ? Patch.CompareTo(other.Patch)
        : Commits.CompareTo(other.Commits);

    public static bool operator <(LoaderVersion left, LoaderVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(LoaderVersion left, LoaderVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(LoaderVersion left, LoaderVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(LoaderVersion left, LoaderVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => Text;

    [GeneratedRegex(@"^v?(\d{1,4})\.(\d{1,4})(?:\.(\d{1,4}))?(?:-(\d{1,6})-g[0-9a-f]{4,40})?$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}

/// <summary>
/// A file of a loader's or an app's release on GitHub, with the SHA-256 GitHub gives for it, or for a file GitHub gives
/// none for, the one Loadout carries (<see cref="Loadout.Apps.PinnedAsset"/>). Null for an app's file GitHub gives none
/// for and Loadout carries none of: only its size is checked then, and that it is a PS2 program (the owner's rule).
/// </summary>
public sealed record LoaderAsset(string Name, Uri Url, long Size, string? Sha256);

/// <summary>The NHDDL and Neutrino Loadout offers: NHDDL's latest release, with the Neutrino it ships, else Neutrino's latest.</summary>
public sealed record NhddlRelease(LoaderVersion Nhddl, LoaderAsset NhddlZip, LoaderVersion Neutrino, LoaderAsset Neutrino7z)
{
    public string Describe() => "NHDDL " + Nhddl + " and Neutrino " + Neutrino;
}

/// <summary>Why NHDDL or Neutrino could not be fetched or unpacked, in words for the user.</summary>
public sealed class NhddlDownloadException : GitHubDownloadException
{
    public NhddlDownloadException()
    {
    }

    public NhddlDownloadException(string message)
        : base(message)
    {
    }

    public NhddlDownloadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>NHDDL's <c>nhddl.elf</c> and Neutrino's files, downloaded, checked and unpacked, ready to copy onto a drive.</summary>
public sealed record NhddlPackage(NhddlRelease Release, byte[] NhddlElf, IReadOnlyList<SevenZipEntry> Neutrino)
{
    /// <summary>The bytes the package puts on a drive.</summary>
    public long Bytes => NhddlElf.Length + Neutrino.Sum(entry => (long)entry.Data.Length);

    /// <summary>
    /// Reads NHDDL's latest release on GitHub (pcm720/nhddl): its zip and, when it ships one, its Neutrino; else
    /// Neutrino's latest release (rickgaiser/neutrino). Only files GitHub gives a SHA-256 for are taken.
    /// </summary>
    public static async Task<NhddlRelease> LatestAsync(HttpClient http, string clientVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        using var nhddl = await GitHubReleases.GetJsonAsync(
            http, clientVersion, new Uri("https://api.github.com/repos/pcm720/nhddl/releases/latest"), "NHDDL's release", cancellationToken).ConfigureAwait(false);
        var nhddlVersion = LoaderVersion.Parse(GitHubReleases.Text(nhddl.RootElement, "tag_name"))
            ?? throw new NhddlDownloadException("GitHub's answer about NHDDL's release could not be read.");
        var assets = GitHubReleases.Assets(nhddl.RootElement);
        var zip = assets.FirstOrDefault(asset => asset.Name.StartsWith("nhddl", StringComparison.OrdinalIgnoreCase) && asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            ?? throw new NhddlDownloadException("NHDDL's latest release has no zip to download.");
        return await WithNeutrinoAsync(http, clientVersion, nhddlVersion, zip, NeutrinoOf(assets), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// One of NHDDL's releases, as its zip (<paramref name="zip"/>) and the Neutrino it ships (<paramref name="neutrino"/>),
    /// or when it ships none, for an older NHDDL Neutrino's newest release published by <paramref name="publishedBy"/>
    /// (<see cref="NeutrinoBefore"/>), else Neutrino's latest release (rickgaiser/neutrino), whose file GitHub gives a
    /// SHA-256 for.
    /// </summary>
    public static async Task<NhddlRelease> WithNeutrinoAsync(
        HttpClient http,
        string clientVersion,
        LoaderVersion nhddl,
        LoaderAsset zip,
        (LoaderVersion Version, LoaderAsset Asset)? neutrino,
        CancellationToken cancellationToken,
        DateTimeOffset? publishedBy = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(nhddl);
        ArgumentNullException.ThrowIfNull(zip);
        if (neutrino is null && publishedBy is { } by)
        {
            using var releases = await GitHubReleases.GetJsonAsync(
                http, clientVersion, new Uri("https://api.github.com/repos/rickgaiser/neutrino/releases?per_page=30"), "Neutrino's releases", cancellationToken).ConfigureAwait(false);
            neutrino = NeutrinoBefore(releases.RootElement, by, nhddl);
        }

        if (neutrino is null)
        {
            using var own = await GitHubReleases.GetJsonAsync(
                http, clientVersion, new Uri("https://api.github.com/repos/rickgaiser/neutrino/releases/latest"), "Neutrino's release", cancellationToken).ConfigureAwait(false);
            neutrino = NeutrinoOf(GitHubReleases.Assets(own.RootElement)) ?? throw new NhddlDownloadException("Neutrino's latest release has no 7z archive to download.");
        }

        return new NhddlRelease(nhddl, zip, neutrino.Value.Version, neutrino.Value.Asset);
    }

    /// <summary>
    /// The Neutrino that goes with an older NHDDL release that ships none: of Neutrino's releases as GitHub lists them,
    /// the newest stable one with a <c>neutrino_&lt;version&gt;.7z</c> published no later than <paramref name="by"/>,
    /// the NHDDL release's day. Without GitHub's SHA-256 for its file, as Neutrino's releases before June 2025 have none,
    /// only its size is checked, as for the NHDDL of that time; without such a release, <see cref="NhddlDownloadException"/>
    /// says so, and nothing is installed.
    /// </summary>
    public static (LoaderVersion Version, LoaderAsset Asset) NeutrinoBefore(JsonElement releases, DateTimeOffset by, LoaderVersion nhddl)
    {
        ArgumentNullException.ThrowIfNull(nhddl);
        if (releases.ValueKind != JsonValueKind.Array)
        {
            throw new NhddlDownloadException("GitHub's answer about Neutrino's releases could not be read.");
        }

        (DateTimeOffset Published, GitHubAsset File, LoaderVersion Version)? newest = null;
        foreach (var release in releases.EnumerateArray())
        {
            if (Flag(release, "draft") || Flag(release, "prerelease")
                || !DateTimeOffset.TryParse(GitHubReleases.Text(release, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var published)
                || published > by || (newest is { } found && found.Published >= published))
            {
                continue;
            }

            foreach (var file in GitHubReleases.AllAssets(release))
            {
                if (ArchiveVersion(file.Name) is { } version)
                {
                    newest = (published, file, version);
                    break;
                }
            }
        }

        if (newest is not { } neutrino)
        {
            throw new NhddlDownloadException("GitHub has no Neutrino from before NHDDL " + nhddl + " to go with it.");
        }

        return (neutrino.Version, new LoaderAsset(neutrino.File.Name, neutrino.File.Url, neutrino.File.Size, neutrino.File.Sha256));
    }

    /// <summary>The Neutrino among a release's files (<c>neutrino_&lt;version&gt;.7z</c>), or null.</summary>
    public static (LoaderVersion Version, LoaderAsset Asset)? NeutrinoIn(IEnumerable<LoaderAsset> assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        return NeutrinoOf(assets);
    }

    /// <summary>
    /// Downloads the release's two files, checks their size and SHA-256 against GitHub's (only their size where GitHub
    /// gives no SHA-256, as for an older release), and unpacks them.
    /// </summary>
    public static async Task<NhddlPackage> DownloadAsync(HttpClient http, string clientVersion, NhddlRelease release, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(release);
        var zip = await GitHubReleases.DownloadAsync(http, clientVersion, release.NhddlZip, cancellationToken).ConfigureAwait(false);
        var archive = await GitHubReleases.DownloadAsync(http, clientVersion, release.Neutrino7z, cancellationToken).ConfigureAwait(false);
        return Unpack(release, zip, archive);
    }

    /// <summary>Unpacks NHDDL's zip and Neutrino's 7z, leaving out Neutrino's server for the PC (<c>udpfs_server</c>).</summary>
    public static NhddlPackage Unpack(NhddlRelease release, byte[] zip, byte[] archive)
    {
        ArgumentNullException.ThrowIfNull(release);
        byte[] elf;
        try
        {
            using var reader = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            var entry = reader.Entries.FirstOrDefault(entry => string.Equals(entry.FullName, "nhddl.elf", StringComparison.OrdinalIgnoreCase))
                ?? throw new NhddlDownloadException("NHDDL's zip has no nhddl.elf.");
            if (entry.Length is <= 0 or > 16 << 20)
            {
                throw new NhddlDownloadException("NHDDL's zip has an nhddl.elf of an unlikely size.");
            }

            using var stream = entry.Open();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            elf = copy.ToArray();
        }
        catch (InvalidDataException ex)
        {
            throw new NhddlDownloadException("NHDDL's zip is damaged.", ex);
        }

        IReadOnlyList<SevenZipEntry> files;
        try
        {
            files = SevenZipArchive.Read(archive);
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
        {
            throw new NhddlDownloadException("Neutrino's archive could not be unpacked: " + ex.Message, ex);
        }

        var neutrino = files.Where(entry => !entry.Name.Equals("udpfs_server", StringComparison.OrdinalIgnoreCase)
            && !entry.Name.StartsWith("udpfs_server/", StringComparison.OrdinalIgnoreCase)).ToList();
        if (!neutrino.Any(entry => !entry.IsDirectory && entry.Name.Equals("neutrino.elf", StringComparison.OrdinalIgnoreCase)))
        {
            throw new NhddlDownloadException("Neutrino's archive has no neutrino.elf.");
        }

        return new NhddlPackage(release, elf, neutrino);
    }

    private static (LoaderVersion Version, LoaderAsset Asset)? NeutrinoOf(IEnumerable<LoaderAsset> assets)
    {
        foreach (var asset in assets)
        {
            if (ArchiveVersion(asset.Name) is { } version)
            {
                return (version, asset);
            }
        }

        return null;
    }

    // The version a Neutrino archive's name gives (neutrino_v1.7.0.7z), or null for another file.
    private static LoaderVersion? ArchiveVersion(string name) =>
        name.StartsWith("neutrino_", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
            ? LoaderVersion.Parse(name["neutrino_".Length..^".7z".Length])
            : null;

    private static bool Flag(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
