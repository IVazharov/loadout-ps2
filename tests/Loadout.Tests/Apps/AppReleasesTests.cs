using System.IO.Compression;
using System.Text;
using Loadout.Drives;
using Loadout.Persistence;
using Loadout.Updates;

namespace Loadout.Apps;

public sealed class AppReleasesTests : IDisposable
{
    private const string Api = "https://api.github.com/repos/";

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-apps-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private static async Task<AppRelease> LatestAsync(KnownApp app, string url, string fixture)
    {
        var github = new AppFixtures.GitHub();
        github.Answers[url] = AppFixtures.Release(fixture);
        using var http = new HttpClient(github);
        var release = await AppReleases.LatestAsync(http, "0.12.0", app, CancellationToken.None);
        Assert.Equal([url], github.Asked);
        return release;
    }

    [Fact]
    public async Task WLaunchElfsRollingBuildIsNamedByTheDayItWasPublished()
    {
        var release = await LatestAsync(KnownApps.WLaunchElf, Api + "ps2homebrew/wLaunchELF/releases/tags/latest", "wlaunchelf-latest.json");

        Assert.Same(KnownApps.WLaunchElf, release.App);
        Assert.Equal("2026-11-26", release.Version);
        Assert.Equal(new DateTimeOffset(2026, 11, 26, 10, 13, 47, TimeSpan.Zero), release.Published);
        Assert.Equal("BOOT.ELF", release.Asset.Name);
        Assert.Equal(499_812, release.Asset.Size);
        Assert.Equal("79f19c7c5eed8cc4ddd844f14e99cff8271e120380653520c1fe2a2ca1672f01", release.Asset.Sha256);
        Assert.Equal(new Uri("https://github.com/ps2homebrew/wLaunchELF/releases/download/latest/BOOT.ELF"), release.Asset.Url);
        Assert.True(release.AssetIsElf);
    }

    [Fact]
    public async Task OplsLatestBuildIsItsElfNotItsArchives()
    {
        var release = await LatestAsync(KnownApps.Opl12Beta, Api + "ps2homebrew/Open-PS2-Loader/releases/tags/latest", "opl-latest.json");

        Assert.Equal("2026-11-26", release.Version);
        Assert.Equal("OPNPS2LD.ELF", release.Asset.Name);
        Assert.Equal(1_364_436, release.Asset.Size);
        Assert.Equal("a6d97dd41dd30f93f4fd1929ae8fa7e0debc49150d83f084019b90d779cfd5e5", release.Asset.Sha256);
    }

    [Fact]
    public async Task AReleaseThatGivesNoSha256IsTakenWhenItsFileDownloadsWholeAndIsAPs2Program()
    {
        var json = Encoding.UTF8.GetString(AppFixtures.Release("wlaunchelf-latest.json"))
            .Replace("\"digest\": \"sha256:79f19c7c5eed8cc4ddd844f14e99cff8271e120380653520c1fe2a2ca1672f01\"", "\"digest\": null", StringComparison.Ordinal);
        var github = new AppFixtures.GitHub();
        github.Answers[Api + "ps2homebrew/wLaunchELF/releases/tags/latest"] = Encoding.UTF8.GetBytes(json);
        using var http = new HttpClient(github);

        var release = await AppReleases.LatestAsync(http, "0.12.0", KnownApps.WLaunchElf, CancellationToken.None);

        // The owner's rule: GitHub's size must match, and it must be a PS2 program; the dialog says so.
        Assert.Equal(("BOOT.ELF", 499_812L, (string?)null), (release.Asset.Name, release.Asset.Size, release.Asset.Sha256));
        Assert.True(release.Unchecked);
        Assert.Null(release.ElfSha256);
        var elf = AppFixtures.Elf(499_812, 5);
        github.Answers[release.Asset.Url.AbsoluteUri] = elf;
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        Assert.Equal(elf, await AppReleases.DownloadElfAsync(http, "0.12.0", release, hashes, CancellationToken.None));

        github.Answers[release.Asset.Url.AbsoluteUri] = elf[..499_000];
        var shorter = await Assert.ThrowsAsync<GitHubFileCheckException>(() => AppReleases.DownloadElfAsync(http, "0.12.0", release, hashes, CancellationToken.None));
        Assert.True(shorter.BySize);
        github.Answers[release.Asset.Url.AbsoluteUri] = new byte[499_812];
        var notAProgram = await Assert.ThrowsAsync<GitHubDownloadException>(() => AppReleases.DownloadElfAsync(http, "0.12.0", release, hashes, CancellationToken.None));
        Assert.Equal("wLaunchELF's BOOT.ELF isn't a PS2 program, so it wasn't used.", notAProgram.Message);
    }

