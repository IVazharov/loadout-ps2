using Loadout.Apps;
using Loadout.Bay;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Setup;

public sealed class SetupTextsTests
{
    private const string DiskSettings = "hdd0:+OPL/conf_opl.cfg";

    private const string Card1Fmcb = "mc0:/SYS-CONF/FREEMCB.CNF";

    private const string OplItem = "hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF";

    private const string BayItem = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";

    private const string SlimInfo = "romver=0160EC20020319\nhdd_boot=0\nopl_partition=\nopl_free=0\napa_jail=0\n";

    // The PS2 the design's frame shows: Loadout Bay 0.12.0, with OPL 1.2 beta in OPL's APPS.
    private static SetupSnapshot Spec(string consoleInfo, params SetupFile[] files) =>
        Snapshot(consoleInfo, files) with { Host = "192.168.77.2", BayVersion = "0.12.0", Apps = [KnownOpl(KnownApps.Opl12Beta, "2025-03-01")] };

    private static readonly SetupFile FreeHdBoot = FileOf(FreeHdBootCnf, MenuText("Open PS2 Loader|" + OplItem));

    private static readonly SetupFile Settings = FileOf(DiskSettings, "app_mode=1\r\n");

    // A save cut short as CutShort finds it, its file's 1.5 KB from before to write back.
    private static CutShortFind CutShortOf(string path, string what, bool plural, string button) =>
        new(
            path,
            what,
            what + (plural ? " weren't saved whole" : " wasn't saved whole"),
            "The PS2 went off or the card came out while they were saved.",
            button,
            new Dictionary<string, byte[]?> { [path] = new byte[1536] });

    private static SaveResult Result(SaveOutcome outcome, string detail = "") => new(outcome, detail, null);

    private static (string Headline, string Detail) Read(SetupSnapshot snapshot)
    {
        var builds = OplBuilds.Of(snapshot);
        return SetupTexts.Read(StartupMenus.Of(snapshot), OplFiles.Choose(snapshot, builds), builds, snapshot);
    }

    // What a Connect that goes well ends, on every tab: that the connection was lost, or that Loadout Bay didn't start again after a change of OPL's partition.
    [Fact]
    public void NewsOfALostConnectionAreOverWithTheNextConnect()
    {
        foreach (var news in new[]
        {
            Loadout.Files.FilesTexts.OplLost(TimeSpan.Zero), Loadout.Files.FilesTexts.OplMayRun(TimeSpan.Zero, stopped: true),
            Loadout.Files.FilesTexts.OplNotStarted("OPL's partition is 1 GB now"), Loadout.Files.FilesTexts.OplChoiceUnknown,
        })
        {
            Assert.True(SetupTexts.SaysLost(news.Headline, news.Detail), news.Headline);
        }

        Assert.True(SetupTexts.SaysLost("The copy stopped: the connection to Loadout Bay was lost", string.Empty));

        // Nor is it true any longer that nothing answered: the whole reason of a job that never began, as its own Connect says it.
        var nobody = Loadout.Bay.BaySearch.NoAnswer("192.168.1.50");
        foreach (var news in new[]
        {
            Loadout.Files.FilesTexts.OplNotChanged(nobody), Loadout.Files.FilesTexts.NothingDeleted(nobody), Loadout.Files.FilesTexts.NotConnected(Loadout.Bay.BaySearch.OnButSilent),
        })
        {
            Assert.True(SetupTexts.SaysLost(news.Headline, news.Detail), news.Headline + " " + news.Detail);
        }

        // What became of a job stays, whatever stopped it.
        const string lost = "The connection to Loadout Bay was lost.";
        foreach (var (headline, detail) in new[]
        {
            Said(Loadout.Files.FilesTexts.OplBayNotUpdated("OPL's partition is 1 GB now", nobody)), Said(Loadout.Files.FilesTexts.NotKnownWhether("+GAMES", made: true)),
            ("Nothing was restored", "The PS2 didn't answer. Check that it's on and shows Loadout Bay, then choose Put it back again. Backups on this PC has the save."),
            ("OPL's card for Kingdom Hearts wasn't put back", lost + " Its backup stays under WHOLE-CARD BACKUPS."), ("1 of 2 saves was copied", lost),
        })
        {
            Assert.False(SetupTexts.SaysLost(headline, detail), headline + " " + detail);
        }

        foreach (var news in new[] { Loadout.Files.FilesTexts.OplNotRestarted("OPL's partition is 1 GB now", "+OPL"), Loadout.Files.FilesTexts.OplNeverBegan("OPL still uses +OPL"), Loadout.Files.FilesTexts.OplGoesOn })
        {
            Assert.False(SetupTexts.SaysLost(news.Headline, news.Detail), news.Headline);
        }

        static (string Headline, string Detail) Said(Loadout.Cards.CardNews news) => (news.Headline, news.Detail);
    }

