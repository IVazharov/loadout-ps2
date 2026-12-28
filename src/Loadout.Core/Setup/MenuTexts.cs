using System.Globalization;
using Loadout.Apps;
using Loadout.Cards;

namespace Loadout.Setup;

/// <summary>
/// The words of PS2 Setup's Start-up menu tab around its dialogs and a save: the question Save asks,
/// the one before PS2BBL stops starting a launcher by itself, the dialogs' titles and note, and the
/// statuses L10 to L14 of the design, each a headline and a detail. PS2BBL's buttons speak in the plural.
/// </summary>
public static class MenuTexts
{
    private const string StayOn = " in the PS2, and the PS2 on, until it's done.";

    private const string Again = "You'll see it the next time the PS2 starts.";

    private const string Ps2bblAgain = "PS2BBL uses them the next time the PS2 starts.";

    private const string NothingChanged = "Nothing changed.";

    private const string RestoreButton = "Restore previous menu…";

    /// <summary>
    /// L6, a launcher's menu on a memory card with a FreeMcBoot multi-install, on the Start-up menu tab and the Apps
    /// page: "FreeMcBoot is set up on memory card 1 for several PS2 models, so Loadout doesn't change the start-up menu on it."
    /// <paramref name="card"/> is the card in a sentence, "memory card 1".
    /// </summary>
    public static string MultiInstallCard(string card) =>
        "FreeMcBoot is set up on " + card + " for several PS2 models, so Loadout doesn't change the start-up menu on it.";

    /// <summary>Warn, a version chosen while the page read the PS2 again (or was reading it): nothing was written.</summary>
    public static (string Headline, string Detail) NotRestoredMeanwhile { get; } =
        ("Nothing was restored", "Loadout read the PS2's setup again while you chose. Choose " + RestoreButton + " again.");

    /// <summary>Rename…'s title, naming the item: "Rename "Loadout Bay"".</summary>
    public static string RenameTitle(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return "Rename \"" + name + "\"";
    }

    /// <summary>Rename…'s muted line under its title: what the item starts, as STARTS says it, "Starts: Loadout Bay, on the hard disk".</summary>
    public static string RenameLine(string starts)
    {
        ArgumentNullException.ThrowIfNull(starts);
        return starts.Length == 0 ? string.Empty : "Starts: " + starts;
    }

    /// <summary>
    /// Remove's tooltip on a row it can take out, naming it: "Takes "wLaunchELF" out of this menu; Undo changes brings it
    /// back."; for PS2BBL's buttons, "Takes L2's entry away; Undo changes brings it back.".
    /// </summary>
    public static string RemoveTip(MenuRow row, bool buttons)
    {
        ArgumentNullException.ThrowIfNull(row);
        return (buttons ? "Takes " + row.Name + "'s entry away" : "Takes \"" + row.Name + "\" out of this menu") + "; Undo changes brings it back.";
    }

    /// <summary>Add item…'s note under the name box.</summary>
    public static string AddNote { get; } = "It goes at the end; Move up and Move down change its place.";

    /// <summary>
    /// PA7, Add item…'s and Add…'s refusal of a choice that would pass the files Loadout Bay's guard keeps track of
    /// (<see cref="MenuSession.GuardRefusal"/>), and what to do.
    /// </summary>
    public static string GuardFull { get; } = SetupSaver.TooManyFiles + " Remove an item you don't use first.";

    /// <summary>
    /// PA7 at Save: the save bar's warning while the items added would pass the files Loadout Bay's guard keeps track of
    /// (<see cref="MenuSession.BarLine"/>), and the detail of a Save refused so on the PS2 as it is then
    /// (<see cref="SetupSaver.TooManyFiles"/>, with "Nothing changed."). Removing an item that was in the menu doesn't help
    /// until the menu is saved without it, as the guard keeps its file till then.
    /// </summary>
    public static string GuardFullAtSave { get; } = SetupSaver.TooManyFiles + " Remove an item you added, or save without it first.";

    /// <summary>Add item…'s and Add…'s refusal of a choice that would make the menu's file longer than Loadout Bay reads (<see cref="SetupSaver.MaxMenuBytes"/>).</summary>
    public static string TooLongToAdd(bool buttons) => buttons
        ? "PS2BBL's file is too long for one more program. Take one you don't use off its button first."
        : "This menu is too long for one more item. Remove an item you don't use first.";

