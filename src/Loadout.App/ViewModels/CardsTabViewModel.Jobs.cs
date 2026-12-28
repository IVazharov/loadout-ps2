using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>
/// The Memory cards tab's jobs: a job is the page's work (<see cref="SetupViewModel.BeginCardJob"/>), begun before
/// its question and ended once whatever it meets (Core's <see cref="CardJobLife"/>), so PS2 Setup is never
/// left busy and closing always finishes. Reading and selecting go on meanwhile, while the tab's other actions, the other
/// tabs' Save… and Connect are off, and an update waits. Its run is <see cref="CardJobRunner.RunAsync"/> on the thread pool
/// (so a save of the backups waiting out a Settings move never freezes the window, C17-10), its questions in the middle of a
/// job on the UI thread. Its busy lines are PS2 Setup's status and the rail's line, its target's detail in the list says how
/// far it is (M22), Cancel shows while it can stop it (never at a format or a card image's one write, but while that step's
/// connection still waits for Loadout Bay's turn, F5) with the tooltip of its kind (F10), and its news ends in the status.
/// Every connection a job's card makes takes Loadout Bay's turn right before it and gives it back as it closes
/// (<see cref="BayTurn.ConnectInTurnAsync"/>, C17-5), a page that uses Loadout Bay waited for with the status saying so.
/// After a job that ends with news, the cards it touched are read again (C17-1), the PS2's with the page's setup so their
/// facts are the rules', and this PC's, which shows M13 to M19's cards as they are now. Closing Loadout asks about a job that
/// writes a card in its own words (<see cref="Closing"/>, the design, F4).
/// </summary>
public sealed partial class CardsTabViewModel
{
    private CardJobRunner? _runner;

    // The PS2's cards read again after a job, which its news' links wait for.
    private CardsReadAgain? _ps2Again;
    private CardJob? _job;

    // The whole-card backups whose Put it back… was refused as it can't work, so it isn't offered again (Core's rule).
    private readonly PutBackOffers _putBackOffers = new();

    // The saves deleted since the cards listed were read.
    private readonly DeletedSaves _deleted = new();

    // News that isn't the running job's, until it ends (Show in folder's, a drag's).
    private readonly HeldNews _held = new();

    // The save list as the last job began, for the row the keyboard goes to after it.
    private SavesBeforeJob _savesBefore = SavesBeforeJob.None;

    // The drives whose cut writes are being put right now, as they were plugged in (C17-11).
    private readonly HashSet<string> _puttingRight = new(StringComparer.Ordinal);

    // The drives whose cards are put right as they are plugged in, by key, with their names as the tab says them.
    private readonly Dictionary<string, string> _puttingRightNames = new(StringComparer.Ordinal);

    /// <summary>
    /// The drive, as the tab names it ("USBSTICK (X:)"), whose cards are being put right as it is plugged in, writing a card's
    /// backup back maybe; null when none is: closing Loadout asks first and an update waits, as for a Connect's put-right.
    /// </summary>
    public string? PuttingRightOn => _puttingRightNames.Values.FirstOrDefault();

    /// <summary>A job ended, whatever its end: where the keyboard goes unless the user has put it elsewhere (Core's one rule, <see cref="KeyboardAfterJob"/>).</summary>
    public event EventHandler<KeyboardAfterJob>? JobEnded;

    /// <summary>
    /// The save the keyboard goes to after a job, selected with it (Core's <see cref="SavesBeforeJob"/>): after a
    /// delete the one after the last deleted, else the one before; else the save selected, or selected as the job began, else the
    /// first; null while the list shows none.
    /// </summary>
    internal SaveItem? SaveToTake() =>
        _savesBefore.RowNow(_selectedCard?.Key, ListedKeys(), [.. _shownSaves.Selected.Select(row => row.Key)]) is { } key ? _saveItems.GetValueOrDefault(key) : null;

    /// <summary>True while the tab's card job runs: its plan's read, its questions and its run.</summary>
    public bool JobRuns => _job is not null;

    /// <summary>True while the card job uses Loadout Bay: its source or target is the PS2's memory card or OPL's card there.</summary>
    public bool JobUsesBay => _job?.UsesBay == true;

