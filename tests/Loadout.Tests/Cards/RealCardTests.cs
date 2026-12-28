using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;

namespace Loadout.Cards;

public sealed class RealCardTests : IDisposable
{
    private const string Host = "127.0.0.1";

    private const uint Confirmed = BayWire.PathFlagConfirmed;

    // A delete goes in steps where Loadout Bay can.
    private const uint Deleting = BayWire.PathFlagConfirmed | BayWire.PathFlagSteps;

    private const uint NewFile = BayWire.PathFlagConfirmed | BayWire.PathFlagNewCardFile;

    private static readonly CardSource Card1 = SaveBackupsTests.Card1;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-realcard-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private string Data => Path.Combine(_root, "data");

    private string BackupFile => Path.Combine(_root, "PS2 Saves", "Loadout test", "BASLUS-99901LOADOUT1 · 2026-11-27 14.05.psu");

    // Opened anew each time, as Loadout opens them on each run.
    private CardJobs Jobs() => new(new SaveBackupStore(TestDatabase.At(Path.Combine(Data, "loadout.sqlite"))), Data);

    // A Loadout Bay new enough for the Memory cards tab, with these cards in its slots.
    private static FakeLoadoutBay Bay(FakeCard card1, FakeCard? card2 = null)
    {
        var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.Cards[0] = card1;
        bay.Cards[1] = card2;
        return bay;
    }

