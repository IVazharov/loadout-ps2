using System.Runtime.ExceptionServices;

namespace Loadout.Bay;

/// <summary>What holds Loadout Bay's turn: a page of the App, a job of the Memory cards or Files tab, or the automatic backup.</summary>
public enum BayUse
{
    Install,
    InstalledGames,
    Apps,
    Artwork,
    Setup,
    CardJob,
    PutRight,
    AutoBackup,
    CardContents,

    /// <summary>A read of PS2 Setup's Files tab.</summary>
    Files,

    /// <summary>A job of PS2 Setup's Files tab.</summary>
    FilesJob,

    /// <summary>The look, after a Connect, for changes of the Files tab that were cut short (<see cref="Loadout.Files.FilesPutRights"/>): in the background.</summary>
    FilesLook,

    /// <summary>
    /// A change of OPL's partition (<see cref="Loadout.Files.FilesRunner.MoveOplAsync"/> and its kin), from its look at the PS2 to the last
    /// start-up menu it changes: a page of its own, as it can be started from several.
    /// </summary>
    OplMove,

    /// <summary>The removal of the partition OPL left (<see cref="Loadout.Files.FilesRunner.RemoveOldOplAsync"/>), from its look to its end.</summary>
    OplRemoval,

    /// <summary>The look, after a Connect, at the last change of OPL's partition (<see cref="Loadout.Files.OplMoveLook"/>): in the background.</summary>
    OplLook,
}

/// <summary>
/// Loadout Bay serves one connection at a time, so the App has one owner of it: every call that connects takes this turn
/// right before its connection, or around a Core call that connects by itself, and gives it back right after. Never across a
/// question (a page lets go before it asks and takes it again after), and never around another page's command, as it isn't
/// re-entrant: the other page takes it itself.
/// <para>
/// <see cref="TakeAsync(BayUse, CancellationToken)"/> is for the pages' reads, installs, saves and card jobs: first come,
/// first served. <see cref="TakeInBackgroundAsync"/> is for work nobody waits for (the automatic backup, the Memory cards
/// tab's read of what the cards hold, the look for the Files tab's changes cut short, the Files tab's read of each place's free
/// room): it waits until nothing holds the turn or
/// asks for it, and gives way as soon as another asks (<see cref="BayBackgroundTurn.Wanted"/>). Among the background, that look goes
/// first, as it is short, then the Files tab's rooms, which a person sees come, then the automatic backup: the ask of the one above makes the other give way, never the reverse, and it is
/// served before one that waits.
/// </para>
/// </summary>
public sealed class BayTurn
{
    /// <summary>A page's busy headline while it waits for its turn; <see cref="UsingIt"/> says for what.</summary>
    public const string Waiting = "Waiting for Loadout Bay";

    /// <summary>Why nothing happened, when a page's Cancel stopped its wait, where the page has no words of its own for it.</summary>
    public const string Cancelled = "Cancelled while waiting for Loadout Bay.";

    private readonly Lock _gate = new();

    // Those waiting, in the order they asked: the pages' first, then the background's, which are served after them.
    private readonly List<Waiter> _asked = [];
    private readonly List<Waiter> _background = [];

    // The Hold or BayBackgroundTurn that has the turn, and its use; nobody waits while it is null. _changes counts the
    // turn's changes, so a waiter on another thread never hears an older holder after a newer one.
    private object? _held;
    private BayUse? _holder;
    private long _changes;

    /// <summary>
    /// Raised after <see cref="Holder"/> changed: taken, handed on to the next that asked, or let go. It is raised on the
    /// thread that took or let go of it, so a subscriber that touches the UI marshals to the UI thread itself; and a
    /// subscriber must not throw. The turn is consistent whatever it does: one that throws as the turn is taken gives it
    /// back, and its exception reaches the asker.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>For tests: runs on the asking thread once a waiter is queued, before it hears what holds the turn.</summary>
    internal Action? Queued { get; set; }

    /// <summary>What holds the turn now; null while nothing does.</summary>
    public BayUse? Holder
    {
        get
        {
            lock (_gate)
            {
                return _holder;
            }
        }
    }

