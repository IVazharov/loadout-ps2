using System.Buffers.Binary;
using System.Text;
using Loadout.Bay;
using Loadout.Vmc;

namespace Loadout.Cards;

/// <summary>A file that isn't a PS2 memory card Loadout can read, or a part of one that doesn't read whole.</summary>
public sealed class McFormatException(string message) : IOException(message);

/// <summary>
/// A file or folder on a card. <see cref="Name"/> holds the name's bytes one character each (Latin-1);
/// <see cref="Mode"/> is the entry's as the card keeps it, such as 0x8427 for a save's folder; <see cref="Size"/> is a
/// file's bytes, 0 for a folder; the times are UTC, and <see cref="BayWire.PathEpoch"/> for one that isn't a time.
/// </summary>
public sealed record McEntry(string Name, bool IsFolder, ushort Mode, long Size, DateTime Created, DateTime Modified);

/// <summary>
/// A PS2 memory card image, read from its file's bytes: 8, 16, 32 or 64 MB, with each page's ECC (PCSX2's .ps2 files) or
/// without (OPL's .bin cards). A damaged card opens as far as its superblock allows and lists as far as it reads;
/// <see cref="Check"/> says whether it is whole. The bytes must not change while this is in use.
/// </summary>
public sealed class McImage
{
    // The bytes of one save, or of a card, are at most these: more is a damaged card's entries giving the same clusters again
    // and again. (A multi-install's shared files count for each name.)
    private const long MostBytes = 64 * 1024 * 1024;

    private readonly byte[] _file;
    private readonly McListing _listing;

    private McImage(byte[] file, McListing listing)
    {
        _file = file;
        _listing = listing;
        Check = EccMatches() ? listing.Check : listing.Check with { Ok = false, Problem = listing.Check.Problem ?? McCheck.EccProblem };
    }

    /// <summary>The card's size without ECC: 8, 16, 32 or 64.</summary>
    public int Megabytes => _listing.Superblock.Megabytes;

    /// <summary>True when the file keeps 16 bytes of ECC after each page.</summary>
    public bool HasEcc => _listing.Superblock.HasEcc;

    /// <summary>The free room as the PS2's card driver (MCMAN) counts it, which Loadout Bay gives for a real card.</summary>
    public int FreeKb => _listing.FreeKb;

    /// <summary>The free room an empty card of this size has, as MCMAN counts it.</summary>
    public int TotalKb => _listing.TotalKb;

    /// <summary>Whether the card is whole, the ECC of all its pages too: one that isn't is only read.</summary>
    public McCheckResult Check { get; }

    /// <summary>
    /// Reads a card's file. Throws <see cref="McFormatException"/> for one that isn't a memory card: another size, or a
    /// superblock Loadout can't read the card by.
    /// </summary>
    public static McImage Open(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);

