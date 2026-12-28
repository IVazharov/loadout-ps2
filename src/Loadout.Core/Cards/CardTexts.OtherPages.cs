using Loadout.Bay;
using Loadout.Library;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// What the other pages say of OPL's game cards where their room runs out or one is left behind, which is where Delete this card…
/// is needed.
/// </summary>
public static partial class CardTexts
{
    /// <summary>The button of Install's result and of Give memory cards… without room: it opens PS2 Setup's Memory cards tab on the first card no game uses.</summary>
    public const string OpenMemoryCards = "Open Memory cards";

    /// <summary>First in the menu of a game on Installed Games: the memory card it saves on, with its newest save selected (<see cref="GameSaves"/>).</summary>
    public const string ShowItsSaves = "Show its _saves";

    /// <summary>What <see cref="ShowItsSaves"/> does.</summary>
    public const string ShowItsSavesTip = "Opens the memory card this game saves on, in PS2 Setup.";

    /// <summary>Its news for a game whose own card holds no save of it.</summary>
    public static string NoSaveOnItsCard(string title) => "No save of " + title + " on its memory card yet";

    /// <summary>For a game without a card of its own, of which neither memory card in the PS2 holds a save.</summary>
    public static string NoSaveOnThePs2(string title) => "No save of " + title + " on the PS2's memory cards";

    /// <summary>For a game whose OPL settings name a card that isn't there, and what makes it one.</summary>
    public static string ItsCardIsGone(string title) => "The memory card for " + title + " isn't on the PS2";

    public const string GiveItANewOne = "Give memory cards… on Installed Games makes a new one.";

    /// <summary>While it isn't known which partition OPL uses, whose settings name the game's card: with that reason as its detail.</summary>
    public static string WhichCardIsntKnown(string title) => "Loadout can't tell which memory card " + title + " uses";

    /// <summary>What each of them ends with where this PC has backups of the game's saves.</summary>
    public const string BackupsOfItsSaves = "Some of its saves are in " + BackupsOnThisPc + ".";

    /// <summary>
    /// Give memory cards…'s text: a new card <paramref name="on"/> "the PS2's hard disk" or "E:", <paramref name="inSlot1"/> but for NHDDL
    /// alone, which has no slots. Games OPL groups on one card share it: the items say those.
    /// </summary>
    public static string GiveCardsBody(bool one, string on, bool inSlot1) =>
        (one ? "A new memory card on " : "New memory cards on ") + on + (inSlot1 ? ", in slot 1 for " : ", for ") + (one ? "that game. " : "those games. ")
        + "A game that has one keeps it, with its saves. 8 MB is right for every game; some take no other size.";

    /// <summary>
    /// What Give memory cards… does for one game, in its items: a new card of <paramref name="size"/> ("8 MB"), the card already there, the one
    /// its settings in <paramref name="setIn"/> ("OPL") name, null where two loaders read it, a new one in place of one that is gone, or the card of
    /// <paramref name="sharedWith"/>, the game above it in the list. The card's file is the item's tooltip.
    /// </summary>
    public static string GiveCardsItem(string title, GivenCard card, string size, string? setIn, string? sharedWith = null)
    {
        var set = setIn is null ? "set for it" : "set in " + setIn;
        return title + ": " + card switch
        {
            GivenCard.Kept => "keeps its card, with its saves",
            GivenCard.KeptAsSet => "keeps the card " + set,
            GivenCard.Shared => "shares " + sharedWith + "'s card, as OPL does for these games",
            GivenCard.NewForOneGone => "a new " + size + " card; the one " + set + " is gone",
            _ => "a new " + size + " card",
        };
    }

    private const string CardsTab = " PS2 Setup's Memory cards tab can delete ";

    /// <summary>
    /// A game that got no memory card of <paramref name="sizeMb"/> MB for want of room, in its row and in Logs: only what happened, and whether one of the
    /// smallest would have fitted (<paramref name="smallestFits"/>). What to do is said once, in the result (<see cref="InstallNoRoomForCard"/>).
    /// </summary>
    public static string InstallGotNoCard(int sizeMb, bool? smallestFits) =>
        "No memory card: " + (smallestFits == true && sizeMb > MemoryCardBatch.SmallestMb
            ? NoRoomForCard(sizeMb) + ", but an " + Count(MemoryCardBatch.SmallestMb) + " MB one fits."
            : NoRoomForCard(smallestFits == false ? MemoryCardBatch.SmallestMb : sizeMb) + ".");

