using System.Globalization;
using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>What a card job does to saves, as its news says it: copied, moved, added, deleted, restored or backed up.</summary>
public enum CardWork
{
    Copy,
    Move,
    Add,
    Delete,

    /// <summary>Restore…, putting a backup back on its card (wording for the UX review).</summary>
    Restore,

    /// <summary>Back up, copying saves to this PC (wording for the UX review).</summary>
    BackUp,

    /// <summary>Format…, as the news of a format that stopped says it (the UX review's UX-047).</summary>
    Format,

    /// <summary>Export…, saves written as <c>.psu</c> files where the user chose (fix round 7b's group D).</summary>
    Export,
}

/// <summary>
/// What a Memory cards tab's job is doing, for what its Cancel stops and what closing Loadout asks (task 17's fix round 1):
/// a plan's read, a copy (or a move), an add, a delete, a restore, a backup of saves or of the whole card, or a format.
/// </summary>
public enum CardCancelKind
{
    Reading,
    Copy,
    Add,
    Delete,
    Restore,
    BackUp,
    BackUpWholeCard,
    Format,
    Export,
}

/// <summary>The change a backup on this PC came before, as M18's headline says when it failed: "Nothing was deleted" and the like.</summary>
public enum BackupFirst
{
    Delete,
    Move,
    Replace,
    Format,
}

/// <summary>
/// The Memory cards tab's texts, verbatim from the spec, with their figures as arguments: Appendix A's states, Appendix B's
/// questions, dialogs and news, and the tab's sections (the card list, the card's heading, the toolbar, the save list and
/// SAVE DETAILS, with their tooltips). This file holds the reasons a card is only read, the card writes' own failures, the
/// put-right of a write cut short and the ways to leave one; CardTexts.Tab.cs the tab's own texts; CardTexts.Jobs.cs the card
/// jobs' questions and news; CardTexts.Backups.cs Give memory cards…'s, the automatic backups' and their Settings rows.
/// Cards are named in sentences by their <see cref="CardSource.SentenceName"/> ("memory card 1", "OPL's card for Kingdom
/// Hearts II", "PCSX2's Mcd001"); a save's time is UTC and a backup's made time an offset, both shown in this PC's time.
/// Texts the spec doesn't give say "wording for the UX review".
/// </summary>
public static partial class CardTexts
{
    /// <summary>What every question and busy line of a write to OPL's game card on the PS2's hard disk says.</summary>
    public const string LeavePs2On = "Leave the PS2 on until Loadout says it's done.";

    /// <summary>
    /// The message of a drive card's read or change that met its drive gone (Tester H's H7), for the log, and for any words
    /// that pass a failure's message on, such as "Loadout couldn't read …: The drive was taken out." (J7).
    /// </summary>
    public const string DriveGoneLog = "The drive was taken out.";

    /// <summary>Why PCSX2's cards are only read while it runs, saying to save the game first (the UX review).</summary>
    public const string Pcsx2Running = "Save your game and close PCSX2 first: it keeps its memory cards open while it runs.";

    /// <summary>
    /// The owner's call 7: why a write to PCSX2's card in no slot was refused when PCSX2's settings put it in a slot after it
    /// was read (wording for the UX review).
    /// </summary>
    public const string Pcsx2SlotNow = "PCSX2 has it in a slot now, and keeps it open while it runs. Save your game and close PCSX2, then try again.";

    /// <summary>
    /// The owner's call 7: why a write to PCSX2's card in no slot was refused while PCSX2 runs, when another program has its
    /// file, or a file of its folder, open (wording for the UX review).
    /// </summary>
    public const string CardFileOpen = "Another program, such as PCSX2, has its file open. Close it, then try again.";

    /// <summary>
    /// The owner's call 7: a write refused as PCSX2 or another program holds the card now (<see cref="CardChangedException.Held"/>):
    /// Warn "PCSX2's Mcd002 wasn't changed" / the reason (wording for the UX review).
    /// </summary>
    public static CardNews CardHeld(string card, string reason) => new(CardNewsKind.Warn, Sentence(card) + " wasn't changed", reason);

    /// <summary>What every busy line of a write to a PCSX2 card says while PCSX2 is closed (the UX review's UX-038).</summary>
    public const string LeavePcsx2Closed = "Leave PCSX2 closed until Loadout says it's done.";

    /// <summary>
    /// What a busy line of a write to a PCSX2 card says while PCSX2 runs, which writes only a card in none of its slots (the
    /// owner's call 7; the review of task 18's fix round 7a's M4; wording for the UX review).
    /// </summary>
    public const string LeaveOutOfPcsx2Slots = "Leave this card out of PCSX2's slots until Loadout says it's done.";

    /// <summary>The PS2 not answering in time, with the next step (the UX review's UX-044).</summary>
    public const string Ps2DidntAnswer = "the PS2 didn't answer. Check that the PS2 is on and shows Loadout Bay, then choose Connect again.";

    /// <summary>Why a FreeMcBoot multi-install is only read while the multi-install gate is shut (<see cref="CardRules.MultiInstallWritable"/>).</summary>
    public const string MultiInstall = "Loadout only reads this card" + MultiInstallWhy;

    /// <summary>
    /// What the other tabs and pages say last of a memory card with a FreeMcBoot multi-install, whose files and settings they
    /// leave as they are (<see cref="Setup.OplTexts.MultiInstallCard"/>, <see cref="Setup.MenuTexts.MultiInstallCard"/>).
    /// </summary>
    public const string MultiInstallSavesThere = "The card's saves can be changed on the Memory cards tab.";

    /// <summary>Why a card image whose check failed is only read.</summary>
    public const string FilesDontAddUp = "Loadout only reads this card: its files don't add up, so changing it could lose saves.";

    /// <summary>
    /// G1, H1: why a PCSX2 card in its slot read while PCSX2 runs isn't taken as read, its two reads having differed as PCSX2
    /// wrote it (<see cref="CardRead.ForNow"/>): a card's, its saves' and its whole read's problem (wording for the UX review).
    /// </summary>
    public const string Pcsx2WritingIt = "PCSX2 was saving to the card as Loadout read it";

    /// <summary>
    /// Tester H's H1: why PCSX2's folder card in its slot isn't read while PCSX2 runs, as PCSX2 holds its files with no
    /// sharing (<see cref="CardRead.InUse"/>): a card's, its saves' and its whole read's problem (wording for the UX review).
    /// </summary>
    public const string Pcsx2UsingCard = "PCSX2 is using the card while it runs";

    /// <summary>
    /// The problem of OPL's card on the PS2's hard disk whose file isn't in OPL's <c>VMC</c> folder now, without the path
    /// Loadout Bay was asked for (the UX review's UX-011).
    /// </summary>
    public const string OplFileGone = "Its file isn't on the PS2's hard disk now.";