        // The source answers at once, so nothing waits here.
        return new McImage(file, McListing.ReadAsync(new BytesSource(file), CancellationToken.None).GetAwaiter().GetResult());
    }

    /// <summary>
    /// A card's file with each page's ECC, as PCSX2 keeps a card. One without (8, 16, 32 or 64 MB, as OPL keeps one) gets
    /// <see cref="McEcc"/>'s spare bytes after every page, an erased one's too; nothing of it is checked, so a damaged card is
    /// kept as it is. One that has them comes back as it is, in a new array. Throws <see cref="McFormatException"/> for a
    /// file of another size.
    /// </summary>
    public static byte[] WithEcc(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (McSuperblock.SizeOf(image.Length).Ecc)
        {
            return (byte[])image.Clone();
        }

        const int Stride = McLayout.PageBytes + McLayout.SpareBytes;
        var card = new byte[image.Length / McLayout.PageBytes * Stride];
        for (var page = 0; page < image.Length / McLayout.PageBytes; page++)
        {
            var data = image.AsSpan(page * McLayout.PageBytes, McLayout.PageBytes);
            data.CopyTo(card.AsSpan(page * Stride));
            McEcc.Compute(data, card.AsSpan((page * Stride) + McLayout.PageBytes, McLayout.SpareBytes));
        }

        return card;
    }

    /// <summary>
    /// A card's file without the spare bytes after each page, as OPL keeps a card: what <see cref="WithEcc"/> was given, of a file
    /// it gave them. Null for a file of a size that has none.
    /// </summary>
    internal static byte[]? WithoutEcc(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        const int Stride = McLayout.PageBytes + McLayout.SpareBytes;
        if (image.Length % Stride != 0)
        {
            return null;
        }

        var card = new byte[image.Length / Stride * McLayout.PageBytes];
        for (var page = 0; page < image.Length / Stride; page++)
        {
            image.AsSpan(page * Stride, McLayout.PageBytes).CopyTo(card.AsSpan(page * McLayout.PageBytes));
        }

        return card;
    }

    /// <summary>
    /// The files and folders of a folder in the card's order, "." and ".." left out: <c>""</c> is the root, and
    /// <c>folder/folder</c> a folder in another. Throws <see cref="DirectoryNotFoundException"/> for one that isn't there.
    /// </summary>
    public IReadOnlyList<McEntry> List(string folder) => _listing.List(folder);

    /// <summary>
    /// A file's bytes. Throws <see cref="FileNotFoundException"/> for one that isn't there, and
    /// <see cref="McFormatException"/> for one that doesn't read whole.
    /// </summary>
    public byte[] ReadFile(string path) => Read(_listing.FileAt(path));

    /// <summary>
    /// A save: a folder with its files and the folders in it. Throws <see cref="DirectoryNotFoundException"/> for one that
    /// isn't there, and <see cref="McFormatException"/> for one that doesn't read whole, so no file of it is left out.
    /// </summary>
    public SaveContent ReadSave(string folder)
    {
        var save = _listing.FolderAt(folder);
        CheckSize(save.Folder!);
        return ReadSave(save);
    }

    /// <summary>Everything on the card. Throws <see cref="McFormatException"/> as <see cref="ReadSave"/> does.</summary>
    public CardContents ReadAll()
    {
        CheckSize(_listing.Root);
        var (folders, files) = Read(_listing.Root);
        return new CardContents(folders, files);
    }

    /// <summary>The bytes of a top folder's files, those of the folders in it too, as their entries say. Throws as <see cref="ReadSave(string)"/> does.</summary>
    internal long SaveBytes(string folder) => CheckSize(_listing.FolderAt(folder).Folder!);

    // Throws before anything is read of a folder that doesn't read whole or that says it holds more than a card can; a card
    // listed without its saves (Ps2CardReader) tells by it, from the listing alone, whether a save would read whole.
    internal static long CheckSize(McFolder folder)
    {
        var bytes = 0L;
        var entries = 0L;
        var folders = new Stack<McFolder>([folder]);
        while (folders.TryPop(out var at))
        {
            if (!at.ReadsWhole)
            {
                throw new McFormatException("A folder on the card doesn't read whole.");
            }

            entries += at.Items.Count;
            bytes += at.Items.Sum(item => item.Entry.Size);
            if (bytes > MostBytes || entries > MostBytes / McLayout.EntryBytes)
            {
                throw new McFormatException("A folder on the card says it holds more than a card can.");
            }

            foreach (var item in at.Items.Where(item => item.Folder is not null))
            {
                folders.Push(item.Folder!);
            }
        }

        return bytes;
    }

    private SaveContent ReadSave(McItem folder)
    {
        var (folders, files) = Read(folder.Folder!);
        return new SaveContent(folder.Entry.Name, folder.Entry.Mode, folder.Entry.Created, folder.Entry.Modified, files) { Folders = folders };
    }

    private (IReadOnlyList<SaveContent> Folders, IReadOnlyList<SaveFile> Files) Read(McFolder folder) =>
        ([.. folder.Items.Where(item => item.Folder is not null).Select(ReadSave)], [.. folder.Items.Where(item => item.Folder is null).Select(ReadSaveFile)]);

    private SaveFile ReadSaveFile(McItem file) => new(file.Entry.Name, Read(file), file.Entry.Mode, file.Entry.Created, file.Entry.Modified);

    private byte[] Read(McItem file)
    {
        var clusters = _listing.ClustersOf(file);
        var data = new byte[file.Entry.Size];
        for (var i = 0; i < clusters.Count; i++)
        {
            var at = i * McLayout.ClusterBytes;
            McLayout.ReadCluster(_file, clusters[i], HasEcc).AsSpan(0, Math.Min(McLayout.ClusterBytes, data.Length - at)).CopyTo(data.AsSpan(at));
        }

        return data;
    }

    private bool EccMatches()
    {
        const int Stride = McLayout.PageBytes + McLayout.SpareBytes;
        for (var page = 0; HasEcc && page < _file.Length / Stride; page++)
        {
            if (!McEcc.MatchesOnCard(page, _file.AsSpan(page * Stride, Stride)))
            {
                return false;
            }
        }

        return true;
    }

    private sealed class BytesSource(byte[] file) : IMcSource
    {
        public long Length => file.Length;

        public Task<byte[]> ReadAsync(long offset, int length, CancellationToken ct) => Task.FromResult(file[(int)offset..((int)offset + length)]);
    }
}

