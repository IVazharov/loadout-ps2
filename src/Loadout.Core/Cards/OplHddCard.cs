using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// OPL's game card on the PS2's hard disk, <c>VMC/&lt;name&gt;.bin</c> in OPL's partition, changed through Loadout Bay by
/// "Copy on PC, then replace": the card is read whole over a connection of its own (PATH_READ) and
/// changed and checked on this PC (<see cref="McChange"/>); the card as it was is kept raw with the job's record and both
/// SHA-256s (<see cref="CardJobs.Open"/>); the old file is deleted and the new one written in the room it freed, both with
/// a yes from the user; the new file is read back whole and compared, and its pieces counted (FILE_RUNS, which OPL refuses at
/// <see cref="BayWire.VmcMaxRuns"/> or more); then the record closes and its backup goes. A write that fails while connected,
/// one that doesn't read back as written, or one in too many pieces puts the card as it was back at once, the same way, its
/// pieces counted too (<see cref="CardWriteFailedException"/>, whose news says what happened); a lost connection leaves the
/// record for the next Connect (<see cref="CardPutRight.FindAsync"/>, through <see cref="PutRightAsync"/>), as does a
/// put-back that fails. A cut write leaves at most <c>&lt;name&gt;.part</c> in OPL's partition, which the next write of the
/// name takes over (bay-protocol.md, "Writing safely"). While a record is open the card is only read; one whose backup can't
/// be used stays until the user leaves it (<see cref="AbandonAsync"/>). The one write has no Cancel. Delete this card… and Put
/// it back are OplHddCard.Delete.cs's.
/// </summary>
public sealed partial class OplHddCard : ICard
{
    private const string FileExtension = ".bin";

    // For the log: why the put-back's copy isn't the card as it was.
    private const string NotAsItsBackup = "it didn't read back as its backup";

    internal const string TooOld = "This Loadout Bay is too old to change OPL's cards on the PS2's hard disk. Update Loadout Bay.";

    private readonly Func<CancellationToken, Task<LoadoutBayClient>> _connect;

    private readonly string _vmcFolder;

    private readonly string _cardName;

    private readonly CardJobs _jobs;

    private readonly SaveBackups _backups;

    /// <param name="connect">Opens a new connection to Loadout Bay, which the card closes again.</param>
    /// <param name="vmcFolder">OPL's <c>VMC</c> folder on the hard disk (<see cref="Ps2CardReader.VmcFolderOf"/>).</param>
    /// <param name="cardName">The card's name, its file's without <c>.bin</c>.</param>
    /// <param name="source">The card, as backups and card jobs name it (<see cref="BayMemoryCards.SourceOf"/>).</param>
    /// <param name="jobs">The card jobs' records.</param>
    /// <param name="backups">Backups on this PC, which keep the card's backup when OPL won't use a copy put back.</param>
    public OplHddCard(Func<CancellationToken, Task<LoadoutBayClient>> connect, string vmcFolder, string cardName, CardSource source, CardJobs jobs, SaveBackups backups)
    {
        ArgumentNullException.ThrowIfNull(connect);
        ArgumentException.ThrowIfNullOrEmpty(vmcFolder);
        ArgumentException.ThrowIfNullOrEmpty(cardName);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(backups);
        _connect = connect;
        _vmcFolder = vmcFolder;
        _cardName = cardName;
        _jobs = jobs;
        _backups = backups;
        Source = source;
    }

    public CardSource Source { get; }

    public CardKind Kind => CardKind.OplOnHdd;

    /// <summary>The clock a job's record and a format take their time from.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>
    /// The card as listed from its superblock, FAT and folder clusters (<see cref="Ps2CardReader.ReadOplCardAsync"/>), only
    /// read while a change to it that didn't finish has its record open (<see cref="CardTexts.DriveNotPutRight"/>).
    /// </summary>
    public async Task<CardRead> ReadAsync(CancellationToken ct)
    {
        using var bay = await _connect(ct).ConfigureAwait(false);
        var read = await Ps2CardReader.ReadOplCardAsync(bay, _vmcFolder, _cardName, ct).ConfigureAwait(false);
        return _jobs.OpenFor(Source).Count > 0 ? read with { ReadOnlyReason = CardTexts.DriveNotPutRight } : read;
    }