    /// <summary>Why nothing that backs up first can run while the saves folder can't be opened.</summary>
    public const string NoSavesFolder = "Loadout can't keep backups on this PC: choose a saves folder in Settings.";

    /// <summary>Why a whole-card backup is only read (wording for the UX review).</summary>
    public const string WholeBackup = "Loadout only reads a backup of a whole card: Copy to… puts its saves on a card.";

    /// <summary>
    /// Why a drive card, or OPL's card on the PS2's hard disk, is only read while a change to it that didn't finish has its
    /// record open, until its put-right puts it back or the user leaves it (wording for the UX review; never that it puts it
    /// back, which it can't when its backup no longer serves).
    /// </summary>
    public const string DriveNotPutRight = "A change to this card didn't finish, so Loadout only reads it for now.";

    /// <summary>The problem of a save with a folder inside (wording for the UX review).</summary>
    public const string HoldsFolder = "it holds a folder Loadout doesn't copy";

    /// <summary>
    /// The problem of a save on the PS2 whose folder's name Loadout Bay can't take in a path (such as one holding '&lt;' or
    /// '?'): it is only listed, never read, copied or deleted (wording for the UX review).
    /// </summary>
    public const string NameUnread = "its name is one Loadout can't read";

    /// <summary>
    /// Why the second of two saves of one folder name on a card can't be read (<see cref="SaveRow.SharesName"/>): on a memory
    /// card in the PS2, whose whole-card backup is made of the saves read, and in a whole-card backup, which holds both (for the
    /// UX review).
    /// </summary>
    public const string SharesName = "Another save on this card has the same folder name, so Loadout can't read this one.";

    /// <summary>The same on a card image, whose whole-card backup is the card as it is.</summary>
    public const string SharesNameOnImage = SharesName + " Back up the whole card keeps both.";

    /// <summary>The name of a save's row whose name <see cref="NameUnread"/> says Loadout can't read (the UX review's UX-011).</summary>
    public const string UnreadName = "Save with a name Loadout can't show";

    /// <summary>
    /// The problem of a save on the PS2 holding a file whose name Loadout Bay can't take in a path: it is only listed, never
    /// copied in part or deleted (wording for the UX review).
    /// </summary>
    public const string FileNameUnread = "a file in it has a name Loadout can't read";

    /// <summary>
    /// The problem of a save on PCSX2's folder card holding a file another program has open, as PCSX2 keeps a folder card's
    /// files open while a game runs: it is listed, and read again with the card (wording for the UX review).
    /// </summary>
    public const string FolderCardFileInUse = "a file in it is open in another program, such as PCSX2";

    /// <summary>The problem of a save on PCSX2's folder card holding a file Windows doesn't let Loadout open (wording for the UX review).</summary>
    public const string FolderCardFileRefused = "Windows doesn't let Loadout open a file in it";

    /// <summary>
    /// The problem of a save on PCSX2's folder card holding folders deeper than a card's are read (64 levels from its root):
    /// it is listed, never read (wording for the UX review).
    /// </summary>
    public const string FolderCardTooDeep = "its folders go deeper than Loadout reads";

    /// <summary>
    /// PCSX2's folder card holding more than PCSX2 loads for one game, in its heading line after its place: "12,108 KB used ·
    /// up to 8 MB for each game" (the UX review's UX-003).
    /// </summary>
    public static string FolderCardInAll(int kb) => Kb(kb) + " used · up to 8 MB for each game";

    /// <summary>
    /// Why a save is left out of a write to PCSX2's folder card, after <see cref="LeftOutMark"/>, for its folder's name: one
    /// whose bytes aren't UTF-8 (PCSX2 loses them), one of Windows' device names, one PCSX2 skips, or one another save there
    /// takes on this PC, as it differs only in case or in what PCSX2 changes in a name (wording for the UX review).
    /// </summary>
    public static string FolderCardCantHold(string folder) => "PCSX2's folder card can't hold a save named " + BayWire.NameText(folder);

    /// <summary>The same for a file of the save, such as one whose name another file of it takes on this PC (wording for the UX review).</summary>
    public static string FolderCardCantHoldFile(string file) => "PCSX2's folder card can't hold its file " + BayWire.NameText(file);

    /// <summary>
    /// Why a write to PCSX2's folder card stopped: Windows wouldn't create, move or delete a folder or file in it, as when
    /// another program has one open. The saves before are done, and a save being replaced is put back (wording for the UX
    /// review).
    /// </summary>
    public const string FolderCardCantChange = "Windows couldn't change the card's folder. Another program may be using its files.";

    /// <summary>
    /// Why the memory card in <paramref name="slot"/> (0 or 1) can't be read: its card's driver said twice, as Loadout read
    /// it, that another card was put in (Loadout Bay's -ESTALE to a read). The write side's "left it as it was" means
    /// nothing for a read (wording for the UX review).
    /// </summary>
    public static string SwappedWhileRead(int slot) =>
        "Memory card " + (slot + 1).ToString(CultureInfo.InvariantCulture) + " was swapped while Loadout read it.";

    /// <summary>
    /// Why a change to the memory card in <paramref name="slot"/> (0 or 1) was refused before anything changed: Loadout Bay
    /// answered it with its swap status (-ESTALE), another card having been put in since the connection's setup.
    /// </summary>
    public static string ChangedSinceRead(int slot) =>
        "Memory card " + Number(slot) + " changed since Loadout read it, so Loadout left it as it was.";

    /// <summary>
    /// Why a change to the memory card in <paramref name="slot"/> was refused when Loadout Bay answered it with its swap
    /// status and CARD_INFO fails too: its look at the slot failed as the connection's setup was found (wording for the UX
    /// review).
    /// </summary>
    public static string CouldntLook(int slot) =>
        "Loadout couldn't look at memory card " + Number(slot) + ". Take it out and put it back, then try again.";

    /// <summary>
    /// A memory card's change that failed with a status Loadout Bay doesn't name (not -1 to -12, nor one of its errnos), such
    /// as PCSX2's MCMAN's -51 on a damaged page: never the bare "failed with error -51", and without the code, which the
    /// job's log keeps (the UX review's UX-054).
    /// </summary>
    public static string CardError(int slot) =>
        "Memory card " + Number(slot) + " answered with an error. The card may be damaged: back it up and check it in the PS2's browser.";

    /// <summary>
    /// Why a save, or a file beside the saves, on the memory card in <paramref name="slot"/> isn't read: a file of it came shorter
    /// than it lists, twice. The card gave no error then, so it isn't <see cref="CardError"/>, and what most often cures it is
    /// said first (wording for the UX review; fix round 16's re-review, M3).
    /// </summary>
    public static string ReadShort(int slot) =>
        "Memory card " + Number(slot) + " didn't give all of it. Take the card out, put it back and try again; if it happens again, the card may be damaged.";

