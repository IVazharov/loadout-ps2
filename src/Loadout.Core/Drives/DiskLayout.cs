using System.Buffers.Binary;
using System.Text;

namespace Loadout.Drives;

/// <summary>Where a disk's bytes go: a disk opened by Windows, or an image file for tests.</summary>
public interface IDiskWriter
{
    /// <summary>Writes whole 512-byte sectors at a byte offset that is a multiple of 512.</summary>
    void Write(long offset, ReadOnlySpan<byte> data);
}

/// <summary>A disk image in a stream, such as a raw image or a fixed .vhd (whose footer is past the disk's end).</summary>
public sealed class StreamDiskWriter(Stream stream) : IDiskWriter
{
    public void Write(long offset, ReadOnlySpan<byte> data)
    {
        stream.Position = offset;
        stream.Write(data);
    }
}

/// <summary>The file system Prepare for PS2 makes.</summary>
public enum PreparedFileSystem
{
    ExFat,
    Fat32,
}

/// <summary>
/// The layout Prepare for PS2 gives a drive: an MBR with one partition from 1 MiB to the end, as OPL and NHDDL read
/// it, of type 07 for exFAT or 0C for FAT32. FAT32 is laid out here at any size (Windows' own tools stop at 32 GB),
/// after Microsoft's FAT specification (fatgen103): 32 reserved sectors and more to start the data on a 1 MiB
/// boundary, two FATs, 32 KB clusters (smaller only on drives too small for them), the root folder in cluster 2 with
/// the volume's label. exFAT is left for Windows to format on the new partition; until it has, a small empty volume that
/// Windows can read stands there (<see cref="StandIn"/>). The first and last MiB of the disk are wiped, so no old partition
/// table (GPT keeps a copy at the end) or file system start is left; the first MiB, with the new MBR, is written last.
/// </summary>
public static class DiskLayout
{
    public const int SectorBytes = 512;
    public const long PartitionStartSector = 2048;
    public const int Mebibyte = 1 << 20;

    /// <summary>The largest disk an MBR describes in full: 2 TiB.</summary>
    public const long MaxDiskBytes = (long)uint.MaxValue * SectorBytes;

    /// <summary>A label as the file system can hold it: FAT32's in upper case from its own set of characters, both up to 11.</summary>
    public static string CleanLabel(PreparedFileSystem fileSystem, string? label)
    {
        var text = (label ?? string.Empty).Trim();
        var kept = new StringBuilder();
        foreach (var c in fileSystem == PreparedFileSystem.Fat32 ? text.ToUpperInvariant() : text)
        {
            var allowed = fileSystem == PreparedFileSystem.Fat32
                ? c is >= 'A' and <= 'Z' or >= '0' and <= '9' or ' ' or '!' or '#' or '$' or '%' or '&' or '\'' or '(' or ')' or '-' or '@' or '^' or '_' or '`' or '{' or '}' or '~'
                : !char.IsControl(c) && c is not ('"' or '*' or '/' or ':' or '<' or '>' or '?' or '\\' or '|' or '.') && !char.IsSurrogate(c);
            if (allowed && kept.Length < 11)
            {
                kept.Append(c);
            }
        }

        return kept.ToString().Trim();
    }

    /// <summary>
    /// Lays the disk out: the last MiB wiped, the FAT32 file system when chosen, else the volume that stands in for exFAT, and
    /// last the first MiB with the new MBR, in one write. Windows reads a disk's partition table again as soon as its first
    /// sector is written, so until then the old partitions (which Loadout has locked) stay as they were, and the table changes
    /// once, when all is in place: the partition never comes with a volume Windows can't read, which it would ask to format.
    /// </summary>
    public static void Write(IDiskWriter disk, long diskBytes, PreparedFileSystem fileSystem, string label, uint diskSignature, uint volumeId)
    {
        ArgumentNullException.ThrowIfNull(disk);
        if (diskBytes < 64L * Mebibyte || diskBytes > MaxDiskBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(diskBytes), "A drive from 64 MB to 2 TB can be prepared.");
        }

        var totalSectors = diskBytes / SectorBytes;
        var partitionSectors = totalSectors - PartitionStartSector;
        Zero(disk, (totalSectors * SectorBytes) - Mebibyte, Mebibyte);
        var partitionOffset = PartitionStartSector * SectorBytes;
        if (fileSystem == PreparedFileSystem.Fat32)
        {
            Fat32(disk, partitionOffset, partitionSectors, CleanLabel(PreparedFileSystem.Fat32, label), volumeId);
        }
        else
        {
            disk.Write(partitionOffset, StandIn(volumeId));
        }

