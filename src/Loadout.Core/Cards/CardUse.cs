using Loadout.Core;
using Loadout.Library;
using Loadout.Vmc;

namespace Loadout.Cards;

/// <summary>
/// The PS2's installed games as OPL's game cards are told by them: each with the cards its OPL settings name, and the titles of
/// those whose settings couldn't be read (<paramref name="Unread"/>), which are known as such and never dropped: while there is
/// one, no card can be said to be used by no game.
/// </summary>
public sealed record CardGames(IReadOnlyList<CardGame> Games, IReadOnlyList<string> Unread)
{
    /// <summary>
    /// Those of Installed Games' rows, or of a read of them with their cards (<see cref="Bay.BayMemoryCards.ReadStatusAsync"/>):
    /// an incomplete install uses no card and is left out; a game without its card's status, or whose disc ID isn't one, so
    /// whose settings file isn't known, is <see cref="Unread"/>.
    /// </summary>
    public static CardGames Of(IEnumerable<InstalledGameRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var games = new List<CardGame>();
        var unread = new List<string>();
        foreach (var row in rows.Where(row => !row.Incomplete))
        {
            var known = DiscId.TryParse(row.DiscId, out var id);
            if (known)
            {
                games.Add(Of(id, row, row.MemoryCard?.Card, row.MemoryCard?.Card2));
            }

            if (!known || row.MemoryCard is null)
            {
                unread.Add(NameOf(row));
            }
        }

        return new CardGames([.. games.DistinctBy(game => game.Id)], [.. unread.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// A row of Installed Games as a later read of the games (<paramref name="read"/>) found its cards, and its modes and
    /// transfer: the row itself when nothing of them changed, or that read doesn't have the game.
    /// </summary>
    public static InstalledGameRow Followed(InstalledGameRow row, IReadOnlyList<InstalledGameRow> read)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(read);
        return read.FirstOrDefault(now => now.PartitionName == row.PartitionName && now.DiscId == row.DiscId) is { } found
            && !(Same(row.MemoryCard, found.MemoryCard) && row.Opl == found.Opl)
            ? row with { MemoryCard = found.MemoryCard, Opl = found.Opl }
            : row;
    }

    /// <summary>
    /// The rows of Installed Games by the cards that are in OPL's <c>VMC</c> folder now, <paramref name="there"/>, as after a change of that
    /// folder on the Files tab: a card the settings name is there, with its size, or is missing. What the settings name stays.
    /// </summary>
    public static IReadOnlyList<InstalledGameRow> WithCards(IReadOnlyList<InstalledGameRow> rows, IReadOnlyList<(string Name, long Size, DateTime? Modified)> there)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(there);
        long? SizeOf(string? named) => there.Where(card => CardNames.IsNamed(named, card.Name)).Select(card => (long?)card.Size).FirstOrDefault();
        return [.. rows.Select(row =>
        {
            if (row.MemoryCard is not { } was)
            {
                return row;
            }

            var (first, second) = (was.Card is null ? null : SizeOf(was.Card), was.Card2 is null ? null : SizeOf(was.Card2));
            var now = was.Card is null ? was
                : first is not { } bytes ? was with { Kind = MemoryCardKind.Missing, Bytes = 0, SharedWith = null }
                : was with { Kind = MemoryCardKind.Present, Bytes = bytes, SharedWith = was.SharedWith ?? Sharing(rows, row, was.Card) };
            now = now with { Card2There = second is not null, Card2Bytes = second ?? 0 };
            return now == was ? row : row with { MemoryCard = now };
        })];
    }

    // The other games whose settings name a card in slot 1; null for none.
    private static List<string>? Sharing(IReadOnlyList<InstalledGameRow> rows, InstalledGameRow row, string card) =>
        rows.Where(other => other.DiscId != row.DiscId && string.Equals(other.MemoryCard?.Card, card, StringComparison.OrdinalIgnoreCase)).Select(other => other.Title).ToList()
            is { Count: > 0 } titles ? titles : null;

    // The same cards, the games that share one compared by their titles, as each read lists them anew.
    private static bool Same(MemoryCardStatus? one, MemoryCardStatus? other) =>
        one is null || other is null
            ? one is null && other is null
            : one with { SharedWith = null } == other with { SharedWith = null } && (one.SharedWith ?? []).SequenceEqual(other.SharedWith ?? [], StringComparer.Ordinal);

    /// <summary>An installed game with the cards its settings name.</summary>
    internal static CardGame Of(DiscId id, InstalledGameRow row, string? card, string? card2) => new(id, row.Title, card)
    {
        NamedCard2 = card2,
        OddStem = Bay.OplGameSettings.FileOf(row) is { } file && file != Bay.OplGameSettings.FileName(id) ? Path.GetFileNameWithoutExtension(file) : null,
    };

    /// <summary>The name of a game whose settings aren't known, in a sentence: its title, or of one whose header doesn't read, so that has none, "an installed game".</summary>
    internal static string NameOf(InstalledGameRow row) => row.Title == Bay.BayGame.UnreadableTitle ? "an installed game" : row.Title;
}

/// <summary>
/// One of OPL's game cards on the PS2's hard disk as a job left it (Delete this card…, Put it back): its name, its file's size,
/// null once it is gone, and the installed games whose settings name it now, by which Installed Games' rows are told without
/// reading the PS2 again (<see cref="Of"/>).
/// </summary>
public sealed record OplCardNow(string Card, long? Bytes, IReadOnlyList<CardUser> Users)
{
    /// <summary>The titles of the installed games whose settings couldn't be read now, as <see cref="CardUse.Unread"/>.</summary>
    public IReadOnlyList<string> Unread { get; init; } = [];

