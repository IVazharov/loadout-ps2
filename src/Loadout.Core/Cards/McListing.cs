using System.Buffers.Binary;

namespace Loadout.Cards;

/// <summary>Where a card's file is read from, at offsets: a file on this PC or on the PS2.</summary>
public interface IMcSource
{
    long Length { get; }

    Task<byte[]> ReadAsync(long offset, int length, CancellationToken ct);
}

/// <summary>
/// A PS2 memory card read without its saves' contents: its superblock, the clusters that list where its FAT lies, the FAT,
/// its folders' clusters and its backup block's mark, each at its offset, tens of KB in all. It gives what
/// <see cref="McImage"/> gives for the whole file, but that its check looks at the ECC of the pages read alone. However its
/// entries lie, each of its clusters is followed and read once as a folder's.
/// </summary>
public sealed class McListing
{
    // Folders in folders are read to this depth: far past what a card has, but a damaged one could go on for as many as it
    // has clusters.
    private const int MostLevels = 64;

    private readonly Reader _reader;
    private readonly uint[] _fat;

    private McListing(Reader reader, uint[] fat, bool placesFit, bool cutWrite, McFolder root)
    {
        _reader = reader;
        _fat = fat;
        PlacesFit = placesFit;
        CutWrite = cutWrite;
        EccMatches = reader.EccMatches;
        Root = root;
        (FreeKb, TotalKb) = Room(reader.Superblock, fat);
        Check = McCheck.Of(this);
    }

    /// <summary>The free room as the PS2's card driver (MCMAN) counts it, which Loadout Bay gives for a real card.</summary>
    public int FreeKb { get; }

    /// <summary>The free room an empty card of this size has, as MCMAN counts it.</summary>
    public int TotalKb { get; }

    /// <summary>Whether the card is whole: one that isn't is only read.</summary>
    public McCheckResult Check { get; }

    internal McSuperblock Superblock => _reader.Superblock;

    /// <summary>The FAT's entry of each cluster files use, by the cluster's number from the first of them.</summary>
    internal IReadOnlyList<uint> Fat => _fat;

    /// <summary>True when the FAT and the backup blocks are where a card keeps them.</summary>
    internal bool PlacesFit { get; }

    /// <summary>True when the second backup block isn't erased: a write was cut short.</summary>
    internal bool CutWrite { get; }

    /// <summary>True when the ECC of each page read for the listing matches, or the card keeps none.</summary>
    internal bool EccMatches { get; }

    internal McFolder Root { get; }

    /// <summary>
    /// Reads a card's listing. Throws <see cref="McFormatException"/> for a file that isn't a memory card (another size, or
    /// a superblock Loadout can't read the card by) or that ends early.
    /// </summary>
    public static async Task<McListing> ReadAsync(IMcSource source, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        var (megabytes, ecc) = McSuperblock.SizeOf(source.Length);
        var reader = await Reader.StartAsync(source, megabytes, ecc, ct).ConfigureAwait(false);
        var superblock = reader.Superblock;

        // The FAT's clusters, by the clusters that list them. An entry of one that isn't on the card stays free, so a chain
        // that comes to it doesn't end.
        var fatClusters = (int)ClustersFor(superblock.Clusters, McLayout.FatEntriesPerCluster);
        var listClusters = superblock.Indirect.Take((int)ClustersFor(fatClusters, McLayout.FatEntriesPerCluster)).ToArray();
        var lists = await reader.ReadClustersAsync(listClusters, ct).ConfigureAwait(false);
        var fatPlaces = new uint[fatClusters];
        for (var i = 0; i < fatClusters; i++)
        {
            fatPlaces[i] = lists.TryGetValue(listClusters[i / McLayout.FatEntriesPerCluster], out var list) ? Word(list, i % McLayout.FatEntriesPerCluster * 4) : uint.MaxValue;
        }

        var parts = await reader.ReadClustersAsync(fatPlaces, ct).ConfigureAwait(false);
        var fat = new uint[superblock.Clusters];
        for (var i = 0; i < fat.Length; i++)
        {
            fat[i] = parts.TryGetValue(fatPlaces[i / McLayout.FatEntriesPerCluster], out var part) ? Word(part, i % McLayout.FatEntriesPerCluster * 4) : McLayout.FreeCluster;
        }

        uint[] places = [.. listClusters, .. fatPlaces];
        var placesFit = places.All(place => place > 0 && place < superblock.FirstCluster) && places.Distinct().Count() == places.Length && superblock.BackupBlocksFit;

        // MCMAN marks its second backup block (in its first page, and in its second once the first backup block holds the new
        // contents) before it writes a block of folders or the FAT, and erases the mark after: anything there is a write cut
        // short, whatever its form. The first backup block always keeps the last block's contents.
        var mark = (uint)Math.Min((ulong)superblock.BackupBlock2 * McLayout.ClustersPerBlock, uint.MaxValue);
        var marks = await reader.ReadClustersAsync([mark], ct).ConfigureAwait(false);
        var cutWrite = marks.TryGetValue(mark, out var pages) && pages.AsSpan().ContainsAnyExcept(McLayout.Erased);

        var root = await ReadFoldersAsync(reader, fat, ct).ConfigureAwait(false);
        return new McListing(reader, fat, placesFit, cutWrite, root);
    }

