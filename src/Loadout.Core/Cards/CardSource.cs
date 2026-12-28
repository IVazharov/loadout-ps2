using Loadout.Bay;

namespace Loadout.Cards;

/// <summary>What kind of card a backup or a card job came from.</summary>
public enum CardSourceKind
{
    /// <summary>A memory card in a slot of a PS2 that gives its console key.</summary>
    Ps2Slot,

    /// <summary>OPL's game card on the PS2's hard disk.</summary>
    OplOnHdd,

    /// <summary>OPL's or NHDDL's game card on a USB stick or SD card on this PC.</summary>
    OplOnDrive,

    /// <summary>A PCSX2 memory card.</summary>
    Pcsx2,

    /// <summary>A card Loadout can't tell again: one of a PS2 that gives no console key, or a backup's file with no record.</summary>
    Unknown,
}

/// <summary>
/// The card a backup or a card job came from. <paramref name="Key"/> tells the card again: <c>"&lt;console key&gt;|1"</c> for
/// memory card 1 (<c>|2</c> for 2), <c>"&lt;console key&gt;|&lt;card name&gt;"</c> for OPL's game card on the PS2's hard disk,
/// <c>DriveTarget.Key + "|&lt;card name&gt;"</c> for one on a drive, the card's full path for PCSX2's, empty for
/// <see cref="CardSourceKind.Unknown"/>. The names are the ones of the moment, and change with the installed games:
/// <paramref name="Name"/> the heading's ("Memory card 1", "Kingdom Hearts II"), <paramref name="FileStem"/> the start of a
/// whole-card backup's file name ("Memory card 1", "OPL SLUS_210.05_0", "PCSX2 Mcd001"), <paramref name="SentenceName"/>
/// the one in a sentence ("memory card 1", "OPL's card for Kingdom Hearts II", "PCSX2's Mcd001"). Sources are compared with
/// <see cref="Is"/>, never by their names.
/// </summary>
public sealed record CardSource(CardSourceKind Kind, string Key, string Name, string FileStem, string SentenceName)
{
    /// <summary>The source of a backup's file with no record, such as one copied into the folder by hand.</summary>
    public static CardSource Unknown { get; } =
        new(CardSourceKind.Unknown, string.Empty, "A card Loadout doesn't know", "Memory card", "a card Loadout doesn't know");

    /// <summary>
    /// The memory card in <paramref name="slot"/> (0 or 1) of the PS2 with this console key, as the source of its backups:
    /// told again by the key and the slot (<c>"&lt;key&gt;|1"</c>), named "Memory card 1" and "memory card 1". A PS2 that gives
    /// no console key gives a card Loadout can't tell again (<see cref="CardSourceKind.Unknown"/>, no key), under the same
    /// names.
    /// </summary>
    public static CardSource OfSlot(string? consoleKey, int slot)
    {
        if (slot is not (0 or 1))
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "A memory card slot is 0 or 1.");
        }

        var number = slot == 0 ? "1" : "2";
        return string.IsNullOrEmpty(consoleKey)
            ? new CardSource(CardSourceKind.Unknown, string.Empty, "Memory card " + number, "Memory card " + number, "memory card " + number)
            : new CardSource(CardSourceKind.Ps2Slot, consoleKey + "|" + number, "Memory card " + number, "Memory card " + number, "memory card " + number);
    }

    /// <summary>
    /// OPL's or NHDDL's game card <paramref name="card"/> (its name without <c>.bin</c>) on <paramref name="drive"/>, the card
    /// of the game titled <paramref name="title"/>, as the source of its backups and card jobs: told again by the drive's key
    /// and the card's name, named "Kingdom Hearts II", "OPL SLUS_210.05_0" and "OPL's card for Kingdom Hearts II on USBSTICK
    /// (X:)".
    /// </summary>
    public static CardSource OfDrive(Drives.DriveTarget drive, string card, string title)
    {
        ArgumentNullException.ThrowIfNull(drive);
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(title);
        return new CardSource(CardSourceKind.OplOnDrive, drive.Key + "|" + card, title, "OPL " + card, "OPL's card for " + title + " on " + drive.Name + " (" + drive.Letter + ")");
    }

    /// <summary>
    /// A PCSX2 card as the source of its backups: told again by its full path, named "Mcd001", "PCSX2 Mcd001" and "PCSX2's
    /// Mcd001".
    /// </summary>
    public static CardSource OfPcsx2(Pcsx2Card card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return new CardSource(CardSourceKind.Pcsx2, card.Path, card.Name, "PCSX2 " + card.Name, "PCSX2's " + card.Name);
    }

    /// <summary>
    /// The slot of a memory card in the PS2, by its key's end: 0 for memory card 1, 1 for memory card 2; null for any other
    /// card, and for one that can't be told (of a PS2 that gives no console key).
    /// </summary>
    public int? Slot =>
        Kind != CardSourceKind.Ps2Slot ? null
        : Key.EndsWith("|1", StringComparison.Ordinal) ? 0
        : Key.EndsWith("|2", StringComparison.Ordinal) ? 1
        : null;

    /// <summary>The key of the PS2 the card is on, a memory card in it or OPL's on its hard disk, by its key's start; null for any other card.</summary>
    public string? ConsoleKey =>
        Kind is CardSourceKind.Ps2Slot or CardSourceKind.OplOnHdd && Key.IndexOf('|', StringComparison.Ordinal) is > 0 and var at ? Key[..at] : null;

    /// <summary>What the PS2 the card is on is called, where Loadout knows several; null for one PS2 alone and for a card on no PS2.</summary>
    public string? Ps2Of(SeveralPs2s? several) => several is not null && ConsoleKey is { } key ? several.NameOf(key) : null;

    /// <summary>
    /// The same card as a sentence about it on this PC names it where Loadout knows several PS2s: "memory card 1 of Living room", "OPL's card for Kingdom Hearts
    /// II on Living room". Only to show: a backup or a job is never kept with it, as the PS2 may be renamed.
    /// </summary>
    public CardSource On(SeveralPs2s? several) =>
        Ps2Of(several) is { } ps2 ? this with { SentenceName = SentenceName + (Kind == CardSourceKind.Ps2Slot ? " of " : " on ") + ps2 } : this;

    /// <summary>The name of OPL's card on the PS2's hard disk, its file's without <c>.bin</c>, by its key's end ("SLUS_210.05_0"); null for any other card.</summary>
    public string? OplCardName => Kind == CardSourceKind.OplOnHdd && Key.IndexOf('|', StringComparison.Ordinal) is >= 0 and var at ? Key[(at + 1)..] : null;

    /// <summary>
    /// True when <paramref name="other"/> is the same card: the same kind and key, whatever their names. Never for
    /// <see cref="CardSourceKind.Unknown"/>, which no card is matched to. A PCSX2 card's path matches in any case, as Windows'
    /// paths do.
    /// </summary>
    public bool Is(CardSource? other) =>
        other is not null
        && Kind != CardSourceKind.Unknown
        && other.Kind == Kind
        && string.Equals(other.Key, Key, Kind == CardSourceKind.Pcsx2 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
