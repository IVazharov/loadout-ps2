using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// A card as an action's source or target: the card, as last read, its words in Copy to…'s picker ("Memory card 2 · 6,100
/// KB free", "Kingdom Hearts II · OPL's card on the PS2 · 7,910 KB free", "Mcd001 · PCSX2 is running"), why it can't take
/// saves now (a sentence for a note, null when it can), and the installed games whose settings name it (an OPL card's; empty
/// for the others). <see cref="CardActions.Target"/> makes one from a card's read.
/// </summary>
public sealed record CardTarget(ICard Card, CardRead Read, string Option, string? CantTake, IReadOnlyList<DiscId> Games)
{
    /// <summary>The drive an OPL card on a drive is on, as the tab names it ("USBSTICK (X:)"); null for the other cards.</summary>
    public string? Drive { get; init; }
}

/// <summary>
/// Where Copy to… copies from: a card (<see cref="Card"/>; a whole-card backup is one, only read) or Backups on this PC
/// (<see cref="Backups"/>, the newest backup of each save, or for one save the backup picked), never both.
/// </summary>
public sealed record CopyFrom(CardTarget? Card, SaveBackups? Backups)
{
    /// <summary>
    /// From Backups on this PC, the saves selected as it lists them: for one, Copy to…'s "Backup" picker lists its backups
    /// from its card; empty from a card.
    /// </summary>
    public IReadOnlyList<BackedUpSave> BackedUp { get; init; } = [];

    /// <summary>
    /// Whether a save is known to be incomplete, by its <see cref="SaveContent.ContentHash"/> (<see cref="SaveBackups.IsIncomplete(string)"/>):
    /// from a whole-card backup, such a save is never copied, and the part a cut copy
    /// left on the card copied to is replaced as any save there (<see cref="SaveRead.OrKnownPart"/>); null knows none.
    /// </summary>
    public Func<string, bool>? IsIncomplete { get; init; }

    /// <summary>
    /// Whether PCSX2 runs as the copy is planned (<see cref="Pcsx2Cards.IsRunning"/>): a PCSX2 card that can take saves then is in
    /// none of its slots, so the question says to leave it out of them, as the job's busy line does, never to leave PCSX2
    /// closed.
    /// </summary>
    public bool Pcsx2Running { get; init; }
}

/// <summary>What the user chose, for the card job runner to do.</summary>
public abstract record CardChoice
{
    /// <summary>
    /// The news link this choice was made by, Put it back's or Put them back's after a delete of saves; null for a button or a menu's
    /// item. A job that ends before it wrote anything keeps the link in its news (<see cref="CardTexts.NotPutBack"/>).
    /// </summary>
    public CardNewsLink? Follows { get; init; }
}

/// <summary>Back up: the saves of a card to this PC.</summary>
public sealed record BackUpChoice(CardTarget From, IReadOnlyList<SaveRow> Saves) : CardChoice;

/// <summary>Back up the whole card.</summary>
public sealed record BackUpWholeChoice(CardTarget Card) : CardChoice;

/// <summary>
/// Export…: the saves of a card (a whole-card backup too), or, with <paramref name="From"/> null,
/// those of Backups on this PC (<see cref="BackedUp"/>), written as <c>.psu</c> files at <paramref name="To"/>.
/// </summary>
public sealed record ExportChoice(CardTarget? From, IReadOnlyList<SaveRow> Saves, ExportPlace To) : CardChoice
{
    /// <summary>From Backups on this PC, the saves selected, each by its newest whole backup (<see cref="BackedUpSave.Newest"/>).</summary>
    public IReadOnlyList<BackedUpSave> BackedUp { get; init; } = [];
}

/// <summary>
/// Copy to…: the saves to write on <paramref name="To"/> (those already there, the same, and those left out aren't among
/// them), moved when <paramref name="DeleteAfter"/>.
/// </summary>
public sealed record CopyChoice(CopyFrom From, CardTarget To, IReadOnlyList<SaveRow> Saves, bool DeleteAfter) : CardChoice
{
    /// <summary>
    /// The saves chosen that are on the target already, the same, so aren't written: Copy to…'s news counts them (" 1 was
    /// there already, the same."); a move deletes them at the source.
    /// </summary>
    public IReadOnlyList<SaveRow> AlreadyThere { get; init; } = [];

    /// <summary>
    /// For one save of Backups on this PC, the backup picked in Copy to…'s "Backup" picker, which is what is copied;
    /// null for the newest of each.
    /// </summary>
    public SaveBackupRecord? Backup { get; init; }
}

/// <summary>Add from a file…: the saves to write on <paramref name="To"/>.</summary>
public sealed record AddChoice(CardTarget To, IReadOnlyList<SaveContent> Saves) : CardChoice;

