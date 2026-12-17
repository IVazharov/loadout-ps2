using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// OPL's and NHDDL's game card on a drive plugged into this PC, <c>VMC\&lt;name&gt;.bin</c>, written in place, so the file
/// keeps its clusters and stays in one piece for OPL: a change is made on a copy in memory (<see cref="McChange"/>), the
/// card as it was is kept raw with a job record and the new pages (<see cref="CardJobs.Open"/>), only the pages that changed
/// are written into the file and flushed, and the file is read back whole from the drive; then the record and its files
/// go. A write that fails while the drive is still there is put back at once, and its record closed only once the drive
/// gives the card back as it was; one cut short by the drive going away keeps its record until
/// <see cref="PutRightAsync"/>, which the App runs before it reads a drive's cards. No record closes, deleting its backup,
/// before the drive itself gives back the card as it was judged. While a record is open the card is only read; one whose
/// backup can't be used stays until the user leaves it (<see cref="AbandonAsync"/>). The in-place write has no Cancel. A
/// drive gone, its root no longer there, is told as taken out at every step, never as a card that changed since its read
/// (<see cref="CardTakenOutException"/>, Tester H's H7); a card's file gone from a drive still plugged in is a card changed.
/// </summary>
/// <param name="drive">The drive.</param>
/// <param name="cardName">The card's name, its file's without <c>.bin</c>.</param>
/// <param name="source">The card, as the App names it from <see cref="CardNames"/> ("OPL's card for Kingdom Hearts II on USBSTICK (X:)").</param>
/// <param name="jobs">The card jobs' records.</param>
/// <param name="backups">Backups on this PC, which keep a card changed since its cut write.</param>
public sealed class DriveCard(DriveTarget drive, string cardName, CardSource source, CardJobs jobs, SaveBackups backups) : ICard
{
    private const string ReadBackProblem = "The card on the drive didn't read back as Loadout wrote it";

    private const string PutBackDone = ", so Loadout put it back as it was.";

    private const string PutBackProblem = "the card didn't read back as its backup";

    private const string OtherwiseOnTheDrive = "the drive didn't give back what Loadout read from it";

    // The unit a drive writes whole: a cut write stops between two of them, whatever the card's pages.
    private const int SectorBytes = 512;

    private const string CardFileExtension = ".bin";

    private readonly string _path = FileOn(drive.Root, cardName);

    public CardSource Source { get; } = source;

    public CardKind Kind => CardKind.OplOnDrive;

    /// <summary>The clock a job's record and a format take their time from.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Called after each range is written in place, with its index: tests cut the write there.</summary>
    internal Action<int>? AfterRange { get; set; }

    /// <summary>The SHA-1 of the card's file as the drive gives it back, past Windows' cache: tests make it differ.</summary>
    internal Func<string, string> ReadBackHash { get; set; } = path => DriveFileWriter.ReadBack(path, null, CancellationToken.None);

    /// <summary>Whether the drive is still there, asked after a write failed.</summary>
    internal Func<bool> DriveThere { get; set; } = () => Directory.Exists(drive.Root);

    /// <summary>Called once the change's card is open, right before it is read: tests make the drive go there (J6).</summary>
    internal Action? BeforeReadAll { get; set; }

