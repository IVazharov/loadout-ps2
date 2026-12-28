using Loadout.Fakes;

namespace Loadout.Bay;

public sealed class BayLeftoversTests
{
    [Fact]
    public async Task EveryPartFileOfLoadoutsIsDeletedAndNothingElse()
    {
        using var bay = new FakeLoadoutBay();
        bay.Files[(BayFolder.Art, "SLES_502.14_BG.png")] = [1];
        bay.Files[(BayFolder.Art, "SLES_502.14_BG.png.part")] = new byte[300];
        bay.Files[(BayFolder.Cfg, "SLES_502.14.cfg")] = [4];
        bay.Files[(BayFolder.Cfg, "SLES_502.14.cfg.part")] = new byte[20];
        bay.Files[(BayFolder.App, "loadout-bay.elf")] = [2];
        bay.Files[(BayFolder.App, "loadout-bay.elf.part")] = new byte[40];
        bay.Files[(BayFolder.App, "title.cfg")] = [5];
        bay.Files[(BayFolder.App, "title.cfg.part")] = new byte[5];
        bay.Files[(BayFolder.Vmc, "SLUS_200.43_0.bin")] = [3];

        var cleared = await BayLeftovers.ClearAsync("127.0.0.1", bay.Port);

        Assert.Equal(
            ["ART/SLES_502.14_BG.png.part", "CFG/SLES_502.14.cfg.part", "APPS/Loadout-Bay/loadout-bay.elf.part", "APPS/Loadout-Bay/title.cfg.part"],
            cleared.Select(file => file.Path));
        Assert.Equal(300, cleared[0].Bytes);
        Assert.Equal(
            [(BayFolder.Art, "SLES_502.14_BG.png"), (BayFolder.Cfg, "SLES_502.14.cfg"), (BayFolder.Vmc, "SLUS_200.43_0.bin"), (BayFolder.App, "loadout-bay.elf"), (BayFolder.App, "title.cfg")],
            bay.Files.Keys.OrderBy(key => key.Folder).ThenBy(key => key.Name, StringComparer.Ordinal));
    }

    // Every name Loadout sends artwork and settings under, for each game: gone once a write was cut short.
    [Theory]
    [InlineData(BayFolder.Art, "SLES_502.14_COV.png")]
    [InlineData(BayFolder.Art, "SLES_502.14_COV.jpg")]
    [InlineData(BayFolder.Art, "SLUS_200.02_ICO.png")]
    [InlineData(BayFolder.Art, "SLUS_200.02_BG.jpg")]
    [InlineData(BayFolder.Art, "SLUS_200.02_SCR.png")]
    [InlineData(BayFolder.Art, "SLUS_200.02_SCR1.jpg")]
    [InlineData(BayFolder.Art, "SLUS_200.02_SCR2.png")]
    [InlineData(BayFolder.Cfg, "SLUS_200.02.cfg")]
    [InlineData(BayFolder.Cfg, "slus_210.05.cfg")]
    public async Task APartUnderANameOfLoadoutsGoes(BayFolder folder, string name)
    {
        using var bay = new FakeLoadoutBay();
        bay.Files[(folder, name)] = [1];
        bay.Files[(folder, name + ".part")] = new byte[20];
        Assert.Equal(name + ".part", Assert.Single(await BayLeftovers.ClearAsync("127.0.0.1", bay.Port)).Name);
        Assert.Equal((folder, name), Assert.Single(bay.Files.Keys));
    }

    // A replace cut right before the new file got its name leaves that name missing, and the Files tab's bar tells the cut by the .part.
    // So a Connect leaves it, and says nothing of it beside a .bak, as deleting it would take the way back away; a first copy cut short is told, as it only takes room.
    [Theory]
    [InlineData(BayFolder.Art, "SLES_502.14_COV.png", true)]
    [InlineData(BayFolder.Art, "SLES_502.14_COV.png", false)]
    [InlineData(BayFolder.App, "loadout-bay.elf", true)]
    [InlineData(BayFolder.App, "title.cfg", false)]
    public async Task APartWhoseNameIsMissingStays(BayFolder folder, string name, bool bak)
    {
        using var bay = new FakeLoadoutBay();
        bay.Files[(folder, name + ".part")] = [4, 5, 6, 7];
        if (bak)
        {
            bay.Files[(folder, name + ".bak")] = [1, 2, 3];
        }

        var there = bay.Files.Keys.ToHashSet();
        var told = await BayLeftovers.ClearAsync("127.0.0.1", bay.Port);

        Assert.Equal(bak ? [] : [(name + ".part", true, (string?)null)], told.Select(file => (file.Name, file.Stays, file.Problem)));
        Assert.Equal(there, bay.Files.Keys.ToHashSet());
    }

