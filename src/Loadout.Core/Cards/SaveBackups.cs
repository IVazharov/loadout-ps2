using System.Globalization;
using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using Microsoft.Data.Sqlite;

namespace Loadout.Cards;

/// <summary>
/// A backup on this PC that failed: the folder can't be made or written, the copy didn't read back as it
/// was written or couldn't be recorded, or a <c>.psu</c> can't hold the save. The message says why. Nothing of that backup is
/// left in the folder, and no file is left without its record, so whatever was to follow it (a delete, a replace, a format)
/// mustn't happen.
/// </summary>
public sealed class SaveBackupException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>A save's backup: the new file, or <paramref name="Same"/> with the newest backup's file when that holds the save already.</summary>
public sealed record BackupOutcome(bool Same, string File);

/// <summary>A save Backups on this PC lists: one for each folder and card it came from, by its newest backup, with how many it has.</summary>
public sealed record BackedUpSave(string Folder, string Title, CardSource Source, SaveBackupRecord Newest, int Count)
{
    /// <summary>How many of its backups the user keeps for good, which Delete backups…'s question says first.</summary>
    public int Kept { get; init; }

    /// <summary>Why Keep a backup… is off for it (<see cref="CardActions.KeepOff"/>); null while one of its backups can be kept for good, or is.</summary>
    public string? KeepOff { get; init; }
}

/// <summary>What Backups on this PC holds: its saves, their backups, and the bytes of its files, whole cards among them.</summary>
public sealed record SaveBackupTotals(int Saves, int Backups, long Bytes);

/// <summary>
/// Backups on this PC, in the saves folder (<see cref="AppSettings.SavesFolderOrDefault"/>): a <c>.psu</c> for each backup of
/// a save in a folder named by its game (<c>Kingdom Hearts II\BASLUS-21005KH2S00 · 2026-11-27 14.05.psu</c>, by when the game
/// saved it), and whole cards in <c>Whole cards</c> as <c>.ps2</c> with ECC (<c>Memory card 1 · 2026-11-27 14.05.ps2</c>, by
/// when the backup was made). Every file is written new under a name no listing takes (<see cref="BackupFiles.WriteNew"/>),
/// read back, given its own free name (" (2)" and on) and only then recorded; a save a backup from that card holds already
/// gets no new file, and that backup counts as the newest. The newest 5 contents of each save from each card, one file each,
/// and its first, are kept, with those the user keeps for good (<see cref="Keep"/>) beside them, and any a card job
/// still names, or that holds a save a job puts on a card or was cut as it wrote (<see cref="Use"/>); whole cards until the
/// user deletes them. Which card a backup came from is in the database; a file there without a record still lists, from a card Loadout doesn't know. A
/// record whose file the user deleted is dropped when the folder is listed, but never while the folder itself can't be found
/// (a drive taken out), and a record follows its own file when the whole folder moved. One call runs at a time, and a keep
/// waits while the backups move (<see cref="MoveAsync"/>).
/// </summary>
/// <param name="store">The records.</param>
/// <param name="jobs">The card jobs, whose own backups list as whole cards while they are open.</param>
/// <param name="folder">The saves folder, read at each call, as Settings may change it; one that isn't a full path is none.</param>
/// <param name="titleOf">Loadout's title for a disc ID, which names a game's folder.</param>
/// <param name="clock">The time a backup is made, and this PC's time zone for its name.</param>
public sealed class SaveBackups(SaveBackupStore store, CardJobs jobs, Func<string> folder, Func<DiscId, string?> titleOf, TimeProvider clock)
{
    /// <summary>The folder of the whole cards' backups, in the saves folder.</summary>
    public const string WholeCardsFolder = "Whole cards";

    private const int NewestKept = 5;
    private const string PsuExtension = SaveExport.Extension;
    private const string CardExtension = ".ps2";
    private const string RawExtension = ".bin";
    private const string IconSysName = "icon.sys";

    // The most a .psu Loadout reads holds, its entries and padding aside; and a card's file at its largest, with ECC.
    private const long MostPsuBytes = 2L * SaveFileReader.MostBytes;
    private const long MostCardBytes = 64L * 1024 * 1024 / McLayout.PageBytes * (McLayout.PageBytes + McLayout.SpareBytes);

    // One call at a time, so a listing neither deletes a file another call is still writing nor takes it for one without a
    // record. A move holds it for each file in turn, and a keep waits on it (Monitor.Wait) while a move runs.
    private readonly object _gate = new();

    // True while a move runs, from its list of the files it moves until it is over: every keep waits for it.
    private bool _moving;

    // The last move that went through, from the saves folder Settings named to the new one: until Settings names the new
    // folder, which the caller does next, the backups' folder is the new one.
    private (string From, string To)? _moved;

    // Where the last move took each whole card's file, by its full path before (C17-10): a delete with a record listed
    // before the move, which waited it out, deletes the file where it is now.
    private readonly Dictionary<string, string> _cardsMoved = new(StringComparer.OrdinalIgnoreCase);

    // What running jobs put on a card, or may (Use): no trim takes a backup that holds one of those saves.
    private readonly List<InUse> _inUse = [];

    /// <summary>
    /// Why nothing may be kept in a folder now, as its drive "is being prepared for the PS2"; null when it may. Asked of the saves folder
    /// before each backup, one found there already included, on whichever thread makes it: whoever then deletes or replaces the save or
    /// the card gets the <see cref="SaveBackupException"/> and leaves it.
    /// </summary>
    public Func<string, string?>? FolderHeld { get; set; }

    /// <summary>Called with each file just written, before it is read back: tests change it there.</summary>
    internal Action<string>? AfterWrite { get; set; }

    /// <summary>Called with each backup's file once it has its name, before it is recorded: tests list the folder there.</summary>
    internal Action<string>? BeforeRecord { get; set; }

    /// <summary>Called in a listing once the records are read, before the folder is looked through for files without one: tests write a backup there.</summary>
    internal Action? BeforeScan { get; set; }

    /// <summary>Called with a backup's file the trim found may go, before its record does: tests keep it there, as another Loadout would.</summary>
    internal Action<string>? BeforeTrim { get; set; }

    /// <summary>Called with a trimmed backup's file once its record is gone, before it is deleted: tests stop there, as a crash would.</summary>
    internal Action<string>? BeforeTrimDelete { get; set; }

    /// <summary>
    /// Backs up a save from <paramref name="source"/>, or finds a backup of it from that card holds it already, whichever it is
    /// (<see cref="BackupOutcome.Same"/>, by <see cref="SaveContent.ContentHash"/>, whatever its times and its files' order; a
    /// backup whose file doesn't read as it now doesn't count): no new file then, and that backup
    /// counts as the newest, its file, its name and its marks as they are. The game's folder is Loadout's title for the disc ID
    /// in the save's folder name, else <paramref name="iconTitle"/> (the save's <c>icon.sys</c> title when null), else the
    /// folder's name; each cleaned for Windows (<see cref="BackupFiles.PcName"/>). A new backup trims the backups of that save
    /// from that card to the newest 5 contents, one file each, and the first; one found again deletes only older copies of a
    /// content, so no content goes but for a new one. Never deleted: one the user keeps for good, one a card job names or that
    /// holds the save it was writing, one that holds a save a running job puts on a card (<see cref="Use"/>), one whose file
    /// holds something else now or can't be read, nor one from a card Loadout doesn't know; a backup that may be incomplete
    /// trims none. Throws
    /// <see cref="SaveBackupException"/>, and only that, when a <c>.psu</c> can't hold the save (a folder in it, a name a
    /// card's format can't hold), the saves folder isn't a full path, or the write, its read-back or its record fails.
    /// </summary>
    public BackupOutcome BackUp(SaveContent save, CardSource source, string? iconTitle)
    {
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(source);
        lock (_gate)
        {
            ReadyToKeep();
            return Recorded(() => BackUpSave(save, source, iconTitle));
        }
    }

