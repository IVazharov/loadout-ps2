namespace Loadout.Updates;

/// <summary>What an update does now, for its window's line.</summary>
public enum UpdateStep
{
    Downloading,
    Checking,
    Replacing,
}

/// <summary>How an update ended.</summary>
public enum UpdateEnd
{
    /// <summary>The new files are in place: Loadout restarts.</summary>
    Replaced,

    /// <summary>It was cancelled, or its window closed: nothing was changed and nothing restarts.</summary>
    Cancelled,

    /// <summary>It failed, or something else runs in Loadout, as <see cref="UpdateResult.Why"/> says: nothing was changed.</summary>
    Failed,
}

/// <summary>An update's end, with why it failed.</summary>
public sealed record UpdateResult(UpdateEnd End, string? Why = null, Exception? Unexpected = null);

/// <summary>
/// One update from the download to the swapped files. <see cref="Cancel"/> stops it at any moment until the swap begins, the
/// unpacking and the check of the signature too; from then on it can't be stopped, and <see cref="Cancel"/> says so. So a Cancel
/// or a closed window that was told "yes" is never followed by a replaced Loadout or a restart. What else runs in Loadout is asked
/// for before the download, and again right before the swap, as a job may have begun by itself meanwhile.
/// </summary>
public sealed class UpdateRun : IDisposable
{
    private readonly Lock _gate = new();
    private readonly UpdateInstaller _installer;
    private readonly Func<string?> _waitsFor;
    private readonly CancellationTokenSource _stop = new();
    private bool _swapping;
    private bool _cancelled;

    /// <param name="waitsFor">Why the update has to wait, or null when nothing runs in Loadout. Asked on the thread that calls <see cref="RunAsync"/>.</param>
    public UpdateRun(UpdateInstaller installer, Func<string?> waitsFor)
    {
        _installer = installer ?? throw new ArgumentNullException(nameof(installer));
        _waitsFor = waitsFor ?? throw new ArgumentNullException(nameof(waitsFor));
    }

    /// <summary>True from the moment the files are being swapped: nothing stops it then, and its window stays.</summary>
    public bool IsSwapping
    {
        get
        {
            lock (_gate)
            {
                return _swapping;
            }
        }
    }

    /// <summary>Stops the update. False once the files are being swapped, which it then finishes.</summary>
    public bool Cancel()
    {
        lock (_gate)
        {
            if (_swapping)
            {
                return false;
            }

            if (_cancelled)
            {
                return true;
            }

            _cancelled = true;
        }

        // Outside the lock, as what waits on the token goes on from here.
        _stop.Cancel();
        return true;
    }

    /// <summary>Downloads the offered version, checks it and puts it in place. Never throws: the result says how it ended.</summary>
    public async Task<UpdateResult> RunAsync(UpdateOffer offer, Action<UpdateStep> step, IProgress<long>? progress)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(step);
        var stop = _stop.Token;
        try
        {
            if (_waitsFor() is { } before)
            {
                return new UpdateResult(UpdateEnd.Failed, before);
            }

            using (await _installer.TakeWorkFolderAsync(stop))
            {
                step(UpdateStep.Downloading);
                var zip = await _installer.DownloadAsync(offer, progress, stop);
                step(UpdateStep.Checking);
                var update = await Task.Run(() => _installer.Prepare(zip, offer.Version, stop), stop);
                if (_waitsFor() is { } now)
                {
                    return stop.IsCancellationRequested ? new UpdateResult(UpdateEnd.Cancelled) : new UpdateResult(UpdateEnd.Failed, now + " Nothing was changed.");
                }

                lock (_gate)
                {
                    if (_cancelled)
                    {
                        return new UpdateResult(UpdateEnd.Cancelled);
                    }

                    _swapping = true;
                }

                step(UpdateStep.Replacing);
                await Task.Run(() => _installer.Apply(update), CancellationToken.None);
                return new UpdateResult(UpdateEnd.Replaced);
            }
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            // Whatever a step met as it was stopped: the person stopped it, and nothing was changed.
            return new UpdateResult(UpdateEnd.Cancelled);
        }
        catch (UpdateInstallException ex)
        {
            Unswap();
            return new UpdateResult(UpdateEnd.Failed, ex.Message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Unswap();
            return new UpdateResult(UpdateEnd.Failed, "Loadout met an error it didn't expect: " + ex.Message, ex);
        }
    }

    /// <summary>Its window is gone: a run that isn't swapping yet stops.</summary>
    public void Dispose()
    {
        Cancel();
        _stop.Dispose();
    }

    private void Unswap()
    {
        lock (_gate)
        {
            _swapping = false;
        }
    }
}
