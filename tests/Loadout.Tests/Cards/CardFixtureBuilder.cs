using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Loadout.Cards;

/// <summary>The ways <see cref="CardFixtureBuilder.Damaged"/> changes a card that PCSX2 wrote.</summary>
public enum Damage
{
    /// <summary>A copy that stopped part way: the file has its whole size, its rest is zeros.</summary>
    CutShort,

    /// <summary>A file's last cluster leads back to its first.</summary>
    ChainLoops,

    /// <summary>A file's second cluster is another file's.</summary>
    ClusterInTwoChains,

    BadSuperblock,

    /// <summary>A file's size needs more clusters than it has.</summary>
    SizeDisagrees,

    /// <summary>A cluster marked used that no file or folder has.</summary>
    FreeCountWrong,

    /// <summary>MCMAN's second backup block says the block its first one holds wasn't written whole.</summary>
    CutWriteInBackupBlock,

    /// <summary>A delete that stopped after the entry was marked: the file's cluster is still marked used.</summary>
    DeletedEntryMidFolder,

    /// <summary>A folder whose first two entries are gone.</summary>
    NoDotEntries,

    /// <summary>Two of FreeMcBoot's folders share their clusters, which is whole.</summary>
    MultiInstall,

    /// <summary>The same for two ordinary saves.</summary>
    SharedBetweenSaves,
}

/// <summary>
/// The committed cards (CardFixtures, made in PCSX2 by MCMAN: see its SOURCE.txt), the saves on them, and the same cards
/// changed in place: entries, FAT entries and the superblock, with each changed page's ECC. Tests only; it writes no card
/// of its own.
/// </summary>
internal static class CardFixtureBuilder
{
    public const string Save1 = "BASLUS-99901LOADOUT1";
    public const string Save2 = "BASLUS-99902LOADOUT2";
    public const string Save3 = "BASLUS-99903LOADOUT3";
    public const string LongName = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123";

    private static readonly Lazy<byte[]> EmptyCard = new(() => Unzipped("pcsx2-empty-8mb.ps2.gz"));
    private static readonly Lazy<byte[]> SavesCard = new(() => Unzipped("pcsx2-saves-8mb.ps2.gz"));

    /// <summary>An 8 MB card formatted by MCMAN, with ECC.</summary>
    public static byte[] Empty => (byte[])EmptyCard.Value.Clone();

    /// <summary>The same with <see cref="TheSaves"/> on it, written by MCMAN.</summary>
    public static byte[] Saves => (byte[])SavesCard.Value.Clone();

    /// <summary>The three saves on <see cref="Saves"/>, as they were written.</summary>
    public static IReadOnlyList<SaveContent> TheSaves { get; } =
    [
        At(Save(Save1, "Loadout test 1", ("list.ico", 1000), ("data.bin", 1025)), Utc(2026, 11, 20, 10, 0), Utc(2026, 11, 27, 14, 5)),
        At(Save(Save2, "Loadout test 2", ("empty.dat", 0), (LongName, 3000)), Utc(2026, 10, 12, 19, 2), Utc(2026, 10, 12, 19, 2)),
        At(
            Save(Save3, "Loadout test 3", ("f1.bin", 2000), ("f2.bin", 2000), ("f3.bin", 2000), ("f4.bin", 2000), ("f5.bin", 2000)),
            Utc(2026, 11, 2, 10, 11),
            Utc(2026, 11, 3, 9, 40)),
    ];

    /// <summary>
    /// A save whose n-th file (from 1) holds (k * 7 + n) &amp; 0xFF at byte k, but one named icon.sys of 964 bytes, which is
    /// an icon.sys with the title, naming list.ico as its three icons. Its times are fixed.
    /// </summary>
    public static SaveContent Save(string folder, string title, params (string Name, int Size)[] files) => new(
        folder,
        0x8427,
        Utc(2026, 11, 20, 10, 0),
        Utc(2026, 11, 27, 14, 5),
        [
            .. files.Select((file, index) => new SaveFile(
                file.Name,
                file is { Name: "icon.sys", Size: 964 } ? IconSys(title) : Pattern(file.Size, index + 1),
                0x8417,
                Utc(2026, 11, 20, 10, 0),
                Utc(2026, 11, 27, 14, 5))),
        ]);

