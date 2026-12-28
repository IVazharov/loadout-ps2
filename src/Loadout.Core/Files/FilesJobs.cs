using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;

namespace Loadout.Files;

/// <summary>What a job of the Files tab does, for its Cancel's tooltip and the rail's line.</summary>
public enum FilesJobKind
{
    CopyToPc,
    CopyToPs2,
    NewFolder,
    Rename,
    Delete,
    RestoreVersion,

    /// <summary>"Put it back" beside a delete's news, and a cut change's.</summary>
    PutBack,
    Check,
    Leave,

    /// <summary>Make partition…, Remove partition… and Repair…: the hard disk's own (FilesJobs.Disk.cs).</summary>
    MakePartition,
    RemovePartition,
    Repair,

    /// <summary>"Choose the partition…" while OPL's setting is lost (FilesJobs.Opl.cs).</summary>
    ChooseOpl,

    /// <summary>A new Loadout Bay started from this PC, where the PS2 has no room to keep it, before OPL's partition can be made bigger (FilesJobs.OplMove.cs).</summary>
    StartBay,

    /// <summary>
    /// Another size for OPL's partition, the switch to another one, what either left to do, and the watch over a change found running
    /// (FilesJobs.OplMove.cs). The PS2 goes on with those by itself: closing Loadout leaves them, and only Cancel stops one.
    /// </summary>
    MoveOpl,
    SwitchOpl,
    FinishOpl,
    WatchOpl,
}

/// <summary>What a job of the Files tab (<see cref="FilesJobs"/>) needs of the page it is on; each is called on the window's thread.</summary>
public interface IFilesPage
{
    /// <summary>The page's work begins: what its Cancel cancels; null while the page runs something else.</summary>
    CancellationTokenSource? Begin();

    /// <summary>A busy line, the rail's in it; <paramref name="canStop"/> tells whether Cancel shows.</summary>
    void Shows(CardNews line, bool canStop);

    /// <summary>Asks the question; null for its no, and for a message. Nothing runs while it stands.</summary>
    FileAnswer? Ask(FileQuestion question);

    /// <summary>What the other tabs of PS2 Setup have changed and not saved, which a read after a change of their file would drop.</summary>
    UnsavedSetup Unsaved { get; }

    /// <summary>Reads the PS2's setup and its memory cards again, for every tab, after a change to a file they read; false where that failed.</summary>
    Task<bool> ReadSetupAsync();

    /// <summary>A memory card, or OPL's memory cards on the hard disk, changed: the Memory cards tab reads them again.</summary>
    void CardsChanged();

    /// <summary>OPL's <c>APPS</c> folder, or a settings file that starts an app, changed: the Apps page reads them again as it is shown next.</summary>
    void AppsChanged();

    /// <summary>The partitions, games or free room of the hard disk in <paramref name="ps2"/> may be others now: the pages that show those read them again as they are shown next.</summary>
    void DiskChanged(ListedPs2 ps2);

    /// <summary>The job ended, with its news, null where a question was answered with no; <paramref name="logged"/> tells whether the log has them already.</summary>
    void Ended(FilesResult? result, bool logged);

    /// <summary>After its end: games a person was about to copy go to the Install page instead, which opens with these files.</summary>
    void Install(IReadOnlyList<string> games);
}

