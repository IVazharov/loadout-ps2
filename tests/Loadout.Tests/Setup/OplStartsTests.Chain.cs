using Loadout.Apps;
using Loadout.Files;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <summary>
/// A FreeMcBoot that PS2BBL starts, as on the cards shops sell: Loadout can't see its program there, so it is no sure way by itself. Where
/// the person said that a start-up menu started Loadout Bay, and only that one can have, it was reached.
/// </summary>
public sealed partial class OplStartsTests
{
    private const string OnCard = "mc?:/FMCBD-1.966/FMCB.ELF";
    private const string FmcbInN = "hdd0:+OPL2:pfs:/APPS/FMCBD-1.966/FMCB.ELF";
    private const string FmcbInP = "hdd0:+OPL:pfs:/APPS/FMCBD-1.966/FMCB.ELF";
    private const string StoreButtons = "LK_AUTO_E1 = " + OnCard + "\r\nLK_R1_E1 = $OSDSYS\r\n";

    // The PS2 with PS2BBL's buttons and FreeMcBoot's menu on the card, both programs in the new partition, and what is proven once Loadout Bay
    // was started from there, with the person's yes where they are asked.
    private static SetupSnapshot Store(long first, string buttons, string menu, params (string Path, string Text)[] others)
    {
        (string, string)[] menus = [(Ps2bbl, buttons), (Card1, menu), .. others];
        return Started(first, menus) with { ProvenLaunchers = OplStarts.Proven(Yes("launcher", "+OPL2", first, menus)) };
    }

    private static SetupSnapshot Started(long first, params (string Path, string Text)[] menus)
    {
        var setup = Apps(Ps2("launcher", "+OPL2", "200", first, menus));
        return setup with { Apps = [.. setup.Apps, AppInApps("FMCBD-1.966", "FreeMcBoot", "FMCB.ELF") with { Path = "hdd0:+OPL2/APPS/FMCBD-1.966", Files = [new PsAppFile("hdd0:+OPL2/APPS/FMCBD-1.966/FMCB.ELF", 4000)] }] };
    }

    // The menu tries the new partition first, and whatever reads the old one reads it: past 128 GiB because it was seen to.
    [Theory]
    [InlineData(Near)]
    [InlineData(Past)]
    public void AStoreCardsFreeMcBootLetsTheOldPartitionGo(long first)
    {
        const string Opl = ":pfs:/APPS/OPL/OPNPS2LD.ELF";
        var menu = Menu(("Loadout Bay", [N, P]), ("Open PS2 Loader", ["hdd0:+OPL2" + Opl, "hdd0:+OPL" + Opl]));
        var after = Menu(("Loadout Bay", [N]), ("Open PS2 Loader", ["hdd0:+OPL2" + Opl]));
        var setup = Plus(Store(first, StoreButtons, menu), "hdd0:+OPL2/conf_opl.cfg", "app_mode=1\r\n");
        Assert.Null(PartitionRemoval.Off(Part("+OPL"), setup));
        Assert.False(BayWays.Refuses(setup, After(Card1, after)));

        // Within 128 GiB nobody was asked whether the menu did it, so that PS2BBL gets to it isn't known: it is no sure way, and nothing is lost.
        Assert.Equal(first == Past, BayWays.Sure(setup));
        Assert.Equal(first == Near ? null : "Loadout Bay could no longer be started: keep +OPL, or add Loadout Bay to a start-up menu first.",
            PartitionRemoval.Off(Part("+OPL"), setup with { ProvenLaunchers = [] }));

        // Once the old one is gone, the item, PS2BBL's button and the launcher itself stay: each may be, or is, what starts Loadout Bay.
        var gone = Plus(Store(first, StoreButtons, BayItem(N, P)).With(After(Card1, BayItem(N))), "hdd0:+OPL2/conf_opl.cfg", "app_mode=0\r\n");
        Assert.True(BayWays.Refuses(gone, After(Card1, NoItem)));
        Assert.True(BayWays.Refuses(gone, After(Ps2bbl, "LK_AUTO_E1 = $OSDSYS\r\n")));
        Assert.True(BayWays.Removing(gone, ["mc0:/FMCBD-1.966"]).Refused);
    }

