using Loadout.Bay;

namespace Loadout.Cards;

/// <summary>
/// A card the Memory cards tab lists and changes: a memory card in the PS2, OPL's game card on its hard disk or on a drive,
/// a PCSX2 card, or a whole-card backup (only read). Folder names are the card's, a byte a character (Latin-1).
/// </summary>
public interface ICard
{
    /// <summary>The card, as backups and card jobs name it.</summary>
    CardSource Source { get; }

    /// <summary>What the card is, which decides the rules that apply to it.</summary>
    CardKind Kind { get; }

    /// <summary>
    /// This card for a job whose question was made from <paramref name="read"/>: whatever is read of the card meanwhile, its
    /// changes are checked against that read alone. Itself for a card that checks nothing
    /// against the tab's last read.
    /// </summary>
    ICard AsRead(CardRead read) => this;

    /// <summary>The card itself, whatever read a copy of it is frozen to (<see cref="AsRead"/>): the same object for one card.</summary>
    ICard Itself => this;

    /// <summary>The card as it is now: its state, room, saves (each top folder a row), facts, and why it is only read.</summary>
    Task<CardRead> ReadAsync(CancellationToken ct);

    /// <summary>
    /// Reads the saves in <paramref name="folders"/>, one after the other (over one connection on the PS2's cards), giving
    /// each to <paramref name="eachSave"/>: its contents, or why it can't be copied (a save with a folder inside, one that
    /// doesn't read whole, one that isn't there).
    /// </summary>
    Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct);

    /// <summary>The whole card, for a whole-card backup (<see cref="WholeRead"/>).</summary>
    Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct);

    /// <summary>
    /// Makes the changes, in order. Throws <see cref="CardChangedException"/> when the card isn't as it was read (nothing
    /// changed then), <see cref="CardNoRoomException"/> for a save that doesn't fit, and
    /// <see cref="CardTakenOutException"/> when the card went away while it was changed.
    /// </summary>
    Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct);

    /// <summary>
    /// Makes the card an empty one of the same size. <paramref name="backupFile"/> is the whole-card backup a real card's
    /// format record names; a card image keeps its own.
    /// </summary>
    Task FormatAsync(string? backupFile, CancellationToken ct);

    /// <summary>
    /// As <see cref="FormatAsync(string?, CancellationToken)"/>, but a card on this PC formats only while it is still the
    /// card its whole read gave <paramref name="sign"/> for (<see cref="WholeRead.Sign"/>), else throws
    /// <see cref="CardChangedException"/>, nothing changed: it changed after its backup. A null sign,
    /// and a card that keeps none, format as the other.
    /// </summary>
    Task FormatAsync(string? backupFile, string? sign, CancellationToken ct) => FormatAsync(backupFile, ct);
}

/// <summary>A save read for a copy: its contents, or the reason it can't be copied.</summary>
public sealed record SaveRead(string Folder, SaveContent? Save, string? Problem)
{
    /// <summary>
    /// True when the read met a card swapped meanwhile (Loadout Bay's swap status): <see cref="Problem"/> says so, and a
    /// card's reads stop there (<see cref="RealCard.ReadSavesAsync"/>).
    /// </summary>
    internal bool Swapped { get; init; }

    /// <summary>
    /// What did read of a save on a memory card one file of which read less far than it lists, on a card with a read fault
    /// (<see cref="Ps2CardReader.ReadSaveAsync"/>): <see cref="Save"/> is null then, as nothing may take it for the save. Only
    /// the put-right does anything with it, keeping the part of a save a cut left apart before it is deleted
    /// (<see cref="CardPutRight.ResolveAsync"/>), and <see cref="OrKnownPart"/>.
    /// </summary>
    internal SaveContent? Part { get; init; }

    /// <summary>The <see cref="Part"/> as the put-right notes it (<see cref="Ps2CardReader.PartKeyOf"/>); null without one.</summary>
    internal string? PartKey { get; init; }