    /// <summary>
    /// The files and folders of a folder in the card's order, "." and ".." left out: <c>""</c> is the root, and
    /// <c>folder/folder</c> a folder in another. Throws <see cref="DirectoryNotFoundException"/> for one that isn't there.
    /// </summary>
    public IReadOnlyList<McEntry> List(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return [.. (folder.Length == 0 ? Root : FolderAt(folder).Folder!).Items.Select(item => item.Entry)];
    }

    /// <summary>
    /// A file's bytes, read from its clusters. Throws <see cref="FileNotFoundException"/> for one that isn't there, and
    /// <see cref="McFormatException"/> for one that doesn't read whole.
    /// </summary>
    public async Task<byte[]> ReadFileAsync(string path, CancellationToken ct)
    {
        var file = FileAt(path);
        var clusters = ClustersOf(file);
        var read = await _reader.ReadClustersAsync(clusters.Select(cluster => (uint)cluster), ct).ConfigureAwait(false);
        var data = new byte[file.Entry.Size];
        for (var i = 0; i < clusters.Count; i++)
        {
            var at = i * McLayout.ClusterBytes;
            read[(uint)clusters[i]].AsSpan(0, Math.Min(McLayout.ClusterBytes, data.Length - at)).CopyTo(data.AsSpan(at));
        }

        return data;
    }

    /// <summary>How many clusters hold a file's bytes or a folder's entries.</summary>
    internal static long ClustersFor(long count, int perCluster) => (count + perCluster - 1) / perCluster;

    internal McItem FileAt(string path) => ItemAt(path) is { Folder: null } file ? file : throw new FileNotFoundException("There is no such file on the card.");

    internal McItem FolderAt(string path) => ItemAt(path) is { Folder: not null } folder ? folder : throw new DirectoryNotFoundException("There is no such folder on the card.");

    /// <summary>The clusters a file's bytes are in, from the card's start; throws <see cref="McFormatException"/> for a file with fewer than its size needs.</summary>
    internal IReadOnlyList<int> ClustersOf(McItem file)
    {
        var needed = ClustersFor(file.Length, McLayout.ClusterBytes);
        var clusters = new List<int>();
        var seen = new HashSet<uint>();
        for (var cluster = file.First; clusters.Count < needed; cluster = _fat[cluster] & ~McLayout.InUse)
        {
            if (cluster >= _fat.Length || (_fat[cluster] & McLayout.InUse) == 0 || !seen.Add(cluster))
            {
                throw new McFormatException("A file on the card has fewer clusters than its size needs.");
            }

            clusters.Add(Superblock.FirstCluster + (int)cluster);
        }

        return clusters;
    }