    /// <summary>
    /// The use first in line among the pages waiting for the turn (not the background's); null while none waits. A background
    /// holder that gave way names it so.
    /// </summary>
    public BayUse? Asking
    {
        get
        {
            lock (_gate)
            {
                return _asked.Count > 0 ? _asked[0].Use : null;
            }
        }
    }

    /// <summary>A waiting page's detail line: "Installed Games is using it.".</summary>
    public static string UsingIt(BayUse holder) => holder switch
    {
        BayUse.Install => "An install is using it.",
        BayUse.InstalledGames => "Installed Games is using it.",
        BayUse.Apps => "The Apps page is using it.",
        BayUse.Artwork => "Artwork is using it.",
        BayUse.Setup => "PS2 Setup is using it.",
        BayUse.CardJob or BayUse.CardContents => "The Memory cards tab is using it.",
        BayUse.Files or BayUse.FilesJob => "The Files tab is using it.",
        BayUse.PutRight => "Loadout is checking a card after a change that didn't finish.",
        BayUse.FilesLook => "Loadout is checking files after a change that didn't finish.",
        BayUse.OplMove => "Loadout is changing OPL's partition.",
        BayUse.OplRemoval => "Loadout is removing OPL's old partition.",
        BayUse.OplLook => "Loadout is looking at the last change of OPL's partition.",
        BayUse.AutoBackup => "The automatic backup of the PS2's saves is using it, and stops after the save it is copying.",
        _ => throw new ArgumentOutOfRangeException(nameof(holder)),
    };

    /// <summary>
    /// The detail line of a page waiting as <paramref name="waiting"/>: "The job before it is using it." when the holder is
    /// the same page's job (PS2 Setup's tabs and its card jobs are one page), else
    /// <see cref="UsingIt(BayUse)"/>; a put-right, which is no job, always says what it does, and the Memory cards
    /// tab's read of the PS2's cards says it is that read to PS2 Setup (<see cref="ReadingCards"/>).
    /// </summary>
    public static string UsingIt(BayUse holder, BayUse waiting) =>
        holder == BayUse.CardContents && PageOf(waiting) == BayUse.Setup ? ReadingCards
        : holder != BayUse.PutRight && PageOf(holder) == PageOf(waiting) ? "The job before it is using it." : UsingIt(holder);

    /// <summary>
    /// What a job of PS2 Setup waits for behind the Memory cards tab's own read of the PS2's cards, after a job or of what they hold:
    /// that read, never a job the user didn't begin.
    /// </summary>
    public const string ReadingCards = "Loadout is still reading the PS2's cards.";

    // The page a use is of: PS2 Setup's are one.
    private static BayUse PageOf(BayUse use) => use is BayUse.CardJob or BayUse.CardContents or BayUse.PutRight or BayUse.Files or BayUse.FilesJob ? BayUse.Setup : use;

    /// <summary>The wait in one line, for a status that has only one: "Waiting for Loadout Bay. Installed Games is using it.".</summary>
    public static string WaitingLine(BayUse holder) => Waiting + ". " + UsingIt(holder);

    /// <inheritdoc cref="TakeAsync(BayUse, IProgress{BayUse?}, CancellationToken)"/>
    public Task<IDisposable> TakeAsync(BayUse use, CancellationToken cancellationToken) => TakeAsync(use, null, cancellationToken);

    /// <summary>
    /// The turn for <paramref name="use"/>: at once when nothing holds it, else after those that asked before, a background
    /// holder giving way (its <see cref="BayBackgroundTurn.Wanted"/> is cancelled now). Disposing the result gives it back,
    /// once however often it is disposed. <paramref name="waiting"/> hears nothing when the turn is free; when it waits, it
    /// hears what holds the turn, again each time that changes, in order whatever thread changes it, and null once the
    /// wait ends (its turn came, or it was cancelled), before the task ends. A wait that ends before it hears what holds
    /// the turn (a background holder that gave way at once) hears nothing.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled while it waited.</exception>
    public Task<IDisposable> TakeAsync(BayUse use, IProgress<BayUse?>? waiting, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<IDisposable>(cancellationToken);
        }

