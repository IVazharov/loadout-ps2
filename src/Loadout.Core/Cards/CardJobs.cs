using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using Loadout.Persistence;
using Microsoft.Data.Sqlite;

namespace Loadout.Cards;

/// <summary>
/// The records of the writes to cards under way (the spec's "After a write that was cut short"), and the files a job keeps
/// for itself in <c>&lt;data&gt;\card-jobs</c>: a card image's raw backup from before the write, and beside it the pages a
/// write in place on a drive changes. A record stays until its card is seen again and the job is closed: none is dropped by
/// age. A job whose card has no console key (<see cref="CardSourceKind.Unknown"/>) is never matched to a card, so nothing is
/// put right unasked; its backup stays listed in Backups on this PC (<see cref="SaveBackups.WholeCards"/>).
/// </summary>
/// <param name="store">The records' store.</param>
/// <param name="dataFolder">Loadout's data folder, beside <c>loadout.sqlite</c>.</param>
public sealed class CardJobs(SaveBackupStore store, string dataFolder)
{
    private const string FolderName = "card-jobs";
    private const string RangesExtension = ".ranges";

    private string Folder => Path.Combine(Path.GetFullPath(dataFolder), FolderName);

    /// <summary>Called with the name a job's files get, before they are written: tests open another job there.</summary>
    internal Action<string>? AfterStem { get; set; }