    // A name neither Loadout nor OPL gives a file there is somebody's own, and a card's part may hold saves: neither goes without a copy.
    [Theory]
    [InlineData(BayFolder.Art, "my.zip.part")]
    [InlineData(BayFolder.Art, "SLES_502.14_COV.png.old.part")]
    [InlineData(BayFolder.Art, "SLES_502.14_MINE.png.part")]
    [InlineData(BayFolder.Art, "SLES_502.14_COV.bmp.part")]
    [InlineData(BayFolder.Art, "mine_COV.png.part")]
    [InlineData(BayFolder.Cfg, "mine.cfg.part")]
    [InlineData(BayFolder.Cfg, "SLES_502.14.part")]
    [InlineData(BayFolder.Vmc, "SLES_537.96_0.bin.part")]
    [InlineData(BayFolder.Vmc, "notes.part")]
    [InlineData(BayFolder.App, "notes.txt.part")]
    public async Task APartUnderAnotherNameStays(BayFolder folder, string name)
    {
        var bytes = "$Compatibility=3\r\n"u8.ToArray();
        foreach (var beside in new[] { false, true })
        {
            using var bay = new FakeLoadoutBay();
            bay.Files[(folder, name)] = bytes;
            if (beside)
            {
                bay.Files[(folder, name[..^5])] = [1];
            }

            var before = bay.Files.Keys.ToHashSet();
            var there = await BayLeftovers.ClearAsync("127.0.0.1", bay.Port);

            Assert.Equal(before, bay.Files.Keys.ToHashSet());
            Assert.Equal(bytes, bay.Files[(folder, name)]);
            var stays = Assert.Single(there);
            Assert.Equal((name, true, false, null), (stays.Name, stays.Stays, stays.PutBack, stays.Problem));
            Assert.DoesNotContain(bay.Commands, command => command is BayWire.CommandFileWrite or BayWire.CommandFileDelete or BayWire.CommandFileCommit);
        }
    }

    [Fact]
    public async Task AGamesWholeSettingsWhoseFileIsMissingGetTheirNameBack()
    {
        var settings = "$Compatibility=3\r\n$VMC_0=SLES_502.14_0\r\n"u8.ToArray();
        using var bay = new FakeLoadoutBay();
        bay.Files[(BayFolder.Cfg, "SLES_502.14.cfg.part")] = settings;

        var cleared = Assert.Single(await BayLeftovers.ClearAsync("127.0.0.1", bay.Port));

        Assert.True(cleared.PutBack);
        Assert.Equal((BayFolder.Cfg, "SLES_502.14.cfg"), Assert.Single(bay.Files.Keys));
        Assert.Equal(settings, bay.Files[(BayFolder.Cfg, "SLES_502.14.cfg")]);

        // A write would go through the .part, the only copy, and empty it first.
        Assert.DoesNotContain(BayWire.CommandFileWrite, bay.Commands);
        Assert.DoesNotContain(BayWire.CommandFileDelete, bay.Commands);
    }

