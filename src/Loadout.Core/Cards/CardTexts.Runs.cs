namespace Loadout.Cards;

/// <summary>
/// The texts the card job runner (<see cref="CardJobRunner"/>) needs that the design doesn't give:
/// a job stopped by a failure, a job that changed nothing, saves left out as a job ran, a move whose deletes at its
/// source didn't finish, a replaced save a failed or cancelled change left off its card (C13-6), Restore… finding the
/// card's save the same, Back up the whole card's and Format…'s failures, the deletes of backups on this PC, and a drive
/// card's backup that couldn't be kept as it is used as it is.
/// </summary>
public static partial class CardTexts
{
    /// <summary>
    /// A job stopped by a failure: Error "Copying stopped" / "&lt;message&gt;. 2 of 5 saves were copied: KINGDOM HEARTS II and
    /// FINAL FANTASY X." ("Nothing was copied." when none was).
    /// </summary>
    public static CardNews JobFailed(CardWork work, string message, IReadOnlyList<string> done, int of)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(done);
        return new(
            CardNewsKind.Error,
            Sentence(Doing(work)) + " stopped",
            Bare(message) + ". " + (done.Count == 0 ? NothingWas(work) : SavesDone(work, done.Count, of) + ": " + Join(done) + "."));
    }

    /// <summary>A job that changed nothing, with why: Error "Nothing was copied" / &lt;detail&gt;.</summary>
    public static CardNews NothingDone(CardWork work, string detail) => new(CardNewsKind.Error, "Nothing was " + Done(work), detail);

    /// <summary>A job of a memory card stopped before it changed anything, as another PS2 answers at the address or may: Warn, in the words every page says it with.</summary>
    public static CardNews AnotherPs2(Bay.OtherPs2Exception other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(CardNewsKind.Warn, other.Headline, other.Detail);
    }

    /// <summary>
    /// The end of a Put it back or a Put them back of saves (<paramref name="link"/>) that wrote nothing to the card, its button kept to
    /// try again: cancelled (<paramref name="why"/>), Warn "Restoring stopped" / "No save was
    /// put back. Backups on this PC has the saves."; the PS2 gone, Error "Nothing was restored" / "The PS2 didn't answer. Check that
    /// it's on and shows Loadout Bay, then choose Put them back again. Backups on this PC has the saves."; anything else in its own
    /// words, <paramref name="news"/>. Of several saves some of which were deleted for good: "Backups on this PC has 2 of the 3.".
    /// What to do about a silent Loadout Bay takes the panel's three lines nearly whole, so after it stands only "Their backups stay.".
    /// </summary>
    public static CardNews NotPutBack(CardNewsLink link, CardNews news, Exception? why)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(news);
        var of = Math.Max(1, link.Saves.Count + link.Others.Count);
        var has = of - link.Others.Count(other => other.ForGood);
        var backups = " " + BackupsOnThisPc + " has " + (has < of ? Count(has) + " of the " + Count(of) : of == 1 ? "the save" : "the saves") + ".";
        var stay = has < of ? Count(has) + " of the " + Count(of) + (has == 1 ? " has a backup." : " have backups.") : of == 1 ? "Its backup stays." : "Their backups stay.";
        return (why switch
        {
            OperationCanceledException => Stopped(CardWork.Restore, [], of) with { Detail = "No save was put back." + backups },
            not null when Silent(why) is { } silent => NothingDone(CardWork.Restore, silent + " " + stay),
            not null when Ps2CardReader.DidntAnswer(why) => NothingDone(CardWork.Restore, TryLinkAgain(link.Label) + backups),
            _ => news,
        }) with { Link = link };
    }

    // The PS2 gone before anything was written, and the button to press once it is back.
    private static string TryLinkAgain(string label) => "The PS2 didn't answer. Check that it's on and shows Loadout Bay, then choose " + label + " again.";

    /// <summary>Why a job changed nothing when it couldn't read a card: "Loadout couldn't read memory card 1: &lt;message&gt;.".</summary>
    public static string CardNotRead(string card, string message) => "Loadout couldn't read " + card + ": " + Bare(message) + ".";

    /// <summary>
    /// The same for a failure: the PS2 not answering in time (<see cref="Bay.LoadoutBayException.TimedOut"/>, itself or the
    /// one inside, as a lost read wraps it) ends with the next step, "Loadout couldn't read memory card 1: the PS2 didn't
    /// answer. Check that the PS2 is on and shows Loadout Bay, then choose Connect again."; any other
    /// failure by its message.
    /// </summary>
    public static string CardNotRead(string card, Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return Silent(failure) is { } silent ? CardNotRead(card, silent) : TimedOut(failure) ? "Loadout couldn't read " + card + ": " + Ps2DidntAnswer : CardNotRead(card, WindowsFailure(failure, card, reading: true) ?? failure.Message);
    }

    /// <summary>The saves backups folder in a sentence, as Windows' failures there are told (I3).</summary>
    public const string SavesBackupsFolder = "the saves backups folder";

    /// <summary>
    /// I3: Windows' own message for the common failures of a file, in Loadout's words, of the
    /// failure or one inside it: no access, "Windows doesn't let Loadout change PCSX2's Mcd001: it may be read-only or open in
    /// another program" (Windows says no access for both); a full disk, "USBSTICK (X:) is full" (<paramref name="drive"/>), else "The disk that holds PCSX2's Mcd001 is full"; a file
    /// another program holds, "Another program has PCSX2's Mcd001 open"; a path gone, "PCSX2's Mcd001 isn't there any more".
    /// Null for any other failure, which keeps its own message. Logs keeps Windows'. A read
    /// (<paramref name="reading"/>) Windows doesn't allow says "Windows doesn't let Loadout open PCSX2's Mcd001", as a
    /// read-only file reads. A change refused in a folder (<paramref name="folder"/>, a file made new
    /// there, and the saves backups folder) says "Windows doesn't let Loadout change My saves: its permissions may not allow
    /// it", as its rights are the likelier cause.
    /// </summary>
    public static string? WindowsFailure(Exception failure, string what, string? drive = null, bool reading = false, bool folder = false)
    {
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentNullException.ThrowIfNull(what);
        folder |= what == SavesBackupsFolder;
        for (var each = failure; each is not null; each = each.InnerException)
        {
            // Win32 errors only (0x8007xxxx): ERROR_FILE_NOT_FOUND 2, ERROR_PATH_NOT_FOUND 3, ERROR_ACCESS_DENIED 5,
            // ERROR_WRITE_PROTECT 19, ERROR_SHARING_VIOLATION 32, ERROR_LOCK_VIOLATION 33, ERROR_HANDLE_DISK_FULL 39, ERROR_DISK_FULL 112.
            var code = (each.HResult & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000) ? each.HResult & 0xFFFF : -1;
            var said = each switch
            {
                UnauthorizedAccessException => Denied(),
                FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException => Gone(),
                IOException => code switch
                {
                    2 or 3 => Gone(),
                    5 or 19 => Denied(),
                    32 or 33 => "Another program has " + what + " open",
                    39 or 112 => (drive ?? "The disk that holds " + what) + " is full",
                    _ => null,
                },
                _ => null,
            };
            if (said is not null)
            {
                return said;
            }
        }

        return null;

        string Denied() => reading ? "Windows doesn't let Loadout open " + what
            : folder ? "Windows doesn't let Loadout change " + what + ": its permissions may not allow it"
            : "Windows doesn't let Loadout change " + what + ": it may be read-only or open in another program";
        string Gone() => Sentence(what) + " isn't there any more";
    }

    /// <summary>
    /// A card's file Windows couldn't read for a reason <see cref="WindowsFailure"/> has no words for: "Loadout couldn't read
    /// PCSX2's Mcd001", never Windows' own text, which goes to Logs.
    /// </summary>
    public static string CouldntReadFile(string what) => "Loadout couldn't read " + what;

    /// <summary>True for the PS2 not answering in time, the failure itself or the one inside it.</summary>
    public static bool TimedOut(Exception failure) =>
        failure is Bay.LoadoutBayException { TimedOut: true } || failure.InnerException is Bay.LoadoutBayException { TimedOut: true };

    /// <summary>
    /// What to do where Loadout Bay took the connection and didn't answer, the failure itself or the one inside it, in the words every page has for it
    /// (<see cref="Bay.BaySearch.OnButSilent"/>); null for any other failure.
    /// </summary>
    internal static string? Silent(Exception failure) => failure is Bay.LoadoutBayException { OnButSilent: true } || failure.InnerException is Bay.LoadoutBayException { OnButSilent: true } ? Bay.BaySearch.OnButSilent : null;

    /// <summary>A save a job left out as it ran, with why: "FINAL FANTASY X was left out: it holds a folder Loadout doesn't copy.".</summary>
    public static string LeftOutNow(string title, string? why) => title + " was left out" + (string.IsNullOrWhiteSpace(why) ? "." : ": " + Bare(why) + ".");

    /// <summary>Why Delete… left out a save it can't back up to this PC first: "Loadout can't back it up to this PC first: &lt;problem&gt;".</summary>
    public static string CantBackItUp(string? problem) =>
        "Loadout can't back it up to this PC first" + (string.IsNullOrWhiteSpace(problem) ? string.Empty : ": " + Bare(problem));

    /// <summary>
    /// A card image's own backup, made before its one write, that failed, so nothing was written: Error "Nothing was copied" /
    /// "Loadout couldn't back up OPL's card for Kingdom Hearts II to this PC first: &lt;message&gt;. Check the saves backups
    /// folder in Settings." (M18's detail).
    /// </summary>
    public static CardNews CardBackupFailed(CardWork work, string card, string message) =>
        BackupFailed(BackupFirst.Replace, card, message) with { Headline = "Nothing was " + Done(work) };

    /// <summary>
    /// A move whose deletes at its source didn't finish once its copies were made and checked: the failure's news, its detail
    /// first saying where the saves are: "They're on memory card 2 now, but Loadout couldn't delete them all from memory card
    /// 1. …".
    /// </summary>
    public static CardNews MoveCut(int count, string target, string source, CardNews failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        var one = count == 1;
        return failure with
        {
            Detail = (one ? "It's on " : "They're on ") + target + " now, but Loadout couldn't delete " + (one ? "it" : "them all") + " from " + source + ". " + failure.Detail,
        };
    }

    /// <summary>The saves a copy or an add found on the card already, the same, so didn't write: "1 was there already, the same." (Copy to…'s news).</summary>
    public static string WereThereAlready(int count) => Count(count) + (count == 1 ? " was" : " were") + " there already, the same.";

    /// <summary>
    /// A copy or an add that found every save on the card already, the same, so wrote nothing: Ok "Nothing to copy to memory
    /// card 2" ("Nothing to add to …") / "It's on memory card 2 already, the same." ("They're all on …").
    /// </summary>
    public static CardNews AllThereAlready(CardWork work, int count, string card) => new(
        CardNewsKind.Ok,
        "Nothing to " + (work == CardWork.Add ? "add" : "copy") + " to " + card,
        (count == 1 ? "It's on " : "They're all on ") + card + " already, the same.");

    /// <summary>
    /// A move's save the plan found already on the target that stays at its source, with why: "FINAL FANTASY X stays on memory
    /// card 1: the one on memory card 2 isn't the same now.".
    /// </summary>
    public static string StaysOn(string title, string source, string why) => title + " stays on " + source + ": " + Bare(why) + ".";

    /// <summary>Why a move's save already on the target stays at its source: "the one on memory card 2 isn't the same now".</summary>
    public static string NotSameNow(string target) => "the one on " + target + " isn't the same now";

    /// <summary>
    /// The same when the one on the target couldn't be read now: "Loadout couldn't check the copy on memory card 2", never
    /// that it isn't the same.
    /// </summary>
    public static string CopyNotChecked(string target) => "Loadout couldn't check the copy on " + target;

    /// <summary>
    /// C13-6: a save a failed or cancelled replace left off its card: "KINGDOM HEARTS II isn't on memory card 1 now. The save
    /// it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back." (its second sentence
    /// <see cref="ReplaceCut"/>'s).
    /// </summary>
    public static string ReplacedGone(string title, string card, DateTime replacedSaved) => title + " isn't on " + card + " now. " + ReplacedBackedUp(replacedSaved);

    /// <summary>
    /// Restore… of a backup that holds what the card's save holds, so nothing was written: Ok "KINGDOM HEARTS II is already as
    /// saved 20 Nov 2026, 21:30" / "This backup is the same as the save on memory card 1, so Loadout changed nothing.".
    /// </summary>
    public static CardNews RestoreSame(string title, DateTime saved, string card) =>
        new(CardNewsKind.Ok, title + " is already as saved " + When(saved), "This backup is the same as the save on " + card + ", so Loadout changed nothing.");

    /// <summary>
    /// Why a memory card in the PS2 with two saves of one folder name can't be backed up whole: Loadout Bay
    /// gives a save by its name.
    /// </summary>
    public const string WholeCardSameName = "Two saves on this card have the same folder name, so Loadout can't back up the whole card.";

    /// <summary>
    /// Back up the whole card, or Delete…'s whole card first, on a memory card in the PS2 with two saves of one folder name:
    /// Error "Memory card 1 isn't backed up" / <see cref="WholeCardSameName"/>.
    /// </summary>
    public static CardNews WholeCardSameNames(string card) => new(CardNewsKind.Error, Sentence(card) + " isn't backed up", WholeCardSameName);

    /// <summary>Format… of such a card, which backs it up whole first: Error "Memory card 1 wasn't formatted" / <see cref="WholeCardSameName"/>.</summary>
    public static CardNews FormatSameNames(string card) => new(CardNewsKind.Error, Sentence(card) + " wasn't formatted", WholeCardSameName);

    /// <summary>Back up the whole card that couldn't read the card: Error "Memory card 1 isn't backed up" / "Loadout couldn't read it: &lt;message&gt;.".</summary>
    public static CardNews WholeCardNotRead(string card, string message) =>
        new(CardNewsKind.Error, Sentence(card) + " isn't backed up", "Loadout couldn't read it: " + Bare(message) + ".");

    /// <summary>
    /// Back up the whole card whose backup couldn't be written: Error "Memory card 1 isn't backed up" / "Loadout couldn't back
    /// it up to this PC: &lt;message&gt;. Check the saves backups folder in Settings.".
    /// </summary>
    public static CardNews WholeCardNotBackedUp(string card, string message) =>
        new(CardNewsKind.Error, Sentence(card) + " isn't backed up", "Loadout couldn't back it up to this PC: " + Bare(message) + ". Check the saves backups folder in Settings.");

    /// <summary>
    /// Back up the whole card that couldn't read some saves, kept without them: Warn "2 saves couldn't be backed up" / each
    /// "FINAL FANTASY X on memory card 1: &lt;why&gt;." (<see cref="SavesNotBackedUp"/>), then where the backup is
    /// (<see cref="WholeCardBackedUp"/>'s detail).
    /// </summary>
    public static CardNews WholeCardBackedUpWithout(string card, string cardName, DateTimeOffset made, IReadOnlyList<(string Title, string Why)> unread, bool othersDone)
    {
        ArgumentNullException.ThrowIfNull(unread);
        var told = SavesNotBackedUp([.. unread.Select(save => (save.Title, card, save.Why))], othersDone);
        return told with { Detail = told.Detail + " " + WholeCardBackedUp(card, cardName, made).Detail };
    }

    /// <summary>
    /// Back up the whole card whose backup is without saves known to be incomplete, which came short with nothing wrong with the
    /// card and are kept apart as the automatic backup keeps them, in its words: Info "1 save
    /// may be incomplete, so Restore… won't use its backup" / "The rest of the card is backed up under WHOLE-CARD BACKUPS: Memory card 1, 27 Nov 2026,
    /// 14:05."; with others that couldn't be read (<paramref name="unread"/>), <see cref="WholeCardBackedUpWithout"/>, then
    /// "1 save may be incomplete, so Restore… won't use its backup.".
    /// </summary>
    public static CardNews WholeCardBackedUpApart(
        string card, string cardName, DateTimeOffset made, IReadOnlyList<(string Title, string Why)> unread, bool othersDone, int keptApart)
    {
        ArgumentNullException.ThrowIfNull(unread);
        if (unread.Count == 0)
        {
            return new(CardNewsKind.Info, KeptApartCount(keptApart), "The rest of the card is backed up under WHOLE-CARD BACKUPS: " + WholeCardItemAt(cardName, made) + ".");
        }

        var told = WholeCardBackedUpWithout(card, cardName, made, unread, othersDone);
        return told with { Detail = told.Detail + " " + KeptApartCount(keptApart) + "." };
    }

    /// <summary>Format… cancelled before it began: Warn "Memory card 2 wasn't formatted" / "Formatting stopped before it began; nothing changed on it.".</summary>
    public static CardNews FormatStopped(string card) =>
        new(CardNewsKind.Warn, Sentence(card) + " wasn't formatted", "Formatting stopped before it began; nothing changed on it.");

    /// <summary>
    /// Format… that couldn't read the card for its backup, so changed nothing: Error "Memory card 2 wasn't formatted" /
    /// "Loadout couldn't read it to back it up first: &lt;message&gt;.".
    /// </summary>
    public static CardNews FormatNotRead(string card, string message) =>
        new(CardNewsKind.Error, Sentence(card) + " wasn't formatted", "Loadout couldn't read it to back it up first: " + Bare(message) + ".");

    /// <summary>
    /// Format… of the memory card in <paramref name="slot"/> taken out while it formatted: Error "Memory card 2 isn't in the
    /// PS2" / "It was taken out while Loadout was formatting it. …".
    /// </summary>
    public static CardNews FormatTakenOut(int slot) => new(
        CardNewsKind.Error,
        "Memory card " + Number(slot) + " isn't in the PS2",
        "It was taken out while Loadout was formatting it. Put it back and choose Connect again; Loadout then checks it.");

    /// <summary>
    /// Format… cut by a lost connection: Error "Memory card 2 may not be formatted" / "The connection was lost while Loadout was
    /// formatting memory card 2. Choose Connect again: …" (OPL's card on the PS2: checked and put back if needed, as M17 says).
    /// </summary>
    public static CardNews FormatConnectionLost(string card, CardKind kind) => new(
        CardNewsKind.Error,
        Sentence(card) + " may not be formatted",
        "The connection was lost while Loadout was formatting " + card + ". Choose Connect again: "
            + (kind == CardKind.OplOnHdd ? PutsItBack : "Loadout checks what the card has."));

    /// <summary>Format… that failed: Error "Memory card 2 may not be formatted" / "&lt;message&gt;.", with where its backup is when one was made.</summary>
    public static CardNews FormatFailed(string card, string message, bool backedUp) =>
        new(CardNewsKind.Error, Sentence(card) + " may not be formatted", Bare(message) + "." + (backedUp ? " Its backup is under WHOLE-CARD BACKUPS." : string.Empty));

    /// <summary>
    /// J3: Format… whose connection was lost while it only looked at the card, before the format was sent:
    /// Error "Memory card 2 wasn't formatted" / "Loadout couldn't read memory card 2: &lt;message&gt;.", with where its
    /// backup is when one was made.
    /// </summary>
    public static CardNews NotFormattedLost(string card, Exception lost, bool backedUp) =>
        new(CardNewsKind.Error, Sentence(card) + " wasn't formatted", CardNotRead(card, lost) + (backedUp ? " Its backup is under WHOLE-CARD BACKUPS." : string.Empty));

    /// <summary>
    /// Delete backups… done: Ok "The backups of 2 saves are deleted" / "Their 7 backups are no longer on this PC." ("… of
    /// KINGDOM HEARTS II …" / "Its backup is …" for one).
    /// </summary>
    public static CardNews BackupsDeleted(IReadOnlyList<string> titles, int backups)
    {
        ArgumentNullException.ThrowIfNull(titles);
        return new(
            CardNewsKind.Ok,
            "The backups of " + What(titles) + " are deleted",
            (titles.Count == 1 ? "Its " : "Their ") + (backups == 1 ? "backup is" : Backups(backups) + " are") + " no longer on this PC.");
    }

    /// <summary>
    /// Delete backups… that failed: Error "The backups weren't deleted" (or "Not every backup was deleted" when some may be) /
    /// "&lt;message&gt;.".
    /// </summary>
    public static CardNews BackupsNotDeleted(string message, bool someDeleted) =>
        new(CardNewsKind.Error, someDeleted ? "Not every backup was deleted" : "The backups weren't deleted", Bare(message) + ".");

    /// <summary>Delete this backup… done: Ok "This backup of memory card 1 is deleted" / ""Memory card 1 · 2026-11-27 14.05.ps2" is no longer on this PC.".</summary>
    public static CardNews WholeCardDeleted(string card, string fileName) =>
        new(CardNewsKind.Ok, "This backup of " + card + " is deleted", "\"" + fileName + "\" is no longer on this PC.");

    /// <summary>Delete this backup… that failed: Error "This backup of memory card 1 wasn't deleted" / "&lt;message&gt;.".</summary>
    public static CardNews WholeCardNotDeleted(string card, string message) =>
        new(CardNewsKind.Error, "This backup of " + card + " wasn't deleted", Bare(message) + ".");

    /// <summary>
    /// C13-4: a drive card, or OPL's card on the PS2's hard disk, the user chose to use as it is, whose backup from
    /// before the change that didn't finish couldn't be kept in the saves folder, so it is still only read: Error "… is still
    /// only read".
    /// </summary>
    public static CardNews AbandonNotKept(string card, string message) => new(
        CardNewsKind.Error,
        Sentence(card) + " is still only read",
        "Loadout couldn't keep its backup from before the change on this PC: " + Bare(message) + ". Check the saves backups folder in Settings.");

    // Where the save a replace cut short replaced is: "The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02;
    // Restore… puts it back."
    private static string ReplacedBackedUp(DateTime saved) => "The save it replaced is backed up on this PC, saved " + When(Utc(saved)) + "; Restore… puts it back.";
}