/// <summary>
/// Delete…: the saves backed up first and then deleted (<paramref name="Readable"/>), and those deleted for good, which
/// can't be backed up (<paramref name="ForGood"/>).
/// </summary>
public sealed record DeleteChoice(CardTarget On, IReadOnlyList<SaveRow> Readable, IReadOnlyList<SaveRow> ForGood) : CardChoice
{
    /// <summary>
    /// The "for good" question the runner asks before it deletes <see cref="ForGood"/>; null when there are none, or when
    /// it was the plan's own question, so answered already.
    /// </summary>
    public CardQuestion? ForGoodQuestion { get; init; }

    /// <summary>
    /// The "for good" question as planned, asked by the runner or as the plan's own, which the runner asks again naming the
    /// whole card's backup once its third button made one; null when there are none.
    /// </summary>
    public CardQuestion? ForGoodAsked { get; init; }

    /// <summary>
    /// True when the plan's own "for good" question was answered with "Back up the whole card first": the runner backs up the
    /// whole card, then asks that question again naming the backup, before it deletes them.
    /// </summary>
    public bool BackUpWholeFirst { get; init; }

    /// <summary>What its job may say of the saves' backups: nothing with one among them that has none.</summary>
    public CardCancelKind CancelKind => ForGood.Count > 0 ? CardCancelKind.DeleteForGood : CardCancelKind.Delete;
}

/// <summary>Restore…: a backup put back on the card it came from.</summary>
public sealed record RestoreChoice(CardTarget Card, SaveBackupRecord Backup) : CardChoice;

/// <summary>
/// Put them back: the backups a delete of several saves made, each put back on the card
/// it came from, in the order deleted, as Restore… puts back a save no longer on its card.
/// </summary>
public sealed record PutBackChoice(CardTarget Card, IReadOnlyList<SaveBackupRecord> Backups) : CardChoice
{
    /// <summary>The saves the plan left out, each told with why as the news says it ("… was left out: …"), in the order deleted.</summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];
}

/// <summary>Format…, as the rules allowed it.</summary>
public sealed record FormatChoice(CardTarget Card, FormatVerdict Verdict) : CardChoice;

/// <summary>
/// Delete this card…: OPL's game card on the PS2's hard disk, its file's size and time as listed, who uses it as
/// the question said (each game's title as it named it), and whether it said that the card is empty, so not backed up.
/// </summary>
public sealed record DeleteCardChoice(CardTarget Card, long Size, DateTime? Modified, CardUse Use, bool Empty) : CardChoice;

/// <summary>Put it back after Delete this card…: the card back on the PS2's hard disk as it was, with the games' settings.</summary>
public sealed record PutCardBackChoice(OplHddCard Card, OplCardBack Back) : CardChoice;

/// <summary>Delete backups…: every backup of these saves on this PC, for good.</summary>
public sealed record DeleteBackupsChoice(IReadOnlyList<BackedUpSave> Saves) : CardChoice;

/// <summary>Keep a backup…: a backup of the save titled <paramref name="Title"/> kept for good, or no more when <paramref name="Keep"/> is false.</summary>
public sealed record KeepBackupChoice(SaveBackupRecord Backup, string Title, bool Keep) : CardChoice;

/// <summary>Delete this backup…: a whole card's backup, for good.</summary>
public sealed record DeleteWholeCardChoice(WholeCardRecord Backup) : CardChoice;

/// <summary>
/// C13-4: a drive card, or OPL's card on the PS2's hard disk, left only read, as a change to it that didn't finish
/// can't be undone (its backup can't be read, or no longer matches), used as it is (<see cref="DriveCard.AbandonAsync"/>,
/// <see cref="OplHddCard.AbandonAsync"/>).
/// </summary>
public sealed record AbandonChoice(CardTarget Card, CardJobRecord Job) : CardChoice
{
    /// <summary>
    /// For a drive card only its record names (K1), what becomes of the change's backup as it is now: kept under WHOLE-CARD BACKUPS
    /// when it reads, none when it is gone, nothing done while another program holds it.
    /// </summary>
    public AbandonBackup Backup { get; init; }
}

/// <summary>What using a card as it is does with the backup of its change that didn't finish, by that backup as it is now.</summary>
public enum AbandonBackup
{
    /// <summary>It reads: it is kept as a whole card under WHOLE-CARD BACKUPS.</summary>
    Kept,

    /// <summary>Its file is gone: nothing is kept.</summary>
    Gone,

    /// <summary>Another program holds it, or it can't be read now: nothing changes until it can.</summary>
    Unreadable,
}

/// <summary>
/// C13-13: a memory card's change that didn't finish, a save's or a format's, whose record
/// waits at each Connect as Loadout can't tell what it left, left as it is: its record closes, and nothing on the card
/// changes; a format's whole-card backup stays, and can then be deleted.
/// </summary>
public sealed record LeaveRecordChoice(CardJobRecord Job) : CardChoice;
