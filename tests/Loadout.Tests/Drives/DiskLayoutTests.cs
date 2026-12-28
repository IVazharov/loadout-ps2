using System.Buffers.Binary;
using System.Text;
using Loadout.Drives;

namespace Loadout.Tests.Drives;

/// <summary>
/// Prepare for PS2's layout, read back from what it writes. (Images it made were also checked by fsck.fat 4.2, and a
/// 16 GB one mounted by Windows as FAT32 with its label: see SpeedTest prepare-image.)
/// </summary>
public sealed class DiskLayoutTests
{
    private const long Gib = 1L << 30;

    [Fact]
    public void TheMbrHasOnePartitionFromOneMebibyteToTheEnd()
    {
        var disk = new Recorder();

        DiskLayout.Write(disk, 16 * Gib, PreparedFileSystem.ExFat, "PS2", 0x12345678, 1);

        var mbr = disk.Sector(0);
        Assert.Equal(0x12345678u, BinaryPrimitives.ReadUInt32LittleEndian(mbr.AsSpan(440)));
        Assert.Equal(0x00, mbr[446]);
        Assert.Equal(0x07, mbr[446 + 4]);
        Assert.Equal(2048u, BinaryPrimitives.ReadUInt32LittleEndian(mbr.AsSpan(446 + 8)));
        Assert.Equal((uint)((16 * Gib / 512) - 2048), BinaryPrimitives.ReadUInt32LittleEndian(mbr.AsSpan(446 + 12)));
        Assert.All(mbr[462..510], b => Assert.Equal(0, b));
        Assert.Equal(new byte[] { 0x55, 0xAA }, mbr[510..]);
    }

    // Windows 10 asks to format a partition it can't read as soon as it has a letter, over Loadout and with "Format disk" the default: so a small volume
    // it can read stands there until Windows itself formats it as exFAT. It is a FAT16 one, which Loadout calls unreadable by the PS2, as "Not formatted".
    [Theory]
    [InlineData(64L << 20)]
    [InlineData(5L << 30)]
    [InlineData(DiskLayout.MaxDiskBytes)]
    public void WindowsReadsAnExFatPartitionBeforeItFormatsIt(long diskBytes)
    {
        var disk = new Recorder();

        DiskLayout.Write(disk, diskBytes, PreparedFileSystem.ExFat, "PS2", 0x12345678, 0x50533221);

        // What Windows' FAT driver looks at before it mounts a volume (FatIsBootSectorFat of Microsoft's fastfat sample).
        const long Start = 1 << 20;
        var boot = disk.Sector(Start);
        ushort Word(int at) => BinaryPrimitives.ReadUInt16LittleEndian(boot.AsSpan(at));
        Assert.Equal(0xEB, boot[0]);
        Assert.Equal(512, Word(11));
        Assert.Contains(boot[13], new byte[] { 1, 2, 4, 8, 16, 32, 64, 128 });
        Assert.True(Word(14) > 0);
        Assert.Equal(2, boot[16]);
        Assert.Equal(0xF8, boot[21]);
        Assert.True(Word(17) > 0 && Word(22) > 0);
        Assert.Equal(2048u, BinaryPrimitives.ReadUInt32LittleEndian(boot.AsSpan(28)));
        Assert.Equal(0x50533221u, BinaryPrimitives.ReadUInt32LittleEndian(boot.AsSpan(39)));
        Assert.Equal("NO NAME    FAT16   ", Encoding.ASCII.GetString(boot, 43, 19));
        Assert.Equal(new byte[] { 0x55, 0xAA }, boot[510..]);

        // It is whole, in the partition of the smallest drive too: as many clusters as make it FAT16, an entry for each, no file.
        var sectors = Word(19) != 0 ? Word(19) : BinaryPrimitives.ReadUInt32LittleEndian(boot.AsSpan(32));
        Assert.InRange((long)sectors, 1, (diskBytes / 512) - 2048);
        var root = Word(14) + (2 * Word(22));
        var data = root + (Word(17) * 32 / 512);
        var clusters = (sectors - data) / boot[13];
        Assert.InRange((long)clusters, 4085, 65524);
        Assert.True(Word(22) * 256 >= clusters + 2);

        // The size Windows gives such a drive, by which it is known where Prepare was cut short.
        Assert.Equal(DiskLayout.StandInBytes, (long)clusters * boot[13] * 512);
        foreach (var fat in new[] { Word(14), Word(14) + Word(22) })
        {
            var first = disk.Sector(Start + (fat * 512L));
            Assert.Equal(new byte[] { 0xF8, 0xFF, 0xFF, 0xFF }, first[..4]);
            Assert.All(first[4..], b => Assert.Equal(0, b));
        }

        Assert.True(disk.Zeroed(Start + (root * 512L), (data - root) * 512L));

        // Nothing else of an old file system is left, and no more is written on a large drive.
        Assert.True(disk.Zeroed(Start + (data * 512L), Start - (data * 512L)));
        Assert.True(disk.Zeroed(((diskBytes / 512) * 512) - Start, Start));
        Assert.Equal(3 * Start, disk.Writes.Sum(write => write.Length));

        // The table, by which the partition gets its letter, comes after the whole of it.
        Assert.Equal(0, disk.Writes[^1].Offset);
        Assert.DoesNotContain(disk.Writes.SkipLast(1), write => write.Offset < Start);
        Assert.Equal(0x07, disk.Sector(0)[446 + 4]);
    }