    /// <summary>
    /// The save bar's warning while the menu's file would be longer than Loadout Bay reads, as with an item's longer name, and the
    /// detail of a Save refused so (<see cref="SetupSaver.TooLong"/>, with "Nothing changed.").
    /// </summary>
    public static string TooLongAtSave(bool buttons) => buttons
        ? "PS2BBL's file would be longer than the 32 KB Loadout Bay reads. Take a program you don't use off its button."
        : "This menu would be longer than the 32 KB Loadout Bay reads. Remove an item you don't use, or shorten a name.";

    /// <summary>
    /// PA7 at a restore: the detail of a restore of a start-up menu's file refused for the files Loadout Bay's guard keeps
    /// track of on the PS2 as it is then (<see cref="SetupSaver.TooManyFiles"/>), Restore previous menu…'s or the restore
    /// after a save cut short, with what to do and the restore's <paramref name="button"/>: "… Remove an item you don't use
    /// from another start-up menu and save it, then choose Restore previous menu… again. Nothing changed.".
    /// </summary>
    internal static string GuardFullAtRestore(string button) =>
        SetupSaver.TooManyFiles + " Remove an item you don't use from another start-up menu and save it, then choose " + button + " again. " + NothingChanged;

    /// <summary>The note of Add item… and PS2BBL's Add… while "Another program on the PS2…" is chosen, whose button then reads "_Next…".</summary>
    public static string AnotherProgramNote { get; } = "Then type where it is on the PS2. A program on this PC goes onto the PS2 from Apps first.";

    /// <summary>The status headline when PS2BBL's Add… refuses the program chosen (<see cref="GuardFull"/> its detail).</summary>
    public static string NotAdded { get; } = "Loadout didn't add it";

    /// <summary>
    /// Add item…'s note for <paramref name="session"/>: <see cref="AddNote"/>, or where the new item goes above the items
    /// kept at the bottom (<see cref="MenuSession.StayLast"/>): "It goes above Free HDBoot Configurator, Restart System and
    /// Shutdown System, which stay at the bottom; Move up and Move down change its place."
    /// </summary>
    public static string AddNoteFor(MenuSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var last = session.StayLast;
        return last.Count switch
        {
            0 => AddNote,
            1 => "It goes above " + last[0] + ", which stays at the bottom; Move up and Move down change its place.",
            _ => "It goes above " + string.Join(", ", last.Take(last.Count - 1)) + " and " + last[^1] + ", which stay at the bottom; Move up and Move down change its place.",
        };
    }

    /// <summary>Add item…'s title, "Add an item to Free HDBoot's menu"; for PS2BBL's Add…, "Let PS2BBL start an app".</summary>
    public static string AddTitle(StartupMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return menu.IsButtons ? "Let PS2BBL start an app" : "Add an item to " + menu.Title;
    }

    /// <summary>The title of the question for the button of a program picked on the Files tab: "Let PS2BBL start wLaunchELF".</summary>
    public static string StartOnButton(string program) => "Let PS2BBL start " + program;

    /// <summary>Change button…'s title, "Change the button for wLaunchELF", with what the button starts (<see cref="MenuSession.ItemName"/>).</summary>
    public static string ChangeButtonTitle(string starts)
    {
        ArgumentNullException.ThrowIfNull(starts);
        return "Change the button for " + starts;
    }

