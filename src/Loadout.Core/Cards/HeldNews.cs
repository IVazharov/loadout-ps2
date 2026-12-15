namespace Loadout.Cards;

/// <summary>
/// News of the Memory cards tab that isn't its running job's, such as Show in folder's "Mcd001.ps2 isn't there any more" or
/// what a drag left out (fix round 9b): never shown in place of the job's line, which may say to leave the card in the PS2, but
/// held until the job ends and shown then, after the job's own news, or as it is when the job ends with none.
/// </summary>
public sealed class HeldNews
{
    private readonly List<CardNews> _held = [];

    // The tab's news there was as the first of them was held.
    private object? _before;

    /// <summary>
    /// The news to show now: <paramref name="news"/> itself, or null while something runs (<paramref name="runs"/>), as it is then
    /// held. <paramref name="there"/> is the tab's news there is now, whatever object stands for it, null for none, which
    /// <see cref="JoinsAfter"/> goes by.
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

    /// <summary>True while news is held.</summary>
    public bool Any => _held.Count > 0;

    /// <summary>
    /// True when what is held goes after the tab's news there is now (<paramref name="there"/>): news told since the first of it was
    /// held, such as a drive's card put right meanwhile. Older news, which may be minutes old, has nothing to do with it, and
    /// gives way (the re-check of fix round 9b's Minor 1). To be asked before <see cref="Rest"/>.
    /// </summary>
    public bool JoinsAfter(object? there) => there is not null && !ReferenceEquals(there, _before);

    /// <summary>What to show as a job ends with <paramref name="news"/>: with what was held after it, which is held no more.</summary>
    public CardNews Ended(CardNews news)
    {
        ArgumentNullException.ThrowIfNull(news);
        return Rest() is { } held ? news with { Detail = CardTexts.AfterNews(news.Detail, held) } : news;
    }

    /// <summary>
    /// What was held, as one piece of news, where what ran ended with none of the tab's own (a job cancelled at its question, a
    /// read of the page's), and is held no more; null for nothing.
    /// </summary>
    public CardNews? Rest()
    {
        if (_held.Count == 0)
        {
            return null;
        }

        var all = _held.Skip(1).Aggregate(_held[0], (first, next) => first with { Detail = CardTexts.AfterNews(first.Detail, next) });
        _held.Clear();
        return all;
    }
}