    // The card in a slot as the page's one read gives it, without the PS2's setup.
    private static async Task<CardRead> ReadAsync(FakeLoadoutBay bay, int slot = 0)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var info = await client.GetConsoleInfoAsync();
        return (await Ps2CardReader.ReadAsync(client, info, null, CancellationToken.None)).Cards[slot];
    }

    private RealCard Card(FakeLoadoutBay bay, CardRead read, int slot = 0) =>
        new(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), slot, Card1, Jobs(), () => read);

    // A save whose icon.sys comes first, so writing it last shows.
    private static SaveContent Game(string folder, string title, int data = 3_000) =>
        Save(folder, title, ("icon.sys", 964), ("list.ico", 1_000), ("data.bin", data));

    private static SaveContent Game(int n, int data = 2_000) => Game(Folder(n), "Loadout test " + n, data);

    private static string Folder(int n) => $"BASLUS-9990{n}LOADOUT{n}";

    private static uint Seconds(DateTime time) => (uint)(time - BayWire.PathEpoch).TotalSeconds;

    private static List<(uint Command, string Path, uint Flags)> Since(FakeLoadoutBay bay, int from) => [.. bay.PathRequests.Skip(from)];

    [Fact]
    public async Task ASaveIsWrittenFolderFirstIconSysLastThenItsTimesAndModesAndReadBack()
    {
        var card = new FakeCard().WithSave(Game(Save2, "Loadout test 2"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var save = Game(Save1, "Loadout test 1");
        var from = bay.PathRequests.Count;
        var steps = new Steps();

        await Card(bay, read).ApplyAsync([new WriteSave(save)], steps, CancellationToken.None);

        var folder = "mc0:/" + Save1;
        Assert.Equal(
            [
                (BayWire.CommandPathList, "mc0:/", BayWire.PathFlagAllNames),
                (BayWire.CommandPathMkdir, folder, Confirmed),
                (BayWire.CommandPathWrite, folder + "/list.ico", NewFile),
                (BayWire.CommandPathCommit, folder + "/list.ico", NewFile),
                (BayWire.CommandPathWrite, folder + "/data.bin", NewFile),
                (BayWire.CommandPathCommit, folder + "/data.bin", NewFile),
                (BayWire.CommandPathWrite, folder + "/icon.sys", NewFile),
                (BayWire.CommandPathCommit, folder + "/icon.sys", NewFile),
                (BayWire.CommandPathSetInfo, folder + "/list.ico", Confirmed),
                (BayWire.CommandPathSetInfo, folder + "/data.bin", Confirmed),
                (BayWire.CommandPathSetInfo, folder + "/icon.sys", Confirmed),
                (BayWire.CommandPathSetInfo, folder, Confirmed),
                (BayWire.CommandPathList, folder, BayWire.PathFlagAllNames),
                (BayWire.CommandPathRead, folder + "/list.ico", 0u),
                (BayWire.CommandPathRead, folder + "/data.bin", 0u),
                (BayWire.CommandPathRead, folder + "/icon.sys", 0u),
            ],
            Since(bay, from));

        // The save on the card as it came: its files' bytes, modes and times, and the folder's.
        Assert.Equal(["list.ico", "data.bin", "icon.sys"], card.Names(Save1));
        foreach (var file in save.Files)
        {
            Assert.Equal(file.Data, card.File(Save1 + "/" + file.Name));
            Assert.Equal((file.Mode, file.Created, file.Modified), card.Info(Save1 + "/" + file.Name));
        }

        Assert.Equal((save.Mode, save.Created, save.Modified), card.Info(Save1));
        Assert.Equal(
            (folder, Confirmed, Seconds(save.Created), Seconds(save.Modified), 0x7u),
            bay.PathInfos[^1]);
        Assert.Empty(Jobs().OpenFor(Card1));
        Assert.Equal([new CardStep(0, 1, "Loadout test 1")], steps.All);
    }

    [Fact]
    public async Task AModeTheGuardRefusesIsSentAgainWithTimesOnly()
    {
        // The folder is more than the card's question (as a folder a launcher starts a program in): a mode on it is refused.
        var card = new FakeCard
        {
            Places = path => path == Save1 ? (BayPathClass.Confirm, "A launcher starts a program in this folder.") : (BayPathClass.Free, string.Empty),
        };
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var save = Game(Save1, "Loadout test 1");
        var from = bay.PathRequests.Count;

        await Card(bay, read).ApplyAsync([new WriteSave(save)], null, CancellationToken.None);

        var folder = "mc0:/" + Save1;
        Assert.Equal(2, Since(bay, from).Count(request => request == (BayWire.CommandPathSetInfo, folder, Confirmed)));
        Assert.Equal([(folder, Confirmed, Seconds(save.Created), Seconds(save.Modified), 0u)], bay.PathInfos.Where(info => info.Path == folder));
        Assert.Equal((FakeCard.FolderMode, save.Created, save.Modified), card.Info(Save1));
        Assert.Equal(3, bay.PathInfos.Count(info => info.Path.StartsWith(folder + "/", StringComparison.Ordinal) && info.Mode == 0x7));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task ASourceModeOfZeroLeavesTheCardsModes()
    {
        var card = new FakeCard();
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var game = Game(Save1, "Loadout test 1");
        var save = game with { Mode = 0, Files = [.. game.Files.Select(file => file with { Mode = 0 })] };

        await Card(bay, read).ApplyAsync([new WriteSave(save)], null, CancellationToken.None);

        Assert.Equal(4, bay.PathInfos.Count);
        Assert.All(bay.PathInfos, info => Assert.Equal(0u, info.Mode));
        Assert.Equal(save.Modified, card.Info(Save1)!.Value.Modified);
    }

    [Fact]
    public async Task ASaveReadFromACardThatGivesNoModesGetsTheUsualPermissions()
    {
        // Loadout Bay gave no modes, so the reader took a save's usual ones: 0x8427 and 0x8497, whose permissions are 0x7.
        var card1 = new FakeCard { GivesModes = false }.WithSave(Game(Save1, "Loadout test 1"));
        var card2 = new FakeCard();
        using var bay = Bay(card1, card2);
        var read1 = await ReadAsync(bay, 0);
        var read2 = await ReadAsync(bay, 1);
        SaveRead? copy = null;
        await Card(bay, read1).ReadSavesAsync([Save1], save =>
        {
            copy = save;
            return Task.CompletedTask;
        },
        CancellationToken.None);

        await Card(bay, read2, slot: 1).ApplyAsync([new WriteSave(copy!.Save!)], null, CancellationToken.None);

        Assert.Equal(4, bay.PathInfos.Count(info => info.Path.StartsWith("mc1:/", StringComparison.Ordinal)));
        Assert.All(bay.PathInfos, info => Assert.Equal(0x7u, info.Mode));
        Assert.Equal(copy.Save!.ContentHash, Game(Save1, "Loadout test 1").ContentHash);
        Assert.Equal(card1.File(Save1 + "/data.bin"), card2.File(Save1 + "/data.bin"));
    }

    [Fact]
    public async Task AReplaceDeletesTheSaveThereBeforeItWritesWithOneRecord()
    {
        var card = new FakeCard().WithSave(Game(Save2, "Loadout test 2")).WithSave(Game(Save1, "Loadout test 1", data: 3_000));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var save = Game(Save1, "Loadout test 1", data: 5_000);
        IReadOnlyList<CardJobRecord>? atMkdir = null;
        bay.BeforePathRequest = (command, _) => atMkdir = command == BayWire.CommandPathMkdir ? Jobs().OpenFor(Card1) : atMkdir;
        var from = bay.PathRequests.Count;

        await Card(bay, read).ApplyAsync(
            [new DeleteSave(Save1) { Title = "Loadout test 1", BackupFile = BackupFile }, new WriteSave(save) { Title = "Loadout test 1" }],
            null,
            CancellationToken.None);

        var requests = Since(bay, from);
        var delete = requests.IndexOf((BayWire.CommandPathDelete, "mc0:/" + Save1, Deleting));
        Assert.True(delete >= 0);
        Assert.True(delete < requests.IndexOf((BayWire.CommandPathMkdir, "mc0:/" + Save1, Confirmed)));
        var job = Assert.Single(atMkdir!);
        Assert.Equal(
            (CardJobKind.WriteRealCard, Save1, "Loadout test 1", true, (string?)BackupFile),
            (job.Kind, job.Folder, job.Title, job.Replacing, job.BackupFile));
        Assert.Equal([("list.ico", 1_000L), ("data.bin", 5_000L), ("icon.sys", 964L)], job.Files);
        Assert.Equal([Save2, Save1], job.CardFolders);
        Assert.True(Card1.Is(job.Source));
        Assert.Equal(save.Files[2].Data, card.File(Save1 + "/data.bin"));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardWhoseTopFolderChangedSinceItsReadIsntWritten(bool timeOnly)
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        if (timeOnly)
        {
            // Not another folder: the same one, saved again since.
            card = new FakeCard().WithSave(Game(Save1, "Loadout test 1") with { Modified = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc) });
            bay.Cards[0] = card;
        }
        else
        {
            card.WithSave(Game(Save2, "Loadout test 2"));
        }

        var from = bay.PathRequests.Count;

        await Assert.ThrowsAsync<CardChangedException>(() => Card(bay, read).ApplyAsync([new WriteSave(Game(Save3, "Loadout test 3"))], null, CancellationToken.None));

        Assert.Equal([(BayWire.CommandPathList, "mc0:/", BayWire.PathFlagAllNames)], Since(bay, from));
        Assert.DoesNotContain(Save3, card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASwapBeforeTheFirstChangeChangesNothing(bool cardInfoFails)
    {
        var card = new FakeCard();
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var other = new FakeCard();
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathMkdir)
            {
                bay.SwapCard(0, other);
                bay.CardInfoStatus = cardInfoFails ? BayWire.StatusIo : 0;
            }
        };

        var ex = await Assert.ThrowsAsync<CardChangedException>(
            () => Card(bay, read).ApplyAsync([new WriteSave(Game(1)), new WriteSave(Game(2))], null, CancellationToken.None));

        Assert.Equal(cardInfoFails ? CardTexts.CouldntLook(0) : CardTexts.ChangedSinceRead(0), ex.Message);
        Assert.Empty(card.Names(string.Empty));
        Assert.Empty(other.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    [InlineData(false, 3)]
    public async Task ACardSwappedOrTakenOutIsChangedBeforeTheFirstChangeAndTakenOutAfterIt(bool swapped, int at)
    {
        var card = new FakeCard();
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathMkdir && path == "mc0:/" + Folder(at))
            {
                if (swapped)
                {
                    bay.SwapCard(0, new FakeCard());
                }
                else
                {
                    card.TakenOut = true;
                }
            }
        };
        var write = Card(bay, read).ApplyAsync([.. Enumerable.Range(1, 5).Select(n => new WriteSave(Game(n)))], null, CancellationToken.None);

        if (at == 1)
        {
            await Assert.ThrowsAsync<CardChangedException>(() => write);
            Assert.Empty(Jobs().OpenFor(Card1));
            return;
        }

        var ex = await Assert.ThrowsAsync<CardTakenOutException>(() => write);
        Assert.Equal(["Loadout test 1", "Loadout test 2"], ex.Done);
        Assert.Equal("Loadout test 3", ex.Current);
        var job = Assert.Single(Jobs().OpenFor(Card1));
        Assert.Equal((CardJobKind.WriteRealCard, Folder(3), "Loadout test 3"), (job.Kind, job.Folder, job.Title));
        Assert.Equal([Folder(1), Folder(2), Folder(3)], job.CardFolders);
        Assert.Equal([Folder(1), Folder(2)], card.Names(string.Empty));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIoErrorMidWriteIsItsMessageWithTheCardThereAndATakenOutCardWithout(bool gone)
    {
        var card = new FakeCard();
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.PathWriteStatus = path =>
        {
            if (path != "mc0:/" + Save1 + "/data.bin")
            {
                return 0;
            }

            card.TakenOut = gone;
            return BayWire.StatusIo;
        };
        var write = Card(bay, read).ApplyAsync([new WriteSave(Game(Save1, "Loadout test 1"))], null, CancellationToken.None);
        await Assert.ThrowsAnyAsync<Exception>(() => write);

        // CARD_INFO is asked first, right after the write that failed (data.bin's, the second).
        var writes = bay.Commands.Select((command, at) => (command, at)).Where(sent => sent.command == BayWire.CommandPathWrite).ToList();
        Assert.Equal(BayWire.CommandCardInfo, bay.Commands[writes[1].at + 1]);

        if (gone)
        {
            var away = await Assert.ThrowsAsync<CardTakenOutException>(() => write);
            Assert.Empty(away.Done);
            Assert.Equal("Loadout test 1", away.Current);
            Assert.Equal(Save1, Assert.Single(Jobs().OpenFor(Card1)).Folder);
            return;
        }

        var ex = await Assert.ThrowsAsync<LoadoutBayException>(() => write);
        Assert.Equal(BayWire.StatusIo, ex.Status);

        // The card's driver, not the hard disk's.
        Assert.Equal("The PS2's memory card driver reported an error with memory card 1.", ex.Message);

        // Loadout Bay removed the file it was writing; Loadout deleted the half-written folder, in the same job.
        Assert.Empty(card.Names(string.Empty));
        Assert.Contains((BayWire.CommandPathDelete, "mc0:/" + Save1, Deleting), bay.PathRequests);
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIoErrorWithTheCardGoneAtTheJobsFirstChangeKeepsItsRecord(bool delete)
    {
        // The driver tried the change (its folder made, or the save deleted) and the card went: something may have changed.
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var first = delete ? BayWire.CommandPathDelete : BayWire.CommandPathMkdir;
        bay.StatusAfterDoing = (command, _) =>
        {
            if (command != first)
            {
                return 0;
            }

            card.TakenOut = true;
            return BayWire.StatusIo;
        };
        CardOp op = delete ? new DeleteSave(Save1) { BackupFile = BackupFile } : new WriteSave(Game(Save2, "Loadout test 1"));

        var ex = await Assert.ThrowsAsync<CardTakenOutException>(() => Card(bay, read).ApplyAsync([op], null, CancellationToken.None));

        Assert.Empty(ex.Done);
        Assert.Equal("Loadout test 1", ex.Current);
        var job = Assert.Single(Jobs().OpenFor(Card1));
        Assert.Equal(delete ? CardJobKind.DeleteRealCard : CardJobKind.WriteRealCard, job.Kind);
    }

    [Fact]
    public async Task AFolderDeleteCutPartwayByTheCardGoingKeepsItsRecord()
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                // Loadout Bay's walk took one file, and then the card was gone.
                card.Remove(Save1 + "/data.bin");
                card.TakenOut = true;
            }
        };

        var ex = await Assert.ThrowsAsync<CardTakenOutException>(
            () => Card(bay, read).ApplyAsync([new DeleteSave(Save1) { BackupFile = BackupFile }], null, CancellationToken.None));

        Assert.Equal("Loadout test 1", ex.Current);
        Assert.Equal(["icon.sys", "list.ico"], card.Names(Save1));
        var job = Assert.Single(Jobs().OpenFor(Card1));
        Assert.Equal((CardJobKind.DeleteRealCard, Save1, (string?)BackupFile), (job.Kind, job.Folder, job.BackupFile));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFirstChangeAnsweredWithAnErrorWhoseReadBackMeetsTheCardGoneKeepsItsRecord(bool delete)
    {
        // PCSX2's MCMAN answered -51 to the change it made; then the card was taken out before the read-back's listing.
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var first = delete ? BayWire.CommandPathDelete : BayWire.CommandPathMkdir;
        var sent = false;
        bay.StatusAfterDoing = (command, _) => command == first ? -51 : 0;
        bay.BeforePathRequest = (command, path) =>
        {
            sent |= command == first;
            card.TakenOut |= sent && command == BayWire.CommandPathList && path == "mc0:/";
        };
        CardOp op = delete ? new DeleteSave(Save1) { BackupFile = BackupFile } : new WriteSave(Game(Save2, "Loadout test 1"));

        var ex = await Assert.ThrowsAsync<CardTakenOutException>(() => Card(bay, read).ApplyAsync([op], null, CancellationToken.None));

        Assert.Empty(ex.Done);
        Assert.Equal("Loadout test 1", ex.Current);
        var job = Assert.Single(Jobs().OpenFor(Card1));
        Assert.Equal(delete ? CardJobKind.DeleteRealCard : CardJobKind.WriteRealCard, job.Kind);
    }

    [Fact]
    public async Task AFullCardMidWayNamesTheSaveItsKbAndTheFreeKb()
    {
        var card = new FakeCard().WithFolder("BASLUS-00000FILLER");
        card.WithFile("BASLUS-00000FILLER/fill.bin", new byte[(card.FreeKb - 1 - 20) * 1024]);
        Assert.Equal(20, card.FreeKb);
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var big = Game(2, data: 40_000);

        var ex = await Assert.ThrowsAsync<CardNoRoomException>(
            () => Card(bay, read).ApplyAsync([new WriteSave(Game(1, data: 1_000)), new WriteSave(big)], null, CancellationToken.None));

        Assert.Equal("Loadout test 2", ex.Save);
        Assert.Equal(CardRoom.NeededKb([.. big.Files.Select(file => (file.Name, (long)file.Data.Length))], realCard: true), ex.NeededKb);
        Assert.Equal(card.FreeKb, ex.FreeKb);
        Assert.True(ex.FreeKb < ex.NeededKb);
        Assert.Equal(["BASLUS-00000FILLER", Folder(1)], card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task CancelRemovesTheSaveBeingWrittenAndKeepsThoseBefore()
    {
        var card = new FakeCard();
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        using var cancel = new CancellationTokenSource();
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathWrite && path == "mc0:/" + Folder(2) + "/list.ico")
            {
                cancel.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Card(bay, read).ApplyAsync([new WriteSave(Game(1)), new WriteSave(Game(2)), new WriteSave(Game(3))], null, cancel.Token));

        Assert.Equal([Folder(1)], card.Names(string.Empty));
        Assert.Equal(["list.ico", "data.bin", "icon.sys"], card.Names(Folder(1)));
        Assert.Contains((BayWire.CommandPathDelete, "mc0:/" + Folder(2), Deleting), bay.PathRequests);
        Assert.DoesNotContain(bay.PathRequests, request => request.Path.Contains(Folder(3), StringComparison.Ordinal));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task AReplyLostWhileTheCardIsOnlyLookedAtBeforeAChangeSaysNothingWasWritten()
    {
        // The change's look at the top folder, and its format's, never answered: nothing was sent, no
        // record opened, and the card says so (CardReadLostException), never a connection lost mid-write.
        var card = new FakeCard().WithSave(Game(Save2, "Loadout test 2"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        void HangUpAtTheNextLook() => bay.HangUpOn = (BayWire.CommandPathList, bay.Commands.Count(command => command == BayWire.CommandPathList) + 1);
        var from = bay.PathRequests.Count;

        HangUpAtTheNextLook();
        var lost = await Assert.ThrowsAsync<CardReadLostException>(
            () => Card(bay, read).ApplyAsync([new WriteSave(Game(Save1, "Loadout test 1"))], null, CancellationToken.None));
        Assert.Equal("The connection to Loadout Bay was lost.", lost.Message);
        Assert.Equal(0, Assert.IsAssignableFrom<LoadoutBayException>(lost.InnerException).Status);

        HangUpAtTheNextLook();
        var backup = Path.Combine(_root, "PS2 Saves", "Whole cards", "Memory card 1 · 2026-11-27 14.05.ps2");
        await Assert.ThrowsAsync<CardReadLostException>(() => Card(bay, read).FormatAsync(backup, CancellationToken.None));

        Assert.Empty(Jobs().OpenFor(Card1));
        Assert.All(Since(bay, from), request => Assert.Equal(BayWire.CommandPathList, request.Command));
        Assert.Empty(bay.CardFormats);
        Assert.Equal([Save2], card.Names(string.Empty));
    }

    [Fact]
    public async Task ALostConnectionLeavesTheSavesRecord()
    {
        var card = new FakeCard().WithSave(Game(Save2, "Loadout test 2"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.HangUpOn = (BayWire.CommandPathWrite, 2);

        var ex = await Assert.ThrowsAsync<LoadoutBayException>(
            () => Card(bay, read).ApplyAsync([new WriteSave(Game(Save1, "Loadout test 1")) { Title = "KINGDOM HEARTS II" }], null, CancellationToken.None));

        Assert.Equal(0, ex.Status);
        Assert.Equal("The connection to Loadout Bay was lost.", ex.Message);
        var job = Assert.Single(Jobs().OpenFor(Card1));
        Assert.Equal(
            (CardJobKind.WriteRealCard, Save1, "KINGDOM HEARTS II", false, (string?)null, string.Empty),
            (job.Kind, job.Folder, job.Title, job.Replacing, job.BackupFile, job.CardName));
        Assert.Equal([("list.ico", 1_000L), ("data.bin", 3_000L), ("icon.sys", 964L)], job.Files);
        Assert.Equal([Save2, Save1], job.CardFolders);
    }

    [Fact]
    public async Task AChangeAnsweredWithAnErrorThatWasMadeIsASuccess()
    {
        // PCSX2's MCMAN answered -51 to a change it made, on a page it had found damaged.
        var card = new FakeCard();
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var folder = "mc0:/" + Save1;
        bay.StatusAfterDoing = (command, path) =>
            (command == BayWire.CommandPathCommit && path == folder + "/icon.sys") || (command == BayWire.CommandPathMkdir && path == folder) ? -51 : 0;
        var save = Game(Save1, "Loadout test 1");

        await Card(bay, read).ApplyAsync([new WriteSave(save)], null, CancellationToken.None);

        foreach (var file in save.Files)
        {
            Assert.Equal(file.Data, card.File(Save1 + "/" + file.Name));
        }

        Assert.Equal(4, bay.PathInfos.Count);
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task AChangeAnsweredWithAnErrorThatWasntMadeSaysTheCardMayBeDamaged()
    {
        var card = new FakeCard();
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.PathWriteStatus = path => path == "mc0:/" + Save1 + "/data.bin" ? -51 : 0;

        var ex = await Assert.ThrowsAsync<LoadoutBayException>(
            () => Card(bay, read).ApplyAsync([new WriteSave(Game(Save1, "Loadout test 1"))], null, CancellationToken.None));

        Assert.Equal(CardTexts.CardError(0), ex.Message);
        Assert.Equal("Memory card 1 answered with an error. The card may be damaged: back it up and check it in the PS2's browser.", ex.Message);
        Assert.Equal(-51, ex.Status);
        Assert.Empty(card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task ASaveThatDoesntReadBackAsWrittenIsDeletedAgain()
    {
        var card = new FakeCard();
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var folder = "mc0:/" + Save1;

        // The card gives back other bytes than it took, as a damaged page would.
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathList && path == folder)
            {
                card.Put(Save1 + "/data.bin", new byte[3_000], BayWire.PathEpoch);
            }
        };

        var ex = await Assert.ThrowsAsync<IOException>(() => Card(bay, read).ApplyAsync([new WriteSave(Game(Save1, "Loadout test 1"))], null, CancellationToken.None));

        Assert.Equal(CardTexts.NotAsWritten("Loadout test 1", 0, deleted: true), ex.Message);
        Assert.Equal("Loadout test 1 didn't read back from memory card 1 as Loadout wrote it, so Loadout deleted it again.", ex.Message);
        Assert.Empty(card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task AHalfWrittenSaveThatCantBeDeletedAgainKeepsItsRecord()
    {
        // Once list.ico is written, the guard holds it (as a file a launcher's settings, read again, would name).
        var locked = false;
        var card = new FakeCard
        {
            Places = path => locked && path == Save1 + "/list.ico" ? (BayPathClass.Never, "The PS2's start-up menu starts this file.") : (BayPathClass.Free, string.Empty),
        };
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.PathWriteStatus = path =>
        {
            locked |= path == "mc0:/" + Save1 + "/data.bin";
            return locked ? -51 : 0;
        };

        var ex = await Assert.ThrowsAsync<LoadoutBayException>(() => Card(bay, read).ApplyAsync([new WriteSave(Game(Save1, "Loadout test 1"))], null, CancellationToken.None));

        Assert.Equal(CardTexts.CardError(0), ex.Message);
        Assert.Equal(["list.ico"], card.Names(Save1));
        Assert.Equal(Save1, Assert.Single(Jobs().OpenFor(Card1)).Folder);
    }

    [Theory]
    [InlineData("BOOT.ELF")]
    [InlineData("BOOT.KELF")]
    [InlineData("OSDSYS_A.XLF")]
    [InlineData("usbd.irx")]
    public async Task AProgramLoadoutBayRefusesWhileALaunchersSettingsArentReadSaysWhy(string program)
    {
        // While a launcher's settings couldn't be read, Loadout Bay takes every program, KELF and driver as more than the
        // card's question.
        var card = new FakeCard
        {
            Places = path => path.EndsWith(program, StringComparison.Ordinal) ? (BayPathClass.Confirm, "A launcher may start this file.") : (BayPathClass.Free, string.Empty),
        };
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var save = Save(Save1, "Loadout test 1", ("icon.sys", 964), (program, 2_000));

        var ex = await Assert.ThrowsAsync<LoadoutBayException>(() => Card(bay, read).ApplyAsync([new WriteSave(save)], null, CancellationToken.None));

        Assert.Equal(CardTexts.NoProgramOnCard, ex.Message);
        Assert.Equal(BayWire.StatusInvalid, ex.Status);
        Assert.Empty(card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task ADeleteKeepsItsRecordWithItsBackupUntilTheSaveIsGone()
    {
        var gone = Game(Save1, "Loadout test 1");
        var card = new FakeCard().WithSave(gone).WithSave(Game(Save2, "Loadout test 2"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        IReadOnlyList<CardJobRecord>? atDelete = null;
        bay.BeforePathRequest = (command, _) => atDelete = command == BayWire.CommandPathDelete ? Jobs().OpenFor(Card1) : atDelete;

        await Card(bay, read).ApplyAsync([new DeleteSave(Save1) { BackupFile = BackupFile }], null, CancellationToken.None);

        var job = Assert.Single(atDelete!);
        Assert.Equal(
            (CardJobKind.DeleteRealCard, Save1, "Loadout test 1", false, (string?)BackupFile),
            (job.Kind, job.Folder, job.Title, job.Replacing, job.BackupFile));
        Assert.Equal(gone.Files.Select(file => (file.Name, (long)file.Data.Length)), job.Files);
        Assert.Equal([Save1, Save2], job.CardFolders);
        Assert.Equal([Save2], card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    // Half a second a file, as every folder's delete: 200 files may take 130 s. So may the delete of one written in part.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeleteOfManyFilesIsWaitedForByTheirNumber(bool halfWritten)
    {
        var many = Save(Save1, "Loadout test 1", [("icon.sys", 964), .. Enumerable.Range(0, 199).Select(i => ("f" + i, 10))]);
        var card = halfWritten ? new FakeCard() : new FakeCard().WithSave(many);
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.Clock = new FakeClock();
        bay.Takes = (command, _) => command == BayWire.CommandPathDelete ? TimeSpan.FromSeconds(120) : TimeSpan.Zero;
        bay.PathWriteStatus = path => halfWritten && path.EndsWith("/f50", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        var real = new RealCard(
            async ct =>
            {
                var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port, ct);
                client.Clock = bay.Clock;
                return client;
            },
            0,
            Card1,
            Jobs(),
            () => read);

        var failure = await Record.ExceptionAsync(
            () => real.ApplyAsync([halfWritten ? new WriteSave(many) : new DeleteSave(Save1) { BackupFile = BackupFile }], null, CancellationToken.None));

        Assert.Equal(halfWritten, failure is not null);
        Assert.Empty(card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task ADeleteAnsweredWithAnErrorThatWentThroughIsASuccess()
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.StatusAfterDoing = (command, _) => command == BayWire.CommandPathDelete ? -51 : 0;

        await Card(bay, read).ApplyAsync([new DeleteSave(Save1) { BackupFile = BackupFile }, new WriteSave(Game(Save2, "Loadout test 2"))], null, CancellationToken.None);

        Assert.Equal([Save2], card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task ADeleteForGoodOfASaveWithAFolderInsideIsOneConfirmedDelete()
    {
        var inside = Save("SUB", "Loadout test 9", ("part.bin", 500));
        var odd = Game(Save1, "Loadout test 1") with { Folders = [inside] };
        var card = new FakeCard().WithSave(odd).WithSave(Game(Save2, "Loadout test 2"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        Assert.True(read.Saves[0].HoldsFolder);

        await Card(bay, read).ApplyAsync([new DeleteSave(Save1) { Title = "Loadout test 1" }], null, CancellationToken.None);

        Assert.Equal([(BayWire.CommandPathDelete, "mc0:/" + Save1, Deleting)], bay.PathRequests.Where(request => request.Command == BayWire.CommandPathDelete));
        Assert.Equal([Save2], card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeleteAnsweredDoneWithTheSaveStillThereSaysSoAndChecksItOnlyWithItsRecord(bool whole)
    {
        var save = Game(Save1, "Loadout test 1");
        var card = new FakeCard().WithSave(save);
        using var bay = Bay(card);
        var read = await ReadAsync(bay);

        // The delete is answered as done, but the next listing finds the save again: all of it, or a part.
        var deleted = false;
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                deleted = true;
            }
            else if (deleted && command == BayWire.CommandPathList && path == "mc0:/")
            {
                deleted = false;
                card.WithSave(whole ? save : save with { Files = [save.Files[0]] });
            }
        };

        var ex = await Assert.ThrowsAsync<IOException>(
            () => Card(bay, read).ApplyAsync([new DeleteSave(Save1) { BackupFile = BackupFile }], null, CancellationToken.None));

        Assert.Equal(CardTexts.StillThere("Loadout test 1", 0, kept: !whole), ex.Message);
        Assert.Equal(
            whole
                ? "Loadout test 1 is still on memory card 1 after Loadout deleted it."
                : "Loadout test 1 is still on memory card 1 after Loadout deleted it; Connect again, and Loadout checks it.",
            ex.Message);
        Assert.Equal(whole ? 0 : 1, Jobs().OpenFor(Card1).Count);
    }

    [Fact]
    public async Task ADeletesReadBackAnsweredWithAnUnnamedErrorSaysTheCardsError()
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                bay.PathListStatus = path => path == "mc0:/" ? -51 : 0;
            }
        };

        var ex = await Assert.ThrowsAsync<LoadoutBayException>(
            () => Card(bay, read).ApplyAsync([new DeleteSave(Save1) { BackupFile = BackupFile }], null, CancellationToken.None));

        Assert.Equal(CardTexts.CardError(0), ex.Message);
        Assert.Single(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task AReplaceWithoutTheBackupOfTheSaveItReplacesIsRefusedWithNothingSent()
    {
        using var bay = Bay(new FakeCard().WithSave(Game(Save1, "Loadout test 1")));
        var read = await ReadAsync(bay);
        var (commands, requests) = (bay.Commands.Count, bay.PathRequests.Count);

        await Assert.ThrowsAsync<ArgumentException>(
            () => Card(bay, read).ApplyAsync([new DeleteSave(Save1), new WriteSave(Game(Save1, "Loadout test 1", data: 5_000))], null, CancellationToken.None));

        Assert.Equal((commands, requests), (bay.Commands.Count, bay.PathRequests.Count));
    }

    [Fact]
    public async Task ADeleteOfASaveTheReadCantDeleteIsRefusedWithNothingSent()
    {
        // The Godfather's save holds a name Loadout Bay can't take: only listed, never deleted.
        var godfather = Save("BASLUS-20000GODFATHER", "Loadout test 7", ("icon.sys", 964));
        var card = new FakeCard().WithSave(godfather).WithFile("BASLUS-20000GODFATHER/1? The Sicilian Gambit", new byte[300]);
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        Assert.False(read.Saves[0].CanDelete);
        var (commands, requests) = (bay.Commands.Count, bay.PathRequests.Count);

        await Assert.ThrowsAsync<ArgumentException>(
            () => Card(bay, read).ApplyAsync([new DeleteSave("BASLUS-20000GODFATHER") { BackupFile = BackupFile }], null, CancellationToken.None));

        Assert.Equal((commands, requests), (bay.Commands.Count, bay.PathRequests.Count));
        Assert.Equal(["icon.sys", "1? The Sicilian Gambit"], card.Names("BASLUS-20000GODFATHER"));
    }

    [Fact]
    public async Task ASaveWithAColonInItsNamesIsWrittenReadBackKeptWholeAndDeleted()
    {
        // H2: a ':' inside a card's names, which Loadout Bay takes since 0.12.0-dev.231: the save goes on the card under its
        // own names, a whole-card copy keeps it, and it is deleted as any save.
        var card = new FakeCard();
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var save = Save("BESLES-54135GTA:", "Loadout test 21", ("icon.sys", 964), ("1: The Sicilian Gambit", 300));

        await Card(bay, read).ApplyAsync([new WriteSave(save)], null, CancellationToken.None);

        Assert.Equal(["1: The Sicilian Gambit", "icon.sys"], card.Names("BESLES-54135GTA:"));
        Assert.Contains(bay.PathRequests, request => request.Command == BayWire.CommandPathMkdir && request.Path == "mc0:/BESLES-54135GTA%3A");
        Assert.Contains(bay.PathRequests, request => request.Command == BayWire.CommandPathCommit && request.Path == "mc0:/BESLES-54135GTA%3A/1%3A The Sicilian Gambit");
        Assert.Empty(Jobs().OpenFor(Card1));

        read = await ReadAsync(bay);
        var row = Assert.Single(read.Saves);
        Assert.Null(row.Problem);
        var whole = await Card(bay, read).ReadWholeAsPs2Async(new Steps(), CancellationToken.None);
        Assert.Empty(whole.Unread);
        Assert.Equal(save.ContentHash, Assert.Single(McImage.Open(whole.Image).ReadAll().Folders).ContentHash);

        await Card(bay, read).ApplyAsync([new DeleteSave("BESLES-54135GTA:") { BackupFile = BackupFile }], null, CancellationToken.None);

        Assert.DoesNotContain("BESLES-54135GTA:", card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task AWholeCardKeepsAFolderInsideASaveAndNamesWhatItCantRead()
    {
        var inside = Save("SUB", "Loadout test 9", ("part.bin", 500));
        var kept = Game(Save1, "Loadout test 1") with { Folders = [inside] };
        var godfather = Save("BASLUS-20000GODFATHER", "Loadout test 7", ("icon.sys", 964));
        var card = new FakeCard()
            .WithSave(kept)
            .WithFolder("BESLES-50288C<")
            .WithFile("BESLES-50288C</data.bin", new byte[100])
            .WithSave(godfather)
            .WithFile("BASLUS-20000GODFATHER/1? The Sicilian Gambit", new byte[300])
            .WithFile("ROOT.DAT", [1, 2, 3]);
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var steps = new Steps();

        var whole = await Card(bay, read).ReadWholeAsPs2Async(steps, CancellationToken.None);

        var image = McImage.Open(whole.Image);
        Assert.Equal(8, image.Megabytes);
        var all = image.ReadAll();
        var save = Assert.Single(all.Folders);
        Assert.Equal((Save1, kept.ContentHash), (save.Folder, save.ContentHash));
        Assert.Equal("SUB", Assert.Single(save.Folders).Folder);
        Assert.Equal(kept.Modified, save.Modified);
        Assert.Equal("ROOT.DAT", Assert.Single(all.RootFiles).Name);
        Assert.Equal([1, 2, 3], all.RootFiles[0].Data);
        Assert.Equal(3, whole.Saves);
        Assert.Equal([("BESLES-50288C<", CardTexts.NameUnread), ("Loadout test 7", CardTexts.FileNameUnread)], whole.Unread);
        Assert.Equal([3, 3, 3], steps.All.Select(step => step.Of));
    }

    [Fact]
    public async Task AWholeCardIs16MbWhen8DoesntHoldItsFiles()
    {
        var big = new byte[9 * 1024 * 1024];
        big.AsSpan().Fill(0x5A);
        var card = new FakeCard(BayCardKind.Ps2, 16).WithFolder("BASLUS-99901BIG").WithFile("BASLUS-99901BIG/big.bin", big);
        using var bay = Bay(card);
        var read = await ReadAsync(bay);

        var whole = await Card(bay, read).ReadWholeAsPs2Async(null, CancellationToken.None);

        var image = McImage.Open(whole.Image);
        Assert.Equal(16, image.Megabytes);
        Assert.Equal(big, image.ReadFile("BASLUS-99901BIG/big.bin"));
        Assert.Empty(whole.Unread);
    }

    [Fact]
    public async Task SavesAreReadForACopyOverOneConnection()
    {
        var one = Game(Save1, "Loadout test 1");
        var two = Game(Save2, "Loadout test 2", data: 20_000);
        using var bay = Bay(new FakeCard().WithSave(one).WithSave(two));
        var read = await ReadAsync(bay);
        var hellos = bay.Commands.Count(command => command == BayWire.CommandHello);
        var reads = new List<SaveRead>();

        await Card(bay, read).ReadSavesAsync([Save1, Save2], save =>
        {
            reads.Add(save);
            return Task.CompletedTask;
        },
        CancellationToken.None);

        Assert.Equal(hellos + 1, bay.Commands.Count(command => command == BayWire.CommandHello));
        Assert.Equal([one.ContentHash, two.ContentHash], reads.Select(save => save.Save!.ContentHash));
        Assert.All(reads, save => Assert.Null(save.Problem));
    }

    [Fact]
    public async Task SavesReadForACopyStopAtACardSwapped()
    {
        // The other card holds a save of the same folder: it must never pass for this card's.
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1")).WithSave(Game(Save2, "Loadout test 2"));
        var other = new FakeCard().WithSave(Game(Save2, "Loadout test 2", data: 7_000));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathList && path == "mc0:/" + Save2)
            {
                bay.SwapCard(0, other);
            }
        };
        var reads = new List<SaveRead>();

        var ex = await Assert.ThrowsAsync<CardChangedException>(() => Card(bay, read).ReadSavesAsync([Save1, Save2], save =>
        {
            reads.Add(save);
            return Task.CompletedTask;
        },
        CancellationToken.None));

        Assert.Equal(CardTexts.SwappedWhileRead(0), ex.Message);
        Assert.Equal([Save1], reads.Select(save => save.Folder));
    }

    [Fact]
    public async Task SavesReadForACopyStopAtTheSwapStatusAlsoWhenCardInfoFails()
    {
        // CARD_INFO fails (a look at a slot failed), so the swap sign can't be asked: the swap status alone stops the read.
        using var bay = Bay(new FakeCard().WithSave(Game(Save1, "Loadout test 1")).WithSave(Game(Save2, "Loadout test 2")));
        var read = await ReadAsync(bay);
        bay.CardInfoStatus = BayWire.StatusIo;
        bay.PathListStatus = path => path == "mc0:/" + Save2 ? BayWire.StatusStale : 0;
        var reads = new List<SaveRead>();

        var ex = await Assert.ThrowsAsync<CardChangedException>(() => Card(bay, read).ReadSavesAsync([Save1, Save2], save =>
        {
            reads.Add(save);
            return Task.CompletedTask;
        },
        CancellationToken.None));

        Assert.Equal(CardTexts.SwappedWhileRead(0), ex.Message);
        Assert.Equal([Save1], reads.Select(save => save.Folder));
    }

    [Fact]
    public async Task AWholeCardReadStopsAtACardSwapped()
    {
        var card = new FakeCard().WithSave(Game(1)).WithSave(Game(2)).WithSave(Game(3));
        var other = new FakeCard().WithSave(Game(2, data: 7_000)).WithSave(Game(3, data: 7_000));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathList && path == "mc0:/" + Folder(2))
            {
                bay.SwapCard(0, other);
            }
        };

        var ex = await Assert.ThrowsAsync<CardChangedException>(() => Card(bay, read).ReadWholeAsPs2Async(null, CancellationToken.None));

        Assert.Equal(CardTexts.SwappedWhileRead(0), ex.Message);
    }

    [Fact]
    public async Task AWholeCardReadThatMeetsTheSwapStatusStops()
    {
        using var bay = Bay(new FakeCard().WithSave(Game(1)).WithSave(Game(2)).WithSave(Game(3)));
        var read = await ReadAsync(bay);
        bay.PathReadStatus = path => path.StartsWith("mc0:/" + Folder(2) + "/", StringComparison.Ordinal) ? BayWire.StatusStale : 0;
        var from = bay.PathRequests.Count;

        var ex = await Assert.ThrowsAsync<CardChangedException>(() => Card(bay, read).ReadWholeAsPs2Async(null, CancellationToken.None));

        Assert.Equal(CardTexts.SwappedWhileRead(0), ex.Message);
        Assert.DoesNotContain(Since(bay, from), request => request.Path.StartsWith("mc0:/" + Folder(3), StringComparison.Ordinal));
    }

    [Fact]
    public async Task ItsOwnReadIsTheSlotAsThePagesReadGivesIt()
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1")).WithSave(Game(Save2, "Loadout test 2"));
        using var bay = Bay(card, new FakeCard().WithSave(Game(Save3, "Loadout test 3")));
        var read = await ReadAsync(bay);
        var from = bay.PathRequests.Count;

        var again = await Card(bay, read).ReadAsync(CancellationToken.None);

        Assert.Equal((read.State, read.FreeKb), (again.State, again.FreeKb));
        Assert.Equal(read.Saves.Select(row => (row.Folder, row.Sys?.Title, row.Kb, row.Modified)), again.Saves.Select(row => (row.Folder, row.Sys?.Title, row.Kb, row.Modified)));
        Assert.DoesNotContain(Since(bay, from), request => request.Path.StartsWith("mc1:", StringComparison.Ordinal) || request.Path.StartsWith("hdd0:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFormatRecordsItsBackupThenFormatsWithTheYes()
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1")).WithSave(Game(Save2, "Loadout test 2"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var backup = Path.Combine(_root, "PS2 Saves", "Whole cards", "Memory card 1 · 2026-11-27 14.05.ps2");
        bay.HangUpOn = (BayWire.CommandCardFormat, 1);
        bay.HangUpAfterDoing = true;

        // The answer is lost after the format: the record stays for the next Connect.
        var lost = await Assert.ThrowsAsync<LoadoutBayException>(() => Card(bay, read).FormatAsync(backup, CancellationToken.None));

        Assert.Equal(0, lost.Status);
        Assert.Equal([(BayWire.PathFlagConfirmed, 0u)], bay.CardFormats);
        var job = Assert.Single(Jobs().OpenFor(Card1));
        Assert.Equal((CardJobKind.FormatRealCard, (string?)backup), (job.Kind, job.BackupFile));
        Assert.Equal([Save1, Save2], job.CardFolders);
        Assert.Empty(card.Names(string.Empty));
    }

    [Fact]
    public async Task AFormatIsReadBackEmptyAndItsRecordClosed()
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var from = bay.PathRequests.Count;

        await Card(bay, read).FormatAsync("backup.ps2", CancellationToken.None);

        Assert.Equal([(BayWire.PathFlagConfirmed, 0u)], bay.CardFormats);
        Assert.Equal(
            [(BayWire.CommandPathList, "mc0:/", BayWire.PathFlagAllNames), (BayWire.CommandPathList, "mc0:/", BayWire.PathFlagAllNames)],
            Since(bay, from));
        Assert.Empty(card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task ACardThatIsntFormattedIsFormatted()
    {
        var card = new FakeCard(BayCardKind.Ps2Unformatted);
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        Assert.Equal(CardState.NotFormatted, read.State);

        await Card(bay, read).FormatAsync(null, CancellationToken.None);

        Assert.Equal([(BayWire.PathFlagConfirmed, 0u)], bay.CardFormats);
        Assert.Equal(BayCardKind.Ps2, card.Kind);
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    // One with saves was put in its place since: it is looked at right before the format, which backs nothing up of a card that isn't formatted.
    [Fact]
    public async Task ACardWithSavesPutInSinceIsntFormatted()
    {
        using var bay = Bay(new FakeCard(BayCardKind.Ps2Unformatted));
        var read = await ReadAsync(bay);
        Assert.Equal(CardState.NotFormatted, read.State);
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        bay.Cards[0] = card;

        await Assert.ThrowsAsync<CardChangedException>(() => Card(bay, read).FormatAsync(null, CancellationToken.None));

        Assert.Empty(bay.CardFormats);
        Assert.Equal([Save1], card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task AFormatTheGuardRefusesChangesNothing()
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.FormatStatus = (BayWire.StatusAccessDenied, "FreeMcBoot starts the PS2 from this card.");

        var ex = await Assert.ThrowsAsync<BayGuardException>(() => Card(bay, read).FormatAsync("backup.ps2", CancellationToken.None));

        Assert.Equal("FreeMcBoot starts the PS2 from this card.", ex.Reason);
        Assert.Equal([Save1], card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task ACardChangedSinceItsReadIsntFormatted()
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        card.WithSave(Game(Save2, "Loadout test 2"));

        await Assert.ThrowsAsync<CardChangedException>(() => Card(bay, read).FormatAsync("backup.ps2", CancellationToken.None));

        Assert.Empty(bay.CardFormats);
        Assert.Equal([Save1, Save2], card.Names(string.Empty));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public async Task ACardWithSavesIsntFormattedWithoutItsBackup()
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        var commands = bay.Commands.Count;

        await Assert.ThrowsAsync<ArgumentException>(() => Card(bay, read).FormatAsync(null, CancellationToken.None));

        Assert.Equal(commands, bay.Commands.Count);
        Assert.Equal([Save1], card.Names(string.Empty));
    }

    [Theory]
    [InlineData(BayWire.StatusNoDevice)]
    [InlineData(BayWire.StatusStale)]
    public async Task AFormatTheCardWentFromKeepsItsRecord(int status)
    {
        // The format may have begun.
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.FormatStatus = (status, string.Empty);
        bay.BeforeCommand = command => card.TakenOut |= command == BayWire.CommandCardFormat && status == BayWire.StatusNoDevice;

        var ex = await Assert.ThrowsAsync<CardTakenOutException>(() => Card(bay, read).FormatAsync("backup.ps2", CancellationToken.None));

        Assert.Empty(ex.Done);
        Assert.Equal("memory card 1", ex.Current);
        var job = Assert.Single(Jobs().OpenFor(Card1));
        Assert.Equal((CardJobKind.FormatRealCard, CardJobEnd.TakenOut), (job.Kind, job.Ended));
    }

    // mcFormat's own failure comes as no card too, the card in its slot all the time: the format
    // failed then, and nothing says that the card was taken out. CARD_INFO failing too tells neither.
    [Theory]
    [InlineData("as it was")]
    [InlineData("not formatted")]
    [InlineData("formatted")]
    [InlineData("can't tell")]
    public async Task AFormatThatFailsAsWithNoCardWhileTheCardIsInItsSlotNeverSaysItWasTakenOut(string then)
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.FormatStatus = (BayWire.StatusNoDevice, string.Empty);
        bay.BeforeCommand = command =>
        {
            if (command != BayWire.CommandCardFormat)
            {
                return;
            }

            switch (then)
            {
                case "not formatted":
                    card.Kind = BayCardKind.Ps2Unformatted;
                    break;
                case "formatted":
                    card.Remove(Save1);
                    break;
                case "can't tell":
                    bay.CardInfoStatus = BayWire.StatusIo;
                    break;
            }
        };

        var format = Card(bay, read).FormatAsync("backup.ps2", CancellationToken.None);

        switch (then)
        {
            case "formatted":
                await format;
                Assert.Empty(Jobs().OpenFor(Card1));
                break;
            case "can't tell":
                await Assert.ThrowsAsync<CardTakenOutException>(() => format);
                Assert.Equal(CardJobEnd.NotKnown, Assert.Single(Jobs().OpenFor(Card1)).Ended);
                break;
            default:
                var ex = await Assert.ThrowsAsync<LoadoutBayException>(() => format);
                Assert.Equal(then == "not formatted" ? CardTexts.FormatDidntFinish(0) : CardTexts.CardError(0), ex.Message);
                Assert.Equal(then == "not formatted" ? [CardJobEnd.Failed] : [], Jobs().OpenFor(Card1).Select(job => job.Ended));
                break;
        }
    }

    [Fact]
    public async Task AFormatThatFailsLeavingTheCardNotFormattedKeepsItsRecordAndSaysSo()
    {
        var card = new FakeCard().WithSave(Game(Save1, "Loadout test 1"));
        using var bay = Bay(card);
        var read = await ReadAsync(bay);
        bay.FormatStatus = (BayWire.StatusIo, string.Empty);
        bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandCardFormat)
            {
                // The format stopped halfway: the card is still in its slot, with no file system now.
                card.Kind = BayCardKind.Ps2Unformatted;
            }
        };

        var ex = await Assert.ThrowsAsync<LoadoutBayException>(() => Card(bay, read).FormatAsync("backup.ps2", CancellationToken.None));

        Assert.Equal(CardTexts.FormatDidntFinish(0), ex.Message);
        Assert.Equal("Memory card 1's format didn't finish, so the PS2 sees it as not formatted. Format it again.", ex.Message);
        Assert.Equal(CardJobKind.FormatRealCard, Assert.Single(Jobs().OpenFor(Card1)).Kind);
    }

    [Fact]
    public async Task ALoadoutBayTooOldForTheTabChangesNothing()
    {
        using var bay = new FakeLoadoutBay(version: "0.12.0-dev.136");
        bay.Cards[0] = new FakeCard();
        var read = new CardRead(CardState.Ready, 8_000, null, [], null, null, null);

        var ex = await Assert.ThrowsAsync<LoadoutBayException>(() => Card(bay, read).ApplyAsync([new WriteSave(Game(1))], null, CancellationToken.None));

        Assert.True(ex.NeedsNewerBay);
        Assert.Empty(bay.PathRequests);
    }

    // Each step reported, as it comes.
    private sealed class Steps : IProgress<CardStep>
    {
        private readonly List<CardStep> _all = [];

        public IReadOnlyList<CardStep> All
        {
            get
            {
                lock (_all)
                {
                    return [.. _all];
                }
            }
        }

        public void Report(CardStep value)
        {
            lock (_all)
            {
                _all.Add(value);
            }
        }
    }
}