    // A path that isn't tried before, or that the launcher may pass by, covers none.
    [Theory]
    [InlineData(false, N, P)]
    [InlineData(true, P, N)]
    [InlineData(true, P)]
    [InlineData(true, "hdd0:+OPL2" + BayFile, P)]
    [InlineData(true, "$RUNKELF:" + N, P)]
    [InlineData(true, "hdd0:+OPL2:pfs:/APPS/Other/loadout-bay.elf", P)]
    [InlineData(true, "hdd0:+OPL2:pfs:/APPS/Loadout-Bay/LOADOUT-BAY.ELF", P)]
    [InlineData(true, "hdd0:__common:pfs:" + BayFile, P)]
    public void OnlyTheSameFileTriedBeforeMakesALaterPathNoLoss(bool refused, params string[] paths) =>
        Assert.Equal(refused, PartitionRemoval.Off(Part("+OPL"), Started(Near, (Ps2bbl, StoreButtons), (Card1, BayItem(paths)))) is not null);

    // Another item's path is no cover either, nor is a file that isn't in the new partition.
    [Fact]
    public void AnotherItemOrAMissingFileCoversNothing()
    {
        (string, string) buttons = (Ps2bbl, StoreButtons);
        Assert.NotNull(PartitionRemoval.Off(Part("+OPL"), Started(Near, buttons, (Card1, Menu(("Loadout Bay", [N]), ("Old", [P]))))));
        var setup = Started(Near, buttons, (Card1, BayItem(N, P)));
        Assert.Null(PartitionRemoval.Off(Part("+OPL"), setup));
        Assert.NotNull(PartitionRemoval.Off(Part("+OPL"), setup with { Apps = [.. setup.Apps.Where(app => !app.IsLoadoutBay)] }));

        // Nor is one on the hard disk for a copy that isn't: a launcher without a driver starts that one alone.
        Assert.True(BayWays.Refuses(Started(Near, buttons, (Card1, BayItem(N, "mc0:/BOOT/loadout-bay.elf"))), After(Card1, BayItem(N))));
    }

    // PS2BBL may find its FreeMcBoot only in the old partition: that stays, with advice that helps where there is any.
    [Theory]
    [InlineData(Near, OnCard, FmcbInP)]
    [InlineData(Near, FmcbInP)]
    [InlineData(Near, FmcbInN, FmcbInP)]
    [InlineData(Past, OnCard, FmcbInP)]
    [InlineData(Past, FmcbInP)]
    [InlineData(Past, FmcbInN, FmcbInP)]
    public void TheOldPartitionStaysWherePs2bblStartsFreeMcBootFromIt(long first, params string[] paths)
    {
        var buttons = string.Concat(paths.Select((path, at) => "LK_AUTO_E" + (at + 1) + " = " + path + "\r\n"));
        var setup = Store(first, buttons, BayItem(N, P));
        Assert.Equal(
            first == Near ? "PS2BBL can start FreeMcBoot from this partition. Add Loadout Bay to PS2BBL's buttons on the Start-up menu tab first."
                : "Keep this one: PS2BBL may need it to start FreeMcBoot. Everything works as it is.",
            PartitionRemoval.Off(Part("+OPL"), setup));

        // It was reached then, but maybe through the partition that is to go, so nothing here is sure.
        Assert.False(BayWays.Sure(setup));

        // Done as it says, it goes; past 128 GiB that wouldn't help, and isn't said.
        var own = buttons + "LK_L2_E1 = " + N + "\r\n";
        Assert.False(BayWays.Refuses(setup, After(Ps2bbl, own)));
        Assert.Equal(first == Near, PartitionRemoval.Off(Part("+OPL"), setup.With(After(Ps2bbl, own))) is null);

        // The menu's own second path isn't what holds it: the launcher was seen to read the new partition, or it lies within its reach.
        Assert.False(BayWays.Refuses(setup, After(Card1, BayItem(N))));
    }

