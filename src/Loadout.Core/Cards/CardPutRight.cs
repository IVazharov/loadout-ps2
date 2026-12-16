using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// A card job's record found at a Connect (<see cref="CardPutRight.FindAsync"/>): the news when it was put right or closed
/// with something to tell, or the question it asks, its record kept until the answer (<see cref="CardPutRight.ResolveAsync"/>).
/// </summary>
public sealed record CardFinding(CardJobRecord Job, CardNews? News, CardQuestion? Question);

/// <summary>
/// The connection to Loadout Bay was lost while <see cref="CardPutRight.FindAsync"/> dealt with the console's records:
/// <see cref="Found"/> holds what it found for the records before (those it closed stay closed), and every record it hadn't
/// closed, the one under way included, stays for the next Connect.
/// </summary>
public sealed class CardPutRightCutException(IReadOnlyList<CardFinding> found, LoadoutBayException lost)
    : LoadoutBayException(lost.Message, lost.Status, lost)
{
    public IReadOnlyList<CardFinding> Found { get; } = found;
}

/// <summary>
/// <see cref="CardPutRight.FindAsync"/> was cancelled between two records: <see cref="Found"/> holds what it found for the
/// records before (those it closed stay closed, so their news are told only here), and every record after stays for the
/// next Connect.
/// </summary>
public sealed class CardPutRightCancelledException(IReadOnlyList<CardFinding> found, CancellationToken token) : OperationCanceledException(token)
{
    public IReadOnlyList<CardFinding> Found { get; } = found;
}

/// <summary>
/// Puts right, at the next Connect to a PS2, the card writes that were cut short (the spec's "After a write that was cut
/// short"), by their records (<see cref="CardJobs.OpenForConsole"/>): OPL's card on the hard disk without a question
/// (<see cref="OplHddCard.PutRightAsync"/>); on the memory cards, a record is matched by its slot, the folders the card's
/// top folder had at the write (all still there but the save's own) and the save's own files (a part of the record's, none
/// larger), else it waits; a save that isn't whole asks before anything is deleted, and Keep never deletes. Nothing is read
/// for a PS2 without a console key, nor when it has no record.
/// </summary>
public static class CardPutRight
{
    private static readonly string[] Roots = ["mc0:/", "mc1:/"];

    private enum Verdict
    {
        /// <summary>The card isn't the one the record names, or can't be told: the record stays, with no news.</summary>
        Waits,

        /// <summary>Nothing more to do: the record closes, with its news if any.</summary>
        Close,

        /// <summary>The user is asked; the record stays until the answer.</summary>
        Ask,
    }

    // What a slot holds now: a card the record may be matched with, or why not.
    private enum SlotState
    {
        Ready,
        NotThere,
        NotFormatted,
        Unlisted,
    }

