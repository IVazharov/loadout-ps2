using Loadout.Bay;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>What a row of the places is.</summary>
public enum PlaceRowKind
{
    /// <summary>The USB stick, a memory card slot or a partition (<see cref="PlaceRow.Place"/>).</summary>
    Place,

    /// <summary>Under HARD DISK, in place of the partitions: they are still read, couldn't be, or their list is damaged.</summary>
    DiskList,

    /// <summary>Under HARD DISK, for a PS2 on which Loadout Bay found none.</summary>
    NoDisk,

    /// <summary>The PS2's own partitions folded into one row, which opens and closes.</summary>
    OwnPartitions,

    /// <summary>How many games there are; it opens Installed Games.</summary>
    Games,
}

/// <summary>
/// A row of the places, two lines: its <paramref name="Name"/>, and under it, muted, <paramref name="Detail"/>. The
/// <paramref name="Key"/> is the same after each read, so the row selected stays selected.
/// </summary>
public sealed record PlaceRow(string Key, PlaceRowKind Kind, string Name, string Detail, string Tip)
{
    /// <summary>The place selecting it opens; null for the other kinds.</summary>
    public Place? Place { get; init; }

    /// <summary>A partition as the disk lists it; null for the others.</summary>
    public BayPartition? Partition { get; init; }

    /// <summary>True for the rows under HARD DISK.</summary>
    public bool OnDisk { get; init; }

    /// <summary>
    /// The start of <see cref="Detail"/> that says what the place holds, to be cut where the row is too narrow; empty for none. The rest,
    /// <see cref="Room"/>, always shows.
    /// </summary>
    public string Holds { get; init; } = string.Empty;

    /// <summary><see cref="Detail"/> without <see cref="Holds"/> and the dot between them: the place's room, or what else it says.</summary>
    public string Room => Holds.Length == 0 ? Detail : Detail[(Holds.Length + FilesTexts.Between.Length)..];

    /// <summary>
    /// True for a row that opens its place, or shows its card, when it is selected; false for the two that leave what is shown: the PS2's
    /// own partitions, which open and close, and the games.
    /// </summary>
    public bool ShowsSomething => Kind is not (PlaceRowKind.OwnPartitions or PlaceRowKind.Games);

    /// <summary>True for a slot, port or hard disk with nothing in it.</summary>
    public bool Dim { get; init; }

    /// <summary>True for a partition Loadout only reads: a lock before its name.</summary>
    public bool Locked { get; init; }

    /// <summary>True for a partition under the opened row of the PS2's own ones.</summary>
    public bool Indented { get; init; }

    /// <summary>True when the second line is a warning (AppWarn).</summary>
    public bool Warns { get; init; }

    /// <summary>For the row of the PS2's own partitions, whether it is opened; null for any other.</summary>
    public bool? IsOpen { get; init; }

    /// <summary>For the row of the PS2's own partitions, those it stands for while it is folded; empty for any other, and while it is opened.</summary>
    internal IReadOnlyList<Place> Folded { get; init; } = [];

    /// <summary>
    /// What the list's side shows when it is selected, in place of a folder; null where a folder can be read, and for the two rows
    /// that show none (the PS2's own partitions, the games).
    /// </summary>
    public SetupCard? Card { get; init; }
}

/// <summary>
/// The heading above the partitions: <paramref name="Text"/>, or <paramref name="Narrow"/> where that is too long for the pane, its
/// tooltip, and whether its menu of partitions (<see cref="PlaceMenu"/>) shows.
/// </summary>
public sealed record DiskHeading(string Text, string Narrow, string Tip, bool HasMenu);

/// <summary>The Files tab's places.</summary>
public static class PlacesPane
{
    private const string Common = "__common";

    /// <summary>The heading HARD DISK, with the room FREE_SPACE tells, as Installed Games shows it; without a hard disk and before one is read it has no menu.
    /// <paramref name="reading"/> as <see cref="Rows"/> takes it.</summary>
    public static DiskHeading Heading(PlacesRead? places, bool reading = true)
    {
        var room = places is { Disk: not null, DiskFree: { } free } ? FilesTexts.HardDisk + " · " + FileSize.Text(free).ToUpperInvariant() + " FREE" : null;
        return new DiskHeading(
            room is null ? FilesTexts.HardDisk : room + " FOR GAMES", room ?? FilesTexts.HardDisk, HeadingTip(places, room is not null, reading), places is { Disk: not null } or { DiskError: not null });
    }