        var waiter = new Waiter(use, background: false, waiting, cancellationToken);
        return Take(waiter) is { } free ? Task.FromResult(free) : waiter.Page.Task;
    }

    /// <summary>
    /// <see cref="TakeAsync(BayUse, IProgress{BayUse?}, CancellationToken)"/>, or null when <paramref name="stop"/> stopped
    /// the wait, or was cancelled before it: nothing is held then. For a call made in the turn with <c>using</c> that does
    /// nothing when its wait was stopped. Its continuation keeps no context: a caller that needs its own awaits this with
    /// <c>ConfigureAwait(true)</c>.
    /// </summary>
    public async Task<IDisposable?> TakeOrNullAsync(BayUse use, IProgress<BayUse?>? waiting, CancellationToken stop)
    {
        try
        {
            return await TakeAsync(use, waiting, stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>
    /// A connection in its own turn (a card job's, C17-5): the turn for <paramref name="use"/>, as
    /// <see cref="TakeAsync(BayUse, IProgress{BayUse?}, CancellationToken)"/> takes it (a background holder gives way, a
    /// page's use is waited for), right before <paramref name="connect"/>, and given back as the connection closes
    /// (<see cref="LoadoutBayClient.HoldUntilClosed"/>), or at once when it fails; so a job whose card connects for each step
    /// holds the turn for each connection and never across a question between them.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled while it waited.</exception>
    public async Task<LoadoutBayClient> ConnectInTurnAsync(
        BayUse use, IProgress<BayUse?>? waiting, Func<CancellationToken, Task<LoadoutBayClient>> connect, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connect);
        var held = await TakeAsync(use, waiting, cancellationToken).ConfigureAwait(false);
        try
        {
            var bay = await connect(cancellationToken).ConfigureAwait(false);
            bay.HoldUntilClosed(held);
            return bay;
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The turn for work nobody waits for: once nothing holds it and none of <see cref="TakeAsync(BayUse, CancellationToken)"/>'s
    /// askers waits, after the background askers before it of its rank or above (<see cref="BayUse.FilesLook"/> above <see cref="BayUse.OplLook"/>, that above
    /// <see cref="BayUse.Files"/>, that above <see cref="BayUse.AutoBackup"/>, and that above <see cref="BayUse.CardContents"/>). Another background asker makes it give way only when it ranks above it: the
    /// automatic backup's ask makes the contents read give way, never the reverse.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled while it waited.</exception>
    public Task<BayBackgroundTurn> TakeInBackgroundAsync(BayUse use, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<BayBackgroundTurn>(cancellationToken);
        }

        var waiter = new Waiter(use, background: true, waiting: null, cancellationToken);
        return Take(waiter) is BayBackgroundTurn free ? Task.FromResult(free) : waiter.Background.Task;
    }

    // The turn at once when it is free, else null with the waiter in its queue, a background holder giving way to a page.
    private IDisposable? Take(Waiter waiter)
    {
        BayBackgroundTurn? wanted = null;
        IDisposable? free = null;
        BayUse? holder;
        long change;
        lock (_gate)
        {
            if (_held is null)
            {
                free = Grant(waiter);
            }
            else
            {
                (waiter.IsBackground ? _background : _asked).Add(waiter);
                wanted = !waiter.IsBackground ? _held as BayBackgroundTurn
                    : _held is BayBackgroundTurn background && _holder is { } held && Rank(waiter.Use) > Rank(held) ? background
                    : null;
            }

            holder = _holder;
            change = _changes;
        }

        if (free is not null)
        {
            try
            {
                Raise();
            }
            catch
            {
                // Its asker gets the exception, not the hold: the turn is free again.
                free.Dispose();
                throw;
            }

            return free;
        }

        try
        {
            // A background holder gives way now, on this thread; a callback of its that throws reaches this asker.
            wanted?.GiveWay();
            Queued?.Invoke();
            waiter.Say(holder, change);
        }
        catch
        {
            // Its asker gets the exception, not the task: it never waits, so it never holds the turn.
            Abandon(waiter);
            throw;
        }

        // Registered outside the lock, as a token cancelled meanwhile runs its callback at once. Kept only while it still
        // waits: one whose turn came, or that was passed over, meanwhile lets it go at once.
        var registration = waiter.Token.Register(state => ((BayTurn)state!).Cancel(waiter), this);
        bool queued;
        lock (_gate)
        {
            queued = _asked.Contains(waiter) || _background.Contains(waiter);
            if (queued)
            {
                waiter.Registration = registration;
            }
        }

        if (!queued)
        {
            registration.Unregister();
        }

        return null;
    }

    // Under the lock: the turn is free, and goes to the waiter now.
    private IDisposable Grant(Waiter waiter)
    {
        IDisposable hold = waiter.IsBackground ? new BayBackgroundTurn(this) : new Hold(this);
        _held = hold;
        _holder = waiter.Use;
        _changes++;
        return hold;
    }

    // A waiter whose asker went with an exception: out of the queue, or, its turn come meanwhile, given back at once.
    private void Abandon(Waiter waiter)
    {
        bool queued;
        lock (_gate)
        {
            queued = _asked.Remove(waiter) || _background.Remove(waiter);
        }

        if (queued)
        {
            waiter.Cancelled();
        }
        else
        {
            waiter.GiveBackWhenServed();
        }
    }

    private void Cancel(Waiter waiter)
    {
        lock (_gate)
        {
            if (!_asked.Remove(waiter) && !_background.Remove(waiter))
            {
                // Its turn came already, or it was passed over.
                return;
            }
        }

        waiter.Ended();
        waiter.Cancelled();
    }

    // A background use's rank: one that ranks above another makes it give way and is served before it.
    private static int Rank(BayUse use) => use switch { BayUse.FilesLook => 4, BayUse.OplLook => 3, BayUse.Files => 2, BayUse.AutoBackup => 1, _ => 0 };

    // A hold given back: the next that asked gets the turn, the pages before the background, and among the background the
    // first of the highest rank; one whose wait was cancelled just now is passed over. A hold that was given back already
    // changes nothing.
    internal void Release(object hold)
    {
        var passed = new List<(Waiter Waiter, CancellationTokenRegistration Registration)>();
        Waiter? next = null;
        IDisposable? nextHold = null;
        CancellationTokenRegistration registration = default;
        Waiter[] still;
        BayUse? holder;
        long change;
        lock (_gate)
        {
            if (!ReferenceEquals(_held, hold))
            {
                return;
            }

            _held = null;
            _holder = null;
            _changes++;
            foreach (var queue in new[] { _asked, _background })
            {
                while (next is null && queue.Count > 0)
                {
                    var at = ReferenceEquals(queue, _background) ? queue.FindIndex(waiter => Rank(waiter.Use) == queue.Max(other => Rank(other.Use))) : 0;
                    var first = queue[at];
                    queue.RemoveAt(at);
                    if (first.Token.IsCancellationRequested)
                    {
                        passed.Add((first, first.Registration));
                        continue;
                    }

                    next = first;
                    registration = first.Registration;
                    nextHold = Grant(first);
                }
            }

            still = [.. _asked];
            holder = _holder;
            change = _changes;
        }

        // What the waiters hear comes first, so the next hears its end before its task does. Each report is made whatever
        // another did, so one that throws keeps no other waiter from hearing; then the turn goes to the next, the cancelled
        // ones end, Changed is raised, and the reports' exceptions reach the one that let go.
        List<Exception>? failed = null;
        foreach (var (cancelled, its) in passed)
        {
            its.Unregister();
            Report(cancelled.Ended, ref failed);
        }

        foreach (var waiter in still)
        {
            Report(() => waiter.Say(holder, change), ref failed);
        }

        if (next is not null)
        {
            registration.Unregister();
            Report(next.Ended, ref failed);
        }

        foreach (var (cancelled, _) in passed)
        {
            cancelled.Cancelled();
        }

        next?.Give(nextHold!);
        Raise();
        if (failed is [var only])
        {
            ExceptionDispatchInfo.Throw(only);
        }

        if (failed is not null)
        {
            throw new AggregateException(failed);
        }
    }

    // A waiter's report, its exception kept for after the turn has gone on.
    private static void Report(Action report, ref List<Exception>? failed)
    {
        try
        {
            report();
        }
        catch (Exception ex)
        {
            (failed ??= []).Add(ex);
        }
    }

    private void Raise() => Changed?.Invoke(this, EventArgs.Empty);

    private sealed class Waiter(BayUse use, bool background, IProgress<BayUse?>? waiting, CancellationToken token)
    {
        private readonly Lock _saying = new();

        // The change of the turn it heard last; once its wait ended, it hears nothing more.
        private long _heard = -1;

        public BayUse Use => use;

        public bool IsBackground => background;

        public CancellationToken Token => token;

        // A page's task, or a background asker's: one of them is used.
        public TaskCompletionSource<IDisposable> Page { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<BayBackgroundTurn> Background { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Set under the lock while it waits.
        public CancellationTokenRegistration Registration { get; set; }

        public void Give(IDisposable hold)
        {
            if (hold is BayBackgroundTurn turn)
            {
                Background.TrySetResult(turn);
            }
            else
            {
                Page.TrySetResult(hold);
            }
        }

        // Its asker is gone: a turn that comes to it, or came already, is given back as soon as it does.
        public void GiveBackWhenServed()
        {
            const TaskContinuationOptions Served = TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously;
            if (IsBackground)
            {
                _ = Background.Task.ContinueWith(task => task.Result.Dispose(), CancellationToken.None, Served, TaskScheduler.Default);
            }
            else
            {
                _ = Page.Task.ContinueWith(task => task.Result.Dispose(), CancellationToken.None, Served, TaskScheduler.Default);
            }
        }

        public void Cancelled()
        {
            if (IsBackground)
            {
                Background.TrySetCanceled(Token);
            }
            else
            {
                Page.TrySetCanceled(Token);
            }
        }

        // What holds the turn as of the given change, unless it heard a later one, or its wait ended.
        public void Say(BayUse? holder, long change)
        {
            lock (_saying)
            {
                if (waiting is null || change <= _heard)
                {
                    return;
                }

                _heard = change;
                waiting.Report(holder);
            }
        }

        // Its wait ended, before its task ends: null, once, when it heard what held the turn; a wait that ended before
        // that hears nothing, as when the turn was free.
        public void Ended()
        {
            lock (_saying)
            {
                var heardAny = _heard >= 0;
                _heard = long.MaxValue;
                if (heardAny && waiting is not null)
                {
                    waiting.Report(null);
                }
            }
        }
    }

    // A page's hold: Dispose gives the turn back, once.
    private sealed class Hold(BayTurn turn) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                turn.Release(this);
            }
        }
    }
}

/// <summary>
/// The turn of work nobody waits for (<see cref="BayTurn.TakeInBackgroundAsync"/>). Its holder checks
/// <see cref="Wanted"/> between two requests: once it is cancelled, it stops there, disposes its connection, then this, and
/// takes the turn again later in the session. <see cref="Wanted"/> is cancelled on the asking page's thread (the UI thread
/// in the App), inside its <see cref="BayTurn.TakeAsync(BayUse, IProgress{BayUse?}, CancellationToken)"/>, so its holder
/// polls it, or registers only callbacks that neither block nor throw: one that throws fails that page's ask.
/// </summary>
public sealed class BayBackgroundTurn : IDisposable
{
    private readonly BayTurn _turn;
    private readonly CancellationTokenSource _wanted = new();
    private int _released;

    internal BayBackgroundTurn(BayTurn turn)
    {
        _turn = turn;
        Wanted = _wanted.Token;
    }

    /// <summary>
    /// Cancelled as soon as a page asks for the turn, or a background use that ranks above this one (the automatic backup,
    /// for the Memory cards tab's contents read, and the look for the Files tab's changes cut short for both); still readable once the turn is given back.
    /// </summary>
    public CancellationToken Wanted { get; }

    /// <summary>Gives the turn back, once however often it is called.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
        {
            _turn.Release(this);
            _wanted.Dispose();
        }
    }

    // A page asked: outside the turn's lock, so the holder's own callbacks run without it. A turn given back meanwhile
    // has nothing left to stop.
    internal void GiveWay()
    {
        try
        {
            _wanted.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
