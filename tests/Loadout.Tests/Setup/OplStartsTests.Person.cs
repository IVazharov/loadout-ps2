using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Files;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <summary>
/// Past 128 GiB a start in the launchers' own form is no proof by itself: wLaunchELF's builds of June 2018 to May 2026, among them the one
/// FreeMcBoot 1.966 comes with, start a program the same way, and read the whole disk.
/// </summary>
public sealed partial class OplStartsTests
{
    [Fact]
    public void PastTheOldDriversLimitAStartIsTheMenusOnlyOnceThePersonSaysSo()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var setup = Ps2("launcher", "+OPL2", "200", Past, menus);
        var seen = Seen("launcher", "+OPL2", Past, menus);
        Assert.Equal((OplStart.Started, "200|Launcher|hdd0:+OPL2" + BayFile), (seen.Verdict, seen.MenuRun));
        Assert.Empty(OplStarts.Proven(seen));

        var yes = OplStarts.Answered(Later(setup), seen, seen.MenuRun!, byTheMenu: true);
        Assert.Equal((OplStart.Proven, seen.MenuRun), (yes.Verdict, yes.MenuRun));
        Assert.Equal(["Free HDBoot"], Launchers(yes));

        // No is as if none was seen, and the same start isn't asked about again; the next one is.
        var no = OplStarts.Answered(setup, seen, seen.MenuRun!, byTheMenu: false);
        Assert.Equal((OplStart.NotSeen, null), (no.Verdict, no.MenuRun));
        Assert.Empty(OplStarts.Proven(no));
        Assert.Equal(OplStart.NotSeen, OplStarts.Judge(setup, no).Verdict);
        var next = OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Past, menus), no);
        Assert.Equal((OplStart.Started, "300|Launcher|hdd0:+OPL2" + BayFile), (next.Verdict, next.MenuRun));

        // A question left open stays only while that start runs, and a yes holds for later starts.
        Assert.Equal((OplStart.Started, seen.MenuRun), (OplStarts.Judge(Later(setup), seen) is var open ? open.Verdict : default, open.MenuRun));
        var later = OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Past, menus), yes);
        Assert.Equal((OplStart.Proven, seen.MenuRun), (later.Verdict, later.MenuRun));
    }

    // It is kept with the start it was given for.
    [Fact]
    public void AnAnswerCountsForTheStartItWasGivenForAlone()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var setup = Ps2("launcher", "+OPL2", "200", Past, menus);
        var seen = Seen("launcher", "+OPL2", Past, menus);
        var later = Ps2("launcher", "+OPL2", "300", Past, menus);
        foreach (var answer in new[] { true, false })
        {
            // Loadout Bay was started once more while the question was open.
            var next = OplStarts.Judge(later, seen);
            Assert.Equal(next, OplStarts.Answered(Later(later), next, seen.MenuRun!, answer));

            // The partition was made anew meanwhile.
            Assert.Equal(seen, OplStarts.Answered(Ps2("launcher", "+OPL2", "200", Past + 1, menus), seen, seen.MenuRun!, answer));

            // Nothing is asked: of a proof, of none, of the old copy's start, and within 128 GiB.
            foreach (var other in new[] { Yes(setup, seen), Seen("opl", "+OPL2", Past, menus), Seen("launcher", "+OPL", Past, menus), Seen("launcher", "+OPL2", Near, menus) })
            {
                Assert.Equal(other, OplStarts.Answered(Later(setup), other, other.MenuRun ?? string.Empty, answer));
            }
        }
    }

    // A yes about FreeMcBoot is none about Free HDBoot, whose item starts it later.
    [Fact]
    public void AStartByAnotherLauncherIsAskedAboutAgain()
    {
        var seen = Yes("launcher", "+OPL2", Past, (Card1, BayItem(N)), (FreeHdBootCnf, NoItem));
        Assert.Equal(["FreeMcBoot"], Launchers(seen));
        (string, string)[] changed = [(Card1, NoItem), (FreeHdBootCnf, BayItem(N))];
        Assert.Equal(OplStart.Started, OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Past, changed), seen).Verdict);

        // Of two, one did it; then only one of them is left that can have.
        (string, string)[] both = [(Card1, BayItem(N)), (FreeHdBootCnf, BayItem(N))];
        seen = Yes("launcher", "+OPL2", Past, both);
        Assert.Equal(OplStart.CantTell, OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Past, both), seen).Verdict);
        Assert.Equal(OplStart.CantTell, OplStarts.Judge(Ps2("opl", "+OPL2", "300", Past, changed), seen).Verdict);
        var setup = Ps2("launcher", "+OPL2", "300", Past, changed);
        var one = OplStarts.Judge(setup, seen);
        Assert.Equal(OplStart.Started, one.Verdict);
        Assert.Equal(["Free HDBoot"], Launchers(Yes(setup, one)));
    }

    // Every course to a proof: what Loadout Bay tells of it, whether past 128 GiB, and what is known before and after
    // the person's yes.
    public static TheoryData<string, string, string, string, bool, OplStart, OplStart> Courses => new()
    {
        { "the menu's own item, new first", "launcher", "+OPL2", BayItem(N, P), false, OplStart.Proven, OplStart.Proven },
        { "the same past 128 GiB; wLaunchELF of 2018 to 2026; an older Loadout Bay's restart", "launcher", "+OPL2", BayItem(N, P), true, OplStart.Started, OplStart.Proven },
        { "a button of the menu", "launcher", "+OPL2", NoItem + "LK_L2_E1 = " + N + "\r\n", true, OplStart.Started, OplStart.Proven },
        { "OPL's Apps tab", "opl", "+OPL2", BayItem(N, P), true, OplStart.NotSeen, OplStart.NotSeen },
        { "an update, a copy from memory, the restart after a move", "tag", "+OPL2", BayItem(N, P), true, OplStart.NotSeen, OplStart.NotSeen },
        { "the way back, exit=, a restart with no PC", "restarted", "+OPL2", BayItem(N, P), true, OplStart.NotSeen, OplStart.NotSeen },
        { "wLaunchELF since 2026 or before 2018, a PC, one older than bay_start", "unknown", "+OPL2", BayItem(N, P), true, OplStart.NotSeen, OplStart.NotSeen },
        { "the stick", "unknown", "mass0:/loadout-bay.elf", BayItem(N, P), true, OplStart.NotSeen, OplStart.NotSeen },
        { "a second Loadout Bay in the new partition", "launcher", "hdd0:+OPL2/APPS/Other/loadout-bay.elf", BayItem(N, P), true, OplStart.NotSeen, OplStart.NotSeen },
        { "an item with a copy before the new one", "launcher", "+OPL2", BayItem("hdd0:__common:pfs:" + BayFile, N), true, OplStart.NotSeen, OplStart.NotSeen },
        { "an item for the old one alone", "launcher", "+OPL2", BayItem(P), true, OplStart.NotSeen, OplStart.NotSeen },
        { "the old copy, passed by to or started in wLaunchELF", "launcher", "+OPL", BayItem(N, P), true, OplStart.NotWorking, OplStart.NotWorking },
    };

    [Theory]
    [MemberData(nameof(Courses))]
    public void EveryCourseToAProof(string course, string start, string bay, string menu, bool past, OplStart seen, OplStart afterYes)
    {
        Assert.NotEmpty(course);
        (string, string)[] menus = [(FreeHdBootCnf, menu)];
        var first = past ? Past : Near;
        Assert.Equal(seen, Seen(start, bay, first, menus).Verdict);
        Assert.Equal(afterYes, Yes(start, bay, first, menus).Verdict);
    }

    // The other courses have tests of their own; this one can't be seen by one read, so there the person's word is all there is.
    [Fact]
    public void ACardPulledBeforeTheConnectLeavesItToThePerson()
    {
        (string, string) disk = (FreeHdBootCnf, BayItem(N, P));
        (string, string) card = (Card1, BayItem(N, P));
        var setup = Ps2("launcher", "+OPL2", "200", Past, disk);
        var pulled = OplStarts.Judge(setup, OplStarts.Judge(Ps2("tag", "+OPL2", "100", Past, disk, card), null));
        Assert.Equal(OplStart.Started, pulled.Verdict);
        Assert.Empty(OplStarts.Proven(pulled));

        // Free HDBoot's proof is none for the card's once it is back.
        Assert.Equal(OplStart.CantTell, OplStarts.Judge(Ps2("opl", "+OPL2", "300", Past, disk, card), Yes(setup, pulled)).Verdict);
    }

    // FreeMcBoot started Loadout Bay; Free HDBoot, never seen to, starts something else from the new partition, and hides it once the old
    // one is gone.
    [Theory]
    [InlineData("hdd0:+OPL2:pfs:/APPS/OPL/OPNPS2LD.ELF", "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF")]
    [InlineData("$RUNKELF:hdd0:+OPL2:pfs:/X.KELF")]
    [InlineData("hdd0:+OPL2:PATINFO")]
    public void AnotherLauncherThatStartsAnythingFromThereMayNotReachIt(params string[] paths)
    {
        (string, string)[] menus = [(Card1, BayItem(N, P)), (FreeHdBootCnf, Menu(("Open PS2 Loader", paths)))];
        var seen = Yes("launcher", "+OPL2", Past, menus);
        Assert.Equal(OplStart.CantTell, seen.Verdict);
        Assert.Equal(["FreeMcBoot"], Launchers(seen));

        // Also with the card out, and not once the item is gone; within 128 GiB it reaches it.
        Assert.Equal(OplStart.CantTell, OplStarts.Judge(Ps2("opl", "+OPL2", "300", Past, menus[1]), seen).Verdict);
        (string, string) other = (FreeHdBootCnf, Menu(("Open PS2 Loader", ["hdd0:+OPL:pfs:/A.ELF"])));
        Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2("opl", "+OPL2", "300", Past, menus[0], other), seen).Verdict);
        Assert.Equal(OplStart.Proven, Seen("launcher", "+OPL2", Near, menus).Verdict);
    }

    // ---- A clock that stopped ----

    // As with an empty battery: the menu's start is as good a proof, and only "not working", which needs two runs told apart, isn't said.
    [Fact]
    public void AClockThatStoppedKeepsNoProofAway()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var setup = Ps2("launcher", "+OPL2", null, Past, menus);
        foreach (var known in new[] { null, "100" })
        {
            var before = OplStarts.Judge(Ps2("tag", "+OPL2", known, Past, menus), null);
            var seen = OplStarts.Judge(setup, before);
            Assert.Equal((OplStart.Started, "|Launcher|hdd0:+OPL2" + BayFile + "|" + Line), (seen.Verdict, seen.MenuRun));
            Assert.Equal(OplStart.Proven, Yes(setup, seen).Verdict);

            // The same run isn't judged twice, but after a no the menu's own start looks just like it, so it is asked about again.
            Assert.Equal(seen, OplStarts.Judge(setup, seen));
            Assert.Equal(OplStart.Started, OplStarts.Judge(setup, Answer(setup, seen, byTheMenu: false)).Verdict);

            Assert.Equal(OplStart.NotSeen, OplStarts.Judge(Ps2("launcher", "+OPL", null, Past, menus), before).Verdict);
        }

        Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2("launcher", "+OPL2", null, Near, menus), null).Verdict);
        var silent = OplStarts.Judge(Ps2("launcher", "+OPL", null, Past, menus), OplStarts.Judge(Ps2("launcher", "+OPL", "100", Past, menus), null));
        Assert.Equal((OplStart.NotSeen, "100"), (silent.Verdict, silent.FirstRun));
    }

    // Without a time a run is told by its kind and its place: the same one is no proof of menus that changed since.
    [Fact]
    public void ARunWithoutATimeIsntJudgedAgainByMenusThatChanged()
    {
        (string, string) old = (FreeHdBootCnf, BayItem(P));
        (string, string) now = (FreeHdBootCnf, BayItem(N, P));
        var seen = OplStarts.Judge(Ps2("launcher", "+OPL2", null, Near, old), null);
        Assert.Equal(OplStart.NotSeen, seen.Verdict);
        seen = OplStarts.Judge(Ps2("launcher", "+OPL2", null, Near, now), seen);
        Assert.Equal(OplStart.NotSeen, seen.Verdict);
        seen = OplStarts.Judge(Ps2("opl", "+OPL2", null, Near, now), seen);
        Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2("launcher", "+OPL2", null, Near, now), seen).Verdict);

        // Nor is the yes for one launcher's start one for another's, which looks the same.
        var setup = Ps2("launcher", "+OPL2", null, Past, (Card1, BayItem(N)), (FreeHdBootCnf, NoItem));
        seen = Yes(setup, OplStarts.Judge(setup, null));
        Assert.Equal(["FreeMcBoot"], Launchers(seen));
        (string, string)[] changed = [(Card1, NoItem), (FreeHdBootCnf, BayItem(N))];
        seen = OplStarts.Judge(Ps2("launcher", "+OPL2", null, Past, changed), OplStarts.Judge(Ps2("opl", "+OPL2", null, Past, changed), seen));
        Assert.Equal(OplStart.Started, seen.Verdict);
    }

    // ---- A look at which a start-up file couldn't be read ----

    private static SetupSnapshot Unread(SetupSnapshot setup, string path) =>
        setup with { Files = new Dictionary<string, SetupFile>(setup.Files, StringComparer.OrdinalIgnoreCase) { [path] = new SetupFile(path, null, false, false, "Loadout Bay couldn't read it.") } };

    [Fact]
    public void ARunIsJudgedOnceEveryMenuIsRead()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P)), (Card1, NoItem)];
        foreach (var first in new[] { Near, Past })
        {
            var before = OplStarts.Judge(Ps2("tag", "+OPL2", "100", first, menus), null);
            var setup = Ps2("launcher", "+OPL2", "200", first, menus);
            var half = OplStarts.Judge(Unread(setup, FreeHdBootCnf), before);
            Assert.Equal(OplStart.NotSeen, half.Verdict);
            half = OplStarts.Judge(Unread(setup, FreeHdBootCnf), half);
            var whole = OplStarts.Judge(setup, half);
            Assert.Equal(first == Near ? OplStart.Proven : OplStart.Started, whole.Verdict);
            Assert.Equal(["Free HDBoot"], Launchers(Yes(setup, whole)));

            // The other file unread leaves open which launcher it was, until that is read too: the same start, the same yes.
            half = Yes(Unread(setup, Card1), OplStarts.Judge(Unread(setup, Card1), before));
            Assert.Equal(first == Near ? OplStart.Proven : OplStart.CantTell, half.Verdict);
            whole = OplStarts.Judge(setup, half);
            Assert.Equal(OplStart.Proven, whole.Verdict);
            Assert.Equal(["Free HDBoot"], Launchers(whole));

            // And the same no.
            half = Answer(Unread(setup, Card1), OplStarts.Judge(Unread(setup, Card1), before), byTheMenu: false);
            Assert.Equal(first == Near ? OplStart.Proven : OplStart.NotSeen, OplStarts.Judge(setup, half).Verdict);
        }
    }

    // A look that misses a file is no change of the menus, so the copy in the old partition is told by those of the look before.
    [Fact]
    public void NotWorkingOutlastsALookThatMissesAFile()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P)), (Card1, NoItem)];
        var passed = OplStarts.Judge(Ps2("tag", "+OPL2", "100", Past, menus), null);
        passed = OplStarts.Judge(Unread(Ps2("launcher", "+OPL", "200", Past, menus), Card1), passed);
        Assert.Equal((OplStart.NotSeen, "100"), (passed.Verdict, passed.FirstRun));
        passed = OplStarts.Judge(Ps2("launcher", "+OPL", "200", Past, menus), passed);
        Assert.Equal(OplStart.NotWorking, passed.Verdict);
        Assert.Equal(OplStart.NotWorking, OplStarts.Judge(Unread(Ps2("opl", "+OPL2", "300", Past, menus), Card1), passed).Verdict);
        var started = OplStarts.Judge(Unread(Ps2("launcher", "+OPL2", "300", Past, menus), Card1), passed);
        Assert.Equal((OplStart.Started, "+OPL"), (started.Verdict, started.FromOld));
    }

    // FreeMcBoot started it while its file couldn't be read; then the item goes into Free HDBoot's menu, which was never seen to reach it.
    [Fact]
    public void ARunSeenHalfIsNotJudgedByMenusThatChangedSince()
    {
        (string, string)[] menus = [(Card1, BayItem(N)), (FreeHdBootCnf, NoItem)];
        (string, string)[] changed = [(Card1, NoItem), (FreeHdBootCnf, BayItem(N))];
        foreach (var first in new[] { Near, Past })
        {
            var seen = OplStarts.Judge(Unread(Ps2("launcher", "+OPL2", "200", first, menus), Card1), null);
            Assert.Equal(OplStart.NotSeen, seen.Verdict);
            var whole = Ps2("launcher", "+OPL2", "200", first, changed);
            foreach (var setup in new[] { whole, Unread(whole, Card1) })
            {
                var after = OplStarts.Judge(setup, seen);
                Assert.Equal(OplStart.NotSeen, after.Verdict);
                Assert.Equal(OplStart.NotSeen, OplStarts.Judge(whole, after).Verdict);
            }

            Assert.NotEqual(OplStart.NotSeen, OplStarts.Judge(Ps2("launcher", "+OPL2", "300", first, changed), seen).Verdict);

            // The partition was made anew during that run.
            Assert.Equal(OplStart.NotSeen, OplStarts.Judge(Ps2("launcher", "+OPL2", "200", first - 262144, menus), seen).Verdict);
        }
    }

    // FunTuna's file says nothing of the hard disk, read or not.
    [Fact]
    public void FunTunasFileNeedntBeRead()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P)), (FunTunaCnf, BayItem(N))];
        var seen = OplStarts.Judge(Unread(Ps2("launcher", "+OPL2", "200", Near, menus), FunTunaCnf), null);
        Assert.Equal((OplStart.Proven, "200|Launcher|hdd0:+OPL2" + BayFile), (seen.Verdict, seen.LastRun));
        Assert.Null(seen.HalfRead);
    }

    // ---- What must stay while nothing is proven ----

    // Nobody knows whether Free HDBoot reads the new partition until a start of it was seen, but either copy starts Loadout Bay, so what
    // must stay is the old one.
    [Fact]
    public void PastTheOldDriversLimitTheOldCopyIsTheSureOne()
    {
        const string Refusal = "Loadout Bay could no longer be started: keep +OPL, or add Loadout Bay to a start-up menu first.";
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var setup = Apps(Ps2("tag", "+OPL2", "100", Past, menus));
        foreach (var known in new[] { Seen("tag", "+OPL2", Past, menus), Seen("launcher", "+OPL", Past, menus), Seen("launcher", "+OPL2", Past, menus) })
        {
            var read = setup with { ProvenLaunchers = OplStarts.Proven(known) };
            Assert.True(BayWays.Sure(read));
            Assert.Equal(Refusal, PartitionRemoval.Off(Part("+OPL"), read));
            Assert.True(BayWays.Removing(read, ["hdd0:+OPL/APPS/Loadout-Bay"]).Refused);
            Assert.True(BayWays.Refuses(read, After(FreeHdBootCnf, BayItem(N))));
            Assert.True(BayWays.Refuses(read, After(FreeHdBootCnf, NoItem)));

            // Another change to that menu, and another partition OPL left, take nothing away.
            Assert.False(BayWays.Refuses(read, After(FreeHdBootCnf, Menu(("Bay", [N, P]), ("Browser", ["OSDSYS"])))));
            Assert.Null(PartitionRemoval.Off(Part("+OPL0"), read));
        }

        // The menu itself was seen to start the new one, or it lies within 128 GiB, where nothing was ever in doubt.
        foreach (var read in new[] { setup with { ProvenLaunchers = OplStarts.Proven(Yes("launcher", "+OPL2", Past, menus)) }, Apps(Ps2("tag", "+OPL2", "100", Near, menus)) })
        {
            Assert.Null(PartitionRemoval.Off(Part("+OPL"), read));
            Assert.False(BayWays.Refuses(read, After(FreeHdBootCnf, BayItem(N))));
        }
    }

    // Which second path stands in for one the launcher may pass by: the same file, right after it, within 128 GiB.
    [Theory]
    [InlineData(true, N, P)]
    [InlineData(true, N, P0, P)]
    [InlineData(false, N)]
    [InlineData(false, N, P0)]
    [InlineData(false, N, "mass:/BOOT/x.elf", P)]
    [InlineData(false, N, "hdd0:+OPL:pfs:/APPS/Loadout-Bay/LOADOUT-BAY.ELF")]
    [InlineData(false, N, "hdd0:+OPL:pfs:/APPS/Other/loadout-bay.elf")]
    [InlineData(false, N, "$RUNKELF:" + P)]
    [InlineData(false, N, "hdd0:+OPL" + BayFile)]
    [InlineData(false, "mass:/BOOT/x.elf", N, P)]
    public void ACopyStandsInForAPathThatMayBePassedBy(bool sure, params string[] paths) =>
        Assert.Equal(sure, BayWays.Sure(Apps(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, BayItem(paths))))));

    // The oldest partition is told of here, and lies past 128 GiB as well: its copy may be passed by too, the one after it not.
    [Fact]
    public void ACopyInAPartitionThatMayBePassedByTooStandsInForNothing()
    {
        SetupSnapshot Read(params string[] paths) => With(
            Apps(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, BayItem(paths)))),
            info => info with { OplAt = [.. info.OplAt, new Bay.OplPlace("+OPL0", Past + Gigabyte, Past + (2 * Gigabyte))] });
        Assert.False(BayWays.Sure(Read(N, P0)));
        Assert.True(BayWays.Sure(Read(N, P0, P)));
    }

    [Fact]
    public void ACopySeenMissingStandsInForNothing()
    {
        var setup = Apps(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, BayItem(N, P))));
        SetupSnapshot Listed(string name) => setup with
        {
            Listings = new Dictionary<string, IReadOnlyList<BayPathEntry>?>(StringComparer.OrdinalIgnoreCase) { ["hdd0:+OPL/APPS/Loadout-Bay"] = [new BayPathEntry(name, false, 1, null)] },
        };
        Assert.True(BayWays.Sure(Listed("loadout-bay.elf")));
        Assert.False(BayWays.Sure(Listed("title.cfg")));
    }

    // Somebody whose only partition has always lain past 128 GiB knows what starts: nothing changes there, nor where the read doesn't tell.
    [Fact]
    public void OnlyAPartitionOplLeftBringsTheDoubt()
    {
        var setup = Apps(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, BayItem(N))));
        Assert.False(BayWays.Sure(setup));
        Assert.True(BayWays.Sure(With(setup, info => info with { OplLeft = [] })));
        Assert.True(BayWays.Sure(With(setup, info => info with { OplAt = [] })));
        Assert.True(BayWays.Sure(With(setup, info => info with { OplAt = [new Bay.OplPlace("+OPL", 262144, 524288)] })));
    }

    // Another program on the hard disk proves a card's launcher a driver, not how far it reads.
    [Fact]
    public void ADriverIsNoReach()
    {
        (string, string[]) other = ("Other", ["hdd0:__common:pfs:/x.elf"]);
        SetupSnapshot Read(params (string, string[])[] items) => Apps(Ps2("tag", "+OPL2", "100", Past, (Card1, Menu(items))));
        Assert.False(BayWays.Sure(Read(("Loadout Bay", [N]), other)));
        Assert.True(BayWays.Sure(Read(("Loadout Bay", [N]), other) with { ProvenLaunchers = [new ProvenLauncher("FreeMcBoot", "+OPL2", Past, Past + Gigabyte)] }));
        Assert.True(BayWays.Sure(Read(("Loadout Bay", [N, P]), other)));
        Assert.False(BayWays.Sure(Read(("Loadout Bay", [N, P]))));
    }

    // OPL's Apps tab through either copy of OPL, and a launcher PS2BBL's button starts from either.
    [Fact]
    public void TheCopyStandsInForOplAndForAChainedLauncherToo()
    {
        const string Opl = ":pfs:/APPS/OPL/OPNPS2LD.ELF";
        SetupSnapshot Read(params string[] paths) =>
            Plus(Apps(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, Menu(("Open PS2 Loader", paths))))), "hdd0:+OPL2/conf_opl.cfg", "app_mode=1\r\n");
        Assert.True(BayWays.Sure(Read("hdd0:+OPL2" + Opl, "hdd0:+OPL" + Opl)));
        Assert.False(BayWays.Sure(Read("hdd0:+OPL2" + Opl)));

        const string Fmcb = ":pfs:/APPS/FMCBD-1.966/FMCB.ELF";
        SetupSnapshot Chained(string buttons)
        {
            var setup = Apps(Ps2(
                "tag", "+OPL2", "100", Past, (Ps2bbl, buttons + "LK_R3_E1 = hdd0:__common:pfs:/x.elf\r\n"), (Card1, Menu(("Loadout Bay", [N, P]), ("Other", ["hdd0:__common:pfs:/x.elf"])))));
            return setup with { Apps = [.. setup.Apps, AppInApps("FMCBD-1.966", "FreeMcBoot", "FMCB.ELF") with { Path = "hdd0:+OPL2/APPS/FMCBD-1.966", Files = [new PsAppFile("hdd0:+OPL2/APPS/FMCBD-1.966/FMCB.ELF", 4000)] }] };
        }

        Assert.True(BayWays.Sure(Chained("LK_AUTO_E1 = hdd0:+OPL2" + Fmcb + "\r\nLK_AUTO_E2 = hdd0:+OPL" + Fmcb + "\r\n")));
        Assert.False(BayWays.Sure(Chained("LK_AUTO_E1 = hdd0:+OPL2" + Fmcb + "\r\n")));

        // The old partition's copy of the launcher can't be taken away.
        Assert.True(BayWays.Removing(Chained("LK_AUTO_E1 = hdd0:+OPL2" + Fmcb + "\r\nLK_AUTO_E2 = hdd0:+OPL" + Fmcb + "\r\n"), ["hdd0:+OPL/APPS/FMCBD-1.966"]).Refused);
    }

    // One of two launchers was seen to start it and which isn't known: that is sure while both name it, whichever of them did.
    [Fact]
    public void WhereItCantBeToldWhichLauncherDidItBothTogetherAreTheSureWay()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P)), (Card1, BayItem(N, P))];
        var seen = Yes("launcher", "+OPL2", Past, menus);
        Assert.Equal(OplStart.CantTell, seen.Verdict);
        var setup = Apps(Ps2("launcher", "+OPL2", "200", Past, menus)) with { ProvenLaunchers = OplStarts.Proven(seen) };
        Assert.Null(PartitionRemoval.Off(Part("+OPL"), setup));

        // Once no menu names the old partition, neither item may go: it may be the one that works.
        var alone = setup.With(new Dictionary<string, byte[]?> { [FreeHdBootCnf] = Latin1(BayItem(N)), [Card1] = Latin1(BayItem(N)) });
        Assert.True(BayWays.Sure(alone));
        Assert.True(BayWays.Refuses(alone, After(Card1, NoItem)));
        Assert.True(BayWays.Refuses(alone, After(FreeHdBootCnf, NoItem)));
        Assert.False(BayWays.Sure(alone with { ProvenLaunchers = [] }));
        Assert.False(OplStarts.Reaches(alone, "+OPL2", "Free HDBoot"));
        Assert.False(BayWays.Sure(alone with { ProvenLaunchers = [.. alone.ProvenLaunchers.Select(proof => proof with { FirstSector = 1 })] }));

        // Two cards with a FreeMcBoot each, likewise.
        (string, string)[] cards = [(Card1, BayItem(N)), (Card2, BayItem(N))];
        var two = Apps(Ps2("launcher", "+OPL2", "200", Past, cards)) with { ProvenLaunchers = OplStarts.Proven(Yes("launcher", "+OPL2", Past, cards)) };
        Assert.True(BayWays.Sure(two));
        Assert.True(BayWays.Refuses(two, After(Card2, NoItem)));

        // It may have been one whose start-up file Loadout shows no menu of.
        (string, string)[] mbr = [(FreeHdBootCnf, BayItem(N)), (Osdmbr, "boot_cross = hdd0:+OPL2" + BayFile + "\r\n")];
        Assert.False(BayWays.Sure(Apps(Ps2("launcher", "+OPL2", "200", Past, mbr)) with { ProvenLaunchers = OplStarts.Proven(Yes("launcher", "+OPL2", Past, mbr)) }));
    }

    // ---- What the person reads ----

    [Fact]
    public void TheQuestionGivesNoAnswerAwayAndOnlyOneOfThreeIsTheYes()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var question = OplStartQuestion.Of(Seen("launcher", "+OPL2", Past, menus))!;
        Assert.Equal("How did you start Loadout Bay this time?", question.Title);
        Assert.Equal(
            "The old partition can go only if the PS2 starts without it. If you aren't sure, say so: otherwise OPL and Loadout Bay may be gone from the PS2's menu afterwards. "
                + "This is about Free HDBoot, as that is in the PS2 now. If you started the PS2 with a memory card that is out, choose \"I'm\u00A0not\u00A0sure\".",
            question.Body);

        // Of two of them it can't be told which one is meant.
        var two = OplStartQuestion.Of(Seen("launcher", "+OPL2", Past, [.. menus, (Card1, BayItem(N, P))]))!;
        Assert.EndsWith("may be gone from the PS2's menu afterwards.", two.Body, StringComparison.Ordinal);
        Assert.Equal(
            [
                "I'm not sure",
                "From the first menu, before OPL (or with a button held, or by itself)",
                "From OPL's Apps, wLaunchELF or another program",
            ],
            question.Choices);
        Assert.Equal(("_Continue", "Cancel", string.Empty, false), (question.Confirm, question.Cancel, question.Note, question.NoteWarns));

        // The first is the one chosen as it opens.
        Assert.Equal([false, true, false], Enumerable.Range(0, 3).Select(choice => OplStartQuestion.IsYes(FileAnswer.Yes with { Choice = choice })));
        Assert.False(OplStartQuestion.IsYes(FileAnswer.Yes));

        Assert.Equal((CardNewsKind.Info, "The old partition stays for now"), (FilesTexts.OldPartitionStays(byButton: false).Kind, FilesTexts.OldPartitionStays(byButton: false).Headline));
        Assert.Equal(
            "To find out: switch the PS2 off and on. In the first menu that comes up, before OPL, choose Loadout Bay. Then connect.", FilesTexts.OldPartitionStays(byButton: false).Detail);

        // Nothing is asked of any other verdict.
        foreach (var other in new[] { Yes("launcher", "+OPL2", Past, menus), Seen("launcher", "+OPL", Past, menus), Seen("opl", "+OPL2", Past, menus), Seen("launcher", "+OPL2", Near, menus) })
        {
            Assert.Null(OplStartQuestion.Of(other));
        }
    }

    // The old copy's start is said only with the menus it was made with, all of them read.
    [Fact]
    public void TheQuestionWarnsWhereTheOldCopyWasStartedWithTheSameMenus()
    {
        const string Warning = "With the same start-up menu, Loadout Bay was also started from the old partition once. So perhaps the menu can't reach the new one.";
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P)), (Card1, NoItem)];
        var not = Seen("launcher", "+OPL", Past, menus);
        var setup = Ps2("launcher", "+OPL2", "300", Past, menus);
        var question = OplStartQuestion.Of(OplStarts.Judge(setup, not))!;
        Assert.Equal((Warning, true), (question.Note, question.NoteWarns));

        // Also with a start of the new one in between that wasn't the menu's: it says nothing of the last time.
        var no = Answer(setup, OplStarts.Judge(setup, not), byTheMenu: false);
        Assert.Equal(Warning, OplStartQuestion.Of(OplStarts.Judge(Ps2("launcher", "+OPL2", "400", Past, menus), no))!.Note);

        Assert.Empty(OplStartQuestion.Of(OplStarts.Judge(Unread(setup, Card1), not))!.Note);
        Assert.Empty(OplStartQuestion.Of(OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Past, (FreeHdBootCnf, BayItem(N))), not))!.Note);
    }

    // Why the old partition stays, each line only where what it says is known.
    [Fact]
    public void TheLineOfTheOldPartitionSaysWhatIsLeftToDo()
    {
        const string Sees = " Loadout has to see that the PS2 starts without this partition.";
        const string Rest = "witch the PS2 off and on. In the first menu that comes up, before OPL, choose Loadout Bay. Then connect." + Sees;
        static string? Line(SetupSnapshot setup, OplStartSeen? seen, string partition = "+OPL") => OplStartQuestion.WhyItStays(setup, seen, partition);
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var setup = Ps2("tag", "+OPL2", "100", Past, menus);

        // Nothing seen yet.
        Assert.Equal("S" + Rest, Line(setup, null));
        Assert.Equal("S" + Rest, Line(setup, OplStarts.Judge(setup, null)));

        // Seen, or to be asked about: nothing here keeps it.
        foreach (var seen in new[] { Seen("launcher", "+OPL2", Past, menus), Yes("launcher", "+OPL2", Past, menus), Yes("launcher", "+OPL2", Past, menus[0], (Card1, BayItem(N))) })
        {
            Assert.Null(Line(setup, seen));
        }

        // PS2BBL's button alone starts it: no menu comes up then.
        const string Hold = "witch the PS2 off and on, and hold the button that starts Loadout Bay. Then connect.";
        var button = Ps2("tag", "+OPL2", "100", Past, (Ps2bbl, "LK_SQUARE_E1 = " + N + "\r\n"));
        Assert.Equal("S" + Hold + Sees, Line(button, null));
        Assert.Equal("To find out: s" + Hold, FilesTexts.OldPartitionStays(OplStarts.ByButton(button)).Detail);
        Assert.False(OplStarts.ByButton(setup));

        // The menus passed the new one by.
        var not = Seen("launcher", "+OPL", Past, menus);
        const string Works = "Everything works as it is. Only if you used wLaunchELF: switch the PS2 off and on. In the first menu that comes up, before OPL, choose Loadout Bay. Then connect.";
        Assert.Equal("Keep this one: with the start-up menu as it is, Loadout Bay was started from it, not from +OPL2. " + Works, Line(setup, not));
        Assert.Equal("Keep this one: with the start-up menu as it is, Loadout Bay was started from +OPL, not from +OPL2. " + Works, Line(setup, not, "+OPL0"));

        // The stick is in, and its copy started, or an item tries it first.
        const string Stick = "mass:/loadout-bay.elf";
        SetupSnapshot In(SetupSnapshot read, bool there = true) => read with { Stick = there };
        Assert.Equal("Take the USB stick out, s" + Rest, Line(In(Ps2("unknown", "mass0:/loadout-bay.elf", "100", Past, menus)), null));
        Assert.Equal("Take the USB stick out, s" + Rest, Line(In(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, BayItem(Stick, N, P)))), null));
        Assert.Equal("S" + Rest, Line(In(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, BayItem(Stick, N, P))), there: false), null));
        Assert.Equal("S" + Rest, Line(In(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, BayItem(N, Stick)))), null));
        Assert.Equal("S" + Rest, Line(In(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, Menu(("Loadout Bay", [N]), ("wLaunchELF", ["mass:/BOOT.ELF"]))))), null));

        // No item would show it, and one can be added; where none can, no start will ever show it, and there is nothing to do.
        foreach (var none in new[] { NoItem, BayItem(P, N), BayItem(P) })
        {
            Assert.Equal(
                "On the Start-up menu tab, add an item for the Loadout Bay in +OPL2. Start that one on the PS2, then connect." + Sees,
                Line(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, none)), null));
        }

        const string Never = "Keep this one: Loadout can't tell whether the PS2 starts without it, as it can't add Loadout Bay to a start-up menu here. Everything works as it is.";
        Assert.Equal(Never, Line(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, NotStrict(NoItem))), null));
        Assert.Equal(Never, Line(Ps2("tag", "+OPL2", "100", Past, (Osdmbr, "boot_auto = " + N + "\n")), null));

        // Nothing in sight tells how the PS2 starts: that is on a memory card that is out. FunTuna is there, and starts nothing from the hard disk.
        // Or there is none, as with a chip, and then nothing can be put back in: that is said too.
        const string CardOut = "Put the memory card or USB stick you start the PS2 with back in, if it's out, then connect again. If none is, keep this partition: Loadout can't tell here whether the PS2 starts without it.";
        Assert.Equal(CardOut, Line(Ps2("tag", "+OPL2", "100", Past), null));
        Assert.Equal(Never, Line(Ps2("tag", "+OPL2", "100", Past, (FunTunaCnf, BayItem(N))), null));
    }

    [Fact]
    public void TheRemovalsQuestionSaysWhatWasLookedAt()
    {
        Assert.Equal(
            "This PS2 has more than one start-up menu, and Loadout saw only one of them start from the new partition. If you use more than one, keep the old partition: from a menu that can't reach the new one, these items disappear:",
            FilesTexts.OneOfSeveralMenus);
        Assert.Equal("Loadout looked only at the memory cards that are in the PS2 now. If you also start the PS2 with another card, keep +OPL.", FilesTexts.OnlyTheseCards("+OPL"));
    }

    // Where only a free place is missing, making one is what is left to do.
    [Fact]
    public void AFullMenuIsToldToGiveOneUp()
    {
        const string Sees = " Loadout has to see that the PS2 starts without this partition.";
        var items = Menu([.. Enumerable.Range(1, 100).Select(at => ("App " + at, new[] { "mass:/A" + at + ".ELF" }))]);
        var buttons = string.Concat(Ps2bblFile.Buttons.Select((key, at) => "LK_" + key + "_E1 = " + (at == 0 ? "hdd0:+APPS:pfs:/A.ELF" : "mass:/A.ELF") + "\r\n"));

        var full = Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, items));
        Assert.True(StartupMenus.Of(full).Menus.Single().Menu!.IsFull);
        Assert.Equal("Take an item off on the Start-up menu tab first: Free HDBoot's menu holds as many as it can." + Sees, OplStartQuestion.WhyItStays(full, null, "+OPL"));

        // PS2BBL starts from the hard disk where it starts something from there.
        var pressed = Ps2("tag", "+OPL2", "100", Past, (Ps2bbl, buttons));
        Assert.Equal("Free a button on the Start-up menu tab first: every one starts something already." + Sees, OplStartQuestion.WhyItStays(pressed, null, "+OPL"));

        // One with a free place is told of first.
        Assert.StartsWith("On the Start-up menu tab, add an item", OplStartQuestion.WhyItStays(Ps2("tag", "+OPL2", "100", Past, (FreeHdBootCnf, NoItem), (Ps2bbl, buttons)), null, "+OPL"), StringComparison.Ordinal);
    }
}
