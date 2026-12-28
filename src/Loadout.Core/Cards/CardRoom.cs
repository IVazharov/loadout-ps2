namespace Loadout.Cards;

/// <summary>
/// The room saves take on a card, in KB (1 KB = 1,024 bytes, a card's cluster), as the PS2's card driver counts it: each file
/// in whole clusters, and a folder's entries, its own "." and ".." among them, two to a cluster.
/// </summary>
public static class CardRoom
{
    /// <summary>
    /// A save's KB: each file rounded up to 1 KB (a file of 0 bytes takes none), and the clusters of its folder's entries,
    /// "." and ".." with one for each file.
    /// </summary>
    public static int SaveKb(IReadOnlyList<(string Name, long Size)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return checked((int)(McListing.ClustersFor(2 + files.Count, McLayout.EntriesPerCluster)
            + files.Sum(file => McListing.ClustersFor(file.Size, McLayout.ClusterBytes))));
    }

    /// <summary>A save's KB as <see cref="SaveKb(IReadOnlyList{ValueTuple{string, long}})"/> counts it, with the folders inside it and theirs.</summary>
    public static int SaveKb(SaveContent save)
    {
        ArgumentNullException.ThrowIfNull(save);
        return checked((int)McChange.Room(save));
    }

    /// <summary>
    /// The KB a write of a save needs free: <see cref="SaveKb(IReadOnlyList{ValueTuple{string, long}})"/>, and on a memory
    /// card in the PS2 (<paramref name="realCard"/>) one cluster more, as Loadout Bay keeps one free beside a write.
    /// </summary>
    public static int NeededKb(IReadOnlyList<(string Name, long Size)> files, bool realCard) => SaveKb(files) + (realCard ? 1 : 0);

    /// <summary>
    /// The size of a card in MB, 8, 16, 32 or 64, from the KB its files and folders may take (<see cref="CardRead.TotalKb"/>, 8,000
    /// of an 8 MB one): the smallest that holds so many.
    /// </summary>
    public static int SizeMb(int totalKb) => totalKb <= 8 * 1024 ? 8 : totalKb <= 16 * 1024 ? 16 : totalKb <= 32 * 1024 ? 32 : 64;

    /// <summary>
    /// The KB a card image's root folder grows by when <paramref name="added"/> saves join the <paramref name="folders"/>
    /// entries it holds besides "." and "..": counted once for a plan, not once for each save.
    /// </summary>
    public static int RootKb(int folders, int added)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(folders);
        ArgumentOutOfRangeException.ThrowIfNegative(added);
        return checked((int)(McListing.ClustersFor(2L + folders + added, McLayout.EntriesPerCluster) - McListing.ClustersFor(2L + folders, McLayout.EntriesPerCluster)));
    }
}