    [Theory]
    [InlineData(64L << 20, 1)]
    [InlineData(3000L << 20, 64)]
    [InlineData(16L << 30, 64)]
    [InlineData(1000L << 30, 64)]
    public void Fat32IsLaidOutAsItsSpecificationSays(long diskBytes, int clusterSectors)
    {
        var disk = new Recorder();

        DiskLayout.Write(disk, diskBytes, PreparedFileSystem.Fat32, "my ps2!", 0xCAFEF00D, 0x50533221);

        Assert.Equal(0x0C, disk.Sector(0)[446 + 4]);
        var start = 2048L * 512;
        var boot = disk.Sector(start);
        var partitionSectors = (diskBytes / 512) - 2048;
        Assert.Equal("MSWIN4.1", Encoding.ASCII.GetString(boot, 3, 8));
        Assert.Equal(512, BinaryPrimitives.ReadUInt16LittleEndian(boot.AsSpan(11)));
        Assert.Equal(clusterSectors, boot[13]);
        var reserved = BinaryPrimitives.ReadUInt16LittleEndian(boot.AsSpan(14));
        Assert.Equal(2, boot[16]);
        Assert.Equal(2048u, BinaryPrimitives.ReadUInt32LittleEndian(boot.AsSpan(28)));
        Assert.Equal((uint)partitionSectors, BinaryPrimitives.ReadUInt32LittleEndian(boot.AsSpan(32)));
        var fatSectors = BinaryPrimitives.ReadUInt32LittleEndian(boot.AsSpan(36));
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(boot.AsSpan(44)));
        Assert.Equal(0x50533221u, BinaryPrimitives.ReadUInt32LittleEndian(boot.AsSpan(67)));
        Assert.Equal("MY PS2!    ", Encoding.ASCII.GetString(boot, 71, 11));
        Assert.Equal("FAT32   ", Encoding.ASCII.GetString(boot, 82, 8));
        Assert.Equal(new byte[] { 0x55, 0xAA }, boot[510..]);
        Assert.Equal(boot, disk.Sector(start + (6 * 512)));

        // The data area starts on a 1 MiB boundary; the FATs hold an entry for every cluster.
        var dataStart = reserved + (2 * fatSectors);
        Assert.Equal(0u, dataStart % 2048);
        var clusters = (partitionSectors - dataStart) / clusterSectors;
        Assert.InRange(clusters, 65525L, 0x0FFFFFF5L);
        Assert.True(fatSectors * 128 >= clusters + 2);

