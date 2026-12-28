using Loadout.Bay;

namespace Loadout.Files;

/// <summary>
/// Work on this PC between two commands of a job, for which its connection is kept: a drive or share may hold it up. The job waits for each step to
/// its end, after a cancel or a lost connection too, as what it does to clean up reads and clears what the step works on.
/// </summary>
internal sealed class PcWork(LoadoutBayClient bay)
{
    /// <summary>
    /// Does it and gives what came of it. A connection lost meanwhile throws <see cref="LoadoutBayException"/> once the work has ended, whatever came
    /// of it: what the job has to clean up then, the work itself must have told it. One lost before throws at once, and nothing is begun.
    /// </summary>
    public Task<T> DoAsync<T>(Func<T> work) => DoAsync(() => Task.Run(work, CancellationToken.None));

    /// <summary>The same for work that runs by itself.</summary>
    public async Task<T> DoAsync<T>(Func<Task<T>> work)
    {
        bay.ThrowIfLost();
        var working = work();
        try
        {
            return await bay.StayWhileAsync(working, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException)
        {
            await ((Task)working).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
    }

    /// <summary>The same for work that cleans up: it is waited for whatever becomes of the connection, which the next command tells.</summary>
    public async Task ToTheEndAsync(Action work)
    {
        var working = Task.Run(() =>
        {
            work();
            return true;
        });
        try
        {
            await bay.StayWhileAsync(working, CancellationToken.None).ConfigureAwait(false);
        }
        catch (LoadoutBayException)
        {
            await working.ConfigureAwait(false);
        }
    }

    /// <summary>A copy's file as it is written and closed, the connection kept meanwhile.</summary>
    public Stream Write(PcCopyFile file) => new HereFile(this, file);

    private sealed class HereFile(PcWork here, PcCopyFile file) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => file.Length;

        public override long Position
        {
            get => file.Position;
            set => throw new NotSupportedException();
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => new(here.DoAsync(() =>
        {
            file.Write(buffer.Span);
            return true;
        }));

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override async ValueTask DisposeAsync()
        {
            await here.ToTheEndAsync(file.Dispose).ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