    /// <summary>
    /// Why an install gave a game no card of <paramref name="sizeMb"/> MB, for want of room in OPL's partition, and how the game then gets
    /// one: full, or no room for one of that size where what is free isn't known (<paramref name="smallestFits"/>
    /// null), then to delete cards no game uses, only where there is one, or that every card there is used, where it is so
    /// (<paramref name="use"/>, null while that isn't known); or, where one of the smallest does fit, to give that. With <paramref name="bigger"/>,
    /// for the result whose link makes OPL's partition bigger, that way first, and alone where no card there may go.
    /// </summary>
    public static string InstallNoRoomForCard(int sizeMb, OplCardsInUse? use, bool? smallestFits, bool bigger = false)
    {
        const string GiveCards = "choose Give memory cards… on Installed Games.";
        if (smallestFits == true && sizeMb > MemoryCardBatch.SmallestMb)
        {
            return NoRoomForCard(sizeMb) + ", but an " + Count(MemoryCardBatch.SmallestMb) + " MB one fits: " + GiveCards;
        }

        return NoRoomForCard(smallestFits == false ? MemoryCardBatch.SmallestMb : sizeMb) + "." + (use is { Unused: > 0 }
            ? (bigger ? " Make it bigger, or delete cards no game uses on PS2 Setup's Memory cards tab. Then " : " Delete cards no game uses on PS2 Setup's Memory cards tab, then ") + GiveCards
            : bigger ? " Make it bigger, then " + GiveCards
            : use is { AllUsed: true } ? EveryCardUsed
            : string.Empty);
    }

    private const string EveryCardUsed = " Every card there is used by a game.";

    // OPL's partition full for the smallest card, else without room for one of that size, as a smaller one might fit.
    private static string NoRoomForCard(int sizeMb) =>
        "OPL's partition " + (sizeMb > MemoryCardBatch.SmallestMb ? "has no room for a " + Count(sizeMb) + " MB card" : "is full");

    /// <summary>
    /// Install's result for a game whose card the user chose to replace, where OPL's partition has no room for the new one of
    /// <paramref name="sizeMb"/> MB, the old one's counted: "OPL's partition has no room for a 64 MB card, so the old one stays, with
    /// its saves.", of several games' <paramref name="cards"/> "… so the old ones stay, with their saves.".
    /// </summary>
    public static string InstallOldCardStays(int sizeMb, int cards = 1) =>
        NoRoomForCard(sizeMb) + (cards == 1 ? ", so the old one stays, with its saves." : ", so the old ones stay, with their saves.");

    /// <summary>
    /// What follows why a game got no new card after Install deleted its old one to replace it: where that one's backup is, named as
    /// the tab lists it, the tab itself not named twice (<paramref name="tabSaid"/>: "on that tab"). The connection lost before Loadout Bay answered
    /// the delete (<paramref name="sure"/> false): the old card may be deleted.
    /// </summary>
    public static string InstallOldCardKept(WholeCardRecord backup, bool tabSaid, bool sure = true)
    {
        ArgumentNullException.ThrowIfNull(backup);
        return (sure ? "Its old card is deleted, and its backup is " : "Its old card may be deleted; its backup is ") + (tabSaid ? "on that tab" : "on PS2 Setup's Memory cards tab") + ", under WHOLE-CARD BACKUPS: "
            + WholeCardItemAt(backup.CardName, backup.Made) + ".";
    }

