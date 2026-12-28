using System.Text;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Library;

namespace Loadout.Bay;

public sealed class OplGameSettingsTests
{
    private static readonly BayFreeSpace Disk = new(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000);

    private static readonly DiscId Rtcw = DiscId.TryParse("SLUS-20297", out var id) ? id : default;

    [Fact]
    public void ModesAndTransferModeAreReadAndEveryOtherLineIsKept()
    {
        var settings = OplGameSettings.Parse("$ConfigSource=1\r\n$Compatibility=5\r\n$DMA=4\r\n$VMC_0=generic\r\n"u8);

        Assert.Equal(5, settings.CompatibilityModes);
        Assert.Equal(4, settings.Dma);
        Assert.Equal("$ConfigSource=1\r\n$Compatibility=129\r\n$DMA=2\r\n$VMC_0=generic\r\n", Encoding.UTF8.GetString(settings.With(0x81, 2)));
    }

    [Fact]
    public void TheMemoryCardIsReadAndSetWithEveryOtherLineKept()
    {
        var settings = OplGameSettings.Parse("$ConfigSource=1\r\n$VMC_0=SLUS_202.97_0\r\n$DMA=4\r\n"u8);

        Assert.Equal("SLUS_202.97_0", settings.MemoryCard);
        Assert.Equal("$ConfigSource=1\r\n$VMC_0=mine\r\n$DMA=4\r\n", Encoding.UTF8.GetString(settings.WithMemoryCard("mine")));
        Assert.Null(OplGameSettings.Empty.MemoryCard);
        Assert.Null(OplGameSettings.Parse("$VMC_0=\r\n"u8).MemoryCard);
        Assert.Equal("$VMC_0=SLUS_202.97_0\r\n", Encoding.UTF8.GetString(OplGameSettings.Empty.WithMemoryCard("SLUS_202.97_0")));
    }

    [Fact]
    public void DefaultsAreLeftOutAsOplLeavesThemOut()
    {
        var settings = OplGameSettings.Parse("$Compatibility=5\n$DMA=4\n$GSM=1\n"u8);

        Assert.Equal("$GSM=1\r\n", Encoding.UTF8.GetString(settings.With(0, OplGameSettings.DefaultDma)));
        Assert.Equal("$Compatibility=2\r\n", Encoding.UTF8.GetString(OplGameSettings.Empty.With(2, OplGameSettings.DefaultDma)));
        Assert.Equal(0, OplGameSettings.Empty.CompatibilityModes);
        Assert.Equal(OplGameSettings.DefaultDma, OplGameSettings.Parse("$DMA=nonsense\r\n"u8).Dma);
        Assert.Equal("SLUS_202.97.cfg", OplGameSettings.FileName(Rtcw));
    }

    // OPL skips a byte order mark at the file's start, and spaces and tabs before a key (its util.c and config.c). Every other line
    // is written back byte for byte, one that isn't text too, and so is the mark, but not alone.
    [Fact]
    public void LinesAreReadAsOplReadsThemAndTheOthersStayAsTheyWere()
    {
        byte[] file = [0xEF, 0xBB, 0xBF, .. "$VMC_0=MINE_0\r\nTitle="u8, 0xE9, 0x81, .. "\r\n \t$Compatibility=5\r\n\t$VMC_1=MINE_1\r\n$DMA=4\r\n"u8];

        var settings = OplGameSettings.Parse(file);

        Assert.Equal((5, 4, "MINE_0", "MINE_1"), (settings.CompatibilityModes, settings.Dma, settings.MemoryCard, settings.MemoryCard2));
        Assert.Equal(
            [0xEF, 0xBB, 0xBF, .. "$VMC_0=YOURS_0\r\nTitle="u8, 0xE9, 0x81, .. "\r\n \t$Compatibility=5\r\n\t$VMC_1=MINE_1\r\n$DMA=4\r\n"u8],
            settings.WithMemoryCard("YOURS_0"));
        Assert.Equal(
            [0xEF, 0xBB, 0xBF, .. "$VMC_0=MINE_0\r\nTitle="u8, 0xE9, 0x81, .. "\r\n$Compatibility=1\r\n\t$VMC_1=MINE_1\r\n"u8],
            settings.With(1, OplGameSettings.DefaultDma));
        Assert.Empty(OplGameSettings.Parse([0xEF, 0xBB, 0xBF, .. "$DMA=4\r\n"u8]).With(0, OplGameSettings.DefaultDma));
    }

    // A line with spaces or tabs before it belongs to the "name:" line above it, until a line with "=" at the left edge (OPL's
    // config.c): another program's, never the game's own setting, so it is neither read nor written over.
    [Fact]
    public void ALineUnderANameIsntTheGames()
    {
        var settings = OplGameSettings.Parse("$DMA=3\r\nother:\r\n\t$DMA=1\r\n\t$VMC_0=B\r\n"u8);

        Assert.Equal((3, null), (settings.Dma, settings.MemoryCard));
        Assert.Equal("$DMA=2\r\nother:\r\n\t$DMA=1\r\n\t$VMC_0=B\r\n", Encoding.UTF8.GetString(settings.With(0, 2)));
        Assert.Equal("$DMA=3\r\nother:\r\n\t$DMA=1\r\n\t$VMC_0=B\r\n$VMC_0=MINE_0\r\n", Encoding.UTF8.GetString(settings.WithMemoryCard("MINE_0")));
        Assert.Equal("A", OplGameSettings.Parse("other:\r\n$GSM=1\r\n\t$VMC_0=A\r\n"u8).MemoryCard);
    }

