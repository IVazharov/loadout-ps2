using System.Globalization;

namespace Loadout.Files;

public sealed class FileSizeTests
{
    private const long Kb = 1024;
    private const long Mb = 1024 * Kb;
    private const long Gb = 1024 * Mb;

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1, "1 byte")]
    [InlineData(40, "40 bytes")]
    [InlineData(999, "999 bytes")]
    [InlineData(1000, "1 KB")]
    [InlineData(Kb, "1 KB")]
    [InlineData(Kb + 511, "1 KB")]
    [InlineData(Kb + 512, "2 KB")]
    [InlineData(512 * Kb, "512 KB")]
    [InlineData(999 * Kb, "999 KB")]
    [InlineData(1000 * Kb, "1 MB")]
    [InlineData(1020 * Kb, "1 MB")]
    [InlineData(Mb, "1 MB")]
    [InlineData((12 * Mb) / 10, "1.2 MB")]
    [InlineData((99 * Mb) / 10, "9.9 MB")]
    [InlineData((64 * Mb) + (4 * Mb / 10), "64 MB")]
    [InlineData(128 * Mb, "128 MB")]
    [InlineData(999 * Mb, "999 MB")]
    [InlineData(1000 * Mb, "1 GB")]
    [InlineData(Gb, "1 GB")]
    [InlineData((34 * Gb) / 10, "3.4 GB")]
    [InlineData(412 * Gb, "412 GB")]
    [InlineData(2048 * Gb, "2,048 GB")]
    public void ASizeIsInTheUnitItReadsBestIn(long bytes, string words) => Assert.Equal(words, FileSize.Text(bytes));

    [Theory]
    [InlineData(Kb - 1, "1 KB")]
    [InlineData(Mb - 1, "1 MB")]
    [InlineData(Gb - 1, "1 GB")]
    [InlineData((10 * Mb) - 1, "10 MB")]
    public void ASizeThatRoundsUpToTheNextUnitIsInThatUnit(long bytes, string words) => Assert.Equal(words, FileSize.Text(bytes));

    [Fact]
    public void ASizeReadsTheSameOnEveryPc()
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("bg-BG");
            Assert.Equal("1.2 MB", FileSize.Text((12 * Mb) / 10));
            Assert.Equal("2,048 GB", FileSize.Text(2048 * Gb));
        }
        finally
        {
            CultureInfo.CurrentCulture = was;
        }
    }

    [Fact]
    public void ASizeIsNeverBelowZero() => Assert.Throws<ArgumentOutOfRangeException>(() => FileSize.Text(-1));
}
