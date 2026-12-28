using System.Globalization;
using Loadout.Bay;
using Spot = Loadout.Apps.BayEntrySpot;

namespace Loadout.Apps;

public sealed class AppsPageTests : IDisposable
{
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    // Sizes follow the PC's culture, as on the other pages ("0,5 MB" on a German PC); these tests read them in en-US.
    public AppsPageTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    private const string Apps = "hdd0:+OPL/APPS";

    private const string FreeHdb = "hdd0:__sysconf/FMCB/FREEHDB.CNF";

    private const string Card = "mc0:/SYS-CONF/FREEMCB.CNF";

    private static readonly BayConsoleInfo OnDisk = BayConsoleInfo.Parse(
        "opl_partition=+OPL\nopl_free=4000000\nbay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n");

    private static PsApp App(
        string folder,
        string title,
        string boot,
        KnownApp? known,
        AppKnownBy by,
        string? version,
        long size = 524_288,
        long backup = 0,
        bool removed = false,
        IReadOnlyList<AppLauncher>? launchers = null,
        bool guessed = false)
    {
        var path = Apps + "/" + folder;
        List<PsAppFile> files = removed ? [] : [new(path + "/" + boot, size)];
        if (backup > 0)
        {
            files.Add(new(path + "/" + boot + ".bak", backup));
        }

        return new PsApp(folder, title, boot, files.Sum(file => file.Size), removed ? null : new string('a', 64), known, version, backup > 0, false, launchers ?? [])
        {
            Path = path,
            Files = files,
            KnownBy = by,
            IsRemoved = removed,
            StartedByGuessed = guessed,
        };
    }

    private static PsApp Bay(long size = 943_718) =>
        new("Loadout-Bay", "Loadout Bay for PS2", "loadout-bay.elf", size, null, null, null, false, true, [])
        {
            Path = Apps + "/Loadout-Bay",
            Files = [new(Apps + "/Loadout-Bay/loadout-bay.elf", size)],
        };

    private static PsApp WLaunchElf(string? version = "2026-11-20", long backup = 0) =>
        App("wLaunchELF", "wLaunchELF", "BOOT.ELF", KnownApps.WLaunchElf, version is null ? AppKnownBy.Folder : AppKnownBy.Hash, version, backup: backup);

    private static PsApp LaunchersOpl(AppLauncher launcher, long backup = 0) =>
        App("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null, 1_400_000, backup, launchers: [launcher]);

    private static BayEntrySpot Menu(string launcher, string path, bool has) => new(launcher, "fmcb", path, has, null, string.Empty, false);

    private static BayEntrySpot Ps2bbl(string path, string key, bool has) => new("PS2BBL", "ps2bbl", path, has, key, string.Empty, false);

    private static BayEntryPlan Plan(BayEntryState state, string why = "", params BayEntrySpot[] spots) => new(state, spots, why);

    private static AppsScene Scene(BayEntryPlan entry, params PsApp[] apps) => new(apps, OnDisk, entry, "0.12.0");

    private static AppRowView Row(AppsScene scene, string folder) => AppsPage.Rows(scene).Single(row => row.App?.Folder == folder);

    private static Dictionary<string, AppReleaseList> Lists(params AppReleaseList[] lists) =>
        lists.ToDictionary(list => list.Repository, StringComparer.OrdinalIgnoreCase);

    // A release with the app's own file, whose SHA-256 is made of one letter; NHDDL's zip tells none for its ELF.
    private static ListedRelease Build(KnownApp app, string tag, string day, char sha, bool test = false)
    {
        var published = DateTimeOffset.Parse(day + "T12:00:00Z", CultureInfo.InvariantCulture);
        var version = AppVersions.ReleaseVersion(tag, published);
        return new ListedRelease(tag, version, published, test, new Uri("https://github.com/" + app.Repository + "/releases/tag/" + tag))
        {
            IsRolling = AppVersions.TagVersion(tag) is null,
            Usable = new AppRelease(app, version, published, new Loadout.Drives.LoaderAsset(app.AssetPattern.Replace("*", version, StringComparison.Ordinal), new Uri("https://github.com/x"), 1000, new string(sha, 64))),
        };
    }

    private static AppReleaseList WLaunchElfBuild(string day, char sha) =>
        new(KnownApps.WLaunchElf.Repository, [Build(KnownApps.WLaunchElf, "latest", day, sha, test: true)]);

    private static AppReleaseList NhddlReleases() =>
        new(KnownApps.Nhddl.Repository, [Build(KnownApps.Nhddl, "v1.2.2", "2026-04-05", 'n'), Build(KnownApps.Nhddl, "v1.2.0", "2025-11-13", 'm')]);

    private static PsApp Nhddl(string folder, string title, string version, FollowMode? mode = null) =>
        App(folder, title, "nhddl.elf", KnownApps.Nhddl, AppKnownBy.Hash, version) with
        {
            Follow = mode is null ? null : new AppFollowRecord("pcm720/nhddl", mode, "v" + version, DateTimeOffset.UnixEpoch, "nhddl-v" + version + ".zip", "nhddl.elf", 1000, new string('a', 64)) { AppId = "nhddl" },
        };

    [Fact]
    public void LatestShowsANewerBuildWithItsWhatsNewLinkAndAnUpToDateOneMuted()
    {
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf()) with { CheckForUpdates = true, Releases = Lists(WLaunchElfBuild("2026-11-26", 'b')) };

        var newer = Row(scene, "wLaunchELF");

        Assert.Equal(("Build of 26 Nov 2026", false), (newer.Latest, newer.LatestMuted));
        Assert.Equal(new Uri("https://github.com/ps2homebrew/wLaunchELF/commits?since=2026-11-20"), newer.LatestLink);
        Assert.Equal(newer.LatestLink, newer.NotesUrl);
        // wLaunchELF publishes only its rolling build: no choice of version, so nothing says how it follows.
        Assert.Equal(string.Empty, newer.FollowText);
        Assert.False(newer.CanChangeVersion);

        // Published again with the same SHA-256: up to date, whatever the date says.
        var upToDate = Row(scene with { Releases = Lists(WLaunchElfBuild("2026-11-27", 'a')) }, "wLaunchELF");
        Assert.Equal(("Up to date", true), (upToDate.Latest, upToDate.LatestMuted));
        Assert.Null(upToDate.LatestLink);
        Assert.Equal(new Uri("https://github.com/ps2homebrew/wLaunchELF/commits"), upToDate.NotesUrl);
        Assert.False(upToDate.UpdateChip);
    }

    [Fact]
    public void LatestSaysWhenGitHubWasntAskedIsBeingAskedOrCouldntBeRead()
    {
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf());

        var off = Row(scene, "wLaunchELF");
        Assert.Equal(("Not checked", true), (off.Latest, off.LatestMuted));
        Assert.Equal("Settings' update check is off, so Loadout doesn't ask GitHub by itself. Update… asks it.", off.LatestTip);
        Assert.Equal(new Uri("https://github.com/ps2homebrew/wLaunchELF/commits"), off.NotesUrl);

        var checking = Row(scene with { CheckForUpdates = true, Checking = new HashSet<string> { KnownApps.WLaunchElf.Repository } }, "wLaunchELF");
        Assert.Equal(("Checking…", true), (checking.Latest, checking.LatestMuted));