    // The first 12 characters of the header's startup text, as OPL keeps them (its hdd.c and hddsupport.c).
    [Theory]
    [InlineData("SLUS_210.05", "SLUS_210.05.cfg", true)]
    [InlineData("SLUS_210.05;1", "SLUS_210.05;.cfg", false)]
    [InlineData("slus_210.05", "slus_210.05.cfg", false)]
    [InlineData("slus_210.05;1", "slus_210.05;.cfg", false)]
    [InlineData(null, "SLUS_210.05.cfg", true)]
    [InlineData("   SLUS_210.05;1", null, false)]
    public void AGamesSettingsFileIsNamedByItsHeader(string? startup, string? file, bool usual)
    {
        var row = new InstalledGameRow("PP.TEST", "Kingdom Hearts II", "SLUS-21005", 0, 0x40, 4, 0x14, 1) { Startup = startup };

        Assert.Equal(file, OplGameSettings.FileOf(row));
        Assert.Equal(usual, file is not null && OplGameSettings.IsUsualFile(file));
        Assert.Null(OplGameSettings.FileOf(row with { DiscId = string.Empty }));
    }

    [Fact]
    public async Task SavingWritesOverTheFileAsThePs2HoldsIt()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = "Title=Return to Castle Ravensworth\r\n$DMA=3\r\n"u8.ToArray();

        var before = await BayGameChanges.ReadSettingsAsync(bay.Listed, "127.0.0.1", Rtcw, bay.Port);
        var after = await BayGameChanges.SaveSettingsAsync(bay.Listed, "127.0.0.1", Rtcw, 0x01, 3, bay.Port);

        Assert.Equal((0, 3), (before.CompatibilityModes, before.Dma));
        Assert.Equal((1, 3), (after.CompatibilityModes, after.Dma));
        Assert.Equal("Title=Return to Castle Ravensworth\r\n$DMA=3\r\n$Compatibility=1\r\n", Encoding.UTF8.GetString(bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")]));
    }

    [Fact]
    public async Task AGameWithoutSettingsReadsAsDefaultsAndDefaultsWriteNothing()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);

        var settings = await BayGameChanges.ReadSettingsAsync(bay.Listed, "127.0.0.1", Rtcw, bay.Port);
        await BayGameChanges.SaveSettingsAsync(bay.Listed, "127.0.0.1", Rtcw, 0, OplGameSettings.DefaultDma, bay.Port);

        Assert.Same(OplGameSettings.Empty, settings);
        Assert.Empty(bay.Files);
        Assert.DoesNotContain(BayWire.CommandFileWrite, bay.Commands);
    }

    [Fact]
    public async Task SettingsBackToTheDefaultsRemoveAFileThatHeldNothingElse()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = "$Compatibility=1\r\n"u8.ToArray();

        await BayGameChanges.SaveSettingsAsync(bay.Listed, "127.0.0.1", Rtcw, 0, OplGameSettings.DefaultDma, bay.Port);

        Assert.Empty(bay.Files);
    }

    [Fact]
    public async Task WithoutOplsPartitionReadingSettingsIsAnError()
    {
        using var bay = new FakeLoadoutBay(disk: Disk) { HasOplPartition = false };

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => BayGameChanges.ReadSettingsAsync(bay.Listed, "127.0.0.1", Rtcw, bay.Port));

        Assert.Equal(BayWire.StatusNotFound, error.Status);
    }

    // Another PS2 at the page's address has settings of its own for the game, which are never shown as this list's.
    [Fact]
    public async Task AnotherPs2sSettingsAreNotRead()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.ConsoleInfo = bay.ConsoleInfo.TrimEnd('\n') + "\nconsole_id=0123456789ABCDEF\n";
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = "$Compatibility=1\r\n"u8.ToArray();
        foreach (var (listed, told) in new[] { (ListedPs2.WithoutOpl(bay.Listed.Host, "OTHER"), true), (ListedPs2.None, false) })
        {
            Assert.Equal(told, (await Assert.ThrowsAsync<OtherPs2Exception>(() => BayGameChanges.ReadSettingsAsync(listed, "127.0.0.1", Rtcw, bay.Port))).Told);
            Assert.DoesNotContain(BayWire.CommandFileRead, bay.Commands);
        }
    }

    // Install skips a game that is on the PS2 already.
    [Fact]
    public void TheAdviceForSuchAGameWorks() =>
        Assert.EndsWith("To change them here, remove the game, then install it with Loadout.", OplGameSettings.OtherFile, StringComparison.Ordinal);

    // F-M3: OPL opens SLUS_210.05;.cfg for a header that keeps the ;1, so a card or modes under the usual name would never be read.
    [Theory]
    [InlineData("SLUS_210.05", true)]
    [InlineData(null, true)]
    [InlineData("SLUS_210.05;1", false)]
    [InlineData("slus_210.05", false)]
    public void AGameWhoseSettingsHaveAnotherNameIsTold(string? startup, bool usual) =>
        Assert.Equal(usual, OplGameSettings.HasUsualFile(new InstalledGameRow("PP.TEST", "Kingdom Hearts II", "SLUS-21005", 0, 0x40, 4, 0x14, 1) { Startup = startup }));
}
