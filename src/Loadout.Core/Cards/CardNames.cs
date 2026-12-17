using System.Globalization;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Vmc;

namespace Loadout.Cards;

/// <summary>An installed game, by its disc ID and title, and the OPL card its settings name (null for none).</summary>
public sealed record CardGame(DiscId Id, string Title, string? NamedCard);

/// <summary>The names the card list gives OPL's game cards (the spec's "An OPL game card").</summary>
public static class CardNames
{
    private const string SlotTwo = "_1";

    /// <summary>What a slot-2 card's name adds to its game's title.</summary>
    public const string SlotTwoSuffix = " (slot 2)";

    /// <summary>
    /// An OPL game card's name, and the tooltip naming the games that share it (null unless several do): the title of the
    /// installed game whose OPL settings name it, with several the first title (A to Z) and " (3 games)"; otherwise the title
    /// Loadout knows for the disc ID in its name; otherwise the installed games of its group (OPL's shared cards) the same
    /// way, those whose settings name another card left out; otherwise the card's own name as it reads. A slot-2 card (<c>_1</c>) adds
    /// " (slot 2)" to a title. While the games aren't read yet, <paramref name="games"/> is empty: the title by the disc ID,
    /// or the card's name. A game installed twice counts once.
    /// </summary>
    public static (string Name, string? SharedTip) OplCard(string cardName, IReadOnlyList<CardGame> games, Func<DiscId, string?> titleOf)
    {
        ArgumentNullException.ThrowIfNull(cardName);
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(titleOf);
        var slot = cardName.EndsWith(SlotTwo, StringComparison.Ordinal) ? SlotTwoSuffix : string.Empty;
        if (Named(games.Where(game => Same(game.NamedCard, cardName)), slot) is { } named)
        {
            return named;
        }

        var underscore = cardName.LastIndexOf('_');
        var group = underscore < 0 ? null : cardName[..underscore];
        if (group is not null && DiscId.TryParse(group, out var disc) && titleOf(disc) is { Length: > 0 } title)
        {
            return (title + slot, null);
        }

        var inGroup = games.Where(game => (game.NamedCard is null || Same(game.NamedCard, cardName)) && Same(OplVmcGroups.GroupOf(game.Id.OplFileStem), group));
        return Named(inGroup, slot) ?? (BayWire.NameText(cardName), null);
    }

    // The first title and how many games, with the tooltip naming them; null for no game.
    private static (string Name, string? SharedTip)? Named(IEnumerable<CardGame> found, string slot)
    {
        var titles = found
            .DistinctBy(game => game.Id)
            .Select(game => game.Title)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return titles switch
        {
            [] => null,
            [var only] => (only + slot, null),
            [var first, var second] => (Games(first, 2) + slot, first + " and " + second + " use it."),
            [var first, var second, ..] => (
                Games(first, titles.Count) + slot,
                first + ", " + second + " and " + (titles.Count - 2).ToString("N0", CultureInfo.InvariantCulture) + (titles.Count == 3 ? " more game" : " more games") + " use it."),
        };
    }

    private static string Games(string first, int count) => first + " (" + count.ToString("N0", CultureInfo.InvariantCulture) + " games)";

    // OPL's cards are files: the same name in any case is the same card.
    private static bool Same(string? one, string? other) => one is not null && string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
