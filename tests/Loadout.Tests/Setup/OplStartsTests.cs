using System.Globalization;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Files;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <summary>
/// Which starts prove that a PS2's own menu starts Loadout Bay from the partition OPL uses: <c>+OPL2</c>, while <c>+OPL</c> is the one
/// it left last and <c>+OPL0</c> one it left before. A proof too many can leave somebody with a PS2 that starts nothing.
/// </summary>
public sealed partial class OplStartsTests
{
    private const string Card1 = "mc0:/SYS-CONF/FREEMCB.CNF";
    private const string Card2 = "mc1:/SYS-CONF/FREEMCB.CNF";
    private const string StickFmcb = "mass0:/FREEMCB.CNF";
    private const string StickFreeHdb = "mass0:/FREEHDB.CNF";
    private const string FunTunaCnf = "mc0:/SYS-CONF/FUNTUNA.CNF";
    private const string OsdMenu = "mc0:/SYS-CONF/OSDMENU.CNF";
    private const string Osdmbr = "hdd0:__sysconf/osdmenu/OSDMBR.CNF";
    private const string Ps2bbl = "mc0:/SYS-CONF/PS2BBL.INI";

    private const string BayFile = "/APPS/Loadout-Bay/loadout-bay.elf";
    private const string N = "hdd0:+OPL2:pfs:" + BayFile;
    private const string P = "hdd0:+OPL:pfs:" + BayFile;
    private const string P0 = "hdd0:+OPL0:pfs:" + BayFile;

    private const long Gigabyte = 2097152;

    // Where a partition of 1 GB begins that ends right at 128 GiB, and one that ends a sector past it.
    private const long Near = 268435456 - Gigabyte;

    private const long Past = Near + 1;

    private static readonly string[] Partitions = ["+OPL2", "+OPL", "+OPL0"];

    private static readonly string NoItem = Menu(("Browser", ["OSDSYS"]));

    // CONSOLE_INFO after a move from +OPL to +OPL2, with Loadout Bay started from bay, a partition or a whole path.
    private static string Info(string start, string bay, string? started, long first, params string[] files) =>
        "romver=0160EC20020319\nhdd_boot=1\nopl_partition=+OPL2\nopl_free=66756608\napa_jail=0\nbay=" + (Partitions.Contains(bay) ? "hdd0:" + bay + BayFile : bay) + "\n"
        + (started is null ? string.Empty : "bay_started=" + started + "\n") + "bay_start=" + start + "\n"
        + "opl_move=ended|move|+OPL|+OPL2|1024|2026-12-24|done|0|0|0|5c1e9a02\nopl_left=+OPL|2026-12-24\nopl_left=+OPL0|2026-11-02\n"
        + string.Create(CultureInfo.InvariantCulture, $"opl_at=+OPL2|{first}|{first + Gigabyte}\nopl_at=+OPL|262144|524288\n")
        + string.Concat(files.Select(file => "launcher=" + KindOf(file) + "|" + file + "\n"));

    private static string KindOf(string file) => file switch { Ps2bbl => "ps2bbl", Osdmbr => "osdmbr", FunTunaCnf => "funtuna", _ => "fmcb" };

    // Every look is a read of its own, on one connection unless a test says otherwise.
    private static readonly Guid Line = Guid.NewGuid();

    private static SetupSnapshot Ps2(string start, string bay, string? started, long first, params (string Path, string Text)[] files) =>
        Later(Snapshot(Info(start, bay, started, first, [.. files.Select(file => file.Path)]), [.. files.Select(file => FileOf(file.Path, file.Text))]));

    // The same PS2 read once more, as when the person has answered.
    private static SetupSnapshot Later(SetupSnapshot setup) => setup with { Read = SetupRead.On(setup.Read?.Connection ?? Line) };

    private static SetupSnapshot OnAnother(SetupSnapshot setup) => setup with { Read = SetupRead.On(Guid.NewGuid()) };

    private static SetupSnapshot With(SetupSnapshot setup, Func<BayConsoleInfo, BayConsoleInfo> change) => setup with { Info = change(setup.Info) };

    private static string Menu(params (string Name, string[] Paths)[] items) => "CNF_version = 1\r\nhacked_OSDSYS = 1\r\n" + Items(items);

    private static string Items(params (string Name, string[] Paths)[] items) => string.Concat(items.Select((item, at) =>
        $"name_OSDSYS_ITEM_{at + 1} = {item.Name}\r\n" + string.Concat(item.Paths.Select((path, n) => $"path{n + 1}_OSDSYS_ITEM_{at + 1} = {path}\r\n"))));

    private static string BayItem(params string[] paths) => Menu(("Loadout Bay", paths));

    private static string SwitchedOff(string menu) => menu.Replace("hacked_OSDSYS = 1", "hacked_OSDSYS = 0", StringComparison.Ordinal);

    // A line no menu of its kind has, so that Loadout can't read all of it.
    private static string NotStrict(string menu) => menu + "path4_OSDSYS_ITEM_1 = x\r\n";

    // What the look at a start says on a PS2 whose menus were seen as they are in another run before.
    private static OplStartSeen Seen(string start, string bay, long first, params (string Path, string Text)[] files) =>
        OplStarts.Judge(Ps2(start, bay, "200", first, files), OplStarts.Judge(Ps2("tag", "+OPL2", "100", first, files), null));

    // The same where the person says that the menu itself did it, wherever Loadout has to ask.
    private static OplStartSeen Yes(string start, string bay, long first, params (string Path, string Text)[] files) =>
        Yes(Ps2(start, bay, "200", first, files), Seen(start, bay, first, files));

    private static OplStartSeen Yes(SetupSnapshot setup, OplStartSeen seen) => Answer(setup, seen, byTheMenu: true);

    private static OplStartSeen Answer(SetupSnapshot setup, OplStartSeen seen, bool byTheMenu) =>
        seen.Verdict == OplStart.Started ? OplStarts.Answered(Later(setup), seen, seen.MenuRun!, byTheMenu) : seen;

    // The launchers with a proof of their own.
    private static string[] Launchers(OplStartSeen seen) => Proofs(seen, oneOf: false);

    // Those of which one did it.
    private static string[] OneOf(OplStartSeen seen) => Proofs(seen, oneOf: true);

    private static string[] Proofs(OplStartSeen seen, bool oneOf) =>
        [.. OplStarts.Proven(seen).Where(proof => proof.OneOf == oneOf).Select(proof => proof.Launcher).Order(StringComparer.Ordinal)];