    /// <summary>The full path of the card <paramref name="cardName"/>'s file on the drive at <paramref name="root"/>: <c>VMC\&lt;name&gt;.bin</c>.</summary>
    public static string FileOn(string root, string cardName)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cardName);
        return Path.Combine(root, "VMC", cardName + CardFileExtension);
    }

    /// <summary>
    /// The cards in the <c>VMC</c> folder at <paramref name="root"/>, a drive's: each <c>.bin</c> file's name without it, its
    /// size and its time (UTC), by name; none when the folder isn't there or can't be read.
    /// </summary>
    public static IReadOnlyList<(string Name, long Size, DateTime Modified)> CardsOn(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        try
        {
            var folder = new DirectoryInfo(Path.Combine(root, "VMC"));
            return folder.Exists
                ?
                [
                    .. folder.EnumerateFiles("*" + CardFileExtension)
                        .Where(file => file.Name.Length > CardFileExtension.Length && file.Name.EndsWith(CardFileExtension, StringComparison.OrdinalIgnoreCase))
                        .Select(file => (file.Name[..^CardFileExtension.Length], file.Length, file.LastWriteTimeUtc))
                        .OrderBy(card => card.Item1, StringComparer.OrdinalIgnoreCase),
                ]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
    }

    /// <summary>
    /// Puts right the writes to <paramref name="drive"/>'s cards that were cut short (<see cref="PutRightAsync"/>, each card
    /// by its record's name and source), when the drive is plugged in, and before its cards are read: the worst news (an
    /// Error before a Warn), or null when there was nothing to tell. Records of other drives stay as they are.
    /// </summary>
    public static async Task<CardNews?> PutRightOnAsync(DriveTarget drive, CardJobs jobs, SaveBackups backups, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(drive);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(backups);
        var own = drive.Key + "|";
        var cards = await Task.Run(
            () => jobs.All()
                .Where(job => job.Kind == CardJobKind.WriteDrive && job.Source.Kind == CardSourceKind.OplOnDrive && job.Source.Key.StartsWith(own, StringComparison.Ordinal))
                .DistinctBy(job => job.Source.Key)
                .ToList(),
            ct).ConfigureAwait(false);
        CardNews? news = null;
        foreach (var job in cards)
        {
            var told = await new DriveCard(drive, job.CardName, job.Source, jobs, backups).PutRightAsync(ct).ConfigureAwait(false);
            news = told is not null && (news is null || Rank(told) > Rank(news)) ? told : news;
        }

        return news;
    }

    /// <summary>
    /// The card as its file holds it now (<see cref="CardImage.Read"/>): only read while a change to it that didn't finish
    /// has its record open (<see cref="CardTexts.DriveNotPutRight"/>), and when its check fails (a multi-install only while
    /// <see cref="CardRules.MultiInstallWritable"/> is false).
    /// Throws <see cref="CardTakenOutException"/> (<see cref="CardTakenOutException.BeforeChange"/>) when the drive is gone, as
    /// every read and change of the card does (Tester H's H7).
    /// </summary>
    public Task<CardRead> ReadAsync(CancellationToken ct) => Task.Run(
        () =>
        {
            var reason = jobs.OpenFor(Source).Count > 0 ? CardTexts.DriveNotPutRight : null;
            try
            {
                return CardImage.Read(CardImage.ReadFile(_path), Kind, reason);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return DriveThere() ? CardImage.CantRead(ex.Message, reason) : throw Gone(ex);
            }
        },
        ct);

    /// <summary>
    /// The saves of <paramref name="folders"/> as the card's file holds them, each with why it can't be copied (a file that
    /// can't be read gives each its message); throws <see cref="CardTakenOutException"/> when the drive is gone (H7).
    /// </summary>
    public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(eachSave);
        var reads = await Task.Run<IReadOnlyList<SaveRead>>(
            () =>
            {
                byte[] file;
                try
                {
                    file = CardImage.ReadFile(_path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return DriveThere() ? [.. folders.Select(folder => SaveRead.CardFileUnread(folder, ex, Source.SentenceName))] : throw Gone(ex);
                }

                return CardImage.ReadSaves(file, folders);
            },
            ct).ConfigureAwait(false);
        foreach (var read in reads)
        {
            ct.ThrowIfCancellationRequested();
            await eachSave(read).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The card's file as it is, raw (<see cref="CardImage.Whole"/>); nothing is reported, as it is read at once. Throws
    /// <see cref="CardTakenOutException"/> when the drive is gone (H7).
    /// </summary>
    public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => Task.Run(
        () =>
        {
            try
            {
                var file = CardImage.ReadFile(_path);
                return CardImage.Whole(file) with { Sign = CardImage.Sign(file) };
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && !DriveThere())
            {
                throw Gone(ex);
            }
        },
        ct);

    /// <summary>
    /// Makes the changes in one write in place. Throws:
    /// <see cref="CardChangedException"/> while a change that didn't finish has its record open
    /// (<see cref="CardTexts.DriveNotPutRight"/>), and for a card that can't be read or changed now or isn't as it was read;
    /// <see cref="CardTakenOutException"/> (<see cref="CardTakenOutException.BeforeChange"/>) when the drive is gone before the
    /// write begins, nothing written and no record opened (Tester H's H7);
    /// <see cref="CardNoRoomException"/> and <see cref="McChangeException"/> as <see cref="ImageFileCard.ApplyAsync"/>;
    /// <see cref="SaveBackupException"/> when the card's backup can't be kept, nothing written;
    /// <see cref="CardTakenOutException"/> when the drive went away during the write or its read-back, the record kept;
    /// the write's own error when it failed with the drive still there, after the card was put back, the record closed only
    /// when the drive gives it back as it was; an <see cref="IOException"/> when the read-back didn't match, the card put
    /// back the same way; and the read-back's own error with the drive still there, the record kept for
    /// <see cref="PutRightAsync"/> to judge the card. Cancelling stops it only before the write starts.
    /// </summary>
    public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ops);
        return Task.Run(() => Write(old => CardImage.Change(old, ops), ct), ct);
    }

    /// <summary>
    /// Makes the card an empty one of the same size in place, its pages that change written as <see cref="ApplyAsync"/>
    /// writes (and throws as it does), when <see cref="CardRules.Format"/> allows it for the card as it is now;
    /// <paramref name="backupFile"/> isn't needed, as the job keeps its own.
    /// </summary>
    public Task FormatAsync(string? backupFile, CancellationToken ct) => FormatAsync(backupFile, null, ct);

    /// <summary>As the other, only while the file is still the one <paramref name="sign"/> was made of (final review A's I1).</summary>
    public Task FormatAsync(string? backupFile, string? sign, CancellationToken ct) => Task.Run(
        () => Write(
            old =>
            {
                var formatted = CardImage.Formatted(CardImage.Still(old, sign), Kind, Clock.GetUtcNow());
                return new McChangeResult(formatted, Ranges(old, formatted));
            },
            ct),
        ct);

    /// <summary>
    /// Puts right this card's writes that were cut short, when the drive is seen again, against the job's backup (checked
    /// first against the record's SHA-256) and new pages:
    /// <list type="bullet">
    /// <item>the card the backup, or all the new pages there (pages trusted only when, applied to the backup, they give the
    /// record's SHA-256 of the new card; without them the card is judged by that SHA-256), closes the record, with no news for
    /// the backup's card and Ok <see cref="CardTexts.ChangedAfterAll"/> for the new one (H4), once the drive itself gives back the card as it was read (<see cref="DriveFileWriter.ReadBack"/>, past Windows'
    /// cache); otherwise Error "… may not be whole", the record kept;</item>
    /// <item>every part outside the write the backup's and each 512-byte sector of the write the backup's or the new one
    /// is Loadout's own half-write: the backup is written back in place and read back from the drive (Warn "… is back as
    /// it was");</item>
    /// <item>anything else, another length, or no file (one the drive says isn't there as it is opened: a file that can't be
    /// read now keeps the record with Error "… may not be whole", J1) means the card was changed since: nothing is written, its backup
    /// is kept as a whole card from before a change that didn't finish (<see cref="SaveBackups.KeepJobBackup"/>), and Warn
    /// "… was changed since"; when that backup can't be kept in the saves folder, Error "… was changed since", the record
    /// kept;</item>
    /// <item>a backup on this PC that can't be read, or no longer matches the record (a record without its SHA-256 too),
    /// Error "… may not be whole", nothing written, the record kept until the user leaves it
    /// (<see cref="AbandonAsync"/>); one that can't be written back to the drive, Error "… isn't whole", the record
    /// kept.</item>
    /// </list>
    /// Each record is put right on its own: any error of one but cancellation keeps that record, with Error "… may not be
    /// whole", and the next is put right. The worst news is given (an Error before a Warn); null when there was nothing to
    /// tell, and while the drive isn't plugged in, its records kept. A drive taken out again as it is put right is never a
    /// card changed since: that record and the rest are kept, and M19 says so (<see cref="CardTexts.DriveTakenOutChecking"/>,
    /// Tester H's H7).
    /// </summary>
    public Task<CardNews?> PutRightAsync(CancellationToken ct) => Task.Run(
        () =>
        {
            if (!DriveThere())
            {
                return null;
            }

            CardNews? news = null;
            foreach (var job in jobs.OpenFor(Source).Where(job => job.Kind == CardJobKind.WriteDrive && jobs.HasOwnBackup(job)))
            {
                ct.ThrowIfCancellationRequested();
                CardNews? told;
                try
                {
                    told = PutRight(job);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // H7: the drive taken out again as it was put right: this record and the others wait for it, kept.
                    if (ex is CardTakenOutException || !DriveThere())
                    {
                        return CardTexts.DriveTakenOutChecking(DriveName, Source.SentenceName);
                    }

                    told = CardTexts.DriveNotChecked(Source.SentenceName, job.Started, ex.Message);
                }

                news = told is not null && (news is null || Rank(told) >= Rank(news)) ? told : news;
            }

            return news;
        },
        ct);

    /// <summary>
    /// Leaves a change to this card that didn't finish, when the user chooses to use the card as it is now: nothing is
    /// written to the card; the job's backup is kept as a whole card from before a change that didn't finish
    /// (<see cref="SaveBackups.BackUpWholeCard"/>, as it is, a card or not), or none when its file is gone; then the record
    /// closes, and the card can be changed again. A backup that is there but can't be read now (another program holds it,
    /// an IO or access error) stops it: nothing is written or deleted, the record is kept, and Error "… is still only read"
    /// says so, to try again. For a record whose backup can't be read or no longer matches, which
    /// <see cref="PutRightAsync"/> keeps (<see cref="CardJobs.KeptForGood"/>). Throws <see cref="ArgumentException"/> for a
    /// job that isn't this card's write with a backup of its own, and <see cref="SaveBackupException"/> when the backup can't
    /// be kept, the record kept.
    /// </summary>
    public Task<CardNews> AbandonAsync(CardJobRecord job, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.Kind != CardJobKind.WriteDrive || !Source.Is(job.Source) || !jobs.HasOwnBackup(job))
        {
            throw new ArgumentException("The job isn't a write to this drive card with a backup of its own.", nameof(job));
        }

        return Task.Run(() => jobs.Abandon(job, Source, backups), ct);
    }

    // How much a news line weighs: an Error before a Warn before the rest.
    private static int Rank(CardNews news) => news.Kind switch
    {
        CardNewsKind.Error => 2,
        CardNewsKind.Warn => 1,
        _ => 0,
    };

    // The pages of a card's file that differ, neighbours in one range.
    private static List<(long Offset, int Length)> Ranges(byte[] before, byte[] after)
    {
        var stride = Stride(before.Length);
        var ranges = new List<(long Offset, int Length)>();
        for (var at = 0; at < before.Length; at += stride)
        {
            if (before.AsSpan(at, stride).SequenceEqual(after.AsSpan(at, stride)))
            {
                continue;
            }

            if (ranges.Count > 0 && ranges[^1].Offset + ranges[^1].Length == at)
            {
                ranges[^1] = (ranges[^1].Offset, ranges[^1].Length + stride);
            }
            else
            {
                ranges.Add((at, stride));
            }
        }

        return ranges;
    }

    // A page's bytes on a card of that size, with its ECC when it has it.
    private static int Stride(long length)
    {
        try
        {
            return McLayout.PageStride(McSuperblock.SizeOf(length).Ecc);
        }
        catch (McFormatException)
        {
            return McLayout.PageBytes;
        }
    }

    // Writes source's bytes of each range into the file where they are.
    private static void Put(FileStream stream, IReadOnlyList<(long Offset, int Length)> ranges, byte[] source, Action<int>? afterRange)
    {
        for (var i = 0; i < ranges.Count; i++)
        {
            stream.Position = ranges[i].Offset;
            stream.Write(source, (int)ranges[i].Offset, ranges[i].Length);
            afterRange?.Invoke(i);
        }
    }

    // SHA-1 as DriveFileWriter.ReadBack gives it.
    private static string Sha1(byte[] bytes)
    {
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        sha1.AppendData(bytes);
        return Convert.ToHexStringLower(sha1.GetHashAndReset());
    }

    // SHA-256 as the card jobs' records keep it.
    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // The file's bytes: one that can't be read, or is larger than a card, isn't as it was read; its drive gone, it was taken
    // out (H7).
    private byte[] ReadAll(FileStream stream)
    {
        try
        {
            BeforeReadAll?.Invoke();
            if (stream.Length > CardImage.MostFileBytes)
            {
                throw new McFormatException(CardImage.TooLarge);
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
        catch (IOException ex)
        {
            throw DriveThere() ? new CardChangedException(ex.Message, ex) : Gone(ex);
        }
    }

    // The card's file read whole from one open, or null when its length isn't the card's, length (J1).
    private byte[]? ReadNow(int length)
    {
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != length)
        {
            return null;
        }

        var bytes = new byte[length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    // H7: the drive taken out before anything on the card changed, as a read or a write's start met it gone.
    private CardTakenOutException Gone(Exception ex) => new([], Source.SentenceName, ex, CardTexts.DriveGoneLog) { BeforeChange = true };

    // The drive as the tab names it, "USBSTICK (X:)", for the put-right's news (H7).
    private string DriveName => drive.Name + " (" + drive.Letter + ")";

    // Opens the card's file to write in place, Windows' cache aside for the writes (nothing left to flush at its close).
    private FileStream Open() => new(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read, bufferSize: 0);

    // The card's file changed by change, written in place as the class says.
    private void Write(Func<byte[], McChangeResult> change, CancellationToken ct)
    {
        if (jobs.OpenFor(Source).Count > 0)
        {
            throw new CardChangedException(CardTexts.DriveNotPutRight);
        }

        McChangeResult result;
        CardJobRecord job;
        byte[] old;
        Exception? failed = null;
        using (var stream = OpenForChange())
        {
            old = ReadAll(stream);
            result = change(old);
            ct.ThrowIfCancellationRequested();

            // The record's hashes are of exactly the bytes kept and written, as the store keeps them.
            job = jobs.Open(
                new CardJobRecord(
                    0,
                    CardJobKind.WriteDrive,
                    Source,
                    cardName,
                    string.Empty,
                    string.Empty,
                    false,
                    Sha256(old),
                    Sha256(result.Image),
                    null,
                    [],
                    [],
                    Clock.GetUtcNow()),
                old,
                [.. result.ChangedRanges.Select(range => (range.Offset, result.Image[(int)range.Offset..(int)(range.Offset + range.Length)]))]);
            try
            {
                Put(stream, result.ChangedRanges, result.Image, AfterRange);
                stream.Flush(flushToDisk: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!DriveThere())
                {
                    throw new CardTakenOutException([], Source.SentenceName, ex);
                }

                failed = ex;
            }
        }

        // The drive is still there: the card as it was goes back, read back from the drive before the record closes.
        if (failed is not null)
        {
            _ = PutBack(job, old, result.ChangedRanges);
            ExceptionDispatchInfo.Throw(failed);
        }

        string back;
        try
        {
            back = ReadBackHash(_path);
        }
        catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && !DriveThere())
        {
            throw new CardTakenOutException([], Source.SentenceName, ex);
        }

        if (back == Sha1(result.Image))
        {
            jobs.Close(job);
            return;
        }

        throw new IOException(ReadBackProblem + (PutBack(job, old, result.ChangedRanges) is null ? PutBackDone : "."));
    }

    // The card's file opened to change it: one that can't be opened isn't as it was read; its drive gone, it was taken out
    // (H7), nothing written.
    private FileStream OpenForChange()
    {
        try
        {
            return Open();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw DriveThere() ? new CardChangedException(ex.Message, ex) : Gone(ex);
        }
    }

    // Writes the card as it was back over the write's ranges, flushed, and closes the job once the drive gives the whole
    // card back as it was (null); otherwise the record and its backup stay, and this gives why.
    private string? PutBack(CardJobRecord job, byte[] old, IReadOnlyList<(long Offset, int Length)> ranges)
    {
        try
        {
            using (var stream = Open())
            {
                Put(stream, ranges, old, null);
                stream.Flush(flushToDisk: true);
            }

            if (ReadBackHash(_path) != Sha1(old))
            {
                return PutBackProblem;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }

        jobs.Close(job);
        return null;
    }

    // One cut write put right, as PutRightAsync says.
    private CardNews? PutRight(CardJobRecord job)
    {
        // The backup as CardJobs.KeptForGood judges it: one that can't be read, or no longer matches (a record without the
        // backup's SHA-256 can't vouch for it either), keeps the record until the user leaves it.
        var (backup, state, unread) = CardJobs.OwnBackup(job);
        if (state == OwnBackupState.Gone)
        {
            return CardTexts.DriveBackupGone(Source.SentenceName);
        }

        if (unread is not null)
        {
            return CardTexts.DriveBackupUnread(Source.SentenceName, unread);
        }

        if (backup is not { } old)
        {
            return CardTexts.DriveBackupChanged(Source.SentenceName, job.Started);
        }

        // The new pages, when they make the new card the record names (or the record names none); else, missing, damaged or
        // short of some ranges, they are none, and the card is judged by the new card's SHA-256.
        IReadOnlyList<(long Offset, byte[] Bytes)> pages;
        try
        {
            pages = jobs.NewRanges(job);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            pages = [];
        }

        if (pages.Any(page => page.Offset < 0 || page.Offset + page.Bytes.Length > old.Length))
        {
            pages = [];
        }

        var fresh = (byte[])old.Clone();
        foreach (var (offset, bytes) in pages)
        {
            bytes.CopyTo(fresh, offset);
        }

        if (pages.Count > 0 && job.NewHash is { } named && !string.Equals(Sha256(fresh), named, StringComparison.OrdinalIgnoreCase))
        {
            pages = [];
        }

        // The card's file as the drive gives it now, from one open (round 3b's Minor 2, J1): it is gone only when the drive says
        // it isn't there, the drive still there; with the drive gone, it was taken out again (H7); any other error, such as
        // one File.Exists would hide as "not there", keeps the record for a later check, never a card changed since.
        byte[]? current;
        try
        {
            current = ReadNow(old.Length);
        }
        catch (FileNotFoundException ex)
        {
            return DriveThere() ? Left(job) : throw Gone(ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DriveThere() ? CardTexts.DriveNotChecked(Source.SentenceName, job.Started, ex.Message) : throw Gone(ex);
        }

        // A file of another length than the card's was changed since.
        if (current is null)
        {
            return Left(job);
        }

        if (current.AsSpan().SequenceEqual(old)
            || (pages.Count > 0 && pages.All(page => current.AsSpan((int)page.Offset, page.Bytes.Length).SequenceEqual(page.Bytes)))
            || (pages.Count == 0 && job.NewHash is { } newHash && string.Equals(Sha256(current), newHash, StringComparison.OrdinalIgnoreCase)))
        {
            return Confirmed(job, current, changed: !current.AsSpan().SequenceEqual(old));
        }

        if (pages.Count == 0)
        {
            return Left(job);
        }

        // Loadout's own half-write: every sector outside the write the backup's, and each of its own the backup's or the new
        // one, by the drive's sectors, as a cut write stops between two of them (inside a card's page with ECC).
        var written = new bool[(old.Length + SectorBytes - 1) / SectorBytes];
        foreach (var (offset, bytes) in pages)
        {
            for (var sector = offset / SectorBytes; sector * SectorBytes < offset + bytes.Length; sector++)
            {
                written[sector] = true;
            }
        }

        for (var sector = 0; sector < written.Length; sector++)
        {
            var at = sector * SectorBytes;
            var length = Math.Min(SectorBytes, old.Length - at);
            var bytes = current.AsSpan(at, length);
            if (!bytes.SequenceEqual(old.AsSpan(at, length)) && !(written[sector] && bytes.SequenceEqual(fresh.AsSpan(at, length))))
            {
                return Left(job);
            }
        }

        // Its put-back cut by the drive going again keeps the record, for the next time it is plugged in (H7).
        return PutBack(job, old, [.. pages.Select(page => (page.Offset, page.Bytes.Length))]) is { } problem
            ? DriveThere() ? CardTexts.DriveNotWhole(Source.SentenceName, problem) : throw Gone(new IOException(problem))
            : CardTexts.DriveBackAsItWas(Source.SentenceName, job.Started);
    }

    // A card judged to need nothing: the record closes, deleting its backup, only when the drive itself gives back the card
    // as it was read, not Windows' cache of it; else the record and its backup stay. The new card there, the change was made
    // before the drive went, which the user was told may not have been: it says so, once (H4).
    private CardNews? Confirmed(CardJobRecord job, byte[] current, bool changed)
    {
        if (ReadBackHash(_path) != Sha1(current))
        {
            return CardTexts.DriveNotChecked(Source.SentenceName, job.Started, OtherwiseOnTheDrive);
        }

        jobs.Close(job);
        return changed ? CardTexts.ChangedAfterAll(Source.SentenceName, drive: true) : null;
    }

    // A card changed since its cut write: left as it is, its backup kept under ON THIS PC as a whole card; when that can't
    // be done, the record and its own backup stay.
    private CardNews Left(CardJobRecord job)
    {
        try
        {
            backups.KeepJobBackup(job);
        }
        catch (SaveBackupException ex)
        {
            return CardTexts.DriveBackupNotKept(Source.SentenceName, job.Started, ex.Message);
        }

        return CardTexts.DriveChangedSince(Source.SentenceName, job.Started);
    }
}