    [Fact]
    public void EveryPageStateReadsAsTheSpecHasIt()
    {
        // P1, P2: the status says what to do; the card says once what the page is for.
        Assert.Equal(("Not connected", "Start Loadout Bay on the PS2, then Connect: Loadout finds it on your network."), SetupTexts.NotConnected(hasAddress: false));
        Assert.Equal(("Not connected", "Start Loadout Bay on the PS2, then Connect."), SetupTexts.NotConnected(hasAddress: true));
        var card = SetupTexts.NotConnectedCard();
        Assert.Equal(("Connect to see the PS2's setup", "OPL's settings, the PS2's start-up menu, your saves and memory cards, and the PS2's files."), (card.Headline, card.Detail));
        Assert.Equal(["Connect", "Find the PS2"], card.Buttons);

        // P3 to P6: P4 in plain words, with the address once, and no port; an earlier read with its time.
        var readAt = new DateTimeOffset(new DateTime(2026, 11, 28, 10, 12, 0, DateTimeKind.Local));
        const string Stale = "The page shows what Loadout read at 10:12; Connect again reads it fresh.";
        Assert.Equal(("Reading the PS2's setup", "Loadout Bay at 192.168.77.2."), SetupTexts.Reading("192.168.77.2"));
        Assert.Equal(
            ("Couldn't reach the PS2", "Nothing answered at 192.168.77.2. Is Loadout Bay's screen on the TV, and does it show this address?"),
            SetupTexts.CantReach("192.168.77.2"));
        Assert.Equal(
            ("Couldn't reach the PS2", "Nothing answered at 192.168.77.2. Is Loadout Bay's screen on the TV, and does it show this address? The page shows what Loadout read at 10:12."),
            SetupTexts.CantReach("192.168.77.2", readAt));
        Assert.Equal("Open Settings", SetupTexts.SettingsLink);
        Assert.Equal(("Couldn't read the PS2's setup", "The connection to Loadout Bay was lost."), SetupTexts.ReadFailed("The connection to Loadout Bay was lost.", null));
        Assert.Equal(
            ("Couldn't read the PS2's setup", "The connection to Loadout Bay was lost. " + Stale),
            SetupTexts.ReadFailed("The connection to Loadout Bay was lost.", readAt));
        Assert.Equal(("Reading cancelled", "Connect again reads the PS2's setup."), SetupTexts.Cancelled(null));
        Assert.Equal(("Reading cancelled", Stale), SetupTexts.Cancelled(readAt));

        // Changes made for another PS2 than the one that answers, at the same address or not.
        const string Gone = "Your changes were for another PS2, so they weren't kept.";
        var other = ListedPs2.WithoutOpl("192.168.77.2", "ONE").Other(ListedPs2.WithoutOpl("192.168.77.2", "TWO"))!;
        Assert.Equal(("Another PS2 answers at 192.168.77.2 now", Gone), (other.Headline, SetupTexts.ChangesForAnotherPs2(other, " 192.168.77.2", "192.168.77.2")));
        Assert.Equal(Gone + " To make them again, set that PS2's address, 192.168.77.9, in Settings, then Connect.", SetupTexts.ChangesForAnotherPs2(other, "192.168.77.9", "192.168.77.2"));
        var maybe = ListedPs2.WithoutOpl("192.168.77.2", null).Other(ListedPs2.WithoutOpl("192.168.77.2", "TWO"))!;
        Assert.Equal(
            ("This may be another PS2", "Your changes may have been for another PS2, so they weren't kept."), (maybe.Headline, SetupTexts.ChangesForAnotherPs2(maybe, "192.168.77.2", "192.168.77.2")));

        // P7: the status and the card, which says where Update Loadout Bay writes.
        Assert.Equal(("Loadout Bay 0.11.2 can't read the PS2's setup", "This Loadout changes it with Loadout Bay 0.12.0."), SetupTexts.TooOld("0.11.2", "0.12.0"));
        var update = SetupTexts.TooOldCard("0.12.0", "0.11.2");
        const string Replaces = "Loadout sends Loadout Bay 0.12.0 to the PS2 in place of 0.11.2, where it was started from, and keeps the old file. Then it reads the PS2's setup.";
        Assert.Equal(("Update Loadout Bay to change the PS2's setup", Replaces), (update.Headline, update.Detail));
        Assert.Equal(["Update Loadout Bay"], update.Buttons);

        // While P7's Update Loadout Bay runs, and the read after it: the status, the page's one busy place.
        Assert.Equal(("Updating Loadout Bay", Replaces), SetupTexts.Updating("0.12.0", "0.11.2"));

        // An Update Loadout Bay that failed: an Error with the message, and the Logs line.
        Assert.Equal(("Loadout couldn't update Loadout Bay", "The connection to Loadout Bay was lost."), SetupTexts.UpdateFailed(" The connection to Loadout Bay was lost. "));
        Assert.Equal("PS2 Setup couldn't update Loadout Bay: The connection to Loadout Bay was lost.", SetupTexts.UpdateFailedLog("The connection to Loadout Bay was lost.\r\n"));

        // P8, P9.
        Assert.Equal(("Loadout Bay is installing a game", "The PS2's setup and its memory cards can change once it's done."), SetupTexts.Installing);

        // A Cancel while a Restore… waited to read the versions, before any was chosen.
        Assert.Equal(("Nothing was restored", "Cancelled while waiting for Loadout Bay."), SetupTexts.NothingRestored);
        Assert.Equal(("Loadout Bay is busy", "Installed Games is reading from it. Try again when it's done."), SetupTexts.Busy);

        // P10.
        Assert.Equal(
            ("The PS2 starts with Free HDBoot", "Loadout Bay 0.12.0 · OPL 1.2 beta reads its settings from the hard disk"),
            Read(Spec(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FreeHdBoot, Settings)));

        // P12 on another page: the same headline, and the link.
        var find = new CutShortFind(
            "mc0:/OPL/conf_opl.cfg",
            "OPL's settings on memory card 1",
            "OPL's settings on memory card 1 weren't saved whole",
            "The PS2 went off or the card came out while they were saved.",
            "Restore previous settings",
            new Dictionary<string, byte[]?>());
        Assert.Equal(("OPL's settings on memory card 1 weren't saved whole", "The PS2 went off or the card came out while they were saved."), SetupTexts.CutShortElsewhere(find));
        Assert.Equal("Open PS2 Setup", SetupTexts.CutShortLink);

        // A save whose copy on this PC couldn't be kept.
        Assert.Equal(
            ("Nothing was saved", "Loadout keeps a copy on this PC of each file it replaces, and couldn't, so it changed nothing on the PS2. The disk is full."),
            SetupTexts.CopyFailed("The disk is full."));
    }

