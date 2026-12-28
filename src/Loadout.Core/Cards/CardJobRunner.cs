using System.Globalization;
using Loadout.Bay;
using Loadout.Core;

namespace Loadout.Cards;

/// <summary>
/// Runs what the user chose on the Memory cards tab (a <see cref="CardChoice"/> of <see cref="CardActions"/>' plans) and
/// gives the news it ends with, telling its busy lines (with their rail lines) as it goes:
/// <list type="bullet">
/// <item>Every save a job deletes, replaces or moves is backed up to this PC and read back (<see cref="SaveBackups.BackUp"/>)
/// before its card is changed, and a card is backed up whole before a format (a card on this PC or OPL's on the PS2 by what
/// it holds right before the format, not by the page's read); a backup that fails changes nothing and is M18's Error.</item>
/// <item>A save that can't be changed safely as the job runs is left out, with why, and the rest go on: one with a folder
/// inside is never written; one whose save on the target can't be backed up first is never sent as a replace (C13-5); one
/// that doesn't read is never copied in part. A save Loadout can't delete (C13-14) stops a delete or a move before anything
/// is sent. On a memory card in the PS2 the replaces that shrink a save go first, and a save with no room at its turn is
/// left out with M15's words.</item>
/// <item>A card is changed once for each read (C13-7): a delete's saves backed up first and those "for good" go in one
/// change, after the "for good" question; a move changes its target, then its source.</item>
/// <item>A move deletes at its source only the saves its target read back as written: all of them once the target's change
/// is made, those done when it is cancelled, none when it failed.</item>
/// <item>A change that failed or was cancelled is told as the design's statuses (M13 to M17, M19), and the card is read again
/// to name a save it was replacing that is no longer on it, with that save's backup (C13-6). A drive's card whose drive was
/// taken out before anything on it changed (a read, a backup's read, the write's start) is M19 with what was done before,
/// never M13.</item>
/// </list>
/// The questions in the middle of a job (Format's "Format anyway", Delete's "for good") go through <c>ask</c>. A choice no
/// plan makes (a refused format, a move from Backups on this PC, a way out of another card's change, a change to a card
/// whose <see cref="CardTarget.CantTake"/> is set but a format) throws <see cref="ArgumentException"/>. Log lines name cards by their sentence name and saves by their title, never by the
/// console's ID or key.
/// </summary>
/// <param name="backups">Backups on this PC, where every backup a job makes goes first.</param>
/// <param name="jobs">The card jobs' records, of which a choice may close one (C13-13).</param>
/// <param name="log">The log, which gets a line for each job's end (and each card failure it met).</param>
/// <param name="clock">The clock the log's line takes a job's time from.</param>
public sealed partial class CardJobRunner(SaveBackups backups, CardJobs jobs, OperationLog log, TimeProvider clock)
{
    private const string IconSysName = "icon.sys";

    // The job families' parts (CardJobRunner.Writes.cs, .Changes.cs, .Backups.cs) reach these through fields: a primary
    // constructor's parameters are in scope in this declaration only.
    private readonly SaveBackups _backups = backups;

    private readonly CardJobs _jobs = jobs;

    // This PC's time zone, which an exported file's name has its save's time in.
    private readonly TimeZoneInfo _zone = clock.LocalTimeZone;

    /// <summary>Loadout's title for a disc ID, which names a save without an <c>icon.sys</c> title (<see cref="SaveNames.Title"/>).</summary>
    public Func<DiscId, string?> TitleOf { get; init; } = _ => null;

    /// <summary>The saves folder as the tab names it ("Documents\PS2 Saves", <see cref="CardTexts.FolderShown"/>), asked at each job.</summary>
    public Func<string> FolderShown { get; init; } = () => Path.Combine("Documents", "PS2 Saves");

    /// <summary>
    /// Whether PCSX2 runs (<see cref="Pcsx2Cards.IsRunning"/>), asked as a write to one of its cards begins: a card it holds is
    /// refused then, so one written is in no slot, and its busy line says to leave it out of PCSX2's
    /// slots, not to leave PCSX2 closed.
    /// </summary>
    public Func<bool> Pcsx2Running { get; init; } = () => false;

