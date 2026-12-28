using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// A Put it back that was refused as it can't work: its backup's file, and whether that is so for good (<paramref name="ForGood"/>:
/// the backup changed, or a name Loadout Bay can't make), or while the PS2's cards and settings are as they were looked at.
/// </summary>
public sealed record PutBackRefusal(string File, bool ForGood);

/// <summary>
/// The whole-card backups whose Put it back… isn't offered, as a Put it back of them was refused as it can't work (the news' link
/// goes with them): until the PS2 may have changed, by a Connect, another page or a job on OPL's cards, or for good.
/// </summary>
public sealed class PutBackOffers
{
    // Each refused backup's file, and whether for good.
    private readonly Dictionary<string, bool> _refused = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True while the backup's Put it back… isn't offered.</summary>
    public bool Refused(WholeCardRecord backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        return _refused.ContainsKey(backup.File);
    }

    /// <summary>A job's news: one that changed OPL's cards may let another backup go back, and one refused takes its backup's offer.</summary>
    public void Told(CardNews news)
    {
        ArgumentNullException.ThrowIfNull(news);
        if (news.OplCard is not null)
        {
            Ps2Changed();
        }

        if (news.NoPutBack is { } refused)
        {
            _refused[refused.File] = refused.ForGood;
        }
    }

    /// <summary>
    /// The news in place of one that still offers to put a deleted card back (<paramref name="link"/>), once a game that used it has a
    /// card again, as after Give memory cards…: a card of its name is on the PS2, or the game's settings name another
    /// one that is there, in the slot the deleted one had. Null while none has.
    /// </summary>
    public static CardNews? InsteadOf(CardNewsLink? link, IReadOnlyList<CardGame> games, IReadOnlyList<OplCardShown> cards)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(cards);
        if (link is not { Kind: CardNewsLinkKind.PutCardBack, CardBack: { } back, Card: { } source })
        {
            return null;
        }

        bool IsThere(string name) => cards.Any(card => !card.Missing && CardNames.Same(card.Name, name));
        bool HasAnother(CardUser user) =>
            games.FirstOrDefault(game => game.Id == user.Id) is { } game && (user.Slot == 0 ? game.NamedCard : game.NamedCard2) is { } named
            && cards.Any(card => !card.Missing && !CardNames.Same(card.Name, back.CardName) && CardNames.IsNamed(named, card.Name));
        var given = IsThere(back.CardName) ? back.Users.Select(user => user.Title).FirstOrDefault(source.Name) : back.Users.FirstOrDefault(HasAnother)?.Title;
        return given is null ? null : CardTexts.GameHasNewCard(given, back.Saves > 0);
    }

    /// <summary>
    /// The detail of the news after Delete this card… (<paramref name="link"/> its Put it back) without its last sentence, the room
    /// free for game cards (<see cref="CardTexts.CardDeleted"/>), once something else changed OPL's partition: another page gave a
    /// card or removed a game, or an install gave a card; Put it back looks at the room again as it is pressed. Null
    /// where there is no such sentence or the news isn't that one.
    /// </summary>
    public static string? WithoutRoom(CardNewsLink? link, string detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        if (link is not { Kind: CardNewsLinkKind.PutCardBack } || !detail.EndsWith(CardTexts.FreeForGameCards, StringComparison.Ordinal))
        {
            return null;
        }

        var end = detail.Length - CardTexts.FreeForGameCards.Length;
        var start = end > 0 ? detail.LastIndexOf(". ", end - 1, StringComparison.Ordinal) : -1;
        return start < 0 ? string.Empty : detail[..(start + 1)];
    }

    /// <summary>The PS2 was read anew, or another page changed its cards or settings.</summary>
    public void Ps2Changed()
    {
        foreach (var file in _refused.Where(each => !each.Value).Select(each => each.Key).ToList())
        {
            _refused.Remove(file);
        }
    }
}