        var first = new byte[Mebibyte];
        Mbr(diskSignature, PartitionStartSector, partitionSectors, fileSystem == PreparedFileSystem.Fat32 ? (byte)0x0C : (byte)0x07).CopyTo(first, 0);
        disk.Write(0, first);
    }

    /// <summary>The MBR's sector: one partition, not marked active, addressed by LBA.</summary>
    public static byte[] Mbr(uint diskSignature, long startSector, long sectors, byte type)
    {
        var mbr = new byte[SectorBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(mbr.AsSpan(440), diskSignature);
        var entry = mbr.AsSpan(446, 16);
        Chs(startSector).CopyTo(entry[1..]);
        entry[4] = type;
        Chs(startSector + sectors - 1).CopyTo(entry[5..]);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], (uint)startSector);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[12..], (uint)sectors);
        mbr[510] = 0x55;
        mbr[511] = 0xAA;
        return mbr;
    }

    /// <summary>The FAT32 cluster size for a partition: 32 KB, or smaller when 32 KB clusters would be too few.</summary>
    public static int Fat32ClusterSectors(long partitionSectors)
    {
        for (var sectors = 64; sectors >= 1; sectors /= 2)
        {
            if (partitionSectors / sectors >= 65525 + 1024)
            {
                return sectors;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(partitionSectors), "The drive is too small for FAT32.");
    }

    // The small volume below: 32 MB with its two FATs and its folder.
    private const int StandInSectors = 32 * Mebibyte / SectorBytes;
    private const int StandInClusterSectors = 4;
    private const int StandInReserved = 1;
    private const int StandInFatSectors = 64;
    private const int StandInRootEntries = 512;

    /// <summary>
    /// The size Windows gives the small volume that stands on a new exFAT partition's place until it is formatted: its clusters' bytes. A drive
    /// whose Prepare was cut short has a FAT volume of just this size, and isn't one the PS2 reads.
    /// </summary>
    public const long StandInBytes =
        (StandInSectors - StandInReserved - (2 * StandInFatSectors) - (StandInRootEntries * 32 / SectorBytes)) / StandInClusterSectors * StandInClusterSectors * (long)SectorBytes;

    // The new partition's first MiB until Windows has formatted it as exFAT: an empty FAT16 volume of 32 MB, whole within that MiB but for its
    // files' room. Without one, Windows 10 asks to format the disk as soon as the partition has its letter, with "Format disk" the default, and that
    // message outlives the format. It is FAT16 because Loadout, which lists FAT32 and exFAT as ready for the PS2, then
    // says of a drive left so by a power cut or a failed format that the PS2 can't read it and that Prepare for PS2 erases it; it has no label, which
    // the next question would offer as the drive's name.
    private static byte[] StandIn(uint volumeId)
    {
        var start = new byte[Mebibyte];
        var boot = start.AsSpan(0, SectorBytes);
        boot[0] = 0xEB;
        boot[1] = 0x3C;
        boot[2] = 0x90;
        Encoding.ASCII.GetBytes("MSWIN4.1").CopyTo(boot[3..]);
        BinaryPrimitives.WriteUInt16LittleEndian(boot[11..], SectorBytes);
        boot[13] = StandInClusterSectors;
        BinaryPrimitives.WriteUInt16LittleEndian(boot[14..], StandInReserved);
        boot[16] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(boot[17..], StandInRootEntries);
        boot[21] = 0xF8;
        BinaryPrimitives.WriteUInt16LittleEndian(boot[22..], StandInFatSectors);
        BinaryPrimitives.WriteUInt16LittleEndian(boot[24..], 63);
        BinaryPrimitives.WriteUInt16LittleEndian(boot[26..], 255);
        BinaryPrimitives.WriteUInt32LittleEndian(boot[28..], (uint)PartitionStartSector);
        BinaryPrimitives.WriteUInt32LittleEndian(boot[32..], StandInSectors);
        boot[36] = 0x80;
        boot[38] = 0x29;
        BinaryPrimitives.WriteUInt32LittleEndian(boot[39..], volumeId);
        Encoding.ASCII.GetBytes("NO NAME    FAT16   ").CopyTo(boot[43..]);
        boot[510] = 0x55;
        boot[511] = 0xAA;

        // Each FAT: the media byte's entry and the end-of-chain one, which also say that the volume was left in order.
        foreach (var fat in new[] { StandInReserved, StandInReserved + StandInFatSectors })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(start.AsSpan(fat * SectorBytes), 0xFFFFFFF8);
        }

        return start;
    }

    private static void Fat32(IDiskWriter disk, long offset, long partitionSectors, string label, uint volumeId)
    {
        var clusterSectors = Fat32ClusterSectors(partitionSectors);
        const int reservedMinimum = 32;
        var perFatSector = ((256L * clusterSectors) + 2) / 2;
        var fatSectors = (partitionSectors - reservedMinimum + perFatSector - 1) / perFatSector;
        var dataStart = reservedMinimum + (2 * fatSectors);
        var reserved = reservedMinimum + ((2048 - (dataStart % 2048)) % 2048);
        dataStart = reserved + (2 * fatSectors);
        var clusters = (partitionSectors - dataStart) / clusterSectors;
        if (clusters < 65525 || clusters > 0x0FFFFFF5 || fatSectors * 128 < clusters + 2)
        {
            throw new InvalidOperationException("The FAT32 layout doesn't fit the drive.");
        }

        Zero(disk, offset, (dataStart + clusterSectors) * SectorBytes);

        var boot = new byte[SectorBytes];
        boot[0] = 0xEB;
        boot[1] = 0x58;
        boot[2] = 0x90;
        Encoding.ASCII.GetBytes("MSWIN4.1").CopyTo(boot, 3);
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(11), SectorBytes);
        boot[13] = (byte)clusterSectors;
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(14), (ushort)reserved);
        boot[16] = 2;
        boot[21] = 0xF8;
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(24), 63);
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(26), 255);
        BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(28), (uint)(offset / SectorBytes));
        BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(32), (uint)partitionSectors);
        BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(36), (uint)fatSectors);
        BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(44), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(48), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(50), 6);
        boot[64] = 0x80;
        boot[66] = 0x29;
        BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(67), volumeId);
        Encoding.ASCII.GetBytes((label.Length == 0 ? "NO NAME" : label).PadRight(11)).CopyTo(boot, 71);
        Encoding.ASCII.GetBytes("FAT32   ").CopyTo(boot, 82);
        boot[510] = 0x55;
        boot[511] = 0xAA;

        var info = new byte[SectorBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(0), 0x41615252);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(484), 0x61417272);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(488), (uint)(clusters - 1));
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(492), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(508), 0xAA550000);

        var third = new byte[SectorBytes];
        third[510] = 0x55;
        third[511] = 0xAA;
        foreach (var start in new long[] { 0, 6 })
        {
            disk.Write(offset + ((start + 0) * SectorBytes), boot);
            disk.Write(offset + ((start + 1) * SectorBytes), info);
            disk.Write(offset + ((start + 2) * SectorBytes), third);
        }

        // Each FAT: the media byte's entry, the end-of-chain flags, and the root folder's one cluster.
        var fat = new byte[SectorBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(fat.AsSpan(0), 0x0FFFFFF8);
        BinaryPrimitives.WriteUInt32LittleEndian(fat.AsSpan(4), 0x0FFFFFFF);
        BinaryPrimitives.WriteUInt32LittleEndian(fat.AsSpan(8), 0x0FFFFFFF);
        disk.Write(offset + (reserved * SectorBytes), fat);
        disk.Write(offset + ((reserved + fatSectors) * SectorBytes), fat);

        if (label.Length > 0)
        {
            var root = new byte[SectorBytes];
            Encoding.ASCII.GetBytes(label.PadRight(11)).CopyTo(root, 0);
            root[11] = 0x08;
            disk.Write(offset + (dataStart * SectorBytes), root);
        }
    }

    // Windows' CHS for an LBA with 255 heads and 63 sectors, or the "too far" mark past cylinder 1023.
    private static byte[] Chs(long lba)
    {
        var cylinder = lba / (255 * 63);
        if (cylinder > 1023)
        {
            return [0xFE, 0xFF, 0xFF];
        }

        var head = lba / 63 % 255;
        var sector = (lba % 63) + 1;
        return [(byte)head, (byte)(sector | ((cylinder >> 2) & 0xC0)), (byte)(cylinder & 0xFF)];
    }

    private static void Zero(IDiskWriter disk, long offset, long length)
    {
        var zeros = new byte[Mebibyte];
        while (length > 0)
        {
            var piece = (int)Math.Min(length, zeros.Length);
            disk.Write(offset, zeros.AsSpan(0, piece));
            offset += piece;
            length -= piece;
        }
    }
}