    /// <summary>
    /// This read for a job that backs the save up before it deletes or replaces it, or keeps its backups: the read itself; or,
    /// of a save that read in <see cref="Part"/> alone, with that part as its <see cref="Save"/> once the put-right has noted
    /// that very part as incomplete (<see cref="PartKey"/>, also its folder as it lists), as of the copy a card taken out cut
    /// short, which never reads whole: the backup of it is kept apart. A game that saved there since changed the listing, and
    /// is refused. Never for a copy's source or an export, which take whole saves alone.
    /// </summary>
    internal SaveRead OrKnownPart(Func<string, bool>? isIncomplete) =>
        Save is null && Part is not null && PartKey is { } key && isIncomplete?.Invoke(key) == true ? this with { Save = Part, Problem = null } : this;

    /// <summary>
    /// This read for a job that takes whole saves alone, a copy or an export: a save that read in such a part
    /// (<see cref="OrKnownPart"/>) says that it may be incomplete, as nothing is wrong with its card.
    /// </summary>
    internal SaveRead OrWhyPart(Func<string, bool>? isIncomplete) =>
        Save is null && OrKnownPart(isIncomplete).Save is not null ? this with { Problem = CardTexts.MayBeIncomplete } : this;

    /// <summary>
    /// True when the card itself, its file, couldn't be read for this save: <see cref="Problem"/> then says why in Loadout's
    /// words (<see cref="CardTexts.WindowsFailure"/>), which a save left out as the one there can't be backed up first gives
    /// too.
    /// </summary>
    public bool CardFailed { get; init; }

    /// <summary>
    /// Windows' own words for the card's file it couldn't read, for Logs only: <see cref="Problem"/> says it plainly when
    /// Loadout has no words of its own for that failure; null for any other read.
    /// </summary>
    public string? WindowsSaid { get; init; }

    /// <summary>
    /// A save's read when the card's file itself couldn't be read (<paramref name="failure"/>, Windows'): marked
    /// <see cref="CardFailed"/>, why in Loadout's words (<see cref="CardTexts.WindowsFailure"/>, else
    /// <see cref="CardTexts.CouldntReadFile"/>), Windows' own text kept for Logs (<see cref="WindowsSaid"/>).
    /// </summary>
    internal static SaveRead CardFileUnread(string folder, Exception failure, string card) =>
        new(folder, null, CardTexts.WindowsFailure(failure, card, reading: true) ?? CardTexts.CouldntReadFile(card)) { CardFailed = true, WindowsSaid = failure.Message };
}

/// <summary>
/// A whole card for its backup: a card image as it is, also one whose check fails or that isn't a card (the backup gives it
/// its ECC, or keeps it raw); a real card's built as a <c>.ps2</c>, folders inside saves included, the saves that couldn't
/// be read left out and named in <paramref name="Unread"/> with why. <paramref name="Saves"/> counts the card's top folders.
/// </summary>
public sealed record WholeRead(byte[] Image, int Saves, IReadOnlyList<(string Title, string Why)> Unread)
{
    /// <summary>
    /// The card as this read found it, so a format after its backup can tell it changed meanwhile: a card file's SHA-256
    /// (lower-case hex), a folder card's listing of its files with their sizes and times; null for a card that keeps none.
    /// </summary>
    public string? Sign { get; init; }

    /// <summary>
    /// The saves of <see cref="Unread"/> that read less far than they list, on a memory card in the PS2: each one's place there
    /// and its folder. One may be what a card taken out left of a copy, with nothing wrong with the card
    /// (<see cref="SaveRead.OrKnownPart"/>).
    /// </summary>
    internal IReadOnlyList<(int At, string Folder)> Short { get; init; } = [];
}

/// <summary>What a slot or a card image holds.</summary>
public enum CardState
{
    /// <summary>A PS2 memory card Loadout reads.</summary>
    Ready,