    /// <summary>
    /// Told the saves a job took off a card, by the card and their folders, as soon as they are gone, on the job's thread: the tab's list lets them go
    /// before the card is read again (<see cref="DeletedSaves"/>).
    /// </summary>
    public Action<CardSource, IReadOnlyList<string>>? TookOff { get; init; }

    /// <summary>
    /// Runs <paramref name="choice"/>, telling its busy lines to <paramref name="progress"/>, and gives the news it ended with.
    /// <paramref name="ask"/> shows a question in the middle of a job (Format's second one, Delete's "for good" one); null is
    /// Cancel. <paramref name="ct"/> is the command bar's Cancel: it stops a job between its steps, as each card allows (a
    /// format, and a card image's one write, run to their end); the saves done stay done, and a move deletes them at its
    /// source.
    /// </summary>
    public async Task<CardNews> RunAsync(CardChoice choice, Func<CardQuestion, Task<int?>> ask, IProgress<CardNews> progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(progress);
        var run = new Run(progress, ct);
        var started = clock.GetUtcNow();
        var news = choice switch
        {
            BackUpChoice backUp => await BackUpAsync(backUp, run).ConfigureAwait(false),
            BackUpWholeChoice whole => await BackUpWholeAsync(whole, run).ConfigureAwait(false),
            ExportChoice export => await ExportAsync(export, run).ConfigureAwait(false),
            CopyChoice copy => await CopyAsync(copy, run).ConfigureAwait(false),
            AddChoice add => await AddAsync(add, run).ConfigureAwait(false),
            DeleteChoice delete => await DeleteAsync(delete, ask, run).ConfigureAwait(false),
            RestoreChoice restore => await RestoreAsync(restore, run).ConfigureAwait(false),
            PutBackChoice putBack => await PutBackAsync(putBack, run).ConfigureAwait(false),
            FormatChoice format => await FormatAsync(format, ask, run).ConfigureAwait(false),
            DeleteCardChoice deleteCard => await DeleteCardAsync(deleteCard, run).ConfigureAwait(false),
            PutCardBackChoice cardBack => await PutCardBackAsync(cardBack, run).ConfigureAwait(false),
            DeleteBackupsChoice deleteBackups => DeleteBackups(deleteBackups),
            KeepBackupChoice keep => KeepBackup(keep),
            DeleteWholeCardChoice deleteWhole => DeleteWholeCard(deleteWhole),
            AbandonChoice abandon => await AbandonAsync(abandon, run).ConfigureAwait(false),
            LeaveRecordChoice leave => Leave(leave),
            _ => throw new ArgumentException("A choice the card job runner doesn't know.", nameof(choice)),
        };

        if (choice.Follows is { } link && news.Kind != CardNewsKind.Ok && !run.Wrote)
        {
            news = CardTexts.NotPutBack(link, news, run.Failure);
        }

        foreach (var note in run.Notes)
        {
            log.Add(note);
        }

        log.Add(LogLine(news, clock.GetUtcNow() - started));
        return news;
    }

    // A card's or this PC's failure a job tells as its news, by the rule it shares with the automatic backup.
    private static bool Failure(Exception ex) => CardFailure.Is(ex);

    // The connection to Loadout Bay was lost, so the card can't be looked at now.
    private static bool Lost(Exception ex) => ex is LoadoutBayException bay && Ps2CardReader.Lost(bay);

    // Why a save of a card can't be copied, moved or backed up, by the rule it shares with the automatic backup.
    private static string? WhyNot(SaveRow row) => CardFailure.WhyNot(row);

    // Why a save on a card can't be backed up to this PC first (C13-5), as Copy to…'s plan judges it: a folder inside, a
    // problem, one Loadout can't delete, a name or a second file a .psu can't hold (empty: no words); null when it can.
    private static string? ThereProblem(SaveRow row) =>
        row.HoldsFolder ? CardTexts.HoldsFolder
        : row.Problem is { } problem ? problem
        : !row.CanDelete || !SaveFileReader.IsName(row.Folder) || row.Files.Any(file => !SaveFileReader.IsName(file.Name))
            || row.Files.DistinctBy(file => file.Name).Count() != row.Files.Count ? string.Empty
        : null;