    // The folders, level by level, so a level's clusters are read together. Of a folder's chain only what its entries need is
    // read, and one cluster more followed. A cluster is one folder's alone: a folder whose first cluster is another folder's is
    // that folder again for two in the root, as in a multi-install; deeper down, where it could hold itself, it isn't read.
    private static async Task<McFolder> ReadFoldersAsync(Reader reader, uint[] fat, CancellationToken ct)
    {
        var start = reader.Superblock.FirstCluster;
        var root = new McItem(new McEntry(string.Empty, true, 0, 0, default, default), reader.Superblock.Root, 0);
        var rootCluster = await reader.ReadClustersAsync([(uint)start + root.First], ct).ConfigureAwait(false);
        var rootCount = McFolder.CountOfRoot(rootCluster[(uint)start + root.First]);

        var first = new Dictionary<uint, McItem> { [root.First] = root };
        var again = new List<(McItem Folder, McItem? Same)>();
        var taken = new int[fat.Length];
        var followed = 0;
        var level = new List<McItem> { root };
        for (var levels = 0; level.Count > 0 && levels < MostLevels; levels++)
        {
            var chains = level.ConvertAll(folder => Follow(folder, folder == root ? rootCount : folder.Length));
            var wanted = chains.SelectMany(chain => chain.Read).Select(cluster => (uint)(start + cluster));
            var clusters = await reader.ReadClustersAsync(wanted, ct).ConfigureAwait(false);
            var inside = new List<McItem>();
            for (var i = 0; i < level.Count; i++)
            {
                var bytes = chains[i].Read.Select(cluster => clusters[(uint)(start + cluster)]).ToArray();
                var folder = McFolder.Read(chains[i].Chain, bytes, chains[i].Count);
                level[i].Folder = folder;
                inside.AddRange(folder.Items.Where(item => item.Entry.IsFolder));
            }

            level = [];
            foreach (var folder in inside)
            {
                if (first.TryAdd(folder.First, folder))
                {
                    level.Add(folder);
                }
                else
                {
                    var same = first[folder.First];
                    again.Add((folder, levels == 0 && same != root && same.Length == folder.Length ? same : null));
                }
            }
        }

        foreach (var (folder, same) in again.Concat(level.Select(folder => (folder, (McItem?)null))))
        {
            folder.Folder = same?.Folder ?? McFolder.Unread(Follow(folder, folder.Length).Chain);
        }

        return root.Folder!;

        (McChain Chain, IReadOnlyList<int> Read, long Count) Follow(McItem folder, long? count)
        {
            // A root that doesn't say how many entries it has, as it has no "." and "..", is read to its chain's end.
            var needs = count is { } entries ? ClustersFor(entries, McLayout.EntriesPerCluster) : fat.Length;
            var chain = McChain.Follow(fat, folder.First, needs + 1, taken, ++followed);
            return (chain, [.. chain.Clusters.Take((int)Math.Min(needs, fat.Length))], count ?? (long)chain.Clusters.Count * McLayout.EntriesPerCluster);
        }
    }

    private static (int Free, int Total) Room(McSuperblock superblock, uint[] fat)
    {
        // As MCMAN counts: up to the cluster that makes as many good ones as a card of this size gives to files and folders,
        // the root's first one among them.
        var limit = (superblock.Megabytes * 1024 / 1000 * 1000) + 1;
        var good = 0;
        var free = 0;
        for (var cluster = 0; cluster < fat.Length && good < limit; cluster++)
        {
            good += superblock.IsBad(cluster) ? 0 : 1;
            free += (fat[cluster] & McLayout.InUse) == 0 ? 1 : 0;
        }

        return (free, good - 1);
    }

    private McItem? ItemAt(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        McItem? item = null;
        var folder = Root;
        foreach (var name in path.Split('/'))
        {
            item = folder?.Items.FirstOrDefault(item => item.Entry.Name == name);
            folder = item?.Folder;
        }

        return item;
    }

