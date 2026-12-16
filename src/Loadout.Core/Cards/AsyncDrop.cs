namespace Loadout.Cards;

/// <summary>
/// What a drag of saves out to File Explorer answers Windows' <c>IDataObjectAsyncCapability</c> with (Tester I's I1, fix round
/// 10b): it offers to be copied on the drop target's own thread, so File Explorer copies the files, and asks "Replace or Skip
/// Files", while Loadout goes on; the target says when it starts (<see cref="Start"/>) and when its copy ended
/// (<see cref="End"/>), and the drag's files stay until then (<see cref="Copying"/>). Thread-safe: the target may call from
/// any thread.
/// </summary>
public sealed class AsyncDrop
{
    private readonly Lock _lock = new();
    private TaskCompletionSource? _copy;
    private bool _inOperation;

    /// <summary>True while the drop may be copied on the target's own thread; on as the drag starts.</summary>
    public bool AsyncMode { get; set; } = true;

    /// <summary>True from the target's start of its copy until its end.</summary>
    public bool InOperation
    {
        get
        {
            lock (_lock)
            {
                return _inOperation;
            }
        }
    }

    /// <summary>The copy the target started on its own thread, which completes as it ends; null when none started.</summary>
    public Task? Copying
    {
        get
        {
            lock (_lock)
            {
                return _copy?.Task;
            }
        }
    }

    /// <summary>The target starts copying on its own thread (<c>StartOperation</c>).</summary>
    public void Start()
    {
        lock (_lock)
        {
            _inOperation = true;
            _copy ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    /// <summary>The target's copy ended, done or not (<c>EndOperation</c>); nothing for one that never started.</summary>
    public void End()
    {
        TaskCompletionSource? copy;
        lock (_lock)
        {
            _inOperation = false;
            copy = _copy;
        }

        copy?.TrySetResult();
    }
}