    /// <summary>No card in the slot.</summary>
    NoCard,

    /// <summary>A PS2 card that isn't formatted.</summary>
    NotFormatted,

    /// <summary>A PlayStation card.</summary>
    PlayStation,

    /// <summary>A card, or a file, Loadout can't read: <see cref="CardRead.Problem"/> says why.</summary>
    CantRead,
}

/// <summary>A file in a save: its name (a byte a character), size, and modified time (UTC), when the card keeps one.</summary>
public sealed record SaveRowFile(string Name, long Size, DateTime? Modified);

/// <summary>
/// An entry of a save's tree as its card lists it: its path below the save (<c>DATA/x.bin</c>, a byte a character), a
/// folder's ending in '/' with no size, a file's with its size.
/// </summary>
public sealed record SaveTreeEntry(string Path, long? Size);

/// <summary>
/// A top folder of a card, as the save list shows it: its <c>icon.sys</c> (null without one, or for one Loadout can't
/// read: <see cref="Files"/> tells which), the room it takes in KB, when it was saved (UTC), its files, and a problem that
/// keeps it from being copied. The PS2's browser shows a folder whose files have no <c>icon.sys</c> as Corrupted Data.
/// </summary>
public sealed record SaveRow(string Folder, IconSys? Sys, int Kb, DateTime? Modified, IReadOnlyList<SaveRowFile> Files, string? Problem)
{
    /// <summary>What it holds (<see cref="SaveContent.ContentHash"/>), for every save of a card image or folder card that reads whole; null for a real card's and a listed OPL card's, which are only listed.</summary>
    public string? ContentHash { get; init; }

    /// <summary>
    /// True for a save with a folder inside: it is listed, never copied, moved, replaced or restored, deleted only through
    /// the "for good" question, and kept whole in a whole-card backup.
    /// </summary>
    public bool HoldsFolder { get; init; }

    /// <summary>False when Loadout can't delete it.</summary>
    public bool CanDelete { get; init; } = true;

    /// <summary>
    /// For a save with a folder inside on a memory card in the PS2, every file and folder in it as the card lists them; null
    /// for another, and for one part of which couldn't be listed. A whole-card backup built from reads holds such a save
    /// only with this same tree.
    /// </summary>
    public IReadOnlyList<SaveTreeEntry>? Tree { get; init; }

    /// <summary>
    /// True for the second or a later folder of one name on its card (a card only another program makes). A card gives a save
    /// by its folder's name, so only the first is ever read: this one is listed with why (<see cref="Problem"/>) and with
    /// nothing of the first's, and no action takes it.
    /// </summary>
    public bool SharesName { get; init; }

    /// <summary>
    /// True for a save Loadout knows may be incomplete, as a change to it didn't finish (<see cref="IncompleteSaves"/>): the list says
    /// so, and what is asked and told of it.
    /// </summary>
    public bool Incomplete { get; init; }

    /// <summary>The title such a save had when its change was cut, which its own <c>icon.sys</c> may be missing to give: the one the questions about it used; null for none.</summary>
    public string? NotedTitle { get; init; }

    /// <summary>
    /// For a save on a memory card in the PS2, its folder as listed (<see cref="Ps2CardReader.ListedKeyOf"/>), by which a part a cut left is
    /// known again without reading it; null for the others.
    /// </summary>
    internal string? ListedKey { get; init; }
}

/// <summary>
/// A card as read: its state, free room and room when empty in KB (null when unknown), its saves, its facts for the rules
/// (null when it can't be read), why it is only read (null when it can be changed), and a problem (why it can't be read, or
/// why its check failed, for the log).
/// </summary>
public sealed record CardRead(CardState State, int? FreeKb, int? TotalKb, IReadOnlyList<SaveRow> Saves, CardFacts? Facts, string? ReadOnlyReason, string? Problem)
{
    /// <summary>
    /// True for a card that reads and holds nothing at all: no save, and no file beside them. Never for one whose check fails
    /// (<see cref="Problem"/>): it may hold saves it doesn't list, as when the PS2 went off while the block of its top folder was
    /// written, which the PS2's card driver is meant to put back.
    /// </summary>
    public bool IsEmpty => State == CardState.Ready && Problem is null && Saves.Count == 0 && Facts is not { RootFiles.Count: > 0 };

