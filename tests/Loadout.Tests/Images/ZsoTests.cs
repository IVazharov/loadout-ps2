using System.Buffers.Binary;
using System.Security.Cryptography;
using Loadout.Drives;
using Loadout.Fakes;

namespace Loadout.Images.Zso;

/// <summary>
/// LZ4 blocks and ZSO files. The fixtures come from ZsoFixtures/make-fixtures.py: blocks the reference LZ4 library
/// encodes (its fast and HC modes) and a ZSO OPL's own pc/ziso.py packs, so the decoder is checked against both.
/// Loadout's encoder and writer were checked the other way, on a whole game, by the reference library's strict decoder
/// and by OPL's own ZSO reader (modules/isofs/zso.c with LZ4_decompress_fast), outside these tests.
/// </summary>
public sealed class ZsoTests : IDisposable
{
    private const int Sector = ZsoFormat.BlockBytes;
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Images", "ZsoFixtures");
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-zso-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private static byte[] Image() => File.ReadAllBytes(Path.Combine(Fixtures, "image.bin"));

    [Fact]
    public void BlocksTheReferenceLz4EncodesDecodeToTheirSectors()
    {
        var image = Image();
        var blocks = File.ReadAllBytes(Path.Combine(Fixtures, "lz4-blocks.bin"));
        var sector = new byte[Sector];
        var at = 0;
        for (var n = 0; n < image.Length / Sector; n++)
        {
            for (var mode = 0; mode < 2; mode++)
            {
                var length = BinaryPrimitives.ReadUInt16LittleEndian(blocks.AsSpan(at));
                at += 2;
                Assert.Equal(length, Lz4Block.Decode(blocks.AsSpan(at, length), sector));
                Assert.True(sector.AsSpan().SequenceEqual(image.AsSpan(n * Sector, Sector)), "sector " + n + ", mode " + mode);
                at += length;
            }
        }

        Assert.Equal(blocks.Length, at);
    }