    [Theory]
    [InlineData(BayWire.CommandFileRead, false)]
    [InlineData(BayWire.CommandFileCommit, false)]
    [InlineData(BayWire.CommandFileCommit, true)]
    public async Task ACutAtAnyStepOfThatLeavesTheSettingsWholeAndTheNextConnectEndsIt(uint command, bool done)
    {
        var settings = "$Compatibility=3\r\n"u8.ToArray();
        using var bay = new FakeLoadoutBay { HangUpOn = (command, 1), HangUpAfterDoing = done };
        bay.Files[(BayFolder.Cfg, "SLES_502.14.cfg.part")] = settings;

        await Assert.ThrowsAsync<LoadoutBayException>(() => BayLeftovers.ClearAsync("127.0.0.1", bay.Port));
        Assert.Equal(settings, Assert.Single(bay.Files).Value);

        bay.HangUpOn = null;
        await BayLeftovers.ClearAsync("127.0.0.1", bay.Port);
        Assert.Equal((BayFolder.Cfg, "SLES_502.14.cfg"), Assert.Single(bay.Files.Keys));
        Assert.Equal(settings, bay.Files[(BayFolder.Cfg, "SLES_502.14.cfg")]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("$Compatibility=3\r\n$VMC_0=SLES_5")]
    public async Task SettingsThatMayBeCutShortStayAsTheyAre(string text)
    {
        var settings = System.Text.Encoding.ASCII.GetBytes(text);
        using var bay = new FakeLoadoutBay();
        bay.Files[(BayFolder.Cfg, "SLES_502.14.cfg.part")] = settings;

        Assert.Empty(await BayLeftovers.ClearAsync("127.0.0.1", bay.Port));

        Assert.Equal((BayFolder.Cfg, "SLES_502.14.cfg.part"), Assert.Single(bay.Files.Keys));
        Assert.Equal(settings, bay.Files[(BayFolder.Cfg, "SLES_502.14.cfg.part")]);
    }

    [Theory]
    [InlineData(65536, true)]
    [InlineData(65537, false)]
    public async Task SettingsLongerThanAnyWriteInOnePieceStayAsTheyAre(int size, bool putBack)
    {
        // Up to 64 KB is one FILE_WRITE; a longer .part may hold only its first pieces, each of which can end a line.
        using var bay = new FakeLoadoutBay();
        bay.Files[(BayFolder.Cfg, "SLES_502.14.cfg.part")] = [.. Enumerable.Repeat((byte)'\n', size)];

        var cleared = await BayLeftovers.ClearAsync("127.0.0.1", bay.Port);

        Assert.Equal(putBack, cleared.Any(file => file.PutBack));
        Assert.Equal("SLES_502.14.cfg" + (putBack ? "" : ".part"), Assert.Single(bay.Files.Keys).Name);
    }

    [Fact]
    public async Task ALeftoverThatCantGoIsToldAndTheOthersAreStillCleared()
    {
        using var bay = new FakeLoadoutBay { FileDeleteStatus = BayWire.StatusIo };
        bay.Files[(BayFolder.Art, "SLES_502.14_BG.png")] = [1];
        bay.Files[(BayFolder.Art, "SLES_502.14_BG.png.part")] = new byte[300];
        bay.Files[(BayFolder.Cfg, "SLES_502.14.cfg.part")] = "$Compatibility=3\r\n"u8.ToArray();

        var cleared = await BayLeftovers.ClearAsync("127.0.0.1", bay.Port);

        Assert.Equal(["ART/SLES_502.14_BG.png.part", "CFG/SLES_502.14.cfg.part"], cleared.Select(file => file.Path));
        Assert.NotNull(cleared[0].Problem);
        Assert.True(cleared[1] is { PutBack: true, Problem: null });
        Assert.True(bay.Files.ContainsKey((BayFolder.Cfg, "SLES_502.14.cfg")));
    }

    [Fact]
    public void OneThatStaysIsToldAsTheFilesTabTellsAnUnfinishedCopy() => Assert.Equal(
        "VMC/SLES_537.96_0.bin.part (4.6 MB) stays in OPL's partition on the PS2. It may be a copy that stopped part-way: delete it in PS2 Setup's Files tab to free its room.",
        new BayLeftover(BayFolder.Vmc, "SLES_537.96_0.bin.part", 4775936) { Stays = true }.StaysLine);

    [Fact]
    public async Task WithoutOplsPartitionThereIsNothingToClear()
    {
        using var bay = new FakeLoadoutBay { HasOplPartition = false };

        Assert.Empty(await BayLeftovers.ClearAsync("127.0.0.1", bay.Port));
    }

    [Fact]
    public async Task AFileThatFindsNoRoomIsToldAsOplsPartitionsAndLeavesNoPart()
    {
        using var bay = new FakeLoadoutBay { FileWriteStatus = BayWire.StatusNoSpace };
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var error = await Assert.ThrowsAsync<LoadoutBayException>(() => client.WriteFileAsync(BayFolder.Vmc, "SLES_537.96_0.bin", new byte[100]));

        Assert.Equal("OPL's partition on the PS2 has no room for VMC/SLES_537.96_0.bin.", error.Message);
        Assert.Empty(bay.Files);
    }
}