    /// <summary>
    /// Why a save holding a program or driver (<c>.ELF</c>, <c>.IRX</c>) wasn't written: Loadout Bay couldn't read a
    /// launcher's settings, so it refuses such a file on a memory card (-EINVAL), as the copy's "left out" item says.
    /// </summary>
    public const string NoProgramOnCard = "Loadout couldn't read a launcher's settings, so it puts no program on a memory card.";

    /// <summary>
    /// A save written to the memory card in <paramref name="slot"/> that didn't read back as written, deleted again when
    /// <paramref name="deleted"/>; otherwise the next Connect checks it (wording for the UX review).
    /// </summary>
    public static string NotAsWritten(string title, int slot, bool deleted) =>
        title + " didn't read back from memory card " + Number(slot) + " as Loadout wrote it"
        + (deleted ? ", so Loadout deleted it again." : "; Connect again, and Loadout checks it.");

    /// <summary>
    /// A save Loadout Bay said it deleted from the memory card in <paramref name="slot"/> that is still there, whole or in
    /// part; the next Connect checks it only when its record was <paramref name="kept"/> (wording for the UX review).
    /// </summary>
    public static string StillThere(string title, int slot, bool kept) =>
        title + " is still on memory card " + Number(slot) + " after Loadout deleted it" + (kept ? "; Connect again, and Loadout checks it." : ".");

    /// <summary>
    /// The memory card in <paramref name="slot"/> left not formatted by a format that failed: the slot still holds it, so it
    /// wasn't taken out (wording for the UX review).
    /// </summary>
    public static string FormatDidntFinish(int slot) =>
        "Memory card " + Number(slot) + "'s format didn't finish, so the PS2 sees it as not formatted. Format it again.";

    /// <summary>The memory card in <paramref name="slot"/> that didn't list empty after its format (wording for the UX review).</summary>
    public static string NotFormattedWhole(int slot) =>
        "Memory card " + Number(slot) + " isn't empty after its format; Connect again, and Loadout checks it.";

    /// <summary>A time in this PC's time zone, as the tab writes it: "27 Nov 2026, 14:05".</summary>
    public static string When(DateTimeOffset time) => time.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// A drive card whose write was cut short, put back from its backup when the drive was plugged in again: Warn "OPL's
    /// card for Kingdom Hearts II on USBSTICK (X:) is back as it was".
    /// </summary>
    public static CardNews DriveBackAsItWas(string sentenceName, DateTimeOffset backupMade) => new(
        CardNewsKind.Warn,
        Sentence(sentenceName) + " is back as it was",
        "The drive was taken out while Loadout was changing it, so Loadout put back its backup from " + When(backupMade) + ". The change wasn't made; try it again.");

    /// <summary>
    /// A drive card changed by something else after its write was cut short, so left as it is, its backup kept under ON
    /// THIS PC: Warn "… was changed since" (wording for the UX review).
    /// </summary>
    public static CardNews DriveChangedSince(string sentenceName, DateTimeOffset backupMade) => new(
        CardNewsKind.Warn,
        Sentence(sentenceName) + " was changed since",
        "The drive was taken out while Loadout was changing it, and the card was changed after that, so Loadout left it as it is. The backup from before the change, of "
            + When(backupMade) + ", is under ON THIS PC.");

