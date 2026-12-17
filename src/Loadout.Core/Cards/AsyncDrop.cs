namespace Loadout.Cards;

/// <summary>
/// What a drag of saves out to File Explorer answers Windows' <c>IDataObjectAsyncCapability</c> with (Tester I's I1, fix round
/// 10b): it offers to be copied on the drop target's own thread, so File Explorer copies the files, and asks "Replace or Skip
/// Files", while Loadout goes on; the target says when it starts (<see cref="Start"/>) and when its copy ended, and the drag's
/// files stay until then (<see cref="Ended"/>). File Explorer says the end by the effect it performed
/// (<see cref="PerformedDropEffect"/>, <see cref="SetData"/>), never by <c>EndOperation</c> (Tester K's K1, fix round 11);
/// another target may say it either way. Thread-safe: the target may call from any thread.
/// </summary>
public sealed class AsyncDrop
{
    /// <summary>
    /// The format a drop target sets on the drop with the effect it performed (<c>CFSTR_PERFORMEDDROPEFFECT</c>): File
    /// Explorer sets it on its own thread once its copy there ended, done, skipped or not.
    /// </summary>
    public const string PerformedDropEffect = "Performed DropEffect";

    private readonly Lock _lock = new();
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _inOperation;
    private bool _started;

    /// <summary>True while the drop may be copied on the target's own thread; on as the drag starts.</summary>
    public bool AsyncMode { get; set; } = true;

    /// <summary>True from the target's start of its copy until it said it ended.</summary>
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

    /// <summary>True once the target started a copy on its own thread, before the drag was over or after.</summary>
    public bool Started
    {
        get
        {
            lock (_lock)
            {
                return _started;
            }
        }
    }

    /// <summary>Completes once the target said its copy ended, whenever it started it; never for one that doesn't say.</summary>
    public Task Ended => _ended.Task;

    /// <summary>The target starts copying on its own thread (<c>StartOperation</c>).</summary>
    public void Start()
    {
        lock (_lock)
        {
            _inOperation = true;
            _started = true;
        }
    }

    /// <summary>The target's copy ended, done or not (<c>EndOperation</c>).</summary>
    public void End()
    {
        lock (_lock)
        {
            _inOperation = false;
        }

        _ended.TrySetResult();
    }

    /// <summary>
    /// The target set data of this format on the drop (<c>IDataObject::SetData</c>): the effect it performed
    /// (<see cref="PerformedDropEffect"/>) while it copies on its own thread is the end of that copy, as File Explorer says it.
    /// Set at the drop, before any copy of its own, it is no end: then the copy was made as the drop was.
    /// </summary>
    public void SetData(string format)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (string.Equals(format, PerformedDropEffect, StringComparison.OrdinalIgnoreCase) && InOperation)
        {
            End();
        }
    }
}