    /// <summary>True for a card put back, whose <see cref="Users"/> are those its backup knows of: a game whose settings named it all the time names it still.</summary>
    public bool Back { get; init; }

    /// <summary>The row of an installed game as the card is now: its Memory card column and who uses the card go by it. A game whose settings couldn't be read stays so.</summary>
    public InstalledGameRow Of(InstalledGameRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.MemoryCard is not { } was || !DiscId.TryParse(row.DiscId, out var id))
        {
            return row;
        }

        if (Unread.Contains(CardGames.NameOf(row)))
        {
            return row with { MemoryCard = null };
        }

        var name = Bay.BayWire.NameText(Card);
        bool Names(int slot) => Users.Any(user => user.Id == id && user.Slot == slot) || (Back && CardNames.IsNamed(slot == 0 ? was.Card : was.Card2, Card));
        var others = Users.Where(user => user.Id != id && user.Slot == 0).Select(user => user.Title).ToList();
        var now = Names(0) ? (Bytes is { } bytes ? new MemoryCardStatus(MemoryCardKind.Present, name, bytes, others.Count > 0 ? others : null) : new MemoryCardStatus(MemoryCardKind.Missing, name))
            : CardNames.IsNamed(was.Card, Card) ? MemoryCardStatus.None
            : was;
        var (card2, bytes2) = Names(1) ? (name, Bytes) : CardNames.IsNamed(was.Card2, Card) ? (null, null) : (was.Card2, was.Card2There ? was.Card2Bytes : (long?)null);
        return row with { MemoryCard = now with { Card2 = card2, Card2There = bytes2 is not null, Card2Bytes = bytes2 ?? 0 } };
    }
}

/// <summary>An installed game whose OPL settings name a card, and the slot they name it in (0 for slot 1, 1 for slot 2).</summary>
public sealed record CardUser(DiscId Id, string Title, int Slot);

/// <summary>
/// Who uses one of OPL's game cards on the PS2's hard disk: the installed games whose OPL settings name it, in either slot, A to
/// Z. "No game uses it" may be said only where it is known (<see cref="NoGame"/>): the games were read (<see cref="Known"/>) and
/// each one's settings were (<see cref="Unread"/>, by title).
/// </summary>
public sealed record CardUse(bool Known, IReadOnlyList<CardUser> Users, IReadOnlyList<string> Unread)
{
    /// <summary>True when it is known that no installed game's settings name the card.</summary>
    public bool NoGame => Known && Users.Count == 0 && Unread.Count == 0;

    /// <summary>The users as games, one in both slots once.</summary>
    public IReadOnlyList<CardUser> Games => [.. Users.DistinctBy(user => user.Id)];

    /// <summary>
    /// For a card no game's settings name: the installed game whose card it is by its name, as OPL names them ("Bionicle is
    /// installed, but OPL isn't set to use this card."); null for none, as once the game was removed.
    /// </summary>
    public string? Installed { get; init; }

    /// <summary>
    /// For such a card: true when <see cref="Installed"/>'s settings name no card in slot 1 and this is the one Give memory
    /// cards… then sets (<see cref="Bay.MemoryCardState.CardThere"/>).
    /// </summary>
    public bool CanBeGivenBack { get; init; }

    /// <summary>
    /// For a card whose game isn't installed: true when installing it with a memory card finds this one, as its name is the one
    /// OPL gives the game's card in slot 1.
    /// </summary>
    public bool FoundByAnInstall { get; init; }

    /// <summary>Who uses the card named <paramref name="cardName"/> (its file's name without <c>.bin</c>); <paramref name="games"/> null while they aren't read.</summary>
    public static CardUse Of(string cardName, CardGames? games)
    {
        ArgumentNullException.ThrowIfNull(cardName);
        if (games is null)
        {
            return new CardUse(false, [], []);
        }

        var users = new List<CardUser>();
        foreach (var game in games.Games.DistinctBy(game => game.Id))
        {
            users.AddRange(new[] { (Card: game.NamedCard, Slot: 0), (Card: game.NamedCard2, Slot: 1) }
                .Where(named => CardNames.IsNamed(named.Card, cardName))
                .Select(named => new CardUser(game.Id, game.Title, named.Slot)));
        }

        var use = new CardUse(true, [.. users.OrderBy(user => user.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(user => user.Slot)], games.Unread);
        if (users.Count > 0)
        {
            return use;
        }

        var group = CardNames.GroupOf(cardName);
        var own = games.Games.Where(game => CardNames.Same(game.OddStem, group) || CardNames.Same(game.Id.OplFileStem, group) || CardNames.Same(OplVmcGroups.GroupOf(game.Id.OplFileStem), group)).OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        bool IsSlotOnes(DiscId id) => CardNames.Same(OplVmcGroups.CardName(id), cardName);
        return own switch
        {
            [var first, ..] => use with { Installed = first.Title, CanBeGivenBack = first is { NamedCard: null, OddStem: null } && IsSlotOnes(first.Id) },
            _ => use with { FoundByAnInstall = DiscId.TryParse(group, out var disc) && IsSlotOnes(disc) },
        };
    }
}