    private static uint Word(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));

    // Reads a card's clusters, and looks at their ECC.
    private sealed class Reader
    {
        private readonly IMcSource _source;

        private Reader(IMcSource source, McSuperblock superblock, bool eccMatches)
        {
            _source = source;
            Superblock = superblock;
            EccMatches = eccMatches;
        }

        internal McSuperblock Superblock { get; }

        /// <summary>True while the ECC of each page read matches.</summary>
        internal bool EccMatches { get; private set; }

        internal static async Task<Reader> StartAsync(IMcSource source, int megabytes, bool ecc, CancellationToken ct)
        {
            var page = await ReadBytesAsync(source, 0, McLayout.PageStride(ecc), ct).ConfigureAwait(false);
            return new Reader(source, new McSuperblock(page, megabytes, ecc), !ecc || McEcc.MatchesOnCard(0, page));
        }

        /// <summary>The clusters of those that are on the card, by their numbers from its start; neighbours are read together.</summary>
        internal async Task<Dictionary<uint, byte[]>> ReadClustersAsync(IEnumerable<uint> clusters, CancellationToken ct)
        {
            var read = new Dictionary<uint, byte[]>();
            var wanted = clusters.Where(cluster => cluster < Superblock.CardClusters).Distinct().Order().ToArray();
            var stride = McLayout.ClusterStride(Superblock.HasEcc);
            for (var start = 0; start < wanted.Length;)
            {
                var count = 1;
                while (start + count < wanted.Length && wanted[start + count] == wanted[start] + count)
                {
                    count++;
                }

                var bytes = await ReadBytesAsync(_source, (long)wanted[start] * stride, count * stride, ct).ConfigureAwait(false);
                for (var i = 0; i < count; i++)
                {
                    var cluster = wanted[start] + (uint)i;
                    read[cluster] = McLayout.ReadCluster(bytes, i, Superblock.HasEcc);
                    for (var page = 0; Superblock.HasEcc && page < McLayout.PagesPerCluster; page++)
                    {
                        var at = ((i * McLayout.PagesPerCluster) + page) * (stride / McLayout.PagesPerCluster);
                        EccMatches &= McEcc.MatchesOnCard(((long)cluster * McLayout.PagesPerCluster) + page, bytes.AsSpan(at, stride / McLayout.PagesPerCluster));
                    }
                }

                start += count;
            }

            return read;
        }

        private static async Task<byte[]> ReadBytesAsync(IMcSource source, long offset, int length, CancellationToken ct)
        {
            var bytes = await source.ReadAsync(offset, length, ct).ConfigureAwait(false);
            return bytes.Length == length ? bytes : throw new McFormatException("The card's file ends early.");
        }
    }
}

/// <summary>An entry of a folder on a card: its first cluster, and its length (a file's bytes, a folder's entries).</summary>
internal sealed class McItem(McEntry entry, uint first, uint length)
{
    internal McEntry Entry { get; } = entry;

    internal uint First { get; } = first;

    internal uint Length { get; } = length;

    /// <summary>What a folder holds; null for a file.</summary>
    internal McFolder? Folder { get; set; }
}

/// <summary>A folder's clusters and what reads of its entries.</summary>
internal sealed class McFolder
{
    private const ushort ErasedMode = 0xFFFF;

    private McFolder(McChain chain, long count, string? problem, bool readsWhole, IReadOnlyList<McItem> items)
    {
        Chain = chain;
        Count = count;
        Problem = problem;
        ReadsWhole = readsWhole;
        Items = items;
    }

    /// <summary>Its clusters, with one more than its entries need where there is one.</summary>
    internal McChain Chain { get; }

    /// <summary>How many entries it says it has, deleted ones and its own two among them.</summary>
    internal long Count { get; }

    /// <summary>What of its entries isn't as MCMAN makes them, or null.</summary>
    internal string? Problem { get; }

    /// <summary>True when every entry it says it has reads, so <see cref="Items"/> leaves none out.</summary>
    internal bool ReadsWhole { get; }

    /// <summary>Its files and folders, deleted ones and its own two entries left out.</summary>
    internal IReadOnlyList<McItem> Items { get; }

    /// <summary>A folder that isn't read, as its clusters are another's or it is too deep: it lists as empty.</summary>
    internal static McFolder Unread(McChain chain) => new(chain, 0, problem: null, readsWhole: false, []);

    /// <summary>How many entries the root says it has, by its first cluster: its "." says it, as it has no entry; null without one.</summary>
    internal static long? CountOfRoot(byte[] cluster) => StartsWithOwnEntries(cluster) ? BinaryPrimitives.ReadUInt32LittleEndian(cluster.AsSpan(4)) : null;