        var failed = Row(scene with { CheckForUpdates = true, CouldntCheck = new Dictionary<string, string> { [KnownApps.WLaunchElf.Repository] = "GitHub can't be reached." } }, "wLaunchELF");
        Assert.Equal(("Couldn't check", true), (failed.Latest, failed.LatestMuted));
        Assert.Equal("wLaunchELF's latest release couldn't be read on GitHub: GitHub can't be reached.", failed.LatestTip);
    }

    [Fact]
    public void AKeptCopyShowsANewerReleaseWithItsLinkButNoChipAndHasVersionsInsteadOfUpdate()
    {
        var kept = Nhddl("NHDDL-1.2.0", "NHDDL 1.2.0", "1.2.0", FollowMode.Keep("v1.2.0"));
        var stable = Nhddl("NHDDL", "NHDDL", "1.2.2");
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), stable, kept) with { CheckForUpdates = true, Releases = Lists(NhddlReleases()) };

        var keptRow = Row(scene, "NHDDL-1.2.0");
        Assert.Equal(("1.2.2", false), (keptRow.Latest, keptRow.LatestMuted));
        Assert.Equal(new Uri("https://github.com/pcm720/nhddl/releases"), keptRow.LatestLink);
        Assert.False(keptRow.UpdateChip);
        Assert.False(keptRow.CanUpdate);
        Assert.True(keptRow.CanChangeVersion);
        Assert.Equal("Stays on 1.2.0.", keptRow.FollowText);
        Assert.Equal("Stays on 1.2.0. A newer release is out: 1.2.2.", keptRow.Details);

        var stableRow = Row(scene, "NHDDL");
        Assert.Equal(("Up to date", true), (stableRow.Latest, stableRow.LatestMuted));
        Assert.Equal(new Uri("https://github.com/pcm720/nhddl/releases"), stableRow.NotesUrl);
        Assert.Equal("Follows stable releases. Start it from OPL's Apps tab.", stableRow.Details);
        Assert.True(stableRow.CanChangeVersion);

        // Two copies of one app are told apart by their titles.
        Assert.Equal("Remove NHDDL 1.2.0 from the PS2?", AppsPage.Remove(kept, scene.Apps, Deleted).Title);
        Assert.Equal("NHDDL", AppsPage.AppName(stable, [Bay(), stable]));
    }

    [Fact]
    public void OplOneOneIsUpToDateWithoutAskingGitHubWhileNoNewerStableOplIsOut()
    {
        var opl11 = App("OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Hash, "1.1.0") with { Sha256 = KnownApps.Opl11.Pinned!.ElfSha256 };
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), opl11);

        var row = Row(scene, "OPL-1.1");
        Assert.Equal(("Up to date", true), (row.Latest, row.LatestMuted));
        Assert.Equal("Stays on 1.1.0.", row.FollowText);
        Assert.Equal(new Uri("https://github.com/ps2homebrew/Open-PS2-Loader/releases"), row.NotesUrl);
        Assert.False(row.CanUpdate);

        var withList = Row(scene with { CheckForUpdates = true, Releases = Lists(AppVersionsTests.Opl()) }, "OPL-1.1");
        Assert.Equal(("Up to date", true), (withList.Latest, withList.LatestMuted));
        Assert.Null(withList.LatestLink);
    }

    [Fact]
    public void AnOplWhoseVersionIsntKnownShowsTheLatestBuildWithoutALinkOrChip()
    {
        var opl = App("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null);
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), opl) with { CheckForUpdates = true, Releases = Lists(AppVersionsTests.Opl()) };

        var row = Row(scene, "OPL");

        // The latest build named like the Version column, by the number its files carry (U5).
        Assert.Equal(("1.2 beta 2271 · 26 Nov 2026", false), (row.Latest, row.LatestMuted));
        Assert.Null(row.LatestLink);
        Assert.False(row.UpdateChip);
        Assert.Equal(new Uri("https://github.com/ps2homebrew/Open-PS2-Loader/commits"), row.NotesUrl);
        // Known only by its name: Loadout can't say how it follows, only what Update… puts in its place.
        Assert.Equal(string.Empty, row.FollowText);
        Assert.StartsWith("Its version isn't known. Update… puts OPL 1.2 beta, built 26 Nov 2026, in its place.", row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAppLoadoutDoesntKnowOrOneRemovedHasNoLatestAndNoLink()
    {
        var sms = App("SMS", "SMS", "SMS.ELF", null, AppKnownBy.NotKnown, null);
        var removed = App("Old", "Old", "OLD.ELF", null, AppKnownBy.NotKnown, null, backup: 3000, removed: true);
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), sms, removed) with { CheckForUpdates = true };

        foreach (var row in new[] { Row(scene, "SMS"), Row(scene, "Old") })
        {
            Assert.Equal(("—", true), (row.Latest, row.LatestMuted));
            Assert.Null(row.LatestLink);
            Assert.Null(row.NotesUrl);
            Assert.False(row.CanChangeVersion);
        }

        Assert.Equal("Loadout has no release of it to follow.", Row(scene, "SMS").LatestTip);
    }

    [Fact]
    public void LoadoutBaysLatestIsThisLoadoutsAndAnOlderOneCanBeUpdatedFromItsRow()
    {
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay()) with { OwnBayVersion = "0.12.0", ChangelogUrl = "https://github.com/x/y/blob/main/CHANGELOG.md" };

        var same = AppsPage.Rows(scene)[0];
        Assert.Equal(("Up to date", true), (same.Latest, same.LatestMuted));
        Assert.Equal(new Uri("https://github.com/x/y/blob/main/CHANGELOG.md"), same.NotesUrl);
        Assert.False(same.OffersBayUpdate);

        var older = AppsPage.Rows(scene with { OwnBayVersion = "0.12.0-dev.48", BayVersion = "0.12.0-dev.47" })[0];
        Assert.Equal(("0.12.0-dev.48", false), (older.Latest, older.LatestMuted));
        Assert.Null(older.LatestLink);
        Assert.True(older.OffersBayUpdate);
        Assert.EndsWith(" This Loadout comes with Loadout Bay 0.12.0-dev.48.", older.Details, StringComparison.Ordinal);
    }

    // The new one runs from memory, as there was no room to save it: the row goes by the file on the PS2's hard disk, and offers to save it, before a menu's entry.
    [Theory]
    [InlineData(BayEntryState.CantAdd)]
    [InlineData(BayEntryState.CanAdd)]
    [InlineData(BayEntryState.InMenu)]
    public void AnOlderLoadoutBaySavedThanTheOneRunningIsSaidWithTheWayToSaveIt(BayEntryState state)
    {
        var plan = state == BayEntryState.CantAdd ? Plan(state) : Plan(state, "", Menu("FreeMcBoot", Card, state == BayEntryState.InMenu));
        var scene = Scene(plan, Bay() with { Version = "0.11.2" }) with { OwnBayVersion = "0.12.0", BayVersion = "0.12.0" };

        var row = AppsPage.Rows(scene)[0];

        Assert.Equal(("0.11.2", "0.12.0", false, "Loadout Bay · 0.11.2 · 0.9 MB"), (row.Version, row.Latest, row.LatestMuted, row.Header));

        // Nothing beside it that isn't so of this one, as that Loadout keeps it up to date, nor another button's advice.
        Assert.Equal("0.12.0 runs now; 0.11.2 is saved on the PS2's hard disk. Save the new one there, so the PS2 starts it from then on.", row.Details);
        Assert.Equal((AppBayAction.PutOnHardDisk, "Save it on the PS2…", string.Empty, false), (row.BayAction, row.BayActionLabel, row.BayActionWhyNot, row.OffersBayUpdate));
        var question = AppsPage.PutOnHardDisk(scene, "0.12.0");
        Assert.Equal(("Save Loadout Bay 0.12.0 on the PS2?", "Save it", false), (question.Title, question.Confirm, question.Warn));
        Assert.Equal("It replaces 0.11.2 on the PS2's hard disk, so the PS2 starts 0.12.0 from then on.", question.Body);

        // While OPL's partition isn't known, it waits as the other changes do.
        Assert.Equal("Why.", AppsPage.Rows(scene with { OplWaits = "Why." })[0].BayActionWhyNot);

        // The same version saved: nothing to say, and the menu's entry again.
        var saved = AppsPage.Rows(scene with { Apps = [Bay() with { Version = "0.12.0" }] })[0];
        Assert.Equal(("0.12.0", "Up to date", true), (saved.Version, saved.Latest, saved.LatestMuted));
        Assert.DoesNotContain("runs now", saved.Details, StringComparison.Ordinal);
        Assert.Equal(state == BayEntryState.CanAdd ? AppBayAction.AddEntry : AppBayAction.None, saved.BayAction);

        // The older one runs, from a USB stick, beside a new one saved: an update is still offered for the one that runs.
        var older = AppsPage.Rows(scene with { BayVersion = "0.11.2", Apps = [Bay() with { Version = "0.12.0" }] })[0];
        Assert.Equal(("0.12.0", "Up to date", true), (older.Version, older.Latest, older.OffersBayUpdate));
        Assert.StartsWith("0.11.2 runs now; 0.12.0 is saved on the PS2's hard disk. ", older.Details, StringComparison.Ordinal);

        // One newer than this Loadout's own, as another PC's Loadout saved it, is never offered to be replaced.
        foreach (var version in new[] { "0.12.1", "0.13.0-dev.1" })
        {
            var newer = scene with { Apps = [Bay() with { Version = version }] };
            var there = AppsPage.Rows(newer)[0];
            Assert.Equal((false, version, "Up to date", false), (newer.BayIsUnsaved, there.Version, there.Latest, there.OffersBayUpdate));
            Assert.NotEqual(AppBayAction.PutOnHardDisk, there.BayAction);
            Assert.StartsWith("0.12.0 runs now; " + version + " is saved on the PS2's hard disk. ", there.Details, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ACopyALauncherStartsIsReplacedInPlaceOnlyWhereAnUpdateCouldBe()
    {
        var opl = LaunchersOpl(new AppLauncher("fmcb", Card, true));
        const string why = "FreeMcBoot is set up on memory card 1 for several PS2 models, so Loadout doesn't change the start-up menu on it.";

        Assert.Equal(string.Empty, AppsPage.WhyNotInPlace(Scene(Plan(BayEntryState.CanAdd, "", Menu("FreeMcBoot", Card, false)), Bay(), opl), opl));
        Assert.Equal(
            "Loadout doesn't replace it: if a new one didn't start, Loadout Bay couldn't be started to put the old one back. " + why,
            AppsPage.WhyNotInPlace(Scene(Plan(BayEntryState.CantAdd, why), Bay(), opl), opl));
        Assert.Equal(string.Empty, AppsPage.WhyNotInPlace(Scene(Plan(BayEntryState.CantAdd, why), Bay(), WLaunchElf()), WLaunchElf()));
    }

    [Fact]
    public void ChangingOnlyHowACopyFollowsSaysSoAndThatTheAppIsAsItWas()
    {
        var nhddl = AppVersionsTests.Nhddl();
        var opl = AppVersionsTests.Opl();

        Assert.Equal(
            ("NHDDL 1.2.0 follows stable releases now", "Only how Loadout follows it changed; the app on the PS2 is as it was. Update… offers newer releases."),
            AppsPage.Saved("NHDDL 1.2.0", FollowMode.Stable, nhddl.ForTag("v1.2.2")!));
        Assert.Equal(
            ("NHDDL stays on 1.2.2 now", "Only how Loadout follows it changed; the app on the PS2 is as it was. Versions… changes it."),
            AppsPage.Saved("NHDDL", FollowMode.Keep("v1.2.2"), nhddl.ForTag("v1.2.2")!));
        Assert.Equal("OPL stays on the build of 26 Nov 2026 now", AppsPage.Saved("OPL", FollowMode.Keep("latest"), opl.ForTag("latest")!).Headline);
        Assert.Equal("OPL follows every new build now", AppsPage.Saved("OPL", FollowMode.Every, opl.ForTag("latest")!).Headline);
    }

    [Fact]
    public void MoreAppsHidesAnAppOnlyWhileACopyFollowsItTheRowsWay()
    {
        static IEnumerable<string> Shown(params PsApp[] apps) => AppsPage.Available(Scene(Plan(BayEntryState.CantAdd), [Bay(), .. apps])).Select(app => app.Id);

        Assert.DoesNotContain("nhddl", Shown(Nhddl("NHDDL", "NHDDL", "1.2.2")));
        Assert.Contains("nhddl", Shown(Nhddl("NHDDL-1.2.0", "NHDDL 1.2.0", "1.2.0", FollowMode.Keep("v1.2.0"))));
        var everyOpl11 = App("OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Hash, "1.1.0") with
        {
            Follow = new AppFollowRecord(KnownApps.Opl11.Repository, FollowMode.Every, "v1.1.0", DateTimeOffset.UnixEpoch, "OPNPS2LD-v1.1.0.7z", "OPNPS2LD.ELF", 1, new string('a', 64)),
        };
        Assert.Equal(["wlaunchelf", "nhddl", "opl-1.1"], Shown(everyOpl11));
    }

    [Fact]
    public void VersionsAreShownAsTheyAreKnown()
    {
        Assert.Equal("Build of 20 Nov 2026", AppsPage.VersionText(WLaunchElf()));
        Assert.Equal("1.2 beta · 26 Nov 2026", AppsPage.VersionText(App("O", "OPL", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.Hash, "2026-11-26")));
        Assert.Equal("1.1.0", AppsPage.VersionText(App("O", "OPL", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Hash, "1.1.0")));
        Assert.Equal("1.2.2", AppsPage.VersionText(App("N", "NHDDL", "nhddl.elf", KnownApps.Nhddl, AppKnownBy.Hash, "1.2.2")));
        Assert.Equal("Not known", AppsPage.VersionText(WLaunchElf(version: null)));
        Assert.Equal("Not known", AppsPage.VersionText(App("SMS", "SMS", "BOOT.ELF", null, AppKnownBy.NotKnown, null)));
        Assert.Equal("Removed", AppsPage.VersionText(App("SMS", "SMS", "SMS.ELF", null, AppKnownBy.NotKnown, null, backup: 3000, removed: true)));
    }

    [Fact]
    public void WhatAnUpdatePutsOnThePs2IsNamedPlainly()
    {
        Assert.Equal("OPL 1.2 beta, built 26 Nov 2026", AppsPage.Target(KnownApps.Opl12Beta, "2026-11-26"));
        Assert.Equal("OPL 1.2 beta, the newest build", AppsPage.Target(KnownApps.Opl12Beta, null));
        Assert.Equal("wLaunchELF, build of 26 Nov 2026", AppsPage.Target(KnownApps.WLaunchElf, "2026-11-26"));
        Assert.Equal("OPL 1.1", AppsPage.Target(KnownApps.Opl11, "1.1.0"));
        Assert.Equal("NHDDL 1.2.2", AppsPage.Target(KnownApps.Nhddl, "1.2.2"));
    }

    [Fact]
    public void WithTheCheckOnANewerVersionGetsTheUpdateChipAndAnUpToDateAppNoUpdate()
    {
        var app = WLaunchElf(backup: 499_812);
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), app) with
        {
            CheckForUpdates = true,
            Releases = Lists(WLaunchElfBuild("2026-11-26", 'b')),
        };

        var row = Row(scene, "wLaunchELF");

        Assert.True(row.UpdateChip);
        Assert.True(row.CanUpdate);
        Assert.True(row.CanRestore);
        Assert.True(row.CanRemove);
        Assert.Equal(string.Empty, row.Chip);
        Assert.Equal("wLaunchELF · build of 20 Nov 2026 · 0.5 MB", row.Header);
        Assert.Equal("A newer build is out: 26 Nov 2026. The previous version is kept (0.5 MB).", row.Details);

        var upToDate = Row(scene with { Releases = Lists(WLaunchElfBuild("2026-11-20", 'a')) }, "wLaunchELF");
        Assert.False(upToDate.CanUpdate);
        Assert.False(upToDate.UpdateChip);
    }

    [Fact]
    public void WithTheCheckOffThereIsNoChipButUpdateAsksGitHubWhenPressed()
    {
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf());

        var row = Row(scene, "wLaunchELF");

        Assert.False(row.UpdateChip);
        Assert.True(row.CanUpdate);
        Assert.False(row.UpdateIsPrimary);
        Assert.Equal("Asks GitHub for a newer wLaunchELF. Loadout doesn't ask by itself while Settings' update check is off.", row.UpdateTip);
        Assert.Equal("Start it from OPL's Apps tab.", row.Details);
    }

    [Fact]
    public void WhatAPressOfUpdateFoundSettlesItForTheRunAndOnlyANewerVersionMakesUpdateThePrimaryButton()
    {
        var newer = Row(Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf()) with
        {
            Releases = Lists(WLaunchElfBuild("2026-11-26", 'b')),
        }, "wLaunchELF");
        Assert.True(newer.CanUpdate);
        Assert.True(newer.UpdateIsPrimary);
        Assert.False(newer.UpdateChip);
        Assert.Equal("A newer build is out: 26 Nov 2026.", newer.Details);

        var upToDate = Row(Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf()) with
        {
            Releases = Lists(WLaunchElfBuild("2026-11-20", 'a')),
        }, "wLaunchELF");
        Assert.False(upToDate.CanUpdate);

        var unknown = Row(Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf(version: null)), "wLaunchELF");
        Assert.True(unknown.CanUpdate);
        Assert.False(unknown.UpdateIsPrimary);
    }

    [Fact]
    public void TwoOplsAreToldApartByTheirTitlesWhereATextPointsAtOne()
    {
        var launchers = LaunchersOpl(new AppLauncher("fmcb", Card, true), backup: 1_300_000);
        var stable = App("OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Hash, "1.1.0", backup: 1_300_000);
        PsApp[] both = [Bay(), launchers, stable];

        Assert.Equal("OPL", AppsPage.AppName(launchers, [Bay(), launchers]));
        Assert.Equal("Open PS2 Loader", AppsPage.AppName(launchers, both));
        Assert.Equal("Remove OPL 1.1 from the PS2?", AppsPage.Remove(stable, both, Deleted).Title);
        Assert.Equal("Restore the previous Open PS2 Loader?", AppsPage.Restore(Scene(Plan(BayEntryState.CantAdd), both), launchers).Title);
        var plan = AppInstaller.Plan(both, BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=1300000\n"), KnownApps.Nhddl, "NHDDL", 1_100_000, false);
        // The launcher's OPL's previous version is never offered; OPL 1.1's is, by its title.
        Assert.Equal(["OPL 1.1: previous version · 1.2 MB"], AppsPage.MakeRoom("NHDDL", plan, both).Items);
    }

    [Fact]
    public void SizesFromTenMbUpAreWholeMbUnlessTwoSaidTogetherWouldReadTheSame()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try
        {
            Assert.Equal(["0.1 MB", "0.1 MB", "9.9 MB", "64 MB", "812 MB", "1.0 GB"], new long[] { 1, 100_000, 10_380_000, 67_108_864, 851_863_142, 1_073_741_824 }.Select(AppsPage.Size));
            // "It needs 59 MB; OPL's partition has 59 MB free" would say nothing: such a pair keeps its tenths.
            Assert.Equal(("59.4 MB", "59.2 MB"), AppsPage.Sizes(62_285_414, 62_075_699));
            Assert.Equal(("60 MB", "59 MB"), AppsPage.Sizes(62_914_560, 61_865_984));
            Assert.Equal(("0.4 MB", "59 MB"), AppsPage.Sizes(419_430, 61_865_984));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void AnAppsNameIsCheckedAgainstTheAppsOnThePs2WhileItIsTyped()
    {
        var sms = App("SMS", "SMS", "BOOT.ELF", null, AppKnownBy.NotKnown, null);
        var started = App("Started", "Started", "BOOT.ELF", null, AppKnownBy.NotKnown, null, launchers: [new AppLauncher("fmcb", FreeHdb, true)]);
        PsApp[] apps = [Bay(), sms, started];

        Assert.Equal((string.Empty, false, true, (string?)null), AppsPage.NameCheck(apps, "Media Player"));
        Assert.Equal(("An app named SMS is on the PS2 already. Adding replaces it; Restore previous version on its row brings it back.", true, true, "Replace"), AppsPage.NameCheck(apps, "sms"));
        Assert.Equal(("Loadout Bay uses this name. Choose another.", true, false, (string?)null), AppsPage.NameCheck(apps, "Loadout Bay"));
        Assert.Equal(("Your PS2 starts an app with this name from a menu. Choose another.", true, false, (string?)null), AppsPage.NameCheck(apps, "Started"));
        Assert.False(AppsPage.NameCheck(apps, "  ").CanConfirm);
    }

    [Fact]
    public void AnAppWhoseVersionIsntKnownOffersUpdateWithoutAChipAndOpl11KnownByItsHashNever()
    {
        var byFolder = App("OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Folder, null);
        var byHash = App("OPL-1.1b", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Hash, "1.1.0");
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), byFolder, byHash) with { CheckForUpdates = true };

        var folder = Row(scene, "OPL-1.1");
        Assert.True(folder.CanUpdate);
        Assert.False(folder.UpdateChip);
        Assert.Equal("Its version isn't known. Update… puts OPL 1.1 in its place.", folder.Details);
        Assert.Equal("OPL 1.1 · version not known · 0.5 MB", folder.Header);

        var hash = Row(scene, "OPL-1.1b");
        Assert.False(hash.CanUpdate);
        Assert.Equal("1.1.0", hash.Version);
    }

    [Fact]
    public void AnOplWhoseFileTellsItsBuildIsComparedWithTheLatestBuildByItsNumber()
    {
        var opl = App("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null);
        var told = AppVersionsTests.Opl();
        var latest = told.Releases[0];
        AppRowView On(OplElfFacts facts, AppReleaseList? releases = null, string? sha = null) =>
            Row(Scene(Plan(BayEntryState.CantAdd), Bay(), opl with { ElfFacts = facts, Sha256 = sha ?? opl.Sha256 }) with { CheckForUpdates = true, Releases = Lists(releases ?? told) }, "OPL");
        const string CantTell = "Loadout can't tell whether it's the newest. Update… puts OPL 1.2 beta";
        var build = new OplElfFacts("v1.2.0-Beta-2271-b3a2199", true, true);

        // The latest build's own file, as GitHub tells its SHA-256: up to date, and nothing to update.
        var same = On(build, sha: latest.ElfSha256);
        Assert.Equal(("1.2 beta 2271", "Up to date", true), (same.Version, same.Latest, same.LatestMuted));
        Assert.False(same.CanUpdate);
        Assert.DoesNotContain("can't tell", same.Details, StringComparison.Ordinal);

        // The same version text in another file (another variant, or a build of its own): not the latest's file, so not
        // up to date; Loadout can't tell more, and Update… stays.
        var other = On(build);
        Assert.Equal(("1.2 beta 2271 · 26 Nov 2026", false), (other.Latest, other.LatestMuted));
        Assert.True(other.CanUpdate);
        Assert.StartsWith(CantTell, other.Details, StringComparison.Ordinal);

        // A latest build whose ELF's SHA-256 isn't told: the whole version text decides, number and commit alike.
        var untold = told with { Releases = [latest with { Usable = latest.Usable! with { Asset = latest.Usable.Asset with { Sha256 = null } } }, .. told.Releases.Skip(1)] };
        var sameText = On(build, untold);
        Assert.Equal(("Up to date", true, false), (sameText.Latest, sameText.LatestMuted, sameText.CanUpdate));
        var otherCommit = On(new OplElfFacts("v1.2.0-Beta-2271-0123abc", true, true), untold);
        Assert.Equal(("1.2 beta 2271 · 26 Nov 2026", false, true), (otherCommit.Latest, otherCommit.LatestMuted, otherCommit.CanUpdate));
        Assert.StartsWith(CantTell, otherCommit.Details, StringComparison.Ordinal);

        // An older build: the latest is newer, and Loadout says so.
        var older = On(new OplElfFacts("v1.2.0-Beta-2169-5a3ef8a", false, true));
        Assert.Equal(("1.2 beta 2271 · 26 Nov 2026", false), (older.Latest, older.LatestMuted));
        Assert.True(older.CanUpdate);
        Assert.StartsWith("A newer build is out: 1.2 beta 2271 · 26 Nov 2026. Update… puts OPL 1.2 beta", older.Details, StringComparison.Ordinal);

        // Without a number to compare, as before.
        var unknown = Row(Scene(Plan(BayEntryState.CantAdd), Bay(), opl) with { CheckForUpdates = true, Releases = Lists(AppVersionsTests.Opl()) }, "OPL");
        Assert.StartsWith("Its version isn't known. Update… puts", unknown.Details, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOplWhoseFileTellsItsVersionShowsItThoughLoadoutDidntDownloadIt()
    {
        var facts = new OplElfFacts("v1.2.0-Beta-2169-5a3ef8a", false, true);
        var byName = App("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null) with { ElfFacts = facts };
        Assert.Equal("1.2 beta 2169", AppsPage.VersionText(byName));
        Assert.Equal("1.1.0", AppsPage.VersionText(App("OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Folder, null) with { ElfFacts = new OplElfFacts("v1.1.0", false, false) }));

        // One Loadout downloaded keeps its build's day beside it; a daily build's or a fork's version isn't one Loadout knows.
        var downloaded = App("O", "OPL", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.Hash, "2026-11-26") with { ElfFacts = new OplElfFacts("v1.2.0-Beta-2271-b3a2199", true, true) };
        Assert.Equal("1.2 beta 2271 · 26 Nov 2026", AppsPage.VersionText(downloaded));
        Assert.Equal("Not known", AppsPage.VersionText(byName with { ElfFacts = new OplElfFacts("v1.2.0-Beta-DB-2203-aa531a8", false, false) }));

        var row = Row(Scene(Plan(BayEntryState.CantAdd), Bay(), byName) with { CheckForUpdates = true }, "OPL");
        Assert.True(row.CanUpdate);
        Assert.False(row.UpdateChip);
        Assert.Equal("1.2 beta 2169", row.Version);
        Assert.Equal("Open PS2 Loader · 1.2 beta 2169 · 0.5 MB", row.Header);
        Assert.StartsWith("Loadout can't tell whether it's the newest. Update… puts OPL 1.2 beta", row.Details, StringComparison.Ordinal);

        var question = AppsPage.UpdateApp(byName, [byName], KnownApps.Opl12Beta, "2026-11-26", "OPL 1.2 beta, built 26 Nov 2026");
        Assert.Equal(
            "The PS2 has OPL 1.2 beta 2169; this puts OPL 1.2 beta, built 26 Nov 2026, in its place. The current one is kept, so Restore previous version puts it back.",
            question.Body);
    }

    [Fact]
    public void AnAppFromAFileCanBeRemovedButNotUpdated()
    {
        var row = Row(Scene(Plan(BayEntryState.CantAdd), Bay(), App("SMS", "SMS", "BOOT.ELF", null, AppKnownBy.NotKnown, null, 1_468_006)), "SMS");

        Assert.False(row.CanUpdate);
        Assert.True(row.CanRemove);
        Assert.False(row.CanRestore);
        Assert.Equal("Not known", row.Version);
        Assert.Equal("1.4 MB", row.Size);
    }

    [Fact]
    public void ARemovedAppShowsTheRoomItsBackupTakesAndCanBeRestored()
    {
        var row = Row(Scene(Plan(BayEntryState.CantAdd), Bay(), App("SMS", "SMS", "SMS.ELF", null, AppKnownBy.NotKnown, null, backup: 2_202_009, removed: true)), "SMS");

        Assert.Equal("Removed", row.Version);
        Assert.Equal("2.1 MB", row.Size);
        Assert.Equal("It's no longer in OPL's Apps tab. Its previous version is still on the PS2 (2.1 MB).", row.Details);
        Assert.True(row.CanRestore);
        Assert.True(row.CanRemove);
        Assert.False(row.CanUpdate);
        Assert.Equal(string.Empty, row.Chip);
    }

    [Fact]
    public void TheOplALauncherStartsCanBeUpdatedWhileLoadoutBaysItemCanBeAddedAndIsNeverRemoved()
    {
        var opl = LaunchersOpl(new AppLauncher("fmcb", Card, true), backup: 1_300_000);
        var scene = Scene(Plan(BayEntryState.CanAdd, "", Menu("FreeMcBoot", Card, false)), Bay(), opl);

        var row = Row(scene, "OPL");

        Assert.Equal("IN FREEMCBOOT'S MENU", row.Chip);
        Assert.False(row.ChipMuted);
        Assert.True(row.CanUpdate);
        Assert.False(row.CanRemove);
        Assert.True(row.CanRestore);
        Assert.Equal(
            "FreeMcBoot starts this OPL from its menu. Its version isn't known. Update… puts OPL 1.2 beta, the newest build, in its place. The previous version is kept (1.2 MB).",
            row.Details);
    }

    [Fact]
    public void WhenNoItemCanBeAddedTheLaunchersOplIsNotUpdatedAndThePanelSaysWhy()
    {
        const string why = "FreeMcBoot is set up on memory card 1 for several PS2 models, so Loadout doesn't change the start-up menu on it.";
        var opl = LaunchersOpl(new AppLauncher("fmcb", Card, true), backup: 1_300_000);
        var scene = Scene(Plan(BayEntryState.CantAdd, why), Bay(), opl) with
        {
            CheckForUpdates = true,
            Releases = Lists(new AppReleaseList(KnownApps.Opl12Beta.Repository, [Build(KnownApps.Opl12Beta, "latest", "2026-11-26", 'b', test: true)])),
        };

        var row = Row(scene, "OPL");

        Assert.False(row.CanUpdate);
        Assert.False(row.UpdateChip);
        Assert.False(row.CanRemove);
        Assert.True(row.CanRestore);
        Assert.Equal(
            "FreeMcBoot starts this OPL from its menu. Loadout doesn't update it: if a new one didn't start, Loadout Bay couldn't be started to put the old one back. "
            + why + " The previous version is kept (1.2 MB).",
            row.Details);
    }

    [Fact]
    public void AnElfWhoseNameLoadoutBayCantWriteIsNotUpdated()
    {
        var app = App("LONG", "Long", new string('X', 60) + ".ELF", KnownApps.Opl12Beta, AppKnownBy.Folder, null, launchers: [new AppLauncher("fmcb", FreeHdb, true)]);

        var row = Row(Scene(Plan(BayEntryState.InMenu, "", Menu("Free HDBoot", FreeHdb, true)), Bay(), app), "LONG");

        Assert.False(row.CanUpdate);
        Assert.Equal("Free HDBoot starts this OPL from its menu. Loadout doesn't update it: its file's name is longer than Loadout Bay can write.", row.Details);
    }

    [Fact]
    public void LaunchersAreNamedOnTheirChipsAndAGuessBetweenTwoSaysSo()
    {
        var bbl = LaunchersOpl(new AppLauncher("ps2bbl", "mc0:/SYS-CONF/PS2BBL.INI", true));
        Assert.Equal("STARTED BY PS2BBL", Row(Scene(Plan(BayEntryState.CantAdd), Bay(), bbl), "OPL").Chip);

        var guessed = App("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null,
            launchers: [new AppLauncher("fmcb", FreeHdb, true), new AppLauncher("ps2bbl", "mc0:/SYS-CONF/PS2BBL.INI", true)], guessed: true);
        var row = Row(Scene(Plan(BayEntryState.CantAdd), Bay(), guessed), "OPL");
        Assert.Equal("IN A START-UP MENU", row.Chip);
        Assert.StartsWith("Free HDBoot or PS2BBL starts this OPL.", row.Details, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadoutBayInALaunchersMenuShowsItsChipAndNoButtons()
    {
        var row = AppsPage.Rows(Scene(Plan(BayEntryState.InMenu, "", Menu("Free HDBoot", FreeHdb, true)), Bay()))[0];

        Assert.True(row.IsLoadoutBay);
        Assert.Equal("Loadout Bay", row.Title);
        Assert.Equal("0.12.0", row.Version);
        Assert.Equal("0.9 MB", row.Size);
        Assert.Equal("IN FREE HDBOOT'S MENU", row.Chip);
        Assert.Equal(
            "Loadout needs it to reach the PS2, so it stays. Loadout keeps it up to date when you connect. Free HDBoot's menu starts it too, so you can reach it even when OPL doesn't start.",
            row.Details);
        Assert.Equal(AppBayAction.None, row.BayAction);
        Assert.False(row.CanUpdate || row.CanRestore || row.CanRemove);

        var bbl = AppsPage.Rows(Scene(Plan(BayEntryState.InMenu, "", Ps2bbl("mc0:/SYS-CONF/PS2BBL.INI", "R2", true)), Bay()))[0];
        Assert.Equal("STARTED BY PS2BBL", bbl.Chip);
        Assert.EndsWith("PS2BBL starts it too when you hold R2 while the PS2 starts, so you can reach it even when OPL doesn't start.", bbl.Details, StringComparison.Ordinal);
    }

    // After a change of OPL's partition a menu left as it was starts the Loadout Bay in the other one: it says which.
    [Theory]
    [InlineData("+OPL", "+OPL2", "the one in +OPL, OPL's old partition")]
    [InlineData("+OPL2", "+OPL", "the one in +OPL2, which OPL used before")]
    public void AMenuThatStartsTheOtherLoadoutBaySaysWhich(string from, string opl, string named)
    {
        AppRowView RowOf(params BayEntrySpot[] spots) =>
            AppsPage.Rows(new AppsScene([Bay()], OnDisk with { OplPartition = opl }, Plan(BayEntryState.InMenu, "", spots), "0.12.0"))[0];

        var menu = RowOf(Menu("Free HDBoot", FreeHdb, true) with { From = from });
        Assert.Equal(("IN FREE HDBOOT'S MENU", AppBayAction.None), (menu.Chip, menu.BayAction));
        Assert.EndsWith("when you connect. Free HDBoot's menu starts " + named + ", so you can reach it even when OPL doesn't start.", menu.Details, StringComparison.Ordinal);

        var bbl = RowOf(Ps2bbl("mc0:/SYS-CONF/PS2BBL.INI", "R2", true) with { From = from });
        Assert.EndsWith("PS2BBL starts " + named + ", when you hold R2 while the PS2 starts, so you can reach it even when OPL doesn't start.", bbl.Details, StringComparison.Ordinal);

        // Two that don't start the same one: it is reached either way.
        var both = RowOf(Menu("Free HDBoot", FreeHdb, true) with { From = from }, Menu("FreeMcBoot", Card, true));
        Assert.EndsWith("Free HDBoot's and FreeMcBoot's menus start it too, so you can reach it even when OPL doesn't start.", both.Details, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadoutBayInNoMenuOffersToBeAdded()
    {
        var menu = AppsPage.Rows(Scene(Plan(BayEntryState.CanAdd, "", Menu("FreeMcBoot", Card, false)), Bay()))[0];
        Assert.Equal(string.Empty, menu.Chip);
        Assert.Equal(AppBayAction.AddEntry, menu.BayAction);
        Assert.Equal("Add to FreeMcBoot's menu…", menu.BayActionLabel);
        Assert.EndsWith("Add it to FreeMcBoot's menu to reach it even when OPL doesn't start.", menu.Details, StringComparison.Ordinal);

        var bbl = AppsPage.Rows(Scene(Plan(BayEntryState.CanAdd, "", Ps2bbl("hdd0:__sysconf/PS2BBL/CONFIG.INI", "L2", false)), Bay()))[0];
        Assert.Equal("Add to PS2BBL…", bbl.BayActionLabel);
        Assert.EndsWith("Let PS2BBL start it when you hold L2, to reach it even when OPL doesn't start.", bbl.Details, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bay=mass0:/loadout-bay.elf\n", "ONLY ON THE USB STICK", "Loadout Bay runs from the USB stick. Once it's on the hard disk, it starts from OPL's Apps tab without the stick, and Loadout keeps it up to date.", "Put on the hard disk…")]
    [InlineData("", "NOT ON THE HARD DISK", "Loadout Bay isn't on the hard disk. Once it is, it starts from OPL's Apps tab, and Loadout keeps it up to date.", "Put on the hard disk…")]
    [InlineData("bay=hdd0:__common/loadout-bay.elf\n", "NOT IN OPL'S APPS TAB", "Loadout Bay runs from another folder on the hard disk, which OPL's Apps tab doesn't list. Once it's in OPL's Apps tab, it starts from there, and Loadout keeps it up to date.", "Put in OPL's Apps tab…")]
    [InlineData("bay=mc0:/APPS/loadout-bay.elf\n", "ONLY ON A MEMORY CARD", "Loadout Bay runs from a memory card. Once it's on the hard disk, it starts from OPL's Apps tab, and Loadout keeps it up to date.", "Put on the hard disk…")]
    public void LoadoutBayThatIsntOnTheHardDiskOffersToBePutThere(string bayLine, string chip, string details, string label)
    {
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=4000000\n" + bayLine);
        var scene = new AppsScene([WLaunchElf()], info, Plan(BayEntryState.CanAdd, "", Menu("Free HDBoot", FreeHdb, false)), "0.12.0");

        var row = AppsPage.Rows(scene)[0];

        Assert.True(row.IsLoadoutBay);
        Assert.Null(row.App);
        Assert.Equal(chip, row.Chip);
        Assert.True(row.ChipMuted);
        Assert.Equal("—", row.Size);
        Assert.Equal(details, row.Details);
        Assert.Equal(AppBayAction.PutOnHardDisk, row.BayAction);
        Assert.Equal(label, row.BayActionLabel);
        Assert.Equal(1, AppsPage.Count(scene));
        Assert.Equal(string.Empty, row.BayActionWhyNot);
    }

    [Theory]
    [InlineData("bay=mass0:/loadout-bay.elf\n", "ONLY ON THE USB STICK", "Loadout Bay runs from the USB stick.", "Put on the hard disk…")]
    [InlineData("", "NOT ON THE HARD DISK", "Loadout Bay isn't on the hard disk.", "Put on the hard disk…")]
    [InlineData("bay=mc0:/APPS/loadout-bay.elf\n", "ONLY ON A MEMORY CARD", "Loadout Bay runs from a memory card.", "Put on the hard disk…")]
    public void WithoutOplsPartitionThePageSaysAppsNeedTheHardDiskAndOffersNothingThatCanOnlyFail(string bayLine, string chip, string runs, string label)
    {
        // A slim, or a hard disk without OPL's partition: Loadout Bay reports none, and OPL's free space reads 0.
        var slim = new AppsScene([], BayConsoleInfo.Parse("opl_partition=\nopl_free=0\n" + bayLine), Plan(BayEntryState.CantAdd), "0.12.0-dev.101");
        Assert.False(slim.HasOplPartition);

        // The summary and the status after the read say so, with no free space and no "Add one below".
        Assert.Equal("NO HARD DISK FOR APPS", AppsPage.Summary(slim));
        Assert.Equal(
            ("No hard disk for apps", "Apps go into OPL's Apps tab on the PS2's hard disk, and Loadout Bay doesn't see a hard disk with OPL's partition · Loadout Bay 0.12.0-dev.101", false),
            AppsPage.ReadStatus(slim));

        // Install and Add an app are off, with that reason; MORE APPS still lists what there is.
        Assert.Equal("Apps go into OPL's Apps tab on the PS2's hard disk, and Loadout Bay doesn't see a hard disk with OPL's partition.", AppsPage.CantInstall(slim));
        Assert.Equal(["wlaunchelf", "nhddl", "opl-1.1", "opl-1.2-beta"], AppsPage.Available(slim).Select(app => app.Id));

        // Loadout Bay's row keeps its button, off, with why; and putting it there is refused before any question, never
        // with "Remove an app you don't use".
        var row = Assert.Single(AppsPage.Rows(slim));
        Assert.Equal((chip, label, AppBayAction.PutOnHardDisk), (row.Chip, row.BayActionLabel, row.BayAction));
        Assert.Equal("Loadout Bay doesn't see a hard disk with OPL's partition.", row.BayActionWhyNot);
        Assert.Equal(runs + " It can't go into OPL's Apps tab: Loadout Bay doesn't see a hard disk with OPL's partition.", row.Details);
        var refused = AppsPage.PutBayRefusal(slim);
        Assert.Equal(("Loadout Bay wasn't put on the hard disk", "Loadout Bay doesn't see a hard disk with OPL's partition."), refused);
        Assert.DoesNotContain("Remove an app", refused!.Value.Detail, StringComparison.Ordinal);

        // With OPL's partition, as before.
        var disk = Scene(Plan(BayEntryState.CantAdd), Bay());
        Assert.True(disk.HasOplPartition);
        Assert.Equal("1 APP · 3.8 MB FREE IN OPL'S PARTITION", AppsPage.Summary(disk));
        Assert.Equal(
            ("Only Loadout Bay is in OPL's Apps tab", "Add one below. Loadout Bay 0.12.0", true),
            AppsPage.ReadStatus(disk));
        Assert.Equal(
            ("Connected to the PS2", "Loadout Bay 0.12.0", true),
            AppsPage.ReadStatus(Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf())));
        Assert.Equal("2 APPS · 3.8 MB FREE IN OPL'S PARTITION", AppsPage.Summary(Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf())));
        Assert.Null(AppsPage.CantInstall(disk));
        Assert.Null(AppsPage.PutBayRefusal(disk));
    }

    [Fact]
    public void LoadoutBayThatCantBeAddedSaysWhyAndWithNoLauncherSaysNothingMore()
    {
        const string why = "FunTuna can't start programs from the hard disk, so its menu can't start Loadout Bay.";
        var row = AppsPage.Rows(Scene(Plan(BayEntryState.CantAdd, why), Bay()))[0];
        Assert.Equal(
            "Loadout needs it to reach the PS2, so it stays. Loadout keeps it up to date when you connect. Loadout can't set it to start without OPL. " + why,
            row.Details);
        Assert.Equal(AppBayAction.None, row.BayAction);

        var none = AppsPage.Rows(Scene(Plan(BayEntryState.CantAdd), Bay()))[0];
        Assert.Equal("Loadout needs it to reach the PS2, so it stays. Loadout keeps it up to date when you connect.", none.Details);
    }

    [Fact]
    public void MoreAppsListsTheKnownAppsThatArentOnThePs2()
    {
        static IEnumerable<string> Shown(params PsApp[] apps) => AppsPage.Available(Scene(Plan(BayEntryState.CantAdd), [Bay(), .. apps])).Select(app => app.Id);

        Assert.Equal(["wlaunchelf", "nhddl", "opl-1.1", "opl-1.2-beta"], Shown());
        Assert.Equal(["nhddl", "opl-1.1", "opl-1.2-beta"], Shown(WLaunchElf(version: null)));
        // An OPL known only by its file's name is the 1.2 beta's place: its own row offers Update instead.
        Assert.Equal(["wlaunchelf", "nhddl", "opl-1.1"], Shown(LaunchersOpl(new AppLauncher("fmcb", FreeHdb, true))));
        Assert.Equal(["wlaunchelf", "nhddl", "opl-1.2-beta"], Shown(App("OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Hash, "1.1.0")));
        Assert.Equal(["wlaunchelf", "nhddl", "opl-1.1", "opl-1.2-beta"], Shown(App("wLaunchELF", "wLaunchELF", "BOOT.ELF", KnownApps.WLaunchElf, AppKnownBy.Folder, null, removed: true, backup: 100)));
        Assert.Equal("The stable release", AppsPage.Line(KnownApps.Opl11));
        Assert.Equal("Also reads exFAT drives and ZSO games", AppsPage.Line(KnownApps.Opl12Beta));
    }

    [Fact]
    public void TheUpdateWarningForTheLaunchersOplListsAddingLoadoutBaysItemFirst()
    {
        var opl = LaunchersOpl(new AppLauncher("fmcb", Card, true));
        var scene = Scene(Plan(BayEntryState.CanAdd, "", Menu("FreeMcBoot", Card, false)), Bay(), opl);

        var question = AppsPage.UpdateLauncherApp(scene, opl, "OPL 1.2 beta, built 26 Nov 2026", putOnHardDisk: false);

        Assert.True(question.Warn);
        Assert.Equal("Update the OPL FreeMcBoot starts?", question.Title);
        Assert.Equal(
            "FreeMcBoot's OPL will be replaced with OPL 1.2 beta, built 26 Nov 2026. If it doesn't start, start Loadout Bay from FreeMcBoot's menu and choose Restore previous version here. Loadout keeps the old OPL and the old FREEMCB.CNF.",
            question.Body);
        Assert.Equal(
            ["Add Loadout Bay to FreeMcBoot's menu (FREEMCB.CNF on memory card 1 changes)", "Replace OPL"],
            question.Items);
        Assert.Equal("Update OPL", question.Confirm);
    }

    [Fact]
    public void TheUpdateWarningListsPuttingLoadoutBayOnTheHardDiskWhileItIsOnlyOnTheStickAndNoStepsWhenOnlyTheReplacementIsLeft()
    {
        var opl = LaunchersOpl(new AppLauncher("fmcb", FreeHdb, true));
        var stick = new AppsScene([opl], BayConsoleInfo.Parse("opl_partition=+OPL\nbay=mass0:/loadout-bay.elf\n"), Plan(BayEntryState.CanAdd, "", Menu("Free HDBoot", FreeHdb, false)), "0.12.0");

        var three = AppsPage.UpdateLauncherApp(stick, opl, "OPL 1.2 beta, the newest build", putOnHardDisk: true);
        Assert.Equal(
            ["Put Loadout Bay on the hard disk", "Add Loadout Bay to Free HDBoot's menu (FREEHDB.CNF on the hard disk changes)", "Replace OPL"],
            three.Items);

        var inMenu = Scene(Plan(BayEntryState.InMenu, "", Ps2bbl("hdd0:__sysconf/PS2BBL/CONFIG.INI", "L2", true)), Bay(), opl);
        var one = AppsPage.UpdateLauncherApp(inMenu, opl, "OPL 1.2 beta, the newest build", putOnHardDisk: false);
        Assert.Empty(one.Items);
        Assert.EndsWith("If it doesn't start, hold L2 while the PS2 starts to start Loadout Bay, and choose Restore previous version here. Loadout keeps the old OPL.", one.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheResultOfTheLaunchersUpdateSaysWhenLoadoutBayMovedToTheHardDisk()
    {
        var opl = LaunchersOpl(new AppLauncher("fmcb", Card, true));
        Spot[] added = [Menu("FreeMcBoot", Card, false)];

        Assert.Equal(
            ("OPL 1.2 beta is on the PS2", "FreeMcBoot starts it as before, and Loadout Bay is in FreeMcBoot's menu."),
            AppsPage.UpdatedLauncherApp(opl, KnownApps.Opl12Beta, added));
        Assert.Equal(
            ("OPL 1.2 beta is on the PS2", "FreeMcBoot starts it as before. Loadout Bay is on the hard disk now, and in FreeMcBoot's menu."),
            AppsPage.UpdatedLauncherApp(opl, KnownApps.Opl12Beta, added, putOnHardDisk: true));
        Assert.Equal(
            ("OPL 1.2 beta is on the PS2", "FreeMcBoot starts it as before. Loadout Bay is on the hard disk now."),
            AppsPage.UpdatedLauncherApp(opl, KnownApps.Opl12Beta, [], putOnHardDisk: true));
    }

    [Fact]
    public void AddingLoadoutBayNamesTheFileThatChangesAndThePs2bblKey()
    {
        var card = AppsPage.AddEntry(Scene(Plan(BayEntryState.CanAdd, "", Menu("FreeMcBoot", Card, false)), Bay()));
        Assert.True(card.Warn);
        Assert.Equal("Add Loadout Bay to FreeMcBoot's menu?", card.Title);
        Assert.Equal(
            "FreeMcBoot's menu gets one new item, Loadout Bay, so you can start it without OPL. If an OPL update ever doesn't start, you can still start Loadout Bay and put the old OPL back. Only FreeMcBoot's settings file on memory card 1 changes (FREEMCB.CNF), and the old one is kept.",
            card.Body);
        Assert.Equal("Add to menu", card.Confirm);

        var stick = AppsPage.AddEntry(Scene(Plan(BayEntryState.CanAdd, "", Ps2bbl("mass0:/PS2BBL/CONFIG.INI", "L2", false)), Bay()));
        Assert.Equal("Let PS2BBL start Loadout Bay?", stick.Title);
        Assert.Equal(
            "PS2BBL will start Loadout Bay when you hold L2 while the PS2 starts, so you can start it without OPL. If an OPL update ever doesn't start, you can still start Loadout Bay and put the old OPL back. Only PS2BBL's settings file on the USB stick changes (CONFIG.INI), and the old one is kept. This works while this USB stick is in the PS2.",
            stick.Body);
        Assert.Equal("Add to PS2BBL", stick.Confirm);
    }

    [Fact]
    public void AChangeWhoseListCouldntBeReadAgainSaysTheListIsFromBefore()
    {
        Assert.Equal(
            "Find it in OPL's Apps tab. The list is from before; Connect again reads it.",
            AppsPage.ListNotReadAgain("Find it in OPL's Apps tab."));
        Assert.Equal("The list is from before; Connect again reads it.", AppsPage.ListNotReadAgain(string.Empty));

        // Said once.
        Assert.Equal("Connect again to see what's there. Its copy is on this PC.", AppsPage.ListNotReadAgain("Connect again to see what's there. Its copy is on this PC."));
    }

    [Fact]
    public void RoomQuestionsSayWhatTheAppNeedsAndWhatStaysFreeForLoadoutBay()
    {
        var opl = App("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null, 1_400_000, 2_202_009);
        var apps = new[] { Bay(), opl };
        var info = BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=1300000\n");
        var plan = AppInstaller.Plan(apps, info, KnownApps.Nhddl, "NHDDL", 1_100_000, false);

        var room = AppsPage.MakeRoom("NHDDL", plan, apps);
        Assert.True(room.Warn);
        Assert.Equal("Make room for NHDDL?", room.Title);
        Assert.Equal(
            "It needs 1.1 MB, and 1.0 MB stays free for Loadout Bay's next update; OPL's partition has 1.2 MB free. Deleting these previous versions makes room; they can't be restored afterwards.",
            room.Body);
        Assert.Equal(["OPL: previous version · 2.1 MB"], room.Items);
        Assert.Equal("Delete and install", room.Confirm);

        var tight = AppInstaller.Plan([Bay()], BayConsoleInfo.Parse("opl_partition=+OPL\nopl_free=300000\n"), KnownApps.Nhddl, "NHDDL", 1_100_000, false);
        Assert.Equal(
            ("NHDDL doesn't fit", "It needs 1.1 MB; OPL's partition has 0.3 MB free. Remove an app you don't use, then try again."),
            AppsPage.DoesntFit("NHDDL", tight));
        Assert.Equal(
            ("OPL and Loadout Bay don't fit", "Together they need 6.2 MB; OPL's partition has 3.1 MB free. Remove an app you don't use, then try again."),
            AppsPage.DoesntFitWithBay("OPL", 6_500_000, 3_250_000));
    }

    [Fact]
    public void RestoringTheLaunchersOplWarnsAndSaysTheWayBackOnlyWhileLoadoutBayIsInItsMenu()
    {
        var opl = LaunchersOpl(new AppLauncher("fmcb", Card, true), backup: 1_300_000);

        var inMenu = AppsPage.Restore(Scene(Plan(BayEntryState.InMenu, "", Menu("FreeMcBoot", Card, true)), Bay(), opl), opl);
        Assert.True(inMenu.Warn);
        Assert.Equal("Restore the previous OPL?", inMenu.Title);
        Assert.Equal(
            "FreeMcBoot's OPL goes back to the version it had before the last update. The current one is kept. If it doesn't start, start Loadout Bay from FreeMcBoot's menu and choose Restore previous version here.",
            inMenu.Body);

        var none = AppsPage.Restore(Scene(Plan(BayEntryState.CantAdd, "FunTuna can't start programs from the hard disk, so its menu can't start Loadout Bay."), Bay(), opl), opl);
        Assert.Equal("FreeMcBoot's OPL goes back to the version it had before the last update. The current one is kept.", none.Body);

        var plain = AppsPage.Restore(Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf(backup: 400_000)), WLaunchElf(backup: 400_000));
        Assert.False(plain.Warn);
        Assert.Equal("wLaunchELF goes back to the version it had before the last update. The current one is kept, so you can switch back the same way.", plain.Body);
    }

    [Fact]
    public void UpdatingOrRemovingAnAppNoLauncherStartsAsksPlainly()
    {
        var known = AppsPage.UpdateApp(WLaunchElf(), [WLaunchElf()], KnownApps.WLaunchElf, "2026-11-26", "wLaunchELF, build of 26 Nov 2026");
        Assert.Equal(("Update wLaunchELF?", false, "Update"), (known.Title, known.Warn, known.Confirm));
        Assert.Equal(
            "The PS2 has the build of 20 Nov 2026; GitHub has the build of 26 Nov 2026. The current one is kept, so Restore previous version puts it back.",
            known.Body);

        var unknown = AppsPage.UpdateApp(WLaunchElf(version: null), [WLaunchElf(version: null)], KnownApps.WLaunchElf, "2026-11-26", "wLaunchELF, build of 26 Nov 2026");
        Assert.Equal(
            "Its version isn't known; this puts wLaunchELF, build of 26 Nov 2026, in its place. The current one is kept, so Restore previous version puts it back.",
            unknown.Body);

        // A newer file GitHub gives no SHA-256 for: the note goes into the question.
        var unchecked1 = AppsPage.UpdateApp(WLaunchElf(), [WLaunchElf()], KnownApps.WLaunchElf, "2026-11-26", "wLaunchELF, build of 26 Nov 2026", noChecksum: true);
        Assert.EndsWith(
            "The current one is kept, so Restore previous version puts it back. GitHub gives no checksum for this file, so Loadout checks only that it downloads whole and is a PS2 program.",
            unchecked1.Body,
            StringComparison.Ordinal);
        var launchers = LaunchersOpl(new AppLauncher("fmcb", Card, true));
        var warned = AppsPage.UpdateLauncherApp(
            Scene(Plan(BayEntryState.InMenu, "", Menu("FreeMcBoot", Card, true)), Bay(), launchers), launchers, "OPL 1.2 beta, the newest build", putOnHardDisk: false, noChecksum: true);
        Assert.EndsWith("Loadout keeps the old OPL. " + AddApp.NoChecksum, warned.Body, StringComparison.Ordinal);

        // The Files tab's own question, under the app's name (AppRemovalTests has it whole).
        var remove = AppsPage.Remove(WLaunchElf(backup: 1000), [], Deleted);
        Assert.Equal(
            ("Remove wLaunchELF from the PS2?", "Loadout copies it. Its previous version goes too. You can install it again from MORE APPS.", "_Remove"),
            (remove.Title, remove.Body, remove.Confirm));
        Assert.Equal("Loadout copies it.", AppsPage.Remove(App("SMS", "SMS", "BOOT.ELF", null, AppKnownBy.NotKnown, null), [], Deleted).Body);
        var left = AppsPage.Remove(WLaunchElf(backup: 100) with { IsRemoved = true }, [], Deleted);
        Assert.Equal(("Remove what's left of wLaunchELF?", "Loadout copies it."), (left.Title, left.Body));
    }

    // The Files tab's question about an app's folder.
    private static Loadout.Files.DeletePlan Deleted => new(null!, ["x"])
    {
        Question = new Loadout.Files.FileQuestion("Delete x from the PS2?", "Loadout copies it.", Loadout.Cards.CardQuestionKind.Question, true, "_Delete", "Cancel"),
    };

    [Fact]
    public void TheCountLeavesOutRemovedAppsAndLoadoutBayWhenItIsntOnTheHardDisk()
    {
        var removed = App("SMS", "SMS", "SMS.ELF", null, AppKnownBy.NotKnown, null, backup: 100, removed: true);

        Assert.Equal(2, AppsPage.Count(Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf(), removed)));
    }

    [Fact]
    public void TheStatusCountsOplsAppsTabUnlessALaunchersMenuStartsAnAppOplDoesntList()
    {
        var removed = App("SMS", "SMS", "SMS.ELF", null, AppKnownBy.NotKnown, null, backup: 100, removed: true);
        var launchers = LaunchersOpl(new AppLauncher("fmcb", FreeHdb, true)) with { LauncherOnly = true };

        Assert.Equal(("No apps in OPL's Apps tab yet", true), AppsPage.Counted([]));
        Assert.Equal(("Only Loadout Bay is in OPL's Apps tab", true), AppsPage.Counted([Bay(), removed]));
        Assert.Equal(("1 app in OPL's Apps tab", false), AppsPage.Counted([WLaunchElf(), removed]));
        Assert.Equal(("2 apps in OPL's Apps tab", false), AppsPage.Counted([Bay(), WLaunchElf(), removed]));
        // OPL's Apps tab doesn't list the OPL only Free HDBoot's menu starts; the page does.
        Assert.Equal(("1 app on the PS2", false), AppsPage.Counted([launchers]));
        Assert.Equal(("3 apps on the PS2", false), AppsPage.Counted([Bay(), WLaunchElf(), launchers, removed]));
        Assert.Equal(3, AppsPage.Count(Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf(), launchers, removed)));
    }

    [Fact]
    public void AnAppOnlyALaunchersMenuStartsNeverTakesAVersionsName()
    {
        // Its name isn't in a title.cfg, which Loadout never gives it, so nothing would rename it.
        var named = Nhddl("NHDDL", "NHDDL 1.2.0", "1.2.0") with { StartedBy = [new AppLauncher("fmcb", FreeHdb, true)] };
        var release = NhddlReleases().Releases[0];

        Assert.Equal("NHDDL 1.2.2", AppsPage.RenamedTitle(named, release, [named]));
        Assert.Null(AppsPage.RenamedTitle(named with { LauncherOnly = true }, release, [named]));
    }

    [Fact]
    public void AKeptCopyWhoseVersionIsntKnownIsUpdatedOnlyToTheReleaseItKeeps()
    {
        // Its loadout.cfg says it keeps 1.2.0 but describes another program, so its version isn't known.
        var stale = App("NHDDL-1.2.0", "NHDDL 1.2.0", "nhddl.elf", KnownApps.Nhddl, AppKnownBy.Folder, null) with
        {
            Follow = new AppFollowRecord("pcm720/nhddl", FollowMode.Keep("v1.2.0"), "v1.2.0", DateTimeOffset.UnixEpoch, "nhddl-v1.2.0.zip", "nhddl.elf", 1000, new string('f', 64)) { AppId = "nhddl" },
        };
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), stale) with { CheckForUpdates = true, Releases = Lists(NhddlReleases()) };

        var row = Row(scene, "NHDDL-1.2.0");
        Assert.True(row.CanUpdate);
        Assert.False(row.UpdateChip);
        Assert.Equal("Stays on 1.2.0. Its version isn't known. Update… puts NHDDL 1.2.0 in its place.", row.Details);
        Assert.Equal("Puts NHDDL 1.2.0 on the PS2 in place of this one. The current one is kept.", row.UpdateTip);
        Assert.Equal("v1.2.0", AppsPage.UpdateTarget(stale, NhddlReleases())!.Tag);

        // Known to be on the release it keeps, it gets no Update… at all; a copy that follows stable releases the newest.
        Assert.Null(AppsPage.UpdateTarget(Nhddl("NHDDL-1.2.0", "NHDDL 1.2.0", "1.2.0", FollowMode.Keep("v1.2.0")), NhddlReleases()));
        Assert.Equal("v1.2.2", AppsPage.UpdateTarget(Nhddl("NHDDL", "NHDDL", "1.2.0"), NhddlReleases())!.Tag);

        // Once OPL tags a stable 1.2.0, Update… of an OPL 1.1 known by its folder still puts OPL 1.1 there.
        var opl = AppVersionChoiceTests.OplWithAStableOneTwo();
        var byFolder = App("OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Folder, null);
        Assert.Equal("v1.1.0", AppsPage.UpdateTarget(byFolder, opl)!.Tag);
        Assert.Equal(
            "Its version isn't known. Update… puts OPL 1.1 in its place.",
            Row(Scene(Plan(BayEntryState.CantAdd), Bay(), byFolder) with { CheckForUpdates = true, Releases = Lists(opl) }, "OPL-1.1").Details);
    }

    [Fact]
    public void AfterEachReadTheCheckAsksForEachProjectNotReadBeingReadOrFailedThisRun()
    {
        var oplByName = App("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null);
        var opl11 = App("OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Hash, "1.1.0");
        var sms = App("SMS", "SMS", "SMS.ELF", null, AppKnownBy.NotKnown, null);
        var removed = App("NHDDL-old", "NHDDL old", "nhddl.elf", KnownApps.Nhddl, AppKnownBy.Folder, null, backup: 100, removed: true);
        var scene = Scene(Plan(BayEntryState.CantAdd), Bay(), WLaunchElf(), Nhddl("NHDDL", "NHDDL", "1.2.2"), oplByName, opl11, sms, removed) with
        {
            CheckForUpdates = true,
            Releases = Lists(WLaunchElfBuild("2026-11-26", 'b')),
        };

        // A project first seen after the first read, such as on another PS2, is asked for too.
        Assert.Equal([KnownApps.Nhddl.Repository, KnownApps.Opl12Beta.Repository], AppsPage.ToCheck(scene).Select(app => app.Repository));
        Assert.Empty(AppsPage.ToCheck(scene with { Checking = new HashSet<string> { KnownApps.Nhddl.Repository, KnownApps.Opl11.Repository } }));
        Assert.Equal(
            [KnownApps.Opl12Beta.Repository],
            AppsPage.ToCheck(scene with { CouldntCheck = new Dictionary<string, string> { [KnownApps.Nhddl.Repository] = "GitHub can't be reached." } }).Select(app => app.Repository));
        Assert.Empty(AppsPage.ToCheck(scene with { CheckForUpdates = false }));
    }

    [Fact]
    public void ACopyLoadoutNamedAfterItsVersionTakesTheNewVersionsName()
    {
        var nhddl = AppVersionsTests.Nhddl();
        var opl = AppVersionsTests.Opl();
        var kept = Nhddl("NHDDL-1.2.0", "NHDDL 1.2.0", "1.2.0");

        Assert.Equal("NHDDL 1.2.2", AppsPage.RenamedTitle(kept, nhddl.ForTag("v1.2.2")!, [kept]));
        // Another copy has that name already: a number goes after it.
        Assert.Equal("NHDDL 1.2.2 (2)", AppsPage.RenamedTitle(kept, nhddl.ForTag("v1.2.2")!, [kept, Nhddl("NHDDL-1.2.2", "NHDDL 1.2.2", "1.2.2")]));
        // A name of its own stays, and so does one whose version Loadout doesn't know.
        Assert.Null(AppsPage.RenamedTitle(Nhddl("NHDDL", "NHDDL", "1.2.0"), nhddl.ForTag("v1.2.2")!, []));
        Assert.Null(AppsPage.RenamedTitle(Nhddl("Mine", "My NHDDL 1.2.0", "1.2.0"), nhddl.ForTag("v1.2.2")!, []));
        Assert.Null(AppsPage.RenamedTitle(App("N", "NHDDL 1.2.0", "nhddl.elf", KnownApps.Nhddl, AppKnownBy.Folder, null), nhddl.ForTag("v1.2.2")!, []));
        Assert.Null(AppsPage.RenamedTitle(kept, nhddl.ForTag("v1.2.0")!, [kept]));

        // A daily build's day, and OPL's own titles for its two presets.
        var build = App("OPL-B", "OPL 1.2 beta 20 Nov 2026", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.Hash, "2026-11-20");
        Assert.Equal("OPL 1.2 beta 26 Nov 2026", AppsPage.RenamedTitle(build, opl.ForTag("latest")!, [build]));
        var opl11 = App("OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Hash, "1.1.0");
        Assert.Equal("OPL 1.2 beta", AppsPage.RenamedTitle(opl11, opl.ForTag("latest")!, [opl11]));
        Assert.Equal("OPL 1.1", AppsPage.RenamedTitle(App("OPL-1.2-beta", "OPL 1.2 beta", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.Hash, "2026-11-20"), opl.ForTag("v1.1.0")!, []));

        // Before and after, the texts say so.
        var asked = AppsPage.UpdateApp(kept, [kept], KnownApps.Nhddl, "1.2.2", "NHDDL 1.2.2", renamed: "NHDDL 1.2.2");
        Assert.Equal(
            "The PS2 has version 1.2.0; GitHub has version 1.2.2. It becomes NHDDL 1.2.2. The current one is kept, so Restore previous version puts it back.",
            asked.Body);
        Assert.Equal(
            ("NHDDL 1.2.0 is now NHDDL 1.2.2", "1.2.0 is kept as its previous version."),
            AppsPage.Replaced(kept, [kept], nhddl.ForTag("v1.2.2")!, "NHDDL 1.2.2", older: false));
        Assert.Equal(
            ("NHDDL is updated", "It's version 1.2.2 now. The previous version is kept."),
            AppsPage.Replaced(Nhddl("NHDDL", "NHDDL", "1.2.0"), [], nhddl.ForTag("v1.2.2")!, null, older: false));
    }

    [Fact]
    public void PuttingAnOlderReleaseInPlaceIsCalledThatAndNotAnUpdate()
    {
        var nhddl = AppVersionsTests.Nhddl();
        var opl = AppVersionsTests.Opl();
        var newer = Nhddl("NHDDL", "NHDDL", "1.2.2");

        Assert.True(AppsPage.IsOlder(newer, nhddl.ForTag("v1.2.0")!, nhddl));
        Assert.False(AppsPage.IsOlder(Nhddl("NHDDL", "NHDDL", "1.2.0"), nhddl.ForTag("v1.2.2")!, nhddl));
        var build = App("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.Hash, "2026-11-20");
        Assert.True(AppsPage.IsOlder(build, opl.ForTag("v1.1.0")!, opl));
        Assert.False(AppsPage.IsOlder(build, opl.ForTag("latest")!, opl));
        // Without its version, a copy's release is never called older.
        Assert.False(AppsPage.IsOlder(App("OPL", "Open PS2 Loader", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null), opl.ForTag("v1.1.0")!, opl));

        var question = AppsPage.UpdateApp(newer, [newer], KnownApps.Nhddl, "1.2.0", "NHDDL 1.2.0", older: true);
        Assert.Equal(("Put NHDDL back to 1.2.0?", "Replace", false), (question.Title, question.Confirm, question.Warn));
        Assert.Equal("NHDDL has 1.2.2 now; this puts the older 1.2.0 in its place. 1.2.2 is kept, so Restore previous version puts it back.", question.Body);
        Assert.Equal(("NHDDL is on 1.2.0 now", "1.2.2 is kept as its previous version."), AppsPage.Replaced(newer, [newer], nhddl.ForTag("v1.2.0")!, null, older: true));
        Assert.Equal(
            ("OPL is on 1.1.0 now", "The 1.2 beta built 20 Nov 2026 is kept as its previous version."),
            AppsPage.Replaced(build, [build], opl.ForTag("v1.1.0")!, null, older: true));
    }

    [Fact]
    public void TheVersionDialogsReplaceOfTheLaunchersOplWarnsWithReplaceAsItsButton()
    {
        var opl = LaunchersOpl(new AppLauncher("fmcb", Card, true));
        var scene = Scene(Plan(BayEntryState.InMenu, "", Menu("FreeMcBoot", Card, true)), Bay(), opl);

        var replace = AppsPage.UpdateLauncherApp(scene, opl, "OPL 1.2 beta, built 26 Nov 2026", putOnHardDisk: false, replace: true);
        Assert.Equal(("Replace the OPL FreeMcBoot starts?", "Replace", true), (replace.Title, replace.Confirm, replace.Warn));

        var back = AppsPage.UpdateLauncherApp(scene, opl, "OPL 1.1", putOnHardDisk: false, replace: true, backTo: "1.1.0");
        Assert.Equal(("Put the OPL FreeMcBoot starts back to 1.1.0?", "Replace"), (back.Title, back.Confirm));
        Assert.Equal(replace.Body.Replace("OPL 1.2 beta, built 26 Nov 2026", "OPL 1.1", StringComparison.Ordinal), back.Body);
    }

    [Fact]
    public void MoreAppsSaysWhenInstallAddsAnotherCopyOfAnAppThatIsThere()
    {
        var kept = Nhddl("NHDDL-1.2.0", "NHDDL 1.2.0", "1.2.0", FollowMode.Keep("v1.2.0"));

        Assert.Equal("Another copy, following stable releases", AppsPage.Line(KnownApps.Nhddl, Scene(Plan(BayEntryState.CantAdd), Bay(), kept)));
        Assert.Equal("Starts games with Neutrino, another loader", AppsPage.Line(KnownApps.Nhddl, Scene(Plan(BayEntryState.CantAdd), Bay())));
        // A removed copy isn't one, and the two OPL rows keep their own lines.
        Assert.Equal("Starts games with Neutrino, another loader", AppsPage.Line(KnownApps.Nhddl, Scene(Plan(BayEntryState.CantAdd), Bay(), kept with { IsRemoved = true })));
        var opl11 = App("OPL-1.1", "OPL 1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Hash, "1.1.0");
        Assert.Equal("Also reads exFAT drives and ZSO games", AppsPage.Line(KnownApps.Opl12Beta, Scene(Plan(BayEntryState.CantAdd), Bay(), opl11)));
        var keptWle = WLaunchElf() with
        {
            Follow = new AppFollowRecord(KnownApps.WLaunchElf.Repository, FollowMode.Keep("latest"), "latest", DateTimeOffset.UnixEpoch, "BOOT.ELF", string.Empty, 1, new string('a', 64)),
        };
        Assert.Equal("Another copy, following every new build", AppsPage.Line(KnownApps.WLaunchElf, Scene(Plan(BayEntryState.CantAdd), Bay(), keptWle)));
    }
}
