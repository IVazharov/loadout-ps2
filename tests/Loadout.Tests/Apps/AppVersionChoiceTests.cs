namespace Loadout.Apps;

public sealed class AppVersionChoiceTests
{
    private const string Apps = "hdd0:+OPL/APPS";

    private static PsApp Nhddl(string folder, string title, string version, FollowMode? mode) =>
        new(folder, title, "nhddl.elf", 400_000, new string('a', 64), KnownApps.Nhddl, version, false, false, [])
        {
            Path = Apps + "/" + folder,
            Files = [new(Apps + "/" + folder + "/nhddl.elf", 400_000)],
            KnownBy = AppKnownBy.Hash,
            Follow = mode is null ? null : new AppFollowRecord("pcm720/nhddl", mode, "v" + version, DateTimeOffset.UnixEpoch, "nhddl-v" + version + ".zip", "nhddl.elf", 1, new string('a', 64)),
        };

    // OPL's releases with a stable 1.2.0 whose ELF is the release's own file, as OPL may tag one day.
    internal static AppReleaseList OplWithAStableOneTwo()
    {
        var list = AppVersionsTests.Opl();
        var published = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        var stable = new ListedRelease("v1.2.0", "1.2.0", published, false, new Uri("https://github.com/ps2homebrew/Open-PS2-Loader/releases/tag/v1.2.0"))
        {
            Usable = new AppRelease(KnownApps.Opl12Beta, "1.2.0", published, new Loadout.Drives.LoaderAsset("OPNPS2LD.ELF", new Uri("https://github.com/x"), 1, new string('c', 64))),
        };
        return list with { Releases = [stable, .. list.Releases] };
    }

