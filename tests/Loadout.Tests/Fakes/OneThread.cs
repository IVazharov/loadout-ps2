using System.Collections.Concurrent;

namespace Loadout.Fakes;

/// <summary>
/// A UI thread of a test's own, as the App has one: what is posted to it runs there, one after the other, so a progress line
/// reported before some work ended comes before that end, as it needn't on the tests' thread pool.
/// </summary>
internal sealed class OneThread : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Work, object? State)> _queue = [];
    private readonly Thread _thread;

    public OneThread()
    {
        _thread = new Thread(() =>
        {
            SetSynchronizationContext(this);
            foreach (var (work, state) in _queue.GetConsumingEnumerable())
            {
                work(state);
            }
        })
        {
            IsBackground = true,
        };
        _thread.Start();
    }

    public int ThreadId => _thread.ManagedThreadId;

    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            _queue.Add((d, state));
        }
        catch (InvalidOperationException)
        {
            // Disposed: the test is over, and what comes late has nobody left to tell.
        }
    }

    /// <summary>Runs work started on this thread, its awaits coming back to it.</summary>
    public Task Run(Func<Task> work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(
            async _ =>
            {
                try
                {
                    await work();
                    done.SetResult();
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                }
            },
            null);
        return done.Task;
    }

    public void Dispose() => _queue.CompleteAdding();
}
