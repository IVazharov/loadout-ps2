using Loadout.Bay;

namespace Loadout.Files;

/// <summary>
/// A job's connection to Loadout Bay, made anew after each error of the hard disk's: ps2sdk's PFS keeps the first one of a folder, an
/// inode or a file's block list in the partition's mount, and gives it for everything there from then on. Loadout Bay mounts afresh by
/// itself since 0.12.0-dev.333, an older one only for a new connection. So a file or folder is only called unreadable after it failed on
/// a connection of its own, and what comes after it isn't blamed for it.
/// </summary>
/// <param name="first">The connection it begins with, which this closes.</param>
/// <param name="connect">Makes the next one, to the same PS2; what it throws ends the job.</param>
internal sealed class BayAgain(LoadoutBayClient first, Func<Task<LoadoutBayClient>> connect) : IDisposable
{
    private bool _givenUp;

    /// <summary>The connection as it is now; another after <see cref="ReadAsync"/>.</summary>
    public LoadoutBayClient Bay { get; private set; } = first;

    /// <summary>
    /// Whether a listing, a count or a read ended by the disk's own error: one of its driver's, or PFS's answer for a folder's entry or a
    /// list of blocks that reads and points outside the partition (-ENXIO, near its start -EINVAL). The path itself is one a listing gave,
    /// so it isn't a wrong request. A file that got shorter looks the same.
    /// </summary>
    public static bool IsDisksError(LoadoutBayException ex) => ex.Status is BayWire.StatusIo or BayWire.StatusNoAddress or BayWire.StatusInvalid;

    /// <summary>
    /// A read from the hard disk, made once more on a new connection where the disk's own error ends it. Where that comes again it is
    /// thrown, and <see cref="Bay"/> is a new connection once more, for what is read next.
    /// </summary>
    public async Task<T> ReadAsync<T>(Func<LoadoutBayClient, Task<T>> read)
    {
        try
        {
            return await read(Bay).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (IsDisksError(ex))
        {
            await RenewAsync().ConfigureAwait(false);
        }

        try
        {
            return await read(Bay).ConfigureAwait(false);
        }
        catch (LoadoutBayException ex) when (IsDisksError(ex))
        {
            await RenewAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>The connection as it is now, which this doesn't close any more.</summary>
    public LoadoutBayClient GiveUp()
    {
        _givenUp = true;
        return Bay;
    }

    public void Dispose()
    {
        if (!_givenUp)
        {
            Bay.Dispose();
        }
    }

    // The old one first: Loadout Bay serves one at a time, and Loadout has one turn.
    private async Task RenewAsync()
    {
        Bay.Dispose();
        Bay = await connect().ConfigureAwait(false);
    }
}
