using Loadout.Apps;
using Loadout.Bay;
using Loadout.Setup;

namespace Loadout.Files;

/// <summary>
/// A file or folder a copy puts in a place, in the order it does: the path of the folder it goes into (<see cref="Place.PathOf"/>),
/// a file's size, the size of the file it replaces (null for a new one), and of that file's older <c>.bak</c>, which the
/// commit deletes (null for none), and of an older <c>.part</c> beside it, as a copy cut short leaves, which goes as the file is
/// written (null for none). A folder that is there already is none.
/// </summary>
public sealed record RoomItem(string Folder, bool IsFolder, long Size, long? OldSize, long? OlderBakSize, long? OldPartSize = null);

/// <summary>The room a copy needs in a place, and the room there is for it.</summary>
public static class PlaceRoom
{
    // The most a name of up to 64 characters takes in its folder, rounded up: 224 bytes on exFAT, 192 on FAT32, 72 on PFS.
    private const long EntryBytes = 256;

    /// <summary>
    /// The bytes that must be free in <paramref name="place"/> for <paramref name="items"/>: the most any moment of the copy
    /// takes, in the order sent, each file whole beside the one it replaces, which stays as its <c>.bak</c>. A file takes its
    /// size in the place's units (<see cref="BayPlaceSpace.Unit"/>: a partition's zone, the stick's cluster), and on the hard
    /// disk one more for its own record, which FAT has none of; a folder takes two there and one on the stick; an older
    /// <c>.bak</c> gives back what it took once the new file is there, and an older <c>.part</c> before it is sent. Each folder
    /// written into also grows by its new names: 256 bytes for each item, more than any name takes, and for one more, the
    /// <c>.part</c> beside them. What a file in more than a hundred pieces takes to list them on the hard disk isn't counted.
    /// On a memory card it is <see cref="SetupSaver.CardNeedKb"/>'s count, by <paramref name="entries"/>: how many files and
    /// folders each folder holds now, by the path <see cref="RoomItem.Folder"/> has; one that isn't there yet needs none, and
    /// no other place uses them.
    /// </summary>
    public static long Need(Place place, BayPlaceSpace space, IReadOnlyList<RoomItem> items, IReadOnlyDictionary<string, int> entries)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(space);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(entries);
        return place.Slot is null ? InUnits(place, space, items) : OnCard(items, entries);
    }

    /// <summary>
    /// The bytes a copy may take in <paramref name="place"/>: what is free there, in OPL's partition without what Loadout keeps
    /// for Loadout Bay's next update (<see cref="AppInstaller.LoadoutBayUpdateRoom"/>); none in a partition that doesn't open.
    /// </summary>
    public static long Free(Place place, BayPlaceSpace space, SetupSnapshot setup)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(space);
        ArgumentNullException.ThrowIfNull(setup);
        if (!space.Opens)
        {
            return 0;
        }

        var opls = place.Kind == PlaceKind.Partition && place.Name.Equals(setup.Info.OplPartition, StringComparison.OrdinalIgnoreCase);
        return Math.Max(0, space.Free - (opls ? AppInstaller.LoadoutBayUpdateRoom(setup.Apps) : 0));
    }

    /// <summary>
    /// The most bytes a counted folder's files and folders take in a partition of zones of <paramref name="unit"/> bytes, by
    /// <see cref="Need"/>'s rules: where only their number and bytes are known, each file may take a zone more than its bytes fill.
    /// </summary>
    internal static long OfTree(BayTreeCount inside, int unit)
    {
        ArgumentNullException.ThrowIfNull(inside);
        long Units(long bytes) => (bytes + unit - 1) / unit;
        return (Units(inside.Bytes) + (2 * (inside.Files + inside.Folders)) + Units(EntryBytes * (inside.Files + (2 * inside.Folders) + 1)) + inside.Folders) * unit;
    }

    /// <summary>
    /// Whether a memory card has the room to give a file of <paramref name="size"/> bytes the name of a copy cut short and leave the
    /// <c>.bak</c> beside it (<see cref="BayWire.PathFlagCutCopy"/>): Loadout Bay takes the cut copy away first and then asks room as for a new file,
    /// so the card holds this one twice, as its <c>.part</c> and under the name, with a cluster for each one's entry.
    /// <paramref name="there"/> and <paramref name="part"/> are the bytes of the cut copy and of the <c>.part</c> there now, whose room is
    /// given back. A commit without the flag may take the <c>.bak</c>'s room, as <see cref="Need"/> counts it.
    /// </summary>
    internal static bool LeavesBak(BayPlaceSpace space, long size, long there, long part)
    {
        ArgumentNullException.ThrowIfNull(space);
        static long Kb(long bytes) => (bytes + 1023) / 1024;
        return (space.Free / 1024) + Kb(part) + Kb(there) >= (2 * Kb(size)) + 2;
    }

    private static long InUnits(Place place, BayPlaceSpace space, IReadOnlyList<RoomItem> items)
    {
        // A partition that doesn't open has no unit, and no room either (Free).
        long unit = Math.Max(1, space.Unit);
        long Units(long bytes) => (bytes + unit - 1) / unit;
        long record = place.Kind == PlaceKind.Partition ? 1 : 0;
        var used = items.GroupBy(item => item.Folder, StringComparer.Ordinal).Sum(folder => Units(EntryBytes * (folder.Count() + 1L)));
        long need = 0;
        foreach (var item in items)
        {
            used -= item.OldPartSize is { } part ? Units(part) + record : 0;
            used += (item.IsFolder ? 1 : Units(item.Size)) + record;
            need = Math.Max(need, used);
            if (!item.IsFolder && item is { OldSize: not null, OlderBakSize: { } older })
            {
                used -= Units(older) + record;
            }
        }

        return need * unit;
    }

    private static long OnCard(IReadOnlyList<RoomItem> items, IReadOnlyDictionary<string, int> entries)
    {
        // Far past any card, and past what CardNeedKb counts in: the files' own size says enough.
        var bytes = items.Sum(item => item.Size);
        if (bytes > 1L << 39)
        {
            return bytes;
        }

        var writes = items.Where(item => !item.IsFolder).Select(item => new SetupSaver.CardWrite(item.Folder, item.Size, item.OldSize, item.OlderBakSize, item.OldPartSize));
        return SetupSaver.CardNeedKb(items.Count(item => item.IsFolder), entries, writes) * 1024L;
    }
}