    [Fact]
    public void FromMoreAppsTheDialogOffersTheRowsOwnWayAndNamesTheNewCopyAfterTheApp()
    {
        var setup = new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), []);

        var pick = AppVersionChoice.Initial(setup);
        var view = AppVersionChoice.View(setup, pick);

        Assert.Equal(new VersionPick(FollowWay.Stable, null, false, "NHDDL"), pick);
        Assert.Equal("Choose a version of NHDDL", view.Title);
        Assert.Equal("pcm720/nhddl on GitHub", view.Project);
        Assert.Equal(
            [
                new VersionWayView(FollowWay.Stable, "Newest stable release", "1.2.2 · 5 Apr 2026", "Update… offers each new stable release.", true) { Tip = "1.2.2 · 5 Apr 2026" },
                new VersionWayView(FollowWay.Every, "Newest build, test builds too", "1.2.2 · 5 Apr 2026", "Update… offers each new build, beta or daily.", true),
                new VersionWayView(FollowWay.Keep, "One release, kept as it is", string.Empty, "Update… offers nothing; Versions… changes it later.", true),
            ],
            view.Ways);
        // Only the releases Loadout can install are listed, the old one without GitHub's SHA-256 too (by its size); a
        // line says the others aren't.
        Assert.Equal(["1.2.2 · 5 Apr 2026", "1.2.1 · 22 Nov 2025", "1.2.0 · 13 Nov 2025", "1.1.2 · 11 Jan 2025"], view.Releases.Select(release => release.Text));
        Assert.All(view.Releases, release => Assert.Equal(string.Empty, release.Note));
        Assert.Equal("Releases without a file Loadout can use aren't listed.", view.LeftOutNote);
        Assert.Equal(new Uri("https://github.com/pcm720/nhddl/releases"), view.AllReleases);
        // The list shows only for a kept release.
        Assert.False(view.ShowsReleases);
        Assert.False(view.ShowsWhere);
        Assert.False(view.StartsOnVersion);
        Assert.True(view.ShowsName);
        Assert.Equal(("Install", true), (view.Confirm, view.CanConfirm));
        Assert.Equal(FollowMode.Stable, AppVersionChoice.Mode(setup, pick));
        Assert.Equal("v1.2.2", AppVersionChoice.Target(setup, pick)!.Tag);
    }

    [Fact]
    public void KeepingAReleaseNamesTheCopyAfterItsVersion()
    {
        var setup = new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), []);
        var pick = new VersionPick(FollowWay.Keep, "v1.2.0", false, string.Empty);

        Assert.Equal("NHDDL 1.2.0", AppVersionChoice.DefaultName(setup, pick));
        Assert.Equal(FollowMode.Keep("v1.2.0"), AppVersionChoice.Mode(setup, pick with { Name = "NHDDL 1.2.0" }));
        Assert.True(AppVersionChoice.View(setup, pick with { Name = "NHDDL 1.2.0" }).ShowsReleases);

        // A release without a file Loadout can use can't be installed: OPL 1.0.0's zip isn't OPL 1.1's file.
        var unusable = AppVersionChoice.View(new VersionChoiceSetup(KnownApps.Opl11, AppVersionsTests.Opl(), []), new VersionPick(FollowWay.Keep, "v1.0.0", false, "OPL 1.0.0"));
        Assert.False(unusable.CanConfirm);
        Assert.Equal("Choose a release Loadout can use.", unusable.Note);
    }

    [Fact]
    public void OplsTwoPresetsOpenOneDialogEachWithItsOwnWayChosen()
    {
        var list = AppVersionsTests.Opl();
        var stable = new VersionChoiceSetup(KnownApps.Opl11, list, []);
        var beta = new VersionChoiceSetup(KnownApps.Opl12Beta, list, []);

        var kept = AppVersionChoice.Initial(stable);
        Assert.Equal(new VersionPick(FollowWay.Keep, "v1.1.0", false, "OPL 1.1"), kept);
        Assert.Equal(new VersionPick(FollowWay.Every, null, false, "OPL 1.2 beta"), AppVersionChoice.Initial(beta));

        var view = AppVersionChoice.View(stable, kept);
        Assert.Equal("Choose a version of OPL", view.Title);
        Assert.Equal("1.1.0 · 9 Sep 2021", view.Ways[0].Version);
        Assert.Equal("1.2 beta 2271 · 26 Nov 2026", view.Ways[1].Version);
        // Of OPL's 12 releases, the daily build and 1.1.0 are the ones Loadout can install.
        Assert.Equal([("Newest build · 26 Nov 2026", true), ("1.1.0 · 9 Sep 2021", false)], view.Releases.Select(release => (release.Text, release.IsTest)));
        Assert.Equal("GitHub keeps only the newest of these builds, so older ones can't be chosen.", view.RollingNote);

        // A kept rolling build is named after its day; following every build takes the beta's title.
        Assert.Equal("OPL 1.2 beta 26 Nov 2026", AppVersionChoice.DefaultName(stable, kept with { KeptTag = "latest" }));
        Assert.Equal("OPL 1.2 beta", AppVersionChoice.DefaultName(stable, kept with { Way = FollowWay.Every }));
        Assert.Equal("OPL 1.1", AppVersionChoice.DefaultName(stable, kept with { Way = FollowWay.Stable }));
    }

    [Fact]
    public void TheReleaseListIsTheSameWhateverIsChosenSoItKeepsItsPlace()
    {
        var copy = Nhddl("NHDDL", "NHDDL", "1.2.2", null);
        var setup = new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), [copy]) { Copy = copy };
        var pick = AppVersionChoice.Initial(setup);

        var first = AppVersionChoice.View(setup, pick).Releases;

        foreach (var other in new[] { pick with { Way = FollowWay.Keep, KeptTag = "v1.2.0" }, pick with { InPlace = true }, pick with { Name = "Mine" } })
        {
            Assert.Equal(first, AppVersionChoice.View(setup, other).Releases);
        }

        // The copy's own release says so.
        Assert.Equal(["On the PS2", "", "", ""], first.Select(release => release.Note));
    }

    [Fact]
    public void OneClickInstallOfAKeptPresetInstallsItsOwnReleaseNotTheNewestOfItsKind()
    {
        var setup = new VersionChoiceSetup(KnownApps.Opl11, OplWithAStableOneTwo(), []);

        var install = AppVersionChoice.OneClick(setup);

        Assert.NotNull(install);
        Assert.Equal(("v1.1.0", FollowMode.Keep("v1.1.0"), "OPL 1.1"), (install.Value.Release.Tag, install.Value.Mode, install.Value.Name));
        // The newest stable OPL is what a copy kept on 1.1.0 is compared with, but not what Install puts there.
        Assert.Equal("v1.2.0", setup.List.Newest(FollowMode.Keep("v1.1.0"))!.Tag);
        Assert.Equal("v1.2.2", AppVersionChoice.OneClick(new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), []))!.Value.Release.Tag);
    }

    [Fact]
    public void ADefaultNameIsNeverOneThatIsTaken()
    {
        var there = Nhddl("NHDDL", "NHDDL", "1.2.0", FollowMode.Keep("v1.2.0"));
        var setup = new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), [there]);

        // Beside a copy that has the app's title, the new one is named after its version, with no note.
        var pick = AppVersionChoice.Initial(setup);
        Assert.Equal("NHDDL 1.2.2", pick.Name);
        var view = AppVersionChoice.View(setup, pick);
        Assert.Equal((string.Empty, true), (view.Note, view.CanConfirm));
        Assert.Equal("NHDDL 1.2.2", AppVersionChoice.OneClick(setup)!.Value.Name);

        // And when that is taken too, with a number after it.
        var both = setup with { Apps = [there, Nhddl("NHDDL-1.2.2", "NHDDL 1.2.2", "1.2.2", null)] };
        Assert.Equal("NHDDL 1.2.2 (2)", AppVersionChoice.Initial(both).Name);
        Assert.Equal("NHDDL 1.2.2 (2)", AppVersionChoice.OneClick(both)!.Value.Name);
    }

    [Fact]
    public void FromVersionsTheCopysOwnReleaseBesideItCantBeInstalledAndSaysWhatToChooseInstead()
    {
        var kept = Nhddl("NHDDL-1.2.0", "NHDDL 1.2.0", "1.2.0", FollowMode.Keep("v1.2.0"));
        var setup = new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), [kept]) { Copy = kept };

        var pick = AppVersionChoice.Initial(setup);
        Assert.Equal(new VersionPick(FollowWay.Keep, "v1.2.0", false, "NHDDL 1.2.0 (2)"), pick);
        var beside = AppVersionChoice.View(setup, pick);
        Assert.True(beside.ShowsWhere);
        Assert.True(beside.StartsOnVersion);
        Assert.Equal("Beside NHDDL 1.2.0, as a separate app", beside.BesideLabel);
        Assert.Equal("In place of NHDDL 1.2.0", beside.InPlaceLabel);
        Assert.Equal(
            ("NHDDL 1.2.0 has this release. Choose another one, or In place to change only how it follows.", false, false),
            (beside.Note, beside.NoteIsWarning, beside.CanConfirm));

        // Another release beside it can be installed, under a free name.
        var newer = pick with { KeptTag = "v1.2.2", Name = AppVersionChoice.DefaultName(setup, pick with { KeptTag = "v1.2.2" }) };
        Assert.Equal("NHDDL 1.2.2", newer.Name);
        Assert.Equal(("Install", true, string.Empty), (AppVersionChoice.View(setup, newer).Confirm, AppVersionChoice.View(setup, newer).CanConfirm, AppVersionChoice.View(setup, newer).Note));

        // A copy that follows stable releases is the newest stable one already: that one beside it is off too.
        var stableCopy = Nhddl("NHDDL", "NHDDL", "1.2.2", null);
        var stable = new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), [stableCopy]) { Copy = stableCopy };
        var stableView = AppVersionChoice.View(stable, AppVersionChoice.Initial(stable));
        Assert.Equal(("NHDDL has this release. Choose another one, or In place to change only how it follows.", false), (stableView.Note, stableView.CanConfirm));

        // A name the user typed that is taken still warns.
        var typed = AppVersionChoice.View(setup, newer with { Name = "NHDDL 1.2.0" });
        Assert.Equal(("An app named NHDDL 1.2.0 is on the PS2 already. Choose another name.", true, false), (typed.Note, typed.NoteIsWarning, typed.CanConfirm));
    }

    [Fact]
    public void InPlaceReplacesOrOnlySavesAndSaysWhatBecomesOfTheCopy()
    {
        var kept = Nhddl("NHDDL-1.2.0", "NHDDL 1.2.0", "1.2.0", FollowMode.Keep("v1.2.0"));
        var setup = new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), [kept]) { Copy = kept };
        var pick = AppVersionChoice.Initial(setup);

        var replace = AppVersionChoice.View(setup, pick with { Way = FollowWay.Stable, InPlace = true });
        Assert.Equal(("Replace", true, false), (replace.Confirm, replace.CanConfirm, replace.ShowsName));
        // A copy Loadout named after its version takes the new version's name.
        Assert.Equal("It becomes NHDDL 1.2.2; 1.2.0 is kept, so Restore previous version puts it back.", replace.InPlaceNote);
        // The note follows the version chosen while Beside is on, too.
        Assert.Equal(replace.InPlaceNote, AppVersionChoice.View(setup, pick with { Way = FollowWay.Stable }).InPlaceNote);

        var save = AppVersionChoice.View(setup, pick with { InPlace = true });
        Assert.Equal(("Save", true), (save.Confirm, save.CanConfirm));
        Assert.Equal("Only how Loadout follows it changes; the app on the PS2 stays as it is.", save.InPlaceNote);
        Assert.True(AppVersionChoice.IsSave(setup, pick with { InPlace = true }));
        Assert.False(AppVersionChoice.IsSave(setup, pick with { Way = FollowWay.Stable, InPlace = true }));

        // A copy with a name of its own keeps it.
        var own = Nhddl("NHDDL", "NHDDL", "1.2.2", null);
        var ownSetup = new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), [own]) { Copy = own };
        var back = AppVersionChoice.View(ownSetup, new VersionPick(FollowWay.Keep, "v1.2.0", true, string.Empty));
        Assert.Equal(("Replace", "Its current version is kept; Restore previous version puts it back."), (back.Confirm, back.InPlaceNote));
    }

    [Fact]
    public void AnOptionWithNothingBehindItIsOff()
    {
        var published = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        var beta = new ListedRelease("v2.0.0-beta.3", "2.0.0-beta.3", published, true, new Uri("https://github.com/pcm720/nhddl/releases/tag/v2.0.0-beta.3"))
        {
            Usable = new AppRelease(KnownApps.Nhddl, "2.0.0-beta.3", published, new Loadout.Drives.LoaderAsset("nhddl-v2.0.0-beta.3.zip", new Uri("https://github.com/x"), 1, new string('b', 64))),
        };
        var setup = new VersionChoiceSetup(KnownApps.Nhddl, new AppReleaseList("pcm720/nhddl", [beta]), []);

        var pick = AppVersionChoice.Initial(setup);
        var view = AppVersionChoice.View(setup, pick);

        Assert.Equal(FollowWay.Every, pick.Way);
        Assert.Equal("NHDDL", pick.Name);
        Assert.Equal(new VersionWayView(FollowWay.Stable, "Newest stable release", string.Empty, "None yet: NHDDL publishes test builds only.", false), view.Ways[0]);
        Assert.Equal("2.0.0-beta.3 · 1 Nov 2026", view.Ways[1].Version);
        Assert.Equal(string.Empty, view.RollingNote);
        // Nothing was left out of the list.
        Assert.Equal(string.Empty, view.LeftOutNote);
    }

    [Fact]
    public void ACopyThatCantBeReplacedOffersOnlyBeside()
    {
        var kept = Nhddl("NHDDL", "NHDDL", "1.2.2", null);
        var setup = new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), [kept]) { Copy = kept, WhyNotInPlace = "Loadout doesn't replace it: its file's name is longer than Loadout Bay can write." };

        var view = AppVersionChoice.View(setup, AppVersionChoice.Initial(setup));

        Assert.False(view.InPlaceEnabled);
        Assert.Equal("Loadout doesn't replace it: its file's name is longer than Loadout Bay can write.", view.InPlaceNote);
    }

    [Theory]
    [InlineData("", "", false)]
    [InlineData("Loadout Bay", "Loadout Bay uses this name. Choose another.", false)]
    [InlineData("NHDDL", "An app named NHDDL is on the PS2 already. Choose another name.", false)]
    [InlineData("NHDDL beside", "", true)]
    public void TheNewCopysNameIsCheckedAsItIsTyped(string name, string note, bool can)
    {
        var there = Nhddl("NHDDL", "NHDDL", "1.2.0", FollowMode.Keep("v1.2.0"));
        var setup = new VersionChoiceSetup(KnownApps.Nhddl, AppVersionsTests.Nhddl(), [there]);

        var view = AppVersionChoice.View(setup, new VersionPick(FollowWay.Stable, null, false, name));

        Assert.Equal((note, can), (view.Note, view.CanConfirm));
    }
}
