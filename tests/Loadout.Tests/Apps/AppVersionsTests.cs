using System.Text.Json;
using Loadout.Drives;
using Loadout.Updates;

namespace Loadout.Apps;

public sealed class AppVersionsTests
{
    private const string Api = "https://api.github.com/repos/";

    internal static AppReleaseList List(string repository, string fixture)
    {
        using var json = JsonDocument.Parse(AppFixtures.Release(fixture));
        return AppVersions.List(repository, json.RootElement);
    }

    internal static AppReleaseList Opl() => List("ps2homebrew/Open-PS2-Loader", "opl-releases.json");

    internal static AppReleaseList Nhddl() => List("pcm720/nhddl", "nhddl-releases.json");

    internal static AppReleaseList WLaunchElf() => List("ps2homebrew/wLaunchELF", "wlaunchelf-releases.json");

    [Fact]
    public async Task AProjectsReleasesAreListedInOneCallWithItsTestBuilds()
    {
        var github = new AppFixtures.GitHub();
        github.Answers[Api + "ps2homebrew/Open-PS2-Loader/releases?per_page=30"] = AppFixtures.Release("opl-releases.json");
        using var http = new HttpClient(github);

        var list = await AppVersions.ListAsync(http, "0.12.0", KnownApps.Opl11, CancellationToken.None);

        Assert.Equal([Api + "ps2homebrew/Open-PS2-Loader/releases?per_page=30"], github.Asked);
        Assert.Equal(12, list.Releases.Count);
        var latest = list.Releases[0];
        Assert.Equal(("latest", "2026-11-26", true, true), (latest.Tag, latest.Version, latest.IsTest, latest.IsRolling));
        Assert.Equal(new Uri("https://github.com/ps2homebrew/Open-PS2-Loader/releases/tag/latest"), latest.Page);
        Assert.Same(KnownApps.Opl12Beta, latest.Usable!.App);
        Assert.Equal("OPNPS2LD.ELF", latest.Usable.Asset.Name);
        var rc = list.ForTag("v1.0.0-rc1")!;
        Assert.Equal(("1.0.0-rc1", true, false), (rc.Version, rc.IsTest, rc.IsRolling));
    }

    [Fact]
    public void OplsStableReleaseIsOneOneWhoseFileLoadoutCarriesTheSha256Of()
    {
        var list = Opl();

        var stable = list.NewestStable!;
        Assert.Equal("v1.1.0", stable.Tag);
        Assert.Same(KnownApps.Opl11, stable.Usable!.App);
        Assert.True(stable.Usable.Pinned);
        Assert.Equal(KnownApps.Opl11.Pinned!.ElfSha256, stable.ElfSha256);
        Assert.Equal("latest", list.NewestAny!.Tag);
        // GitHub gives no SHA-256 for 1.0.0's file, and the old releases' zips aren't OPL's file.
        Assert.Null(list.ForTag("v1.0.0")!.Usable);
        Assert.Null(list.ForTag("0.9.3")!.Usable);
    }

    [Fact]
    public void NhddlsReleasesComeWithTheirNeutrinoWhenTheyShipOne()
    {
        var list = Nhddl();

        Assert.Equal(["v1.2.2", "v1.2.1", "v1.2.0", "mmce-hdl-4", "v1.1.2"], list.Releases.Select(release => release.Tag));
        Assert.Equal("v1.2.2", list.NewestStable!.Tag);
        Assert.Equal("v1.2.2", list.NewestAny!.Tag);
        Assert.Equal("neutrino_v1.8.0-35-g7b6e14b.7z", list.ForTag("v1.2.2")!.Neutrino!.Value.Asset.Name);
        Assert.Null(list.ForTag("v1.2.0")!.Neutrino);
        Assert.Equal("nhddl-v1.2.0.zip", list.ForTag("v1.2.0")!.Usable!.Asset.Name);
        // An old release without GitHub's SHA-256 is had after the note; a test build whose tag names no
        // version can't be had, as NHDDL comes with the Neutrino of its version.
        Assert.Equal(("nhddl-v1.1.2.zip", true), (list.ForTag("v1.1.2")!.Usable!.Asset.Name, list.ForTag("v1.1.2")!.Unchecked));
        Assert.Null(list.ForTag("mmce-hdl-4")!.Usable);
        Assert.False(list.ForTag("v1.2.0")!.Unchecked);
    }