    // The room is only told of where it shows, and new partitions only where Loadout makes some.
    private static string HeadingTip(PlacesRead? places, bool hasRoom, bool reading) => places is null ? reading ? FilesTexts.StillReadsDisk : FilesTexts.DiskNotRead
        : places.Disk is not { } disk ? places.DiskError is { } error ? ListRow(places, error).Tip : FilesTexts.NoDiskTip
        : disk.ApaJail ? FilesTexts.Text(hasRoom ? FilesTexts.FreeForGames : string.Empty, FilesTexts.SharedDisk)
        : FilesTexts.Text(hasRoom ? FilesTexts.FreeForAll : string.Empty, FilesTexts.FilesInPartitions);

    /// <summary>
    /// The rows in their order: the stick, the two card slots, then under HARD DISK OPL's partition, the one it left last, <c>__common</c>, the others by
    /// name, the PS2's own folded into one row, each of them under it with <paramref name="ownOpen"/>, and the games. Left out are
    /// those without a name, and those that hold no files and that Loadout may not remove. Null <paramref name="places"/> are places
    /// still read: the setup's own look tells what is in then. A list of partitions that couldn't be read, and no hard disk, are one
    /// row in place of the partitions. Without <paramref name="reading"/> nothing reads the places, as after a Cancel: no row says that it is read.
    /// </summary>
    public static IReadOnlyList<PlaceRow> Rows(PlacesRead? places, FilesContext context, bool ownOpen, TransferTime? time = null, bool reading = true)
    {
        ArgumentNullException.ThrowIfNull(context);
        PlaceRow[] rows = [StickRow(places, context, time ?? new TransferTime()), CardRow(places, context, 0), CardRow(places, context, 1), .. DiskRows(places, context, ownOpen)];
        return places is not null || reading ? rows : [.. rows.Select(NotRead)];
    }

    private static PlaceRow NotRead(PlaceRow row) => row.Kind == PlaceRowKind.DiskList ? row with { Name = FilesTexts.RoomNotRead, Tip = FilesTexts.DiskNotRead }
        : row.Detail == FilesTexts.Reading ? row with { Detail = FilesTexts.RoomNotRead }
        : row;

    /// <summary>
    /// The place the tab opens: the one used last in this session where it can still be opened, else the USB stick, OPL's partition,
    /// memory card 1, memory card 2; the empty USB port where none can, whose card says what to do. One of the PS2's own partitions may be
    /// folded away: <see cref="OwnOpen"/> tells.
    /// </summary>
    public static Place Opens(PlacesRead places, FilesContext context, Place? last)
    {
        ArgumentNullException.ThrowIfNull(places);
        ArgumentNullException.ThrowIfNull(context);
        var rows = Rows(places, context, ownOpen: true).Where(row => row is { Place: not null, Card: null }).ToList();
        return rows.Find(row => row.Place == last)?.Place
            ?? rows.Find(row => row.Place == Place.Stick)?.Place
            ?? rows.Find(row => IsOpl(row.Place!, context))?.Place
            ?? rows.Find(row => row.Place!.Slot is not null)?.Place
            ?? Place.Stick;
    }