    [Fact]
    public async Task Opl11IsNamedByItsTagAndCheckedAgainstTheSha256LoadoutCarries()
    {
        var release = await LatestAsync(KnownApps.Opl11, Api + "ps2homebrew/Open-PS2-Loader/releases/tags/v1.1.0", "opl-v1.1.0.json");

        Assert.Equal("1.1.0", release.Version);
        Assert.Equal(new DateTimeOffset(2021, 9, 9, 19, 8, 6, TimeSpan.Zero), release.Published);
        Assert.Equal("OPNPS2LD-v1.1.0.7z", release.Asset.Name);
        Assert.Equal(1_238_940, release.Asset.Size);
        Assert.Equal("869b51f2c9c442c79f9545a57d65ed1a28a47b19fb82ac7d307ad6cb30ddd4ed", release.Asset.Sha256);
        Assert.Equal(new Uri("https://github.com/ps2homebrew/Open-PS2-Loader/releases/download/v1.1.0/OPNPS2LD-v1.1.0.7z"), release.Asset.Url);
        Assert.True(release.Pinned);
        Assert.False(release.AssetIsElf);
        Assert.Equal("dd6036a06a5c3ec6482625f2e4687af76448fe46a1b58049c00ea35741499520", release.ElfSha256);
    }

    [Theory]
    [InlineData("\"size\": 1238940", "\"size\": 1238941", "OPL 1.1's OPNPS2LD-v1.1.0.7z on GitHub isn't the file Loadout knows, so Loadout doesn't take it.")]
    [InlineData(
        "\"size\": 1238940,\n      \"digest\": null",
        "\"size\": 1238940,\n      \"digest\": \"sha256:0000000000000000000000000000000000000000000000000000000000000000\"",
        "OPL 1.1's OPNPS2LD-v1.1.0.7z on GitHub isn't the file Loadout knows, so Loadout doesn't take it.")]
    [InlineData("\"name\": \"OPNPS2LD-v1.1.0.7z\"", "\"name\": \"OPNPS2LD-v1.1.1.7z\"", "OPL 1.1's release on GitHub has no OPNPS2LD-v1.1.0.7z to download.")]
    public async Task Opl11IsRefusedWhenGitHubsFileIsntTheOneLoadoutKnows(string from, string to, string message)
    {
        var fixture = Encoding.UTF8.GetString(AppFixtures.Release("opl-v1.1.0.json")).ReplaceLineEndings("\n");
        Assert.Contains(from, fixture, StringComparison.Ordinal);
        var github = new AppFixtures.GitHub();
        github.Answers[Api + "ps2homebrew/Open-PS2-Loader/releases/tags/v1.1.0"] = Encoding.UTF8.GetBytes(fixture.Replace(from, to, StringComparison.Ordinal));
        using var http = new HttpClient(github);

        var error = await Assert.ThrowsAsync<GitHubDownloadException>(
            () => AppReleases.LatestAsync(http, "0.12.0", KnownApps.Opl11, CancellationToken.None));

        Assert.Equal(message, error.Message);
    }