    /// <summary>Cancel's tooltip while the card job runs: what stopping its kind of work does (F10).</summary>
    internal string JobCancelTip => CardTexts.CancelTipFor(_job?.Kind ?? CardCancelKind.Reading);

    /// <summary>
    /// True while the tab writes to <paramref name="drive"/>: a card job on a card of it, or the put-right of its cut writes
    /// as it was plugged in (C17-11); <see cref="MainViewModel"/>'s WritesTo counts it, so Eject and Prepare for PS2 are off.
    /// </summary>
    public bool WritesTo(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return _job?.Drives.Contains(drive.Key) == true || _job?.Writes.Any(place => RunningJobs.IsOn(place, drive.Root)) == true || _puttingRight.Contains(drive.Key);
    }

    /// <summary>
    /// What closing Loadout does about the card job: null while none runs; at a
    /// step no Cancel stops (a format, a card image's one write) once it has begun, the message to wait, OK only, the window
    /// staying open; while it writes a card, closing's question in the words of its kind (F4), whose yes stops it and waits for
    /// its end before the window closes; else (it reads a card, or changes only this PC) neither: it is stopped and waited for.
    /// </summary>
    public CardJobClosing? Closing() =>
        _job is not { } job ? null
        : job.Last?.NoStop is { } wait && !job.WaitingForTurn ? new CardJobClosing(null, wait)
        : new CardJobClosing(job.StopAsk, null);

    /// <summary>Stops the card job as its Cancel does, and ends once it has ended (the save being written removed again).</summary>
    public Task StopJobAsync()
    {
        if (_job is not { } job)
        {
            return Task.CompletedTask;
        }

        job.Stop.Cancel();
        return job.Ended.Task;
    }

    /// <summary>Why nothing may be written into a folder now, as its drive "is being prepared for the PS2"; null when it may.</summary>
    public Func<string, string?>? FolderHeld { get; set; }

    private CardsReadAgain Ps2Again => _ps2Again ??= new CardsReadAgain(ReadPs2NowAsync);

    private CardJobRunner Runner => _runner ??= new CardJobRunner(_services.Backups, _services.Jobs, _services.Log, TimeProvider.System)
    {
        TitleOf = _services.TitleOf,
        FolderShown = _services.FolderShown,
        Pcsx2Running = Pcsx2Cards.IsRunning,
        TookOff = (card, folders) => _job?.TookOff.Add((card, folders)),
    };

    // A job begins, as the page's work: none while the page runs something else, and none on the PS2's cards while Loadout Bay
    // installs, Installed Games reads or the Apps page uses it (M21; the status says why). One that can't be stopped (a delete
    // of backups, a way out) shows no Cancel.
    private CardJob? Begin(bool usesBay, string? key, bool cancels = true)
    {
        if (_job is not null || (usesBay && _setup.BayIsBusy()) || _setup.BeginCardJob() is not { } stop)
        {
            return null;
        }

        var job = new CardJob(stop) { UsesBay = usesBay, Key = key, Cancels = cancels };
        _savesBefore = new SavesBeforeJob(_selectedCard?.Key, ListedKeys(), [.. _shownSaves.Selected.Select(row => row.Key)], Deletes: false);
        // From here to the job's end no read of the PS2's cards that comes due is listed (CardsReadAgain).
        Ps2Again.JobBegins();
        job.Waiting = new TurnWait(holder => Waits(job, holder), holder => Waited(job, holder));
        _job = job;
        _setup.CardJobCanStop(cancels);
        _setup.CardJobKindChanged();

        // The card selected is the job's source or its card: a drive's is in use until the job ends.
        AddDrive(job, _selectedCard?.Key);
        _services.WritesChanged();
        return job;
    }

