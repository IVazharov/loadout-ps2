using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class GuardListTests
{
    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string NewItem = "hdd0:+OPL:pfs:/APPS/NEW/new.elf";

    private const string Ps2bblCard = "mc0:/SYS-CONF/PS2BBL.INI";

    private static readonly AddChoice New = new("New", "New", [NewItem], []);

    // CONSOLE_INFO with Free HDBoot's file and the guard keeping count files: OPL's, then made-up ones.
    private static string Info(int count, string launcher = "fmcb|" + FreeHdBootCnf, string unparsed = "0") =>
        LaunchersInfo("1", launcher) + "config_unparsed=" + unparsed + "\n" + "launch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"
        + string.Concat(Enumerable.Range(1, count - 1).Select(at => "launch=hdd0:+OPL/APPS/A" + at + "/a.elf\n"));

    private static MenuSession FreeHdBoot(int count, string unparsed = "0")
    {
        var snapshot = Snapshot(Info(count, unparsed: unparsed), FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)));
        return MenuSession.From(Assert.Single(StartupMenus.Of(snapshot).Menus), snapshot);
    }

    [Fact]
    public void AnItemThatWouldPassTheGuardsFilesIsRefusedWithWhatToDo()
    {
        // 511 files: one more fits, and then the next is refused.
        var session = FreeHdBoot(511);
        Assert.Null(session.GuardRefusal(New));
        var added = session.Add(New, "New");
        var other = new AddChoice("Other", "Other", ["hdd0:+OPL:pfs:/APPS/OTHER/other.elf"], []);
        Assert.Equal(MenuTexts.GuardFull, added.GuardRefusal(other));
        Assert.Equal(
            "Loadout Bay keeps track of up to 512 files that start-up menus start, and this would pass it. Remove an item you don't use first.",
            MenuTexts.GuardFull);
        Assert.Equal(MenuTexts.GuardFull, Assert.Throws<InvalidOperationException>(() => added.Add(other, "Other")).Message);
        Assert.Equal(512, MenuSession.GuardListMax);
    }

    // The menu with a comment that brings its file to length bytes.
    private static MenuSession Long(int length, string path = FreeHdBootCnf, string kind = "fmcb", string? text = null)
    {
        text ??= MenuText("Open PS2 Loader|" + OplItem);
        text += "#" + new string('x', length - text.Length - 3) + "\r\n";
        var snapshot = Snapshot(Info(1, kind + "|" + path), FileOf(path, text));
        return MenuSession.From(Assert.Single(StartupMenus.Of(snapshot).Menus), snapshot);
    }

    [Fact]
    public void LoadoutBayReadsMenusOf32KB()
    {
        var header = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Bay", "LoadoutBaySource", "setup.h"));
        Assert.Contains("#define SETUP_CONFIG_MAX_BYTES (32 * 1024)\n", header.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(32 * 1024, SetupSaver.MaxMenuBytes);
    }

    // One file too long, and Loadout Bay counts the PS2's whole start-up as unread.
    [Fact]
    public void AnItemThatWouldMakeTheMenuTooLongIsRefused()
    {
        var room = Long(1000).Add(New, "New").Files().Values.Single()!.Length - 1000;
        Assert.Null(Long(SetupSaver.MaxMenuBytes - room).GuardRefusal(New));
        Assert.True(Long(SetupSaver.MaxMenuBytes - room).Add(New, "New").CanSave);

        var full = Long(SetupSaver.MaxMenuBytes - room + 1);
        Assert.Equal("This menu is too long for one more item. Remove an item you don't use first.", full.GuardRefusal(New));
        Assert.Equal(full.GuardRefusal(New), Assert.Throws<InvalidOperationException>(() => full.Add(New, "New")).Message);

        // Values still being typed are refused for what they are, not here.
        Assert.Null(full.GuardRefusal(new AddChoice("New", "New", [], [])));
        Assert.Null(full.GuardRefusal(new AddChoice("New", "New", ["mass1:/x"], [])));
        Assert.Null(full.GuardRefusal(new AddChoice("New", "New", ["mass:/\u4E00.ELF"], [])));

        // A longer name than the choice's own, and an item renamed: Save is off, and says why until something goes.
        var named = Long(SetupSaver.MaxMenuBytes - room).Add(New, "New!");
        Assert.False(named.CanSave);
        Assert.Equal("This menu would be longer than the 32 KB Loadout Bay reads. Remove an item you don't use, or shorten a name.", named.BarLine);
        Assert.True(named.BarLineIsWarning);
        Assert.True(named.Rename(1, "N").CanSave);
        Assert.True(named.Remove(0).CanSave);
    }

    [Fact]
    public void AProgramThatWouldMakePs2bblsFileTooLongIsRefused()
    {
        const string Text = "LK_AUTO_E1 = " + OplItem + "\r\n";
        var added = ("LK_L2_E1 = " + NewItem + "\r\n").Length;
        Assert.Null(Long(SetupSaver.MaxMenuBytes - added, Ps2bblCard, "ps2bbl", Text).GuardRefusal(New));
        var full = Long(SetupSaver.MaxMenuBytes - added + 1, Ps2bblCard, "ps2bbl", Text);
        Assert.Equal("PS2BBL's file is too long for one more program. Take one you don't use off its button first.", full.GuardRefusal(New));
    }

    [Fact]
    public void AFileTheGuardKeepsAlreadyOrNoFileAtAllAlwaysFits()
    {
        var session = FreeHdBoot(512);

        // OPL's file in another case, the PS2's own menu and the disc name no new file.
        Assert.Null(session.GuardRefusal(new AddChoice("OPL", "OPL", ["hdd0:+opl:pfs:/apps/opl/opnps2ld.elf"], [])));
        Assert.Null(session.GuardRefusal(new AddChoice("The PS2's own menu", "The PS2's own menu", ["OSDSYS"], [])));
        Assert.Null(session.GuardRefusal(new AddChoice("The disc in the drive", "The disc in the drive", ["$CDVD"], [])));
        Assert.Equal(MenuTexts.GuardFull, session.GuardRefusal(New));

        // While Loadout Bay couldn't read the launchers' settings, its guard asks of every ELF already: nothing to pass.
        Assert.Null(FreeHdBoot(512, unparsed: "1").GuardRefusal(New));
    }

    [Fact]
    public void BothMemoryCardsCountForAnyCardAndEveryPathOfAnItemCounts()
    {
        var session = FreeHdBoot(510);

        // Two files more fit, three don't; a card's file named twice counts once.
        Assert.Null(session.GuardRefusal(new AddChoice("A", "A", ["mc0:/APPS/A.ELF", "mass:/APPS/A.ELF"], [])));
        Assert.Null(session.GuardRefusal(new AddChoice("A", "A", ["mc?:/APPS/A.ELF"], [])));
        Assert.Null(session.GuardRefusal(new AddChoice("A", "A", ["mc0:/APPS/A.ELF", "mc?:/APPS/A.ELF"], [])));
        Assert.Equal(MenuTexts.GuardFull, session.GuardRefusal(new AddChoice("A", "A", ["mc?:/APPS/A.ELF", "mass:/APPS/A.ELF"], [])));
        Assert.Equal(MenuTexts.GuardFull, FreeHdBoot(511).GuardRefusal(new AddChoice("A", "A", ["mc?:/APPS/A.ELF"], [])));
    }

    [Fact]
    public void AnOsdMenuItemsArgumentsCountAsTheGuardReadsThemThereAndOnlyThere()
    {
        // The guard counts every value that names a file, an argument too (launchers.c's handle_pair), and a new OSDMenu
        // item is written with its arguments: at 511 files, one new argument fits, two don't, also once an item with one
        // was added in this session.
        const string card1OsdMenu = "mc0:/SYS-CONF/OSDMENU.CNF";
        var snapshot = Snapshot(Info(511, "fmcb|" + card1OsdMenu), FileOf(card1OsdMenu, "name_OSDSYS_ITEM_1 = Open PS2 Loader\r\npath1_OSDSYS_ITEM_1 = " + OplItem + "\r\n"));
        var session = MenuSession.From(Assert.Single(StartupMenus.Of(snapshot).Menus), snapshot);
        var one = new AddChoice("OPL A", "OPL A", [OplItem], ["mc0:/APPS/A.ELF"]);
        var two = new AddChoice("OPL B", "OPL B", [OplItem], ["mc0:/APPS/A.ELF", "mass:/APPS/B.ELF"]);

        Assert.Null(session.GuardRefusal(one));
        Assert.Equal(MenuTexts.GuardFull, session.GuardRefusal(two));
        var added = session.Add(one, "OPL A");
        Assert.Null(added.GuardRefusal(one));
        Assert.Equal(MenuTexts.GuardFull, added.GuardRefusal(new AddChoice("OPL C", "OPL C", [OplItem], ["mass:/APPS/C.ELF"])));

        // Free HDBoot's family writes no argument of a new item (MenuFile.Add): the same choice fits there.
        Assert.Null(FreeHdBoot(511).GuardRefusal(two));
    }

    [Fact]
    public void PsbblsAddRefusesAProgramThatWouldPassTheGuardsFilesToo()
    {
        var text = "LK_AUTO_E1 = " + OplItem + "\r\n";
        var snapshot = Snapshot(Info(512, "ps2bbl|" + Ps2bblCard), FileOf(Ps2bblCard, text));
        var session = MenuSession.From(Assert.Single(StartupMenus.Of(snapshot).Menus), snapshot);

        Assert.Equal(MenuTexts.GuardFull, session.GuardRefusal(New));
        Assert.Equal(MenuTexts.GuardFull, Assert.Throws<InvalidOperationException>(() => session.AddButton("L2", New)).Message);
        Assert.Equal("Loadout didn't add it", MenuTexts.NotAdded);
    }

    [Theory]
    [InlineData("mass1:/APPS/X.ELF")]
    [InlineData("pfs0:/APPS/X.ELF")]
    [InlineData("mc0:/APPS/?.ELF")]
    [InlineData("mc?:/APPS/B?DATA-SYSTEM/X.ELF")]
    [InlineData("mass:/APPS/X~1.ELF")]
    [InlineData("$WHATEVER")]
    public void AValueLoadoutBaysGuardWouldntReadIsNeverAdded(string value)
    {
        // One such value would leave the PS2's whole start-up unread to Loadout Bay at the next connection: a '?' a
        // launcher fills in outside a place the guard never changes too.
        var choice = new AddChoice("X", "X", [value], []);
        Assert.Throws<ArgumentException>(() => FreeHdBoot(1).Add(choice, "X"));
        var snapshot = Snapshot(Info(1, "ps2bbl|" + Ps2bblCard), FileOf(Ps2bblCard, "LK_AUTO_E1 = " + OplItem + "\r\n"));
        Assert.Throws<ArgumentException>(() => MenuSession.From(Assert.Single(StartupMenus.Of(snapshot).Menus), snapshot).AddButton("L2", choice));
    }

    [Theory]
    [InlineData("mc?:/B?DATA-SYSTEM/X.ELF")]
    [InlineData("mc0:/B?EXEC-SYSTEM/X.ELF")]
    public void AQuestionMarkInAPlaceTheGuardNeverChangesIsAdded(string value)
    {
        // The guard reads FreeMcBoot's region folder with its '?' (launchers.c's add_value), as nothing changes it.
        var choice = new AddChoice("X", "X", ["mass:/BOOT/X.ELF", value], []);
        Assert.Equal(1, FreeHdBoot(1).Add(choice, "X").Changes);
        var snapshot = Snapshot(Info(1, "ps2bbl|" + Ps2bblCard), FileOf(Ps2bblCard, "LK_AUTO_E1 = " + OplItem + "\r\n"));
        Assert.Equal(1, MenuSession.From(Assert.Single(StartupMenus.Of(snapshot).Menus), snapshot).AddButton("L2", choice).Changes);
    }

    [Fact]
    public void OlderItemsWithFreeMcBootsRegionFolderAreOfferedAgain()
    {
        // A real Free HDBoot file had HD Loader and Simple Media System (items 3 and 4), each with a third path in
        // mc?:/B?DATA-SYSTEM; a menu without them offers both back from the copy on this PC, and adds them as they were.
        var snapshot = Snapshot(Info(1), FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)));
        var menu = Assert.Single(StartupMenus.Of(snapshot).Menus);
        var copy = new SetupCopy("2026-11-26 12.00.00", FreeHdBootCnf, new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero), 0, string.Empty, string.Empty);
        var choices = MenuSession.Choices(menu, snapshot, [(copy, SetupFixture("FREEHDB-console.CNF"))]);
        var hdLoader = Assert.Single(choices, choice => choice.Text == "HD Loader · in the menu until 26 Nov 2026");
        Assert.Contains(choices, choice => choice.Text == "Simple Media System · in the menu until 26 Nov 2026");
        Assert.Equal(["mass:/BOOT/HDLOADER.ELF", "mc?:/BOOT/HDLOADER.ELF", "mc?:/B?DATA-SYSTEM/HDLOADER.ELF"], hdLoader.Paths);
        var session = MenuSession.From(menu, snapshot);
        Assert.Contains("path3_OSDSYS_ITEM_2 = mc?:/B?DATA-SYSTEM/HDLOADER.ELF\r\n", Latin1Text(session.Add(hdLoader, hdLoader.Name).Files()[FreeHdBootCnf]), StringComparison.Ordinal);

        // FreeMcBoot 1.966's own items on memory card 1: wLaunchELF, ESR and Simple Media System come back too.
        const string card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";
        var card = Snapshot(Info(1, "fmcb|" + card1Fmcb), FileOf(card1Fmcb, MenuText("Open PS2 Loader|" + OplItem)));
        var cardMenu = Assert.Single(StartupMenus.Of(card).Menus);
        var cardCopy = copy with { Ps2Path = card1Fmcb };
        var texts = MenuSession.Choices(cardMenu, card, [(cardCopy, Fixture("FREEMCB-1966.CNF"))]).Select(choice => choice.Text).ToList();
        Assert.Contains("wLaunchELF 4.43x_isr · in the menu until 26 Nov 2026", texts);
        Assert.Contains("ESR · in the menu until 26 Nov 2026", texts);
        Assert.Contains("Simple Media System · in the menu until 26 Nov 2026", texts);
    }

    private static string Latin1Text(byte[]? bytes) => System.Text.Encoding.Latin1.GetString(Assert.IsType<byte[]>(bytes));

    [Fact]
    public void TwoMenusAdditionsThatPassTheGuardsFilesTogetherCantBeSaved()
    {
        // 505 files: Free HDBoot's session adds one item (506 alone), FreeMcBoot's on memory card 1 adds seven (512 alone).
        const string card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";
        var before = Snapshot(TwoMenusInfo(505), FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)), FileOf(card1Fmcb, MenuText("Open PS2 Loader|" + OplItem)));
        var hardDisk = MenuSession.From(Assert.Single(StartupMenus.Of(before).Menus, menu => menu.Paths.Contains(FreeHdBootCnf)), before)
            .Add(new AddChoice("A505", "A505", ["hdd0:+OPL:pfs:/APPS/A505/a.elf"], []), "A505");
        var card = Enumerable.Range(1, 7).Aggregate(
            MenuSession.From(Assert.Single(StartupMenus.Of(before).Menus, menu => menu.Paths.Contains(card1Fmcb)), before),
            (session, at) => session.Add(new AddChoice("B" + at, "B" + at, ["hdd0:+OPL:pfs:/APPS/B" + at + "/b.elf"], []), "B" + at));
        Assert.True(hardDisk.CanSave);
        Assert.True(card.CanSave);
        Assert.False(card.BarLineIsWarning);

        // Free HDBoot's save: the read after it lists 506 files, and the card's seven kept additions would make 513.
        var after = Snapshot(TwoMenusInfo(506), FileOf(FreeHdBootCnf, Latin1Text(hardDisk.Files()[FreeHdBootCnf])), FileOf(card1Fmcb, MenuText("Open PS2 Loader|" + OplItem)));
        var rebased = card.Rebase(Assert.Single(StartupMenus.Of(after).Menus, menu => menu.Paths.Contains(card1Fmcb)), after);
        Assert.Equal(7, rebased.Changes);
        Assert.False(rebased.CanSave);
        Assert.Equal(MenuTexts.GuardFullAtSave, rebased.BarLine);
        Assert.Equal(
            "Loadout Bay keeps track of up to 512 files that start-up menus start, and this would pass it. Remove an item you added, or save without it first.",
            rebased.BarLine);
        Assert.True(rebased.BarLineIsWarning);

        // Removing an item that was in the menu before doesn't: the guard keeps its file until the PS2 is read again
        // after a save, so the count stays high on purpose and Save stays off with the same words.
        var readItemGone = rebased.Remove(0);
        Assert.Equal(8, readItemGone.Changes);
        Assert.False(readItemGone.CanSave);
        Assert.Equal(MenuTexts.GuardFullAtSave, readItemGone.BarLine);

        // Removing one of the items added puts Save back on: 512.
        var fewer = rebased.Remove(rebased.Rows.Count - 1);
        Assert.Equal(6, fewer.Changes);
        Assert.True(fewer.CanSave);
        Assert.False(fewer.BarLineIsWarning);
        Assert.NotEqual(MenuTexts.GuardFullAtSave, fewer.BarLine);
    }

    [Fact]
    public void AValueInAPlaceTheGuardNeverChangesIsntCounted()
    {
        // HD Loader offered again from a real Free HDBoot file: of its three paths, mass:/BOOT and mc?:/BOOT are
        // three files the guard keeps, mc?:/B?DATA-SYSTEM none (launchers.c's add_value leaves it out). At 509 it fits.
        var snapshot = Snapshot(Info(509), FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)));
        var menu = Assert.Single(StartupMenus.Of(snapshot).Menus);
        var copy = new SetupCopy("2026-11-26 12.00.00", FreeHdBootCnf, new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero), 0, string.Empty, string.Empty);
        var hdLoader = Assert.Single(MenuSession.Choices(menu, snapshot, [(copy, SetupFixture("FREEHDB-console.CNF"))]), choice => choice.Text == "HD Loader · in the menu until 26 Nov 2026");
        var session = MenuSession.From(menu, snapshot);
        Assert.Null(session.GuardRefusal(hdLoader));
        var added = session.Add(hdLoader, hdLoader.Name);
        Assert.True(added.CanSave);
        Assert.False(added.BarLineIsWarning);

        // One more file than that doesn't fit, whether added or kept from an earlier read.
        var other = new AddChoice("Other", "Other", ["hdd0:+OPL:pfs:/APPS/OTHER/other.elf"], []);
        Assert.Equal(MenuTexts.GuardFull, added.GuardRefusal(other));
        var grown = Snapshot(Info(510), FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)));
        var rebased = added.Rebase(Assert.Single(StartupMenus.Of(grown).Menus), grown);
        Assert.Equal(1, rebased.Changes);
        Assert.False(rebased.CanSave);
        Assert.Equal(MenuTexts.GuardFullAtSave, rebased.BarLine);
    }

    // CONSOLE_INFO with Free HDBoot's file and FreeMcBoot's on memory card 1, the guard keeping count files.
    private static string TwoMenusInfo(int count) =>
        LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|mc0:/SYS-CONF/FREEMCB.CNF") + "config_unparsed=0\nlaunch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"
        + string.Concat(Enumerable.Range(1, count - 1).Select(at => "launch=hdd0:+OPL/APPS/A" + at + "/a.elf\n"));

    [Fact]
    public void AnOsdMenuArgumentLoadoutBaysGuardWouldntReadIsNeverAddedAndAWordAlwaysIs()
    {
        const string card1OsdMenu = "mc0:/SYS-CONF/OSDMENU.CNF";
        var snapshot = Snapshot(Info(1, "fmcb|" + card1OsdMenu), FileOf(card1OsdMenu, "name_OSDSYS_ITEM_1 = Open PS2 Loader\r\npath1_OSDSYS_ITEM_1 = " + OplItem + "\r\n"));
        var session = MenuSession.From(Assert.Single(StartupMenus.Of(snapshot).Menus), snapshot);
        Assert.Throws<ArgumentException>(() => session.Add(new AddChoice("OPL", "OPL", [OplItem], ["pfs0:/conf/x.cfg"]), "OPL"));

        // Words, numbers and the launchers' commands name no file: the guard is never asked about them.
        var added = session.Add(new AddChoice("OPL", "OPL", [OplItem], ["-nologo", "1", "OPL"]), "OPL").Add(new AddChoice("Browser", "Browser", ["OSDSYS"], []), "Browser");
        Assert.Equal(2, added.Changes);
    }

    [Fact]
    public void AnOlderItemLoadoutBaysGuardWouldntReadIsntOffered()
    {
        var snapshot = Snapshot(Info(1), FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem)));
        var menu = Assert.Single(StartupMenus.Of(snapshot).Menus);
        var copy = new SetupCopy("2026-11-26 12.00.00", FreeHdBootCnf, new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero), 0, string.Empty, string.Empty);
        var older = Latin1(MenuText("Open PS2 Loader|" + OplItem, "Second stick|mass1:/BOOT.ELF", "Stick|mass:/BOOT.ELF"));
        var texts = MenuSession.Choices(menu, snapshot, [(copy, older)]).Select(choice => choice.Text).ToList();
        Assert.Contains("Stick · in the menu until 26 Nov 2026", texts);
        Assert.DoesNotContain(texts, text => text.StartsWith("Second stick", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("hdd0:__sysconf:pfs:/FMCB/BOOT.ELF", "hdd0:__sysconf/FMCB/BOOT.ELF")]
    [InlineData("hdd0:+OPL/APPS/X.ELF", "hdd0:+OPL/APPS/X.ELF")]
    [InlineData("mass:/BOOT/BOOT.ELF", "mass0:/BOOT/BOOT.ELF")]
    [InlineData("usb:/BOOT/BOOT.ELF", "mass0:/BOOT/BOOT.ELF")]
    [InlineData("mc1:/BOOT/BOOT.ELF", "mc1:/BOOT/BOOT.ELF")]
    [InlineData("mc?:/BOOT/BOOT.ELF", "mc0:/BOOT/BOOT.ELF|mc1:/BOOT/BOOT.ELF")]
    [InlineData("$RUNKELF:mc0:/KELF/A.KELF", "mc0:/KELF/A.KELF")]
    [InlineData("OSDSYS", "")]
    [InlineData("$OSDSYS", "")]
    [InlineData("$CDVD", "")]
    [InlineData("FASTBOOT", "")]
    [InlineData("POWEROFF", "")]
    [InlineData("rom0:OSDSYS", "")]
    [InlineData("mmce0:/APPS/A.ELF", "")]
    [InlineData("Open PS2 Loader", "")]
    [InlineData("pfs0:/A.ELF", "?")]
    [InlineData("mass1:/A.ELF", "?")]
    [InlineData("$WHATEVER", "?")]
    public void TheGuardsFilesAreCountedAsItReadsThemAndNeverShort(string value, string files)
    {
        var expected = files.Length == 0 ? [] : files.Split('|').Select(file => file == "?" ? null : file).ToArray();
        Assert.Equal(expected, MenuTargets.GuardTargets(value));
    }

    [Fact]
    public void AFilesValuesAreReadAsLoadoutBaysGuardReadsThem()
    {
        // launchers.c's parse_lines and handle_pair: every key = value line's value, trimmed of spaces, tabs and CRs, at any
        // line ending; not a comment, a line with no '=', a menu item's name or a driver.
        var text = "# path1_OSDSYS_ITEM_9 = mc0:/COMMENT.ELF\r\n ; arg = mc0:/ALSO.ELF\n\tCNF_version = 1\r"
            + "name_OSDSYS_ITEM_1 = mass:/NAME.ELF\r\nNAME_osdsys_item_2=mc0:/NAME2.ELF\n"
            + "  path1_OSDSYS_ITEM_1 =\t mc?:/BOOT/BOOT.ELF \t\r\n"
            + "LOAD_IRX_E1 = mc0:/SYS-CONF/USBD.IRX\nload_irx_e2 = mc0:/X.IRX\n"
            + "no equals here\n" + "arg_OSDSYS_ITEM_1 = a=b\n" + "LK_Auto_E1 =\n" + "path2_OSDSYS_ITEM_1 = mass:/LAST.ELF";
        Assert.Equal(["1", "mc?:/BOOT/BOOT.ELF", "a=b", string.Empty, "mass:/LAST.ELF"], MenuTargets.GuardValues(Latin1(text)));
    }

    [Fact]
    public void ABelBeforeAKeyIsSkippedAsLoadoutBaysGuardSkipsIt()
    {
        // launchers.c's skip_to_key (0.12.0-dev.132): BELs, with spaces and tabs, before a key, as the launchers' CNF reader
        // skips them, so a driver's line is still a driver's, a menu item's name still a name, and a comment still a comment.
        var text = "\aLOAD_IRX_E1 = mc?:/DRIVERS/USBD.IRX\n \a\tname_OSDSYS_ITEM_1 = mass:/NAME.ELF\n\a# path1_OSDSYS_ITEM_9 = mc0:/C.ELF\n"
            + "\a\apath1_OSDSYS_ITEM_1 = mc?:/BOOT/BOOT.ELF\n";
        Assert.Equal(["mc?:/BOOT/BOOT.ELF"], MenuTargets.GuardValues(Latin1(text)));
    }

    [Fact]
    public void ALaunchersDriversAreTheValuesOfItsLoadIrxLines()
    {
        // launchers.c's handle_pair keeps a LOAD_IRX_E… line's value apart, as a driver the guard never lets change; read as
        // GuardValues reads a line (BELs, spaces and tabs before its key skipped, its value trimmed), in any case, and only
        // those lines.
        var text = "CNF_version = 1\r\nLOAD_IRX_E1 = mc0:/DRV/USBD.IRX\r\n\aLOAD_IRX_E2 =\tmc?:/DRV/BDM.IRX \r\n \a load_irx_e3=mass:/X.IRX\n"
            + "# LOAD_IRX_E4 = mc0:/COMMENT.IRX\n; LOAD_IRX_E5 = mc0:/ALSO.IRX\npath1_OSDSYS_ITEM_1 = mc?:/BOOT/BOOT.ELF\n"
            + "LOAD_IRX = mc0:/NOT.IRX\nLK_Auto_E1 = mc0:/AUTO.ELF\nLOAD_IRX_E6\nname_OSDSYS_ITEM_1 = LOAD_IRX_E7 = mc0:/NAME.IRX\n";
        Assert.Equal(["mc0:/DRV/USBD.IRX", "mc?:/DRV/BDM.IRX", "mass:/X.IRX"], MenuTargets.GuardDrivers(Latin1(text)));
        Assert.Empty(MenuTargets.GuardDrivers(Latin1("CNF_version = 1\r\npath1_OSDSYS_ITEM_1 = mc?:/BOOT/BOOT.ELF\r\n")));
    }
}