    // Why the rules leave a save out of a write to the card (CardRules.LeftOut), by the save's own files, its reason alone;
    // null when it goes, or when the card's facts aren't known.
    private static string? RulesLeaveOut(CardTarget to, SaveContent save) =>
        to.Read.Facts is { } facts
        && CardRules.LeftOut(facts, to.Card.Source.SentenceName, save.Folder, [.. save.Files.Select(file => file.Name)], facts.Kind == CardKind.Ps2Slot) is { } why
            ? (why.StartsWith(CardTexts.LeftOutMark, StringComparison.Ordinal) ? why[CardTexts.LeftOutMark.Length..] : why)
            : null;

    // A save's place in its job, as the busy lines count it: the first is "1 of 5".
    private static int Ordinal(CardStep step) => Math.Min(step.Done + 1, Math.Max(step.Of, 1));

    // A save's room on a card, from its files.
    private static IReadOnlyList<(string Name, long Size)> Sizes(SaveContent save) => [.. save.Files.Select(file => (file.Name, (long)file.Data.Length))];

    // The job's end for the log: its headline and detail, and how long it took.
    private static string LogLine(CardNews news, TimeSpan took) =>
        news.Headline + (news.Detail.Length == 0 ? "." : ". " + news.Detail) + " (" + Math.Max(0, Math.Round(took.TotalSeconds)).ToString(CultureInfo.InvariantCulture) + " s)";

    // A news with sentences added after its detail; an Ok one turns Warn, as something went otherwise than asked.
    private static CardNews With(CardNews news, IReadOnlyList<string> sentences, bool warns) =>
        sentences.Count == 0 ? news : news with
        {
            Kind = warns && news.Kind == CardNewsKind.Ok ? CardNewsKind.Warn : news.Kind,
            Detail = string.Join(" ", new[] { news.Detail }.Concat(sentences).Where(part => part.Length > 0)),
        };

    // Saves of a card read behind its busy line ("Reading memory card 1" / "1 of 2 saves"), each by its folder.
    private static async Task<Dictionary<string, SaveRead>> ReadAsync(ICard card, IReadOnlyList<string> folders, Run run)
    {
        var reads = new Dictionary<string, SaveRead>(StringComparer.Ordinal);
        if (folders.Count == 0)
        {
            return reads;
        }

        var name = card.Source.SentenceName;
        run.Tell(CardTexts.ReadingCard(name, 0, folders.Count));
        await card.ReadSavesAsync(
            folders,
            read =>
            {
                reads[read.Folder] = read;
                run.Tell(CardTexts.ReadingCard(name, reads.Count, folders.Count));
                return Task.CompletedTask;
            },
            run.Ct).ConfigureAwait(false);
        return reads;
    }

    // Saves read before any change: a cancel or a failure then changes nothing, and is the job's news; a drive's card whose
    // drive was taken out says so (M19, H7).
    private static async Task<(Dictionary<string, SaveRead>? Reads, CardNews? News)> ReadFirstAsync(CardTarget target, IReadOnlyList<string> folders, CardWork work, int of, Run run)
    {
        var card = target.Card;
        try
        {
            return (await ReadAsync(card, folders, run).ConfigureAwait(false), null);
        }
        catch (OperationCanceledException ex) when (run.Ct.IsCancellationRequested)
        {
            run.Failure = ex;
            return (null, CardTexts.Stopped(work, [], of));
        }
        catch (CardChangedException ex)
        {
            run.Note(card, ex);
            return (null, CardTexts.CardChanged(card.Source.SentenceName));
        }
        catch (Exception ex) when (Failure(ex))
        {
            run.Note(card, ex);
            return (null, CardGone(ex, target, work, 0, of) ?? CardTexts.NothingDone(work, CardTexts.CardNotRead(card.Source.SentenceName, ex)));
        }
    }

