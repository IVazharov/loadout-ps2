using System.Globalization;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Vmc;

namespace Loadout.Cards;

/// <summary>An installed game, by its disc ID and title, and the OPL card its settings name in slot 1 (null for none).</summary>
public sealed record CardGame(DiscId Id, string Title, string? NamedCard)
{
    /// <summary>The OPL card its settings name in slot 2; null for none, and for a game on a drive, whose slot 2 isn't asked for.</summary>
    public string? NamedCard2 { get; init; }

    /// <summary>
    /// What OPL names the game's files by where its header's startup text isn't the usual one, such as <c>SLUS_210.05;</c>
    /// (<see cref="OplGameSettings.FileOf"/>); null for the usual one, by which Give memory cards… writes its settings.
    /// </summary>
    public string? OddStem { get; init; }
}

/// <summary>The names the card list gives OPL's game cards.</summary>
public static class CardNames
{
    private const string SlotTwo = "_1";

    /// <summary>What a slot-2 card's name adds to its game's title.</summary>
    public const string SlotTwoSuffix = " (slot 2)";

    /// <summary>
    /// An OPL game card's name, and the tooltip naming the games that share it (null unless several do): the title of the
    /// installed game whose OPL settings name it, in either slot, with several the first title (A to Z) and " (3 games)"; otherwise that of
    /// the installed game of the disc ID in its name, also where its settings name another card; otherwise the title
    /// Loadout knows for that disc ID, as of a game removed since; otherwise the installed games of its group (OPL's shared cards) the same
    /// way, those whose settings name another card left out; otherwise the card's own name as it reads. A slot-2 card (<c>_1</c>) adds
    /// " (slot 2)" to a title. While the games aren't read yet, <paramref name="games"/> is empty: the title by the disc ID,
    /// or the card's name. A game installed twice counts once.
    /// </summary>
    public static (string Name, string? SharedTip) OplCard(string cardName, IReadOnlyList<CardGame> games, Func<DiscId, string?> titleOf)
    {
        ArgumentNullException.ThrowIfNull(cardName);
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(titleOf);
        var slot = SlotOf(cardName);
        if (Named(games.Where(game => IsNamed(game.NamedCard, cardName) || IsNamed(game.NamedCard2, cardName)), slot) is { } named)
        {
            return named;
        }

        var group = GroupOf(cardName);
        if (DiscId.TryParse(group, out var disc))
        {
            if (Named(games.Where(game => game.Id == disc), slot) is { } installed)
            {
                return installed;
            }

            if (titleOf(disc) is { Length: > 0 } title)
            {
                return (title + slot, null);
            }
        }

        var inGroup = games.Where(game => (game.NamedCard is null || IsNamed(game.NamedCard, cardName)) && Same(OplVmcGroups.GroupOf(game.Id.OplFileStem), group));
        return Named(inGroup, slot) ?? (BayWire.NameText(cardName), null);
    }

