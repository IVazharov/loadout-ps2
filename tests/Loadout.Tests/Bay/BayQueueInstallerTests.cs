using System.Text;
using Loadout.Fakes;
using Loadout.Images;
using Loadout.Library;

namespace Loadout.Bay;

public sealed class BayQueueInstallerTests : IDisposable
{
    private static readonly BayFreeSpace Disk = new(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000);

    private readonly string _folder = Directory.CreateTempSubdirectory("loadout-queue-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task TheListReadAfterTheInstallsKeepsTheMemoryCards()
    {
        // A tester's video (2026-11-19): after an install, Installed Games showed no memory cards until the next Connect.
        using var bay = new FakeLoadoutBay(disk: Disk, games: [("PP.SLES-53886.HDL.Game_One", BayGameTests.Synthetic("Game One", "SLES_538.86"))]);
        bay.Files[(BayFolder.Vmc, "SLES_538.86_0.bin")] = new byte[8 << 20];
        bay.Files[(BayFolder.Cfg, "SLES_538.86.cfg")] = Encoding.UTF8.GetBytes("$VMC_0=SLES_538.86_0\r\n");

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [Image("SLUS-20043", "One", 2)], port: bay.Port, dataPort: bay.DataPort);

        var game = Assert.Single(run.Library!.Games, row => row.Title == "Game One");
        Assert.Equal(new MemoryCardStatus(MemoryCardKind.Present, "SLES_538.86_0", 8 << 20), game.MemoryCard);
        Assert.Null(run.Library.MemoryCardError);
    }

    [Fact]
    public async Task ReadyGamesAreInstalledGamesOnThePs2AreSkippedAndIncompleteInstallsReplaced()
    {
        using var bay = new FakeLoadoutBay(disk: Disk, games:
        [
            ("PP.SLUS-20675.HDL.Mythic_s_Keep_", BayGameTests.Synthetic("Mythic's Keep - Deep Crossing 2", "SLUS_206.75")),
            ("PP.SLUS-20035.HDL.Mythic_s_Keep_", new byte[HdlGameHeader.Bytes]),
        ]);
        var starWars = Image("SLUS-20043", "Moon Wars - Super Rocket Racing", 12);
        var queue = new[]
        {
            starWars,
            Image("SLUS-20675", "Mythic's Keep - Deep Crossing 2", 4),
            Image("SLUS-20035", "Mythic's Keep - Deep Crossing", 4),
            Image("SLES-50003", "Needs a chd conversion", 4) with { Status = QueueItemStatus.NeedsConversion },
        };

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", queue, port: bay.Port, dataPort: bay.DataPort);

        Assert.Equal(
            [BayInstallOutcome.Installed, BayInstallOutcome.AlreadyOnPs2, BayInstallOutcome.Installed, BayInstallOutcome.NotReady],
            run.Results.Select(result => result.Outcome));
        Assert.Equal(File.ReadAllBytes(queue[2].DataFile!), bay.Installed);
        Assert.Equal(2, bay.InstallRequests.Count);
        Assert.NotNull(run.Library);
        Assert.DoesNotContain(bay.Games, game => game.Partition == "PP.SLUS-20035.HDL.Mythic_s_Keep_");
    }

    [Fact]
    public async Task AFailedCheckIsRemovedFromThePs2AndSaysSo()
    {
        using var bay = new FakeLoadoutBay(disk: Disk) { CorruptByteAt = 5 };

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [Image("SLUS-20043", "One", 2)], checkCopies: true, port: bay.Port, dataPort: bay.DataPort);

