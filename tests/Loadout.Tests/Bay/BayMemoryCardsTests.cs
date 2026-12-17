using System.Security.Cryptography;
using System.Text;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Images;
using Loadout.Persistence;
using Loadout.Vmc;

namespace Loadout.Bay;

public sealed class BayMemoryCardsTests : IDisposable
{
    private const string Kh2Card = "SLUS_210.05_0";

    private static readonly BayFreeSpace Disk = new(TotalSectors: 0x04FFFFFF, FreeSectors: 0x04000000);

    private readonly string _folder = Directory.CreateTempSubdirectory("loadout-cards-").FullName;

    public void Dispose() => TempDirectory.Delete(_folder);

    private string Saves => Path.Combine(_folder, "PS2 Saves");

    [Fact]
    public async Task ThePlanTellsNewCardsFromCardsThatAreThere()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Vmc, "SLUS_202.97_0.bin")] = [1, 2, 3];
        bay.Files[(BayFolder.Vmc, "generic.bin")] = [4];
        bay.Files[(BayFolder.Cfg, "SLUS_200.43.cfg")] = "$VMC_0=generic\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, "SLES_538.86.cfg")] = "$VMC_0=lost\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, "SLES_501.11.cfg")] = "$VMC_0=has space\r\n"u8.ToArray();

        var plans = await BayMemoryCards.PlanAsync(
            "127.0.0.1",
            [Image("SLUS-20297", 1), Image("SLUS-20043", 1), Image("SCUS-97399", 1), Image("SLES-53886", 1), Image("SLES-50111", 1)],
            bay.Port);

        Assert.Equal(
            [
                new MemoryCardPlan("SLUS-20297", "SLUS_202.97_0", MemoryCardState.CardThere, null),
                new MemoryCardPlan("SLUS-20043", "SLUS_200.43_0", MemoryCardState.SettingsNameACard, "generic"),
                new MemoryCardPlan("SCUS-97399", "SCUS_973.99_0", MemoryCardState.None, null),
                // A card the settings name that is gone gets a new card of that name.
                new MemoryCardPlan("SLES-53886", "lost", MemoryCardState.CardMissing, "lost"),
                // Unless Loadout Bay can't write that name: then it is left alone.
                new MemoryCardPlan("SLES-50111", "SLES_501.11_0", MemoryCardState.SettingsNameACard, "has space"),
            ],
            plans);
    }

    [Fact]
    public async Task AMissingCardIsMadeAgainUnderTheNameItsSettingsHold()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = "$DMA=4\r\n$VMC_0=lost\r\n"u8.ToArray();
        var plan = Assert.Single(await BayMemoryCards.PlanAsync("127.0.0.1", [Image("SLUS-20297", 1)], bay.Port));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var done = await BayMemoryCards.GiveCardAsync(client, plan, 16, replaceExisting: false, new HashSet<string>(), DateTimeOffset.UnixEpoch);

        Assert.Equal(16 * 1024 * 1024, bay.Files[(BayFolder.Vmc, "lost.bin")].Length);
        Assert.Equal("$DMA=4\r\n$VMC_0=lost\r\n", Encoding.ASCII.GetString(bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")]));
        Assert.Contains("which was missing", done, StringComparison.Ordinal);
    }

    [Fact]
    public void ABatchCountsOneCardForGamesThatShareItAndTheSpaceItNeeds()
    {
        var plans = new[]
        {
            new MemoryCardPlan("SCES-53286", "XEBP_100.01_0", MemoryCardState.None, null),
            new MemoryCardPlan("SCUS-97429", "XEBP_100.01_0", MemoryCardState.None, null),
            new MemoryCardPlan("SLES-53886", "lost", MemoryCardState.CardMissing, "lost"),
            new MemoryCardPlan("SLUS-20297", "SLUS_202.97_0", MemoryCardState.CardThere, null),
            new MemoryCardPlan("SLUS-20043", "SLUS_200.43_0", MemoryCardState.SettingsNameACard, "generic"),
        };

        var batch = MemoryCardBatch.Of(plans, 8);

        Assert.Equal(new MemoryCardBatch(GamesGettingNew: 3, NewCards: 2, Remade: 1, UseCardThere: 1, Kept: 1, NeededBytes: 2 * ((8L << 20) + MemoryCardBatch.OverheadBytesPerCard)), batch);
        Assert.True(batch.DoesAnything);
        Assert.True(batch.Fits(batch.NeededBytes));
        Assert.False(batch.Fits(batch.NeededBytes - 1));
        Assert.Equal(2 * ((64L << 20) + MemoryCardBatch.OverheadBytesPerCard), MemoryCardBatch.Of(plans, 64).NeededBytes);
        Assert.False(MemoryCardBatch.Of([plans[4]], 8).DoesAnything);
    }

    [Fact]
    public async Task AnInstalledGameGetsANewCardAndItsSettingsNameIt()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = "$Compatibility=5\r\n"u8.ToArray();
        var game = Image("SLUS-20297", 2);
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", [game], bay.Port);

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [game], port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(8, plans, ReplaceExisting: false));

        Assert.Equal(8 * 1024 * 1024, bay.Files[(BayFolder.Vmc, "SLUS_202.97_0.bin")].Length);
        Assert.Equal("$Compatibility=5\r\n$VMC_0=SLUS_202.97_0\r\n", Encoding.ASCII.GetString(bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")]));
        Assert.Contains("got a new 8 MB memory card, VMC/SLUS_202.97_0.bin", run.Results[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACardThatIsThereKeepsItsSavesUnlessTheUserReplacesIt()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Vmc, "SLUS_202.97_0.bin")] = [1, 2, 3];
        var game = Image("SLUS-20297", 2);
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", [game], bay.Port);

        var kept = await BayQueueInstaller.RunAsync("127.0.0.1", [game], port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(8, plans, ReplaceExisting: false));

        Assert.Equal([1, 2, 3], bay.Files[(BayFolder.Vmc, "SLUS_202.97_0.bin")]);
        Assert.Equal("$VMC_0=SLUS_202.97_0\r\n", Encoding.ASCII.GetString(bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")]));
        Assert.Contains("uses the memory card already on the PS2", kept.Results[0].Message, StringComparison.Ordinal);

        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);
        var replaced = await BayMemoryCards.GiveCardAsync(client, plans[0], 16, replaceExisting: true, new HashSet<string>(), DateTimeOffset.Now);

        Assert.Equal(16 * 1024 * 1024, bay.Files[(BayFolder.Vmc, "SLUS_202.97_0.bin")].Length);
        Assert.Contains("was replaced with a new, empty 16 MB card", replaced, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACardTheSettingsNameIsLeftAlone()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")] = "$VMC_0=mine\r\n"u8.ToArray();
        bay.Files[(BayFolder.Vmc, "mine.bin")] = [9];
        var game = Image("SLUS-20297", 2);
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", [game], bay.Port);

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [game], port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(8, plans, ReplaceExisting: true));

        Assert.Equal([(BayFolder.Vmc, "mine.bin")], bay.Files.Keys.Where(key => key.Folder == BayFolder.Vmc));
        Assert.Equal([9], bay.Files[(BayFolder.Vmc, "mine.bin")]);
        Assert.Equal("$VMC_0=mine\r\n", Encoding.ASCII.GetString(bay.Files[(BayFolder.Cfg, "SLUS_202.97.cfg")]));
        Assert.Contains("already name a memory card, mine", run.Results[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TwoDiscsOfAGroupShareOneNewCard()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        var discs = new[] { Image("SCES-53286", 2), Image("SCUS-97429", 3) };
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", discs, bay.Port);

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", discs, port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(8, plans, ReplaceExisting: false));

        Assert.Single(bay.Files.Keys, key => key.Folder == BayFolder.Vmc);
        Assert.Equal("$VMC_0=XEBP_100.01_0\r\n", Encoding.ASCII.GetString(bay.Files[(BayFolder.Cfg, "SCES_532.86.cfg")]));
        Assert.Equal("$VMC_0=XEBP_100.01_0\r\n", Encoding.ASCII.GetString(bay.Files[(BayFolder.Cfg, "SCUS_974.29.cfg")]));
        Assert.Contains("shares the memory card made for an earlier game", run.Results[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACardOplWouldRefuseAsFragmentedIsDeletedAndTheInstallStands()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.FileRuns[(BayFolder.Vmc, "SLUS_202.97_0.bin")] = BayWire.VmcMaxRuns;
        var game = Image("SLUS-20297", 2);
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", [game], bay.Port);

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [game], port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(8, plans, ReplaceExisting: false));

        Assert.Equal(BayInstallOutcome.Installed, run.Results[0].Outcome);
        Assert.DoesNotContain(bay.Files.Keys, key => key.Folder == BayFolder.Vmc);
        Assert.DoesNotContain(bay.Files.Keys, key => key.Folder == BayFolder.Cfg);
        Assert.Contains("Its memory card could not be made: The new card landed in 10 pieces", run.Results[0].Message, StringComparison.Ordinal);
        Assert.NotNull(run.Library);
    }

    [Fact]
    public async Task ACardThatHoldsSavesIsBackedUpWholeBeforeTheInstallReplacesIt()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        var card = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = card;
        var backups = Backups();
        var backUp = BayMemoryCards.BackUpReplaced(backups, name => BayMemoryCards.SourceOf("c0ffee", name, "Kingdom Hearts II"));
        var given = new List<(string Card, byte[] Bytes, bool Deleted)>();

        var run = await ReplaceKh2Async(bay, async (name, bytes, cancellationToken) =>
        {
            // The card is read whole and handed over before the PS2 hears of any delete.
            given.Add((name, bytes, bay.Commands.Contains(BayWire.CommandFileDelete)));
            await backUp(name, bytes, cancellationToken);
        });

        var (cardName, read, deleted) = Assert.Single(given);
        Assert.Equal((Kh2Card, false), (cardName, deleted));
        Assert.Equal(card, read);
        Assert.Contains("was replaced with a new, empty 8 MB card", run.Results[0].Message, StringComparison.Ordinal);
        Assert.Empty(McImage.Open(bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")]).List(string.Empty));

        var whole = Assert.Single(backups.WholeCards());
        Assert.Equal((WholeCardReason.BeforeInstall, 3, "Kingdom Hearts II"), (whole.Reason, whole.Saves, whole.CardName));
        Assert.True(whole.Source.Is(new CardSource(CardSourceKind.OplOnHdd, "c0ffee|" + Kh2Card, "", "", "")));
        Assert.Equal(Path.Combine(Saves, SaveBackups.WholeCardsFolder, "OPL SLUS_210.05_0 · 2026-11-28 09.30.ps2"), whole.File);
        var kept = McImage.Open(File.ReadAllBytes(whole.File));
        Assert.True(kept.HasEcc);
        Assert.True(kept.Check.Ok);
        Assert.Equal(CardFixtureBuilder.TheSaves[0].ContentHash, kept.ReadSave(CardFixtureBuilder.Save1).ContentHash);
    }

    [Fact]
    public async Task AnEmptyCardIsntBackedUp()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = VmcImage.Create(16, DateTimeOffset.UnixEpoch);
        var backups = Backups();
        var heard = new List<CardSource>();

        var run = await ReplaceKh2Async(bay, BayMemoryCards.BackUpReplaced(backups, name => BayMemoryCards.SourceOf("c0ffee", name, "Kingdom Hearts II"), heard.Add));

        Assert.Empty(backups.WholeCards());
        Assert.Empty(heard);
        Assert.False(Directory.Exists(Path.Combine(Saves, SaveBackups.WholeCardsFolder)));
        Assert.Equal(8 * 1024 * 1024, bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")].Length);
        Assert.Contains("was replaced with a new, empty 8 MB card", run.Results[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileThatIsntACardIsBackedUpAsItIs()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = [1, 2, 3];
        var backups = Backups();
        var heard = new List<CardSource>();

        await ReplaceKh2Async(bay, BayMemoryCards.BackUpReplaced(backups, name => BayMemoryCards.SourceOf("c0ffee", name, "Kingdom Hearts II"), heard.Add));

        var whole = Assert.Single(backups.WholeCards());
        Assert.Equal("OPL SLUS_210.05_0 · 2026-11-28 09.30.bin", Path.GetFileName(whole.File));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(whole.File));
        Assert.Equal((WholeCardReason.BeforeInstall, 0), (whole.Reason, whole.Saves));
        Assert.Equal("OPL's card for Kingdom Hearts II", Assert.Single(heard).SentenceName);
        Assert.Equal(8 * 1024 * 1024, bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")].Length);
    }

    [Fact]
    public async Task ADamagedCardIsBackedUpToo()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Damage.ClusterInTwoChains));
        var backups = Backups();

        await ReplaceKh2Async(bay, BayMemoryCards.BackUpReplaced(backups, name => BayMemoryCards.SourceOf("c0ffee", name, "Kingdom Hearts II")));

        var whole = Assert.Single(backups.WholeCards());
        Assert.Equal(".ps2", Path.GetExtension(whole.File));
        var kept = McImage.Open(File.ReadAllBytes(whole.File));
        Assert.True(kept.HasEcc);
        Assert.False(kept.Check.Ok);
        Assert.Equal(3, whole.Saves);
    }

    // A card the hard disk gives only a part of, with no error (fileXio hides it), isn't backed up as it reads, nor then replaced:
    // read once more, and short again it is left, its saves with it (fix round 16's I2).
    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public async Task ACardThatReadsShortIsNeverReplacedOnTheStrengthOfThatPart(int times)
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        var card = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = card;
        var given = new List<byte[]>();
        bay.FailReads("Vmc/" + Kh2Card + ".bin", 5_000_000, times);

        var run = await ReplaceKh2Async(bay, (_, bytes, _) =>
        {
            given.Add(bytes);
            return Task.CompletedTask;
        });

        if (times == 1)
        {
            Assert.Equal(card, Assert.Single(given));
            Assert.Contains("was replaced with a new, empty 8 MB card", run.Results[0].Message, StringComparison.Ordinal);
            return;
        }

        Assert.Empty(given);
        Assert.Equal(card, bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")]);
        Assert.DoesNotContain(BayWire.CommandFileDelete, bay.Commands);
        Assert.EndsWith(" Its memory card could not be made: The PS2's hard disk driver reported an error.", run.Results[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABackupThatFailsReplacesNothingAndTheQueueGoesOn()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        var card = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = card;

        var run = await ReplaceKh2Async(bay, (_, _, _) => throw new SaveBackupException("The disk is full."), Image("SLUS-20297", 2, "The next game"));

        Assert.Equal([BayInstallOutcome.Installed, BayInstallOutcome.Installed], run.Results.Select(result => result.Outcome));
        Assert.EndsWith(
            " It keeps its old memory card, as Loadout couldn't back that card up to this PC first (The disk is full). Check the saves backups folder in Settings.",
            run.Results[0].Message,
            StringComparison.Ordinal);
        Assert.Equal(card, bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")]);
        Assert.False(bay.Files.ContainsKey((BayFolder.Cfg, "SLUS_210.05.cfg")));
        Assert.DoesNotContain(BayWire.CommandFileDelete, bay.Commands);
        Assert.Equal(8 * 1024 * 1024, bay.Files[(BayFolder.Vmc, "SLUS_202.97_0.bin")].Length);
        Assert.Contains("got a new 8 MB memory card", run.Results[1].Message, StringComparison.Ordinal);
        Assert.NotNull(run.Library);
    }

    [Fact]
    public async Task ABackupThatFailsInAnyWayStopsTheReplaceAndACancelCancels()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        var card = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = card;
        var plan = Assert.Single(await BayMemoryCards.PlanAsync("127.0.0.1", [Image("SLUS-21005", 2)], bay.Port));
        using var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port);

        var failed = await Assert.ThrowsAsync<MemoryCardBackupException>(() => BayMemoryCards.GiveCardAsync(
            client, plan, 8, replaceExisting: true, new HashSet<string>(), DateTimeOffset.UnixEpoch, (_, _, _) => Task.FromException(new IOException("The device is not ready."))));
        Assert.Equal("The device is not ready.", failed.Message);
        Assert.IsType<IOException>(failed.InnerException);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BayMemoryCards.GiveCardAsync(
            client, plan, 8, replaceExisting: true, new HashSet<string>(), DateTimeOffset.UnixEpoch, (_, _, _) => Task.FromCanceled(new CancellationToken(canceled: true))));

        Assert.Equal(card, bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")]);
        Assert.False(bay.Files.ContainsKey((BayFolder.Cfg, "SLUS_210.05.cfg")));
        Assert.DoesNotContain(BayWire.CommandFileDelete, bay.Commands);
    }

    [Fact]
    public async Task WithoutABackupTheInstallReplacesTheCardAsBefore()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);

        var run = await ReplaceKh2Async(bay, backUpReplaced: null);

        Assert.Empty(McImage.Open(bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")]).List(string.Empty));
        Assert.Contains("was replaced with a new, empty 8 MB card", run.Results[0].Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Saves));
    }

    [Fact]
    public void OplsCardOnTheHardDiskIsTheSourceOfItsBackups()
    {
        Assert.Equal(
            new CardSource(CardSourceKind.OplOnHdd, "c0ffee|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II"),
            BayMemoryCards.SourceOf("c0ffee", Kh2Card, "Kingdom Hearts II"));

        // A PS2 that gives no console key: a card Loadout can't tell again, under its names of the moment.
        foreach (var none in new[] { null, string.Empty })
        {
            Assert.Equal(
                new CardSource(CardSourceKind.Unknown, string.Empty, "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II"),
                BayMemoryCards.SourceOf(none, Kh2Card, "Kingdom Hearts II"));
        }
    }

    [Fact]
    public async Task TheConsoleKeyIsTheHashOfTheIdLoadoutBayGives()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData("0123456789ABCDEF"u8)), await BayMemoryCards.ConsoleKeyAsync("127.0.0.1", bay.Port));

        bay.ConsoleInfo = "romver=0160EC20020319\nopl_partition=+OPL\n";
        Assert.Null(await BayMemoryCards.ConsoleKeyAsync("127.0.0.1", bay.Port));

        // A Loadout Bay without CONSOLE_INFO.
        bay.KnowsPaths = false;
        Assert.Null(await BayMemoryCards.ConsoleKeyAsync("127.0.0.1", bay.Port));
    }

    // Backups on this PC in the test's folder, made the morning after the saves.
    private SaveBackups Backups()
    {
        var data = Path.Combine(_folder, "data");
        var store = new SaveBackupStore(Path.Combine(data, "loadout.sqlite"));
        return new SaveBackups(store, new CardJobs(store, data), () => Saves, _ => null, new StillClock(SaveBackupsTests.NextMorning));
    }

    // Installs Kingdom Hearts II, whose card is on the fake, and any more games, the user having chosen to replace their cards.
    private async Task<BayQueueRun> ReplaceKh2Async(
        FakeLoadoutBay bay, Func<string, byte[], CancellationToken, Task>? backUpReplaced, params QueuePreviewItem[] more)
    {
        QueuePreviewItem[] games = [Image("SLUS-21005", 2, "Kingdom Hearts II"), .. more];
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", games, bay.Port);
        Assert.Equal(MemoryCardState.CardThere, plans[0].State);
        return await BayQueueInstaller.RunAsync(
            "127.0.0.1", games, port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(8, plans, ReplaceExisting: true), backUpReplaced: backUpReplaced);
    }

    private QueuePreviewItem Image(string discId, int sectors, string? title = null)
    {
        var path = Path.Combine(_folder, discId + ".iso");
        File.WriteAllBytes(path, new byte[sectors * 2048]);
        return new QueuePreviewItem
        {
            SourceFile = path,
            DataFile = path,
            DiscId = discId,
            DetectedTitle = title ?? discId,
            Layer0Sectors = (uint)sectors,
            HdlDiscType = HdlDiscTypes.Ps2Cd,
            Status = QueueItemStatus.Ready,
        };
    }
}