    [Fact]
    public async Task EveryNhddlReleaseTheVersionDialogOffersCanBeInstalled()
    {
        var list = Nhddl();
        var view = AppVersionChoice.View(new VersionChoiceSetup(KnownApps.Nhddl, list, []), new VersionPick(FollowWay.Keep, "v1.2.0", false, "NHDDL 1.2.0"));
        var github = new AppFixtures.GitHub();
        github.Answers[Api + "rickgaiser/neutrino/releases?per_page=30"] = AppFixtures.Release("neutrino-releases.json");
        using var http = new HttpClient(github);

        Assert.Equal(["v1.2.2", "v1.2.1", "v1.2.0", "v1.1.2"], view.Releases.Select(release => release.Tag));
        foreach (var offered in view.Releases)
        {
            var release = await AppVersions.NhddlAsync(http, "0.12.0", list.ForTag(offered.Tag)!, CancellationToken.None);
            Assert.Equal(AppVersions.TagVersion(offered.Tag), release.Nhddl.Text);
        }

        // No daily build is offered, so nothing says older daily builds can't be chosen.
        Assert.Equal(string.Empty, view.RollingNote);
    }

    [Fact]
    public async Task AnOlderNhddlThatShipsNoNeutrinoGetsTheNeutrinoOfItsTimeNotTodays()
    {
        var list = Nhddl();
        // Only an NHDDL release that ships none while a newer NHDDL is out is told the day its Neutrino was out by.
        Assert.Null(list.ForTag("v1.2.2")!.NeutrinoBy);
        Assert.Equal(list.ForTag("v1.2.1")!.Published, list.ForTag("v1.2.1")!.NeutrinoBy);
        Assert.Equal(list.ForTag("v1.2.0")!.Published, list.ForTag("v1.2.0")!.NeutrinoBy);

        var github = new AppFixtures.GitHub();
        github.Answers[Api + "rickgaiser/neutrino/releases?per_page=30"] = AppFixtures.Release("neutrino-releases.json");
        using var http = new HttpClient(github);

        // NHDDL 1.2.0 came out in November 2025, after Neutrino 1.7.0 and before 1.8.0 and its daily build.
        var kept = await AppVersions.NhddlAsync(http, "0.12.0", list.ForTag("v1.2.0")!, CancellationToken.None);
        Assert.Equal(("1.2.0", "1.7.0", "neutrino_v1.7.0.7z"), (kept.Nhddl.Text, kept.Neutrino.Text, kept.Neutrino7z.Name));
        Assert.Equal("9f2c06660b5588838adf0121d2bd0e98ac6f3e6f3271753e0ff59f19dab25708", kept.Neutrino7z.Sha256);
        Assert.Equal([Api + "rickgaiser/neutrino/releases?per_page=30"], github.Asked);

        // The newest ships its own, and nothing more is asked.
        github.Asked.Clear();
        var newest = await AppVersions.NhddlAsync(http, "0.12.0", list.ForTag("v1.2.2")!, CancellationToken.None);
        Assert.Equal("1.8.0-35-g7b6e14b", newest.Neutrino.Text);
        Assert.Empty(github.Asked);
    }

