namespace Loadout.Core;

/// <summary>
/// Remembers for <see cref="For"/> that a website didn't answer in time, so that what comes next goes on without it at once instead of waiting for it
/// again. A site that says no at once is asked again each time: that costs nobody a wait.
/// </summary>
internal sealed class WebsiteRest(TimeProvider time)
{
    private readonly Lock _gate = new();
    private DateTimeOffset? _since;

    public static TimeSpan For { get; } = TimeSpan.FromMinutes(5);

    /// <summary>It isn't asked now. Over too once the PC's clock was set back, which would make it last for longer.</summary>
    public bool IsOn
    {
        get
        {
            lock (_gate)
            {
                return _since is { } since && time.GetUtcNow() - since is { } gone && gone >= TimeSpan.Zero && gone < For;
            }
        }
    }

    /// <summary>It didn't answer in time.</summary>
    public void Begin()
    {
        lock (_gate)
        {
            _since = time.GetUtcNow();
        }
    }

    /// <summary>It answered, or a person asks.</summary>
    public void End()
    {
        lock (_gate)
        {
            _since = null;
        }
    }
}