    /// <summary>The card without the 16 spare bytes of each page, as OPL keeps one.</summary>
    public static byte[] WithoutEcc(byte[] image)
    {
        var plain = new byte[image.Length / 528 * 512];
        for (var page = 0; page < image.Length / 528; page++)
        {
            image.AsSpan(page * 528, 512).CopyTo(plain.AsSpan(page * 512));
        }

        return plain;
    }

    /// <summary>The card with the ECC of each page in 16 spare bytes after it, those of a page of 0xFF erased too.</summary>
    public static byte[] WithEcc(byte[] plain)
    {
        var image = new byte[plain.Length / 512 * 528];
        for (var page = 0; page < plain.Length / 512; page++)
        {
            var bytes = plain.AsSpan(page * 512, 512);
            bytes.CopyTo(image.AsSpan(page * 528));
            var spare = image.AsSpan((page * 528) + 512, 16);
            if (bytes.ContainsAnyExcept((byte)0xFF))
            {
                McEcc.Compute(bytes, spare);
            }
            else
            {
                spare.Fill(0xFF);
            }
        }

        return image;
    }

    /// <summary>
    /// An empty card with a folder "D" in its root whose chain of so many clusters holds two entries in each, one in two of
    /// them the folder's own at first, each pointing at another cluster of the chain: folders, or files of one byte.
    /// </summary>
    public static byte[] Tangle(int clusters, bool folders, bool loops)
    {
        const int Chain = 2; // after the root's two
        var card = new CardEditor(WithoutEcc(Empty));
        card.SetFat(0, 0x80000000 | 1);
        card.SetFat(1, 0xFFFFFFFF);
        card.SetLength((card.AllocOffset, 0, 0, 0), 3);
        card.WriteEntry(card.AllocOffset + 1, 0, 0x8427, (uint)clusters * 2, Chain, 0, "D");
        for (var i = 0; i < clusters; i++)
        {
            card.SetFat(Chain + i, 0x80000000 | (uint)(Chain + i + 1));
            for (var slot = 0; slot < 2; slot++)
            {
                var at = (i * 2) + slot;
                var name = at switch { 0 => ".", 1 => "..", _ => $"E{at}" };
                var target = (uint)(Chain + (at * 7 % clusters));
                card.WriteEntry(card.AllocOffset + Chain + i, slot, folders || at < 2 ? (ushort)0x8427 : (ushort)0x8417, folders ? (uint)clusters * 2 : 1, target, 0, name);
            }
        }

        card.SetFat(Chain + clusters - 1, loops ? 0x80000000 | Chain : 0xFFFFFFFF);
        return card.Image;
    }

    /// <summary>
    /// An empty card whose root, of so many clusters, names one folder SYS-CONF of as many in every entry; its files are of 0
    /// bytes and none is FreeMcBoot's uninstall file.
    /// </summary>
    public static byte[] ManySharedFolders(byte[] empty, int clusters)
    {
        var card = new CardEditor(empty);
        var root = (card.AllocOffset, 0, 0u, 0u);
        card.SetLength(root, (uint)clusters * 2);
        for (var i = 0; i < clusters; i++)
        {
            card.SetFat(i, i + 1 < clusters ? 0x80000000 | (uint)(i + 1) : 0xFFFFFFFF);
            card.SetFat(clusters + i, i + 1 < clusters ? 0x80000000 | (uint)(clusters + i + 1) : 0xFFFFFFFF);
            for (var slot = 0; slot < 2; slot++)
            {
                var at = (i * 2) + slot;
                var own = at switch { 0 => ".", 1 => "..", _ => null };
                if (own is null)
                {
                    card.WriteEntry(card.AllocOffset + i, slot, 0x8427, (uint)clusters * 2, (uint)clusters, 0, "SYS-CONF");
                }

                card.WriteEntry(card.AllocOffset + clusters + i, slot, own is null ? (ushort)0x8417 : (ushort)0x8427, 0, own is null ? 0xFFFFFFFF : 0, 0, own ?? $"F{at}");
            }
        }

        return card.Image;
    }

