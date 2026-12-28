using System.Globalization;
using System.Text;
using Loadout.Archives;

using System.Buffers.Binary;
using Loadout.Discs;

namespace Loadout.Tests.Archives;

/// <summary>
/// Loadout's 7z reader against archives laid out after 7-Zip's 7zFormat.txt and packed by liblzma (see
/// SevenZipFixtures/make-fixtures.py; Windows' tar unpacks them alike). Neutrino's real releases were checked by
/// hand against tar with SpeedTest unpack-7z.
/// </summary>
public sealed class SevenZipArchiveTests
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Archives", "SevenZipFixtures");

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(Fixtures, name));

    [Theory]
    [InlineData("files.7z")]
    [InlineData("packed-header.7z")]
    public void EveryFileAndFolderComesOutAsItWent(string name)
    {
        var entries = SevenZipArchive.Read(Fixture(name));

        Assert.Equal(
            ["neutrino", "neutrino/modules", "neutrino/neutrino.elf", "neutrino/modules/a.irx", "neutrino/version.txt", "neutrino/empty.txt"],
            entries.Select(entry => entry.Name));
        Assert.True(entries[0].IsDirectory);
        Assert.True(entries[1].IsDirectory);
        Assert.Equal(LcgBytes(150_000), entries[2].Data);
        Assert.Equal(TextBytes(120_000), entries[3].Data);
        Assert.Equal("v9.9.9\n", Encoding.ASCII.GetString(entries[4].Data));
        Assert.False(entries[5].IsDirectory);
        Assert.Empty(entries[5].Data);
    }

    [Fact]
    public void ADamagedBlockIsRefused()
    {
        var archive = Fixture("files.7z");
        archive[32 + 70_000] ^= 0x55;

        Assert.Throws<InvalidDataException>(() => SevenZipArchive.Read(archive));
    }

    [Fact]
    public void ADamagedHeaderIsRefused()
    {
        var archive = Fixture("packed-header.7z");
        archive[^20] ^= 0x01;

        Assert.Throws<InvalidDataException>(() => SevenZipArchive.Read(archive));
    }

    // The header said to be in the archive's last 32 bytes, or after its end: refused in words, not by a size below zero (G-M1).
    [Theory]
    [InlineData(-1)]
    [InlineData(-31)]
    [InlineData(-32)]
    [InlineData(0)]
    public void AHeaderPastTheEndIsRefused(int fromEnd)
    {
        var archive = Fixture("files.7z");
        BinaryPrimitives.WriteUInt64LittleEndian(archive.AsSpan(12), (ulong)(archive.Length + fromEnd));
        BinaryPrimitives.WriteUInt32LittleEndian(archive.AsSpan(8), Crc32Ieee.Finish(Crc32Ieee.Append(Crc32Ieee.Start, archive.AsSpan(12, 20))));

        Assert.Throws<InvalidDataException>(() => SevenZipArchive.Read(archive));
    }

    [Fact]
    public void AFilterLoadoutCantUnpackIsSaid() =>
        Assert.Contains("030301", Assert.Throws<NotSupportedException>(() => SevenZipArchive.Read(Fixture("bcj.7z"))).Message, StringComparison.Ordinal);

    [Fact]
    public void AnythingElseIsNotA7zArchive() =>
        Assert.Throws<InvalidDataException>(() => SevenZipArchive.Read(Encoding.ASCII.GetBytes("PK this is a zip, not a 7z archive at all")));

    private static byte[] LcgBytes(int count)
    {
        var bytes = new byte[count];
        long x = 1;
        for (var index = 0; index < count; index++)
        {
            x = ((x * 1103515245) + 12345) & 0x7FFFFFFF;
            bytes[index] = (byte)((x >> 16) & 0xFF);
        }

        return bytes;
    }

    private static byte[] TextBytes(int count)
    {
        var text = new StringBuilder();
        for (var line = 0; text.Length < count; line++)
        {
            text.Append("line ").Append(line.ToString(CultureInfo.InvariantCulture)).Append(": Loadout unpacks Neutrino.\n");
        }

        return Encoding.ASCII.GetBytes(text.ToString(0, count));
    }
}