    /// <summary>
    /// Why Give memory cards… can't give the cards picked: "Needs 8 MB, but OPL's partition has 2 MB free." and what helps. A card
    /// bigger than the smallest (<paramref name="smallest"/> false), while one of the smallest fits (<paramref name="oneFits"/>): a
    /// smaller one, or fewer games. Else the cards no game uses, counted only where that is known (<paramref name="use"/>, null while
    /// it isn't); else fewer games, when more than one new card is needed (<paramref name="one"/> false) and one fits; else that every
    /// card there is used, where it is so; else nothing more.
    /// </summary>
    public static string GiveCardsNoRoom(string needed, string free, bool smallest, bool one, bool oneFits, OplCardsInUse? use) =>
        "Needs " + needed + ", but OPL's partition has " + free + " free."
        + (!smallest && oneFits ? CardsNoRoomNext(smallest, one, oneFits)
            : use is { Unused: > 0 } ? " No game uses " + Count(use.Unused) + " of the cards there:" + CardsTab + (use.Unused == 1 ? "it." : "them.")
            : (one || !oneFits) && use is { AllUsed: true } ? EveryCardUsed
            : CardsNoRoomNext(smallest, one, oneFits));

    /// <summary>Whether what helps then is on the Memory cards tab, so that the question has the button that opens it: cards to delete there.</summary>
    public static bool GiveCardsOpensCards(bool smallest, bool one, bool oneFits, OplCardsInUse? use) =>
        (smallest || !oneFits) && (use is { Unused: > 0 } || ((one || !oneFits) && use is { AllUsed: true }));

    /// <summary>
    /// What to choose instead when the new cards don't fit, after the figures, on any device's cards: " Choose a smaller card, or fewer
    /// games.", each part only where it can be done, so nothing for one card of the smallest size, nor where not even one such card fits
    /// (<paramref name="oneFits"/> false).
    /// </summary>
    public static string CardsNoRoomNext(bool smallest, bool one, bool oneFits) => (oneFits, smallest, one) switch
    {
        (false, _, _) or (_, true, true) => string.Empty,
        (_, true, false) => " Choose fewer games.",
        (_, false, true) => " Choose a smaller card.",
        _ => " Choose a smaller card, or fewer games.",
    };

    /// <summary>
    /// After games were <paramref name="removed"/>, what stays of their memory cards: "Its memory card stays too, with any saves
    /// on it. PS2 Setup's Memory cards tab can delete it." (the last sentence only where it can, <paramref name="canDelete"/>), of several cards "Their memory cards stay too, …", of one card among several games
    /// by its game, "Bionicle's memory card stays too, …". Only the cards there that none of the games installed
    /// <paramref name="still"/> uses, in either slot; null for none, and while one of those games' settings isn't known.
    /// </summary>
    public static string? CardsStay(IReadOnlyList<InstalledGameRow> removed, IEnumerable<InstalledGameRow> still, bool canDelete)
    {
        ArgumentNullException.ThrowIfNull(removed);
        ArgumentNullException.ThrowIfNull(still);
        var left = still.Where(row => !row.Incomplete).Select(row => row.MemoryCard).ToList();
        if (left.Contains(null))
        {
            return null;
        }

        var used = left.SelectMany(card => new[] { card!.Card, card.Card2 }).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cards = removed
            .SelectMany(row => new[]
            {
                (Card: row.MemoryCard is { Kind: MemoryCardKind.Present } first ? first.Card : null, row.Title),
                (Card: row.MemoryCard is { Card2There: true } second ? second.Card2 : null, row.Title),
            })
            .Where(each => each.Card is not null && !used.Contains(each.Card))
            .DistinctBy(each => each.Card, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var whose = removed.Count == 1 ? "Its" : cards.Count == 1 ? cards[0].Title + "'s" : "Their";
        return cards.Count switch
        {
            0 => null,
            1 => whose + " memory card stays too, with any saves on it." + (canDelete ? CardsTab + "it." : string.Empty),
            _ => whose + " memory cards stay too, with any saves on them." + (canDelete ? CardsTab + "them." : string.Empty),
        };
    }
}

/// <summary>What a game gets from Give memory cards….</summary>
public enum GivenCard
{
    /// <summary>A new card.</summary>
    New,

    /// <summary>The card of its name that is there already, with its saves.</summary>
    Kept,

    /// <summary>The card its settings name.</summary>
    KeptAsSet,

    /// <summary>A new card, as the one its settings name isn't there.</summary>
    NewForOneGone,

    /// <summary>The new card of another game of the list, as OPL groups them.</summary>
    Shared,
}
