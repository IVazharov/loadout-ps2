namespace Loadout.Bay;

/// <summary>
/// What a page does while it waits for Loadout Bay's turn (<see cref="BayTurn.TakeAsync(BayUse, IProgress{BayUse?}, CancellationToken)"/>):
/// its Cancel is on from the first moment, while "Waiting for Loadout Bay" shows only once the wait has lasted
/// <see cref="SaidAfter"/>, as most waits end sooner and the line would only flash (the UX review's UX-043). Every page that shows
/// the wait goes through it. Made on the page's thread, it calls back there, in order; it serves one wait after another (a
/// card job's connections).
/// </summary>
public sealed class TurnWait : IProgress<BayUse?>
{
    private readonly Lock _gate = new();
    private readonly Action<BayUse?>? _waits;
    private readonly Action<BayUse?> _says;
    private readonly TimeProvider _clock;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;

    // The wait under way: what holds the turn, its timer until the line is said, and whether it was said.
    private BayUse? _holder;
    private ITimer? _timer;
    private bool _said;

    /// <param name="waits">
    /// Called at once: with what holds the turn, when the wait begins and each time that changes, then with null once it ends;
    /// for Cancel. Null for a page whose Cancel is on anyway.
    /// </param>
    /// <param name="says">
    /// The line: called with what holds the turn once the wait has lasted <see cref="SaidAfter"/>, and each time that changes
    /// after it; then with null once the wait ends, to put back what was shown. Never called for a shorter wait.
    /// </param>
    /// <param name="clock">Times the wait; the system's when null.</param>
    public TurnWait(Action<BayUse?>? waits, Action<BayUse?> says, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(says);
        _waits = waits;
        _says = says;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>How long a wait lasts before its line is said.</summary>
    public static TimeSpan SaidAfter { get; } = TimeSpan.FromSeconds(1);

    /// <summary>What holds the turn the page waits for, or null once the wait ended, as <see cref="BayTurn"/> tells it.</summary>
    public void Report(BayUse? value)
    {
        lock (_gate)
        {
            var began = _holder is null && value is not null;
            _holder = value;
            Post(_waits, value);
            if (value is null)
            {
                _timer?.Dispose();
                _timer = null;
                if (_said)
                {
                    _said = false;
                    Post(_says, null);
                }
            }
            else if (_said)
            {
                Post(_says, value);
            }
            else if (began)
            {
                ITimer? timer = null;
                timer = _clock.CreateTimer(_ => Due(timer), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _timer = timer;
                timer.Change(SaidAfter, Timeout.InfiniteTimeSpan);
            }
        }
    }

    // The wait has lasted long enough, unless it ended just now: the timer is then another's, or none.
    private void Due(ITimer? timer)
    {
        lock (_gate)
        {
            if (timer is null || !ReferenceEquals(timer, _timer) || _holder is not { } holder)
            {
                return;
            }

            _timer = null;
            timer.Dispose();
            _said = true;
            Post(_says, holder);
        }
    }

    private void Post(Action<BayUse?>? call, BayUse? holder)
    {
        if (call is null)
        {
            return;
        }

        if (_context is null)
        {
            call(holder);
        }
        else
        {
            _context.Post(_ => call(holder), null);
        }
    }
}