    /// <summary>
    /// The saves from the card read whole over one connection (<see cref="CardImage.ReadSaves(byte[], IReadOnlyList{string})"/>):
    /// each one's contents, or why it can't be copied; a card Loadout Bay fails to read, or gives less of than its folder lists
    /// (<see cref="Ps2CardReader.ReadFileAsync"/>), gives each its failure.
    /// </summary>
    public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(eachSave);
        IReadOnlyList<SaveRead> reads;
        try
        {
            reads = CardImage.ReadSaves(await ReadWholeAsync(ct).ConfigureAwait(false), folders);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            reads = [.. folders.Select(folder => new SaveRead(folder, null, ex.Message))];
        }

        foreach (var read in reads)
        {
            ct.ThrowIfCancellationRequested();
            await eachSave(read).ConfigureAwait(false);
        }
    }

    /// <summary>The card's file as it is, raw (<see cref="CardImage.Whole"/>), read over a connection of its own.</summary>
    public async Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) =>
        CardImage.Whole(await ReadWholeAsync(ct).ConfigureAwait(false));

    /// <summary>
    /// Makes the changes in one write, as the class says. Throws, nothing changed: <see cref="CardChangedException"/> while
    /// a change that didn't finish has its record open, for a card Loadout Bay can't read or name, one whose name FILE_RUNS
    /// can't take (<see cref="CardTexts.OplNameOnlyRead"/>), and one that isn't as read (as <see cref="CardImage.Change"/>,
    /// with <see cref="CardNoRoomException"/> and <see cref="McChangeException"/>); <see cref="SaveBackupException"/> when
    /// the card's backup can't be kept; a Loadout Bay too old (<see cref="LoadoutBayException.NeedsNewerBay"/>);
    /// <see cref="CardReadLostException"/> for the connection lost, or a reply that never came, while it reads the card for its
    /// backup, before the record opens (J3); Loadout Bay's
    /// refusal of the delete, the card as it was and the record closed. Then: <see cref="CardWriteFailedException"/> when
    /// the write failed while connected, didn't read back as written or landed in too many pieces, its news telling whether
    /// the card is back as it was (the record closed), back in too many pieces too (its backup kept as a whole card) or not
    /// whole (the record kept); and the lost connection's <see cref="LoadoutBayException"/>, the record kept. Before such a
    /// put-back, a whole write and read again, <paramref name="progress"/> hears a <see cref="CardStep.PuttingBack"/> step
    /// (G10). Cancelling stops it only before its record opens.
    /// </summary>
    public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ops);
        return WriteAsync(old => CardImage.Change(old, ops).Image, progress, ct);
    }

    /// <summary>
    /// Makes the card an empty one of the same size (<see cref="CardImage.Formatted"/>, when <see cref="CardRules.Format"/>
    /// allows it), written as <see cref="ApplyAsync"/> writes, and throwing as it does; <paramref name="backupFile"/> isn't
    /// needed, as the job keeps its own.
    /// </summary>
    public Task FormatAsync(string? backupFile, CancellationToken ct) => WriteAsync(old => CardImage.Formatted(old, Kind, Clock.GetUtcNow()), null, ct);

    /// <summary>
    /// Leaves a change to this card that didn't finish, when the user chooses to use the card as it is now, as
    /// <see cref="DriveCard.AbandonAsync"/> leaves a drive card's: nothing is written to the card or OPL's
    /// partition, and Loadout Bay isn't asked anything, as only this PC changes; the job's backup is kept as a whole card from
    /// before a change that didn't finish (<see cref="SaveBackups.BackUpWholeCard"/>, as it is, a card or not), or none when
    /// its file is gone; then the record closes, and the card can be changed again. A backup that is there but can't be read
    /// now (another program holds it, an IO or access error) stops it: nothing is written or deleted, the record is kept, and
    /// Error "… is still only read" says so, to try again. For a record whose backup can't be read or no longer matches,
    /// which <see cref="PutRightAsync"/> keeps at every Connect (<see cref="CardJobs.KeptForGood"/>).
    /// Delete this card…'s record (<see cref="CardJobKind.DeleteOplHdd"/>) only closes, whatever its backup is, as nothing is put
    /// back from it: its whole-card backup stays where it is. Throws
    /// <see cref="ArgumentException"/> for a job that isn't this card's write (another console's included) with a backup of
    /// its own, and <see cref="SaveBackupException"/> when the backup can't be kept, the record kept.
    /// </summary>
    public Task<CardNews> AbandonAsync(CardJobRecord job, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (job.Kind == CardJobKind.DeleteOplHdd && Source.Is(job.Source))
        {
            _jobs.Close(job);
            return Task.FromResult(CardTexts.CardDeleteAbandoned(Source.SentenceName, job.BackupFile is { } copy && File.Exists(copy)));
        }

        if (job.Kind != CardJobKind.WriteOplHdd || !Source.Is(job.Source) || !_jobs.HasOwnBackup(job))
        {
            throw new ArgumentException("The job isn't a write to this card on the PS2's hard disk with a backup of its own.", nameof(job));
        }

        return Task.Run(() => _jobs.Abandon(job, Source, _backups), ct);
    }

    /// <summary>
    /// Puts right a write of OPL's card on the PS2's hard disk that was cut short (<see cref="CardJobKind.WriteOplHdd"/>), at
    /// the next Connect, over <paramref name="bay"/>: the card's file in <paramref name="vmcFolder"/>
    /// <list type="bullet">
    /// <item>the new image or the old one whole, either in fewer pieces than OPL refuses (FILE_RUNS), closes the record: the new
    /// one with Ok <see cref="CardTexts.ChangedAfterAll"/>, as the change was made though the user was told it may not have
    /// been (G13), the old one with no news. The new image in too many pieces is put back as the write would have (<see cref="CardTexts.OplInPieces"/>); the
    /// old one, which may be a copy put back whose pieces were never counted, keeps its backup as a whole card, nothing put
    /// back (Error <see cref="CardTexts.OplOldInPieces"/>), so the backup is never deleted quietly;</item>
    /// <item>missing: the job's backup is written back (Warn <see cref="CardTexts.OplBackAsItWas"/>);</item>
    /// <item>neither image but a card that passes its check (OPL saved into it, a new card given): on the hard disk a
    /// half-written card never has the card's name, so it was changed since, and is left as it is, its backup kept as a whole
    /// card from before a change that didn't finish (Warn <see cref="CardTexts.OplChangedSince"/>; Error
    /// <see cref="CardTexts.OplBackupNotKept"/> when that can't be kept, the record kept);</item>
    /// <item>a file that isn't a card or fails its check: kept raw on this PC first (<see cref="SaveBackups.BackUpWholeCard"/>),
    /// then deleted and the backup written back (the Warn says the card that was there is kept too).</item>
    /// </list>
    /// Before anything goes back, the raw copy of the file there included, the job's backup is read and its SHA-256 compared
    /// with the record's: a backup that doesn't match, is gone or can't be read copies and writes nothing (C17-3: Error
    /// <see cref="CardTexts.OplBackupNoLongerMatches"/> and <see cref="CardTexts.OplBackupGone"/>, the record kept until the
    /// user leaves it, <see cref="AbandonAsync"/>; <see cref="CardTexts.OplBackupBusy"/> for one another program holds now, to
    /// try again at the next Connect), so a record stuck so adds no copy at each Connect. The put-back is
    /// the write's own (delete, write, read back, pieces), <paramref name="puttingBack"/> called before it sends anything, so
    /// closing Loadout asks meanwhile: one that fails keeps the record (Error
    /// <see cref="CardTexts.OplNotWhole"/>); one in too many pieces keeps its backup as a whole card (Error
    /// <see cref="CardTexts.OplPutBackInPieces"/>). A card Loadout Bay fails to list, read or count keeps the record (Error
    /// <see cref="CardTexts.OplNotChecked"/>); a name no request can carry keeps it with no news. A lost connection throws,
    /// the record kept.
    /// </summary>
    internal static async Task<CardNews?> PutRightAsync(LoadoutBayClient bay, string vmcFolder, CardJobRecord job, CardJobs jobs, SaveBackups backups, Action? puttingBack = null)
    {
        var fileName = job.CardName + FileExtension;
        if (PathOf(vmcFolder, fileName) is not { } path || !BayWire.IsFileName(fileName))
        {
            return null;
        }

        var name = job.Source.SentenceName;
        byte[]? there;
        string? hash = null;
        int? runs = null;
        try
        {
            there = await ThereAsync(bay, vmcFolder, path, fileName, CancellationToken.None).ConfigureAwait(false);
            hash = there is null ? null : Sha256(there);
            if (Is(hash, job.NewHash) || Is(hash, job.OldHash))
            {
                runs = await bay.GetFileRunsAsync(BayFolder.Vmc, fileName, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return CardTexts.OplNotChecked(name, job.Started, ex.Message);
        }

        if (runs < BayWire.VmcMaxRuns)
        {
            // The new card whole: the change was made before the cut, which the user was told may have failed (G13).
            jobs.Close(job);
            return Is(hash, job.NewHash) ? CardTexts.ChangedAfterAll(name) : null;
        }

        if (Is(hash, job.OldHash))
        {
            // The old card whole, but in more pieces than OPL takes (a copy put back whose pieces were never counted, or the
            // file as it always was): nothing is put back, and its backup is kept.
            return KeptInPieces(job, backups, CardTexts.OplOldInPieces(name, job.Started));
        }

        if (there is not null && !Is(hash, job.NewHash) && IsCard(there))
        {
            try
            {
                backups.KeepJobBackup(job);
            }
            catch (SaveBackupException ex)
            {
                return CardTexts.OplBackupNotKept(name, job.Started, ex.Message);
            }

            return CardTexts.OplChangedSince(name, job.Started);
        }

        // From here the job's backup goes back: it must be the card its record names before anything is copied or written.
        var (old, problem) = ReadBackup(job);
        if (old is null)
        {
            return problem!;
        }

        if (Is(hash, job.NewHash))
        {
            // The new card whole, but in more pieces than OPL takes: put back as the write would have.
            return await PutBackAsync(bay, vmcFolder, job, old, jobs, backups, puttingBack, CardTexts.OplInPieces(name), CardTexts.OplInPieces(name) with { Detail = CardTexts.OplBackInPiecesToo })
                .ConfigureAwait(false);
        }

        if (there is not null)
        {
            // Not a card, or one whose check fails: Loadout's half-write never has the card's name, so it is kept first.
            try
            {
                backups.BackUpWholeCard(there, job.Source, CardImage.Whole(there).Saves, WholeCardReason.CutChange);
            }
            catch (SaveBackupException ex)
            {
                return CardTexts.OplNotWhole(name, CardTexts.OplThereNotKept(ex.Message));
            }
        }

        return await PutBackAsync(
            bay,
            vmcFolder,
            job,
            old,
            jobs,
            backups,
            puttingBack,
            CardTexts.OplBackAsItWas(name, job.Started, there is not null),
            CardTexts.OplPutBackInPieces(name, job.Started)).ConfigureAwait(false);
    }

    /// <summary>
    /// Replaces the card's file by <paramref name="image"/>, as the class says: the file deleted (with a yes from the user; one
    /// that isn't there is fine), the image written (PATH_WRITE and PATH_COMMIT with the yes), read back whole and compared by
    /// SHA-256, then its pieces counted. A delete Loadout Bay refuses or fails leaves the file as it was when it reads back
    /// as <paramref name="unchanged"/> (<see cref="Replaced.NotDeleted"/>), and goes on when the file went after all. Any other
    /// failure with a status is <see cref="Replaced.Failed"/> with why; a lost connection throws.
    /// </summary>
    internal static async Task<ReplaceOutcome> ReplaceAsync(LoadoutBayClient bay, string vmcFolder, string fileName, byte[] image, string? unchanged)
    {
        var path = PathOf(vmcFolder, fileName) ?? throw new ArgumentException("No path can name the card.", nameof(fileName));
        try
        {
            await bay.DeletePathAsync(path, confirmed: true, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNotFound)
        {
            // Not there: nothing to delete.
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            // The listing tells whether it went all the same.
            byte[]? still;
            try
            {
                still = await ThereAsync(bay, vmcFolder, path, fileName, CancellationToken.None).ConfigureAwait(false);
            }
            catch (LoadoutBayException look) when (look.Status != 0)
            {
                return new ReplaceOutcome(Replaced.Failed, ex.Message, ex);
            }

            if (still is not null)
            {
                return unchanged is not null && Same(still, unchanged) ? new ReplaceOutcome(Replaced.NotDeleted, ex.Message, ex) : new ReplaceOutcome(Replaced.Failed, ex.Message, ex);
            }
        }

        return await WriteNewAsync(bay, path, fileName, image).ConfigureAwait(false);
    }

    // Writes the card's file where there is none of its name, reads it back whole and compares it, then counts its pieces.
    private static async Task<ReplaceOutcome> WriteNewAsync(LoadoutBayClient bay, string path, string fileName, byte[] image)
    {
        byte[] back;
        try
        {
            await bay.WritePathAsync(path, image, confirmed: true, null, CancellationToken.None).ConfigureAwait(false);
            back = await Ps2CardReader.ReadFileAsync(bay, path, image.Length, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return new ReplaceOutcome(Replaced.Failed, ex.Message, ex);
        }

        if (Sha256(back) != Sha256(image))
        {
            return new ReplaceOutcome(Replaced.Failed, CardTexts.OplNotAsWritten, null);
        }

        int runs;
        try
        {
            runs = await bay.GetFileRunsAsync(BayFolder.Vmc, fileName, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            return new ReplaceOutcome(Replaced.Failed, ex.Message, ex);
        }

        return runs < BayWire.VmcMaxRuns ? new ReplaceOutcome(Replaced.Whole, null, null) : new ReplaceOutcome(Replaced.InPieces, null, null);
    }

    // SHA-256 as the card jobs' records keep it.
    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // J3: the connection lost, or a reply that never came, before anything was sent; a Loadout Bay too old isn't one, nor
    // another PS2 at the address, which answered.
    private static bool LostBeforeChange(LoadoutBayException ex) => Ps2CardReader.Lost(ex) && !ex.NeedsNewerBay && ex is not OtherPs2Exception;

    // The Memory cards tab's oldest Loadout Bay, as the reads ask it (Ps2CardReader.MinBayVersion).
    private static void ThrowIfTooOld(LoadoutBayClient bay)
    {
        if (Ps2CardReader.TooOld(bay.Hello))
        {
            throw new LoadoutBayException(TooOld) { NeedsNewerBay = true };
        }
    }

    private static bool Same(byte[] bytes, string? hash) => Is(Sha256(bytes), hash);

    // Two SHA-256s in hex the same, neither missing.
    private static bool Is(string? hash, string? expected) => hash is not null && expected is not null && string.Equals(hash, expected, StringComparison.OrdinalIgnoreCase);

    // A card that opens and passes its check, as a game's card OPL or Loadout wrote whole.
    private static bool IsCard(byte[] file)
    {
        try
        {
            return McImage.Open(file).Check.Ok;
        }
        catch (IOException)
        {
            return false;
        }
    }

    // A path to a name in a folder, or null for one no path may carry.
    private static string? PathOf(string folder, string name) => Ps2CardReader.PathOf(folder + "/", name);

    // The card's file when its folder lists it, read whole; null when it isn't there. One that reads less far than it lists is
    // the hard disk's failure, which Loadout Bay gives without an error: never a card that was cut short, nor the whole one.
    private static async Task<byte[]?> ThereAsync(LoadoutBayClient bay, string vmcFolder, string path, string fileName, CancellationToken ct) =>
        await ListedAsync(bay, vmcFolder, fileName, ct).ConfigureAwait(false) is { } listed ? await WholeFile.ReadAsync(bay, path, listed.Size, ct).ConfigureAwait(false) : null;

    // The card's file as its folder lists it; null when it doesn't.
    private static async Task<BayPathEntry?> ListedAsync(LoadoutBayClient bay, string vmcFolder, string fileName, CancellationToken ct) =>
        (await bay.ListPathAsync(vmcFolder, allNames: true, ct).ConfigureAwait(false)).FirstOrDefault(entry => !entry.IsFolder && entry.Name == fileName);

    // The same for a card that must be there: Loadout Bay's own failure for one that isn't.
    private static async Task<byte[]> WholeAsync(LoadoutBayClient bay, string vmcFolder, string path, string fileName, CancellationToken ct) =>
        await ThereAsync(bay, vmcFolder, path, fileName, ct).ConfigureAwait(false) ?? await bay.ReadPathAsync(path, ct).ConfigureAwait(false);

    // The job's backup when it reads and is the card its record names (its SHA-256 the record's OldHash); else null and the
    // Error that says why (C17-3): one that no longer matches or is gone keeps the record until the user uses the card as it
    // is, never saying to connect again; one another program holds now is tried again at the next Connect. Judged as
    // CardJobs.KeptForGood judges it, so a record kept for this reason has the user's way out (AbandonAsync).
    private static (byte[]? Old, CardNews? Problem) ReadBackup(CardJobRecord job) => CardJobs.OwnBackup(job) switch
    {
        ({ } old, _, _) => (old, null),
        (_, OwnBackupState.Gone, _) => (null, CardTexts.OplBackupGone(job.Source.SentenceName)),
        (_, OwnBackupState.Unreadable, var unread) => (null, CardTexts.OplBackupBusy(job.Source.SentenceName, unread ?? string.Empty)),
        _ => (null, CardTexts.OplBackupNoLongerMatches(job.Source.SentenceName)),
    };

    // The job's backup, checked by ReadBackup, written back as ReplaceAsync replaces: whole, the record closes with done's
    // news; in too many pieces, its backup is kept as a whole card with inPieces' news; otherwise the record stays with Error
    // "… isn't whole". puttingBack hears it first, before anything is sent (J2).
    private static async Task<CardNews> PutBackAsync(
        LoadoutBayClient bay, string vmcFolder, CardJobRecord job, byte[] old, CardJobs jobs, SaveBackups backups, Action? puttingBack, CardNews done, CardNews inPieces)
    {
        puttingBack?.Invoke();
        var back = await ReplaceAsync(bay, vmcFolder, job.CardName + FileExtension, old, null).ConfigureAwait(false);
        return Ended(back, job, jobs, backups, done, inPieces) ?? CardTexts.OplNotWhole(job.Source.SentenceName, Why(back));
    }

    // What a put-back's outcome means for its record: whole closes it (done); in too many pieces keeps its backup as a whole
    // card (inPieces); null for a put-back that failed, the record kept.
    private static CardNews? Ended(ReplaceOutcome back, CardJobRecord job, CardJobs jobs, SaveBackups backups, CardNews done, CardNews inPieces)
    {
        switch (back.Kind)
        {
            case Replaced.Whole:
                jobs.Close(job);
                return done;
            case Replaced.InPieces:
                return KeptInPieces(job, backups, inPieces);
            default:
                return null;
        }
    }

    // A card on the hard disk whole as the job's backup but in more pieces than OPL takes: the backup is kept as a whole card,
    // which closes the record; one that can't be kept stays as the open job's own, which WHOLE-CARD BACKUPS lists too, and the record
    // with it, so the next Connect counts the pieces again. Never a quiet close, which would delete that backup.
    private static CardNews KeptInPieces(CardJobRecord job, SaveBackups backups, CardNews news)
    {
        try
        {
            backups.KeepJobBackup(job);
        }
        catch (SaveBackupException)
        {
            // The record and its backup stay.
        }

        return news;
    }

    // A connection that changes the card, which is in the partition OPL used as the page read it: where OPL uses another by now, this one is no
    // longer OPL's, and a save written into it would never be seen again.
    private async Task<LoadoutBayClient> ConnectToChangeAsync(CancellationToken ct)
    {
        var bay = await _connect(ct).ConfigureAwait(false);
        bay.OplWas = Loadout.Files.Place.Of(_vmcFolder)?.Place.Name;
        return bay;
    }

    // Why a put-back failed, for "Loadout couldn't put its backup back: …".
    private static string Why(ReplaceOutcome back) => back.Why == CardTexts.OplNotAsWritten ? NotAsItsBackup : back.Why ?? NotAsItsBackup;

    // The card's file read whole over a connection of its own.
    private async Task<byte[]> ReadWholeAsync(CancellationToken ct)
    {
        using var bay = await _connect(ct).ConfigureAwait(false);
        ThrowIfTooOld(bay);
        var fileName = _cardName + FileExtension;
        return await WholeAsync(bay, _vmcFolder, PathOf(_vmcFolder, fileName) ?? throw new CardChangedException(CardTexts.NameUnread), fileName, ct).ConfigureAwait(false);
    }

    // The card's file changed by change and written as the class says; progress hears when a write that failed is put back
    // (G10), a whole write and read again that the job's busy line tells.
    private async Task WriteAsync(Func<byte[], byte[]> change, IProgress<CardStep>? progress, CancellationToken ct)
    {
        var fileName = _cardName + FileExtension;
        if (_jobs.OpenFor(Source).Count > 0)
        {
            throw new CardChangedException(CardTexts.DriveNotPutRight);
        }

        if (!BayWire.IsFileName(fileName))
        {
            throw new CardChangedException(CardTexts.OplNameOnlyRead);
        }

        var path = PathOf(_vmcFolder, fileName) ?? throw new CardChangedException(CardTexts.NameUnread);

        // J3: the connection lost, or a reply that never came, before the record opens changed nothing: said so, never as a
        // write cut short.
        LoadoutBayClient connected;
        try
        {
            connected = await ConnectToChangeAsync(ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (LostBeforeChange(ex))
        {
            throw new CardReadLostException(ex);
        }

        using var bay = connected;
        ThrowIfTooOld(bay);
        byte[] old;
        try
        {
            if (await bay.WhyOplWaitsAsync(_vmcFolder, ct).ConfigureAwait(false) is { } waits)
            {
                throw new CardChangedException(waits) { Held = true };
            }

            old = await WholeAsync(bay, _vmcFolder, path, fileName, ct).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (ex.Status != 0)
        {
            throw new CardChangedException(ex.Message, ex);
        }
        catch (LoadoutBayException ex) when (LostBeforeChange(ex))
        {
            throw new CardReadLostException(ex);
        }

        if (old.LongLength > CardImage.MostFileBytes)
        {
            throw new CardChangedException(CardImage.TooLarge);
        }

        var fresh = change(old);
        ct.ThrowIfCancellationRequested();

        // From here on there is no Cancel: between the delete and the read-back the card isn't on the PS2 whole.
        var job = _jobs.Open(
            new CardJobRecord(0, CardJobKind.WriteOplHdd, Source, _cardName, string.Empty, string.Empty, false, Sha256(old), Sha256(fresh), null, [], [], Clock.GetUtcNow()),
            old,
            null);
        var written = await ReplaceAsync(bay, _vmcFolder, fileName, fresh, job.OldHash).ConfigureAwait(false);
        switch (written.Kind)
        {
            case Replaced.Whole:
                _jobs.Close(job);
                return;
            case Replaced.NotDeleted:
                // Loadout Bay refused or failed the delete, and the card reads back as it was: nothing changed.
                _jobs.Close(job);
                throw written.Failure!;
        }

        var cause = written.Kind == Replaced.InPieces ? CardTexts.OplInPieces(Source.SentenceName) : CardTexts.OplNotWritten(Source.SentenceName, written.Why!);
        progress?.Report(new CardStep(0, 1, _cardName) { PuttingBack = true });
        var back = await ReplaceAsync(bay, _vmcFolder, fileName, old, null).ConfigureAwait(false);
        var news = Ended(back, job, _jobs, _backups, cause, cause with { Detail = CardTexts.OplBackInPiecesToo })
            ?? CardTexts.OplNotWhole(Source.SentenceName, Why(back));
        throw new CardWriteFailedException(news, written.Failure);
    }

    /// <summary>What <see cref="ReplaceAsync"/> came to.</summary>
    internal enum Replaced
    {
        /// <summary>Written, read back as sent, and in fewer pieces than OPL refuses.</summary>
        Whole,

        /// <summary>Written and read back as sent, but in as many pieces as OPL refuses, or more.</summary>
        InPieces,

        /// <summary>Loadout Bay refused or failed the delete, and the file is as it was: nothing changed.</summary>
        NotDeleted,

        /// <summary>Failed with the connection still there: the file may be missing or not the one sent.</summary>
        Failed,
    }

    /// <summary>A replace's outcome, why it failed, and Loadout Bay's failure when it gave one.</summary>
    internal sealed record ReplaceOutcome(Replaced Kind, string? Why, LoadoutBayException? Failure);
}

/// <summary>
/// A write of OPL's card on the PS2's hard disk failed while Loadout was still connected: Loadout Bay failed it, it didn't
/// read back as written, or it landed in too many pieces for OPL. <see cref="News"/> is the Error to show, which says
/// whether the card is back as it was ("… couldn't be written", "… couldn't be written in one piece"), back but OPL won't
/// use that copy either (its backup kept as a whole card), or not whole ("… isn't whole", its record kept for the next
/// Connect). Loadout Bay's failure, when there was one, is inside.
/// </summary>
public sealed class CardWriteFailedException(CardNews news, Exception? innerException = null) : IOException(news.Detail, innerException)
{
    public CardNews News { get; } = news;
}