    // ---- A start ----

    public static TheoryData<string, string, bool, bool, bool> EveryStart
    {
        get
        {
            var data = new TheoryData<string, string, bool, bool, bool>();
            bool[] both = [false, true];
            foreach (var start in new[] { "unknown", "tag", "restarted", "opl", "launcher" })
            {
                foreach (var bay in new[] { "+OPL2", "+OPL", "+OPL0", "mass0:/loadout-bay.elf" })
                {
                    foreach (var (again, two, past) in both.SelectMany(a => both.SelectMany(b => both.Select(c => (a, b, c)))))
                    {
                        data.Add(start, bay, again, two, past);
                    }
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EveryStart))]
    public void OnlyAStartByTheMenuTells(string start, string bay, bool again, bool two, bool past)
    {
        var item = BayItem(N, P, P0);
        (string, string)[] menus = two ? [(FreeHdBootCnf, item), (Card1, item)] : [(FreeHdBootCnf, item)];
        var first = past ? Past : Near;
        var before = OplStarts.Judge(Ps2("tag", "+OPL2", "100", first, menus), null);
        Assert.Equal(("+OPL2", first, first + Gigabyte, "100", OplStart.NotSeen), (before.Partition, before.FirstSector, before.EndSector, before.FirstRun, before.Verdict));

        var seen = OplStarts.Judge(Ps2(start, bay, again ? "200" : "100", first, menus), before);

        var expected = start != "launcher" || bay[0] == 'm' ? OplStart.NotSeen
            : bay == "+OPL2" ? past ? OplStart.Started : OplStart.Proven
            : again ? OplStart.NotWorking
            : OplStart.NotSeen;
        Assert.Equal(expected, seen.Verdict);
        Assert.Equal("100", seen.FirstRun);
        Assert.Equal(expected != OplStart.Proven ? [] : ["Free HDBoot"], Launchers(seen));
        Assert.Equal(expected is OplStart.Proven or OplStart.Started, seen.MenuRun is not null);

        // Past 128 GiB the person says whether the menu did it.
        var yes = Yes(Ps2(start, bay, again ? "200" : "100", first, menus), seen);
        var asked = expected == OplStart.Started;
        Assert.Equal(!asked ? expected : two ? OplStart.CantTell : OplStart.Proven, yes.Verdict);
        Assert.Equal(!asked ? Launchers(seen) : two ? [] : ["Free HDBoot"], Launchers(yes));

        // Of a card's FreeMcBoot whose file names nothing else on the hard disk it isn't known that it reads one.
        Assert.Equal(two && expected is OplStart.Proven or OplStart.Started ? ["Free HDBoot", "FreeMcBoot"] : [], OneOf(yes));
    }

    [Fact]
    public void AProofNamesThePartitionAndItsPlace()
    {
        var proof = Assert.Single(OplStarts.Proven(Yes("launcher", "+OPL2", Past, (FreeHdBootCnf, BayItem(N, P)))));
        Assert.Equal(new ProvenLauncher("Free HDBoot", "+OPL2", Past, Past + Gigabyte), proof);
        Assert.Empty(OplStarts.Proven(null));
    }

    // The very first look may be at the proof.
    [Fact]
    public void AProofNeedsNoLookBefore() =>
        Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2("launcher", "+OPL2", "100", Near, (FreeHdBootCnf, BayItem(N, P))), null).Verdict);

    // Every OPL uses the partition conf_hdd.cfg names, also one the menu found through +OPL.
    [Fact]
    public void OplsAppsTabInTheNewPartitionIsNoProofWithTheMenuOnTheOldOne()
    {
        (string, string)[] menus = [(FreeHdBootCnf, Menu(("Open PS2 Loader", ["hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF"]), ("Loadout Bay", [P])))];
        Assert.Equal(OplStart.NotSeen, Seen("opl", "+OPL2", Near, menus).Verdict);

        // Nor is a start in the launchers' form that no item asks for.
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "+OPL2", Near, menus).Verdict);
    }

    [Theory]
    [InlineData(true, N)]
    [InlineData(true, N, P)]
    [InlineData(true, "mass:/BOOT/loadout-bay.elf", N, P)]
    [InlineData(true, "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF", N)]
    [InlineData(true, "hdd0:+OPL2:pfs:APPS//Loadout-Bay/loadout-bay.elf", P)]
    [InlineData(false, P, N)]
    [InlineData(false, P0, N)]
    [InlineData(false, "hdd0:+opl:pfs:" + BayFile, N)]
    [InlineData(false, "hdd0:__common:pfs:" + BayFile, N)]
    [InlineData(false, "$RUNKELF:" + N)]
    [InlineData(false, "hdd0:+OPL2" + BayFile)]
    [InlineData(false, "hdd0:+opl2:pfs:" + BayFile)]
    [InlineData(false, "hdd0:+OPL2:PATINFO")]
    [InlineData(false, "hdd0:+OPL2:pfs:/APPS/Loadout-Bay/LOADOUT-BAY.ELF")]
    [InlineData(false, "hdd0:+OPL2:pfs:/APPS/Other/loadout-bay.elf")]
    [InlineData(false, "hdd0:+OPL20:pfs:" + BayFile)]
    public void TheItemMustStartThatVeryFileBeforeAnyCopy(bool proven, params string[] paths) =>
        Assert.Equal(proven ? OplStart.Proven : OplStart.NotSeen, Seen("launcher", "+OPL2", Near, (FreeHdBootCnf, BayItem(paths))).Verdict);

    [Fact]
    public void AButtonAndOsdMenusOwnFormProveItToo()
    {
        const string Buttons = "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E1 = " + N + "\r\nLK_L2_E2 = " + P + "\r\n";
        foreach (var first in new[] { Near, Past })
        {
            Assert.Equal(["PS2BBL"], Launchers(Yes("launcher", "+OPL2", first, (Ps2bbl, Buttons))));
            Assert.Equal(["FreeMcBoot"], Launchers(Yes("launcher", "+OPL2", first, (Card1, NoItem + "LK_L2_E1 = " + N + "\r\n"))));
            Assert.Equal(["OSDMenu"], Launchers(Yes("launcher", "+OPL2", first, (OsdMenu, Items(("Loadout Bay", ["hdd0:+OPL2" + BayFile]))))));
        }
    }

    // A menu that isn't shown, one without its version line, one Loadout can't read every line of, and a launcher with no driver for
    // the hard disk.
    [Fact]
    public void AMenuThatMayNotHaveStartedItProvesNothing()
    {
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "+OPL2", Near, (FreeHdBootCnf, SwitchedOff(BayItem(N)))).Verdict);
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "+OPL2", Near, (FreeHdBootCnf, SwitchedOff(NoItem) + "LK_L2_E1 = " + N + "\r\n")).Verdict);
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "+OPL2", Near, (FreeHdBootCnf, Items(("Loadout Bay", [N])))).Verdict);
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "+OPL2", Near, (FreeHdBootCnf, NotStrict(BayItem(N)))).Verdict);
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "+OPL2", Near, (Ps2bbl, "LK_L2_E1 = " + N + "\r\nLK_L9_E1 = x\r\n")).Verdict);
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "+OPL2", Near, (FunTunaCnf, BayItem(N))).Verdict);

        // So Free HDBoot beside FunTuna is the only one that can have.
        Assert.Equal(["Free HDBoot"], Launchers(Yes("launcher", "+OPL2", Past, (FreeHdBootCnf, BayItem(N)), (FunTunaCnf, BayItem(N)))));
    }

    // ---- Which launcher ----

    // Each with whether its menu surely asks for the new partition's file first.
    public static TheoryData<string, string, string, bool> SecondLaunchers => new()
    {
        { "FreeMcBoot", Card1, BayItem(N, P), true },
        { "FreeMcBoot", Card1, BayItem(P, N), false },
        { "FreeMcBoot", Card1, NotStrict(BayItem(N)), false },
        { "FreeMcBoot", Card1, SwitchedOff(BayItem(N)), false },
        { "PS2BBL", Ps2bbl, "LK_L2_E1 = " + N + "\r\n", true },
        { "OSDMenu MBR", Osdmbr, "boot_auto = $PSBBN\r\nboot_cross = hdd0:+OPL2" + BayFile + "\r\n", false },
    };

    [Theory]
    [MemberData(nameof(SecondLaunchers))]
    public void AnotherLauncherThatMayHaveStartedItLeavesItOpenWhichDid(string name, string path, string text, bool asks)
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P)), (path, text)];
        var seen = Yes("launcher", "+OPL2", Past, menus);
        Assert.Equal(OplStart.CantTell, seen.Verdict);
        Assert.Empty(Launchers(seen));
        Assert.Equal(["Free HDBoot", name], OneOf(seen));

        // Within 128 GiB each with a driver can, so it is proven for every one whose menu asks for that very file and that is known to have
        // one: it starts from the hard disk, or its settings name another file there.
        seen = Seen("launcher", "+OPL2", Near, menus);
        Assert.Equal(OplStart.Proven, seen.Verdict);
        Assert.Equal(["Free HDBoot"], Launchers(seen));
        Assert.Equal(asks ? ["Free HDBoot", name] : [], OneOf(seen));
        const string Other = "hdd0:__common:pfs:/x.elf";
        seen = Seen("launcher", "+OPL2", Near, menus[0], (path, text + (path == Ps2bbl ? "LK_R3_E1 = " : "name_OSDSYS_ITEM_9 = Other\r\npath1_OSDSYS_ITEM_9 = ") + Other + "\r\n"));
        Assert.Equal(asks ? ["Free HDBoot", name] : ["Free HDBoot"], Launchers(seen));
        Assert.Empty(OneOf(seen));
    }

    // OSDMenu on a card and its MBR on the hard disk are two programs.
    [Fact]
    public void OsdMenusMbrIsALauncherOfItsOwn() => Assert.Equal(OplStart.CantTell, Yes(
        "launcher", "+OPL2", Past, (OsdMenu, Items(("Loadout Bay", ["hdd0:+OPL2" + BayFile]))), (Osdmbr, "boot_cross = hdd0:+OPL2" + BayFile + "\r\n")).Verdict);

    [Fact]
    public void AStartUpFileThatCouldntBeReadMayHaveStartedIt()
    {
        SetupSnapshot Read(string started, string start) => Later(Snapshot(
            Info(start, "+OPL2", started, Past, FreeHdBootCnf, Card1), FileOf(FreeHdBootCnf, BayItem(N, P)), new SetupFile(Card1, null, false, false, "Loadout Bay couldn't read it.")));

        var setup = Read("200", "launcher");
        Assert.Equal(OplStart.CantTell, Yes(setup, OplStarts.Judge(setup, OplStarts.Judge(Read("100", "tag"), null))).Verdict);
    }

    [Fact]
    public void TwoCardsMayHoldTwoFreeMcBoots()
    {
        (string, string)[] cards = [(Card1, BayItem(N, P)), (Card2, BayItem(N, P))];
        var two = Yes("launcher", "+OPL2", Past, cards);
        Assert.Equal(OplStart.CantTell, two.Verdict);
        Assert.Empty(Launchers(two));
        Assert.Equal(["FreeMcBoot"], OneOf(two));

        // Both read the file on the stick, whatever their own say.
        Assert.Equal(OplStart.CantTell, Yes("launcher", "+OPL2", Past, (StickFmcb, BayItem(N, P)), (Card1, NoItem), (Card2, NoItem)).Verdict);

        // Within 128 GiB both versions reach it.
        var near = Seen("launcher", "+OPL2", Near, cards);
        Assert.Equal(["FreeMcBoot"], Launchers(near));
        Assert.True(BayWays.Sure(Apps(Ps2("opl", "+OPL2", "300", Near, cards)) with { ProvenLaunchers = OplStarts.Proven(near) }));

        // Free HDBoot is one, on the hard disk, wherever its files are, and so is a card's beside its file on the stick.
        Assert.Equal(["Free HDBoot"], Launchers(Yes("launcher", "+OPL2", Past, (FreeHdBootCnf, BayItem(N, P)), (StickFreeHdb, BayItem(N, P)))));
        Assert.Equal(["Free HDBoot"], Launchers(Yes("launcher", "+OPL2", Past, ("mc0:/SYS-CONF/FREEHDB.CNF", BayItem(N, P)), ("mc1:/SYS-CONF/FREEHDB.CNF", BayItem(N, P)))));
        Assert.Equal(["FreeMcBoot"], Launchers(Yes("launcher", "+OPL2", Past, (Card1, BayItem(N, P)), (StickFmcb, BayItem(N, P)))));
    }

    // FreeMcBoot started it; then the item goes from its menu into Free HDBoot's, which was never seen to reach the partition.
    [Fact]
    public void ARunIsNeverJudgedAgainByMenusThatChangedSince()
    {
        var seen = Yes("launcher", "+OPL2", Past, (Card1, BayItem(N)), (FreeHdBootCnf, NoItem));
        Assert.Equal(["FreeMcBoot"], Launchers(seen));

        (string, string)[] changed = [(Card1, NoItem), (FreeHdBootCnf, BayItem(N))];
        seen = OplStarts.Judge(Ps2("launcher", "+OPL2", "200", Past, changed), seen);
        Assert.DoesNotContain("Free HDBoot", Launchers(seen));
        Assert.Equal(OplStart.CantTell, seen.Verdict);

        // An item that goes takes no proof with it.
        Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2("launcher", "+OPL2", "200", Past, (Card1, NoItem), (FreeHdBootCnf, NoItem)), Yes("launcher", "+OPL2", Past, (Card1, BayItem(N)))).Verdict);

        // Another start tells.
        var other = Ps2("launcher", "+OPL2", "300", Past, changed);
        Assert.Equal(["Free HDBoot"], Launchers(Yes(other, OplStarts.Judge(other, seen))));

        // The same where no menu had it as it began.
        seen = Seen("launcher", "+OPL2", Past, (FreeHdBootCnf, NoItem));
        Assert.Equal(OplStart.NotSeen, OplStarts.Judge(Ps2("launcher", "+OPL2", "200", Past, (FreeHdBootCnf, BayItem(N))), seen).Verdict);
    }

    // A proof for one launcher is none for another whose item comes later.
    [Fact]
    public void AnotherLaunchersItemPutsAProofInDoubtWhileItIsThere()
    {
        (string, string) disk = (FreeHdBootCnf, BayItem(N, P));
        (string, string) card = (Card1, BayItem(N, P));
        var seen = Yes("launcher", "+OPL2", Past, disk);

        var both = OplStarts.Judge(Ps2("opl", "+OPL2", "300", Past, disk, card), seen);
        Assert.Equal(OplStart.CantTell, both.Verdict);
        Assert.Equal(["Free HDBoot"], Launchers(both));
        Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2("opl", "+OPL2", "400", Past, disk), both).Verdict);

        // Before 128 GiB that one reaches it too.
        Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2("opl", "+OPL2", "300", Near, disk, card), Seen("launcher", "+OPL2", Near, disk)).Verdict);
    }

    // ---- What was known stays, or goes ----

    [Fact]
    public void AnyOtherStartKeepsWhatWasKnown()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var proven = Yes("launcher", "+OPL2", Past, menus);
        var not = Seen("launcher", "+OPL", Past, menus);
        Assert.Equal((OplStart.Proven, OplStart.NotWorking), (proven.Verdict, not.Verdict));
        foreach (var (start, bay) in new[] { ("opl", "+OPL2"), ("tag", "+OPL2"), ("restarted", "+OPL"), ("unknown", "mass0:/loadout-bay.elf"), ("launcher", "hdd0:__common/loadout-bay.elf") })
        {
            Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2(start, bay, "300", Past, menus), proven).Verdict);
            Assert.Equal(OplStart.NotWorking, OplStarts.Judge(Ps2(start, bay, "300", Past, menus), not).Verdict);
        }

        // Loadout changes the menu afterwards: the launcher is the same.
        Assert.Equal(["Free HDBoot"], Launchers(OplStarts.Judge(Ps2("opl", "+OPL2", "300", Past, (FreeHdBootCnf, BayItem(N))), proven)));
    }

    [Fact]
    public void WithinTheOldDriversLimitAProofClearsNotWorkingAndTheOtherWayRound()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var not = Seen("launcher", "+OPL", Near, menus);
        var proven = OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Near, menus), not);
        Assert.Equal((OplStart.NotWorking, OplStart.Proven, "Free HDBoot"), (not.Verdict, proven.Verdict, Assert.Single(Launchers(proven))));

        not = OplStarts.Judge(Ps2("launcher", "+OPL", "400", Near, menus), proven);
        Assert.Equal((OplStart.NotWorking, null), (not.Verdict, not.MenuRun));
        Assert.Empty(OplStarts.Proven(not));
    }

    // Past it wLaunchELF may have made either start, so the person is asked about the new one too, with what was seen before; a no puts
    // that back.
    [Fact]
    public void PastItAStartAfterNotWorkingIsAskedAbout()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P)), (Card1, NoItem)];
        var not = Seen("launcher", "+OPL", Past, menus);
        Assert.Equal((OplStart.NotWorking, "+OPL"), (not.Verdict, not.FromOld));
        var setup = Ps2("launcher", "+OPL2", "300", Past, menus);
        var again = OplStarts.Judge(setup, not);
        Assert.Equal((OplStart.Started, "300|Launcher|hdd0:+OPL2" + BayFile, "+OPL"), (again.Verdict, again.MenuRun, again.FromOld));
        Assert.Empty(OplStarts.Proven(again));

        var no = Answer(setup, again, byTheMenu: false);
        Assert.Equal((OplStart.NotWorking, null, "+OPL"), (no.Verdict, no.MenuRun, no.FromOld));
        Assert.Equal(OplStart.NotWorking, OplStarts.Judge(setup, no).Verdict);
        Assert.Equal((OplStart.Started, "+OPL"), (OplStarts.Judge(Ps2("launcher", "+OPL2", "400", Past, menus), no) is var next ? next.Verdict : default, next.FromOld));

        var yes = Yes(setup, again);
        Assert.Equal((OplStart.Proven, null), (yes.Verdict, yes.FromOld));
        Assert.Equal(["Free HDBoot"], Launchers(yes));

        // While the question is open: another such start, and the old copy's again.
        again = OplStarts.Judge(Ps2("launcher", "+OPL2", "400", Past, menus), again);
        Assert.Equal((OplStart.Started, "+OPL"), (again.Verdict, again.FromOld));
        Assert.Equal(OplStart.NotWorking, OplStarts.Judge(Ps2("launcher", "+OPL", "500", Past, menus), again).Verdict);

        // Changed menus begin anew, whether the change is first seen with that start or before it.
        (string, string)[] changed = [menus[0], (Card1, BayItem(N, P))];
        Assert.Equal(OplStart.Started, OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Past, changed), not).Verdict);
        var anew = OplStarts.Judge(Ps2("opl", "+OPL2", "300", Past, changed), not);
        Assert.Equal((OplStart.NotSeen, "300"), (anew.Verdict, anew.FirstRun));
        Assert.Null(anew.FromOld);
        Assert.Equal(OplStart.Started, OplStarts.Judge(Ps2("launcher", "+OPL2", "400", Past, changed), anew).Verdict);
        setup = Ps2("opl", "+OPL2", "500", Past, changed);
        Assert.Equal(OplStart.NotSeen, Answer(setup, OplStarts.Judge(setup, again), byTheMenu: false).Verdict);

        // It also ends a proof, and a question that is open.
        foreach (var before in new[] { Yes("launcher", "+OPL2", Past, menus), Seen("launcher", "+OPL2", Past, menus) })
        {
            not = OplStarts.Judge(Ps2("launcher", "+OPL", "300", Past, menus), before);
            Assert.Equal((OplStart.NotWorking, null), (not.Verdict, not.MenuRun));
            Assert.Empty(OplStarts.Proven(not));
        }
    }

    [Fact]
    public void APartitionMadeAnewBeginsAgain()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var proven = Seen("launcher", "+OPL2", Near, menus);
        Assert.Equal(OplStart.Proven, proven.Verdict);
        Assert.Equal(proven with { LastRun = null, Read = null }, OplStarts.Judge(Ps2("opl", "+OPL2", "300", Near, menus), proven) with { LastRun = null, Read = null });

        var anew = OplStarts.Judge(Ps2("opl", "+OPL2", "300", Near - 262144, menus), proven);
        Assert.Equal((OplStart.NotSeen, Near - 262144), (anew.Verdict, anew.FirstSector));
        Assert.Empty(OplStarts.Proven(anew));

        // A run that began before it was made tells nothing of it.
        Assert.Equal(OplStart.NotSeen, OplStarts.Judge(Ps2("launcher", "+OPL2", "200", Near - 262144, menus), proven).Verdict);

        // At the same place, and longer: it reaches past 128 GiB now.
        var longer = OplStarts.Judge(With(Ps2("opl", "+OPL2", "300", Near, menus), info => info with { OplAt = [new Bay.OplPlace("+OPL2", Near, Near + (8 * Gigabyte))] }), proven);
        Assert.Equal((OplStart.NotSeen, Near + (8 * Gigabyte)), (longer.Verdict, longer.EndSector));
        Assert.Empty(OplStarts.Proven(longer));

        // Another partition OPL uses now.
        var other = OplStarts.Judge(With(Ps2("opl", "+OPL2", "300", Near, menus), info => info with { OplPartition = "+OPL" }), proven);
        Assert.Equal((OplStart.NotSeen, "+OPL"), (other.Verdict, other.Partition));
    }

    // "Can't start" needs a run that began with the menus as they are.
    [Fact]
    public void TheFirstRunSeenWithTheMenusIsNeverNotWorking()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var first = OplStarts.Judge(Ps2("launcher", "+OPL", "100", Past, menus), null);
        Assert.Equal((OplStart.NotSeen, "100"), (first.Verdict, first.FirstRun));
        Assert.Equal(OplStart.NotSeen, OplStarts.Judge(Ps2("launcher", "+OPL", "100", Past, menus), first).Verdict);
        Assert.Equal(OplStart.NotWorking, OplStarts.Judge(Ps2("launcher", "+OPL", "200", Past, menus), first).Verdict);

        // The menus were pointed at the new partition while that run went on.
        var old = OplStarts.Judge(Ps2("launcher", "+OPL", "100", Past, (FreeHdBootCnf, BayItem(P))), null);
        var changed = OplStarts.Judge(Ps2("launcher", "+OPL", "100", Past, menus), old);
        Assert.Equal((OplStart.NotSeen, "100"), (changed.Verdict, changed.FirstRun));
        changed = OplStarts.Judge(Ps2("launcher", "+OPL", "150", Past, menus), old);
        Assert.Equal((OplStart.NotSeen, "150"), (changed.Verdict, changed.FirstRun));
        Assert.Equal(OplStart.NotWorking, OplStarts.Judge(Ps2("launcher", "+OPL", "200", Past, menus), changed).Verdict);

        // A change that leaves the file as long as it was is one too.
        changed = OplStarts.Judge(Ps2("launcher", "+OPL", "150", Past, (FreeHdBootCnf, Menu(("Loadout Bax", [N, P])))), first);
        Assert.Equal((OplStart.NotSeen, "150"), (changed.Verdict, changed.FirstRun));

        // Where the first didn't say when it began, the next is the first.
        var silent = OplStarts.Judge(Ps2("launcher", "+OPL", null, Past, menus), null);
        Assert.Null(silent.FirstRun);
        silent = OplStarts.Judge(Ps2("launcher", "+OPL", "200", Past, menus), silent);
        Assert.Equal((OplStart.NotSeen, "200"), (silent.Verdict, silent.FirstRun));
    }

    public static TheoryData<string> NotPassedBy => new()
    {
        BayItem(P, N),
        BayItem(P),
        BayItem(N),
        Menu(("Loadout Bay", [N, P]), ("Old", [P])),
        Menu(("Loadout Bay", [N, P]), ("Old", ["mc?:/BOOT/x.elf", "hdd0:+opl:pfs:" + BayFile])),
        BayItem(N, P) + "LK_L2_E1 = " + P + "\r\n",
        BayItem("hdd0:+OPL2:pfs:/APPS/Other/loadout-bay.elf", P),
        NotStrict(BayItem(N, P)),
    };

    // A PS2 whose clock begins again at each start may tell the same time for two runs.
    [Fact]
    public void ARunAtTheSameTimeFromAnotherPlaceIsAnother()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2("launcher", "+OPL2", "200", Near, menus), Seen("launcher", "+OPL", Near, menus)).Verdict);
        Assert.Equal(OplStart.Started, OplStarts.Judge(Ps2("launcher", "+OPL2", "200", Past, menus), Seen("opl", "+OPL2", Past, menus)).Verdict);
    }

    // Where an item starts the old copy by itself, or none asks for it, the menu didn't pass the new one by.
    [Theory]
    [MemberData(nameof(NotPassedBy))]
    public void NotWorkingNeedsEveryItemToNameTheNewOneFirst(string menu) =>
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "+OPL", Past, (FreeHdBootCnf, menu)).Verdict);

    [Fact]
    public void AStartUpFileThatIsntReadOrIsNoMenuLeavesNotWorkingOpen()
    {
        (string, string) disk = (FreeHdBootCnf, BayItem(N, P));
        Assert.Equal(OplStart.NotWorking, Seen("launcher", "+OPL", Past, disk, (Osdmbr, "boot_auto = $HOSDSYS\r\n")).Verdict);
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "+OPL", Past, disk, (Osdmbr, "boot_cross = hdd0:+OPL" + BayFile + "\r\n")).Verdict);

        // FunTuna reads nothing on the hard disk, so its menu says nothing of it, whole or not.
        Assert.Equal(OplStart.NotWorking, Seen("launcher", "+OPL", Past, disk, (FunTunaCnf, BayItem(P))).Verdict);
        Assert.Equal(OplStart.NotWorking, Seen("launcher", "+OPL", Past, disk, (FunTunaCnf, NotStrict(BayItem(N, P)))).Verdict);

        // Nor do items no menu shows, nor OSDMenu's separators.
        Assert.Equal(OplStart.NotWorking, Seen("launcher", "+OPL", Past, disk, (Card1, SwitchedOff(BayItem(P)))).Verdict);
        Assert.Equal(OplStart.NotWorking, Seen("launcher", "+OPL", Past, (OsdMenu, Items(("$!Apps", [P]), ("Loadout Bay", ["hdd0:+OPL2" + BayFile, "hdd0:+OPL" + BayFile])))).Verdict);

        // A copy in a partition OPL never left is no other start of it.
        const string Common = "hdd0:__common:pfs:" + BayFile;
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "hdd0:__common" + BayFile, Past, (FreeHdBootCnf, BayItem(N, Common))).Verdict);

        // Nor is one in a partition OPL left that no item names.
        Assert.Equal(OplStart.NotSeen, Seen("launcher", "+OPL0", Past, disk).Verdict);

        SetupSnapshot Read(string started) => Snapshot(Info("launcher", "+OPL", started, Past, FreeHdBootCnf, Card1), FileOf(FreeHdBootCnf, disk.Item2));
        Assert.Equal(OplStart.NotSeen, OplStarts.Judge(Read("200"), OplStarts.Judge(Read("100"), null)).Verdict);
    }

    // The file is gone from the new partition: the launcher found nothing there, whether it can read it or not.
    [Fact]
    public void AFileThatIsntThereWasntPassedBy()
    {
        SetupSnapshot Read(string started) => Ps2("launcher", "+OPL", started, Past, (FreeHdBootCnf, BayItem(N, P))) with
        {
            Apps = [BayInApps() with { Path = "hdd0:+OPL2/APPS/Loadout-Bay", Files = [new PsAppFile("hdd0:+OPL2/APPS/Loadout-Bay/title.cfg", 45)] }],
        };

        Assert.Equal(OplStart.NotSeen, OplStarts.Judge(Read("200"), OplStarts.Judge(Read("100"), null)).Verdict);
    }

    // A read that doesn't tell which partition OPL uses, where it lies or what the menus hold teaches nothing, and what was known stays.
    [Fact]
    public void AReadThatTellsTooLittleChangesNothing()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P))];
        var proven = Yes("launcher", "+OPL2", Past, menus);
        var not = Seen("launcher", "+OPL", Past, menus);
        var asked = Seen("launcher", "+OPL2", Past, menus);
        Func<BayConsoleInfo, BayConsoleInfo>[] reads =
        [
            info => info with { OplPartition = "+OPL", OplMove = OplMoveRecord.Parse("unread"), OplLeft = [], OplAt = [] },
            info => info with { OplMove = OplMoveRecord.Parse("unread") },
            info => info with { OplMove = null, OplLeft = [], OplAt = [] },
            info => info with { OplAt = [new Bay.OplPlace("+OPL", 262144, 524288)] },
            info => info with { ConfigUnparsed = true },
            info => info with { OplPartition = string.Empty },
            info => info with { OplSetting = OplSetting.Lost },
            info => info with { OplSetting = OplSetting.Unread },
            info => info with { OplSetting = OplSetting.Unknown },
            info => info with { OplMove = OplMoveRecord.Parse("later") },
        ];
        foreach (var read in reads)
        {
            foreach (var bay in new[] { "+OPL2", "+OPL" })
            {
                var setup = With(Ps2("launcher", bay, "300", Past, menus), read);
                Assert.Equal(proven, OplStarts.Judge(setup, proven));
                Assert.Equal(not, OplStarts.Judge(setup, not));
                Assert.Equal(OplStart.NotSeen, OplStarts.Judge(setup, null).Verdict);

                // That another start than the one asked about runs now is told by it all the same.
                var ended = OplStarts.Judge(setup, asked);
                Assert.Equal((OplStart.NotSeen, null), (ended.Verdict, ended.MenuRun));
                Assert.Equal(asked, OplStarts.Judge(With(Ps2("launcher", "+OPL2", "200", Past, menus), read), asked));
            }
        }

        // The run is judged once it can be.
        var unread = OplStarts.Judge(With(Ps2("launcher", "+OPL2", "300", Past, menus), reads[4]), Seen("tag", "+OPL2", Past, menus));
        Assert.Equal(OplStart.Started, OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Past, menus), unread).Verdict);
    }

    // ---- The ways to start Loadout Bay after a move ----

    // Loadout Bay's app and an OPL in the partition OPL uses now.
    private static SetupSnapshot Apps(SetupSnapshot setup) => setup with
    {
        Apps = [.. new[] { BayInApps(), AppInApps("OPL", "Open PS2 Loader", "OPNPS2LD.ELF") }.Select(app => app with
        {
            Path = app.Path.Replace("+OPL", "+OPL2", StringComparison.Ordinal),
            Files = [.. app.Files.Select(file => file with { Path = file.Path.Replace("+OPL", "+OPL2", StringComparison.Ordinal) })],
        })],
    };

    private static Dictionary<string, byte[]?> After(string path, string text) => new() { [path] = Latin1(text) };

    private static BayPartition Part(string name) => new(name, true, 128, 1, true, true, string.Empty);

    private static SetupSnapshot Plus(SetupSnapshot setup, string path, string text) =>
        setup with { Files = new Dictionary<string, SetupFile>(setup.Files) { [path] = FileOf(path, text) } };

    // The card's only item is Loadout Bay's, so nothing says that its FreeMcBoot starts programs from the hard disk, and the move only
    // adds a second path to the same file.
    [Theory]
    [InlineData(N)]
    [InlineData(P)]
    [InlineData(N, P)]
    [InlineData(P, N)]
    [InlineData(N, "hdd0:+opl:pfs:APPS//Loadout-Bay/loadout-bay.elf")]
    [InlineData(N, "$RUNKELF:" + P)]
    [InlineData(N, "hdd0:+OPL:pfs:/APPS/Loadout-Bay/LOADOUT-BAY.ELF")]
    public void ASecondPathToTheSameFileMakesNoWaySure(params string[] paths)
    {
        var both = Apps(Ps2("tag", "+OPL2", "100", Near, (Card1, BayItem(paths)), (FreeHdBootCnf, BayItem(N))));
        Assert.True(BayWays.Sure(both));
        Assert.True(BayWays.Refuses(both, After(FreeHdBootCnf, NoItem)));
        var alone = Apps(Ps2("tag", "+OPL2", "100", Near, (Card1, BayItem(paths))));
        Assert.False(BayWays.Sure(alone));
        Assert.NotEmpty(BayWays.Of(alone));
        Assert.All(BayWays.Of(alone), way => Assert.EndsWith(BayWays.NotSure, way, StringComparison.Ordinal));
    }

    [Fact]
    public void AnotherProgramOnTheHardDiskIsTheProofItWasBeforeTheMove()
    {
        const string Opl = ":pfs:/APPS/OPL/OPNPS2LD.ELF";
        Assert.True(BayWays.Sure(Apps(Ps2("tag", "+OPL2", "100", Near, (Card1, Menu(("Loadout Bay", [N, P]), ("Open PS2 Loader", ["hdd0:+OPL2" + Opl, "hdd0:+OPL" + Opl])))))));

        // PS2BBL's button for a FreeMcBoot in OPL's APPS, by the same rule.
        const string Fmcb = ":pfs:/APPS/FMCBD-1.966/FMCB.ELF";
        const string Chain = "LK_AUTO_E1 = hdd0:+OPL2" + Fmcb + "\r\nLK_AUTO_E2 = hdd0:+OPL" + Fmcb + "\r\n";
        var chained = Apps(Ps2("tag", "+OPL2", "100", Near, (Ps2bbl, Chain), (Card1, Menu(("Loadout Bay", [N, P]), ("Other", ["hdd0:__common:pfs:/x.elf"])))));
        chained = chained with { Apps = [.. chained.Apps, AppInApps("FMCBD-1.966", "FreeMcBoot", "FMCB.ELF") with { Files = [new PsAppFile("hdd0:+OPL2/APPS/FMCBD-1.966/FMCB.ELF", 4000)] }] };
        Assert.False(BayWays.Sure(chained));
        Assert.True(BayWays.Sure(chained.With(After(Ps2bbl, Chain + "LK_R3_E1 = hdd0:__common:pfs:/x.elf\r\n"))));
        Assert.True(BayWays.Sure(chained with { ProvenLaunchers = [new ProvenLauncher("PS2BBL", "+OPL2", Near, Near + Gigabyte)] }));
        Assert.False(BayWays.Sure(chained with { ProvenLaunchers = [new ProvenLauncher("FreeMcBoot", "+OPL2", Near, Near + Gigabyte)] }));
    }

    [Fact]
    public void AfterTheProofTheOldPathCanGo()
    {
        (string, string)[] menus = [(Card1, BayItem(N, P))];
        var card = Apps(Ps2("launcher", "+OPL2", "200", Past, menus));
        Assert.True(BayWays.Refuses(card, After(Card1, BayItem(N))));

        var proven = card with { ProvenLaunchers = OplStarts.Proven(Yes("launcher", "+OPL2", Past, menus)) };
        Assert.True(BayWays.Sure(proven));
        Assert.False(BayWays.Refuses(proven, After(Card1, BayItem(N))));
        Assert.Equal(proven.ProvenLaunchers, proven.With(After(Card1, BayItem(N))).ProvenLaunchers);
        Assert.Null(PartitionRemoval.Off(Part("+OPL"), proven.With(After(Card1, BayItem(N)))));

        // The proof is of the new partition's file: with the old path first, or alone, nothing is sure.
        Assert.True(BayWays.Refuses(proven, After(Card1, BayItem(P, N))));
        Assert.True(BayWays.Refuses(proven, After(Card1, BayItem(P))));
        Assert.True(BayWays.Refuses(proven, After(Card1, NoItem)));
    }

    [Fact]
    public void AProofCountsForItsLauncherAndItsPartitionAlone()
    {
        var card = Apps(Ps2("launcher", "+OPL2", "200", Past, (Card1, BayItem(N, P))));
        var proof = new ProvenLauncher("FreeMcBoot", "+OPL2", Past, Past + Gigabyte);
        Assert.True(BayWays.Sure(card with { ProvenLaunchers = [proof] }));
        Assert.False(BayWays.Sure(card with { ProvenLaunchers = [proof with { Launcher = "Free HDBoot" }] }));

        // One made anew, by its place, and another partition than the one it is about.
        Assert.False(BayWays.Sure(card with { ProvenLaunchers = [proof with { FirstSector = 1 }] }));
        Assert.False(BayWays.Sure(card with { ProvenLaunchers = [proof with { EndSector = proof.EndSector + 1 }] }));
        var old = new ProvenLauncher("FreeMcBoot", "+OPL", 262144, 524288);
        Assert.False(BayWays.Sure(Apps(Ps2("launcher", "+OPL2", "200", Past, (Card1, BayItem(N)))) with { ProvenLaunchers = [old] }));
        Assert.False(BayWays.Sure(card with { ProvenLaunchers = [old with { FirstSector = 1 }] }));

        // One of the old partition is of the copy in it, which starts where the new one is passed by.
        Assert.True(BayWays.Sure(card with { ProvenLaunchers = [old] }));
        Assert.False(BayWays.Sure(With(card, info => info with { OplAt = [] }) with { ProvenLaunchers = [proof] }));
    }

    // Two cards may hold two versions of FreeMcBoot, and only one was seen to reach the partition.
    [Fact]
    public void AProofIsNoneForTheSameLauncherOnTheOtherCard()
    {
        (string, string) card = (Card1, BayItem(N));
        var seen = Yes("launcher", "+OPL2", Past, card);
        Assert.Equal(["FreeMcBoot"], Launchers(seen));

        SetupSnapshot With2(params (string, string)[] menus) => Apps(Ps2("tag", "+OPL2", "300", Past, menus)) with { ProvenLaunchers = OplStarts.Proven(seen) };
        Assert.True(BayWays.Sure(With2(card)));
        Assert.True(BayWays.Sure(With2(card, (StickFmcb, card.Item2))));
        var both = With2(card, (Card2, card.Item2));
        Assert.Equal(OplStart.CantTell, OplStarts.Judge(both, seen).Verdict);
        Assert.False(OplStarts.Reaches(both, "+OPL2", "FreeMcBoot"));

        // One of the two did, as where both were in from the beginning: that is sure while both names it, and neither may go.
        Assert.True(BayWays.Sure(both));
        Assert.True(BayWays.Refuses(both, After(Card1, NoItem)));
        Assert.True(BayWays.Refuses(both, After(Card2, NoItem)));
        Assert.False(BayWays.Sure(With2(card, (Card2, NoItem))));
    }

    [Fact]
    public void ALauncherReachesAPartitionWithin128GiBOrOneItWasSeenToStartFrom()
    {
        (string, string)[] menus = [(FreeHdBootCnf, BayItem(N, P)), (Ps2bbl, "LK_L2_E1 = mass:/x.elf\r\n")];
        var near = Ps2("tag", "+OPL2", "100", Near, menus);
        Assert.True(OplStarts.Reaches(near, "+OPL2", "Free HDBoot"));
        Assert.True(OplStarts.Reaches(near, "+OPL2", "PS2BBL"));

        var past = Ps2("tag", "+OPL2", "100", Past, menus);
        Assert.False(OplStarts.Reaches(past, "+OPL2", "Free HDBoot"));
        Assert.True(OplStarts.Reaches(past, "+OPL", "Free HDBoot"));
        past = past with { ProvenLaunchers = OplStarts.Proven(Yes("launcher", "+OPL2", Past, menus)) };
        Assert.True(OplStarts.Reaches(past, "+OPL2", "Free HDBoot"));
        Assert.False(OplStarts.Reaches(past, "+OPL2", "PS2BBL"));

        // Where the read doesn't tell where it lies, or it was made anew.
        Assert.False(OplStarts.Reaches(near, "+OPL3", "Free HDBoot"));
        Assert.False(OplStarts.Reaches(With(past, info => info with { OplAt = [new Bay.OplPlace("+OPL2", Past + 2, Past + 2 + Gigabyte)] }), "+OPL2", "Free HDBoot"));
    }

    // Until the menu is pointed at the new partition it starts the old one's Loadout Bay, whatever OPL's Apps tab does.
    [Theory]
    [InlineData("app_mode=1\r\n", true)]
    [InlineData("app_mode=0\r\n", true)]
    [InlineData("app_mode=0\r\n", false)]
    public void TheOldPartitionStaysWhileTheMenuStartsLoadoutBayOnlyFromIt(string settings, bool record)
    {
        SetupSnapshot Read(string bay, params string[] paths)
        {
            var setup = Plus(Apps(Ps2("tag", bay, "100", Near, (FreeHdBootCnf, BayItem(paths)))), "hdd0:+OPL2/conf_opl.cfg", settings);
            return record ? setup : With(setup, info => info with { OplMove = OplMoveRecord.Parse("none"), OplLeft = [], OplAt = [] });
        }

        // The menu has it already: with the record of what OPL left, Finish is what helps, and without one Loadout knows of no such thing.
        var why = record
            ? "Loadout Bay could no longer be started. Free HDBoot's menu still starts the Loadout Bay in +OPL. Press Finish on the Files tab first."
            : "Loadout Bay could no longer be started: keep +OPL, or add Loadout Bay to a start-up menu first.";
        foreach (var bay in new[] { "+OPL2", "+OPL", "mass0:/loadout-bay.elf" })
        {
            Assert.Equal(why, PartitionRemoval.Off(Part("+OPL"), Read(bay, P)));
            Assert.Null(PartitionRemoval.Off(Part("+OPL"), Read(bay, N, P)));
            Assert.Null(PartitionRemoval.Off(Part("+OPL"), Read(bay, N)));
        }
    }

    // An OPL in the old partition reads the new one's settings and lists its apps, whatever name it is known by.
    [Theory]
    [InlineData("OPL", "OPNPS2LD.ELF")]
    [InlineData("Loader", "BOOT2.ELF")]
    public void AnOplInTheOldPartitionStartsTheNewOnesApps(string folder, string elf)
    {
        var opl = KnownOpl(KnownApps.Opl11, "1.1.0", folder) with { Boot = elf, Path = "hdd0:+OPL2/APPS/" + folder, Files = [new PsAppFile("hdd0:+OPL2/APPS/" + folder + "/" + elf, 6000)] };
        SetupSnapshot Read(string partition, string settings)
        {
            var setup = Apps(Ps2("tag", "+OPL2", "100", Near, (FreeHdBootCnf, Menu(("My loader", ["hdd0:" + partition + ":pfs:/APPS/" + folder + "/" + elf])))));
            return Plus(setup with { Apps = [setup.Apps[0], opl] }, "hdd0:+OPL2/conf_opl.cfg", settings);
        }

        Assert.Equal(["OPL's Apps tab"], BayWays.Of(Read("+OPL2", "app_mode=1\r\n")));
        var old = Read("+OPL", "app_mode=1\r\n");
        Assert.Equal(["OPL's Apps tab" + BayWays.NotSure], BayWays.Of(old));
        Assert.True(BayWays.Refuses(old, After(FreeHdBootCnf, NoItem)));
        Assert.NotNull(PartitionRemoval.Off(Part("+OPL"), old));
        Assert.Empty(BayWays.Of(Read("+OPL", "app_mode=0\r\n")));

        // In other capitals than the app Loadout knows it may still be that OPL.
        var other = Menu(("My loader", ["hdd0:+OPL:pfs:/APPS/" + folder + "/" + elf.ToLowerInvariant()]));
        Assert.Equal(["OPL's Apps tab" + BayWays.NotSure], BayWays.Of(old.With(After(FreeHdBootCnf, other))));
    }
}
