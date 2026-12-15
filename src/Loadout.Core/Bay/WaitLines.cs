namespace Loadout.Bay;

/// <summary>
/// What a page's status shows while several of its calls wait for Loadout Bay's turn at once, each with its own
/// <see cref="TurnWait"/> (Installed Games: the check after Connect, and Remove…): the newest wait whose line was said speaks,
/// and as it ends, what its line covered comes back, unless the page said something else since. Where that was the line of a wait
/// that has ended meanwhile, what that one had covered comes back, never a line nothing waits for any more. On the page's
/// thread alone.
/// </summary>
/// <typeparam name="T">A status of the page, compared by what it says.</typeparam>
/// <param name="shown">The status the page shows now.</param>
/// <param name="show">Shows a status.</param>
public sealed class WaitLines<T>(Func<T> shown, Action<T> show)
    where T : class
{
    // The waits under way, the oldest first, and the one whose line the status shows, or last showed; null for none.
    private readonly List<Line> _waits = [];
    private Line? _speaks;

    /// <summary>The wait <paramref name="wait"/> is under way.</summary>
    public void Waits(object wait)
    {
        ArgumentNullException.ThrowIfNull(wait);
        if (Find(wait) is null)
        {
            _waits.Add(new Line(wait));
        }
    }

    /// <summary>The wait's line, or its new one once something else holds the turn; the line of a newer wait stays.</summary>
    public void Says(object wait, T line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (Find(wait) is not { } mine)
        {
            return;
        }

        if (_speaks is { } newer && _waits.IndexOf(newer) > _waits.IndexOf(mine))
        {
            // Its line shows once the newer one's goes, as it is then.
            mine.Said = mine.Said is null ? null : line;
            return;
        }

        // What its line covers: what shows now, unless that is its own line, which the new one only replaces.
        var now = shown();
        if (!Equals(now, mine.Said) || mine.Covered is null)
        {
            mine.Covered = now;
            mine.Under = _speaks is { } under && !ReferenceEquals(under, mine) && Equals(now, under.Said) ? under : null;
        }

        mine.Said = line;
        _speaks = mine;
        show(line);
    }

    /// <summary>The wait ended, its turn come or stopped.</summary>
    public void Ended(object wait)
    {
        if (Find(wait) is not { } mine)
        {
            return;
        }

        _waits.Remove(mine);
        if (!ReferenceEquals(_speaks, mine))
        {
            return;
        }

        _speaks = null;
        if (!Equals(shown(), mine.Said))
        {
            return;
        }

        // What it covered: the line of a wait that still waits, as it is now; for one that has ended, what that one had covered.
        var covers = mine;
        while (covers.Under is { } ended && !_waits.Contains(ended))
        {
            covers = ended;
        }

        _speaks = covers.Under;
        show(covers.Under?.Said ?? covers.Covered!);
    }

    private Line? Find(object wait) => _waits.Find(each => ReferenceEquals(each.Wait, wait));

    // A wait's line: what it says, the status it covered, and the wait whose line that was.
    private sealed class Line(object wait)
    {
        public object Wait { get; } = wait;

        public T? Said { get; set; }

        public T? Covered { get; set; }

        public Line? Under { get; set; }
    }
}