    /// <summary>A folder by its clusters' bytes and how many entries it says it has.</summary>
    internal static McFolder Read(McChain chain, IReadOnlyList<byte[]> clusters, long count)
    {
        var room = clusters.Count * McLayout.EntriesPerCluster;
        var starts = room > 0 && count >= 2 && StartsWithOwnEntries(clusters[0]);
        var items = new List<McItem>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var unreadable = false;
        var repeated = false;
        for (var i = 0; i < Math.Min(count, room); i++)
        {
            var entry = clusters[i / McLayout.EntriesPerCluster].AsSpan(i % McLayout.EntriesPerCluster * McLayout.EntryBytes, McLayout.EntryBytes);
            var mode = BinaryPrimitives.ReadUInt16LittleEndian(entry);
            var name = McLayout.ReadName(entry);
            var own = name is "." or "..";
            if ((mode & McLayout.Exists) == 0 || (own && i < 2))
            {
                continue;
            }

            // Not its own two entries again, and a name, not a path: a "/" is between two names.
            var kind = mode & (McLayout.File | McLayout.Folder);
            if (own || mode == ErasedMode || kind is not (McLayout.File or McLayout.Folder) || name.Length == 0 || name.Contains('/', StringComparison.Ordinal))
            {
                unreadable = true;
                continue;
            }

            repeated |= !names.Add(name);
            var size = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);
            var read = new McEntry(name, kind == McLayout.Folder, mode, kind == McLayout.Folder ? 0 : size, McLayout.ReadTime(entry[8..]), McLayout.ReadTime(entry[24..]));
            items.Add(new McItem(read, BinaryPrimitives.ReadUInt32LittleEndian(entry[16..]), size));
        }

        var problem = !starts ? "A folder doesn't start with its own two entries."
            : unreadable ? "A folder has an entry that isn't one."
            : repeated ? "Two entries of a folder have the same name."
            : null;
        return new McFolder(chain, count, problem, readsWhole: starts && !unreadable && count <= room, items);
    }

    private static bool StartsWithOwnEntries(byte[] cluster) =>
        McLayout.ReadName(cluster) == "." && McLayout.ReadName(cluster.AsSpan(McLayout.EntryBytes)) == "..";
}

/// <summary>The clusters of a file or folder, counted from the first that files use, as far as they are followed.</summary>
internal sealed record McChain(IReadOnlyList<int> Clusters, McChainEnd End)
{
    /// <summary>
    /// Follows a chain from its first cluster (none is a file of 0 bytes) for at most so many clusters, marking each in
    /// <paramref name="taken"/> as the chain's (by its number, from 1), so no cluster is followed twice.
    /// </summary>
    internal static McChain Follow(IReadOnlyList<uint> fat, uint first, long most, int[] taken, int number)
    {
        var clusters = new List<int>();
        for (var cluster = first; cluster != McLayout.EndOfChain || clusters.Count > 0; cluster = fat[(int)cluster] & ~McLayout.InUse)
        {
            if (clusters.Count >= most)
            {
                return new McChain(clusters, McChainEnd.GoesOn);
            }

            if (cluster >= fat.Count)
            {
                return new McChain(clusters, McChainEnd.LeavesTheCard);
            }

            if ((fat[(int)cluster] & McLayout.InUse) == 0)
            {
                return new McChain(clusters, McChainEnd.ReachesAFreeCluster);
            }

            if (taken[cluster] != 0)
            {
                return new McChain(clusters, taken[cluster] == number ? McChainEnd.Loops : McChainEnd.MeetsAnother);
            }

            taken[cluster] = number;
            clusters.Add((int)cluster);
            if (fat[(int)cluster] == McLayout.EndOfChain)
            {
                break;
            }
        }

        return new McChain(clusters, McChainEnd.Ends);
    }
}

internal enum McChainEnd
{
    Ends,

    /// <summary>It has more clusters than were followed.</summary>
    GoesOn,

    Loops,

    /// <summary>It comes to a cluster that is another chain's.</summary>
    MeetsAnother,

    ReachesAFreeCluster,
    LeavesTheCard,
}
