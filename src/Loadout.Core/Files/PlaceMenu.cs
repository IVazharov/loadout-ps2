using Loadout.Cards;

namespace Loadout.Files;

/// <summary>The Files tab's menus of partitions: the button beside HARD DISK, and a partition row's right-click.</summary>
public static class PlaceMenu
{
    /// <summary>
    /// Make partition…, OPL's own in between, and Remove partition…, this one for the place <paramref name="selected"/>, each on or with why it is off: while
    /// something runs or the places are read, without a list of the disk's partitions, on a disk shared with a PC's partitions, and by each one's own rule
    /// (<see cref="PartitionMaking.Off"/>, <see cref="PartitionRemoval.Off"/>, and <see cref="OldOplRemoval.Off"/> for one OPL left). OPL's are another size
    /// for its partition, and Finish while a change left something to do (<see cref="OplPane"/>), by <paramref name="held"/> too.
    /// </summary>
    public static IReadOnlyList<FileCommandState> Items(PlacesRead? places, FilesContext context, PlaceRow? selected, bool busy, OplHeld held = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return
        [
            State(FileCommand.MakePartition, "_Make partition…", NoList(places, busy) ?? PartitionMaking.Off(places!.Disk!, context.Setup)),
            OplPane.ChangeSize(FilesTexts.ChangeOplSizeItem, places, context, held, busy),
            .. Finish(places, context, busy, held, null),
            Remove(places, context, selected, busy),
        ];
    }

    /// <summary>
    /// A partition row's own menu: of the one OPL uses another size, of the last it left the switch back to it, of both and of an older one Finish where a
    /// change left that to do there, and of each Remove partition…; none for any other row.
    /// </summary>
    public static IReadOnlyList<FileCommandState> OfRow(PlaceRow row, PlacesRead places, FilesContext context, bool busy, OplHeld held = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(context);
        if (row is not { Partition: not null, Place: { } place })
        {
            return [];
        }

        var isOpls = PlacesPane.IsOpl(place, context);
        return
        [
            .. isOpls ? [OplPane.ChangeSize(FilesTexts.ChangeOplSizeItem, places, context, held, busy)] : Array.Empty<FileCommandState>(),
            .. OplPane.SwitchTo(place, places, context) is { } to
                ? [OplPane.Switch(FilesTexts.SwitchOplItem(place.InWords, FilesTexts.IsBack(to, context.Setup.Info.OplPartition)), to, places, context, held, busy)] : Array.Empty<FileCommandState>(),
            .. isOpls || OplPane.Left(place, places, context) is not null ? Finish(places, context, busy, held, isOpls ? null : place.Name) : [],
            Remove(places, context, row, busy),
        ];
    }

    // One item, or none.
    private static IEnumerable<FileCommandState> Finish(PlacesRead? places, FilesContext context, bool busy, OplHeld held, string? from) =>
        OplPane.Finish(FilesTexts.FinishOplItem, places, context, held, busy, from) is { } finish ? [finish] : [];

    private static FileCommandState Remove(PlacesRead? places, FilesContext context, PlaceRow? selected, bool busy) => State(
        FileCommand.RemovePartition, "Remove _partition…",
        NoList(places, busy) ?? (places!.Disk!.ApaJail ? FilesTexts.SharedDisk
            : selected?.Partition is { } partition
                ? OldOplRemoval.IsOld(partition.Name, context.Setup.Info) ? OldOplRemoval.Off(partition, context, context.Start) : PartitionRemoval.Off(partition, context.Setup, places.Disk) ?? OplLost.Off(selected.Place, places, context.Setup)
            : FilesTexts.SelectToRemove));

    private static string? NoList(PlacesRead? places, bool busy) => busy || places is null ? CardTexts.WaitForPage
        : places.Disk is not null ? null
        : places.DiskError is not { } error ? FilesTexts.NoHardDisk
        : places.BrokenList is not { } broken ? error
        : FilesTexts.IsRepairable(broken) ? FilesTexts.RepairFirst
        : FilesTexts.ListDamaged(broken).Headline + ".";

    private static FileCommandState State(FileCommand command, string label, string? off) => new(command, label, null, off is null, off);
}