    /// <summary>
    /// Whether the row of the PS2's own partitions is opened (<see cref="Rows"/>) once <paramref name="opened"/> is the place shown: as it
    /// was, and also where that place is one of them. For each place that opens, however it does; a click on the row turns it.
    /// </summary>
    public static bool OwnOpen(PlacesRead? places, FilesContext context, Place opened, bool wasOpen)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(opened);
        return wasOpen || places?.Disk?.Partitions.Any(partition => Place.OfPartition(partition) == opened && IsOwn(partition, opened, context)) == true;
    }

    /// <summary>
    /// The row to show as selected for the place shown: its own, or the row of the PS2's own partitions where it is folded into that one;
    /// null for a place that isn't there any more (<see cref="NoFolder.Gone"/>).
    /// </summary>
    public static PlaceRow? RowOf(IReadOnlyList<PlaceRow> rows, Place shown)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.FirstOrDefault(row => row.Place == shown) ?? rows.FirstOrDefault(row => row.Folded.Contains(shown));
    }

    /// <summary>Whether a place is OPL's partition, whose name a disk finds in any case.</summary>
    internal static bool IsOpl(Place place, FilesContext context) =>
        place.Kind == PlaceKind.Partition && context.Setup.Info.OplPartition.Equals(place.Name, StringComparison.OrdinalIgnoreCase);

    internal static bool IsCommon(Place place) => place.Kind == PlaceKind.Partition && place.Name.Equals(Common, StringComparison.OrdinalIgnoreCase);

    /// <summary>What a place is called above its files and in the places: "USB stick in the PS2", "Memory card 1", "+OPL".</summary>
    internal static string Name(Place place) => place.Kind switch
    {
        PlaceKind.Stick => "USB stick in the PS2",
        PlaceKind.Partition => place.InWords,
        _ => FilesTexts.Capital(place.InWords),
    };

    /// <summary>A place's room: "3.8 MB free of 128 MB", or that it is still read, or wasn't.</summary>
    internal static string Room(Place place, PlacesRead? places) => Space(place, places) is { } space ? FilesTexts.FreeRoom(space) : NoRoomYet(place, places);

    /// <summary>What is in a memory card slot: by CARD_INFO, else by the page's own read.</summary>
    internal static BayCardKind CardIn(int slot, PlacesRead? places, FilesContext context) =>
        places?.Cards is { } cards ? cards[slot].Kind
        : (slot == 0 ? context.Setup.Card1 : context.Setup.Card2) ? BayCardKind.Ps2
        : context.Setup.CardSlots?.ElementAtOrDefault(slot)?.Kind ?? BayCardKind.None;

    private static BayPlaceSpace? Space(Place place, PlacesRead? places) => places?.Spaces.GetValueOrDefault(place.Root);

    private static string NoRoomYet(Place place, PlacesRead? places) => places?.SpacesUnread.Contains(place.Root) == true ? FilesTexts.RoomNotRead : FilesTexts.Reading;

    // What fits the row: a partition's size too, where nothing else is said of it.
    private static string FreeIn(Place place, PlacesRead? places) => Space(place, places) is { } space ? FilesTexts.FreeRoom(space.Free) : NoRoomYet(place, places);

    private static PlaceRow Row(Place place, string detail, string tip) => new(place.Root, PlaceRowKind.Place, Name(place), detail, tip) { Place = place };

    private static PlaceRow StickRow(PlacesRead? places, FilesContext context, TransferTime time)
    {
        var there = places?.StickIn ?? context.Setup.Stick;
        return there
            ? Row(Place.Stick, FreeIn(Place.Stick, places), FilesTexts.StickTip(Space(Place.Stick, places), time.Of(TransferWay.ToStick, 1L << 30, 1)))
            : Row(Place.Stick, FilesTexts.NoStick, FilesTexts.NoStickCard.Headline + ".") with { Dim = true, Card = FilesTexts.NoStickCard };
    }

    private static PlaceRow CardRow(PlacesRead? places, FilesContext context, int slot)
    {
        var (place, kind) = (Place.Card(slot), CardIn(slot, places, context));
        if (kind == BayCardKind.Ps2)
        {
            return Row(place, FreeIn(place, places), FilesTexts.CardTip(place, Space(place, places)));
        }

        var card = FilesTexts.NoCardCard(slot, kind);
        return Row(place, FilesTexts.CardDetail(kind), card.Headline + ".") with { Dim = kind == BayCardKind.None, Card = card };
    }

    private static IEnumerable<PlaceRow> DiskRows(PlacesRead? places, FilesContext context, bool ownOpen)
    {
        if (places?.Disk is not { } disk)
        {
            return
            [
                places is null ? new PlaceRow("disk", PlaceRowKind.DiskList, FilesTexts.Reading, string.Empty, FilesTexts.StillReadsDisk) { OnDisk = true }
                : places.DiskError is { } error ? ListRow(places, error)
                : new PlaceRow("disk", PlaceRowKind.NoDisk, FilesTexts.NoneFound, string.Empty, FilesTexts.NoDiskTip) { OnDisk = true, Dim = true, Card = FilesTexts.NoDiskCard },
            ];
        }

        var listed = disk.Partitions.Where(partition => partition.HoldsFiles || partition.MayRemove)
            .Select(partition => (Partition: partition, Place: Place.OfPartition(partition))).Where(each => each.Place is not null)
            .OrderBy(each => IsOpl(each.Place!, context) ? 0 : OplPane.SwitchTo(each.Place, places, context) is not null ? 1 : IsCommon(each.Place!) ? 2 : 3).ThenBy(each => each.Place!.InWords, StringComparer.OrdinalIgnoreCase)
            .ToLookup(each => IsOwn(each.Partition, each.Place!, context), each => PartitionRow(each.Partition, each.Place!, places, context));
        var own = listed[true].ToList();
        return
        [
            .. listed[false],
            .. own.Count == 0 ? [] : new[]
            {
                new PlaceRow("own", PlaceRowKind.OwnPartitions, FilesTexts.OwnPartitions(own.Count), FilesTexts.ReadOnly, FilesTexts.OwnPartitionsTip)
                {
                    OnDisk = true, Locked = true, IsOpen = ownOpen, Folded = ownOpen ? [] : [.. own.Select(row => row.Place!)],
                },
            },
            .. ownOpen ? own.Select(row => row with { Indented = true }) : [],
            new PlaceRow("games", PlaceRowKind.Games, FilesTexts.GamesRow(disk.Games), FilesTexts.OnInstalledGames, FilesTexts.GamesTip) { OnDisk = true },
        ];
    }

    private static PlaceRow ListRow(PlacesRead places, string error) => new(
        "disk", PlaceRowKind.DiskList, FilesTexts.ListRow, places.BrokenList is { } damaged ? FilesTexts.ListRowState(damaged) : FilesTexts.RoomNotRead,
        places.BrokenList is { } broken ? FilesTexts.ListDamaged(broken).Headline + "." : error)
    {
        OnDisk = true, Warns = true, Card = places.ListUnread ? FilesTexts.CheckListCard : FilesTexts.ListCard(places.BrokenList, error),
    };

    // The PS2's own and other programs' partitions, which are only read: folded into one row.
    private static bool IsOwn(BayPartition partition, Place place, FilesContext context) =>
        partition is { HoldsFiles: true, MayChange: false } && !IsOpl(place, context) && !IsCommon(place) && BayWire.IsPath(place.Root)
        && (partition.Name.StartsWith("__", StringComparison.Ordinal) || partition.Name.StartsWith("PP.", StringComparison.OrdinalIgnoreCase));

    private static PlaceRow PartitionRow(BayPartition partition, Place place, PlacesRead places, FilesContext context)
    {
        var byName = !BayWire.IsPath(place.Root);
        if (byName || !partition.HoldsFiles || Space(place, places) is { Opens: false })
        {
            return Row(place, FilesTexts.CantBeOpened, FilesTexts.PartitionTip(place, FilesTexts.CantOpenWhy(byName), string.Empty)) with
            {
                Partition = partition, OnDisk = true, Card = FilesTexts.CantOpenCard(place.InWords, byName, PartitionRemoval.Off(partition, context.Setup, places.Disk) is null),
            };
        }

        // Of one OPL left the size tells more than its free room: that is what it takes.
        var left = OplPane.AsWhat(place, places, context);
        var until = OplPane.Left(place, places, context)?.Until;
        var switches = FilesTexts.SwitchOplLink(place.InWords, FilesTexts.IsBack(place.Name, context.Setup.Info.OplPartition));
        var (holds, tip) = IsCommon(place) ? (FilesTexts.CommonHolds, FilesTexts.CommonTip)
            : OplLost.Holds(place, places) ? (FilesTexts.OplLostHolds, FilesTexts.OplLostTip)
            : IsOpl(place, context) ? (FilesTexts.OplHolds, FilesTexts.OplTip)
            : left switch
            {
                OplLeftAs.Copy => (FilesTexts.OplCopyHolds, FilesTexts.OplCopyTip(switches)),
                OplLeftAs.Backup => (FilesTexts.OldOplHolds, FilesTexts.OldOplTip(until, switches)),
                OplLeftAs.Before => (FilesTexts.OplBeforeHolds, FilesTexts.OplBeforeTip(until, switches)),
                OplLeftAs.Older => (FilesTexts.OlderOplHolds, FilesTexts.OlderOplTip(
                    OldOplRemoval.IsOld(place.Name, context.Setup.Info) ? OldOplRemoval.Off(partition, context, context.Start) is null : PartitionRemoval.Off(partition, context.Setup, places.Disk) is null)),
                _ => (string.Empty, string.Empty),
            };
        var room = !partition.MayChange ? FilesTexts.ReadOnly : left != OplLeftAs.None && holds != FilesTexts.OplLostHolds ? FilesTexts.PartitionSize(partition.Megabytes) : holds.Length > 0 ? FreeIn(place, places) : Room(place, places);
        return Row(
            place, holds.Length > 0 ? holds + FilesTexts.Between + room : room,
            FilesTexts.PartitionTip(place, partition.MayChange ? tip : FilesTexts.ReadOnlyFor(WhyReadOnly(partition, places)), partition.MayChange ? RoomTip(place, places) : string.Empty)) with
        {
            Holds = holds, Partition = partition, OnDisk = true, Locked = !partition.MayChange,
        };
    }

    private static string RoomTip(Place place, PlacesRead places) => Space(place, places) is null ? NoRoomYet(place, places) : Room(place, places) + ".";

    /// <summary>What is known of why a partition is only read before a folder of it is, whose listing has Loadout Bay's own reason; empty for nothing.</summary>
    internal static string WhyReadOnly(BayPartition partition, PlacesRead places) =>
        places.Disk is { ApaJail: true } ? FilesTexts.SharedDiskFiles : partition.MayRemove ? string.Empty : partition.Reason;
}