    /// <summary>A copy of the card with <see cref="TheSaves"/> (with ECC or without), changed as the kind says.</summary>
    public static byte[] Damaged(byte[] image, Damage kind)
    {
        var card = new CardEditor(image);
        var list = card.Find($"{Save1}/list.ico");
        var data = card.Find($"{Save1}/data.bin");
        var longName = card.Find($"{Save2}/{LongName}");
        switch (kind)
        {
            case Damage.CutShort:
                card.ZeroFrom(card.AllocOffset + (int)card.Find(Save3).First);
                break;
            case Damage.ChainLoops:
                card.SetFat((int)(card.Fat((int)data.First) & 0x7FFFFFFF), 0x80000000 | data.First);
                break;
            case Damage.ClusterInTwoChains:
                var second = (int)(card.Fat((int)data.First) & 0x7FFFFFFF);
                card.SetFat(second, 0x7FFFFFFF);
                card.SetFat((int)data.First, 0x80000000 | card.Chain(longName.First)[2]);
                break;
            case Damage.BadSuperblock:
                card.Write(0, 0, "Sony PS1"u8);
                break;
            case Damage.SizeDisagrees:
                card.SetLength(list, 5000);
                break;
            case Damage.FreeCountWrong:
                card.SetFat(100, 0xFFFFFFFF);
                break;
            case Damage.CutWriteInBackupBlock:
                // MCMAN writes the block's number to its second backup block, the block's new contents to the first, then
                // the number again (to the second page): here it was cut before it wrote the block itself.
                Span<byte> number = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(number, 0x80000000 | 6);
                card.Write(card.BackupBlock2 * 8, 0, number);
                card.Write(card.BackupBlock2 * 8, 512, number);
                break;
            case Damage.DeletedEntryMidFolder:
                card.SetMode(list, (ushort)(card.Mode(list) & 0x7FFF));
                break;
            case Damage.NoDotEntries:
                var folder = card.AllocOffset + (int)card.Find(Save2).First;
                card.Write(folder, 0, new byte[1024]);
                break;
            case Damage.MultiInstall:
                card.Rename(Save1, "BIEXEC-SYSTEM");
                card.Rename(Save2, "BAEXEC-SYSTEM");
                card.Share("BIEXEC-SYSTEM", "BAEXEC-SYSTEM");
                break;
            case Damage.SharedBetweenSaves:
                card.Share(Save1, Save2);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }

        return card.Image;
    }

    private static SaveContent At(SaveContent save, DateTime created, DateTime modified) => save with
    {
        Created = created,
        Modified = modified,
        Files = [.. save.Files.Select(file => file with { Created = created, Modified = modified })],
    };

    private static DateTime Utc(int year, int month, int day, int hour, int minute) => new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static byte[] Pattern(int size, int file) => [.. Enumerable.Range(0, size).Select(k => (byte)((k * 7) + file))];

    private static byte[] IconSys(string title)
    {
        var icon = new byte[964];
        "PS2D"u8.CopyTo(icon);
        Encoding.ASCII.GetBytes(title).CopyTo(icon, 192);
        foreach (var name in new[] { 260, 324, 388 })
        {
            "list.ico"u8.CopyTo(icon.AsSpan(name));
        }

        return icon;
    }

    private static byte[] Unzipped(string name)
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Cards", "CardFixtures", name));
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var bytes = new MemoryStream();
        gzip.CopyTo(bytes);
        return bytes.ToArray();
    }
}

/// <summary>
/// A copy of one of <see cref="CardFixtureBuilder"/>'s cards, changed in place: its own small reader of entries and the FAT
/// (it doesn't use <see cref="McImage"/>, which it tests), and the ECC of each page it changes.
/// </summary>
internal sealed class CardEditor
{
    private const int FirstFatCluster = 9;

    private readonly int _pageStride;

    public CardEditor(byte[] image)
    {
        Image = (byte[])image.Clone();
        _pageStride = image.Length % 528 == 0 ? 528 : 512;
        AllocOffset = BinaryPrimitives.ReadInt32LittleEndian(Read(0, 52, 4));
        BackupBlock2 = BinaryPrimitives.ReadInt32LittleEndian(Read(0, 68, 4));
    }

    public byte[] Image { get; }

    public int AllocOffset { get; }

    public int BackupBlock2 { get; }