    // A job's body (its plan, its question and its run) run to its one end (Core's CardJobLife, F1): whatever it throws, the
    // job ends, with the news of what stopped it (a plan's read that found the card changed or taken out told as M13 or M14,
    // F2; anything nothing handled as the job's Error, logged); after any news, the cards it touched are read again, and
    // after any end those Copy to…'s plan found swapped or taken out (J4), and the PS2's where a read of them came due meanwhile.
    // A job that follows the news' Put it back or Put them back keeps that link when it ends before it wrote anything (N5 to N7).
    private async Task LiveAsync(CardJob job, CardWork work, int of, CardTarget? card, Func<Task<CardNews?>> body, CardNewsLink? follows = null)
    {
        // The read begins in the same step as the news shows, so a click on its link always finds it to wait for (CardsReadAgain).
        var again = Task.CompletedTask;
        await CardJobLife.RunAsync(body, new CardJobFrame(work, of, job.Token) { Card = card, Follows = follows, Note = Note }, Unexpected, told =>
        {
            Ps2Again.JobEnded();
            End(job, told);
            if ((told is not null && !job.OnlyWaits) || job.ReadAgain)
            {
                again = ReadAgainAsync(job);
            }

            if (_shown && !_disposed)
            {
                again = Task.WhenAll(again, ReadPs2AgainAsync(Ps2Again.ShownAsync));
            }
        });
        await again;
    }

    // The job's run of kind, writing the card writes (null for one that only reads a card or changes this PC), on the thread
    // pool; its busy lines on the UI thread, its questions there too. The runner logs its news.
    private async Task<CardNews?> RunAsync(CardJob job, CardChoice choice, CardCancelKind kind, CardTarget? writes)
    {
        // Before anything is written: a backup made on a drive being erased is no backup, and the job may delete the save after it. By where
        // it writes, as the drive may be in no list then.
        var places = CardWrites.Of(choice, _services.SavesFolder());
        if (places.Select(place => FolderHeld?.Invoke(place)).FirstOrDefault(why => why is not null) is { } held)
        {
            return CardTexts.NothingChangedDriveBusy(held);
        }

        job.Writes = places;
        _services.WritesChanged();
        job.Kind = kind;
        _setup.CardJobKindChanged();
        var context = SynchronizationContext.Current;
        var progress = Progress(job);

        // The tab's own reads of this PC's cards, and a drag let go, may still have a card's file open, which the run may have to write: it
        // would say that the card changed. Nothing is changed yet, so Cancel shows for the wait, also for a job that takes none once it runs.
        job.WritesCard = CardWrites.CardHere(writes?.Card);
        var reads = job.WritesCard is null ? _dragReads : Task.WhenAll(StopReadsAsync(job), _dragReads);
        if (!reads.IsCompleted)
        {
            _setup.CardJobCanStop(true);
            try
            {
                await reads.WaitAsync(job.Token);
            }
            finally
            {
                _setup.CardJobCanStop(job.Cancels && job.Last?.NoStop is null);
            }
        }

        // Closing Loadout asks from here on alone: while the job waited for a drag's read, no write had begun.
        job.StopAsk = writes is null ? null : CardTexts.StopQuestion(writes.Card.Source.SentenceName, kind);
        var news = await Task.Run(() => Runner.RunAsync(choice, question => OnUi(context, () => AskDuring(job, question)), progress, job.Token));
        job.Logged = true;

        // A save it put on the card shown is never hidden by the filter box: the result is seen; nor as one deleted before.
        _shownSaves.Written(job.Key, ShownSaves.WrittenBy(choice));
        _deleted.PutOn(job.Key is { } key ? _itemsByKey.GetValueOrDefault(key)?.Read : null, ShownSaves.WrittenBy(choice));
        return news;
    }

    // A question in the middle of a job (Format's "Format anyway", Delete's "for good"), its option or null for Cancel: 0 for
    // Confirm, 1 for a third button.
    private int? AskDuring(CardJob job, CardQuestion question)
    {
        _setup.CardJobAsks();
        int? chosen;
        if (question.Alternate is not null)
        {
            chosen = _setup.Answer(CardQuestions.ToQuestion(question)) is { } answer ? (answer.Alternate ? 1 : 0) : null;
        }
        else
        {
            chosen = _setup.Confirm(CardQuestions.ToQuestion(question)) ? 0 : null;
        }

        if (ReferenceEquals(_job, job) && job.Last is { } last)
        {
            _setup.Show(this, PageStatus.Of(last));
        }

        return chosen;
    }

