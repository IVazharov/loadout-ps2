using System.Security.Cryptography;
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
/// Puts right, at the next Connect to a PS2, the card writes that were cut short,
/// by their records (<see cref="CardJobs.OpenForConsole"/>): OPL's card on the hard disk without a question
/// (<see cref="OplHddCard.PutRightAsync"/>); on the memory cards, a record is matched by its slot and the card's other top
/// folders with the times they had at the change (all still so, and one at least), else it waits; only the change's own
/// remnant, proven by its files' bytes, asks before anything is deleted, a save changed after the cut is left as it is, and
/// Keep never deletes. Nothing is read for a PS2 without a console key, nor when it has no record.
/// </summary>
public static class CardPutRight
{
    private const string IconSysName = "icon.sys";

    // The mode bit of a file the card's driver closed after its last byte ("closed"): cleared at the file's first write after it
    // is opened, set only by the close, once its bytes and their clusters are on the card. ROM 1.x's driver never sets it.
    private const ushort ClosedBit = 0x0080;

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

    // Whether a save's folder holds the cut remnant of a record's write (OwnPart), or a part of the save a record's backup holds
    // (Among).
    private enum Part
    {
        /// <summary>It doesn't: something else was saved or put there since.</summary>
        No,

        /// <summary>
        /// It can't be told: the card reads a file there less far than it lists it, which may be a whole one on a card with a
        /// read fault; or the record was kept without <see cref="CardJobRecord.FileCuts"/>, the last file there shorter.
        /// </summary>
        CantTell,

        /// <summary>It does.</summary>
        Own,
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
    /// OPL's partition keeps the record, and so does one that can't tell which partition OPL uses
    /// (<see cref="LoadoutBayClient.WhyOplWaitsAsync"/>), with no news. A delete of it (Delete this card…): as <see cref="OplHddCard.PutRightDeleteAsync"/>
    /// says, always with news.</item>
    /// <item>A memory card's record of a save waits unless the card is proven the one changed: each other top folder the
    /// record saw is there with the time it had, and it saw one at least; a write's record keeps its files' hashes too.
    /// Every file of the save's folder is read; one that can't be opened, or a folder that can't be listed, is
    /// the record's Error. A file the card gives less of than it lists, twice (<see cref="Ps2CardReader.ReadFileAsync"/>: its
    /// driver hides a read it fails, on an unreadable page or a dirty contact, as it hides one past what a cut left), can't be
    /// told from a game's whole one by its bytes: the record waits, but for the write's last file there, below.
    /// A record that waits, for this or any other reason, still notes what the save's folder holds as
    /// incomplete (<see cref="SaveBackups.MarkIncomplete"/>) when its bytes prove it the change's own part, so the automatic backup keeps
    /// it apart: never a whole save; the write's first files in its order by their hashes, the last one there possibly as a
    /// cut leaves it (below), but with nothing there to prove it by its bytes (an empty folder or first file) only when the
    /// write had an icon.sys and the folder holds none, which is no save the PS2 loads; or a
    /// part of the replaced or deleted save, byte for byte as its backup holds it, one file whole at least.
    /// A folder that doesn't read then notes nothing and says nothing, and one noted as it read whole isn't read
    /// again while it lists the same (<see cref="CardJobRecord.NotedListing"/>).</item>
    /// <item>A save's write on a memory card: the save's folder gone closes it (a replace with Warn
    /// <see cref="CardTexts.ReplaceCut"/>, which promises the replaced save's backup only when its file reads now); its files
    /// the whole save (read, their <see cref="SaveContent.ContentHash"/> the record's <see cref="CardJobRecord.NewHash"/>),
    /// with Ok <see cref="CardTexts.ThereAfterAll"/> (G13), or for a replace the untouched save it replaced (by its backup's
    /// recorded ContentHash), with no news, close it; the cut's own remnant, the new save's first files in the write's order
    /// (icon.sys last) by their hashes, the last one there possibly under way and shorter, at
    /// a size a cut leaves it at and by the hash of so much of it (<see cref="CardJobRecord.FileCuts"/>), or a part of the replaced save's by its backup's bytes, is the
    /// question <see cref="CardTexts.HalfWritten"/> ("… and restore the one
    /// before" for a replace, whose backup must read, but never for one known to be incomplete), that part noted as incomplete
    /// (<see cref="SaveBackups.MarkIncomplete"/>), and Delete it its default when the save is whole on the other memory card or
    /// in a backup on this PC. The write's last file there, listed at such a size
    /// or its own but read less far, is asked of too, with Keep the default and no word of the other copies, as it may be a
    /// game's; but never one the card's driver closed after its last byte, which a file under way never is: then, as for a record
    /// kept without the cuts' hashes whose last file there is shorter, the record can't tell, and waits. Anything else closes it
    /// with Warn <see cref="CardTexts.ChangedAfterCut"/>, the save there left as it is and nothing noted as incomplete.</item>
    /// <item>A save's delete: the folder gone (with Ok <see cref="CardTexts.DeletedAfterAll"/>, H4), or all of it there as its
    /// backup holds it, closes it, as does any other end of a "for good" delete (no backup); a part of its files, each its
    /// backup's byte for byte, is the question <see cref="CardTexts.HalfDeleted"/>, when its backup reads, that part noted as
    /// incomplete; one with a file the card doesn't read whole waits; any other file there closes it with Warn <see cref="CardTexts.ChangedAfterCut"/>, the save left as it is; and with "Leave it as it is" for "Restore it" when that backup is known to
    /// be incomplete (call 2).</item>
    /// <item>A format: no card keeps it; the folders as before, or none, close it; a card not formatted, or one with other
    /// folders proven by the record's times, closes it with Warn <see cref="CardTexts.FormatCutShort"/>; anything else (a top
    /// folder that can't be listed, another card) keeps it.</item>
    /// <item>Anything else (another card, a backup that doesn't read now) keeps the record, with no news.</item>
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
    /// read again, so the App's closing asks while it runs.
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