    // The card isn't there any more, found before anything on it was changed: another PS2 answers at the address of the one it was
    // read on, or M19 for a drive's card whose drive was taken out, with the saves done before; null for any other
    // failure or card.
    private static CardNews? CardGone(Exception ex, CardTarget card, CardWork work, int done, int of) => ex switch
    {
        OtherPs2Exception other => CardTexts.AnotherPs2(other),
        CardTakenOutException { BeforeChange: true } when card.Card.Kind == CardKind.OplOnDrive =>
            CardTexts.DriveTakenOut(card.Drive ?? card.Card.Source.SentenceName, work, done, of),
        _ => null,
    };

    // One change to a card, its steps told by busy (null: none). Gives how many of the saves were done, and why it stopped
    // when it did (a cancel included). A cancelled change on a memory card in the PS2 is looked at again for the save it was
    // at, which may have ended before the cancel was seen.
    private static async Task<Outcome> ChangeAsync(ICard card, IReadOnlyList<Unit> units, Func<CardStep, CardNews?> busy, Run run, CancellationToken ct)
    {
        // G10: a card image whose write failed is put back under a busy line of its own, closing waiting with its words.
        var steps = new Steps(step => step.PuttingBack ? CardTexts.PuttingBack(card.Source.SentenceName) : busy(step), run);
        try
        {
            run.Wrote = true;
            await card.ApplyAsync([.. units.SelectMany(unit => unit.Ops)], steps, ct).ConfigureAwait(false);
            return new Outcome(null, units.Count);
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
        {
            // The save it was at is deleted again by now.
            run.Failure = ex;
            var done = await DoneByLookAsync(card, units, steps.Done).ConfigureAwait(false);
            run.Wrote = done > 0;
            return new Outcome(ex, done);
        }
        catch (CardTakenOutException ex)
        {
            run.Note(card, ex);
            return new Outcome(ex, ex.Done.Count);
        }
        catch (Exception ex) when (Failure(ex))
        {
            run.Note(card, ex);

            // Each of these comes before a save's first change, or once what was written of it is deleted again.
            run.Wrote = steps.Done > 0 || ex is not (OtherPs2Exception or CardReadLostException or CardChangedException or CardNoRoomException or BayGuardException or SaveBackupException);
            return new Outcome(ex, steps.Done);
        }
    }

    // The first of these, as a delete took them off the card.
    private void Gone(ICard card, IReadOnlyList<Unit> units, int done)
    {
        if (done > 0)
        {
            TookOff?.Invoke(card.Source, [.. units.Take(done).Select(unit => unit.Folder)]);
        }
    }

    // How many saves a cancelled change made: those before the step it was at, and that one too when, looked at now, its
    // save reads back as written, or its folder is gone for a delete. A card image's change, cancelled only before its one
    // write, made none.
    private static async Task<int> DoneByLookAsync(ICard card, IReadOnlyList<Unit> units, int reported)
    {
        if (card.Kind != CardKind.Ps2Slot)
        {
            return 0;
        }

        if (reported >= units.Count)
        {
            return units.Count;
        }

        var unit = units[reported];
        try
        {
            if (unit.Write is { } write)
            {
                string? hash = null;
                await card.ReadSavesAsync(
                    [unit.Folder],
                    read =>
                    {
                        hash = read.Save?.ContentHash;
                        return Task.CompletedTask;
                    },
                    CancellationToken.None).ConfigureAwait(false);
                return string.Equals(hash, write.ContentHash, StringComparison.OrdinalIgnoreCase) ? reported + 1 : reported;
            }

            var now = await card.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            return now.State == CardState.Ready && !now.Saves.Any(row => row.Folder == unit.Folder) ? reported + 1 : reported;
        }
        catch (Exception ex) when (Failure(ex))
        {
            return reported;
        }
    }

    // C13-6: after a change that failed or was cancelled, each save it was replacing that is no longer on the card, named
    // with its backup; none when the card is gone or can't be read now.
    private static async Task<IReadOnlyList<string>> GoneAsync(ICard card, IReadOnlyList<Unit> units, Exception stopped)
    {
        var replaced = units.Where(unit => unit.ReplacedSaved is not null).ToList();
        if (replaced.Count == 0 || stopped is CardTakenOutException or CardReadLostException || Lost(stopped))
        {
            return [];
        }

        CardRead now;
        try
        {
            now = await card.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (Failure(ex))
        {
            return [];
        }

        return now.State != CardState.Ready
            ? []
            : [.. replaced.Where(unit => !now.Saves.Any(row => row.Folder == unit.Folder)).Select(unit => CardTexts.ReplacedGone(unit.Title, card.Source.SentenceName, unit.ReplacedSaved!.Value))];
    }

    // A change's failure as the job's news, for the card it changed. A move's target that
    // failed is told as a copy's, as nothing was deleted at its source; M17 keeps the move's words.
    private static CardNews Failed(Exception ex, CardTarget card, CardWork work, IReadOnlyList<Unit> units, int done, string? source)
    {
        var name = card.Card.Source.SentenceName;
        var said = work == CardWork.Move ? CardWork.Copy : work;
        var titles = units.Select(unit => unit.Title).ToList();
        var backedUp = units.Count(unit => unit.Backup is not null);
        return ex switch
        {
            CardTakenOutException taken when card.Card.Source.Slot is { } slot =>
                CardTexts.TakenOut(slot, said, taken.Done, units.Count, taken.Current.Length > 0 ? taken.Current : null),
            _ when CardGone(ex, card, said, done, units.Count) is { } gone => gone,
            CardTakenOutException when card.Card.Kind == CardKind.OplOnDrive => CardTexts.DriveTakenOutWriting(card.Drive ?? name, name),
            CardChangedException { Held: true } held => CardTexts.CardHeld(name, held.Message),
            CardChangedException => CardTexts.CardChanged(name),
            CardNoRoomException room => CardTexts.NoRoom(name, said, room.Save, room.NeededKb, room.FreeKb, done, room.PerGame),
            BayGuardException guard when done == 0 => CardTexts.GuardRefused(guard.Reason),
            CardWriteFailedException failed => failed.News,
            SaveBackupException backup => CardTexts.CardBackupFailed(said, name, CardTexts.WindowsFailure(backup, CardTexts.SavesBackupsFolder) ?? backup.Message),

            // J3: lost while the card was only read, before anything was sent: the job's words for an end that changed nothing.
            CardReadLostException lost => CardTexts.NothingDone(said, CardTexts.CardNotRead(name, lost)),
            _ when Lost(ex) => card.Card.Kind == CardKind.OplOnHdd
                ? CardTexts.ConnectionLostOpl(work, name, source, backedUp, units.Count)
                : CardTexts.ConnectionLost(work, titles.Count == 0 ? name : titles[Math.Min(done, titles.Count - 1)], name, source, backedUp, units.Count),
            // I3: Windows' common failures in Loadout's words; Logs keeps Windows' own (Run.Note).
            _ => CardTexts.JobFailed(said, CardTexts.WindowsFailure(ex, name, card.Drive) ?? ex.Message, [.. titles.Take(done)], units.Count),
        };
    }

    // A whole card read for its backup behind Back up the whole card's busy line, or why it wasn't: a cancel, the card
    // changed since its read, or a failure.
    private async Task<(WholeRead? Whole, Exception? Failure)> ReadWholeAsync(CardTarget card, Run run)
    {
        var name = card.Card.Source.SentenceName;
        var shown = FolderShown();
        var count = card.Read.Saves.Count;
        run.Tell(CardTexts.WholeCardBusy(name, Math.Min(1, count), count, shown));
        try
        {
            return (await card.Card.ReadWholeAsPs2Async(new Steps(step => CardTexts.WholeCardBusy(name, Ordinal(step), step.Of, shown), run), run.Ct).ConfigureAwait(false), null);
        }
        catch (OperationCanceledException ex) when (run.Ct.IsCancellationRequested)
        {
            return (null, ex);
        }
        catch (Exception ex) when (Failure(ex))
        {
            run.Note(card.Card, ex);
            return (null, ex);
        }
    }

    private string Title(SaveRow row) => SaveNames.Title(row, TitleOf);

    private string Title(SaveContent save) =>
        SaveNames.Title(save.Files.FirstOrDefault(file => file.Name == IconSysName) is { } icon ? IconSys.Parse(icon.Data) : null, save.Folder, TitleOf);

    // One save's change in a job: its title and folder, the save written (null for a delete), and the backup on this PC of
    // the save it deletes or replaces (null for a new save, or a delete for good); a replace keeps when the save it replaces
    // was saved, for C13-6's words.
    private sealed record Unit(string Title, string Folder, SaveContent? Write, string? Backup)
    {
        public DateTime? ReplacedSaved { get; init; }

        // The ContentHash of the save backed up, which the card must still hold for its delete or replace (I1).
        public string? Hash { get; init; }

        // Restore…'s, whose write cut short is asked of as a restore (J3).
        public bool Restores { get; init; }

        // For a save known to be incomplete: notes it as the memory card it is written to lists it (WriteSave.Listed); null for any other.
        public Action<string>? Listed { get; init; }

        public IEnumerable<CardOp> Ops =>
            Write is null ? [new DeleteSave(Folder) { Title = Title, BackupFile = Backup, ContentHash = Hash }]
            : Backup is null ? [new WriteSave(Write) { Title = Title, Restores = Restores, Listed = Listed }]
            : [new DeleteSave(Folder) { Title = Title, BackupFile = Backup, ContentHash = Hash }, new WriteSave(Write) { Title = Title, Restores = Restores, Listed = Listed }];
    }

    // How a change ended: why it stopped (null when made; a cancel is an OperationCanceledException), and its saves done.
    private sealed record Outcome(Exception? Failure, int Done)
    {
        public bool Cancelled => Failure is OperationCanceledException;
    }

    // The saves a job left out as it ran, each told with why, in the order they were chosen (by folder).
    private sealed class LeftOut(IEnumerable<string> order)
    {
        private readonly List<string> _order = [.. order.Distinct(StringComparer.Ordinal)];

        private readonly List<(string Folder, string Sentence)> _told = [];

        public int Count => _told.Count;

        public IReadOnlyList<string> Sentences =>
            [.. _told.OrderBy(each => _order.IndexOf(each.Folder) is var at and >= 0 ? at : int.MaxValue).Select(each => each.Sentence)];

        public string Text => string.Join(" ", Sentences);

        public void Add(string folder, string sentence) => _told.Add((folder, sentence));
    }

    // A job as it runs: its progress, its Cancel, and the card failures it met, for the log.
    private sealed class Run(IProgress<CardNews> progress, CancellationToken ct)
    {
        public CancellationToken Ct { get; } = ct;

        public List<string> Notes { get; } = [];

        // Whether anything may have been written to the card, and what last stopped the job, or failed: a news link followed stays in
        // the news of a job that wrote nothing.
        public bool Wrote { get; set; }

        public Exception? Failure { get; set; }

        public void Tell(CardNews news) => progress.Report(news);

        // Windows' own words for a card's file it couldn't read, for the log, as the news says it plainly (10c's Minor 6).
        public void Note(ICard card, SaveRead? read)
        {
            if (read?.WindowsSaid is { } said)
            {
                Notes.Add(card.Source.SentenceName + ": " + said);
            }
        }

        // A failure for the log, with the one it stands for when its words leave that one's out, as a card's error does its
        // status.
        public void Note(ICard card, Exception ex)
        {
            Failure = ex;
            Notes.Add(
                card.Source.SentenceName + ": " + ex.Message
                + (ex is LoadoutBayException { InnerException: LoadoutBayException inner } outer && inner.Status == outer.Status && inner.Message != ex.Message
                    ? " (" + inner.Message.TrimEnd().TrimEnd('.') + ")"
                    : string.Empty));
        }
    }

    // A change's steps, each told as its busy line as it comes, and how many saves were done before the one under way.
    private sealed class Steps(Func<CardStep, CardNews?> busy, Run run) : IProgress<CardStep>
    {
        public int Done { get; private set; }

        public void Report(CardStep value)
        {
            if (!value.PuttingBack)
            {
                Done = value.Done;
            }

            if (busy(value) is { } news)
            {
                run.Tell(news);
            }
        }
    }
}