    /// <summary>An entry by its path, its place (the cluster from the card's start and the byte in it) and where it points.</summary>
    public (int Cluster, int Offset, uint First, uint Length) Find(string path)
    {
        var first = 0u;
        var count = BinaryPrimitives.ReadUInt32LittleEndian(Read(AllocOffset, 4, 4));
        var found = (Cluster: 0, Offset: 0, First: 0u, Length: 0u);
        foreach (var name in path.Split('/'))
        {
            var chain = Chain(first);
            found = Enumerable.Range(0, (int)count)
                .Select(index => (Cluster: AllocOffset + (int)chain[index / 2], Offset: index % 2 * 512))
                .Where(at => (Read(at.Cluster, at.Offset, 2)[1] & 0x80) != 0 && NameAt(at.Cluster, at.Offset) == name)
                .Select(at => (
                    at.Cluster,
                    at.Offset,
                    BinaryPrimitives.ReadUInt32LittleEndian(Read(at.Cluster, at.Offset + 16, 4)),
                    BinaryPrimitives.ReadUInt32LittleEndian(Read(at.Cluster, at.Offset + 4, 4))))
                .First();
            (first, count) = (found.First, found.Length);
        }

        return found;
    }

    public uint Fat(int index) => BinaryPrimitives.ReadUInt32LittleEndian(Read(FirstFatCluster + (index / 256), index % 256 * 4, 4));

    public void SetFat(int index, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        Write(FirstFatCluster + (index / 256), index % 256 * 4, bytes);
    }

    public IReadOnlyList<uint> Chain(uint first)
    {
        var chain = new List<uint>();
        for (var cluster = first; cluster != 0xFFFFFFFF; cluster = Fat((int)cluster))
        {
            cluster &= 0x7FFFFFFF;
            chain.Add(cluster);
        }

        return chain;
    }

    public ushort Mode((int Cluster, int Offset, uint First, uint Length) entry) => BinaryPrimitives.ReadUInt16LittleEndian(Read(entry.Cluster, entry.Offset, 2));