    /// <summary>The random part of a job's files' name: tests make it the same each time.</summary>
    internal Func<string> Suffix { get; set; } = () => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));

    /// <summary>
    /// Records a job before its write starts, and gives the record with its <see cref="CardJobRecord.Id"/>. A card image's
    /// <paramref name="oldImage"/>, as it is on the card (raw, so the put-right compares its SHA-256 with
    /// <see cref="CardJobRecord.OldHash"/>, which is that image's), is written to the jobs' folder, flushed and read back,
    /// with a drive card's <paramref name="newRanges"/> beside it (<see cref="NewRanges"/>), before the job is recorded with
    /// it as its <see cref="CardJobRecord.BackupFile"/>. When those can't be written or the job can't be recorded this throws
    /// <see cref="SaveBackupException"/>, and nothing is recorded or left. A job gives either <paramref name="oldImage"/> or a
    /// save's backup in its <see cref="CardJobRecord.BackupFile"/>, new pages only with <paramref name="oldImage"/>, and an
    /// <see cref="CardJobRecord.OldHash"/>, if any, that is <paramref name="oldImage"/>'s.
    /// </summary>
    public CardJobRecord Open(CardJobRecord job, byte[]? oldImage, IReadOnlyList<(long Offset, byte[] Bytes)>? newRanges)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (oldImage is not null && job.BackupFile is not null)
        {
            throw new ArgumentException("A job keeps either its own backup of the card or a save's backup.", nameof(job));
        }

        if (newRanges is not null && oldImage is null)
        {
            throw new ArgumentException("New pages are kept only beside the card's own backup.", nameof(newRanges));
        }

        if (oldImage is null)
        {
            return job with { Id = Record(job) };
        }

        var oldHash = Convert.ToHexStringLower(SHA256.HashData(oldImage));
        if (job.OldHash is not null && !string.Equals(job.OldHash, oldHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The job's OldHash isn't the old image's SHA-256.", nameof(job));
        }

        // Only the files this call wrote are deleted when it fails: another job's never.
        var written = new List<string>();
        try
        {
            Directory.CreateDirectory(Folder);
            var backup = FreeStem(job.Started);
            AfterStem?.Invoke(backup);
            BackupFiles.WriteChecked(backup + ".bin", oldImage, null);
            written.Add(backup + ".bin");
            if (newRanges is not null)
            {
                BackupFiles.WriteChecked(backup + RangesExtension, Ranges(newRanges), null);
                written.Add(backup + RangesExtension);
            }

            var opened = job with { BackupFile = backup + ".bin", OldHash = oldHash };
            return opened with { Id = Record(opened) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SaveBackupException)
        {
            foreach (var file in written)
            {
                BackupFiles.TryDelete(file);
            }

            throw ex as SaveBackupException ?? new SaveBackupException(ex.Message, ex);
        }
    }

    /// <summary>
    /// The pages a drive card's write in place changes, as <see cref="Open"/> was given them; none for a job that has none.
    /// Throws <see cref="InvalidDataException"/> for a file of them that no longer reads whole.
    /// </summary>
    public IReadOnlyList<(long Offset, byte[] Bytes)> NewRanges(CardJobRecord job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!HasOwnBackup(job) || !File.Exists(RangesOf(job)))
        {
            return [];
        }

        var bytes = File.ReadAllBytes(RangesOf(job));
        var ranges = new List<(long, byte[])>();
        for (var at = 0; at < bytes.Length;)
        {
            if (bytes.Length - at < sizeof(long) + sizeof(int))
            {
                throw new InvalidDataException("The card job's new pages don't read whole.");
            }

            var offset = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(at));
            var length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + sizeof(long)));
            at += sizeof(long) + sizeof(int);
            if (length < 0 || length > bytes.Length - at)
            {
                throw new InvalidDataException("The card job's new pages don't read whole.");
            }

            ranges.Add((offset, bytes[at..(at + length)]));
            at += length;
        }

        return ranges;
    }

    /// <summary>
    /// Ends a job: its record goes, then the files it kept for itself in the jobs' folder. A save's backup it names is never
    /// deleted. A file that can't be deleted now is left, with no record that names it.
    /// </summary>
    public void Close(CardJobRecord job)
    {
        ArgumentNullException.ThrowIfNull(job);
        store.RemoveJob(job.Id);
        if (HasOwnBackup(job))
        {
            BackupFiles.TryDelete(job.BackupFile!);
            BackupFiles.TryDelete(RangesOf(job));
        }
    }

    /// <summary>
    /// Keeps a waiting record's save's folder as listed when the put-right noted what it holds as incomplete
    /// (<see cref="CardJobRecord.NotedListing"/>), so it isn't read again while it lists the same. A listing that can't be kept
    /// is left: the folder is read again at the next Connect.
    /// </summary>
    public void NoteListing(CardJobRecord job, string listing)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(listing);
        try
        {
            store.NoteListing(job.Id, listing);
        }
        catch (SqliteException)
        {
            // Read again next time.
        }
    }

    /// <summary>
    /// Keeps how the job saw its change of a memory card end, its record staying (<see cref="CardJobRecord.Ended"/>), so the
    /// next Connect names that cause alone. One that can't be kept is left: it names each cause there can be.
    /// </summary>
    public void NoteEnded(CardJobRecord job, CardJobEnd end)
    {
        ArgumentNullException.ThrowIfNull(job);
        try
        {
            store.NoteEnded(job.Id, end);
        }
        catch (SqliteException)
        {
            // Told as any cut.
        }
    }

    /// <summary>The jobs under way on this card (<see cref="CardSource.Is"/>), oldest first; none for a card Loadout doesn't know.</summary>
    public IReadOnlyList<CardJobRecord> OpenFor(CardSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return [.. store.Jobs().Where(job => source.Is(job.Source))];
    }

    /// <summary>
    /// The jobs under way on the memory cards and OPL's game cards of the PS2 with this console key, oldest first; none
    /// without a key.
    /// </summary>
    public IReadOnlyList<CardJobRecord> OpenForConsole(string consoleKey)
    {
        ArgumentNullException.ThrowIfNull(consoleKey);
        return consoleKey.Length == 0
            ? []
            : [.. store.Jobs().Where(job => job.Source.Kind is CardSourceKind.Ps2Slot or CardSourceKind.OplOnHdd
                && job.Source.Key.StartsWith(consoleKey + "|", StringComparison.Ordinal))];
    }

    /// <summary>
    /// The jobs under way on the cards of the drive with this key (<see cref="Drives.DriveTarget.Key"/>), oldest first: the
    /// tab lists a card only they name (K1, <see cref="CardList.DriveCardsOf"/>). None without a key.
    /// </summary>
    public IReadOnlyList<CardJobRecord> OpenForDrive(string driveKey)
    {
        ArgumentNullException.ThrowIfNull(driveKey);
        return driveKey.Length == 0
            ? []
            : [.. store.Jobs().Where(job => job.Source.Kind == CardSourceKind.OplOnDrive && job.Source.Key.StartsWith(driveKey + "|", StringComparison.Ordinal))];
    }

    /// <summary>
    /// True while a record is open on a memory card or OPL's card on the hard disk of a PS2 that gives a console key: a Connect
    /// that hasn't read the console's key connects for the put-right (<see cref="CardPutRight.FindAsync"/>) only then.
    /// </summary>
    public bool AnyOpenOnAPs2() =>
        store.Jobs().Any(job => job.Source.Kind is CardSourceKind.Ps2Slot or CardSourceKind.OplOnHdd && job.Source.Key.Length > 0);

    /// <summary>
    /// True for a record the put-right keeps until the user leaves it with the card's AbandonAsync (C13-4): a write to a
    /// drive card (<see cref="DriveCard.PutRightAsync"/>, <see cref="DriveCard.AbandonAsync"/>) or to OPL's card on the PS2's
    /// hard disk (<see cref="CardPutRight.FindAsync"/>, <see cref="OplHddCard.AbandonAsync"/>, task 13d) with a backup of its
    /// own (<see cref="HasOwnBackup"/>, which AbandonAsync asks for) that is gone, can't be read, or isn't the card the
    /// record's <see cref="CardJobRecord.OldHash"/> names (a record without one too), so the card can't be put back from it.
    /// Both put-rights judge the backup by the same check (<see cref="OwnBackup"/>). It reads the backup: call it off the UI
    /// thread.
    /// </summary>
    public bool KeptForGood(CardJobRecord job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return job.Kind is CardJobKind.WriteDrive or CardJobKind.WriteOplHdd && HasOwnBackup(job) && OwnBackup(job).Bytes is null;
    }

    /// <summary>
    /// A job's own backup of its card as it is now: its bytes, when it reads and is the card the record's
    /// <see cref="CardJobRecord.OldHash"/> names; else none, and whether it is gone (C17-3: its file or folder isn't there),
    /// can't be read now (another program holds it, an IO or access error), with why (<c>Unread</c>), or no longer matches (a
    /// record without the SHA-256 can't vouch for it either).
    /// </summary>
    internal static (byte[]? Bytes, OwnBackupState State, string? Unread) OwnBackup(CardJobRecord job)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(job.BackupFile!);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, OwnBackupState.Gone, CardTexts.PathFree(ex.Message, job.BackupFile!));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, OwnBackupState.Unreadable, CardTexts.PathFree(ex.Message, job.BackupFile!));
        }

        return job.OldHash is not null && string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), job.OldHash, StringComparison.OrdinalIgnoreCase)
            ? (bytes, OwnBackupState.Matches, null)
            : (null, OwnBackupState.NoLongerMatches, null);
    }

    /// <summary>
    /// Leaves a write to a card image whose backup can't put the card back, the user using the card as it is now (the
    /// card's AbandonAsync: <see cref="DriveCard.AbandonAsync"/>, <see cref="OplHddCard.AbandonAsync"/>): nothing is written
    /// to the card; the job's backup is kept as a whole card from before a change that didn't finish
    /// (<see cref="SaveBackups.BackUpWholeCard"/>, as it is, a card or not), or none when its file is gone; then the record
    /// closes. A backup that is there but can't be read now (another program holds it, an IO or access error) changes
    /// nothing, the record kept, with Error "… is still only read". Throws <see cref="SaveBackupException"/> when the backup
    /// can't be kept, the record kept. The caller checks the job is its card's.
    /// </summary>
    /// <param name="job">The card's write with a backup of its own.</param>
    /// <param name="source">The card, which names its whole-card backup and its news.</param>
    /// <param name="backups">Backups on this PC, which keep the backup.</param>
    internal CardNews Abandon(CardJobRecord job, CardSource source, SaveBackups backups)
    {
        byte[]? backup;
        try
        {
            backup = File.ReadAllBytes(job.BackupFile!);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            backup = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CardTexts.DriveBackupBusy(source.SentenceName, CardTexts.PathFree(ex.Message, job.BackupFile!));
        }

        if (backup is not null)
        {
            backups.BackUpWholeCard(backup, source, CardImage.Whole(backup).Saves, WholeCardReason.CutChange);
        }

        Close(job);
        return CardTexts.DriveAbandoned(source.SentenceName, job.Started, backup is not null);
    }

    /// <summary>Every job under way, oldest first.</summary>
    internal IReadOnlyList<CardJobRecord> All() => store.Jobs();

    /// <summary>True when the job's backup is its own raw copy of the card, in the jobs' folder, not a save's backup.</summary>
    internal bool HasOwnBackup(CardJobRecord job) =>
        job.BackupFile is { } file
        && string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), Folder, StringComparison.OrdinalIgnoreCase);

    private static string RangesOf(CardJobRecord job) => Path.ChangeExtension(job.BackupFile!, RangesExtension);

    // The pages as they are kept: each one's offset (64 bits), length (32 bits) and bytes, little-endian.
    private static byte[] Ranges(IReadOnlyList<(long Offset, byte[] Bytes)> ranges)
    {
        var bytes = new byte[ranges.Sum(range => sizeof(long) + sizeof(int) + range.Bytes.Length)];
        var at = 0;
        foreach (var (offset, data) in ranges)
        {
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(at), offset);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at + sizeof(long)), data.Length);
            at += sizeof(long) + sizeof(int);
            data.CopyTo(bytes, at);
            at += data.Length;
        }

        return bytes;
    }

    // Records a job: one that can't be recorded fails as its backup would, and its own files are deleted by the caller.
    private long Record(CardJobRecord job)
    {
        try
        {
            return store.AddJob(job);
        }
        catch (SqliteException ex)
        {
            throw new SaveBackupException(ex.Message, ex);
        }
    }

    // A name for a job's files, by when it started and eight random hex digits, so two jobs started in the same millisecond
    // never pick the same one, that no file has yet: one a crash or a lost database left is never written over. A few tries
    // at most: a folder where every name is taken is a failure to write, never a wait.
    private string FreeStem(DateTimeOffset started)
    {
        const int Tries = 16;
        var name = "job " + started.UtcDateTime.ToString("yyyy-MM-dd HH.mm.ss.fff", CultureInfo.InvariantCulture) + " ";
        for (var attempt = 0; attempt < Tries; attempt++)
        {
            var stem = Path.Combine(Folder, name + Suffix());
            if (!Path.Exists(stem + ".bin") && !Path.Exists(stem + RangesExtension))
            {
                return stem;
            }
        }

        throw new IOException("Loadout found no free name for the card's backup in its data folder.");
    }
}

/// <summary>What a card job's own backup of its card is now (<see cref="CardJobs.OwnBackup"/>).</summary>
internal enum OwnBackupState
{
    /// <summary>It reads, and is the card its record names.</summary>
    Matches,

    /// <summary>It reads, but isn't the card its record names (or the record names none).</summary>
    NoLongerMatches,

    /// <summary>Its file, or its folder, isn't there.</summary>
    Gone,

    /// <summary>It is there but can't be read now: another program holds it, or an IO or access error.</summary>
    Unreadable,
}