/// <summary>
/// A PS2 memory card's layout: 512-byte pages, two to a 1 KiB cluster, 16 pages to an erase block; the superblock, the
/// clusters that list where the FAT lies (indirect FAT clusters), the FAT, the clusters files use, and the two backup blocks.
/// </summary>
internal static class McLayout
{
    internal const int PageBytes = 512;

    /// <summary>A page's ECC, in a file that keeps it.</summary>
    internal const int SpareBytes = 16;

    internal const int ClusterBytes = 1024;
    internal const int PagesPerCluster = ClusterBytes / PageBytes;
    internal const int PagesPerBlock = 16;
    internal const int ClustersPerBlock = PagesPerBlock / PagesPerCluster;
    internal const int FatEntriesPerCluster = ClusterBytes / 4;

    /// <summary>The superblock's lists of indirect FAT clusters and of bad blocks hold this many each.</summary>
    internal const int ListEntries = 32;

    /// <summary>What every byte of an erased page is, its spare bytes too.</summary>
    internal const byte Erased = 0xFF;

    internal const int EntryBytes = 512;
    internal const int EntriesPerCluster = ClusterBytes / EntryBytes;

    /// <summary>The most bytes of a name: its field holds 32, with a 0 after them.</summary>
    internal const int MostNameBytes = 31;

    // Entry modes, as Sony's memory card manager (MCMAN) sets them.
    internal const ushort Readable = 0x0001;
    internal const ushort Writable = 0x0002;
    internal const ushort Executable = 0x0004;
    internal const ushort File = 0x0010;
    internal const ushort Folder = 0x0020;
    internal const ushort Mode0400 = 0x0400;
    internal const ushort Hidden = 0x2000;
    internal const ushort Exists = 0x8000;

    // FAT entries: the top bit marks a used cluster, the others the next one in its chain.
    internal const uint InUse = 0x80000000;
    internal const uint FreeCluster = 0x7FFFFFFF;
    internal const uint EndOfChain = 0xFFFFFFFF;
    internal const uint BadCluster = 0xFFFFFFFD;

    /// <summary>The PS2 keeps memory card times in Japan time.</summary>
    internal static readonly TimeSpan JapanTime = TimeSpan.FromHours(9);

    internal static int ClusterStride(bool ecc) => PagesPerCluster * PageStride(ecc);

    internal static int PageStride(bool ecc) => ecc ? PageBytes + SpareBytes : PageBytes;

    /// <summary>A cluster's bytes, without ECC, from bytes that start at a cluster.</summary>
    internal static byte[] ReadCluster(ReadOnlySpan<byte> bytes, int cluster, bool ecc)
    {
        var data = new byte[ClusterBytes];
        for (var page = 0; page < PagesPerCluster; page++)
        {
            bytes.Slice((cluster * ClusterStride(ecc)) + (page * PageStride(ecc)), PageBytes).CopyTo(data.AsSpan(page * PageBytes));
        }

        return data;
    }

    /// <summary>A name's bytes, one character each, up to its first 0.</summary>
    internal static string ReadName(ReadOnlySpan<byte> entry)
    {
        var field = entry.Slice(64, 32);
        var end = field.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end >= 0 ? field[..end] : field);
    }

    /// <summary>A time in UTC; <see cref="BayWire.PathEpoch"/> for bytes that aren't a time.</summary>
    internal static DateTime ReadTime(ReadOnlySpan<byte> field)
    {
        var (second, minute, hour, day, month) = (field[1], field[2], field[3], field[4], field[5]);
        var year = BinaryPrimitives.ReadUInt16LittleEndian(field[6..]);
        return second < 60 && minute < 60 && hour < 24 && month is >= 1 and <= 12 && year is > 1 and <= 9999 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            ? new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc) - JapanTime
            : BayWire.PathEpoch;
    }

    /// <summary>Writes a UTC time as a card keeps it, to the second; one <see cref="ReadTime"/> wouldn't take as <see cref="BayWire.PathEpoch"/>.</summary>
    internal static void WriteTime(Span<byte> field, DateTime time)
    {
        var utc = time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : time;
        var japan = utc <= DateTime.MaxValue - JapanTime ? utc + JapanTime : DateTime.MinValue;
        if (japan.Year <= 1)
        {
            japan = BayWire.PathEpoch + JapanTime;
        }

        field[0] = 0;
        field[1] = (byte)japan.Second;
        field[2] = (byte)japan.Minute;
        field[3] = (byte)japan.Hour;
        field[4] = (byte)japan.Day;
        field[5] = (byte)japan.Month;
        BinaryPrimitives.WriteUInt16LittleEndian(field[6..], (ushort)japan.Year);
    }
}

/// <summary>A card's superblock, its first page: what it says of the card's layout.</summary>
internal sealed class McSuperblock
{
    private const byte Ps2Card = 2;