    [Fact]
    public void TheEncoderGivesBlocksThatDecodeToTheirSectorsAndKeepLz4sEndRules()
    {
        var image = Image();
        var encoder = new Lz4BlockEncoder();
        var block = new byte[Sector + 64];
        var sector = new byte[Sector];
        for (var n = 0; n < image.Length / Sector; n++)
        {
            var plain = image.AsSpan(n * Sector, Sector);
            var length = encoder.Encode(plain, block);
            Assert.True(length > 0);
            KeepsEndRules(block.AsSpan(0, length), Sector);
            Assert.Equal(length, Lz4Block.Decode(block.AsSpan(0, length), sector));
            Assert.True(sector.AsSpan().SequenceEqual(plain), "sector " + n);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(17)]
    [InlineData(300)]
    [InlineData(2048)]
    [InlineData(65536)]
    public void BlocksOfAnySizeComeBackAsTheyWere(int size)
    {
        var encoder = new Lz4BlockEncoder(65536);
        foreach (var plain in new[] { new byte[size], Noise(size, 3), Pattern(size) })
        {
            var block = new byte[size + (size / 255) + 16];
            var length = encoder.Encode(plain, block);
            Assert.True(length > 0);
            KeepsEndRules(block.AsSpan(0, length), size);
            var back = new byte[size];
            Assert.Equal(length, Lz4Block.Decode(block.AsSpan(0, length), back));
            Assert.Equal(plain, back);
        }
    }

    [Fact]
    public void ASectorThatDoesntSaveFivePercentIsKeptAsItIs()
    {
        var encoder = new Lz4BlockEncoder();
        Assert.Equal(-1, encoder.Encode(Noise(Sector, 9), new byte[ZsoFormat.CompressedMax]));
        Assert.InRange(encoder.Encode(new byte[Sector], new byte[ZsoFormat.CompressedMax]), 1, 32);
    }

    [Theory]
    [InlineData(new byte[] { 0x10, 0x41, 0x00, 0x00 }, 32)] // offset 0
    [InlineData(new byte[] { 0x10, 0x41, 0x02, 0x00 }, 32)] // offset past the start
    [InlineData(new byte[] { 0x1B, 0x41, 0x01, 0x00 }, 16)] // a match into the last 5 bytes
    [InlineData(new byte[] { 0x50, 1, 2, 3, 4, 5 }, 8)] // literals that don't fill it
    [InlineData(new byte[] { 0xF0, 0xFF }, 300)] // ends inside a length
    [InlineData(new byte[0], 4)] // nothing
    public void TheDecoderRefusesADamagedBlock(byte[] block, int size) =>
        Assert.Throws<InvalidDataException>(() => Lz4Block.Decode(block, new byte[size]));

    [Fact]
    public void AZsoMadeByOplsZisoReadsAsItsImage()
    {
        var path = Path.Combine(Fixtures, "opl-ziso.zso");
        using var zso = new ZsoImageStream(File.OpenRead(path));
        Assert.Equal(Image(), ReadAll(zso));
        Assert.Equal(new FileInfo(path).Length, zso.FileBytes);
        Assert.Equal(18, zso.StoredSectors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void AWrittenZsoHoldsItsImage(int align)
    {
        var image = Image();
        var path = Path.Combine(_root, "game.zso");
        var made = DriveFileWriter.WriteZso(new MemoryStream(image), path, image.Length, uint.MaxValue, null, align, default);
        Assert.Equal(Sha1(image), made.ImageSha1);
        Assert.Equal(new FileInfo(path).Length, made.FileBytes);
        Assert.Equal(Sha1(image), DriveFileWriter.ReadBackZso(path, null, default));

        var file = File.ReadAllBytes(path);
        Assert.Equal(((long)image.Length, align), ZsoFormat.ReadHeader(file));
        using var zso = new ZsoImageStream(new MemoryStream(file));
        Assert.Equal(made.FileBytes, zso.FileBytes);
        Assert.Equal(image, ReadAll(zso));
        Assert.True(made.FileBytes < image.Length / 2);
    }

    [Fact]
    public void ALargerImageGoesThroughSeveralBatchesAndPieces()
    {
        // 12 MB: noise kept as it is, zeros and text that pack; the index (24 KB) shares its last sector with data.
        var image = new byte[6144 * Sector];
        Noise(8 << 20, 5).CopyTo(image, 0);
        Image().CopyTo(image, 10 << 20);
        var path = Path.Combine(_root, "large.zso");
        var reported = new List<long>();
        var made = DriveFileWriter.WriteZso(new MemoryStream(image), path, image.Length, uint.MaxValue, new Inline(reported.Add), default);
        Assert.Equal(image.Length, reported[^1]);
        Assert.Equal(Sha1(image), DriveFileWriter.ReadBackZso(path, null, default));
        using var zso = new ZsoImageStream(File.OpenRead(path));
        Assert.Equal(made.FileBytes, zso.FileBytes);
        Assert.InRange(zso.StoredSectors, 4096, 4096 + 18);
    }

    [Fact]
    public void AZsoImageCanBeReadAnywhere()
    {
        var image = Image();
        var path = Path.Combine(_root, "game.zso");
        DriveFileWriter.WriteZso(new MemoryStream(image), path, image.Length, uint.MaxValue, null, default);
        using var zso = new ZsoImageStream(File.OpenRead(path));
        var some = new byte[3000];
        zso.Position = 5000;
        zso.ReadExactly(some);
        Assert.Equal(image.AsSpan(5000, 3000).ToArray(), some);
        zso.Seek(-100, SeekOrigin.End);
        Assert.Equal(image.AsSpan(image.Length - 100).ToArray(), ReadAll(zso));
        zso.Position = 0;
        Assert.Equal(image.AsSpan(0, 100).ToArray(), ReadSome(zso, 100));
    }

    [Fact]
    public void WritingStopsWhenTheZsoWouldBeLargerThanTheDriveHolds()
    {
        var noise = Noise(64 * Sector, 11);
        var path = Path.Combine(_root, "noise.zso");
        var stop = Assert.Throws<ZsoTooLargeException>(() =>
            DriveFileWriter.WriteZso(new MemoryStream(noise), path, noise.Length, 100_000, null, default));
        Assert.Equal(100_000, stop.FileMax);
        Assert.InRange(stop.ImageBytesRead, 90_000, 100_000);
    }

    [Fact]
    public void ADamagedZsoFailsItsCheck()
    {
        var image = Image();
        var path = Path.Combine(_root, "game.zso");
        var made = DriveFileWriter.WriteZso(new MemoryStream(image), path, image.Length, uint.MaxValue, null, default);
        var file = File.ReadAllBytes(path);

        // A byte in the data, then an index entry: each either reads as another image or is refused.
        foreach (var at in new[] { (int)made.FileBytes - 700, ZsoFormat.HeaderBytes + 8 })
        {
            var damaged = (byte[])file.Clone();
            damaged[at] ^= 0x5A;
            File.WriteAllBytes(path, damaged);
            try
            {
                Assert.NotEqual(made.ImageSha1, DriveFileWriter.ReadBackZso(path, null, default));
            }
            catch (InvalidDataException)
            {
                // Refused: as good.
            }
        }

        File.WriteAllBytes(path, file.AsSpan(0, file.Length - 1).ToArray());
        Assert.Throws<InvalidDataException>(() => DriveFileWriter.ReadBackZso(path, null, default));
    }

    [Theory]
    [InlineData(int.MaxValue, 0)]
    [InlineData(1L << 31, 1)]
    [InlineData(uint.MaxValue, 1)]
    [InlineData(1L << 32, 2)]
    [InlineData(9L << 30, 3)]
    public void TheIndexIsAlignedForTheFilesSize(long fileBytes, int align) => Assert.Equal(align, ZsoFormat.AlignFor(fileBytes));

    [Fact]
    public void ADriveListsAPlainNamedZsoByTheIdInside()
    {
        var iso = DiscImageBuilder.Build("ZSO GAME", "BOOT2 = cdrom0:\\SLES_538.86;1\nVER = 1.00\n", extraSectors: 8);
        Directory.CreateDirectory(Path.Combine(_root, "DVD"));
        DriveFileWriter.WriteZso(new MemoryStream(iso), Path.Combine(_root, "DVD", "Need for Speed (Europe).zso"), iso.Length, uint.MaxValue, null, default);
        var game = Assert.Single(DriveGameScanner.Scan(_root));
        Assert.Equal("SLES-53886", game.DiscId);
        Assert.Equal("Need for Speed (Europe)", game.Title);
    }

    // Walks a block's sequences: every match starts 12 or more bytes before the end and ends 5 or more before it, and
    // the last sequence is literals that end the block exactly.
    private static void KeepsEndRules(ReadOnlySpan<byte> block, int size)
    {
        var ip = 0;
        var op = 0;
        while (true)
        {
            var token = block[ip++];
            var literals = Length(block, ref ip, token >> 4);
            ip += literals;
            op += literals;
            if (ip == block.Length)
            {
                Assert.Equal(size, op);
                return;
            }

            Assert.True(op <= size - 12, "a match starts at " + op + " of " + size);
            ip += 2;
            op += Length(block, ref ip, token & 15) + 4;
            Assert.True(op <= size - 5, "a match ends at " + op + " of " + size);
        }
    }

    private static int Length(ReadOnlySpan<byte> block, ref int ip, int length)
    {
        if (length == 15)
        {
            byte more;
            do
            {
                more = block[ip++];
                length += more;
            }
            while (more == 255);
        }

        return length;
    }

    private static byte[] Noise(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    // Short repeats, some overlapping their own match, and long runs.
    private static byte[] Pattern(int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
        {
            bytes[i] = (byte)(i % 1000 < 400 ? i % 3 : i % 1000 < 700 ? 0x55 : (i * 7) % 251);
        }

        return bytes;
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var all = new MemoryStream();
        stream.CopyTo(all);
        return all.ToArray();
    }

    private static byte[] ReadSome(Stream stream, int count)
    {
        var bytes = new byte[count];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static string Sha1(byte[] bytes)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(bytes);
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private sealed class Inline(Action<long> report) : IProgress<long>
    {
        public void Report(long value) => report(value);
    }
}