    /// <summary>
    /// The automatic backup's <see cref="BackUp"/> (G5): a save whose newest backup, from whichever card, holds it already (by
    /// <see cref="SaveContent.ContentHash"/>, its file reading as it), as a save copied or moved to another card does, isn't
    /// backed up again (<see cref="BackupOutcome.Same"/>, with that backup's file). A backup that may be incomplete, made since,
    /// doesn't count for a whole save. Else it is <see cref="BackUp"/>, which finds any backup from that card that holds it.
    /// Card jobs keep <see cref="BackUp"/>, as Restore… and the put-right find a job's backup by the card it came from.
    /// </summary>
    public BackupOutcome BackUpUnlessKept(SaveContent save, CardSource source, string? iconTitle)
    {
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(source);
        lock (_gate)
        {
            ReadyToKeep();
            // The newest from this card is found again by BackUpSave, which makes it the newest and trims as any backup does.
            return Recorded(() =>
                NewestFor(save, Known().Where(record => record.Folder == save.Folder)) is { } newest && !SameCard(newest.Source, source)
                    && SameContents(newest.ContentHash, save.ContentHash) && Reads(newest) is not null
                    ? new BackupOutcome(true, newest.File)
                    : BackUpSave(save, source, iconTitle));
        }
    }

    /// <summary>
    /// Says that a job puts these saves on a card, each by its folder and <see cref="SaveContent.ContentHash"/>, from before it
    /// reads them until it is over and disposes the result: no trim deletes a backup that holds one of them meanwhile, not the
    /// one of a backup the job makes on its way (the save on the card it replaces) nor an automatic backup's beside it, so a job
    /// that fails, is cancelled or is refused leaves it on this PC. After that the next backup's trim takes it as any other. By
    /// contents, so it holds wherever the file is since it was listed, and for a backup's file chosen in Add from a file…, too.
    /// Those backups' files are also held open for reading, which keeps another Loadout's trim from deleting one (it then puts
    /// the record back), until the result is disposed or this Loadout ends; everything of Loadout's own reads them all the same,
    /// and a Settings move takes them along. A file or a database that can't be opened now stops nothing: the file just isn't
    /// held open.
    /// </summary>
    public IDisposable Use(params IReadOnlyList<(string Folder, string ContentHash)> saves)
    {
        ArgumentNullException.ThrowIfNull(saves);
        lock (_gate)
        {
            return InUseNow(saves, known => known.Where(record => saves.Contains((record.Folder, record.ContentHash))));
        }
    }

