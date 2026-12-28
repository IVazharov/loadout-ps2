using System.IO;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Files;

namespace Loadout.App;

/// <summary>
/// The Files tab's jobs as PS2 Setup shows them. What a job does, and what is read again after it, is Core's (<see cref="FilesJobs"/>); this
/// is the page it runs on: its busy lines in the status, on the rail and the taskbar, Cancel, its questions through the one dialog, and its
/// news with their links, which stay until the tab's next action or a Connect. While a job runs, but not while a question waits, Windows is
/// kept awake.
/// </summary>
public sealed partial class FilesTabViewModel : IFilesPage
{
    private readonly FilesJobs _jobs;

    // The last busy line, shown again once a question is answered with yes; and the folder a copy goes to.
    private CardNews? _line;
    private string? _copiesTo;

    // The address of the PS2 whose change of OPL's partition is shown to its end, or on which a new Loadout Bay starts, of which the page may have no read.
    private string? _watched;

    // The way back to the page a message about missing room led from: of the job that runs or ran last, and of the one just pressed.
    private OplTrip? _trip;
    private OplTrip? _next;

    // While a job that ended isn't over yet: the page is idle by then, but no other job can begin.
    private bool _ends;

    // Whether the page read the PS2 again after the job that runs, and the end of the last one where it couldn't, until the tab's own read answers: what was
    // lost with the connection then.
    private bool _setupRead;
    private FilesResult? _ended;

    /// <summary>A job ended: the keyboard goes to a row of the list, unless a person has put it elsewhere (Core's <see cref="KeyboardAfterJob"/>).</summary>
    public event EventHandler<KeyboardAfterJob>? JobEnded;

    /// <summary>True while a job of the tab runs, its questions included.</summary>
    public bool JobRuns => _jobs.Runs is not null;

    /// <summary>What closing Loadout would stop, beside other work; null while no job runs.</summary>
    public string? Closing => _jobs.Closing;

    /// <summary>The same where nothing else runs: closing's own question, by the step the job is at.</summary>
    public Loadout.Core.ClosingWords? ClosingAlone => _jobs.ClosingAlone;

    /// <summary>Why Loadout can't close now; null while closing may stop the job.</summary>
    public string? ClosingWaits => _jobs.ClosingWaits;

    /// <summary>Closing's questions come up: a delete takes no new item, and no name nor anything of the hard disk's partitions changes, until <see cref="GoOn"/>.</summary>
    public void Hold() => _jobs.Hold();

    /// <summary>Loadout stays open.</summary>
    public void GoOn() => _jobs.GoOn();

    /// <summary>Cancel's tooltip while a job runs.</summary>
    internal string JobCancelTip => _jobs.CancelTip;

    /// <summary>What Remove… on the Apps page deletes with, <paramref name="connect"/> connecting only to the PS2 of that page's list.</summary>
    internal FilesRunner RunnerForApps(Func<CancellationToken, Task<Loadout.Bay.LoadoutBayClient>> connect) => _jobs.RunnerFor(Loadout.Bay.BayUse.Apps, connect);

    /// <summary>Loadout closes: stops the job as its Cancel does, or leaves a change of OPL's partition to the PS2, and ends once it has ended.</summary>
    public Task StopJobAsync() => _jobs.StopAsync();

    /// <summary>
    /// The page goes, and nobody waits for the job: a change of OPL's partition the PS2 goes on with is left to it. False for any other job, whose
    /// token is then cancelled; that one's Cancel would take OPL's new partition away.
    /// </summary>
    internal bool LeaveJob() => _jobs.Leave();

    /// <summary>True while a job may write on this PC's drive at <paramref name="root"/>: the folder copied to, or that of the files backups, is on it.</summary>
    public bool WritesTo(string root) =>
        JobRuns && new[] { _copiesTo, _services.FilesFolder() }.Any(folder => folder is { Length: > 0 } && RunningJobs.IsOn(folder, root));