    /// <summary>
    /// True for a card whose check fails and that lists no save: what is on it can't be told, so no text of it says "no saves"
    /// nor counts them, on the PS2, on a drive or in a whole-card backup.
    /// </summary>
    public bool Unlisted => State == CardState.Ready && Problem is not null && Saves.Count == 0;

    /// <summary>
    /// For PCSX2's folder card whose room isn't one free figure: the KB its saves take on this PC, the root's entries among
    /// them. Set when it holds more than PCSX2 loads for one game (<see cref="FreeKb"/> null then, as each game sees its own
    /// folders and the PS2's, up to <see cref="TotalKb"/>), and for one PCSX2 hasn't formatted whose folder holds saves,
    /// which PCSX2 loads none of; null otherwise.
    /// </summary>
    public int? OnThisPcKb { get; init; }

    /// <summary>
    /// True for a PCSX2 card in its slot that couldn't be read just now, as PCSX2 wrote it while Loadout read it (two reads
    /// that differ while PCSX2 runs, G1 and H1): told as "can't be read right now", never as a file that isn't a card (M9).
    /// </summary>
    public bool ForNow { get; init; }

    /// <summary>
    /// True for PCSX2's folder card in its slot whose files PCSX2 holds while it runs, sharing them with no other program
    /// (PCSX2 2.8.2): it can't be read until PCSX2 lets them go, so it is told once as "PCSX2 is using it",
    /// with no saves listed, and only read (<see cref="CardTexts.Pcsx2Running"/>, M12).
    /// </summary>
    public bool InUse { get; init; }

    /// <summary>
    /// True for a PCSX2 card PCSX2 holds as it was read: PCSX2 runs, and its settings put the card in one of its slots. A fact
    /// of the read, whatever other reason it has first (<see cref="ReadOnlyReason"/>: a check that fails, or a multi-install while
    /// its gate is shut): the pane shows M12's line and Format… is off for it (<see cref="CardRules.Format"/>). Each write asks again as it begins.
    /// </summary>
    public bool Pcsx2Holds { get; init; }

    /// <summary>
    /// True for OPL's card on the PS2's hard disk while it isn't known which partition OPL uses, and this one may be the one it left: it
    /// is only read, and not deleted either, with why in <see cref="ReadOnlyReason"/> (<see cref="LoadoutBayClient.WhyOplWaitsAsync"/>).
    /// </summary>
    public bool WaitsForOpl { get; init; }

    /// <summary>
    /// True for a card only an open record of a change that didn't finish names, as its file (or a drive's <c>VMC</c> folder)
    /// isn't there (C15-3; <see cref="CardActions.MissingRead"/>): nothing of it is read, and it is only listed so that its way
    /// out can be reached.
    /// </summary>
    public bool Missing { get; init; }
}

/// <summary>How far a card job is: <paramref name="Done"/> of <paramref name="Of"/>, and what it is at now.</summary>
public sealed record CardStep(int Done, int Of, string Current)
{
    /// <summary>
    /// True once OPL's card on the PS2's hard disk failed its one write and is being put back as it was, a whole write and
    /// read again (G10): the job's busy line says so (<see cref="CardTexts.PuttingBack"/>), with closing's own wait.
    /// <see cref="Done"/> doesn't count then.
    /// </summary>
    public bool PuttingBack { get; init; }
}