    /// <summary>
    /// Says, as <see cref="Use"/>, that a job may put any backup of a save from a card back on one: those <see cref="Of"/> gives,
    /// which Restore…'s and Copy to…'s picker list, from before its plan lists them, so none is gone once the user has picked.
    /// </summary>
    public IDisposable UseAllOf(string folder, CardSource source)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(source);
        lock (_gate)
        {
            return InUseNow([], known => known.Where(record => record.Folder == folder && SameCard(record.Source, source)));
        }
    }

    /// <summary>
    /// Says, as <see cref="Use"/>, which backups Copy to… from Backups on this PC may copy of the saves selected: every backup of
    /// one save, as it lists them all (<see cref="UseAllOf"/>), or the newest of each of several.
    /// </summary>
    public IDisposable UseToCopy(IReadOnlyList<BackedUpSave> saves)
    {
        ArgumentNullException.ThrowIfNull(saves);
        return saves is [var one] ? UseAllOf(one.Folder, one.Source) : Use([.. saves.Select(save => (save.Folder, save.Newest.ContentHash))]);
    }

    /// <summary>
    /// Notes that <paramref name="save"/> is known to be incomplete: what a copy to a memory card left when it was cut short,
    /// by its <see cref="SaveContent.ContentHash"/>, so its backups are marked
    /// <see cref="SaveBackupRecord.Incomplete"/> (never offered to go back, never among the newest 5 nor the first), which Back
    /// up and the automatic backup make of it, kept apart. A folder with no file is noted
    /// too: it is never a whole save. With the title it had (<paramref name="title"/>), as its own <c>icon.sys</c> may
    /// be missing. Throws <see cref="SaveBackupException"/> when the note can't be kept.
    /// </summary>
    public void MarkIncomplete(SaveContent save, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(save);
        MarkIncomplete(save, save.ContentHash, title);
    }

    /// <summary>
    /// Notes the same by another <paramref name="key"/>: of a part the card reads no further than <paramref name="part"/>
    /// (<see cref="Ps2CardReader.PartKeyOf"/>), which <see cref="ToKeep"/> goes by; or of the save as its memory card lists it
    /// (<see cref="Ps2CardReader.ListedKeyOf"/>), by which the list knows it.
    /// </summary>
    internal void MarkIncomplete(SaveContent part, string key, string? title)
    {
        try
        {
            store.MarkIncomplete(key, part.Folder, clock.GetUtcNow(), title);
        }
        catch (SqliteException ex)
        {
            throw new SaveBackupException(ex.Message, ex);
        }
    }

    /// <summary>True when <paramref name="save"/> is known to be incomplete (<see cref="MarkIncomplete"/>); false when that can't be read.</summary>
    public bool IsIncomplete(SaveContent save)
    {
        ArgumentNullException.ThrowIfNull(save);
        return save.HoldsNoFile || IsIncomplete(save.ContentHash);
    }

    /// <summary>
    /// True when the save that holds <paramref name="contentHash"/> is known to be incomplete (<see cref="MarkIncomplete"/>),
    /// and for a folder with nothing in it (<see cref="SaveContent.EmptyHash"/>, C1); false when that can't be read.
    /// </summary>
    public bool IsIncomplete(string contentHash)
    {
        ArgumentNullException.ThrowIfNull(contentHash);
        if (string.Equals(contentHash, SaveContent.EmptyHash, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        try
        {
            return store.IsIncomplete(contentHash);
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>The saves noted as incomplete, for the card list's reads; none when they can't be read.</summary>
    public IncompleteSaves Incomplete()
    {
        try
        {
            return store.IncompleteNotes() is { Count: > 0 } notes ? new IncompleteSaves(notes) : IncompleteSaves.None;
        }
        catch (SqliteException)
        {
            return IncompleteSaves.None;
        }
    }

    /// <summary>
    /// True when a save of this folder was ever noted as incomplete, so the one on a card, only listed, has to be read to tell
    /// whether it is that one (<see cref="IsIncomplete(SaveContent)"/>); false when that can't be read.
    /// </summary>
    internal bool HasIncomplete(string folder)
    {
        try
        {
            return store.HasIncomplete(folder);
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>
    /// What a read gives to back up (<see cref="SaveRead.OrKnownPart"/>): the save, or the part of one known to be incomplete
    /// that the card gives; null for any other that didn't read whole.
    /// </summary>
    internal SaveContent? ToKeep(SaveRead? read) => read?.OrKnownPart(IsIncomplete).Save;

    /// <summary>
    /// True when a backup on this PC holds a save of these contents whole (<see cref="SaveContent.ContentHash"/>, from any card):
    /// its file reads as the save it recorded, and it isn't one of a save known to be incomplete.
    /// </summary>
    public bool HoldsWhole(string contentHash)
    {
        ArgumentNullException.ThrowIfNull(contentHash);
        lock (_gate)
        {
            return Known().Any(record => !record.Incomplete && string.Equals(record.ContentHash, contentHash, StringComparison.OrdinalIgnoreCase) && Reads(record) is not null);
        }
    }

    /// <summary>
    /// The save a backup of <paramref name="folder"/> from any card holds when it holds <paramref name="contentHash"/>, the
    /// newest whose file reads as it; null for none.
    /// </summary>
    public SaveContent? Holding(string folder, string contentHash)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(contentHash);
        lock (_gate)
        {
            try
            {
                return Known().Where(record => record.Folder == folder && SameContents(record.ContentHash, contentHash)).Select(Reads).FirstOrDefault(save => save is not null);
            }
            catch (SqliteException)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Backs up a whole card in <c>Whole cards</c>, named by <see cref="CardSource.FileStem"/> and the time: a card image as a
    /// <c>.ps2</c> with ECC (<see cref="McImage.WithEcc"/>), whether its check passes or not, with its <paramref name="saves"/>;
    /// a file that isn't a card as it is, as a <c>.bin</c>, with none. Its record keeps the SHA-256 of <paramref name="image"/> and,
    /// for a card that is then deleted, who used it (<paramref name="usedBy"/>), for Put it back….
    /// Throws <see cref="SaveBackupException"/>, and only that,
    /// when the saves folder isn't a full path, or the write, its read-back or its record fails.
    /// </summary>
    public WholeCardRecord BackUpWholeCard(byte[] image, CardSource source, int saves, WholeCardReason reason, OplCardUsedBy? usedBy = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(saves);
        lock (_gate)
        {
            ReadyToKeep();
            return Recorded(() => KeepWholeCard(image, source, saves, reason, null, usedBy));
        }
    }

    /// <summary>
    /// Keeps a card job's own backup of the card as a whole-card backup from before a change that didn't finish
    /// (<see cref="WholeCardReason.CutChange"/>), read back, then closes the job. Throws <see cref="SaveBackupException"/>
    /// when that fails, or when the job's backup is no longer the card its <see cref="CardJobRecord.OldHash"/> names, the job
    /// left open; and <see cref="ArgumentException"/> for a job without a backup of its own.
    /// </summary>
    public WholeCardRecord KeepJobBackup(CardJobRecord job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!jobs.HasOwnBackup(job))
        {
            throw new ArgumentException("The job has no backup of its own.", nameof(job));
        }

        lock (_gate)
        {
            ReadyToKeep();
            byte[] image;
            try
            {
                image = File.ReadAllBytes(job.BackupFile!);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new SaveBackupException(ex.Message, ex);
            }

            if (job.OldHash is not null && !string.Equals(Convert.ToHexStringLower(SHA256.HashData(image)), job.OldHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new SaveBackupException("Loadout's copy of the card from before the change has changed since it was made.");
            }

            return Recorded(() =>
            {
                var card = KeepWholeCard(image, job.Source, SavesOn(image).Saves, WholeCardReason.CutChange, job.Id);
                jobs.Close(job);
                return card;
            });
        }
    }

    /// <summary>
    /// The backups of one save from one card (by its kind and key, as <see cref="CardSource.Is"/>; a card Loadout doesn't
    /// know gives those from such cards), newest first and its first backup last, each read again:
    /// <see cref="SaveBackupRecord.Usable"/> is false for one whose file no longer holds the save it recorded.
    /// </summary>
    public IReadOnlyList<SaveBackupRecord> Of(string folder, CardSource source)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(source);
        lock (_gate)
        {
            var backups = Known()
                .Where(record => record.Folder == folder && SameCard(record.Source, source))
                .Select(record => record with { Usable = Reads(record) is not null })
                .ToList();
            return [.. backups.Where(record => !record.IsFirst), .. backups.Where(record => record.IsFirst)];
        }
    }

    /// <summary>
    /// <see cref="Of"/> with each content once (<see cref="SaveContent.ContentHash"/>), as Restore…'s, Copy to…'s and Keep a
    /// backup…'s pickers list them: of the backups that hold the same, the one whose file reads as
    /// it, the one kept for good, the first, else the newest, each where <see cref="Of"/> has it. With
    /// <paramref name="keptFirst"/>, for Keep a backup…, one kept for good stands for its content whether its file reads or
    /// not, so it can always be seen as kept and stopped.
    /// </summary>
    public IReadOnlyList<SaveBackupRecord> Versions(string folder, CardSource source, bool keptFirst = false)
    {
        var all = Of(folder, source);
        var shown = all
            .GroupBy(record => record.ContentHash, StringComparer.OrdinalIgnoreCase)
            .Select(content => content
                .OrderByDescending(record => keptFirst && record.Kept)
                .ThenByDescending(record => record.Usable)
                .ThenByDescending(record => record.Kept)
                .ThenByDescending(record => record.IsFirst)
                .First())
            .ToHashSet();
        return [.. all.Where(shown.Contains)];
    }

    /// <summary>
    /// Every save with a backup, one for each folder and card, by its newest backup (whose
    /// <see cref="SaveBackupRecord.Usable"/> says only that its file is there at its size), sorted by title. A <c>.psu</c> in
    /// the folder or a folder in it without a record, as after the database was lost, is read once and recorded from a card
    /// Loadout doesn't know; one that isn't a save Loadout reads is left out. What a crash left half written is deleted.
    /// </summary>
    public IReadOnlyList<BackedUpSave> AllSaves()
    {
        lock (_gate)
        {
            return
            [
                .. AllBackups()
                    .GroupBy(GroupOf)
                    .Select(group =>
                    {
                        // A backup of a save known to be incomplete stands for it only when it has no other (call 2).
                        var newest = group.Where(record => !record.Incomplete).OrderByDescending(record => record.Made).FirstOrDefault()
                            ?? group.OrderByDescending(record => record.Made).First();
                        return new BackedUpSave(group.Key.Folder, newest.Title, newest.Source, newest with { Usable = IsThere(newest) }, group.Count())
                        {
                            Kept = group.Count(record => record.Kept),
                            KeepOff = CardActions.KeepOff([.. group], newest.Source),
                        };
                    })
                    .OrderBy(save => save.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(save => save.Folder, StringComparer.Ordinal),
            ];
        }
    }

    /// <summary>
    /// Every whole card's backup, newest first: those recorded, a <c>.ps2</c> or <c>.bin</c> in <c>Whole cards</c> without a
    /// record (named by its file, from a card Loadout doesn't know, recorded then), and the own backup of each card job still
    /// open, as from before a change that didn't finish.
    /// </summary>
    public IReadOnlyList<WholeCardRecord> WholeCards()
    {
        lock (_gate)
        {
            return [.. AllWholeCards().Concat(JobBackups()).OrderByDescending(card => card.Made)];
        }
    }

    /// <summary>
    /// The saves (as <see cref="AllSaves"/>), their backups, and the bytes of their files and of the whole cards' in the folder,
    /// as they are on the disk: a file that isn't there counts none.
    /// </summary>
    public SaveBackupTotals Totals()
    {
        lock (_gate)
        {
            var backups = AllBackups();
            return new SaveBackupTotals(
                backups.DistinctBy(GroupOf).Count(),
                backups.Count,
                backups.Sum(record => Size(record.File)) + AllWholeCards().Sum(card => Size(card.File)));
        }
    }

    /// <summary>
    /// Why the saves folder can't be opened or made (M20's message): one that isn't a full path, or one Windows refuses; null
    /// when it can, and it is made if it isn't there.
    /// </summary>
    public string? FolderProblem()
    {
        lock (_gate)
        {
            if (Root() is not { } root)
            {
                return NotAPath();
            }

            try
            {
                Directory.CreateDirectory(root);
                return Unreadable(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return ex.Message;
            }
        }
    }

    /// <summary>
    /// Keeps a backup for good, or stops (<paramref name="keep"/> false), which deletes nothing: the next backup's trim then
    /// takes it as any other. The mark is the record's, so it stays with it when the backups move, the saves folder is found
    /// elsewhere, or the kept file is renamed beside its place. The record as listed finds its own again, also after a move. A
    /// backup of a save known to be incomplete is never kept. False when there is no such backup any more. Throws
    /// <see cref="SaveBackupException"/> when it can't be recorded.
    /// </summary>
    public bool Keep(SaveBackupRecord backup, bool keep)
    {
        ArgumentNullException.ThrowIfNull(backup);
        lock (_gate)
        {
            AfterMove();
            // By its file too, as a backup found again since it was listed has a new time (J2).
            return Recorded(() => Known().FirstOrDefault(record => record.Folder == backup.Folder && (record.Made == backup.Made || SamePath(record.File, backup.File))
                    && record.ContentHash == backup.ContentHash && SameCard(record.Source, backup.Source)) is { } found
                && !(keep && found.Incomplete) && store.KeepBackup(found.File, keep));
        }
    }

    /// <summary>
    /// True for the saves folder, and a file or folder anywhere in it: an export never goes there, as the next listing would
    /// take it for a backup from a card Loadout doesn't know.
    /// </summary>
    public bool Keeps(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            return Root() is { } root && IsUnder(root, Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
        }
    }

    /// <summary>
    /// True when the saves folder, or a folder in it, has a file of this name, hidden or not: where a listing looks, so an
    /// export written by another path to the saves folder is found by the name it has alone. False when it can't be looked in.
    /// </summary>
    public bool HoldsFile(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        lock (_gate)
        {
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = 0 };
                return Root() is { } root && Directory.Exists(root) && Directory.EnumerateFiles(root, name, options).Any();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// The save a backup holds, its file found as the listing finds it. Throws <see cref="InvalidDataException"/> when its
    /// file is gone or no longer holds the save its record names.
    /// </summary>
    public SaveContent Read(SaveBackupRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_gate)
        {
            var file = (Root() is { } root ? Locate(record.File, root) : null) ?? record.File;
            return Reads(record with { File = file }) ?? throw new InvalidDataException(CardTexts.BackupChanged);
        }
    }

    /// <summary>
    /// Deletes every backup of these saves (each by its folder and card) from this PC for good, and a game's folder they
    /// leave empty. Throws <see cref="SaveBackupException"/>, deleting none, when a card job that didn't finish names one of
    /// them, as it is the copy from before that change; and the <see cref="IOException"/> or
    /// <see cref="UnauthorizedAccessException"/> of a file that can't be deleted, whose record and the ones after it stay.
    /// </summary>
    public void Delete(IEnumerable<BackedUpSave> saves)
    {
        ArgumentNullException.ThrowIfNull(saves);
        var chosen = saves.ToList();
        lock (_gate)
        {
            AfterMove();
            var root = Root();
            var records = Known().Where(record => chosen.Any(save => save.Folder == record.Folder && SameCard(save.Source, record.Source))).ToList();
            var held = JobFiles();
            if (records.FirstOrDefault(record => held.Contains(record.File)) is { } kept)
            {
                throw new SaveBackupException(CardTexts.HeldForChange(kept.Title, TimeZoneInfo.ConvertTime(kept.Made, clock.LocalTimeZone)));
            }

            foreach (var record in records)
            {
                File.Delete(record.File);
                store.RemoveBackup(record.File);
                DeleteIfEmpty(Path.GetDirectoryName(record.File), root);
            }
        }
    }

    /// <summary>
    /// Deletes a whole card's backup from this PC for good. An open card job's own backup closes the job too, as it was the
    /// copy from before that change. A record listed before a move that this delete waited out is looked up again where the
    /// move took its file (C17-10), so it never deletes nothing. Throws <see cref="SaveBackupException"/>, deleting nothing,
    /// when another card job that didn't finish names it (a format's), as <see cref="Delete(IEnumerable{BackedUpSave})"/>
    /// does; and the <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> of a file that can't be deleted,
    /// its record kept.
    /// </summary>
    public void Delete(WholeCardRecord card)
    {
        ArgumentNullException.ThrowIfNull(card);
        lock (_gate)
        {
            AfterMove();
            var file = card.File;
            if (!File.Exists(file) && _cardsMoved.TryGetValue(Path.GetFullPath(file), out var moved))
            {
                file = moved;
            }

            var job = card.JobId is { } id
                ? jobs.All().FirstOrDefault(open => open.Id == id && jobs.HasOwnBackup(open) && SamePath(open.BackupFile!, file))
                : null;
            // A delete's record doesn't hold the backup made first: nothing is put back from it at the next Connect.
            if (job is null && jobs.All().Any(open => open.Kind != CardJobKind.DeleteOplHdd && open.BackupFile is { } named && !jobs.HasOwnBackup(open) && SamePath(named, file)))
            {
                throw new SaveBackupException(CardTexts.HeldForChange(card.CardName, TimeZoneInfo.ConvertTime(card.Made, clock.LocalTimeZone)));
            }

            File.Delete(file);
            if (job is not null)
            {
                jobs.Close(job);
            }
            else
            {
                store.RemoveWholeCard(file);
            }
        }
    }

    /// <summary>
    /// Where the whole-card backup of the card <paramref name="source"/> made at <paramref name="made"/> is now: at
    /// <paramref name="file"/>, else where it went with the saves folder (Settings); <paramref name="file"/> when it is in neither
    /// place.
    /// </summary>
    internal string WholeCardFile(string file, CardSource source, DateTimeOffset made)
    {
        ArgumentNullException.ThrowIfNull(source);
        return File.Exists(file) ? file : WholeCards().FirstOrDefault(card => card.JobId is null && card.Made == made && source.Is(card.Source))?.File ?? file;
    }

    /// <summary>
    /// The card a whole-card backup's bytes <paramref name="kept"/> were made of, for a backup recorded before its hash was kept
    /// (<see cref="WholeCardRecord.ImageHash"/>), judged by what there is: the size its record has, and for a <c>.ps2</c> its ECC, which
    /// is then left out, as OPL keeps a card without; null when it isn't that card any more, as far as these tell.
    /// </summary>
    internal byte[]? CardOf(string file, byte[] kept)
    {
        long? size;
        lock (_gate)
        {
            try
            {
                size = store.WholeCardSize(file);
            }
            catch (SqliteException)
            {
                size = null;
            }
        }

        return size != kept.LongLength ? null
            : !Path.GetExtension(file).Equals(CardExtension, StringComparison.OrdinalIgnoreCase) ? kept
            : McImage.WithoutEcc(kept) is { } plain && IsCard(plain) && McImage.WithEcc(plain).AsSpan().SequenceEqual(kept) ? plain
            : null;
    }

    /// <summary>
    /// Put it back put the card of this backup, made before it was deleted, on the PS2 again: the backup stays, and no longer says
    /// that it is the only copy (<see cref="WholeCardReason.Asked"/>). One that can't be noted is left as it is.
    /// </summary>
    internal void IsBack(string file)
    {
        lock (_gate)
        {
            try
            {
                store.WholeCardIsBack(file);
            }
            catch (SqliteException)
            {
                // It goes on saying why it was made.
            }
        }
    }

    /// <summary>
    /// Why the backups can't move to <paramref name="newFolder"/>, before anything moves: it is the saves folder, lies in it or
    /// holds it (the reason <see cref="MoveAsync"/> would throw); null when they can, or the saves folder isn't a full path.
    /// </summary>
    public string? CantMoveTo(string newFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newFolder);
        lock (_gate)
        {
            return Root() is { } from ? Entangled(from, Path.TrimEndingDirectorySeparator(Path.GetFullPath(newFolder))) : null;
        }
    }

    /// <summary>
    /// Moves every backup to <paramref name="newFolder"/>, a full path, files without a record recorded first: each is written
    /// there under the same folder and name (" (2)" when one is in the way), read back, its record (and a card job that names
    /// it) pointed at it, and only then deleted here, so the records stay right before the new folder is kept in Settings,
    /// which the caller does next. A file already in the new folder, from a move cancelled or cut short, is left there.
    /// Cancelling stops between files, those moved staying moved. <paramref name="progress"/> gets the share of files moved,
    /// 0 to 100. Throws <see cref="SaveBackupException"/>, moving nothing, when the new folder is the saves folder, lies in it
    /// or holds it, or the saves folder can't be found or read (M20's reason), so the caller keeps it in Settings; and when a
    /// file can't be read here or written there, those moved staying moved. A file that can't be read now (another program
    /// holds it) stays where it is with its record naming it there, also when the record named it in a folder Documents moved
    /// from, so no listing drops it. Throws <see cref="ArgumentException"/> for a folder that isn't a full path. Once it has
    /// listed the files, every keep (<see cref="BackUp"/>, <see cref="BackUpWholeCard"/>, <see cref="KeepJobBackup"/>) and
    /// delete waits for it, so nothing is written to the old folder after that; once it went through, they write to the new
    /// folder until Settings names it.
    /// </summary>
    public Task MoveAsync(string newFolder, IProgress<int>? progress, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(newFolder);
        if (!Path.IsPathFullyQualified(newFolder))
        {
            throw new ArgumentException("The new saves folder must be a full path.", nameof(newFolder));
        }

        return Task.Run(() => Move(newFolder, progress, ct), ct);
    }

    // True for a .psu that holds a save of this folder with these files.
    private static bool Holds(byte[] psu, string folder, string hash)
    {
        try
        {
            var save = Psu.Read(psu);
            return save.Folder == folder && save.ContentHash == hash;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    // A backup or a record that fails over the database fails as the backup does.
    private static T Recorded<T>(Func<T> backUp)
    {
        try
        {
            return backUp();
        }
        catch (SqliteException ex)
        {
            throw new SaveBackupException(ex.Message, ex);
        }
    }

    private static string? IconTitle(SaveContent save) =>
        save.Files.FirstOrDefault(file => file.Name == IconSysName) is { } icon && IconSys.Parse(icon.Data)?.Title is { } title && !string.IsNullOrWhiteSpace(title)
            ? title
            : null;

    private static DateTime Utc(DateTime time) => time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);

    // Backups of a save from the same card are counted together; those from cards Loadout doesn't know, together too.
    private static bool SameCard(CardSource one, CardSource other) =>
        one.Is(other) || (one.Kind == CardSourceKind.Unknown && other.Kind == CardSourceKind.Unknown);

    // Whether two records name the same contents of the same save.
    private static bool SameSave(SaveBackupRecord one, SaveBackupRecord other) => one.Folder == other.Folder && one.ContentHash == other.ContentHash;

    // Whether two ContentHash values name the same contents.
    private static bool SameContents(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    private static (string Folder, CardSourceKind Kind, string Key) GroupOf(SaveBackupRecord record) =>
        (record.Folder, record.Source.Kind, record.Source.Kind == CardSourceKind.Pcsx2 ? record.Source.Key.ToUpperInvariant() : record.Source.Key);

    private static bool SamePath(string one, string other) =>
        string.Equals(Path.GetFullPath(one), Path.GetFullPath(other), StringComparison.OrdinalIgnoreCase);

    // True for a file in a folder or a folder in it, and for the folder itself.
    private static bool IsUnder(string folder, string file)
    {
        var relative = Path.GetRelativePath(folder, file);
        return !Path.IsPathRooted(relative)
            && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
    }

    private static bool IsThere(SaveBackupRecord record) => File.Exists(record.File) && Size(record.File) == record.FileSize;

    // A file's size; none for one that isn't there.
    private static long Size(string file)
    {
        try
        {
            var info = new FileInfo(file);
            return info.Exists ? info.Length : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return 0;
        }
    }

    // Why the backups can't move from one folder to another that is it, lies in it, or holds it; null when they can.
    private static string? Entangled(string from, string to) =>
        SamePath(from, to) ? $"\"{to}\" is the saves folder itself."
        : IsUnder(from, to) ? $"\"{to}\" is in the saves folder itself."
        : IsUnder(to, from) ? $"\"{to}\" holds the saves folder itself."
        : null;

    // Why a folder can't be read, or null.
    private static string? Unreadable(string folder)
    {
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            entries.MoveNext();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return ex.Message;
        }
    }

    // True for a card image Loadout opens, its check passed or not.
    private static bool IsCard(byte[] image)
    {
        try
        {
            McImage.Open(image);
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
        {
            return false;
        }
    }

    // The folders in a card's root, and whether there are none though that can't be told, as the card's check fails or it doesn't
    // read as one (WholeCardRecord.Unlisted).
    private static (int Saves, bool Unlisted) SavesOn(byte[] image)
    {
        try
        {
            var card = McImage.Open(image);
            var saves = card.List(string.Empty).Count(entry => entry.IsFolder);
            return (saves, saves == 0 && !card.Check.Ok);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException)
        {
            return (0, true);
        }
    }

    private static (int Saves, bool Unlisted) SavesIn(string file)
    {
        try
        {
            return new FileInfo(file).Length <= MostCardBytes ? SavesOn(File.ReadAllBytes(file)) : (0, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (0, true);
        }
    }

    // Where a file in one saves folder goes in another: the same place under it, or for one elsewhere, its folder's name and its own.
    private static string Relative(string root, string file) =>
        IsUnder(root, file)
            ? Path.GetRelativePath(root, file)
            : Path.Combine(Path.GetFileName(Path.GetDirectoryName(file)) ?? string.Empty, Path.GetFileName(file));

    // Deletes a folder in the saves folder that nothing is left in; never the saves folder itself, nor any while it isn't known.
    private static void DeleteIfEmpty(string? directory, string? root)
    {
        try
        {
            if (directory is not null && root is not null && !SamePath(directory, root) && Directory.Exists(directory)
                && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left as it is.
        }
    }

    // A record's file: where it was, else in the same folder of the saves folder now (the whole folder moved, as with
    // Documents); null when it is in neither.
    private static string? Locate(string file, string root) => File.Exists(file) ? file : Moved(file, root);

    // Where a file that is gone from its place is now when the whole saves folder moved: in a folder of the same name in it.
    private static string? Moved(string file, string root)
    {
        var parent = Path.GetFileName(Path.GetDirectoryName(file));
        var moved = string.IsNullOrEmpty(parent) ? null : Path.Combine(root, parent, Path.GetFileName(file));
        return moved is not null && File.Exists(moved) ? moved : null;
    }

    // Points each record whose file is gone at its file's place in the saves folder now (Moved), when that file is the
    // record's own (holds is true) and no record from a known card has it already; one from a card Loadout doesn't know there
    // gives way; else where elsewhere finds it, which points the record there itself (FollowKept, for a backup kept for good).
    // When that file can't be told now (either gives null: it can't be read), the record is left as it is. While the
    // saves folder is there, any other record whose file is gone is dropped; while it isn't (a drive taken out, or no full
    // path), every record stays. Gives the records as they are then.
    private static IReadOnlyList<T> Follow<T>(
        string? root,
        IReadOnlyList<T> records,
        Func<T, string> fileOf,
        Func<T, bool> fromKnownCard,
        Func<T, string, bool?> holds,
        Action<string, string> move,
        Action<string> remove,
        Func<IReadOnlyList<T>> again,
        Func<T, bool?>? elsewhere = null)
    {
        var present = root is not null && Directory.Exists(root);
        var held = Held(records);
        var changed = false;
        foreach (var record in records.Where(record => !File.Exists(fileOf(record))))
        {
            var moved = present ? Moved(fileOf(record), root!) : null;
            var own = moved is null || held.Contains(moved) ? false : holds(record, moved);
            if (own == true)
            {
                move(fileOf(record), moved!);
                held.Add(moved!);
                changed = true;
                continue;
            }

            if (own == false && present && elsewhere is not null)
            {
                own = elsewhere(record);
                if (own == true)
                {
                    // It has its file again, which may have been another record's.
                    held = Held(again());
                    changed = true;
                    continue;
                }
            }

            // Null: it can't be told now, so it is tried again at the next listing.
            if (own == false && present)
            {
                remove(fileOf(record));
                changed = true;
            }
        }

        return changed ? again() : records;

        HashSet<string> Held(IReadOnlyList<T> of) => of.Where(fromKnownCard).Select(fileOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    // Whether a file holds the save a record names: false for one that reads and holds another save, null for one that can't
    // be read now (held by another program, a cloud file not on this PC) or isn't a save Loadout reads.
    private static bool? HoldsRecord(SaveBackupRecord record, string file)
    {
        try
        {
            var save = Psu.Read(File.ReadAllBytes(file));
            return save.Folder == record.Folder && save.ContentHash == record.ContentHash;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    // Whether a whole card's file is the one a record names, by its size; null for one whose size can't be read now.
    private static bool? SameSize(long? recorded, string file)
    {
        if (recorded is not { } size)
        {
            return false;
        }

        try
        {
            return new FileInfo(file).Length == size;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // The save a backup's file holds, when it holds the one its record names.
    private static SaveContent? Reads(SaveBackupRecord record)
    {
        try
        {
            var save = Psu.Read(File.ReadAllBytes(record.File));
            return save.Folder == record.Folder && save.ContentHash == record.ContentHash ? save : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    // The saves folder as a full path, or the folder the last move took the backups to while Settings still names the one it
    // left; null when it isn't one, which is no folder at all. The move is forgotten once Settings names any other folder
    // (C15-7), as it then names where the backups went, or the user chose another folder since; Settings looks at the
    // backups before it names one, so a folder chosen again later is never taken for the one the move left.
    private string? Root()
    {
        var root = Configured();
        if (_moved is { } moved)
        {
            if (root is not null && SamePath(root, moved.From))
            {
                return moved.To;
            }

            _moved = null;
        }

        return root;
    }

    // Before a keep or a delete, holding the gate: waits, the gate let go meanwhile, while a move runs, so nothing is written
    // to the folder it leaves once it listed it, and then writes where the backups went.
    private void AfterMove()
    {
        while (_moving)
        {
            Monitor.Wait(_gate);
        }
    }

    // Before a keep, as AfterMove, and only into a folder whose drive stays: a backup on one being erased is none.
    private void ReadyToKeep()
    {
        AfterMove();
        ThrowIfHeld();
    }

    /// <summary>Before a save goes on the strength of a backup made earlier: refused (<see cref="SaveBackupException"/>) while the drive of the backups is being erased or ejected.</summary>
    internal void ThrowIfHeld()
    {
        lock (_gate)
        {
            if (Root() is { } root && FolderHeld?.Invoke(root) is { } held)
            {
                throw new SaveBackupException(CardTexts.SavesDriveBusy(held));
            }
        }
    }

    // The saves folder Settings names, as a full path; null when it isn't one.
    private string? Configured()
    {
        var root = folder();
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
        {
            return null;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private string RootToWrite() => Root() ?? throw new SaveBackupException(NotAPath());

    private string NotAPath() => $"\"{folder()}\" isn't a full path to a folder.";

    // The files open card jobs name, which Trim and Delete leave.
    private HashSet<string> JobFiles() =>
        jobs.All().Select(job => job.BackupFile).OfType<string>().Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // The newest of a save's backups as "backed up already" goes by it: for a whole save the newest that isn't known to be
    // incomplete, as what a cut copy left, backed up since, never stands for it.
    private SaveBackupRecord? NewestFor(SaveContent save, IEnumerable<SaveBackupRecord> newestFirst)
    {
        var incomplete = IsIncomplete(save);
        return newestFirst.FirstOrDefault(record => incomplete || !record.Incomplete);
    }

    // What a job uses, by its saves and the backups found for it, in use from now on; with the gate held.
    private InUse InUseNow(IReadOnlyList<(string Folder, string ContentHash)> saves, Func<IEnumerable<SaveBackupRecord>, IEnumerable<SaveBackupRecord>> find)
    {
        List<SaveBackupRecord> found = [];
        try
        {
            found = [.. find(Known())];
        }
        catch (SqliteException)
        {
            // Which files hold them can't be told now: they are known by their contents alone.
        }

        var use = new InUse(this, [.. saves, .. found.Select(record => (record.Folder, record.ContentHash))]);
        found.ForEach(record => use.Hold(record.File));
        _inUse.Add(use);
        return use;
    }

    private BackupOutcome BackUpSave(SaveContent save, CardSource source, string? iconTitle)
    {
        var bytes = SaveExport.PsuOf(save);
        var hash = save.ContentHash;
        var earlier = Known().Where(record => record.Folder == save.Folder && SameCard(record.Source, source)).ToList();
        // C1: a folder with no file (what a write cut during its first file leaves) is never a version (IsIncomplete): its
        // backup, as the records read it (SaveBackupStore.Backups), is kept apart, never the first nor among the newest 5.
        var incomplete = IsIncomplete(save);

        // A backup from that card that holds it already, wherever it stands, is it, and counts as the newest from now (J2): one
        // kept for good or the first first, as the trim keeps them, else the newest. Whole and incomplete never hold the same.
        var holding = earlier
            .Where(record => SameContents(record.ContentHash, hash) && (incomplete || !record.Incomplete))
            .OrderByDescending(record => record.Kept || record.IsFirst);
        foreach (var held in holding)
        {
            if (Reads(held) is not null && store.TouchBackup(held.File, held.Folder, clock.GetUtcNow()))
            {
                if (!incomplete)
                {
                    Trim(source, [held, .. earlier.Where(record => !ReferenceEquals(record, held) && File.Exists(record.File))], held.File, copiesOnly: true);
                }

                return new BackupOutcome(true, held.File);
            }
        }

        // A part without its icon.sys is named as the questions about it named it.
        var title = string.IsNullOrWhiteSpace(iconTitle) ? IconTitle(save) ?? (incomplete ? NotedTitle(hash) : null) : iconTitle;
        var disc = SaveNames.DiscIdOf(save.Folder);
        var name = BackupFiles.PcName(BayWire.NameText(save.Folder), "Save");
        var game = disc is { } id ? titleOf(id) : null;
        var file = BackupFiles.WriteNew(
            Path.Combine(RootToWrite(), BackupFiles.PcName(string.IsNullOrWhiteSpace(game) ? title ?? string.Empty : game, name)),
            SaveExport.StemOf(save.Folder, Utc(save.Modified), clock.LocalTimeZone),
            PsuExtension,
            bytes,
            AfterWrite,
            back => Holds(back, save.Folder, hash));

        // A record whose file was gone (the folder deleted) and that named this path gives way to this one. A save known to be
        // incomplete is never the first backup, and the first is the first of those that aren't (call 2).
        earlier = [.. earlier.Where(record => !SamePath(record.File, file) && File.Exists(record.File))];
        var record = new SaveBackupRecord(
            file,
            save.Folder,
            string.IsNullOrWhiteSpace(title) ? SaveNames.Title(null, save.Folder, titleOf) : title,
            disc,
            hash,
            Utc(save.Modified),
            clock.GetUtcNow(),
            source,
            save.Bytes,
            CardRoom.SaveKb(save),
            bytes.LongLength,
            IsFirst: !incomplete && earlier.TrueForAll(each => each.Incomplete),
            Usable: true)
        {
            Incomplete = incomplete,
        };
        Record(file, () => store.AddBackup(record));

        // One that may be incomplete pushes none out: what a cut Restore… left is backed up as the cut is
        // put right, or by the automatic backup after it, and the backup that was being restored may stand next to go.
        if (!incomplete)
        {
            Trim(source, [record, .. earlier], file, copiesOnly: false);
        }

        return new BackupOutcome(false, file);
    }

    // The title a save noted as incomplete had; null for none, and when that can't be read.
    private string? NotedTitle(string hash)
    {
        try
        {
            return store.IncompleteNotes().FirstOrDefault(note => string.Equals(note.Key, hash, StringComparison.OrdinalIgnoreCase))?.Title;
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    private WholeCardRecord KeepWholeCard(byte[] image, CardSource source, int saves, WholeCardReason reason, long? jobId, OplCardUsedBy? usedBy = null)
    {
        var isCard = IsCard(image);
        var bytes = isCard ? McImage.WithEcc(image) : image;
        var made = clock.GetUtcNow();
        var file = BackupFiles.WriteNew(
            Path.Combine(RootToWrite(), WholeCardsFolder),
            BackupFiles.PcName(source.FileStem, "Memory card") + " · " + SaveExport.Stamp(made.UtcDateTime, clock.LocalTimeZone),
            isCard ? CardExtension : RawExtension,
            bytes,
            AfterWrite,
            null);
        var card = new WholeCardRecord(file, source.Name, made, isCard ? saves : 0, reason, source, jobId)
        {
            Unlisted = isCard && saves == 0 && SavesOn(image).Unlisted,
            ImageHash = Convert.ToHexStringLower(SHA256.HashData(image)),
            UsedBy = usedBy,
        };
        Record(file, () => store.AddWholeCard(card, bytes.LongLength));
        return card;
    }

    // Records a backup's new file, in place of a record that named it; a file that can't be recorded is deleted.
    private void Record(string file, Action record)
    {
        BeforeRecord?.Invoke(file);
        try
        {
            record();
        }
        catch (SqliteException ex)
        {
            BackupFiles.TryDelete(file);
            throw new SaveBackupException(ex.Message, ex);
        }
    }

    // Deletes the backups of a save from a card beyond its newest 5 contents there and its first, and the older copies of a
    // content it keeps: the contents counted by their newest backups, each content once, so a
    // backup that holds what another holds already never takes a place of the 5. Of each content kept one file stays: the one
    // kept for good or the first, else its newest that reads as it now, and the other copies go only once that file reads as
    // it now; none of a content goes while no file of it reads as it, and such a content holds no place among the 5 (M4). Never one from a card Loadout doesn't know, nor
    // backedUp (the file the backup just gave), nor one a card job names or that holds the save it was writing when it was
    // cut, which the next Connect's question says is backed up, nor one that holds a save a running job puts on a card (Use).
    // A backup the user keeps for good is never deleted here, and its content isn't counted among the 5, so it pushes none
    // out: it stands beside them, as the first does. A backup of a save known to be incomplete is never
    // counted among the 5, so it never pushes out a whole one, and isn't trimmed by them (call 2). Trimming that fails over
    // the database is left for the next backup. With copiesOnly, for a save found backed up already, only older copies go: a
    // content past the newest 5 then waits for a backup that is new, as one a cut Restore… was putting back must stay through
    // the automatic backup after the question.
    private void Trim(CardSource source, IReadOnlyList<SaveBackupRecord> newestFirst, string backedUp, bool copiesOnly)
    {
        if (source.Kind == CardSourceKind.Unknown)
        {
            return;
        }

        try
        {
            var held = JobFiles();
            var written = jobs.All().Where(job => job.NewHash is not null).Select(job => (job.Folder, ContentHash: job.NewHash!)).ToHashSet();
            var counted = 0;
            var contents = newestFirst
                .Where(record => !record.Incomplete && File.Exists(record.File))
                .GroupBy(record => record.ContentHash, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var content in contents)
            {
                var standing = content.Where(record => record.Kept || record.IsFirst).ToList();
                var copies = content.Where(record => !record.Kept && !record.IsFirst).ToList();
                // M4: a version counts among the 5 only while one of its files reads as it now; one whose files
                // don't (edited by the user, or unreadable now) is never deleted and holds no place.
                var reading = standing.Count > 0 ? -1 : copies.FindIndex(record => Reads(record) is not null);
                var goes = standing.Count > 0 ? copies.Count > 0 && standing.Exists(record => Reads(record) is not null) ? copies : []
                    : reading < 0 ? []
                    : counted++ < NewestKept || copiesOnly ? [.. copies.Where((_, index) => index != reading)]
                    : copies;
                foreach (var record in goes)
                {
                    if (!SamePath(record.File, backedUp) && !held.Contains(record.File) && !written.Contains((record.Folder, record.ContentHash))
                        && !_inUse.Exists(use => use.Holds(record)))
                    {
                        TrimOne(record);
                    }
                }
            }
        }
        catch (SqliteException)
        {
            // Trimmed at the next backup.
        }
    }

    // Deletes one backup the trim's rule takes, only while its file still holds the save its record names: one that holds
    // something else (edited, or another backup given its name) or can't be read now stays, with its record. The record goes
    // first, unless the user keeps the backup by now, in another Loadout too, and the file only once it is gone; a file that
    // can't be deleted gets its record back. So Loadout ending between the two leaves a file without a record, which lists as
    // from a card Loadout doesn't know and is never trimmed, and never a record without its file.
    private void TrimOne(SaveBackupRecord record)
    {
        if (HoldsRecord(record, record.File) != true || StandsForKept(record))
        {
            return;
        }

        BeforeTrim?.Invoke(record.File);
        if (!store.TrimBackup(record.File, record.Made))
        {
            return;
        }

        BeforeTrimDelete?.Invoke(record.File);
        if (!BackupFiles.TryDelete(record.File))
        {
            store.AddBackup(record);
        }
    }

    // True while a backup the user keeps for good names the same contents and its own file doesn't hold them now (it is gone,
    // or another backup was given its name): this one may be all that is left of what they keep.
    private bool StandsForKept(SaveBackupRecord record) =>
        store.Backups().Any(kept => kept.Kept && SameSave(kept, record) && !SamePath(kept.File, record.File) && HoldsRecord(kept, kept.File) != true);

    // The saves' backups recorded, newest first, each pointed at its file (Follow); a file a record would follow but that
    // can't be read now goes in unread, with the file that record names.
    private List<SaveBackupRecord> Known(Dictionary<string, string>? unread = null) =>
    [
        .. Follow(
            Root(),
            store.Backups(),
            record => record.File,
            record => record.Source.Kind != CardSourceKind.Unknown,
            (record, moved) =>
            {
                var own = HoldsRecord(record, moved);
                if (own is null && unread is not null)
                {
                    unread[moved] = record.File;
                }

                return own;
            },
            store.MoveBackup,
            store.RemoveBackup,
            store.Backups,
            record => record.Kept ? FollowKept(record, unread, new HashSet<string>(StringComparer.OrdinalIgnoreCase)) : false),
    ];

    // Finds the file of a backup kept for good that isn't in its place any more, as the user gave it another name, and points
    // its record there; without this the record would go with its mark, and the file be listed as from a card Loadout doesn't
    // know. It is a file of its size beside its place, or in the folder of that name in the saves folder now, that holds the
    // save its record names. In this order: one without a record, or listed as from a card Loadout doesn't know with the same
    // contents, is it. One under a record that names other contents is it too, given the name of a backup the user deleted:
    // that record goes, but when it is itself of a backup kept for good, that one's file is looked for first (looking holds
    // those being looked for); while a card job names that file, this waits, as the job would take this save for the one it
    // replaced. With only one under a record that names the same contents, the mark goes to that record. True when the record
    // has its file; null when that can't be told now (a file can't be opened: one without a record goes in unread), so the
    // record waits; false when the record is to go.
    private bool? FollowKept(SaveBackupRecord kept, Dictionary<string, string>? unread, HashSet<string> looking)
    {
        var records = store.Backups();
        if (!records.Any(record => SamePath(record.File, kept.File)))
        {
            // Another Loadout found it meanwhile.
            return false;
        }

        looking.Add(kept.File);
        var cantTell = false;
        string? unrecorded = null;
        SaveBackupRecord? other = null;
        SaveBackupRecord? same = null;
        try
        {
            foreach (var file in Beside(kept))
            {
                var holds = IsItsFile(kept, file);
                var named = records.FirstOrDefault(record => SamePath(record.File, file));
                if (holds is null)
                {
                    cantTell = true;
                    unrecorded ??= named is null ? file : null;
                }
                else if (holds == true && (named is null || (named.Source.Kind == CardSourceKind.Unknown && SameSave(named, kept))))
                {
                    store.MoveBackup(kept.File, file);
                    return true;
                }
                else if (holds == true && !SameSave(named!, kept))
                {
                    other ??= named;
                }
                else if (holds == true && (same is null || (!SameCard(same.Source, kept.Source) && SameCard(named!.Source, kept.Source))))
                {
                    same = named;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        if (other is not null)
        {
            if (looking.Contains(other.File))
            {
                // Two kept backups of the same contents: the one this is looked for takes the file.
                return false;
            }

            if (JobFiles().Contains(Path.GetFullPath(other.File)) || (other.Kept && FollowKept(other, null, looking) is null))
            {
                return null;
            }

            store.MoveBackup(kept.File, other.File);
            return true;
        }

        if (same is not null)
        {
            return store.KeepBackup(same.File, keep: true) ? false : null;
        }

        if (unrecorded is not null && unread is not null)
        {
            unread[unrecorded] = kept.File;
        }

        return cantTell ? null : false;
    }

    // Whether a file is the one a backup kept for good lost: null alone for one that can't be opened now. One that opens and
    // isn't a save Loadout reads is not it, and never will be, so the record doesn't wait for it.
    private static bool? IsItsFile(SaveBackupRecord kept, string file)
    {
        try
        {
            return Holds(File.ReadAllBytes(file), kept.Folder, kept.ContentHash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // The .psu files of a backup's size in its folder, and in the folder of that name in the saves folder now.
    private List<string> Beside(SaveBackupRecord backup)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(backup.File))!;
        return
        [
            .. new[] { folder, Root() is { } root ? Path.Combine(root, Path.GetFileName(folder)) : folder }
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(each => new DirectoryInfo(each))
                .Where(each => each.Exists)
                .SelectMany(each => each.GetFiles("*" + PsuExtension))
                .Where(file => file.Length == backup.FileSize)
                .Select(file => file.FullName),
        ];
    }

    // Known, and the .psu files without a record in the saves folder and the folders in it, recorded now, never in place of a
    // record another call made meanwhile, nor one a record left as it is would follow (unread, given to the caller when it
    // asks); what a crash left half written there is deleted.
    private List<SaveBackupRecord> AllBackups(Dictionary<string, string>? unread = null)
    {
        unread ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var known = Known(unread);
        if (Root() is not { } root || !Directory.Exists(root))
        {
            return known;
        }

        BackupFiles.Sweep(root, clock.GetUtcNow());
        BeforeScan?.Invoke();
        var files = known.Select(record => record.File).Concat(unread.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
        foreach (var file in Directory.EnumerateFiles(root, "*" + PsuExtension, options).Where(file => !files.Contains(file)).ToList())
        {
            if (Stray(file, known) is { } record && store.AddStrayBackup(record))
            {
                known.Add(record);
            }
        }

        return known;
    }

    // A .psu without a record, from a card Loadout doesn't know; null for one that isn't a save Loadout reads.
    private SaveBackupRecord? Stray(string file, IReadOnlyList<SaveBackupRecord> known)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.Length > MostPsuBytes)
            {
                return null;
            }

            var bytes = File.ReadAllBytes(file);
            var save = Psu.Read(bytes);
            var icon = save.Files.FirstOrDefault(item => item.Name == IconSysName) is { } sys ? IconSys.Parse(sys.Data) : null;
            return new SaveBackupRecord(
                file,
                save.Folder,
                SaveNames.Title(icon, save.Folder, titleOf),
                SaveNames.DiscIdOf(save.Folder),
                save.ContentHash,
                Utc(save.Modified),
                new DateTimeOffset(info.LastWriteTimeUtc),
                CardSource.Unknown,
                save.Bytes,
                CardRoom.SaveKb(save),
                bytes.LongLength,
                IsFirst: !known.Any(record => record.Folder == save.Folder && record.Source.Kind == CardSourceKind.Unknown),
                Usable: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    // The whole cards recorded (as Known does for saves: a whole card follows a file of its name, extension and size, and one
    // whose size can't be read now goes in unread with the file its record names), and the .ps2 and .bin files in Whole
    // cards without one, recorded now.
    private List<WholeCardRecord> AllWholeCards(Dictionary<string, string>? unread = null)
    {
        var root = Root();
        unread ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<WholeCardRecord> cards =
        [
            .. Follow(
                root,
                store.WholeCards(),
                card => card.File,
                card => card.Source.Kind != CardSourceKind.Unknown,
                (card, moved) =>
                {
                    var own = string.Equals(Path.GetExtension(card.File), Path.GetExtension(moved), StringComparison.OrdinalIgnoreCase)
                        ? SameSize(store.WholeCardSize(card.File), moved)
                        : false;
                    if (own is null)
                    {
                        unread[moved] = card.File;
                    }

                    return own;
                },
                store.MoveWholeCard,
                store.RemoveWholeCard,
                store.WholeCards),
        ];
        var wholeCards = root is null ? null : Path.Combine(root, WholeCardsFolder);
        if (wholeCards is null || !Directory.Exists(wholeCards))
        {
            return cards;
        }

        BackupFiles.Sweep(root!, clock.GetUtcNow());
        BeforeScan?.Invoke();
        var files = cards.Select(card => card.File).Concat(unread.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        foreach (var file in Directory.EnumerateFiles(wholeCards, "*", options).ToList())
        {
            var extension = Path.GetExtension(file);
            if (files.Contains(file)
                || !(extension.Equals(CardExtension, StringComparison.OrdinalIgnoreCase) || extension.Equals(RawExtension, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var (saves, unlisted) = SavesIn(file);
            var stray = new WholeCardRecord(
                file, Path.GetFileNameWithoutExtension(file), new DateTimeOffset(File.GetLastWriteTimeUtc(file)), saves, WholeCardReason.Asked, CardSource.Unknown, null) { Unlisted = unlisted };
            if (store.AddStrayWholeCard(stray, Size(file)))
            {
                cards.Add(stray);
            }
        }

        return cards;
    }

    // The own backups of the card jobs still open, as whole cards from before a change that didn't finish.
    private List<WholeCardRecord> JobBackups() =>
        jobs.All()
            .Where(job => jobs.HasOwnBackup(job) && File.Exists(job.BackupFile))
            .Select(job => (Job: job, In: SavesIn(job.BackupFile!)))
            .Select(each => new WholeCardRecord(each.Job.BackupFile!, each.Job.Source.Name, each.Job.Started, each.In.Saves, WholeCardReason.CutChange, each.Job.Source, each.Job.Id) { Unlisted = each.In.Unlisted, ImageHash = each.Job.OldHash })
            .ToList();

    private void Move(string newFolder, IProgress<int>? progress, CancellationToken ct)
    {
        string from;
        string to;
        List<(string Record, string File, bool Card)> files;
        lock (_gate)
        {
            from = Root() ?? throw new SaveBackupException(NotAPath());
            to = Path.TrimEndingDirectorySeparator(Path.GetFullPath(newFolder));
            if (Entangled(from, to) is { } entangled)
            {
                throw new SaveBackupException(entangled);
            }

            if (Unreadable(from) is { } problem)
            {
                throw new SaveBackupException(problem);
            }

            // A file a record would follow but that couldn't be read just now goes too, under that record (MoveOne).
            var unreadSaves = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var unreadCards = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            files =
            [
                .. AllBackups(unreadSaves).Select(record => (Record: record.File, record.File, Card: false))
                    .Concat(unreadSaves.Select(pair => (Record: pair.Value, File: pair.Key, Card: false)))
                    .Concat(AllWholeCards(unreadCards).Select(card => (Record: card.File, card.File, Card: true)))
                    .Concat(unreadCards.Select(pair => (Record: pair.Value, File: pair.Key, Card: true)))
                    .Where(item => File.Exists(item.File) && !IsUnder(to, item.File)),
            ];

            // From here every keep waits for the move.
            _moving = true;
            _cardsMoved.Clear();
        }

        var through = false;
        try
        {
            for (var i = 0; i < files.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    MoveOne(from, to, files[i].Record, files[i].File, files[i].Card);
                }

                progress?.Report((int)((i + 1) * 100L / files.Count));
            }

            if (files.Count == 0)
            {
                progress?.Report(100);
            }

            through = true;
        }
        finally
        {
            lock (_gate)
            {
                // Through: the keeps that waited write to the new folder, until Settings names it. Else to the old one, as
                // Settings keeps it.
                if (through && Configured() is { } named)
                {
                    _moved = (named, to);
                }

                _moving = false;
                Monitor.PulseAll(_gate);
            }
        }
    }

    // Writes one file at its place in the new folder (or beside it when that is taken), reads it back, points its record
    // there, then deletes it here. A file that can't be read now stops the move, left where it is with its record naming it
    // there, so a listing of this folder or the new one keeps it.
    private void MoveOne(string from, string to, string record, string file, bool card)
    {
        if (!File.Exists(file) || (!SamePath(record, file) && !Settle(record, file, card)))
        {
            return;
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SaveBackupException(ex.Message, ex);
        }

        var target = Path.Combine(to, Relative(from, file));
        var moved = BackupFiles.WriteNew(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target), Path.GetExtension(target), bytes, AfterWrite, null);
        Record(moved, () =>
        {
            if (card)
            {
                store.MoveWholeCard(file, moved);
            }
            else
            {
                store.MoveBackup(file, moved);
            }
        });
        if (card)
        {
            _cardsMoved[Path.GetFullPath(file)] = moved;
            _cardsMoved[Path.GetFullPath(record)] = moved;
        }

        // One a running job holds open (Use) is held where it is now, and let go here.
        _inUse.ForEach(use => use.Moved(file, moved));
        BackupFiles.TryDelete(file);
        DeleteIfEmpty(Path.GetDirectoryName(file), from);
    }

    // A file a listing couldn't tell was its record's, listed again before it moves: the record follows it now, or it is
    // another's or one without a record, recorded now; while it still can't be read, the record is pointed at it where it
    // is, as the saves folder is about to change. False when there is nothing left to move under that record.
    private bool Settle(string record, string file, bool card)
    {
        var unread = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = (card ? AllWholeCards(unread).Select(item => item.File) : AllBackups(unread).Select(item => item.File))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (files.Contains(file))
        {
            return true;
        }

        if (!unread.TryGetValue(file, out var still) || !string.Equals(still, record, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (card)
        {
            store.MoveWholeCard(record, file);
        }
        else
        {
            store.MoveBackup(record, file);
        }

        return true;
    }

    // What a running job puts on a card, or may (Use), until it is disposed: the saves, and the files of their backups, each open
    // for reading, shared for reading alone, so that Windows lets no other program delete or rename one. All under the gate.
    private sealed class InUse(SaveBackups backups, IReadOnlyList<(string Folder, string ContentHash)> saves) : IDisposable
    {
        private readonly Dictionary<string, FileStream> _files = new(StringComparer.OrdinalIgnoreCase);

        public bool Holds(SaveBackupRecord record) => saves.Contains((record.Folder, record.ContentHash));

        // One that can't be opened now, as another program writes it, isn't held.
        public void Hold(string file)
        {
            try
            {
                var full = Path.GetFullPath(file);
                if (!_files.ContainsKey(full))
                {
                    _files.Add(full, new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Not held.
            }
        }

        public void Moved(string from, string to)
        {
            if (_files.Remove(Path.GetFullPath(from), out var held))
            {
                Hold(to);
                held.Dispose();
            }
        }

        public void Dispose()
        {
            lock (backups._gate)
            {
                backups._inUse.Remove(this);
                foreach (var file in _files.Values)
                {
                    file.Dispose();
                }

                _files.Clear();
            }
        }
    }
}
