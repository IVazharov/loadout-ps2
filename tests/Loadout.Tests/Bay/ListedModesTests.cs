using System.Text;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Library;
using Loadout.Persistence;

namespace Loadout.Bay;

/// <summary>
/// The modes and the transfer in Installed Games' list: those of the settings file OPL opens for each game, as Connect reads it, never the
/// game's header, which OPL doesn't read; and nothing where they aren't known.
/// </summary>
public class ListedModesTests
{
    private const string Host = "127.0.0.1";

    // The line beside GAME DETAILS' buttons: where the file differs from the list it says so and what to do, and a file always goes before the header.
    [Theory]
    [InlineData(true, 4, 4, 0, "Most games need no modes. Tick one only if a game doesn't start or stops.")]
    [InlineData(true, 4, 4, 5, "Most games need no modes. Tick one only if a game doesn't start or stops.")]
    [InlineData(true, 4, null, 0, "Most games need no modes. Tick one only if a game doesn't start or stops.")]
    [InlineData(true, 4, 0, 0, "Changed since the last Connect. This is what SLUS_200.01.cfg says now; Connect again shows it in the list.")]
    [InlineData(false, 0, 4, 5, "Changed since the last Connect. OPL has no settings for this game now: no modes, UDMA 4. Connect again shows it in the list.")]
    [InlineData(false, 0, 0, 0, "Most games need no modes. Tick one only if a game doesn't start or stops.")]
    [InlineData(false, 0, 0, 4, "OPL has no settings for this game: no modes, UDMA 4. It carries mode 3 from another tool, which OPL doesn't read.")]
    [InlineData(false, 0, null, 5, "OPL has no settings for this game: no modes, UDMA 4. It carries modes 1, 3 from another tool, which OPL doesn't read.")]
    public void TheLineSaysWhereTheListAndTheFileDiffer(bool isThere, int now, int? listed, int header, string line) =>
        Assert.Equal(line, GamesTexts.SettingsRead(
            "SLUS_200.01.cfg", isThere, new OplModes((byte)now, 7), listed is { } modes ? new OplModes((byte)modes, 7) : null, (byte)header));

    // The file's name is in the (i) alone.
    [Fact]
    public void TheFileIsNamedInTheDetailsTip()
    {
        Assert.Contains(" in OPL's settings file for it (SLUS_200.01.cfg), as OPL's own game settings save them. ", GamesTexts.DetailsTip("SLUS_200.01.cfg"), StringComparison.Ordinal);
        Assert.Contains(" in OPL's settings file for it, as OPL's own game settings save them. ", GamesTexts.DetailsTip(null), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "–", "UDMA 4")]
    [InlineData("Title=One\r\n", "–", "UDMA 4")]
    [InlineData("$Compatibility=4\r\n", "3", "UDMA 4")]
    [InlineData("$Compatibility=129\r\n$DMA=2\r\n", "1, 8", "MDMA 2")]
    [InlineData("$DMA=0\r\n", "–", "MDMA 0")]
    public async Task TheListShowsWhatOplReadsAndNotTheHeader(string? file, string modes, string transfer)
    {
        using var bay = Bay([("PP.SLUS-20001.HDL.One", Header("One", "SLUS_200.01", modes: 0b101, type: 0x20, mode: 1))]);
        if (file is not null)
        {
            bay.Files[(BayFolder.Cfg, "SLUS_200.01.cfg")] = Encoding.ASCII.GetBytes(file);
        }

        var row = Assert.Single((await BayLibrary.ReadAsync(Host, bay.Port)).Games);
        Assert.Equal((modes, transfer), (row.ModesLabel, row.TransferLabel));

        // The header's own stay in the row.
        Assert.Equal((0b101, 0x20, 1), (row.CompatibilityModeFlags, row.TransferType, row.TransferMode));
    }

    // One whose file the PS2 can't read, one installed twice whose copies OPL opens two files for, an unfinished install: not known is not "none".
    [Fact]
    public async Task WhatIsntKnownIsEmpty()
    {
        using var bay = Bay(
        [
            ("PP.SLUS-20001.HDL.One", Header("One", "SLUS_200.01")),
            ("PP.SLUS-20002.HDL.Two", Header("Two", "SLUS_200.02")),
            ("PP.SLUS-20002..Two", Header("Two", "slus_200.02")),
            ("PP.SLUS-20003.HDL.Three", new byte[HdlGameHeader.Bytes]),
            ("PP.SLUS-20004.HDL.Four", Header("Four", "SLUS_200.04")),
        ]);
        foreach (var name in new[] { "SLUS_200.01", "SLUS_200.02", "SLUS_200.03", "SLUS_200.04" })
        {
            bay.Files[(BayFolder.Cfg, name + ".cfg")] = "$Compatibility=4\r\n"u8.ToArray();
        }

        bay.FailReads("Cfg/SLUS_200.01.cfg", 5);
        var games = (await BayLibrary.ReadAsync(Host, bay.Port)).Games;
        Assert.Equal(
            [("Four", "3", "UDMA 4"), ("One", "", ""), ("Three", "", ""), ("Two", "", ""), ("Two", "", "")],
            games.Select(row => (row.Title, row.ModesLabel, row.TransferLabel)).Order());
    }

    // The list saved from the last Connect says nothing of them: they may have changed on the TV since.
    [Fact]
    public async Task ASavedListDoesntKnowThem()
    {
        var folder = Directory.CreateTempSubdirectory("loadout-modes-").FullName;
        try
        {
            using var bay = Bay([("PP.SLUS-20001.HDL.One", Header("One", "SLUS_200.01", modes: 0b101))]);
            var store = new InstalledGameListStore(Path.Combine(folder, "loadout.sqlite"));
            store.Replace((await BayLibrary.ReadAsync(Host, bay.Port)).Games, DateTimeOffset.Now);
            var row = Assert.Single(store.Load()!.Games);
            Assert.Equal((string.Empty, string.Empty, null), (row.ModesLabel, row.TransferLabel, row.Opl));
            Assert.Equal(0b101, row.CompatibilityModeFlags);
        }
        finally
        {
            TempDirectory.Delete(folder);
        }
    }

    private static FakeLoadoutBay Bay((string, byte[])[] games) => new(disk: new BayFreeSpace(1_000_000, 500_000), games: games);

    private static byte[] Header(string title, string startup, byte modes = 0, byte type = 0x40, byte mode = 4)
    {
        var header = BayGameTests.Synthetic(title, startup);
        (header[169], header[170], header[171]) = (modes, type, mode);
        return header;
    }
}