    /// <summary>
    /// The names of the cards of one place (OPL's on the PS2's hard disk, or a drive's), as <see cref="OplCard"/> gives each; only
    /// where two would read alike, as of a game in two regions, each adds its region, "Bionicle (Europe)", by the first letters
    /// of its game's ID (the one in the card's name, else of the game whose settings name it); the same region twice, or one of
    /// another, its ID, "Bionicle (SLUS-20818)"; else its own name. So neither the list nor a question takes one for the other.
    /// A card <paramref name="apart"/> names is told by that also alone (<see cref="ToldApart"/>).
    /// </summary>
    public static IReadOnlyList<(string Name, string? SharedTip)> OplCards(IReadOnlyList<string> cards, IReadOnlyList<CardGame> games, Func<DiscId, string?> titleOf, IReadOnlyDictionary<string, string>? apart = null)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var by = ToldApart(cards, games, titleOf, apart ?? new Dictionary<string, string>());
        return [.. cards.Select(card =>
        {
            var (name, tip) = OplCard(card, games, titleOf);

            // Its file's name alone, as for a card of a game no one knows, tells it already.
            if (!by.TryGetValue(card, out var told) || name == BayWire.NameText(card))
            {
                return (name, tip);
            }

            var slot = SlotOf(card);
            var title = slot.Length > 0 && name.EndsWith(slot, StringComparison.Ordinal) ? name[..^slot.Length] : name;
            return (title + " (" + told + ")" + name[title.Length..], tip);
        })];
    }

    /// <summary>
    /// What tells the cards of one place apart, by each card's name: <paramref name="before"/>, what has told some apart so far, and
    /// for every other card that reads like another one its region, its game's ID, or its own name (<see cref="OplCards"/>). The card
    /// list keeps it while its cards are the same Connect's, so that a card that has shown its region keeps it when its twin is
    /// deleted, and it doesn't look as if nothing was.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ToldApart(
        IReadOnlyList<string> cards, IReadOnlyList<CardGame> games, Func<DiscId, string?> titleOf, IReadOnlyDictionary<string, string> before)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(before);
        var told = new Dictionary<string, string>(before, StringComparer.Ordinal);
        foreach (var alike in cards.GroupBy(card => OplCard(card, games, titleOf).Name, StringComparer.CurrentCultureIgnoreCase).Where(group => group.Count() > 1).Select(group => group.ToList()))
        {
            var ids = alike.Select(card => IdOf(card, games)).ToList();
            var regions = ids.Select(id => id is { } known ? RegionOf(known) : null).ToList();
            for (var i = 0; i < alike.Count; i++)
            {
                told.TryAdd(
                    alike[i],
                    regions[i] is { } region && regions.Count(other => other == region) == 1 ? region
                        : ids[i] is { } id && ids.Count(other => other == id) == 1 ? id.Canonical
                        : BayWire.NameText(alike[i]));
            }
        }

        return told;
    }

    // " (slot 2)" for a card OPL's name of which says slot 2.
    private static string SlotOf(string cardName) => cardName.EndsWith(SlotTwo, StringComparison.Ordinal) ? SlotTwoSuffix : string.Empty;

    // The disc ID of a card's game: the one its name holds, else of the first game whose settings name it; null for none.
    private static DiscId? IdOf(string cardName, IReadOnlyList<CardGame> games) =>
        DiscId.TryParse(GroupOf(cardName), out var id) ? id
        : games.Where(game => IsNamed(game.NamedCard, cardName) || IsNamed(game.NamedCard2, cardName)).OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase).FirstOrDefault()?.Id;

    // Where a game was sold, by its ID's first letters (SLUS, SCUS; SLES, SCES; SLPS, SLPM, SCPS); null for any other.
    private static string? RegionOf(DiscId id) => id.Region switch
    {
        "SLUS" or "SCUS" => "America",
        "SLES" or "SCES" => "Europe",
        "SLPS" or "SLPM" or "SCPS" => "Japan",
        _ => null,
    };

    // The first title and how many games, with the tooltip naming them, three at most; null for no game.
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
            [var first, var second, var third] => (Games(first, 3) + slot, first + ", " + second + " and " + third + " use it."),
            [var first, var second, ..] => (
                Games(first, titles.Count) + slot,
                first + ", " + second + " and " + (titles.Count - 2).ToString("N0", CultureInfo.InvariantCulture) + " more games use it."),
        };
    }

    private static string Games(string first, int count) => first + " (" + count.ToString("N0", CultureInfo.InvariantCulture) + " games)";

    /// <summary>The group in a card's name, <c>SLUS_210.05</c> of <c>SLUS_210.05_0</c>; null for a name without one.</summary>
    internal static string? GroupOf(string cardName) => cardName.LastIndexOf('_') is var underscore and >= 0 ? cardName[..underscore] : null;

    /// <summary>OPL's cards are files: the same name in any case is the same card; never for no name.</summary>
    internal static bool Same(string? one, string? other) => one is not null && string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a game's settings name this card: <paramref name="named"/> is their value as a person reads it, while the name of a card
    /// on the PS2's hard disk, <paramref name="cardName"/>, has its bytes one character each, so letters outside ASCII, which only a PC
    /// gives a card, differ in it (<see cref="BayWire.NameText"/>).
    /// </summary>
    internal static bool IsNamed(string? named, string cardName) => Same(named, cardName) || Same(named, BayWire.NameText(cardName));
}
