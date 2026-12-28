using Loadout.Bay;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

/// <summary>What the Start-up menu tab says of a menu that starts programs from a partition OPL left.</summary>
public sealed partial class OplStartsTests
{
    private static IReadOnlyList<OplMenuNote> NotesOf(SetupSnapshot setup) => OplMenus.NotesOf(setup, StartupMenus.Of(setup).Menus[0]);

    private static OplMenuNote[] NotesOf(params (string Name, string[] Paths)[] items) =>
        [.. NotesOf(Apps(Ps2("tag", "+OPL2", "100", Near, (FreeHdBootCnf, Menu(items)))))];

    [Fact]
    public void ItCountsWhatStartsFromTheOldPartitionFirst()
    {
        Assert.Equal(
            [new OplMenuNote("2 items start programs from +OPL, which OPL no longer uses.", "Start them from +OPL2", "Free HDBoot's menu starts Open PS2 Loader and Loadout Bay from +OPL2 then.")],
            NotesOf(("Open PS2 Loader", [OplP]), ("Loadout Bay", [P]), ("Browser", ["OSDSYS"])));
        Assert.Equal(
            [new OplMenuNote("1 item starts a program from +OPL, which OPL no longer uses.", "Start it from +OPL2", "Free HDBoot's menu starts Loadout Bay from +OPL2 then.")],
            NotesOf(("Open PS2 Loader", [OplN, OplP]), ("Loadout Bay", [P])));

        // Its first path is another place's: it starts from there, and the old partition is only its next choice.
        Assert.Empty(NotesOf(("Loadout Bay", ["mass:/loadout-bay.elf", P])));
        Assert.Empty(NotesOf(("Open PS2 Loader", [OplN, OplP]), ("Loadout Bay", [N])));

        // Not in the partition OPL uses: nothing starts it from there.
        Assert.Empty(NotesOf(("wLE", ["hdd0:+OPL:pfs:/APPS/wLE/WLE.ELF"])));
    }

    [Fact]
    public void SeveralOldPartitionsAndButtonsAreNamed()
    {
        Assert.Equal(
            "2 items start programs from +OPL and +OPL0, which OPL no longer uses.",
            Assert.Single(NotesOf(("Open PS2 Loader", [OplP]), ("Loadout Bay", [P.Replace("+OPL", "+OPL0", StringComparison.Ordinal)]))).Text);
        var ps2bbl = Apps(Ps2("tag", "+OPL2", "100", Near, (Ps2bbl, "LK_AUTO_E1 = " + OplP + "\nLK_R1_E1 = " + P + "\nLK_L1_E1 = mass:/X.ELF\n")));
        Assert.Equal(("2 buttons start programs from +OPL, which OPL no longer uses.", "Start them from +OPL2"), (NotesOf(ps2bbl).Single().Text, NotesOf(ps2bbl).Single().Button));
    }

    // One menu kept in two files alike, as FreeMcBoot on both memory cards: what is in both counts once. Two items of one name in a file are two.
    [Fact]
    public void AMenuInTwoFilesAlikeIsCountedOnce()
    {
        var text = Menu(("Open PS2 Loader", [OplP]), ("Loadout Bay", [P]), ("Loadout Bay", [P]));
        var setup = Apps(Ps2("tag", "+OPL2", "100", Near, ("mc0:/SYS-CONF/FREEMCB.CNF", text), ("mc1:/SYS-CONF/FREEMCB.CNF", text)));
        Assert.Equal(2, Assert.Single(StartupMenus.Of(setup).Menus).Paths.Count);
        Assert.Equal("3 items start programs from +OPL, which OPL no longer uses.", NotesOf(setup)[0].Text);
    }

    // The same rule, asked of one old partition: whether Finish is at hand for a Loadout Bay that starts from there.
    [Fact]
    public void FinishIsAtHandForThePartitionAMenuStartsFrom()
    {
        var setup = Apps(Ps2("tag", "+OPL2", "100", Near, (FreeHdBootCnf, Menu(("Loadout Bay", [P])))));
        Assert.Equal((true, false, false), (OplMenus.CanFinish(setup, "+OPL"), OplMenus.CanFinish(setup, "+OPL0"), OplMenus.CanFinish(setup, "+OPL2")));
        Assert.False(OplMenus.CanFinish(With(setup, info => info with { ApaJail = true }), "+OPL"));
        Assert.False(OplMenus.CanFinish(With(setup, info => info with { OplSetting = OplSetting.Lost }), "+OPL"));
        Assert.False(OplMenus.CanFinish(Apps(Ps2("tag", "+OPL2", "100", Near, (FreeHdBootCnf, Menu(("wLE", ["hdd0:+OPL:pfs:/APPS/wLE/WLE.ELF"]))))), "+OPL"));
    }

    // X18: it keeps its three paths, and works.
    [Fact]
    public void AnItemWithoutAFreePlaceHasALineOfItsOwnWithoutTheButton()
    {
        string[] full = ["mass:/A.ELF", "mc?:/B.ELF", P];
        Assert.Equal([new OplMenuNote("Free HDBoot's item Loadout Bay still starts from the old partition. That works.")], NotesOf(("Loadout Bay", full)));
        Assert.Equal(
            [("1 item starts a program from +OPL, which OPL no longer uses.", "Start it from +OPL2"), ("Free HDBoot's item Loadout Bay still starts from the old partition. That works.", null)],
            NotesOf(("Open PS2 Loader", [OplP]), ("Loadout Bay", full)).Select(note => (note.Text, note.Button)));
    }

    [Fact]
    public void NothingIsSaidWhereNothingMayBeChanged()
    {
        var setup = Apps(Ps2("tag", "+OPL2", "100", Near, (FreeHdBootCnf, Menu(("Open PS2 Loader", [OplP])))));
        Assert.Single(NotesOf(setup));
        Assert.Empty(NotesOf(With(setup, info => info with { OplSetting = OplSetting.Lost })));
        Assert.Empty(NotesOf(With(setup, info => info with { OplSetting = OplSetting.Unread })));
        Assert.Empty(NotesOf(With(setup, info => info with { OplMove = null })));
        Assert.Empty(NotesOf(With(setup, info => info with { OplMove = info.OplMove! with { Now = OplMoveNow.Stopped } })));
        Assert.Empty(NotesOf(With(setup, info => info with { OplLeft = [] })));
        Assert.Empty(NotesOf(With(setup, info => info with { ApaJail = true })));

        // A menu Loadout doesn't change says why itself.
        var foreign = Apps(Ps2("tag", "+OPL2", "100", Near, (FreeHdBootCnf, NotStrict(Menu(("Open PS2 Loader", [OplP]))))));
        Assert.NotNull(StartupMenus.Of(foreign).Menus[0].ReadOnly);
        Assert.Empty(NotesOf(foreign));
    }
}
