using Loadout.Apps;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class OplBuildsTests
{
    private const string Sha256 = "5d41402abc4b2a76b9719d911017c592ae8b2b7b0c1d2e3f4a5b6c7d8e9f0a1b";

    // An app in OPL's APPS, as PsApps reads it.
    private static PsApp App(string folder, string boot, KnownApp? known, AppKnownBy by, string? version, AppFollowRecord? follow = null, bool removed = false) =>
        new(folder, known?.Title ?? folder, boot, 1_364_436, removed ? null : Sha256, known, version, false, false, [])
        {
            Path = SetupScenes.Apps + "/" + folder,
            Files = [new(SetupScenes.Apps + "/" + folder + "/" + boot + (removed ? ".bak" : string.Empty), 1_364_436)],
            KnownBy = by,
            Follow = follow,
            IsRemoved = removed,
        };

    private static PsApp Opl11() => App("OPL-1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Hash, "1.1.0");

    private static PsApp Beta(string? version) => App("OPL-1.2-beta", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.Hash, version);

    private static OplElfFacts Facts(string version, bool readsBdmHdd = true, bool hasBdmIndex = true) => new(version, readsBdmHdd, hasBdmIndex);

    // An OPL known only by its ELF's name, whose file holds these facts.
    private static PsApp Read(OplElfFacts facts, string folder = "OPL") => App(folder, "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null) with { ElfFacts = facts };

    private static OplBuilds Of(params PsApp[] apps) => OplBuilds.Of(Snapshot() with { Apps = apps });

    private static OplBuilds Of(string consoleInfo, params PsApp[] apps) => OplBuilds.Of(Snapshot(consoleInfo) with { Apps = apps });

    [Fact]
    public void AHashKnown11HidesBdmHddAndNumbersOld()
    {
        var builds = Of(Opl11());

        Assert.Equal([new OplBuild("OPL 1.1", Known: true, Is11: true, NewNumbering: false, HasBdmHdd: false)], builds.All);
        Assert.True(builds.Any);
        Assert.False(builds.AnyUnknown);
        Assert.False(builds.KnowsBdmHdd);
        Assert.Equal(OplNumbering.Old, builds.Numbering);
        Assert.True(builds.Labels11);
    }

    [Theory]
    [InlineData("2024-12-26", false)]
    [InlineData("2024-12-27", true)]
    [InlineData("2026-10-13", true)]
    public void ABetaKnownOnlyByTheDayOfItsDownloadPublishedBefore27Dec2024DoesntKnowBdmHdd(string version, bool knows)
    {
        // The day OPL's master merged HDD (GPT/MBR), not the day of its branch's commit (15 Dec 2024).
        var builds = Of(Beta(version));

        var day = DateOnly.ParseExact(version, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal([new OplBuild("OPL 1.2 beta", Known: true, Is11: false, NewNumbering: true, HasBdmHdd: knows) { Built = day }], builds.All);
        Assert.Equal(knows, builds.KnowsBdmHdd);
        Assert.False(builds.Labels11);
    }

    [Theory]
    [InlineData("2024-08-14", OplNumbering.Old)]
    [InlineData("2024-08-15", OplNumbering.New)]
    public void ABetaKnownOnlyByTheDayOfItsDownloadPublishedBefore15Aug2024NumbersOld(string version, OplNumbering numbering)
    {
        // The day OPL's master merged the new numbering, not the day of its branch's commit (6 Aug 2024).
        Assert.Equal(numbering, Of(Beta(version)).Numbering);

        // With 1.1 beside it, an old beta still numbers as 1.1 does, a new one doesn't.
        Assert.Equal(numbering == OplNumbering.Old ? OplNumbering.Old : OplNumbering.Mixed, Of(Opl11(), Beta(version)).Numbering);
    }

    [Fact]
    public void An11AndANewBetaAreMixed()
    {
        var builds = Of(Opl11(), Beta("2026-10-13"));

        Assert.Equal(OplNumbering.Mixed, builds.Numbering);
        Assert.False(builds.KnowsBdmHdd);
        Assert.False(builds.Labels11);
        Assert.False(builds.AnyUnknown);
        Assert.Equal(2, builds.All.Count);
    }

    [Theory]
    [InlineData(AppKnownBy.ElfName, "2026-10-13")]
    [InlineData(AppKnownBy.Folder, null)]
    [InlineData(AppKnownBy.Project, null)]
    [InlineData(AppKnownBy.Hash, "1.2.0")]
    [InlineData(AppKnownBy.Hash, null)]
    public void AnOplKnownOnlyByNameIsUnknown(AppKnownBy by, string? version)
    {
        var builds = Of(App("OPL", "OPNPS2LD.ELF", KnownApps.Opl12Beta, by, version), Beta("2026-10-13"));

        Assert.Equal(new OplBuild("Open PS2 Loader", Known: false, Is11: false, NewNumbering: false, HasBdmHdd: false), builds.All[0]);
        Assert.True(builds.AnyUnknown);
        Assert.False(builds.KnowsBdmHdd);
        Assert.Equal(OplNumbering.Mixed, builds.Numbering);
        Assert.Equal("OPL 1.2 beta", builds.Summary);
    }

    [Fact]
    public void AnOplIsKnownByTheVersionInsideItsFileHoweverLoadoutKnowsItsApp()
    {
        // Known only by its ELF's name: a beta of OPL's master by its revision.
        var beta = Of(Read(Facts("v1.2.0-Beta-2169-5a3ef8a", readsBdmHdd: false)));
        Assert.Equal([new OplBuild("OPL 1.2 beta 2169", Known: true, Is11: false, NewNumbering: true, HasBdmHdd: false)], beta.All);
        Assert.False(beta.AnyUnknown);
        Assert.False(beta.KnowsBdmHdd);
        Assert.Equal(OplNumbering.New, beta.Numbering);
        Assert.Equal("OPL 1.2 beta 2169", beta.Summary);

        // Known only by its folder's name: OPL 1.1 by v1.1.0 in its file.
        var opl11 = App("OPL-1.1", "OPNPS2LD.ELF", KnownApps.Opl11, AppKnownBy.Folder, null) with { ElfFacts = Facts("v1.1.0", false, false) };
        Assert.True(Of(opl11).Labels11);
        Assert.Equal(OplNumbering.Old, Of(opl11).Numbering);

        // A 1.1 and a beta of Beta-2271: both known, numbered differently.
        var newest = Read(Facts("v1.2.0-Beta-2271-b3a2199"), "OPL-new");
        Assert.True(Of(newest).KnowsBdmHdd);
        var both = Of(newest, opl11);
        Assert.False(both.AnyUnknown);
        Assert.Equal(OplNumbering.Mixed, both.Numbering);
        Assert.Equal("OPL 1.1 + 1.2 beta 2271", both.Summary);
    }

    [Fact]
    public void TheVersionInsideTheFileComesBeforeTheDayOfLoadoutsDownload()
    {
        Assert.Equal([new OplBuild("OPL 1.2 beta 2271", Known: true, Is11: false, NewNumbering: true, HasBdmHdd: true)], Of(Beta("2024-08-01") with { ElfFacts = Facts("v1.2.0-Beta-2271-b3a2199") }).All);

        // A file Loadout downloaded whose own strings disagree with its version still goes by its download's day, but
        // without the feature whose string its file doesn't hold.
        Assert.Equal(
            [new OplBuild("OPL 1.2 beta", Known: true, Is11: false, NewNumbering: true, HasBdmHdd: false) { Built = new DateOnly(2026, 10, 13) }],
            Of(Beta("2026-10-13") with { ElfFacts = Facts("v1.2.0-Beta-2271-b3a2199", readsBdmHdd: false) }).All);
    }

    [Theory]
    [InlineData("2026-10-13", false, false, false, false)]
    [InlineData("2026-10-13", true, false, false, true)]
    [InlineData("2026-10-13", false, true, true, false)]
    [InlineData("2026-10-13", true, true, true, true)]
    [InlineData("2024-12-26", true, true, true, false)]
    [InlineData("2024-08-14", true, true, false, false)]
    public void ADownloadsDayGivesAFeatureOnlyWhenItsFileHoldsItsString(string day, bool readsBdmHdd, bool hasBdmIndex, bool newNumbering, bool hasBdmHdd)
    {
        // A version Loadout doesn't know (a daily build's), so the download's day decides, and the file's strings veto.
        var built = DateOnly.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var read = Of(Beta(day) with { ElfFacts = Facts("v1.2.0-Beta-DB-2203-aa531a8", readsBdmHdd, hasBdmIndex) });

        Assert.Equal([new OplBuild("OPL 1.2 beta", Known: true, Is11: false, newNumbering, hasBdmHdd) { Built = built }], read.All);

        // A file that wasn't read keeps the day's answer.
        Assert.Equal(
            [new OplBuild("OPL 1.2 beta", Known: true, Is11: false, built >= OplBuilds.NewNumberingSince, built >= OplBuilds.BdmHddSince) { Built = built }],
            Of(Beta(day)).All);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void A11ByItsChecksumWhoseFileHoldsANewerOplsStringsIsUnknown(bool readsBdmHdd, bool hasBdmIndex)
    {
        // Its version read but not v1.1.0's agreement, so the checksum alone would say 1.1: the strings say otherwise.
        var builds = Of(Opl11() with { ElfFacts = Facts("v1.1.0", readsBdmHdd, hasBdmIndex) });

        Assert.Equal([new OplBuild("Open PS2 Loader", Known: false, Is11: false, NewNumbering: false, HasBdmHdd: false)], builds.All);
        Assert.Equal(OplNumbering.Mixed, builds.Numbering);

        // Without those strings, or not read, it is 1.1 by its checksum.
        var opl11 = new OplBuild("OPL 1.1", Known: true, Is11: true, NewNumbering: false, HasBdmHdd: false);
        Assert.Equal([opl11], Of(Opl11() with { ElfFacts = Facts("v1.1.0-dirty", false, false) }).All);
        Assert.Equal([opl11], Of(Opl11()).All);
    }

    [Theory]
    [InlineData("v1.2.0-Beta-1996-b6717a8-dirty", true, false)]
    [InlineData("v1.2.0-Beta-DB-2203-aa531a8", false, false)]
    [InlineData("v1.2.0-Beta-2271-b3a2199", false, true)]
    [InlineData("v1.2.0-Beta-2271-b3a2199", true, false)]
    [InlineData("v1.0.0", false, false)]
    public void AForkADailyBuildOrAFileWhoseStringsDisagreeIsUnknown(string version, bool readsBdmHdd, bool hasBdmIndex)
    {
        var builds = Of(Read(new OplElfFacts(version, readsBdmHdd, hasBdmIndex)));

        Assert.Equal([new OplBuild("Open PS2 Loader", Known: false, Is11: false, NewNumbering: false, HasBdmHdd: false)], builds.All);
        Assert.Equal(OplNumbering.Mixed, builds.Numbering);
    }

    [Fact]
    public void AFollowedForkIsUnknown()
    {
        var follow = new AppFollowRecord("grimdoomer/Open-PS2-Loader", FollowMode.Every, "latest", new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), "OPNPS2LD.ELF", string.Empty, 1_364_436, Sha256);
        var fork = FollowedApps.ForCopy(follow, "Open PS2 Loader", null);

        // Even when its file holds a version and strings of OPL's own master.
        var builds = Of(App("OPL-fork", "OPNPS2LD.ELF", fork, AppKnownBy.Hash, "2026-10-01", follow) with { ElfFacts = Facts("v1.2.0-Beta-2271-b3a2199") });

        var build = Assert.Single(builds.All);
        Assert.False(build.Known);
        Assert.True(builds.AnyUnknown);
        Assert.False(builds.KnowsBdmHdd);
        Assert.Equal(OplNumbering.Mixed, builds.Numbering);
        Assert.Equal(string.Empty, builds.Summary);

        // OPL's own project followed is no fork, and a followed app whose ELF isn't OPL's is no OPL.
        var own = follow with { Repository = "ps2homebrew/Open-PS2-Loader", AppId = KnownApps.Opl12Beta.Id };
        Assert.True(Assert.Single(Of(App("OPL-1.2-beta", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.Hash, "2026-10-01", own)).All).Known);
        Assert.False(Of(App("Other", "OTHER.ELF", fork, AppKnownBy.Hash, "2026-10-01", follow)).Any);
    }

    [Fact]
    public void AnOplALauncherStartsFromACardIsUnknown()
    {
        var builds = Of("opl_partition=+OPL\nlaunch=mc0:/APPS/OPNPS2LD.ELF\nlaunch=mass0:/WLE_ISR.ELF\n");

        Assert.Equal([new OplBuild("Open PS2 Loader", Known: false, Is11: false, NewNumbering: false, HasBdmHdd: false)], builds.All);
        Assert.True(builds.AnyUnknown);

        // A launch target in APPS counts as its app, once; one outside it whose name isn't OPL's doesn't count.
        var withApp = Of(
            "opl_partition=+OPL\nlaunch=" + SetupScenes.Apps + "/OPL-1.2-beta/OPNPS2LD.ELF\nlaunch=mc0:/APPS/OPNPS2LD.ELF\nlaunch_by=mc0:/SYS-CONF/FREEMCB.CNF|mc0:/APPS/OPNPS2LD.ELF\n",
            Beta("2026-10-13"));
        Assert.Equal([true, false], withApp.All.Select(build => build.Known));
    }

    [Fact]
    public void AnOplALauncherStartsWithoutOplsPartitionIsUnknown()
    {
        // A slim: no OPL partition, so no APPS folder to tell inside from outside, and every launch target counts.
        var builds = Of("opl_partition=\nlaunch=mass:/OPL/OPNPS2LD.ELF\n");

        var build = Assert.Single(builds.All);
        Assert.False(build.Known);
    }

    [Fact]
    public void SummaryNamesTheKnownOnes()
    {
        Assert.Equal("OPL 1.2 beta", Of(Beta("2026-10-13")).Summary);
        Assert.Equal("OPL 1.1 + 1.2 beta", Of(Beta("2026-10-13"), Opl11()).Summary);
        Assert.Equal("OPL 1.1", Of(Opl11(), Opl11() with { Folder = "OPL" }).Summary);
        Assert.Equal(string.Empty, Of(App("OPL", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null)).Summary);
        Assert.Equal(string.Empty, Of().Summary);
    }

    [Fact]
    public void ASettingsFileWithNoOplFoundCountsOneUnknown()
    {
        var builds = OplBuilds.Of(Snapshot(FileOf("mc0:/OPL/conf_opl.cfg", "hdd_mode=2\r\n")));

        Assert.Equal([new OplBuild("Open PS2 Loader", Known: false, Is11: false, NewNumbering: false, HasBdmHdd: false)], builds.All);
        Assert.Equal(OplNumbering.Mixed, builds.Numbering);

        // A file Loadout Bay failed to read is there too; a network file alone, or none, is no sign of an OPL.
        Assert.Single(OplBuilds.Of(Snapshot(new SetupFile("hdd0:+OPL/conf_opl.cfg", null, false, false, "The hard disk didn't answer."))).All);
        Assert.False(OplBuilds.Of(Snapshot(FileOf("hdd0:+OPL/conf_network.cfg", "smb_port=445\r\n"))).Any);
        Assert.False(OplBuilds.Of(Snapshot()).Any);
        Assert.Equal(OplNumbering.Mixed, OplBuilds.Of(Snapshot()).Numbering);

        // An OPL found leaves no room for a guess.
        Assert.True(Assert.Single(OplBuilds.Of(Snapshot(FileOf("mc0:/OPL/conf_opl.cfg", "hdd_mode=2\r\n")) with { Apps = [Opl11()] }).All).Known);
    }

    [Fact]
    public void OnlyAppsThatRunCount()
    {
        // A removed OPL (only its ELF's backup left, nothing starts it) and other apps aren't OPLs on the PS2.
        var wle = App("wLaunchELF", "BOOT.ELF", KnownApps.WLaunchElf, AppKnownBy.Hash, "2026-11-20");

        Assert.False(Of(App("OPL", "OPNPS2LD.ELF", KnownApps.Opl12Beta, AppKnownBy.ElfName, null, removed: true), wle).Any);
    }
}