    // On a hard disk with one partition of OPL's, wherever it lies, what starts from there is known.
    [Fact]
    public void AnotherPartitionThanOnesOplLeftHasTheAdviceThatHelps()
    {
        var setup = With(Started(Past, (Ps2bbl, "LK_AUTO_E1 = hdd0:+TOOLS:pfs:/FMCBD-1.966/FMCB.ELF\r\n"), (Card1, BayItem(N))), info => info with { OplLeft = [] });
        Assert.Equal(
            "PS2BBL can start FreeMcBoot from this partition. Add Loadout Bay to PS2BBL's buttons on the Start-up menu tab first.", PartitionRemoval.Off(Part("+TOOLS"), setup));
        Assert.Null(PartitionRemoval.Off(Part("+TOOLS"), setup.With(After(Ps2bbl, "LK_AUTO_E1 = hdd0:+TOOLS:pfs:/FMCBD-1.966/FMCB.ELF\r\nLK_L2_E1 = " + N + "\r\n"))));
    }

    // The launcher was reached by what PS2BBL started it by then: anything else may not get there.
    [Fact]
    public void TheYesHoldsWhilePs2bblStartsTheLauncherAsItDidThen()
    {
        const string Older = "mc?:/FMCBD-1.953/FMCB.ELF";
        const string Two = "LK_AUTO_E1 = " + OnCard + "\r\nLK_R3_E1 = " + Older + "\r\n";
        var setup = Store(Past, Two, BayItem(N));
        Assert.Equal(["FreeMcBoot"], setup.ProvenLaunchers.Select(proof => proof.Launcher));
        Assert.True(BayWays.Sure(setup));

        // Which of the two did it isn't known, so neither may go, nor change, nor come behind something else; another button may.
        foreach (var changed in new[]
        {
            "LK_AUTO_E1 = " + OnCard + "\r\n",
            "LK_R3_E1 = " + Older + "\r\n",
            "LK_AUTO_E1 = " + OnCard + "\r\nLK_R1_E1 = " + Older + "\r\n",
            "LK_AUTO_E1 = mass:/x.elf\r\nLK_AUTO_E2 = " + OnCard + "\r\nLK_R3_E1 = " + Older + "\r\n",
            Two + "LK_L9_E1 = x\r\n",
        })
        {
            Assert.False(BayWays.Sure(setup.With(After(Ps2bbl, changed))));
            Assert.True(BayWays.Refuses(setup, After(Ps2bbl, changed)));
        }

        Assert.False(BayWays.Refuses(setup, After(Ps2bbl, Two + "LK_L1_E1 = $OSDSYS\r\n")));
        Assert.False(BayWays.Sure(Unread(setup, Ps2bbl)));
        Assert.False(BayWays.Sure(setup with { Card2 = true }));
        Assert.True(BayWays.Removing(setup, ["mc0:/FMCBD-1.953"]).Refused);

        // Nor where it was behind something else then: the stick's program may be there now.
        Assert.False(BayWays.Sure(Store(Past, "LK_AUTO_E1 = mass:/x.elf\r\nLK_AUTO_E2 = " + OnCard + "\r\n", BayItem(N))));

        // Nor from the stick, once that is out.
        Assert.False(BayWays.Sure(Store(Past, "LK_AUTO_E1 = mass:/FMCBD-1.966/FMCB.ELF\r\n", BayItem(N))));
        Assert.False(BayWays.Sure(Store(Past, "LK_AUTO_E1 = " + OnCard + "\r\nLK_AUTO_E2 = usb:/FMCBD-1.966/FMCB.ELF\r\n", BayItem(N))));

        // A yes for a start by the changed buttons holds for those, so it is asked for once more.
        (string, string)[] menus = [(Ps2bbl, "LK_AUTO_E1 = " + Older + "\r\n"), (Card1, BayItem(N))];
        var known = Yes("launcher", "+OPL2", Past, (Ps2bbl, Two), (Card1, BayItem(N)));
        var next = Ps2("launcher", "+OPL2", "300", Past, menus);
        var asked = OplStarts.Judge(next, known);
        Assert.Equal(OplStart.Started, asked.Verdict);
        Assert.True(BayWays.Sure(Apps(next) with { ProvenLaunchers = OplStarts.Proven(Yes(next, asked)) }));

        // Not so by the same ones, nor for Free HDBoot, which PS2BBL doesn't start.
        Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Past, (Ps2bbl, Two), (Card1, BayItem(N))), known).Verdict);
        var disk = Yes("launcher", "+OPL2", Past, (Ps2bbl, Two), OnDisk);
        Assert.Equal(OplStart.Proven, OplStarts.Judge(Ps2("launcher", "+OPL2", "300", Past, menus[0], OnDisk), disk).Verdict);
    }

    // Within 128 GiB wLaunchELF's start counts as well, without a question, so nothing says that PS2BBL gets to FreeMcBoot.
    [Fact]
    public void WithoutAYesNothingSaysThatPs2bblGetsToTheLauncher()
    {
        var setup = Store(Near, StoreButtons, BayItem(N));
        Assert.Equal(["FreeMcBoot"], setup.ProvenLaunchers.Select(proof => proof.Launcher));
        Assert.False(BayWays.Sure(setup));
        var other = setup.With(After(Ps2bbl, StoreButtons + "LK_L2_E1 = mc0:/BOOT/loadout-bay.elf\r\n"));
        Assert.True(BayWays.Refuses(other, After(Ps2bbl, StoreButtons)));
    }

    // PS2BBL has a button of its own too: which of the two did it isn't known.
    [Fact]
    public void OfTwoEachIsJudgedAsIfItAloneDidIt()
    {
        // FreeMcBoot reads the new partition, and PS2BBL found it in the old one: without that neither may start.
        const string Both = "LK_AUTO_E1 = " + FmcbInN + "\r\nLK_AUTO_E2 = " + FmcbInP + "\r\nLK_L2_E1 = " + N + "\r\n";
        var setup = Store(Past, Both, BayItem(N));
        Assert.Equal(["FreeMcBoot", "PS2BBL"], setup.ProvenLaunchers.Where(proof => proof.OneOf).Select(proof => proof.Launcher).Order(StringComparer.Ordinal));
        Assert.True(BayWays.Sure(setup));
        Assert.NotNull(PartitionRemoval.Off(Part("+OPL"), setup));

        // From the card it was reached, if it did it, and if it didn't, PS2BBL's own button is the way.
        setup = Store(Past, StoreButtons + "LK_L2_E1 = " + N + "\r\n", BayItem(N, P));
        Assert.True(BayWays.Sure(setup));
        Assert.Null(PartitionRemoval.Off(Part("+OPL"), setup));
        Assert.True(BayWays.Refuses(setup, After(Ps2bbl, StoreButtons)));
        Assert.True(BayWays.Refuses(setup, After(Card1, NoItem)));
    }

    // ---- The same launcher on both cards ----

    [Fact]
    public void OneOfTwoCardsThatIsOutMayHaveBeenTheOne()
    {
        (string, string)[] cards = [(Card1, BayItem(N, P)), (Card2, BayItem(N, P))];
        var seen = Yes("launcher", "+OPL2", Past, cards);
        SetupSnapshot Read(params (string, string)[] menus) => Apps(Ps2("tag", "+OPL2", "300", Past, menus)) with { ProvenLaunchers = OplStarts.Proven(seen) };
        Assert.Null(PartitionRemoval.Off(Part("+OPL"), Read(cards)));
        Assert.NotNull(PartitionRemoval.Off(Part("+OPL"), Read(cards[0])));
        Assert.NotNull(PartitionRemoval.Off(Part("+OPL"), Read(cards[1])));

        // Within 128 GiB, where one with a driver is among several.
        (string, string)[] several = [(OsdMenu, Items(("Loadout Bay", ["hdd0:+OPL2" + BayFile]))), (Card1, BayItem(N)), (Card2, BayItem(N))];
        SetupSnapshot Some(params (string, string)[] menus) => Apps(Ps2("tag", "+OPL2", "300", Near, menus)) with { ProvenLaunchers = OplStarts.Proven(Seen("launcher", "+OPL2", Near, several)) };
        Assert.True(BayWays.Sure(Some(several)));
        Assert.False(BayWays.Sure(Some(several[..2])));

        // And where only one launcher asks, both reach it.
        seen = Seen("launcher", "+OPL2", Near, cards);
        Assert.Null(PartitionRemoval.Off(Part("+OPL"), Apps(Ps2("tag", "+OPL2", "300", Near, cards[0])) with { ProvenLaunchers = OplStarts.Proven(seen) }));
    }

    // The second card came later, and its menu doesn't start Loadout Bay.
    [Fact]
    public void TheOtherCardIsToldToComeOutWhereThatHelps()
    {
        const string Advice = "FreeMcBoot is on both memory cards, and Loadout can't tell which one starts Loadout Bay. Take out the one you don't start the PS2 with, then Connect again.";
        var seen = Yes("launcher", "+OPL2", Past, (Card1, BayItem(N, P)));
        SetupSnapshot Read(params (string, string)[] menus) => Apps(Ps2("tag", "+OPL2", "300", Past, menus)) with { ProvenLaunchers = OplStarts.Proven(seen) };
        Assert.Null(PartitionRemoval.Off(Part("+OPL"), Read((Card1, BayItem(N, P)))));
        Assert.Null(PartitionRemoval.Off(Part("+OPL"), Read((Card1, BayItem(N, P)), (Card2, BayItem(N, P)))));
        Assert.Equal(Advice, PartitionRemoval.Off(Part("+OPL"), Read((Card1, BayItem(N, P)), (Card2, NoItem))));

        // Not where it wouldn't help: nothing was seen to start from the new one, and the old one is the sure way, whichever cards are in.
        Assert.Equal(
            "Loadout Bay could no longer be started: keep +OPL, or add Loadout Bay to a start-up menu first.",
            PartitionRemoval.Off(
                Part("+OPL"), Read((Card1, Menu(("Loadout Bay", [N, P]), ("Other", ["hdd0:__common:pfs:/x.elf"]))), (Card2, NoItem)) with { ProvenLaunchers = [] }));
    }

    // ---- Within 128 GiB, a launcher nobody saw read the hard disk ----

    [Fact]
    public void WhereSeveralAskOneThatNamesNothingElseOnTheHardDiskIsntProvenByItself()
    {
        const string Buttons = "LK_L2_E1 = " + N + "\r\n";
        const string Other = "LK_R3_E1 = hdd0:__common:pfs:/x.elf\r\n";
        (string, string) card = (OsdMenu, Items(("Loadout Bay", ["hdd0:+OPL2" + BayFile])));
        SetupSnapshot Read(params (string, string)[] menus) => Apps(Ps2("tag", "+OPL2", "300", Near, menus)) with { ProvenLaunchers = OplStarts.Proven(Seen("launcher", "+OPL2", Near, menus)) };

        // PS2BBL has builds without a driver. One of the two started it, so while both can, that is sure, and neither may go.
        var seen = Seen("launcher", "+OPL2", Near, (Ps2bbl, Buttons), card);
        Assert.Equal(OplStart.Proven, seen.Verdict);
        Assert.Empty(Launchers(seen));
        Assert.Equal(["OSDMenu", "PS2BBL"], OneOf(seen));
        Assert.Equal(["PS2BBL"], Launchers(Seen("launcher", "+OPL2", Near, (Ps2bbl, Buttons + Other), card)));

        // One that can alone have done it is proven, one beside a file that may have isn't.
        Assert.Equal(["PS2BBL"], Launchers(Seen("launcher", "+OPL2", Near, (Ps2bbl, Buttons))));
        (string, string) mbr = (Osdmbr, "boot_cross = hdd0:+OPL2" + BayFile + "\r\n");
        seen = Seen("launcher", "+OPL2", Near, (Ps2bbl, Buttons), mbr);
        Assert.Empty(Launchers(seen));
        Assert.Equal(["OSDMenu MBR", "PS2BBL"], OneOf(seen));
        Assert.False(BayWays.Sure(Read((Ps2bbl, Buttons), mbr)));

        // The card's FreeMcBoot names another program there, PS2BBL doesn't: only the first may be the one way left.
        (string, string) proven = (Card1, Menu(("Loadout Bay", [N]), ("Other", ["hdd0:__common:pfs:/x.elf"])));
        var both = Read(proven, (FreeHdBootCnf, BayItem(N)));
        Assert.False(BayWays.Refuses(both, After(FreeHdBootCnf, NoItem)));
        both = Read((Card1, BayItem(N)), (FreeHdBootCnf, BayItem(N)));
        Assert.True(BayWays.Sure(both));
        Assert.True(BayWays.Refuses(both, After(FreeHdBootCnf, NoItem)));
        Assert.False(BayWays.Refuses(both, After(Card1, NoItem)));

        // A later start with that one alone is its proof.
        var later = OplStarts.Judge(Ps2("launcher", "+OPL2", "400", Near, (Ps2bbl, Buttons)), Seen("launcher", "+OPL2", Near, (Ps2bbl, Buttons), card));
        Assert.Equal(["PS2BBL"], Launchers(later));
    }
}