    [Fact]
    public async Task AFileLoadoutCarriesTheSha256OfIsCheckedAgainstItAndSoIsItsElf()
    {
        var elf = AppFixtures.Elf(3000, 13);
        var zip = Zip(("OPNPS2LD/OPNPS2LD-v1.1.0.ELF", elf), ("OPNPS2LD/README.md", Encoding.ASCII.GetBytes("OPL")));
        var app = KnownApps.Opl11 with { Pinned = new PinnedAsset("OPNPS2LD-v1.1.0.zip", zip.Length, AppFixtures.Sha256(zip), AppFixtures.Sha256(elf)) };
        var store = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));

        var downloaded = await DownloadAsync(Pinned(app, zip), zip, store);

        Assert.Equal(elf, downloaded);
        Assert.Equal(("opl-1.1", "1.1.0"), store.Find(AppFixtures.Sha256(elf)));

        var spoiled = zip.ToArray();
        spoiled[^1] ^= 1;
        var error = await Assert.ThrowsAnyAsync<GitHubDownloadException>(() => DownloadAsync(Pinned(app, zip), spoiled, store));
        Assert.Equal("OPNPS2LD-v1.1.0.zip doesn't match the SHA-256 Loadout carries for it, so it wasn't used.", error.Message);

        var another = app with { Pinned = app.Pinned! with { ElfSha256 = new string('0', 64) } };
        error = await Assert.ThrowsAsync<GitHubDownloadException>(() => DownloadAsync(Pinned(another, zip), zip, store));
        Assert.Equal("OPL 1.1's OPNPS2LD-v1.1.0.zip holds another ELF than the one Loadout knows, so it wasn't used.", error.Message);
    }

    [Fact]
    public async Task NhddlsLatestReleaseIsStillReadWithItsNeutrino()
    {
        var github = new AppFixtures.GitHub();
        github.Answers[Api + "pcm720/nhddl/releases/latest"] = AppFixtures.Release("nhddl-latest.json");
        using var http = new HttpClient(github);

        var release = await NhddlPackage.LatestAsync(http, "0.12.0", CancellationToken.None);

        Assert.Equal("NHDDL 1.2.2 and Neutrino 1.8.0-35-g7b6e14b", release.Describe());
        Assert.Equal("nhddl-v1.2.2.zip", release.NhddlZip.Name);
        Assert.Equal("784469248b1767eb324da4504c704413ea797a8c06af564af2afa50529cacb04", release.NhddlZip.Sha256);
        Assert.Equal("neutrino_v1.8.0-35-g7b6e14b.7z", release.Neutrino7z.Name);
    }

    [Fact]
    public async Task NhddlComesWithNeutrinoSoItIsNotFetchedAlone()
    {
        using var http = new HttpClient(new AppFixtures.GitHub());

        await Assert.ThrowsAsync<ArgumentException>(() => AppReleases.LatestAsync(http, "0.12.0", KnownApps.Nhddl, CancellationToken.None));
    }

    [Fact]
    public async Task AnElfIsCheckedAndRememberedWithItsVersion()
    {
        var elf = AppFixtures.Elf(4000, 1);
        var release = Release(KnownApps.WLaunchElf, "BOOT.ELF", elf);
        var store = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));

        var downloaded = await DownloadAsync(release, elf, store);

        Assert.Equal(elf, downloaded);
        Assert.Equal(("wlaunchelf", "2026-11-26"), store.Find(AppFixtures.Sha256(elf)));
    }

    [Fact]
    public async Task AnElfInAZipIsTakenOutOfIt()
    {
        var elf = AppFixtures.Elf(3000, 2);
        var zip = Zip(("README.txt", Encoding.ASCII.GetBytes("Open PS2 Loader")), ("OPNPS2LD-v9.9.9/OPNPS2LD-v9.9.9.ELF", elf));
        var store = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));

        var downloaded = await DownloadAsync(Release(KnownApps.Opl12Beta, "OPNPS2LD-v9.9.9.zip", zip), zip, store);

        Assert.Equal(elf, downloaded);
        Assert.Equal(("opl-1.2-beta", "2026-11-26"), store.Find(AppFixtures.Sha256(elf)));
    }

    [Fact]
    public async Task AFileThatIsNoPs2ProgramIsRefused()
    {
        var text = Encoding.ASCII.GetBytes("<html>Not found</html>");
        var store = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));

        var error = await Assert.ThrowsAsync<GitHubDownloadException>(() => DownloadAsync(Release(KnownApps.WLaunchElf, "BOOT.ELF", text), text, store));

        Assert.Equal("wLaunchELF's BOOT.ELF isn't a PS2 program, so it wasn't used.", error.Message);
        Assert.Null(store.Find(AppFixtures.Sha256(text)));
    }

    [Fact]
    public async Task AFileThatDiffersFromItsSha256IsRefused()
    {
        var elf = AppFixtures.Elf(2000, 3);
        var release = Release(KnownApps.WLaunchElf, "BOOT.ELF", elf);
        var spoiled = elf.ToArray();
        spoiled[^1] ^= 1;

        var error = await Assert.ThrowsAsync<GitHubFileCheckException>(
            () => DownloadAsync(release, spoiled, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"))));

        Assert.Equal("BOOT.ELF doesn't match the SHA-256 GitHub gives for it, so it wasn't used.", error.Message);
    }

    [Fact]
    public void AnUpdateIsOfferedWhenTheLatestElfDiffersFromTheOneOnThePs2()
    {
        var elf = AppFixtures.Elf(2000, 4);
        var latest = Release(KnownApps.WLaunchElf, "BOOT.ELF", elf);
        var installed = App(KnownApps.WLaunchElf, AppFixtures.Sha256(AppFixtures.Elf(2000, 5)));

        Assert.True(AppReleases.OffersUpdate(installed, latest));
        Assert.False(AppReleases.OffersUpdate(installed with { Sha256 = AppFixtures.Sha256(elf) }, latest));
        Assert.False(AppReleases.OffersUpdate(installed with { Known = KnownApps.Opl12Beta }, latest));
        Assert.False(AppReleases.OffersUpdate(installed with { Known = null }, latest));
        Assert.False(AppReleases.OffersUpdate(installed with { Sha256 = null }, latest));
    }

    [Fact]
    public void AnArchivesUpdateIsOfferedByItsVersion()
    {
        var latest = Release(KnownApps.Opl12Beta, "OPNPS2LD-v9.9.9.zip", [1]);
        var installed = App(KnownApps.Opl12Beta, new string('a', 64)) with { Version = "2026-11-20" };

        Assert.True(AppReleases.OffersUpdate(installed, latest));
        Assert.False(AppReleases.OffersUpdate(installed with { Version = "2026-11-26" }, latest));
    }

    [Fact]
    public async Task Opl11sUpdateIsOfferedByItsElfsSha256()
    {
        var latest = await LatestAsync(KnownApps.Opl11, Api + "ps2homebrew/Open-PS2-Loader/releases/tags/v1.1.0", "opl-v1.1.0.json");
        var installed = App(KnownApps.Opl11, "dd6036a06a5c3ec6482625f2e4687af76448fe46a1b58049c00ea35741499520");

        Assert.False(AppReleases.OffersUpdate(installed, latest));
        Assert.True(AppReleases.OffersUpdate(installed with { Sha256 = new string('e', 64), Version = "1.1.0" }, latest));
        Assert.False(AppReleases.OffersUpdate(installed with { Sha256 = new string('e', 64), Known = KnownApps.Opl12Beta }, latest));
    }

    [Theory]
    [InlineData("OPNPS2LD.ELF", "opl-1.2-beta")]
    [InlineData("OPNPS2LD-v1.2.0-Beta-2271-b3a2199.ELF", "opl-1.2-beta")]
    [InlineData("opnps2ld-v1.1.0.elf", "opl-1.1")]
    [InlineData("nhddl.elf", "nhddl")]
    [InlineData("nhddl-m4s.elf", "nhddl")]
    [InlineData("WLE.ELF", "wlaunchelf")]
    [InlineData("wLaunchELF_v4.43x.elf", "wlaunchelf")]
    [InlineData("BOOT.ELF", null)]
    [InlineData("loadout-bay.elf", null)]
    public void KnownAppsAreFoundByTheirElfsName(string elfName, string? id) =>
        Assert.Equal(id, KnownApps.ForElfName(elfName)?.Id);

    [Fact]
    public void TheKnownAppsHaveTheirOwnFoldersAndElfNames()
    {
        Assert.Equal(["wlaunchelf", "nhddl", "opl-1.2-beta", "opl-1.1"], KnownApps.All.Select(app => app.Id));
        Assert.Equal(["wLaunchELF", "NHDDL", "OPL-1.2-beta", "OPL-1.1"], KnownApps.All.Select(app => app.Folder));
        Assert.Equal(["BOOT.ELF", "nhddl.elf", "OPNPS2LD.ELF", "OPNPS2LD.ELF"], KnownApps.All.Select(app => app.ElfName));
        Assert.Equal(["latest", null, "latest", "v1.1.0"], KnownApps.All.Select(app => app.Tag));
        Assert.Equal(["wLaunchELF", "NHDDL", "Open PS2 Loader", "Open PS2 Loader"], KnownApps.All.Select(app => app.Name));
        Assert.Equal([null, null, null, "OPNPS2LD-v1.1.0.7z"], KnownApps.All.Select(app => app.Pinned?.Name));
        Assert.Same(KnownApps.Opl11, KnownApps.ForId("opl-1.1"));
    }

    private static AppRelease Release(KnownApp app, string name, byte[] content) => new(
        app,
        "2026-11-26",
        new DateTimeOffset(2026, 11, 26, 10, 13, 47, TimeSpan.Zero),
        new LoaderAsset(name, new Uri("https://github.com/example/app/releases/download/latest/" + name), content.Length, AppFixtures.Sha256(content)));

    private static AppRelease Pinned(KnownApp app, byte[] content) => new(
        app,
        "1.1.0",
        new DateTimeOffset(2021, 9, 9, 19, 8, 6, TimeSpan.Zero),
        new LoaderAsset(app.Pinned!.Name, new Uri("https://github.com/example/app/releases/download/v1.1.0/" + app.Pinned.Name), content.Length, app.Pinned.Sha256))
    {
        Pinned = true,
    };

    private static async Task<byte[]> DownloadAsync(AppRelease release, byte[] served, LoaderFileStore store)
    {
        var github = new AppFixtures.GitHub();
        github.Answers[release.Asset.Url.AbsoluteUri] = served;
        using var http = new HttpClient(github);
        return await AppReleases.DownloadElfAsync(http, "0.12.0", release, store, CancellationToken.None);
    }

    private static PsApp App(KnownApp known, string sha256) =>
        new(known.Folder, known.Title, known.ElfName, 2000, sha256, known, null, false, false, [])
        {
            Path = "hdd0:+OPL/APPS/" + known.Folder,
        };

    private static byte[] Zip(params (string Name, byte[] Data)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in files)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(data);
            }
        }

        return memory.ToArray();
    }
}
