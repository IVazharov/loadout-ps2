using System.Globalization;
using Loadout.Bay;
using Loadout.Images;

namespace Loadout.Library;

/// <summary>
/// One game on the PS2's hard disk, with the fields of its HDLoader game entry.
/// <see cref="Incomplete"/> marks a copy that stopped early. It has no header, so its title comes
/// from the title database or its partition name, and its sectors are 0.
/// </summary>
public sealed record InstalledGameRow(
    string PartitionName,
    string Title,
    string DiscId,
    byte CompatibilityModeFlags,
    byte TransferType,
    byte TransferMode,
    byte DiscType,
    uint Sectors,
    string? ArtPath = null,
    bool Incomplete = false,
    MemoryCardStatus? MemoryCard = null)
{
    /// <summary>The startup text of the game's header, by which OPL names the game's files (<see cref="Bay.OplGameSettings.FileOf"/>); null where it isn't known, as in a saved list.</summary>
    public string? Startup { get; init; }

    /// <summary>
    /// What OPL's settings file of the game says of its modes and transfer, as the last Connect read it; null where that isn't known: a saved
    /// list, a file that couldn't be read, an unfinished install, a game there twice with two files. The header's own
    /// (<see cref="CompatibilityModeFlags"/>, <see cref="TransferType"/>) is another tool's: OPL doesn't read it, so no column shows it.
    /// </summary>
    public OplModes? Opl { get; init; }

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Incomplete ? Title + ", incomplete install" : Title;

    /// <summary>The Memory card column: a dash, the card's size, or Missing; empty while the cards are unknown (a saved list).</summary>
    public string MemoryCardLabel => MemoryCard?.Label ?? "";

    /// <summary>The Memory card column's tooltip, or null while the cards are unknown.</summary>
    public string? MemoryCardDetail => MemoryCard?.Detail;

    /// <summary>True when the game could get a memory card: whole, and its card is none, missing, or not read yet.</summary>
    public bool CanGetMemoryCard => !Incomplete && MemoryCard?.Kind != MemoryCardKind.Present;

    /// <summary>The Modes column: the compatibility modes OPL has for the game, as the Game details panel numbers them; empty while they aren't known.</summary>
    public string ModesLabel => Opl is { } set ? Modes(set.Modes) : "";

    /// <summary>The Transfer column: how OPL reads the hard disk for the game, such as <c>UDMA 4</c>; empty while it isn't known.</summary>
    public string TransferLabel => Opl is { } set ? OplGameSettings.DmaLabels[set.Dma] : "";

    /// <summary>The installed size in GB (2^30 bytes, as the Bay counts), or a dash for an incomplete install.</summary>
    public string SizeLabel => Size(Sectors);

    /// <summary>The set bits as OPL's mode numbers, such as <c>1, 3</c>, or a dash when none is set.</summary>
    public static string Modes(byte flags) =>
        flags == 0
            ? "–"
            : string.Join(", ", Enumerable.Range(0, 8).Where(bit => (flags & (1 << bit)) != 0).Select(bit => (bit + 1).ToString(CultureInfo.InvariantCulture)));

    public static string Size(uint sectors) =>
        sectors == 0 ? "–" : (sectors * 2048.0 / (1L << 30)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";

    /// <summary>CD, CDDA or DVD, or a dash where the header doesn't say one, as for an unfinished install, which has none yet.</summary>
    public string DiscTypeLabel => DiscType switch
    {
        _ when Incomplete || DiscType == 0 => "–",
        HdlDiscTypes.Ps2Cd => "CD",
        HdlDiscTypes.Ps2CdDa => "CDDA",
        HdlDiscTypes.Ps2Dvd => "DVD",
        _ => "0x" + DiscType.ToString("X2", CultureInfo.InvariantCulture),
    };
}

/// <summary>The compatibility modes (one bit each, mode 1 in bit 0) and the transfer mode (<see cref="OplGameSettings.DmaLabels"/>'s index) OPL's settings give a game.</summary>
public sealed record OplModes(byte Modes, int Dma)
{
    public static OplModes Of(OplGameSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new OplModes(settings.CompatibilityModes, settings.Dma);
    }
}
