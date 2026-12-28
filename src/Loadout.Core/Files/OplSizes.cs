using Loadout.Bay;

namespace Loadout.Files;

/// <summary>Which sizes a new partition for OPL can have, and which one the question starts on.</summary>
public static class OplSizes
{
    /// <summary>The smallest size recommended (<see cref="BestOf"/>).</summary>
    public const int Recommended = 1024;

    /// <summary>A new partition's zone, the unit its files take room in, whatever the zone of the one OPL uses.</summary>
    internal const int Zone = 8192;

    // What must stay free past everything counted: the folders' growth, and what a file in many pieces takes to list them.
    private const long Margin = 8L << 20;

    /// <summary>The sizes Loadout gives OPL's partition, in MB, smallest first.</summary>
    public static IReadOnlyList<int> All { get; } = [512, 1024, 2048, 4096, 8192];

    // The bytes free in a partition right after it is made, by its MB: one line to change for each once it is measured. Until then
    // its size less 1/256 of it, for PFS's own maps, and 8 MB, for its log and more.
    private static readonly Dictionary<int, long> Fresh = All.ToDictionary(megabytes => megabytes, megabytes => ((long)megabytes << 20) - ((long)megabytes << 12) - (8L << 20));

    /// <summary>The bytes free in a partition of one of <see cref="All"/>'s sizes right after it is made.</summary>
    public static long FreshFree(int megabytes) => Fresh[megabytes];

    /// <summary>
    /// The bytes a new partition must have for what is in OPL's now: the larger of what is in use there and what its files take in
    /// the new one's zones (<see cref="PlaceRoom.OfTree"/>), as a partition with smaller zones holds small files in less room; with
    /// <paramref name="updateRoom"/>, kept for Loadout Bay's next update, and 8 MB.
    /// </summary>
    public static long Needed(BayPlaceSpace now, BayTreeCount inside, long updateRoom)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(inside);
        ArgumentOutOfRangeException.ThrowIfNegative(updateRoom);
        return Math.Max(now.Total - now.Free, PlaceRoom.OfTree(inside, Zone)) + updateRoom + Margin;
    }

    /// <summary>
    /// The bytes free in a new partition of this size once OPL's files are in it, as the question tells them: with zones of the same
    /// size they take there what they take now, which is no guess.
    /// </summary>
    internal static long FreeAfter(int megabytes, BayPlaceSpace now, BayTreeCount inside) =>
        Math.Max(0, FreshFree(megabytes) - (now.Unit == Zone ? now.Total - now.Free : Needed(now, inside, 0) - Margin));

    /// <summary>
    /// The sizes offered, smallest first: those this hard disk can have (<see cref="CanBe"/>), that fit in one piece now, aren't the size <paramref name="partition"/> has, all its
    /// pieces together, and hold what is in it with <paramref name="wanted"/> bytes more, for what didn't fit. With
    /// <paramref name="onlyBigger"/>, for a message about missing room, none smaller than it is now.
    /// </summary>
    public static IReadOnlyList<int> Offered(
        BayPartitions disk, string partition, BayPlaceSpace now, BayTreeCount inside, long updateRoom, long wanted, bool onlyBigger)
    {
        ArgumentNullException.ThrowIfNull(disk);
        return [.. Holding(SizeOf(disk, partition), now, inside, updateRoom, wanted, onlyBigger).Where(megabytes => CanBe(disk, megabytes) && disk.FitsMegabytes.Contains(megabytes))];
    }

    /// <summary>
    /// Whether a new partition of this size can be on this hard disk at all: the PS2's driver makes one in one piece, and by the disk's
    /// size none is over <see cref="BayPartitions.MaxPieceMegabytes"/>, 1 GB on a 40 GB disk, however much is free.
    /// </summary>
    internal static bool CanBe(BayPartitions disk, int megabytes) => megabytes <= disk.MaxPieceMegabytes;

    /// <summary>The sizes that would hold it, whether the hard disk has room for one or not.</summary>
    internal static IEnumerable<int> Holding(int size, BayPlaceSpace now, BayTreeCount inside, long updateRoom, long wanted, bool onlyBigger)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(wanted);
        var needed = Needed(now, inside, updateRoom) + wanted;
        return All.Where(megabytes => megabytes != size && (!onlyBigger || megabytes > size) && FreshFree(megabytes) >= needed);
    }

    /// <summary>The MB a partition of the disk's list has in all its pieces; 0 for one that isn't there.</summary>
    internal static int SizeOf(BayPartitions disk, string partition) => disk.Partitions.FirstOrDefault(each => each.Name == partition)?.Megabytes ?? 0;

    /// <summary>
    /// The size recommended: the smallest from 1 GB up that <paramref name="holds"/> a memory card for each game without one, else 1 GB; null where that
    /// is the size OPL's partition has <paramref name="now"/>, or isn't offered. Each size offered leaves room for what didn't fit, so nobody who came for one memory card is given 512 MB and sent
    /// back for the next ones.
    /// </summary>
    public static int? BestOf(IReadOnlyList<int> offered, int now, Func<int, bool> holds)
    {
        ArgumentNullException.ThrowIfNull(offered);
        ArgumentNullException.ThrowIfNull(holds);
        var best = offered.Append(now).Where(megabytes => megabytes >= Recommended).Order().FirstOrDefault(holds, Recommended);
        return offered.Contains(best) ? best : null;
    }

    /// <summary>
    /// The size the question starts on: the one <paramref name="asked"/> for before, where it is a try again, else the one recommended
    /// (<see cref="BestOf"/>), else the smallest over <paramref name="now"/>, else the largest.
    /// </summary>
    public static int First(IReadOnlyList<int> offered, int now, int? best = Recommended, int? asked = null)
    {
        ArgumentNullException.ThrowIfNull(offered);
        if (offered.Count == 0)
        {
            throw new ArgumentException("No size is offered.", nameof(offered));
        }

        return asked is { } size && offered.Contains(size) ? size
            : best is { } recommended && offered.Contains(recommended) ? recommended
            : offered.Where(megabytes => megabytes > now).DefaultIfEmpty(offered.Max()).Min();
    }
}
