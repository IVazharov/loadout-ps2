using Loadout.Apps;
using Loadout.Bay;

namespace Loadout.Setup;

/// <summary>An empty state's card on PS2 Setup: its headline, its detail and its buttons' labels, in their order.</summary>
public sealed record SetupCard(string Headline, string Detail, IReadOnlyList<string> Buttons);

/// <summary>
/// The words of the PS2 Setup page itself: its
/// statuses, each a headline and a detail, its empty-state cards, the summary beside its title, the questions before
/// unsaved changes are dropped or left, and the "Put Loadout Bay on the hard disk…" line under its status.
/// </summary>
public static class SetupTexts
{
    /// <summary>The link another page's status gives beside a save cut short (P12), to PS2 Setup.</summary>
    public const string CutShortLink = "Open PS2 Setup";

    /// <summary>The link P4's status gives, to the PS2's address in Settings.</summary>
    public const string SettingsLink = "Open Settings";

    /// <summary>What PS2 Setup has: its card before Connect, and its tooltip in the menu on the left.</summary>
    public const string WhatFor = "OPL's settings, the PS2's start-up menu, your saves and memory cards, and the PS2's files.";

    private const string StayOn = " in the PS2, and the PS2 on, until it's done.";

    /// <summary>
    /// P6, Warn: the read was cancelled: "Connect again reads the PS2's setup.", or while an earlier read is still shown
    /// (<paramref name="readAt"/>, its time), "The page shows what Loadout read at 10:12; Connect again reads it fresh."
    /// </summary>
    public static (string Headline, string Detail) Cancelled(DateTimeOffset? readAt) =>
        ("Reading cancelled", readAt is { } at ? Stale(at) : "Connect again reads the PS2's setup.");

    /// <summary>
    /// What a read of <paramref name="other"/>, another PS2 than the one the tabs' changes were made for, says of them, under that one's headline:
    /// they are gone. Where that PS2 was at another address (<paramref name="madeAt"/>) than <paramref name="host"/>, also how to make them again.
    /// </summary>
    public static string ChangesForAnotherPs2(OtherPs2Exception other, string madeAt, string host)
    {
        ArgumentNullException.ThrowIfNull(other);
        ArgumentNullException.ThrowIfNull(madeAt);
        ArgumentNullException.ThrowIfNull(host);
        return "Your changes " + (other.Told ? "were" : "may have been") + " for another PS2, so they weren't kept."
            + (madeAt.Trim().Length == 0 || madeAt.Trim().Equals(host.Trim(), StringComparison.OrdinalIgnoreCase) ? string.Empty
                : " To make them again, set that PS2's address, " + madeAt.Trim() + ", in Settings, then Connect.");
    }

    /// <summary>"The page shows what Loadout read at 10:12; Connect again reads it fresh.", at this PC's time.</summary>
    public static string Stale(DateTimeOffset readAt) => ShownFrom(readAt) + "; Connect again reads it fresh.";

    private static string ShownFrom(DateTimeOffset readAt) =>
        "The page shows what Loadout read at " + readAt.ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>P8, Warn: Loadout Bay installs a game.</summary>
    public static (string Headline, string Detail) Installing { get; } = ("Loadout Bay is installing a game", "The PS2's setup and its memory cards can change once it's done.");

    /// <summary>A Cancel while a Restore… waited to read the versions, before any was chosen.</summary>
    public static (string Headline, string Detail) NothingRestored { get; } = ("Nothing was restored", Loadout.Bay.BayTurn.Cancelled);

    /// <summary>P9, Warn: Installed Games reads from Loadout Bay.</summary>
    public static (string Headline, string Detail) Busy { get; } = ("Loadout Bay is busy", "Installed Games is reading from it. Try again when it's done.");

    /// <summary>P1 and P2, Idle: not connected, with the PS2's address set in Settings or not, which the status alone says.</summary>
    public static (string Headline, string Detail) NotConnected(bool hasAddress) => ("Not connected", Loadout.Bay.BaySearch.Start(hasAddress));