    [Fact]
    public void SummaryJoinsLaunchersAndOpls()
    {
        var spec = Spec(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FreeHdBoot, Settings);
        Assert.Equal("Free HDBoot · OPL 1.2 beta", SetupTexts.Summary(StartupMenus.Of(spec), OplBuilds.Of(spec)));

        // Launchers in the menus' order, then the OPLs.
        var both = StartupMenus.Of(Spec(LaunchersInfo("unknown", "fmcb|" + FreeHdBootCnf, "fmcb|" + Card1Fmcb), FreeHdBoot, FileOf(Card1Fmcb, MenuText("Browser|mc?:/BOOT/BOOT.ELF"))));
        var fmcbFirst = new StartupMenuSet([.. both.Menus.Reverse()], null, null);
        var builds = new OplBuilds([new OplBuild("OPL 1.1", Known: true, Is11: true, NewNumbering: false, HasBdmHdd: false), new OplBuild("OPL 1.2 beta", Known: true, Is11: false, NewNumbering: true, HasBdmHdd: true) { Built = new DateOnly(2025, 3, 1) }]);
        Assert.Equal("FreeMcBoot + Free HDBoot · OPL 1.1 + 1.2 beta", SetupTexts.Summary(fmcbFirst, builds));

        // An OPL told by the version inside its file is named by it, 1.1 first.
        var read = new OplBuilds([new OplBuild("OPL 1.2 beta 2271", Known: true, Is11: false, NewNumbering: true, HasBdmHdd: true), new OplBuild("OPL 1.1", Known: true, Is11: true, NewNumbering: false, HasBdmHdd: false)]);
        Assert.Equal("Free HDBoot · OPL 1.1 + 1.2 beta 2271", SetupTexts.Summary(StartupMenus.Of(spec), read));

        // A part not known is left out.
        var unknownOpl = new OplBuilds([new OplBuild("OPL", Known: false, Is11: false, NewNumbering: false, HasBdmHdd: false)]);
        Assert.Equal("Free HDBoot", SetupTexts.Summary(StartupMenus.Of(spec), unknownOpl));
        Assert.Equal("OPL 1.2 beta", SetupTexts.Summary(StartupMenus.Of(Spec(PlusOplInfo)), OplBuilds.Of(spec)));
        Assert.Equal(string.Empty, SetupTexts.Summary(StartupMenus.Of(Spec(PlusOplInfo)), new OplBuilds([])));
    }