    /// <summary>
    /// The console's records, each dealt with on its own, oldest first, over <paramref name="bay"/>, reading only what they
    /// need; run at a Connect before anything else is written to OPL's partition. None without a console key or a record
    /// (nothing is asked of Loadout Bay then). Each record:
    /// <list type="bullet">
    /// <item>OPL's card on the hard disk: as <see cref="OplHddCard.PutRightAsync"/> says, its news a finding; a PS2 without
    /// OPL's partition keeps the record.</item>
    /// <item>A save's write on a memory card: the save's folder gone closes it (a replace with Warn
    /// <see cref="CardTexts.ReplaceCut"/>, which promises the replaced save's backup only when its file reads now); its files
    /// the whole save (read, their <see cref="SaveContent.ContentHash"/> the record's <see cref="CardJobRecord.NewHash"/>),
    /// with Ok <see cref="CardTexts.ChangedAfterAll"/> (G13), or for a replace the untouched save it replaced (by its backup's
    /// recorded ContentHash), with no news, close it; a part of the new
    /// save's files, or of the replaced save's, is the question <see cref="CardTexts.HalfWritten"/> ("… and restore the one
    /// before" for a replace, whose backup must read, but never for one known to be incomplete), that part noted as incomplete
    /// (<see cref="SaveBackups.MarkIncomplete"/>), and Delete it its default when the save is whole on the other memory card or
    /// in a backup on this PC (the owner's call 2 of task 18's fix round 7a).</item>
    /// <item>A save's delete: the folder gone (with Ok <see cref="CardTexts.DeletedAfterAll"/>, H4), or all of it there as its
    /// backup holds it, closes it, as does any other end of a "for good" delete (no backup); a part of its files is the question <see cref="CardTexts.HalfDeleted"/>, when its
    /// backup reads, that part noted as incomplete, and with "Leave it as it is" for "Restore it" when that backup is known to
    /// be incomplete (call 2).</item>
    /// <item>A format: no card keeps it; the folders as before, or none, close it; anything else (not formatted, a top folder
    /// that can't be listed, other folders) closes it with Warn <see cref="CardTexts.FormatCutShort"/>.</item>
    /// <item>Anything else (another card, a folder holding a file not written or a larger one, a backup that doesn't read
    /// now) keeps the record, with no news.</item>
    /// </list>
    /// Every record is judged on its own. When two or more records of the same memory card and save (an answer's own change
    /// cut short leaves one more) each give a finding, only the oldest's is given, as it knows the cut it is putting right,
    /// and the newer ones are closed with no news, so one save asks one question; closing a record deletes no save's or whole
    /// card's backup. A newer record that closes or waits by its own judgement does so as usual. With a Loadout Bay older
    /// than <see cref="Ps2CardReader.MinBayVersion"/> the memory cards' records
    /// wait, nothing asked of their slots; OPL's cards' go on. A record's failure that isn't a lost connection is that
    /// record's Error (<see cref="CardTexts.OplNotChecked"/>, <see cref="CardTexts.CardNotChecked"/>), the record kept, and the
    /// others still run. A lost connection throws <see cref="CardPutRightCutException"/>, and a cancel between two records
    /// <see cref="CardPutRightCancelledException"/>, each with what was found before it, so the news of records closed reach
    /// the caller. <paramref name="puttingBack"/> hears the card before OPL's card's backup is written back, a whole write and
    /// read again, so the App's closing asks while it runs (round 3a's Minor 4, J2).
    /// </summary>
    public static async Task<IReadOnlyList<CardFinding>> FindAsync(
        LoadoutBayClient bay, BayConsoleInfo info, CardJobs jobs, SaveBackups backups, CancellationToken ct, Action<CardSource>? puttingBack = null)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(backups);
        if (string.IsNullOrEmpty(info.ConsoleKey) || jobs.OpenForConsole(info.ConsoleKey) is not { Count: > 0 } records)
        {
            return [];
        }

        var looks = new Looks(bay);
        var tooOld = Ps2CardReader.TooOld(bay.Hello);
        var found = new List<CardFinding>();
        var saves = new HashSet<(string Key, string Folder)>();
        foreach (var job in records)
        {
            if (ct.IsCancellationRequested)
            {
                throw new CardPutRightCancelledException(found, ct);
            }

            CardFinding? finding = null;
            try
            {
                if (job.Kind == CardJobKind.WriteOplHdd || !tooOld)
                {
                    finding = await FindOneAsync(bay, info, job, looks, jobs, backups, puttingBack).ConfigureAwait(false);
                }
            }
            catch (LoadoutBayException ex) when (Ps2CardReader.Lost(ex))
            {
                throw new CardPutRightCutException(found, ex);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                finding = new CardFinding(
                    job,
                    job.Kind == CardJobKind.WriteOplHdd
                        ? CardTexts.OplNotChecked(job.Source.SentenceName, job.Started, ex.Message)
                        : CardTexts.CardNotChecked(job.Source.Slot ?? 0, ex.Message),
                    null);
            }

            if (finding is null)
            {
                continue;
            }

            if (job.Kind is CardJobKind.WriteRealCard or CardJobKind.DeleteRealCard && !saves.Add((job.Source.Key, job.Folder)))
            {
                // An older record of this save gave its finding: this newer one goes with no news.
                CloseNewer(jobs, job);
                continue;
            }

            found.Add(finding);
        }

