namespace Loadout.Cards;

/// <summary>
/// News of the Memory cards tab that isn't its running job's, such as Show in folder's "Mcd001.ps2 isn't there any more" or
/// what a drag left out (fix round 9b): never shown in place of the job's line, which may say to leave the card in the PS2, but
/// held until the job ends. It never joins the job's news as its second line either (Tester J's J5, fix round 10b): the job's
/// news shows as it is, and once that had its moment (<see cref="Moment"/>) what was held follows on its own, as the next
/// news, with its own kind, each held one after the other; or, when newer news came meanwhile, it stays in Logs only, where it
/// went as it was held. Where what ran ended with no news of its own, it shows at once.
/// </summary>
public sealed class HeldNews
{
    private readonly List<CardNews> _held = [];

    // The tab's news there was as the first of them was held.
    private object? _before;

    // The news what is held follows, once it had its moment, and whether it follows any.
    private object? _follows;
    private bool _following;

    /// <summary>How long the news what is held follows shows first, on PS2 Setup's Memory cards tab, before the next takes its place.</summary>
    public static TimeSpan Moment { get; } = TimeSpan.FromSeconds(5);

    /// <summary>True while news is held.</summary>
    public bool Any => _held.Count > 0;

    /// <summary>
    /// The news to show now: <paramref name="news"/> itself, or null while something runs (<paramref name="runs"/>), as it is then
    /// held. <paramref name="there"/> is the tab's news there is now, whatever object stands for it, null for none, which
    /// <see cref="ComesAfter"/> goes by.
    /// </summary>
    public CardNews? Tell(CardNews news, bool runs, object? there = null)
    {
        ArgumentNullException.ThrowIfNull(news);
        if (!runs)
        {
            return news;
        }

        if (_held.Count == 0)
        {
            _before = there;
        }

        if (!_held.Contains(news))
        {
            _held.Add(news);
        }

        return null;
    }

    /// <summary>
    /// True when what is held goes after the tab's news there is now (<paramref name="there"/>), once that had its moment: news
    /// told since the first of it was held, such as a drive's card put right meanwhile. Older news, which may be minutes old,
    /// has nothing to do with it, and gives way at once (the re-check of fix round 9b's Minor 1).
    /// </summary>
    public bool ComesAfter(object? there) => there is not null && !ReferenceEquals(there, _before);

    /// <summary>
    /// What is held follows <paramref name="shown"/>, the news shown now (whatever object stands for it), once it had its
    /// <see cref="Moment"/>: the job's own news as the job ends, or one held before it.
    /// </summary>
    public void Follow(object? shown)
    {
        _follows = shown;
        _following = true;
    }

    /// <summary>
    /// The next news held, as it is (its own kind), to show now, where <paramref name="there"/> is the tab's news there is now:
    /// when it follows news (<see cref="Follow"/>) that is no longer there, newer news came, and nothing is shown, nor held any
    /// more (all of it is in Logs). Null for nothing.
    /// </summary>
    public CardNews? Next(object? there)
    {
        if (_held.Count == 0)
        {
            return null;
        }

        if (_following && !ReferenceEquals(there, _follows))
        {
            _held.Clear();
            _following = false;
            return null;
        }

        var next = _held[0];
        _held.RemoveAt(0);
        _following = false;
        return next;
    }
}