    /// <summary>
    /// A drive card whose backup couldn't be put back: Error "… isn't whole", the spec's text for OPL's card on the PS2 told
    /// for a drive (wording for the UX review).
    /// </summary>
    public static CardNews DriveNotWhole(string sentenceName, string message) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " isn't whole",
        "Loadout couldn't put its backup back. " + Said(message) + " The backup is under ON THIS PC; plug the drive in again to try once more.");

    /// <summary>
    /// A drive card whose cut write left a record its backup on this PC no longer matches (its SHA-256 isn't the record's),
    /// so nothing was written: Error "… may not be whole" (wording for the UX review).
    /// </summary>
    public static CardNews DriveBackupChanged(string sentenceName, DateTimeOffset backupMade) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " may not be whole",
        "The drive was taken out during a change, and Loadout can't tell what it left, so it changed nothing. Its backup from "
            + When(backupMade) + " is under ON THIS PC.");

    /// <summary>
    /// A drive card whose cut write left no backup on this PC (its file is gone), so nothing was written: Error "… may not be
    /// whole", only read until it is used as it is (F10, as OPL's card's <see cref="OplBackupGone"/>; wording for the UX
    /// review).
    /// </summary>
    public static CardNews DriveBackupGone(string sentenceName) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " may not be whole",
        "The drive was taken out while Loadout was changing it, and its backup from before the change is no longer on this PC, so Loadout changed nothing on it. " + UntilUsedAsItIs);

    /// <summary>
    /// A message with a file's path in it, as .NET's file errors give it, naming the file alone (F10), so no status shows a
    /// folder of this PC.
    /// </summary>
    internal static string PathFree(string message, string path)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (string.IsNullOrEmpty(path))
        {
            return message;
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            full = path;
        }

        var name = Path.GetFileName(path);
        foreach (var each in new[] { full, path }.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(each => each.Length))
        {
            message = message.Replace(each, name, StringComparison.OrdinalIgnoreCase);
        }

        return message;
    }

    /// <summary>
    /// A drive card whose cut write left a backup on this PC that can't be read, so nothing was written: Error "… may not be
    /// whole" (wording for the UX review).
    /// </summary>
    public static CardNews DriveBackupUnread(string sentenceName, string message) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " may not be whole",
        "The drive was taken out while Loadout was changing it, and Loadout couldn't read its backup on this PC: " + Bare(message) + ".");

    /// <summary>
    /// A drive card changed since its cut write, left as it is, whose backup couldn't be kept as a whole card in the saves
    /// folder, so it stays as the change's own: Error "… was changed since" (wording for the UX review).
    /// </summary>
    public static CardNews DriveBackupNotKept(string sentenceName, DateTimeOffset backupMade, string message) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " was changed since",
        "The drive was taken out while Loadout was changing it, and the card was changed after that, so Loadout left it as it is. Loadout couldn't keep its backup from before the change, of "
            + When(backupMade) + ", in the saves folder. " + Said(message) + " It is still under ON THIS PC.");

    /// <summary>
    /// A drive card whose cut write couldn't be checked: the drive didn't give back what Loadout read from it, or the check
    /// failed, so the record and its backup stay: Error "… may not be whole" (wording for the UX review).
    /// </summary>
    public static CardNews DriveNotChecked(string sentenceName, DateTimeOffset backupMade, string reason) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " may not be whole",
        "Loadout couldn't check it after a change that didn't finish. " + Said(reason) + " Its backup from before the change, of " + When(backupMade)
            + ", is under ON THIS PC; plug the drive in again to try once more.");

    /// <summary>
    /// A drive card, or OPL's card on the PS2's hard disk (task 13d, "OPL's card for Kingdom Hearts II is used as it is now"),
    /// whose change that didn't finish the user left, so it is used as it is now, nothing written to it: Ok "… is used as it
    /// is now", with whether its backup from before that change could be kept (wording for the UX review).
    /// </summary>
    public static CardNews DriveAbandoned(string sentenceName, DateTimeOffset backupMade, bool backupKept) => new(
        CardNewsKind.Ok,
        Sentence(sentenceName) + " is used as it is now",
        "Loadout leaves it as it is and no longer checks the change that didn't finish. "
            + (backupKept
                ? "Its backup from before that change, of " + When(backupMade) + ", is under ON THIS PC."
                : "Its backup from before that change is no longer on this PC, so Loadout keeps none."));

    /// <summary>
    /// A drive card, or OPL's card on the PS2's hard disk, the user chose to use as it is, whose backup from before the change
    /// that didn't finish is there but can't be read now (another program holds it), so nothing changed and the card is still
    /// only read: Error "… is still only read" (wording for the UX review).
    /// </summary>
    public static CardNews DriveBackupBusy(string sentenceName, string message) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " is still only read",
        "Loadout can't read its backup on this PC now: " + Bare(message) + ". Close any program that may be using it, then try again.");

    /// <summary>
    /// The detail of OPL's card on the PS2's hard disk put back after a failed write, when OPL refuses the copy put back as
    /// well, as it landed in too many pieces: its backup is kept as a whole card (wording for the UX review).
    /// </summary>
    public const string OplBackInPiecesToo = "Loadout put it back, but OPL won't use it in so many pieces either. Its backup is under ON THIS PC.";

    /// <summary>Why a card on the PS2's hard disk didn't pass its read-back after Loadout wrote it (wording for the UX review).</summary>
    public const string OplNotAsWritten = "it didn't read back as Loadout wrote it";

    /// <summary>
    /// Why OPL's card on the PS2's hard disk is only read: its file's name is one that Loadout Bay makes no file of, nor counts
    /// the pieces of (FILE_RUNS), such as the <c>SLUS_207.45;_0.bin</c> an early Loadout made (wording for the UX review).
    /// </summary>
    public const string OplNameOnlyRead = "Loadout only reads this card: its file has a name Loadout can't write.";

    /// <summary>
    /// Why OPL's card on the PS2's hard disk wasn't put back: the file there now, not a card or one whose check fails,
    /// couldn't be kept under ON THIS PC first (wording for the UX review).
    /// </summary>
    public static string OplThereNotKept(string message) => "the card there now couldn't be kept on this PC first (" + Bare(message) + ")";

    /// <summary>
    /// OPL's card on the PS2's hard disk whose write was cut short, its backup put back at the next Connect (Appendix B): Warn
    /// "OPL's card for Kingdom Hearts II is back as it was". With <paramref name="thereKept"/>, the file that was there, not a
    /// card or one whose check failed, was first kept under ON THIS PC (that sentence for the UX review).
    /// </summary>
    public static CardNews OplBackAsItWas(string sentenceName, DateTimeOffset backupMade, bool thereKept) => new(
        CardNewsKind.Warn,
        Sentence(sentenceName) + " is back as it was",
        "The PS2 went off or the connection was lost while Loadout was changing it, so Loadout put back its backup from " + When(backupMade)
            + ". The change wasn't made; try it again." + (thereKept ? " The card that was there is under ON THIS PC too." : string.Empty));

    /// <summary>
    /// G13 (the controller's ruling): a change cut short whose record the next Connect's put-right closes as made in full (OPL's
    /// card on the PS2's hard disk, its new card whole; a save written to a memory card, whole), told once: Ok "OPL's card
    /// for Kingdom Hearts II was changed after all" (wording for the UX review). H4: a drive's card whose new card is whole,
    /// as its drive is plugged in again (<paramref name="drive"/>), says the drive went instead, and a memory card by how its job
    /// saw the change end (<paramref name="ended"/>): taken out of the PS2 then, or answering with an error.
    /// </summary>
    public static CardNews ChangedAfterAll(string sentenceName, CardJobEnd ended = CardJobEnd.NotKnown, bool drive = false) => new(
        CardNewsKind.Ok,
        Sentence(sentenceName) + " was changed after all",
        ended == CardJobEnd.Failed
            ? "The card gave an error as Loadout changed it, but the change is there."
            : (drive ? "The drive was taken out or stopped answering" : ended == CardJobEnd.TakenOut ? "The card was taken out" : "The connection was lost")
                + " just after Loadout changed it. The change is there.");

    /// <summary>
    /// H4 (the controller's ruling, G13 extended): a save's delete from the memory card in <paramref name="slot"/> cut short whose
    /// save is gone at the next Connect, told once: Ok "KINGDOM HEARTS II is no longer on memory card 2", with "Backups on this
    /// PC has it." when its backup reads (wording for the UX review). Not that the delete was made after all: where the record
    /// waited, the user may have deleted the save in the PS2's browser since (fix round 16's re-review, M4).
    /// </summary>
    public static CardNews DeletedAfterAll(string title, int slot, bool backedUp) => new(
        CardNewsKind.Ok,
        title + " is no longer on memory card " + Number(slot),
        backedUp ? "Backups on this PC has it." : string.Empty);

    /// <summary>
    /// OPL's card on the PS2's hard disk whose backup couldn't be put back (Appendix B): Error "… isn't whole", its record
    /// kept for the next Connect.
    /// </summary>
    public static CardNews OplNotWhole(string sentenceName, string message) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " isn't whole",
        "Loadout couldn't put its backup back. " + Said(message) + " The backup is under ON THIS PC; Connect again to try once more.");

    /// <summary>
    /// OPL's card on the PS2's hard disk changed by something else after its write was cut short (OPL saved into it, a new
    /// card was given), so left as it is, its backup kept under ON THIS PC: Warn "… was changed since" (wording for the UX
    /// review).
    /// </summary>
    public static CardNews OplChangedSince(string sentenceName, DateTimeOffset backupMade) => new(
        CardNewsKind.Warn,
        Sentence(sentenceName) + " was changed since",
        "The PS2 went off or the connection was lost while Loadout was changing it, and the card on the PS2 was changed after that, so Loadout left it as it is. The backup from before the change, of "
            + When(backupMade) + ", is under ON THIS PC.");

    /// <summary>
    /// OPL's card on the PS2's hard disk changed since its cut write, left as it is, whose backup couldn't be kept as a whole
    /// card in the saves folder, so it stays as the change's own: Error "… was changed since" (wording for the UX review).
    /// </summary>
    public static CardNews OplBackupNotKept(string sentenceName, DateTimeOffset backupMade, string message) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " was changed since",
        "The PS2 went off or the connection was lost while Loadout was changing it, and the card on the PS2 was changed after that, so Loadout left it as it is. Loadout couldn't keep its backup from before the change, of "
            + When(backupMade) + ", in the saves folder. " + Said(message) + " It is still under ON THIS PC.");

    /// <summary>
    /// OPL's card on the PS2's hard disk whose cut write couldn't be checked (Loadout Bay failed to list or read it), so its
    /// record and backup stay: Error "… may not be whole" (wording for the UX review).
    /// </summary>
    public static CardNews OplNotChecked(string sentenceName, DateTimeOffset backupMade, string reason) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " may not be whole",
        "Loadout couldn't check it after a change that didn't finish. " + Said(reason) + " Its backup from before the change, of " + When(backupMade)
            + ", is under ON THIS PC; Connect again to try once more.");

    /// <summary>
    /// OPL's card on the PS2's hard disk whose write failed while connected (Loadout Bay's failure, or a read-back that
    /// didn't match), put back as it was at once: Error "… couldn't be written" (wording for the UX review).
    /// </summary>
    public static CardNews OplNotWritten(string sentenceName, string message) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " couldn't be written",
        "Loadout put it back as it was: " + Bare(message) + ".");

    /// <summary>
    /// OPL's card on the PS2's hard disk that landed in too many pieces for OPL (FILE_RUNS of 11 or more), put back as it
    /// was at once: the plan's call 4, Error "… couldn't be written in one piece".
    /// </summary>
    public static CardNews OplInPieces(string sentenceName) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " couldn't be written in one piece",
        "Loadout put it back as it was. The PS2's hard disk has no single free stretch big enough for it.");

    /// <summary>
    /// OPL's card on the PS2's hard disk whose backup, put back at the next Connect after a cut write, landed in too many
    /// pieces for OPL, so its backup is kept as a whole card: Error "… couldn't be put back in one piece" (wording for the
    /// UX review).
    /// </summary>
    public static CardNews OplPutBackInPieces(string sentenceName, DateTimeOffset backupMade) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " couldn't be put back in one piece",
        "The PS2 went off or the connection was lost while Loadout was changing it. Loadout put back its backup from " + When(backupMade)
            + ", but OPL won't use it in so many pieces: " + NoStretch + ". The backup is under ON THIS PC.");

    /// <summary>
    /// OPL's card on the PS2's hard disk found at the next Connect as it was before a change that didn't finish, but in too
    /// many pieces for OPL, so its backup is kept as a whole card; nothing was put back: Error "… can't be used by OPL"
    /// (wording for the UX review).
    /// </summary>
    public static CardNews OplOldInPieces(string sentenceName, DateTimeOffset backupMade) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " can't be used by OPL",
        "The PS2 went off or the connection was lost while Loadout was changing it. The card is as it was before the change, but in too many pieces for OPL: " + NoStretch + ". Its backup from "
            + When(backupMade) + ", is under ON THIS PC.");

    /// <summary>
    /// The question for a save half-written on the memory card in <paramref name="slot"/> (Appendix B; Kind Warn): with
    /// <paramref name="replacedSaved"/>, when the save the job replaced was saved (UTC), the body says where that one is and
    /// the first button restores it, but never one known to be incomplete (<paramref name="replacedIncomplete"/>: "Delete it"
    /// only, saying so); then the card to leave in the PS2 (the UX review's UX-052). The owner's call 2: when the save is
    /// whole elsewhere, still on the other memory card (<paramref name="stillOnSlot"/>) or backed up on this PC
    /// (<paramref name="backedUp"/>), the body says so first and Delete it is the default; Keep stays the default only when no
    /// other whole copy is known (wording for the UX review). A save Restore… was writing (<paramref name="restoring"/>) is
    /// spoken of as a restore: "Restore it again afterwards", "while Loadout was restoring it to memory card 2" (task 18's fix
    /// round 10a, J3). What cut it short is said as <see cref="CutWhile"/> says it (<paramref name="ended"/>).
    /// </summary>
    public static CardQuestion HalfWritten(
        string title,
        int slot,
        DateTime? replacedSaved,
        bool replacedIncomplete = false,
        int? stillOnSlot = null,
        bool backedUp = false,
        bool restoring = false,
        CardJobEnd ended = CardJobEnd.NotKnown)
    {
        var safe = stillOnSlot is { } other ? title + " is still on memory card " + Number(other)
            : backedUp ? title + " is backed up on this PC"
            : null;
        var (doing, again) = restoring ? ("restoring", "Restore") : ("copying", "Copy");
        var cut = safe is null
            ? CutWhile(ended) + doing + " " + title + " to memory card " + Number(slot)
                + ", so the save there may be incomplete. Keep it only if you'll check it in the PS2's browser."
            : safe + ", so deleting this copy loses nothing. " + again + " it again afterwards. " + CutWhile(ended)
                + doing + " it to memory card " + Number(slot) + ", so the copy there may be incomplete.";
        var replaced = replacedSaved is not { } saved ? string.Empty
            : replacedIncomplete ? " The save it replaced may be incomplete too, as an earlier copy didn't finish, so Loadout doesn't put it back."
            : " The save it replaced is backed up on this PC, saved " + When(Utc(saved)) + ".";
        return new CardQuestion(
            "A save on memory card " + Number(slot) + " may not be whole",
            cut + replaced + " " + LeaveInPs2("the card"),
            CardQuestionKind.Warn,
            Destructive: safe is null,
            CancelIsDefault: safe is null,
            replacedSaved is null || replacedIncomplete ? "_Delete it" : "_Delete it and restore the one before",
            "_Keep it");
    }

    /// <summary>A half-written save deleted at the user's word (Appendix B): Ok "The incomplete KINGDOM HEARTS II is deleted from memory card 2", or "… and the one before is restored".</summary>
    public static CardNews HalfWrittenDeleted(string title, int slot, bool restored) => new(
        CardNewsKind.Ok,
        "The incomplete " + title + " is deleted from memory card " + Number(slot) + (restored ? " and the one before is restored" : string.Empty),
        string.Empty);

    /// <summary>
    /// The question for a save half-deleted from the memory card in <paramref name="slot"/> (Appendix B; Kind Warn): "Restore
    /// it" is its Cancel and default, as closing the dialog must never delete; but a save whose backup is known to be
    /// incomplete (<paramref name="backupIncomplete"/>, the owner's call 2) is never offered back: "Leave it as it is" is then
    /// its Cancel (wording for the UX review). <paramref name="ended"/> as <see cref="CutWhile"/> says it.
    /// </summary>
    public static CardQuestion HalfDeleted(string title, int slot, bool backupIncomplete = false, CardJobEnd ended = CardJobEnd.NotKnown) => new(
        "A save on memory card " + Number(slot) + " was only partly deleted",
        CutWhile(ended) + "deleting " + title + " from memory card " + Number(slot) + ". "
            + (backupIncomplete ? "Its backup on this PC may be incomplete, as a copy that didn't finish left it, so Loadout doesn't put it back. " : "Its backup on this PC is whole. ")
            + LeaveInPs2("the card"),
        CardQuestionKind.Warn,
        Destructive: true,
        CancelIsDefault: true,
        "_Finish deleting it",
        backupIncomplete ? "_Leave it as it is" : "_Restore it");

    /// <summary>A half-deleted save put back from its backup at the user's word: Ok "KINGDOM HEARTS II is restored as saved 20 Nov 2026, 21:30", as Restore… says (<see cref="Restored"/>).</summary>
    public static CardNews HalfDeletedRestored(string title, DateTime saved, int slot) => Restored(title, saved, "memory card " + Number(slot), replaced: false);

    /// <summary>A half-deleted save deleted whole at the user's word: Ok "KINGDOM HEARTS II is deleted from memory card 1" (wording for the UX review).</summary>
    public static CardNews HalfDeletedFinished(string title, int slot) => new(
        CardNewsKind.Ok,
        title + " is deleted from memory card " + Number(slot),
        "Backups on this PC has it.");

    /// <summary>
    /// A replace on the memory card in <paramref name="slot"/> cut between its delete and its write, found at the next
    /// Connect: the save is no longer on the card and nothing is written unasked (wording for the UX review). Without
    /// <paramref name="replacedSaved"/> no backup of the replaced save is known any more. <paramref name="ended"/> as
    /// <see cref="CutWhile"/> says it.
    /// </summary>
    public static CardNews ReplaceCut(string title, int slot, DateTime? replacedSaved, CardJobEnd ended = CardJobEnd.NotKnown) => new(
        CardNewsKind.Warn,
        title + " isn't on memory card " + Number(slot),
        CutWhile(ended) + "replacing it, so it is no longer on the card."
            + (replacedSaved is { } saved ? " " + ReplacedBackedUp(saved) : string.Empty));

    /// <summary>
    /// A save on the memory card in <paramref name="slot"/> whose write (<paramref name="restoring"/> for Restore…'s) or
    /// delete (<paramref name="deleting"/>) was cut short, found changed after that at the next Connect: its folder isn't the
    /// cut's own remnant, so it is left as it is, nothing deleted (final review A's C1). Warn "KINGDOM HEARTS II on memory
    /// card 1 was changed since" (wording for the UX review); <paramref name="backupSaved"/> (UTC) names the replaced save's
    /// backup, or the deleted one's, only when its file reads. <paramref name="ended"/> as <see cref="CutWhile"/> says it.
    /// </summary>
    public static CardNews ChangedAfterCut(string title, int slot, bool deleting, bool restoring, DateTime? backupSaved, CardJobEnd ended = CardJobEnd.NotKnown) => new(
        CardNewsKind.Warn,
        title + " on memory card " + Number(slot) + " was changed since",
        CutWhile(ended)
            + (deleting ? "deleting it from" : restoring ? "restoring it to" : "copying it to") + " memory card " + Number(slot)
            + ", and the save there was changed after that, so Loadout left it as it is."
            + (backupSaved is not { } saved ? string.Empty
                : deleting ? " The save Loadout was deleting is backed up on this PC, saved " + When(saved) + "."
                : " " + ReplacedBackedUp(saved)));

    /// <summary>
    /// A format of the memory card in <paramref name="slot"/> cut short, found at the next Connect (Appendix B): Warn "Memory
    /// card 2 may not be formatted whole"; its backup is promised only when <paramref name="backedUp"/>, the record naming one
    /// whose file is there (final review A's M1; the words without one for the UX review). <paramref name="ended"/> as
    /// <see cref="CutWhile"/> says it.
    /// </summary>
    public static CardNews FormatCutShort(int slot, bool backedUp, CardJobEnd ended = CardJobEnd.NotKnown) => new(
        CardNewsKind.Warn,
        "Memory card " + Number(slot) + " may not be formatted whole",
        CutWhile(ended) + "formatting it. "
            + (backedUp ? "Its backup is under ON THIS PC: format the card again, then Copy to… puts saves back." : "Format the card again."));

    /// <summary>
    /// What cut a change of a memory card in the PS2 short, as the next Connect's question or news of it begins (wording for the
    /// UX review), by how the job saw it end (<see cref="CardJobRecord.Ended"/>): the card taken out; that Loadout couldn't
    /// finish, when the card or Loadout Bay gave an error; else every cause it can have had, as a job cut off can't tell which.
    /// </summary>
    private static string CutWhile(CardJobEnd ended) => ended switch
    {
        CardJobEnd.TakenOut => "The card was taken out while Loadout was ",
        CardJobEnd.Failed => "Loadout couldn't finish ",
        _ => "The card was taken out, the PS2 went off or the connection was lost while Loadout was ",
    };

    /// <summary>
    /// Why a backup can't be deleted: a card job that didn't finish names it (Delete backups…, Delete this backup…): "The
    /// backup of KINGDOM HEARTS II made 28 Nov 2026, 09:30 is the copy from before a change that didn't finish. Loadout
    /// needs it to put the card back." <paramref name="made"/> is in this PC's time.
    /// </summary>
    public static string HeldForChange(string title, DateTimeOffset made) => string.Create(
        CultureInfo.InvariantCulture,
        $"The backup of {title} made {made:d MMM yyyy}, {made:HH:mm} is the copy from before a change that didn't finish. Loadout needs it to put the card back.");

    /// <summary>
    /// A memory card whose change that didn't finish couldn't be checked at the Connect (Loadout Bay failed to read it), so
    /// its record stays: Error "Loadout couldn't check memory card 1" (wording for the UX review).
    /// </summary>
    public static CardNews CardNotChecked(int slot, string reason) => new(
        CardNewsKind.Error,
        "Loadout couldn't check memory card " + Number(slot),
        "A change to it didn't finish, and Loadout couldn't check it. " + Said(reason) + " Connect again to try once more.");

    /// <summary>
    /// Why the answer to a question about a change that didn't finish was refused: the memory card in <paramref name="slot"/>
    /// isn't as the question found it, so nothing was changed (wording for the UX review).
    /// </summary>
    public static string ChangedSinceAsked(int slot) =>
        "Memory card " + Number(slot) + " changed since Loadout asked about it, so Loadout left it as it was. Connect again, and Loadout checks it.";

    /// <summary>
    /// C17-8: the busy line while an answer about a change that didn't finish changes the memory card in
    /// <paramref name="slot"/>: "Checking memory card 2" / "Leave the card in the PS2, and the PS2 on, until Loadout says it's
    /// done." (the UX review's UX-039).
    /// </summary>
    public static CardNews PuttingRight(int slot) =>
        new(CardNewsKind.Busy, "Checking memory card " + Number(slot), LeaveInPs2("the card")) { RailLine = "Checking a card" };

    /// <summary>
    /// An answer refused as the card changed since the question: Warn "Loadout left memory card 2 as it was" / "It changed
    /// since Loadout asked about it. …" (the UX review's UX-052).
    /// </summary>
    public static CardNews PutRightChanged(int slot) => new(
        CardNewsKind.Warn,
        "Loadout left memory card " + Number(slot) + " as it was",
        "It changed since Loadout asked about it. Connect again, and Loadout checks it.");

    /// <summary>
    /// An answer that failed, its record kept (or, when it couldn't be closed, open still) for the next Connect: Error
    /// "Loadout couldn't finish checking memory card 2" / "&lt;message&gt;. Connect again, and Loadout checks it.", true
    /// whether the card or only the record failed (the UX review's UX-052).
    /// </summary>
    public static CardNews PutRightFailed(int slot, string message) =>
        new(CardNewsKind.Error, "Loadout couldn't finish checking memory card " + Number(slot), Said(message) + " Connect again, and Loadout checks it.");

    /// <summary>
    /// C17-3: OPL's card on the PS2's hard disk whose cut write left a backup on this PC that no longer matches its record, so
    /// nothing was written: Error "… may not be whole", only read until it is used as it is (the way out, C13-4).
    /// </summary>
    public static CardNews OplBackupNoLongerMatches(string sentenceName) => OplNotPutBack(sentenceName, "its backup on this PC no longer matches the card from before the change");

    /// <summary>C17-3: the same, its backup gone from this PC: "… its backup from before the change is no longer on this PC …".</summary>
    public static CardNews OplBackupGone(string sentenceName) => OplNotPutBack(sentenceName, "its backup from before the change is no longer on this PC");

    /// <summary>
    /// C17-3: OPL's card whose backup is there but can't be read now (another program holds it), so nothing was written, to
    /// try again at the next Connect: Error "… may not be whole" / "Loadout can't read its backup on this PC now: &lt;message&gt;.
    /// Close any program that may be using it, then connect again.".
    /// </summary>
    public static CardNews OplBackupBusy(string sentenceName, string message) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " may not be whole",
        "Loadout can't read its backup on this PC now: " + Bare(message) + ". Close any program that may be using it, then connect again.");

    // A card only read until the user uses it as it is, by the way out's own name and place (the UX review's UX-050).
    private const string UntilUsedAsItIs = "Loadout only reads the card until you choose Use the card as it is… on its right-click menu.";

    // Why OPL won't use a card in too many pieces (the UX review's UX-050).
    private const string NoStretch = "the PS2's hard disk has no single free stretch big enough for it";

    // OPL's card whose backup can't put it back for good: only read until it is used as it is.
    private static CardNews OplNotPutBack(string sentenceName, string why) => new(
        CardNewsKind.Error,
        Sentence(sentenceName) + " may not be whole",
        "The PS2 went off or the connection was lost while Loadout was changing it, and " + why + ", so Loadout changed nothing on it. " + UntilUsedAsItIs);

    /// <summary>
    /// C13-4: the question for a drive card, or OPL's card on the PS2's hard disk (task 13d: "Use OPL's card for Kingdom
    /// Hearts II as it is?"), left only read, as its change that didn't finish can't be undone (Kind Warn, Cancel the
    /// default): "Use … as it is?" (wording for the UX review). Its news are <see cref="DriveAbandoned"/> and
    /// <see cref="DriveBackupBusy"/>.
    /// </summary>
    public static CardQuestion UseAsItIsQuestion(string card) => new(
        "Use " + card + " as it is?",
        "A change to this card didn't finish, and Loadout can't put it back as it was. Until you choose this, Loadout only reads it.",
        CardQuestionKind.Warn,
        Destructive: false,
        CancelIsDefault: true,
        "_Use the card as it is",
        "_Cancel");

    /// <summary>
    /// K1: the same question for a drive card only a record names, its file or its <c>VMC</c> folder gone with the drive
    /// there (Kind Warn, Cancel the default; wording for the UX review): "Use OPL's card for Kingdom Hearts II on USBSTICK
    /// (X:) as it is?" / "A change to it didn't finish, and Loadout can't find the card's file on the drive to check or undo
    /// that change. …", saying what becomes of its backup as it is now (<paramref name="backup"/>; fix round 5's re-check,
    /// Minor 1): kept under ON THIS PC when it reads, no longer on this PC, or held by another program.
    /// </summary>
    public static CardQuestion UseAsItIsMissingQuestion(string card, AbandonBackup backup) => UseAsItIsQuestion(card) with
    {
        Body = "A change to it didn't finish, and Loadout can't find the card's file on the drive to check or undo that change. " + backup switch
        {
            AbandonBackup.Gone => "Its backup from before the change is no longer on this PC, and Loadout stops checking the card each time the drive is plugged in.",
            AbandonBackup.Unreadable => "Its backup from before the change can't be read now: close any program that may be using it first, or Loadout can't keep it.",
            _ => "Its backup from before the change goes under ON THIS PC, and Loadout stops checking the card each time the drive is plugged in.",
        },
    };

    /// <summary>
    /// C13-13: the question for a save whose change that didn't finish Loadout can't judge, so its record waits at each Connect
    /// (Kind Warn, Cancel the default): "Leave KINGDOM HEARTS II on memory card 1 as it is?", saying again that its backups on
    /// this PC can be deleted once it is left (the fix 6 review's M6; wording for the UX review).
    /// </summary>
    public static CardQuestion LeaveAsItIsQuestion(string title, string card) => new(
        "Leave " + title + " on " + card + " as it is?",
        "A change to it didn't finish, and Loadout can't tell what it left. Leaving it changes nothing on the card, and Loadout stops checking it at each Connect. Its backups on this PC can be deleted again afterwards.",
        CardQuestionKind.Warn,
        Destructive: false,
        CancelIsDefault: true,
        "_Leave it as it is",
        "_Cancel");

    /// <summary>C13-13 done: Ok "KINGDOM HEARTS II on memory card 1 is left as it is" (wording for the UX review).</summary>
    public static CardNews LeftAsItIs(string title, string card) =>
        new(CardNewsKind.Ok, title + " on " + card + " is left as it is", "Loadout no longer checks the change that didn't finish.");

    /// <summary>
    /// M1 of fix round 12's re-review: the question for a memory card whose format didn't finish and whose record waits at
    /// each Connect (Kind Warn, Cancel the default): "Leave memory card 1 as it is?", saying that its whole-card backup can be
    /// deleted once it is left (wording for the UX review).
    /// </summary>
    public static CardQuestion LeaveFormatAsItIsQuestion(string card) => new(
        "Leave " + card + " as it is?",
        "Formatting it didn't finish, and Loadout can't tell what it left. Leaving it changes nothing on the card, and Loadout stops checking it at each Connect. Its backup from before the format can be deleted again afterwards.",
        CardQuestionKind.Warn,
        Destructive: false,
        CancelIsDefault: true,
        "_Leave it as it is",
        "_Cancel");

    /// <summary>M1 of fix round 12's re-review done: Ok "Memory card 1 is left as it is" (wording for the UX review).</summary>
    public static CardNews CardLeftAsItIs(string card) =>
        new(CardNewsKind.Ok, Sentence(card) + " is left as it is", "Loadout no longer checks the change that didn't finish.");

    /// <summary>
    /// What every question and busy line of a write to a memory card says, naming it: "Leave memory card 2 in the PS2, and the
    /// PS2 on, until Loadout says it's done." ("the card" where the text has named it already).
    /// </summary>
    public static string LeaveInPs2(string card) => "Leave " + card + " in the PS2, and the PS2 on, until Loadout says it's done.";

    /// <summary>Room as the tab counts it, 1 KB = 1,024 bytes: "3,412 KB".</summary>
    public static string Kb(int kb) => Count(kb) + " KB";

    /// <summary>A count of saves: "1 save", "12 saves".</summary>
    public static string Saves(int count) => count == 1 ? "1 save" : Count(count) + " saves";

    /// <summary>A day in this PC's time zone, as the tab writes it: "27 Nov 2026".</summary>
    public static string Day(DateTimeOffset time) => time.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>The day of a UTC time (a save's), as <see cref="Day(DateTimeOffset)"/>.</summary>
    public static string Day(DateTime utc) => Day(Utc(utc));

    /// <summary>A UTC time (a save's), as <see cref="When(DateTimeOffset)"/>: "27 Nov 2026, 14:05".</summary>
    public static string When(DateTime utc) => When(Utc(utc));

    /// <summary>Names in a sentence: "KINGDOM HEARTS II", "KINGDOM HEARTS II and FINAL FANTASY X", "A, B and C".</summary>
    public static string Join(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Count <= 1 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
    }

    // The end of the reason a FreeMcBoot multi-install is only read, after the card's name.
    private const string MultiInstallWhy = ": it holds a FreeMcBoot multi-install, for several PS2 models.";

    // A question's button that closes it.
    private const string Cancel = "Cancel";

    // A message's only button.
    private const string Ok = "OK";

    // A figure as the tab writes it: "3,412".
    private static string Count(int number) => number.ToString("N0", CultureInfo.InvariantCulture);

    // How far a job is: "3 of 12".
    private static string Of(int done, int of) => Count(done) + " of " + Count(of);

    // Free room: "3,412 KB free".
    private static string Free(int kb) => Kb(kb) + " free";

    // A count of backups: "1 backup", "61 backups".
    private static string Backups(int count) => count == 1 ? "1 backup" : Count(count) + " backups";

    // Bytes as MB, to a tenth: "12.4 MB"; under 0.1 MB in KB, rounded up, as the tab's other sizes: "84 KB".
    private static string Mb(long bytes) =>
        bytes * 10 < 1048576 ? Kb((int)((bytes + 1023) / 1024)) : (bytes / 1048576.0).ToString("N1", CultureInfo.InvariantCulture) + " MB";

    // The saves a question names: the one save's title, else "2 saves".
    private static string What(IReadOnlyList<string> titles) => titles.Count == 1 ? titles[0] : Saves(titles.Count);

    // A title ending a sentence, with one full stop unless it ends in one, or in "?" or "!".
    private static string End(string text) => text.EndsWith('.') || text.EndsWith('?') || text.EndsWith('!') ? text : text + ".";

    // How far a job got: "2 of 5 saves were copied", "1 of 5 saves was moved".
    private static string SavesDone(CardWork work, int done, int of) => Count(done) + " of " + Saves(of) + (done == 1 ? " was " : " were ") + Done(work);

    // A job's verb, done: "copied".
    private static string Done(CardWork work) => work switch
    {
        CardWork.Move => "moved",
        CardWork.Add => "added",
        CardWork.Delete => "deleted",
        CardWork.Restore => "restored",
        CardWork.BackUp => "backed up",
        CardWork.Format => "formatted",
        CardWork.Export => "exported",
        _ => "copied",
    };

    // A job's verb, going on: "copying".
    private static string Doing(CardWork work) => work switch
    {
        CardWork.Move => "moving",
        CardWork.Add => "adding",
        CardWork.Delete => "deleting",
        CardWork.Restore => "restoring",
        CardWork.BackUp => "backing up",
        CardWork.Format => "formatting",
        CardWork.Export => "exporting",
        _ => "copying",
    };

    // What a write's question or busy line adds for its card, after a space: a memory card's to leave it (by the name given)
    // in the PS2, OPL's card on the PS2's hard disk's to leave the PS2 on; nothing for a card on this PC.
    private static string Stay(CardKind kind, string card) => kind switch
    {
        CardKind.Ps2Slot => " " + LeaveInPs2(card),
        CardKind.OplOnHdd => " " + LeavePs2On,
        _ => string.Empty,
    };

    // A UTC time as a DateTimeOffset, whatever its kind says.
    private static DateTimeOffset Utc(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Utc));

    // A slot's number as the texts say it: 0 is memory card 1.
    private static string Number(int slot) => (slot + 1).ToString(CultureInfo.InvariantCulture);

    // A message inside a sentence: without the full stop it ends in.
    private static string Bare(string message) => message.TrimEnd().TrimEnd('.');

    // A message as a sentence of its own, never after a colon: "It didn't read back as Loadout wrote it." (the UX review's
    // UX-050).
    private static string Said(string message) => End(Sentence(Bare(message)));

    // A card's sentence name starting a sentence: "memory card 1" as "Memory card 1".
    private static string Sentence(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
}
