using System.Text;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.Tests.Drives;

public sealed class UsbExtremeTests : IDisposable
{
    private static readonly DiscId Bionicle = DiscId.TryParse("SLUS-20818", out var id) ? id : throw new InvalidOperationException();

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-ul-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    // The values OPL's own USBA_crc32 (src/system.c, compiled with gcc) gives for these names.
    [Theory]
    [InlineData("", 0x00000000u)]
    [InlineData("A", 0x935FAD90u)]
    [InlineData("Bionicle", 0xF769A168u)]
    [InlineData("Gran Turismo 4", 0xC45A5E1Du)]
    [InlineData("Need for Speed - ProStreet", 0x68D2A1C7u)]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345", 0xE221E678u)]
    public void TheNameChecksumIsOpls(string name, uint expected) => Assert.Equal(expected, UsbExtreme.NameChecksum(name));

    [Fact]
    public void PartsAreNamedAsOplOpensThem()
    {
        Assert.Equal("ul.F769A168.SLUS_208.18.00", UsbExtreme.PartFile("Bionicle", Bionicle, 0));
        Assert.Equal("ul.F769A168.SLUS_208.18.0a", UsbExtreme.PartFile("Bionicle", Bionicle, 10));
        Assert.Equal(5, UsbExtreme.Parts((4L << 30) + 1));
        Assert.Equal(4, UsbExtreme.Parts(4L << 30));
    }

    [Fact]
    public void NamesArePrintableAsciiUpTo32Characters() =>
        Assert.Equal("Star Wars - Battlefront II: The", UsbExtreme.Name("Star Wars – Battlefront II: The Complete Edition"));

    [Fact]
    public void AnEntryIsLaidOutAsUlCfgHoldsIt()
    {
        var entry = UsbExtreme.Entry("Bionicle", Bionicle, 5, isCd: false);

        Assert.Equal(64, entry.Length);
        Assert.Equal("Bionicle", Encoding.ASCII.GetString(entry, 0, 8));
        Assert.All(entry[8..32], b => Assert.Equal(0, b));
        Assert.Equal("ul.SLUS_208.18", Encoding.ASCII.GetString(entry, 32, 14));
        Assert.Equal(0, entry[46]);
        Assert.Equal(5, entry[47]);
        Assert.Equal(0x14, entry[48]);
        Assert.Equal(0x08, entry[53]);
        Assert.Equal(0x12, UsbExtreme.Entry("CD game", Bionicle, 1, isCd: true)[48]);

        var read = Assert.Single(UsbExtreme.Read([.. entry, 1, 2, 3]));
        Assert.Equal(new UsbExtreme.Game("Bionicle", "SLUS_208.18", 5, false), read);
    }

    [Fact]
    public void TheDriveListsASplitGameWithItsParts()
    {
        File.WriteAllBytes(Path.Combine(_root, "ul.cfg"), UsbExtreme.Entry("Bionicle", Bionicle, 2, isCd: false));
        File.WriteAllBytes(Path.Combine(_root, "ul.F769A168.SLUS_208.18.00"), new byte[4096]);
        File.WriteAllBytes(Path.Combine(_root, "ul.F769A168.SLUS_208.18.01"), new byte[2048]);

        var game = Assert.Single(DriveGameScanner.Scan(_root));

        Assert.True(game.IsUsbExtreme);
        Assert.Equal("Bionicle", game.Title);
        Assert.Equal("SLUS-20818", game.DiscId);
        Assert.Equal(6144, game.Bytes);
        Assert.Equal("DVD", game.DiscTypeLabel);
        Assert.Equal("ul.F769A168.SLUS_208.18.00", game.RelativePath);
    }
}
