using System.Text;
using Loadout.Bay;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class MenuDetailsTests
{
    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string Card1FreeHdBoot = "mc0:/SYS-CONF/FREEHDB.CNF";

    private const string StickFmcb = "mass0:/FREEMCB.CNF";

    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string Card2Fmcb = "mc1:/SYS-CONF/FREEMCB.CNF";

    private const string Ps2bblCard = "mc0:/SYS-CONF/PS2BBL.INI";

    private const string ChangeHow = "To make it start another program: Add item… with that program, then Remove this one.";

    private static readonly string Owners = Encoding.Latin1.GetString(Fixture("FREEHDB-1966.CNF"));

    // The owner's FREEHDB.CNF on the hard disk of a PS2 that starts from it, and other launchers' files.
    private static SetupSnapshot OwnersDisk(string? info = null, params SetupFile[] others) =>
        Snapshot(info ?? LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), [FileOf(FreeHdBootCnf, Owners), .. others]);

    private static IReadOnlyList<DetailsBlock> Details(SetupSnapshot snapshot, int row = 0, int menu = 0)
    {
        var set = StartupMenus.Of(snapshot);
        var shown = set.Menus[menu];
        return MenuDetails.Of(shown, set, snapshot, MenuSession.From(shown, snapshot), row);
    }

    private static DetailsBlock Block(IReadOnlyList<DetailsBlock> blocks, string heading) => Assert.Single(blocks, block => block.Heading == heading);

    [Fact]
    public void TheOwnersMenuShowsItsItemFileReadOrderAndOtherSettingsInThatOrder()
    {
        var details = Details(OwnersDisk());

        Assert.Equal([MenuDetails.ItemHeading, MenuDetails.FileHeading, MenuDetails.ReadOrderHeading, MenuDetails.OtherHeading], details.Select(block => block.Heading));
        var item = details[0];
        Assert.Equal(
            "name_OSDSYS_ITEM_1 = wLaunchELF 4.43x_isr\npath1_OSDSYS_ITEM_1 = mass:/BOOT/BOOT.ELF\npath2_OSDSYS_ITEM_1 = mc?:/BOOT/BOOT.ELF\npath3_OSDSYS_ITEM_1 = hdd0:__sysconf:pfs:/FMCB/BOOT.ELF",
            item.Text);
        Assert.Equal((string.Empty, ChangeHow, string.Empty), (item.Lead, item.Note, item.Warning));
        Assert.Equal("hdd0:__sysconf:pfs:/FMCB/FREEHDB.CNF", details[1].Text);

        // No card and no stick in: each place says so, in the launcher's order, the configurator's note once.
        Assert.Equal(
            "1  USB stick, mass:/FREEHDB.CNF · the USB stick isn't in the PS2\n2  hard disk, hdd0:__sysconf:pfs:/FMCB/FREEHDB.CNF · this menu\n"
            + "3  memory card 1, mc0:/SYS-CONF/FREEHDB.CNF · memory card 1 isn't in the PS2\n4  memory card 2, mc1:/SYS-CONF/FREEHDB.CNF · memory card 2 isn't in the PS2",
            details[2].Text);
        Assert.Equal("As Free HDBoot's configurator describes it.", details[2].Note);
        Assert.Equal(string.Empty, details[2].Warning);
    }

    [Fact]
    public void ReadOrderSaysACardThatIsntFormattedIsntFormatted()
    {
        // A card in slot 2 that isn't formatted (F31): CARD_INFO tells it from an empty slot, as its listing can't.
        var details = Details(OwnersDisk() with { CardSlots = Slots(BayCardKind.None, BayCardKind.Ps2Unformatted) });

        Assert.Equal(
            "1  USB stick, mass:/FREEHDB.CNF · the USB stick isn't in the PS2\n2  hard disk, hdd0:__sysconf:pfs:/FMCB/FREEHDB.CNF · this menu\n"
            + "3  memory card 1, mc0:/SYS-CONF/FREEHDB.CNF · memory card 1 isn't in the PS2\n4  memory card 2, mc1:/SYS-CONF/FREEHDB.CNF · memory card 2 isn't formatted",
            Block(details, MenuDetails.ReadOrderHeading).Text);

        // A PlayStation card in slot 1 and another kind in slot 2 are in, but aren't PS2 memory cards.
        var others = Details(OwnersDisk() with { CardSlots = Slots(BayCardKind.PlayStation, BayCardKind.Other) });
        Assert.EndsWith(
            "3  memory card 1, mc0:/SYS-CONF/FREEHDB.CNF · memory card 1 isn't a PS2 memory card\n4  memory card 2, mc1:/SYS-CONF/FREEHDB.CNF · memory card 2 isn't a PS2 memory card",
            Block(others, MenuDetails.ReadOrderHeading).Text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ABlocksAccessibleNameIsItsWordsNeverTheRecords()
    {
        var item = Details(OwnersDisk())[0];

        Assert.StartsWith("ITEM: name_OSDSYS_ITEM_1 = wLaunchELF 4.43x_isr. path1_OSDSYS_ITEM_1 = mass:/BOOT/BOOT.ELF. ", item.AccessibleName, StringComparison.Ordinal);
        Assert.EndsWith(". " + ChangeHow, item.AccessibleName, StringComparison.Ordinal);
        Assert.DoesNotContain("DetailsBlock", item.AccessibleName, StringComparison.Ordinal);
        Assert.Equal("ITEM: a = 1 · found. b = 2", new DetailsBlock(MenuDetails.ItemHeading, "a = 1\nb = 2") { Marks = " · found\n" }.AccessibleName);
        Assert.StartsWith("OTHER SETTINGS: Loadout keeps them as they are. CNF_version = 1. ", Block(Details(OwnersDisk()), MenuDetails.OtherHeading).AccessibleName, StringComparison.Ordinal);
        Assert.Equal(
            "READ ORDER: Not saved yet. 1 a. 2 b. A note. A warning",
            new DetailsBlock(MenuDetails.ReadOrderHeading, "1 a\n2 b") { Lead = "Not saved yet", Note = "A note", Warning = "A warning" }.AccessibleName);
        Assert.Equal("ITEM: Select an item to see its paths.", Details(OwnersDisk(), row: -1)[0].AccessibleName);
    }

    [Fact]
    public void OtherSettingsAreTheFilesLinesThatArentAnItemsInItsOrderWithItsCommentsCounted()
    {
        var other = Block(Details(OwnersDisk()), MenuDetails.OtherHeading);

        Assert.Equal("Loadout keeps them as they are.", other.Lead);
        var lines = other.Text.Split('\n');
        Assert.Equal(["CNF_version = 1", "Debug_Screen = 0", "FastBoot = 1", "ESR_Path_E1 = mass:/BOOT/ESR.ELF"], lines.Take(4));
        Assert.Contains("LK_Auto_E1 = OSDSYS", lines);
        Assert.Contains("hacked_OSDSYS = 1", lines);

        // OSDSYS's BEL colour codes show as the bell's picture, so the line reads as written.
        Assert.Contains("OSDSYS_left_cursor = ␇o009", lines);
        Assert.DoesNotContain(lines, line => line.Contains("_OSDSYS_ITEM_", StringComparison.Ordinal));
        Assert.Equal("And 7 comment lines.", lines[^1]);
        Assert.Equal(string.Empty, other.Warning);

        // A file with none: one line says so, and no lead.
        var bare = Block(Details(OwnersDisk(null) with { Files = new Dictionary<string, SetupFile> { [FreeHdBootCnf] = FileOf(FreeHdBootCnf, "name_OSDSYS_ITEM_1 = A\r\npath1_OSDSYS_ITEM_1 = " + OplItem + "\r\n# one\r\n") } }), MenuDetails.OtherHeading);
        Assert.Equal(("No other settings.\nAnd 1 comment line.", string.Empty), (bare.Text, bare.Lead));
    }

    [Fact]
    public void TheReadOrderSaysWhatEachPlaceHolds()
    {
        // Card 1 in with Free HDBoot's file, which isn't read while the hard disk's is there; card 2 in without one.
        var snapshot = OwnersDisk(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + Card1FreeHdBoot), FileOf(Card1FreeHdBoot, MenuText("A|" + OplItem))) with { Card2 = true };

        Assert.Equal(
            "1  USB stick, mass:/FREEHDB.CNF · the USB stick isn't in the PS2\n2  hard disk, hdd0:__sysconf:pfs:/FMCB/FREEHDB.CNF · this menu\n"
            + "3  memory card 1, mc0:/SYS-CONF/FREEHDB.CNF · not read while 2 is there\n4  memory card 2, mc1:/SYS-CONF/FREEHDB.CNF · no file",
            Block(Details(snapshot), MenuDetails.ReadOrderHeading).Text);

        // A file Loadout Bay couldn't read says so.
        var failed = snapshot with { Files = new Dictionary<string, SetupFile>(snapshot.Files) { [Card1FreeHdBoot] = new(Card1FreeHdBoot, null, false, false, "I/O error") } };
        Assert.Contains("3  memory card 1, mc0:/SYS-CONF/FREEHDB.CNF · Loadout Bay couldn't read it", Block(Details(failed), MenuDetails.ReadOrderHeading).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheStickAndTheMenuUsedWhenItIsOutAreToldApart()
    {
        // Free HDBoot's file on the stick, read first, and the hard disk's, read while the stick is out.
        var snapshot = OwnersDisk(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|mass0:/FREEHDB.CNF"), FileOf("mass0:/FREEHDB.CNF", MenuText("A|" + OplItem)));
        var set = StartupMenus.Of(snapshot);
        Assert.Equal(2, set.Menus.Count);

        var stick = Block(Details(snapshot, menu: 0), MenuDetails.ReadOrderHeading).Text.Split('\n');
        Assert.Equal(["1  USB stick, mass:/FREEHDB.CNF · this menu", "2  hard disk, hdd0:__sysconf:pfs:/FMCB/FREEHDB.CNF · read while the USB stick is out"], stick.Take(2));
        var disk = Block(Details(snapshot, menu: 1), MenuDetails.ReadOrderHeading).Text.Split('\n');
        Assert.Equal(["1  USB stick, mass:/FREEHDB.CNF · another menu here: " + set.Menus[0].ComboText, "2  hard disk, hdd0:__sysconf:pfs:/FMCB/FREEHDB.CNF · this menu"], disk.Take(2));
    }

    [Fact]
    public void FreeMcBootsPlacesWithTheSameItemsAreOneMenuThatSaveWritesBoth()
    {
        var text = MenuText("Open PS2 Loader|" + OplItem);
        var snapshot = Snapshot(LaunchersInfo("0", "fmcb|" + StickFmcb, "fmcb|" + Card1Fmcb), FileOf(StickFmcb, text), FileOf(Card1Fmcb, text)) with { Card2 = true };

        var details = Details(snapshot);

        Assert.Equal("mass:/FREEMCB.CNF\nmc0:/SYS-CONF/FREEMCB.CNF", Block(details, MenuDetails.FileHeading).Text);
        var order = Block(details, MenuDetails.ReadOrderHeading);
        Assert.Equal(
            "1  USB stick, mass:/FREEMCB.CNF · this menu\n1  memory card 1, mc0:/SYS-CONF/FREEMCB.CNF · this menu too: Save writes both\n1  memory card 2, mc1:/SYS-CONF/FREEMCB.CNF · no file",
            order.Text);
        Assert.Equal("FreeMcBoot reads one of the places with the same number; Loadout can't tell which.", order.Note);

        // Two files: one block of other settings, each file's lines under its path.
        Assert.StartsWith("mass:/FREEMCB.CNF\nCNF_version = 1\nhacked_OSDSYS = 1\nmc0:/SYS-CONF/FREEMCB.CNF\nCNF_version = 1", Block(details, MenuDetails.OtherHeading).Text, StringComparison.Ordinal);

        // Memory card 2's file with other items is another menu (L17), named as the Menu row names it.
        var other = snapshot with
        {
            Info = BayConsoleInfo.Parse(LaunchersInfo("0", "fmcb|" + StickFmcb, "fmcb|" + Card1Fmcb, "fmcb|" + Card2Fmcb)),
            Files = new Dictionary<string, SetupFile>(snapshot.Files) { [Card2Fmcb] = FileOf(Card2Fmcb, MenuText("wLaunchELF|mc1:/BOOT/BOOT.ELF")) },
        };
        var set = StartupMenus.Of(other);
        var apart = Block(Details(other), MenuDetails.ReadOrderHeading).Text.Split('\n');
        Assert.Equal("1  memory card 2, mc1:/SYS-CONF/FREEMCB.CNF · another menu here: " + set.Menus.Single(menu => menu.Paths.Contains(Card2Fmcb)).ComboText, apart[2]);
    }

    [Fact]
    public void AnItemsPathsSayFoundOrMissingWhereTheReadCanTell()
    {
        var menu = MenuText("Test|mass:/BOOT/BOOT.ELF") + "path2_OSDSYS_ITEM_1 = mc0:/APPS/X.ELF\r\n";
        var snapshot = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, menu)) with
        {
            Card1 = true,
            Stick = true,
            Listings = new Dictionary<string, IReadOnlyList<BayPathEntry>?>(StringComparer.OrdinalIgnoreCase)
            {
                ["mass0:/BOOT"] = [new BayPathEntry("boot.elf", false, 10, null)],
                ["mc0:/APPS"] = [],
            },
        };

        Assert.Equal(
            ("name_OSDSYS_ITEM_1 = Test\npath1_OSDSYS_ITEM_1 = mass:/BOOT/BOOT.ELF\npath2_OSDSYS_ITEM_1 = mc0:/APPS/X.ELF", "\n · found\n · missing"),
            (Block(Details(snapshot), MenuDetails.ItemHeading).Text, Block(Details(snapshot), MenuDetails.ItemHeading).Marks));
    }

    [Fact]
    public void TheItemBlockFollowsTheSelectionAndTheEdits()
    {
        var snapshot = OwnersDisk() with { Apps = [BayInApps()] };
        var set = StartupMenus.Of(snapshot);
        var menu = set.Menus[0];
        var session = MenuSession.From(menu, snapshot);

        // No row selected.
        var none = Block(MenuDetails.Of(menu, set, snapshot, session, -1), MenuDetails.ItemHeading);
        Assert.Equal(("Select an item to see its paths.", string.Empty), (none.Lead, none.Text));

        // A new item: not saved yet, with the lines a save writes for it, numbered as the file will have it.
        var added = session.Add(new AddChoice("Loadout Bay", "Loadout Bay", [BayItem], []), "Loadout Bay");
        var item = Block(MenuDetails.Of(menu, set, snapshot, added, session.AddPlace), MenuDetails.ItemHeading);
        Assert.Equal("Not saved yet", item.Lead);
        Assert.Equal(("name_OSDSYS_ITEM_9 = Loadout Bay\npath1_OSDSYS_ITEM_9 = " + BayItem, "\n · found"), (item.Text, item.Marks));

        // A renamed item: its name line as a save writes it.
        var renamed = session.Rename(0, "wLE");
        var named = Block(MenuDetails.Of(menu, set, snapshot, renamed, 0), MenuDetails.ItemHeading);
        Assert.Equal(("Not saved yet", "name_OSDSYS_ITEM_1 = wLE"), (named.Lead, named.Text.Split('\n')[0]));
    }

    [Fact]
    public void PsbblsButtonsShowTheirLinesAndItsOrder()
    {
        var text = "LK_AUTO_E1 = " + OplItem + "\r\n# hotkeys\r\nSKIP_PS2LOGO = 1\r\nLK_R1_E1 = mc?:/BOOT/BOOT.ELF\r\n";
        var snapshot = Snapshot(LaunchersInfo("0", "ps2bbl|" + Ps2bblCard), FileOf(Ps2bblCard, text)) with
        {
            Apps = [AppInApps("OPL", "Open PS2 Loader", "OPNPS2LD.ELF")],
        };

        var details = Details(snapshot);

        var item = Block(details, MenuDetails.ItemHeading);
        Assert.Equal(("LK_AUTO_E1 = " + OplItem, " · found", string.Empty), (item.Text, item.Marks, item.Note));
        var other = Block(details, MenuDetails.OtherHeading);
        Assert.Equal("SKIP_PS2LOGO = 1\nAnd 1 comment line.", other.Text);
        Assert.Equal(
            "1  memory card 1, mc0:/BOOT/CONFIG.INI · no file\n1  memory card 2, mc1:/BOOT/CONFIG.INI · memory card 2 isn't in the PS2\n2  hard disk, hdd0:__sysconf:pfs:/PS2BBL/CONFIG.INI · no file\n"
            + "3  USB stick, mass:/PS2BBL/CONFIG.INI · the USB stick isn't in the PS2\n4  memory card 2, mc1:/SYS-CONF/PS2BBL.INI · memory card 2 isn't in the PS2\n"
            + "4  memory card 2, mc1:/PS2BBL/CONFIG.INI · memory card 2 isn't in the PS2\n5  memory card 1, mc0:/SYS-CONF/PS2BBL.INI · this menu\n5  memory card 1, mc0:/PS2BBL/CONFIG.INI · no file",
            Block(details, MenuDetails.ReadOrderHeading).Text);
    }

    [Fact]
    public void AFileLoadoutCantReadEveryLineOfNamesTheLineWhereItCan()
    {
        // A key that looks like an item's in another spelling, which keeps Loadout from changing the file (L5).
        var odd = MenuText("A|" + OplItem) + "Name_OSDSYS_ITEM_2 = Browser\r\n";
        var other = Block(Details(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, odd))), MenuDetails.OtherHeading);
        Assert.Equal("Loadout can't read line 5: Name_OSDSYS_ITEM_2 = Browser", other.Warning);

        // A line the launchers stop at.
        var stop = "CNF_version = 1\r\nhacked_OSDSYS = 1\r\nthis is no setting\r\n" + MenuText("A|" + OplItem)[36..];
        var stopped = Block(Details(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, stop))), MenuDetails.OtherHeading);
        Assert.Equal(("CNF_version = 1\nhacked_OSDSYS = 1", "Loadout can't read line 3: this is no setting"), (stopped.Text, stopped.Warning));

        // A read-only menu still has no note on how to change an item.
        Assert.Equal(string.Empty, Block(Details(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, odd))), MenuDetails.ItemHeading).Note);
    }

    [Fact]
    public void WithNoMenuFileTheLaunchersTheMarkersShowGetTheirReadOrder()
    {
        var snapshot = Snapshot(PlusOplInfo + "marker=hdd0:__system/osd/osdmain.elf\n") with { Card1 = true };
        var set = StartupMenus.Of(snapshot);
        Assert.Empty(set.Menus);

        var blocks = MenuDetails.WithoutMenu(set, snapshot);

        Assert.Equal(["Free HDBoot", "PS2BBL"], blocks.Select(block => block.Lead));
        Assert.All(blocks, block => Assert.Equal(MenuDetails.ReadOrderHeading, block.Heading));
        Assert.Equal(
            "1  USB stick, mass:/FREEHDB.CNF · the USB stick isn't in the PS2\n2  hard disk, hdd0:__sysconf:pfs:/FMCB/FREEHDB.CNF · no file\n"
            + "3  memory card 1, mc0:/SYS-CONF/FREEHDB.CNF · no file\n4  memory card 2, mc1:/SYS-CONF/FREEHDB.CNF · memory card 2 isn't in the PS2",
            blocks[0].Text);

        // None without a marker that names a launcher, and none while there is a menu.
        Assert.Empty(MenuDetails.WithoutMenu(StartupMenus.Of(Snapshot()), Snapshot()));
        var owners = OwnersDisk(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf) + "marker=hdd0:__system/osd/osdmain.elf\n");
        Assert.Empty(MenuDetails.WithoutMenu(StartupMenus.Of(owners), owners));
    }

    [Fact]
    public void APlaceWhoseFileWasReadButThatNoMenuShowsNeverReadsNoFile()
    {
        // Card 1's Free HDBoot file was read, but the set shows no menu of it and none above it: it is there all the same.
        var snapshot = Snapshot(LaunchersInfo("1", "fmcb|" + Card1FreeHdBoot) + "marker=hdd0:__system/osd/osdmain.elf\n", FileOf(Card1FreeHdBoot, MenuText("A|" + OplItem)));

        var block = MenuDetails.WithoutMenu(new StartupMenuSet([], null, null), snapshot)[0];

        Assert.Equal("Free HDBoot", block.Lead);
        Assert.Contains("3  memory card 1, mc0:/SYS-CONF/FREEHDB.CNF · a file Loadout doesn't show\n", block.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("hdd0:__sysconf/FMCB/FREEHDB.CNF", "hdd0:__sysconf:pfs:/FMCB/FREEHDB.CNF")]
    [InlineData("hdd0:+OPL/conf_opl.cfg", "hdd0:+OPL:pfs:/conf_opl.cfg")]
    [InlineData("mass0:/FREEHDB.CNF", "mass:/FREEHDB.CNF")]
    [InlineData("mc1:/SYS-CONF/FREEMCB.CNF", "mc1:/SYS-CONF/FREEMCB.CNF")]
    public void APathIsShownAsItsLauncherNamesIt(string wire, string shown) => Assert.Equal(shown, MenuDetails.LauncherForm(wire));

    [Fact]
    public void TheFoundWordsNeverDecideAWay()
    {
        // The same menu with and without the listings that make its paths found or missing: BayWays judges both alike.
        var menu = MenuText("Loadout Bay|" + BayItem, "Test|mc0:/APPS/X.ELF");
        var plain = Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, menu)) with { Apps = [BayInApps()], Card1 = true };
        var listed = plain with { Listings = new Dictionary<string, IReadOnlyList<BayPathEntry>?>(StringComparer.OrdinalIgnoreCase) { ["mc0:/APPS"] = [] } };

        Assert.Contains("· missing", Block(Details(listed, row: 1), MenuDetails.ItemHeading).Marks, StringComparison.Ordinal);
        Assert.Equal(BayWays.Sure(plain), BayWays.Sure(listed));
        Assert.Equal(BayWays.Remaining(plain, new Dictionary<string, byte[]?>()), BayWays.Remaining(listed, new Dictionary<string, byte[]?>()));
    }
}
