namespace Loadout.Drives;

/// <summary>An install's hold of the one place, from before its questions to its end; disposing it lets the next one have it.</summary>
public sealed class InstallHold : IDisposable
{
    private readonly InstallPlace _place;
    private readonly CancellationTokenSource _stop;
    private bool _over;

    internal InstallHold(InstallPlace place, InstallTarget target, CancellationToken cancellationToken)
    {
        _place = place;
        Target = target;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Token = _stop.Token;
    }

    /// <summary>Where this install goes.</summary>
    public InstallTarget Target { get; }

    /// <summary>Cancelled by <see cref="Cancel"/>, and by whoever started the install.</summary>
    public CancellationToken Token { get; }

    /// <summary>True once its answer was to prepare the drive: it installs nothing any more, and holds the place until that is done.</summary>
    public bool Prepares { get; internal set; }

    /// <summary>Cancels this install, and no other.</summary>
    public void Cancel()
    {
        if (!_over)
        {
            _stop.Cancel();
        }
    }

    public void Dispose()
    {
        if (_over)
        {
            return;
        }

        _over = true;
        _stop.Dispose();
        _place.Free(this);
    }
}

/// <summary>
/// One install at a time in the whole app, on the PS2 or a drive. An install takes the place before it asks anything, so none
/// can start while a question about it is open, and gives it back at its end; the next that waits has it at once, in the order
/// they asked. Each cancels and gives back only its own hold. It is used on the UI thread, where <see cref="Changed"/> is raised; a
/// token may be cancelled on any thread.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The install that took the hold disposes it.")]
public sealed class InstallPlace
{
    private readonly Lock _gate = new();
    private readonly List<Waiter> _waiting = [];
    private readonly List<InstallTarget> _coming = [];
    private InstallHold? _held;

    /// <summary>The place was taken, handed on or given back, or an install began or stopped waiting for it.</summary>
    public event EventHandler? Changed;

    /// <summary>The install that has the place; null while none does.</summary>
    public InstallHold? Held
    {
        get
        {
            lock (_gate)
            {
                return _held;
            }
        }
    }

    /// <summary>Where the installs that wait go, in their order, then those that are still being looked at (<see cref="Coming"/>).</summary>
    public IReadOnlyList<InstallTarget> Waiting
    {
        get
        {
            lock (_gate)
            {
                return [.. _waiting.Select(waiter => waiter.Target), .. _coming];
            }
        }
    }

    /// <summary>
    /// An install the person started that is still being looked at, before it asks for the place: it counts among those that wait
    /// until the result is disposed.
    /// </summary>
    public IDisposable Coming(InstallTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        lock (_gate)
        {
            _coming.Add(target);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return new Notice(this, target);
    }

    /// <summary>The place, or null while another install has it.</summary>
    public InstallHold? TryTake(InstallTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        InstallHold hold;
        lock (_gate)
        {
            if (_held is not null)
            {
                return null;
            }

            hold = _held = new InstallHold(this, target, cancellationToken);
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return hold;
    }

    /// <summary>The place once those that asked before are done. <paramref name="waits"/> is told about once a second while it waits.</summary>
    /// <exception cref="OperationCanceledException">Cancelled while it waited.</exception>
    public async Task<InstallHold> TakeAsync(InstallTarget target, Action? waits, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (TryTake(target, cancellationToken) is { } free)
        {
            return free;
        }

        var waiter = new Waiter(target, cancellationToken);
        InstallHold? now = null;
        lock (_gate)
        {
            if (_held is null)
            {
                now = _held = new InstallHold(this, target, cancellationToken);
            }
            else
            {
                _waiting.Add(waiter);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        if (now is not null)
        {
            return now;
        }

        // The cancel is seen here, on the asker's thread, and never where it is made: a disc copy cancels the install that follows it from the
        // copier's own thread, and a button that hears of the change there throws into the copy.
        try
        {
            while (!waiter.Turn.Task.IsCompleted)
            {
                waits?.Invoke();
                await Task.WhenAny(waiter.Turn.Task, Task.Delay(TimeSpan.FromSeconds(1), cancellationToken)).ConfigureAwait(true);
                if (cancellationToken.IsCancellationRequested)
                {
                    Leave(waiter);
                }
            }
        }
        catch
        {
            // Nobody would take the place when its turn came, and no install would ever start again: it leaves the line, or gives
            // back the place it has just been given.
            Leave(waiter);
            if (waiter.Turn.Task.IsCompletedSuccessfully)
            {
                (await waiter.Turn.Task.ConfigureAwait(true)).Dispose();
            }

            throw;
        }

        return await waiter.Turn.Task.ConfigureAwait(true);
    }

    internal void Free(InstallHold hold)
    {
        Waiter? next = null;
        lock (_gate)
        {
            if (!ReferenceEquals(_held, hold))
            {
                return;
            }

            _held = null;
            if (_waiting.Count > 0)
            {
                next = _waiting[0];
                _waiting.RemoveAt(0);
                _held = new InstallHold(this, next.Target, next.Stop);
            }

            next?.Turn.TrySetResult(_held!);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Leave(Waiter waiter)
    {
        lock (_gate)
        {
            // One whose turn came just before has the place, and gives it back as it sees the cancel.
            if (!_waiting.Remove(waiter))
            {
                return;
            }
        }

        waiter.Turn.TrySetCanceled(waiter.Stop);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Came(InstallTarget target)
    {
        lock (_gate)
        {
            _coming.Remove(target);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Notice(InstallPlace place, InstallTarget target) : IDisposable
    {
        private bool _over;

        public void Dispose()
        {
            if (!_over)
            {
                _over = true;
                place.Came(target);
            }
        }
    }

    private sealed class Waiter(InstallTarget target, CancellationToken stop)
    {
        public InstallTarget Target { get; } = target;

        public CancellationToken Stop { get; } = stop;

        public TaskCompletionSource<InstallHold> Turn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