        return found;
    }

    /// <summary>
    /// The user's answer to a finding's question about a memory card: <paramref name="confirmed"/> for its Confirm button
    /// ("_Delete it", "_Delete it and restore the one before", "_Finish deleting it"), false for its Cancel ("_Keep it",
    /// "_Restore it", "_Leave it as it is"). Keep, and Leave it as it is (a half-deleted save whose backup is known to be
    /// incomplete, call 2), close the record and change nothing, with no connection. Every other answer first looks at the
    /// card again over a connection of its own: when it no longer asks the same, nothing changes
    /// (<see cref="CardChangedException"/>, <see cref="CardTexts.ChangedSinceAsked"/>), the record kept. Then the change goes
    /// through <see cref="RealCard"/> with a fresh read of that slot, so it keeps its own record, looks at the top folder
    /// again and is read back: "Delete it" backs up what of the save reads (a "for good" delete when nothing does, where
    /// RealCard allows it), noted as incomplete first, and deletes it, then, for a replace, writes the replaced save's backup
    /// unless that one is known to be incomplete (call 2); "Finish deleting it"
    /// deletes the rest; "Restore it" replaces the rest with the save's backup. The rest of a half-deleted save goes on the
    /// strength of the save's backup only when each of its files is that backup's file of the same name, byte for byte;
    /// otherwise, or when they can't be compared, it is backed up first as "Delete it" does, and the answer is refused
    /// (<see cref="SaveBackupException"/>, nothing deleted) when that can't be made. The record closes only once that change
    /// is done, with its Ok news; any failure leaves it (RealCard's, and <see cref="InvalidDataException"/> for a backup that
    /// no longer reads). Throws <see cref="ArgumentException"/> for a finding without a memory card's question; gives null
    /// for a record closed already.
    /// </summary>
    public static async Task<CardNews?> ResolveAsync(
        CardFinding finding, bool confirmed, Func<CancellationToken, Task<LoadoutBayClient>> connect, CardJobs jobs, SaveBackups backups, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(finding);
        ArgumentNullException.ThrowIfNull(connect);
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(backups);
        var job = finding.Job;
        if (finding.Question is null || job.Kind is not (CardJobKind.WriteRealCard or CardJobKind.DeleteRealCard) || job.Source.Slot is not { } slot)
        {
            throw new ArgumentException("Only a memory card's question about a change that didn't finish is answered.", nameof(finding));
        }

        if (!jobs.OpenFor(job.Source).Any(open => open.Id == job.Id))
        {
            return null;
        }

        // Keep, and Leave it as it is for a half-deleted save whose backup is known to be incomplete (call 2): nothing changes.
        if (!confirmed && (job.Kind == CardJobKind.WriteRealCard || BackupOf(job, backups) is { Incomplete: true }))
        {
            jobs.Close(job);
            return null;
        }

        // The card must still ask the same, and RealCard works from the card as it is now.
        CardRead read;
        using (var bay = await connect(ct).ConfigureAwait(false))
        {
            if ((await JudgeAsync(bay, job, slot, new Looks(bay), backups).ConfigureAwait(false)).Verdict != Verdict.Ask)
            {
                throw new CardChangedException(CardTexts.ChangedSinceAsked(slot));
            }

            read = await Ps2CardReader.ReadCardAsync(bay, slot, ct).ConfigureAwait(false);
        }

        var card = new RealCard(connect, slot, job.Source, jobs, () => read);
        if (job.Kind == CardJobKind.DeleteRealCard)
        {
            // Restore needs the save's backup; Finish only compares the rest with it.
            (SaveBackupRecord Record, SaveContent Save)? whole = confirmed ? (BackupOf(job, backups) is { Usable: true } usable ? (usable, backups.Read(usable)) : null) : Backup(job, backups);
            var rest = await RemnantAsync(card, job.Folder, ct).ConfigureAwait(false);

            // The rest is deleted on the strength of the save's backup only when each of its files is that save's, byte for
            // byte; otherwise it is backed up first, as "Delete it" does, and refused when it can't be. A rest that doesn't
            // read (a file Loadout Bay can't read, a name it can't take) can be neither compared nor kept, and holds nothing
            // Loadout could keep: its names and sizes being a part of the save's, as the question needs, it goes with no
            // backup of its own wherever RealCard deletes it (its delete's record naming the save's backup).
            var differs = rest.Save is { Files.Count: > 0 } restSave
                && (whole is not { } held || !restSave.Files.All(file => held.Save.Files.Any(own => own.Name == file.Name && own.Data.AsSpan().SequenceEqual(file.Data))));

            // What is left is incomplete (call 2): its backup never stands for the save.
            if (differs)
            {
                backups.MarkIncomplete(rest.Save!);
            }

            var restBackup = differs ? backups.BackUp(rest.Save!, job.Source, job.Title).File : job.BackupFile;
            var delete = new DeleteSave(job.Folder) { Title = job.Title, BackupFile = restBackup };
            if (confirmed)
            {
                await card.ApplyAsync([delete], null, ct).ConfigureAwait(false);
                jobs.Close(job);
                return CardTexts.HalfDeletedFinished(job.Title, slot);
            }

            // The rest replaced by the whole save, as one replace.
            var (record, save) = whole!.Value;
            await card.ApplyAsync([delete, new WriteSave(save) { Title = job.Title }], null, ct).ConfigureAwait(false);
            jobs.Close(job);
            return CardTexts.HalfDeletedRestored(job.Title, record.Saved, slot);
        }

        // The save it replaced goes back, but never one known to be incomplete (call 2); the part deleted is noted as incomplete
        // before its backup is made, so that backup never stands for the save.
        var before = job.Replacing && BackupOf(job, backups) is not { Incomplete: true } ? Backup(job, backups) : ((SaveBackupRecord Record, SaveContent Save)?)null;
        var remnant = await RemnantAsync(card, job.Folder, ct).ConfigureAwait(false);
        if (remnant.Save is { Files.Count: > 0 } part)
        {
            backups.MarkIncomplete(part);
        }

        var kept = remnant.Save is { Files.Count: > 0 } readSave ? backups.BackUp(readSave, job.Source, job.Title).File : null;
        var deleteRemnant = new DeleteSave(job.Folder) { Title = job.Title, BackupFile = kept };
        if (before is { } replaced && kept is not null)
        {
            await card.ApplyAsync([deleteRemnant, new WriteSave(replaced.Save) { Title = replaced.Record.Title }], null, ct).ConfigureAwait(false);
        }
        else
        {
            await card.ApplyAsync([deleteRemnant], null, ct).ConfigureAwait(false);
            if (before is { } restore)
            {
                CardRead after;
                using (var bay = await connect(ct).ConfigureAwait(false))
                {
                    after = await Ps2CardReader.ReadCardAsync(bay, slot, ct).ConfigureAwait(false);
                }

                await new RealCard(connect, slot, job.Source, jobs, () => after)
                    .ApplyAsync([new WriteSave(restore.Save) { Title = restore.Record.Title }], null, ct)
                    .ConfigureAwait(false);
            }
        }

        jobs.Close(job);
        return CardTexts.HalfWrittenDeleted(job.Title, slot, before is not null);
    }

    private static string? PathOf(string folder, string name) => Ps2CardReader.PathOf(folder, name);

    // A newer record of a save whose older one gave its finding (an answer's own change, cut short), closed with no news:
    // CardJobs.Close deletes only a job's own files, never a save's or a whole card's backup. One that can't be closed now is
    // judged again at the next Connect.
    private static void CloseNewer(CardJobs jobs, CardJobRecord job)
    {
        try
        {
            jobs.Close(job);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // It stays open.
        }
    }

    // What of a save's folder reads now, through RealCard's read (which stops at a card swapped meanwhile).
    private static async Task<SaveRead> RemnantAsync(RealCard card, string folder, CancellationToken ct)
    {
        SaveRead? read = null;
        await card.ReadSavesAsync(
            [folder],
            save =>
            {
                read = save;
                return Task.CompletedTask;
            },
            ct).ConfigureAwait(false);
        return read ?? new SaveRead(folder, null, CardTexts.NameUnread);
    }

    // One record, as FindAsync says.
    private static async Task<CardFinding?> FindOneAsync(
        LoadoutBayClient bay, BayConsoleInfo info, CardJobRecord job, Looks looks, CardJobs jobs, SaveBackups backups, Action<CardSource>? puttingBack)
    {
        if (job.Kind == CardJobKind.WriteOplHdd)
        {
            return Ps2CardReader.VmcFolderOf(info) is { } folder
                && await OplHddCard.PutRightAsync(bay, folder, job, jobs, backups, puttingBack is null ? null : () => puttingBack(job.Source)).ConfigureAwait(false) is { } news
                    ? new CardFinding(job, news, null)
                    : null;
        }

        if (job.Source.Slot is not { } slot)
        {
            return null;
        }

        var judged = await JudgeAsync(bay, job, slot, looks, backups).ConfigureAwait(false);
        switch (judged.Verdict)
        {
            case Verdict.Close:
                jobs.Close(job);
                return judged.News is null ? null : new CardFinding(job, judged.News, null);
            case Verdict.Ask:
                return new CardFinding(job, null, judged.Question);
            default:
                return null;
        }
    }

    // A memory card's record against the card in its slot now.
    private static async Task<Judged> JudgeAsync(LoadoutBayClient bay, CardJobRecord job, int slot, Looks looks, SaveBackups backups)
    {
        var now = await looks.SlotAsync(slot).ConfigureAwait(false);
        if (job.Kind == CardJobKind.FormatRealCard)
        {
            return Formatted(job, slot, now);
        }

        if (now is not { State: SlotState.Ready, Top: { } top })
        {
            return new Judged(Verdict.Waits);
        }

        var folders = top.Where(entry => entry.IsFolder).Select(entry => entry.Name).ToHashSet(StringComparer.Ordinal);
        if (job.CardFolders.Any(name => name != job.Folder && !folders.Contains(name)))
        {
            return new Judged(Verdict.Waits);
        }

        return job.Kind switch
        {
            CardJobKind.WriteRealCard => await WrittenAsync(bay, job, slot, folders, top, looks, backups).ConfigureAwait(false),
            CardJobKind.DeleteRealCard => await DeletedAsync(bay, job, slot, folders, backups).ConfigureAwait(false),
            _ => new Judged(Verdict.Waits),
        };
    }

    // A save's write, its card matched: see FindAsync.
    private static async Task<Judged> WrittenAsync(LoadoutBayClient bay, CardJobRecord job, int slot, HashSet<string> folders, IReadOnlyList<BayPathEntry> top, Looks looks, SaveBackups backups)
    {
        var replaced = job.Replacing ? BackupOf(job, backups) : null;
        if (!folders.Contains(job.Folder))
        {
            // Nothing written, or its clean-up finished; a replace's save is gone, and nothing is written unasked. Its backup
            // is promised only when its file reads now.
            return new Judged(Verdict.Close, job.Replacing ? CardTexts.ReplaceCut(job.Title, slot, replaced is { Usable: true } ? replaced.Saved : null) : null);
        }

        if (await FilesAsync(bay, job.Folder, slot).ConfigureAwait(false) is not { } inside)
        {
            return new Judged(Verdict.Waits);
        }

        // The whole save closes it, whatever became of the replaced one's backup.
        var files = Listed(inside);
        IReadOnlyList<SaveFile>? read = null;
        if (SameFiles(files, job.Files))
        {
            read = await ReadFolderAsync(bay, job.Folder, slot, inside).ConfigureAwait(false);
            if (Hash(job.Folder, read) is { } whole && whole == job.NewHash)
            {
                // The save was written in full before the cut, which the user was told may have failed (G13). A cut before its
                // times were set leaves the PS2's clock's: they get the times the write meant to give them (J7).
                await TimesAsync(bay, job, slot, inside, top, backups).ConfigureAwait(false);
                return new Judged(Verdict.Close, CardTexts.ChangedAfterAll(job.Source.SentenceName));
            }
        }

        // The save it replaced, untouched, by its backup's record (whether the backup's file reads now or not): the replace's
        // delete never began. A file Loadout Bay fails to read is no part of that save, and the judgement goes on.
        if (replaced is not null)
        {
            try
            {
                read ??= await ReadFolderAsync(bay, job.Folder, slot, inside).ConfigureAwait(false);
            }
            catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
            {
                read = null;
            }

            if (Hash(job.Folder, read) is { } untouched && untouched == replaced.ContentHash)
            {
                return new Judged(Verdict.Close);
            }
        }

        // Anything else of a replace is judged against the save it replaced too, which its backup must give.
        if (job.Replacing && replaced is not { Usable: true })
        {
            return new Judged(Verdict.Waits);
        }

        var old = job.Replacing ? backups.Read(replaced!) : null;
        IReadOnlyList<(string Name, long Size)>? oldFiles = old is null ? null : [.. old.Files.Select(file => (file.Name, (long)file.Data.Length))];
        if (!PartOf(files, job.Files) && !(oldFiles is not null && PartOf(files, oldFiles)))
        {
            return new Judged(Verdict.Waits);
        }

        // The owner's call 2: what the cut left is known to be incomplete, whatever the answer, so no backup of it stands for the
        // save; the save whole elsewhere makes Delete it the default; and a save it replaced that is itself known to be
        // incomplete is never offered back.
        await MarkPartAsync(bay, job.Folder, slot, inside, read, backups).ConfigureAwait(false);
        var stillOn = await StillOnOtherCardAsync(bay, job, slot, looks).ConfigureAwait(false);
        var backedUp = stillOn is null && job.NewHash is { } hash && backups.HoldsWhole(hash);
        return new Judged(Verdict.Ask, Question: CardTexts.HalfWritten(job.Title, slot, replaced?.Saved, replaced?.Incomplete == true, stillOn, backedUp, job.Restores));
    }

    // Notes the part of a save a cut left on the card as incomplete (call 2), as read already or read now; a part that doesn't
    // read, or a note that can't be kept, is left: the question is asked all the same.
    private static async Task MarkPartAsync(LoadoutBayClient bay, string folder, int slot, IReadOnlyList<BayPathEntry> inside, IReadOnlyList<SaveFile>? read, SaveBackups backups)
    {
        try
        {
            read ??= await ReadFolderAsync(bay, folder, slot, inside).ConfigureAwait(false);

            // An empty folder, what a cut during the first file leaves, is noted too: it is no version (fix round 10c's C1).
            if (read is not null)
            {
                backups.MarkIncomplete(new SaveContent(folder, 0, default, default, read));
            }
        }
        catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
        {
            // Not read: nothing to note.
        }
        catch (SaveBackupException)
        {
            // Not kept: the question goes on.
        }
    }

    // The other memory card's slot when it holds the save a write's record wrote, whole (its folder's files, by the record's
    // NewHash), as a copy or a move from it leaves it there; null when it doesn't, or can't be told.
    private static async Task<int?> StillOnOtherCardAsync(LoadoutBayClient bay, CardJobRecord job, int slot, Looks looks)
    {
        var other = 1 - slot;
        if (job.NewHash is not { } hash
            || await looks.SlotAsync(other).ConfigureAwait(false) is not { State: SlotState.Ready, Top: { } top }
            || !top.Any(entry => entry.IsFolder && entry.Name == job.Folder))
        {
            return null;
        }

        try
        {
            return await FilesAsync(bay, job.Folder, other).ConfigureAwait(false) is { } inside
                && Hash(job.Folder, await ReadFolderAsync(bay, job.Folder, other, inside).ConfigureAwait(false)) == hash
                    ? other
                    : null;
        }
        catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
        {
            return null;
        }
    }

    // A save's delete, its card matched: see FindAsync.
    private static async Task<Judged> DeletedAsync(LoadoutBayClient bay, CardJobRecord job, int slot, HashSet<string> folders, SaveBackups backups)
    {
        // Gone: the delete was made before the cut, which the user was told may not have been, so it says so (H4), naming the
        // save's backup only when it reads.
        if (!folders.Contains(job.Folder))
        {
            return new Judged(Verdict.Close, CardTexts.DeletedAfterAll(job.Title, slot, job.BackupFile is not null && BackupOf(job, backups) is { Usable: true }));
        }

        // A "for good" delete: nothing to restore, and nothing deleted unasked.
        if (job.BackupFile is null)
        {
            return new Judged(Verdict.Close);
        }

        if (await FilesAsync(bay, job.Folder, slot).ConfigureAwait(false) is not { } inside || BackupOf(job, backups) is not { } backup)
        {
            return new Judged(Verdict.Waits);
        }

        var files = Listed(inside);
        if (!PartOf(files, job.Files))
        {
            return new Judged(Verdict.Waits);
        }

        if (SameFiles(files, job.Files))
        {
            // All of it there: nothing was deleted when it is the save its backup holds, or, for the rest of a save deleted on
            // the strength of that save's backup (an answer cut before its delete began), each file that save's, byte for byte.
            var read = await ReadFolderAsync(bay, job.Folder, slot, inside).ConfigureAwait(false);
            if (read is not null && Hash(job.Folder, read) == backup.ContentHash)
            {
                return new Judged(Verdict.Close);
            }

            var saved = read is not null && backup.Usable ? backups.Read(backup) : null;
            return saved is not null && read!.All(file => saved.Files.Any(own => own.Name == file.Name && own.Data.AsSpan().SequenceEqual(file.Data)))
                ? new Judged(Verdict.Close)
                : new Judged(Verdict.Waits);
        }

        if (!backup.Usable)
        {
            return new Judged(Verdict.Waits);
        }

        // Call 2: what is left of the save is incomplete, and a save whose backup is known to be incomplete isn't offered back.
        await MarkPartAsync(bay, job.Folder, slot, inside, null, backups).ConfigureAwait(false);
        return new Judged(Verdict.Ask, Question: CardTexts.HalfDeleted(job.Title, slot, backup.Incomplete));
    }

    // A format, by the card in its slot now: see FindAsync.
    private static Judged Formatted(CardJobRecord job, int slot, SlotNow now)
    {
        switch (now.State)
        {
            case SlotState.NotThere:
                return new Judged(Verdict.Waits);
            case SlotState.Ready:
                var folders = now.Top!.Where(entry => entry.IsFolder).Select(entry => entry.Name).Order(StringComparer.Ordinal).ToList();
                if (folders.Count == 0 || folders.SequenceEqual(job.CardFolders.Order(StringComparer.Ordinal)))
                {
                    return new Judged(Verdict.Close);
                }

                break;
        }

        return new Judged(Verdict.Close, CardTexts.FormatCutShort(slot));
    }

    // The save's folder listed with all names; null when it holds a folder, or its name is one no path carries.
    private static async Task<IReadOnlyList<BayPathEntry>?> FilesAsync(LoadoutBayClient bay, string folder, int slot)
    {
        if (PathOf(Roots[slot], folder) is not { } path)
        {
            return null;
        }

        var inside = await bay.ListPathAsync(path, allNames: true, CancellationToken.None).ConfigureAwait(false);
        return inside.Any(entry => entry.IsFolder) ? null : inside;
    }

    // J7 (task 18's fix round 10a): a save written whole whose times weren't set before the cut gets the times its write meant
    // to give it, as its record keeps them, else those of a backup on this PC that holds it (the save it was copied from);
    // its files', then its folder's, only where they differ. Only on the card the job wrote to (M2 of fix round 10c): each
    // other top folder the record saw is there with the time it had, and the record saw one at least; on any doubt nothing
    // is written and the save stays as it is. Times Loadout Bay refuses stay as the PS2 left them, the save whole all the same;
    // a connection lost meanwhile throws, which keeps the record for the next Connect (M3). The mode bits a cut write would
    // have set aren't set here (M8): the record doesn't keep them, and a save keeps the card's usual ones.
    private static async Task TimesAsync(
        LoadoutBayClient bay, CardJobRecord job, int slot, IReadOnlyList<BayPathEntry> inside, IReadOnlyList<BayPathEntry> top, SaveBackups backups)
    {
        if (job.CardTimes is not { Count: > 0 } seen
            || !seen.All(folder => top.Any(entry => entry.IsFolder && entry.Name == folder.Name && entry.Modified == folder.Modified)))
        {
            return;
        }

        var times = job.Times;
        if (times is null && job.NewHash is { } hash && backups.Holding(job.Folder, hash) is { } source)
        {
            times = [(string.Empty, source.Created, source.Modified), .. source.Files.Select(file => (file.Name, file.Created, file.Modified))];
        }

        if (times is null || PathOf(Roots[slot], job.Folder) is not { } folder)
        {
            return;
        }

        try
        {
            foreach (var entry in inside)
            {
                var path = folder + "/" + entry.Wire;
                if (times.FirstOrDefault(time => time.Name == entry.Name && time.Name.Length > 0) is { Name.Length: > 0 } time && entry.Modified != time.Modified
                    && BayWire.IsPath(path))
                {
                    await bay.SetPathInfoAsync(path, time.Created, time.Modified, 0, confirmed: true, CancellationToken.None).ConfigureAwait(false);
                }
            }

            if (times.FirstOrDefault(time => time.Name.Length == 0) is { } own && own.Modified != default)
            {
                await bay.SetPathInfoAsync(folder, own.Created, own.Modified, 0, confirmed: true, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
        {
            // Left as the PS2 set them.
        }
    }

    private static List<(string Name, long Size)> Listed(IReadOnlyList<BayPathEntry> inside) => [.. inside.Select(entry => (entry.Name, (long)entry.Size))];

    // Every file one of those named, at most its size.
    private static bool PartOf(List<(string Name, long Size)> files, IReadOnlyList<(string Name, long Size)> of) =>
        files.All(file => of.Any(named => named.Name == file.Name && file.Size <= named.Size));

    // Exactly the files named, at their sizes.
    private static bool SameFiles(List<(string Name, long Size)> files, IReadOnlyList<(string Name, long Size)> of) =>
        files.Count == of.Count && files.All(file => of.Any(named => named.Name == file.Name && file.Size == named.Size));

    // The save's folder's files read whole; null when a name is one no path carries. Loadout Bay's failure throws.
    private static async Task<IReadOnlyList<SaveFile>?> ReadFolderAsync(LoadoutBayClient bay, string folder, int slot, IReadOnlyList<BayPathEntry> inside)
    {
        var path = PathOf(Roots[slot], folder)!;
        var files = new List<SaveFile>();
        foreach (var entry in inside)
        {
            if (!BayWire.IsPath(path + "/" + entry.Wire))
            {
                return null;
            }

            files.Add(new SaveFile(entry.Name, await bay.ReadPathAsync(path + "/" + entry.Wire, CancellationToken.None).ConfigureAwait(false), 0, default, default));
        }

        return files;
    }

    // What files read hold (SaveContent.ContentHash), whatever their folder; null for none read.
    private static string? Hash(string folder, IReadOnlyList<SaveFile>? files) => files is null ? null : new SaveContent(folder, 0, default, default, files).ContentHash;

    // The record of the backup a job names (the replaced or deleted save's), whether its file reads or not; null when none.
    private static SaveBackupRecord? BackupOf(CardJobRecord job, SaveBackups backups) =>
        job.BackupFile is not { } file
            ? null
            : backups.Of(job.Folder, job.Source).FirstOrDefault(record => string.Equals(Path.GetFullPath(record.File), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase));

    // The save a job's backup holds, with its record; InvalidDataException when it no longer reads.
    private static (SaveBackupRecord Record, SaveContent Save) Backup(CardJobRecord job, SaveBackups backups) =>
        BackupOf(job, backups) is { } record
            ? (record, backups.Read(record))
            : throw new InvalidDataException("This backup was changed or deleted since Loadout made it.");

    // What a record finds: its verdict, and the news or question with it.
    private sealed record Judged(Verdict Verdict, CardNews? News = null, CardQuestion? Question = null);

    // A slot as it is now: its state, and its top folder when it lists.
    private sealed record SlotNow(SlotState State, IReadOnlyList<BayPathEntry>? Top);

    // The slots as FindAsync looks at them, each once: CARD_INFO, then the top folder of a slot it doesn't say is empty,
    // unformatted or another kind; when CARD_INFO fails, each slot by its listing (no card or not formatted: -ENODEV).
    private sealed class Looks(LoadoutBayClient bay)
    {
        private readonly SlotNow?[] _slots = new SlotNow?[2];

        private IReadOnlyList<BayCardSlot>? _info;

        private bool _asked;

        public async Task<SlotNow> SlotAsync(int slot)
        {
            if (_slots[slot] is { } known)
            {
                return known;
            }

            if (!_asked)
            {
                _asked = true;
                try
                {
                    _info = await bay.GetCardInfoAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
                {
                    _info = null;
                }
            }

            return _slots[slot] = await LookAsync(slot).ConfigureAwait(false);
        }

        // The top folder as the reader lists it, once more after the card driver's "another card".
        private async Task<SlotNow> LookAsync(int slot)
        {
            switch (_info?[slot].Kind)
            {
                case BayCardKind.None or BayCardKind.PlayStation or BayCardKind.Other:
                    return new SlotNow(SlotState.NotThere, null);
                case BayCardKind.Ps2Unformatted:
                    return new SlotNow(SlotState.NotFormatted, null);
            }

            try
            {
                return new SlotNow(SlotState.Ready, await Ps2CardReader.ListTopAsync(bay, slot, CancellationToken.None).ConfigureAwait(false));
            }
            catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusNoDevice)
            {
                return new SlotNow(SlotState.NotThere, null);
            }
            catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
            {
                return new SlotNow(SlotState.Unlisted, null);
            }
        }
    }
}
