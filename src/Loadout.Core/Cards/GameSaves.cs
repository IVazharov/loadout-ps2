using Loadout.Bay;
using Loadout.Core;

namespace Loadout.Cards;

/// <summary>
/// What "Show its saves" selects for a game: the card, by its key in the list (null while the PS2's own are read), the folder of the save on it
/// (null for the card's row), and the news, null for none. <paramref name="IsKnown"/> is false while something is still read that may change it:
/// the card can be selected already, so it is read before the others.
/// </summary>
public sealed record GameSavesShown(string? CardKey, string? Folder, CardNews? News, bool IsKnown = true);

/// <summary>
/// "Show its saves" on Installed Games: where on the PS2 a game saves, by what its OPL settings say, and the newest of its saves there.
/// </summary>
public static class GameSaves
{
    /// <param name="input">What the card list is built from.</param>
    /// <param name="oplListed">Whether OPL's cards on the PS2's hard disk could be listed: else none is said to be gone.</param>
    /// <param name="backups">Backups on this PC's saves; null while they are read.</param>
    /// <returns>Null while the PS2, or which card each game uses, isn't read.</returns>
    public static GameSavesShown? Of(CardListInput input, DiscId game, string title, bool oplListed, IReadOnlyList<BackedUpSave>? backups)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Ps2 != Ps2Shown.Read || input.GamesUnread is null)
        {
            return null;
        }

        var user = input.Games.FirstOrDefault(each => each.Id == game);
        List<string> named = [.. new[] { user?.NamedCard, user?.NamedCard2 }.OfType<string>()];
        List<OplCardShown> cards = [.. named.Select(name => input.OplCards.FirstOrDefault(card => !card.Missing && CardNames.IsNamed(name, card.Name))).OfType<OplCardShown>().Distinct()];
        var found = cards.Count > 0 ? OnItsCards(cards) : OnMemoryCards();

        // The partition Loadout goes by meanwhile may be the one OPL left, with the cards and the settings of before.
        return found is { IsKnown: true, CardKey: { } at } && input.OplWaits is { } waits
            ? Say(at, found.Folder, new CardNews(CardNewsKind.Warn, CardTexts.WhichCardIsntKnown(title), waits))
            : found;

        // The first of its cards, slot 1's before slot 2's, that holds a save of it; else the first of them.
        GameSavesShown OnItsCards(List<OplCardShown> its)
        {
            foreach (var card in its)
            {
                if (card.Read is not { } read)
                {
                    return new GameSavesShown(CardList.OplKey(card.Name), null, null, IsKnown: false);
                }

                if (Newest(read, game) is { } save)
                {
                    return new GameSavesShown(CardList.OplKey(card.Name), save.Folder, null);
                }
            }

            var (first, key) = (its[0], CardList.OplKey(its[0].Name));
            if (!CanTell(first.Read!))
            {
                return new GameSavesShown(key, null, null);
            }

            // A game may save under another ID than its disc's. On a card no other game uses they are its saves: the newest, and nothing is said.
            var alone = input.GamesUnread.Count == 0 && input.Games.All(each => each.Id == game || !(CardNames.IsNamed(each.NamedCard, first.Name) || CardNames.IsNamed(each.NamedCard2, first.Name)));
            return alone && Newest(first.Read!, null) is { } other ? new GameSavesShown(key, other.Folder, null)
                : Say(key, null, new CardNews(CardNewsKind.Info, CardTexts.NoSaveOnItsCard(title), string.Empty));
        }

        // A game without a card of its own saves on the memory cards in the PS2, and so does one whose card is gone.
        GameSavesShown OnMemoryCards()
        {
            for (var slot = 0; slot < input.Slots.Count; slot++)
            {
                if (input.Slots[slot] is not { } read)
                {
                    return new GameSavesShown(null, null, null, IsKnown: false);
                }

                if (Newest(read, game) is { } save)
                {
                    return Gone(CardList.SlotKey(slot), save.Folder) ?? new GameSavesShown(CardList.SlotKey(slot), save.Folder, null);
                }
            }

            // The row of the first card there; or of one Loadout can't read, which says so itself, and may hold its saves.
            var slots = input.Slots.ToList();
            var unread = slots.FindIndex(read => !CanTell(read!));
            var key = CardList.SlotKey(Math.Max(unread >= 0 ? unread : slots.FindIndex(read => read!.State != CardState.NoCard), 0));
            return Gone(key, null)
                ?? (unread >= 0 ? new GameSavesShown(key, null, null) : Say(key, null, new CardNews(CardNewsKind.Info, CardTexts.NoSaveOnThePs2(title), string.Empty)));
        }

        GameSavesShown? Gone(string key, string? folder) =>
            named.Count > 0 && oplListed ? Say(key, folder, new CardNews(CardNewsKind.Warn, CardTexts.ItsCardIsGone(title), CardTexts.GiveItANewOne)) : null;

        // With where its backups are; the news waits until those are known, the card doesn't.
        GameSavesShown Say(string key, string? folder, CardNews news) => backups is null
            ? new GameSavesShown(key, folder, null, IsKnown: false)
            : new GameSavesShown(key, folder, backups.Any(save => SaveNames.DiscIdOf(save.Folder) == game) ? news with { Detail = (news.Detail + " " + CardTexts.BackupsOfItsSaves).TrimStart() } : news);
    }

    // The newest save of a game, by the disc ID in its folder's name; of any game, null for none.
    private static SaveRow? Newest(CardRead read, DiscId? game) => read.Saves
        .Where(save => SaveNames.DiscIdOf(save.Folder) is { } id && (game is null || id == game))
        .OrderByDescending(save => save.Modified ?? DateTime.MinValue)
        .FirstOrDefault();

    // False for a card that may hold saves Loadout can't list.
    private static bool CanTell(CardRead read) => read.State != CardState.CantRead && !read.Unlisted;
}