        // OPL's cards are looked for in the partition OPL left while it isn't known which one it uses: their records wait for a Connect that knows.
        var waits = records.Any(IsOplCards) && await bay.WhyOplWaitsAsync(Ps2CardReader.VmcFolderOf(info), ct).ConfigureAwait(false) is not null;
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
                if (IsOplCards(job) ? !waits : !tooOld)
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
                    job.Kind == CardJobKind.DeleteOplHdd ? CardTexts.CardDeleteNotChecked(job.Source.SentenceName, ex.Message)
                        : job.Kind == CardJobKind.WriteOplHdd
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

    private static bool IsOplCards(CardJobRecord job) => job.Kind is CardJobKind.WriteOplHdd or CardJobKind.DeleteOplHdd;

    /// <summary>
    /// What the user answered to a finding's question about a memory card: <paramref name="confirmed"/> for its Confirm button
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
    /// (<see cref="SaveBackupException"/>, nothing deleted) when that can't be made; "Finish deleting it" is refused so too
    /// while the drive of the backups is being erased or ejected. The record closes only once that change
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
            if ((await JudgeAsync(bay, job, slot, new Looks(bay), jobs, backups).ConfigureAwait(false)).Verdict != Verdict.Ask)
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
                backups.MarkIncomplete(rest.Save!, job.Title);
            }

            var restBackup = differs ? backups.BackUp(rest.Save!, job.Source, job.Title).File : job.BackupFile;
            var delete = new DeleteSave(job.Folder) { Title = job.Title, BackupFile = restBackup };
            if (confirmed)
            {
                // The last of the save goes: never while its one copy would go with its drive. Restore it only brings it back.
                backups.ThrowIfHeld();
                await card.ApplyAsync([delete], null, ct).ConfigureAwait(false);
                jobs.Close(job);
                return CardTexts.HalfDeletedFinished(job.Title, slot);
            }