    private readonly HashSet<uint> _badBlocks;

    /// <summary>Throws <see cref="McFormatException"/> for a page that isn't the superblock of a card of that size.</summary>
    internal McSuperblock(byte[] page, int megabytes, bool ecc)
    {
        uint Word(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(page.AsSpan(offset));
        int Half(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(page.AsSpan(offset));

        if (!page.AsSpan().StartsWith("Sony PS2 Memory Card Format "u8))
        {
            throw new McFormatException("The file doesn't start as a PS2 memory card does.");
        }

        Megabytes = megabytes;
        HasEcc = ecc;
        CardClusters = megabytes * 1024 * 1024 / McLayout.ClusterBytes;
        BackupBlock1 = Word(64);
        BackupBlock2 = Word(68);

        // The clusters files use end before the backup blocks. The superblock gives how many they are, or, on a card that
        // Sony's older card driver formatted (format 1.1), where they end, counted from the card's start.
        var first = Word(52);
        var end = Math.Min((ulong)Math.Min(BackupBlock1, BackupBlock2) * McLayout.ClustersPerBlock, (ulong)CardClusters);
        var count = first < end ? Math.Min(Word(56), end - first) : 0;
        Root = Word(60);
        if (Half(40) != McLayout.PageBytes || Half(42) != McLayout.PagesPerCluster || Half(44) != McLayout.PagesPerBlock || Word(48) != CardClusters
            || first == 0 || count == 0 || Word(56) > CardClusters || Root >= count || page[336] != Ps2Card)
        {
            throw new McFormatException("The file's superblock isn't one of a PS2 memory card of its size.");
        }

        FirstCluster = (int)first;
        Clusters = (int)count;
        Indirect = [.. Enumerable.Range(0, McLayout.ListEntries).Select(i => Word(80 + (i * 4)))];
        _badBlocks = [.. Enumerable.Range(0, McLayout.ListEntries).Select(i => Word(208 + (i * 4)))];

        // As MCMAN counts at each card's detection: as many good clusters as a card of this size gives to files and folders.
        var good = 0;
        var allocatable = 0;
        for (; allocatable < Clusters && good < (CardClusters / 1000 * 1000) + 1; allocatable++)
        {
            good += IsBad(allocatable) ? 0 : 1;
        }

        Allocatable = allocatable;
    }

    internal int Megabytes { get; }

    internal bool HasEcc { get; }

    /// <summary>The card's clusters.</summary>
    internal int CardClusters { get; }

    /// <summary>The first cluster files use; the FAT and the entries count clusters from it.</summary>
    internal int FirstCluster { get; }

    /// <summary>How many clusters files use.</summary>
    internal int Clusters { get; }

    /// <summary>
    /// The clusters MCMAN takes room from, and counts free ones in, from the first that files use: up to the one that makes as
    /// many good ones as a card of this size gives to files and folders (8,001 on 8 MB, the root's first among them), the
    /// clusters of bad blocks among them.
    /// </summary>
    internal int Allocatable { get; }

    /// <summary>The root folder's first cluster.</summary>
    internal uint Root { get; }

    internal uint BackupBlock1 { get; }

    internal uint BackupBlock2 { get; }

    /// <summary>The clusters that list where the FAT lies, from the card's start.</summary>
    internal IReadOnlyList<uint> Indirect { get; }

    /// <summary>True when the two backup blocks are two blocks after the clusters files use.</summary>
    internal bool BackupBlocksFit => IsAfterFiles(BackupBlock1) && IsAfterFiles(BackupBlock2) && BackupBlock1 != BackupBlock2;

    /// <summary>The card's size in MB and whether it keeps ECC, by its file's size; throws <see cref="McFormatException"/> for another size.</summary>
    internal static (int Megabytes, bool Ecc) SizeOf(long length)
    {
        foreach (var megabytes in VmcImage.Sizes)
        {
            foreach (var ecc in new[] { false, true })
            {
                if (length == (long)megabytes * 1024 * 1024 / McLayout.ClusterBytes * McLayout.ClusterStride(ecc))
                {
                    return (megabytes, ecc);
                }
            }
        }

        throw new McFormatException("The file isn't the size of a PS2 memory card.");
    }

    /// <summary>True for a cluster (counted from the first that files use) in a block of the bad-block list.</summary>
    internal bool IsBad(int cluster) => _badBlocks.Contains((uint)((FirstCluster + cluster) / McLayout.ClustersPerBlock));

    private bool IsAfterFiles(uint block) =>
        block < CardClusters / McLayout.ClustersPerBlock && block * McLayout.ClustersPerBlock >= FirstCluster + Clusters;
}
