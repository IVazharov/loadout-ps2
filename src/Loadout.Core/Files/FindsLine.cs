namespace Loadout.Files;

/// <summary>
/// When a page's status gives way to the one line that changes to the PS2's files wait on the Files tab (<see cref="FindsBar.Line"/>): over
/// what a read says, and over the status there was as the finds came, or the one that ended what ran then; never over the page's own news
/// of what it did since, until those were seen or other ones took their place. <typeparamref name="T"/> is the page's status, compared by value.
/// </summary>
public sealed class FindsLine<T>
    where T : class
{
    private T? _over;
    private bool _waits;

    /// <summary>
    /// A look found changes (<see cref="FilesPutRights.Looked"/>), with <paramref name="status"/> the page's by now; while that is
    /// <paramref name="busy"/>, the one that ends it counts.
    /// </summary>
    public void Came(T status, bool busy)
    {
        ArgumentNullException.ThrowIfNull(status);
        _waits = busy;
        _over = busy ? null : status;
    }

    /// <summary>The page's status is <paramref name="status"/> now.</summary>
    public void Now(T status, bool busy)
    {
        if (_waits && !busy)
        {
            Came(status, busy: false);
        }
    }

    /// <summary>The page's news <paramref name="status"/> were on the screen, and the person went on to another tab or page.</summary>
    public void Seen(T status) => Came(status, busy: false);

    /// <summary>The page begins something: the news that end it are new ones, also where they say what the last ones did.</summary>
    public void Began() => (_over, _waits) = (null, false);

    /// <summary>Whether the line may stand over <paramref name="status"/>; <paramref name="read"/> is what the page's read says, null where the page has no such status.</summary>
    public bool MayCover(T status, T? read = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.Equals(_over) || status.Equals(read);
    }
}
