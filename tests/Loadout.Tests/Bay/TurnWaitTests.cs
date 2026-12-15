namespace Loadout.Bay;

/// <summary>
/// What a page shows while it waits for Loadout Bay's turn (the UX review's UX-043): Cancel on from the first moment, the line
/// only once the wait has lasted a second, and what was shown put back only over it.
/// </summary>
public sealed class TurnWaitTests
{
    private readonly ManualClock _clock = new();

    // What the page was told, in order: "waits Install", "says Install", "waits", "says" (null).
    private readonly List<string> _told = [];

    [Fact]
    public void AShortWaitSaysNothingButCancelIsOnFromTheFirstMoment()
    {
        var wait = Wait();

        wait.Report(BayUse.Install);
        Assert.Equal(["waits Install"], _told);
        _clock.Advance(TimeSpan.FromMilliseconds(999));
        wait.Report(null);

        // Its timer goes with it.
        Assert.Equal(0, _clock.Running);
        _clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(["waits Install", "waits"], _told);
    }

    [Fact]
    public void AWaitOfASecondSaysWhatHoldsTheTurnThenPutsBackWhatWasShown()
    {
        var wait = Wait();

        wait.Report(BayUse.Install);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["waits Install", "says Install"], _told);

        // Said once, until what holds the turn changes: then at once.
        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(2, _told.Count);
        wait.Report(BayUse.AutoBackup);
        wait.Report(null);
        Assert.Equal(["waits Install", "says Install", "waits AutoBackup", "says AutoBackup", "waits", "says"], _told);
        Assert.Equal(TimeSpan.FromSeconds(1), TurnWait.SaidAfter);
    }

    [Fact]
    public void TheSecondCountsFromTheWaitsStartWhateverHoldsTheTurnMeanwhile()
    {
        var wait = Wait();

        wait.Report(BayUse.Install);
        _clock.Advance(TimeSpan.FromMilliseconds(700));
        wait.Report(BayUse.Apps);
        _clock.Advance(TimeSpan.FromMilliseconds(300));

        // The one that holds it now.
        Assert.Equal(["waits Install", "waits Apps", "says Apps"], _told);
    }

    [Fact]
    public void EachWaitOfAJobHasItsOwnSecond()
    {
        // A card job waits once for each connection, through one TurnWait.
        var wait = Wait();
        wait.Report(BayUse.Install);
        _clock.Advance(TimeSpan.FromSeconds(1));
        wait.Report(null);
        _told.Clear();

        for (var connection = 0; connection < 3; connection++)
        {
            wait.Report(BayUse.AutoBackup);
            _clock.Advance(TimeSpan.FromMilliseconds(600));
            wait.Report(null);
        }

        Assert.DoesNotContain(_told, told => told.StartsWith("says", StringComparison.Ordinal));
        wait.Report(BayUse.AutoBackup);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("says AutoBackup", _told[^1]);
    }

    [Fact]
    public async Task ItTellsThePageOnItsOwnThreadInOrderAndServesTheRealTurn()
    {
        var page = new Queue<Action>();
        var wait = Wait(new QueuedContext(page));
        var turn = new BayTurn();
        var held = await turn.TakeAsync(BayUse.Install, CancellationToken.None);
        var taken = turn.TakeAsync(BayUse.Setup, wait, CancellationToken.None);
        _clock.Advance(TimeSpan.FromSeconds(1));
        held.Dispose();
        (await taken).Dispose();

        // Nothing is told but by the page's own queue.
        Assert.Empty(_told);
        while (page.TryDequeue(out var call))
        {
            call();
        }

        Assert.Equal(["waits Install", "says Install", "waits", "says"], _told);
    }

    [Fact]
    public void AWaitThatEndsNeverPutsBackTheLineOfAWaitThatIsOver()
    {
        // Installed Games: the check after Connect waits, Remove... is confirmed within its first second, and both lines are said.
        var page = new Page(_clock) { Status = "Connected" };
        var check = page.Wait();
        check.Report(BayUse.Install);
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        page.Status = "Removing Okami";
        var remove = page.Wait();
        remove.Report(BayUse.Install);
        _clock.Advance(TimeSpan.FromMilliseconds(500));
        Assert.Equal("Waiting for Install", page.Status);
        _clock.Advance(TimeSpan.FromMilliseconds(500));

        // The check gets its turn and ends, the removal waits on; then it gets its turn.
        check.Report(null);
        Assert.Equal("Waiting for Install", page.Status);
        remove.Report(BayUse.InstalledGames);
        Assert.Equal("Waiting for InstalledGames", page.Status);
        remove.Report(null);

        Assert.Equal("Removing Okami", page.Status);
    }

    [Fact]
    public void AWaitStoppedGivesBackTheLineOfTheOneThatStillWaitsAsItIsNow()
    {
        var page = new Page(_clock) { Status = "Connected" };
        var first = page.Wait();
        first.Report(BayUse.Install);
        _clock.Advance(TimeSpan.FromSeconds(1));
        var second = page.Wait();
        second.Report(BayUse.Install);
        _clock.Advance(TimeSpan.FromSeconds(1));

        // Something else holds the turn: the newest wait speaks, whichever is told first.
        second.Report(BayUse.Apps);
        first.Report(BayUse.AutoBackup);
        Assert.Equal("Waiting for Apps", page.Status);
        second.Report(null);
        Assert.Equal("Waiting for AutoBackup", page.Status);
        first.Report(BayUse.Artwork);
        Assert.Equal("Waiting for Artwork", page.Status);
        first.Report(null);
        Assert.Equal("Connected", page.Status);
    }

    [Fact]
    public void WhatThePageSaidSinceIsNeverReplacedAsAWaitEnds()
    {
        var page = new Page(_clock) { Status = "Connected" };
        var first = page.Wait();
        first.Report(BayUse.Install);
        _clock.Advance(TimeSpan.FromSeconds(1));

        // Over the first wait's line, then covered by the second's.
        page.Status = "Removing Okami";
        var second = page.Wait();
        second.Report(BayUse.Install);
        _clock.Advance(TimeSpan.FromSeconds(1));
        first.Report(null);
        second.Report(null);
        Assert.Equal("Removing Okami", page.Status);

        // Over the line of the only wait.
        first.Report(BayUse.Install);
        _clock.Advance(TimeSpan.FromSeconds(1));
        page.Status = "Cancelled";
        first.Report(null);
        Assert.Equal("Cancelled", page.Status);
    }

    [Fact]
    public void WhateverWaitsBeginAndEndNoLineIsLeftOnceNothingWaits()
    {
        var random = new Random(4);
        for (var round = 0; round < 400; round++)
        {
            var said = "said 0";
            var page = new Page(_clock) { Status = said };
            var waits = new List<TurnWait>();
            for (var step = 1; step < 30; step++)
            {
                switch (random.Next(5))
                {
                    case 0:
                        waits.Add(page.Wait());
                        waits[^1].Report(BayUse.Install);
                        break;
                    case 1 when waits.Count > 0:
                        var ends = waits[random.Next(waits.Count)];
                        waits.Remove(ends);
                        ends.Report(null);
                        break;
                    case 2 when waits.Count > 0:
                        waits[random.Next(waits.Count)].Report(random.Next(2) == 0 ? BayUse.Apps : BayUse.Artwork);
                        break;
                    case 3 when random.Next(3) == 0:
                        page.Status = said = "said " + step;
                        break;
                    default:
                        _clock.Advance(TimeSpan.FromMilliseconds(random.Next(1_200)));
                        break;
                }

                if (waits.Count == 0)
                {
                    Assert.Equal(said, page.Status);
                }
            }

            waits.ForEach(wait => wait.Report(null));
            Assert.Equal(said, page.Status);
        }
    }

    // Made on the thread of the page given, or of none, so it calls back at once.
    private TurnWait Wait(SynchronizationContext? page = null) =>
        Made(page, () => new TurnWait(holder => _told.Add(("waits " + holder).TrimEnd()), holder => _told.Add(("says " + holder).TrimEnd()), _clock));

    private static TurnWait Made(SynchronizationContext? page, Func<TurnWait> make)
    {
        var before = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(page);
            return make();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }

    // A page several of whose calls wait at once, as Installed Games wires them.
    private sealed class Page
    {
        private readonly ManualClock _clock;
        private readonly WaitLines<string> _lines;

        public Page(ManualClock clock)
        {
            _clock = clock;
            _lines = new WaitLines<string>(() => Status, status => Status = status);
        }

        public string Status { get; set; } = string.Empty;

        public TurnWait Wait()
        {
            var wait = new object();
            return Made(null, () => new TurnWait(
                holder =>
                {
                    if (holder is null)
                    {
                        _lines.Ended(wait);
                    }
                    else
                    {
                        _lines.Waits(wait);
                    }
                },
                holder =>
                {
                    if (holder is { } other)
                    {
                        _lines.Says(wait, "Waiting for " + other);
                    }
                },
                _clock));
        }
    }

    private sealed class QueuedContext(Queue<Action> calls) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => calls.Enqueue(() => d(state));
    }

    /// <summary>A clock the test moves, whose timers come due as it does.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private readonly List<ManualTimer> _timers = [];
        private TimeSpan _now;

        /// <summary>How many timers still wait to come due.</summary>
        public int Running => _timers.Count(timer => timer.Due is not null);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, () => callback(state));
            timer.Change(dueTime, period);
            _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            _now += by;
            foreach (var timer in _timers.Where(timer => timer.Due <= _now).ToList())
            {
                timer.Fire();
            }
        }

        private sealed class ManualTimer(ManualClock clock, Action callback) : ITimer
        {
            public TimeSpan? Due { get; private set; }

            public void Fire()
            {
                Due = null;
                callback();
            }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._now + dueTime;
                return true;
            }

            public void Dispose() => Due = null;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
