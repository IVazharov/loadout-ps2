using Loadout.Library;

namespace Loadout.Core;

public class InstalledGameRowLabelTests
{
    [Theory]
    [InlineData(0x00, "–")]
    [InlineData(0x01, "1")]
    [InlineData(0x05, "1, 3")]
    [InlineData(0x80, "8")]
    [InlineData(0xFF, "1, 2, 3, 4, 5, 6, 7, 8")]
    public void ModesAreTheSetBitsAsOplModeNumbers(int flags, string expected) =>
        Assert.Equal(expected, InstalledGameRow.Modes((byte)flags));

    [Fact]
    public void SizeIsSectorsInGigabytesWithTwoDecimals() =>
        Assert.Equal("4.08 GB", InstalledGameRow.Size(2140832));

    [Fact]
    public void AnIncompleteInstallHasADashForItsSize() => Assert.Equal("–", InstalledGameRow.Size(0));

    // An unfinished install has no header yet, where the type stands: its type isn't "0x00".
    [Theory]
    [InlineData(0x14, false, "DVD")]
    [InlineData(0x12, false, "CD")]
    [InlineData(0x77, false, "0x77")]
    [InlineData(0x00, true, "–")]
    [InlineData(0x00, false, "–")]
    public void ATypeThatIsntKnownIsADash(int type, bool incomplete, string expected) =>
        Assert.Equal(expected, new InstalledGameRow("PP.SLUS-20745.HDL.Gnome_2", "Gnome 2", "SLUS-20745", 0, 0, 0, (byte)type, 0, Incomplete: incomplete).DiscTypeLabel);

    // The header's modes and transfer are another tool's: the columns show OPL's own, and nothing while those aren't known.
    [Fact]
    public void TheRowShowsWhatOplGoesByAndNeverTheHeaders()
    {
        var row = new InstalledGameRow("PP.SLUS-20745.HDL.Gnome_2", "Gnome 2", "SLUS_207.45", 0x05, 0x40, 4, 0x14, 2140832);

        Assert.Equal((string.Empty, string.Empty), (row.ModesLabel, row.TransferLabel));
        Assert.Equal(InstalledGameRow.Size(2140832), row.SizeLabel);
        Assert.Equal(("–", "UDMA 4"), Labels(new OplModes(0, 7)));
        Assert.Equal(("2, 8", "MDMA 0"), Labels(new OplModes(0x82, 0)));

        (string, string) Labels(OplModes opl)
        {
            var known = row with { Opl = opl };
            return (known.ModesLabel, known.TransferLabel);
        }
    }
}