    public void SetMode((int Cluster, int Offset, uint First, uint Length) entry, ushort mode)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, mode);
        Write(entry.Cluster, entry.Offset, bytes);
    }

    public void SetLength((int Cluster, int Offset, uint First, uint Length) entry, uint length)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, length);
        Write(entry.Cluster, entry.Offset + 4, bytes);
    }

    /// <summary>Gives an entry another name, its bytes one character each.</summary>
    public void Rename(string path, string name)
    {
        var entry = Find(path);
        var field = new byte[32];
        Encoding.Latin1.GetBytes(name).CopyTo(field, 0);
        Write(entry.Cluster, entry.Offset + 64, field);
    }

    /// <summary>Deletes a file or folder as MCMAN does, a folder's files first: the entry's mark, then its chain's.</summary>
    public void Delete(string path)
    {
        var entry = Find(path);
        if ((Mode(entry) & 0x20) != 0)
        {
            foreach (var index in Enumerable.Range(2, (int)entry.Length - 2))
            {
                var at = AllocOffset + (int)Chain(entry.First)[index / 2];
                if ((Read(at, index % 2 * 512, 2)[1] & 0x80) != 0)
                {
                    Delete($"{path}/{NameAt(at, index % 2 * 512)}");
                }
            }
        }

        SetMode(entry, (ushort)(Mode(entry) & 0x7FFF));
        Free(entry.First);
    }

    /// <summary>
    /// Makes a folder with one file in a folder whose last cluster has room for its entry (an odd count of entries): its
    /// clusters, its entry, its "." and "..", the file's entry and its bytes. Its times are its parent's.
    /// </summary>
    public void AddFolder(string parent, string name, string file, byte[] data)
    {
        var into = Find(parent);
        Assert.Equal(1u, into.Length % 2);
        var entries = Take(2);
        var contents = Take((data.Length + 1023) / 1024);
        var times = Read(into.Cluster, into.Offset, 512).ToArray();
        WriteEntry(AllocOffset + (int)Chain(into.First)[(int)into.Length / 2], (int)into.Length % 2, 0x8427, 3, entries[0], 0, name, times);
        SetLength(into, into.Length + 1);
        Write(AllocOffset + (int)entries[1], 0, new byte[1024]);
        WriteEntry(AllocOffset + (int)entries[0], 0, 0x8427, 0, into.First, into.Length, ".", times);
        WriteEntry(AllocOffset + (int)entries[0], 1, 0x8427, 0, 0, 0, "..", times);
        WriteEntry(AllocOffset + (int)entries[1], 0, 0x8417, (uint)data.Length, contents is [var content, ..] ? content : 0xFFFFFFFF, 0, file, times);
        for (var i = 0; i < contents.Count; i++)
        {
            Write(AllocOffset + (int)contents[i], 0, data.AsSpan(i * 1024, Math.Min(1024, data.Length - (i * 1024))));
        }
    }

    /// <summary>Points the second entry at the first's clusters, giving its own back.</summary>
    public void Share(string path, string sharing)
    {
        var entry = Find(sharing);
        if ((Mode(entry) & 0x20) != 0)
        {
            foreach (var index in Enumerable.Range(2, (int)entry.Length - 2))
            {
                var at = AllocOffset + (int)Chain(entry.First)[index / 2];
                Free(BinaryPrimitives.ReadUInt32LittleEndian(Read(at, (index % 2 * 512) + 16, 4)));
            }
        }

        Free(entry.First);
        var shared = Find(path);
        SetLength(entry, shared.Length);
        Span<byte> first = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(first, shared.First);
        Write(entry.Cluster, entry.Offset + 16, first);
    }

    public ReadOnlySpan<byte> Read(int cluster, int offset, int length) =>
        Image.AsSpan((((cluster * 2) + (offset / 512)) * _pageStride) + (offset % 512), length);

    /// <summary>Writes bytes in a cluster (counted from the card's start), and the ECC of the pages they are in.</summary>
    public void Write(int cluster, int offset, ReadOnlySpan<byte> bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            var page = (cluster * 2) + ((offset + i) / 512);
            Image[(page * _pageStride) + ((offset + i) % 512)] = bytes[i];
        }

        for (var page = offset / 512; _pageStride == 528 && page <= (offset + bytes.Length - 1) / 512; page++)
        {
            var at = ((cluster * 2) + page) * _pageStride;
            McEcc.Compute(Image.AsSpan(at, 512), Image.AsSpan(at + 512, 16));
        }
    }

    /// <summary>Flips a bit of the file, a page's data or (from byte 512) its spare bytes, and leaves its ECC as it is.</summary>
    public void Flip(int page, int offset, int bit) => Image[(page * _pageStride) + offset] ^= (byte)(1 << bit);

    /// <summary>Zeros, spare bytes too, from a cluster to the file's end.</summary>
    public void ZeroFrom(int cluster) => Image.AsSpan(cluster * 2 * _pageStride).Clear();

    // Takes the first free clusters as one chain.
    private List<uint> Take(int count)
    {
        var taken = Enumerable.Range(0, 8135).Where(index => (Fat(index) & 0x80000000) == 0).Take(count).Select(index => (uint)index).ToList();
        for (var i = 0; i < count; i++)
        {
            SetFat((int)taken[i], i + 1 < count ? 0x80000000 | taken[i + 1] : 0xFFFFFFFF);
        }

        return taken;
    }

    /// <summary>Writes an entry in a slot of a cluster; its times are those of the entry given, or none.</summary>
    public void WriteEntry(int cluster, int index, ushort mode, uint length, uint first, uint place, string name, byte[]? like = null)
    {
        var times = like ?? new byte[512];
        var entry = new byte[512];
        BinaryPrimitives.WriteUInt16LittleEndian(entry, mode);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4), length);
        times.AsSpan(8, 8).CopyTo(entry.AsSpan(8));
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(16), first);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(20), place);
        times.AsSpan(24, 8).CopyTo(entry.AsSpan(24));
        Encoding.Latin1.GetBytes(name).CopyTo(entry, 64);
        Write(cluster, index * 512, entry);
    }

    private void Free(uint first)
    {
        foreach (var cluster in first == 0xFFFFFFFF ? [] : Chain(first))
        {
            SetFat((int)cluster, Fat((int)cluster) & 0x7FFFFFFF);
        }
    }

    private string NameAt(int cluster, int offset) => Encoding.Latin1.GetString(Read(cluster, offset + 64, 32)).TrimEnd('\0');
}
