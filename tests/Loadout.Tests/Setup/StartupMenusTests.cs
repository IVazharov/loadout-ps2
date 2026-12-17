using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class StartupMenusTests : IDisposable
{
    private const string StickFreeHdb = "mass0:/FREEHDB.CNF";

    private const string Card1FreeHdb = "mc0:/SYS-CONF/FREEHDB.CNF";

    private const string StickFmcb = "mass0:/FREEMCB.CNF";

    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string Card2Fmcb = "mc1:/SYS-CONF/FREEMCB.CNF";

    private const string HosdMenu = "hdd0:__sysconf/osdmenu/OSDMENU.CNF";

    private const string Osdmbr = "hdd0:__sysconf/osdmenu/OSDMBR.CNF";

    private const string StickNote = "The menu is there while this USB stick is in the PS2.";

    private const string L17 = "These two files have different items, so Loadout changes them one at a time.";

    private const string CardTip = "With an SD2PSX or MemCard PRO 2, this is the card image in use now; other images keep their own menus.";

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-startup-menus-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    // CONSOLE_INFO with a hard disk with +OPL, whether the PS2 starts from it ("1", "0", "unknown"), and these launchers'
    // files ("fmcb|mc0:/SYS-CONF/FREEMCB.CNF").
    private static string Info(string hardDiskBoot, params string[] launchers) =>
        "romver=0160EC20020319\nhdd_boot=" + hardDiskBoot + "\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\n"
        + string.Concat(launchers.Select(launcher => "launcher=" + launcher + "\n"));

    // A FreeMcBoot-family file with its menu on and these items, each "name|path".
    private static string Menu(params string[] items) =>
        "CNF_version = 1\r\nhacked_OSDSYS = 1\r\n" + string.Concat(items.Select((item, at) =>
            "name_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[0] + "\r\npath1_OSDSYS_ITEM_" + (at + 1) + " = " + item.Split('|')[1] + "\r\n"));

    private static SetupFile FixtureFile(string path, string fixture) => new(path, Fixture(fixture), false, false, null);

    private async Task<SetupSnapshot> ReadOwnersAsync(FakeLoadoutBay bay) =>
        await ReadAsync(bay, new LoaderFileStore(Path.Combine(_root, "loadout.sqlite")));

    [Fact]
    public async Task FreeHdbootOnTheHardDiskIsOneMenu()
    {
        using var bay = OwnersFreeHdBoot();
        var set = StartupMenus.Of(await ReadOwnersAsync(bay));

        var menu = Assert.Single(set.Menus);
        Assert.Equal("Free HDBoot", menu.Launcher);
        Assert.Equal("Free HDBoot's menu", menu.Title);
        Assert.Equal([FreeHdBootCnf], menu.Paths);
        Assert.False(menu.IsButtons);
        Assert.Equal(MenuFamily.FreeHdBoot, menu.Family);
        Assert.Equal(11, menu.Menu!.Items.Count);
        Assert.Null(menu.Buttons);

        // The owner's PS2 starts from its hard disk, so this is the menu it shows.
        Assert.Equal("Free HDBoot's menu, on the hard disk · shown at start-up", menu.ComboText);
        Assert.True(menu.ShownAtStartup);
        Assert.Equal("FREEHDB.CNF on the hard disk. Only its menu items change here.", menu.FileLine);
        Assert.Null(menu.ReadOnly);
        Assert.Empty(menu.Notes);
        Assert.Equal(string.Empty, menu.Tip);
        Assert.True(menu.CountsAsWay);
        Assert.False(menu.IsChained);
        Assert.Null(set.Card);
        Assert.Equal("Free HDBoot", StartupMenus.LaunchersLine(set));

        // A PS2 that may not start from its hard disk.
        var unknown = Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + FreeHdBootCnf), FixtureFile(FreeHdBootCnf, "FREEHDB-1966.CNF"))).Menus);
        Assert.Equal("Free HDBoot's menu, on the hard disk", unknown.ComboText);
        Assert.False(unknown.ShownAtStartup);
        Assert.False(unknown.UsedWhenStickIsOut);
    }

    [Fact]
    public async Task FreeHdbootsStickFileShowsWithTheNextOne()
    {
        using var bay = OwnersFreeHdBoot()
            .WithLauncher("fmcb", StickFreeHdb, Latin1(Menu("Stick test|mass:/BOOT/BOOT.ELF")))
            .WithLauncher("fmcb", Card1FreeHdb, Latin1(Menu("Card test|mc?:/BOOT/BOOT.ELF")));
        var set = StartupMenus.Of(await ReadOwnersAsync(bay));

        // Free HDBoot reads the stick's first, then the hard disk's when the stick is out; memory card 1's never.
        Assert.Equal([[StickFreeHdb], [FreeHdBootCnf]], set.Menus.Select(menu => menu.Paths));
        Assert.Equal("Free HDBoot's menu, on the USB stick · shown at start-up", set.Menus[0].ComboText);
        Assert.Equal("FREEHDB.CNF on the USB stick. Only its menu items change here.", set.Menus[0].FileLine);
        Assert.Equal([StickNote], set.Menus[0].Notes);
        Assert.Equal("Free HDBoot's menu, on the hard disk · used when the USB stick is out", set.Menus[1].ComboText);
        Assert.False(set.Menus[1].ShownAtStartup);
        Assert.Empty(set.Menus[1].Notes);
        Assert.Equal([false, true], set.Menus.Select(menu => menu.UsedWhenStickIsOut));
        Assert.Equal("Free HDBoot", StartupMenus.LaunchersLine(set));

        // Without the stick's file, the hard disk's is read first and memory card 1's still never.
        var noStick = StartupMenus.Of(Snapshot(
            Info("unknown", "fmcb|" + Card1FreeHdb, "fmcb|" + FreeHdBootCnf),
            FixtureFile(FreeHdBootCnf, "FREEHDB-1966.CNF"),
            FileOf(Card1FreeHdb, Menu("Card test|mc?:/BOOT/BOOT.ELF"))));
        Assert.Equal([FreeHdBootCnf], Assert.Single(noStick.Menus).Paths);
    }

    [Fact]
    public void FreeMcBootOnTheStickAndACardWithTheSameItemsIsOneMenuOfTwoFiles()
    {
        var set = StartupMenus.Of(Snapshot(
            Info("unknown", "fmcb|" + Card1Fmcb, "fmcb|" + StickFmcb),
            FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF"),
            FixtureFile(StickFmcb, "FREEMCB-1966.CNF")));

        var menu = Assert.Single(set.Menus);
        Assert.Equal("FreeMcBoot's menu", menu.Title);
        Assert.Equal([StickFmcb, Card1Fmcb], menu.Paths);
        Assert.Equal("FreeMcBoot's menu, on the USB stick and memory card 1", menu.ComboText);
        Assert.Equal("FREEMCB.CNF on the USB stick and memory card 1. Only its menu items change here.", menu.FileLine);
        Assert.Equal(MenuFamily.FreeMcBoot, menu.Family);
        Assert.Equal(8, menu.Menu!.Items.Count);
        Assert.Null(menu.ReadOnly);
        Assert.Empty(menu.Notes);
        Assert.Equal(CardTip, menu.Tip);

        // Both cards too, each a file FreeMcBoot may read.
        var cards = Assert.Single(StartupMenus.Of(Snapshot(
            Info("unknown", "fmcb|" + Card2Fmcb, "fmcb|" + Card1Fmcb),
            FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF"),
            FixtureFile(Card2Fmcb, "FREEMCB-1966.CNF"))).Menus);
        Assert.Equal("FreeMcBoot's menu, on memory card 1 and memory card 2", cards.ComboText);
    }

    [Fact]
    public void FreeMcBootOnTheStickAndACardWithDifferentItemsShowsApart()
    {
        var set = StartupMenus.Of(Snapshot(
            Info("unknown", "fmcb|" + Card1Fmcb, "fmcb|" + StickFmcb),
            FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF"),
            FileOf(StickFmcb, Menu("Stick test|mass:/BOOT/BOOT.ELF"))));

        Assert.Equal([[StickFmcb], [Card1Fmcb]], set.Menus.Select(menu => menu.Paths));
        Assert.Equal(["FreeMcBoot's menu, on the USB stick", "FreeMcBoot's menu, on memory card 1"], set.Menus.Select(menu => menu.ComboText));
        Assert.Equal([StickNote, L17], set.Menus[0].Notes);
        Assert.Equal([L17], set.Menus[1].Notes);
        Assert.All(set.Menus, menu => Assert.Null(menu.ReadOnly));
        Assert.Equal("FreeMcBoot", StartupMenus.LaunchersLine(set));
    }

    [Fact]
    public void ThreeFilesWithDifferentItemsAreNotCalledTwo()
    {
        var set = StartupMenus.Of(Snapshot(
            Info("unknown", "fmcb|" + Card1Fmcb, "fmcb|" + Card2Fmcb, "fmcb|" + StickFmcb),
            FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF"),
            FileOf(Card2Fmcb, Menu("Card 2 test|mc1:/BOOT/BOOT.ELF")),
            FileOf(StickFmcb, Menu("Stick test|mass:/BOOT/BOOT.ELF"))));

        Assert.Equal(3, set.Menus.Count);
        Assert.All(set.Menus, menu => Assert.Contains("These files have different items, so Loadout changes them one at a time.", menu.Notes));
        Assert.DoesNotContain(set.Menus, menu => menu.Notes.Contains(L17));
    }

    [Fact]
    public void FunTunasTwoCardsAndOsdMenusTwoCardsFollowTheSameRule()
    {
        const string card1 = "mc0:/BOOT/FUNTUNA.CNF";
        const string card2 = "mc1:/BOOT/FUNTUNA.CNF";
        const string osd1 = "mc0:/SYS-CONF/OSDMENU.CNF";
        const string osd2 = "mc1:/SYS-CONF/OSDMENU.CNF";
        var sample = SetupFixture("OSDMENU-sample.CNF");
        var set = StartupMenus.Of(Snapshot(
            Info("unknown", "funtuna|" + card1, "funtuna|" + card2, "fmcb|" + osd1, "fmcb|" + osd2),
            FixtureFile(card1, "FUNTUNA.CNF"),
            FixtureFile(card2, "FUNTUNA.CNF"),
            new SetupFile(osd1, sample, false, false, null),
            FileOf(osd2, System.Text.Encoding.Latin1.GetString(sample).Replace("Shutdown", "Power off", StringComparison.Ordinal))));

        Assert.Equal(
            ["FunTuna's menu, on memory card 1 and memory card 2", "OSDMenu's menu, on memory card 1", "OSDMenu's menu, on memory card 2"],
            set.Menus.Select(menu => menu.ComboText));
        Assert.Equal([card1, card2], set.Menus[0].Paths);
        Assert.Equal(MenuFamily.FunTuna, set.Menus[0].Family);
        Assert.Empty(set.Menus[0].Notes);
        Assert.Equal([L17], set.Menus[1].Notes);
        Assert.Equal([L17], set.Menus[2].Notes);
        Assert.Equal(MenuFamily.OsdMenu, set.Menus[1].Family);
        Assert.Equal("OSDMENU.CNF on memory card 1. Only its menu items change here.", set.Menus[1].FileLine);
        Assert.Equal("FunTuna or OSDMenu", StartupMenus.LaunchersLine(set));

        // FunTuna reads the stick's file first, then the card it starts from.
        var stick = StartupMenus.Of(Snapshot(
            Info("unknown", "funtuna|" + card1, "funtuna|mass0:/FUNTUNA.CNF", "funtuna|" + card2),
            FixtureFile(card1, "FUNTUNA.CNF"),
            FixtureFile(card2, "FUNTUNA.CNF"),
            FileOf("mass0:/FUNTUNA.CNF", Menu("Stick test|mass:/BOOT/BOOT.ELF"))));
        Assert.Equal(
            ["FunTuna's menu, on the USB stick", "FunTuna's menu, on memory card 1 and memory card 2 · used when the USB stick is out"],
            stick.Menus.Select(menu => menu.ComboText));
    }

    [Fact]
    public void Ps2bbl120sCardFileRanksWithTheNewOne()
    {
        const string old = "mc1:/PS2BBL/CONFIG.INI";
        const string current = "mc1:/SYS-CONF/PS2BBL.INI";
        const string card1 = "mc0:/SYS-CONF/PS2BBL.INI";
        var same = StartupMenus.Of(Snapshot(
            Info("unknown", "ps2bbl|" + card1, "ps2bbl|" + old, "ps2bbl|" + current),
            FixtureFile(old, "PS2BBL-1.2.0.INI"),
            FixtureFile(current, "PS2BBL-1.2.0.INI"),
            FixtureFile(card1, "PS2BBL.INI")));

        // Memory card 2's two files rank the same, before memory card 1's.
        var menu = Assert.Single(same.Menus);
        Assert.Equal([old, current], menu.Paths);
        Assert.Equal("PS2BBL's buttons, on memory card 2", menu.ComboText);
        Assert.Equal(
            "CONFIG.INI and PS2BBL.INI on memory card 2. PS2BBL starts these when you hold a button while the PS2 starts. Only these change here.",
            menu.FileLine);

        var apart = StartupMenus.Of(Snapshot(
            Info("unknown", "ps2bbl|" + old, "ps2bbl|" + current),
            FixtureFile(old, "PS2BBL-1.2.0.INI"),
            FileOf(current, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\n")));
        Assert.Equal([[old], [current]], apart.Menus.Select(each => each.Paths));
        Assert.All(apart.Menus, each => Assert.Equal([L17], each.Notes));
    }

    [Fact]
    public void Ps2bblExtendedsStickFileDoesntComeBeforeTheCards()
    {
        const string stick = "mass0:/PS2BBL/CONFIG.INI";
        const string card = "mc0:/SYS-CONF/PS2BBL.INI";
        var extended = StartupMenus.Of(Snapshot(
            Info("unknown", "ps2bbl|" + stick, "ps2bbl|" + card),
            FixtureFile(stick, "PS2BBL.INI"),
            new SetupFile(card, SetupFixture("PS2BBL-extended.INI"), false, false, null)));

        // PS2BBL Extended reads the stick's PS2BBL/CONFIG.INI only when it started from the stick.
        var menu = Assert.Single(extended.Menus);
        Assert.Equal([card], menu.Paths);
        Assert.True(menu.Buttons!.Extended);

        // Upstream PS2BBL reads the stick's first.
        var upstream = StartupMenus.Of(Snapshot(
            Info("unknown", "ps2bbl|" + stick, "ps2bbl|" + card),
            FixtureFile(stick, "PS2BBL.INI"),
            FixtureFile(card, "PS2BBL-1.2.0.INI")));
        Assert.Equal(
            ["PS2BBL's buttons, on the USB stick", "PS2BBL's buttons, on memory card 1 · used when the USB stick is out"],
            upstream.Menus.Select(each => each.ComboText));
        Assert.Equal([false, true], upstream.Menus.Select(each => each.UsedWhenStickIsOut));
        Assert.False(menu.UsedWhenStickIsOut);
    }

    [Fact]
    public void Ps2bblIsButtons()
    {
        const string path = "mc0:/PS2BBL/CONFIG.INI";
        var set = StartupMenus.Of(Snapshot(Info("unknown", "ps2bbl|" + path), FixtureFile(path, "PS2BBL-1.2.0.INI")));

        var menu = Assert.Single(set.Menus);
        Assert.Equal("PS2BBL", menu.Launcher);
        Assert.Equal("PS2BBL's buttons", menu.Title);
        Assert.True(menu.IsButtons);
        Assert.Null(menu.Family);
        Assert.Null(menu.Menu);
        Assert.Equal("AUTO", menu.Buttons!.Entries[0].Key);
        Assert.Equal("PS2BBL's buttons, on memory card 1", menu.ComboText);
        Assert.Equal(
            "CONFIG.INI on memory card 1. PS2BBL starts these when you hold a button while the PS2 starts. Only these change here.",
            menu.FileLine);
        Assert.Null(menu.ReadOnly);
        Assert.Equal(CardTip, menu.Tip);
        Assert.True(menu.CountsAsWay);
        Assert.Equal("PS2BBL", StartupMenus.LaunchersLine(set));

        // Its boot folder's file and the file after it: PS2BBL reads one or the other.
        var boot = StartupMenus.Of(Snapshot(
            Info("unknown", "ps2bbl|mc0:/SYS-CONF/PS2BBL.INI", "ps2bbl|mc0:/BOOT/CONFIG.INI"),
            FixtureFile("mc0:/BOOT/CONFIG.INI", "UMCS-CONFIG.INI"),
            FixtureFile("mc0:/SYS-CONF/PS2BBL.INI", "UMCS-PS2BBL.INI")));
        Assert.Equal(["mc0:/BOOT/CONFIG.INI", "mc0:/SYS-CONF/PS2BBL.INI"], Assert.Single(boot.Menus).Paths);
    }

    [Fact]
    public void HosdMenuOnAPsbbnDiskIsReadOnly()
    {
        var snapshot = Snapshot(
            Info("1", "fmcb|" + HosdMenu, "osdmbr|" + Osdmbr) + "apa_jail=1\n",
            FixtureFile(HosdMenu, "PSBBN-OSDMENU.CNF"),
            FixtureFile(Osdmbr, "PSBBN-OSDMBR.CNF"));
        var set = StartupMenus.Of(snapshot);

        var menu = Assert.Single(set.Menus);
        Assert.Equal("HOSDMenu", menu.Launcher);
        Assert.Equal("HOSDMenu's menu", menu.Title);
        Assert.Equal(MenuFamily.OsdMenu, menu.Family);
        Assert.Equal("PSBBN's installer rebuilds this menu each time you sync from the PC, so Loadout leaves it as it is.", menu.ReadOnly);
        Assert.False(menu.ReadOnlyIsWarning);
        Assert.Equal(5, menu.Menu!.Items.Count);
        Assert.True(menu.CountsAsWay);

        // PSBBN's start-up shows PSBBN when no button is held, not HOSDMenu.
        Assert.False(menu.ShownAtStartup);
        Assert.Equal("HOSDMenu's menu, on the hard disk", menu.ComboText);
        Assert.Null(set.Card);

        // OSDMenu MBR's start-up that starts HOSDMenu with no button held shows its menu.
        var hosdsys = Snapshot(
            Info("1", "fmcb|" + HosdMenu, "osdmbr|" + Osdmbr) + "apa_jail=1\n",
            FixtureFile(HosdMenu, "PSBBN-OSDMENU.CNF"),
            FileOf(Osdmbr, "boot_auto = $HOSDSYS\nboot_cross = $PSBBN\n"));
        Assert.True(Assert.Single(StartupMenus.Of(hosdsys).Menus).ShownAtStartup);

        // HOSDMenu on a disk that isn't PSBBN's changes as any menu.
        var plain = Assert.Single(StartupMenus.Of(Snapshot(Info("1", "fmcb|" + HosdMenu), FixtureFile(HosdMenu, "PSBBN-OSDMENU.CNF"))).Menus);
        Assert.Null(plain.ReadOnly);
        Assert.Equal("HOSDMenu's menu, on the hard disk · shown at start-up", plain.ComboText);
    }

    [Fact]
    public void AFileLoadoutCantReadEveryLineOfIsReadOnlyWithAWarning()
    {
        var text = Menu("Open PS2 Loader|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF") + "name_OSDSYS_ITEM_02 = Two\r\n";
        var menu = Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, text))).Menus);

        Assert.Equal("Loadout can't read every line of FREEHDB.CNF, so it changes nothing in Free HDBoot's menu.", menu.ReadOnly);
        Assert.True(menu.ReadOnlyIsWarning);
        Assert.Equal("Open PS2 Loader", Assert.Single(menu.Menu!.Items).Name);
        Assert.Equal("FREEHDB.CNF on the hard disk. Only its menu items change here.", menu.FileLine);

        var buttons = Assert.Single(StartupMenus.Of(Snapshot(
            Info("unknown", "ps2bbl|mc0:/SYS-CONF/PS2BBL.INI"), FileOf("mc0:/SYS-CONF/PS2BBL.INI", "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\nLK_Auto_E2 = mc?:/APPS/ULE.ELF\n"))).Menus);
        Assert.Equal("Loadout can't read every line of PS2BBL.INI, so it changes nothing in PS2BBL's buttons.", buttons.ReadOnly);
        Assert.True(buttons.ReadOnlyIsWarning);
    }

    [Fact]
    public void AMultiInstallCardIsReadOnly()
    {
        var menu = Assert.Single(StartupMenus.Of(Snapshot(
            Info("unknown", "fmcb|" + Card1Fmcb) + "marker=mc0:/SYS-CONF/FMCBUINST.dat\n",
            FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF"))).Menus);

        Assert.Equal("FreeMcBoot is set up on memory card 1 for several PS2 models, so Loadout doesn't change FreeMcBoot's files or the start-up menu there. The card's saves can be changed on the Memory cards tab.", menu.ReadOnly);
        Assert.True(menu.ReadOnlyIsWarning);
        Assert.True(menu.CountsAsWay);
    }

    [Fact]
    public void APlaceTheGuardNeverChangesIsReadOnlyWithItsReason()
    {
        var never = FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF") with { Class = BayPathClass.Never, Reason = "Loadout Bay keeps this memory card's start-up as it is." };
        var menu = Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + Card1Fmcb), never)).Menus);

        Assert.Equal("Loadout Bay keeps this memory card's start-up as it is.", menu.ReadOnly);
        Assert.True(menu.ReadOnlyIsWarning);

        var silent = Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + Card1Fmcb), never with { Reason = string.Empty })).Menus);
        Assert.Equal("Loadout Bay never changes FreeMcBoot's settings on memory card 1.", silent.ReadOnly);
    }

    [Fact]
    public void AFileLoadoutBayCouldntReadIsReadOnlyWithItsMessageInPlainWords()
    {
        var busy = new SetupFile(Card1Fmcb, null, false, false, "Loadout Bay is installing a game, so " + Card1Fmcb + " has to wait.");
        var set = StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + Card1Fmcb, "fmcb|" + FreeHdBootCnf), busy, FixtureFile(FreeHdBootCnf, "FREEHDB-1966.CNF")));

        var menu = set.Menus.Single(each => each.Launcher == "FreeMcBoot");
        Assert.Equal("Loadout couldn't read FREEMCB.CNF on memory card 1: Loadout Bay is installing a game, so FREEMCB.CNF has to wait.", menu.ReadOnly);
        Assert.True(menu.ReadOnlyIsWarning);
        Assert.Null(menu.Menu);
        Assert.False(menu.CountsAsWay);
        Assert.Equal("FreeMcBoot's menu, on memory card 1", menu.ComboText);

        // The other menu isn't touched by it.
        Assert.Null(set.Menus.Single(each => each.Launcher == "Free HDBoot").ReadOnly);
    }

    [Fact]
    public void APs2bblFileLoadoutBayCouldntReadIsReadOnly()
    {
        const string path = "mc0:/SYS-CONF/PS2BBL.INI";
        var busy = new SetupFile(path, null, false, false, "Loadout Bay is installing a game, so " + path + " has to wait.");
        var set = StartupMenus.Of(Snapshot(Info("0", "ps2bbl|" + path, "fmcb|" + Card1Fmcb), busy, FixtureFile(Card1Fmcb, "UMCS-FREEMCB.CNF")));

        var menu = set.Menus.Single(each => each.IsButtons);
        Assert.Equal("Loadout couldn't read PS2BBL.INI on memory card 1: Loadout Bay is installing a game, so PS2BBL.INI has to wait.", menu.ReadOnly);
        Assert.True(menu.ReadOnlyIsWarning);
        Assert.Null(menu.Buttons);
        Assert.False(menu.CountsAsWay);
        Assert.Equal("PS2BBL's buttons, on memory card 1", menu.ComboText);

        // What PS2BBL starts with no button held can't be read, so no menu is the one shown at start-up, and FreeMcBoot's isn't chained.
        var fmcb = set.Menus.Single(each => each.Launcher == "FreeMcBoot");
        Assert.False(fmcb.ShownAtStartup);
        Assert.False(fmcb.IsChained);
    }

    [Fact]
    public void AnOsdMenuOrFunTunaFileLoadoutBayCouldntReadShowsApartFromTheOtherCard()
    {
        const string osd1 = "mc0:/SYS-CONF/OSDMENU.CNF";
        const string osd2 = "mc1:/SYS-CONF/OSDMENU.CNF";
        const string tuna1 = "mc0:/BOOT/FUNTUNA.CNF";
        const string tuna2 = "mc1:/BOOT/FUNTUNA.CNF";
        var set = StartupMenus.Of(Snapshot(
            Info("unknown", "fmcb|" + osd1, "fmcb|" + osd2, "funtuna|" + tuna1, "funtuna|" + tuna2),
            new SetupFile(osd1, SetupFixture("OSDMENU-sample.CNF"), false, false, null),
            new SetupFile(osd2, null, false, false, "The memory card in slot 2 reported an error."),
            new SetupFile(tuna1, null, false, false, "The memory card in slot 1 reported an error."),
            FixtureFile(tuna2, "FUNTUNA.CNF")));

        Assert.Equal(
            [("FunTuna's menu, on memory card 1", "Loadout couldn't read FUNTUNA.CNF on memory card 1: The memory card in slot 1 reported an error."),
                ("FunTuna's menu, on memory card 2", null),
                ("OSDMenu's menu, on memory card 1", null),
                ("OSDMenu's menu, on memory card 2", "Loadout couldn't read OSDMENU.CNF on memory card 2: The memory card in slot 2 reported an error.")],
            set.Menus.Select(menu => (menu.ComboText, menu.ReadOnly)));
        Assert.All(set.Menus, menu => Assert.Empty(menu.Notes));
        Assert.Equal([false, true, true, false], set.Menus.Select(menu => menu.CountsAsWay));
        Assert.Null(set.Menus[0].Menu);
        Assert.Null(set.Menus[3].Menu);
    }

    [Fact]
    public void AFileItsLauncherSkipsIsReadOnlyAndNoWay()
    {
        // FreeMcBoot 1.8 (launcher2.c loadConfig) refuses a whole file whose first key isn't CNF_version with a number,
        // and FunTuna's launcher is the same; Free HDBoot is closed source, so the line says only what Loadout sees: its
        // own default file starts with that line too.
        var noVersion = "hacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = Loadout Bay\r\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf\r\n";
        var menu = Assert.Single(StartupMenus.Of(Snapshot(Info("0", "fmcb|" + Card1Fmcb), FileOf(Card1Fmcb, noVersion))).Menus);

        Assert.Equal(
            "FREEMCB.CNF doesn't start with the version line FreeMcBoot's own files start with, so Loadout leaves it as it is.",
            menu.ReadOnly);
        Assert.True(menu.ReadOnlyIsWarning);
        Assert.False(menu.CountsAsWay);
        Assert.False(menu.ShownAtStartup);
        Assert.Single(menu.Menu!.Items);

        var zero = Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, "CNF_version = 0\r\n" + noVersion))).Menus);
        Assert.Equal(
            "FREEHDB.CNF doesn't start with the version line Free HDBoot's own files start with, so Loadout leaves it as it is.",
            zero.ReadOnly);

        // A comment first is no key; OSDMenu reads its file without one.
        Assert.Null(Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + Card1Fmcb), FileOf(Card1Fmcb, "# FreeMcBoot\r\n" + "CNF_version = 1\r\n" + noVersion))).Menus).ReadOnly);
        Assert.Null(Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|mc0:/SYS-CONF/OSDMENU.CNF"), new SetupFile("mc0:/SYS-CONF/OSDMENU.CNF", SetupFixture("OSDMENU-sample.CNF"), false, false, null))).Menus).ReadOnly);
    }

    [Fact]
    public void OnlyAFileThatFailsTheStrictParseOrLacksItsVersionLineIsRestorableWhileReadOnly()
    {
        StartupMenu Only(string info, params SetupFile[] files) => Assert.Single(StartupMenus.Of(Snapshot(info, files)).Menus);
        var menu = Menu("Open PS2 Loader|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF");

        // L5, a file the strict parse refuses (a menu or PS2BBL's buttons), and a file without its version line: an earlier
        // version can still be brought back.
        var unstrict = Only(Info("unknown", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, menu + "name_OSDSYS_ITEM_02 = Two\r\n"));
        Assert.NotNull(unstrict.ReadOnly);
        Assert.True(unstrict.Restorable);
        Assert.True(Only(Info("unknown", "ps2bbl|mc0:/SYS-CONF/PS2BBL.INI"), FileOf("mc0:/SYS-CONF/PS2BBL.INI", "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\nLK_Auto_E2 = mc?:/APPS/ULE.ELF\n")).Restorable);
        var noVersion = Only(Info("0", "fmcb|" + Card1Fmcb), FileOf(Card1Fmcb, "hacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = Browser\r\npath1_OSDSYS_ITEM_1 = OSDSYS\r\n"));
        Assert.NotNull(noVersion.ReadOnly);
        Assert.True(noVersion.Restorable);

        // A menu Loadout changes needs no such flag.
        Assert.False(Only(Info("unknown", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, menu)).Restorable);

        // A file that couldn't be read (Connect again is the way), PSBBN's menu, a multi-install card, a place the guard
        // never changes, and settings Loadout Bay couldn't read (where the refuse rule can't see the menus) stay as they are.
        Assert.False(Only(Info("unknown", "fmcb|" + Card1Fmcb), new SetupFile(Card1Fmcb, null, false, false, "The memory card in slot 1 reported an error.")).Restorable);
        Assert.False(Only(Info("1", "fmcb|" + HosdMenu, "osdmbr|" + Osdmbr) + "apa_jail=1\n", FixtureFile(HosdMenu, "PSBBN-OSDMENU.CNF"), FixtureFile(Osdmbr, "PSBBN-OSDMBR.CNF")).Restorable);
        Assert.False(Only(Info("unknown", "fmcb|" + Card1Fmcb) + "marker=mc0:/SYS-CONF/FMCBUINST.dat\n", FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF")).Restorable);
        Assert.False(Only(Info("unknown", "fmcb|" + Card1Fmcb), FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF") with { Class = BayPathClass.Never }).Restorable);
        Assert.False(Only(Info("unknown", "fmcb|" + FreeHdBootCnf) + "config_unparsed=1\n", FixtureFile(FreeHdBootCnf, "FREEHDB-1966.CNF")).Restorable);
        Assert.False(Only(Info("unknown", "fmcb|" + FreeHdBootCnf) + "config_unparsed=1\n", FileOf(FreeHdBootCnf, menu + "name_OSDSYS_ITEM_02 = Two\r\n")).Restorable);

        // "Save writes both": the stick's file fails the strict parse, which the line names, and the guard never changes the
        // card's, so neither goes back.
        var both = Only(
            Info("0", "fmcb|" + StickFmcb, "fmcb|" + Card1Fmcb),
            FileOf(StickFmcb, menu + "not a setting\r\n"),
            FileOf(Card1Fmcb, menu) with { Class = BayPathClass.Never });
        Assert.Equal([StickFmcb, Card1Fmcb], both.Paths);
        Assert.Equal("Loadout can't read every line of FREEMCB.CNF, so it changes nothing in FreeMcBoot's menu.", both.ReadOnly);
        Assert.False(both.Restorable);
    }

    [Fact]
    public void ConfigUnparsedMakesEveryMenuReadOnly()
    {
        var one = Assert.Single(StartupMenus.Of(Snapshot(
            Info("unknown", "fmcb|" + FreeHdBootCnf) + "config_unparsed=1\n", FixtureFile(FreeHdBootCnf, "FREEHDB-1966.CNF"))).Menus);
        Assert.Equal("Loadout couldn't read Free HDBoot's settings, so it leaves them as they are.", one.ReadOnly);
        Assert.True(one.ReadOnlyIsWarning);

        var several = StartupMenus.Of(Snapshot(
            Info("unknown", "fmcb|" + FreeHdBootCnf, "fmcb|" + Card1Fmcb) + "config_unparsed=1\n",
            FixtureFile(FreeHdBootCnf, "FREEHDB-1966.CNF"),
            FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF")));
        Assert.Equal(2, several.Menus.Count);
        Assert.All(several.Menus, menu => Assert.Equal("Loadout couldn't read the settings your PS2 starts with, so it leaves them as they are.", menu.ReadOnly));
    }

    [Fact]
    public void AMenuSwitchedOffSaysSoAndIsNoWay()
    {
        var off = Menu("Open PS2 Loader|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF").Replace("hacked_OSDSYS = 1", "hacked_OSDSYS = 0", StringComparison.Ordinal);
        var menu = Assert.Single(StartupMenus.Of(Snapshot(Info("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, off))).Menus);

        Assert.Equal(["Free HDBoot's menu is switched off in its settings, so the PS2 doesn't show it. Loadout leaves that setting as it is."], menu.Notes);
        Assert.False(menu.CountsAsWay);
        Assert.Null(menu.ReadOnly);
        Assert.False(menu.ShownAtStartup);

        var osd = System.Text.Encoding.Latin1.GetString(SetupFixture("OSDMENU-sample.CNF")).Replace("OSDSYS_custom_menu = 1", "OSDSYS_custom_menu = 0", StringComparison.Ordinal);
        var osdMenu = Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|mc1:/SYS-CONF/OSDMENU.CNF"), FileOf("mc1:/SYS-CONF/OSDMENU.CNF", osd))).Menus);
        Assert.Equal(["OSDMenu's menu is switched off in its settings, so the PS2 doesn't show it. Loadout leaves that setting as it is."], osdMenu.Notes);
        Assert.False(osdMenu.CountsAsWay);
    }

    [Fact]
    public void AStickMenuSaysItIsThereWhileTheStickIs()
    {
        var menu = Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + StickFmcb), FixtureFile(StickFmcb, "FREEMCB-1966.CNF"))).Menus);

        Assert.Equal([StickNote], menu.Notes);
        Assert.Equal("FreeMcBoot's menu, on the USB stick", menu.ComboText);
        Assert.Equal(string.Empty, menu.Tip);
    }

    [Fact]
    public void ACardMenusTipNamesTheCardImage()
    {
        Assert.Equal(CardTip, Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + Card2Fmcb), FixtureFile(Card2Fmcb, "FREEMCB-1966.CNF"))).Menus).Tip);
        Assert.Equal(string.Empty, Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + FreeHdBootCnf), FixtureFile(FreeHdBootCnf, "FREEHDB-1966.CNF"))).Menus).Tip);
    }

    [Fact]
    public void OnlyOsdmbrGivesItsCard()
    {
        var set = StartupMenus.Of(Snapshot(Info("1", "osdmbr|" + Osdmbr) + "apa_jail=1\n", FixtureFile(Osdmbr, "PSBBN-OSDMBR.CNF")));

        Assert.Empty(set.Menus);
        Assert.Equal("OSDMenu's start-up, as PSBBN sets it up, has no menu Loadout can change", set.Card);
        Assert.Equal("Loadout leaves it as it is.", set.CardDetail);
        Assert.Equal(string.Empty, StartupMenus.LaunchersLine(set));
    }

    [Fact]
    public void NoLauncherGivesItsCard()
    {
        const string headline = "Loadout doesn't know how this PS2 starts its programs";
        const string detail = "So it leaves its start-up as it is. If your PS2 starts from a memory card or a USB stick, put it in and Connect again.";
        var none = StartupMenus.Of(Snapshot());
        Assert.Empty(none.Menus);
        Assert.Equal((headline, detail), (none.Card, none.CardDetail));
        Assert.Equal(string.Empty, StartupMenus.LaunchersLine(none));

        // A launcher whose file is on a card that isn't in, and one Loadout doesn't know, are none either.
        var gone = StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + Card1Fmcb, "other|mc0:/SYS-CONF/OTHER.CNF")));
        Assert.Empty(gone.Menus);
        Assert.Equal(headline, gone.Card);
    }

    [Fact]
    public void TheMenuShownAtStartUpIsMarkedWhenLoadoutCanTell()
    {
        SetupFile[] files = [FixtureFile(FreeHdBootCnf, "FREEHDB-1966.CNF"), FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF")];
        string[] launchers = ["fmcb|" + Card1Fmcb, "fmcb|" + FreeHdBootCnf];

        // The PS2 starts from its hard disk: Free HDBoot's menu.
        var disk = StartupMenus.Of(Snapshot(Info("1", launchers), files));
        Assert.Equal(["Free HDBoot's menu, on the hard disk · shown at start-up", "FreeMcBoot's menu, on memory card 1"], disk.Menus.Select(menu => menu.ComboText));
        Assert.Equal([true, false], disk.Menus.Select(menu => menu.ShownAtStartup));
        Assert.Equal("Free HDBoot or FreeMcBoot", StartupMenus.LaunchersLine(disk));

        // It doesn't: the only memory card launcher's.
        var card = StartupMenus.Of(Snapshot(Info("0", launchers), files));
        Assert.Equal(["Free HDBoot's menu, on the hard disk", "FreeMcBoot's menu, on memory card 1 · shown at start-up"], card.Menus.Select(menu => menu.ComboText));

        // PS2BBL's entry for no button starts FreeMcBoot (UMCS's card): FreeMcBoot's menu, which PS2BBL chains to.
        var umcs = StartupMenus.Of(Snapshot(
            Info("unknown", "ps2bbl|mc0:/SYS-CONF/PS2BBL.INI", "ps2bbl|mc0:/BOOT/CONFIG.INI", "fmcb|" + Card1Fmcb),
            FixtureFile("mc0:/SYS-CONF/PS2BBL.INI", "UMCS-PS2BBL.INI"),
            FixtureFile("mc0:/BOOT/CONFIG.INI", "UMCS-CONFIG.INI"),
            FixtureFile(Card1Fmcb, "UMCS-FREEMCB.CNF")));
        Assert.Equal(
            ["FreeMcBoot's menu, on memory card 1 · shown at start-up", "PS2BBL's buttons, on memory card 1"],
            umcs.Menus.Select(menu => menu.ComboText));
        Assert.True(umcs.Menus[0].IsChained);
        Assert.False(umcs.Menus[1].IsChained);
        Assert.Equal("FreeMcBoot or PS2BBL", StartupMenus.LaunchersLine(umcs));

        // Loadout can't tell: none is marked.
        Assert.All(StartupMenus.Of(Snapshot(Info("unknown", launchers), files)).Menus, menu => Assert.False(menu.ShownAtStartup));
        Assert.All(
            StartupMenus.Of(Snapshot(
                Info("0", "fmcb|" + Card1Fmcb, "fmcb|mc1:/SYS-CONF/OSDMENU.CNF"),
                FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF"),
                new SetupFile("mc1:/SYS-CONF/OSDMENU.CNF", SetupFixture("OSDMENU-sample.CNF"), false, false, null))).Menus,
            menu => Assert.False(menu.ShownAtStartup));
    }

    [Fact]
    public void AChainedLauncherIsOneOnlyWhileAPs2bblEntryStartsIt()
    {
        var alone = Assert.Single(StartupMenus.Of(Snapshot(Info("unknown", "fmcb|" + Card1Fmcb), FixtureFile(Card1Fmcb, "UMCS-FREEMCB.CNF"))).Menus);
        Assert.False(alone.IsChained);

        // PS2BBL starts OSDMenu under R1, and OPL by itself: OSDMenu's menu is chained, but not the one shown at start-up.
        var ps2bbl = "LK_AUTO_E1 = mc?:/APPS/OPNPS2LD.ELF\nLK_R1_E1 = mc?:/OSDMENU/patcher.elf\n";
        var set = StartupMenus.Of(Snapshot(
            Info("unknown", "ps2bbl|mc0:/SYS-CONF/PS2BBL.INI", "fmcb|mc0:/SYS-CONF/OSDMENU.CNF"),
            FileOf("mc0:/SYS-CONF/PS2BBL.INI", ps2bbl),
            new SetupFile("mc0:/SYS-CONF/OSDMENU.CNF", SetupFixture("OSDMENU-sample.CNF"), false, false, null)));
        var osdMenu = set.Menus.Single(menu => menu.Launcher == "OSDMenu");
        Assert.True(osdMenu.IsChained);
        Assert.False(osdMenu.ShownAtStartup);
    }

    [Fact]
    public void LaunchersLineJoinsWithOr()
    {
        var three = StartupMenus.Of(Snapshot(
            Info("unknown", "fmcb|" + FreeHdBootCnf, "fmcb|" + Card1Fmcb, "ps2bbl|mass0:/PS2BBL/CONFIG.INI"),
            FixtureFile(FreeHdBootCnf, "FREEHDB-1966.CNF"),
            FixtureFile(Card1Fmcb, "FREEMCB-1966.CNF"),
            FixtureFile("mass0:/PS2BBL/CONFIG.INI", "PS2BBL.INI")));

        Assert.Equal("Free HDBoot, FreeMcBoot or PS2BBL", StartupMenus.LaunchersLine(three));
        Assert.Equal(
            ["Free HDBoot's menu, on the hard disk", "FreeMcBoot's menu, on memory card 1", "PS2BBL's buttons, on the USB stick"],
            three.Menus.Select(menu => menu.ComboText));
        Assert.Equal(string.Empty, StartupMenus.LaunchersLine(new StartupMenuSet([], null, null)));
    }

    [Fact]
    public void CanTakeBayIsAMenuLoadoutBaysItemCanGoInto()
    {
        const string hardDiskPath = "Hard disk browser|hdd0:__common:pfs:/BOOT/BOOT.ELF";
        const string ps2bbl = "mc0:/SYS-CONF/PS2BBL.INI";
        const string funTuna = "mc0:/BOOT/FUNTUNA.CNF";
        static bool Takes(string consoleInfo, string path, string text)
        {
            var snapshot = Snapshot(consoleInfo, FileOf(path, text));
            return StartupMenus.CanTakeBay(Assert.Single(StartupMenus.Of(snapshot).Menus), snapshot);
        }

        // Free HDBoot starts from the hard disk wherever its file is.
        Assert.True(Takes(Info("1", "fmcb|" + FreeHdBootCnf), FreeHdBootCnf, Menu("Browser|mc?:/BOOT/BOOT.ELF")));
        Assert.True(Takes(Info("0", "fmcb|" + StickFreeHdb), StickFreeHdb, Menu("Browser|mc?:/BOOT/BOOT.ELF")));

        // A launcher on a memory card only with a path on the hard disk in its file; FunTuna never.
        Assert.False(Takes(Info("0", "fmcb|" + Card1Fmcb), Card1Fmcb, Menu("Browser|mc?:/BOOT/BOOT.ELF")));
        Assert.True(Takes(Info("0", "fmcb|" + Card1Fmcb), Card1Fmcb, Menu(hardDiskPath)));
        Assert.False(Takes(Info("0", "funtuna|" + funTuna), funTuna, Menu(hardDiskPath)));

        // PS2BBL: a free button, and an entry on the hard disk.
        Assert.False(Takes(Info("0", "ps2bbl|" + ps2bbl), ps2bbl, "LK_AUTO_E1 = mc0:/BOOT/BOOT.ELF\r\n"));
        Assert.True(Takes(Info("0", "ps2bbl|" + ps2bbl), ps2bbl, "LK_AUTO_E1 = mc0:/BOOT/BOOT.ELF\r\nLK_R1_E1 = hdd0:__common:pfs:/BOOT/BOOT.ELF\r\n"));
        string[] every = ["AUTO", "SELECT", "START", "L1", "L2", "L3", "R1", "R2", "R3", "UP", "DOWN", "LEFT", "RIGHT", "TRIANGLE", "CIRCLE", "CROSS", "SQUARE"];
        Assert.False(Takes(Info("0", "ps2bbl|" + ps2bbl), ps2bbl, string.Concat(every.Select(key => "LK_" + key + "_E1 = hdd0:__common:pfs:/BOOT/BOOT.ELF\r\n"))));

        // Not a menu Loadout leaves as it is, one switched off, a full one, nor without OPL's partition for Loadout Bay.
        Assert.False(Takes(Info("1", "fmcb|" + FreeHdBootCnf), FreeHdBootCnf, Menu(hardDiskPath) + "not a setting\r\n"));
        Assert.False(Takes(Info("1", "fmcb|" + FreeHdBootCnf), FreeHdBootCnf, Menu(hardDiskPath).Replace("hacked_OSDSYS = 1", "hacked_OSDSYS = 0", StringComparison.Ordinal)));
        Assert.False(Takes(Info("1", "fmcb|" + FreeHdBootCnf), FreeHdBootCnf, Menu([.. Enumerable.Range(1, 100).Select(item => "Item " + item + "|mc?:/BOOT/BOOT.ELF")])));
        Assert.False(Takes(
            "romver=0160EC20020319\nhdd_boot=1\nopl_partition=\nopl_free=0\napa_jail=0\nlauncher=fmcb|" + FreeHdBootCnf + "\n",
            FreeHdBootCnf,
            Menu(hardDiskPath)));
    }
}