    /// <summary>P1 and P2's card, with Connect and Find the PS2: what the page is for, once (the status says what to do).</summary>
    public static SetupCard NotConnectedCard() => new("Connect to see the PS2's setup", WhatFor, ["Connect", Loadout.Bay.BaySearch.Button]);

    /// <summary>
    /// The card, on every tab, while a game installs on the PS2 and nothing of it is read yet: Loadout Bay serves one connection at a time, so there
    /// is nothing to press.
    /// </summary>
    public static SetupCard InstallingCard { get; } = new(PageWaits, "Its settings, memory cards and files can be shown once it's done.", []);

    /// <summary>The headline of the card of a page that has read nothing of the PS2 while a game installs on it.</summary>
    public const string PageWaits = "The PS2 is installing a game";

    /// <summary>The status beside that card, on PS2 Setup and Apps: never that the PS2 isn't connected.</summary>
    public static (string Headline, string Detail) Waiting { get; } = (WaitingHeadline, "The menu on the left shows how far it has got.");

    /// <summary><see cref="Waiting"/>'s headline.</summary>
    public const string WaitingHeadline = "Waiting for the install";

    /// <summary>P3, Busy: the read through Loadout Bay at <paramref name="host"/>.</summary>
    public static (string Headline, string Detail) Reading(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return ("Reading the PS2's setup", "Loadout Bay at " + host + ".");
    }

    /// <summary>
    /// P4, Error: nothing answered at the address, in the words of every page (<see cref="Loadout.Bay.BaySearch.NoAnswerCheckAddress"/>), and
    /// when an earlier read is still shown (<paramref name="readAt"/>, its time), that it is; the status links to Settings' PS2 address
    /// (<see cref="SettingsLink"/>), beside which there is no room to say that Connect reads it again.
    /// </summary>
    public static (string Headline, string Detail) CantReach(string host, DateTimeOffset? readAt = null) =>
        (Loadout.Bay.BaySearch.CantReach, Loadout.Bay.BaySearch.NoAnswerCheckAddress(host) + (readAt is { } at ? " " + ShownFrom(at) + "." : string.Empty));

    /// <summary>
    /// Error: Loadout Bay stopped answering since the read the page shows (<paramref name="readAt"/>, its time), as a tab's own read found, so
    /// the page no longer says how the PS2 starts as if it were there.
    /// </summary>
    public static (string Headline, string Detail) Lost(DateTimeOffset? readAt) => ("The connection to Loadout Bay was lost", readAt is { } at ? Stale(at) : "Connect again to see what's there.");

    /// <summary>
    /// Whether a tab's news say that the PS2 can't be reached, which a Connect that goes well, on whichever page, ends: a headline that the connection was
    /// lost ("The copy stopped: the connection to …" too, as the Files tab then lists what is there) or that Loadout Bay doesn't answer; that it didn't
    /// start again after a change of OPL's partition; or, as the whole reason, what a Connect says that reached nobody, so that what was asked for never
    /// began. Not where that is only why a job stopped, under what became of it.
    /// </summary>
    public static bool SaysLost(string headline, string detail)
    {
        ArgumentNullException.ThrowIfNull(headline);
        ArgumentNullException.ThrowIfNull(detail);
        return new[] { "onnection to Loadout Bay was lost", "onnection to the PS2 was lost", Loadout.Bay.BaySearch.DoesntAnswer }.Any(lost => headline.Contains(lost, StringComparison.Ordinal))
            || detail.Contains(Loadout.Files.FilesTexts.BayDidntStart, StringComparison.Ordinal) || Loadout.Bay.BaySearch.IsNoAnswer(detail);
    }

    /// <summary>P5, Error: the read failed, with <see cref="Stale"/> when an earlier read is still shown (<paramref name="readAt"/>, its time).</summary>
    public static (string Headline, string Detail) ReadFailed(string message, DateTimeOffset? readAt)
    {
        ArgumentNullException.ThrowIfNull(message);
        return ("Couldn't read the PS2's setup", Before(message.Trim(), readAt));
    }

