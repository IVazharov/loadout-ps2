using Loadout.Core;
using Loadout.Fakes;
using Loadout.Images;
using Loadout.Library;

namespace Loadout.Bay;

public sealed class BayGameChangesTests
{
    private static readonly BayFreeSpace Disk = new(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000);

    // The question after a removed game sends the user to the tab that deletes its card only where that works: asked on the same
    // connection, and only for a game whose settings named a card.
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false, "0.11.0")]
    public async Task RemoveSaysWhetherTheCardsItLeavesCanBeDeleted(bool tellsThePs2, bool hasCard, bool canDelete, string version = Cards.Ps2CardReader.MinBayVersion)
    {
        const string Partition = "PP.SLUS-21005.HDL.KH2";
        using var bay = new FakeLoadoutBay(version: version, disk: Disk, games: [(Partition, BayGameTests.Synthetic("Kingdom Hearts II", "SLUS_210.05"))]);
        if (!tellsThePs2)
        {
            bay.ConsoleInfo = "romver=0160EC20020319\nopl_partition=+OPL\n";
        }

        var card = hasCard ? MemoryCardStatus.None with { Card2 = "SLUS_210.05_1" } : MemoryCardStatus.None;

        var removal = await BayGameChanges.RemoveAsync(bay.Listed, "127.0.0.1", [new InstalledGameRow(Partition, "Kingdom Hearts II", "SLUS-21005", 0, 0x40, 4, 0x14, 1, MemoryCard: card)], bay.Port);

        Assert.Equal((1, canDelete), (removal.Removed.Count, removal.CardsCanBeDeleted));
        // Asked which PS2 it is before the first change, and, only for a card that stays, whether it can go.
        Assert.Equal(hasCard && version != "0.11.0" ? 2 : 1, bay.Commands.Count(command => command == BayWire.CommandConsoleInfo));
    }

    [Fact]
    public async Task RemoveTakesWholeGamesAndIncompleteInstallsAndReportsWhatWasRefused()
    {
        using var bay = new FakeLoadoutBay(disk: Disk, games:
        [
            ("PP.SLUS-20035.HDL.Mythic_s_Keep_", new byte[1024]),
            ("PP.SLUS-20675.HDL.Mythic_s_Keep_", BayGameTests.Synthetic("Mythic's Keep - Deep Crossing 2", "SLUS_206.75")),
            ("PP.SLUS-20043.HDL.Moon_Wars___Su", BayGameTests.Synthetic("Moon Wars - Super Rocket Racing", "SLUS_200.43")),
        ]);
        var rows = (await BayLibrary.ReadAsync("127.0.0.1", bay.Port)).Games;
        bay.Games = bay.Games.Where(g => g.Partition != "PP.SLUS-20043.HDL.Moon_Wars___Su").ToList();

        var removal = await BayGameChanges.RemoveAsync(bay.Listed, "127.0.0.1", rows, bay.Port);

        Assert.Equal(["PP.SLUS-20035.HDL.Mythic_s_Keep_", "PP.SLUS-20675.HDL.Mythic_s_Keep_"], removal.Removed.Select(g => g.PartitionName));
        var failure = Assert.Single(removal.Failed);
        Assert.Equal("PP.SLUS-20043.HDL.Moon_Wars___Su", failure.Game.PartitionName);
        Assert.Equal(BayWire.DescribeStatus(BayWire.StatusNotFound), failure.Reason);
        Assert.Empty(bay.Games);
        Assert.Equal(
            [
                BayWire.CommandHello, BayWire.CommandFreeSpace, BayWire.CommandListGames, BayWire.CommandFileList, BayWire.CommandFileList, BayWire.CommandConsoleInfo,
                BayWire.CommandHello, BayWire.CommandConsoleInfo, BayWire.CommandRemoveIncomplete, BayWire.CommandDeleteGame, BayWire.CommandDeleteGame,
            ],
            bay.Commands);
    }

    [Fact]
    public async Task AGameThatMayStillGoIsNotToldAsKept()
    {
        using var bay = new FakeLoadoutBay(disk: Disk, games:
        [
            ("PP.SLUS-20675.HDL.Mythic_s_Keep_", BayGameTests.Synthetic("Mythic's Keep - Deep Crossing 2", "SLUS_206.75")),
            ("PP.SLUS-20043.HDL.Moon_Wars___Su", BayGameTests.Synthetic("Moon Wars - Super Rocket Racing", "SLUS_200.43")),
        ]);
        var rows = (await BayLibrary.ReadAsync("127.0.0.1", bay.Port)).Games;
        bay.BeforeCommand = _ => bay.ListChangeStatus = bay.Commands.Count(command => command == BayWire.CommandDeleteGame) == 1 ? BayWire.StatusChangeHeld : BayWire.StatusIo;

        var removal = await BayGameChanges.RemoveAsync(bay.Listed, "127.0.0.1", rows, bay.Port);

        Assert.Empty(removal.Removed);
        Assert.Equal([true, false], removal.Failed.Select(failure => failure.MayStillGo).OrderDescending());
        var (wait, stays) = (removal.Failed.Single(failure => failure.MayStillGo).Game.Title, removal.Failed.Single(failure => !failure.MayStillGo).Game.Title);
        Assert.Equal("Not removed: " + stays + ". Not removed yet: " + wait + ", which may still go when Loadout Bay next starts. Logs has the reasons.", removal.NotRemoved);
        Assert.Equal(string.Empty, (removal with { Failed = [] }).NotRemoved);

        // One reason for all of them stands there itself.
        var why = removal.Failed.Single(failure => !failure.MayStillGo);
        Assert.EndsWith(".", why.Reason, StringComparison.Ordinal);
        Assert.Equal("Not removed: " + stays + ". " + why.Reason, (removal with { Failed = [why] }).NotRemoved);
        Assert.Equal("Not removed: " + stays + ", " + stays + ". " + why.Reason, (removal with { Failed = [why, why] }).NotRemoved);
    }

    [Fact]
    public async Task AnEditStartsFromTheHeaderAsThePs2HoldsItNow()
    {
        using var bay = new FakeLoadoutBay(disk: Disk, games:
            [("PP.SLUS-20675.HDL.Mythic_s_Keep_", BayGameTests.Synthetic("Mythic's Keep - Deep Crossing 2", "SLUS_206.75"))]);

        var row = await BayGameChanges.EditAsync(bay.Listed, "127.0.0.1", "PP.SLUS-20675.HDL.Mythic_s_Keep_", edit => edit with { CompatibilityModeFlags = 0x81 }, bay.Port);

        Assert.Equal("Mythic's Keep - Deep Crossing 2", row.Title);
        Assert.Equal(0x81, row.CompatibilityModeFlags);
        Assert.Equal(HdlDiscTypes.Ps2Dvd, row.DiscType);
        Assert.Equal([BayWire.CommandHello, BayWire.CommandConsoleInfo, BayWire.CommandReadEntry, BayWire.CommandUpdateGame], bay.Commands);
    }

    [Fact]
    public void OnlyGamesLoadoutBayCanTakeAreOfferedForRemoveAndEdit()
    {
        var whole = new BayGame("PP.SLUS-20675.HDL.Mythic_s_Keep_", HdlGameHeader.TryRead(BayGameTests.Synthetic("Game", "SLUS_206.75"))).ToInstalledGameRow();
        var incomplete = new BayGame("PP.SLUS-20035.HDL.Mythic_s_Keep_", null, Incomplete: true).ToInstalledGameRow();
        var unreadable = new BayGame("PP.SLUS-20043.HDL.Moon_Wars___Su", null).ToInstalledGameRow();
        var homebrew = new BayGame("PP.HOMEBREW", HdlGameHeader.TryRead(BayGameTests.Synthetic("Homebrew", "BOOT.ELF"))).ToInstalledGameRow();

        Assert.True(BayGameChanges.CanRemove(whole) && BayGameChanges.CanEdit(whole));
        Assert.True(BayGameChanges.CanRemove(incomplete) && !BayGameChanges.CanEdit(incomplete));
        Assert.False(BayGameChanges.CanRemove(unreadable) || BayGameChanges.CanEdit(unreadable));
        Assert.False(BayGameChanges.CanRemove(homebrew) || BayGameChanges.CanEdit(homebrew));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(0)]
    public async Task SettingsThatWereResetNeverComeBackFromAnUnfinishedWrite(int cutAtDelete)
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = "$Compatibility=3\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg.part")] = "$Compatibility=7\r\n"u8.ToArray();
        Assert.True(DiscId.TryParse("SLUS-20297", out var rtcw));
        bay.HangUpOn = cutAtDelete == 0 ? null : (BayWire.CommandFileDelete, cutAtDelete);
        bay.HangUpAfterDoing = true;

        var reset = BayGameChanges.SaveSettingsAsync(bay.Listed, "127.0.0.1", rtcw, 0, OplGameSettings.DefaultDma, bay.Port);
        if (cutAtDelete == 0)
        {
            await reset;
        }
        else
        {
            await Assert.ThrowsAsync<LoadoutBayException>(() => reset);
        }

        bay.HangUpOn = null;
        await BayLeftovers.ClearAsync("127.0.0.1", bay.Port);

        // Cut between the two, the settings are still the ones before: never the unfinished ones.
        Assert.Equal(cutAtDelete == 1 ? ["SLUS_202.97.cfg"] : [], bay.Files.Keys.Select(key => key.Name));
        Assert.DoesNotContain(bay.Files.Values, content => content.AsSpan().IndexOf("=7"u8) >= 0);
    }

    [Fact]
    public async Task CleaningUpKeepsWhatAnotherCopyOfTheDiscStillUses()
    {
        // Two partitions of one disc, made by another tool; one of them was removed.
        using var bay = new FakeLoadoutBay(disk: Disk, games: [("PP.SLUS-20297.HDL.COPY", BayGameTests.Synthetic("Castle", "SLUS_202.97"))]);
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = [5];
        bay.Files[(BayFolder.Art, "SLUS_202.97_COV.png")] = [1];
        bay.Files[(BayFolder.Cfg, "SCUS_973.99.cfg")] = [6];
        Assert.True(DiscId.TryParse("SLUS-20297", out var kept));
        Assert.True(DiscId.TryParse("SCUS-97399", out var gone));

        var removal = await BayGameChanges.RemoveOplFilesAsync(bay.Listed, "127.0.0.1", [kept, gone], bay.Port);

        Assert.Equal(["CFG/SCUS_973.99.cfg"], removal.Deleted);
        Assert.Equal(["SLUS_202.97.cfg", "SLUS_202.97_COV.png"], bay.Files.Keys.Select(key => key.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task CleaningUpDeletesOnlyTheseGamesArtAndSettings()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Art, "SLUS_202.97_COV.png")] = [1];
        bay.Files[(BayFolder.Art, "SLUS_202.97_SCR1.png")] = [2];
        bay.Files[(BayFolder.Art, "SLUS_202.970_COV.png")] = [3];
        bay.Files[(BayFolder.Art, "SCUS_973.99_COV.png")] = [4];
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = [5];
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg.part")] = [7];
        bay.Files[(BayFolder.Cfg, "SCUS_973.99.cfg")] = [6];
        Assert.True(DiscId.TryParse("SLUS-20297", out var rtcw));

        var removal = await BayGameChanges.RemoveOplFilesAsync(bay.Listed, "127.0.0.1", [rtcw], bay.Port);

        Assert.Equal(["ART/SLUS_202.97_COV.png", "ART/SLUS_202.97_SCR1.png", "CFG/SLUS_202.97.cfg", "CFG/SLUS_202.97.cfg.part"], removal.Deleted.Order(StringComparer.Ordinal));
        Assert.Empty(removal.Failed);
        Assert.Equal(["SCUS_973.99.cfg", "SCUS_973.99_COV.png", "SLUS_202.970_COV.png"], bay.Files.Keys.Select(key => key.Name).Order(StringComparer.Ordinal));
    }
}
