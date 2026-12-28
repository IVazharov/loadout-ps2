namespace Loadout.Drives;

/// <summary>What the question before an install came to.</summary>
public enum InstallAnswer
{
    /// <summary>Nothing had to be asked.</summary>
    Unasked,
    Yes,
    No,

    /// <summary>Prepare the drive first: this install is over.</summary>
    Prepare,
}

/// <summary>How an install's course ended.</summary>
public enum InstallEnd
{
    /// <summary>It ran, whatever came of it.</summary>
    Ran,

    /// <summary>Another install has the place, and this one doesn't wait.</summary>
    Busy,

    /// <summary>It didn't start: its drive is gone or can't take it, as the reason says.</summary>
    NotStarted,

    /// <summary>The question's answer was no.</summary>
    Declined,

    /// <summary>The answer was to prepare the drive, which was asked for and has ended, however it went.</summary>
    Prepare,
}

/// <summary>
/// The one order of every install, from Install and from Back up discs: it takes the place, looks whether its own target is there,
/// asks, looks again as the question may have been open for long, and only then runs, with that target and no other, whatever the
/// target picker shows by then. A cancel is looked at after each step.
/// </summary>
/// <param name="place">The one place for installs in the app.</param>
/// <param name="drives">The drives plugged in now.</param>
/// <param name="setupOf">How the PS2 reads a drive, as Settings keeps it now.</param>
public sealed class InstallCourse(InstallPlace place, Func<Task<IReadOnlyList<DriveTarget>>> drives, Func<DriveTarget, DriveSetup?> setupOf)
{
    /// <summary>Why a drive can't take an install now, as "it is being ejected"; null when it can. Asked for the install's own drive.</summary>
    public Func<DriveTarget, string?>? DriveHeld { get; set; }

    /// <param name="target">Where it goes, as it was when the person started it.</param>
    /// <param name="wait">Whether it waits for the installs before it.</param>
    /// <param name="waits">Told about once a second while it waits.</param>
    /// <param name="ask">Asks what has to be asked about the target as it is now.</param>
    /// <param name="install">Installs to the target it is given.</param>
    /// <param name="prepare">Prepares the drive for that answer, with the place still held; the App's Prepare for PS2.</param>
    /// <exception cref="OperationCanceledException">It was cancelled before it ran, or as it ran.</exception>
    public async Task<(InstallEnd End, string? Why)> RunAsync(
        InstallTarget target,
        bool wait,
        Action? waits,
        Func<InstallTarget, InstallAnswer> ask,
        Func<InstallHold, InstallTarget, Task> install,
        Func<DriveTarget, Task>? prepare,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(install);
        var taken = wait ? await place.TakeAsync(target, waits, cancellationToken).ConfigureAwait(true) : place.TryTake(target, cancellationToken);
        if (taken is not { } hold)
        {
            return (InstallEnd.Busy, null);
        }

        using (hold)
        {
            var (now, gone) = await LookAsync(target, hold.Token).ConfigureAwait(true);
            if (now is null)
            {
                return (InstallEnd.NotStarted, gone);
            }

            var answer = ask(now);
            hold.Token.ThrowIfCancellationRequested();
            if (answer == InstallAnswer.No)
            {
                return (InstallEnd.Declined, null);
            }

            if (answer == InstallAnswer.Prepare)
            {
                // With the place still held: else an install that waits for the same drive would begin to write there at once, and Prepare
                // would refuse what the person just chose. Once it is prepared, those find another drive in its place.
                hold.Prepares = true;
                await (prepare?.Invoke(now.Drive!) ?? Task.CompletedTask).ConfigureAwait(true);
                hold.Token.ThrowIfCancellationRequested();
                return (InstallEnd.Prepare, null);
            }

            if (answer == InstallAnswer.Yes)
            {
                (now, gone) = await LookAsync(target, hold.Token).ConfigureAwait(true);
                if (now is null)
                {
                    return (InstallEnd.NotStarted, gone);
                }
            }

            await install(hold, now).ConfigureAwait(true);
            return (InstallEnd.Ran, null);
        }
    }

    private async Task<(InstallTarget? Target, string? Gone)> LookAsync(InstallTarget target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (target.Drive is null)
        {
            return (target, null);
        }

        var plugged = await drives().ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        var (now, gone) = target.Now(plugged, setupOf);
        return now?.Drive is { } drive && DriveHeld?.Invoke(drive) is { } held ? (null, held) : (now, gone);
    }
}
