using Loadout.Bay;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class MenuPathsTests
{
    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string FunTunaCnf = "mc0:/BOOT/FUNTUNA.CNF";

    private const string Ps2bblCard = "mc0:/SYS-CONF/PS2BBL.INI";

    private const string OsdMenuCnf = "mc0:/SYS-CONF/OSDMENU.CNF";

    private static readonly PathRow NoRow = new(PathDevice.None, string.Empty, string.Empty);

    private static SetupSnapshot FreeHdBootPs2() =>
        Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "launch=hdd0:__common/BOOT/BOOT.ELF\nlaunch=hdd0:PP.SLUS-20002.GAME/X.ELF\n", FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)));

    private static MenuPaths FreeHdBoot() => For(FreeHdBootPs2());

    // A launcher's file on a memory card of a PS2 that doesn't start from its hard disk.
    private static SetupSnapshot OnCard(string kind, string path, string text) => Snapshot(LaunchersInfo("0", kind + "|" + path), FileOf(path, text));

    private static MenuPaths For(SetupSnapshot snapshot, string? button = null) => new(Assert.Single(StartupMenus.Of(snapshot).Menus), snapshot, button);

    private static PathRow Row(PathDevice device, string path, string partition = "") => new(device, partition, path);

    private static PathCheck[] Checks(params PathState[] states) =>
        [.. states.Select(state => new PathCheck(state, state == PathState.Found ? string.Empty : "Sentence " + state + ".", state == PathState.FoundAs ? "myapp.elf" : string.Empty))];

    [Fact]
    public void TheDialogSaysWhatTheLauncherDoesWithThePaths()
    {
        var paths = FreeHdBoot();
        Assert.Equal("Add \"My app\" to Free HDBoot's menu", paths.Title("My app"));
        Assert.Equal("Free HDBoot tries these in order and starts the first one it finds. Type each file's folders and name as they are on the PS2.", paths.Body);
        Assert.Equal("For example APPS/WLE/WLE.ELF. Names hold letters, digits, spaces and _ . - + ( ); / goes between folders; the file's name ends in .elf.", MenuPaths.Hint);
        Assert.Equal(3, MenuPaths.RowCount);
        var ps2bbl = For(OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = " + OplItem + "\r\n"), "R1");
        Assert.Equal("Let PS2BBL start another program on R1", ps2bbl.Title("MYAPP.ELF"));
        Assert.Equal("PS2BBL tries these in order and starts the first one it finds. Type each file's folders and name as they are on the PS2.", ps2bbl.Body);
    }

    [Fact]
    public void TheHardDiskIsOfferedOnlyWhereTheLauncherStartsFromIt()
    {
        Assert.Equal(
            [PathDevice.MemoryCard1, PathDevice.MemoryCard2, PathDevice.EitherCard, PathDevice.UsbStick, PathDevice.HardDisk],
            FreeHdBoot().Devices);
        Assert.Equal(string.Empty, FreeHdBoot().DevicesNote);
        Assert.Equal(["Memory card 1", "Memory card 2", "Either memory card", "USB stick", "Hard disk", "None"],
            new[] { PathDevice.MemoryCard1, PathDevice.MemoryCard2, PathDevice.EitherCard, PathDevice.UsbStick, PathDevice.HardDisk, PathDevice.None }.Select(MenuPaths.DeviceText));

        var card = For(OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS")));
        Assert.DoesNotContain(PathDevice.HardDisk, card.Devices);
        Assert.Equal("FreeMcBoot on memory card 1 starts nothing from the hard disk, so the hard disk isn't offered.", card.DevicesNote);

        var funTuna = For(OnCard("funtuna", FunTunaCnf, MenuText("Browser|OSDSYS", "Hard disk browser|hdd0:__common:pfs:/BOOT/BOOT.ELF")));
        Assert.DoesNotContain(PathDevice.HardDisk, funTuna.Devices);
        Assert.Equal("FunTuna has no hard disk support, so the hard disk isn't offered.", funTuna.DevicesNote);

        // A card's file that already starts something from the hard disk may start more from there.
        Assert.Contains(PathDevice.HardDisk, For(OnCard("fmcb", Card1Fmcb, MenuText("Hard disk browser|hdd0:__common:pfs:/BOOT/BOOT.ELF"))).Devices);
    }

    [Fact]
    public void PartitionsAreOplsFirstThenTheOnesTheLaunchersNameNeverAGamesOne()
    {
        Assert.Equal(["+OPL", "__common", "__sysconf", "__system"], FreeHdBoot().Partitions);
    }

    [Fact]
    public void TheBoxesTakeOnlyTheCharactersLoadoutBayCanList()
    {
        foreach (var c in "AZaz09 _.-+()/")
        {
            Assert.True(MenuPaths.IsPathChar(c), c.ToString());
        }

        foreach (var c in ":\\?*\"<>|~,!&[]$éÄ\t")
        {
            Assert.False(MenuPaths.IsPathChar(c), c.ToString());
            Assert.False(MenuPaths.IsPartitionChar(c), c.ToString());
        }

        Assert.False(MenuPaths.IsPartitionChar('/'));
        Assert.True(MenuPaths.IsPartitionChar('+'));
    }

    [Theory]
    [InlineData("mc0:/APPS/MYAPP.ELF", PathDevice.MemoryCard1, "", "APPS/MYAPP.ELF")]
    [InlineData("  mc1:/MYAPP.ELF\r\n", PathDevice.MemoryCard2, "", "MYAPP.ELF")]
    [InlineData("mc?:/APPS/MYAPP.ELF", PathDevice.EitherCard, "", "APPS/MYAPP.ELF")]
    [InlineData("mass:/MYAPP.ELF", PathDevice.UsbStick, "", "MYAPP.ELF")]
    [InlineData("hdd0:__common:pfs:/APPS/MYAPP.ELF", PathDevice.HardDisk, "__common", "APPS/MYAPP.ELF")]
    public void PastingAWholeValueFillsTheRow(string text, PathDevice device, string partition, string path)
    {
        var (row, typed) = FreeHdBoot().Paste(text);
        Assert.Equal(new PathRow(device, partition, path), row);
        Assert.Null(typed);
    }

    [Fact]
    public void PastingAPathKeepsItAndAnythingElseIsRefused()
    {
        Assert.Equal((null, "APPS/MYAPP.ELF"), FreeHdBoot().Paste("APPS/MYAPP.ELF"));

        // The '/' before the box is fixed, so a pasted path's first one goes.
        Assert.Equal((null, "APPS/MYAPP.ELF"), FreeHdBoot().Paste("/APPS/MYAPP.ELF"));
        Assert.Equal((null, "APPS/MYAPP.ELF"), FreeHdBoot().Paste("APPS/MYAPP.ELF\r\n"));
        foreach (var text in new[] { "mass0:/X.ELF", "pfs0:/X.ELF", "C:\\PS2\\X.ELF", "hdd0:+OPL/APPS/X.ELF", "mc0:/X,ELF", "APPS/MY:APP.ELF" })
        {
            Assert.Equal((null, null), FreeHdBoot().Paste(text));
        }

        // Where the hard disk isn't offered, its value isn't taken either.
        Assert.Equal((null, null), For(OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS"))).Paste("hdd0:+OPL:pfs:/APPS/X.ELF"));

        // Where the partition box is a list to pick from, a partition it doesn't list isn't taken either.
        Assert.Equal((null, null), FreeHdBoot().Paste("hdd0:__foo:pfs:/APPS/X.ELF"));
        Assert.Equal(new PathRow(PathDevice.HardDisk, "+OPL", "APPS/X.ELF"), FreeHdBoot().Paste("hdd0:+OPL:pfs:/APPS/X.ELF").Row);
    }

    [Fact]
    public void APasteRefusedForARowsReasonSaysWhy()
    {
        var paths = FreeHdBoot();

        // A hard disk's value whose partition the list lacks: the list is what can be picked.
        Assert.Equal(
            "Loadout didn't paste it: the partition __foo isn't in the list. Choose a partition from the list, then type the path.",
            paths.PasteRefusal("hdd0:__foo:pfs:/APPS/X.ELF", PathDevice.MemoryCard1));
        Assert.Equal(
            "Loadout didn't paste it: the partition __foo isn't in the list. Choose a partition from the list, then type the path.",
            paths.PasteRefusal(" hdd0:__foo:pfs:/APPS/X.ELF\r\n", PathDevice.None));

        // A path into a row on None, which makes no value: the row's help.
        Assert.Equal("Choose a device first, or paste a whole path such as mc0:/APPS/WLE.ELF.", MenuPaths.NoDeviceHelp);
        Assert.Equal(MenuPaths.NoDeviceHelp, paths.PasteRefusal("APPS/MYAPP.ELF", PathDevice.None));

        // A paste taken says nothing, and nor does one that is no path at all.
        Assert.Null(paths.PasteRefusal("hdd0:+OPL:pfs:/APPS/X.ELF", PathDevice.None));
        Assert.Null(paths.PasteRefusal("APPS/MYAPP.ELF", PathDevice.MemoryCard1));
        Assert.Null(paths.PasteRefusal("mc0:/APPS/MYAPP.ELF", PathDevice.None));
        Assert.Null(paths.PasteRefusal("C:\\PS2\\X.ELF", PathDevice.MemoryCard1));
    }

    [Fact]
    public void ARowIsOnOnlyWhenTheOneAboveItIsFilled()
    {
        var paths = FreeHdBoot();
        PathRow[] rows = [Row(PathDevice.MemoryCard1, string.Empty), Row(PathDevice.UsbStick, "X.ELF"), Row(PathDevice.UsbStick, "Y.ELF")];
        Assert.Equal([true, false, false], Enumerable.Range(0, 3).Select(at => MenuPaths.IsOn(rows, at)));
        rows[0] = Row(PathDevice.MemoryCard1, "APPS/MYAPP.ELF");
        Assert.Equal([true, true, true], Enumerable.Range(0, 3).Select(at => MenuPaths.IsOn(rows, at)));
        rows[1] = NoRow;
        Assert.Equal([true, true, false], Enumerable.Range(0, 3).Select(at => MenuPaths.IsOn(rows, at)));
        Assert.Equal(["mc0:/APPS/MYAPP.ELF"], MenuPaths.Values(rows));
    }

    [Fact]
    public void TheLineShowsTheValuesAsTheyWillBeWritten()
    {
        var paths = FreeHdBoot();
        PathRow[] rows = [Row(PathDevice.MemoryCard1, "APPS/MYAPP.ELF"), Row(PathDevice.UsbStick, "MYAPP.ELF"), Row(PathDevice.HardDisk, "APPS/MYAPP.ELF", "+OPL")];
        Assert.Equal("In FREEHDB.CNF: mc0:/APPS/MYAPP.ELF, mass:/MYAPP.ELF, hdd0:+OPL:pfs:/APPS/MYAPP.ELF", paths.View(rows, null).Values);
        Assert.Equal(["mc0:/APPS/MYAPP.ELF", "mass:/MYAPP.ELF", "hdd0:+OPL:pfs:/APPS/MYAPP.ELF"], MenuPaths.Values(rows));
        Assert.Equal(string.Empty, paths.View([Row(PathDevice.MemoryCard1, string.Empty), NoRow, NoRow], null).Values);
    }

    [Theory]
    [InlineData("APPS/MYAPP.ELF", "", true)]
    [InlineData("MYAPP.elf", "", true)]
    [InlineData("APPS/MY APP (2)+_-.Elf", "", true)]
    [InlineData("", "", false)]
    [InlineData("APPS/", "", false)]
    [InlineData("APPS/MYAPP", "", false)]
    [InlineData("APPS/MYAPP.ELF.", "", false)]
    [InlineData("APPS/conf_opl.cfg", "", false)]
    [InlineData("APPS//MYAPP.ELF", "Path 1: a name goes between each two /.", false)]
    [InlineData("/APPS/MYAPP.ELF", "Path 1: a name goes between each two /.", false)]
    [InlineData("APPS./MYAPP.ELF", "Path 1: a name can't end in . or a space.", false)]
    [InlineData("APPS /MYAPP.ELF", "Path 1: a name can't end in . or a space.", false)]
    [InlineData("../MYAPP.ELF", "Path 1: a name can't end in . or a space.", false)]
    public void APathIsReadyOnlyWhenTheGuardWouldReadItAndItNamesAnElf(string path, string problem, bool ready)
    {
        var view = FreeHdBoot().View([Row(PathDevice.MemoryCard1, path), NoRow, NoRow], null);
        Assert.Equal(ready, view.CanConfirm);
        Assert.Equal("_Add", view.ConfirmLabel);
        Assert.Equal(problem, view.Note);
        Assert.False(view.NoteIsWarning);
    }

    [Fact]
    public void LengthsAndPartitionsAreHeldToWhatTheGuardReads()
    {
        var paths = FreeHdBoot();
        var name65 = new string('N', 61) + ".ELF";
        Assert.Equal("Path 1: a name holds 64 characters at most.", paths.View([Row(PathDevice.UsbStick, name65), NoRow, NoRow], null).Note);
        var long250 = new string('A', 63) + "/" + new string('B', 63) + "/" + new string('C', 63) + "/" + new string('D', 54) + ".ELF";
        Assert.True(paths.View([Row(PathDevice.UsbStick, long250[1..]), NoRow, NoRow], null).CanConfirm);
        Assert.Equal(
            "Path 1 is too long: a launcher reads 255 characters at most.",
            paths.View([Row(PathDevice.UsbStick, long250), NoRow, NoRow], null).Note);
        Assert.Equal(249, MenuPaths.PathRoom(Row(PathDevice.UsbStick, string.Empty)));
        Assert.Equal(240, MenuPaths.PathRoom(Row(PathDevice.HardDisk, string.Empty, "+OPL")));

        Assert.False(paths.View([Row(PathDevice.HardDisk, "APPS/X.ELF"), NoRow, NoRow], null).CanConfirm);
        Assert.Equal(
            "Path 1: a partition whose name starts with PP. holds a game, not a program.",
            paths.View([Row(PathDevice.HardDisk, "X.ELF", "PP.SLUS-20002.GAME"), NoRow, NoRow], null).Note);
        Assert.Equal(
            "Path 1: a name can't end in . or a space.",
            paths.View([Row(PathDevice.HardDisk, "X.ELF", "+OPL."), NoRow, NoRow], null).Note);
        Assert.Equal(
            "Path 1: a partition's name holds 32 characters at most.",
            paths.View([Row(PathDevice.HardDisk, "X.ELF", new string('P', 33)), NoRow, NoRow], null).Note);
        Assert.True(paths.View([Row(PathDevice.HardDisk, "X.ELF", new string('P', 32)), NoRow, NoRow], null).CanConfirm);
    }

    [Fact]
    public void ARowGivenADeviceButNoPathSaysWhatToDo()
    {
        // Path 2 or 3 with a device chosen and nothing typed: the button stays off, and the note says why.
        var paths = FreeHdBoot();
        var view = paths.View([Row(PathDevice.MemoryCard1, "APPS/MYAPP.ELF"), Row(PathDevice.UsbStick, string.Empty), NoRow], null);
        Assert.Equal(("Path 2: type a path or choose None.", false, false), (view.Note, view.CanConfirm, view.NoteIsWarning));
        Assert.Equal("In FREEHDB.CNF: mc0:/APPS/MYAPP.ELF", view.Values);
        Assert.Equal(
            "Path 3: type a path or choose None.",
            paths.View([Row(PathDevice.MemoryCard1, "APPS/MYAPP.ELF"), Row(PathDevice.UsbStick, "MYAPP.ELF"), Row(PathDevice.EitherCard, string.Empty)], null).Note);

        // Path 1 not typed yet says nothing, and a row set to None is left out.
        Assert.Equal(string.Empty, paths.View([Row(PathDevice.MemoryCard1, string.Empty), NoRow, NoRow], null).Note);
        Assert.True(paths.View([Row(PathDevice.MemoryCard1, "APPS/MYAPP.ELF"), Row(PathDevice.None, "X.ELF"), NoRow], null).CanConfirm);
    }

    [Fact]
    public void TwoRowsWithTheSameValueKeepTheButtonOff()
    {
        var view = FreeHdBoot().View([Row(PathDevice.UsbStick, "APPS/MYAPP.ELF"), Row(PathDevice.UsbStick, "apps/myapp.elf"), NoRow], null);
        Assert.Equal("Path 2 is the same as path 1.", view.Note);
        Assert.False(view.CanConfirm);

        // Either memory card and memory card 1 are two values, as the launcher tries both.
        Assert.True(FreeHdBoot().View([Row(PathDevice.EitherCard, "X.ELF"), Row(PathDevice.MemoryCard1, "X.ELF"), NoRow], null).CanConfirm);
    }

    [Fact]
    public void TheButtonChecksFirstThenAddsWhenEveryRowIsFound()
    {
        var paths = FreeHdBoot();
        PathRow[] rows = [Row(PathDevice.MemoryCard1, "APPS/MYAPP.ELF"), Row(PathDevice.UsbStick, "MYAPP.ELF"), NoRow];
        var unchecked_ = paths.View(rows, null);
        Assert.Equal(("_Add", true, false, string.Empty), (unchecked_.ConfirmLabel, unchecked_.CanConfirm, unchecked_.AddsNow, unchecked_.Note));

        var checking = paths.View(rows, null, checking: true);
        Assert.Equal(("_Add", false, "Checking on the PS2…"), (checking.ConfirmLabel, checking.CanConfirm, checking.Note));

        var found = paths.View(rows, Checks(PathState.Found, PathState.Found));
        Assert.True(found.AddsNow);
        Assert.True(found.CanConfirm);
        Assert.False(found.AddsAsChecked || unchecked_.AddsAsChecked || checking.AddsAsChecked);
    }

    [Fact]
    public void OneFoundAddsWithAPlainNoteAndNoneCheckableOffersAddAnyway()
    {
        var paths = FreeHdBoot();
        PathRow[] rows = [Row(PathDevice.MemoryCard1, "APPS/MYAPP.ELF"), Row(PathDevice.UsbStick, "MYAPP.ELF"), NoRow];

        // One found: the launcher starts the item now, so the button stays Add (adding as checked) and the others' sentences
        // are a plain note.
        var some = paths.View(rows, Checks(PathState.Found, PathState.NotFound));
        Assert.Equal(("_Add", true, false, false, true), (some.ConfirmLabel, some.CanConfirm, some.AddsNow, some.NoteIsWarning, some.AddsAsChecked));
        Assert.Equal("Sentence NotFound. Free HDBoot skips a path it doesn't find and tries the next.", some.Note);

        // A device that's out can't be checked: no refusal, as the file may be there.
        var cant = paths.View(rows, Checks(PathState.CantCheck, PathState.NotFound));
        Assert.Equal(("_Add anyway", true), (cant.ConfirmLabel, cant.CanConfirm));
        Assert.Equal("Sentence CantCheck. Sentence NotFound. Free HDBoot shows the item only when it finds one of its files.", cant.Note);
        Assert.Equal("_Add anyway", paths.View(rows, Checks(PathState.CantCheck, PathState.CantCheck)).ConfirmLabel);
        Assert.Equal(("_Add", true), (paths.View(rows, Checks(PathState.Found, PathState.FoundAs)).ConfirmLabel, paths.View(rows, Checks(PathState.Found, PathState.CantCheck)).AddsAsChecked));
        Assert.Equal("Sentence CantCheck. Free HDBoot skips a path it doesn't find and tries the next.", paths.View(rows, Checks(PathState.Found, PathState.CantCheck)).Note);
        Assert.True(cant.AddsAsChecked);
    }

    [Fact]
    public void NoneFoundWhereEveryRowWasCheckedIsRefusedWithWhatToDo()
    {
        var paths = FreeHdBoot();
        PathRow[] rows = [Row(PathDevice.MemoryCard1, "APPS/MYAPP.ELF"), Row(PathDevice.UsbStick, "MYAPP.ELF"), NoRow];
        // A row found in other capitals never gets the none-found words: the way out is its Use link. Every row not found
        // says what the check saw there, in the rows' order.
        var none = paths.View(rows, Checks(PathState.NotFound, PathState.FoundAs));
        Assert.Equal(("_Add", true, false, true, false), (none.ConfirmLabel, none.CanConfirm, none.AddsNow, none.NoteIsWarning, none.AddsAsChecked));
        Assert.Equal("Sentence NotFound. Sentence FoundAs. Choose Use myapp.elf, or check the paths.", none.Note);
        Assert.Equal("Sentence FoundAs. Choose Use myapp.elf, or check the path.", paths.View([rows[0], NoRow, NoRow], Checks(PathState.FoundAs)).Note);

        // Every row checked and none found: what each row saw, then the refusal, which no longer asks to put in a card or
        // stick that is in (a device that's out is Can't check, never a refusal).
        PathCheck[] noPartition = [new(PathState.NotFound, "Sentence NoPartition.") { NoPartition = true }, new(PathState.NotFound, "Memory card 1 has no folder APPS.")];
        Assert.Equal(
            "Sentence NoPartition. Memory card 1 has no folder APPS. Loadout doesn't find any of these files on the PS2, and Free HDBoot hides an item none of whose files is there. "
                + "Check the paths and choose Add again.",
            paths.View(rows, noPartition).Note);
        Assert.Equal(
            "Sentence NotFound. Loadout doesn't find this file on the PS2, and Free HDBoot hides an item none of whose files is there. Check the path and choose Add again.",
            paths.View([rows[0], NoRow, NoRow], Checks(PathState.NotFound)).Note);

        // OSDMenu and PS2BBL don't hide an item: they can't start it.
        var osd = For(OnCard("fmcb", OsdMenuCnf, "name_OSDSYS_ITEM_1 = Browser\r\npath1_OSDSYS_ITEM_1 = OSDSYS\r\n"));
        Assert.Equal(
            "Sentence NotFound. Loadout doesn't find this file on the PS2, and OSDMenu can't start an item none of whose files is there. Check the path and choose Add again.",
            osd.View([rows[0], NoRow, NoRow], Checks(PathState.NotFound)).Note);
        var ps2bbl = For(OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = " + OplItem + "\r\n"), "R1");
        Assert.Equal(
            "Sentence NotFound. Loadout doesn't find this file on the PS2, and PS2BBL can't start R1's program while none of its files is there. Check the path and choose Add again.",
            ps2bbl.View([rows[0], NoRow, NoRow], Checks(PathState.NotFound)).Note);
        Assert.Equal("Sentence CantCheck. PS2BBL starts R1's program only when it finds one of its files.", ps2bbl.View([rows[0], NoRow, NoRow], Checks(PathState.CantCheck)).Note);
        Assert.Equal("Sentence CantCheck. OSDMenu starts the item only when it finds one of its files.", osd.View([rows[0], NoRow, NoRow], Checks(PathState.CantCheck)).Note);
    }

    [Fact]
    public void ACheckThatCouldntRunSaysWhyAndChecksAgain()
    {
        var paths = FreeHdBoot();
        PathRow[] rows = [Row(PathDevice.MemoryCard1, "APPS/MYAPP.ELF"), NoRow, NoRow];
        var cases = new (PathsTrouble Trouble, string Note)[]
        {
            (PathsTrouble.Unreachable, "Couldn't reach Loadout Bay, so Loadout couldn't check the files."),
            (PathsTrouble.Silent, BaySearch.OnButSilent),
            (PathsTrouble.Installing, "Loadout Bay is installing a game. Try again when it's done."),
            (PathsTrouble.Reading, "Loadout Bay is busy. Installed Games is reading from it. Try again when it's done."),
            (PathsTrouble.AppsBusy, "Loadout Bay is busy. The Apps page is using it. Try again when it's done."),
        };
        foreach (var (trouble, note) in cases)
        {
            var view = paths.View(rows, null, trouble: trouble);
            Assert.Equal((note, true, "_Add", true, false), (view.Note, view.NoteIsWarning, view.ConfirmLabel, view.CanConfirm, view.AddsNow));
        }
    }

    [Fact]
    public void AStatesWordsAreShortAndItsLinkUsesTheNameFound()
    {
        Assert.Equal("Found", new PathCheck(PathState.Found, string.Empty).Text);
        Assert.Equal("Not found", new PathCheck(PathState.NotFound, "x").Text);
        Assert.Equal("Can't check", new PathCheck(PathState.CantCheck, "x").Text);
        Assert.Equal("Found as myapp.elf", new PathCheck(PathState.FoundAs, "x", "myapp.elf").Text);
        Assert.Equal("Use myapp.elf", new PathCheck(PathState.FoundAs, "x", "myapp.elf").Use);
        Assert.Null(new PathCheck(PathState.NotFound, "x").Use);
        Assert.Equal("APPS/myapp.elf", MenuPaths.UseName("APPS/MYAPP.ELF", "myapp.elf"));
        Assert.Equal("myapp.elf", MenuPaths.UseName("MYAPP.ELF", "myapp.elf"));
    }

    [Fact]
    public async Task TheCheckListsEachFilesFolderAndTellsEachStateByTheDevicesCaseRule()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithFile("mc0:/APPS/MYAPP.ELF", [1])
            .WithFile("mc1:/APPS/myapp.elf", [1])
            .WithFile("mass0:/APPS/myapp.elf", [1])
            .WithFile("hdd0:+OPL/APPS/X/x.elf", [1]);
        var paths = FreeHdBoot();
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        async Task<PathCheck> One(PathRow row) => Assert.Single(await paths.CheckAsync(client, [row, NoRow, NoRow], CancellationToken.None));

        // A memory card and the hard disk tell capitals apart; the stick doesn't.
        Assert.Equal(PathState.Found, (await One(Row(PathDevice.MemoryCard1, "APPS/MYAPP.ELF"))).State);
        Assert.Equal(PathState.Found, (await One(Row(PathDevice.UsbStick, "APPS/MYAPP.ELF"))).State);
        Assert.Equal(PathState.Found, (await One(Row(PathDevice.HardDisk, "APPS/X/x.elf", "+OPL"))).State);
        var foundAs = await One(Row(PathDevice.MemoryCard2, "APPS/MYAPP.ELF"));
        Assert.Equal((PathState.FoundAs, "myapp.elf", "A memory card tells capitals apart, so Free HDBoot wouldn't find MYAPP.ELF."), (foundAs.State, foundAs.FoundName, foundAs.Sentence));
        Assert.Equal(
            "The hard disk tells capitals apart, so Free HDBoot wouldn't find X.ELF.",
            (await One(Row(PathDevice.HardDisk, "APPS/X/X.ELF", "+OPL"))).Sentence);

        // Either card: found on either is found.
        Assert.Equal(PathState.Found, (await One(Row(PathDevice.EitherCard, "APPS/MYAPP.ELF"))).State);

        var missing = await One(Row(PathDevice.MemoryCard1, "APPS/OTHER.ELF"));
        // Not found: what the check saw at the deepest folder there.
        Assert.Equal((PathState.NotFound, "APPS on memory card 1 holds MYAPP.ELF."), (missing.State, missing.Sentence));
        Assert.Equal("The USB stick has no folder NONE.", (await One(Row(PathDevice.UsbStick, "NONE/OTHER.ELF"))).Sentence);
        Assert.Equal("APPS on memory card 1 holds MYAPP.ELF. APPS on memory card 2 holds myapp.elf.", (await One(Row(PathDevice.EitherCard, "APPS/OTHER.ELF"))).Sentence);
        var noPartition = await One(Row(PathDevice.HardDisk, "APPS/X.ELF", "__foo"));
        Assert.Equal((PathState.NotFound, "The hard disk has no partition __foo.", true), (noPartition.State, noPartition.Sentence, noPartition.NoPartition));
        Assert.False(missing.NoPartition);
    }

    [Fact]
    public async Task ARowNotFoundSaysWhatTheCheckSawAtTheDeepestFolderThere()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk()
            .WithFile("mc0:/APPS/A.ELF", [1]).WithFile("mc0:/APPS/B.ELF", [1]).WithFile("mc0:/APPS/C.ELF", [1])
            .WithFile("mc0:/APPS/D.ELF", [1]).WithFile("mc0:/APPS/E.ELF", [1]).WithFile("mc0:/APPS/readme.txt", [1])
            .WithFile("mc1:/apps/x.elf", [1]).WithFile("mc1:/BOOT/BOOT.ELF", [1]).WithFile("mc1:/BOOT/OSDSYS.ELF", [1])
            .WithFile("mass0:/BOOT.ELF", [1])
            .WithFile("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", [1]);
        bay.PathFolders.Add("mc0:/EMPTY");
        bay.PathFolders.Add("mc0:/ONE");
        bay.PathFolders.Add("mc0:/ONE/WLE");
        bay.PathFolders.Add("mc0:/MANY");
        foreach (var folder in new[] { "A", "B", "C", "D", "E" })
        {
            bay.PathFolders.Add("mc0:/MANY/" + folder);
        }

        var paths = FreeHdBoot();
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        async Task<string> Seen(PathRow row)
        {
            var check = Assert.Single(await paths.CheckAsync(client, [row, NoRow, NoRow], CancellationToken.None));
            Assert.Equal(PathState.NotFound, check.State);
            return check.Sentence;
        }

        // The file's folder: its files, the programs first, three at most and how many more; or none.
        Assert.Equal("APPS on memory card 1 holds A.ELF, B.ELF, C.ELF and 3 more.", await Seen(Row(PathDevice.MemoryCard1, "APPS/WLE.ELF")));
        Assert.Equal("BOOT on memory card 2 holds BOOT.ELF and OSDSYS.ELF.", await Seen(Row(PathDevice.MemoryCard2, "BOOT/WLE.ELF")));
        Assert.Equal("EMPTY on memory card 1 holds no files.", await Seen(Row(PathDevice.MemoryCard1, "EMPTY/WLE.ELF")));
        Assert.Equal("The USB stick holds BOOT.ELF.", await Seen(Row(PathDevice.UsbStick, "WLE.ELF")));

        // A folder that holds only folders names them, the common slip of APPS/WLE.ELF for APPS/WLE/WLE.ELF.
        Assert.Equal("ONE on memory card 1 holds no files, only the folder WLE.", await Seen(Row(PathDevice.MemoryCard1, "ONE/WLE.ELF")));
        Assert.Equal("Memory card 2 holds no files, only the folders BOOT and apps.", await Seen(Row(PathDevice.MemoryCard2, "WLE.ELF")));
        Assert.Equal("MANY on memory card 1 holds no files, only the folders A, B, C and 2 more.", await Seen(Row(PathDevice.MemoryCard1, "MANY/WLE.ELF")));

        // A folder that isn't there: the deepest one that is, and the folder it lacks, with one in other capitals named.
        Assert.Equal("APPS on memory card 1 has no folder WLE.", await Seen(Row(PathDevice.MemoryCard1, "APPS/WLE/SUB/WLE.ELF")));
        Assert.Equal("Memory card 2 has no folder APPS, only apps.", await Seen(Row(PathDevice.MemoryCard2, "APPS/X.ELF")));
        Assert.Equal("APPS in the hard disk's partition +OPL has no folder WLE.", await Seen(Row(PathDevice.HardDisk, "APPS/WLE/WLE.ELF", "+OPL")));
        Assert.Equal("The hard disk's partition +OPL has no folder NOPE.", await Seen(Row(PathDevice.HardDisk, "NOPE/WLE.ELF", "+OPL")));

        // The view says each one under the rows, then the refusal.
        PathRow[] rows = [Row(PathDevice.MemoryCard2, "APPS/X.ELF"), Row(PathDevice.UsbStick, "WLE.ELF"), NoRow];
        var view = paths.View(rows, await paths.CheckAsync(client, rows, CancellationToken.None));
        Assert.Equal(
            "Memory card 2 has no folder APPS, only apps. The USB stick holds BOOT.ELF. Loadout doesn't find any of these files on the PS2, and Free HDBoot hides an item none of whose files is there. Check the paths and choose Add again.",
            view.Note);
    }

    [Fact]
    public void ARowIsNamedForScreenReadersByItsLabelAndValue()
    {
        Assert.Equal("Path 1: mc0:/APPS/WLE.ELF", MenuPaths.Named(Row(PathDevice.MemoryCard1, "APPS/WLE.ELF"), 0));
        Assert.Equal("Path 2: hdd0:+OPL:pfs:/APPS/X.ELF", MenuPaths.Named(Row(PathDevice.HardDisk, "APPS/X.ELF", "+OPL"), 1));
        Assert.Equal("Path 2: USB stick, no path yet", MenuPaths.Named(Row(PathDevice.UsbStick, string.Empty), 1));
        Assert.Equal("Path 3: None", MenuPaths.Named(NoRow, 2));
    }

    [Fact]
    public void ThePartitionBoxIsAListWhereTheReadSawTheHardDiskAndTypedOnlyWhereItDidnt()
    {
        Assert.True(FreeHdBoot().PartitionsListed);
        const string none = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=\nopl_free=0\napa_jail=0\nlauncher=fmcb|" + Card1Fmcb + "\n";
        Assert.False(For(Snapshot(none, FileOf(Card1Fmcb, MenuText("Browser|OSDSYS")))).PartitionsListed);
        Assert.Equal("Partition on the hard disk", MenuPaths.PartitionName);
    }

    [Fact]
    public async Task APartitionThatIsntThereIsMissingWhereverTheReadSawAHardDisk()
    {
        // A hard disk without OPL's partition: Free HDBoot's own file read from it says the disk is in.
        const string noOpl = "romver=0160EC20020319\nhdd_boot=1\nopl_partition=\nopl_free=0\napa_jail=0\nlauncher=fmcb|" + FreeHdBootCnf + "\n";
        var disk = For(Snapshot(noOpl, FileOf(FreeHdBootCnf, MenuText("Browser|OSDSYS"))));
        using var bay = new FakeLoadoutBay();
        bay.PathFolders.Add("hdd0:__sysconf");
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var check = Assert.Single(await disk.CheckAsync(client, [Row(PathDevice.HardDisk, "APPS/X.ELF", "__foo"), NoRow, NoRow], CancellationToken.None));
        Assert.Equal((PathState.NotFound, "The hard disk has no partition __foo.", true), (check.State, check.Sentence, check.NoPartition));

        // No sign of a hard disk in the read: it may be out.
        const string none = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=\nopl_free=0\napa_jail=0\nlauncher=fmcb|" + Card1Fmcb + "\n";
        var card = For(Snapshot(none, FileOf(Card1Fmcb, MenuText("Browser|OSDSYS"))));
        var unknown = Assert.Single(await card.CheckAsync(client, [Row(PathDevice.HardDisk, "APPS/X.ELF", "__foo"), NoRow, NoRow], CancellationToken.None));
        Assert.Equal((PathState.CantCheck, "Loadout couldn't check X.ELF: the hard disk isn't in the PS2.", false), (unknown.State, unknown.Sentence, unknown.NoPartition));
    }

    [Fact]
    public async Task EitherCardWithOneOutIsntCheckedUnlessTheOtherHoldsTheFile()
    {
        // Memory card 1 holds the name in other capitals and memory card 2 is out: the launcher may find it on card 2.
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile("mc0:/APPS/myapp.elf", [1]);
        var paths = FreeHdBoot();
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var check = Assert.Single(await paths.CheckAsync(client, [Row(PathDevice.EitherCard, "APPS/MYAPP.ELF"), NoRow, NoRow], CancellationToken.None));
        Assert.Equal(
            (PathState.CantCheck, "A memory card tells capitals apart, so Free HDBoot wouldn't find MYAPP.ELF. Loadout couldn't check MYAPP.ELF: memory card 2 isn't in the PS2, or isn't formatted.", "Use myapp.elf"),
            (check.State, check.Sentence, check.Use));
        var view = paths.View([Row(PathDevice.EitherCard, "APPS/MYAPP.ELF"), NoRow, NoRow], [check]);
        Assert.Equal(("_Add anyway", true, false), (view.ConfirmLabel, view.AddsAsChecked, view.NoteIsWarning));

        // Found exactly on the card that's in: found.
        using var exact = new FakeLoadoutBay().WithHardDisk().WithFile("mc0:/APPS/MYAPP.ELF", [1]);
        using var other = await LoadoutBayClient.ConnectAsync(Host, exact.Port);
        Assert.Equal(PathState.Found, Assert.Single(await paths.CheckAsync(other, [Row(PathDevice.EitherCard, "APPS/MYAPP.ELF"), NoRow, NoRow], CancellationToken.None)).State);
    }

    [Fact]
    public async Task ADeviceThatsOutCantBeCheckedNotMissing()
    {
        using var bay = new FakeLoadoutBay().WithHardDisk().WithFile("mc0:/APPS/OTHER.ELF", [1]);
        var paths = FreeHdBoot();
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var checks = await paths.CheckAsync(
            client,
            [Row(PathDevice.UsbStick, "MYAPP.ELF"), Row(PathDevice.MemoryCard2, "APPS/MYAPP.ELF"), Row(PathDevice.EitherCard, "APPS/MYAPP.ELF")],
            CancellationToken.None);

        Assert.Equal([PathState.CantCheck, PathState.CantCheck, PathState.CantCheck], checks.Select(check => check.State));
        Assert.Equal(
            [
                "Loadout couldn't check MYAPP.ELF: the USB stick isn't in the PS2.",
                "Loadout couldn't check MYAPP.ELF: memory card 2 isn't in the PS2, or isn't formatted.",
                "Loadout couldn't check MYAPP.ELF: memory card 2 isn't in the PS2, or isn't formatted.",
            ],
            checks.Select(check => check.Sentence));

        // Neither card in.
        using var both = new FakeLoadoutBay().WithHardDisk();
        using var other = await LoadoutBayClient.ConnectAsync(Host, both.Port);
        Assert.Equal(
            "Loadout couldn't check MYAPP.ELF: no formatted memory card is in the PS2.",
            Assert.Single(await paths.CheckAsync(other, [Row(PathDevice.EitherCard, "MYAPP.ELF"), NoRow, NoRow], CancellationToken.None)).Sentence);
    }
}
