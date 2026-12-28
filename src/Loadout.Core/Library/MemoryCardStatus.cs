using System.Globalization;

namespace Loadout.Library;

public enum MemoryCardKind
{
    /// <summary>The game's OPL settings name no memory card in slot 1.</summary>
    None,

    /// <summary>The settings name a card, and it is in OPL's VMC folder.</summary>
    Present,

    /// <summary>The settings name a card that is not in the VMC folder, so OPL can't use it.</summary>
    Missing,
}

/// <summary>
/// An installed game's virtual memory card as OPL sees it: the card slot 1 of the game's settings names,
/// and whether that card is in OPL's VMC folder. <paramref name="SharedWith"/> holds the titles of the
/// other installed games whose settings name the same card.
/// </summary>
public sealed record MemoryCardStatus(MemoryCardKind Kind, string? Card = null, long Bytes = 0, IReadOnlyList<string>? SharedWith = null)
{
    public static MemoryCardStatus None { get; } = new(MemoryCardKind.None);

    /// <summary>
    /// The card the settings name in slot 2, without <c>.bin</c>, whether it is in the VMC folder or not; null for none. Give
    /// memory cards… goes by slot 1 alone, and so does the column, but for a game with a card in slot 2 alone, which it shows; who uses
    /// a card counts both (<see cref="Loadout.Cards.CardUse"/>).
    /// </summary>
    public string? Card2 { get; init; }

    /// <summary>True when the card slot 2 names is in the VMC folder.</summary>
    public bool Card2There { get; init; }

    /// <summary>The size of the card slot 2 names, when it is in the VMC folder.</summary>
    public long Card2Bytes { get; init; }

    public bool IsShared => SharedWith is { Count: > 0 };

    /// <summary>What the Installed Games column shows: a dash, the card's size, or Missing; slot 2's card where slot 1 has none, saying so: "8 MB, slot 2".</summary>
    public string Label => Kind switch
    {
        MemoryCardKind.Present => SizeLabel(Bytes) + (IsShared ? ", shared" : ""),
        MemoryCardKind.Missing => "Missing",
        _ when Card2 is not null => (Card2There ? SizeLabel(Card2Bytes) : "Missing") + ", slot 2",
        _ => "–",
    };

    /// <summary>The column's tooltip: the card's file, and the games that share it, or why a card is missing; a card in slot 2 alone says its slot.</summary>
    public string Detail => Kind switch
    {
        MemoryCardKind.Present => "VMC/" + Card + ".bin" + (IsShared ? ", shared with " + string.Join(", ", SharedWith!) : ""),
        MemoryCardKind.Missing => "The game's OPL settings name VMC/" + Card + ".bin, which is not on the PS2. Give memory cards makes a new, empty one.",
        _ when Card2 is not null => (Card2There ? "VMC/" + Card2 + ".bin, in slot 2." : "The game's OPL settings name VMC/" + Card2 + ".bin in slot 2, which is not on the PS2.")
            + " Give memory cards makes one for slot 1.",
        _ => "No memory card. Give memory cards makes one.",
    };

    /// <summary>A card's size in whole MB, as OPL offers them: 8, 16, 32 or 64.</summary>
    public static string SizeLabel(long bytes) => (bytes >> 20).ToString(CultureInfo.InvariantCulture) + " MB";
}
