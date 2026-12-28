using System.Globalization;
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

    // The game stands without its card, and the result says where room can be made.
    [Fact]
    public async Task AFullPartitionIsToldWithWhereCardsCanBeDeleted()
    {
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion, disk: Disk) { FileWriteStatus = BayWire.StatusNoSpace };
        bay.PathFolders.UnionWith(["hdd0:+OPL", OplHddCardTests.VmcFolder]);
        bay.PathFiles[OplHddCardTests.VmcFolder + "/SLUS_208.18_0.bin"] = [1];
        var game = Image("SLUS-20297", 2);
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", [game], bay.Port);

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", [game], port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(8, plans, ReplaceExisting: false));

        Assert.Equal(BayInstallOutcome.Installed, run.Results[0].Outcome);
        Assert.EndsWith(
            ". No memory card: OPL's partition is full.",
            run.Results[0].Message,
            StringComparison.Ordinal);
        Assert.Equal("OPL's partition is full. Delete cards no game uses on PS2 Setup's Memory cards tab, then choose Give memory cards… on Installed Games.", run.Results[0].CardLeftOut!.Room);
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
            return await backUp(name, bytes, cancellationToken);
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
    // read once more, and short again it is left, its saves with it.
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
            return Task.FromResult<WholeCardRecord?>(null);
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
        Assert.Equal("It keeps its old memory card, as Loadout couldn't back that card up to this PC first (The disk is full). Check the saves backups folder in Settings.", run.Results[0].CardLeftOut!.Row);
        Assert.Equal((InstallCardWhy.Other, InstallCardHas.Old), (run.Results[0].CardLeftOut!.Why, run.Results[0].CardLeftOut!.Has));
        Assert.Null(run.Results[1].CardLeftOut);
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
            client, plan, 8, replaceExisting: true, new HashSet<string>(), DateTimeOffset.UnixEpoch, (_, _, _) => Task.FromException<WholeCardRecord?>(new IOException("The device is not ready."))));
        Assert.Equal("The device is not ready.", failed.Message);
        Assert.IsType<IOException>(failed.InnerException);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BayMemoryCards.GiveCardAsync(
            client, plan, 8, replaceExisting: true, new HashSet<string>(), DateTimeOffset.UnixEpoch, (_, _, _) => Task.FromCanceled<WholeCardRecord?>(new CancellationToken(canceled: true))));

        Assert.Equal(card, bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")]);
        Assert.False(bay.Files.ContainsKey((BayFolder.Cfg, "SLUS_210.05.cfg")));
        Assert.DoesNotContain(BayWire.CommandFileDelete, bay.Commands);
    }

    // The old card is deleted and the new one doesn't come, for whatever reason, so the
    // result says where the old one is; nothing of an empty one, which has no backup, nor of one still there.
    [Theory]
    [InlineData("no room", "No memory card: OPL's partition is full. Its old card is deleted, and its backup is on PS2 Setup's Memory cards tab, under WHOLE-CARD BACKUPS: Kingdom Hearts II, 28 Nov 2026, 09:30.")]
    [InlineData("pieces", "so it was deleted again. The free space in OPL's partition is too scattered. Its old card is deleted, and its backup is on PS2 Setup's Memory cards tab, under WHOLE-CARD BACKUPS: Kingdom Hearts II, 28 Nov 2026, 09:30.")]
    [InlineData("empty", "No memory card: OPL's partition is full.")]
    [InlineData("not deleted", "Its memory card could not be made: The PS2's hard disk driver reported an error.")]

    // The answer to the delete lost: the old card may be gone, and its backup is there.
    [InlineData("answer lost", "Its memory card could not be made: The connection to Loadout Bay was lost. Its old card may be deleted; its backup is on PS2 Setup's Memory cards tab, under WHOLE-CARD BACKUPS: Kingdom Hearts II, 28 Nov 2026, 09:30.")]
    public async Task AnInstallThatDeletedTheOldCardAloneSaysWhereItsBackupIs(string how, string told)
    {
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion, disk: Disk);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = how == "empty" ? VmcImage.Create(8, DateTimeOffset.UnixEpoch) : CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        switch (how)
        {
            case "pieces":
                bay.FileRuns[(BayFolder.Vmc, Kh2Card + ".bin")] = 11;
                break;
            case "not deleted":
                bay.FileDeleteStatus = BayWire.StatusIo;
                break;
            case "answer lost":
                bay.HangUpOn = (BayWire.CommandFileDelete, 1);
                bay.HangUpAfterDoing = true;
                break;
            default:
                bay.FileWriteStatus = BayWire.StatusNoSpace;
                break;
        }

        var run = await ReplaceKh2Async(bay, BayMemoryCards.BackUpReplaced(Backups(), name => BayMemoryCards.SourceOf("c0ffee", name, "Kingdom Hearts II")));

        Assert.Contains(told, run.Results[0].Message, StringComparison.Ordinal);
        Assert.EndsWith(" " + run.Results[0].CardLeftOut!.Row, run.Results[0].Message, StringComparison.Ordinal);
        Assert.Contains(told, run.Results[0].CardLeftOut!.Row, StringComparison.Ordinal);
        Assert.Equal(how is "no room" or "pieces" or "answer lost", run.Results[0].Message.Contains("WHOLE-CARD BACKUPS", StringComparison.Ordinal));

        // Whether it has a card is said only where it is known: the old one is there still, or may be, where it wasn't deleted for sure.
        var left = run.Results[0].CardLeftOut!;
        Assert.Equal(
            (how is "no room" or "empty" ? InstallCardWhy.NoRoom : InstallCardWhy.Other, how is "not deleted" or "answer lost" ? InstallCardHas.NotKnown : InstallCardHas.None, how is "no room" or "pieces" or "answer lost"),
            (left.Why, left.Has, left.OldGone is not null));
    }

    // What to do is only what helps there: to delete cards no game uses, with the tab that does it, where there is one; and that every card is used where that is known.
    [Theory]
    [InlineData(64, 30L << 20, "one unused", InstallCardWhy.SmallerFits, "OPL's partition has no room for a 64 MB card, but an 8 MB one fits.", "OPL's partition has no room for a 64 MB card, but an 8 MB one fits: choose Give memory cards… on Installed Games.", null)]
    [InlineData(64, 8L << 20, "one unused", InstallCardWhy.NoRoom, "OPL's partition is full.", "OPL's partition is full. Delete cards no game uses on PS2 Setup's Memory cards tab, then choose Give memory cards… on Installed Games.",
        "OPL's partition is full. Make it bigger, or delete cards no game uses on PS2 Setup's Memory cards tab. Then choose Give memory cards… on Installed Games.")]
    [InlineData(64, -1L, "one unused", InstallCardWhy.NoRoom, "OPL's partition has no room for a 64 MB card.", "OPL's partition has no room for a 64 MB card. Delete cards no game uses on PS2 Setup's Memory cards tab, then choose Give memory cards… on Installed Games.",
        "OPL's partition has no room for a 64 MB card. Make it bigger, or delete cards no game uses on PS2 Setup's Memory cards tab. Then choose Give memory cards… on Installed Games.")]
    [InlineData(8, 0, "every one used", InstallCardWhy.NoRoom, "OPL's partition is full.", "OPL's partition is full. Every card there is used by a game.", "OPL's partition is full. Make it bigger, then choose Give memory cards… on Installed Games.")]
    [InlineData(64, -1L, "every one used", InstallCardWhy.NoRoom, "OPL's partition has no room for a 64 MB card.", "OPL's partition has no room for a 64 MB card. Every card there is used by a game.", "OPL's partition has no room for a 64 MB card. Make it bigger, then choose Give memory cards… on Installed Games.")]
    [InlineData(8, 0, "none", InstallCardWhy.NoRoom, "OPL's partition is full.", "OPL's partition is full.", "OPL's partition is full. Make it bigger, then choose Give memory cards… on Installed Games.")]
    [InlineData(8, 0, "a game's settings unread", InstallCardWhy.NoRoom, "OPL's partition is full.", "OPL's partition is full.", "OPL's partition is full. Make it bigger, then choose Give memory cards… on Installed Games.")]
    [InlineData(8, 30L << 20, "a PS2 without an ID", InstallCardWhy.NoRoom, "OPL's partition is full.", "OPL's partition is full.", "OPL's partition is full. Make it bigger, then choose Give memory cards… on Installed Games.")]
    public async Task ACardThatDoesntFitIsToldByItsSizeAndWhatHelps(int size, long free, string cards, InstallCardWhy why, string happened, string room, string? grows)
    {
        using var bay = new FakeLoadoutBay(
            version: Ps2CardReader.MinBayVersion, disk: Disk, games: [("PP.SCUS-97330.HDL.JAK3", BayGameTests.Synthetic("Jak 3", "SCUS_973.30"))]) { OplFreeBytes = free };
        bay.FileWriteStatus = BayWire.StatusNoSpace;
        bay.PathFolders.UnionWith(["hdd0:+OPL", OplHddCardTests.VmcFolder]);
        bay.Files[(BayFolder.Cfg, "SCUS_973.30.cfg")] = "$VMC_0=SCUS_973.30_0\r\n"u8.ToArray();
        if (cards != "none")
        {
            bay.PathFiles[OplHddCardTests.VmcFolder + "/SCUS_973.30_0.bin"] = [1];
        }

        if (cards != "none" && cards != "every one used")
        {
            bay.PathFiles[OplHddCardTests.VmcFolder + "/SLUS_208.18_0.bin"] = [1];
        }

        if (cards == "a game's settings unread")
        {
            bay.FailReads("Cfg/SCUS_973.30.cfg", 5);
        }
        else if (cards == "a PS2 without an ID")
        {
            bay.ConsoleInfo = "romver=0160EC20020319\nopl_partition=+OPL\n";
        }

        QueuePreviewItem[] games = [Image("SLUS-21005", 2, "Kingdom Hearts II")];
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", games, bay.Port);

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", games, port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(size, plans, ReplaceExisting: false));

        // The game's row says what happened, once for each of forty games; what to do stands in the result alone.
        Assert.EndsWith(" No memory card: " + happened, run.Results[0].Message, StringComparison.Ordinal);
        Assert.Equal(
            new InstallCardLeft(why, InstallCardHas.None, "No memory card: " + happened) { SizeMb = size, Room = room, Grows = grows, OpensCards = why == InstallCardWhy.NoRoom && cards == "one unused" },
            run.Results[0].CardLeftOut);
    }

    // That takes a look at every game's settings: once an install, however many of its games get no card.
    [Fact]
    public async Task HowTheCardsAreUsedIsReadOnceAnInstall()
    {
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion, disk: Disk) { OplFreeBytes = 0, FileWriteStatus = BayWire.StatusNoSpace };
        bay.PathFolders.UnionWith(["hdd0:+OPL", OplHddCardTests.VmcFolder]);
        bay.PathFiles[OplHddCardTests.VmcFolder + "/SLUS_208.18_0.bin"] = [1];
        QueuePreviewItem[] games = [Image("SLUS-21005", 2, "Kingdom Hearts II"), Image("SCUS-97330", 2, "Jak 3"), Image("SCUS-97199", 2, "Ratchet & Clank")];
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", games, bay.Port);
        bay.Commands.Clear();

        var run = await BayQueueInstaller.RunAsync("127.0.0.1", games, port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(8, plans, ReplaceExisting: false));

        Assert.All(run.Results, result => Assert.True(result.CardLeftOut!.OpensCards));

        // The list of what is there before the install and after it, and that look between them.
        Assert.Equal((3, 3), (run.Results.Count, bay.Commands.Count(command => command == BayWire.CommandListGames)));
    }

    // The room is looked at before the old card is touched. The new card must fit in the free room and the old one's
    // together; if it doesn't, the old one stays, isn't backed up, and is the game's, as where the user keeps it.
    [Theory]
    [InlineData(64, 18_500_000, false)]
    [InlineData(64, 55L << 20, false)]
    [InlineData(64, 56L << 20, true)]
    [InlineData(8, 0, true)]
    public async Task ACardIsReplacedOnlyWhereTheNewOneFits(int size, long free, bool replaced)
    {
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion, disk: Disk) { OplFreeBytes = free };
        var old = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = old;

        var run = await ReplaceKh2Async(bay, size, BayMemoryCards.BackUpReplaced(Backups(), name => BayMemoryCards.SourceOf("c0ffee", name, "Kingdom Hearts II")));

        var card = bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")];
        Assert.Equal("$VMC_0=SLUS_210.05_0\r\n", Encoding.ASCII.GetString(bay.Files[(BayFolder.Cfg, "SLUS_210.05.cfg")]));
        Assert.Equal((BayInstallOutcome.Installed, replaced ? 1 : 0), (run.Results[0].Outcome, Backups().WholeCards().Count));
        if (replaced)
        {
            Assert.Equal((size << 20, (string?)null), (card.Length, run.Results[0].CardLeftOut?.Row));
            return;
        }

        Assert.Equal(old, card);
        Assert.DoesNotContain(BayWire.CommandFileDelete, bay.Commands);
        Assert.Equal("OPL's partition has no room for a 64 MB card, so the old one stays, with its saves.", run.Results[0].CardLeftOut!.Row);
        Assert.Equal((InstallCardWhy.OldStays, InstallCardHas.Old, 64), (run.Results[0].CardLeftOut!.Why, run.Results[0].CardLeftOut!.Has, run.Results[0].CardLeftOut!.SizeMb));
        Assert.EndsWith(" " + run.Results[0].CardLeftOut!.Row, run.Results[0].Message, StringComparison.Ordinal);
    }

    // The old card counts with all its bytes, 16 MB here, never as at most 8 MB.
    [Theory]
    [InlineData(50L << 20, true)]
    [InlineData(47L << 20, false)]
    public async Task AnOldCardLargerThan8MbCountsWhole(long free, bool replaced)
    {
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion, disk: Disk) { OplFreeBytes = free };
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = new byte[16 << 20];

        await ReplaceKh2Async(bay, 64, null);

        Assert.Equal(replaced ? 64 << 20 : 16 << 20, bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")].Length);
    }

    // Before the install asks to replace a card, it looks at OPL's partition. A card the new size can't replace isn't
    // asked about: it stays, with its saves, as the game's, and the result says why, as where the room ran out at its turn.
    [Fact]
    public async Task OnlyACardTheNewSizeCanReplaceIsAskedAbout()
    {
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion, disk: Disk) { OplFreeBytes = 18_500_000 };
        var old = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")] = old;
        QueuePreviewItem[] games = [Image("SLUS-21005", 2, "Kingdom Hearts II")];
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", games, bay.Port);

        Assert.Empty(await BayMemoryCards.ReplaceableAsync("127.0.0.1", plans, 64, bay.Port));
        Assert.Equal([plans[0]], await BayMemoryCards.ReplaceableAsync("127.0.0.1", plans, 8, bay.Port));

        var run = await BayQueueInstaller.RunAsync(
            "127.0.0.1", games, port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(64, plans, ReplaceExisting: false) { KeptForRoom = new HashSet<string>([plans[0].Card], StringComparer.Ordinal) });

        Assert.Equal(old, bay.Files[(BayFolder.Vmc, Kh2Card + ".bin")]);
        Assert.DoesNotContain(BayWire.CommandFileDelete, bay.Commands);
        Assert.Equal("$VMC_0=SLUS_210.05_0\r\n", Encoding.ASCII.GetString(bay.Files[(BayFolder.Cfg, "SLUS_210.05.cfg")]));
        Assert.Equal((InstallCardWhy.OldStays, InstallCardHas.Old, 64), (run.Results[0].CardLeftOut!.Why, run.Results[0].CardLeftOut!.Has, run.Results[0].CardLeftOut!.SizeMb));
        Assert.Equal("OPL's partition has no room for a 64 MB card, so the old one stays, with its saves.", run.Results[0].CardLeftOut!.Row);
    }

    // One figure for OPL's free room wherever it shows, the room cards can take: the free bytes less each card's own
    // room in PFS, to a tenth of a MB, rounded down. Loadout Bay's update room isn't kept from it, as no card's check keeps it. So
    // an 8 MB card fits exactly where the figure is 8.0 MB or more, and three where it is 24.0 MB for three.
    [Theory]
    [InlineData((8L << 20) + 30_000, 1, "7.9 MB")]
    [InlineData((8L << 20) + MemoryCardBatch.OverheadBytesPerCard, 1, "8.0 MB")]
    [InlineData((8L << 20) + MemoryCardBatch.OverheadBytesPerCard - 1, 1, "7.9 MB")]
    [InlineData(19_083_821, 1, "18.1 MB")]
    [InlineData((24L << 20) + (3 * MemoryCardBatch.OverheadBytesPerCard), 3, "24.0 MB")]
    [InlineData((24L << 20) + (2 * MemoryCardBatch.OverheadBytesPerCard), 3, "23.9 MB")]
    [InlineData(10_000, 1, "0.0 MB")]
    public void OplsFreeRoomIsOneFigureByOneRule(long free, int cards, string shown)
    {
        Assert.Equal(shown, MemoryCardBatch.FreeForCards(free, cards));
        var size = 8 * cards;
        Assert.Equal(MemoryCardBatch.Of([.. Enumerable.Range(0, cards).Select(n => new MemoryCardPlan("SLUS_999." + n.ToString("00", CultureInfo.InvariantCulture), "SLUS_999." + n.ToString("00", CultureInfo.InvariantCulture) + "_0", MemoryCardState.None, null))], 8).Fits(free), double.Parse(shown[..^3], CultureInfo.InvariantCulture) >= size);
    }

    [Fact]
    public void TheSmallestCardThatDoesntFitLeavesAFullPartition() =>
        Assert.Equal(
            ("OPL's partition is full, so the old one stays, with its saves.", "OPL's partition has no room for a 64 MB card, so the old ones stay, with their saves."),
            (CardTexts.InstallOldCardStays(8), CardTexts.InstallOldCardStays(64, cards: 2)));

    // The tab is named only where it can delete, so never when that couldn't be asked.
    [Fact]
    public async Task TheTabIsNamedOnlyWhereLoadoutKnowsThatItCanDelete()
    {
        using var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion, disk: Disk);
        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            Assert.True(await BayMemoryCards.CardsCanBeDeletedAsync(client));
        }

        bay.KnowsPaths = false;
        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            Assert.False(await BayMemoryCards.CardsCanBeDeletedAsync(client));
        }

        bay.KnowsPaths = true;
        bay.HangUpOn = (BayWire.CommandConsoleInfo, bay.Commands.Count(command => command == BayWire.CommandConsoleInfo) + 1);
        using (var client = await LoadoutBayClient.ConnectAsync("127.0.0.1", bay.Port))
        {
            Assert.False(await BayMemoryCards.CardsCanBeDeletedAsync(client));
        }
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
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(data, "loadout.sqlite")));
        return new SaveBackups(store, new CardJobs(store, data), () => Saves, _ => null, new StillClock(SaveBackupsTests.NextMorning));
    }

    // Installs Kingdom Hearts II, whose card is on the fake, and any more games, the user having chosen to replace their cards.
    private Task<BayQueueRun> ReplaceKh2Async(
        FakeLoadoutBay bay, Func<string, byte[], CancellationToken, Task<WholeCardRecord?>>? backUpReplaced, params QueuePreviewItem[] more) =>
        ReplaceKh2Async(bay, 8, backUpReplaced, more);

    private async Task<BayQueueRun> ReplaceKh2Async(
        FakeLoadoutBay bay, int size, Func<string, byte[], CancellationToken, Task<WholeCardRecord?>>? backUpReplaced, params QueuePreviewItem[] more)
    {
        QueuePreviewItem[] games = [Image("SLUS-21005", 2, "Kingdom Hearts II"), .. more];
        var plans = await BayMemoryCards.PlanAsync("127.0.0.1", games, bay.Port);
        Assert.Equal(MemoryCardState.CardThere, plans[0].State);
        return await BayQueueInstaller.RunAsync(
            "127.0.0.1", games, port: bay.Port, dataPort: bay.DataPort, memoryCards: new MemoryCardRequest(size, plans, ReplaceExisting: true), backUpReplaced: backUpReplaced);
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