    // News that isn't a job's, in the page's status. While the page runs something, a card job or another tab's save, it waits
    // for its end and is only logged now: that one's line, which may say to leave the card in the PS2, stays (Core's HeldNews).
    private void Tell(CardNews news)
    {
        if (_held.Tell(news, runs: !_setup.IsIdle, there: _setup.CardNewsThere) is { } now)
        {
            _setup.Show(this, PageStatus.Of(now));
        }
        else
        {
            _services.Log.Add(PageStatus.Of(news).LogLine);
        }
    }

    // What the page ran ended, a read, another tab's save or a card job that had no news (one with news has what was held follow
    // it, End): the news held shows, but only once the page has told how that went, as this runs inside its end; and by the
    // page's rule, never over a failure told meanwhile, such as that Loadout Bay couldn't be reached. News told since the first
    // of it was held has its moment first, as a job's own news does (J5).
    private void ShowHeld()
    {
        if (!_held.Any || !_setup.IsIdle)
        {
            return;
        }

        if (SynchronizationContext.Current is { } ui)
        {
            ui.Post(_ => Show(), null);
        }
        else
        {
            Show();
        }

        void Show()
        {
            // Something else began right after it: the news waits for that one's end too.
            if (_disposed || !_setup.IsIdle)
            {
                return;
            }

            // Older news gives way at once to the first held; the rest, or all of it after newer news, follow on their own.
            var there = _setup.CardNewsThere;
            if (!_held.ComesAfter(there))
            {
                _held.Follow(there);
                if (_held.Next(there) is { } held)
                {
                    _setup.ShowHeldNews(held);
                }
            }

            FollowHeld();
        }
    }

    // What is still held follows the tab's news there is now on its own, as the next news with its own kind, once that had its
    // moment; or stays in Logs only when newer news takes that one's place first.
    private void FollowHeld()
    {
        if (_disposed || !_held.Any)
        {
            return;
        }

        _held.Follow(_setup.CardNewsThere);
        _setup.AfterCardNews(HeldNews.Moment, () =>
        {
            if (!_disposed && _held.Next(_setup.CardNewsThere) is { } next)
            {
                _setup.ShowHeldNews(next);
                FollowHeld();
            }
        });
    }

    // The job ended: its news as it is (logged here unless the runner logged it), what was held for its end following it on its
    // own (ShowHeld shows that where it has none), the page idle again, closing free to finish, and its line in the list gone; a
    // read of this PC the automatic backup asked for meanwhile runs now (H3).
    private void End(CardJob job, CardNews? news)
    {
        if (!ReferenceEquals(_job, job))
        {
            return;
        }

        _services.Activity(null);
        if (news is not null)
        {
            // News of its own, whose figure of OPL's free room, if any, is as it is now (TellRoomChanged).
            _roomChanged = false;
            _putBackOffers.Told(news);
            _setup.Show(this, PageStatus.Of(news), log: !job.Logged);
            FollowHeld();
        }

        _job = null;
        _setup.EndCardJob();
        job.Stop.Dispose();
        _services.WritesChanged();
        job.Ended.TrySetResult();

        // A card Delete this card… found or left gone goes from the list at once, before the PS2's cards are read again, and the
        // next one is selected, with the keyboard on it.
        var gone = false;
        if (news?.OplCard is { } changed)
        {
            _services.OplCardChanged(changed);
            TakeInstalledGames();
            gone = changed.Bytes is null && _oplCards.RemoveAll(card => card.Name == changed.Card) > 0;

            // A card put back is listed at once too, by its name and size, and selected; what it holds is read after.
            if (changed.Bytes is { } size && !_oplCards.Exists(card => card.Name == changed.Card))
            {
                _oplCards.Add(new OplCardShown(changed.Card, size, null));
            }
        }

        // The saves it deleted leave the list with it: Delete… is on again from here, and the card is read again only after.
        foreach (var (card, folders) in job.TookOff)
        {
            _deleted.Took(_itemsByKey.Values.FirstOrDefault(item => item.Kind != CardItemKind.WholeCard && item.Card?.Source.Is(card) == true)?.Read, folders);
        }

        Rebuild();
        JobEnded?.Invoke(this, KeyboardAfterJob.Of(job.ToItsCard, news is not null, gone));

        if (_pcOwed && !_disposed)
        {
            _pcOwed = false;
            _ = ReadThisPcAsync();
        }
    }