    [Fact]
    public void TheReadStatusNamesTheLauncherAndTheFilesPlace()
    {
        Assert.Equal(
            ("The PS2 starts with Free HDBoot", "Loadout Bay 0.12.0 · OPL 1.2 beta reads its settings from the hard disk"),
            Read(Spec(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FreeHdBoot, Settings)));

        // Loadout can't tell which of two menus the PS2 shows; when it starts from its hard disk, it can.
        var browser = FileOf(Card1Fmcb, MenuText("Browser|mc?:/BOOT/BOOT.ELF"));
        Assert.Equal(
            "The PS2 starts with Free HDBoot or FreeMcBoot",
            Read(Spec(LaunchersInfo("unknown", "fmcb|" + FreeHdBootCnf, "fmcb|" + Card1Fmcb), FreeHdBoot, browser)).Headline);
        Assert.Equal("The PS2 starts with Free HDBoot", Read(Spec(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf, "fmcb|" + Card1Fmcb), FreeHdBoot, browser)).Headline);
        Assert.Equal("The PS2 starts with FreeMcBoot", Read(Spec(LaunchersInfo("0", "fmcb|" + FreeHdBootCnf, "fmcb|" + Card1Fmcb), FreeHdBoot, browser)).Headline);

        // PS2BBL starts FreeMcBoot by itself (UMCS's card): FreeMcBoot's menu is the one shown, after PS2BBL.
        Assert.Equal(
            "The PS2 starts with PS2BBL",
            Read(Spec(
                LaunchersInfo("unknown", "ps2bbl|mc0:/SYS-CONF/PS2BBL.INI", "ps2bbl|mc0:/BOOT/CONFIG.INI", "fmcb|" + Card1Fmcb),
                new SetupFile("mc0:/SYS-CONF/PS2BBL.INI", Fixture("UMCS-PS2BBL.INI"), false, false, null),
                new SetupFile("mc0:/BOOT/CONFIG.INI", Fixture("UMCS-CONFIG.INI"), false, false, null),
                new SetupFile(Card1Fmcb, Fixture("UMCS-FREEMCB.CNF"), false, false, null))).Headline);

        // PS2BBL's buttons; the settings on memory card 1.
        const string ps2bbl = "mc0:/SYS-CONF/PS2BBL.INI";
        Assert.Equal(
            ("The PS2 starts with PS2BBL", "Loadout Bay 0.12.0 · OPL 1.2 beta reads its settings from memory card 1"),
            Read(Spec(LaunchersInfo("0", "ps2bbl|" + ps2bbl), FileOf(ps2bbl, "LK_AUTO_E1 = mc?:/BOOT/BOOT.ELF\r\n"), FileOf("mc0:/OPL/conf_opl.cfg", "app_mode=1\r\n"))));

        // No launcher Loadout knows; and OPL with no settings file yet.
        Assert.Equal(
            ("Loadout doesn't know how this PS2 starts", "Loadout Bay 0.12.0 · OPL 1.2 beta has no settings file yet"),
            Read(Spec(PlusOplInfo)));

