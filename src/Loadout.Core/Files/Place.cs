using System.Globalization;
using Loadout.Bay;

namespace Loadout.Files;

/// <summary>What a <see cref="Place"/> is.</summary>
public enum PlaceKind
{
    /// <summary>The USB stick in the PS2.</summary>
    Stick,

    /// <summary>The memory card in slot 1.</summary>
    Card1,

    /// <summary>The memory card in slot 2.</summary>
    Card2,

    /// <summary>A partition on the PS2's hard disk.</summary>
    Partition,
}

/// <summary>
/// A place on the PS2 the Files tab shows files of: the USB stick, a memory card or a partition. <see cref="Name"/> is a
/// partition's, its bytes one character each (Latin-1) as <see cref="BayPartition.Name"/> has them, and empty for the others;
/// make those with <see cref="Stick"/> and <see cref="Card"/>. A partition without a name is no place, as nothing can name it
/// (<see cref="OfPartition"/>).
/// </summary>
public sealed record Place(PlaceKind Kind, string Name)
{
    /// <summary>What a list of all the disk's partitions calls one without a name.</summary>
    public const string NoName = "A partition without a name";

    private const string PartitionDevice = "hdd0:";

    /// <summary>The USB stick in the PS2.</summary>
    public static Place Stick { get; } = new(PlaceKind.Stick, string.Empty);

    /// <summary>The memory card in <paramref name="slot"/>: 0 for memory card 1, 1 for memory card 2.</summary>
    public static Place Card(int slot) => slot switch
    {
        0 => new(PlaceKind.Card1, string.Empty),
        1 => new(PlaceKind.Card2, string.Empty),
        _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, "A memory card slot is 0 or 1."),
    };

    /// <summary>A partition of the disk's list, or null for one without a name.</summary>
    public static Place? OfPartition(BayPartition partition)
    {
        ArgumentNullException.ThrowIfNull(partition);
        return partition.Name.Length == 0 ? null : new(PlaceKind.Partition, partition.Name);
    }

    /// <summary>The memory card's slot (0 or 1), or null for another place.</summary>
    public int? Slot => Kind switch
    {
        PlaceKind.Card1 => 0,
        PlaceKind.Card2 => 1,
        _ => null,
    };

    /// <summary>
    /// Whether two names in a folder of the place that differ only in the case of their letters are two files there: on the
    /// hard disk and on a memory card, whose drivers compare a name's bytes. The USB stick's FAT finds a name in any case.
    /// The one place that says so, as <c>paths_tells_case</c> does in Loadout Bay.
    /// </summary>
    public bool TellsCase => Kind != PlaceKind.Stick;

    /// <summary>The place's top folder as a path names it: <c>mass0:/</c>, <c>mc0:/</c>, <c>hdd0:+OPL</c>.</summary>
    public string Root => Kind switch
    {
        PlaceKind.Stick => "mass0:/",
        PlaceKind.Card1 => "mc0:/",
        PlaceKind.Card2 => "mc1:/",
        _ => PartitionDevice + BayWire.EscapeName(Name),
    };

    /// <summary>The place in a sentence: "the USB stick", "memory card 1", "+OPL".</summary>
    public string InWords => Kind switch
    {
        PlaceKind.Stick => "the USB stick",
        PlaceKind.Partition => BayWire.NameText(Name),
        _ => "memory card " + (Slot!.Value + 1).ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// The path of what is at <paramref name="inner"/> in the place: a path from its top folder in the wire form
    /// (<see cref="BayWire.EscapeName"/>, <c>APPS/OPL</c>), empty for the top folder itself.
    /// </summary>
    public string PathOf(string inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        return inner.Length == 0 ? Root : Root.TrimEnd('/') + "/" + inner;
    }

    /// <summary>The place a path is in and the rest of it, as <see cref="PathOf"/> takes it; null for a path Loadout Bay doesn't take.</summary>
    public static (Place Place, string Inner)? Of(string ps2Path)
    {
        if (!BayWire.IsPath(ps2Path))
        {
            return null;
        }

        var parts = ps2Path.Split('/');
        var device = parts[0];
        var place = device.StartsWith(PartitionDevice, StringComparison.OrdinalIgnoreCase)
            ? new Place(PlaceKind.Partition, BayWire.UnescapeName(device[PartitionDevice.Length..]))
            : device.StartsWith("mass", StringComparison.OrdinalIgnoreCase) ? Stick
            : Card(device[2] - '0');
        return (place, string.Join('/', parts.Skip(1).Where(name => name.Length > 0)));
    }

    /// <summary>
    /// What a person reads for a path Loadout Bay takes: the file's or folder's own name ("BOOT.ELF"), or the place for its
    /// top folder ("the USB stick"); null for any other text.
    /// </summary>
    public static string? Named(string? ps2Path) =>
        ps2Path is null || Of(ps2Path) is not { } at ? null
        : at.Inner.Length == 0 ? at.Place.InWords
        : BayWire.NameText(BayWire.UnescapeName(at.Inner[(at.Inner.LastIndexOf('/') + 1)..]));

    /// <summary>
    /// The same with the folders it is in and the place, for words that are about one of those: "APPS/BOOT.ELF on the USB
    /// stick", "APPS/BOOT.ELF in +OPL", "the USB stick"; null for any other text.
    /// </summary>
    public static string? Located(string? ps2Path) =>
        ps2Path is null || Of(ps2Path) is not { } at ? null
        : at.Inner.Length == 0 ? at.Place.InWords
        : string.Join('/', at.Inner.Split('/').Select(name => BayWire.NameText(BayWire.UnescapeName(name))))
            + (at.Place.Kind == PlaceKind.Partition ? " in " : " on ") + at.Place.InWords;
}