    // The cards a job touched read again: this PC's, and the PS2's with the page's setup (C17-1), after the job, so a page
    // waiting for Loadout Bay's turn never keeps the tab busy; their ways out are looked for again. A card of the PS2 Copy to…'s
    // plan found swapped or taken out is read again too, whatever the job used (J4).
    private Task ReadAgainAsync(CardJob job)
    {
        _waysOut.Clear();
        if (job.UsesBay)
        {
            _setup.CardsTouched();
        }

        _ = ReadThisPcAsync();
        return job.UsesBay || job.ReadPs2Again ? ReadPs2AgainAsync(Ps2Again.ReadAsync) : Task.CompletedTask;
    }

    // The PS2's cards read again after a change. A read that fails is only logged: the job's news stays, and a link of it reads
    // them once more (CardsReadAgain).
    private async Task ReadPs2AgainAsync(Func<Task> read)
    {
        try
        {
            await read();
        }
        catch (LoadoutBayException ex)
        {
            _services.Log.Add("Loadout couldn't read the PS2's memory cards again after the change: " + ex.LogText + " Connect again reads them.");
        }
    }

    // The PS2's cards read with the page's setup, in a turn of their own, unless the page shows no read or a read of its own
    // came meanwhile; gives what lists them, null for nothing. Throws when they can't be read.
    private async Task<Action?> ReadPs2NowAsync()
    {
        if (_ps2 != Ps2Shown.Read || Listed is not { } ps2 || _snapshot is not { } snapshot)
        {
            return null;
        }

        Ps2CardsRead cards;
        // A read, not a job: a job that waits for it says so.
        using (var bay = await _services.Turn.ConnectInTurnAsync(BayUse.CardContents, null, ct => Connect(ps2, ct), CancellationToken.None))
        {
            cards = await Ps2CardReader.ReadAsync(bay, snapshot.Info, snapshot, CancellationToken.None);
        }

        return !_disposed && _ps2 == Ps2Shown.Read && ReferenceEquals(_snapshot, snapshot) ? () => List(snapshot, cards) : null;
    }

    // A busy line of the job: PS2 Setup's status, the rail's line, Cancel while it can stop (F5: also while a step no Cancel
    // stops still waits for its connection), and its card's detail (M22).
    private void Progressed(CardJob job, CardNews news)
    {
        if (!ReferenceEquals(_job, job))
        {
            return;
        }

        job.Last = news;
        _setup.Show(this, PageStatus.Of(news));
        _services.Activity(news);
        _setup.CardJobCanStop(job.Cancels && (news.NoStop is null || job.WaitingForTurn));
        if (job.Key is not null && news.RailLine is not null)
        {
            Rebuild();
        }
    }

    // The job waits for Loadout Bay's turn: Cancel shows at once, as nothing is sent yet (F5), and is as it was once the job has
    // the turn.
    private void Waits(CardJob job, BayUse? holder)
    {
        if (ReferenceEquals(_job, job))
        {
            job.WaitingForTurn = holder is not null;
            _setup.CardJobCanStop(job.Cancels && (holder is not null || job.Last?.NoStop is null));
        }
    }

    // Once the wait has lasted about a second (TurnWait), the status says for what; then the job's busy line comes back.
    private void Waited(CardJob job, BayUse? holder)
    {
        if (!ReferenceEquals(_job, job))
        {
            return;
        }

        if ((holder is { } other ? PageStatus.WaitingFor(other, BayUse.CardJob) : job.Last is { } last ? PageStatus.Of(last) : null) is { } shown)
        {
            _setup.Show(this, shown);
        }
    }

    private Progress<CardNews> Progress(CardJob job) => new(news => Progressed(job, news));

    // The keys of the rows the save list shows, in its order: its saves, then those locked, as its groups go (SaveListPanel).
    private List<string> ListedKeys() => [.. Saves.OrderBy(item => item.Group, StringComparer.Ordinal).Select(item => item.Key)];

