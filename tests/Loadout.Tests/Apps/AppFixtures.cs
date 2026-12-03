using System.Net;
using System.Security.Cryptography;

namespace Loadout.Apps;

/// <summary>What the app tests share: a PS2 ELF's header, small ELFs, the saved GitHub releases, and a GitHub that serves them.</summary>
internal static class AppFixtures
{
    /// <summary>The first 52 bytes of wLaunchELF's BOOT.ELF from its rolling build of 2026-11-26: its ELF header.</summary>
    public static readonly byte[] WLaunchElfHeader = Convert.FromHexString(
        "7F454C46010101000000000000000000" +
        "02000800010000001C00D00134000000" +
        "00000000000000003400200001000000" +
        "00000000");

    /// <summary>A PS2 program of <paramref name="size"/> bytes: wLaunchELF's header, then bytes made from <paramref name="seed"/>.</summary>
    public static byte[] Elf(int size, int seed)
    {
        var elf = new byte[size];
        new Random(seed).NextBytes(elf);
        WLaunchElfHeader.CopyTo(elf, 0);
        return elf;
    }

    /// <summary>A saved answer of GitHub's releases API, trimmed to the fields Loadout reads.</summary>
    public static byte[] Release(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Apps", "ReleaseFixtures", name));

    public static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>
    /// GitHub's list of a project's releases, newest first as given: each release's tag, when it was published, whether
    /// it is a pre-release, and its files, with GitHub's SHA-256 of each or none.
    /// </summary>
    public static string Releases(string repository, params (string Tag, string Published, bool Prerelease, (string Name, byte[] Data, bool Digest)[] Assets)[] releases) =>
        System.Text.Json.JsonSerializer.Serialize(releases.Select(release => new Dictionary<string, object?>
        {
            ["tag_name"] = release.Tag,
            ["draft"] = false,
            ["prerelease"] = release.Prerelease,
            ["published_at"] = release.Published,
            ["html_url"] = "https://github.com/" + repository + "/releases/tag/" + release.Tag,
            ["assets"] = release.Assets.Select(asset => new Dictionary<string, object?>
            {
                ["name"] = asset.Name,
                ["size"] = asset.Data.Length,
                ["digest"] = asset.Digest ? "sha256:" + Sha256(asset.Data) : null,
                ["browser_download_url"] = AssetUrl(repository, release.Tag, asset.Name),
            }).ToList(),
        }));

    /// <summary>Where GitHub serves a release's file.</summary>
    public static string AssetUrl(string repository, string tag, string name) => "https://github.com/" + repository + "/releases/download/" + tag + "/" + name;

    /// <summary>A zip of these files, by their paths in it; a path ending in <c>/</c> is a folder.</summary>
    public static byte[] Zip(params (string Path, byte[] Data)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(memory, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, data) in files)
            {
                var entry = zip.CreateEntry(path, System.IO.Compression.CompressionLevel.Fastest);
                if (!path.EndsWith('/'))
                {
                    using var stream = entry.Open();
                    stream.Write(data);
                }
            }
        }

        return memory.ToArray();
    }

    /// <summary>A GitHub that answers the addresses it was given and 404 for the rest, and notes what was asked.</summary>
    public sealed class GitHub : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Answers { get; } = new(StringComparer.Ordinal);

        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Asked.Add(url);
            return Task.FromResult(Answers.TryGetValue(url, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