    /// <summary>The same for a failure of Loadout Bay's; one that took the connection and didn't answer has the headline and the words of every page.</summary>
    public static (string Headline, string Detail) ReadFailed(Loadout.Bay.LoadoutBayException failure, DateTimeOffset? readAt)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return failure.OnButSilent ? (Loadout.Bay.BaySearch.DoesntAnswer, failure.Message + (readAt is { } at ? " " + ShownFrom(at) + "." : string.Empty)) : ReadFailed(failure.Message, readAt);
    }

    /// <summary>P7, Warn: a Loadout Bay too old for PS2 Setup (<see cref="SetupReader.TooOld"/>), and the one this Loadout sends.</summary>
    public static (string Headline, string Detail) TooOld(string theirVersion, string ourVersion)
    {
        ArgumentNullException.ThrowIfNull(theirVersion);
        ArgumentNullException.ThrowIfNull(ourVersion);
        return ("Loadout Bay " + theirVersion + " can't read the PS2's setup", "This Loadout changes it with Loadout Bay " + ourVersion + ".");
    }

    /// <summary>
    /// Busy while P7's Update Loadout Bay runs and the page reads the PS2 after it, the page's one busy place: "Updating
    /// Loadout Bay" / the card's own words, which say where it writes.
    /// </summary>
    public static (string Headline, string Detail) Updating(string ourVersion, string theirVersion)
    {
        ArgumentNullException.ThrowIfNull(ourVersion);
        ArgumentNullException.ThrowIfNull(theirVersion);
        return ("Updating Loadout Bay", TooOldCard(ourVersion, theirVersion).Detail);
    }

    /// <summary>The status when Update Loadout Bay failed: Error, "Loadout couldn't update Loadout Bay", with the failure's message.</summary>
    public static (string Headline, string Detail) UpdateFailed(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return ("Loadout couldn't update Loadout Bay", message.Trim());
    }

    /// <summary>The Logs line when Update Loadout Bay failed: "PS2 Setup couldn't update Loadout Bay: " and the failure's message.</summary>
    public static string UpdateFailedLog(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return "PS2 Setup couldn't update Loadout Bay: " + message.Trim();
    }

    /// <summary>
    /// P7's card, with Update Loadout Bay, saying where it writes: "Loadout sends Loadout Bay 0.12.0 to the PS2 in place of
    /// 0.11.2, where it was started from, and keeps the old file. Then it reads the PS2's setup."
    /// </summary>
    public static SetupCard TooOldCard(string ourVersion, string theirVersion)
    {
        ArgumentNullException.ThrowIfNull(ourVersion);
        ArgumentNullException.ThrowIfNull(theirVersion);
        return new(
            "Update Loadout Bay to change the PS2's setup",
            "Loadout sends Loadout Bay " + ourVersion + " to the PS2 in place of " + theirVersion + ", where it was started from, and keeps the old file. Then it reads the PS2's setup.",
            ["Update Loadout Bay"]);
    }

    /// <summary>
    /// True when P10's read status may wear the green tick (Ok): Loadout knows how the PS2 starts, and an OPL there reads
    /// a settings file; false while it doesn't know, with no OPL, or with no settings file yet, which take the plain
    /// circle (Idle).
    /// </summary>
    public static bool ReadIsOk(StartupMenuSet menus, OplChoice choice, OplBuilds builds)
    {
        ArgumentNullException.ThrowIfNull(menus);
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(builds);
        return menus.Menus.Count > 0 && builds.Any && choice.Path is not null;
    }

    /// <summary>
    /// P10, Ok: how the PS2 starts, by its start-up menus (the launcher of the one shown at start-up when Loadout can tell,
    /// PS2BBL when that is a launcher PS2BBL starts, else each launcher with "or", <see cref="StartupMenus.LaunchersLine"/>),
    /// and Loadout Bay's version, with which OPL reads its settings from where, or that it has no settings
    /// file yet.
    /// </summary>
    public static (string Headline, string Detail) Read(StartupMenuSet menus, OplChoice choice, OplBuilds builds, SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(menus);
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(builds);
        ArgumentNullException.ThrowIfNull(snapshot);
        var shown = menus.Menus.FirstOrDefault(menu => menu.ShownAtStartup);
        var headline = menus.Menus.Count == 0 ? "Loadout doesn't know how this PS2 starts"
            : "The PS2 starts with " + (shown is { IsChained: true } ? "PS2BBL" : shown?.Launcher ?? StartupMenus.LaunchersLine(menus));

        var detail = Library.GamesTexts.Bay(snapshot.BayVersion);
        if (builds.Any)
        {
            var opl = builds.Summary.Length > 0 ? builds.Summary : "OPL";
            var several = opl.Contains(" + ", StringComparison.Ordinal);
            detail += " · " + opl + (choice.Path is { } path
                ? (several ? " read their settings " : " reads its settings ") + From(path)
                : several ? " have no settings file yet" : " has no settings file yet");
        }

        return (headline, detail);
    }

    /// <summary>
    /// The summary beside the page's title: the launchers whose menus were found, in the menus' order, joined with " + ",
    /// then the known OPLs: "Free HDBoot · OPL 1.2 beta", "FreeMcBoot + Free HDBoot · OPL 1.1 + 1.2 beta". A part that
    /// isn't known is left out. The view shows it in upper case.
    /// </summary>
    public static string Summary(StartupMenuSet menus, OplBuilds builds)
    {
        ArgumentNullException.ThrowIfNull(menus);
        ArgumentNullException.ThrowIfNull(builds);
        string[] parts = [string.Join(" + ", Launchers(menus)), builds.Summary];
        return string.Join(" · ", parts.Where(part => part.Length > 0));
    }

    /// <summary>P12 on another page that connected: Warn, the find's headline and detail, with <see cref="CutShortLink"/>.</summary>
    public static (string Headline, string Detail) CutShortElsewhere(CutShortFind find)
    {
        ArgumentNullException.ThrowIfNull(find);
        return (find.Headline, find.Detail);
    }

    /// <summary>
    /// Busy while P12's Restore writes back the file from before a save cut short, as O11 and L10 say a save's: "Restoring
    /// OPL's settings on memory card 1" / "To conf_opl.cfg on memory card 1. Leave the card in the PS2, and the PS2 on,
    /// until it's done."
    /// </summary>
    public static (string Headline, string Detail) RestoringCutShort(CutShortFind find)
    {
        ArgumentNullException.ThrowIfNull(find);
        var leave = OplFiles.PlaceOf(find.Ps2Path) switch
        {
            OplPlace.Card1 or OplPlace.Card2 => " Leave the card" + StayOn,
            OplPlace.Stick => " Leave the USB stick" + StayOn,
            _ => string.Empty,
        };
        return ("Restoring " + find.What, "To " + LauncherConfigs.FileName(find.Ps2Path) + " " + LauncherConfigs.Place(find.Ps2Path) + "." + leave);
    }

    /// <summary>
    /// Ok once P12's Restore wrote the file back (<paramref name="result"/>): O18 for OPL's settings, saying the file it
    /// replaced is kept only when there was one, L14 for a menu <paramref name="menus"/> (the read after it) shows, else the
    /// find's own words, "Free HDBoot's menu on the hard disk is restored".
    /// </summary>
    public static (string Headline, string Detail) CutShortRestored(CutShortFind find, StartupMenuSet menus, SaveResult result)
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(menus);
        ArgumentNullException.ThrowIfNull(result);
        if (IsOplFile(find.Ps2Path))
        {
            return OplTexts.Restored(result);
        }

        if (menus.Menus.FirstOrDefault(menu => menu.Paths.Contains(find.Ps2Path, StringComparer.OrdinalIgnoreCase)) is { } shown)
        {
            return MenuTexts.Restored(shown);
        }

        return Plural(find)
            ? (find.What + " are restored", "PS2BBL uses them the next time the PS2 starts.")
            : (find.What + " is restored", "You'll see it the next time the PS2 starts.");
    }

    /// <summary>
    /// The status when P12's Restore didn't write the file back, by <paramref name="result"/>'s outcome (an Error, but for
    /// <see cref="SaveOutcome.ChangedOnPs2"/>, a Warn): the card or the stick out, no room, the guard's refusal, the files
    /// the guard keeps track of passed (<see cref="SetupSaver.TooManyFiles"/>, with what to do,
    /// <see cref="MenuTexts.GuardFullAtRestore"/>) or not told (<see cref="SetupSaver.CantCount"/>), the connection lost,
    /// the file changed on the PS2, the copy on this PC not kept, another failure with its message, or a Cancel while it
    /// waited for Loadout Bay's turn ("Cancelled while waiting for Loadout Bay. Nothing changed.", which the page shows as a
    /// Warn).
    /// The room is what the check before the restore counted when it refused it (<see cref="SaveResult.RoomNeeded"/>), else
    /// it counts OPL's icon the restore puts in first, as <paramref name="snapshot"/> lists the card's OPL folder, when
    /// given; once part of it is made, "Nothing changed." says what is (<see cref="SaveResult.Prepared"/>).
    /// </summary>
    /// <exception cref="ArgumentException">The outcome is <see cref="SaveOutcome.Saved"/>.</exception>
    public static (string Headline, string Detail) CutShortNotRestored(CutShortFind find, SaveResult result, SetupSnapshot? snapshot = null)
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(result);
        var path = find.Ps2Path;
        var plural = Plural(find);
        var it = plural ? "them" : "it";
        switch (result.Outcome)
        {
            case SaveOutcome.PlaceGone:
                var place = OplFiles.PlaceOf(path);
                return (OplTexts.CardOut(place).Headline, OplTexts.WithPrepared(
                    result,
                    (place == OplPlace.HardDisk ? "Nothing changed. Connect again, then choose " : "Nothing changed. Put it back, then choose ") + find.Button + " again.",
                    snapshot));
            case SaveOutcome.NoRoom:
                var bytes = find.Restore.TryGetValue(path, out var content) && content is not null ? content.LongLength : 0;
                var room = result.RoomNeeded
                    ?? Math.Max(1024, OplFiles.Clusters(bytes)) + (snapshot is null ? 0 : OplFiles.IconRoom(snapshot, path, result.Prepared));
                var kilobytes = ((room + 1023) / 1024).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var free = OplFiles.PlaceOf(path) is OplPlace.Card1 or OplPlace.Card2
                    ? "Free some room — delete a save you don't need in the PS2's memory card browser — then choose "
                    : "Free some room there, then choose ";
                return ("There isn't room " + LauncherConfigs.Place(path), OplTexts.WithPrepared(
                    result,
                    Noun(find) + (plural ? " need " : " needs ") + kilobytes + " KB " + LauncherConfigs.Place(path) + ". " + free + find.Button + " again. Nothing changed.",
                    snapshot));
            case SaveOutcome.Refused when string.Equals(result.Detail, SetupSaver.TooManyFiles, StringComparison.Ordinal):
                return (find.What + (plural ? " weren't restored" : " wasn't restored"), MenuTexts.GuardFullAtRestore(find.Button));
            case SaveOutcome.Refused when result.Detail is SetupSaver.CantCount or SetupSaver.TooLong:
                return (find.What + (plural ? " weren't restored" : " wasn't restored"), result.Detail + " Nothing changed.");
            case SaveOutcome.Refused:
                return OplTexts.Refused(result.Detail);
            case SaveOutcome.ConnectionLost:
                return (find.What + " may not be restored whole", "The connection was lost while Loadout Bay was restoring " + it + ". Connect again checks " + it + ".");
            case SaveOutcome.ChangedOnPs2:
                return (find.What + " changed on the PS2", "Loadout read " + it + " again. Nothing was restored.");
            case SaveOutcome.CopyFailed:
                return CopyFailed(result.Detail);
            case SaveOutcome.Failed:
                return (find.What + (plural ? " weren't restored" : " wasn't restored"), result.Detail.Trim());
            case SaveOutcome.OtherPs2:
                return OtherPs2(result);
            case SaveOutcome.Cancelled:
                return (find.What + (plural ? " weren't restored" : " wasn't restored"), Loadout.Bay.BayTurn.Cancelled + " Nothing changed.");
            default:
                throw new ArgumentException("The file was restored.", nameof(result));
        }
    }

    /// <summary>
    /// Warn, a save or a restore while another PS2 answers than the one the page read (<see cref="SaveOutcome.OtherPs2"/>):
    /// "Another PS2 answers at 192.168.1.20 now" / that nothing was changed.
    /// </summary>
    public static (string Headline, string Detail) OtherPs2(SaveResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return (result.Detail, "This page shows another PS2's settings, so nothing was changed. Connect again to see this one's.");
    }

    /// <summary>
    /// A save's or a restore's news when the read after it failed: its detail, then "The page shows what Loadout read at
    /// 10:12; Connect again reads it fresh." (<see cref="Stale"/>, <paramref name="readAt"/> the time of the read shown).
    /// </summary>
    public static string NotReadAgain(string detail, DateTimeOffset readAt)
    {
        ArgumentNullException.ThrowIfNull(detail);
        return detail.Trim().Length == 0 ? Stale(readAt) : detail.Trim() + " " + Stale(readAt);
    }

    /// <summary>
    /// The status when a Connect found that a save once cut short was saved whole after all (its file reads back as it
    /// was sent), <paramref name="whats"/> naming each such file in words ("OPL's settings on memory card 1"): Ok "OPL's
    /// settings on memory card 1 were saved whole" / "The connection was lost after Loadout Bay had written them, so
    /// nothing needs restoring."; null for none.
    /// </summary>
    public static (string Headline, string Detail)? SavedWhole(IReadOnlyList<string> whats)
    {
        ArgumentNullException.ThrowIfNull(whats);
        if (whats.Count == 0)
        {
            return null;
        }

        var plural = whats.Count > 1 || whats[0].StartsWith("OPL's settings", StringComparison.Ordinal) || whats[0].StartsWith("PS2BBL's buttons", StringComparison.Ordinal);
        var headline = Join([.. whats], "and") + (plural ? " were saved whole" : " was saved whole");
        return (headline, "The connection was lost after Loadout Bay had written " + (plural ? "them" : "it") + ", so nothing needs restoring.");
    }

    /// <summary>Warn, the page's reads and saves (and "Put Loadout Bay on the hard disk…") while the Apps page uses Loadout Bay.</summary>
    public static (string Headline, string Detail) AppsBusy { get; } = ("Loadout Bay is busy", "The Apps page is using it. Try again when it's done.");

    /// <summary>
    /// The line of the question before Loadout closes while PS2 Setup writes to the PS2 (a save or a restore), which the
    /// next Connect's check for a save cut short covers.
    /// </summary>
    public const string ClosingWhileSaving =
        "PS2 Setup is writing to the PS2. If Loadout closes now, the next Connect checks what was written and offers to restore the previous version if needed.";

    /// <summary>
    /// The Start-up menu tab's changes as the questions word them (<see cref="Leave"/>, <see cref="Close"/>,
    /// <see cref="ReadAgain"/>): each menu with changes, by <paramref name="byMenu"/>; when that names none while the tab
    /// counts <paramref name="changes"/>, those as one menu, "the start-up menu", so the questions still ask; none when the
    /// tab counts none.
    /// </summary>
    public static IReadOnlyList<(string Menu, int Changes)> MenuChanges(int changes, IReadOnlyList<(string Menu, int Changes)> byMenu)
    {
        ArgumentNullException.ThrowIfNull(byMenu);
        return changes <= 0 ? []
            : byMenu.Any(menu => menu.Changes > 0) ? byMenu
            : [("the start-up menu", changes)];
    }

    /// <summary>
    /// The status when a save couldn't keep its copy on this PC (<see cref="SaveOutcome.CopyFailed"/>), so nothing was
    /// sent: Error, with the failure's message.
    /// </summary>
    public static (string Headline, string Detail) CopyFailed(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var text = message.Trim();
        const string Kept = "Loadout keeps a copy on this PC of each file it replaces, and couldn't, so it changed nothing on the PS2.";
        return ("Nothing was saved", text.Length == 0 ? Kept : Kept + " " + text);
    }

    /// <summary>
    /// P11, Question: Connect again with unsaved changes: "Changes you haven't saved are dropped: 3 in OPL's settings, 1
    /// in Free HDBoot's menu." <paramref name="menus"/> are the menus' titles with their changes; one with none is left out.
    /// </summary>
    /// <exception cref="InvalidOperationException">No tab has a change.</exception>
    public static SetupQuestion ReadAgain(int oplChanges, IReadOnlyList<(string Menu, int Changes)> menus) =>
        new("Read the PS2's setup again?", "Changes you haven't saved are dropped: " + string.Join(", ", Counts(oplChanges, menus)) + ".", [], "_Read again", "Cancel", Warn: false, CancelIsDefault: true);

    /// <summary>
    /// Leaving the page with unsaved changes, which wait there: a question whose Cancel, the default and Esc's answer, is Stay, as
    /// "2 changes in OPL's settings and 1 in Free HDBoot's menu aren't on the PS2 yet. They wait here until you save them."
    /// </summary>
    /// <exception cref="InvalidOperationException">No tab has a change.</exception>
    public static SetupQuestion Leave(int oplChanges, IReadOnlyList<(string Menu, int Changes)> menus)
    {
        var parts = Parts(oplChanges, menus);
        // The first part's noun follows its own count, the verb all of them: "1 change in OPL's settings and 2 in … aren't".
        var one = parts.Sum(part => part.Changes) == 1;
        var counts = parts.Select((part, at) => Number(part.Changes) + (at > 0 ? " in " : part.Changes == 1 ? " change in " : " changes in ") + part.Where).ToList();
        var body = Join(counts, "and") + (one ? " isn't on the PS2 yet. It waits here until you save it." : " aren't on the PS2 yet. They wait here until you save them.");
        return new SetupQuestion("Leave PS2 Setup?", body, [], "_Leave", "Stay", Warn: false, CancelIsDefault: true);
    }

    /// <summary>Closing Loadout with unsaved PS2 Setup changes, which are dropped: "Changes you haven't saved on PS2 Setup are dropped: 3 in OPL's settings, 1 in Free HDBoot's menu."</summary>
    /// <exception cref="InvalidOperationException">No tab has a change.</exception>
    public static SetupQuestion Close(int oplChanges, IReadOnlyList<(string Menu, int Changes)> menus) =>
        new("Close Loadout?", "Changes you haven't saved on PS2 Setup are dropped: " + string.Join(", ", Counts(oplChanges, menus)) + ".", [], "_Close", "Cancel", Warn: false, CancelIsDefault: false);

    /// <summary>The line under the status beside "Put Loadout Bay on the hard disk…": the Apps page's words for where Loadout Bay runs (<see cref="AppsPage.BayRunsLine"/>).</summary>
    public static string PutBayLine(BayPlace place) => AppsPage.BayRunsLine(place);

    /// <summary>The button that puts Loadout Bay into OPL's Apps tab on the hard disk, by where it runs (<see cref="PsApps.WhereBayRuns"/>).</summary>
    public static string PutBayButton(BayPlace place) =>
        place == BayPlace.HardDiskElsewhere ? "Put Loadout Bay in OPL's Apps tab…" : "Put Loadout Bay on the hard disk…";

    /// <summary>
    /// True when the page offers to put Loadout Bay on the hard disk: the PS2 has no way yet to start it
    /// (<see cref="BayWays.Any"/>), it isn't in OPL's Apps tab on the hard disk, and the hard disk has OPL's partition.
    /// </summary>
    public static bool OffersPutBay(SetupSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot.HasOplPartition && !BayWays.BayIsInOplsApps(snapshot) && !BayWays.Any(snapshot);
    }

    // A detail with Stale's words after it when an earlier read is still shown.
    private static string Before(string detail, DateTimeOffset? readAt) =>
        readAt is not { } at ? detail : detail.Length == 0 ? Stale(at) : detail + " " + Stale(at);

    /// <summary>
    /// A restore button that names its file's place, for a page that shows two restores of different files (P12's and
    /// the save bar's): "Restore previous settings…" for a file on the hard disk becomes "Restore previous settings (hard
    /// disk)…".
    /// </summary>
    public static string RestoreNamed(string label, string path)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(path);
        var place = OplFiles.PlaceOf(path) switch
        {
            OplPlace.Card1 => "memory card 1",
            OplPlace.Card2 => "memory card 2",
            OplPlace.Stick => "USB stick",
            _ => "hard disk",
        };
        var bare = label.EndsWith('…') ? label[..^1] : label;
        return bare + " (" + place + ")…";
    }

    // True for OPL's own settings files, which O18 speaks of.
    private static bool IsOplFile(string path) => OplFiles.IsOplsFile(path);

    // True when the find speaks of its file in the plural (OPL's settings, PS2BBL's buttons), as CutShort words its
    // headline: "… weren't saved whole".
    private static bool Plural(CutShortFind find) => find.Headline.EndsWith(" weren't saved whole", StringComparison.Ordinal);

    // The find's file in words without its place: "OPL's settings", "Free HDBoot's menu".
    private static string Noun(CutShortFind find)
    {
        var place = " " + LauncherConfigs.Place(find.Ps2Path);
        return find.What.EndsWith(place, StringComparison.Ordinal) ? find.What[..^place.Length] : find.What;
    }

    // Each launcher whose menu was found, once, in the menus' order.
    private static List<string> Launchers(StartupMenuSet menus) => [.. menus.Menus.Select(menu => menu.Launcher).Distinct(StringComparer.Ordinal)];

    // Each tab's changes, OPL's first, as "3 in OPL's settings".
    private static IEnumerable<string> Counts(int oplChanges, IReadOnlyList<(string Menu, int Changes)> menus) =>
        Parts(oplChanges, menus).Select(part => Number(part.Changes) + " in " + part.Where);

    // Each tab's changes and where they are, OPL's settings first; a tab or menu without one left out.
    private static List<(int Changes, string Where)> Parts(int oplChanges, IReadOnlyList<(string Menu, int Changes)> menus)
    {
        ArgumentNullException.ThrowIfNull(menus);
        List<(int Changes, string Where)> parts = oplChanges > 0 ? [(oplChanges, "OPL's settings")] : [];
        parts.AddRange(menus.Where(menu => menu.Changes > 0).Select(menu => (menu.Changes, menu.Menu)));
        return parts.Count > 0 ? parts : throw new InvalidOperationException("PS2 Setup has no change that isn't saved.");
    }

    private static string Number(int count) => count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // Words joined: "A", "A or B", "A, B or C".
    private static string Join(List<string> words, string conjunction) =>
        words.Count == 1 ? words[0] : string.Join(", ", words.Take(words.Count - 1)) + " " + conjunction + " " + words[^1];

    // Where OPL reads a file from: "from the hard disk", "from memory card 1", "from the USB stick".
    private static string From(string path)
    {
        var place = LauncherConfigs.Place(path);
        return place.StartsWith("on ", StringComparison.Ordinal) ? "from " + place[3..] : place;
    }
}