    /// <summary>
    /// The question Save asks before <paramref name="session"/>'s files are written to <paramref name="menu"/>'s, a menu of
    /// the PS2 <paramref name="snapshot"/> holds: a Warn with Cancel the default, as this is a file the PS2 starts with,
    /// which its risk line says ("The PS2 shows this menu when it starts, so check the changes below."); the body by the
    /// files (one, or "Save writes both"), the card sentence for a file on a memory card, and one item per change
    /// (<see cref="MenuSession.ChangeItems"/>).
    /// </summary>
    /// <exception cref="ArgumentException">The session is another menu's.</exception>
    /// <exception cref="InvalidOperationException">The session has nothing to save.</exception>
    public static SetupQuestion Save(MenuSession session, StartupMenu menu, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.Equals(session.Menu.Id, menu.Id, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The session is another menu's.", nameof(session));
        }

        if (session.Changes == 0)
        {
            throw new InvalidOperationException(menu.Title + " has no change to save.");
        }

        var paths = menu.Paths;
        var what = menu.IsButtons ? "buttons" : "menu";
        var both = paths.Count > 1;
        string?[] sentences =
        [
            both
                ? menu.Launcher + " may read its " + what + " from " + Named(paths, "or") + ", so Loadout changes both alike."
                : menu.Launcher + " reads its " + what + " from " + Named(paths, "or") + ".",
            menu.IsButtons ? "Only its buttons change; its other settings stay as they are." : "Only its menu items change; its other settings stay as they are.",
            (both ? "The old files are kept" : "The old file is kept") + " on the PS2 and on this PC, so the previous " + what + " can be restored.",
            menu.IsButtons ? "PS2BBL starts these when the PS2 starts, so check the changes below." : "The PS2 shows this menu when it starts, so check the changes below.",
            CardSentence(paths),
        ];
        return new SetupQuestion(
            "Save " + menu.Title + "?", string.Join(" ", sentences.OfType<string>()), session.ChangeItems, "_Save menu", "Cancel", Warn: true, CancelIsDefault: true);
    }

    /// <summary>
    /// The question before Remove or Change button… takes away PS2BBL's No button entry that starts <paramref name="chained"/>
    /// ("FreeMcBoot", <see cref="MenuSession.ChainedAt"/>), which shows the menu seen at start-up: a Warn with Cancel the default.
    /// </summary>
    public static SetupQuestion StopAuto(string chained)
    {
        ArgumentNullException.ThrowIfNull(chained);
        return new SetupQuestion(
            "Stop PS2BBL starting " + chained + " by itself?",
            "When no button is held, PS2BBL starts " + chained + ", which shows the menu you see when the PS2 starts. After this, the PS2 shows that menu only from a button that starts " + chained + ".",
            [],
            "_Go on",
            "Cancel",
            Warn: true,
            CancelIsDefault: true);
    }

    /// <summary>
    /// L10, Busy: "Saving Free HDBoot's menu" / "To FREEHDB.CNF on the hard disk.", "To FREEMCB.CNF on the USB stick and on
    /// memory card 1.", with what to leave in the PS2 for a card or the stick.
    /// </summary>
    public static (string Headline, string Detail) Saving(StartupMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return ("Saving " + menu.Title, To(menu.Paths));
    }

