using System.Text;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class MenuSessionTests : IDisposable
{
    // Apps in OPL's APPS on the hard disk as a launcher's settings write them (LauncherConfigs.BayEntryPath's form).
    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string WleItem = "hdd0:+OPL:pfs:/APPS/wLaunchELF/BOOT.ELF";

    private const string NhddlItem = "hdd0:+OPL:pfs:/APPS/NHDDL/nhddl.elf";

    private const string HdlItem = "hdd0:+OPL:pfs:/APPS/HDLGameInstaller/HDLGameInstaller.elf";

    // A path on the hard disk in a launcher's file on a card: the proof that it starts programs from there.
    private const string HddProof = "Hard disk browser|hdd0:__common:pfs:/BOOT/BOOT.ELF";

    private const string StickFmcb = "mass0:/FREEMCB.CNF";

    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string Card1OsdMenu = "mc0:/SYS-CONF/OSDMENU.CNF";

    private const string FunTunaCnf = "mc0:/BOOT/FUNTUNA.CNF";

    private const string Ps2bblCard = "mc0:/SYS-CONF/PS2BBL.INI";

    private const string DiskSettings = "hdd0:+OPL/conf_opl.cfg";

    private const string FreeHdBootBar = "Free HDBoot shows the menu the next time the PS2 starts.";

    private const string Ps2bblBar = "PS2BBL uses them the next time the PS2 starts.";

    private const string MenuRefusal = "Loadout Bay could no longer be started. Keep this item.";

    private const string ButtonRefusal = "Loadout Bay could no longer be started. Keep this button.";

    // The save bar's line when the changes as a whole would leave Loadout Bay no way to start.
    private const string BarRefusal = "Loadout Bay could no longer be started after these changes: Undo changes puts its way back.";

    private const string NoWayLine = "Loadout Bay isn't in a start-up menu: Add item… can put it there.";

    private const string NoButtonLine = "Something must start when no button is held: give No button another app first.";

    private const string OwnMenu = "The PS2's own menu";

    // The PS2's own menu offered while an item of the menu starts it already.
    private const string OwnMenuThere = OwnMenu + " (already in the menu)";

    private const string Disc = "The disc in the drive";

    // PS2BBL's file on memory card 1: OPL on the hard disk with no button held, wLaunchELF on R1 (the hard disk's, then a card's).
    private const string Buttons = "LK_AUTO_E1 = " + OplItem + "\r\n# hotkeys\r\nLK_R1_E1 = " + WleItem + "\r\nLK_R1_E2 = mc?:/BOOT/BOOT.ELF\r\n";

    private static readonly string[] EveryButton =
        ["AUTO", "SELECT", "START", "L1", "L2", "L3", "R1", "R2", "R3", "UP", "DOWN", "LEFT", "RIGHT", "TRIANGLE", "CIRCLE", "CROSS", "SQUARE"];

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-menu-session-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private static PsApp Hdl() => AppInApps("HDLGameInstaller", "HDLGameInstaller", "HDLGameInstaller.elf");

    private static PsApp Nhddl() => AppInApps("NHDDL", "NHDDL", "nhddl.elf");

    // The OPL Free HDBoot's menu starts, without a title.cfg.
    private static PsApp Opl() => AppInApps("OPL", "Open PS2 Loader", "OPNPS2LD.ELF") with { LauncherOnly = true };

    private static PsApp Wle() => AppInApps("wLaunchELF", "wLaunchELF", "BOOT.ELF");

    // Free HDBoot's menu on the hard disk of a PS2 that starts from it, these apps in OPL's APPS (in PsApps' order, by
    // title), and other files.
    private static SetupSnapshot FreeHdBoot(string menu, PsApp[] apps, params SetupFile[] others) =>
        Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), [FileOf(FreeHdBootCnf, menu), .. others]) with { Apps = apps };

    // A launcher's file on a memory card or the USB stick of a PS2 that doesn't start from its hard disk.
    private static SetupSnapshot OnCard(string kind, string path, string text, params PsApp[] apps) =>
        Snapshot(LaunchersInfo("0", kind + "|" + path), FileOf(path, text)) with { Apps = apps };

    private static SetupSnapshot Ps2bbl(string text = Buttons) => OnCard("ps2bbl", Ps2bblCard, text, Nhddl(), Opl(), Wle());

    private static StartupMenu Only(SetupSnapshot snapshot) => Assert.Single(StartupMenus.Of(snapshot).Menus);

    private static MenuSession Session(SetupSnapshot snapshot) => MenuSession.From(Only(snapshot), snapshot);

    // A choice of Add item… for the menu as the session has it.
    private static AddChoice Choice(MenuSession session, SetupSnapshot snapshot, string text) =>
        Assert.Single(MenuSession.Choices(session.Edited, snapshot, []), choice => choice.Text == text);

    private static IEnumerable<string> Texts(StartupMenu menu, SetupSnapshot snapshot) => Offered(MenuSession.Choices(menu, snapshot, []));

    // Add item…'s choices by their text but the last, which is always "Another program on the PS2…".
    private static IEnumerable<string> Offered(IReadOnlyList<AddChoice> choices)
    {
        Assert.Equal("Another program on the PS2…", choices[^1].Text);
        return choices.SkipLast(1).Select(choice => choice.Text);
    }

    private static string Written(MenuSession session, string path) => Encoding.Latin1.GetString(session.Files()[path]!);

    // A copy on this PC, kept by a save at noon on that day of November 2026.
    private static SetupCopy Copy(string path, int day) =>
        new("2026-11-" + day + " 12.00.00", path, new DateTimeOffset(2026, 11, day, 12, 0, 0, TimeSpan.Zero), 0, string.Empty, string.Empty);

    [Fact]
    public void RowsShowNamesAndWhatTheyStart()
    {
        var snapshot = FreeHdBoot(
            MenuText("Open PS2 Loader|" + OplItem, "wLaunchELF|" + WleItem, "Loadout Bay|" + BayItem, "Browser|OSDSYS")
                + "name_OSDSYS_ITEM_5 = BOOT\r\npath1_OSDSYS_ITEM_5 = mc?:/BOOT/BOOT.ELF\r\npath2_OSDSYS_ITEM_5 = mass:/BOOT/BOOT.ELF\r\n",
            [BayInApps(), Opl(), Wle()]);
        var session = Session(snapshot);

        Assert.Equal(["Open PS2 Loader", "wLaunchELF", "Loadout Bay", "Browser", "BOOT"], session.Rows.Select(row => row.Name));
        Assert.Equal(
            [
                "Open PS2 Loader, on the hard disk",
                "wLaunchELF, on the hard disk",
                "Loadout Bay, on the hard disk",
                OwnMenu,
                "BOOT.ELF on either memory card, or BOOT.ELF on the USB stick",
            ],
            session.Rows.Select(row => row.Starts));

        // The tooltip shows the item's paths as written.
        Assert.Equal(OplItem, session.Rows[0].ToolTip);
        Assert.Equal("mc?:/BOOT/BOOT.ELF\nmass:/BOOT/BOOT.ELF", session.Rows[4].ToolTip);
        Assert.All(session.Rows, row => Assert.False(row.Changed));
        Assert.All(session.Rows, row => Assert.False(row.IsSeparator));
        Assert.True(session.CanEdit);
        Assert.True(session.CanAdd);
        Assert.Equal(0, session.Changes);
        Assert.Empty(session.ChangeItems);
        Assert.Empty(session.Files());
        Assert.False(session.CanSave);
        Assert.Equal("Free HDBoot's menu has no items. Add one.", session.EmptyText);

        // OSDMenu's separator: its name without $!, starting nothing; a rename keeps it a separator.
        var osd = OnCard("fmcb", Card1OsdMenu, "name_OSDSYS_ITEM_1 = $!Games\r\nname_OSDSYS_ITEM_2 = Browser\r\npath1_OSDSYS_ITEM_2 = OSDSYS\r\n");
        var separator = Session(osd);
        Assert.Equal(new MenuRow("Games", string.Empty, string.Empty, false, true, true, string.Empty), separator.Rows[0]);
        var renamed = separator.Rename(0, "Media");
        Assert.Equal(new MenuRow("Media", string.Empty, string.Empty, true, true, true, string.Empty), renamed.Rows[0]);
        Assert.Equal(["Renamed: Games → Media"], renamed.ChangeItems);
        Assert.StartsWith("name_OSDSYS_ITEM_1 = $!Media\r\n", Written(renamed, Card1OsdMenu), StringComparison.Ordinal);
    }

    [Fact]
    public void ARenamedOrNewRowIsMarkedAndCounted()
    {
        const string menu = "CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = wLaunchELF\r\npath1_OSDSYS_ITEM_1 = " + WleItem
            + "\r\nname_OSDSYS_ITEM_2 = Browser\r\npath1_OSDSYS_ITEM_2 = OSDSYS\r\n";
        var snapshot = FreeHdBoot(menu, [Nhddl(), Wle()]);
        var session = Session(snapshot);
        Assert.Equal(FreeHdBootBar, session.BarLine);

        var renamed = session.Rename(0, "wLE 2026");
        Assert.Equal(["wLE 2026", "Browser"], renamed.Rows.Select(row => row.Name));
        Assert.Equal([true, false], renamed.Rows.Select(row => row.Changed));
        Assert.Equal(1, renamed.Changes);
        Assert.Equal("1 change · " + FreeHdBootBar, renamed.BarLine);
        Assert.False(renamed.BarLineIsWarning);
        Assert.True(renamed.CanSave);

        // Only the item's name line changes.
        Assert.Equal(menu.Replace("ITEM_1 = wLaunchELF", "ITEM_1 = wLE 2026", StringComparison.Ordinal), Written(renamed, FreeHdBootCnf));

        // A new item goes to the end with the number after the last item's, and is marked.
        var added = renamed.Add(Choice(renamed, snapshot, "NHDDL"), "NHDDL");
        Assert.Equal(["wLE 2026", "Browser", "NHDDL"], added.Rows.Select(row => row.Name));
        Assert.Equal([true, false, true], added.Rows.Select(row => row.Changed));
        Assert.Equal("NHDDL, on the hard disk", added.Rows[2].Starts);
        Assert.Equal(2, added.Changes);
        Assert.Equal("2 changes · " + FreeHdBootBar, added.BarLine);
        Assert.EndsWith(
            "path1_OSDSYS_ITEM_2 = OSDSYS\r\nname_OSDSYS_ITEM_3 = NHDDL\r\npath1_OSDSYS_ITEM_3 = " + NhddlItem + "\r\n",
            Written(added, FreeHdBootCnf),
            StringComparison.Ordinal);

        // The same name, or the first name again, is no change.
        Assert.Same(session, session.Rename(1, "Browser"));
        Assert.Equal(0, renamed.Rename(0, "wLaunchELF").Changes);

        // A name starting with $, an empty one, or one the file can't hold on one line, is refused.
        Assert.Throws<ArgumentException>(() => session.Rename(0, "$CDVD"));
        Assert.Throws<ArgumentException>(() => session.Rename(0, "  "));
        Assert.Throws<ArgumentException>(() => session.Rename(0, "wLE\r\nname_OSDSYS_ITEM_9 = x"));
        Assert.Throws<ArgumentException>(() => session.Add(Choice(session, snapshot, "NHDDL"), "$NHDDL"));
    }

    [Fact]
    public void ARemovedRowLeavesAndIsCounted()
    {
        const string browser = "name_OSDSYS_ITEM_2 = Browser\r\npath1_OSDSYS_ITEM_2 = OSDSYS\r\narg_OSDSYS_ITEM_2 = -x\r\n";
        const string menu = "CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = wLaunchELF\r\npath1_OSDSYS_ITEM_1 = " + WleItem + "\r\n"
            + browser + "LK_Auto_E1 = OSDSYS\r\nname_OSDSYS_ITEM_3 = Launch disc\r\npath1_OSDSYS_ITEM_3 = FASTBOOT\r\n";
        var snapshot = FreeHdBoot(menu, [Nhddl(), Wle()]);
        var session = Session(snapshot);

        var removed = session.Remove(1);
        Assert.Equal(["wLaunchELF", "Launch disc"], removed.Rows.Select(row => row.Name));
        Assert.All(removed.Rows, row => Assert.False(row.Changed));
        Assert.Equal(1, removed.Changes);
        Assert.Equal(["Removed: Browser"], removed.ChangeItems);
        Assert.Equal("1 change · " + FreeHdBootBar, removed.BarLine);

        // Every line of the item goes; the others keep their numbers and their place.
        Assert.Equal(menu.Replace(browser, string.Empty, StringComparison.Ordinal), Written(removed, FreeHdBootCnf));

        // A rename, a new item and a removal: 3 changes.
        var three = session.Rename(0, "wLE 2026").Add(Choice(session, snapshot, "NHDDL"), "NHDDL").Remove(1);
        Assert.Equal(["wLE 2026", "Launch disc", "NHDDL"], three.Rows.Select(row => row.Name));
        Assert.Equal(3, three.Changes);
        Assert.Equal("3 changes · " + FreeHdBootBar, three.BarLine);

        // A new item taken out again is no change.
        Assert.Equal(0, session.Add(Choice(session, snapshot, "NHDDL"), "NHDDL").Remove(3).Changes);
    }

    [Fact]
    public void UndoBringsEverythingBack()
    {
        var snapshot = FreeHdBoot(MenuText("wLaunchELF|" + WleItem, "Browser|OSDSYS", "Launch disc|FASTBOOT"), [Nhddl(), Wle()]);
        var session = Session(snapshot);
        var edited = session.Rename(0, "wLE 2026").Move(2, 0).Remove(2).Add(Choice(session, snapshot, "NHDDL"), "NHDDL");
        Assert.Equal(["Renamed: wLaunchELF → wLE 2026", "Moved: Launch disc, now 1st", "Removed: Browser", "Added: NHDDL"], edited.ChangeItems);
        Assert.Equal(4, edited.Changes);

        var undone = edited.Undo();
        Assert.Equal(session.Rows, undone.Rows);
        Assert.Equal(0, undone.Changes);
        Assert.Empty(undone.ChangeItems);
        Assert.Empty(undone.Files());
        Assert.False(undone.CanSave);
        Assert.Equal(FreeHdBootBar, undone.BarLine);
    }

    [Fact]
    public void MoveIsDisabledAtTheEnds()
    {
        const string head = "CNF_version = 1\r\nhacked_OSDSYS = 1\r\n# items\r\n";
        const string tail = "LK_Auto_E1 = OSDSYS\r\n";
        var session = Session(FreeHdBoot(
            head + "name_OSDSYS_ITEM_1 = A\r\npath1_OSDSYS_ITEM_1 = OSDSYS\r\nname_OSDSYS_ITEM_2 = B\r\npath1_OSDSYS_ITEM_2 = FASTBOOT\r\n"
                + "name_OSDSYS_ITEM_3 = C\r\npath1_OSDSYS_ITEM_3 = POWEROFF\r\n" + tail,
            []));
        Assert.False(session.CanMoveUp(0));
        Assert.True(session.CanMoveDown(0));
        Assert.True(session.CanMoveUp(2));
        Assert.False(session.CanMoveDown(2));
        Assert.Same(session, session.Move(0, -1));
        Assert.Same(session, session.Move(2, 3));
        Assert.Same(session, session.Move(1, 1));

        // C to the top: it alone counts as moved, and the items are numbered 1 to 3 in their new order where the first was.
        var moved = session.Move(2, 0);
        Assert.Equal(["C", "A", "B"], moved.Rows.Select(row => row.Name));
        Assert.Equal([true, false, false], moved.Rows.Select(row => row.Changed));
        Assert.Equal(["Moved: C, now 1st"], moved.ChangeItems);
        Assert.Equal(
            head + "name_OSDSYS_ITEM_1 = C\r\npath1_OSDSYS_ITEM_1 = POWEROFF\r\nname_OSDSYS_ITEM_2 = A\r\npath1_OSDSYS_ITEM_2 = OSDSYS\r\n"
                + "name_OSDSYS_ITEM_3 = B\r\npath1_OSDSYS_ITEM_3 = FASTBOOT\r\n" + tail,
            Written(moved, FreeHdBootCnf));
        Assert.True(moved.CanMoveUp(1));
        Assert.True(moved.CanMoveDown(1));

        // Of two swapped, the one moved counts; moved back, nothing changed and nothing is written.
        Assert.Equal(["Moved: B, now 1st"], session.Move(1, 0).ChangeItems);
        var back = moved.Move(0, 2);
        Assert.Equal(0, back.Changes);
        Assert.Empty(back.Files());
        Assert.False(back.CanSave);

        // PS2BBL's buttons have no order.
        Assert.False(Session(Ps2bbl()).CanMoveDown(0));
        Assert.Throws<InvalidOperationException>(() => Session(Ps2bbl()).Move(0, 1));
    }

    [Fact]
    public void TheRefusalAndTheRemovalSayWhichWayToStartTheBayRemains()
    {
        // OPL's item and Loadout Bay's, OPL's Apps tab off in the hard disk's settings: Loadout Bay's item is the last way,
        // and turning Apps on would let it go, which the refusal says.
        var off = Session(FreeHdBoot(
            MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem),
            [BayInApps(), Opl()],
            FileOf(DiskSettings, "app_mode=0\r\n")));
        Assert.False(off.Rows[1].RemoveEnabled);
        Assert.Equal(
            "Loadout Bay could no longer be started. Keep this item, or first set Apps (Applications Start Mode) to Manual or Auto on OPL's settings tab.",
            off.Rows[1].RemoveWhy);

        // With Apps on, it can go, and Save's question says the way that remains.
        var on = Session(FreeHdBoot(
            MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem),
            [BayInApps(), Opl()],
            FileOf(DiskSettings, "app_mode=1\r\n")));
        Assert.Equal(["Removed: Loadout Bay · it still starts from OPL's Apps tab"], on.Remove(1).ChangeItems);

        // Another item taken out says nothing of Loadout Bay.
        Assert.Equal(["Removed: Open PS2 Loader · no menu item starts OPL after this"], on.Remove(0).ChangeItems);
    }

    [Fact]
    public void RemoveIsDisabledOnTheLastWayToStartTheBay()
    {
        var session = Session(FreeHdBoot(MenuText("Browser|OSDSYS", "Loadout Bay|" + BayItem), [BayInApps()]));
        Assert.Equal(new MenuRow("Loadout Bay", "Loadout Bay, on the hard disk", BayItem, false, false, false, MenuRefusal), session.Rows[1]);
        Assert.True(session.Rows[0].RemoveEnabled);
        Assert.Equal(string.Empty, session.Rows[0].RemoveWhy);
        Assert.Throws<InvalidOperationException>(() => session.Remove(1));

        // With two items for it either can go, but not both: the session's other edits count.
        var both = Session(FreeHdBoot(MenuText("Loadout Bay|" + BayItem, "Bay again|" + BayItem), [BayInApps()]));
        Assert.All(both.Rows, row => Assert.True(row.RemoveEnabled));
        Assert.False(Assert.Single(both.Remove(0).Rows).RemoveEnabled);

        // While OPL's Apps tab is a way too, Loadout Bay's item can go, and then OPL's item is the last way.
        var opl = Session(FreeHdBoot(MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem), [BayInApps(), Opl()], FileOf(DiskSettings, "app_mode=1\r\n")));
        Assert.True(opl.Rows[1].RemoveEnabled);
        var gone = opl.Remove(1);
        Assert.True(gone.CanSave);
        Assert.False(gone.Rows[0].RemoveEnabled);
        Assert.Equal(MenuRefusal, gone.Rows[0].RemoveWhy);

        // PS2BBL's buttons, in its words.
        var buttons = Session(OnCard(
            "ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E1 = " + BayItem + "\r\nLK_R3_E1 = hdd0:__common:pfs:/BOOT/BOOT.ELF\r\n", BayInApps()));
        Assert.Equal(["No button", "L2", "R3"], buttons.Rows.Select(row => row.Name));
        Assert.False(buttons.Rows[1].RemoveEnabled);
        Assert.Equal(ButtonRefusal, buttons.Rows[1].RemoveWhy);
        Assert.True(buttons.Rows[0].RemoveEnabled);

        // So is the path on the hard disk that proves this card's PS2BBL starts programs from there: without it, Loadout
        // Bay's button would start it only perhaps.
        Assert.False(buttons.Rows[2].RemoveEnabled);
        Assert.Equal(ButtonRefusal, buttons.Rows[2].RemoveWhy);

        // A slim's FreeMcBoot whose item starts the Loadout Bay that runs from memory card 2, by any name.
        const string slim = "romver=0160EC20020319\nhdd_boot=0\nopl_partition=\nopl_free=0\napa_jail=0\nbay=mc1:/APPS/BAY.ELF\nlauncher=fmcb|" + Card1Fmcb + "\n";
        var card = Session(Snapshot(slim, FileOf(Card1Fmcb, MenuText("Browser|OSDSYS", "Bay|mc1:/APPS/BAY.ELF"))));
        Assert.Equal([true, false], card.Rows.Select(row => row.RemoveEnabled));
    }

    [Fact]
    public void TheBaysItemCanBeRenamedAndMoved()
    {
        var snapshot = FreeHdBoot(MenuText("Browser|OSDSYS", "Loadout Bay|" + BayItem), [BayInApps()]);
        var edited = Session(snapshot).Rename(1, "Bay").Move(1, 0);
        Assert.Equal(["Bay", "Browser"], edited.Rows.Select(row => row.Name));
        Assert.Equal(["Renamed: Loadout Bay → Bay", "Moved: Bay, now 1st"], edited.ChangeItems);
        Assert.True(edited.CanSave);
        Assert.False(edited.BarLineIsWarning);
        Assert.False(BayWays.Refuses(snapshot, edited.Files()));

        // It is still the last way, so Remove stays off.
        Assert.False(edited.Rows[0].RemoveEnabled);
    }

    [Fact]
    public void AddOffersTheBayFirstWhenThisMenuDoesntStartIt()
    {
        PsApp[] apps = [Hdl(), BayInApps(), Opl(), Wle()];
        var snapshot = FreeHdBoot(MenuText("Browser|OSDSYS"), apps);
        var choices = MenuSession.Choices(Only(snapshot), snapshot, []);
        Assert.Equal(["Loadout Bay", "HDLGameInstaller", "Open PS2 Loader", "wLaunchELF", OwnMenuThere, Disc], Offered(choices));
        Assert.Equal("Loadout Bay", choices[0].Name);
        Assert.Equal([BayItem], choices[0].Paths);
        Assert.Empty(choices[0].Args);
        Assert.Equal("HDLGameInstaller", choices[1].Name);
        Assert.Equal([HdlItem], choices[1].Paths);
        Assert.Equal([WleItem], choices[3].Paths);

        // A menu that starts it already lists it in its place, as there.
        var there = FreeHdBoot(MenuText("Browser|OSDSYS", "Bay|" + BayItem), apps);
        Assert.Equal(["HDLGameInstaller", "Loadout Bay (already in the menu)", "Open PS2 Loader", "wLaunchELF", OwnMenuThere, Disc], Texts(Only(there), there));

        // Only while it is on the hard disk: not without its folder in OPL's APPS, nor without its file there.
        var none = FreeHdBoot(MenuText("Browser|OSDSYS"), [Hdl(), Opl(), Wle()]);
        Assert.Equal(["HDLGameInstaller", "Open PS2 Loader", "wLaunchELF", OwnMenuThere, Disc], Texts(Only(none), none));
        var noFile = FreeHdBoot(MenuText("Browser|OSDSYS"), [Hdl(), BayInApps() with { Files = [new PsAppFile(SetupScenes.Apps + "/Loadout-Bay/title.cfg", 45)] }, Opl(), Wle()]);
        Assert.Equal(["HDLGameInstaller", "Open PS2 Loader", "wLaunchELF", OwnMenuThere, Disc], Texts(Only(noFile), noFile));

        // OPL's partition in __common: the paths go through its OPL folder, as BayEntryPath writes Loadout Bay's.
        const string common = "hdd0:__common/OPL/APPS";
        PsApp InCommon(PsApp app) => app with { Path = common + "/" + app.Folder, Files = [new PsAppFile(common + "/" + app.Folder + "/" + app.Boot, 3000)] };
        var commonInfo = "romver=0160EC20020319\nhdd_boot=1\nopl_partition=__common\nopl_free=66756608\napa_jail=0\nlauncher=fmcb|" + FreeHdBootCnf + "\n";
        var inCommon = Snapshot(commonInfo, FileOf(FreeHdBootCnf, MenuText("Browser|OSDSYS"))) with { Apps = [InCommon(BayInApps()), InCommon(Wle())] };
        var commonChoices = MenuSession.Choices(Only(inCommon), inCommon, []);
        Assert.Equal(["hdd0:__common:pfs:/OPL/APPS/Loadout-Bay/loadout-bay.elf"], commonChoices[0].Paths);
        Assert.Equal(["hdd0:__common:pfs:/OPL/APPS/wLaunchELF/BOOT.ELF"], commonChoices[1].Paths);
    }

    // The rows of a PS2's own Free HDBoot file, with nothing on its cards and its stick: what came with the menu is muted and says that nothing is
    // wrong; what was added and has gone is still in amber, with what to do.
    [Fact]
    public void AnItemThatCameWithTheMenuIsNotToBeRepaired()
    {
        var console = Encoding.Latin1.GetString(SetupFixture("FREEHDB-console.CNF"));
        var snapshot = FreeHdBoot(console, [Opl()]) with
        {
            Card1 = true,
            Card2 = true,
            Stick = true,
            Listings = new Dictionary<string, IReadOnlyList<BayPathEntry>?>(StringComparer.OrdinalIgnoreCase)
            {
                ["mc0:/"] = [],
                ["mc1:/"] = [],
                ["mass0:/"] = [],
                ["hdd0:__sysconf/FMCB"] = [new("FREEHDB.CNF", false, 3000, null)],
            },
        };

        var rows = Session(snapshot).Rows;
        Assert.Equal(["LaunchELF", "ESR", "HD Loader", "Simple Media System", "Free HDBoot Configurator"], rows.Where(row => row.OwnNotThere).Select(row => row.Name));
        Assert.All(rows.Where(row => row.OwnNotThere), row => Assert.Equal(("Not on the PS2, so the menu doesn't show it", false), (row.Starts, row.Missing)));
        Assert.Equal(
            "Free HDBoot comes with this item, and hides it while its program isn't on the PS2. You can leave it.\nhdd0:__sysconf:pfs:/FMCB/FMCB_CFG.ELF",
            rows.Single(row => row.Name == "Free HDBoot Configurator").ToolTip);
        Assert.Equal(["wLaunchELF ISR"], rows.Where(row => row.Missing).Select(row => row.Name));
        Assert.StartsWith("Free HDBoot hides this item: remove it, or put the program back.\n", rows.Single(row => row.Name == "wLaunchELF ISR").ToolTip, StringComparison.Ordinal);
    }

    [Fact]
    public void ANewItemGoesAboveTheItemsKeptAtTheBottom()
    {
        // A PS2's own Free HDBoot file: items 1 to 8, then 98 to 100, which Free HDBoot keeps at the bottom.
        var console = Encoding.Latin1.GetString(SetupFixture("FREEHDB-console.CNF"));
        var snapshot = FreeHdBoot(console, [BayInApps(), Opl()]);
        var session = Session(snapshot);
        string[] bottom = ["Free HDBoot Configurator", "Restart System", "Shutdown System"];
        Assert.Equal(8, session.AddPlace);
        Assert.Equal(bottom, session.StayLast);

        // Add item… Loadout Bay writes the lines the Apps page's "add Loadout Bay to the menu" wrote on that PS2.
        var added = session.Add(Choice(session, snapshot, "Loadout Bay"), "Loadout Bay");
        Assert.Equal("Loadout Bay", added.Rows[8].Name);
        Assert.Equal(bottom, added.Rows.Skip(9).Select(row => row.Name));
        Assert.Equal([false, false, false], added.Rows.Skip(9).Select(row => row.Changed));
        Assert.Equal(["Added: Loadout Bay"], added.ChangeItems);
        Assert.Equal(SetupFixture("FREEHDB-console-bay.CNF"), added.Files()[FreeHdBootCnf]);
        Assert.Equal(9, added.AddPlace);

        // A rename and a removal leave 98 to 100 as they are.
        var edited = session.Rename(0, "wLaunchELF").Remove(6);
        var text = Written(edited, FreeHdBootCnf);
        Assert.Contains("name_OSDSYS_ITEM_98 = Free HDBoot Configurator\r\npath1_OSDSYS_ITEM_98 = hdd0:__sysconf:pfs:/FMCB/FMCB_CFG.ELF\r\n"
            + "name_OSDSYS_ITEM_99 = Restart System\r\npath1_OSDSYS_ITEM_99 = OSDSYS\r\n"
            + "name_OSDSYS_ITEM_100 = Shutdown System\r\npath1_OSDSYS_ITEM_100 = POWEROFF\r\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("HDLGameInstaller", text, StringComparison.Ordinal);

        // Moved down into them, the new item numbers every item 1 to N; and once one of them moved, a new item goes last.
        var moved = added.Move(8, 9);
        Assert.Equal(["Loadout Bay", "Restart System", "Shutdown System"], moved.Rows.Skip(9).Select(row => row.Name));
        var renumbered = Written(moved, FreeHdBootCnf);
        Assert.Contains("name_OSDSYS_ITEM_9 = Free HDBoot Configurator\r\n", renumbered, StringComparison.Ordinal);
        Assert.Contains("name_OSDSYS_ITEM_10 = Loadout Bay\r\n", renumbered, StringComparison.Ordinal);
        Assert.Contains("name_OSDSYS_ITEM_12 = Shutdown System\r\n", renumbered, StringComparison.Ordinal);
        var up = session.Move(10, 9);
        Assert.Equal(11, up.AddPlace);
        Assert.Empty(up.StayLast);
        Assert.Equal("Loadout Bay", up.Add(Choice(up, snapshot, "Loadout Bay"), "Loadout Bay").Rows[^1].Name);

        // A menu without such items takes a new one last.
        var plain = Session(FreeHdBoot(MenuText("Browser|OSDSYS"), [BayInApps()]));
        Assert.Equal(1, plain.AddPlace);
        Assert.Empty(plain.StayLast);
    }

    [Fact]
    public void AnOlderItemThatStartsAnAppListedIsntOfferedAgain()
    {
        // Loadout Bay's item removed since a copy on this PC kept it: one entry, the app's.
        var snapshot = FreeHdBoot(MenuText("Browser|OSDSYS"), [BayInApps(), Opl()]);
        var older = Latin1(MenuText("Browser|OSDSYS", "Loadout Bay|" + BayItem, "OPL|" + OplItem, "OPL from the stick|mass:/OPL/OPNPS2LD.ELF") + "path2_OSDSYS_ITEM_4 = " + OplItem + "\r\n");
        var choices = MenuSession.Choices(Only(snapshot), snapshot, [(Copy(FreeHdBootCnf, 26), older)]);

        Assert.Equal(
            ["Loadout Bay", "Open PS2 Loader", OwnMenuThere, Disc, "OPL from the stick · in the menu until 26 Nov 2026"],
            Offered(choices));
    }

    [Fact]
    public void AnAppAlreadyInTheMenuSaysSo()
    {
        var snapshot = FreeHdBoot(MenuText("NHDDL|" + NhddlItem, "Browser|OSDSYS"), [Nhddl(), Wle()]);
        var session = Session(snapshot);
        var choices = MenuSession.Choices(session.Edited, snapshot, []);
        Assert.Equal(["NHDDL (already in the menu)", "wLaunchELF", OwnMenuThere, Disc], Offered(choices));
        Assert.Equal(1, MenuSession.FirstChoice(choices));
        Assert.Equal("NHDDL", choices[0].Name);
        Assert.Equal([NhddlItem], choices[0].Paths);

        // As the session has the menu: an app just added is in it, one just removed no longer.
        var edited = session.Add(choices[1], "wLaunchELF").Remove(0);
        Assert.Equal(["NHDDL", "wLaunchELF (already in the menu)", OwnMenuThere, Disc], Texts(edited.Edited, snapshot));

        // HOSDMenu's own form of the path is the same app.
        var hosd = Snapshot(LaunchersInfo("1", "fmcb|hdd0:__sysconf/osdmenu/OSDMENU.CNF"), FileOf("hdd0:__sysconf/osdmenu/OSDMENU.CNF", "name_OSDSYS_ITEM_1 = NHDDL\r\npath1_OSDSYS_ITEM_1 = hdd0:+OPL/APPS/NHDDL/nhddl.elf\r\n")) with { Apps = [Nhddl()] };
        Assert.Equal(["NHDDL (already in the menu)", OwnMenu, Disc], Texts(Only(hosd), hosd));
    }

    [Fact]
    public void ACardMenuThatStartsNothingFromTheHardDiskOffersNoHardDiskApps()
    {
        var card = OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS"), BayInApps(), Wle());
        Assert.Equal([OwnMenuThere, Disc], Texts(Only(card), card));
        Assert.Equal(
            "FreeMcBoot on memory card 1 starts nothing from the hard disk, so Loadout can't be sure it could start these apps.",
            MenuSession.ChoicesNote(Only(card), card));

        // With a path on the hard disk in its file, it takes them.
        var proof = OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS", HddProof), BayInApps(), Wle());
        Assert.Equal(["Loadout Bay", "wLaunchELF", OwnMenuThere, Disc], Texts(Only(proof), proof));
        Assert.Equal(string.Empty, MenuSession.ChoicesNote(Only(proof), proof));

        // Free HDBoot starts from the hard disk wherever its file is.
        var stick = OnCard("fmcb", "mass0:/FREEHDB.CNF", MenuText("Browser|OSDSYS"), BayInApps(), Wle());
        Assert.Equal(["Loadout Bay", "wLaunchELF", OwnMenuThere, Disc], Texts(Only(stick), stick));
        Assert.Equal(string.Empty, MenuSession.ChoicesNote(Only(stick), stick));

        // With no app on the hard disk nothing is left out, so there is no note.
        var empty = OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS"));
        Assert.Equal(string.Empty, MenuSession.ChoicesNote(Only(empty), empty));

        // PS2BBL: an entry on the hard disk is its proof.
        var ps2bbl = OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n", Wle());
        Assert.Equal([OwnMenu, Disc], Texts(Only(ps2bbl), ps2bbl));
        Assert.Equal(
            "PS2BBL on memory card 1 starts nothing from the hard disk, so Loadout can't be sure it could start these apps.",
            MenuSession.ChoicesNote(Only(ps2bbl), ps2bbl));
        Assert.Equal(["NHDDL", "Open PS2 Loader (already in the menu)", "wLaunchELF (already in the menu)", OwnMenu, Disc], Texts(Only(Ps2bbl()), Ps2bbl()));
    }

    [Fact]
    public void FunTunaIsNeverOfferedHardDiskApps()
    {
        var funTuna = OnCard("funtuna", FunTunaCnf, MenuText("Browser|OSDSYS", HddProof), BayInApps(), Wle());
        Assert.Equal([OwnMenuThere, Disc], Texts(Only(funTuna), funTuna));
        Assert.Equal("FunTuna has no hard disk support, so it can't start these apps.", MenuSession.ChoicesNote(Only(funTuna), funTuna));
    }

    [Fact]
    public void ThePs2sOwnMenuAndTheDiscUseTheLaunchersOwnValues()
    {
        static (AddChoice Own, AddChoice Disc) Values(SetupSnapshot snapshot)
        {
            var choices = MenuSession.Choices(Only(snapshot), snapshot, []);
            return (Assert.Single(choices, choice => choice.Text.StartsWith(OwnMenu, StringComparison.Ordinal)), Assert.Single(choices, choice => choice.Text.StartsWith(Disc, StringComparison.Ordinal)));
        }

        var (own, disc) = Values(FreeHdBoot(MenuText("Browser|OSDSYS"), []));
        Assert.Equal(["OSDSYS"], own.Paths);
        Assert.Equal(["FASTBOOT"], disc.Paths);
        Assert.Equal(OwnMenu, own.Name);
        Assert.Equal(Disc, disc.Name);
        Assert.Empty(own.Args);

        (own, disc) = Values(OnCard("fmcb", Card1OsdMenu, "name_OSDSYS_ITEM_1 = Browser\r\npath1_OSDSYS_ITEM_1 = OSDSYS\r\n"));
        Assert.Equal(["OSDSYS"], own.Paths);
        Assert.Equal(["cdrom"], disc.Paths);

        (own, disc) = Values(OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n"));
        Assert.Equal(["$OSDSYS"], own.Paths);
        Assert.Equal(["$CDVD"], disc.Paths);
    }

    [Fact]
    public void AnOlderItemComesBackWithItsNameAndPaths()
    {
        var snapshot = FreeHdBoot(MenuText("Open PS2 Loader|" + OplItem), [Opl()]);
        var withBrowser = Latin1(MenuText("Open PS2 Loader|" + OplItem, "Browser|OSDSYS") + "path2_OSDSYS_ITEM_2 = mc?:/BOOT/BOOT.ELF\r\narg_OSDSYS_ITEM_2 = -x\r\n");
        (SetupCopy, byte[])[] older =
        [
            (Copy(FreeHdBootCnf, 27), Latin1(MenuText("Open PS2 Loader|" + OplItem))),
            (Copy(FreeHdBootCnf, 26), withBrowser),
            (Copy(FreeHdBootCnf, 20), [.. withBrowser, .. Latin1("name_OSDSYS_ITEM_3 = Launch disc\r\npath1_OSDSYS_ITEM_3 = FASTBOOT\r\n")]),
        ];
        var session = Session(snapshot);
        var choices = MenuSession.Choices(session.Edited, snapshot, older);

        // The newest copy that still had it gives the date; an item this menu has isn't offered again.
        Assert.Equal(
            ["Open PS2 Loader (already in the menu)", OwnMenu, Disc, "Browser · in the menu until 26 Nov 2026", "Launch disc · in the menu until 20 Nov 2026"],
            Offered(choices));
        var browser = choices[3];
        Assert.Equal("Browser", browser.Name);
        Assert.Equal(["OSDSYS", "mc?:/BOOT/BOOT.ELF"], browser.Paths);

        // Its arg_ line never goes into a FreeMcBoot-family file.
        Assert.Empty(browser.Args);
        Assert.EndsWith(
            "name_OSDSYS_ITEM_2 = Browser\r\npath1_OSDSYS_ITEM_2 = OSDSYS\r\npath2_OSDSYS_ITEM_2 = mc?:/BOOT/BOOT.ELF\r\n",
            Written(session.Add(browser, browser.Name), FreeHdBootCnf),
            StringComparison.Ordinal);

        // Into an OSDMenu file it comes back with them.
        const string current = "name_OSDSYS_ITEM_1 = Browser\r\npath1_OSDSYS_ITEM_1 = OSDSYS\r\n";
        var osd = OnCard("fmcb", Card1OsdMenu, current);
        var disc = Assert.Single(
            MenuSession.Choices(Only(osd), osd, [(Copy(Card1OsdMenu, 26), Latin1(current + "name_OSDSYS_ITEM_2 = Launch Disc\r\npath1_OSDSYS_ITEM_2 = cdrom\r\narg_OSDSYS_ITEM_2 = -nologo\r\n"))]),
            choice => choice.Text.Contains("until", StringComparison.Ordinal));
        Assert.Equal("Launch Disc · in the menu until 26 Nov 2026", disc.Text);
        Assert.Equal(["-nologo"], disc.Args);
        Assert.Equal(
            current + "name_OSDSYS_ITEM_2 = Launch Disc\r\npath1_OSDSYS_ITEM_2 = cdrom\r\narg_OSDSYS_ITEM_2 = -nologo\r\n",
            Written(Session(osd).Add(disc, disc.Name), Card1OsdMenu));
    }

    [Fact]
    public void OlderItemsNeverCrossFreeHdbootAndFreeMcBoot()
    {
        var older = Latin1(MenuText("Browser|OSDSYS", "Launch disc|FASTBOOT"));
        const string taken = "Launch disc · in the menu until 26 Nov 2026";

        var hdb = FreeHdBoot(MenuText("Browser|OSDSYS"), []);
        Assert.DoesNotContain(taken, MenuSession.Choices(Only(hdb), hdb, [(Copy("hdd0:__sysconf/FMCB/FREEMCB.CNF", 26), older)]).Select(choice => choice.Text));
        Assert.Contains(taken, MenuSession.Choices(Only(hdb), hdb, [(Copy(FreeHdBootCnf, 26), older)]).Select(choice => choice.Text));

        var fmcb = OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS"));
        Assert.DoesNotContain(taken, MenuSession.Choices(Only(fmcb), fmcb, [(Copy("mc0:/SYS-CONF/FREEHDB.CNF", 26), older)]).Select(choice => choice.Text));
        Assert.Contains(taken, MenuSession.Choices(Only(fmcb), fmcb, [(Copy(Card1Fmcb, 26), older)]).Select(choice => choice.Text));
    }

    [Fact]
    public void AddIsOffWhenTheMenuIsFull()
    {
        var full = FreeHdBoot(MenuText([.. Enumerable.Range(1, 100).Select(item => "Item " + item + "|mc?:/BOOT/B" + item + ".ELF")]), []);
        var session = Session(full);
        Assert.False(session.CanAdd);
        Assert.Equal("Free HDBoot's menu holds 100 items at most.", session.AddWhy);
        var own = Choice(session, full, OwnMenu);
        Assert.Throws<InvalidOperationException>(() => session.Add(own, "Browser"));

        // With one taken out there is room. The new item goes above 98 to 100, which stay at the bottom, and as no
        // number is left there, the items above them are numbered 1 to 96 and the new one 97.
        var room = session.Remove(0);
        Assert.True(room.CanAdd);
        Assert.Equal(string.Empty, room.AddWhy);
        var added = room.Add(own, "Browser");
        Assert.Equal("Browser", added.Rows[96].Name);
        var written = MenuFile.Parse(MenuFamily.FreeHdBoot, added.Files()[FreeHdBootCnf]!);
        Assert.True(written.Strict);
        Assert.Equal(100, written.Items.Count);
        Assert.Equal((97, "Browser"), (written.Items[96].Number, written.Items[96].Name));
        Assert.Equal(["OSDSYS"], written.Items[96].Paths);
        Assert.Equal((100, "Item 100"), (written.Items[^1].Number, written.Items[^1].Name));
        Assert.Equal("Item 2", written.Items[0].Name);
        Assert.Equal(1, written.Items[0].Number);

        var osd = OnCard("fmcb", Card1OsdMenu, string.Concat(Enumerable.Range(1, 200).Select(item => "name_OSDSYS_ITEM_" + item + " = Item " + item + "\r\npath1_OSDSYS_ITEM_" + item + " = OSDSYS\r\n")));
        Assert.Equal("OSDMenu's menu holds 200 items at most.", Session(osd).AddWhy);
    }

    [Fact]
    public void AReadOnlyMenuCantBeEdited()
    {
        var snapshot = FreeHdBoot(MenuText("Browser|OSDSYS", "Launch disc|FASTBOOT") + "not a setting\r\n", [Wle()]);
        var menu = Only(snapshot);
        Assert.NotNull(menu.ReadOnly);
        var session = MenuSession.From(menu, snapshot);

        // The items it could read are shown; nothing can change.
        Assert.Equal(["Browser", "Launch disc"], session.Rows.Select(row => row.Name));
        Assert.False(session.CanEdit);
        Assert.False(session.CanAdd);
        Assert.Equal(string.Empty, session.AddWhy);
        Assert.False(session.CanSave);
        Assert.False(session.CanMoveDown(0));
        Assert.All(session.Rows, row => Assert.False(row.RemoveEnabled));
        Assert.Throws<InvalidOperationException>(() => session.Rename(0, "PS2"));
        Assert.Throws<InvalidOperationException>(() => session.Remove(0));
        Assert.Throws<InvalidOperationException>(() => session.Move(0, 1));
        Assert.Throws<InvalidOperationException>(() => session.Add(new AddChoice(OwnMenu, OwnMenu, ["OSDSYS"], []), "Browser"));
        Assert.Empty(session.Files());

        // The save bar says nothing of a next start that no change of Loadout's will bring: the line under the heading says why.
        Assert.Equal(string.Empty, session.BarLine);
        Assert.False(session.BarLineIsWarning);
    }

    [Fact]
    public void SaveWritesBothFilesAlike()
    {
        // Browser's name ends in a space, which the launchers read as part of it: its line stays as it is.
        const string stick = "CNF_version = 1\nhacked_OSDSYS = 1\nname_OSDSYS_ITEM_1 = Browser \npath1_OSDSYS_ITEM_1 = OSDSYS\n"
            + "name_OSDSYS_ITEM_2 = wLaunchELF\npath1_OSDSYS_ITEM_2 = mass:/BOOT/BOOT.ELF\n";
        const string card = "CNF_version = 1\r\n# FreeMcBoot on memory card 1\r\nhacked_OSDSYS = 1\r\nLK_Auto_E1 = OSDSYS\r\n"
            + "name_OSDSYS_ITEM_5 =  Browser \r\npath1_OSDSYS_ITEM_5 = OSDSYS\r\nname_OSDSYS_ITEM_9=wLaunchELF\r\npath1_OSDSYS_ITEM_9 = mass:/BOOT/BOOT.ELF\r\n";
        var snapshot = Snapshot(LaunchersInfo("0", "fmcb|" + StickFmcb, "fmcb|" + Card1Fmcb), FileOf(StickFmcb, stick), FileOf(Card1Fmcb, card));
        var menu = Only(snapshot);
        Assert.Equal([StickFmcb, Card1Fmcb], menu.Paths);
        var start = MenuSession.From(menu, snapshot);
        var session = start.Rename(1, "wLE 2026").Add(Choice(start, snapshot, Disc), "Launch disc");

        var files = session.Files();
        Assert.Equal([StickFmcb, Card1Fmcb], files.Keys);
        Assert.Equal(
            stick.Replace("ITEM_2 = wLaunchELF", "ITEM_2 = wLE 2026", StringComparison.Ordinal) + "name_OSDSYS_ITEM_3 = Launch disc\npath1_OSDSYS_ITEM_3 = FASTBOOT\n",
            Encoding.Latin1.GetString(files[StickFmcb]!));

        // The card's file keeps its own numbers, line endings and lines; only the renamed item's name line is written anew.
        Assert.Equal(
            card.Replace("name_OSDSYS_ITEM_9=wLaunchELF", "name_OSDSYS_ITEM_9 = wLE 2026", StringComparison.Ordinal)
                + "name_OSDSYS_ITEM_10 = Launch disc\r\npath1_OSDSYS_ITEM_10 = FASTBOOT\r\n",
            Encoding.Latin1.GetString(files[Card1Fmcb]!));
    }

    [Fact]
    public void NoWayYetSaysWhereAddItemHelps()
    {
        var snapshot = FreeHdBoot(MenuText("Browser|OSDSYS"), [BayInApps()]);
        var session = Session(snapshot);
        Assert.Equal(NoWayLine, session.BarLine);
        Assert.False(session.BarLineIsWarning);

        // With changes the count comes first; once Loadout Bay's item is in, the usual line.
        var renamed = session.Rename(0, "PS2 browser");
        Assert.Equal("1 change · " + NoWayLine, renamed.BarLine);
        var added = renamed.Add(Choice(renamed, snapshot, "Loadout Bay"), "Loadout Bay");
        Assert.Equal("2 changes · " + FreeHdBootBar, added.BarLine);
        Assert.True(added.CanSave);

        // Not without Loadout Bay on the hard disk, nor with a way already (a button of Free HDBoot's), nor in a menu that
        // can't take its item.
        Assert.Equal(FreeHdBootBar, Session(FreeHdBoot(MenuText("Browser|OSDSYS"), [])).BarLine);
        Assert.Equal(FreeHdBootBar, Session(FreeHdBoot(MenuText("Browser|OSDSYS") + "LK_L2_E1 = " + BayItem + "\r\n", [BayInApps()])).BarLine);
        Assert.Equal("FreeMcBoot shows the menu the next time the PS2 starts.", Session(OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS"), BayInApps())).BarLine);
    }

    [Fact]
    public void AFileLeftWithNothingInItCantBeSaved()
    {
        // OSDMenu's file holding only its item: removed, the file would be empty, which Loadout Bay doesn't write.
        var osd = Session(OnCard("fmcb", "mc0:/SYS-CONF/OSDMENU.CNF", "name_OSDSYS_ITEM_1 = Browser\r\npath1_OSDSYS_ITEM_1 = OSDSYS\r\n"));
        var empty = osd.Remove(0);
        Assert.Equal((1, false, true), (empty.Changes, empty.CanSave, empty.BarLineIsWarning));
        Assert.Equal("Loadout can't save a menu file with nothing in it: keep at least one item.", empty.BarLine);

        // An item added back: it can be saved.
        var added = empty.Add(new AddChoice("Browser", "Browser", ["OSDSYS"], []), "Web");
        Assert.True(added.CanSave);
        Assert.False(added.BarLineIsWarning);

        // PS2BBL's file holding only R1's program, in its words.
        var buttons = Session(OnCard("ps2bbl", Ps2bblCard, "LK_R1_E1 = mc?:/APPS/WLE.ELF\r\n")).Remove(0);
        Assert.Equal((1, false, true), (buttons.Changes, buttons.CanSave, buttons.BarLineIsWarning));
        Assert.Equal("Loadout can't save PS2BBL's file with nothing in it: keep at least one button's program.", buttons.BarLine);
    }

    [Fact]
    public void NoItemStartsOplAfterThis()
    {
        var removed = Session(FreeHdBoot(MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem, "Browser|OSDSYS"), [BayInApps(), Opl()])).Remove(0);
        Assert.Equal("1 change · After this, no menu item starts OPL.", removed.BarLine);
        Assert.False(removed.BarLineIsWarning);
        Assert.True(removed.CanSave);
        Assert.Equal(["Removed: Open PS2 Loader · no menu item starts OPL after this"], removed.ChangeItems);

        // While another item starts an OPL, the usual line.
        var one = Session(FreeHdBoot(MenuText("Open PS2 Loader|" + OplItem, "OPL on a card|mc?:/APPS/OPNPS2LD.ELF", "Loadout Bay|" + BayItem), [BayInApps(), Opl()])).Remove(0);
        Assert.Equal("1 change · " + FreeHdBootBar, one.BarLine);
        Assert.Equal(["Removed: Open PS2 Loader"], one.ChangeItems);

        // PS2BBL, in its words.
        var gone = Session(OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_R1_E1 = mc?:/APPS/OPNPS2LD.ELF\r\n")).Remove(1);
        Assert.Equal("1 change · After this, no button starts OPL.", gone.BarLine);
        Assert.Equal(["Removed: OPNPS2LD.ELF on R1 · no button starts OPL after this"], gone.ChangeItems);
    }

    [Fact]
    public void AddButtonTakesAFreeButton()
    {
        var snapshot = Ps2bbl();
        var session = Session(snapshot);
        Assert.Equal(["No button", "R1"], session.Rows.Select(row => row.Name));
        Assert.Equal("Starts by itself when you hold no button.\n" + OplItem, session.Rows[0].ToolTip);
        Assert.Equal(Ps2bblBar, session.BarLine);
        Assert.Equal("PS2BBL's buttons start nothing. Add one.", session.EmptyText);

        // Free buttons as a new entry takes them: Loadout Bay's L2 first.
        Assert.Equal(["L2", "R2", "L1", "L3", "R3", "SELECT", "START", "UP", "DOWN", "LEFT", "RIGHT", "TRIANGLE", "CIRCLE", "CROSS", "SQUARE"], session.FreeButtons);

        var added = session.AddButton("L2", Choice(session, snapshot, "NHDDL"));
        Assert.Equal(["No button", "L2", "R1"], added.Rows.Select(row => row.Name));
        Assert.Equal("NHDDL, on the hard disk", added.Rows[1].Starts);
        Assert.Equal([false, true, false], added.Rows.Select(row => row.Changed));
        Assert.DoesNotContain("L2", added.FreeButtons);
        Assert.Equal(["Added: NHDDL on L2"], added.ChangeItems);
        Assert.Equal("1 change · " + Ps2bblBar, added.BarLine);
        Assert.Equal(Buttons + "LK_L2_E1 = " + NhddlItem + "\r\n", Written(added, Ps2bblCard));

        // A button that starts something already can't be taken.
        Assert.Throws<InvalidOperationException>(() => session.AddButton("R1", Choice(session, snapshot, "NHDDL")));

        // An older entry comes back with all its paths, by the button it had.
        var older = (Copy(Ps2bblCard, 26), Latin1(Buttons + "LK_R2_E1 = mc0:/APPS/ESR.ELF\r\nLK_R2_E2 = mc1:/APPS/ESR.ELF\r\n"));
        var esr = Assert.Single(MenuSession.Choices(session.Edited, snapshot, [older]), choice => choice.Text.Contains("until", StringComparison.Ordinal));
        Assert.Equal("ESR.ELF on memory card 1 · on R2 until 26 Nov 2026", esr.Text);
        Assert.Equal("ESR.ELF", esr.Name);
        Assert.Equal(["mc0:/APPS/ESR.ELF", "mc1:/APPS/ESR.ELF"], esr.Paths);
        Assert.EndsWith("LK_R2_E1 = mc0:/APPS/ESR.ELF\r\nLK_R2_E2 = mc1:/APPS/ESR.ELF\r\n", Written(session.AddButton("R2", esr), Ps2bblCard), StringComparison.Ordinal);
    }

    [Fact]
    public void ChangeButtonMovesTheEntry()
    {
        var session = Session(Ps2bbl());
        var moved = session.ChangeButton(1, "L1");
        Assert.Equal(["No button", "L1"], moved.Rows.Select(row => row.Name));
        Assert.Equal(session.Rows[1].Starts, moved.Rows[1].Starts);
        Assert.Equal("wLaunchELF, on the hard disk, or BOOT.ELF on either memory card", moved.Rows[1].Starts);
        Assert.True(moved.Rows[1].Changed);
        Assert.Equal(["Moved: wLaunchELF from R1 to L1"], moved.ChangeItems);
        Assert.Contains("R1", moved.FreeButtons);
        Assert.DoesNotContain("L1", moved.FreeButtons);

        // Every line of it stays in its place under the new button.
        Assert.Equal(Buttons.Replace("LK_R1_", "LK_L1_", StringComparison.Ordinal), Written(moved, Ps2bblCard));

        // Back to R1, nothing changed; a button taken can't be chosen.
        Assert.Equal(0, moved.ChangeButton(1, "R1").Changes);
        Assert.Throws<InvalidOperationException>(() => session.ChangeButton(1, "AUTO"));

        // Two entries swapped by way of a free button: each keeps its lines, in their place.
        var swapped = session.ChangeButton(0, "L3").ChangeButton(1, "AUTO").ChangeButton(1, "R1");
        Assert.Equal(["No button", "R1"], swapped.Rows.Select(row => row.Name));
        Assert.Equal(["Moved: wLaunchELF from R1 to No button", "Moved: Open PS2 Loader from No button to R1"], swapped.ChangeItems);
        Assert.Equal(
            "LK_R1_E1 = " + OplItem + "\r\n# hotkeys\r\nLK_AUTO_E1 = " + WleItem + "\r\nLK_AUTO_E2 = mc?:/BOOT/BOOT.ELF\r\n",
            Written(swapped, Ps2bblCard));
        Assert.True(swapped.CanSave);
    }

    [Fact]
    public void NoButtonMustStartSomething()
    {
        var snapshot = Ps2bbl();
        var session = Session(snapshot);
        foreach (var without in new[] { session.Remove(0), session.ChangeButton(0, "L2") })
        {
            Assert.False(without.CanSave);
            Assert.Equal(NoButtonLine, without.BarLine);
            Assert.True(without.BarLineIsWarning);
            Assert.Equal("AUTO", without.FreeButtons[0]);

            // Another app on No button in the same session.
            var given = without.AddButton("AUTO", Choice(without, snapshot, "NHDDL"));
            Assert.True(given.CanSave);
            Assert.False(given.BarLineIsWarning);
            Assert.Equal("NHDDL, on the hard disk", given.Rows[0].Starts);
        }

        // A PS2BBL that starts nothing with no button held may stay so.
        Assert.True(Session(Ps2bbl("LK_R1_E1 = " + WleItem + "\r\nLK_L1_E1 = mc?:/BOOT/BOOT.ELF\r\n")).Remove(0).CanSave);
    }

    [Fact]
    public void ANoButtonEntryThatStartsALauncherAsksFirst()
    {
        var session = Session(OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/SYS_FMCBD-1966/FMCBD-1966.ELF\r\nLK_R1_E1 = mc?:/BOOT/BOOT.ELF\r\n"));
        Assert.Equal("FreeMcBoot, which shows its menu", session.Rows[0].Starts);
        Assert.True(session.AsksBeforeChanging(0));
        Assert.Equal("FreeMcBoot", session.ChainedAt(0));
        Assert.False(session.AsksBeforeChanging(1));
        Assert.Null(session.ChainedAt(1));

        // No button starting an app doesn't ask, nor does a menu's item.
        Assert.False(Session(Ps2bbl()).AsksBeforeChanging(0));
        Assert.False(Session(FreeHdBoot(MenuText("FreeMcBoot|mc?:/SYS_FMCBD-1966/FMCBD-1966.ELF"), [])).AsksBeforeChanging(0));

        // An entry given No button in this session is the user's own: no question, a new one or one moved there.
        var own = session.Remove(0).AddButton("AUTO", new AddChoice("OSDMenu", "OSDMenu", ["mc?:/SYS_OSDMENU/osdmenu.elf"], []));
        Assert.False(own.AsksBeforeChanging(0));
        Assert.Equal("OSDMenu", own.ChainedAt(0));
        var onR1 = Session(OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_R1_E1 = mc?:/SYS_FMCBD-1966/FMCBD-1966.ELF\r\n"));
        Assert.False(onR1.AsksBeforeChanging(1));
        var movedThere = onR1.Remove(0).ChangeButton(0, "AUTO");
        Assert.Equal("FreeMcBoot", movedThere.ChainedAt(0));
        Assert.False(movedThere.AsksBeforeChanging(0));
    }

    [Fact]
    public void AChangeThatWouldLeaveTheBayInDoubtKeepsSaveOff()
    {
        // Loadout Bay's button as its later entry, after a file that may be there: a way that may be real, known by its
        // button, so moving it to another is refused at Save, which no single control shows.
        var session = Session(OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E1 = mc?:/APPS/OLD.ELF\r\nLK_L2_E2 = " + BayItem + "\r\n", BayInApps()));
        Assert.False(session.Rows[1].RemoveEnabled);
        var moved = session.ChangeButton(1, "R2");
        Assert.False(moved.CanSave);
        Assert.Equal(BarRefusal, moved.BarLine);
        Assert.True(moved.BarLineIsWarning);

        // The bar says it, so no Remove is blamed for it; moved back, the PS2 is as read.
        Assert.All(moved.Rows, row => Assert.True(row.RemoveEnabled));
        var back = moved.ChangeButton(1, "L2");
        Assert.Equal(0, back.Changes);
        Assert.False(back.BarLineIsWarning);
        Assert.Equal(Ps2bblBar, back.BarLine);
    }

    [Fact]
    public void AnExtendedNameShowsAsStarts()
    {
        var snapshot = Snapshot(LaunchersInfo("0", "ps2bbl|" + Ps2bblCard), new SetupFile(Ps2bblCard, SetupFixture("PS2BBL-extended.INI"), false, false, null));
        var session = Session(snapshot);
        Assert.True(session.CanEdit);

        var auto = session.Rows[0];
        Assert.Equal("No button", auto.Name);
        Assert.Equal("OSDMenu / FMCB", auto.Starts);
        Assert.StartsWith(
            "Starts by itself when you hold no button.\nOSDMenu, which shows its menu, or FreeMcBoot, which shows its menu",
            auto.ToolTip,
            StringComparison.Ordinal);
        Assert.Contains("\nmc?:/SYS_OSDMENU/osdmenu.elf\n", auto.ToolTip, StringComparison.Ordinal);
        Assert.Equal("wLE ISR (MMCE -> MX4SIO -> exFAT)", Assert.Single(session.Rows, row => row.Name == "Triangle").Starts);
        Assert.Equal("NHDDL", session.ItemName(session.Rows.ToList().FindIndex(row => row.Name == "R1")));

        // Its name and arguments go with its button.
        var select = session.Rows.ToList().FindIndex(row => row.Name == "Select");
        var moved = session.ChangeButton(select, "L3");
        Assert.Equal("DISC NO LOGO", Assert.Single(moved.Rows, row => row.Name == "L3").Starts);
        Assert.Contains("NAME_L3 = DISC NO LOGO\nLK_L3_E1 = cdrom\nARG_L3_E1 = -nologo\n", Written(moved, Ps2bblCard), StringComparison.Ordinal);
        Assert.Equal(["Moved: DISC NO LOGO from Select to L3"], moved.ChangeItems);
    }

    [Fact]
    public void AddIsOffWhenEveryButtonIsTaken()
    {
        var session = Session(Ps2bbl(string.Concat(EveryButton.Select(key => "LK_" + key + "_E1 = mc?:/BOOT/" + key + ".ELF\r\n"))));
        Assert.False(session.CanAdd);
        Assert.Equal("Every button starts something already.", session.AddWhy);
        Assert.Empty(session.FreeButtons);

        var room = session.Remove(16);
        Assert.True(room.CanAdd);
        Assert.Equal(string.Empty, room.AddWhy);
        Assert.Equal(["SQUARE"], room.FreeButtons);
    }

    [Fact]
    public void TheMenuRowCountsTheChanges()
    {
        var snapshot = FreeHdBoot(MenuText("Browser|OSDSYS", "Launch disc|FASTBOOT"), []);
        var menu = Only(snapshot);
        Assert.Equal("Free HDBoot's menu, on the hard disk · shown at start-up", MenuSession.ComboText(menu, 0));
        Assert.Equal("Free HDBoot's menu, on the hard disk · shown at start-up · 1 change", MenuSession.ComboText(menu, 1));
        Assert.Equal("Free HDBoot's menu, on the hard disk · shown at start-up · 2 changes", MenuSession.ComboText(menu, 2));
    }

    [Fact]
    public void ASessionKeepsItsEditsThroughAReadThatLeftItsFilesAsTheyWere()
    {
        var menu = MenuText("Browser|OSDSYS", "Launch disc|FASTBOOT");
        var edited = Session(FreeHdBoot(menu, [Wle()])).Rename(0, "PS2 browser");

        // The read after the OPL tab's save: OPL's settings changed, the menu's file didn't.
        var after = FreeHdBoot(menu, [Wle()], FileOf(DiskSettings, "app_mode=1\r\n"));
        var kept = edited.Rebase(Only(after), after);
        Assert.Equal(["Renamed: Browser → PS2 browser"], kept.ChangeItems);
        Assert.Equal("PS2 browser", kept.Rows[0].Name);

        // The file changed on the PS2: a fresh session, on what the PS2 has now.
        var changed = FreeHdBoot(MenuText("Browser|OSDSYS"), [Wle()]);
        var fresh = edited.Rebase(Only(changed), changed);
        Assert.Equal(0, fresh.Changes);
        Assert.Equal(["Browser"], fresh.Rows.Select(row => row.Name));
    }

    [Fact]
    public void OlderVersionsAreTheCopiesOnThisPcStillAsKept()
    {
        var store = new SetupCopyStore(Path.Combine(_root, "data", "loadout.sqlite"));
        var copies = Path.Combine(_root, "Settings");
        var morning = new DateTimeOffset(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);
        var first = Latin1(MenuText("Browser|OSDSYS"));
        var second = Latin1(MenuText("Browser|OSDSYS", "Launch disc|FASTBOOT"));
        var older = SetupCopies.Keep(store, SetupCopies.SaveFolder(copies, morning), FreeHdBootCnf, first, morning, consoleKey: null);
        var newer = SetupCopies.Keep(store, SetupCopies.SaveFolder(copies, morning.AddDays(1)), FreeHdBootCnf, second, morning.AddDays(1), consoleKey: null);
        SetupCopies.Keep(store, SetupCopies.SaveFolder(copies, morning.AddDays(2)), DiskSettings, first, morning.AddDays(2), consoleKey: null);

        var snapshot = FreeHdBoot(MenuText("Browser|OSDSYS"), []);
        var versions = MenuSession.OlderVersions(store, Only(snapshot), snapshot.Info.ConsoleKey);
        Assert.Equal([newer, older], versions.Select(version => version.Copy));
        Assert.Equal(second, versions[0].Content);
        Assert.Equal(first, versions[1].Content);

        // A copy changed since, or deleted, is left out.
        File.WriteAllText(newer.File, "changed");
        File.Delete(older.File);
        Assert.Empty(MenuSession.OlderVersions(store, Only(snapshot), snapshot.Info.ConsoleKey));
    }

    // An item of another PS2's menu, whose program this one may not have, is no "in the menu until 27 Nov 2026" of this one.
    [Fact]
    public void AnotherPs2sMenuIsNoOlderVersionOfThisOne()
    {
        var (mine, theirs) = (new string('a', 64), new string('b', 64));
        var store = new SetupCopyStore(Path.Combine(_root, "data", "loadout.sqlite"));
        SetupCopy Keep(int day, string? key)
        {
            var when = new DateTimeOffset(2026, 11, day, 9, 0, 0, TimeSpan.Zero);
            return SetupCopies.Keep(store, SetupCopies.SaveFolder(Path.Combine(_root, "Settings"), when), FreeHdBootCnf, Latin1(MenuText("Browser|OSDSYS", "Day " + day + "|mass:/" + day + ".ELF")), when, key);
        }

        var (own, _, keyless) = (Keep(25, mine), Keep(27, theirs), Keep(26, null));
        var menu = Only(FreeHdBoot(MenuText("Browser|OSDSYS"), []));

        Assert.Equal([keyless, own], MenuSession.OlderVersions(store, menu, mine).Select(version => version.Copy));
        Assert.Equal(3, MenuSession.OlderVersions(store, menu, null).Count);
    }

    // Of a menu's items and PS2BBL's buttons alike: this PS2's own first, whatever their days, then those of a copy that may be another's, which say so and
    // are never the first choice.
    [Fact]
    public void AnItemOfACopyThatMayBeAnotherPs2sSaysSoAndIsNeverTheFirstChoice()
    {
        var mine = new string('a', 64);
        var several = new SeveralPs2s(_ => "Bedroom");
        SetupSnapshot OnThisPs2(SetupSnapshot read) => read with { Info = read.Info with { ConsoleKey = mine } };
        var read = OnThisPs2(FreeHdBoot(MenuText("Browser|OSDSYS", "Launch disc|FASTBOOT"), []));
        (SetupCopy, byte[]) Old(int day, string? key, params string[] items) => (Copy(FreeHdBootCnf, day) with { ConsoleKey = key }, Latin1(MenuText(items)));
        IReadOnlyList<(SetupCopy, byte[])> versions = [Old(27, null, "Theirs?|mass:/X.ELF", "Both|mass:/B.ELF"), Old(25, mine, "Mine|mass:/M.ELF", "Both|mass:/B.ELF")];

        var choices = MenuSession.Choices(Only(read), read, versions, several);

        Assert.Equal(
            ["Mine · in the menu until 25 Nov 2026", "Both · in the menu until 25 Nov 2026", "Theirs? · in the menu until 27 Nov 2026 · not known which PS2 it's from"],
            choices.Where(choice => choice.Text.Contains("until", StringComparison.Ordinal)).Select(choice => choice.Text));
        Assert.Equal(["Theirs?"], choices.Where(choice => choice.InDoubt).Select(choice => choice.Name));
        Assert.False(choices[MenuSession.FirstChoice(choices)].InDoubt);

        // With one PS2 there is nothing to tell apart.
        Assert.Contains("Theirs? · in the menu until 27 Nov 2026", MenuSession.Choices(Only(read), read, versions).Select(choice => choice.Text));

        const string Ini = "mc0:/SYS-CONF/PS2BBL.INI";
        var buttons = OnThisPs2(Snapshot(LaunchersInfo("0", "ps2bbl|" + Ini), FileOf(Ini, "LK_AUTO_E1 = $OSDSYS\r\nLK_L1_E1 = $CDVD\r\n")));
        var offered = MenuSession.Choices(Only(buttons), buttons, [(Copy(Ini, 26), Latin1("LK_R1_E1 = mc0:/APPS/ESR.ELF\r\n"))], several);
        var esr = Assert.Single(offered, choice => choice.InDoubt);
        Assert.Equal("ESR.ELF on memory card 1 · on R1 until 26 Nov 2026 · not known which PS2 it's from", esr.Text);
        Assert.False(offered[MenuSession.FirstChoice(offered)].InDoubt);
    }

    [Fact]
    public void TheRemoveFilterNeverHidesARefusal()
    {
        // OSDMenu on memory card 1 starts Loadout Bay from the hard disk; the only other value there that names the hard
        // disk, the proof that it starts programs from there, is another item's argument.
        const string osd = "name_OSDSYS_ITEM_1 = Loadout Bay\r\npath1_OSDSYS_ITEM_1 = " + BayItem + "\r\n"
            + "name_OSDSYS_ITEM_2 = Browser\r\npath1_OSDSYS_ITEM_2 = mc?:/BOOT/BOOT.ELF\r\narg_OSDSYS_ITEM_2 = hdd0:__common:pfs:/BOOT/\r\n"
            + "name_OSDSYS_ITEM_3 = Launch Disc\r\npath1_OSDSYS_ITEM_3 = cdrom\r\n";
        var argument = OnCard("fmcb", Card1OsdMenu, osd, BayInApps());
        var rows = Session(argument).Rows;
        Assert.Equal([false, false, true], rows.Select(row => row.RemoveEnabled));
        Assert.Equal(MenuRefusal, rows[1].RemoveWhy);

        // So too when it is another item's name.
        var named = OnCard("fmcb", Card1Fmcb, MenuText("Loadout Bay|" + BayItem, "hdd0: tools|mc?:/BOOT/BOOT.ELF", "Launch disc|FASTBOOT"), BayInApps());
        Assert.Equal([false, false, true], Session(named).Rows.Select(row => row.RemoveEnabled));

        // Every row is refused exactly when the whole judgement of the PS2 without it refuses it.
        var owners = Latin1(Encoding.Latin1.GetString(Fixture("FREEHDB-1966.CNF")) + "\r\nname_OSDSYS_ITEM_9 = Loadout Bay\r\npath1_OSDSYS_ITEM_9 = " + BayItem + "\r\n");
        SetupSnapshot[] scenes =
        [
            argument,
            named,
            Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), new SetupFile(FreeHdBootCnf, owners, false, false, null)) with { Apps = [BayInApps(), Opl()] },
            FreeHdBoot(MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem, "Browser|OSDSYS"), [BayInApps(), Opl()], FileOf(DiskSettings, "app_mode=1\r\n")),
            OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS", HddProof, "Loadout Bay|" + BayItem, "OPL|mc?:/APPS/OPNPS2LD.ELF"), BayInApps()),
            Snapshot("romver=0160EC20020319\nhdd_boot=0\nopl_partition=\nopl_free=0\napa_jail=0\nbay=mc1:/APPS/BAY.ELF\nlauncher=fmcb|" + Card1Fmcb + "\n", FileOf(Card1Fmcb, MenuText("Browser|OSDSYS", "Bay|mc1:/APPS/BAY.ELF"))),
            OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/SYS_FMCBD-1966/FMCBD-1966.ELF\r\nLK_L2_E1 = " + BayItem + "\r\nNAME_R3 = hdd0: check\r\nLK_R3_E1 = mc?:/BOOT/CHECK.ELF\r\nLK_R1_E1 = mc?:/BOOT/BOOT.ELF\r\n", BayInApps()),
        ];
        foreach (var scene in scenes)
        {
            var menu = Only(scene);
            var content = scene.File(menu.Paths[0]).Content!;
            var session = MenuSession.From(menu, scene);
            for (var index = 0; index < session.Rows.Count; index++)
            {
                var without = menu.IsButtons
                    ? Ps2bblFile.Parse(content).Remove(Ps2bblFile.Parse(content).Entries[index].Key).ToBytes()
                    : MenuFile.Parse(menu.Family!.Value, content).Remove(index).ToBytes();
                Assert.Equal(!BayWays.Refuses(scene, new Dictionary<string, byte[]?> { [menu.Paths[0]] = without }), session.Rows[index].RemoveEnabled);
            }
        }
    }

    [Fact]
    public void SavesOwnJudgementHoldsWhenARemoveIsAllowed()
    {
        // No Remove is hidden from the refusal any more (above); the nearest: a session refused as a whole lets every
        // Remove through, and Save stays off with the line.
        var session = Session(OnCard(
            "ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_L2_E1 = mc?:/APPS/OLD.ELF\r\nLK_L2_E2 = " + BayItem + "\r\nLK_R1_E1 = mc?:/BOOT/ULE.ELF\r\n", BayInApps()));
        var refused = session.ChangeButton(1, "R2");
        Assert.Equal(["No button", "R1", "R2"], refused.Rows.Select(row => row.Name));
        var removed = refused.Remove(1);
        Assert.False(removed.CanSave);
        Assert.Equal(BarRefusal, removed.BarLine);
        Assert.True(removed.BarLineIsWarning);
    }

    [Fact]
    public void ANameReachesThePs2OnlyAsFitted()
    {
        var snapshot = FreeHdBoot(MenuText("Browser|OSDSYS", "Launch disc|FASTBOOT"), [Wle()]);
        var session = Session(snapshot);

        // A name not as MenuNames.Fit leaves it: an accent, a BEL, a tab, one longer than 79 characters.
        foreach (var name in new[] { "Café", "PS2 \a Browser", "PS2\tBrowser", new string('x', MenuNames.MaxLength + 1) })
        {
            Assert.Throws<ArgumentException>(() => session.Rename(0, name));
            Assert.Throws<ArgumentException>(() => session.Add(Choice(session, snapshot, "wLaunchELF"), name));
        }

        Assert.Equal("Cafe", session.Rename(0, MenuNames.Fit("Café").Name).Rows[0].Name);
        Assert.Equal(new string('x', MenuNames.MaxLength), session.Add(Choice(session, snapshot, "wLaunchELF"), new string('x', MenuNames.MaxLength)).Rows[2].Name);

        // An older item's name, and an app's title, start the name box fitted; every choice offered can be added as it starts.
        var older = (Copy(FreeHdBootCnf, 26), Latin1(MenuText("Browser|OSDSYS", "Café \a2|mc?:/BOOT/CAFE.ELF")));
        var accented = FreeHdBoot(MenuText("Browser|OSDSYS"), [Wle() with { Title = "wLaunchELF édition" }]);
        var start = Session(accented);
        var choices = MenuSession.Choices(start.Edited, accented, [older]);
        Assert.Equal(["wLaunchELF édition", OwnMenuThere, Disc, "Cafe 2 · in the menu until 26 Nov 2026"], Offered(choices));
        Assert.Equal(["wLaunchELF edition", OwnMenu, Disc, "Cafe 2"], choices.SkipLast(1).Select(choice => choice.Name));
        Assert.All(choices.SkipLast(1), choice => Assert.Equal(1, start.Add(choice, choice.Name).Changes));
    }

    [Fact]
    public void EveryChoiceOfferedCanBeAdded()
    {
        // PS2BBL 1.2.0's two files on memory card 2, read alike: only the first has PS2BBL Extended's keys, so a save,
        // writing both, gives an entry PS2BBL's three paths at most.
        const string old = "mc1:/PS2BBL/CONFIG.INI";
        const string current = "mc1:/SYS-CONF/PS2BBL.INI";
        var snapshot = Snapshot(
            LaunchersInfo("0", "ps2bbl|" + old, "ps2bbl|" + current),
            FileOf(old, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nNAME_L3 =\r\n"),
            FileOf(current, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n"));
        var menu = Only(snapshot);
        Assert.Equal([old, current], menu.Paths);
        Assert.True(menu.Buttons!.Extended);

        var older = (Copy(old, 26), Latin1("LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nNAME_L3 =\r\nLK_R1_E1 = mc0:/APPS/ESR.ELF\r\n"
            + "LK_R2_E1 = mc0:/A.ELF\r\nLK_R2_E2 = mc0:/B.ELF\r\nLK_R2_E3 = mc0:/C.ELF\r\nLK_R2_E4 = mc0:/D.ELF\r\n"));
        var session = MenuSession.From(menu, snapshot);
        var choices = MenuSession.Choices(session.Edited, snapshot, [older]);
        Assert.Equal([OwnMenu, Disc, "ESR.ELF on memory card 1 · on R1 until 26 Nov 2026"], Offered(choices));
        // Another program on the PS2… adds the paths its dialog gives (AnotherProgramTests).
        Assert.All(choices.SkipLast(1), choice => Assert.Equal(2, session.AddButton(session.FreeButtons[0], choice).Files().Count));

        // Every file Extended's: the four paths come back.
        var both = Snapshot(
            LaunchersInfo("0", "ps2bbl|" + old, "ps2bbl|" + current),
            FileOf(old, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nNAME_L3 =\r\n"),
            FileOf(current, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nNAME_L3 =\r\n"));
        var extended = MenuSession.From(Only(both), both);
        var four = Assert.Single(MenuSession.Choices(extended.Edited, both, [older]), choice => choice.Text.Contains("on R2", StringComparison.Ordinal));
        Assert.Equal(4, four.Paths.Count);
        Assert.Equal(1, extended.AddButton("R2", four).Changes);

        // An app in a folder whose name a launcher's line can't hold (outside Latin-1) isn't offered.
        var japanese = AppInApps("日本", "Nihon", "BOOT.ELF");
        var menuWithApps = FreeHdBoot(MenuText("Browser|OSDSYS"), [japanese, Wle()]);
        var offered = MenuSession.Choices(Only(menuWithApps), menuWithApps, []);
        Assert.Equal(["wLaunchELF", OwnMenuThere, Disc], Offered(offered));
        var start = Session(menuWithApps);
        Assert.All(offered.SkipLast(1), choice => Assert.Equal(1, start.Add(choice, choice.Name).Changes));
    }

    [Fact]
    public void ABadButtonIsABadArgument()
    {
        var session = Session(Ps2bbl());
        var choice = Choice(session, Ps2bbl(), "NHDDL");
        Assert.Throws<ArgumentException>(() => session.AddButton("L4", choice));
        Assert.Throws<ArgumentException>(() => session.AddButton("l2", choice));
        Assert.Throws<ArgumentException>(() => session.ChangeButton(1, "Triangle"));

        // A button that starts something already is the session's state, not a bad argument.
        Assert.Throws<InvalidOperationException>(() => session.AddButton("R1", choice));
        Assert.Throws<InvalidOperationException>(() => session.ChangeButton(1, "AUTO"));
    }

    [Fact]
    public void AButtonsEntryIsNamedInAWordOrTwo()
    {
        var session = Session(OnCard(
            "ps2bbl",
            Ps2bblCard,
            "LK_AUTO_E1 = mc?:/SYS_FMCBD-1966/FMCBD-1966.ELF\r\nLK_SELECT_E1 = rom0:TESTMODE\r\nLK_START_E1 = $CDVD\r\nLK_L1_E1 = $RUNKELF:mc0:/KELF/X.XLF\r\n"
                + "LK_L2_E1 = " + BayItem + "\r\nLK_L3_E1 = mmce?:/APPS/OPL.ELF\r\nLK_R1_E1 = " + WleItem + "\r\nLK_R2_E1 = mass:/BOOT/BOOT.ELF\r\n"
                + "LK_R3_E1 = cdrom0:\\SLUS_200.01;1\r\nLK_UP_E1 = hdd0:+OPL:pfs:/APPS/Gone/GONE.ELF\r\n",
            BayInApps(),
            Wle()));
        Assert.Equal(
            ["FreeMcBoot", "A program in the PS2's own memory", Disc, "X.XLF", "Loadout Bay", "OPL.ELF", "wLaunchELF", "BOOT.ELF", "cdrom0:\\SLUS_200.01;1", "GONE.ELF"],
            Enumerable.Range(0, session.Rows.Count).Select(session.ItemName));
    }

    [Fact]
    public void ARenameToWhatTheLauncherShowsTheSameIsNoChange()
    {
        // Browser's name ends in a space, as another tool wrote it; the launcher shows it as "Browser".
        var session = Session(FreeHdBoot(
            "CNF_version = 1\r\nhacked_OSDSYS = 1\r\nname_OSDSYS_ITEM_1 = Browser \r\npath1_OSDSYS_ITEM_1 = OSDSYS\r\nname_OSDSYS_ITEM_2 = Launch disc\r\npath1_OSDSYS_ITEM_2 = FASTBOOT\r\n",
            []));
        Assert.Same(session, session.Rename(0, "Browser"));
        Assert.Equal(0, session.Rename(0, "PS2").Rename(0, "Browser").Changes);
        Assert.Equal(["Renamed: Browser → PS2"], session.Rename(0, "PS2").ChangeItems);

        // An OSDMenu separator the same.
        var separator = Session(OnCard("fmcb", Card1OsdMenu, "name_OSDSYS_ITEM_1 = $!Games \r\nname_OSDSYS_ITEM_2 = Browser\r\npath1_OSDSYS_ITEM_2 = OSDSYS\r\n"));
        Assert.Same(separator, separator.Rename(0, "Games"));
    }
}
