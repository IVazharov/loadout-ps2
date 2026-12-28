using System.Globalization;
using System.Text;
using System.Text.Json;
using Loadout.Bay;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.Apps;

public sealed class FollowedAppsTests : IDisposable
{
    private const string Apps = "hdd0:+OPL/APPS";

    private const string Isr = "israpps/wLaunchELF_ISR";

    private const string Bbl = "israpps/PlayStation2-Basic-BootLoader";

    private static readonly BayConsoleInfo OnDisk = BayConsoleInfo.Parse(
        "opl_partition=+OPL\nopl_free=4000000\nbay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n");

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-followed-").FullName;

    public FollowedAppsTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        TempDirectory.Delete(_root);
    }

    private static KnownApp IsrApp(FollowMode? mode = null) => FollowedApps.Preset(Isr, "wLaunchELF ISR", mode ?? FollowMode.Every, "BOOT.ELF", string.Empty);

    private static KnownApp BblApp() => FollowedApps.Preset(Bbl, "PS2BBL", FollowMode.Stable, "PS2BBL-v1.2.0.7z", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF");

    private static AppReleaseList List(string repository, string fixture, KnownApp app)
    {
        using var json = JsonDocument.Parse(AppFixtures.Release(fixture));
        return AppVersions.List(repository, json.RootElement, app);
    }

    private static string Digest(AppReleaseList list, string tag, string name) =>
        list.ForTag(tag)!.Files.Single(file => file.Name == name).Sha256!;

    private static PsApp Copy(string folder, string title, string boot, KnownApp? known, AppKnownBy by, string? version, string sha, AppFollowRecord? follow) =>
        new(folder, title, boot, 400_000, sha, known, version, false, false, [])
        {
            Path = Apps + "/" + folder,
            Files = [new(Apps + "/" + folder + "/" + boot, 400_000)],
            KnownBy = by,
            Follow = follow,
        };

    private static PsApp Bay() =>
        new("Loadout-Bay", "Loadout Bay for PS2", "loadout-bay.elf", 943_718, null, null, null, false, true, [])
        {
            Path = Apps + "/Loadout-Bay",
            Files = [new(Apps + "/Loadout-Bay/loadout-bay.elf", 943_718)],
        };

    private static AppFollowRecord Record(string repository, FollowMode mode, string release, string published, string file, string program, string sha) =>
        new(repository, mode, release, DateTimeOffset.Parse(published, CultureInfo.InvariantCulture), file, program, 351_876, sha);

    private static AppsScene Scene(params PsApp[] apps) =>
        new(apps, OnDisk, new BayEntryPlan(BayEntryState.CantAdd, [], string.Empty), "0.12.0");

    [Fact]
    public void StopFollowingSaysWhatACopyOnThisPs2DoesFromThenOnByTheWayItFollows()
    {
        var sha = new string('c', 64);
        var bbl = FollowedApps.Preset(Bbl, "PS2BBL", FollowMode.Every, "PS2BBL.7z", "x/PS2BBL.ELF");
        PsApp Here(FollowMode mode, string release, string version) => Copy("PS2BBL", "PS2BBL", "PS2BBL.ELF", bbl, AppKnownBy.Hash, version, sha,
            Record(Bbl, mode, release, "2026-02-11T15:58:48Z", "PS2BBL.7z", "x/PS2BBL.ELF", sha));

        // A copy kept on one release: Update… offers it nothing, so the result names Versions…, in the row's own words.
        Assert.Equal(
            ("MORE APPS no longer offers PS2BBL", "Loadout won't add it back when it reads a PS2. PS2BBL on this PS2 stays on the build of 11 Feb 2026; Versions… changes it."),
            AddApp.StoppedFollowing(bbl, [Bay(), Here(FollowMode.Keep("latest"), "latest", "2026-02-11")]));
        Assert.Equal(
            ("MORE APPS no longer offers PS2BBL", "Loadout won't add it back when it reads a PS2. PS2BBL on this PS2 stays on 1.2.0; Versions… changes it."),
            AddApp.StoppedFollowing(bbl, [Here(FollowMode.Keep("v1.2.0"), "v1.2.0", "1.2.0")]));
        // A copy that follows its releases still does, by its own loadout.cfg.
        Assert.Equal(
            ("MORE APPS no longer offers PS2BBL", "Loadout won't add it back when it reads a PS2. PS2BBL on this PS2 still follows its releases, so Update… still works for it."),
            AddApp.StoppedFollowing(bbl, [Here(FollowMode.Stable, "v1.2.0", "1.2.0")]));
        Assert.Equal(
            "Loadout won't add it back when it reads a PS2. PS2BBL on this PS2 still follows its releases, so Update… still works for it.",
            AddApp.StoppedFollowing(bbl, [Here(FollowMode.Keep("v1.2.0"), "v1.2.0", "1.2.0"), Here(FollowMode.Every, "latest", "2026-02-11") with { Folder = "PS2BBL-2" }]).Detail);
        // No copy here, a removed one, or another project's.
        (string, string) none = ("Loadout no longer follows PS2BBL", "MORE APPS doesn't offer it any more. A copy already on a PS2 stays there, and its Update… or Versions… works as before.");
        Assert.Equal(none, AddApp.StoppedFollowing(bbl, []));
        Assert.Equal(none, AddApp.StoppedFollowing(bbl, [Bay(), Here(FollowMode.Keep("latest"), "latest", "2026-02-11") with { IsRemoved = true }]));
        Assert.Equal(none, AddApp.StoppedFollowing(bbl, [Copy("wLaunchELF-ISR", "wLaunchELF ISR", "BOOT.ELF", IsrApp(), AppKnownBy.Hash, "2026-01-14", sha, null)]));
    }

    [Fact]
    public void AnAppFromGitHubStartsWithItsShortNameWhenItsReleasesFilesShareOne()
    {
        // PS2BBL.7z, PS2BBL_KELF.7z, PS2BBL-v1.2.0.7z, PS2BBL_OpenTuna_Installer.7z: every file's name starts with the shortest, PS2BBL.
        var bbl = List(Bbl, "ps2bbl-releases.json", FollowedApps.ForProject(Bbl));
        Assert.Equal("PS2BBL", FollowedApps.ShortName(Bbl, bbl));
        var app = FollowedApps.ForLink(Bbl, bbl, null);
        Assert.Equal(("PS2BBL", "PS2BBL", "PS2BBL", "github:israpps/playstation2-basic-bootloader"), (app.Title, app.Name, app.Folder, app.Id));
        Assert.Equal("PS2BBL", FollowedApps.ForLink(Bbl, bbl, "latest").Name);
        // The version dialog's name follows: the app's, and kept on a build, with the build.
        var setup = new VersionChoiceSetup(app, bbl, []);
        Assert.Equal("PS2BBL", AppVersionChoice.Initial(setup).Name);
        Assert.Equal("PS2BBL build of 11 Feb 2026", AppVersionChoice.DefaultName(setup, new VersionPick(FollowWay.Keep, "latest", false, string.Empty)));

        // wLaunchELF_ISR's files are all BOOT….ELF, a name any program may have: the project's name.
        var isr = List(Isr, "wlaunchelf-isr-releases.json", FollowedApps.ForProject(Isr));
        Assert.Equal("wLaunchELF_ISR", FollowedApps.ShortName(Isr, isr));
        Assert.Equal("wLaunchELF_ISR", FollowedApps.ForLink(Isr, isr, "latest").Name);

        // Files that share no name (OPNPS2LD…, OpenPS2Loader…): the project's name.
        const string Opl = "someone/Open-PS2-Loader";
        var opl = List(Opl, "opl-releases.json", FollowedApps.ForProject(Opl));
        Assert.Contains(opl.Releases, release => release.Usable is not null && release.Files.Any(file => file.Name.StartsWith("OpenPS2Loader", StringComparison.Ordinal)));
        Assert.Equal("Open-PS2-Loader", FollowedApps.ShortName(Opl, opl));
        // No release Loadout can use, or a name of one or two characters: the project's name.
        Assert.Equal("Open-PS2-Loader", FollowedApps.ShortName(Opl, opl with { Releases = [] }));
        var v1 = opl.Releases.First(release => release.Tag == "v1.1.0");
        LoaderAsset Named(string name) => v1.Files[0] with { Name = name };
        AppReleaseList With(params string[] names) => opl with { Releases = [v1 with { Files = [.. names.Select(Named)] }] };
        Assert.Equal("Open-PS2-Loader", FollowedApps.ShortName(Opl, With("v2.zip", "v2-debug.zip")));
        // The shortest name as its file writes it, whatever case the others use; a version isn't part of it.
        Assert.Equal("nhddl", FollowedApps.ShortName(Opl, With("nhddl-v1.2.2.zip", "NHDDL_debug.elf")));
        Assert.Equal("OPNPS2LD", FollowedApps.ShortName(Opl, With("OPNPS2LD.ELF")));
        Assert.Equal("ps2-tool", FollowedApps.ShortName(Opl, With("ps2-tool-v1.0.zip", "ps2-tool-debug-v1.0.zip")));
        // A first word shared is no name shared, nor is the start of a longer word.
        Assert.Equal("Open-PS2-Loader", FollowedApps.ShortName(Opl, With("ps2-tool.zip", "ps2-other.zip")));
        Assert.Equal("Open-PS2-Loader", FollowedApps.ShortName(Opl, With("neutrino.7z", "neutrinos.7z")));
        // The same as the project's name but for its case: the project's own.
        Assert.Equal("Open-PS2-Loader", FollowedApps.ShortName(Opl, With("open-ps2-loader-v1.0.zip")));
    }

    [Fact]
    public void AProjectIsFollowedUnderItsCopysNameWithoutTheVersionOrBuildItWasNamedAfter()
    {
        var bbl = FollowedApps.Preset(Bbl, "PS2BBL", FollowMode.Stable, string.Empty, string.Empty);

        // The version dialog's own names: the app's, and a kept copy's with its build or version, numbered when taken.
        Assert.Equal("PS2BBL", FollowedApps.NameFor(bbl, "PS2BBL", "2026-02-11"));
        Assert.Equal("PS2BBL", FollowedApps.NameFor(bbl, "PS2BBL build of 11 Feb 2026", "2026-02-11"));
        Assert.Equal("PS2BBL", FollowedApps.NameFor(bbl, " PS2BBL build of 11 Feb 2026 (2) ", "2026-02-11"));
        Assert.Equal("PS2BBL", FollowedApps.NameFor(bbl, "PS2BBL 1.2.0", "1.2.0"));
        Assert.Equal("PS2BBL", FollowedApps.NameFor(bbl, "PS2BBL 1.2.0 (3)", "1.2.0"));
        // A name typed in: as it is, but for the release's build or a version at its end.
        Assert.Equal("Boot Loader", FollowedApps.NameFor(bbl, "Boot Loader", "2026-02-11"));
        Assert.Equal("Boot Loader", FollowedApps.NameFor(bbl, "Boot Loader build of 11 Feb 2026", "2026-02-11"));
        Assert.Equal("Boot Loader", FollowedApps.NameFor(bbl, "Boot Loader v1.1", "2026-02-11"));
        Assert.Equal("PS2BBL (2)", FollowedApps.NameFor(bbl, "PS2BBL (2)", "2026-02-11"));
        // Another build's day is part of the name, and the words alone name nothing.
        Assert.Equal("PS2BBL build of 1 Jan 2025", FollowedApps.NameFor(bbl, "PS2BBL build of 1 Jan 2025", "2026-02-11"));
        Assert.Equal("build of 11 Feb 2026", FollowedApps.NameFor(bbl, "build of 11 Feb 2026", "2026-02-11"));
        Assert.Equal("1.2.0", FollowedApps.NameFor(bbl, "1.2.0", "1.2.0"));
    }

    [Fact]
    public void AProjectReadFromALinkIsNamedAfterItsRepositoryAndFollowsItsStableReleases()
    {
        var app = FollowedApps.ForProject(Bbl);

        Assert.True(app.IsFollowed);
        Assert.Equal(("github:israpps/playstation2-basic-bootloader", "PlayStation2-Basic-BootLoader", "PlayStation2-Basic-BootLoader"), (app.Id, app.Title, app.Name));
        Assert.Equal(FollowMode.Stable, AppVersions.DefaultFollow(app));
        Assert.True(AppVersions.HasChoice(app));
        Assert.False(KnownApps.WLaunchElf.IsFollowed);

        var followed = BblApp();
        Assert.Equal(("PS2BBL", "PS2BBL", "PS2BBL.ELF", "PS2BBL-v1.2.0.7z"), (followed.Folder, followed.Name, followed.ElfName, followed.AssetPattern));
        Assert.Equal("PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF", followed.Program);
        Assert.Equal(FollowedApps.IdFor(Bbl), followed.Id);
    }

    [Fact]
    public void AFollowedProjectsReleasesAreEveryReleaseWithAFileLoadoutCanLookIn()
    {
        var list = List(Isr, "wlaunchelf-isr-releases.json", IsrApp());

        // Newest first: the language files came 30 seconds after the build.
        Assert.Equal(["language-files", "latest", "arcade", "ilink", "preds34"], list.Releases.Select(release => release.Tag));
        // Only language files: nothing Loadout can use.
        Assert.Null(list.ForTag("language-files")!.Usable);
        var latest = list.ForTag("latest")!;
        Assert.Equal(["BOOT-EXFAT.ELF", "BOOT-MMCE.ELF", "BOOT-NO_NETWORK.ELF", "BOOT.ELF"], latest.Files.Select(file => file.Name));
        // The file the app was installed from: its SHA-256 is the program's, so a build published again is up to date.
        Assert.Equal(("BOOT.ELF", true), (latest.Usable!.Asset.Name, latest.Usable.FileKnown));
        Assert.Equal(Digest(list, "latest", "BOOT.ELF"), latest.ElfSha256);
        Assert.False(latest.Unchecked);
        Assert.Same(latest, list.NewestAny);
        // A rolling tag isn't a stable release.
        Assert.Null(list.NewestStable);
        // GitHub gives no SHA-256 for preds34's files: the note goes with it.
        Assert.True(list.ForTag("preds34")!.Unchecked);
        // No file of the same name, or the same but for its numbers: the program picker chooses after the download.
        var arcade = list.ForTag("arcade")!;
        Assert.False(arcade.Usable!.FileKnown);
        Assert.Null(arcade.ElfSha256);
        Assert.False(arcade.Unchecked);
    }

    [Fact]
    public void AFollowedProjectsArchivesAreMatchedByTheSameNameExceptTheNumbers()
    {
        var list = List(Bbl, "ps2bbl-releases.json", BblApp());

        Assert.Equal(("PS2BBL-v1.2.0.7z", true, true), (list.ForTag("v1.2.0")!.Usable!.Asset.Name, list.ForTag("v1.2.0")!.Usable!.FileKnown, list.ForTag("v1.2.0")!.Unchecked));
        Assert.Equal("v1.2.0", list.NewestStable!.Tag);
        Assert.Null(list.ForTag("v1.2.0")!.ElfSha256);
        // The rolling build's only file is the one it has, though it isn't PS2BBL-v1.2.0.7z but for its numbers.
        Assert.Equal(("PS2BBL.7z", true, false), (list.ForTag("latest")!.Usable!.Asset.Name, list.ForTag("latest")!.Usable!.FileKnown, list.ForTag("latest")!.Unchecked));
    }

    [Fact]
    public void AFollowedCopyIsUpToDateByTheSha256OfItsOwnFile()
    {
        var list = List(Isr, "wlaunchelf-isr-releases.json", IsrApp());
        var boot = Digest(list, "latest", "BOOT.ELF");
        var exfat = Digest(list, "latest", "BOOT-EXFAT.ELF");
        var plain = Copy("wLaunchELF-ISR", "wLaunchELF ISR", "BOOT.ELF", IsrApp(), AppKnownBy.Hash, "2026-01-14", boot,
            Record(Isr, FollowMode.Every, "latest", "2026-01-14T03:21:46Z", "BOOT.ELF", string.Empty, boot));
        var exfatCopy = Copy("ISR-EXFAT", "ISR exFAT", "BOOT-EXFAT.ELF", IsrApp(), AppKnownBy.Hash, "2026-01-14", exfat,
            Record(Isr, FollowMode.Every, "latest", "2026-01-14T03:21:46Z", "BOOT-EXFAT.ELF", string.Empty, exfat));

        Assert.True(AppsPage.Same(plain, list.NewestAny!));
        Assert.True(AppsPage.Same(exfatCopy, list.NewestAny!));
        Assert.False(AppsPage.Same(plain with { Sha256 = exfat }, list.NewestAny!));
    }

    [Fact]
    public void ACopyOfARollingBuildInAnArchiveIsToldFromAnotherBuildOfTheSameDayByWhenItWasPublished()
    {
        var list = List(Bbl, "ps2bbl-releases.json", BblApp());
        var latest = list.ForTag("latest")!;
        var sha = new string('b', 64);
        var copy = Copy("PS2BBL", "PS2BBL", "PS2BBL.ELF", BblApp(), AppKnownBy.Hash, "2026-02-11", sha,
            Record(Bbl, FollowMode.Every, "latest", "2026-02-11T15:58:48Z", "PS2BBL.7z", "PS2BBL[11-02-2026]-[d2e81fa]/PS2_HDD/PS2BBL.ELF", sha));

        Assert.True(AppsPage.Same(copy, latest));
        // Published again that evening: another build, though its day is the same.
        Assert.False(AppsPage.Same(copy, latest with { Published = latest.Published.AddHours(4) }));
        // A record that no longer describes the ELF tells nothing: the day decides.
        Assert.True(AppsPage.Same(copy with { Sha256 = new string('c', 64) }, latest with { Published = latest.Published.AddHours(4) }));
    }

    [Fact]
    public void AFollowedCopysRowNamesItsProjectAndLinksToItsReleases()
    {
        var list = List(Bbl, "ps2bbl-releases.json", BblApp());
        var old = new string('c', 64);
        var copy = Copy("PS2BBL", "PS2BBL", "PS2BBL.ELF", BblApp(), AppKnownBy.Hash, "1.1.0", old,
            Record(Bbl, FollowMode.Stable, "v1.1.0", "2023-01-01T00:00:00Z", "PS2BBL-v1.1.0.7z", "PS2BBL/PS2_HDD/PS2BBL.ELF", old));
        var scene = Scene(Bay(), copy) with { CheckForUpdates = true, Releases = new Dictionary<string, AppReleaseList>(StringComparer.OrdinalIgnoreCase) { [Bbl] = list } };

        var row = AppsPage.Rows(scene).Single(view => view.App?.Folder == "PS2BBL");

        Assert.Equal(("1.1.0", "1.2.0", false, true), (row.Version, row.Latest, row.LatestMuted, row.UpdateChip));
        Assert.Equal(new Uri("https://github.com/israpps/PlayStation2-Basic-BootLoader/releases"), row.LatestLink);
        Assert.StartsWith("Follows israpps/PlayStation2-Basic-BootLoader's stable releases. A newer version is out: 1.2.0.", row.Details, StringComparison.Ordinal);
        Assert.True(row.CanUpdate);
        Assert.True(row.CanChangeVersion);
        Assert.Equal("Puts PS2BBL 1.2.0 on the PS2 in place of this one. The current one is kept.", row.UpdateTip);
        Assert.Equal([Bbl], AppsPage.ToCheck(scene with { Releases = new Dictionary<string, AppReleaseList>() }).Select(app => app.Repository));
    }

    [Fact]
    public void AFollowedCopysWayOfFollowingIsSaidWithItsProject()
    {
        var sha = new string('c', 64);
        PsApp Kept(FollowMode mode, string release, string version) => Copy("PS2BBL", "PS2BBL", "PS2BBL.ELF", BblApp(), AppKnownBy.Hash, version, sha,
            Record(Bbl, mode, release, "2023-01-01T00:00:00Z", "PS2BBL-v1.1.0.7z", "PS2BBL/PS2_HDD/PS2BBL.ELF", sha));

        string Follow(PsApp copy) => AppsPage.Rows(Scene(Bay(), copy)).Single(view => view.App?.Folder == "PS2BBL").FollowText;

        Assert.Equal("Follows every new build of israpps/PlayStation2-Basic-BootLoader, test builds too.", Follow(Kept(FollowMode.Every, "latest", "2026-02-11")));
        Assert.Equal("Stays on israpps/PlayStation2-Basic-BootLoader's 1.1.0.", Follow(Kept(FollowMode.Keep("v1.1.0"), "v1.1.0", "1.1.0")));
        Assert.Equal("Stays on israpps/PlayStation2-Basic-BootLoader's build of 11 Feb 2026.", Follow(Kept(FollowMode.Keep("latest"), "latest", "2026-02-11")));
    }

    [Fact]
    public void AFollowedProjectWithOnlyRollingBuildsGetsNoChoiceOfVersion()
    {
        var isr = List(Isr, "wlaunchelf-isr-releases.json", IsrApp());
        var bbl = List(Bbl, "ps2bbl-releases.json", BblApp());

        // Every release ISR publishes is a rolling build, as wLaunchELF's: no choice once its releases are read.
        Assert.False(AppVersions.HasChoice(IsrApp(), isr));
        Assert.True(AppVersions.HasChoice(IsrApp(), null));
        Assert.True(AppVersions.HasChoice(BblApp(), bbl));
        Assert.False(AppVersions.HasChoice(KnownApps.WLaunchElf, null));
        Assert.True(AppVersions.HasChoice(KnownApps.Nhddl, null));

        var boot = Digest(isr, "latest", "BOOT.ELF");
        var every = Copy("wLaunchELF-ISR", "wLaunchELF ISR", "BOOT.ELF", IsrApp(), AppKnownBy.Hash, "2026-01-14", boot,
            Record(Isr, FollowMode.Every, "latest", "2026-01-14T03:21:46Z", "BOOT.ELF", string.Empty, boot));
        var kept = every with { Follow = every.Follow! with { Mode = FollowMode.Keep("latest") } };
        var scene = Scene(Bay(), every) with { CheckForUpdates = true, Releases = new Dictionary<string, AppReleaseList>(StringComparer.OrdinalIgnoreCase) { [Isr] = isr } };
        AppRowView Row(AppsScene shown) => AppsPage.Rows(shown).Single(view => view.App?.Folder == "wLaunchELF-ISR");

        Assert.Equal((false, string.Empty), (Row(scene).CanChangeVersion, Row(scene).FollowText));
        // Before its releases are read, Versions… is there, and reading them tells.
        Assert.True(Row(scene with { Releases = new Dictionary<string, AppReleaseList>() }).CanChangeVersion);
        // A copy kept on a build keeps Versions…, the one way to follow its builds again, and says what it stays on.
        Assert.True(Row(scene with { Apps = [Bay(), kept] }).CanChangeVersion);
        Assert.Equal("Stays on israpps/wLaunchELF_ISR's build of 14 Jan 2026.", Row(scene with { Apps = [Bay(), kept] }).FollowText);
    }

    [Fact]
    public void ALinkToAReleaseStartsTheVersionDialogOnIt()
    {
        var list = List(Bbl, "ps2bbl-releases.json", FollowedApps.ForProject(Bbl));
        VersionPick Initial(string? tag) =>
            AppVersionChoice.Initial(new VersionChoiceSetup(FollowedApps.ForLink(Bbl, list, tag), list, []) { Tag = tag });
        ListedRelease? Target(string? tag) =>
            AppVersionChoice.Target(new VersionChoiceSetup(FollowedApps.ForLink(Bbl, list, tag), list, []) { Tag = tag }, Initial(tag));

        // PS2BBL's latest build, though its OpenTuna installer was published after it: every new build of PS2BBL.7z.
        Assert.Equal("PS2BBL.7z", FollowedApps.ForLink(Bbl, list, "latest").AssetPattern);
        Assert.Equal((FollowWay.Every, "latest"), (Initial("latest").Way, Target("latest")!.Tag));
        Assert.Equal((FollowWay.Every, "opentuna"), (Initial("opentuna").Way, Target("opentuna")!.Tag));
        // The newest stable release: stable releases.
        Assert.Equal((FollowWay.Stable, "v1.2.0"), (Initial("v1.2.0").Way, Target("v1.2.0")!.Tag));
        // Another release is kept as it is.
        var older = list with { Releases = [.. list.Releases, list.ForTag("v1.2.0")! with { Tag = "v1.1.0", Version = "1.1.0", Published = new DateTimeOffset(2023, 1, 1, 0, 0, 0, TimeSpan.Zero) }] };
        var kept = AppVersionChoice.Initial(new VersionChoiceSetup(FollowedApps.ForLink(Bbl, older, "v1.1.0"), older, []) { Tag = "v1.1.0" });
        Assert.Equal((FollowWay.Keep, "v1.1.0"), (kept.Way, kept.KeptTag));
        // No tag, or one the project doesn't have: the design's default.
        Assert.Equal(FollowWay.Stable, Initial(null).Way);
        Assert.Equal(FollowWay.Stable, Initial("v9.9.9").Way);
        Assert.Equal(string.Empty, FollowedApps.ForLink(Bbl, list, "v9.9.9").AssetPattern);
    }

    [Fact]
    public void AFollowedProjectNotOnThePs2ShowsInMoreAppsAfterTheKnownApps()
    {
        var scene = Scene(Bay()) with { Followed = [BblApp(), IsrApp()] };

        var offered = AppsPage.Available(scene);

        Assert.Equal(["wlaunchelf", "nhddl", "opl-1.1", "opl-1.2-beta", FollowedApps.IdFor(Bbl), FollowedApps.IdFor(Isr)], offered.Select(app => app.Id));
        Assert.Equal("From israpps/PlayStation2-Basic-BootLoader on GitHub", AppsPage.Line(BblApp(), scene));

        // A copy that follows the row's way hides it; one that follows another way leaves it, saying what Install adds.
        var sha = new string('c', 64);
        var stable = Copy("PS2BBL", "PS2BBL", "PS2BBL.ELF", BblApp(), AppKnownBy.Hash, "1.2.0", sha,
            Record(Bbl, FollowMode.Stable, "v1.2.0", "2023-10-05T16:29:09Z", "PS2BBL-v1.2.0.7z", "PS2BBL/PS2_HDD/PS2BBL.ELF", sha));
        Assert.DoesNotContain(FollowedApps.IdFor(Bbl), AppsPage.Available(scene with { Apps = [Bay(), stable] }).Select(app => app.Id));
        var every = stable with { Follow = stable.Follow! with { Mode = FollowMode.Every } };
        Assert.Contains(FollowedApps.IdFor(Bbl), AppsPage.Available(scene with { Apps = [Bay(), every] }).Select(app => app.Id));
        Assert.Equal("Another copy, following stable releases", AppsPage.Line(BblApp(), scene with { Apps = [Bay(), every] }));
    }

    [Fact]
    public void MoreAppsSaysWhichReleaseAnotherCopyOfAKeptProjectIsKeptOn()
    {
        var sha = new string('c', 64);
        var every = Copy("PS2BBL", "PS2BBL", "PS2BBL.ELF", BblApp(), AppKnownBy.Hash, "1.2.0", sha,
            Record(Bbl, FollowMode.Every, "v1.2.0", "2023-10-05T16:29:09Z", "PS2BBL-v1.2.0.7z", "PS2BBL/PS2_HDD/PS2BBL.ELF", sha));
        static KnownApp Kept(string tag) => FollowedApps.Preset(Bbl, "PS2BBL", FollowMode.Keep(tag), "PS2BBL.7z", "PS2BBL/PS2_HDD/PS2BBL.ELF");

        // A tag with a version names it; one without, as a project's rolling build, is the newest build Install takes.
        Assert.Equal("Another copy, kept on 1.2.0", AppsPage.Line(Kept("v1.2.0"), Scene(Bay(), every)));
        Assert.Equal("Another copy of the newest build, kept as it is", AppsPage.Line(Kept("latest"), Scene(Bay(), every)));
    }

    [Fact]
    public void ACopysLoadoutCfgOfAProjectOfAnotherAppIsntItsWayOfFollowing()
    {
        // Add from a file put the user's own program in NHDDL's folder: the loadout.cfg left there is of another project.
        var copy = Copy("NHDDL", "NHDDL", "nhddl.elf", KnownApps.Nhddl, AppKnownBy.Folder, null, new string('d', 64),
            Record(Bbl, FollowMode.Keep("v1.2.0"), "v1.2.0", "2023-10-05T16:29:09Z", "PS2BBL-v1.2.0.7z", "x/PS2BBL.ELF", new string('e', 64)));
        var otherApp = copy with { Follow = copy.Follow! with { Repository = KnownApps.Nhddl.Repository, AppId = "wlaunchelf" } };
        var same = copy with { Follow = copy.Follow! with { Repository = KnownApps.Nhddl.Repository, AppId = "nhddl" } };

        Assert.Equal(FollowMode.Stable, AppsPage.FollowOf(copy));
        Assert.Equal(FollowMode.Stable, AppsPage.FollowOf(otherApp));
        Assert.Equal(FollowMode.Keep("v1.2.0"), AppsPage.FollowOf(same));
    }

    [Fact]
    public async Task AFollowedCopyIsKnownOnAnyPcByItsLoadoutCfg()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        var elf = AppFixtures.Elf(3000, 50);
        var stale = AppFixtures.Elf(3000, 51);
        Put(bay, "PS2BBL", "PS2BBL 1.2.0", "PS2BBL.ELF", elf, Record(Bbl, FollowMode.Keep("v1.2.0"), "v1.2.0", "2023-10-05T16:29:09Z", "PS2BBL-v1.2.0.7z", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF", AppFixtures.Sha256(elf)));
        // A copy whose program isn't the one its loadout.cfg names, and whose ELF's name says OPL: still the followed app, not OPL.
        Put(bay, "Fork", "My OPL fork", "OPNPS2LD.ELF", stale, Record("someone/opl-fork", FollowMode.Every, "latest", "2026-01-01T00:00:00Z", "OPNPS2LD.ELF", string.Empty, AppFixtures.Sha256(elf)));
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        IReadOnlyList<PsApp> apps;
        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            apps = await PsApps.ReadAsync(client, OnDisk, hashes, CancellationToken.None);
        }

        var copy = apps.Single(app => app.Folder == "PS2BBL");
        Assert.True(copy.Known!.IsFollowed);
        Assert.Equal((Bbl, "PS2BBL", "PS2BBL-v1.2.0.7z"), (copy.Known.Repository, copy.Known.Name, copy.Known.AssetPattern));
        Assert.Equal((AppKnownBy.Hash, "1.2.0"), (copy.KnownBy, copy.Version));
        Assert.Equal("1.2.0", AppsPage.VersionText(copy));
        var fork = apps.Single(app => app.Folder == "Fork");
        Assert.Equal(("someone/opl-fork", AppKnownBy.Project, (string?)null), (fork.Known!.Repository, fork.KnownBy, fork.Version));
        Assert.Equal("Not known", AppsPage.VersionText(fork));
        Assert.Equal(FollowMode.Every, AppsPage.FollowOf(fork));

        // This PC's own name for a project it follows is the one its copies go by.
        using var again = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var named = await PsApps.ReadAsync(again, OnDisk, hashes, CancellationToken.None, followed: [new FollowedApp(Bbl, "PlayStation 2 Basic BootLoader", FollowMode.Stable, "PS2BBL-v1.2.0.7z", "x")]);
        Assert.Equal("PlayStation 2 Basic BootLoader", named.Single(app => app.Folder == "PS2BBL").Known!.Name);
    }

    [Fact]
    public void AFollowedCopysRecordNamesItsProjectFileAndProgramButNoKnownApp()
    {
        var list = List(Bbl, "ps2bbl-releases.json", BblApp());
        var release = list.ForTag("v1.2.0")!;
        var program = AppPrograms.In("PS2BBL-v1.2.0.7z", AppProgramsTests.Ps2bbl("PS2BBL[05-10-2023]-[a063bb3]"))[3] with { Asset = release.Usable!.Asset };

        var record = AppFollow.For(release.Usable!, release.Tag, FollowMode.Stable, program);

        Assert.Null(record.AppId);
        Assert.Equal((Bbl, "v1.2.0", "PS2BBL-v1.2.0.7z", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF", 593_238L, program.Sha256),
            (record.Repository, record.Release, record.File, record.Program, record.Size, record.Sha256));
        Assert.DoesNotContain("app=", AppFollow.Write(record), StringComparison.Ordinal);
        Assert.Equal(record, AppFollow.Read(AppFollow.Write(record)));
    }

    [Fact]
    public void AProjectWithSeveralRollingTagsNamesEachByItsReleasesTitleInTheVersionDialog()
    {
        var list = List(Isr, "wlaunchelf-isr-releases.json", IsrApp());
        var setup = new VersionChoiceSetup(IsrApp(), list, []);

        var view = AppVersionChoice.View(setup, new VersionPick(FollowWay.Keep, "arcade", false, "ISR arcade"));

        Assert.Equal(
            ["Latest automated build · 14 Jan 2026", "wLaunchELF 4.43x_isr_coh (for ARCADE PS2) · 21 Oct 2025", "iLink draft build · 28 Mar 2023", "Pre DS3/4 · 6 Jul 2022"],
            view.Releases.Select(release => release.Text));
        // The tag is the tooltip.
        Assert.Equal(["latest", "arcade", "ilink", "preds34"], view.Releases.Select(release => release.Tip));
        Assert.Equal("GitHub keeps only the newest build of each, so older ones can't be chosen.", view.RollingNote);
        Assert.Equal("Choose a version of wLaunchELF ISR", view.Title);
        // Without a stable release, the dialog starts on the newest build.
        Assert.Equal(FollowWay.Every, AppVersionChoice.Initial(new VersionChoiceSetup(FollowedApps.ForProject(Isr), list, [])).Way);
        Assert.Equal("wLaunchELF ISR, build of 14 Jan 2026", AppsPage.Target(IsrApp(), "2026-01-14"));
        Assert.Equal("PS2BBL 1.2.0", AppsPage.Target(BblApp(), "1.2.0"));
    }

    [Fact]
    public async Task AProjectGitHubDoesntHaveOrWontServeNowSaysSoPlainly()
    {
        var github = new AppFixtures.GitHub();
        using var http = new HttpClient(github);

        await Assert.ThrowsAsync<Loadout.Updates.GitHubNotFoundException>(() => AppVersions.ListAsync(http, "0.12.0", FollowedApps.ForProject("someone/nothing"), CancellationToken.None));

        using var limited = new HttpClient(new Limited());
        var error = await Assert.ThrowsAsync<Loadout.Updates.GitHubDownloadException>(() => AppVersions.ListAsync(limited, "0.12.0", FollowedApps.ForProject(Bbl), CancellationToken.None));
        Assert.Equal("GitHub is limiting requests from this network for now. Try again in an hour.", error.Message);
    }

    [Fact]
    public async Task AFollowedProjectIsNeverDownloadedAsTheKnownAppsAre()
    {
        var list = List(Bbl, "ps2bbl-releases.json", BblApp());
        using var http = new HttpClient(new AppFixtures.GitHub());
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));

        await Assert.ThrowsAsync<ArgumentException>(() => AppReleases.DownloadElfAsync(http, "0.12.0", list.ForTag("v1.2.0")!.Usable!, hashes, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => AppReleases.LatestAsync(http, "0.12.0", BblApp(), CancellationToken.None));
    }

    [Fact]
    public void TheOwnersNoteShowsWheneverTheFileTakenMayHaveNoSha256()
    {
        // APP.ELF and docs.zip, neither with GitHub's SHA-256: which file the program comes from is only known after
        // the download, and whichever it is has none.
        const string Repository = "someone/app";
        var json = AppFixtures.Releases(Repository,
            ("v1.0.0", "2026-01-01T00:00:00Z", false, [("APP.ELF", AppFixtures.Elf(900, 1), false), ("docs.zip", AppFixtures.Zip(("readme.txt", [1])), false)]),
            ("v0.9.0", "2025-01-01T00:00:00Z", false, [("APP.ELF", AppFixtures.Elf(900, 2), true), ("docs.zip", AppFixtures.Zip(("readme.txt", [1])), true)]));
        using var document = JsonDocument.Parse(json);
        var list = AppVersions.List(Repository, document.RootElement, FollowedApps.ForProject(Repository));
        var setup = new VersionChoiceSetup(FollowedApps.ForProject(Repository), list, []);

        Assert.False(list.ForTag("v1.0.0")!.Usable!.FileKnown);
        Assert.True(list.ForTag("v1.0.0")!.Unchecked);
        Assert.False(list.ForTag("v0.9.0")!.Unchecked);
        Assert.Equal(AddApp.NoChecksum, AppVersionChoice.View(setup, AppVersionChoice.Initial(setup)).Note);

        // MORE APPS' one-click Install doesn't take such a file without the dialog's note.
        var followed = FollowedApps.Preset(Repository, "App", FollowMode.Stable, "APP.ELF", string.Empty);
        Assert.Null(AppVersionChoice.OneClick(new VersionChoiceSetup(followed, AppVersions.List(Repository, document.RootElement, followed), [])));
        Assert.NotNull(AppVersionChoice.OneClick(new VersionChoiceSetup(followed with { Follows = FollowMode.Keep("v0.9.0") }, AppVersions.List(Repository, document.RootElement, followed), [])));

        // Update… asks with the note when the copy's own file in the release has no SHA-256, or may be one that has none.
        var sha = new string('a', 64);
        var copy = Copy("App", "App", "APP.ELF", followed, AppKnownBy.Hash, "0.9.0", sha, Record(Repository, FollowMode.Stable, "v0.9.0", "2025-01-01T00:00:00Z", "APP.ELF", string.Empty, sha));
        Assert.True(AppsPage.NoChecksum(copy, list.ForTag("v1.0.0")!));
        Assert.False(AppsPage.NoChecksum(copy, list.ForTag("v0.9.0")!));
        var renamed = copy with { Follow = copy.Follow! with { File = "OLD.ELF" } };
        Assert.True(AppsPage.NoChecksum(renamed, list.ForTag("v1.0.0")!));
        Assert.False(AppsPage.NoChecksum(Copy("NHDDL", "NHDDL", "nhddl.elf", KnownApps.Nhddl, AppKnownBy.Hash, "1.2.0", sha, null), AppVersionsTests.Nhddl().ForTag("v1.2.2")!));
        Assert.True(AppsPage.NoChecksum(Copy("NHDDL", "NHDDL", "nhddl.elf", KnownApps.Nhddl, AppKnownBy.Hash, "1.2.0", sha, null), AppVersionsTests.Nhddl().ForTag("v1.1.2")!));
    }

    [Fact]
    public async Task AProgramPutInAFollowedCopysPlaceFromThisPcIsNoLongerThatProjectsAndRestoreBringsItBack()
    {
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Apps]);
        var ps2bbl = AppFixtures.Elf(3000, 50);
        var record = Record(Bbl, FollowMode.Stable, "v1.2.0", "2023-10-05T16:29:09Z", "PS2BBL-v1.2.0.7z", "PS2BBL[05-10-2023]-[a063bb3]/PS2_HDD/PS2BBL.ELF", AppFixtures.Sha256(ps2bbl));
        Put(bay, "PS2BBL", "PS2BBL", "PS2BBL.ELF", ps2bbl, record);
        var hashes = new LoaderFileStore(Path.Combine(_root, "loadout.sqlite"));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var before = await PsApps.ReadAsync(client, OnDisk, hashes, CancellationToken.None);
        Assert.True(before.Single().Known!.IsFollowed);

        // Add from a file, Replace: the user's own program, with no release Loadout follows.
        var mine = AppFixtures.Elf(2500, 51);
        var plan = AppInstaller.Plan(before, OnDisk, null, "PS2BBL", mine.Length, bayHasLauncherEntry: false);
        Assert.Equal(AppPlanKind.Replace, plan.Kind);
        await AppInstaller.InstallAsync(client, plan, mine, "PS2BBL", false, null, CancellationToken.None);

        var after = (await PsApps.ReadAsync(client, OnDisk, hashes, CancellationToken.None)).Single();
        Assert.Null(after.Known);
        Assert.Null(after.Follow);
        Assert.Null(FollowedApps.Learned(after));
        Assert.Equal("—", AppsPage.Rows(Scene(after)).Single(row => row.App?.Folder == "PS2BBL").Latest);
        Assert.Equal(AppFollow.Write(record), Encoding.ASCII.GetString(bay.PathFiles[Apps + "/PS2BBL/loadout.cfg.bak"]));

        // Restore previous version puts PS2BBL back with its record.
        await AppInstaller.RestoreAsync(client, after, false, CancellationToken.None);
        var restored = (await PsApps.ReadAsync(client, OnDisk, hashes, CancellationToken.None)).Single();
        Assert.Equal((Bbl, AppKnownBy.Hash), (restored.Known!.Repository, restored.KnownBy));

        // A new folder gets no loadout.cfg at all.
        var fresh = AppInstaller.Plan([restored], OnDisk, null, "Mine", mine.Length, bayHasLauncherEntry: false);
        await AppInstaller.InstallAsync(client, fresh, mine, "Mine", false, null, CancellationToken.None);
        Assert.False(bay.PathFiles.ContainsKey(Apps + "/Mine/loadout.cfg"));
    }

    [Fact]
    public void AFollowedCopyFollowsOnlyTheReleasesWithItsOwnFileWhileAnyHasIt()
    {
        var list = List(Isr, "wlaunchelf-isr-releases.json", IsrApp());
        // ISR's arcade variants rebuilt after its main build.
        var arcade = list.ForTag("arcade")! with { Published = new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero) };
        list = list with { Releases = [arcade, .. list.Releases.Where(release => release.Tag != "arcade")] };
        var boot = Digest(list, "latest", "BOOT.ELF");
        var copy = Copy("wLaunchELF-ISR", "wLaunchELF ISR", "BOOT.ELF", IsrApp(), AppKnownBy.Hash, "2026-01-14", boot,
            Record(Isr, FollowMode.Every, "latest", "2026-01-14T03:21:46Z", "BOOT.ELF", string.Empty, boot));
        var scene = Scene(Bay(), copy) with { CheckForUpdates = true, Releases = new Dictionary<string, AppReleaseList>(StringComparer.OrdinalIgnoreCase) { [Isr] = list } };

        var row = AppsPage.Rows(scene).Single(view => view.App?.Folder == "wLaunchELF-ISR");

        Assert.Equal(("Up to date", false, false), (row.Latest, row.UpdateChip, row.CanUpdate));
        Assert.Equal("latest", AppsPage.UpdateTarget(copy, list)!.Tag);
        var versions = new VersionChoiceSetup(IsrApp(), list, [copy]) { Copy = copy };
        Assert.Equal("latest", AppVersionChoice.Target(versions, AppVersionChoice.Initial(versions) with { Way = FollowWay.Every })!.Tag);
        Assert.Equal("Latest automated build · 14 Jan 2026", AppVersionChoice.View(versions, AppVersionChoice.Initial(versions)).Ways[1].Version);
        // MORE APPS' row follows the file this PC took.
        Assert.Equal("latest", AppVersionChoice.Target(new VersionChoiceSetup(IsrApp(), list, []), new VersionPick(FollowWay.Every, null, false, "x"))!.Tag);

        // A copy whose file no release has any more follows every release, of the rolling builds the one tagged latest.
        var gone = copy with { Follow = copy.Follow! with { File = "BOOT-OLD.ELF" } };
        Assert.Equal("latest", AppsPage.UpdateTarget(gone, list)!.Tag);
        // From GitHub…, with no file yet, offers the newest of all, of the rolling builds the one tagged latest, never
        // the arcade variants rebuilt after it.
        Assert.Equal("latest", AppVersionChoice.Target(new VersionChoiceSetup(FollowedApps.ForProject(Isr), list, []), new VersionPick(FollowWay.Every, null, false, "x"))!.Tag);
    }

    [Fact]
    public void ACopyOfOneRollingTagIsntTheBuildOfAnotherPublishedTheSameDay()
    {
        // PS2BBL publishes its OpenTuna installer under "opentuna" 37 seconds after its "latest" build.
        var list = List(Bbl, "ps2bbl-releases.json", BblApp());
        var sha = new string('d', 64);
        var known = FollowedApps.Preset(Bbl, "PS2BBL", FollowMode.Every, "PS2BBL_OpenTuna_Installer.7z", "x/INSTALLER.ELF");
        var copy = Copy("PS2BBL", "PS2BBL", "INSTALLER.ELF", known, AppKnownBy.Hash, "2026-02-11", sha,
            Record(Bbl, FollowMode.Every, "opentuna", "2026-02-11T15:59:25Z", "PS2BBL_OpenTuna_Installer.7z", "x/INSTALLER.ELF", sha));

        Assert.True(AppsPage.Same(copy, list.ForTag("opentuna")!));
        Assert.False(AppsPage.Same(copy, list.ForTag("latest")!));

        var versions = new VersionChoiceSetup(known, list, [copy]) { Copy = copy };
        var view = AppVersionChoice.View(versions, AppVersionChoice.Initial(versions));
        Assert.Equal(["opentuna"], view.Releases.Where(release => release.Note == "On the PS2").Select(release => release.Tag));
        // Several rolling tags: the way's line names the one it takes by its release's title, as the release list does,
        // its tag in the tooltip.
        Assert.Equal(("Latest PS2BBL + OpenTuna · 11 Feb 2026", "Latest PS2BBL + OpenTuna · 11 Feb 2026 (tag opentuna)"), (view.Ways[1].Version, view.Ways[1].Tip));
    }

    [Fact]
    public void AFollowedCopysNamesComeFromItsOwnAppWhateverListItsReleasesWereReadWith()
    {
        // The releases as From GitHub… read them, for the project named after its repository.
        var stale = List(Bbl, "ps2bbl-releases.json", FollowedApps.ForProject(Bbl));
        var sha = new string('d', 64);
        var known = FollowedApps.Preset(Bbl, "PS2BBL", FollowMode.Keep("latest"), "PS2BBL.7z", "PS2BBL[11-02-2026]-[d2e81fa]/PS2_HDD/PS2BBL.ELF");
        var copy = Copy("PS2BBL-build-of-11-Feb-2026", "PS2BBL build of 11 Feb 2026", "PS2BBL.ELF", known, AppKnownBy.Hash, "2026-02-11", sha,
            Record(Bbl, FollowMode.Keep("latest"), "latest", "2026-02-11T15:58:48Z", "PS2BBL.7z", "PS2BBL[11-02-2026]-[d2e81fa]/PS2_HDD/PS2BBL.ELF", sha));

        Assert.Equal("PS2BBL build of 11 Feb 2026", AppsPage.VersionName(known, "2026-02-11"));
        Assert.Equal("OPL 1.2 beta 26 Nov 2026", AppsPage.VersionName(KnownApps.Opl12Beta, "2026-11-26"));
        Assert.Equal("NHDDL 1.2.0", AppsPage.VersionName(KnownApps.Nhddl, "1.2.0"));

        var versions = new VersionChoiceSetup(known, stale, [copy]) { Copy = copy };
        Assert.Equal("PS2BBL 1.2.0", AppVersionChoice.DefaultName(versions, new VersionPick(FollowWay.Keep, "v1.2.0", false, string.Empty)));

        var rebuilt = stale.ForTag("latest")! with { Version = "2026-03-01", Published = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero) };
        Assert.Equal("PS2BBL build of 1 Mar 2026", AppsPage.RenamedTitle(copy, rebuilt, [copy]));
    }

    [Fact]
    public void NewestBuildOfANewCopyIsTheReleaseTaggedLatest()
    {
        // PS2BBL's OpenTuna installer, under "opentuna", was published 37 seconds after its "latest" build.
        var list = List(Bbl, "ps2bbl-releases.json", FollowedApps.ForProject(Bbl));
        var setup = new VersionChoiceSetup(FollowedApps.ForProject(Bbl), list, []);
        var every = new VersionPick(FollowWay.Every, null, false, "PS2BBL");

        Assert.Equal("latest", AppVersionChoice.Target(setup, every)!.Tag);
        var view = AppVersionChoice.View(setup, every);
        // A long title is cut short on the way's line: the tooltip has it whole, with its tag.
        Assert.Equal(("Latest development build · 11 Feb 2026", "Latest development build · 11 Feb 2026 (tag latest)"), (view.Ways[1].Version, view.Ways[1].Tip));
        // The stable way's line may be cut short too: its tooltip has it whole.
        Assert.Equal(view.Ways[0].Version, view.Ways[0].Tip);
        Assert.StartsWith("1.2.0 · ", view.Ways[0].Version, StringComparison.Ordinal);
        // The other rolling tags are chosen only on purpose, by their titles.
        Assert.Equal(
            [("opentuna", "Latest PS2BBL + OpenTuna · 11 Feb 2026"), ("latest", "Latest development build · 11 Feb 2026"), ("kelf", "latest KELF Binaries · 27 Jul 2023")],
            view.Releases.Where(release => list.ForTag(release.Tag)!.IsRolling).Select(release => (release.Tag, release.Text)));
        // A copy of the OpenTuna installer keeps following its own file.
        Assert.Equal("opentuna", FollowedApps.Newest(list, FollowMode.Every, "PS2BBL_OpenTuna_Installer.7z")!.Tag);

        // A project with no "latest" tag has its newest build of any tag.
        var noLatest = list with { Releases = [.. list.Releases.Where(release => release.Tag != "latest")] };
        Assert.Equal("opentuna", noLatest.Newest(FollowMode.Every)!.Tag);
        var nightly = list with { Releases = [.. list.Releases.Where(release => release.Tag is "kelf" or "v1.2.0")] };
        Assert.Equal("GitHub keeps only the newest of these builds, so older ones can't be chosen.", AppVersionChoice.View(setup with { List = nightly }, every).RollingNote);
    }

    [Fact]
    public void AReleaseWithNoProgramComesBackGreyedWithTheReasonAndTheNextReleaseChosen()
    {
        var list = List(Bbl, "ps2bbl-releases.json", FollowedApps.ForProject(Bbl));
        var setup = new VersionChoiceSetup(FollowedApps.ForProject(Bbl), list, []);

        var tried = AppVersionChoice.Tried(setup, list.ForTag("v1.2.0")!, unwritable: false);
        var pick = AppVersionChoice.Initial(tried);
        var view = AppVersionChoice.View(tried, pick);

        // Back on "One release, kept as it is", on the release Newest build names.
        Assert.Equal((FollowWay.Keep, "latest"), (pick.Way, pick.KeptTag));
        var failed = view.Releases.Single(release => release.Tag == "v1.2.0");
        Assert.Equal((false, "No PS2 program"), (failed.Enabled, failed.Note));
        Assert.All(view.Releases.Where(release => release.Tag != "v1.2.0"), release => Assert.True(release.Enabled));
        // The reason, in amber; Install stays on for another release.
        Assert.Equal(
            ("1.2.0 has no PS2 program Loadout can use. Latest development build · 11 Feb 2026 is chosen now; Install takes it, or choose another.", true, true),
            (view.Note, view.NoteIsWarning, view.CanConfirm));
        // The way whose release it is can't install it again.
        var stable = AppVersionChoice.View(tried, pick with { Way = FollowWay.Stable });
        Assert.Equal(("1.2.0 has no PS2 program Loadout can use. Choose another release, or Cancel.", false), (stable.Note, stable.CanConfirm));

        // A rolling build goes by its title; a program with a name Loadout Bay can't write says so.
        var again = AppVersionChoice.Tried(tried, list.ForTag("kelf")!, unwritable: true);
        var next = AppVersionChoice.Initial(again);
        Assert.Equal((FollowWay.Keep, "latest"), (next.Way, next.KeptTag));
        var both = AppVersionChoice.View(again, next);
        Assert.Equal("Name Loadout Bay can't write", both.Releases.Single(release => release.Tag == "kelf").Note);
        // A title that opens the sentence starts with a capital.
        Assert.Equal(
            "Latest KELF Binaries · 27 Jul 2023 has a file whose name Loadout Bay can't write. Latest development build · 11 Feb 2026 is chosen now; Install takes it, or choose another.",
            both.Note);
        // With every release tried, the one the dialog is on can't be installed either.
        var all = list.Releases.Where(release => release.Usable is not null).Aggregate(setup, (now, release) => AppVersionChoice.Tried(now, release, unwritable: false));
        var last = AppVersionChoice.View(all, AppVersionChoice.Initial(all));
        Assert.Equal(("Latest PS2BBL + OpenTuna · 11 Feb 2026 has no PS2 program Loadout can use. Choose another release, or Cancel.", false), (last.Note, last.CanConfirm));
    }

    [Fact]
    public void KeptAsItIsStartsOnTheReleaseNewestBuildNamesElseTheNewestStableNeverAnotherBuild()
    {
        // PS2BBL's OpenTuna installer, under "opentuna", is its newest release; Newest build names "latest".
        var list = List(Bbl, "ps2bbl-releases.json", FollowedApps.ForProject(Bbl));
        var setup = new VersionChoiceSetup(FollowedApps.ForProject(Bbl), list, []);
        var start = AppVersionChoice.Initial(setup);

        Assert.Equal((FollowWay.Stable, (string?)null), (start.Way, start.KeptTag));
        Assert.Equal((FollowWay.Keep, "latest"), (AppVersionChoice.Choose(setup, start, FollowWay.Keep) is var kept ? (kept.Way, kept.KeptTag) : default));
        // Another way keeps the release chosen for later; a release chosen stays chosen.
        Assert.Equal((FollowWay.Every, (string?)null), (AppVersionChoice.Choose(setup, start, FollowWay.Every) is var every ? (every.Way, every.KeptTag) : default));
        Assert.Equal("kelf", AppVersionChoice.Choose(setup, start with { KeptTag = "kelf" }, FollowWay.Keep).KeptTag);

        // Back after a release was tried in vain, by the same rule.
        Assert.Equal((FollowWay.Keep, "latest"), AppVersionChoice.Initial(AppVersionChoice.Tried(setup, list.ForTag("kelf")!, unwritable: false)) is var afterKelf ? (afterKelf.Way, afterKelf.KeptTag) : default);
        var noLatest = AppVersionChoice.Tried(setup, list.ForTag("latest")!, unwritable: false);
        Assert.Equal((FollowWay.Keep, "v1.2.0"), AppVersionChoice.Initial(noLatest) is var afterLatest ? (afterLatest.Way, afterLatest.KeptTag) : default);
        Assert.Equal("v1.2.0", AppVersionChoice.Choose(noLatest, new VersionPick(FollowWay.Stable, null, false, string.Empty), FollowWay.Keep).KeptTag);
        // Both tried: the first release not tried.
        var neither = AppVersionChoice.Tried(noLatest, list.ForTag("v1.2.0")!, unwritable: false);
        Assert.Equal("opentuna", AppVersionChoice.Initial(neither).KeptTag);

        // A project with one rolling tag starts on its newest release, as before.
        const string One = "someone/app";
        using var json = JsonDocument.Parse(AppFixtures.Releases(
            One,
            ("latest", "2026-02-01T00:00:00Z", true, [("APP.7z", AppFixtures.Zip(("APP.ELF", AppFixtures.Elf(900, 1))), true)]),
            ("v1.0", "2025-01-01T00:00:00Z", false, [("APP-v1.0.7z", AppFixtures.Zip(("APP.ELF", AppFixtures.Elf(900, 2))), true)])));
        var one = new VersionChoiceSetup(FollowedApps.ForProject(One), AppVersions.List(One, json.RootElement, FollowedApps.ForProject(One)), []);
        Assert.Equal("latest", AppVersionChoice.Choose(one, AppVersionChoice.Initial(one), FollowWay.Keep).KeptTag);
    }

    [Theory]
    [InlineData("PS2BBL 1.2.0", "PS2BBL")]
    [InlineData("nhddl-v1.2.2", "nhddl")]
    [InlineData("OPNPS2LD-v1.1.0", "OPNPS2LD")]
    [InlineData("PS2BBL_v1.2", "PS2BBL")]
    [InlineData("SMS 2.9 (rev2)", "SMS 2.9 (rev2)")]
    [InlineData("Quake 2", "Quake 2")]
    [InlineData("1.2.0", "1.2.0")]
    public void ANameWithoutItsTrailingVersion(string name, string without) =>
        Assert.Equal(without, FollowedApps.WithoutVersion(name));

    // H-M1: 1.3.0 was taken back, so 1.2.0 is the newest there is; and a fix for the 1.1 line came out after 1.2.0.
    [Fact]
    public void AnOlderReleaseIsNeverOfferedAsANewerOne()
    {
        var list = List(Bbl, "ps2bbl-releases.json", BblApp());
        var sha = new string('c', 64);
        AppRowView Row(string version, string published, AppReleaseList releases) => AppsPage.Rows(Scene(Copy("PS2BBL", "PS2BBL", "PS2BBL.ELF", BblApp(), AppKnownBy.Hash, version, sha,
            Record(Bbl, FollowMode.Stable, "v" + version, published, "PS2BBL-v" + version + ".7z", "PS2BBL/PS2_HDD/PS2BBL.ELF", sha))) with
        {
            CheckForUpdates = true,
            Releases = new Dictionary<string, AppReleaseList>(StringComparer.OrdinalIgnoreCase) { [Bbl] = releases },
        }).Single(view => view.App?.Folder == "PS2BBL");

        var back = Row("1.3.0", "2026-11-01T00:00:00Z", list);
        Assert.Contains("Its project's newest release is 1.2.0.", back.Details, StringComparison.Ordinal);
        Assert.DoesNotContain("A newer", back.Details, StringComparison.Ordinal);
        Assert.Equal((false, false), (back.UpdateChip, back.CanUpdate));
        Assert.Null(back.LatestLink);

        var line = Row("1.1.6", "2026-11-01T00:00:00Z", list);
        Assert.Contains("A newer version is out: 1.2.0.", line.Details, StringComparison.Ordinal);
        Assert.Equal((true, true), (line.UpdateChip, line.CanUpdate));
        Assert.NotNull(line.LatestLink);
    }

    // A GitHub that limits this network's requests, as its anonymous API does after 60 an hour.
    private sealed class Limited : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden));
    }

    private static void Put(FakeLoadoutBay bay, string folder, string title, string boot, byte[] elf, AppFollowRecord record)
    {
        bay.PathFolders.Add(Apps + "/" + folder);
        bay.PathFiles[Apps + "/" + folder + "/title.cfg"] = Encoding.ASCII.GetBytes("title=" + title + "\nboot=" + boot + "\n");
        bay.PathFiles[Apps + "/" + folder + "/" + boot] = elf;
        bay.PathFiles[Apps + "/" + folder + "/loadout.cfg"] = Encoding.ASCII.GetBytes(AppFollow.Write(record));
    }
}