    [Fact]
    public void AnOlderNhddlGetsTheNeutrinoOfItsTimeEvenWithoutGitHubsSha256AndSaysWhenThereIsNone()
    {
        using var json = JsonDocument.Parse(AppFixtures.Release("neutrino-releases.json"));
        var nhddl = Loadout.Drives.LoaderVersion.Parse("v1.1.2")!;

        // NHDDL 1.1.2's time: Neutrino 1.3.1, whose file GitHub gives no SHA-256 for (1.4.0 came ten days later): its size is checked.
        var old = Loadout.Drives.NhddlPackage.NeutrinoBefore(json.RootElement, new DateTimeOffset(2025, 1, 11, 20, 56, 39, TimeSpan.Zero), nhddl);
        Assert.Equal(("1.3.1", "neutrino_v1.3.1.7z", 162_697L, (string?)null), (old.Version.Text, old.Asset.Name, old.Asset.Size, old.Asset.Sha256));

        // A test build of Neutrino doesn't count: 1.7.0-beta is passed over for 1.6.1.
        var beta = Loadout.Drives.NhddlPackage.NeutrinoBefore(json.RootElement, new DateTimeOffset(2025, 3, 7, 0, 0, 0, TimeSpan.Zero), nhddl);
        Assert.Equal("1.6.1", beta.Version.Text);

        var none = Assert.Throws<Loadout.Drives.NhddlDownloadException>(() =>
            Loadout.Drives.NhddlPackage.NeutrinoBefore(json.RootElement, new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), nhddl));
        Assert.Equal("GitHub has no Neutrino from before NHDDL 1.1.2 to go with it.", none.Message);
    }

    [Fact]
    public void AKeptReleaseIsComparedWithTheNewestOfItsKind()
    {
        var nhddl = Nhddl();
        var opl = Opl();

        Assert.Equal("v1.2.2", nhddl.Newest(FollowMode.Keep("v1.2.0"))!.Tag);
        Assert.Equal("v1.1.0", opl.Newest(FollowMode.Keep("v1.1.0"))!.Tag);
        Assert.Equal("latest", opl.Newest(FollowMode.Keep("v1.0.0-rc1"))!.Tag);
        Assert.Equal("latest", opl.Newest(FollowMode.Keep("latest"))!.Tag);
        Assert.Equal("latest", opl.Newest(FollowMode.Every)!.Tag);
        Assert.Equal("v1.1.0", opl.Newest(FollowMode.Stable)!.Tag);
    }

    [Fact]
    public void WLaunchElfHasOnlyItsRollingBuildToOffer()
    {
        var list = WLaunchElf();

        Assert.Null(list.NewestStable);
        Assert.Equal("latest", list.NewestAny!.Tag);
        Assert.True(list.NewestAny.IsRolling);
        Assert.Equal("79f19c7c5eed8cc4ddd844f14e99cff8271e120380653520c1fe2a2ca1672f01", list.NewestAny.ElfSha256);
        Assert.False(AppVersions.HasChoice(KnownApps.WLaunchElf));
        Assert.True(AppVersions.HasChoice(KnownApps.Nhddl));
        Assert.True(AppVersions.HasChoice(KnownApps.Opl11));
    }

    [Fact]
    public void EachKnownAppFollowsItsReleasesInItsOwnWayByDefault()
    {
        Assert.Equal(FollowMode.Every, AppVersions.DefaultFollow(KnownApps.WLaunchElf));
        Assert.Equal(FollowMode.Stable, AppVersions.DefaultFollow(KnownApps.Nhddl));
        Assert.Equal(FollowMode.Every, AppVersions.DefaultFollow(KnownApps.Opl12Beta));
        Assert.Equal(FollowMode.Keep("v1.1.0"), AppVersions.DefaultFollow(KnownApps.Opl11));
    }

    [Theory]
    [InlineData("v1.2.2", "1.2.2")]
    [InlineData("1.1.0", "1.1.0")]
    [InlineData("v2.0.0-beta.3", "2.0.0-beta.3")]
    [InlineData("v1.8.0-35-g7b6e14b", "1.8.0-35-g7b6e14b")]
    [InlineData("0.9", "0.9")]
    [InlineData("latest", null)]
    [InlineData("mmce-hdl-4", null)]
    [InlineData("190107", null)]
    public void ATagIsAVersionWhenItStartsWithNumbersAndDots(string tag, string? version) =>
        Assert.Equal(version, AppVersions.TagVersion(tag));

    [Fact]
    public void DraftsAndReleasesWithoutATagOrDateAreLeftOut()
    {
        using var json = JsonDocument.Parse("""
            [
              { "tag_name": "v2.0.0", "draft": true, "prerelease": false, "published_at": "2026-11-01T00:00:00Z", "assets": [] },
              { "tag_name": "v1.9.0", "draft": false, "prerelease": false, "assets": [] },
              { "draft": false, "prerelease": false, "published_at": "2026-10-01T00:00:00Z", "assets": [] },
              { "tag_name": "v1.8.0", "draft": false, "prerelease": false, "published_at": "2026-09-01T00:00:00Z", "assets": [] }
            ]
            """);

        var list = AppVersions.List("pcm720/nhddl", json.RootElement);

        var only = Assert.Single(list.Releases);
        Assert.Equal("v1.8.0", only.Tag);
        Assert.Equal(new Uri("https://github.com/pcm720/nhddl/releases/tag/v1.8.0"), only.Page);
        Assert.Null(only.Usable);
    }

    [Fact]
    public void AnAnswerThatIsntAListIsAPlainError()
    {
        using var json = JsonDocument.Parse("""{ "message": "Not Found" }""");

        var error = Assert.Throws<GitHubDownloadException>(() => AppVersions.List("pcm720/nhddl", json.RootElement));

        Assert.Equal("GitHub's answer about pcm720/nhddl's releases could not be read.", error.Message);
    }

    [Fact]
    public void AFollowModeIsReadFromItsKeyAndTag()
    {
        Assert.Equal(FollowMode.Stable, FollowMode.Parse("stable", "v1.2.2"));
        Assert.Equal(FollowMode.Every, FollowMode.Parse("every", "latest"));
        Assert.Equal(FollowMode.Keep("v1.2.0"), FollowMode.Parse("keep", "v1.2.0"));
        Assert.Null(FollowMode.Parse("keep", ""));
        Assert.Null(FollowMode.Parse("sometimes", "v1.2.0"));
        Assert.Equal(["stable", "every", "keep"], new[] { FollowMode.Stable, FollowMode.Every, FollowMode.Keep("x") }.Select(mode => mode.Key));
    }

    // H-M1: a fix for an old line published after a newer version is no newer version; one that counts by the year, or has no
    // version, goes by its day, as before.
    [Theory]
    [InlineData("v1.2.0", "v1.1.6", "v1.2.0")]
    [InlineData("v1.1.6", "v1.2.0", "v1.2.0")]
    [InlineData("v2023.1", "v1.0", "v1.0")]
    [InlineData("v1.2.0", "final", "final")]
    public void TheNewestStableReleaseIsTheHighestVersion(string earlier, string later, string newest)
    {
        var list = new AppReleaseList("me/app", [Release(later, 20), Release(earlier, 10)]);

        Assert.Equal(newest, list.NewestStable!.Tag);
        Assert.Equal(newest, list.Newest(FollowMode.Stable)!.Tag);
    }

    private static DateTimeOffset Day(int day) => new(2026, 11, day, 0, 0, 0, TimeSpan.Zero);

    private static ListedRelease Release(string tag, int day, KnownApp? app = null)
    {
        var version = AppVersions.ReleaseVersion(tag, Day(day));
        return new ListedRelease(tag, version, Day(day), IsTest: false, new Uri("https://github.com/me/app"))
        {
            Usable = new AppRelease(app ?? KnownApps.WLaunchElf, version, Day(day), new LoaderAsset("a.elf", new Uri("https://github.com/a.elf"), 1000, new string('b', 64))),
        };
    }

    // H-M6: 30 releases with very many files pass the 4 MB Loadout reads: fewer are asked for then, with GitHub's length or without.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AListTooBigToReadIsAskedForWithFewerReleases(bool saysLength)
    {
        var url = AppVersions.ListUrl(KnownApps.WLaunchElf.Repository).AbsoluteUri;
        var asked = new List<string>();
        using var http = new HttpClient(new Lists(request =>
        {
            asked.Add(request);
            byte[] body = request == url ? [.. "["u8, .. Enumerable.Repeat((byte)' ', 5 << 20), .. "]"u8] : [.. "[]"u8];
            return saysLength ? new ByteArrayContent(body) : new StreamContent(new Unmeasured(body));
        }));

        var list = await AppVersions.ListAsync(http, "1.0", KnownApps.WLaunchElf, CancellationToken.None);

        Assert.Empty(list.Releases);
        Assert.Equal([url, url.Replace("per_page=30", "per_page=5", StringComparison.Ordinal)], asked);
    }

    private sealed class Lists(Func<string, HttpContent> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = answer(request.RequestUri!.AbsoluteUri) });
    }

    // An answer GitHub gives no length for.
    private sealed class Unmeasured(byte[] body) : MemoryStream(body)
    {
        public override bool CanSeek => false;
    }
}