        var result = Assert.Single(run.Results);
        Assert.Equal(BayInstallOutcome.CheckFailed, result.Outcome);
        Assert.False(result.PartialCopyLeft);
        Assert.EndsWith("Its partial copy was removed from the PS2.", result.Message, StringComparison.Ordinal);
        Assert.Equal(1, bay.RemovedInstalls);
    }

    [Fact]
    public async Task APartialCopyLoadoutBayCouldNotRemoveIsReported()
    {
        using var bay = new FakeLoadoutBay(disk: Disk) { CorruptByteAt = 5, RemovesFailedInstalls = false };

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [Image("SLUS-20043", "One", 2)], checkCopies: true, port: bay.Port, dataPort: bay.DataPort);

        var result = Assert.Single(run.Results);
        Assert.True(result.PartialCopyLeft);
        Assert.Contains("could not be removed", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnImageThatCannotBeReadMidwaySaysSoRatherThanBlamingTheNetwork()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        var image = Image("SLUS-20043", "Damaged", 4);
        await using var failing = new FailingStream(File.ReadAllBytes(image.DataFile!), failAfter: 2048);
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var ex = await Assert.ThrowsAsync<LoadoutBayException>(() => client.InstallAsync(BayQueueInstaller.RequestFor(image)!, failing, dataPort: bay.DataPort));

        Assert.StartsWith("Its image could not be read, so the game was not installed. The chd is damaged.", ex.Message, StringComparison.Ordinal);
        Assert.EndsWith("Its partial copy was removed from the PS2.", ex.Message, StringComparison.Ordinal);
        Assert.NotEqual(0, ex.Status);
    }

    // Gives its bytes, then fails the way a damaged chd does.
    private sealed class FailingStream(byte[] bytes, int failAfter) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position >= failAfter)
            {
                throw new IOException("The chd is damaged.");
            }

            return base.ReadAsync(buffer[..(int)Math.Min(buffer.Length, failAfter - Position)], cancellationToken);
        }
    }

    [Fact]
    public async Task AGameLargerThanTheFreeSpaceIsSkippedWithoutBeingSent()
    {
        using var bay = new FakeLoadoutBay(disk: Disk with { FreeSectors = 10 * 4 });

        var run = await BayQueueInstaller.RunAsync(
            "127.0.0.1", [Image("SLUS-20043", "Too big", 11), Image("SLUS-20044", "Fits", 10)], port: bay.Port, dataPort: bay.DataPort);

        Assert.Equal([BayInstallOutcome.DoesNotFit, BayInstallOutcome.Installed], run.Results.Select(result => result.Outcome));
        Assert.Single(bay.InstallRequests);
    }

    [Fact]
    public async Task ARefusalFromLoadoutBayMovesOnToTheNextGame()
    {
        using var bay = new FakeLoadoutBay(disk: Disk) { InstallBeginStatus = BayWire.StatusNoSpace };

        var run = await BayQueueInstaller.RunAsync(
            "127.0.0.1", [Image("SLUS-20043", "One", 2), Image("SLUS-20044", "Two", 2)], port: bay.Port, dataPort: bay.DataPort);

        Assert.Equal([BayInstallOutcome.DoesNotFit, BayInstallOutcome.DoesNotFit], run.Results.Select(result => result.Outcome));
        Assert.Equal(2, bay.InstallRequests.Count);
        Assert.NotNull(run.Library);
    }

    [Theory]
    [InlineData("apa_jail=0\napa_limit=268435456\napa_past_limit=0\n", "There isn't room for this game in the first 128 GB of this disk, the part Sony's HDD Browser can read.")]
    [InlineData("apa_jail=1\napa_limit=41945088\napa_past_limit=0\n", "There isn't room in the PS2's part of this disk for this game.")]
    [InlineData("apa_jail=1\n", "There isn't room in the PS2's part of this disk for this game.")]
    public async Task AGamePastWhereNewPartitionsMustEndIsSkippedSayingWhy(string limit, string why)
    {
        // FREE_SPACE counts only the part within the limit: a fenced disk's total is at most the limit.
        using var bay = new FakeLoadoutBay(disk: Disk with { TotalSectors = BayDiskLimit.SonySectors })
        {
            InstallBeginStatus = BayWire.StatusTooLarge,
            ConsoleInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\n" + limit,
        };

        var run = await BayQueueInstaller.RunAsync(
            "127.0.0.1", [Image("SLUS-20043", "One", 2), Image("SLUS-20044", "Two", 2)], port: bay.Port, dataPort: bay.DataPort);

        Assert.Equal([BayInstallOutcome.DoesNotFit, BayInstallOutcome.DoesNotFit], run.Results.Select(result => result.Outcome));
        Assert.All(run.Results, result => Assert.EndsWith(" was skipped: " + why, result.Message, StringComparison.Ordinal));
        // The cause is asked once a run.
        Assert.Single(bay.Commands, command => command == BayWire.CommandConsoleInfo);
    }

    [Theory]
    [InlineData("apa_jail=0\napa_limit=268435456\napa_past_limit=0\n", " was skipped: There isn't room for this game in the first 128 GB of this disk, the part Sony's HDD Browser can read.")]
    [InlineData("apa_jail=1\napa_limit=41945088\napa_past_limit=0\n", " was skipped: There isn't room in the PS2's part of this disk for this game.")]
    [InlineData("apa_jail=0\napa_limit=0\napa_past_limit=0\n", " GB free.")]
    public async Task AGameTheFreeSpaceWithinTheLimitCantHoldIsSkippedSayingWhy(string limit, string ending)
    {
        // FREE_SPACE counts only the room within the limit, so a fenced disk with its list at the 128 GB line has none:
        // the game is skipped before Loadout Bay is asked to make it, in the words of the cause, asked once a run.
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(TotalSectors: 268435456, FreeSectors: 0))
        {
            ConsoleInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\n" + limit,
        };

        var run = await BayQueueInstaller.RunAsync(
            "127.0.0.1", [Image("SLUS-20043", "One", 2), Image("SLUS-20044", "Two", 2)], port: bay.Port, dataPort: bay.DataPort);

        Assert.Equal([BayInstallOutcome.DoesNotFit, BayInstallOutcome.DoesNotFit], run.Results.Select(result => result.Outcome));
        Assert.All(run.Results, result => Assert.EndsWith(ending, result.Message, StringComparison.Ordinal));
        Assert.Empty(bay.InstallRequests);
        Assert.Single(bay.Commands, command => command == BayWire.CommandConsoleInfo);
    }

    [Fact]
    public async Task AGameSkippedForRoomOnADiskOf128GbOrLessKeepsTheNumbers()
    {
        // Sony's 40 GB disk with the HDD Browser, simply full: Loadout Bay 0.12.0-dev.62 to dev.67 told the 128 GB line
        // past the disk's end, which keeps nothing out, so the skip gives the numbers, not the 128 GB words.
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(TotalSectors: 0x05000000, FreeSectors: 0))
        {
            ConsoleInfo = "romver=0160EC20020319\nhdd_boot=1\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\napa_limit=268435456\napa_past_limit=0\n"
                + "config_unparsed=0\nmarker=hdd0:__system/osd100/hosdsys.elf\n",
        };

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [Image("SLUS-20043", "One", 2)], port: bay.Port, dataPort: bay.DataPort);

        var message = Assert.Single(run.Results).Message;
        Assert.Contains(" was skipped: it needs ", message, StringComparison.Ordinal);
        Assert.EndsWith(" GB free.", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGameSkippedForRoomOnALoadoutBayThatCantSayTheLimitKeepsTheNumbers()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(TotalSectors: 268435456, FreeSectors: 0)) { KnowsPaths = false };

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [Image("SLUS-20043", "One", 2)], port: bay.Port, dataPort: bay.DataPort);

        var message = Assert.Single(run.Results).Message;
        Assert.Contains(" was skipped: it needs ", message, StringComparison.Ordinal);
        Assert.EndsWith(" GB free.", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusalPastTheApaAreaFromALoadoutBayThatCantSayWhyKeepsTheApaJailWords()
    {
        using var bay = new FakeLoadoutBay(disk: Disk) { InstallBeginStatus = BayWire.StatusTooLarge, KnowsPaths = false };

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [Image("SLUS-20043", "One", 2)], port: bay.Port, dataPort: bay.DataPort);

        Assert.EndsWith(" was skipped: There isn't room in the PS2's part of this disk for this game.", Assert.Single(run.Results).Message, StringComparison.Ordinal);
        Assert.NotNull(run.Library);
    }

    [Fact]
    public async Task EachResultIsReportedAsItsGameFinishes()
    {
        using var bay = new FakeLoadoutBay(disk: Disk with { FreeSectors = 10 * 4 });
        var finished = new List<(BayInstallOutcome Outcome, int InstallsSoFar)>();

        var run = await BayQueueInstaller.RunAsync(
            "127.0.0.1",
            [Image("SLUS-20043", "Too big", 11), Image("SLUS-20044", "Fits", 2), Image("SLUS-20045", "Fits too", 2)],
            port: bay.Port,
            dataPort: bay.DataPort,
            finished: new SynchronousProgress<BayQueueResult>(result => finished.Add((result.Outcome, bay.InstallRequests.Count))));

        Assert.Equal(
            [(BayInstallOutcome.DoesNotFit, 0), (BayInstallOutcome.Installed, 1), (BayInstallOutcome.Installed, 2)],
            finished);
        Assert.Equal(run.Results.Select(result => result.Outcome), finished.Select(result => result.Outcome));
        Assert.StartsWith("PP.SLUS-20044", run.Results[1].PartitionName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LosingLoadoutBayWhenReadingTheListBackKeepsTheResults()
    {
        // The first list is read before the games, the second after them.
        using var bay = new FakeLoadoutBay(disk: Disk) { HangUpOn = (BayWire.CommandListGames, 2) };

        var run = await BayQueueInstaller.RunAsync(
            "127.0.0.1", [Image("SLUS-20043", "One", 2), Image("SLUS-20044", "Two", 2)], port: bay.Port, dataPort: bay.DataPort);

        Assert.Equal([BayInstallOutcome.Installed, BayInstallOutcome.Installed], run.Results.Select(result => result.Outcome));
        Assert.Null(run.Library);
        Assert.False(run.LostConnection);
    }

    [Fact]
    public async Task LosingLoadoutBayAfterAFailedCheckKeepsThatResultAsTheNews()
    {
        using var bay = new FakeLoadoutBay(disk: Disk) { CorruptByteAt = 0, HangUpOn = (BayWire.CommandListGames, 2) };

        var run = await BayQueueInstaller.RunAsync(
            "127.0.0.1", [Image("SLUS-20043", "One", 2), Image("SLUS-20044", "Two", 2)], checkCopies: true, port: bay.Port, dataPort: bay.DataPort);

        Assert.Equal([BayInstallOutcome.CheckFailed, BayInstallOutcome.CheckFailed], run.Results.Select(result => result.Outcome));
        Assert.Null(run.Library);
        Assert.False(run.LostConnection);
    }

    [Fact]
    public async Task LosingLoadoutBayDuringAGameIsALostConnection()
    {
        // The second game's install is the one that loses the connection.
        using var bay = new FakeLoadoutBay(disk: Disk) { HangUpOn = (BayWire.CommandInstallBegin, 2) };

        var run = await BayQueueInstaller.RunAsync(
            "127.0.0.1", [Image("SLUS-20043", "One", 2), Image("SLUS-20044", "Two", 2)], port: bay.Port, dataPort: bay.DataPort);

        Assert.Equal([BayInstallOutcome.Installed, BayInstallOutcome.Failed], run.Results.Select(result => result.Outcome));
        Assert.Null(run.Library);
        Assert.True(run.LostConnection);
    }

    [Fact]
    public async Task LosingLoadoutBayWhenReadingTheFreeSpaceBackStopsTheQueueAndKeepsTheResults()
    {
        // The first free space is read before the games, the second after the first game.
        using var bay = new FakeLoadoutBay(disk: Disk) { HangUpOn = (BayWire.CommandFreeSpace, 2) };

        var run = await BayQueueInstaller.RunAsync(
            "127.0.0.1", [Image("SLUS-20043", "One", 2), Image("SLUS-20044", "Two", 2)], port: bay.Port, dataPort: bay.DataPort);

        Assert.Equal([BayInstallOutcome.Installed, BayInstallOutcome.NotRun], run.Results.Select(result => result.Outcome));
        Assert.Null(run.Library);
        Assert.True(run.LostConnection);
    }

    [Fact]
    public async Task LosingLoadoutBayBeforeAnyGameStillFails()
    {
        using var bay = new FakeLoadoutBay(disk: Disk) { HangUpOn = (BayWire.CommandListGames, 1) };

        await Assert.ThrowsAsync<LoadoutBayException>(() => BayQueueInstaller.RunAsync(
            "127.0.0.1", [Image("SLUS-20043", "One", 2)], port: bay.Port, dataPort: bay.DataPort));
        Assert.Empty(bay.InstallRequests);
    }

    [Fact]
    public void OnlyAReadyImageWithADiscIdMakesARequest()
    {
        var ready = Image("SLUS-20043", "Moon Wars - Super Rocket Racing", 3);

        var request = BayQueueInstaller.RequestFor(ready);

        Assert.Equal(new BayInstallRequest("SLUS-20043", "SLUS_200.43", "Moon Wars - Super Rocket Racing", 3, 0, HdlDiscTypes.Ps2Cd), request);
        Assert.Null(BayQueueInstaller.RequestFor(ready with { Status = QueueItemStatus.Duplicate }));
        Assert.Null(BayQueueInstaller.RequestFor(ready with { DiscId = null }));
    }

    // A headerless image of random sectors, queued as Ready.
    private QueuePreviewItem Image(string discId, string title, int sectors)
    {
        var path = Path.Combine(_folder, discId + ".iso");
        var bytes = new byte[sectors * 2048];
        new Random(sectors).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        return new QueuePreviewItem
        {
            SourceFile = path,
            DataFile = path,
            DiscId = discId,
            DetectedTitle = title,
            Layer0Sectors = (uint)sectors,
            HdlDiscType = HdlDiscTypes.Ps2Cd,
            Status = QueueItemStatus.Ready,
        };
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
