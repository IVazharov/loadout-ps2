using Loadout.Apps;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class MenuTextsTests
{
    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string WleItem = "hdd0:+OPL:pfs:/APPS/wLaunchELF/BOOT.ELF";

    private const string StickFmcb = "mass0:/FREEMCB.CNF";

    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string Card2Fmcb = "mc1:/SYS-CONF/FREEMCB.CNF";

    private const string Ps2bblCard = "mc0:/SYS-CONF/PS2BBL.INI";

    private const string Kept = "Only its menu items change; its other settings stay as they are. The old file is kept on the PS2 and on this PC, so the previous menu can be restored. " + Risk;

    private const string Risk = "The PS2 shows this menu when it starts, so check the changes below.";

    private const string CardSentence = "Loadout Bay writes memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done.";

    private static PsApp Nhddl() => AppInApps("NHDDL", "NHDDL", "nhddl.elf");

    private static PsApp Opl() => AppInApps("OPL", "Open PS2 Loader", "OPNPS2LD.ELF") with { LauncherOnly = true };

    private static PsApp Wle() => AppInApps("wLaunchELF", "wLaunchELF", "BOOT.ELF");

    private static SetupSnapshot FreeHdBoot(string menu, params PsApp[] apps) =>
        Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, menu)) with { Apps = apps };

    private static SetupSnapshot OnCard(string kind, string path, string text, params PsApp[] apps) =>
        Snapshot(LaunchersInfo("0", kind + "|" + path), FileOf(path, text)) with { Apps = apps };

    private static StartupMenu Only(SetupSnapshot snapshot) => Assert.Single(StartupMenus.Of(snapshot).Menus);

    private static MenuSession Session(SetupSnapshot snapshot) => MenuSession.From(Only(snapshot), snapshot);

    private static AddChoice Choice(MenuSession session, SetupSnapshot snapshot, string text) =>
        Assert.Single(MenuSession.Choices(session.Edited, snapshot, []), choice => choice.Text == text);

    private static SetupQuestion Question(MenuSession session, SetupSnapshot snapshot) => MenuTexts.Save(session, Only(snapshot), snapshot);

    // FreeMcBoot's menu read from the USB stick and memory card 1 alike.
    private static SetupSnapshot StickAndCard()
    {
        var text = MenuText("Browser|OSDSYS", "wLaunchELF|mass:/BOOT/BOOT.ELF");
        return Snapshot(LaunchersInfo("0", "fmcb|" + StickFmcb, "fmcb|" + Card1Fmcb), FileOf(StickFmcb, text), FileOf(Card1Fmcb, text));
    }

    [Fact]
    public void TheSaveQuestionIsAWarnWithCancelTheDefault()
    {
        var snapshot = FreeHdBoot(MenuText("wLaunchELF|" + WleItem, "Browser|OSDSYS"), Wle());
        var question = Question(Session(snapshot).Rename(0, "wLE 2026"), snapshot);

        Assert.Equal("Save Free HDBoot's menu?", question.Title);
        Assert.Equal("Free HDBoot reads its menu from FREEHDB.CNF on the hard disk. " + Kept, question.Body);
        Assert.Equal(["Renamed: wLaunchELF → wLE 2026"], question.Items);
        Assert.Equal("_Save menu", question.Confirm);
        Assert.Equal("Cancel", question.Cancel);
        Assert.True(question.Warn);
        Assert.True(question.CancelIsDefault);

        // Nothing to save asks nothing.
        Assert.Throws<InvalidOperationException>(() => Question(Session(snapshot), snapshot));
    }

    [Fact]
    public void SaveWritesBothSaysSo()
    {
        var snapshot = StickAndCard();
        var question = Question(Session(snapshot).Remove(0), snapshot);
        Assert.Equal("Save FreeMcBoot's menu?", question.Title);
        Assert.Equal(
            "FreeMcBoot may read its menu from FREEMCB.CNF on the USB stick or on memory card 1, so Loadout changes both alike. "
                + "Only its menu items change; its other settings stay as they are. The old files are kept on the PS2 and on this PC, so the previous menu can be restored. "
                + Risk + " " + CardSentence,
            question.Body);
        Assert.Equal(["Removed: Browser"], question.Items);
    }

    [Fact]
    public void ACardFileAddsTheCardSentence()
    {
        var card = OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS", "Launch disc|FASTBOOT"));
        Assert.Equal(
            "FreeMcBoot reads its menu from FREEMCB.CNF on memory card 1. " + Kept + " " + CardSentence,
            Question(Session(card).Remove(1), card).Body);

        var card2 = OnCard("fmcb", Card2Fmcb, MenuText("Browser|OSDSYS", "Launch disc|FASTBOOT"));
        Assert.EndsWith(
            "Loadout Bay writes memory card 2. Leave the card in the PS2, and the PS2 on, until Loadout says it's done.",
            Question(Session(card2).Remove(1), card2).Body,
            StringComparison.Ordinal);

        // PS2BBL's buttons, in its words.
        var ps2bbl = OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_R1_E1 = mc?:/APPS/ULE.ELF\r\n");
        var question = Question(Session(ps2bbl).Remove(1), ps2bbl);
        Assert.Equal("Save PS2BBL's buttons?", question.Title);
        Assert.Equal(
            "PS2BBL reads its buttons from PS2BBL.INI on memory card 1. Only its buttons change; its other settings stay as they are. "
                + "The old file is kept on the PS2 and on this PC, so the previous buttons can be restored. PS2BBL starts these when the PS2 starts, so check the changes below. " + CardSentence,
            question.Body);
        Assert.Equal(["Removed: ULE.ELF on R1"], question.Items);
    }

    [Fact]
    public void TheItemsNameEachChange()
    {
        var snapshot = FreeHdBoot(MenuText("wLaunchELF|" + WleItem, "Browser|OSDSYS", "Loadout Bay|" + BayItem), BayInApps(), Nhddl(), Wle());
        var session = Session(snapshot);
        var edited = session.Rename(0, "wLE 2026").Move(2, 0).Remove(2).Add(Choice(session, snapshot, "NHDDL"), "NHDDL");
        Assert.Equal(["Renamed: wLaunchELF → wLE 2026", "Moved: Loadout Bay, now 1st", "Removed: Browser", "Added: NHDDL"], Question(edited, snapshot).Items);

        // PS2BBL: a button and what it starts.
        var buttons = OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = " + OplItem + "\r\nLK_L1_E1 = mc?:/APPS/OPNPS2LD.ELF\r\n", Nhddl(), Opl(), Wle());
        var start = Session(buttons);
        var added = start.AddButton("R1", Choice(start, buttons, "wLaunchELF"));
        Assert.Equal(["Added: wLaunchELF on R1"], Question(added, buttons).Items);

        var withR1 = OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = " + OplItem + "\r\nLK_R1_E1 = " + WleItem + "\r\n", Opl(), Wle());
        Assert.Equal(["Moved: wLaunchELF from R1 to L1"], Question(Session(withR1).ChangeButton(1, "L1"), withR1).Items);
        Assert.Equal(["Removed: wLaunchELF on R1"], Question(Session(withR1).Remove(1), withR1).Items);

        var replaced = start.Remove(0).AddButton("AUTO", Choice(start, buttons, "NHDDL"));
        Assert.Equal(["No button: Open PS2 Loader → NHDDL"], Question(replaced, buttons).Items);
        Assert.Equal(1, replaced.Changes);
    }

    [Fact]
    public void ARemovalThatLeavesNoItemForOplSaysSo()
    {
        var snapshot = FreeHdBoot(MenuText("Open PS2 Loader|" + OplItem, "Loadout Bay|" + BayItem), BayInApps(), Opl());
        Assert.Equal(["Removed: Open PS2 Loader · no menu item starts OPL after this"], Question(Session(snapshot).Remove(0), snapshot).Items);
    }

    [Fact]
    public void StopAutoIsAWarn()
    {
        var question = MenuTexts.StopAuto("FreeMcBoot");
        Assert.Equal("Stop PS2BBL starting FreeMcBoot by itself?", question.Title);
        Assert.Equal(
            "When no button is held, PS2BBL starts FreeMcBoot, which shows the menu you see when the PS2 starts. After this, the PS2 shows that menu only from a button that starts FreeMcBoot.",
            question.Body);
        Assert.Empty(question.Items);
        Assert.Equal("_Go on", question.Confirm);
        Assert.Equal("Cancel", question.Cancel);
        Assert.True(question.Warn);
        Assert.True(question.CancelIsDefault);
    }

    [Fact]
    public void EveryStatusReadsAsTheSpecHasIt()
    {
        var disk = Only(FreeHdBoot(MenuText("Browser|OSDSYS")));
        var card = Only(OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS")));
        var both = Only(StickAndCard());
        var buttons = Only(OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n"));

        // L10, in its three forms.
        Assert.Equal(("Saving Free HDBoot's menu", "To FREEHDB.CNF on the hard disk."), MenuTexts.Saving(disk));
        Assert.Equal(
            ("Saving FreeMcBoot's menu", "To FREEMCB.CNF on memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."),
            MenuTexts.Saving(card));
        Assert.Equal(
            ("Saving FreeMcBoot's menu", "To FREEMCB.CNF on the USB stick and on memory card 1. Leave the card and the USB stick in the PS2, and the PS2 on, until Loadout says it's done."),
            MenuTexts.Saving(both));

        // L11, L12.
        Assert.Equal(("Free HDBoot's menu is saved", "You'll see it the next time the PS2 starts. The old file is kept on the PS2 and on this PC."), MenuTexts.Saved(disk));
        Assert.Equal(("FreeMcBoot's menu is saved", "You'll see it the next time the PS2 starts. The old files are kept on the PS2 and on this PC."), MenuTexts.Saved(both));
        Assert.Equal(("Free HDBoot's menu changed on the PS2", "Loadout read it again. Nothing was saved; make your changes again."), MenuTexts.ChangedOnPs2(disk));

        // L13: O13, O15 and O17 with the menu in place of OPL's settings.
        Assert.Equal(("Memory card 1 isn't in the PS2", "Nothing changed. Put it back and choose Save again."), MenuTexts.CardOut(Card1Fmcb));
        Assert.Equal(("The USB stick isn't in the PS2", "Nothing changed. Put it back and choose Save again."), MenuTexts.CardOut(StickFmcb));
        Assert.Equal(("There isn't room on memory card 1", "FreeMcBoot's menu needs 2 KB there. Nothing changed."), MenuTexts.NoRoom(card, Card1Fmcb, 1500));
        Assert.Equal(
            ("Free HDBoot's menu may not be saved whole", "The connection was lost while Loadout Bay was saving it. Connect again checks it and offers to restore the previous one if needed."),
            MenuTexts.ConnectionLost(disk));

        // L14.
        Assert.Equal(("Free HDBoot's previous menu is restored", "You'll see it the next time the PS2 starts."), MenuTexts.Restored(disk));
        var version = new RestoreVersion("28 Nov 2026, 10:12 · on this PC", OnPs2: false, new Dictionary<string, byte[]?> { [FreeHdBootCnf] = [1] }, Enabled: true)
        {
            When = new DateTimeOffset(new DateTime(2026, 11, 28, 10, 12, 0, DateTimeKind.Local)),
        };
        Assert.Equal(
            ("Free HDBoot's previous menu is restored", "FREEHDB.CNF on the hard disk is back to how it was on 28 Nov 2026 at 10:12 (the copy on this PC). You'll see it the next time the PS2 starts."),
            MenuTexts.Restored(disk, version));

        // PS2BBL's buttons are plural.
        Assert.Equal(("Saving PS2BBL's buttons", "To PS2BBL.INI on memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."), MenuTexts.Saving(buttons));
        Assert.Equal(("PS2BBL's buttons are saved", "PS2BBL uses them the next time the PS2 starts. The old file is kept on the PS2 and on this PC."), MenuTexts.Saved(buttons));
        Assert.Equal(("PS2BBL's buttons changed on the PS2", "Loadout read them again. Nothing was saved; make your changes again."), MenuTexts.ChangedOnPs2(buttons));
        Assert.Equal(("There isn't room on memory card 1", "PS2BBL's buttons need 1 KB there. Nothing changed."), MenuTexts.NoRoom(buttons, Ps2bblCard, 300));
        Assert.Equal(
            ("PS2BBL's buttons may not be saved whole", "The connection was lost while Loadout Bay was saving them. Connect again checks them and offers to restore the previous ones if needed."),
            MenuTexts.ConnectionLost(buttons));
        Assert.Equal(("PS2BBL's previous buttons are restored", "PS2BBL uses them the next time the PS2 starts."), MenuTexts.Restored(buttons));
    }

    [Fact]
    public void TheDialogsSayWhatTheyDo()
    {
        Assert.Equal("Add an item to Free HDBoot's menu", MenuTexts.AddTitle(Only(FreeHdBoot(MenuText("Browser|OSDSYS")))));
        var buttons = OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\nLK_R1_E1 = " + WleItem + "\r\n", Wle());
        Assert.Equal("Let PS2BBL start an app", MenuTexts.AddTitle(Only(buttons)));
        // Rename… names the item, with what it starts under the title; Remove's tooltip names the row too.
        Assert.Equal("Rename \"Loadout Bay\"", MenuTexts.RenameTitle("Loadout Bay"));
        Assert.Equal("Starts: Loadout Bay, on the hard disk", MenuTexts.RenameLine("Loadout Bay, on the hard disk"));
        Assert.Equal(string.Empty, MenuTexts.RenameLine(string.Empty));
        var menuRow = new MenuRow("wLaunchELF", "wLaunchELF, on the hard disk", string.Empty, false, false, true, string.Empty);
        Assert.Equal("Takes \"wLaunchELF\" out of this menu; Undo changes brings it back.", MenuTexts.RemoveTip(menuRow, buttons: false));
        Assert.Equal("Takes L2's entry away; Undo changes brings it back.", MenuTexts.RemoveTip(menuRow with { Name = "L2" }, buttons: true));
        Assert.Equal("Change the button for wLaunchELF", MenuTexts.ChangeButtonTitle(Session(buttons).ItemName(1)));
        Assert.Equal("It goes at the end; Move up and Move down change its place.", MenuTexts.AddNote);
    }

    [Fact]
    public void AddItemsNoteSaysWhereTheItemGoes()
    {
        // Above the items Free HDBoot numbers 98 to 100 to keep them at the bottom, or at the end.
        var console = FreeHdBoot(System.Text.Encoding.Latin1.GetString(SetupFixture("FREEHDB-console.CNF")));
        Assert.Equal(
            "It goes above Free HDBoot Configurator, Restart System and Shutdown System, which stay at the bottom; Move up and Move down change its place.",
            MenuTexts.AddNoteFor(Session(console)));
        var one = FreeHdBoot(MenuText("Browser|OSDSYS") + "name_OSDSYS_ITEM_100 = Off\r\npath1_OSDSYS_ITEM_100 = POWEROFF\r\n");
        Assert.Equal("It goes above Off, which stays at the bottom; Move up and Move down change its place.", MenuTexts.AddNoteFor(Session(one)));
        Assert.Equal(MenuTexts.AddNote, MenuTexts.AddNoteFor(Session(FreeHdBoot(MenuText("Browser|OSDSYS")))));
        Assert.Equal(MenuTexts.AddNote, MenuTexts.AddNoteFor(Session(one).Move(1, 0)));
    }

    [Fact]
    public void ASaveThatStoppedSaysWhyByItsOutcome()
    {
        var disk = Only(FreeHdBoot(MenuText("Browser|OSDSYS")));
        var card = Only(OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS")));
        var buttons = Only(OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n"));
        var files = new Dictionary<string, byte[]?> { [Card1Fmcb] = new byte[1500] };
        SaveResult Stopped(SaveOutcome outcome, string detail = "", string path = Card1Fmcb) => new(outcome, detail, null) { Path = path };

        Assert.Equal(MenuTexts.CardOut(Card1Fmcb), MenuTexts.NotSaved(Stopped(SaveOutcome.PlaceGone), card, files));
        Assert.Equal(
            ("Loadout Bay can't reach the PS2's hard disk", "Nothing changed. Connect again, then choose Save again."),
            MenuTexts.NotSaved(Stopped(SaveOutcome.PlaceGone, path: FreeHdBootCnf), disk, new Dictionary<string, byte[]?> { [FreeHdBootCnf] = new byte[10] }));
        Assert.Equal(("There isn't room on memory card 1", "FreeMcBoot's menu needs 2 KB there. Nothing changed."), MenuTexts.NotSaved(Stopped(SaveOutcome.NoRoom), card, files));
        Assert.Equal(MenuTexts.ChangedOnPs2(card), MenuTexts.NotSaved(Stopped(SaveOutcome.ChangedOnPs2), card, files));
        Assert.Equal(MenuTexts.ConnectionLost(card), MenuTexts.NotSaved(Stopped(SaveOutcome.ConnectionLost), card, files));
        Assert.Equal(OplTexts.Refused("Loadout Bay never changes it."), MenuTexts.NotSaved(Stopped(SaveOutcome.Refused, "Loadout Bay never changes it."), card, files));
        Assert.Equal(SetupTexts.CopyFailed("The disk is full."), MenuTexts.NotSaved(Stopped(SaveOutcome.CopyFailed, "The disk is full."), card, files));
        Assert.Equal(("FreeMcBoot's menu wasn't saved", "Loadout Bay stopped answering."), MenuTexts.NotSaved(Stopped(SaveOutcome.Failed, " Loadout Bay stopped answering. "), card, files));

        // Cancel while it waited for Loadout Bay: nothing was sent, and the changes stay.
        Assert.Equal(
            ("FreeMcBoot's menu wasn't saved", "Cancelled while waiting for Loadout Bay. Nothing changed, and your changes are kept."),
            MenuTexts.NotSaved(SetupSaver.WaitStopped, card, files));

        // The save's own refusal on the PS2 as it is now is not the guard's: it says so as itself; PS2BBL's in the plural.
        Assert.Equal(
            ("FreeMcBoot's menu wasn't saved", "Loadout Bay could no longer be started after this. Nothing changed."),
            MenuTexts.NotSaved(Stopped(SaveOutcome.Refused, SetupSaver.NoWayLeft), card, files));
        Assert.Equal(
            ("PS2BBL's buttons weren't saved", "Loadout Bay could no longer be started after this. Nothing changed."),
            MenuTexts.NotSaved(Stopped(SaveOutcome.Refused, SetupSaver.NoWayLeft, Ps2bblCard), buttons, new Dictionary<string, byte[]?> { [Ps2bblCard] = new byte[10] }));

        Assert.Throws<ArgumentException>(() => MenuTexts.NotSaved(new SaveResult(SaveOutcome.Saved, string.Empty, null), card, files));
    }

    [Fact]
    public void ASaveOfTwoFilesThatStoppedAfterOneSaysWhichIsSaved()
    {
        // "Save writes both": the USB stick's file is written, then memory card 1 is gone or full.
        var both = Only(StickAndCard());
        var files = new Dictionary<string, byte[]?> { [StickFmcb] = new byte[1500], [Card1Fmcb] = new byte[1500] };
        var gone = new SaveResult(SaveOutcome.PlaceGone, string.Empty, null) { Path = Card1Fmcb, Written = [StickFmcb] };
        Assert.Equal(("Memory card 1 isn't in the PS2", "Only FREEMCB.CNF on the USB stick is saved. Put it back and choose Save again."), MenuTexts.NotSaved(gone, both, files));
        var full = new SaveResult(SaveOutcome.NoRoom, string.Empty, null) { Path = Card1Fmcb, Written = [StickFmcb] };
        Assert.Equal(("There isn't room on memory card 1", "FreeMcBoot's menu needs 2 KB there. Only FREEMCB.CNF on the USB stick is saved."), MenuTexts.NotSaved(full, both, files));

        // PS2BBL 1.2.0's two files on memory card 1: the room the second needs leaves out the first, saved.
        const string Ps2bblFolder = "mc0:/PS2BBL/CONFIG.INI";
        var text = "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n";
        var two = Only(Snapshot(LaunchersInfo("0", "ps2bbl|" + Ps2bblFolder, "ps2bbl|" + Ps2bblCard), FileOf(Ps2bblFolder, text), FileOf(Ps2bblCard, text)));
        Assert.Equal(2, two.Paths.Count);
        var cards = new Dictionary<string, byte[]?> { [two.Paths[0]] = new byte[3000], [two.Paths[1]] = new byte[1500] };
        var second = new SaveResult(SaveOutcome.NoRoom, string.Empty, null) { Path = two.Paths[1], Written = [two.Paths[0]] };
        Assert.Equal("PS2BBL's buttons need 2 KB there. Only " + LauncherConfigs.FileName(two.Paths[0]) + " on memory card 1 is saved.", MenuTexts.NotSaved(second, two, cards).Detail);
        var refused = new SaveResult(SaveOutcome.Refused, "Loadout Bay never changes it.", null) { Path = two.Paths[1], Written = [two.Paths[0]] };
        Assert.Equal("Loadout Bay never changes it. Only " + LauncherConfigs.FileName(two.Paths[0]) + " on memory card 1 is saved.", MenuTexts.NotSaved(refused, two, cards).Detail);
    }

    [Fact]
    public void ARestoreOfAMenuSaysWhereItGoesAndWhyItStopped()
    {
        var disk = Only(FreeHdBoot(MenuText("Browser|OSDSYS")));
        var card = Only(OnCard("fmcb", Card1Fmcb, MenuText("Browser|OSDSYS")));
        var both = Only(StickAndCard());
        var buttons = Only(OnCard("ps2bbl", Ps2bblCard, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n"));
        var files = new Dictionary<string, byte[]?> { [Card1Fmcb] = new byte[1500] };
        SaveResult Stopped(SaveOutcome outcome, string detail = "", string path = Card1Fmcb) => new(outcome, detail, null) { Path = path };

        Assert.Equal(("Restoring Free HDBoot's previous menu", "To FREEHDB.CNF on the hard disk."), MenuTexts.Restoring(disk, [FreeHdBootCnf]));
        Assert.Equal(
            ("Restoring FreeMcBoot's previous menu", "To FREEMCB.CNF on the USB stick and on memory card 1. Leave the card and the USB stick in the PS2, and the PS2 on, until Loadout says it's done."),
            MenuTexts.Restoring(both, [StickFmcb, Card1Fmcb]));
        Assert.Equal(
            ("Restoring PS2BBL's previous buttons", "To PS2BBL.INI on memory card 1. Leave the card in the PS2, and the PS2 on, until Loadout says it's done."),
            MenuTexts.Restoring(buttons, [Ps2bblCard]));

        Assert.Equal(
            ("Memory card 1 isn't in the PS2", "Nothing changed. Put it back and choose Restore previous menu… again."),
            MenuTexts.NotRestored(Stopped(SaveOutcome.PlaceGone), card, files));
        Assert.Equal(
            ("Loadout Bay can't reach the PS2's hard disk", "Nothing changed. Connect again, then choose Restore previous menu… again."),
            MenuTexts.NotRestored(Stopped(SaveOutcome.PlaceGone, path: FreeHdBootCnf), disk, new Dictionary<string, byte[]?> { [FreeHdBootCnf] = new byte[10] }));
        Assert.Equal(("There isn't room on memory card 1", "FreeMcBoot's menu needs 2 KB there. Nothing changed."), MenuTexts.NotRestored(Stopped(SaveOutcome.NoRoom), card, files));
        Assert.Equal(OplTexts.Refused("Loadout Bay never changes it."), MenuTexts.NotRestored(Stopped(SaveOutcome.Refused, "Loadout Bay never changes it."), card, files));
        Assert.Equal(
            ("FreeMcBoot's menu wasn't restored", "Loadout Bay could no longer be started after this. Nothing changed."),
            MenuTexts.NotRestored(Stopped(SaveOutcome.Refused, SetupSaver.NoWayLeft), card, files));
        Assert.Equal(
            ("FreeMcBoot's menu may not be restored whole", "The connection was lost while Loadout Bay was restoring it. Connect again checks it."),
            MenuTexts.NotRestored(Stopped(SaveOutcome.ConnectionLost), card, files));
        Assert.Equal(
            ("PS2BBL's buttons may not be restored whole", "The connection was lost while Loadout Bay was restoring them. Connect again checks them."),
            MenuTexts.NotRestored(Stopped(SaveOutcome.ConnectionLost, path: Ps2bblCard), buttons, new Dictionary<string, byte[]?> { [Ps2bblCard] = new byte[10] }));
        Assert.Equal(("FreeMcBoot's menu changed on the PS2", "Loadout read it again. Nothing was restored."), MenuTexts.NotRestored(Stopped(SaveOutcome.ChangedOnPs2), card, files));

        // Cancel while it waited for Loadout Bay, before the versions' read or before the restore: nothing was sent.
        Assert.Equal(
            ("FreeMcBoot's menu wasn't restored", "Cancelled while waiting for Loadout Bay. Nothing changed."),
            MenuTexts.NotRestored(SetupSaver.WaitStopped, card, new Dictionary<string, byte[]?>()));
        Assert.Equal(
            ("PS2BBL's buttons weren't restored", "Cancelled while waiting for Loadout Bay. Nothing changed."),
            MenuTexts.NotRestored(SetupSaver.WaitStopped, buttons, new Dictionary<string, byte[]?>()));
        Assert.Equal(SetupTexts.CopyFailed("The disk is full."), MenuTexts.NotRestored(Stopped(SaveOutcome.CopyFailed, "The disk is full."), card, files));
        Assert.Equal(("FreeMcBoot's menu wasn't restored", "Loadout Bay stopped answering."), MenuTexts.NotRestored(Stopped(SaveOutcome.Failed, "Loadout Bay stopped answering."), card, files));
        var twoFiles = new Dictionary<string, byte[]?> { [StickFmcb] = new byte[1500], [Card1Fmcb] = new byte[1500] };
        Assert.Equal(
            ("There isn't room on memory card 1", "FreeMcBoot's menu needs 2 KB there. Only FREEMCB.CNF on the USB stick is restored."),
            MenuTexts.NotRestored(new SaveResult(SaveOutcome.NoRoom, string.Empty, null) { Path = Card1Fmcb, Written = [StickFmcb] }, both, twoFiles));
        Assert.Throws<ArgumentException>(() => MenuTexts.NotRestored(new SaveResult(SaveOutcome.Saved, string.Empty, null), card, files));

        // Confirmed while the page read the PS2 again: nothing was written. The changes stay when the menu's files didn't
        // change; else the menu starts again from the new read, as L12 says.
        Assert.Equal(OplTexts.NotSavedMeanwhile, MenuTexts.NotSavedMeanwhile(card, kept: true));
        Assert.Equal(MenuTexts.ChangedOnPs2(card), MenuTexts.NotSavedMeanwhile(card, kept: false));
        Assert.Equal(
            ("Nothing was restored", "Loadout read the PS2's setup again while you chose. Choose Restore previous menu… again."),
            MenuTexts.NotRestoredMeanwhile);

        // When nothing is there to go back to, and when the versions can't be read.
        Assert.Equal(("No previous menu to restore", "Loadout found no earlier version of Free HDBoot's menu on the PS2 or on this PC."), MenuTexts.NoVersions(disk));
        Assert.Equal(("No previous buttons to restore", "Loadout found no earlier version of PS2BBL's buttons on the PS2 or on this PC."), MenuTexts.NoVersions(buttons));
        Assert.Equal(
            ("Loadout couldn't read Free HDBoot's previous menu", "Loadout Bay couldn't read the FREEHDB.CNF kept on the PS2 from before your last save."),
            MenuTexts.VersionsFailed(disk, "Loadout Bay couldn't read the FREEHDB.CNF kept on the PS2 from before your last save. "));
        Assert.Equal("Loadout couldn't read PS2BBL's previous buttons", MenuTexts.VersionsFailed(buttons, "Loadout Bay stopped answering.").Headline);
    }
}