    /// <summary>
    /// Busy while Restore previous menu… writes a version back, as L10 says a save's: "Restoring Free HDBoot's previous
    /// menu" / "To FREEHDB.CNF on the hard disk.", naming <paramref name="paths"/>, the version's files, with what to leave
    /// in the PS2 for a card or the stick.
    /// </summary>
    public static (string Headline, string Detail) Restoring(StartupMenu menu, IReadOnlyCollection<string> paths)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(paths);
        return ("Restoring " + Previous(menu), To([.. paths]));
    }

    /// <summary>
    /// The status when a save of <paramref name="files"/>, <paramref name="menu"/>'s, stopped (<paramref name="result"/>):
    /// L13's card cases (O13 by the place of the file it is about, O15 with the room the files not saved need there, O17),
    /// L12, O16 for the guard's reason, the save's own refusals on the PS2 as it is now (<see cref="SetupSaver.NoWayLeft"/>
    /// as itself, <see cref="SetupSaver.TooManyFiles"/> as <see cref="GuardFullAtSave"/>, a restore's as
    /// <see cref="GuardFullAtRestore"/>, <see cref="SetupSaver.TooLong"/> as <see cref="TooLongAtSave"/>, a restore's and
    /// <see cref="SetupSaver.CantCount"/> as themselves), the copy
    /// on this PC not kept, another failure with its message, or a Cancel while it waited for Loadout Bay's turn
    /// ("Cancelled while waiting for Loadout Bay. Nothing changed, and your changes are kept."; a restore's, "… Nothing
    /// changed."). When a file was saved before it
    /// stopped (<see cref="SaveResult.Written"/>, "Save writes both"), "Nothing changed." gives way to "Only FREEMCB.CNF on
    /// the USB stick is saved.".
    /// </summary>
    /// <exception cref="ArgumentException">The outcome is <see cref="SaveOutcome.Saved"/>.</exception>
    public static (string Headline, string Detail) NotSaved(SaveResult result, StartupMenu menu, IReadOnlyDictionary<string, byte[]?> files) =>
        Stopped(result, menu, files, restore: false);

    /// <summary>
    /// The status when Restore previous menu… didn't bring <paramref name="files"/>, the chosen version's, back
    /// (<paramref name="result"/>), as <see cref="NotSaved"/> words a save's, for a restore: "Choose Restore previous menu…
    /// again", "Free HDBoot's menu wasn't restored", "Only FREEMCB.CNF on the USB stick is restored.".
    /// </summary>
    /// <exception cref="ArgumentException">The outcome is <see cref="SaveOutcome.Saved"/>.</exception>
    public static (string Headline, string Detail) NotRestored(SaveResult result, StartupMenu menu, IReadOnlyDictionary<string, byte[]?> files) =>
        Stopped(result, menu, files, restore: true);

    /// <summary>
    /// Warn, a Save confirmed while the page read the PS2 again (or was reading it): nothing was written. With
    /// <paramref name="kept"/>, the menu's files didn't change and its changes stay over the new read
    /// (<see cref="OplTexts.NotSavedMeanwhile"/>); else the menu started again from the new read, as L12 says.
    /// </summary>
    public static (string Headline, string Detail) NotSavedMeanwhile(StartupMenu menu, bool kept)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return kept ? OplTexts.NotSavedMeanwhile : ChangedOnPs2(menu);
    }

    /// <summary>
    /// The page's line when Restore previous menu… finds no version to go back to: "No previous menu to restore" /
    /// "Loadout found no earlier version of Free HDBoot's menu on the PS2 or on this PC."; PS2BBL's buttons in the plural.
    /// </summary>
    public static (string Headline, string Detail) NoVersions(StartupMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return (menu.IsButtons ? "No previous buttons to restore" : "No previous menu to restore",
            "Loadout found no earlier version of " + menu.Title + " on the PS2 or on this PC.");
    }

    /// <summary>The status when the versions Restore previous menu… offers couldn't be read: Error, with the failure's message.</summary>
    public static (string Headline, string Detail) VersionsFailed(StartupMenu menu, string message)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(message);
        return ("Loadout couldn't read " + Previous(menu), message.Trim());
    }

    /// <summary>L11, Ok: "Free HDBoot's menu is saved" / "You'll see it the next time the PS2 starts. The old file is kept on the PS2 and on this PC."</summary>
    public static (string Headline, string Detail) Saved(StartupMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        var kept = menu.Paths.Count > 1 ? "The old files are kept on the PS2 and on this PC." : "The old file is kept on the PS2 and on this PC.";
        return menu.IsButtons ? (menu.Title + " are saved", Ps2bblAgain + " " + kept) : (menu.Title + " is saved", Again + " " + kept);
    }

    /// <summary>L12, Warn: the file changed on the PS2 since the read, so nothing was saved; Loadout read it again.</summary>
    public static (string Headline, string Detail) ChangedOnPs2(StartupMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return (menu.Title + " changed on the PS2", "Loadout read " + (menu.IsButtons ? "them" : "it") + " again. Nothing was saved; make your changes again.");
    }

    /// <summary>L13 as O13, Error: the memory card (or the USB stick) <paramref name="path"/> is on isn't in the PS2 any more.</summary>
    public static (string Headline, string Detail) CardOut(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return OplTexts.CardOut(OplFiles.PlaceOf(path));
    }

    /// <summary>L13 as O15, Error: no room where <paramref name="path"/> goes for the <paramref name="bytes"/> the save needs, in whole KB.</summary>
    public static (string Headline, string Detail) NoRoom(StartupMenu menu, string path, long bytes)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(path);
        var kilobytes = Math.Max(1, (bytes + 1023) / 1024).ToString(CultureInfo.InvariantCulture);
        return ("There isn't room " + LauncherConfigs.Place(path), menu.Title + (menu.IsButtons ? " need " : " needs ") + kilobytes + " KB there. Nothing changed.");
    }

    /// <summary>L13 as O17, Error: the connection was lost while Loadout Bay was saving.</summary>
    public static (string Headline, string Detail) ConnectionLost(StartupMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        return menu.IsButtons
            ? (menu.Title + " may not be saved whole", "The connection was lost while Loadout Bay was saving them. Connect again checks them and offers to restore the previous ones if needed.")
            : (menu.Title + " may not be saved whole", "The connection was lost while Loadout Bay was saving it. Connect again checks it and offers to restore the previous one if needed.");
    }

    /// <summary>
    /// L14, Ok: "Free HDBoot's previous menu is restored" / with the version chosen (<paramref name="version"/>),
    /// "FREEHDB.CNF on the hard disk is back to how it was on 28 Nov 2026 at 10:12 (the copy on this PC)."
    /// (<see cref="OplTexts.Back"/>),
    /// then "You'll see it the next time the PS2 starts."
    /// </summary>
    public static (string Headline, string Detail) Restored(StartupMenu menu, RestoreVersion? version = null)
    {
        ArgumentNullException.ThrowIfNull(menu);
        var back = version is null ? string.Empty : OplTexts.Back(version) + " ";
        return menu.IsButtons ? (Previous(menu) + " are restored", back + Ps2bblAgain) : (Previous(menu) + " is restored", back + Again);
    }

    // "Free HDBoot's previous menu", "PS2BBL's previous buttons".
    private static string Previous(StartupMenu menu) => menu.Launcher + (menu.IsButtons ? "'s previous buttons" : "'s previous menu");

    // "To FREEHDB.CNF on the hard disk.", "To FREEMCB.CNF on the USB stick and on memory card 1. Leave the card and the USB
    // stick in the PS2, and the PS2 on, until it's done."
    private static string To(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            return string.Empty;
        }

        var cards = Cards(paths).Count;
        var stick = paths.Any(path => OplFiles.PlaceOf(path) == OplPlace.Stick);
        var leave = (cards, stick) switch
        {
            (0, false) => null,
            (0, true) => "the USB stick",
            (1, false) => "the card",
            (1, true) => "the card and the USB stick",
            (_, false) => "the cards",
            _ => "the cards and the USB stick",
        };
        return "To " + Named(paths, "and") + "." + (leave is null ? string.Empty : " Leave " + leave + StayOn);
    }

    // Why a save or a restore of a menu stopped, by its outcome (see NotSaved).
    private static (string Headline, string Detail) Stopped(SaveResult result, StartupMenu menu, IReadOnlyDictionary<string, byte[]?> files, bool restore)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(files);
        var them = menu.IsButtons ? "them" : "it";
        var not = menu.Title + (menu.IsButtons ? " weren't " : " wasn't ") + (restore ? "restored" : "saved");
        var path = result.Path ?? (menu.Paths.Count > 0 ? menu.Paths[0] : string.Empty);
        var place = OplFiles.PlaceOf(path);

        // The room the files not written yet need where the save stopped: one already written needs none any more.
        var room = files
            .Where(file => file.Value is not null && OplFiles.PlaceOf(file.Key) == place && !result.Written.Contains(file.Key, StringComparer.OrdinalIgnoreCase))
            .Sum(file => OplFiles.Clusters(file.Value!.Length));
        (string Headline, string Detail) status = result.Outcome switch
        {
            SaveOutcome.PlaceGone when restore => (CardOut(path).Headline,
                (place == OplPlace.HardDisk ? "Nothing changed. Connect again, then choose " : "Nothing changed. Put it back and choose ") + RestoreButton + " again."),
            SaveOutcome.PlaceGone => CardOut(path),
            SaveOutcome.NoRoom => NoRoom(menu, path, room),
            SaveOutcome.Refused when string.Equals(result.Detail, SetupSaver.NoWayLeft, StringComparison.Ordinal) => (not, SetupSaver.NoWayLeft + " " + NothingChanged),
            SaveOutcome.Refused when string.Equals(result.Detail, SetupSaver.TooManyFiles, StringComparison.Ordinal) =>
                (not, restore ? GuardFullAtRestore(RestoreButton) : GuardFullAtSave + " " + NothingChanged),
            SaveOutcome.Refused when string.Equals(result.Detail, SetupSaver.TooLong, StringComparison.Ordinal) =>
                (not, (restore ? SetupSaver.TooLong : TooLongAtSave(menu.IsButtons)) + " " + NothingChanged),
            SaveOutcome.Refused when string.Equals(result.Detail, SetupSaver.CantCount, StringComparison.Ordinal) => (not, SetupSaver.CantCount + " " + NothingChanged),
            SaveOutcome.Refused => OplTexts.Refused(result.Detail),
            SaveOutcome.ConnectionLost when restore => (menu.Title + " may not be restored whole",
                "The connection was lost while Loadout Bay was restoring " + them + ". Connect again checks " + them + "."),
            SaveOutcome.ConnectionLost => ConnectionLost(menu),
            SaveOutcome.ChangedOnPs2 when restore => ChangedOnPs2(menu) with { Detail = "Loadout read " + them + " again. Nothing was restored." },
            SaveOutcome.ChangedOnPs2 => ChangedOnPs2(menu),
            SaveOutcome.CopyFailed => SetupTexts.CopyFailed(result.Detail),
            SaveOutcome.Failed => (not, result.Detail.Trim()),
            SaveOutcome.OtherPs2 => SetupTexts.OtherPs2(result),
            SaveOutcome.Cancelled when restore => (not, Loadout.Bay.BayTurn.Cancelled + " " + NothingChanged),
            SaveOutcome.Cancelled => (not, Loadout.Bay.BayTurn.Cancelled + " " + OplTexts.KeptOnCancel),
            _ => throw new ArgumentException(menu.Title + (restore ? " was restored." : " was saved."), nameof(result)),
        };
        if (result.Written.Count == 0)
        {
            return status;
        }

        // A file written before the stop: not "Nothing changed." but which one is.
        var written = result.Written.Select(file => LauncherConfigs.FileName(file) + " " + LauncherConfigs.Place(file)).ToList();
        var only = "Only " + (written.Count == 1 ? written[0] : string.Join(", ", written.Take(written.Count - 1)) + " and " + written[^1])
            + (written.Count == 1 ? " is " : " are ") + (restore ? "restored." : "saved.");
        return status with { Detail = status.Detail.Replace(NothingChanged, only, StringComparison.Ordinal) };
    }

    /// <summary>The places of these files, each in words, joined by "or" or "and": "on memory card 1", "on the USB stick or on memory card 1".</summary>
    internal static string Places(IReadOnlyList<string> paths, string conjunction) =>
        string.Join(" " + conjunction + " ", paths.Select(LauncherConfigs.Place).Distinct(StringComparer.Ordinal));

    // The files by name and place: "FREEHDB.CNF on the hard disk", "FREEMCB.CNF on the USB stick and on memory card 1",
    // "CONFIG.INI and PS2BBL.INI on memory card 2"; Restore's question names them so too.
    internal static string Named(IReadOnlyList<string> paths, string conjunction)
    {
        var names = paths.Select(LauncherConfigs.FileName).Distinct(StringComparer.Ordinal).ToList();
        var places = paths.Select(LauncherConfigs.Place).Distinct(StringComparer.Ordinal).ToList();
        var join = " " + conjunction + " ";
        return names.Count == 1 ? names[0] + " " + Places(paths, conjunction)
            : places.Count == 1 ? string.Join(join, names) + " " + places[0]
            : string.Join(join, paths.Select(path => LauncherConfigs.FileName(path) + " " + LauncherConfigs.Place(path)));
    }

    /// <summary>the design's card sentence, for the memory cards these files are on (Restore's question too); null for none.</summary>
    internal static string? CardSentence(IReadOnlyList<string> paths)
    {
        var cards = Cards(paths);
        return cards.Count switch
        {
            0 => null,
            1 => "Loadout Bay writes " + cards[0] + ". Leave the card" + StayOn,
            _ => "Loadout Bay writes memory card 1 and memory card 2. Leave the cards" + StayOn,
        };
    }

    // The memory cards these files are on, in their order: "memory card 1", "memory card 2".
    private static List<string> Cards(IReadOnlyList<string> paths) =>
        [.. paths.Select(OplFiles.PlaceOf)
            .Where(place => place is OplPlace.Card1 or OplPlace.Card2)
            .Distinct()
            .Order()
            .Select(place => place == OplPlace.Card1 ? "memory card 1" : "memory card 2")];
}