/// <summary>
/// The Files tab's jobs from a press to their end, without a window: the picker, the plan, its question, the run, and what follows from
/// how it ended. <see cref="FilesRunner"/> does the work and has the words; this decides which PS2 it is done to and what is read again.
/// <list type="bullet">
/// <item>One at a time, as the page's work, which begins before the plan's read and ends once, whatever a job meets.</item>
/// <item>Each connection is to the PS2 the tab shows, and the first also finds the stick or card the folder shown was read from
/// (<see cref="PlaceWatch"/>), before anything is asked; else nothing is done, and the folder is read again. A question nothing else
/// connects for, a rename's, is asked after such a look too.</item>
/// <item>No question is asked with a connection open: each part of a job makes its own.</item>
/// <item>After a job that changed something, the folder shown and its place's room are read again; the setup too where a file it read
/// changed (<see cref="FilesTouched"/>), else the memory cards where one of those did; and the Apps page hears of the first.</item>
/// </list>
/// </summary>
/// <param name="page">The page the tab is on.</param>
/// <param name="files">What the tab shows.</param>
/// <param name="turn">Loadout Bay's one owner.</param>
/// <param name="connect">Connects to Loadout Bay at an address.</param>
/// <param name="copies">The copies on this PC.</param>
/// <param name="records">The changes under way.</param>
/// <param name="putRights">The changes that were cut short.</param>
/// <param name="recycle">Sends files on this PC to the Recycle Bin (<see cref="FilesRunner"/>).</param>
/// <param name="hasRecycleBin">Whether a folder's drive has one.</param>
/// <param name="log">The Logs page.</param>
/// <param name="unexpected">Told an error nothing here handles.</param>
/// <param name="clock">What times a copy; the system's when null.</param>
public sealed partial class FilesJobs(
    IFilesPage page, FilesBrowser files, BayTurn turn, Func<string, CancellationToken, Task<LoadoutBayClient>> connect, PcCopies copies, FilesRecords records,
    FilesPutRights putRights, Action<IReadOnlyList<string>> recycle, Func<string, bool> hasRecycleBin, OperationLog log, Action<Exception> unexpected,
    TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private Job? _job;

    // The kind of the job, from before the page hears that its work begins, and until it hears that it ended.
    private FilesJobKind? _kind;

    /// <summary>From where on a job asks; a test's own.</summary>
    internal FilesLimits Limits { get; set; } = FilesLimits.Default;

    /// <summary>The job that runs; null for none.</summary>
    public FilesJobKind? Runs => _kind;

    /// <summary>The files and folders on this PC that the job that runs copies to the PS2; none for any other job.</summary>
    public IReadOnlyList<string> Sends => _job is { IsDone: false } job ? job.Sends : [];

    /// <summary>What the page's Cancel does to the job that runs.</summary>
    public string CancelTip => _kind is { } kind ? FilesTexts.CancelJobTip(kind, _job?.Begun == true) : string.Empty;

    /// <summary>What closing Loadout would stop, beside other work it would; null while no job runs, or only what follows its end does.</summary>
    public string? Closing => ClosingAlone is { } words ? FilesTexts.ClosingWhile(_job!.Kind, words) : null;

    /// <summary>The same as closing's question, where nothing else runs that it asks about.</summary>
    public ClosingWords? ClosingAlone => _job is { IsDone: false } job ? FilesTexts.Closing(job.Kind, job.Last, job.Begun, job.Asked) : null;

    // Set while closing's question stands; changed under _closing, as which of the two comes first, the question or a step nothing stops, is settled there.
    private volatile TaskCompletionSource? _held;
    private readonly Lock _closing = new();

    /// <summary>
    /// Closing's question comes up: a delete takes no new item, nothing is renamed, and no folder or partition is made or removed nor the disk's list repaired,
    /// until <see cref="GoOn"/>, so what the question says is so as long as it stands. The file or folder under way goes on, and so does a step that began before:
    /// <see cref="ClosingWaits"/>, asked after this, says so, and there is no question. No question of a job's comes up over closing's either: the job waits
    /// before it asks. A Cancel, as closing gives, ends the wait too.
    /// </summary>
    public void Hold()
    {
        lock (_closing)
        {
            _held ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <summary>Loadout stays open: the job goes on.</summary>
    public void GoOn()
    {
        TaskCompletionSource? held;
        lock (_closing)
        {
            held = _held;
            _held = null;
        }

        held?.TrySetResult();
    }

    /// <summary>
    /// Why Loadout can't close now: a step of the job no Cancel stops; null while there is none, and at one the PS2 does by itself, which goes on
    /// without Loadout (<see cref="CardNews.MayLeave"/>).
    /// </summary>
    public string? ClosingWaits => _job is { IsDone: false } job ? job.NoStop ?? (job.Last is { MayLeave: false } last ? last.NoStop : null) : null;

    // On the job's own thread: its last step begins, unless closing's question stands.
    private bool Begins(Job job, CardNews line)
    {
        lock (_closing)
        {
            if (_held is null)
            {
                job.NoStop = line.MayLeave ? null : line.NoStop;
                job.Asked = true;
            }

            return _held is null;
        }
    }

    /// <summary>
    /// Loadout closes: stops the job as its Cancel does, and ends once it has ended, which Loadout must not close before. A change of OPL's partition
    /// that was said yes to is left instead (<see cref="Leave"/>), as a Cancel would take it back.
    /// </summary>
    public Task StopAsync()
    {
        if (_job is not { } job)
        {
            return Task.CompletedTask;
        }

        if (!Leave())
        {
            Last(job.Stop.Cancel);
        }

        return job.Over.Task;
    }

    /// <summary>
    /// Leaves a change of OPL's partition to the PS2, which goes on with it by itself: never by its Cancel, after which the PS2 takes the new partition
    /// away. False, with nothing done, where no such change runs, or its question wasn't answered yet: that job is stopped as any other.
    /// </summary>
    public bool Leave()
    {
        if (_job is not { Begun: true } job || !IsOplRun(job.Kind))
        {
            return false;
        }

        Last(job.Left.Cancel);
        return true;
    }

    // ---- The actions ----

    /// <summary>Copy to this PC…: <paramref name="pick"/> asks for the folder, given its dialog's title; null for none.</summary>
    public Task CopyToPcAsync(Func<string, string?> pick) => RunAsync(FilesJobKind.CopyToPc, async job =>
    {
        ArgumentNullException.ThrowIfNull(pick);
        if (job.Folder is not { } folder || job.Names.Count == 0 || pick(FilesTexts.ChooseFolderFor([.. job.Names.Select(BayWire.NameText)])) is not { } to)
        {
            return null;
        }

        var plan = await DoAsync(job, lines => job.Runner.PlanCopyToPcAsync(folder, job.Names, to, lines, job.Token)).ConfigureAwait(true);
        if (plan.Refusal is not null || !Yes(job, plan.Question, out var answer))
        {
            return plan.Refusal;
        }

        job.Runs([]);
        return await DoAsync(job, lines => job.Runner.CopyToPcAsync(plan, answer, lines, job.Token)).ConfigureAwait(true);
    });

    /// <summary>Add from this PC: <paramref name="pick"/> gives the files or folders, null for none, which go into the folder shown.</summary>
    public Task AddAsync(Func<FolderRead, IReadOnlyList<string>?> pick) => RunAsync(FilesJobKind.CopyToPs2, async job =>
    {
        ArgumentNullException.ThrowIfNull(pick);
        return job.Folder is { } folder && pick(folder) is { Count: > 0 } paths ? await AddAsync(job, folder, paths).ConfigureAwait(true) : null;
    });

    private async Task<FilesResult?> AddAsync(Job job, FolderRead folder, IReadOnlyList<string> paths)
    {
        job.Sends = paths;
        PcItems items;
        try
        {
            items = await DoAsync(job, lines => Task.FromResult(PcItems.Walk(paths, job.Token, lines))).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (job.Token.IsCancellationRequested)
        {
            return new FilesResult(FilesTexts.StoppedBefore);
        }

        var (copies, instead) = await GamesAsync(job, folder, items).ConfigureAwait(true);
        if (!copies)
        {
            return instead;
        }

        var plan = await DoAsync(job, lines => job.Runner.PlanCopyToPs2Async(folder, items, job.Context, lines, job.Token)).ConfigureAwait(true);
        plan = Asking(job, plan, null);
        if (plan.Refusal is not null || !Yes(job, plan.Question, out var answer))
        {
            return plan.Refusal;
        }

        job.Runs([.. plan.Folders.Concat(plan.Files).Select(entry => folder.Place.PathOf(entry.Inner))]);
        return await DoAsync(job, lines => job.Runner.SendAsync(plan, answer, lines, job.Token)).ConfigureAwait(true);
    }

    /// <summary>
    /// Files or folders dropped on the tab, into <paramref name="into"/>: the folder shown, one in it, or another place's top folder, which is read
    /// first, on a connection that looks which PS2, stick or card it is.
    /// </summary>
    public Task DropAsync(DropInto into, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(paths);
        var shown = files.DropOn(null);
        var elsewhere = shown?.Place != into.Place;
        return RunAsync(
            FilesJobKind.CopyToPs2,
            async job =>
            {
                (job.Goes, job.Elsewhere, job.Sends) = (into.Place, elsewhere, paths);
                if (into != shown && await ReadIntoAsync(job, into).ConfigureAwait(true) is { } not)
                {
                    return not;
                }

                // What it is about, as a read of a card's folder still under way left it.
                if (job.Folder is not { } folder || paths.Count == 0)
                {
                    return null;
                }

                // The files are in another folder than the one shown: there the row dropped on is selected.
                var result = await AddAsync(job, folder, paths).ConfigureAwait(true);
                return into == shown || result is null ? result : result with { Select = elsewhere || into.Inner.Length == 0 ? null : BayWire.UnescapeName(into.Inner[(into.Inner.LastIndexOf('/') + 1)..]) };
            },
            ofFolder: !elsewhere);
    }

    // The folder a drop goes into where it isn't the one shown, read in the job's first connection; else why there is none to go into.
    private async Task<FilesResult?> ReadIntoAsync(Job job, DropInto into)
    {
        var name = FilesTexts.FolderName(into.Place, into.Inner);
        try
        {
            var read = await DoAsync(job, lines => job.Runner.LookAsync(
                (bay, ct) => FilesReader.ReadFolderAsync(bay, into.Place, into.Inner, ct), lines, job.Token)).ConfigureAwait(true);

            // Also where it was swapped after this connection's look at the folder shown.
            var stick = job.Elsewhere ? job.Shown.Stick : job.Shown.Folder?.Mark;
            if (read.Swapped || (into.Place == Place.Stick && stick is not null && read.Mark != stick))
            {
                return new FilesResult(FilesTexts.NotPlanned(into.Place, CopyStop.Swapped, name, string.Empty)) { ReadAgain = true };
            }

            if (read.Moved)
            {
                return new FilesResult(FilesTexts.FolderIsGone(into)) { ReadAgain = true };
            }

            job.Target = read;
            return null;
        }
        catch (OperationCanceledException) when (job.Token.IsCancellationRequested)
        {
            return new FilesResult(FilesTexts.StoppedBefore);
        }
        catch (LoadoutBayException ex)
        {
            return new FilesResult(ex.Unreachable ? FilesTexts.NotConnected(ex.Message) : FilesTexts.NotPlanned(into.Place, CopyToPcEnd.StopOf(ex), name, ex.Message)) { ReadAgain = true };
        }
    }

    /// <summary>New folder…, in the folder shown.</summary>
    public Task NewFolderAsync() => RunAsync(
        FilesJobKind.NewFolder, job => job.Folder is { } folder ? NameAsync(job, RenameFiles.NewFolder(folder, job.Context)) : Nothing());

    /// <summary>Rename…, of the one item selected.</summary>
    public Task RenameAsync() => RunAsync(
        FilesJobKind.Rename,
        job => job is { Folder: { } folder, Names: [var name] } ? NameAsync(job, RenameFiles.Ask(folder, name, job.Context, files.Time)) : Nothing());

    /// <summary>Delete…, of what is selected.</summary>
    public Task DeleteAsync() => RunAsync(FilesJobKind.Delete, async job =>
    {
        if (job.Folder is not { } folder || job.Names.Count == 0)
        {
            return null;
        }

        job.Worded = FilesTexts.AsDelete;

        // Files its copy couldn't read end it with nothing deleted, and the next question names them. A no to that one leaves the news of it.
        FilesResult? before = null;
        while (true)
        {
            var again = before?.AgainDelete;
            job.Begun = false;
            var plan = await DoAsync(job, lines => job.Runner.PlanDeleteAsync(folder, job.Names, job.Context, lines, job.Token, again)).ConfigureAwait(true);
            if (plan.Refusal is not null || plan.Off is not null)
            {
                job.Logged = false;
                return plan.Refusal ?? new FilesResult(FilesTexts.DeleteIsOff(plan.Off!));
            }

            IReadOnlyList<string> paths = [.. plan.Items.Select(item => folder.Place.PathOf(item.Entry.Inner))];
            var drops = Drops(job, paths, []);
            if (!Yes(job, FilesTexts.WithLine(plan.Question!, _ => drops), out var answer) || answer is null)
            {
                return before;
            }

            job.Runs(paths);
            var result = await DoAsync(job, lines => job.Runner.DeleteAsync(plan, answer, lines, job.Token)).ConfigureAwait(true);
            if (result.AgainDelete is null)
            {
                // The row after them is the list's own, as it is sorted, not Loadout Bay's.
                return result with { Select = null };
            }

            before = result with { Select = null };
        }
    });

    /// <summary>Restore…: an earlier version of the one file selected.</summary>
    public Task RestoreVersionAsync() => RunAsync(FilesJobKind.RestoreVersion, async job =>
    {
        if (job is not { Folder: { } folder, Names: [var name] } || !folder.Browse.Entries.Any(entry => entry.Name == name && !entry.IsFolder))
        {
            return null;
        }

        job.Worded = FilesTexts.AsRestore;
        VersionsPlan? plan;
        try
        {
            plan = await Task.Run(() => FileVersions.Of(folder, name, job.Context, copies, files.Time)).ConfigureAwait(true);
        }
        catch (PcCopyException ex)
        {
            return new FilesResult(FilesTexts.NothingRestored(ex.Message));
        }

        if (plan?.Question is null)
        {
            return new FilesResult(FilesTexts.NothingRestored(plan?.Off ?? FilesTexts.NoEarlierVersion));
        }

        if (!await LookAsync(job, FilesTexts.NothingRestored).ConfigureAwait(true))
        {
            return job.Refusal;
        }

        var path = RenameFiles.PathOf(folder, plan.Item.Wire);
        var drops = Drops(job, [], [(path, null)]);
        while (plan.Question is { } question && Yes(job, FilesTexts.WithLine(question, _ => drops), out var answer) && answer is not null)
        {
            var asked = plan;
            job.Runs([path]);
            var result = await DoAsync(job, lines => job.Runner.RestoreVersionAsync(asked, answer, lines, job.Token)).ConfigureAwait(true);
            if (result.AgainVersion is not { } again)
            {
                return result;
            }

            plan = again;
        }

        return null;
    });

    /// <summary>"Put it back" beside a delete's news, <paramref name="deleted"/>: it stays beside what this ends with until all is back.</summary>
    public Task PutBackAsync(FilesResult deleted)
    {
        ArgumentNullException.ThrowIfNull(deleted);
        return RunAsync(FilesJobKind.PutBack, async job =>
        {
            if (deleted.Restore is not { } restore || await PutBackAsync(job, restore, deleted.CardAfter).ConfigureAwait(true) is not { } result)
            {
                return null;
            }

            return result.Sent ? result : result with { Restore = restore, ShowOnPc = result.ShowOnPc ?? deleted.ShowOnPc, CardAfter = result.CardAfter ?? deleted.CardAfter };
        });
    }

    /// <summary>A button of the bar of finds, or the link of a folder's note, for a change that was cut short.</summary>
    public Task AnswerAsync(FilesFind find, FindAction action)
    {
        ArgumentNullException.ThrowIfNull(find);
        return action switch
        {
            FindAction.PutBack => RunAsync(FilesJobKind.PutBack, job => PutBackAsync(job, find)),
            FindAction.Check => RunAsync(FilesJobKind.Check, async job =>
            {
                var now = await DoAsync(job, lines => job.Runner.CheckFindAsync(find, lines, job.Token)).ConfigureAwait(true);
                if (!ReferenceEquals(now, find))
                {
                    // The bar says what it came to.
                    putRights.Replace(find, now);
                }

                return null;
            }),
            FindAction.AskThenLeave or FindAction.Leave => RunAsync(FilesJobKind.Leave, job => LeaveAsync(job, find, asks: action == FindAction.AskThenLeave)),
            _ => Task.FromResult(files.Answer(find, action)),
        };
    }

    // ---- What they are made of ----

    private static Task<FilesResult?> Nothing() => Task.FromResult<FilesResult?>(null);

    private async Task<FilesResult?> NameAsync(Job job, NamePlan plan)
    {
        var first = plan;
        job.Worded = news => FilesTexts.NotNamed(first, news);
        if (plan.Refusal is not null || plan.Off is not null)
        {
            return plan.Refusal ?? new FilesResult(FilesTexts.NotNamed(plan, CardNewsKind.Warn, plan.Off!));
        }

        if (!await LookAsync(job, why => FilesTexts.NotNamed(first, CardNewsKind.Error, why)).ConfigureAwait(true))
        {
            return job.Refusal;
        }

        var was = plan.Item is { } item ? RenameFiles.PathOf(plan.In, item.Wire) : null;
        var drops = was is null ? null : Drops(job, [was], []);
        while (plan.Question is { } question && Yes(job, FilesTexts.WithLine(question, _ => drops), out var answer) && answer is not null)
        {
            var (asked, now) = (plan, RenameFiles.PathOf(plan.In, answer.Text));
            job.Runs(was is null ? [now] : [was, now]);
            var result = await DoAsync(job, lines => was is null
                ? job.Runner.MakeFolderAsync(asked, answer, lines, job.Token)
                : job.Runner.RenameAsync(asked, answer, lines, job.Token)).ConfigureAwait(true);
            if (result.Again is { } again)
            {
                plan = again;
                continue;
            }

            return result;
        }

        return null;
    }

    // cardAfter: a memory card's folder as the delete left it, null where that isn't known; only it tells that this is that card.
    private async Task<FilesResult?> PutBackAsync(Job job, FilesRestore restore, FolderRead? cardAfter, bool asked = false)
    {
        job.Worded = FilesTexts.AsRestore;
        var plan = await DoAsync(job, lines => job.Runner.PlanRestoreAsync(restore, job.Context, lines, job.Token)).ConfigureAwait(true);
        var another = !asked && plan.Into.Place.Slot is not null && (cardAfter is null || !FolderStale.Same(cardAfter, plan.Into));
        plan = Asking(job, plan, another ? FilesTexts.MayBeAnotherCard : null);
        if (plan.Refusal is not null || !Yes(job, plan.Question, out var answer))
        {
            return plan.Refusal;
        }

        job.Runs(restore.Items);
        return await DoAsync(job, lines => job.Runner.RestoreAsync(plan, answer, lines, job.Token)).ConfigureAwait(true);
    }

    private async Task<FilesResult?> PutBackAsync(Job job, FilesFind find)
    {
        job.Worded = FilesTexts.AsRestore;
        var drops = find.RestoresVersion ? Drops(job, [], [(find.Record.Ps2Path, null)]) : null;
        var question = find.Question is { } asks ? FilesTexts.WithLine(asks, _ => drops)
            : drops is null ? null
            : new FileQuestion(FilesTexts.AskPutBack(find.Record), drops, CardQuestionKind.Warn, true, "_Put it back", "Cancel");
        if (!Yes(job, question, out var answer))
        {
            Declined(job, find);
            return null;
        }

        FilesResult? result;
        if (find.Restore is { } restore)
        {
            // Its own question, on a card, was whether this is that card.
            result = await PutBackAsync(job, restore, null, asked: true).ConfigureAwait(true);
        }
        else
        {
            job.Runs([find.Record.Ps2Path]);
            result = await DoAsync(job, lines => job.Runner.RestoreFindAsync(find, answer, lines, job.Token)).ConfigureAwait(true);
        }

        if (result?.Sent == true || (result is not null && await IsClosedAsync(find).ConfigureAwait(true)))
        {
            putRights.Answered(find);
        }

        return result;
    }

    private async Task<FilesResult?> LeaveAsync(Job job, FilesFind find, bool asks)
    {
        if (asks && !Yes(job, find.Question, out _))
        {
            Declined(job, find);
            return null;
        }

        var result = await DoAsync(job, _ => job.Runner.LeaveFindAsync(find)).ConfigureAwait(true);
        putRights.Answered(find);
        return result;
    }

    // The no to a find's question; a Cancel before it was asked is none.
    private void Declined(Job job, FilesFind find)
    {
        if (!job.Token.IsCancellationRequested)
        {
            putRights.Declined(find);
        }
    }

    // A copy's plan with what else its question has to say, before its yes: said, what is so of the place, and that unsaved changes of another
    // tab go with a file of theirs, which a Skip keeps. One without a question gets one for that.
    private CopyToPs2Plan Asking(Job job, CopyToPs2Plan plan, string? said)
    {
        if (plan.Refusal is not null || plan is { Files: [], Folders: [] })
        {
            return plan;
        }

        var place = plan.Into.Place;
        string? Line(FileAnswer answer) =>
            FilesTexts.Text(said ?? string.Empty, Drops(job, [], plan.Sent(plan.Choice(answer)).Select(file => (place.PathOf(file.Inner), file.Judged))) ?? string.Empty)
                is { Length: > 0 } line ? line : null;
        if (plan.Question is { } question)
        {
            return plan with { Question = FilesTexts.WithLine(question, Line) };
        }

        if (Line(FileAnswer.Yes) is not { } only)
        {
            return plan;
        }

        var asked = plan with
        {
            Question = new FileQuestion(
                FilesTexts.AskCopyToPs2([.. plan.Items.Items.Where(item => item.Parent < 0).Select(item => item.Name)], place, plan.Into.Inner), only, CardQuestionKind.Warn, true, "_Copy", "Cancel"),
        };
        return plan.Restores ? FilesTexts.AsRestore(asked) : asked;
    }

    private string? Drops(Job job, IReadOnlyList<string> goes, IEnumerable<(string Path, byte[]? Content)> comes) => FilesTouched.Drops(
        job.Context.Setup, page.Unsaved, goes, comes.DistinctBy(file => file.Path).ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal));

    // Whether the change a find is of isn't recorded any more: what was done answered it.
    private Task<bool> IsClosedAsync(FilesFind find) => Task.Run(() =>
    {
        try
        {
            return !records.OpenFor(find.Record.ConsoleKey, find.Record.Mark).Any(record => record.Id == find.Record.Id);
        }
        catch (PcCopyException)
        {
            return false;
        }
    });

    // Asks a question; true for its yes, and where there is none to ask. A Cancel pressed as the plan ended is a no.
    private bool Yes(Job job, FileQuestion? question, out FileAnswer? answer)
    {
        answer = null;
        return question is null || (!job.Token.IsCancellationRequested && (answer = page.Ask(question)) is not null);
    }

    // One connection before a question that needs none itself: true where the PS2, and the stick or card, are the ones shown. Else
    // job.Refusal says why, in failed's words, or nothing after a Cancel, as nothing was asked yet.
    private async Task<bool> LookAsync(Job job, Func<string, CardNews> failed)
    {
        try
        {
            return await DoAsync(job, async lines =>
            {
                await job.Runner.LookAsync(lines, job.Token).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (job.Token.IsCancellationRequested)
        {
            return false;
        }
        catch (LoadoutBayException ex)
        {
            job.Refusal = new FilesResult(failed(ex.Message));
            return false;
        }
    }

    /// <summary>
    /// What a delete of another page's runs on, with this tab's copies and records: Remove… on the Apps page. <paramref name="connect"/> connects only to
    /// the PS2 that page shows, and its news has no Put it back.
    /// </summary>
    public FilesRunner RunnerFor(BayUse use, Func<CancellationToken, Task<LoadoutBayClient>> connect) =>
        new(turn, connect, copies, records, files.Time, Limits, recycle, hasRecycleBin, log, _clock) { TitleOf = TitleOf, Use = use, PutsBack = false };

    // ---- A job's life ----

    // host is the address of a PS2 the page may have no read of.
    private async Task RunAsync(FilesJobKind kind, Func<Job, Task<FilesResult?>> body, bool ofFolder = true, string? host = null)
    {
        if (_job is not null || files.JobBegins(ofFolder && OfFolder(kind), host) is not { } shown)
        {
            return;
        }

        _kind = kind;
        CancellationTokenSource? stop = null;
        Last(() => stop = page.Begin());
        if (stop is null)
        {
            _kind = null;
            files.JobEnded([]);
            return;
        }

        var job = new Job(kind, shown, stop);
        job.Runner = new FilesRunner(turn, ct => ConnectAsync(job, ct), copies, records, files.Time, Limits, recycle, hasRecycleBin, log, _clock)
        {
            Host = shown.Context.Setup.Host, TitleOf = TitleOf, Held = () => _held?.Task ?? Task.CompletedTask, Begins = line => Begins(job, line), Opl = Opl, Leaves = job.Left.Token,
        };
        _job = job;
        using var stopping = job.Token.Register(() => Last(() => Stopping(job)));
        FilesResult? result;
        try
        {
            result = await IsFreshAsync(job).ConfigureAwait(true) ? await body(job).ConfigureAwait(true) : null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Told(ex);
            result = new FilesResult(FilesTexts.JobStopped) { ReadAgain = true };
            job.Logged = false;
        }

        // From here on only what follows its end is left, which closing asks nothing about.
        job.IsDone = true;

        // A copy to this PC that has files by then says how many, by its own news.
        if (job.NotAsShown is { } news && result is not null && !(kind == FilesJobKind.CopyToPc && result.ShowOnPc is not null))
        {
            result = result with { News = job.Worded(news), OtherPs2 = job.Other is not null };
            job.Logged = false;
        }

        if (job.Left.IsCancellationRequested && result is not null)
        {
            // Loadout closes and waits for this: a PS2 that goes on with the change answers nothing else.
            result = result with { ReadAgain = false, DiskChanged = false, SetupOld = false };
        }

        // Where another PS2 answered nothing was changed, and PS2 Setup's read of this one can't be made again: none of its tabs is older for the job.
        var changed = result is { ReadAgain: true, OtherPs2: false } ? job.Paths : [];
        var again = result?.ReadAgain == true || job.NotAsShown is not null || job.Lost;
        var setupRead = false;
        if (again)
        {
            // Whichever read lists the folder next selects by it.
            files.SelectAfter(shown, result);
        }

        var disk = result?.DiskChanged == true;
        if (disk)
        {
            files.DiskChanged(result!.Opens, job.Removes, job.List);
        }

        if (job.Removes is { } gone && result?.News.Kind == CardNewsKind.Ok)
        {
            Last(() => putRights.Gone(shown.Context.Setup.Info.ConsoleKey, gone));
        }

        var setupIsOld = FilesTouched.Setup(shown.Context.Setup, changed) || MadeSetupOld(job, result) || result?.SetupOld == true;
        try
        {
            setupRead = setupIsOld && await page.ReadSetupAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Told(ex);
        }

        // Its last lines are dropped from here on. Whatever one of these steps meets, the next is taken, or the tab, and closing, would wait for ever.
        (_job, _kind) = (null, null);
        Last(() => page.Ended(result, job.Logged));
        Last(() => files.JobEnded(again && !setupRead ? Places(shown, changed, job.Goes) : [], job.Paths));
        if (setupIsOld)
        {
            Last(page.AppsChanged);
        }

        if (disk)
        {
            Last(() => page.DiskChanged(ListedPs2.WithoutOpl(shown.Context.Setup.Host, result!.ConsoleKey ?? shown.Context.Setup.Info.ConsoleKey)));
        }

        if (!setupRead && FilesTouched.Cards(shown.Context.Setup, changed))
        {
            Last(page.CardsChanged);
        }

        if (result?.ToInstall is { Count: > 0 } games)
        {
            Last(() => page.Install(games));
        }

        stop.Dispose();
        job.Over.TrySetResult();
    }

    private void Last(Action step)
    {
        try
        {
            step();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Told(ex);
        }
    }

    private void Told(Exception ex)
    {
        try
        {
            unexpected(ex);
        }
        catch (Exception untold) when (untold is not OutOfMemoryException)
        {
            // The log can't be written: there is nowhere left to say it.
        }
    }

    // A job on a memory card's folder that is still read again after the last change of it: first that read. False where there is nothing left to
    // be about, or Cancel was pressed. Where more changed than Loadout did, the job's first connection finds another card.
    private async Task<bool> IsFreshAsync(Job job)
    {
        if (job.Shown.OwnChanges is null)
        {
            return true;
        }

        var waits = true;
        _ = SayThatItRunsAsync(job, () => waits);
        try
        {
            if (await files.AgainAsync(job.Shown, job.Token).ConfigureAwait(true) is not { } now)
            {
                return false;
            }

            (job.Shown, job.IsAnotherCard) = now;
            await AnsweredAsync(job).ConfigureAwait(true);
            return !job.Token.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (job.Token.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            waits = false;
        }
    }

    // The places whose room is read again, with the folder shown: its own, those of what changed, and the one a drop went to.
    private static IReadOnlyList<Place> Places(FilesShown shown, IReadOnlyList<string> changed, Place? goes) =>
        [.. changed.Select(path => Place.Of(path)?.Place).Append(shown.Folder?.Place).Append(goes).OfType<Place>().Distinct()];

    // A part of a job off the window's thread, its busy lines on it, those that come after its end dropped. One that says nothing for a
    // moment gets a line of its own, so that what a person pressed shows. A question may come next, so its end waits for closing's.
    private async Task<T> DoAsync<T>(Job job, Func<IProgress<CardNews>, Task<T>> work)
    {
        var (runs, told) = (true, false);
        var lines = new Progress<CardNews>(line =>
        {
            if (runs)
            {
                told = true;
                Tell(job, line);
            }
        });
        _ = SayThatItRunsAsync(job, () => runs && !told);
        T done;
        try
        {
            done = await Task.Run(() => work(lines)).ConfigureAwait(true);
        }
        finally
        {
            runs = false;
        }

        await AnsweredAsync(job).ConfigureAwait(true);
        return done;
    }

    // While closing's question stands, until its answer: no Cancel, or the job's own.
    private async Task AnsweredAsync(Job job)
    {
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(job.Token, job.Left.Token);
        while (_held is { Task.IsCompleted: false } stands && !ends.IsCancellationRequested)
        {
            await Task.WhenAny(stands.Task, Task.Delay(Timeout.Infinite, ends.Token)).ConfigureAwait(true);
        }
    }

    private async Task SayThatItRunsAsync(Job job, Func<bool> says)
    {
        await Task.Delay(FilesBrowser.SaidAfter, _clock).ConfigureAwait(true);
        if (says())
        {
            Tell(job, FilesTexts.Begun(job.Context.Setup.Host));
        }
    }

    private void Tell(Job job, CardNews line)
    {
        job.Last = line;
        // What a look said last isn't what goes on once it is over.
        job.Rail = line.RailLine ?? (job.Begun ? job.Rail : null);
        var stops = job.Token.IsCancellationRequested;
        if (IsOplRun(job.Kind) && job.Begun)
        {
            // Its lines say themselves what a Cancel does, and what of it can't be stopped any more; the rail's has how far it is.
            page.Shows(line with { RailLine = line.RailLine ?? FilesTexts.Rail(job.Kind, null, null) }, canStop: !stops && line.NoStop is null);
            return;
        }

        var card = job.Paths.Any(path => Place.Of(path) is { Place.Slot: not null });
        page.Shows((stops ? FilesTexts.Stopping(line, card) : line) with { RailLine = FilesTexts.Rail(job.Kind, job.Rail, line.Percent, job.Begun) }, canStop: !stops && line.NoStop is null);
    }

    // Cancel was pressed: a commit, or the end of an old file's copy, is waited for, which may take a minute.
    private void Stopping(Job job)
    {
        if (_job == job && job.Last is { } line)
        {
            Tell(job, line);
        }
    }

    // A connection of a job's: to the PS2 the tab shows, or none. The first also looks whether the folder shown is still of the stick in the PS2,
    // whose mark each job looks at itself after that; and all of them whether it is of the card in it, which has none.
    private async Task<LoadoutBayClient> ConnectAsync(Job job, CancellationToken cancellationToken)
    {
        LoadoutBayClient bay;
        var host = job.Context.Setup.Host;
        try
        {
            bay = await connect(host, cancellationToken).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex)
        {
            job.Lost |= ex.Unreachable;
            throw;
        }

        if (IsOplRun(job.Kind) || job.Kind == FilesJobKind.StartBay)
        {
            // Each of these looks itself whether the PS2 is the one shown, in the words of what it does; a change that runs answers nothing else.
            return bay;
        }

        try
        {
            // By the one rule of every page's changes: a PS2 that can't be told from another isn't changed either.
            try
            {
                await ListedPs2.Of(host, job.Context.Setup.Info).CheckAsync(bay, host, cancellationToken).ConfigureAwait(false);
            }
            catch (OtherPs2Exception other)
            {
                job.NotAsShown = other.Told ? FilesTexts.AnotherPs2(other.Headline) : FilesTexts.MaybeAnotherPs2(other, host);
                job.Other = other;
                throw;
            }

            if (job is { UsesFolder: true, Shown.Folder: { } folder } && (!job.Looked || folder.Place.Slot is not null))
            {
                await SameAsync(job, folder, bay, cancellationToken).ConfigureAwait(false);
                job.Looked = true;
            }

            return bay;
        }
        catch
        {
            bay.Dispose();
            throw;
        }
    }

    // The stick has a mark; a card has none, so there the whole folder must be as it was listed.
    private static async Task SameAsync(Job job, FolderRead folder, LoadoutBayClient bay, CancellationToken cancellationToken)
    {
        try
        {
            if (job.IsAnotherCard)
            {
                throw PlaceWatch.AnotherCard();
            }

            await new PlaceWatch(bay, folder.Place, folder.Mark, [(folder.Place.PathOf(folder.Inner), folder.Browse.Entries.Count + folder.Browse.LeftOut)], cancellationToken)
                .SameAsync().ConfigureAwait(false);
            if (folder.Place.Slot is not null
                && !FolderStale.Same(folder, await FilesReader.ReadFolderAsync(bay, folder.Place, folder.Inner, cancellationToken).ConfigureAwait(false)))
            {
                throw PlaceWatch.AnotherCard();
            }
        }
        catch (LoadoutBayException ex) when (CopyToPcEnd.StopOf(ex) is CopyStop.Swapped or CopyStop.Gone)
        {
            job.NotAsShown = FilesTexts.NotPlanned(folder.Place, CopyToPcEnd.StopOf(ex), FilesTexts.FolderName(folder.Place, folder.Inner), ex.Message);
            throw;
        }
        catch (LoadoutBayException ex) when (CopyToPcEnd.StopOf(ex) == CopyStop.None)
        {
            // The folder doesn't list now: the job itself finds that, and says it in the words of what it does.
        }
    }

    private static bool OfFolder(FilesJobKind kind) =>
        kind is not (FilesJobKind.PutBack or FilesJobKind.Check or FilesJobKind.Leave or FilesJobKind.MakePartition or FilesJobKind.RemovePartition or FilesJobKind.Repair
            or FilesJobKind.ChooseOpl) && !IsOplRun(kind);

    private static bool IsOplRun(FilesJobKind kind) => kind is FilesJobKind.MoveOpl or FilesJobKind.SwitchOpl or FilesJobKind.FinishOpl or FilesJobKind.WatchOpl;

    // A job as it runs. Its connections are made on other threads than the window's, one after the other.
    private sealed class Job(FilesJobKind kind, FilesShown shown, CancellationTokenSource stop)
    {
        public FilesJobKind Kind { get; } = kind;

        public CancellationTokenSource Stop { get; } = stop;

        public CancellationToken Token { get; } = stop.Token;

        /// <summary>Loadout closes over a change of OPL's partition, which goes on in the PS2 (<see cref="FilesRunner.Leaves"/>).</summary>
        public CancellationTokenSource Left { get; } = new();

        /// <summary>What it is about.</summary>
        public FilesShown Shown { get; set; } = shown;

        public FilesContext Context => Shown.Context;

        /// <summary>The folder it is about: a drop's own, else the one shown.</summary>
        public FolderRead? Folder => Target ?? Shown.Folder;

        /// <summary>For a drop into another folder than the one shown: that folder, once it is read.</summary>
        public FolderRead? Target { get; set; }

        /// <summary>For a drop: the place it goes to.</summary>
        public Place? Goes { get; set; }

        /// <summary>For an add or a drop: what on this PC it copies.</summary>
        public IReadOnlyList<string> Sends { get; set; } = [];

        /// <summary>True for a drop on another place: what is shown is of no matter to it.</summary>
        public bool Elsewhere { get; set; }

        public IReadOnlyList<string> Names => Shown.Selected;

        /// <summary>True where the folder, read again, has more changes than Loadout's own.</summary>
        public bool IsAnotherCard { get; set; }

        /// <summary>False for one about something else than the folder shown. That a drop's own folder is as it was read the copy looks at itself.</summary>
        public bool UsesFolder => OfFolder(Kind) && !Elsewhere;

        /// <summary>The partition it removes, once that was asked for.</summary>
        public Place? Removes { get; set; }

        /// <summary>What a look at the hard disk's list found, where that is still so.</summary>
        public BayPartitionCheck? List { get; set; }

        /// <summary>True once its work is over, whatever is read again after it.</summary>
        public bool IsDone { get; set; }

        public FilesRunner Runner { get; set; } = null!;

        /// <summary>What it says of nothing done, from a copy's words.</summary>
        public Func<CardNews, CardNews> Worded { get; set; } = news => news;

        /// <summary>The paths on the PS2 its run may change.</summary>
        public IReadOnlyList<string> Paths { get; private set; } = [];

        /// <summary>True once its run, which logs its own end, was begun.</summary>
        public bool Logged { get; set; }

        /// <summary>True from a yes on, while what it does is that: false again as another question is looked into.</summary>
        public bool Begun { get; set; }

        /// <summary>True once its run began a step that changes something (<see cref="FilesRunner.Begins"/>).</summary>
        public bool Asked { get; set; }

        /// <summary>Its run begins, and may change what is at <paramref name="paths"/>.</summary>
        public void Runs(IReadOnlyList<string> paths) => (Paths, Logged, Begun, Rail) = (paths, true, true, null);

        /// <summary>Why the look before its question found nothing to ask about.</summary>
        public FilesResult? Refusal { get; set; }

        public CardNews? Last { get; set; }

        /// <summary>From the begin of its last step, which no Cancel stops, to its end: why closing waits. Its busy line comes to the window later.</summary>
        public string? NoStop { get; set; }

        public string? Rail { get; set; }

        /// <summary>True once the stick or card was found to be the one shown.</summary>
        public bool Looked { get; set; }

        /// <summary>That another PS2, stick or card answers than the tab shows; null while none did.</summary>
        public CardNews? NotAsShown { get; set; }

        /// <summary>That PS2, where it is one; also where it only may be.</summary>
        public OtherPs2Exception? Other { get; set; }

        /// <summary>True where Loadout Bay couldn't be reached.</summary>
        public bool Lost { get; set; }

        public TaskCompletionSource Over { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