/// <summary>
/// The card isn't as Loadout read it (another card, other saves, PCSX2 started, a check that fails now), so nothing was
/// changed. The message says why, for the log.
/// </summary>
public sealed class CardChangedException(string message, Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>
    /// True when PCSX2 or another program holds the card now, so its write was refused: a PCSX2 card put in one of its slots
    /// since it was read, or a card file another program has open, while PCSX2 runs;
    /// the message is the reason the news gives (<see cref="CardTexts.CardHeld"/>).
    /// </summary>
    public bool Held { get; init; }
}

/// <summary>
/// The card went away while it was changed: <see cref="Done"/> names the saves done before, <see cref="Current"/> what was
/// being written (a save, or the card for a card image's one write). The card job's record stays for the put-right. A drive's
/// card whose drive was taken out before anything was changed (<see cref="BeforeChange"/>) says so instead: no record was
/// opened, and the job tells M19 with nothing done. <paramref name="message"/> is for the log; null gives the
/// change's own words.
/// </summary>
public sealed class CardTakenOutException(IReadOnlyList<string> done, string current, Exception? innerException = null, string? message = null)
    : Exception(message ?? "The card went away while Loadout was changing it.", innerException)
{
    public IReadOnlyList<string> Done { get; } = done;

    public string Current { get; } = current;

    /// <summary>
    /// True when the card went before anything on it was changed, as a drive taken out between a job's read and its write:
    /// nothing was written and no record kept, so there is nothing to put right.
    /// </summary>
    public bool BeforeChange { get; init; }
}

/// <summary>
/// The connection to Loadout Bay was lost, or a reply never came, while a change of a card on the PS2 only read it, before
/// anything was sent and before its record opened: the card is as it was. The job tells it with its
/// words for an end that changed nothing ("Nothing was copied" / "Loadout couldn't read memory card 2: …"), never as a
/// connection lost while writing. Loadout Bay's failure, whose message this carries, is inside.
/// </summary>
public sealed class CardReadLostException(Loadout.Bay.LoadoutBayException lost) : IOException(lost.Message, lost);

/// <summary>
/// The one rule the card job runner, the automatic backup and the Memory cards tab's plans share for what stops a save or a
/// card: why a save can't be copied, moved or backed up, and which exceptions are a card's or this PC's failure, told as
/// their news.
/// </summary>
public static class CardFailure
{
    /// <summary>A card's or this PC's failure, told as news; a cancel isn't one, nor a misuse (<see cref="ArgumentException"/>).</summary>
    public static bool Is(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or NotSupportedException
            or LoadoutBayException or CardChangedException or CardTakenOutException or CardNoRoomException or SaveBackupException;

    /// <summary>Why a save of a card can't be copied, moved or backed up: its problem, or a folder inside; null when it can.</summary>
    public static string? WhyNot(SaveRow row) => row.Problem ?? (row.HoldsFolder ? CardTexts.HoldsFolder : null);
}

/// <summary>
/// A memory card in the PS2 with two saves of one folder name, whose whole card Loadout can't back up: Loadout Bay gives a save
/// by its name, so the backup would hold the first twice. Its message is <see cref="CardTexts.WholeCardSameName"/>.
/// </summary>
public sealed class CardSameNamesException() : InvalidOperationException(CardTexts.WholeCardSameName);

/// <summary>A save doesn't fit: it needs <see cref="NeededKb"/>, and the card has <see cref="FreeKb"/> free. Nothing was changed.</summary>
public sealed class CardNoRoomException(string save, int neededKb, int freeKb)
    : Exception("A save doesn't fit in the card's free room.")
{
    /// <summary>The save's title.</summary>
    public string Save { get; } = save;

    public int NeededKb { get; } = neededKb;

    public int FreeKb { get; } = freeKb;

    /// <summary>
    /// True on PCSX2's folder card holding more than one game sees: the figures are the room of the save's game, as PCSX2
    /// loads such a card one game at a time (<see cref="Pcsx2FolderCard.RoomFor"/>).
    /// </summary>
    public bool PerGame { get; init; }
}
