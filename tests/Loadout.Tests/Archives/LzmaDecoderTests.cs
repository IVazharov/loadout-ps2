using System.Buffers.Binary;

namespace Loadout.Archives;

/// <summary>
/// LzmaDecoder's entry for a stream that may end before the size it is given, as ps2-packer before commit dca7c50 wrote
/// a section's size 1 to 5 bytes too big. The streams are the made OPL fixtures' (Apps/OplElfFixtures, made by its
/// make-fixtures.py): one section's header at 0x68, its 5 property bytes at 0x78 and its stream after them.
/// </summary>
public sealed class LzmaDecoderTests
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Apps", "OplElfFixtures");

    private static (byte[] Elf, int Size, int Length) Section(string name)
    {
        var elf = File.ReadAllBytes(Path.Combine(Fixtures, name));
        var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(elf.AsSpan(0x68));
        var compressed = (int)BinaryPrimitives.ReadUInt32LittleEndian(elf.AsSpan(0x74));
        return (elf, size, compressed - 5);
    }

    [Fact]
    public void AStreamThatEndsBeforeItsSizeDecodesWithTheRestZeroWhereThatIsAllowed()
    {
        // Its size says 5 bytes more than its stream gives.
        var (elf, size, length) = Section("beta-2169-old-packer.elf");

        Assert.Throws<InvalidDataException>(() => LzmaDecoder.DecodeLzma(elf.AsSpan(0x78, 5), elf, 0x7D, length, size));

        var output = LzmaDecoder.DecodeLzmaUpTo(elf.AsSpan(0x78, 5), elf, 0x7D, length, size, out var decoded);
        Assert.Equal(size, output.Length);
        Assert.Equal(size - 5, decoded);
        Assert.All(output[decoded..], value => Assert.Equal(0, value));
        Assert.Equal("argv1", System.Text.Encoding.ASCII.GetString(output, 64, 5));
    }

    [Fact]
    public void AStreamOfItsExactSizeDecodesAlikeByBothEntries()
    {
        var (elf, size, length) = Section("beta-2271.elf");

        var exact = LzmaDecoder.DecodeLzma(elf.AsSpan(0x78, 5), elf, 0x7D, length, size);
        var upTo = LzmaDecoder.DecodeLzmaUpTo(elf.AsSpan(0x78, 5), elf, 0x7D, length, size, out var decoded);

        Assert.Equal(size, decoded);
        Assert.Equal(exact, upTo);
    }

    [Fact]
    public void AStreamCutShortIsStillDamagedForTheEntryThatAllowsAnEarlyEnd()
    {
        // No end mark: the stream runs out before it either reaches its size or ends.
        var (elf, size, length) = Section("beta-2271.elf");

        Assert.Throws<InvalidDataException>(() => LzmaDecoder.DecodeLzmaUpTo(elf.AsSpan(0x78, 5), elf, 0x7D, length / 2, size, out _));
    }
}