        var info = disk.Sector(start + 512);
        Assert.Equal(0x41615252u, BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(0)));
        Assert.Equal(0x61417272u, BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(484)));
        Assert.Equal((uint)(clusters - 1), BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(488)));

        foreach (var fat in new[] { start + (reserved * 512L), start + ((reserved + fatSectors) * 512L) })
        {
            var first = disk.Sector(fat);
            Assert.Equal(0x0FFFFFF8u, BinaryPrimitives.ReadUInt32LittleEndian(first.AsSpan(0)));
            Assert.Equal(0x0FFFFFFFu, BinaryPrimitives.ReadUInt32LittleEndian(first.AsSpan(4)));
            Assert.Equal(0x0FFFFFFFu, BinaryPrimitives.ReadUInt32LittleEndian(first.AsSpan(8)));
            Assert.All(first[12..], b => Assert.Equal(0, b));
        }

        var root = disk.Sector(start + (dataStart * 512));
        Assert.Equal("MY PS2!    ", Encoding.ASCII.GetString(root, 0, 11));
        Assert.Equal(0x08, root[11]);
        Assert.True(disk.Zeroed(start + ((dataStart + 1) * 512), (clusterSectors - 1) * 512));
    }

    [Theory]
    [InlineData(PreparedFileSystem.ExFat)]
    [InlineData(PreparedFileSystem.Fat32)]
    public void TheFirstMebibyteWithTheMbrIsWrittenLastInOnePiece(PreparedFileSystem fileSystem)
    {
        // Windows reads the partition table again when sector 0 is written: the old table must stay until the end.
        var disk = new Recorder();

        DiskLayout.Write(disk, 16 * Gib, fileSystem, "PS2", 0x12345678, 1);

        var last = disk.Writes[^1];
        Assert.Equal((0L, 1L << 20), (last.Offset, last.Length));
        Assert.All(disk.Writes.SkipLast(1), write => Assert.True(write.Offset >= 1 << 20));
        Assert.Equal(new byte[] { 0x55, 0xAA }, disk.Sector(0)[510..]);
        Assert.True(disk.Zeroed(512, (1 << 20) - 512));
        Assert.True(disk.Zeroed((16 * Gib) - (1 << 20), 1 << 20));
    }

    [Fact]
    public void ADriveTooSmallOrTooLargeIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskLayout.Write(new Recorder(), 32L << 20, PreparedFileSystem.ExFat, "", 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => DiskLayout.Write(new Recorder(), 3L << 40, PreparedFileSystem.ExFat, "", 1, 1));
    }

    [Theory]
    [InlineData(PreparedFileSystem.Fat32, "  my games: PS2  ", "MY GAMES PS")]
    [InlineData(PreparedFileSystem.Fat32, "Ünïcode*", "NCODE")]
    [InlineData(PreparedFileSystem.ExFat, "Мои игри PS2 и още", "Мои игри PS")]
    [InlineData(PreparedFileSystem.ExFat, "a/b\\c:d*e?f", "abcdef")]
    public void LabelsKeepWhatTheFileSystemHolds(PreparedFileSystem fileSystem, string label, string expected) =>
        Assert.Equal(expected, DiskLayout.CleanLabel(fileSystem, label));

    [Fact]
    public void ARequestCrossesTheCommandLineWhole()
    {
        var request = new PrepareRequest("X:", 3, 0xA1B2C3D4, PreparedFileSystem.Fat32, "MY PS2", AllowVirtual: true, "0123456789ABCDEF");

        Assert.Equal(request, PrepareRequest.Parse([.. request.ToArguments(), "--prepare-progress", "p.txt"]));
        Assert.Null(PrepareRequest.Parse(["--prepare-drive", "XX", "3", "0", "fat32", "L", "real", "0123456789ABCDEF"]));
        Assert.Null(PrepareRequest.Parse(["--prepare-drive", "X:", "3", "0", "ntfs", "L", "real", "0123456789ABCDEF"]));
        Assert.NotNull(PrepareRequest.Parse(["--prepare-drive", "X:", "3", "0", "fat32", "L", "real", "0123456789ABCDEF"]));

        // Without what the question said is on the disk, as an older Loadout asks, nothing is prepared.
        Assert.Null(PrepareRequest.Parse(["--prepare-drive", "X:", "3", "0", "fat32", "L", "real"]));
        Assert.Null(PrepareRequest.Parse(["--prepare-drive", "X:", "3", "0", "fat32", "L", "real", "--prepare-progress"]));
        Assert.Null(PrepareRequest.Parse(["--test-drives"]));
    }

    // Keeps every write (all-zero ones by their length only); reads sectors back, the latest write winning.
    private sealed class Recorder : IDiskWriter
    {
        public List<(long Offset, long Length, byte[]? Data)> Writes { get; } = [];

        public void Write(long offset, ReadOnlySpan<byte> data)
        {
            Assert.Equal(0, offset % 512);
            Assert.Equal(0, data.Length % 512);
            Writes.Add((offset, data.Length, data.IndexOfAnyExcept((byte)0) < 0 ? null : data.ToArray()));
        }


        public byte[] Sector(long offset)
        {
            var sector = new byte[512];
            foreach (var (at, length, data) in Writes)
            {
                if (offset >= at && offset < at + length)
                {
                    if (data is null)
                    {
                        Array.Clear(sector);
                    }
                    else
                    {
                        Array.Copy(data, offset - at, sector, 0, 512);
                    }
                }
            }

            return sector;
        }

        public bool Zeroed(long offset, long length)
        {
            for (var at = offset; at < offset + length; at += 512)
            {
                if (!Writes.Any(write => at >= write.Offset && at < write.Offset + write.Length) || Sector(at).Any(b => b != 0))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