        // No OPL on the PS2: nothing about it.
        Assert.Equal("Loadout Bay 0.12.0", Read(Spec(PlusOplInfo) with { Apps = [] }).Detail);
    }

    [Fact]
    public void TheQuestionsCountEachTabsChanges()
    {
        var again = SetupTexts.ReadAgain(3, [("Free HDBoot's menu", 1)]);
        Assert.Equal(
            ("Read the PS2's setup again?", "Changes you haven't saved are dropped: 3 in OPL's settings, 1 in Free HDBoot's menu.", "_Read again", "Cancel", false, true),
            (again.Title, again.Body, again.Confirm, again.Cancel, again.Warn, again.CancelIsDefault));
        Assert.Empty(again.Items);

        var leave = SetupTexts.Leave(2, [("Free HDBoot's menu", 1)]);
        Assert.Equal(
            ("Leave PS2 Setup?", "2 changes in OPL's settings and 1 in Free HDBoot's menu aren't on the PS2 yet. They wait here until you save them.", "_Leave", "Stay", false, true),
            (leave.Title, leave.Body, leave.Confirm, leave.Cancel, leave.Warn, leave.CancelIsDefault));
        Assert.Equal("1 change in Free HDBoot's menu isn't on the PS2 yet. It waits here until you save it.", SetupTexts.Leave(0, [("Free HDBoot's menu", 1)]).Body);

        // The first part's noun follows its own count; the verb follows them all.
        Assert.Equal(
            "1 change in OPL's settings and 2 in Free HDBoot's menu aren't on the PS2 yet. They wait here until you save them.",
            SetupTexts.Leave(1, [("Free HDBoot's menu", 2)]).Body);
        Assert.Equal(
            "1 change in Free HDBoot's menu and 1 in PS2BBL's buttons aren't on the PS2 yet. They wait here until you save them.",
            SetupTexts.Leave(0, [("Free HDBoot's menu", 1), ("PS2BBL's buttons", 1)]).Body);
        Assert.Equal(
            "2 changes in OPL's settings, 1 in Free HDBoot's menu and 3 in PS2BBL's buttons aren't on the PS2 yet. They wait here until you save them.",
            SetupTexts.Leave(2, [("Free HDBoot's menu", 1), ("PS2BBL's buttons", 3)]).Body);
        Assert.Equal("Changes you haven't saved are dropped: 1 in OPL's settings.", SetupTexts.ReadAgain(1, []).Body);
        Assert.Equal(
            "Changes you haven't saved on PS2 Setup are dropped: 1 in Free HDBoot's menu, 1 in PS2BBL's buttons.",
            SetupTexts.Close(0, [("Free HDBoot's menu", 1), ("PS2BBL's buttons", 1)]).Body);

        var close = SetupTexts.Close(3, [("Free HDBoot's menu", 1)]);
        Assert.Equal(
            ("Close Loadout?", "Changes you haven't saved on PS2 Setup are dropped: 3 in OPL's settings, 1 in Free HDBoot's menu.", "_Close", "Cancel", false, false),
            (close.Title, close.Body, close.Confirm, close.Cancel, close.Warn, close.CancelIsDefault));

        // A tab or a menu with no change is left out.
        Assert.Equal(
            "Changes you haven't saved are dropped: 2 in PS2BBL's buttons.",
            SetupTexts.ReadAgain(0, [("Free HDBoot's menu", 0), ("PS2BBL's buttons", 2)]).Body);
        Assert.Throws<InvalidOperationException>(() => SetupTexts.Close(0, []));
    }

    [Fact]
    public void TheRestoreAfterASaveCutShortSaysHowItGoes()
    {
        var card = CutShortOf("mc0:/OPL/conf_opl.cfg", "OPL's settings on memory card 1", plural: true, "Restore memory card 1's settings…");
        var stick = CutShortOf("mass0:/conf_opl.cfg", "OPL's settings on the USB stick", plural: true, "Restore the USB stick's settings…");
        var disk = CutShortOf(FreeHdBootCnf, "Free HDBoot's menu on the hard disk", plural: false, "Restore Free HDBoot's menu…");
        var buttons = CutShortOf("mc0:/SYS-CONF/PS2BBL.INI", "PS2BBL's buttons on memory card 1", plural: true, "Restore PS2BBL's buttons…");

        // While it runs, as O11 and L10 say a save's.
        Assert.Equal(
            ("Restoring OPL's settings on memory card 1", "To conf_opl.cfg on memory card 1. Leave the card in the PS2, and the PS2 on, until it's done."),
            SetupTexts.RestoringCutShort(card));
        Assert.Equal(
            ("Restoring OPL's settings on the USB stick", "To conf_opl.cfg on the USB stick. Leave the USB stick in the PS2, and the PS2 on, until it's done."),
            SetupTexts.RestoringCutShort(stick));
        Assert.Equal(("Restoring Free HDBoot's menu on the hard disk", "To FREEHDB.CNF on the hard disk."), SetupTexts.RestoringCutShort(disk));

        // Done: O18 for OPL's settings, L14 for a menu the read shows, else the find's own words.
        var menus = StartupMenus.Of(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FreeHdBoot));
        var none = new StartupMenuSet([], null, null);
        var over = Result(SaveOutcome.Saved) with { Path = null, Written = [card.Ps2Path], Replaced = [card.Ps2Path] };
        Assert.Equal(OplTexts.Restored(over), SetupTexts.CutShortRestored(card, none, over));
        Assert.Equal(
            ("OPL's previous settings are restored", "OPL uses it the next time it starts. The one it replaced is kept, on the PS2 and on this PC."),
            SetupTexts.CutShortRestored(card, none, over));

        // The file was missing, as when the card came out before the new one was in place: nothing was replaced.
        var made = over with { Replaced = [] };
        Assert.Equal(("OPL's previous settings are restored", "OPL uses it the next time it starts."), SetupTexts.CutShortRestored(card, none, made));
        Assert.Equal(("Free HDBoot's previous menu is restored", "You'll see it the next time the PS2 starts."), SetupTexts.CutShortRestored(disk, menus, over));
        Assert.Equal(("Free HDBoot's menu on the hard disk is restored", "You'll see it the next time the PS2 starts."), SetupTexts.CutShortRestored(disk, none, made));
        Assert.Equal(("PS2BBL's buttons on memory card 1 are restored", "PS2BBL uses them the next time the PS2 starts."), SetupTexts.CutShortRestored(buttons, none, over));

        // Not done: nothing changed, or the connection was lost, said of the find's file.
        Assert.Equal(
            ("Memory card 1 isn't in the PS2", "Nothing changed. Put it back, then choose Restore memory card 1's settings… again."),
            SetupTexts.CutShortNotRestored(card, Result(SaveOutcome.PlaceGone)));
        Assert.Equal(
            ("Loadout Bay can't reach the PS2's hard disk", "Nothing changed. Connect again, then choose Restore Free HDBoot's menu… again."),
            SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.PlaceGone)));
        Assert.Equal(("There isn't room on memory card 1", "OPL's settings need 2 KB on memory card 1. Free some room — delete a save you don't need in the PS2's memory card browser — then choose Restore memory card 1's settings… again. Nothing changed."), SetupTexts.CutShortNotRestored(card, Result(SaveOutcome.NoRoom)));
        Assert.Equal(("There isn't room on the hard disk", "Free HDBoot's menu needs 2 KB on the hard disk. Free some room there, then choose Restore Free HDBoot's menu… again. Nothing changed."), SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.NoRoom)));
        Assert.Equal(
            (SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.Failed)).Headline, "Loadout Bay keeps track of up to 512 files that start-up menus start, and this would pass it. Remove an item you don't use from another start-up menu and save it, then choose Restore Free HDBoot's menu… again. Nothing changed."),
            SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.Refused, SetupSaver.TooManyFiles)));
        Assert.Equal(
            (SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.Failed)).Headline, "Loadout couldn't read the settings your PS2 starts with now, so it leaves them as they are. Nothing changed."),
            SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.Refused, SetupSaver.CantCount)));
        Assert.Equal(
            (SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.Failed)).Headline, "Loadout Bay reads a start-up menu of up to 32 KB, and this one would be longer. Nothing changed."),
            SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.Refused, SetupSaver.TooLong)));

        // The card's OPL folder listed without OPL's icon, which the restore puts in first: its room counts (icon.sys 1 KB,
        // opl.icn 22 KB, and 1 KB for the entries they and the file add to the folder), and once part of it is written
        // nothing says "Nothing changed.".
        var listed = Snapshot(new SetupFile("mc0:/OPL/conf_opl.cfg", null, HasBak: true, HasPart: false, Error: null)) with
        {
            Listings = new Dictionary<string, IReadOnlyList<Loadout.Bay.BayPathEntry>?>(StringComparer.OrdinalIgnoreCase)
            {
                ["mc0:/OPL"] = [new Loadout.Bay.BayPathEntry("conf_opl.cfg.bak", false, 20, null)],
            },
        };
        Assert.Equal(("There isn't room on memory card 1", "OPL's settings need 26 KB on memory card 1. Free some room — delete a save you don't need in the PS2's memory card browser — then choose Restore memory card 1's settings… again. Nothing changed."), SetupTexts.CutShortNotRestored(card, Result(SaveOutcome.NoRoom), listed));
        var iconSys = Result(SaveOutcome.NoRoom) with { Prepared = ["mc0:/OPL/opl.icn"] };
        Assert.Equal(("There isn't room on memory card 1", "OPL's settings need 4 KB on memory card 1. Free some room — delete a save you don't need in the PS2's memory card browser — then choose Restore memory card 1's settings… again. Only part of OPL's icon is added on memory card 1."), SetupTexts.CutShortNotRestored(card, iconSys, listed));
        Assert.Equal(
            ("Memory card 1 isn't in the PS2", "Only part of OPL's icon is added on memory card 1. Put it back, then choose Restore memory card 1's settings… again."),
            SetupTexts.CutShortNotRestored(card, iconSys with { Outcome = SaveOutcome.PlaceGone }, listed));

        // A folder that held icon.sys already: once opl.icn is added, the icon is whole.
        var withIconSys = listed with
        {
            Listings = new Dictionary<string, IReadOnlyList<Loadout.Bay.BayPathEntry>?>(StringComparer.OrdinalIgnoreCase)
            {
                ["mc0:/OPL"] = [new Loadout.Bay.BayPathEntry("conf_opl.cfg.bak", false, 20, null), new Loadout.Bay.BayPathEntry("icon.sys", false, 964, null)],
            },
        };
        Assert.Equal(
            ("Memory card 1 isn't in the PS2", "Only the rest of OPL's icon is added on memory card 1. Put it back, then choose Restore memory card 1's settings… again."),
            SetupTexts.CutShortNotRestored(card, iconSys with { Outcome = SaveOutcome.PlaceGone }, withIconSys));

        // The check before the restore refused it: the room it counted, Loadout Bay's commits included.
        Assert.Equal(
            ("There isn't room on memory card 1", "OPL's settings need 45 KB on memory card 1. Free some room — delete a save you don't need in the PS2's memory card browser — then choose Restore memory card 1's settings… again. Nothing changed."),
            SetupTexts.CutShortNotRestored(card, Result(SaveOutcome.NoRoom) with { RoomNeeded = 45 * 1024 }, listed));
        Assert.Equal(OplTexts.Refused("Loadout Bay never changes this file"), SetupTexts.CutShortNotRestored(card, Result(SaveOutcome.Refused, "Loadout Bay never changes this file")));
        Assert.Equal(
            ("OPL's settings on memory card 1 may not be restored whole", "The connection was lost while Loadout Bay was restoring them. Connect again checks them."),
            SetupTexts.CutShortNotRestored(card, Result(SaveOutcome.ConnectionLost, "The connection to Loadout Bay was lost.")));
        Assert.Equal(
            ("Free HDBoot's menu on the hard disk may not be restored whole", "The connection was lost while Loadout Bay was restoring it. Connect again checks it."),
            SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.ConnectionLost, "The connection to Loadout Bay was lost.")));
        Assert.Equal(
            ("Free HDBoot's menu on the hard disk changed on the PS2", "Loadout read it again. Nothing was restored."),
            SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.ChangedOnPs2)));
        Assert.Equal(SetupTexts.CopyFailed("The disk is full."), SetupTexts.CutShortNotRestored(card, Result(SaveOutcome.CopyFailed, "The disk is full.")));
        Assert.Equal(
            ("OPL's settings on memory card 1 weren't restored", "Loadout Bay answered with an error."),
            SetupTexts.CutShortNotRestored(card, Result(SaveOutcome.Failed, "Loadout Bay answered with an error.")));
        Assert.Equal(
            ("Free HDBoot's menu on the hard disk wasn't restored", "Loadout Bay answered with an error."),
            SetupTexts.CutShortNotRestored(disk, Result(SaveOutcome.Failed, " Loadout Bay answered with an error. ")));

        // Cancel while it waited for Loadout Bay: nothing was sent.
        Assert.Equal(
            ("OPL's settings on memory card 1 weren't restored", "Cancelled while waiting for Loadout Bay. Nothing changed."),
            SetupTexts.CutShortNotRestored(card, SetupSaver.WaitStopped));
        Assert.Equal(
            ("Free HDBoot's menu on the hard disk wasn't restored", "Cancelled while waiting for Loadout Bay. Nothing changed."),
            SetupTexts.CutShortNotRestored(disk, SetupSaver.WaitStopped));
        Assert.Throws<ArgumentException>(() => SetupTexts.CutShortNotRestored(card, Result(SaveOutcome.Saved)));
    }

    [Fact]
    public void TheOtherLinesOfThePage()
    {
        // A save or a restore whose read afterwards failed: its news, and the time of the read the page shows.
        var readAt = new DateTimeOffset(new DateTime(2026, 11, 28, 10, 12, 0, DateTimeKind.Local));
        Assert.Equal(
            "OPL uses them the next time it starts. The page shows what Loadout read at 10:12; Connect again reads it fresh.",
            SetupTexts.NotReadAgain("OPL uses them the next time it starts.", readAt));
        Assert.Equal("The page shows what Loadout read at 10:12; Connect again reads it fresh.", SetupTexts.NotReadAgain(" ", readAt));

        // Put Loadout Bay on the hard disk… while the Apps page uses Loadout Bay.
        Assert.Equal(("Loadout Bay is busy", "The Apps page is using it. Try again when it's done."), SetupTexts.AppsBusy);

        // Closing Loadout while PS2 Setup writes to the PS2, in the close question's words.
        Assert.Equal(
            "PS2 Setup is writing to the PS2. If Loadout closes now, the next Connect checks what was written and offers to restore the previous version if needed.",
            SetupTexts.ClosingWhileSaving);
    }

    [Fact]
    public void TheFixRoundFivesPageWords()
    {
        // P11 drops work that has no backup: Cancel is its default.
        var again = SetupTexts.ReadAgain(1, []);
        Assert.True(again.CancelIsDefault);
        Assert.Equal("_Read again", again.Confirm);

        // P10 wears the green tick only for a start-up Loadout knows and an OPL with a settings file; else the plain circle.
        var known = Spec(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FreeHdBoot, Settings);
        bool Ok(SetupSnapshot snapshot) => SetupTexts.ReadIsOk(StartupMenus.Of(snapshot), OplFiles.Choose(snapshot, OplBuilds.Of(snapshot)), OplBuilds.Of(snapshot));
        Assert.True(Ok(known));
        Assert.False(Ok(Spec(SlimInfo)));
        Assert.False(Ok(Spec(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FreeHdBoot)));

        // A save once cut short found whole at the next Connect, said once.
        Assert.Null(SetupTexts.SavedWhole([]));
        Assert.Equal(
            ("OPL's settings on memory card 1 were saved whole", "The connection was lost after Loadout Bay had written them, so nothing needs restoring."),
            SetupTexts.SavedWhole(["OPL's settings on memory card 1"]));
        Assert.Equal(
            ("Free HDBoot's menu on the hard disk was saved whole", "The connection was lost after Loadout Bay had written it, so nothing needs restoring."),
            SetupTexts.SavedWhole(["Free HDBoot's menu on the hard disk"]));

        // A restore button that names its file's place, while the page shows two restores of different files.
        Assert.Equal("Restore previous settings (hard disk)…", SetupTexts.RestoreNamed("Restore previous settings…", DiskSettings));
        Assert.Equal("Restore previous menu (memory card 1)…", SetupTexts.RestoreNamed("Restore previous menu…", Card1Fmcb));
        Assert.Equal("Restore previous settings (USB stick)…", SetupTexts.RestoreNamed("Restore previous settings…", "mass0:/conf_opl.cfg"));
    }

    [Fact]
    public void TheMenusChangesAreWordedByTheirCount()
    {
        // Each menu with changes, as the Start-up menu tab gives them.
        Assert.Equal([("Free HDBoot's menu", 2), ("PS2BBL's buttons", 1)], SetupTexts.MenuChanges(3, [("Free HDBoot's menu", 2), ("PS2BBL's buttons", 1)]));

        // A tab that counts changes but names no menu with any: one menu, so the questions still ask.
        Assert.Equal([("the start-up menu", 2)], SetupTexts.MenuChanges(2, []));
        Assert.Equal([("the start-up menu", 2)], SetupTexts.MenuChanges(2, [("Free HDBoot's menu", 0)]));
        Assert.Equal(
            "2 changes in OPL's settings and 2 in the start-up menu aren't on the PS2 yet. They wait here until you save them.",
            SetupTexts.Leave(2, SetupTexts.MenuChanges(2, [])).Body);

        // No change counted: none to word, whatever the list says.
        Assert.Empty(SetupTexts.MenuChanges(0, []));
        Assert.Empty(SetupTexts.MenuChanges(0, [("Free HDBoot's menu", 1)]));
    }

    [Fact]
    public void PutBayIsOfferedOnlyWithNoWayAndAnOplPartition()
    {
        // No way yet, Loadout Bay not in OPL's Apps, OPL's partition there.
        Assert.True(SetupTexts.OffersPutBay(Snapshot(PlusOplInfo)));

        // Loadout Bay is in OPL's Apps already; there is no hard disk; a way may be real.
        Assert.False(SetupTexts.OffersPutBay(Snapshot(PlusOplInfo) with { Apps = [BayInApps()] }));
        Assert.False(SetupTexts.OffersPutBay(Snapshot(SlimInfo)));
        Assert.False(SetupTexts.OffersPutBay(Snapshot(LaunchersInfo("1", "fmcb|" + FreeHdBootCnf), FileOf(FreeHdBootCnf, MenuText("Loadout Bay|" + BayItem)))));

        Assert.Equal("Put Loadout Bay on the hard disk…", SetupTexts.PutBayButton(BayPlace.UsbStick));
        Assert.Equal("Put Loadout Bay on the hard disk…", SetupTexts.PutBayButton(BayPlace.MemoryCard));
        Assert.Equal("Put Loadout Bay in OPL's Apps tab…", SetupTexts.PutBayButton(BayPlace.HardDiskElsewhere));

        // The line is the Apps page's own words for where Loadout Bay runs.
        Assert.Equal(
            "Loadout Bay runs from the USB stick. Once it's on the hard disk, it starts from OPL's Apps tab without the stick, and Loadout keeps it up to date.",
            SetupTexts.PutBayLine(BayPlace.UsbStick));
        Assert.All(Enum.GetValues<BayPlace>(), place => Assert.Equal(AppsPage.BayRunsLine(place), SetupTexts.PutBayLine(place)));
    }
}