    // A connection of a card job's card: in its own turn (C17-5), waited for with the status saying so, and while it waits,
    // the job's Cancel stops the wait, even for a step that takes none once it has begun (F5).
    private async Task<LoadoutBayClient> ConnectInTurnAsync(ListedPs2 ps2, CancellationToken ct)
    {
        if (_job is not { } job)
        {
            return await _services.Turn.ConnectInTurnAsync(BayUse.CardJob, null, token => Connect(ps2, token), ct);
        }

        using var either = CancellationTokenSource.CreateLinkedTokenSource(ct, job.Token);
        return await _services.Turn.ConnectInTurnAsync(BayUse.CardJob, job.Waiting, token => Connect(ps2, token), either.Token);
    }

    // A question asked on the UI thread from the job's thread.
    private static Task<int?> OnUi(SynchronizationContext? context, Func<int?> ask)
    {
        if (context is null)
        {
            return Task.FromResult(ask());
        }

        var done = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
        context.Post(
            _ =>
            {
                try
                {
                    done.SetResult(ask());
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    done.SetException(ex);
                }
            },
            null);
        return done.Task;
    }

    // A failure whose own words a job's news leaves out.
    private void Note(Exception ex) => _services.Log.Add("The PS2's cards couldn't be read: " + LoadoutBayException.LogTextOf(ex));

    // An error nothing else handled in work nobody waits for is logged.
    private async Task SafelyAsync(Task work)
    {
        try
        {
            await work;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unexpected(ex);
        }
    }

    // The drive of a drive's card a job writes, by the card's item.
    private void AddDrive(CardJob job, string? key)
    {
        if (key is not null && DriveOf(key) is { } drive && job.Drives.Add(drive.Key))
        {
            _services.WritesChanged();
        }
    }

    // A card job of the tab: its Cancel and its token, what it is doing (its kind, closing's question while it writes a card),
    // whether Cancel may stop it at all, the list item that says how far it is (M22), the drives it writes, whether it uses
    // Loadout Bay, its wait for Loadout Bay's turn and whether it waits now, its last busy line, whether the runner logged its
    // news, and its end.
    private sealed class CardJob(CancellationTokenSource stop)
    {
        public CancellationTokenSource Stop { get; } = stop;

        public CancellationToken Token { get; } = stop.Token;

        public CardCancelKind Kind { get; set; } = CardCancelKind.Reading;

        public CardQuestion? StopAsk { get; set; }

        public bool Cancels { get; init; } = true;

        public string? Key { get; set; }

        public HashSet<string> Drives { get; } = new(StringComparer.Ordinal);

        // Once it runs, the files and folders of this PC it writes, wherever they are.
        public IReadOnlyList<string> Writes { get; set; } = [];

        // The card on this PC it writes then, which nothing of the tab reads until its end; null for none.
        public string? WritesCard { get; set; }

        public bool UsesBay { get; set; }

        // Delete this card… and Put it back, whose keyboard goes to the card's row at its end (KeyboardAfterJob).
        public bool ToItsCard { get; set; }

        // A press's wait for the read after the last job (AfterTheReadAsync), which changes nothing: its news reads nothing again.
        public bool OnlyWaits { get; set; }

        // The cards are read again whatever the job's end: Copy to…'s plan found a card swapped or taken out (J4), one of the PS2's among
        // them, or the read of the drives' cards was stopped for the job.
        public bool ReadAgain { get; set; }

        public bool ReadPs2Again { get; set; }

        public IProgress<BayUse?>? Waiting { get; set; }

        public bool WaitingForTurn { get; set; }

        public CardNews? Last { get; set; }

        // The saves it took off a card, as its run tells them.
        public List<(CardSource Card, IReadOnlyList<string> Folders)> TookOff { get; } = [];

        public bool Logged { get; set; }

        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

/// <summary>
/// What closing Loadout does about the Memory cards tab's card job: the question before it is stopped (<see cref="Ask"/>), or
/// the message to wait, OK only (<see cref="Wait"/>); neither for a job stopped without asking.
/// </summary>
public sealed record CardJobClosing(CardQuestion? Ask, string? Wait);