    /// <summary>True while a job copies one of these files from this PC, by itself or with a folder it is in: it opens each at its turn, by the name it had.</summary>
    public bool Sends(IReadOnlyCollection<string> files) =>
        _jobs.Sends.Any(sent => files.Any(file => (Path.GetFullPath(file) + "\\").StartsWith(Path.GetFullPath(sent).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Why nothing may be written into a folder now, as its drive "is being prepared for the PS2"; null when it may.</summary>
    public Func<string, string?>? FolderHeld { get; set; }

    CancellationTokenSource? IFilesPage.Begin()
    {
        (_line, _copiesTo) = (null, null);
        (_setupRead, _ended) = (false, null);
        (_trip, var trip) = (null, _next);

        // A job deletes and replaces on the strength of its copies on this PC: none begins while those would go with their drive. Copy to this PC
        // does neither, and asks about the folder it goes to (FolderToCopyTo).
        if (_setup.IsIdle && _jobs.Runs != FilesJobKind.CopyToPc && FolderHeld?.Invoke(_services.FilesFolder()) is { } held)
        {
            Say(FilesTexts.CopiesDriveBusy(held));
            return null;
        }

        // While a game installs, Installed Games reads or the Apps page works, the status says so, as for every tab's Save.
        if (!_setup.IsIdle || _setup.BayIsBusy() || _setup.BeginFilesJob() is not { } stop)
        {
            return null;
        }

        PcAwake.Keep();
        _trip = trip;
        return stop;
    }

    void IFilesPage.Shows(CardNews line, bool canStop)
    {
        _line = line;
        _setup.Show(this, PageStatus.Of(line));
        _setup.CardJobCanStop(canStop);
        _setup.CardJobKindChanged();
        _services.Activity(line);
    }

    FileAnswer? IFilesPage.Ask(FileQuestion question)
    {
        PcAwake.LetGo();
        _services.Activity(null);
        _setup.CardJobAsks();
        var answer = _setup.Answer(FileQuestions.ToQuestion(question)) is { } given ? FileQuestions.ToAnswer(given) : null;
        PcAwake.Keep();
        if (answer is not null && _line is { } line)
        {
            _setup.Show(this, PageStatus.Of(line with { Percent = null }));
            _services.Activity(line);
        }

        return answer;
    }

    UnsavedSetup IFilesPage.Unsaved => _setup.Unsaved;

    async Task<bool> IFilesPage.ReadSetupAsync() => _setupRead = await _setup.ReadAfterFilesAsync(
        _line?.Headline ?? "Reading the PS2's setup", _jobs.Runs is FilesJobKind.WatchOpl or FilesJobKind.StartBay ? _watched : null,
        changesOpl: _jobs.Runs is FilesJobKind.MoveOpl or FilesJobKind.SwitchOpl or FilesJobKind.FinishOpl or FilesJobKind.WatchOpl or FilesJobKind.ChooseOpl);

    void IFilesPage.CardsChanged() => _setup.MemoryCards.PutRightDone();

    void IFilesPage.AppsChanged() => _setup.AppsTouched();

    void IFilesPage.DiskChanged(Loadout.Bay.ListedPs2 ps2) => _setup.DiskTouched(ps2);

    void IFilesPage.Ended(FilesResult? result, bool logged)
    {
        PcAwake.LetGo();
        var trip = _trip;
        _ends = true;
        _ended = _setupRead ? null : result;
        try
        {
            _services.Activity(null);
            if (result is { BayRuns: true })
            {
                // The question comes once this is over: the page's read, of just now, is by the Loadout Bay that runs from memory.
                _asked = trip is null ? null : (() => AskSize(trip), true, trip);
            }

            if (result is not null)
            {
                // What the tab had to say meanwhile, such as of the hard disk's list, is on its row; the job's own news are what was asked for.
                if (_held is { } held)
                {
                    _log.Add(PageStatus.Of(held).LogLine);
                    _held = null;
                }

                _setup.Show(trip?.ShownOn ?? this, result.BayRuns ? PageStatus.Of(result) : StatusOf(result, trip), log: !logged);
            }
        }
        finally
        {
            // Whatever that meets: the page would stay busy for good.
            _setup.EndFilesJob();
            JobEnded?.Invoke(this, KeyboardAfterJob.AfterFilesJob);
            if (result is null)
            {
                // Cancel, before anything changed.
                trip?.GoBack?.Invoke();
            }
        }
    }

    // A job's news: with the way to a bigger OPL partition where it had no room there, or back to the page a message about that led from.
    private PageStatus StatusOf(FilesResult result, OplTrip? trip)
    {
        var status = PageStatus.Of(result);
        return trip is not null ? result.OtherPs2 ? status : status.WithBack(trip)
            : result.Full is { Kind: PlaceKind.Partition } full && status.Link.Length == 0 && full.Name == _setup.Snapshot?.Info.OplPartition ? status.WithWay(_setup.Bigger(result.Wanted))
            : status;
    }

    void IFilesPage.Install(IReadOnlyList<string> games) => _services.Install(games);

    /// <summary>
    /// A link of a job's news: "Put it back" or "Put them back", the copies on this PC in File Explorer, or what comes next of a change of OPL's
    /// partition ("Try again…", "Choose another size…", "Finish", "Switch OPL back to +OPL…").
    /// </summary>
    internal void FollowNews(FilesResult result, bool second)
    {
        if (result.NextLabel is not null && !second)
        {
            // Of the way they are on still: its result leads back too.
            var trip = _trip;
            AskOfOpl(
                () => result switch
                {
                    { Next: OplNext.Finish } => _jobs.FinishOplAsync(),
                    { Next: OplNext.None or OplNext.TryAgain, SwitchTo: { } to } => _jobs.SwitchOplAsync(to),
                    _ => _jobs.ChangeOplSizeAsync(trip?.Way.Wanted ?? 0, trip?.FromMessage == true, result.SizeAsked),
                },
                trip);
        }
        else if (result.Restore is not null && !second)
        {
            Press(_jobs.PutBackAsync(result));
        }
        else if (result.ShowOnPc is { } path)
        {
            Press(ShowOnPcAsync(path));
        }
    }

    private async Task ShowOnPcAsync(string path)
    {
        if (!await ShellFolder.ShowAsync(path))
        {
            Say(FilesTexts.NotOnPcAnyMore(path));
        }
    }

    /// <summary>"Start them from +OPL2" on the Start-up menu tab, <paramref name="tab"/>, which shows how it goes: what a change of OPL's partition left to do.</summary>
    internal void FinishOpl(ISetupTab tab) => Press(new OplTrip(new OplWay(0, null), string.Empty, null) { ShownOn = tab }, () => _jobs.FinishOplAsync());

    // A job of the way trip, which it takes with it as it begins. Where it can't begin, the status says why, with the way back.
    private void Press(OplTrip? trip, Func<Task> job)
    {
        _next = trip;
        var runs = job();
        _next = null;
        var begins = _trip is not null;
        Press(runs);
        if (trip is not null && !begins)
        {
            _setup.OfferBack(trip);
        }
    }

    // A job nobody waits for: what it doesn't handle is logged.
    private async void Press(Task job)
    {
        try
        {
            await job;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }

        // Only now can another one begin.
        _ends = false;
        DoAsked();
    }

    private void Unexpected(Exception ex)
    {
        ErrorLog.Write("Files", ex);
        _log.Add("Unexpected error: " + ex.Message + " Details are in " + ErrorLog.FileName + ".");
    }
}