            // The rest replaced by the whole save, as one replace, whose delete names the save's own backup, so a cut inside it
            // names the save being restored (triage 19); a rest that differs keeps its own backup all the same.
            var (record, save) = whole!.Value;
            await card.ApplyAsync([new DeleteSave(job.Folder) { Title = job.Title, BackupFile = job.BackupFile }, new WriteSave(save) { Title = job.Title }], null, ct)
                .ConfigureAwait(false);
            jobs.Close(job);
            return CardTexts.HalfDeletedRestored(job.Title, record.Saved, slot);
        }

        // The save it replaced goes back, but never one known to be incomplete (call 2); the part deleted is noted as incomplete
        // before its backup is made, so that backup never stands for the save.
        var before = job.Replacing && BackupOf(job, backups) is not { Incomplete: true } ? Backup(job, backups) : ((SaveBackupRecord Record, SaveContent Save)?)null;
        var remnant = await RemnantAsync(card, job.Folder, ct).ConfigureAwait(false);
        if (remnant.Save is { Files.Count: > 0 } part)
        {
            backups.MarkIncomplete(part, job.Title);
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

    // What of a save's folder reads now, through RealCard's read (which stops at a card swapped meanwhile): the bytes of a file
    // the card reads only a part of too, which no other job takes for a save (SaveRead.Part), as what they are of is a part
    // already, kept apart as incomplete.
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
        return read is { Part: { } part } ? read with { Save = part } : read ?? new SaveRead(folder, null, CardTexts.NameUnread);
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

        if (job.Kind == CardJobKind.DeleteOplHdd)
        {
            return Ps2CardReader.VmcFolderOf(info) is { } vmc
                ? new CardFinding(job, await OplHddCard.PutRightDeleteAsync(bay, vmc, job, jobs, backups).ConfigureAwait(false), null)
                : null;
        }

        if (job.Source.Slot is not { } slot)
        {
            return null;
        }

        var judged = await JudgeAsync(bay, job, slot, looks, jobs, backups).ConfigureAwait(false);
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

    // A memory card's record against the card in its slot now. Before any question or closing news the card must be the one
    // the job changed: every other top folder its record saw is there with the time it had, and it saw
    // one at least, as the times J7 sets go only to such a card; a save's write must keep its files' hashes too. Else, and
    // for a record kept before those (only Loadout's development builds made one), it waits: Leave… is its way out. A save's
    // record that waits still notes what its bytes prove the change's own part as incomplete.
    private static async Task<Judged> JudgeAsync(LoadoutBayClient bay, CardJobRecord job, int slot, Looks looks, CardJobs jobs, SaveBackups backups)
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
        if (!Proven(job, top)
            || job.Kind == CardJobKind.WriteRealCard && job.FileHashes is null
            || job.CardFolders.Any(name => name != job.Folder && !folders.Contains(name)))
        {
            await NoteWhileWaitingAsync(bay, job, slot, folders, jobs, backups).ConfigureAwait(false);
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
            return new Judged(Verdict.Close, job.Replacing ? CardTexts.ReplaceCut(job.Title, slot, replaced is { Usable: true } ? replaced.Saved : null, job.Ended) : null);
        }

        // Every file is read: nothing of the folder is judged by its names and sizes alone. A folder Loadout Bay fails to list, or
        // a file it can't open, gives this record's Error, the record kept, as nothing can be proven of it.
        if (await FilesAsync(bay, job.Folder, slot).ConfigureAwait(false) is not { } inside
            || await ReadFolderAsync(bay, job.Folder, slot, inside).ConfigureAwait(false) is not { } read)
        {
            return new Judged(Verdict.Waits);
        }

        // The whole save closes it, whatever became of the replaced one's backup.
        var hash = WholeHash(job.Folder, read, inside);
        if (hash is not null && hash == job.NewHash)
        {
            // The save was written in full before the cut, which the user was told may have failed (G13). A cut before its
            // times were set leaves the PS2's clock's: they get the times the write meant to give them (J7).
            await TimesAsync(bay, job, slot, inside, top, backups).ConfigureAwait(false);
            return new Judged(Verdict.Close, CardTexts.ThereAfterAll(job.Title, slot, job.Ended));
        }

        // The save it replaced, untouched, by its backup's record (whether the backup's file reads now or not): the replace's
        // delete never began.
        if (replaced is not null && hash == replaced.ContentHash)
        {
            return new Judged(Verdict.Close);
        }

        // Anything else of a replace is judged against the save it replaced too, which its backup must give.
        SaveContent? old = null;
        if (job.Replacing)
        {
            try
            {
                old = replaced is { Usable: true } ? backups.Read(replaced) : null;
            }
            catch (InvalidDataException)
            {
                old = null;
            }

            if (old is null)
            {
                // Nothing proves a part of the save it replaced now, so the record waits; the new save's own part, which its
                // bytes prove, is noted all the same (CR1).
                if (ProvenPart(job, read, inside, null))
                {
                    MarkPart(job, read, inside, backups);
                }

                return new Judged(Verdict.Waits);
            }
        }

        // Only the cut's own remnant is asked of: the write's first files in its order, the last one there
        // possibly under way, or a part of the save it replaced. Anything else was changed after the cut (the game saved there,
        // another card has the folder): it is left as it is, nothing noted as incomplete, and the record closes, naming the
        // replaced save's backup. A record that can't tell waits, as nothing proves the save there changed either.
        var part = OwnPart(read, inside, job);
        var before = old is null ? Part.No : Among(read, inside, old.Files);
        if (part != Part.Own && before != Part.Own)
        {
            return part == Part.CantTell || before == Part.CantTell
                ? new Judged(Verdict.Waits)
                : new Judged(Verdict.Close, CardTexts.ChangedAfterCut(job.Title, slot, deleting: false, job.Restores, replaced?.Saved, job.Ended));
        }

        // What the cut left is known to be incomplete, whatever the answer, so no backup of it stands for the
        // save; the save whole elsewhere makes Delete it the default; and a save it replaced that is itself known to be
        // incomplete is never offered back. But a file that reads less far than it lists may be one a game saved whole, on a card
        // with a read fault: nothing then says that deleting it loses nothing, and Keep is the
        // default, wherever the copy is whole besides.
        MarkPart(job, read, inside, backups);
        var readsShort = AnyReadsShort(read, inside);
        var stillOn = readsShort ? null : await StillOnOtherCardAsync(bay, job, slot, looks).ConfigureAwait(false);
        var backedUp = !readsShort && stillOn is null && job.NewHash is { } newHash && backups.HoldsWhole(newHash);
        return new Judged(Verdict.Ask, Question: CardTexts.HalfWritten(job.Title, slot, replaced?.Saved, replaced?.Incomplete == true, stillOn, backedUp, job.Restores, job.Ended));
    }

    // The cut's own remnant of a save's write: the write's first files in its order (the
    // record's, icon.sys last), each its own by the record's hash, but the last one there, which may instead be the file under
    // way (UnderWay). Loadout Bay writes the files one at a time in that order, each in chunks to its own name, so a cut leaves
    // the ones before whole, at most the one under way short, and nothing after it: a file after a short one, a file missing
    // before one there, or one the write doesn't write, isn't the cut's. An empty folder is what a cut before the first file
    // leaves. One before the last that the card reads less far than it lists, at its own size, may be whole on the card: that
    // alone proves nothing either way.
    private static Part OwnPart(IReadOnlyList<SaveFile> read, IReadOnlyList<BayPathEntry> inside, CardJobRecord job)
    {
        var there = job.Files.TakeWhile(named => read.Any(file => file.Name == named.Name)).Count();
        if (there != read.Count)
        {
            return Part.No;
        }

        var part = Part.Own;
        for (var i = 0; i < there; i++)
        {
            var file = read.First(each => each.Name == job.Files[i].Name);
            var entry = Listed(inside, file);
            if (Own(job, file, entry))
            {
                continue;
            }

            var one = i == there - 1 ? UnderWay(job, file, entry, job.Files[i].Size)
                : ReadsShort(file, entry) && entry.Size == job.Files[i].Size ? Part.CantTell
                : Part.No;
            if (one == Part.No)
            {
                return Part.No;
            }

            part = one == Part.CantTell ? Part.CantTell : part;
        }

        return part;
    }

    // The last file there, not whole: the one the cut found under way. The card's driver writes
    // a file's size in its folder at each write it gets, so a cut leaves it at one of the sizes the record keeps
    // (BayWire.CardFileCuts) with the write's bytes so far, which their hash proves: a game that loads such a folder may save a
    // shorter file of its own in place. The driver may also have put the size on the card before the bytes and the list of where
    // they are: it then reads the file less far than it lists it, with no error, the size one of those or the file's whole one.
    // So does a card with a read fault a game's whole file, though: one its driver closed after
    // its last byte was never under way, and can't be told from the game's or the write's own whole one by its bytes; one
    // without that mark (every file of ROM 1.x's driver) is taken for the one under way, for a question with Keep the default.
    private static Part UnderWay(CardJobRecord job, SaveFile file, BayPathEntry entry, long size)
    {
        var readsShort = ReadsShort(file, entry);
        if (entry.Size > size || entry.Size == size && !readsShort)
        {
            return Part.No;
        }

        if (job.FileCuts is not { } cuts)
        {
            return Part.CantTell;
        }

        return entry.Size != size && !cuts.Any(cut => cut.Name == file.Name && cut.Length == entry.Size && (readsShort || IsHash(cut.Hash, file.Data))) ? Part.No
            : readsShort && (entry.Mode & ClosedBit) != 0 ? Part.CantTell
            : Part.Own;
    }

    // A file the write wrote, by its name and the record's hash of its bytes, all of those it lists.
    private static bool Own(CardJobRecord job, SaveFile file, BayPathEntry entry) =>
        !ReadsShort(file, entry) && job.FileHashes!.Any(own => own.Name == file.Name && IsHash(own.Hash, file.Data));

    private static bool IsHash(string hash, byte[] data) => string.Equals(hash, Convert.ToHexStringLower(SHA256.HashData(data)), StringComparison.OrdinalIgnoreCase);

    // A file of the folder as it listed, at a size that may be more than reads.
    private static BayPathEntry Listed(IReadOnlyList<BayPathEntry> inside, SaveFile file) => inside.First(entry => entry.Name == file.Name);

    private static bool ReadsShort(SaveFile file, BayPathEntry entry) => file.Data.Length < entry.Size;

    private static bool AnyReadsShort(IReadOnlyList<SaveFile> read, IReadOnlyList<BayPathEntry> inside) => read.Any(file => ReadsShort(file, Listed(inside, file)));

    // A save's record that waits (its card not proven, or a record without what proves it)
    // still notes what the cut left as incomplete when the folder's bytes prove it the change's own, so the automatic backup
    // keeps it apart and it never stands for the save's newest whole version. Such bytes are only Loadout's own cut change, so
    // the note hides no other save. Nothing else changes: the record waits, and a folder or a backup that doesn't read notes
    // nothing and says nothing; a lost connection throws, as every read here does. A folder noted is listed only, not read
    // again, while it lists as it did then: its files' names, sizes and times. One with a file the
    // card read only a part of is read again each time, though noted: the bytes noted aren't those it gives once it reads.
    private static async Task NoteWhileWaitingAsync(
        LoadoutBayClient bay, CardJobRecord job, int slot, HashSet<string> folders, CardJobs jobs, SaveBackups backups)
    {
        if (job.Kind is not (CardJobKind.WriteRealCard or CardJobKind.DeleteRealCard) || !folders.Contains(job.Folder))
        {
            return;
        }

        var saved = job.Kind == CardJobKind.DeleteRealCard || job.Replacing ? SavedOf(job, backups) : null;
        if (job.FileHashes is null && saved is null)
        {
            return;
        }

        IReadOnlyList<BayPathEntry>? inside;
        IReadOnlyList<SaveFile>? read;
        string listing;
        try
        {
            inside = await FilesAsync(bay, job.Folder, slot).ConfigureAwait(false);
            if (inside is null || (listing = Ps2CardReader.ListingOf(inside)) == job.NotedListing)
            {
                return;
            }

            read = await ReadFolderAsync(bay, job.Folder, slot, inside).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
        {
            return;
        }

        if (read is not null && ProvenPart(job, read, inside, saved) && MarkPart(job, read, inside, backups) && !AnyReadsShort(read, inside))
        {
            jobs.NoteListing(job, listing);
        }
    }

    // What a save's folder holds is, by its bytes alone, the cut change's own part (CR1): never a whole save (the write's, or
    // the one it replaced or deleted); the write's first files in its order by their hashes (OwnPart), one of them, whole or
    // under way, proven by its bytes; or a part of the save the job's backup holds (Among), one file whole at least. Saved is
    // the save a replace replaced or a delete deleted, as its backup holds it, or null.
    // With nothing there to prove it by (an empty folder, a first file still empty or that doesn't read as far as it lists),
    // the write's first files are noted only when the write had an icon.sys and the folder has none:
    // no save the PS2's browser loads, so the note hides none.
    private static bool ProvenPart(CardJobRecord job, IReadOnlyList<SaveFile> read, IReadOnlyList<BayPathEntry> inside, SaveContent? saved)
    {
        if (WholeHash(job.Folder, read, inside) is { } hash && (hash == job.NewHash || hash == saved?.ContentHash))
        {
            return false;
        }

        if (job.Kind == CardJobKind.WriteRealCard && job.FileHashes is not null && OwnPart(read, inside, job) == Part.Own
            && (read.Any(file => Listed(inside, file) is var entry && (Own(job, file, entry) || file.Data.Length > 0 && !ReadsShort(file, entry))) || WithoutItsIconSys(job, read)))
        {
            return true;
        }

        return saved is not null
            && Among(read, inside, saved.Files) == Part.Own
            && read.Any(file => saved.Files.Any(own => own.Name == file.Name && own.Data.AsSpan().SequenceEqual(file.Data)));
    }

    // CR3: the write had an icon.sys and the folder holds none.
    private static bool WithoutItsIconSys(CardJobRecord job, IReadOnlyList<SaveFile> read) =>
        job.Files.Any(named => named.Name == IconSysName) && !read.Any(file => file.Name == IconSysName);

    // The save a job's backup holds (the replaced or deleted save's) when its file reads now; else null.
    private static SaveContent? SavedOf(CardJobRecord job, SaveBackups backups)
    {
        try
        {
            return BackupOf(job, backups) is { Usable: true } record ? backups.Read(record) : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    // A part of a save as its backup holds it: each file that save's of the same name, byte for byte, but for one at most
    // whose bytes begin that file's and stop short, the file a write of that save had under way (an answer's own write of it,
    // cut, as "Restore it" and "Delete it and restore the one before" make). One the card reads less far than it lists, at a
    // size that save's file had room for, can't be told by the bytes it gives, none at the least: it may be a game's, saved over
    // what the cut left, and the questions asked of such a part have no answer that keeps it.
    // The answer's own cut write has a record of its own, which asks of it as of any.
    private static Part Among(IReadOnlyList<SaveFile> read, IReadOnlyList<BayPathEntry> inside, IReadOnlyList<SaveFile> files)
    {
        var (underWay, part) = (0, Part.Own);
        foreach (var file in read)
        {
            if (files.FirstOrDefault(own => own.Name == file.Name) is not { } own)
            {
                return Part.No;
            }

            var entry = Listed(inside, file);
            if (entry.Size > own.Data.Length || !own.Data.AsSpan().StartsWith(file.Data))
            {
                return Part.No;
            }

            if (ReadsShort(file, entry))
            {
                part = Part.CantTell;
            }
            else if (file.Data.Length < own.Data.Length && ++underWay > 1)
            {
                return Part.No;
            }
        }

        return part;
    }

    // Notes the part of a save a cut left on the card as incomplete (call 2), as read; an empty folder, what a cut during the
    // first file leaves, is noted too: it is no version. A note that can't be kept is left: the question
    // is asked all the same. True when it is kept. Its folder as listed is noted, by which the save list knows it; one
    // with a file that reads short by its bytes and that listing together too, so a job that backs up what it deletes or replaces can
    // take that very part (SaveRead.OrKnownPart).
    private static bool MarkPart(CardJobRecord job, IReadOnlyList<SaveFile> read, IReadOnlyList<BayPathEntry> inside, SaveBackups backups)
    {
        try
        {
            var part = new SaveContent(job.Folder, 0, default, default, read);
            backups.MarkIncomplete(part, job.Title);
            backups.MarkIncomplete(part, Ps2CardReader.ListedKeyOf(job.Folder, inside), job.Title);
            if (AnyReadsShort(read, inside))
            {
                backups.MarkIncomplete(part, Ps2CardReader.PartKeyOf(part, inside), job.Title);
            }

            return true;
        }
        catch (SaveBackupException)
        {
            // Not kept: the question goes on.
            return false;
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
                && await ReadFolderAsync(bay, job.Folder, other, inside).ConfigureAwait(false) is { } read
                && WholeHash(job.Folder, read, inside) == hash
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

        // Every file is read, as for a write; a file Loadout Bay can't open gives this record's Error, the record kept.
        if (await FilesAsync(bay, job.Folder, slot).ConfigureAwait(false) is not { } inside
            || BackupOf(job, backups) is not { } backup
            || await ReadFolderAsync(bay, job.Folder, slot, inside).ConfigureAwait(false) is not { } read)
        {
            return new Judged(Verdict.Waits);
        }

        // All of it there as its backup holds it: nothing was deleted.
        if (WholeHash(job.Folder, read, inside) == backup.ContentHash)
        {
            return new Judged(Verdict.Close);
        }

        SaveContent? saved;
        try
        {
            saved = backup.Usable ? backups.Read(backup) : null;
        }
        catch (InvalidDataException)
        {
            saved = null;
        }

        if (saved is null)
        {
            return new Judged(Verdict.Waits);
        }

        // Only the cut's own remnant is asked of: each file the deleted save's, byte for byte, as its
        // backup holds it. Anything else was changed after the cut: it is left as it is, nothing noted as incomplete.
        var rest = Among(read, inside, saved.Files);
        if (rest == Part.No)
        {
            return new Judged(Verdict.Close, CardTexts.ChangedAfterCut(job.Title, slot, deleting: true, restoring: false, backup.Saved, job.Ended));
        }

        // All the files the record names there, each that save's: the rest of a save deleted on the strength of that save's
        // backup, whose answer was cut before its delete began. Nothing was deleted.
        if (SameFiles(Listed(inside), job.Files))
        {
            return new Judged(Verdict.Close);
        }

        // Some of them gone, and one left that the card doesn't read whole: it may be a game's, saved since.
        if (rest == Part.CantTell)
        {
            return new Judged(Verdict.Waits);
        }

        // Call 2: what is left of the save is incomplete, and a save whose backup is known to be incomplete isn't offered back.
        MarkPart(job, read, inside, backups);
        return new Judged(Verdict.Ask, Question: CardTexts.HalfDeleted(job.Title, slot, backup.Incomplete, job.Ended));
    }

    // A format, by the card in its slot now: see FindAsync. Its Warn goes only to the card the format was for:
    // one that lists other folders is proven by the record's times, as a save's record is, and another card waits;
    // one that isn't formatted, the cut format's usual end, holds no save, so the Warn loses nothing there; one whose top
    // folder doesn't list may hold saves and can't be proven, so it waits.
    private static Judged Formatted(CardJobRecord job, int slot, SlotNow now)
    {
        switch (now.State)
        {
            case SlotState.NotFormatted:
                return new Judged(Verdict.Close, CardTexts.FormatCutShort(slot, BackedUp(job), job.Ended));
            case SlotState.Ready:
                var folders = now.Top!.Where(entry => entry.IsFolder).Select(entry => entry.Name).Order(StringComparer.Ordinal).ToList();
                if (folders.Count == 0 || folders.SequenceEqual(job.CardFolders.Order(StringComparer.Ordinal)))
                {
                    return new Judged(Verdict.Close);
                }

                return Proven(job, now.Top!) ? new Judged(Verdict.Close, CardTexts.FormatCutShort(slot, BackedUp(job), job.Ended)) : new Judged(Verdict.Waits);
            default:
                return new Judged(Verdict.Waits);
        }
    }

    // A format's backup is promised only when its record names one whose file is there.
    private static bool BackedUp(CardJobRecord job) => job.BackupFile is { } file && File.Exists(file);

    // The card a job changed, by its record: each other top folder the record saw is there with the time it had, and the
    // record saw one at least. Folder names alone don't prove a card.
    private static bool Proven(CardJobRecord job, IReadOnlyList<BayPathEntry> top) =>
        job.CardTimes is { Count: > 0 } seen
        && seen.All(folder => top.Any(entry => entry.IsFolder && entry.Name == folder.Name && entry.Modified == folder.Modified));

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

    // J7: a save written whole whose times weren't set before the cut gets the times its write meant
    // to give it, as its record keeps them, else those of a backup on this PC that holds it (the save it was copied from);
    // its files', then its folder's, only where they differ. Only on the card the job wrote to: each
    // other top folder the record saw is there with the time it had, and the record saw one at least; on any doubt nothing
    // is written and the save stays as it is. Times Loadout Bay refuses stay as the PS2 left them, the save whole all the same;
    // a connection lost meanwhile throws, which keeps the record for the next Connect (M3). The mode bits a cut write would
    // have set aren't set here (M8): the record doesn't keep them, and a save keeps the card's usual ones.
    private static async Task TimesAsync(
        LoadoutBayClient bay, CardJobRecord job, int slot, IReadOnlyList<BayPathEntry> inside, IReadOnlyList<BayPathEntry> top, SaveBackups backups)
    {
        if (!Proven(job, top))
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

    // Exactly the files named, at their sizes.
    private static bool SameFiles(List<(string Name, long Size)> files, IReadOnlyList<(string Name, long Size)> of) =>
        files.Count == of.Count && files.All(file => of.Any(named => named.Name == file.Name && file.Size == named.Size));

    // The save's folder's files, each read as far as the card gives it, twice when that is less than it lists (ReadsShort); null
    // when a name is one no path carries, and when another card was put in meanwhile: a read isn't refused for that, so its
    // bytes would come from both, and CARD_INFO's sign of it is where it shows. Loadout Bay's
    // failure throws.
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

            files.Add(new SaveFile(
                entry.Name, await Ps2CardReader.ReadFileAsync(bay, path + "/" + entry.Wire, entry.Size, CancellationToken.None).ConfigureAwait(false), 0, default, default));
        }

        return await SwappedAsync(bay, slot).ConfigureAwait(false) ? null : files;
    }

    private static async Task<bool> SwappedAsync(LoadoutBayClient bay, int slot)
    {
        try
        {
            return (await bay.GetCardInfoAsync(CancellationToken.None).ConfigureAwait(false))[slot].Swapped;
        }
        catch (LoadoutBayException ex) when (!Ps2CardReader.Lost(ex))
        {
            return false;
        }
    }

    // What a folder's files hold (SaveContent.ContentHash), whatever the folder; null when the card gives less of one than it
    // lists, as it is then no save's whole.
    private static string? WholeHash(string folder, IReadOnlyList<SaveFile> files, IReadOnlyList<BayPathEntry> inside) =>
        AnyReadsShort(files, inside) ? null : new SaveContent(folder, 0, default, default, files).ContentHash;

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
