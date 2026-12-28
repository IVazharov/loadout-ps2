using Loadout.Bay;
using Loadout.Persistence;
using Loadout.Vmc;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

public sealed partial class CardPutRightTests : IDisposable
{
    private const string Kh2 = SaveBackupsTests.Kh2;

    private const string Title = "KINGDOM HEARTS II";

    private const string BackAsItWas =
        "The PS2 went off or the connection was lost while Loadout was changing it, so Loadout put back its backup from 27 Nov 2026, 14:05. The change wasn't made; try it again.";

    private const string LeftAsItIs =
        "The PS2 went off or the connection was lost while Loadout was changing it, and the card on the PS2 was changed after that, so Loadout left it as it is. The backup from before the change, of 27 Nov 2026, 14:05, is under WHOLE-CARD BACKUPS.";

    private const string StayCard = "Leave the card in the PS2, and the PS2 on, until it's done.";

    private const string HalfWrittenBody =
        "The card was taken out, the PS2 went off or the connection was lost while Loadout was copying KINGDOM HEARTS II to memory card 1, so the save there may be incomplete. Keep it only if you'll check it in the PS2's browser.";

    private static readonly CancellationToken None = CancellationToken.None;

    // A save the game made on 12 Oct 2026 at 19:02, by this PC's clock.
    private static readonly DateTime October = new DateTime(2026, 10, 12, 19, 2, 0, DateTimeKind.Local).ToUniversalTime();

    // Another save on the card, there before and after every write.
    private static readonly SaveContent Other = Save(Save2, "Loadout test 2", ("icon.sys", 964), ("data.bin", 500));

    // A save of three files, in the order a write writes them: icon.sys last.
    private static readonly SaveContent ThreeFiles = Save(SaveBackupsTests.Kh2, "KINGDOM HEARTS II", ("data.bin", 3_000), ("extra.bin", 2_000), ("icon.sys", 964));

    // A size a cut leaves any file at that is larger (BayWire.CardFileCuts).
    private const int Cut = BayWire.CardFirstPieceBytes;

    private const string DataBin = Kh2 + "/data.bin";

    // The mode of a file the card's driver closed after its last byte, as a game's is on most PS2s; ROM 1.x's driver leaves
    // FakeCard.FileMode.
    private const ushort Closed = 0x8497;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-put-right-").FullName;

    private string Data => Path.Combine(_root, "data");

    private string JobFolder => Path.Combine(Data, "card-jobs");

    public void Dispose() => TempDirectory.Delete(_root);

    // ---- OPL's card on the PS2's hard disk ----

    [Theory]
    [MemberData(nameof(OplHddCardTests.Cuts), MemberType = typeof(OplHddCardTests))]
    public async Task AfterEachCutTheNextConnectPutsOplsCardRight(OplCut cut)
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, cut);
        var from = bay.PathRequests.Count;

        var found = await FindAsync(bay);

        var putBack = AfterCut(cut) is null;
        Assert.Equal(putBack ? Old : AfterCut(cut), bay.PathFiles[CardFile]);
        Assert.False(bay.PathFiles.ContainsKey(CardFile + ".part"));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        Assert.Empty(Backups().WholeCards());
        if (putBack)
        {
            var finding = Assert.Single(found);
            Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II is back as it was", BackAsItWas), finding.News);
            Assert.Null(finding.Question);
            Assert.Equal(CardJobKind.WriteOplHdd, finding.Job.Kind);
        }
        else if (cut != OplCut.BeforeTheDelete)
        {
            // G13: the change was made in full before the cut, which the user was told may have failed: said once now.
            var finding = Assert.Single(found);
            Assert.Equal(
                new CardNews(CardNewsKind.Ok, "OPL's card for Kingdom Hearts II was changed after all", "The connection was lost just after Loadout changed it. The change is there."),
                finding.News);
            Assert.Null(finding.Question);
            Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        }
        else
        {
            Assert.Empty(found);
            Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        }
    }

    [Theory]
    [InlineData(OplCut.AfterTheDelete, true)]
    [InlineData(OplCut.AfterTheCommit, false)]
    [InlineData(OplCut.BeforeTheDelete, false)]
    public async Task TheNextConnectSaysWhenItPutsOplsCardBackBeforeItWrites(OplCut cut, bool putsBack)
    {
        // The next Connect's put-back of OPL's card, a whole write and read again (about 2 minutes on
        // PCSX2), is told before it writes anything, so closing Loadout asks meanwhile; a card that only needs checking isn't.
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, cut);
        using var client = await TestConnections.ConnectAsync(bay);
        var info = await client.GetConsoleInfoAsync();
        var from = bay.PathRequests.Count;
        var told = new List<(string Card, bool Written)>();

        await CardPutRight.FindAsync(client, info, Jobs(), Backups(), None, card =>
            told.Add((card.SentenceName, bay.PathRequests.Skip(from).Any(request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite))));

        List<(string Card, bool Written)> expected = putsBack ? [("OPL's card for Kingdom Hearts II", false)] : [];
        Assert.Equal(expected, told);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ACardOplSavedIntoSinceIsLeft()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.BeforeTheReadBack);
        var since = McChange.Apply(New, [new WriteSave(SaveBackupsTests.Kh2Save(1, folder: "BASLUS-21005KH2S01"))]).Image;
        bay.PathFiles[CardFile] = since;

        await AssertLeftAsync(bay, since);
    }

    [Fact]
    public async Task ANewCardGivenSinceIsLeft()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        var given = VmcImage.Create(16, Started);
        bay.PathFiles[CardFile] = given;

        await AssertLeftAsync(bay, given);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileThatIsntAWholeCardIsKeptOnThisPcThenTheBackupGoesBack(bool damagedCard)
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        var there = damagedCard ? WithoutEcc(Damaged(Saves, Damage.SizeDisagrees)) : new byte[1_000];
        Assert.True(!damagedCard || !McImage.Open(there).Check.Ok);
        bay.PathFiles[CardFile] = there;
        IReadOnlyList<WholeCardRecord>? atDelete = null;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                atDelete = Backups().WholeCards();
            }
        };

        var found = await FindAsync(bay);

        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II is back as it was", BackAsItWas + " The card that was there is under WHOLE-CARD BACKUPS too."),
            Assert.Single(found).News);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        var kept = Assert.Single(Backups().WholeCards());
        Assert.Equal(WholeCardReason.CutChange, kept.Reason);
        Assert.Equal(damagedCard ? McImage.WithEcc(there) : there, File.ReadAllBytes(kept.File));

        // It was kept before the file there was deleted.
        Assert.Contains(atDelete!, card => card.File == kept.File);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ABackupThatCantBeWrittenBackGivesItsErrorAndKeepsTheRecord()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        bay.PathWriteStatus = path => path == CardFile ? BayWire.StatusIo : 0;

        var found = await FindAsync(bay);

        var news = Assert.Single(found).News!;
        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II isn't whole"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout couldn't put its backup back. ", news.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". The backup is under WHOLE-CARD BACKUPS; Connect again to try once more.", news.Detail, StringComparison.Ordinal);
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        var job = Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(Old, File.ReadAllBytes(job.BackupFile!));
    }

    [Fact]
    public async Task ALeftoverPartDoesntStopThePutBack()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        bay.PathFiles[CardFile + ".part"] = new byte[Old.Length];

        var found = await FindAsync(bay);

        Assert.Equal(CardNewsKind.Warn, Assert.Single(found).News!.Kind);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.False(bay.PathFiles.ContainsKey(CardFile + ".part"));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ABackupChangedSinceItWasMadeIsntWrittenBack()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        var job = Assert.Single(Jobs().OpenForConsole(Key(bay)));
        SaveBackupsTests.Flip(job.BackupFile!);
        var from = bay.PathRequests.Count;

        var found = await FindAsync(bay);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "OPL's card for Kingdom Hearts II may not be whole",
                "The PS2 went off or the connection was lost while Loadout was changing it, and its backup on this PC no longer matches the card from before the change, so Loadout changed nothing on it. Loadout only reads the card until you choose Use the card as it is… on its right-click menu."),
            Assert.Single(found).News);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Theory]
    [InlineData("changed", true)]
    [InlineData("gone", true)]
    [InlineData("not written back", false)]
    public async Task ARecordKeptForItsBackupHasAWayOutAndOneTheNextConnectCanPutRightHasNone(string why, bool forGood)
    {
        // 13d: one rule, shared with the put-right (CardJobs.KeptForGood), as a drive card's (13b's F8). A backup changed or
        // gone keeps the record at every Connect; a write Loadout Bay failed is tried again at the next.
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        var job = Assert.Single(Jobs().OpenForConsole(Key(bay)));
        switch (why)
        {
            case "changed":
                SaveBackupsTests.Flip(job.BackupFile!);
                break;
            case "gone":
                File.Delete(job.BackupFile!);
                break;
            default:
                bay.PathWriteStatus = path => path == CardFile ? BayWire.StatusIo : 0;
                break;
        }

        var news = Assert.Single(await FindAsync(bay)).News!;
        bay.PathWriteStatus = null;

        // C17-3: a record kept for good never says to connect again, nor names the backup's file; one a Connect can put right does.
        Assert.Equal(
            (CardNewsKind.Error, forGood ? "OPL's card for Kingdom Hearts II may not be whole" : "OPL's card for Kingdom Hearts II isn't whole"),
            (news.Kind, news.Headline));
        Assert.Equal(!forGood, news.Detail.Contains("Connect again", StringComparison.Ordinal));
        Assert.Equal(forGood, news.Detail.EndsWith("Loadout only reads the card until you choose Use the card as it is… on its right-click menu.", StringComparison.Ordinal));
        Assert.DoesNotContain(job.BackupFile!, news.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(job.Id, Assert.Single(Jobs().OpenForConsole(Key(bay))).Id);
        Assert.Equal(forGood, Jobs().KeptForGood(job));
        var card = new OplHddCard(Connect(bay), VmcFolder, CardName, job.Source, Jobs(), Backups());
        var target = CardActions.Target(card, await card.ReadAsync(None), []);
        var ways = await CardActions.WaysOutAsync(target, Jobs(), Jobs().OpenFor(card.Source), None);
        Assert.Equal(forGood ? new[] { job.Id } : [], ways.Select(way => ((AbandonChoice)way).Job.Id));
        Assert.All(ways, way => Assert.Same(target, ((AbandonChoice)way).Card));
        if (!forGood)
        {
            return;
        }

        // Left, the card stays as it is, and the next Connect has nothing to tell.
        var from = bay.PathRequests.Count;
        Assert.Equal(CardNewsKind.Ok, (await card.AbandonAsync(job, None)).Kind);
        Assert.Empty(await FindAsync(bay));
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task TheNewCardInTooManyPiecesIsPutBack()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.BeforeThePieces);
        var runs = (BayFolder.Vmc, CardName + ".bin");
        bay.FileRuns[runs] = BayWire.VmcMaxRuns;
        var counted = 0;
        bay.BeforeCommand = command =>
        {
            if (command == BayWire.CommandFileRuns && ++counted == 2)
            {
                bay.FileRuns[runs] = 2;
            }
        };

        var found = await FindAsync(bay);

        Assert.Equal(
            new CardNews(CardNewsKind.Error, "OPL's card for Kingdom Hearts II couldn't be written in one piece", "Loadout put it back as it was. The PS2's hard disk has no single free stretch big enough for it."),
            Assert.Single(found).News);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Empty(Backups().WholeCards());
    }

    [Fact]
    public async Task ABackupPutBackInTooManyPiecesIsKept()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        bay.FileRuns[(BayFolder.Vmc, CardName + ".bin")] = BayWire.VmcMaxRuns;

        var found = await FindAsync(bay);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "OPL's card for Kingdom Hearts II couldn't be put back in one piece",
                "The PS2 went off or the connection was lost while Loadout was changing it. Loadout put back its backup from 27 Nov 2026, 14:05, but OPL won't use it in so many pieces: the PS2's hard disk has no single free stretch big enough for it. The backup is under WHOLE-CARD BACKUPS."),
            Assert.Single(found).News);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(WholeCardReason.CutChange, Assert.Single(Backups().WholeCards()).Reason);
    }

    [Fact]
    public async Task WithoutAConsoleKeyNothingIsReadOrPutRight()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        bay.ConsoleInfo = "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\n";
        using var client = await TestConnections.ConnectAsync(bay);
        var info = await client.GetConsoleInfoAsync();
        var from = bay.Commands.Count;

        var found = await CardPutRight.FindAsync(client, info, Jobs(), Backups(), None);

        Assert.Empty(found);
        Assert.Equal(from, bay.Commands.Count);
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        Assert.Single(Jobs().All());
    }

    [Fact]
    public async Task NothingIsAskedOfLoadoutBayWithoutARecord()
    {
        using var bay = OplBay(Old);
        using var client = await TestConnections.ConnectAsync(bay);
        var info = await client.GetConsoleInfoAsync();
        var from = bay.Commands.Count;

        Assert.Empty(await CardPutRight.FindAsync(client, info, Jobs(), Backups(), None));

        Assert.Equal(from, bay.Commands.Count);
    }

    [Fact]
    public async Task EachRecordIsPutRightOnItsOwnAndOnesErrorDoesntStopTheOthers()
    {
        using var bay = OplBay(Old);
        const string Second = "SLUS_200.62_0";
        const string Third = "SLUS_203.12_0";
        bay.PathFiles[VmcFolder + "/" + Second + ".bin"] = Old;
        bay.PathFiles[VmcFolder + "/" + Third + ".bin"] = Old;

        // The first card's backup changed since; the second card was changed since, and its backup can't be kept in a saves
        // folder that isn't a full path; the third is missing.
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        SaveBackupsTests.Flip(Assert.Single(Jobs().OpenForConsole(Key(bay))).BackupFile!);
        await CutOplWriteAsync(bay, OplCut.AfterTheCommit, Second);
        bay.PathFiles[VmcFolder + "/" + Second + ".bin"] = VmcImage.Create(8, Started);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete, Third);
        using var client = await TestConnections.ConnectAsync(bay);
        var info = await client.GetConsoleInfoAsync();
        var store = Store();
        var noFolder = new SaveBackups(store, new CardJobs(store, Data), () => "PS2 Saves", _ => null, new StillClock(SaveBackupsTests.NextMorning));

        var found = await CardPutRight.FindAsync(client, info, Jobs(), noFolder, None);

        Assert.Equal(3, found.Count);
        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II may not be whole"), (found[0].News!.Kind, found[0].News!.Headline));
        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II was changed since"), (found[1].News!.Kind, found[1].News!.Headline));
        Assert.Contains("Loadout couldn't keep its backup from before the change, of 27 Nov 2026, 14:05, in the saves folder. ", found[1].News!.Detail, StringComparison.Ordinal);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II is back as it was", BackAsItWas), found[2].News);
        Assert.Equal(Old, bay.PathFiles[VmcFolder + "/" + Third + ".bin"]);
        Assert.Equal([CardName, Second], Jobs().OpenForConsole(Key(bay)).Select(job => job.CardName));
    }

    [Fact]
    public async Task ALostConnectionGivesWhatWasFoundAndKeepsEveryRecordNotClosed()
    {
        using var bay = OplBay(Old);
        const string Second = "SLUS_200.62_0";
        bay.PathFiles[VmcFolder + "/" + Second + ".bin"] = Old;
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete, Second);

        // The connection goes at the second card's put-back.
        var commits = 0;
        bay.BeforeCommand = command =>
        {
            commits += command == BayWire.CommandPathCommit ? 1 : 0;
            if (commits == 1 && command == BayWire.CommandPathWrite && bay.HangUpOn is null)
            {
                bay.HangUpOn = (command, bay.Commands.Count(seen => seen == command));
            }
        };

        var cut = await Assert.ThrowsAsync<CardPutRightCutException>(() => FindAsync(bay));

        Assert.Equal(0, cut.Status);
        var finding = Assert.Single(cut.Found);
        Assert.Equal((CardName, CardNewsKind.Warn), (finding.Job.CardName, finding.News!.Kind));
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(Second, Assert.Single(Jobs().OpenForConsole(Key(bay))).CardName);
    }

    // ---- The PS2's memory cards ----

    [Fact]
    public async Task AHalfWrittenSaveAsksAndKeepDeletesNothing()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        Assert.Equal(["data.bin"], card.Names(Kh2));

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Null(finding.News);
        AssertQuestion(finding.Question, "A save on memory card 1 may not be whole", HalfWrittenBody + " " + StayCard, "_Delete it", "_Keep it");
        var from = bay.PathRequests.Count;

        var news = await CardPutRight.ResolveAsync(finding, confirmed: false, Connect(bay), Jobs(), Backups(), None);

        Assert.Null(news);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command == BayWire.CommandPathDelete);
        Assert.Equal(["data.bin"], card.Names(Kh2));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task DeleteItBacksUpWhatReadsThenDeletes()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        var finding = Assert.Single(await FindAsync(bay));
        int? backupsAtDelete = null;
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathDelete && path == "mc0:/" + Kh2)
            {
                backupsAtDelete = Backups().Of(Kh2, Slot(bay)).Count;
            }
        };

        var news = await CardPutRight.ResolveAsync(finding, confirmed: true, Connect(bay), Jobs(), Backups(), None);

        Assert.Equal(new CardNews(CardNewsKind.Ok, "The incomplete KINGDOM HEARTS II is deleted from memory card 1", string.Empty), news);
        Assert.Equal([Save2], card.Names(string.Empty));
        Assert.Equal(1, backupsAtDelete);
        var backup = Assert.Single(Backups().Of(Kh2, Slot(bay)));
        Assert.Equal(["data.bin"], Backups().Read(backup).Files.Select(file => file.Name));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task DeleteItAndRestoreTheOneBeforeWritesTheReplacedSavesBackup()
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }]);
        Assert.Equal(["data.bin"], card.Names(Kh2));

        var finding = Assert.Single(await FindAsync(bay));

        AssertQuestion(
            finding.Question,
            "A save on memory card 1 may not be whole",
            HalfWrittenBody + " The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02. " + StayCard,
            "_Delete it and restore the one before",
            "_Keep it");

        var news = await CardPutRight.ResolveAsync(finding, confirmed: true, Connect(bay), Jobs(), Backups(), None);

        Assert.Equal(new CardNews(CardNewsKind.Ok, "The incomplete KINGDOM HEARTS II is deleted from memory card 1 and the one before is restored", string.Empty), news);
        Assert.Equal(before.ContentHash, OnCard(card, Kh2).ContentHash);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task AWholeSaveJustClosesItsRecord()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();

        // Cut once every file is written, before its times are set.
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);
        Assert.Equal(save.ContentHash, OnCard(card, Kh2).ContentHash);

        // G13: M17 said the save may not be copied; it was, and the closing says so once.
        var finding = Assert.Single(await FindAsync(bay));
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is on memory card 1 after all", "The connection was lost just after Loadout wrote it. The save is whole."),
            finding.News);
        Assert.Null(finding.Question);
        Assert.Empty(await FindAsync(bay));

        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(save.ContentHash, OnCard(card, Kh2).ContentHash);

        // J7: the save gets the times its write meant to give it, not the PS2 clock's of the cut.
        Assert.Equal(Times(save), Times(OnCard(card, Kh2)));
    }

    [Fact]
    public async Task AWholeSaveOfAnOlderRecordGetsTheTimesOfTheBackupThatHoldsIt()
    {
        // J7: a record that doesn't keep the times (made before they were kept): those of the save a backup holds.
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        Backups().BackUp(save, SaveBackupsTests.Card1, null);

        // R3: a newer backup of another save's folder with the same files and other times is no source of this one's times.
        var at = new DateTime(2020, 1, 2, 3, 4, 0, DateTimeKind.Utc);
        Backups().BackUp(SaveBackupsTests.Kh2Save(saved: at, folder: "BASLUS-21005KH2S01"), SaveBackupsTests.Card1, null);
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + TestDatabase.At(Path.Combine(Data, "loadout.sqlite"))))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE card_jobs SET times = NULL;";
            Assert.Equal(1, command.ExecuteNonQuery());
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.NotEqual(Times(save), Times(OnCard(card, Kh2)));
        Assert.Equal("KINGDOM HEARTS II is on memory card 1 after all", Assert.Single(await FindAsync(bay)).News!.Headline);
        Assert.Equal(Times(save), Times(OnCard(card, Kh2)));
    }

    [Fact]
    public async Task TheTimesGoOnlyToTheCardTheJobWroteTo()
    {
        // After the cut another card goes in, with the same folders, its own copy of the
        // save (the same bytes, saved in 2020) and its own other save. Folder names alone don't prove the card: nothing is
        // written to it, its save keeps its times, and the record waits.
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);

        var at = new DateTime(2020, 1, 2, 3, 4, 0, DateTimeKind.Utc);
        SaveContent Then(SaveContent each) => each with { Created = at, Modified = at, Files = [.. each.Files.Select(file => file with { Created = at, Modified = at })] };
        var other = new FakeCard().WithSave(Then(Other)).WithSave(Then(save));
        bay.Cards[0] = other;
        var before = bay.PathRequests.Count;
        Assert.Empty(await FindAsync(bay));
        Assert.DoesNotContain(bay.PathRequests.Skip(before), request => request.Command == BayWire.CommandPathSetInfo);
        Assert.Equal(Times(Then(save)), Times(OnCard(other, Kh2)));
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task TheTimesGoOnlyToACardWhoseEveryOtherSaveIsAsTheJobSawIt()
    {
        // Two other saves, one of them changed since the cut: one alike isn't enough, nothing is
        // written, and the record waits. As they were, the times are set.
        var third = Save(Save3, "Loadout test 3", ("icon.sys", 964));
        var card = new FakeCard().WithSave(Other).WithSave(third);
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);

        var top = card.Children(string.Empty).Single(entry => entry.Path == Save3);
        var seen = top.Modified;
        top.Modified = seen.AddMinutes(5);
        var before = bay.PathRequests.Count;
        Assert.Empty(await FindAsync(bay));
        Assert.DoesNotContain(bay.PathRequests.Skip(before), request => request.Command == BayWire.CommandPathSetInfo);
        Assert.NotEqual(Times(save), Times(OnCard(card, Kh2)));
        Assert.Single(Jobs().OpenForConsole(Key(bay)));

        // The same cut on the card as the job saw it: set.
        var again = new FakeCard().WithSave(Other).WithSave(third);
        using var other = CardBay(again);
        await CutRealWriteAsync(other, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);
        Assert.Equal("KINGDOM HEARTS II is on memory card 1 after all", Assert.Single(await FindAsync(other)).News!.Headline);
        Assert.Equal(Times(save), Times(OnCard(again, Kh2)));
    }

    [Fact]
    public async Task ALaterSaveOfAJobIsProvedWithoutTheFoldersTheJobChangedBefore()
    {
        // A job that replaced KINGDOM HEARTS II, then wrote a new save, cut before the new one's times:
        // KINGDOM HEARTS II's folder has the job's time now, not the one the job saw, so its proof leaves it out and the times
        // are set; with it in, they never would be.
        var before = SaveBackupsTests.Kh2Save(1, October);
        var replaced = Backups().BackUp(before, SaveBackupsTests.Card1, Title).File;
        var next = SaveBackupsTests.Kh2Save(2);
        var added = Save(Save3, "Loadout test 3", ("icon.sys", 964), ("data.bin", 700));
        IReadOnlyList<CardOp> ops = [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced }, new WriteSave(next) { Title = Title }, new WriteSave(added) { Title = "Loadout test 3" }];

        // Where the new save's times begin, from the same job run whole on a card alike.
        int first;
        using (var dry = CardBay(new FakeCard().WithSave(Other).WithSave(before)))
        {
            await Real(dry, await ReadAsync(dry)).ApplyAsync(ops, null, None);
            first = dry.PathRequests.Where(request => request.Command == BayWire.CommandPathSetInfo).ToList().FindIndex(request => request.Path.Contains(Save3, StringComparison.Ordinal)) + 1;
        }

        Assert.True(first > 1);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, ops, BayWire.CommandPathSetInfo, first);
        Assert.Equal(next.ContentHash, OnCard(card, Kh2).ContentHash);
        Assert.NotEqual(Times(added), Times(OnCard(card, Save3)));

        Assert.Equal("Loadout test 3 is on memory card 1 after all", Assert.Single(await FindAsync(bay)).News!.Headline);
        Assert.Equal(Times(added), Times(OnCard(card, Save3)));
    }

    [Fact]
    public async Task AReplaceFoundWholeGetsItsTimesOnTheSameCard()
    {
        // M2: a restore's replace, cut before its times were set: the folder it replaced changed with it, so only the card's
        // other saves prove the card, and its times are set.
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        var save = SaveBackupsTests.Kh2Save(2);
        await CutRealWriteAsync(
            bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(save) { Title = Title, Restores = true }], BayWire.CommandPathSetInfo, 1);

        Assert.Equal("KINGDOM HEARTS II is on memory card 1 after all", Assert.Single(await FindAsync(bay)).News!.Headline);
        Assert.Equal(Times(save), Times(OnCard(card, Kh2)));
    }

    [Fact]
    public async Task ACardWithNothingElseToProveItGetsNoTimesAndWaits()
    {
        // M2: a card holding no other save gives nothing that proves it is the one written to: nothing is written, and the
        // record waits.
        var card = new FakeCard();
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);

        var before = bay.PathRequests.Count;
        Assert.Empty(await FindAsync(bay));
        Assert.DoesNotContain(bay.PathRequests.Skip(before), request => request.Command == BayWire.CommandPathSetInfo);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ALostConnectionWhileTheTimesAreSetKeepsTheRecordForTheNextConnect()
    {
        // M3: lost at the times' PATH_SETINFO, the put-right says so and keeps the record; the next Connect sets them.
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);

        bay.HangUpOn = (BayWire.CommandPathSetInfo, bay.Commands.Count(seen => seen == BayWire.CommandPathSetInfo) + 1);
        await Assert.ThrowsAsync<CardPutRightCutException>(() => FindAsync(bay));
        Heal(bay);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));

        Assert.Equal("KINGDOM HEARTS II is on memory card 1 after all", Assert.Single(await FindAsync(bay)).News!.Headline);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(Times(save), Times(OnCard(card, Kh2)));
    }

    [Fact]
    public async Task ACutRestoreIsAskedOfAsARestore()
    {
        // J3: the question after a cut Restore… speaks of restoring it.
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        Backups().BackUp(save, SaveBackupsTests.Card1, null);
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title, Restores = true }], BayWire.CommandPathWrite, 1);

        var question = Assert.Single(await FindAsync(bay)).Question!;
        Assert.Contains("Restore it again afterwards.", question.Body, StringComparison.Ordinal);
        Assert.Contains("while Loadout was restoring it to memory card 1", question.Body, StringComparison.Ordinal);
    }

    // A save's times, the folder's first, then each file's by name.
    private static List<(string Name, DateTime Created, DateTime Modified)> Times(SaveContent save) =>
        [(string.Empty, save.Created, save.Modified), .. save.Files.OrderBy(file => file.Name, StringComparer.Ordinal).Select(file => (file.Name, file.Created, file.Modified))];

    public static TheoryData<string, bool> NotTheCard => new()
    {
        { "another folder gone", false },
        { "another folder changed", false },
        { "a file not written", true },
        { "a file larger", true },
    };

    // A card not proven the one written keeps the record waiting; on the card written to, a folder holding a file the write
    // didn't write, or a larger one, was changed since: it is left as it is and the record closes.
    [Theory]
    [MemberData(nameof(NotTheCard))]
    public async Task ACardThatIsntTheOneWrittenKeepsTheRecordWaitingAndASaveChangedSinceIsLeft(string change, bool left)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        switch (change)
        {
            case "another folder gone":
                card.Remove(Save2);
                break;
            case "another folder changed":
                card.Children(string.Empty).Single(entry => entry.Path == Save2).Modified += TimeSpan.FromMinutes(5);
                break;
            case "a file not written":
                card.WithFile(Kh2 + "/other.bin", [1, 2, 3]);
                break;
            default:
                card.Put(Kh2 + "/data.bin", new byte[3_001], DateTime.UtcNow);
                break;
        }

        var from = bay.PathRequests.Count;

        var found = await FindAsync(bay);

        Assert.Equal(left ? [ChangedSinceCopy] : [], found.Select(finding => finding.News));
        Assert.DoesNotContain(found, finding => finding.Question is not null);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        Assert.Equal(left ? 0 : 1, Jobs().OpenForConsole(Key(bay)).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACardTakenOutWaitsAndCardInfoFailingStillFindsItByItsListing(bool takenOut)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        if (takenOut)
        {
            card.TakenOut = true;
        }
        else
        {
            bay.CardInfoStatus = BayWire.StatusIo;
        }

        var found = await FindAsync(bay);

        Assert.Equal(takenOut ? null : "A save on memory card 1 may not be whole", Assert.Single(found.DefaultIfEmpty()) is { } finding ? finding.Question!.Title : null);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ACardWithMoreFoldersThanAtTheWriteStillAsks()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        card.WithSave(Save(Save3, "Loadout test 3", ("icon.sys", 964)));

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal("A save on memory card 1 may not be whole", finding.Question!.Title);
    }

    [Fact]
    public async Task AnAnswerToACardChangedSinceTheQuestionChangesNothing()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        var finding = Assert.Single(await FindAsync(bay));
        card.Remove(Save2);
        var from = bay.PathRequests.Count;

        var ex = await Assert.ThrowsAsync<CardChangedException>(
            () => CardPutRight.ResolveAsync(finding, confirmed: true, Connect(bay), Jobs(), Backups(), None));

        Assert.Equal(CardTexts.ChangedSinceAsked(0), ex.Message);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command == BayWire.CommandPathDelete);
        Assert.Equal(["data.bin"], card.Names(Kh2));
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task AReplaceCutBetweenItsDeleteAndItsWriteSaysTheSaveIsntOnTheCard()
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }],
            BayWire.CommandPathMkdir,
            1);
        Assert.DoesNotContain(Kh2, card.Names(string.Empty));
        var from = bay.PathRequests.Count;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "KINGDOM HEARTS II isn't on memory card 1",
                "The card was taken out, the PS2 went off or the connection was lost while Loadout was replacing it, so it is no longer on the card. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back."),
            finding.News);
        Assert.Null(finding.Question);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathMkdir or BayWire.CommandPathWrite);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Single(Backups().Of(Kh2, Slot(bay)));
    }

    [Fact]
    public async Task AReplaceWhoseNewSaveIsWholeClosesItsRecordEvenWithoutTheReplacedSavesBackup()
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        var save = SaveBackupsTests.Kh2Save(2);
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(save) { Title = Title }],
            BayWire.CommandPathSetInfo,
            1);
        File.Delete(replaced.File);

        Assert.Equal("KINGDOM HEARTS II is on memory card 1 after all", Assert.Single(await FindAsync(bay)).News!.Headline);

        Assert.Equal(save.ContentHash, OnCard(card, Kh2).ContentHash);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task AReplaceCutBeforeItsDeleteJustClosesItsRecord()
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }],
            BayWire.CommandPathDelete,
            1);

        Assert.Empty(await FindAsync(bay));

        Assert.Equal(before.ContentHash, OnCard(card, Kh2).ContentHash);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task AReplaceCutPartWayThroughItsDeleteAsksAndRestoresTheOneBefore()
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        var after = Save(Kh2, Title, ("icon.sys", 964), ("new.bin", 2_000));
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(after) { Title = Title }],
            BayWire.CommandPathDelete,
            1);

        // The delete took the replaced save's icon.sys before the PS2 went off: what is left is only the old save's.
        card.Remove(Kh2 + "/icon.sys");

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal("_Delete it and restore the one before", finding.Question!.Confirm);
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "The incomplete KINGDOM HEARTS II is deleted from memory card 1 and the one before is restored", string.Empty),
            await CardPutRight.ResolveAsync(finding, true, Connect(bay), Jobs(), Backups(), None));
        Assert.Equal(before.ContentHash, OnCard(card, Kh2).ContentHash);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task AnEmptyFolderLeftIsDeletedWithoutABackup()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        bay.HangUpAfterDoing = true;
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }], BayWire.CommandPathMkdir, 1);
        Assert.Empty(card.Names(Kh2));

        var finding = Assert.Single(await FindAsync(bay));
        var news = await CardPutRight.ResolveAsync(finding, true, Connect(bay), Jobs(), Backups(), None);

        Assert.Equal("The incomplete KINGDOM HEARTS II is deleted from memory card 1", news!.Headline);
        Assert.Equal([Save2], card.Names(string.Empty));
        Assert.Empty(Backups().Of(Kh2, Slot(bay)));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ADeleteForGoodCutShortJustClosesItsRecordAndDeletesNothingMore()
    {
        var card = new FakeCard().WithSave(Other).WithSave(SaveBackupsTests.Kh2Save());
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title }], BayWire.CommandPathDelete, 1);
        card.Remove(Kh2 + "/data.bin");
        var from = bay.PathRequests.Count;

        Assert.Empty(await FindAsync(bay));

        Assert.Equal(["icon.sys"], card.Names(Kh2));
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command == BayWire.CommandPathDelete);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ABackupThatCantBeReadIsntWrittenBack()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        var job = Assert.Single(Jobs().OpenForConsole(Key(bay)));
        File.Delete(job.BackupFile!);
        var from = bay.PathRequests.Count;

        var news = Assert.Single(await FindAsync(bay)).News!;

        // C17-3: a backup that is gone says so, in words, never with .NET's message and the file's path.
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "OPL's card for Kingdom Hearts II may not be whole",
                "The PS2 went off or the connection was lost while Loadout was changing it, and its backup from before the change is no longer on this PC, so Loadout changed nothing on it. Loadout only reads the card until you choose Use the card as it is… on its right-click menu."),
            news);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ABackupAnotherProgramHoldsIsntWrittenBackAndTheNextConnectTriesAgain()
    {
        // C17-3: a backup that is there but can't be read now keeps the retry.
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        var job = Assert.Single(Jobs().OpenForConsole(Key(bay)));
        CardNews news;
        using (new FileStream(job.BackupFile!, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            news = Assert.Single(await FindAsync(bay)).News!;
        }

        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II may not be whole"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout can't read its backup on this PC now: ", news.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". Close any program that may be using it, then connect again.", news.Detail, StringComparison.Ordinal);

        // F10: the message names the backup's file, never its folder.
        Assert.DoesNotContain(Path.GetDirectoryName(job.BackupFile!)!, news.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Path.GetFileName(job.BackupFile!), news.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        Assert.Single(Jobs().OpenForConsole(Key(bay)));

        // Let go, the next Connect puts the card back.
        Assert.Equal(CardNewsKind.Warn, Assert.Single(await FindAsync(bay)).News!.Kind);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task AWriteCutBeforeItsFolderWasMadeJustClosesItsRecord()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }], BayWire.CommandPathMkdir, 1);

        Assert.Empty(await FindAsync(bay));

        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHalfDeletedSaveAsksAndRestoreOrFinishDoAsTheyTell(bool finish)
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(save, Slot(bay), Title);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);

        // The delete took one file before the PS2 went off.
        card.Remove(Kh2 + "/data.bin");

        var finding = Assert.Single(await FindAsync(bay));

        AssertQuestion(
            finding.Question,
            "A save on memory card 1 was only partly deleted",
            "The card was taken out, the PS2 went off or the connection was lost while Loadout was deleting KINGDOM HEARTS II from memory card 1. Its backup on this PC is whole. " + StayCard,
            "_Finish deleting it",
            "_Restore it");

        var news = await CardPutRight.ResolveAsync(finding, finish, Connect(bay), Jobs(), Backups(), None);

        if (finish)
        {
            Assert.Equal(new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is deleted from memory card 1", "Backups on this PC has it."), news);
            Assert.Equal([Save2], card.Names(string.Empty));
        }
        else
        {
            Assert.Equal(new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is restored as saved 27 Nov 2026, 14:05", "On memory card 1."), news);
            Assert.Equal(save.ContentHash, OnCard(card, Kh2).ContentHash);
        }

        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHalfDeletedSaveIsNotFinishedWhileTheDriveOfItsBackupIsErased(bool finish)
    {
        // The rest is the backup's, byte for byte, so nothing is backed up again: the one copy of the save is on the drive that is erased.
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(save, Slot(bay), Title);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);
        card.Remove(Kh2 + "/data.bin");
        var finding = Assert.Single(await FindAsync(bay));
        var there = card.Names(Kh2).ToList();
        var backups = Backups();
        backups.FolderHeld = _ => "it is being prepared for the PS2";

        if (!finish)
        {
            // Restoring takes nothing away: it brings the save back from that very backup.
            var restored = await CardPutRight.ResolveAsync(finding, confirmed: false, Connect(bay), Jobs(), backups, None);
            Assert.Equal("KINGDOM HEARTS II is restored as saved 27 Nov 2026, 14:05", restored!.Headline);
            Assert.Equal(save.ContentHash, OnCard(card, Kh2).ContentHash);
            return;
        }

        var refused = await Assert.ThrowsAsync<SaveBackupException>(() => CardPutRight.ResolveAsync(finding, confirmed: true, Connect(bay), Jobs(), backups, None));
        Assert.Equal("The drive of the saves backups is busy: it is being prepared for the PS2.", refused.Message);
        Assert.Equal(there, card.Names(Kh2));

        // The record stays, so the next Connect asks again, and then it goes.
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        backups.FolderHeld = _ => null;
        var news = await CardPutRight.ResolveAsync(Assert.Single(await FindAsync(bay)), confirmed: true, Connect(bay), Jobs(), backups, None);
        Assert.Equal("KINGDOM HEARTS II is deleted from memory card 1", news!.Headline);
        Assert.Equal([Save2], card.Names(string.Empty));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADeleteThatChangedNothingOrWasMadeJustClosesItsRecord(bool made)
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(save, Slot(bay), Title);
        bay.HangUpAfterDoing = made;
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);

        // H4: a delete made in full before the cut, which M17 said may not be, says so once; one that changed nothing is quiet.
        var found = await FindAsync(bay);
        if (made)
        {
            Assert.Equal(
                new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is no longer on memory card 1", "It's the save Loadout was deleting. Backups on this PC has it."),
                Assert.Single(found).News);
        }
        else
        {
            Assert.Empty(found);
        }

        Assert.Equal(made, !card.Names(string.Empty).Contains(Kh2));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Empty(await FindAsync(bay));
    }

    [Fact]
    public async Task ADeleteForGoodMadeBeforeTheCutSaysSoWithoutABackup()
    {
        // H4: a "for good" delete has no backup to name.
        var card = new FakeCard().WithSave(Other).WithSave(SaveBackupsTests.Kh2Save());
        using var bay = CardBay(card);
        bay.HangUpAfterDoing = true;
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title }], BayWire.CommandPathDelete, 1);

        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is no longer on memory card 1", "It's the save Loadout was deleting."),
            Assert.Single(await FindAsync(bay)).News);
        Assert.DoesNotContain(Kh2, card.Names(string.Empty));
    }

    [Fact]
    public async Task ADeletedSaveWhoseFilesWereChangedSinceIsLeftAsItIs()
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(save, Slot(bay), Title);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);

        // The game saved again, the same files at the same sizes: changed since, so left as it is.
        card.Put(Kh2 + "/data.bin", new byte[3_000], DateTime.UtcNow);
        var there = OnCard(card, Kh2);
        var from = bay.PathRequests.Count;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Null(finding.Question);
        Assert.Equal("KINGDOM HEARTS II on memory card 1 was changed since", finding.News!.Headline);
        AssertLeftAlone(bay, card, there, from);
    }

    public static TheoryData<string> FormatEnds => ["not begun", "made", "not formatted", "other saves", "no card"];

    [Theory]
    [MemberData(nameof(FormatEnds))]
    public async Task AFormatCutShortIsJudgedByTheCardAsItIsNow(string end)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var read = await ReadAsync(bay);
        bay.HangUpOn = (BayWire.CommandCardFormat, bay.Commands.Count(command => command == BayWire.CommandCardFormat) + 1);
        bay.HangUpAfterDoing = end == "made";
        var backup = Path.Combine(_root, "Memory card 1 · 2026-11-27 14.05.ps2");
        File.WriteAllBytes(backup, [1]);
        await Assert.ThrowsAsync<LoadoutBayException>(() => Real(bay, read).FormatAsync(backup, None));
        Heal(bay);
        switch (end)
        {
            case "not formatted":
                card.Kind = BayCardKind.Ps2Unformatted;
                break;
            case "other saves":
                card.WithSave(Save(Save3, "Loadout test 3", ("icon.sys", 964)));
                break;
            case "no card":
                card.TakenOut = true;
                break;
        }

        var found = await FindAsync(bay);

        if (end is "not formatted" or "other saves")
        {
            Assert.Equal(
                new CardNews(
                    CardNewsKind.Warn,
                    "Memory card 1 may not be formatted whole",
                    "The card was taken out, the PS2 went off or the connection was lost while Loadout was formatting it. Its backup is under WHOLE-CARD BACKUPS: format the card again, then Copy to… puts saves back."),
                Assert.Single(found).News);
        }
        else
        {
            Assert.Empty(found);
        }

        Assert.Equal(end == "no card" ? 1 : 0, Jobs().OpenForConsole(Key(bay)).Count);
    }

    [Fact]
    public async Task ACardThatCantBeReadForItsCheckGivesAnErrorAndKeepsTheRecord()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }], BayWire.CommandPathSetInfo, 1);
        bay.PathListStatus = path => path == "mc0:/" + Kh2 ? BayWire.StatusIo : 0;

        var news = Assert.Single(await FindAsync(bay)).News!;

        Assert.Equal((CardNewsKind.Error, "Loadout couldn't check memory card 1"), (news.Kind, news.Headline));
        Assert.StartsWith("A change to it didn't finish, and Loadout couldn't check it. ", news.Detail, StringComparison.Ordinal);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task AMemoryCardInTheOtherSlotIsPutRightByItsOwnSlot()
    {
        var card2 = new FakeCard().WithSave(Other);
        using var bay = CardBay(new FakeCard(), card2);
        var read = await ReadAsync(bay, 1);
        bay.HangUpOn = (BayWire.CommandPathWrite, bay.Commands.Count(command => command == BayWire.CommandPathWrite) + 2);
        await Assert.ThrowsAsync<LoadoutBayException>(
            () => Real(bay, read, 1).ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }], null, None));
        Heal(bay);

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal("A save on memory card 2 may not be whole", finding.Question!.Title);
        Assert.Equal(new CardNews(CardNewsKind.Ok, "The incomplete KINGDOM HEARTS II is deleted from memory card 2", string.Empty), await CardPutRight.ResolveAsync(finding, true, Connect(bay), Jobs(), Backups(), None));
        Assert.Equal([Save2], card2.Names(string.Empty));
    }

    // ---- More cuts ----

    [Fact]
    public async Task AFileThereIsntCopiedToThisPcWhileTheBackupCantGoBack()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        var there = new byte[1_000];
        bay.PathFiles[CardFile] = there;
        var job = Assert.Single(Jobs().OpenForConsole(Key(bay)));
        SaveBackupsTests.Flip(job.BackupFile!);

        // Two Connects: the record stuck, as its backup changed since.
        foreach (var _ in Enumerable.Range(0, 2))
        {
            var news = Assert.Single(await FindAsync(bay)).News!;
            Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II may not be whole"), (news.Kind, news.Headline));
        }

        Assert.Equal(there, bay.PathFiles[CardFile]);
        Assert.Equal(job.BackupFile, Assert.Single(Backups().WholeCards()).File);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public async Task TheOldImageHasItsPiecesCountedToo(int runs)
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.BeforeTheDelete);
        bay.FileRuns[(BayFolder.Vmc, CardName + ".bin")] = runs;

        var found = await FindAsync(bay);

        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        if (runs < BayWire.VmcMaxRuns)
        {
            Assert.Empty(found);
            Assert.Empty(Backups().WholeCards());
        }
        else
        {
            // Nothing was put back: the card is as it was before the change.
            Assert.Equal(
                new CardNews(
                    CardNewsKind.Error,
                    "OPL's card for Kingdom Hearts II can't be used by OPL",
                    "The PS2 went off or the connection was lost while Loadout was changing it. The card is as it was before the change, but in too many pieces for OPL: the PS2's hard disk has no single free stretch big enough for it. Its backup from 27 Nov 2026, 14:05, is under WHOLE-CARD BACKUPS."),
                Assert.Single(found).News);
            var kept = Assert.Single(Backups().WholeCards());
            Assert.Equal(WholeCardReason.CutChange, kept.Reason);
            Assert.Equal(McImage.WithEcc(Old), File.ReadAllBytes(kept.File));
        }
    }

    [Fact]
    public async Task AReplaceCutWhoseBackupNoLongerReadsDoesntPromiseIt()
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }],
            BayWire.CommandPathMkdir,
            1);
        SaveBackupsTests.Flip(replaced.File);

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "KINGDOM HEARTS II isn't on memory card 1",
                "The card was taken out, the PS2 went off or the connection was lost while Loadout was replacing it, so it is no longer on the card."),
            finding.News);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    public static TheoryData<bool, bool> RemnantAnswers => new() { { false, false }, { false, true }, { true, false }, { true, true } };

    [Theory]
    [MemberData(nameof(RemnantAnswers))]
    public async Task ARemnantThatIsntTheBackedUpSavesIsBackedUpBeforeItsDeleted(bool differs, bool finish)
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(save, Slot(bay), Title);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);
        card.Remove(Kh2 + "/data.bin");
        var finding = Assert.Single(await FindAsync(bay));

        // Another icon.sys of the same size, not the backed-up save's, once the answer has looked at the card again (found so
        // at the Connect, the save is left as it is).
        Action<uint, string>? change = null;
        if (differs)
        {
            ChangeTheRestAsTheAnswerReadsIt(bay, card);
            change = bay.BeforePathRequest;
        }

        int? backupsAtDelete = null;
        bay.BeforePathRequest = (command, path) =>
        {
            change?.Invoke(command, path);
            if (command == BayWire.CommandPathDelete && path == "mc0:/" + Kh2)
            {
                backupsAtDelete ??= Backups().Of(Kh2, Slot(bay)).Count;
            }
        };

        await CardPutRight.ResolveAsync(finding, finish, Connect(bay), Jobs(), Backups(), None);

        Assert.Equal(differs ? 2 : 1, backupsAtDelete);
        Assert.Equal(differs ? 2 : 1, Backups().Of(Kh2, Slot(bay)).Count);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ARemnantThatCantBeBackedUpIsntDeleted()
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(save, Slot(bay), Title);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);
        card.Remove(Kh2 + "/data.bin");
        var finding = Assert.Single(await FindAsync(bay));
        ChangeTheRestAsTheAnswerReadsIt(bay, card);
        var store = Store();
        var noFolder = new SaveBackups(store, new CardJobs(store, Data), () => "PS2 Saves", _ => null, new StillClock(SaveBackupsTests.NextMorning));
        var from = bay.PathRequests.Count;

        await Assert.ThrowsAsync<SaveBackupException>(() => CardPutRight.ResolveAsync(finding, true, Connect(bay), Jobs(), noFolder, None));

        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command == BayWire.CommandPathDelete);
        Assert.Equal(["icon.sys"], card.Names(Kh2));
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task AReplaceCutBeforeItsDeleteClosesEvenWhenTheReplacedSavesBackupDoesntRead()
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }],
            BayWire.CommandPathDelete,
            1);
        SaveBackupsTests.Flip(replaced.File);

        Assert.Empty(await FindAsync(bay));

        Assert.Equal(before.ContentHash, OnCard(card, Kh2).ContentHash);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ACancelBetweenRecordsKeepsTheNewsOfThoseDone()
    {
        using var bay = OplBay(Old);
        const string Second = "SLUS_200.62_0";
        bay.PathFiles[VmcFolder + "/" + Second + ".bin"] = Old;
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete, Second);
        using var cancel = new CancellationTokenSource();
        bay.BeforeCommand = command =>
        {
            // Cancelled during the first card's put-back, which goes on to its end.
            if (command == BayWire.CommandPathCommit)
            {
                cancel.Cancel();
            }
        };
        using var client = await TestConnections.ConnectAsync(bay);
        var info = await client.GetConsoleInfoAsync();

        var ex = await Assert.ThrowsAsync<CardPutRightCancelledException>(() => CardPutRight.FindAsync(client, info, Jobs(), Backups(), cancel.Token));

        var finding = Assert.Single(ex.Found);
        Assert.Equal((CardName, "OPL's card for Kingdom Hearts II is back as it was"), (finding.Job.CardName, finding.News!.Headline));
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(Second, Assert.Single(Jobs().OpenForConsole(Key(bay))).CardName);
    }

    [Fact]
    public async Task ALoadoutBayTooOldForTheMemoryCardsLeavesTheirRecordsWaiting()
    {
        var card = new FakeCard().WithSave(Other);
        using (var bay = CardBay(card))
        {
            var read = await ReadAsync(bay);
            bay.HangUpOn = (BayWire.CommandCardFormat, 1);
            await Assert.ThrowsAsync<LoadoutBayException>(() => Real(bay, read).FormatAsync(Path.Combine(_root, "Memory card 1 · 2026-11-27 14.05.ps2"), None));
        }

        // The same PS2 with a Loadout Bay before CARD_INFO and the "all names" flag.
        using var old = new FakeLoadoutBay { KnowsCards = false, PathListStatus = _ => BayWire.StatusInvalid };
        old.Cards[0] = card;
        Assert.True(Ps2CardReader.TooOld(new BayHello(BayWire.ProtocolVersion, old.Version, false)));

        Assert.Empty(await FindAsync(old));

        Assert.DoesNotContain(old.PathRequests, request => request.Command == BayWire.CommandPathList);
        Assert.Single(Jobs().OpenForConsole(Key(old)));
    }

    [Fact]
    public async Task AFailureOneRecordThrowsDoesntStopTheNext()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        bay.PathFolders.UnionWith(["hdd0:+OPL", VmcFolder]);
        bay.PathFiles[CardFile] = Old;
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }], BayWire.CommandPathSetInfo, 1);
        await CutOplWriteAsync(bay, OplCut.AfterTheDelete);
        bay.PathListStatus = path => path == "mc0:/" + Kh2 ? BayWire.StatusIo : 0;

        var found = await FindAsync(bay);

        Assert.Equal(2, found.Count);
        Assert.Equal((CardNewsKind.Error, "Loadout couldn't check memory card 1"), (found[0].News!.Kind, found[0].News!.Headline));
        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II is back as it was", BackAsItWas), found[1].News);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(CardJobKind.WriteRealCard, Assert.Single(Jobs().OpenForConsole(Key(bay))).Kind);
    }

    [Fact]
    public async Task AFormatWhoseCardDoesntListWaits()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var read = await ReadAsync(bay);
        bay.HangUpOn = (BayWire.CommandCardFormat, bay.Commands.Count(command => command == BayWire.CommandCardFormat) + 1);
        await Assert.ThrowsAsync<LoadoutBayException>(() => Real(bay, read).FormatAsync(Path.Combine(_root, "Memory card 1 · 2026-11-27 14.05.ps2"), None));
        Heal(bay);
        bay.PathListStatus = path => path == "mc0:/" ? BayWire.StatusIo : 0;

        // A top folder that doesn't list may hold saves, and can't be proven the card formatted.
        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task DeleteItAndRestoreTheOneBeforeWithAnEmptyFolderLeftDeletesThenWrites()
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        bay.HangUpAfterDoing = true;
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }],
            BayWire.CommandPathMkdir,
            1);
        Assert.Empty(card.Names(Kh2));
        var finding = Assert.Single(await FindAsync(bay));

        var news = await CardPutRight.ResolveAsync(finding, true, Connect(bay), Jobs(), Backups(), None);

        Assert.Equal("The incomplete KINGDOM HEARTS II is deleted from memory card 1 and the one before is restored", news!.Headline);
        Assert.Equal(before.ContentHash, OnCard(card, Kh2).ContentHash);
        Assert.Single(Backups().Of(Kh2, Slot(bay)));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    // ---- More cuts ----

    [Fact]
    public async Task TwoRecordsOfOneSaveThatBothAskGiveTheOlderQuestion()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        var written = Assert.Single(await FindAsync(bay));

        // "Delete it", cut at the delete itself; then the PS2 went off with the folder partly deleted.
        CutAtNext(bay, BayWire.CommandPathDelete);
        await Assert.ThrowsAsync<LoadoutBayException>(() => CardPutRight.ResolveAsync(written, true, Connect(bay), Jobs(), Backups(), None));
        Heal(bay);
        card.Remove(Kh2 + "/data.bin");
        Assert.Equal(2, Jobs().OpenForConsole(Key(bay)).Count);

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal(written.Job.Id, finding.Job.Id);
        Assert.Equal("A save on memory card 1 may not be whole", finding.Question!.Title);
        Assert.Equal(written.Job.Id, Assert.Single(Jobs().OpenForConsole(Key(bay))).Id);
        Assert.NotEmpty(Backups().Of(Kh2, Slot(bay)));
    }

    [Fact]
    public async Task ADeleteItCutBeforeItsDeleteBeganAsksAgain()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        var written = Assert.Single(await FindAsync(bay));
        CutAtNext(bay, BayWire.CommandPathDelete);
        await Assert.ThrowsAsync<LoadoutBayException>(() => CardPutRight.ResolveAsync(written, true, Connect(bay), Jobs(), Backups(), None));
        Heal(bay);
        Assert.Equal(["data.bin"], card.Names(Kh2));

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal(written.Job.Id, finding.Job.Id);
        AssertQuestion(finding.Question, "A save on memory card 1 may not be whole", HalfWrittenBody + " " + StayCard, "_Delete it", "_Keep it");
        Assert.Equal(written.Job.Id, Assert.Single(Jobs().OpenForConsole(Key(bay))).Id);
    }

    [Fact]
    public async Task AFinishDeletingItCutBeforeItsDeleteBeganAsksAgain()
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(save, Slot(bay), Title);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);
        card.Remove(Kh2 + "/data.bin");
        var deleted = Assert.Single(await FindAsync(bay));
        CutAtNext(bay, BayWire.CommandPathDelete);
        await Assert.ThrowsAsync<LoadoutBayException>(() => CardPutRight.ResolveAsync(deleted, true, Connect(bay), Jobs(), Backups(), None));
        Heal(bay);
        Assert.Equal(["icon.sys"], card.Names(Kh2));

        var finding = Assert.Single(await FindAsync(bay));

        // The answer's own record found nothing deleted, as its backup holds it, and closed.
        Assert.Equal(deleted.Job.Id, finding.Job.Id);
        Assert.Equal("A save on memory card 1 was only partly deleted", finding.Question!.Title);
        Assert.Equal(deleted.Job.Id, Assert.Single(Jobs().OpenForConsole(Key(bay))).Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARestoreTheOneBeforeCutAfterItsDeleteSaysTheSaveFromBeforeIsntOnTheCard(bool deleteReplyLost)
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);

        // An empty folder left, so "Delete it and restore the one before" deletes, then writes.
        bay.HangUpAfterDoing = true;
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }],
            BayWire.CommandPathMkdir,
            1);
        var asked = Assert.Single(await FindAsync(bay));
        if (deleteReplyLost)
        {
            CutAtNext(bay, BayWire.CommandPathDelete);
            bay.HangUpAfterDoing = true;
        }
        else
        {
            // The restore's write, cut before its folder is made.
            CutAtNext(bay, BayWire.CommandPathMkdir);
        }

        await Assert.ThrowsAsync<LoadoutBayException>(() => CardPutRight.ResolveAsync(asked, true, Connect(bay), Jobs(), Backups(), None));
        Heal(bay);
        Assert.DoesNotContain(Kh2, card.Names(string.Empty));

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal(asked.Job.Id, finding.Job.Id);
        Assert.Equal(ReplaceCutOctober, finding.News);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ARestoreTheOneBeforeCutInsideItsReplaceNamesTheSaveFromBeforeOnce()
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }]);
        var asked = Assert.Single(await FindAsync(bay));

        // The rest backed up, then one replace, cut between its delete and its write.
        CutAtNext(bay, BayWire.CommandPathMkdir);
        await Assert.ThrowsAsync<LoadoutBayException>(() => CardPutRight.ResolveAsync(asked, true, Connect(bay), Jobs(), Backups(), None));
        Heal(bay);
        Assert.DoesNotContain(Kh2, card.Names(string.Empty));
        Assert.Equal(2, Jobs().OpenForConsole(Key(bay)).Count);

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal(asked.Job.Id, finding.Job.Id);
        Assert.Equal(ReplaceCutOctober, finding.News);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(2, Backups().Of(Kh2, Slot(bay)).Count);
    }

    // A replace's rest whose one file the card gives none of, listed at its whole size:
    // a file closed after its last byte isn't the one under way, so nothing is asked and the
    // record waits; one without that mark, as ROM 1.x's driver leaves every file, is asked of with Keep the default.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReplacesRestThatDoesntReadIsNeverDeletedByDefault(bool closed)
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }]);
        Assert.Equal(["data.bin"], card.Names(Kh2));
        card.Find(DataBin)!.Mode = closed ? Closed : FakeCard.FileMode;
        bay.FailReads("mc0:/" + DataBin, 0);

        var found = await FindAsync(bay);

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        if (closed)
        {
            Assert.Empty(found);
        }
        else
        {
            AssertQuestion(
                Assert.Single(found).Question,
                "A save on memory card 1 may not be whole",
                HalfWrittenBody + " The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02. " + StayCard,
                "_Delete it and restore the one before",
                "_Keep it");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APartlyDeletedRestThatStopsReadingIsntSettled(bool finish)
    {
        // A rest that no longer reads when the answer looks at the card again can't be proven the cut's own:
        // the answer is refused, nothing deleted or written, and the record stays.
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var finding = await PartlyDeletedAsync(bay, card, save);
        bay.FailReads("mc0:/" + Kh2 + "/icon.sys", 100);
        var from = bay.PathRequests.Count;

        var refused = await Assert.ThrowsAsync<CardChangedException>(() => CardPutRight.ResolveAsync(finding, finish, Connect(bay), Jobs(), Backups(), None));

        Assert.Equal(CardTexts.ChangedSinceAsked(0), refused.Message);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        Assert.Equal(["icon.sys"], card.Names(Kh2));
        Assert.Single(Backups().Of(Kh2, Slot(bay)));
        Assert.Equal(finding.Job.Id, Assert.Single(Jobs().OpenForConsole(Key(bay))).Id);
    }

    // ---- The cut copy's question ----

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task ACutCopyWhoseSaveIsWholeElsewhereSaysSoFirstAndMakesDeleteTheDefault(bool onOtherCard, bool backedUp)
    {
        // A copy from memory card 2 (the save still there), or a move, which backs the save up at its source before it writes
        // (the save still there, or the card taken out since): deleting the copy cut short loses nothing.
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card, onOtherCard ? new FakeCard().WithSave(save) : null);
        if (backedUp)
        {
            Backups().BackUp(save, Slot(bay, 1), Title);
        }

        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }]);

        var finding = Assert.Single(await FindAsync(bay));

        var safe = onOtherCard ? "KINGDOM HEARTS II is still on memory card 2" : "KINGDOM HEARTS II is backed up on this PC";
        var question = finding.Question!;
        Assert.Equal(
            (
                "A save on memory card 1 may not be whole",
                safe + ", so deleting this copy loses nothing. Copy it again afterwards. The card was taken out, the PS2 went off or the connection was lost while Loadout was copying it to memory card 1, so the copy there may be incomplete. " + StayCard,
                CardQuestionKind.Warn,
                false,
                false,
                "_Delete it",
                "_Keep it"),
            (question.Title, question.Body, question.Kind, question.Destructive, question.CancelIsDefault, question.Confirm, question.Cancel));

        // What the cut left is known to be incomplete, whatever the answer.
        Assert.True(Backups().IsIncomplete(OnCard(card, Kh2)));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "The incomplete KINGDOM HEARTS II is deleted from memory card 1", string.Empty), await CardPutRight.ResolveAsync(finding, true, Connect(bay), Jobs(), Backups(), None));
        Assert.Equal([Save2], card.Names(string.Empty));
    }

    [Fact]
    public async Task ACutCopyWithNoOtherWholeCopyKeepsKeepTheDefault()
    {
        // Memory card 2 holds another save in the folder, and no backup holds this one: Keep stays the default.
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card, new FakeCard().WithSave(SaveBackupsTests.Kh2Save(7)));
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);

        var question = Assert.Single(await FindAsync(bay)).Question!;

        Assert.Equal((HalfWrittenBody + " " + StayCard, true, true), (question.Body, question.Destructive, question.CancelIsDefault));
        Assert.True(Backups().IsIncomplete(OnCard(card, Kh2)));
    }

    [Fact]
    public async Task TheSecondCutOverAKeptIncompleteSaveNeverOffersItBack()
    {
        // The first cut's question answered Keep: the part stays on the card, known to be incomplete.
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        Assert.Null(await CardPutRight.ResolveAsync(Assert.Single(await FindAsync(bay)), false, Connect(bay), Jobs(), Backups(), None));
        var kept = OnCard(card, Kh2);

        // Copied again over it, its backup made first as for any replace, and cut again.
        var replaced = Backups().BackUp(kept, Slot(bay), Title);
        Assert.True(Assert.Single(Backups().Of(Kh2, Slot(bay))).Incomplete);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }]);

        var finding = Assert.Single(await FindAsync(bay));

        AssertQuestion(
            finding.Question,
            "A save on memory card 1 may not be whole",
            HalfWrittenBody + " The save it replaced may be incomplete too, as an earlier copy didn't finish, so Loadout doesn't put it back. " + StayCard,
            "_Delete it",
            "_Keep it");
        var from = bay.PathRequests.Count;

        var news = await CardPutRight.ResolveAsync(finding, true, Connect(bay), Jobs(), Backups(), None);

        Assert.Equal(new CardNews(CardNewsKind.Ok, "The incomplete KINGDOM HEARTS II is deleted from memory card 1", string.Empty), news);
        Assert.Equal([Save2], card.Names(string.Empty));
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command == BayWire.CommandPathWrite);
        Assert.All(Backups().Of(Kh2, Slot(bay)), backup => Assert.True(backup.Incomplete));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHalfDeletedSaveKnownIncompleteIsNeverRestored(bool finish)
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        Backups().MarkIncomplete(save);

        var finding = await PartlyDeletedAsync(bay, card, save);

        AssertQuestion(
            finding.Question,
            "A save on memory card 1 was only partly deleted",
            "The card was taken out, the PS2 went off or the connection was lost while Loadout was deleting KINGDOM HEARTS II from memory card 1. Its backup on this PC may be incomplete, as a copy that didn't finish left it, so Loadout doesn't put it back. " + StayCard,
            "_Finish deleting it",
            "_Leave it as it is");
        var from = bay.PathRequests.Count;

        var news = await CardPutRight.ResolveAsync(finding, finish, Connect(bay), Jobs(), Backups(), None);

        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command == BayWire.CommandPathWrite);
        Assert.Equal(finish ? [Save2] : [Save2, Kh2], card.Names(string.Empty));
        Assert.Equal(finish ? CardTexts.HalfDeletedFinished(Title, 0) : null, news);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task WhatDeleteItBacksUpOfAPartIsMarkedIncomplete()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);

        await CardPutRight.ResolveAsync(Assert.Single(await FindAsync(bay)), true, Connect(bay), Jobs(), Backups(), None);

        var backup = Assert.Single(Backups().Of(Kh2, Slot(bay)));
        Assert.Equal((true, false), (backup.Incomplete, backup.IsFirst));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APartThatDoesntReadIsntAskedOfNorNoted(bool partlyDeleted)
    {
        // Nothing of a part can be proven the cut's own remnant unless every file of it reads: one the card
        // gives only a part of, a file its driver closed after its last byte, leaves it untold, nothing noted as incomplete, and
        // the record waits for the next Connect, which asks once the card reads it (a dirty contact).
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        string part;
        if (partlyDeleted)
        {
            var save = SaveBackupsTests.Kh2Save();
            card.WithSave(save);
            var backup = Backups().BackUp(save, Slot(bay), Title);
            await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);
            card.Remove(Kh2 + "/data.bin");
            part = Kh2 + "/icon.sys";
        }
        else
        {
            await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
            part = DataBin;
        }

        card.Find(part)!.Mode = Closed;
        bay.FailReads("mc0:/" + part, 100, times: 2);

        Assert.Empty(await FindAsync(bay));

        Assert.Equal(0, Notes());
        Assert.Single(Jobs().OpenForConsole(Key(bay)));

        Assert.NotNull(Assert.Single(await FindAsync(bay)).Question);
        Assert.True(Backups().IsIncomplete(OnCard(card, Kh2)));
    }

    [Fact]
    public async Task ACutReplaceWhoseSaveIsStillOnTheOtherCardMakesDeleteAndRestoreTheDefault()
    {
        // A copy over an older version cut short while memory card 2 still holds the save:
        // deleting the copy and restoring the one before loses nothing, so that is the default.
        var before = SaveBackupsTests.Kh2Save(1, October);
        var save = SaveBackupsTests.Kh2Save(2);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card, new FakeCard().WithSave(save));
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(save) { Title = Title }]);

        var finding = Assert.Single(await FindAsync(bay));

        var question = finding.Question!;
        Assert.Equal(
            (
                "A save on memory card 1 may not be whole",
                "KINGDOM HEARTS II is still on memory card 2, so deleting this copy loses nothing. Copy it again afterwards. The card was taken out, the PS2 went off or the connection was lost while Loadout was copying it to memory card 1, so the copy there may be incomplete. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02. "
                    + StayCard,
                CardQuestionKind.Warn,
                false,
                false,
                "_Delete it and restore the one before",
                "_Keep it"),
            (question.Title, question.Body, question.Kind, question.Destructive, question.CancelIsDefault, question.Confirm, question.Cancel));

        var news = await CardPutRight.ResolveAsync(finding, confirmed: true, Connect(bay), Jobs(), Backups(), None);

        Assert.Equal(new CardNews(CardNewsKind.Ok, "The incomplete KINGDOM HEARTS II is deleted from memory card 1 and the one before is restored", string.Empty), news);
        Assert.Equal(before.ContentHash, OnCard(card, Kh2).ContentHash);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task APartlyDeletedRestIsKnownIncompleteOnceItsQuestionIsFound()
    {
        // What a cut delete left of a save is noted as incomplete as soon as its question is
        // found, before any answer, so the same Connect's automatic backup keeps it apart; the whole save isn't.
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);

        var finding = await PartlyDeletedAsync(bay, card, save);

        Assert.NotNull(finding.Question);
        Assert.True(Backups().IsIncomplete(OnCard(card, Kh2)));
        Assert.False(Backups().IsIncomplete(save));
    }

    // ---- The put-right proves the card and the remnant ----

    // Restore… of version B over A, cut after its first file; before the next Connect the
    // game saves its own whole version C there. C is no remnant of Loadout's: it is left, never noted as incomplete.
    [Fact]
    public async Task AWholeSaveTheGameMadeAfterACutRestoreIsLeftAsItIs()
    {
        var a = SaveBackupsTests.Kh2Save(1, October);
        var b = SaveBackupsTests.Kh2Save(2, October.AddDays(1));
        var card = new FakeCard().WithSave(Other).WithSave(a);
        using var bay = CardBay(card);
        Backups().BackUp(b, Slot(bay), Title);
        var replaced = Backups().BackUp(a, Slot(bay), Title);
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(b) { Title = Title, Restores = true }]);
        var c = SaveBackupsTests.Kh2Save(3, October.AddDays(5));
        GameSaves(card, c);
        var from = bay.PathRequests.Count;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Null(finding.Question);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "KINGDOM HEARTS II on memory card 1 was changed since",
                "The card was taken out, the PS2 went off or the connection was lost while Loadout was restoring it to memory card 1, and the save there was changed after that, so Loadout left it as it is. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back."),
            finding.News);
        AssertLeftAlone(bay, card, c, from);
    }

    // A copy to memory card 1 cut after its first file; another card goes in, with the same
    // other folder at the same time and its own whole KH2. Its save is left, never noted as incomplete.
    [Fact]
    public async Task AnotherCardsOwnSaveIsLeftAsItIs()
    {
        var b = SaveBackupsTests.Kh2Save(2, October.AddDays(1));
        using var bay = CardBay(new FakeCard().WithSave(Other), new FakeCard().WithSave(b));
        await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }]);
        var z = SaveBackupsTests.Kh2Save(9, October.AddDays(30));
        var cardC = new FakeCard().WithSave(Other).WithSave(z);
        bay.Cards[0] = cardC;
        Backups().BackUp(z, Slot(bay), Title);
        var from = bay.PathRequests.Count;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Null(finding.Question);
        Assert.Equal(ChangedSinceCopy, finding.News);
        AssertLeftAlone(bay, cardC, z, from);
        Assert.False(Assert.Single(Backups().Versions(Kh2, Slot(bay))).Incomplete);
    }

    [Fact]
    public async Task AFullSetOfFilesThatIsntTheSaveIsLeftAsItIs()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);

        // Every name at its size, but not the bytes written.
        card.Put(Kh2 + "/data.bin", new byte[3_000], DateTime.UtcNow);
        var there = OnCard(card, Kh2);
        var from = bay.PathRequests.Count;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Null(finding.Question);
        Assert.Equal(ChangedSinceCopy, finding.News);
        AssertLeftAlone(bay, card, there, from);
    }

    // The power cut's own end: the file under way left short is the write's remnant, and asks; two short files, or one at
    // the write's size with other bytes, are not.
    [Theory]
    [InlineData("one short", true)]
    [InlineData("two short", false)]
    [InlineData("one at its size", false)]
    public async Task OnlyOneFileUnderWayLeftShortIsTheWritesOwn(string left, bool asks)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }]);
        var iconSys = save.Files.Single(file => file.Name == "icon.sys").Data;
        var data = save.Files.Single(file => file.Name == "data.bin").Data;
        switch (left)
        {
            case "one short":
                card.Put(Kh2 + "/icon.sys", iconSys[..Cut], DateTime.UtcNow);
                break;
            case "two short":
                card.Put(Kh2 + "/icon.sys", iconSys[..Cut], DateTime.UtcNow);
                card.Put(Kh2 + "/data.bin", data[..Cut], DateTime.UtcNow);
                break;
            default:
                var other = (byte[])iconSys.Clone();
                other[^1] ^= 0xFF;
                card.Put(Kh2 + "/icon.sys", other, DateTime.UtcNow);
                break;
        }

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal(asks, finding.Question is not null);
        Assert.Equal(asks ? null : ChangedSinceCopy, finding.News);
        Assert.Equal(asks, Backups().IsIncomplete(OnCard(card, Kh2)));
    }

    // The same folders on another card, at other times, don't prove it the card written to: the record waits. The remnant
    // there, byte for byte the write's own part, is noted as incomplete all the same.
    [Fact]
    public async Task AnotherCardWithTheSameFoldersAtOtherTimesWaits()
    {
        var cardA = new FakeCard().WithSave(Other);
        using var bay = CardBay(cardA);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        var cardC = new FakeCard().WithSave(Other with { Modified = Other.Modified.AddDays(1) }).WithSave(OnCard(cardA, Kh2));
        bay.Cards[0] = cardC;

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.True(Backups().IsIncomplete(OnCard(cardC, Kh2)));
    }

    // A record meeting another card without the save's folder waits: it says nothing of a save it can't see.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordMeetingAnotherCardWithoutTheFolderWaits(bool delete)
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        using var bay = CardBay(new FakeCard().WithSave(Other).WithSave(before));
        var backup = Backups().BackUp(before, Slot(bay), Title);
        if (delete)
        {
            await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);
        }
        else
        {
            await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }]);
        }

        bay.Cards[0] = new FakeCard().WithSave(Other with { Modified = Other.Modified.AddDays(1) });

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    // A record kept before the card's times and the files' hashes (only development builds made one) can't prove its card
    // or the remnant: it waits. What its bytes prove the change's own (the write's file by its hash, a part of the deleted
    // save by its backup) is noted as incomplete meanwhile; without hashes a write's isn't.
    // The record's files are in the order a write writes them, icon.sys last, as RealCard keeps them.
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task ARecordWithoutTheCardsTimesOrTheFilesHashesWaits(bool delete, bool times, bool hashes)
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithFolder(Kh2).WithFile(Kh2 + "/data.bin", save.Files.Single(file => file.Name == "data.bin").Data);
        using var bay = CardBay(card);
        var backup = delete ? Backups().BackUp(save, Slot(bay), Title).File : null;
        Jobs().Open(
            new CardJobRecord(
                0,
                delete ? CardJobKind.DeleteRealCard : CardJobKind.WriteRealCard,
                Slot(bay),
                string.Empty,
                Kh2,
                Title,
                false,
                null,
                delete ? null : save.ContentHash,
                backup,
                [.. save.Files.OrderBy(file => file.Name == "icon.sys").Select(file => (file.Name, (long)file.Data.Length))],
                [Save2, Kh2],
                DateTimeOffset.UtcNow)
            {
                CardTimes = times ? [(Save2, Other.Modified)] : null,
                FileHashes = hashes ? [.. save.Files.Select(file => (file.Name, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(file.Data))))] : null,
            },
            null,
            null);

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(delete || hashes, Backups().IsIncomplete(OnCard(card, Kh2)));
    }

    // A part of a deleted save with a file of other bytes, at its size or shorter but not its start, was changed after the
    // cut: left as it is, its backup named.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APartlyDeletedSaveWithAFileOfOtherBytesIsLeftAsItIs(bool shorter)
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(save, Slot(bay), Title);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);
        card.Remove(Kh2 + "/data.bin");
        var other = (byte[])card.File(Kh2 + "/icon.sys")!.Clone();
        other[shorter ? 0 : ^1] ^= 0xFF;
        card.Put(Kh2 + "/icon.sys", shorter ? other[..100] : other, DateTime.UtcNow);
        var there = OnCard(card, Kh2);
        var from = bay.PathRequests.Count;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Null(finding.Question);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "KINGDOM HEARTS II on memory card 1 was changed since",
                "The card was taken out, the PS2 went off or the connection was lost while Loadout was deleting it from memory card 1, and the save there was changed after that, so Loadout left it as it is. The save Loadout was deleting is backed up on this PC, saved 27 Nov 2026, 14:05."),
            finding.News);
        AssertLeftAlone(bay, card, there, from);
    }

    // An answer's own write of the save, cut with its file under way short, is still Loadout's remnant to the older record:
    // "Restore it" asks again, as does "Delete it and restore the one before".
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAnswersWriteCutWithItsFileUnderWayShortAsksAgain(bool halfDeleted)
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(before, Slot(bay), Title);
        if (halfDeleted)
        {
            await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);
            card.Remove(Kh2 + "/data.bin");
        }
        else
        {
            await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }]);
        }

        var asked = Assert.Single(await FindAsync(bay));

        // The answer writes the save from before; the connection goes at its icon.sys, which is left short.
        bay.HangUpOn = (BayWire.CommandPathWrite, bay.Commands.Count(seen => seen == BayWire.CommandPathWrite) + 2);
        await Assert.ThrowsAsync<LoadoutBayException>(() => CardPutRight.ResolveAsync(asked, !halfDeleted, Connect(bay), Jobs(), Backups(), None));
        Heal(bay);
        card.Put(Kh2 + "/icon.sys", before.Files.Single(file => file.Name == "icon.sys").Data[..100], DateTime.UtcNow);

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal(asked.Job.Id, finding.Job.Id);
        Assert.NotNull(finding.Question);
    }

    // Triage 19: "Restore it" over a rest that reads otherwise than its backup keeps that rest's own backup, and its replace
    // names the save being restored, so a cut inside it names that one.
    [Fact]
    public async Task RestoreItsReplaceNamesTheSaveBeingRestoredAndKeepsADifferingRestsBackup()
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var finding = await PartlyDeletedAsync(bay, card, save);
        var own = Assert.Single(Backups().Of(Kh2, Slot(bay))).File;

        ChangeTheRestAsTheAnswerReadsIt(bay, card);
        CutAtNext(bay, BayWire.CommandPathMkdir);

        await Assert.ThrowsAsync<LoadoutBayException>(() => CardPutRight.ResolveAsync(finding, false, Connect(bay), Jobs(), Backups(), None));

        Heal(bay);
        var replace = Assert.Single(Jobs().OpenForConsole(Key(bay)), job => job.Id != finding.Job.Id);
        Assert.Equal(Path.GetFullPath(own), Path.GetFullPath(replace.BackupFile!));
        Assert.Equal(2, Backups().Of(Kh2, Slot(bay)).Count);
    }

    // A format's Warn promises its backup only when the record names one whose file is there; a card that
    // held no save got none, and a backup deleted since is gone.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFormatCutShortWithNoBackupThereDoesntPromiseOne(bool hadSaves)
    {
        var card = new FakeCard();
        if (hadSaves)
        {
            card.WithSave(Other);
        }

        using var bay = CardBay(card);
        var read = await ReadAsync(bay);
        bay.HangUpOn = (BayWire.CommandCardFormat, bay.Commands.Count(command => command == BayWire.CommandCardFormat) + 1);
        await Assert.ThrowsAsync<LoadoutBayException>(() => Real(bay, read).FormatAsync(hadSaves ? Path.Combine(_root, "Memory card 1 · 2026-11-27 14.05.ps2") : null, None));
        Heal(bay);
        card.Kind = BayCardKind.Ps2Unformatted;

        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "Memory card 1 may not be formatted whole", "The card was taken out, the PS2 went off or the connection was lost while Loadout was formatting it. Format the card again."),
            Assert.Single(await FindAsync(bay)).News);
    }

    // Another card with other folders, at other times, doesn't get a format's Warn: the record waits.
    [Fact]
    public async Task AFormatsRecordMeetingAnotherCardWaits()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var read = await ReadAsync(bay);
        bay.HangUpOn = (BayWire.CommandCardFormat, bay.Commands.Count(command => command == BayWire.CommandCardFormat) + 1);
        await Assert.ThrowsAsync<LoadoutBayException>(() => Real(bay, read).FormatAsync(Path.Combine(_root, "Memory card 1 · 2026-11-27 14.05.ps2"), None));
        Heal(bay);
        bay.Cards[0] = new FakeCard().WithSave(Other with { Modified = Other.Modified.AddDays(1) }).WithSave(Save(Save3, "Loadout test 3", ("icon.sys", 964)));

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    // ---- A record that waits notes its own remnant (CR1); the remnant by the write's order (CR2) ----

    // CR1: a record that waits, its card not proven (one with no other save, or whose other save was played since), still notes
    // what the cut left as incomplete when its bytes are the write's own, so the automatic backup keeps it apart: the newest five
    // versions and the oldest stay, and the torn copy is never the save's newest whole version.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecordThatWaitsStillNotesItsOwnRemnantSoNoVersionIsLost(bool otherSavePlayed)
    {
        var card = otherSavePlayed ? new FakeCard().WithSave(Other) : new FakeCard();
        using var bay = CardBay(card);
        var versions = Enumerable.Range(10, 6).Select(seed => SaveBackupsTests.Kh2Save(seed, October.AddDays(seed))).ToList();
        foreach (var version in versions)
        {
            Backups().BackUp(version, Slot(bay), Title);
        }

        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save(2, October.AddDays(40))) { Title = Title }]);
        var remnant = OnCard(card, Kh2);
        Assert.Equal(["data.bin"], remnant.Files.Select(file => file.Name));
        if (otherSavePlayed)
        {
            card.Children(string.Empty).Single(entry => entry.Path == Save2).Modified += TimeSpan.FromDays(3);
        }

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.True(Backups().IsIncomplete(remnant));
        Backups().BackUpUnlessKept(remnant, Slot(bay), Title);
        var kept = Backups().Versions(Kh2, Slot(bay));
        Assert.Equal(versions.Select(version => version.ContentHash).Order(), kept.Where(version => !version.Incomplete).Select(version => version.ContentHash).Order());
        Assert.True(Assert.Single(kept, version => version.ContentHash == remnant.ContentHash).Incomplete);
    }

    // CR1's other side: a record that waits notes nothing its bytes don't prove the write's own: the game's save there, the
    // game's shorter save with the same icon, a shorter data file beside the write's icon.sys (files after the one under way
    // aren't what a cut leaves), the whole save, or a file the card doesn't read, which brings no Error either: the record
    // only waits.
    [Theory]
    [InlineData("the game's save")]
    [InlineData("the game's shorter save with the same icon")]
    [InlineData("a shorter data file beside the write's icon.sys")]
    [InlineData("the whole save")]
    [InlineData("a file that doesn't read")]
    public async Task ARecordThatWaitsNotesNothingItsBytesDontProve(string there)
    {
        var card = new FakeCard();
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }], BayWire.CommandPathSetInfo, 1);
        var mine = new byte[2_000];
        new Random(5).NextBytes(mine);
        switch (there)
        {
            case "the game's save":
                GameSaves(card, SaveBackupsTests.Kh2Save(7));
                break;
            case "the game's shorter save with the same icon":
                card.Put(Kh2 + "/data.bin", mine, DateTime.UtcNow);
                break;
            case "a shorter data file beside the write's icon.sys":
                card.Put(Kh2 + "/data.bin", SaveBackupsTests.Kh2Save(2).Files.Single(file => file.Name == "data.bin").Data[..Cut], DateTime.UtcNow);
                break;
            case "a file that doesn't read":
                card.Remove(Kh2 + "/icon.sys");
                card.Find(DataBin)!.Mode = Closed;
                bay.FailReads("mc0:/" + DataBin, 100);
                break;
        }

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(0, Notes());
    }

    // CR1 for a replace and a delete: a part of the save it replaced or deleted, one file whole at least, byte for byte as its
    // backup holds it, is noted too while the record waits; that whole save there, nothing deleted, isn't, nor the start of one
    // of its files alone, as nothing of that save is there whole.
    [Theory]
    [InlineData(false, "the whole save")]
    [InlineData(false, "a part")]
    [InlineData(false, "a shorter file alone")]
    [InlineData(true, "the whole save")]
    [InlineData(true, "a part")]
    [InlineData(true, "a shorter file alone")]
    public async Task ARecordThatWaitsNotesAPartOfTheSaveItReplacedOrDeleted(bool delete, string there)
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(before, Slot(bay), Title);
        CardOp[] ops = delete
            ? [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }]
            : [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }];
        await CutRealWriteAsync(bay, ops, BayWire.CommandPathDelete, 1);
        if (there != "the whole save")
        {
            card.Remove(Kh2 + "/data.bin");
        }

        if (there == "a shorter file alone")
        {
            card.Put(Kh2 + "/icon.sys", before.Files.Single(file => file.Name == "icon.sys").Data[..100], DateTime.UtcNow);
        }

        card.Children(string.Empty).Single(entry => entry.Path == Save2).Modified += TimeSpan.FromDays(3);

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(there == "a part", Backups().IsIncomplete(OnCard(card, Kh2)));
    }

    // ---- A cut inside the first file on a card that can't be proven (CR3); no read once noted ----

    // CR3: a cut inside the save's first file, on a card nothing proves (no other save there, or the other one played since),
    // leaves that file alone and short, its first chunk there: noted as incomplete by its bytes,
    // so the automatic backup keeps it apart, and the newest five versions and the oldest stay.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACutInsideTheFirstFileOnACardThatCantBeProvenIsNotedSoNoVersionIsLost(bool otherSavePlayed)
    {
        var card = otherSavePlayed ? new FakeCard().WithSave(Other) : new FakeCard();
        using var bay = CardBay(card, new FakeCard());
        var versions = Enumerable.Range(10, 6).Select(seed => SaveBackupsTests.Kh2Save(seed, October.AddDays(seed))).ToList();
        foreach (var version in versions)
        {
            Backups().BackUp(version, Slot(bay), Title);
        }

        // KH2 B with a 150,000-byte data.bin copied to memory card 1; the PS2 goes off inside data.bin, its first chunk there.
        var b = Save(Kh2, Title, ("data.bin", 150_000), ("icon.sys", 964));
        await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }], BayWire.CommandPathWrite, 1);
        card.Put(Kh2 + "/data.bin", b.Files[0].Data[..BayWire.PathFirstChunkMaxBytes], DateTime.UtcNow);
        var torn = OnCard(card, Kh2);
        if (otherSavePlayed)
        {
            card.Children(string.Empty).Single(entry => entry.Path == Save2).Modified += TimeSpan.FromDays(3);
        }

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.True(Backups().IsIncomplete(torn));
        Backups().BackUpUnlessKept(torn, Slot(bay), Title);
        var kept = Backups().Versions(Kh2, Slot(bay));
        Assert.Equal(versions.Select(version => version.ContentHash).Order(), kept.Where(version => !version.Incomplete).Select(version => version.ContentHash).Order());
        Assert.True(Assert.Single(kept, version => version.ContentHash == torn.ContentHash).Incomplete);
    }

    // CR3's bounds, on a card nothing proves: a folder is noted when its files are the write's first ones in its order, each by
    // its bytes, the last one there possibly as a cut leaves it. The game's own shorter first file alone isn't,
    // nor a file missing before one there or a short one before others; a file that proves nothing by its bytes
    // (empty, or one the card gives less of than it lists) is noted only where the icon.sys the write had is missing, as no save
    // the PS2 loads is.
    [Theory]
    [InlineData("the first file alone, cut", true)]
    [InlineData("the first file alone, empty", true)]
    [InlineData("the game's shorter first file alone", false)]
    [InlineData("the first file whole, the second cut", true)]
    [InlineData("the second file alone, cut", false)]
    [InlineData("the first file cut beside the others and the icon.sys", false)]
    [InlineData("a save of an icon.sys alone, cut inside it", true)]
    [InlineData("a save without an icon.sys, cut inside its first file", true)]
    [InlineData("a save without an icon.sys, its first file empty", false)]
    [InlineData("the first file alone, reading short", true)]
    [InlineData("a save of an icon.sys alone, reading short", false)]
    [InlineData("a save without an icon.sys, its first file reading short", false)]
    public async Task AFolderIsNotedOnlyAsTheWritesFirstFiles(string there, bool noted)
    {
        var card = new FakeCard();
        using var bay = CardBay(card);
        var save = there switch
        {
            "a save of an icon.sys alone, cut inside it" or "a save of an icon.sys alone, reading short" => Save(Kh2, Title, ("icon.sys", 964)),
            _ when there.StartsWith("a save without an icon.sys", StringComparison.Ordinal) => Save(Kh2, Title, ("data.bin", 3_000), ("sys.dat", 700)),
            _ => ThreeFiles,
        };
        var (command, request) = there switch
        {
            "the first file whole, the second cut" => (BayWire.CommandPathWrite, 2),
            "the second file alone, cut" => (BayWire.CommandPathWrite, 3),
            "the first file cut beside the others and the icon.sys" => (BayWire.CommandPathSetInfo, 1),
            _ => (BayWire.CommandPathWrite, 1),
        };
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], command, request);
        var mine = new byte[2_000];
        new Random(5).NextBytes(mine);
        switch (there)
        {
            case "the game's shorter first file alone":
                card.Put(Kh2 + "/data.bin", mine, DateTime.UtcNow);
                break;
            case "the first file whole, the second cut":
                card.Put(Kh2 + "/extra.bin", save.Files[1].Data[..Cut], DateTime.UtcNow);
                break;
            case "the second file alone, cut":
                card.Remove(Kh2 + "/data.bin");
                card.Put(Kh2 + "/extra.bin", save.Files[1].Data[..Cut], DateTime.UtcNow);
                break;
            case "the first file alone, empty":
            case "a save without an icon.sys, its first file empty":
                card.Put(Kh2 + "/data.bin", [], DateTime.UtcNow);
                break;
            case "the first file alone, reading short":
            case "a save of an icon.sys alone, reading short":
            case "a save without an icon.sys, its first file reading short":
                card.PutUnreadable(Kh2 + "/" + save.Files[0].Name, Cut, save.Files[0].Data[..24], DateTime.UtcNow);
                break;
            default:
                card.Put(Kh2 + "/" + save.Files[0].Name, save.Files[0].Data[..Cut], DateTime.UtcNow);
                break;
        }

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(noted, Backups().IsIncomplete(OnCard(card, Kh2)));
    }

    // A record that waits and noted its folder doesn't read that folder again at the next Connect while it lists the same,
    // names, sizes and times; once it lists otherwise, each of them alone, it is read again. A folder it didn't note is read at
    // each Connect.
    [Theory]
    [InlineData(true, "time")]
    [InlineData(true, "size")]
    [InlineData(true, "name")]
    [InlineData(false, "time")]
    public async Task ARecordThatWaitsReadsANotedFolderAgainOnlyOnceItListsOtherwise(bool noted, string changed)
    {
        var card = new FakeCard();
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }]);
        if (!noted)
        {
            GameSaves(card, SaveBackupsTests.Kh2Save(7));
        }

        Assert.Empty(await FindAsync(bay));
        Assert.Equal(noted, Backups().IsIncomplete(OnCard(card, Kh2)));

        var from = bay.PathRequests.Count;
        Assert.Empty(await FindAsync(bay));
        Assert.Equal(noted, !bay.PathRequests.Skip(from).Any(request => request.Command == BayWire.CommandPathRead));

        var data = card.Children(Kh2).Single(entry => entry.Path == Kh2 + "/data.bin");
        switch (changed)
        {
            case "time":
                data.Modified += TimeSpan.FromMinutes(1);
                break;
            case "size":
                data.Data = [.. data.Data, 0];
                break;
            default:
                data.Path = Kh2 + "/data.bak";
                break;
        }

        from = bay.PathRequests.Count;
        Assert.Empty(await FindAsync(bay));
        Assert.Contains(bay.PathRequests.Skip(from), request => request.Command == BayWire.CommandPathRead);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    // The folder's listing is kept only once the note itself was: a note that can't be written is tried again at the next
    // Connect, so the torn copy never stays unnoted.
    [Fact]
    public async Task ANoteThatCantBeKeptIsTriedAgainAtTheNextConnect()
    {
        var card = new FakeCard();
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }]);
        Sql("CREATE TRIGGER no_notes BEFORE INSERT ON incomplete_saves BEGIN SELECT RAISE(ABORT, 'disk I/O error'); END;");

        Assert.Empty(await FindAsync(bay));
        Assert.False(Backups().IsIncomplete(OnCard(card, Kh2)));
        Assert.Null(Assert.Single(Jobs().OpenForConsole(Key(bay))).NotedListing);

        Sql("DROP TRIGGER no_notes;");
        Assert.Empty(await FindAsync(bay));
        Assert.True(Backups().IsIncomplete(OnCard(card, Kh2)));
        Assert.NotNull(Assert.Single(Jobs().OpenForConsole(Key(bay))).NotedListing);
    }

    // ---- A shorter file is the write's only as a cut leaves it ----

    // I2: a copy cut after its data file, before its icon.sys; the game loads that data file and saves in place, shorter and
    // without writing an icon.sys. Nothing proves that file the write's: on the card written to it is left as it is, and on a
    // card that can't be proven it isn't noted as incomplete either, so its backups are offered as any other's.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGameSavingInPlaceIntoAFolderWithoutItsIconSysIsLeftAsItIs(bool proven)
    {
        var card = proven ? new FakeCard().WithSave(Other) : new FakeCard();
        using var bay = CardBay(card, new FakeCard());
        var b = SaveBackupsTests.Kh2Save(2, October.AddDays(1));
        Backups().BackUp(b, Slot(bay, 1), Title);
        await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }]);
        Assert.Equal(["data.bin"], card.Names(Kh2));
        var mine = new byte[2_000];
        new Random(9).NextBytes(mine);
        card.Put(Kh2 + "/data.bin", mine, DateTime.UtcNow);
        var game = OnCard(card, Kh2);
        var from = bay.PathRequests.Count;

        var found = await FindAsync(bay);

        if (proven)
        {
            Assert.Equal((ChangedSinceCopy, (CardQuestion?)null), (Assert.Single(found).News, found[0].Question));
            AssertLeftAlone(bay, card, game, from);
        }
        else
        {
            Assert.Empty(found);
            Assert.Single(Jobs().OpenForConsole(Key(bay)));
            Assert.False(Backups().IsIncomplete(game));
        }
    }

    // A file shorter than the write's is the one under way only at a size a cut leaves it at, its bytes the write's so far; or
    // when the card gives less of it than it lists, listed at such a size or at the write's own, without the mark of a file closed
    // after its last byte (below). Any other is left as it is, and noted on no card.
    [Theory]
    [InlineData("a cut's size", 0, 0, false, true)]
    [InlineData("a cut's size", 56, 56, false, true)]
    [InlineData("a cut's size", 16_440, 16_440, false, true)]
    [InlineData("the first chunk's end", 65_024, 65_024, false, true)]
    [InlineData("a cut's size", 65_080, 65_080, false, true)]
    [InlineData("the second chunk's end", 130_560, 130_560, false, true)]
    [InlineData("a cut's size, its last byte another", 56, 56, true, false)]
    [InlineData("a cut's size, its last byte another", 65_024, 65_024, true, false)]
    [InlineData("a size no cut leaves", 1_000, 1_000, false, false)]
    [InlineData("a size no cut leaves", 65_400, 65_400, false, false)]
    [InlineData("a size no cut leaves", 65_536, 65_536, false, false)]
    [InlineData("a size no cut leaves", 149_999, 149_999, false, false)]
    [InlineData("listed at a cut's size, reading less", 16_440, 24, false, true)]
    [InlineData("listed at a cut's size, reading nothing", 65_024, 0, false, true)]
    [InlineData("listed at its own size, reading less", 150_000, 24, false, true)]
    [InlineData("listed at a size no cut leaves, reading less", 20_000, 24, false, false)]
    [InlineData("listed past its own size, reading less", 150_001, 24, false, false)]
    public async Task AFileLeftShortIsTheWritesOnlyAsACutLeavesIt(string how, int listed, int reads, bool otherByte, bool own)
    {
        var b = Save(Kh2, Title, ("data.bin", 150_000), ("icon.sys", 964));
        var there = b.Files[0].Data[..reads];
        if (otherByte)
        {
            there[^1] ^= 0xFF;
        }

        foreach (var proven in new[] { true, false })
        {
            var card = proven ? new FakeCard().WithSave(Other) : new FakeCard();
            using var bay = CardBay(card);
            await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }], BayWire.CommandPathWrite, 1);
            if (listed == reads)
            {
                card.Put(Kh2 + "/data.bin", there, DateTime.UtcNow);
            }
            else
            {
                card.PutUnreadable(Kh2 + "/data.bin", listed, there, DateTime.UtcNow);
            }

            Sql("DELETE FROM incomplete_saves;");

            var found = await FindAsync(bay);

            Assert.True(own == Backups().IsIncomplete(OnCard(card, Kh2)), $"{how}, proven {proven}: noted {!own}");
            if (proven)
            {
                Assert.Equal(own, Assert.Single(found).Question is not null);
                Assert.Equal(own ? null : ChangedSinceCopy, found[0].News);
            }
            else
            {
                Assert.Empty(found);
            }

            foreach (var job in Jobs().OpenForConsole(Key(bay)))
            {
                Jobs().Close(job);
            }
        }
    }

    // A record kept before the cuts (a development build's) can't tell a shorter file from a game's: it waits on the card
    // written to, with nothing said, asked or noted, until it is left; what its files' hashes prove, it still asks of. On a card
    // that can't be proven it notes just as little, and what the hashes prove all the same.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task ARecordWithoutItsFilesCutsWaitsOnAShorterFile(bool shorter, bool proven)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(ThreeFiles) { Title = Title }]);
        if (shorter)
        {
            card.Put(Kh2 + "/extra.bin", ThreeFiles.Files[1].Data[..Cut], DateTime.UtcNow);
        }

        Sql("UPDATE card_jobs SET file_cuts = NULL;");
        if (!proven)
        {
            card.Children(string.Empty).Single(entry => entry.Path == Save2).Modified += TimeSpan.FromDays(3);
        }

        var found = await FindAsync(bay);

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(!shorter, Backups().IsIncomplete(OnCard(card, Kh2)));
        Assert.Equal(shorter ? 0 : 1, Notes());
        if (shorter || !proven)
        {
            Assert.Empty(found);
        }
        else
        {
            Assert.NotNull(Assert.Single(found).Question);
        }
    }

    // The record of a save's write keeps the sizes a cut may leave each of its files at, each with the SHA-256 of so much of it.
    [Fact]
    public async Task AWritesRecordKeepsItsFilesCuts()
    {
        using var bay = CardBay(new FakeCard().WithSave(Other));
        var b = Save(Kh2, Title, ("data.bin", 70_000), ("empty.dat", 0), ("icon.sys", 964));

        await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }], BayWire.CommandPathWrite, 1);

        Assert.Equal(
            b.Files.SelectMany(file => BayWire.CardFileCuts(file.Data.Length).Select(cut =>
                (file.Name, (long)cut, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(file.Data.AsSpan(0, cut)))))),
            Assert.Single(Jobs().OpenForConsole(Key(bay))).FileCuts!);
    }

    // A Loadout Bay from before 0.12.0-dev.235 cuts a file elsewhere (its first piece was 24 bytes
    // in dev.234), so a write through one keeps no cuts: what it leaves short waits, and isn't told "changed since" and kept as
    // the save's newest version.
    [Theory]
    [InlineData("0.12.0-dev.234", false)]
    [InlineData("0.12.0-dev.235", true)]
    public async Task AWriteThroughAnOlderLoadoutBayKeepsNoCuts(string version, bool keeps)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = new FakeLoadoutBay(version: version);
        bay.Cards[0] = card;
        var b = Save(Kh2, Title, ("data.bin", 70_000), ("icon.sys", 964));
        await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }], BayWire.CommandPathWrite, 1);
        card.Put(DataBin, b.Files[0].Data[..24], DateTime.UtcNow);

        var job = Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(keeps, job.FileCuts is not null);
        Assert.Equal(2, job.FileHashes!.Count);

        var found = await FindAsync(bay);
        Assert.Equal(keeps ? 1 : 0, found.Count);
        Assert.Equal(keeps ? 0 : 1, Jobs().OpenForConsole(Key(bay)).Count);
        Assert.Equal(0, Notes());
    }

    // ---- The card taken out under a change ----

    // A job whose card was taken out says so, and the next Connect's question and news then name that alone, not the PS2 or the
    // connection (the console test of 0.12.0-dev.236): the record keeps it.
    [Theory]
    [InlineData("a copy, inside a file", "while Loadout was copying KINGDOM HEARTS II to memory card 1, so the save there may be incomplete. Keep it only if you'll check it in the PS2's browser. " + StayCard)]
    [InlineData("a copy, the game saving there since", "while Loadout was copying it to memory card 1, and the save there was changed after that, so Loadout left it as it is.")]
    [InlineData("a copy, whole but for its times", "just after Loadout wrote it. The save is whole.")]
    [InlineData("a replace, before its write", "while Loadout was replacing it, so it is no longer on the card. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back.")]
    [InlineData("a delete, a file gone", "while Loadout was deleting KINGDOM HEARTS II from memory card 1. Its backup on this PC is whole. " + StayCard)]
    [InlineData("a delete, the game saving there since", "while Loadout was deleting it from memory card 1, and the save there was changed after that, so Loadout left it as it is. The save Loadout was deleting is backed up on this PC, saved 12 Oct 2026, 19:02.")]
    [InlineData("a format", "while Loadout was formatting it. Format the card again.")]
    [InlineData("a format, as it was read back", "while Loadout was formatting it. Format the card again.")]
    [InlineData("a format, other saves there since", "while Loadout was formatting it. Format the card again.")]
    public async Task ACardTakenOutUnderAChangeIsWhatTheNextConnectNames(string change, string rest)
    {
        var before = ThreeFiles with { Created = October, Modified = October };
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var copy = change.StartsWith("a copy", StringComparison.Ordinal);
        if (!copy)
        {
            card.WithSave(before);
        }

        var delete = new DeleteSave(Kh2) { Title = Title, BackupFile = copy ? null : Backups().BackUp(before, Slot(bay), Title).File };
        var write = new WriteSave(ThreeFiles) { Title = Title };
        var (command, request) = change switch
        {
            "a copy, whole but for its times" => (BayWire.CommandPathSetInfo, 1),
            _ when copy => (BayWire.CommandPathWrite, 2),
            "a replace, before its write" => (BayWire.CommandPathMkdir, 1),
            "a format, as it was read back" => (BayWire.CommandPathList, 2),
            _ when change.StartsWith("a format", StringComparison.Ordinal) => (BayWire.CommandCardFormat, 1),
            _ => (BayWire.CommandPathDelete, 1),
        };
        var real = Real(bay, await ReadAsync(bay));
        var seen = 0;
        bay.BeforeCommand = sent => card.TakenOut |= sent == command && ++seen == request;

        await Assert.ThrowsAsync<CardTakenOutException>(() =>
            change.StartsWith("a format", StringComparison.Ordinal) ? real.FormatAsync(Path.Combine(_root, "none.ps2"), None)
            : real.ApplyAsync(copy ? [write] : change.StartsWith("a delete", StringComparison.Ordinal) ? [delete] : [delete, write], null, None));
        bay.BeforeCommand = null;
        bay.StatusAfterDoing = null;
        card.TakenOut = false;
        switch (change)
        {
            case "a copy, inside a file":
                card.Put(Kh2 + "/extra.bin", ThreeFiles.Files[1].Data[..Cut], DateTime.UtcNow);
                break;
            case "a copy, the game saving there since" or "a delete, the game saving there since":
                GameSaves(card, SaveBackupsTests.Kh2Save(7));
                break;
            case "a delete, a file gone":
                card.Remove(DataBin);
                break;
            case "a format" or "a format, as it was read back":
                card.Kind = BayCardKind.Ps2Unformatted;
                break;
            case "a format, other saves there since":
                card.WithSave(Save(Save3, "Loadout test 3", ("icon.sys", 964)));
                break;
        }

        Assert.Equal(CardJobEnd.TakenOut, Assert.Single(Jobs().OpenForConsole(Key(bay))).Ended);

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal("The card was taken out " + rest, finding.Question?.Body ?? finding.News!.Detail);
    }

    // ---- A card with a read fault ----

    // I1: a copy cut after its data file, before its icon.sys; the game saves over that data file in place, at its usual size or
    // another, and the card then gives only a part of it. fileXio hides the failure, so it looks like a file the cut left with
    // its size on the card before its bytes. A file the driver closed after its last byte (0x0080) is never that one: the record
    // waits, nothing asked or noted. One without that mark (ROM 1.x's driver leaves none) may be either: asked of with Keep the
    // default and no word that deleting it loses nothing, though the copy is whole on the other card and backed up on this PC.
    // Once the card reads it, it is the game's, and left as it is.
    [Theory]
    [InlineData(3_000, 3_000, 0, true)]
    [InlineData(3_000, 3_000, 0, false)]
    [InlineData(150_000, 150_000, 16_436, true)]
    [InlineData(150_000, 150_000, 16_436, false)]
    [InlineData(150_000, 65_024, 16_436, true)]
    [InlineData(150_000, 65_024, 16_436, false)]
    [InlineData(150_000, 20_000, 16_436, true)]
    [InlineData(150_000, 20_000, 16_436, false)]
    public async Task AGamesWholeFileTheCardDoesntReadIsNeverTakenForTheCopysOwn(int copied, int game, int reads, bool closed)
    {
        foreach (var proven in new[] { true, false })
        {
            var b = Save(Kh2, Title, ("data.bin", copied), ("icon.sys", 964));
            var card = proven ? new FakeCard().WithSave(Other) : new FakeCard();
            using var bay = CardBay(card, new FakeCard().WithSave(b));
            Backups().BackUp(b, Slot(bay, 1), Title);
            await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }]);
            var mine = new byte[game];
            new Random(9).NextBytes(mine);
            card.Put(DataBin, mine, DateTime.UtcNow);
            card.Find(DataBin)!.Mode = closed ? Closed : FakeCard.FileMode;
            var there = OnCard(card, Kh2);
            bay.FailReads("mc0:/" + DataBin, reads, times: 2);
            Sql("DELETE FROM incomplete_saves;");
            var from = bay.PathRequests.Count;

            var found = await FindAsync(bay);

            // A size no cut leaves is no part of the copy, however far it reads.
            var cutsSize = game == copied || BayWire.CardFileCuts(copied).Contains(game);
            if (proven && cutsSize && !closed)
            {
                AssertQuestion(Assert.Single(found).Question, "A save on memory card 1 may not be whole", HalfWrittenBody + " " + StayCard, "_Delete it", "_Keep it");
            }
            else if (proven && !cutsSize)
            {
                Assert.Equal(ChangedSinceCopy, Assert.Single(found).News);
            }
            else
            {
                Assert.Empty(found);
            }

            Assert.Equal(cutsSize && !closed ? 1 : 0, Notes());
            Assert.False(Backups().IsIncomplete(there));
            Assert.Equal(proven && !cutsSize ? 0 : 1, Jobs().OpenForConsole(Key(bay)).Count);

            // The contact cleaned, or the card put in again.
            if (proven && cutsSize)
            {
                Assert.Equal(ChangedSinceCopy, Assert.Single(await FindAsync(bay)).News);
            }

            Assert.Equal(there.ContentHash, OnCard(card, Kh2).ContentHash);
            Assert.False(Backups().IsIncomplete(there));
            Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite or BayWire.CommandPathSetInfo);
            foreach (var job in Jobs().OpenForConsole(Key(bay)))
            {
                Jobs().Close(job);
            }
        }
    }

    // The mark alone tells nothing of a file that reads whole: Loadout Bay closes a file after each chunk of it, so a cut between
    // two chunks leaves the write's own with it, proven by its bytes.
    [Fact]
    public async Task AFileCutBetweenTwoChunksIsTheCopysOwnThoughItWasClosed()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var b = Save(Kh2, Title, ("data.bin", 150_000), ("icon.sys", 964));
        await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }], BayWire.CommandPathWrite, 1);
        card.Put(DataBin, b.Files[0].Data[..BayWire.PathFirstChunkMaxBytes], DateTime.UtcNow);
        card.Find(DataBin)!.Mode = Closed;

        Assert.NotNull(Assert.Single(await FindAsync(bay)).Question);
        Assert.True(Backups().IsIncomplete(OnCard(card, Kh2)));
    }

    // The part of a cut copy that the card doesn't read to its end, deleted at the user's word: the bytes that did read are kept
    // apart as incomplete first, never as a version of the save, and nothing offers them back.
    [Fact]
    public async Task APartThatReadsShortIsKeptApartBeforeItIsDeleted()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var b = Save(Kh2, Title, ("data.bin", 150_000), ("icon.sys", 964));
        await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }], BayWire.CommandPathWrite, 1);
        card.PutUnreadable(DataBin, 16_440, b.Files[0].Data[..52], DateTime.UtcNow);

        var finding = Assert.Single(await FindAsync(bay));
        Assert.True(finding.Question!.CancelIsDefault);
        var news = await CardPutRight.ResolveAsync(finding, true, Connect(bay), Jobs(), Backups(), None);

        Assert.Equal(new CardNews(CardNewsKind.Ok, "The incomplete KINGDOM HEARTS II is deleted from memory card 1", string.Empty), news);
        Assert.Equal([Save2], card.Names(string.Empty));
        var kept = Assert.Single(Backups().Of(Kh2, Slot(bay)));
        Assert.Equal((true, 52L), (kept.Incomplete, kept.Bytes));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    // A file before the last one that the card doesn't read to its end can't be told either: the copy cut there, the copy whole
    // but for its times, or the game's whole save. The record waits, and once the card reads it goes by what is there.
    [Theory]
    [InlineData("the copy's part")]
    [InlineData("the whole copy")]
    [InlineData("the game's save")]
    public async Task AnEarlierFileTheCardDoesntReadLeavesTheRecordWaiting(string there)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(
            bay, [new WriteSave(ThreeFiles) { Title = Title }], there == "the copy's part" ? BayWire.CommandPathWrite : BayWire.CommandPathSetInfo, there == "the copy's part" ? 3 : 1);
        if (there == "the game's save")
        {
            var mine = new byte[3_000];
            new Random(9).NextBytes(mine);
            card.Put(DataBin, mine, DateTime.UtcNow);
        }

        bay.FailReads("mc0:/" + DataBin, 1_000, times: 2);

        Assert.Empty(await FindAsync(bay));
        Assert.Equal(0, Notes());
        Assert.Single(Jobs().OpenForConsole(Key(bay)));

        var finding = Assert.Single(await FindAsync(bay));
        switch (there)
        {
            case "the copy's part":
                Assert.NotNull(finding.Question);
                break;
            case "the whole copy":
                Assert.Equal("KINGDOM HEARTS II is on memory card 1 after all", finding.News!.Headline);
                break;
            default:
                Assert.Equal(ChangedSinceCopy, finding.News);
                break;
        }
    }

    // Another file there that isn't the copy's still tells the save changed, whatever the card doesn't read beside it.
    [Fact]
    public async Task AFileThatDiffersTellsAChangedSaveThoughAnotherDoesntRead()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(ThreeFiles) { Title = Title }], BayWire.CommandPathSetInfo, 1);
        var icon = (byte[])ThreeFiles.Files[2].Data.Clone();
        icon[300] ^= 0x55;
        card.Put(Kh2 + "/icon.sys", icon, DateTime.UtcNow);
        bay.FailReads("mc0:/" + DataBin, 1_000);

        Assert.Equal(ChangedSinceCopy, Assert.Single(await FindAsync(bay)).News);
        Assert.Equal(0, Notes());
    }

    // The same for a delete's and a replace's old save: the game saved over a file the cut left, at its usual size, and the card
    // doesn't read it. None of its bytes tells it from the deleted save's, so it is never asked of as that save's rest ("Finish
    // deleting it", "Restore it"), nor noted: the record waits. The old save whole there, nothing of it gone, closes a delete.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task ARestTheCardDoesntReadIsntAskedOfAsTheSaveDeleted(bool delete, bool allThere)
    {
        var card = new FakeCard().WithSave(Other).WithSave(ThreeFiles);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(ThreeFiles, Slot(bay), Title);
        CardOp[] ops = delete
            ? [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }]
            : [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }];
        await CutRealWriteAsync(bay, ops, BayWire.CommandPathDelete, 1);
        if (!allThere)
        {
            card.Remove(Kh2 + "/extra.bin");
            var mine = new byte[3_000];
            new Random(9).NextBytes(mine);
            card.Put(DataBin, mine, DateTime.UtcNow);
        }

        var there = OnCard(card, Kh2);
        var from = bay.PathRequests.Count;
        bay.FailReads("mc0:/" + DataBin, 0, times: 2);

        Assert.Empty(await FindAsync(bay));

        Assert.Equal(0, Notes());
        Assert.Equal(delete && allThere ? 0 : 1, Jobs().OpenForConsole(Key(bay)).Count);

        // Read whole at the next Connect: the old save untouched closes it with no news, the game's is left as it is.
        var found = await FindAsync(bay);
        Assert.Equal(allThere ? [] : ["KINGDOM HEARTS II on memory card 1 was changed since"], found.Select(finding => finding.News!.Headline));
        AssertLeftAlone(bay, card, there, from);
    }

    // A contact dirty enough fails each file of the save: nothing there is told from anything then, so the record waits, whatever
    // the change was; "was changed since" would close it, and leave the cut copy to be kept as the save's newest version.
    [Theory]
    [InlineData("copy")]
    [InlineData("replace")]
    [InlineData("delete")]
    public async Task ASaveNoFileOfWhichReadsLeavesTheRecordWaiting(string change)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        CardOp[] ops = [new WriteSave(ThreeFiles) { Title = Title }];
        if (change != "copy")
        {
            card.WithSave(ThreeFiles);
            var delete = new DeleteSave(Kh2) { Title = Title, BackupFile = Backups().BackUp(ThreeFiles, Slot(bay), Title).File };
            ops = change == "delete" ? [delete] : [delete, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }];
        }

        await CutRealWriteAsync(bay, ops, change == "copy" ? BayWire.CommandPathWrite : BayWire.CommandPathDelete, change == "copy" ? 3 : 1);
        card.Remove(Kh2 + "/icon.sys");
        Assert.Equal(["data.bin", "extra.bin"], card.Names(Kh2));
        bay.FailReads("mc0:/" + DataBin, 0, times: 2);
        bay.FailReads("mc0:/" + Kh2 + "/extra.bin", 0, times: 2);

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(0, Notes());
        Assert.NotNull(Assert.Single(await FindAsync(bay)).Question);
        Assert.True(Backups().IsIncomplete(OnCard(card, Kh2)));
    }

    // A file the save had empty, with the game's bytes in it since, none of which the card gives: no bytes read are the empty
    // file's hash, but it lists larger than that file ever was, so the save was changed since, or never whole as written.
    [Theory]
    [InlineData("copy", false)]
    [InlineData("copy", true)]
    [InlineData("delete", false)]
    [InlineData("delete", true)]
    public async Task AnEmptyFileTheGameWroteToIsNotTheSavesOwnThoughNoneOfItReads(string change, bool allThere)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var b = Save(Kh2, Title, ("data.bin", 3_000), ("empty.dat", 0), ("icon.sys", 964));
        if (change == "copy")
        {
            await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }], BayWire.CommandPathSetInfo, 1);
        }
        else
        {
            card.WithSave(b);
            await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = Backups().BackUp(b, Slot(bay), Title).File }], BayWire.CommandPathDelete, 1);
        }

        if (!allThere)
        {
            card.Remove(Kh2 + "/icon.sys");
        }

        card.Put(Kh2 + "/empty.dat", new byte[500], DateTime.UtcNow);
        bay.FailReads("mc0:/" + Kh2 + "/empty.dat", 0);
        var from = bay.PathRequests.Count;

        Assert.Equal("KINGDOM HEARTS II on memory card 1 was changed since", Assert.Single(await FindAsync(bay)).News?.Headline);
        AssertLeftAlone(bay, card, OnCard(card, Kh2), from);
        Assert.Equal(0, Notes());
    }

    // A part noted by what the card gave of it isn't taken for unchanged at the next Connect, though it lists the same: read
    // whole then, its bytes are another version's, which the automatic backup must keep apart too.
    [Fact]
    public async Task APartNotedAsItReadShortIsNotedAgainOnceItReads()
    {
        var card = new FakeCard();
        using var bay = CardBay(card);
        var b = Save(Kh2, Title, ("data.bin", 150_000), ("icon.sys", 964));
        await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }], BayWire.CommandPathWrite, 1);
        card.Put(DataBin, b.Files[0].Data[..16_440], DateTime.UtcNow);
        bay.FailReads("mc0:/" + DataBin, 52, times: 2);

        Assert.Empty(await FindAsync(bay));
        Assert.Equal((1, false), (Notes(), Backups().IsIncomplete(OnCard(card, Kh2))));

        Assert.Empty(await FindAsync(bay));
        Assert.True(Backups().IsIncomplete(OnCard(card, Kh2)));
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    // OPL's card on the hard disk, saved into by OPL since the cut, which the disk then gives only a part of: a half-written card
    // never has the card's name, so it isn't one; it is never deleted for the backup, nor that part kept as the card. The record
    // waits, and the next Connect that reads it goes by what it is.
    [Fact]
    public async Task OplsCardThatReadsShortIsNeverPutBack()
    {
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, OplCut.BeforeTheReadBack);
        var since = McChange.Apply(New, [new WriteSave(SaveBackupsTests.Kh2Save(1, folder: "BASLUS-21005KH2S01"))]).Image;
        bay.PathFiles[CardFile] = since;
        bay.FailReads(CardFile, 5_000_000, times: 2);
        var from = bay.PathRequests.Count;

        var news = Assert.Single(await FindAsync(bay)).News!;

        Assert.Equal(CardTexts.OplNotChecked("OPL's card for Kingdom Hearts II", Started, "The PS2's hard disk driver reported an error."), news);
        Assert.Equal(since, bay.PathFiles[CardFile]);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        Assert.Equal(Assert.Single(Jobs().OpenForConsole(Key(bay))).Id, Assert.Single(Backups().WholeCards()).JobId);

        await AssertLeftAsync(bay, since);
    }

    // CR2: the game's own save there with the same icon.sys and a shorter data.bin of its own isn't the cut's remnant, as a cut
    // leaves the write's files whole in its order with at most the last one there short: left as it is, nothing noted.
    [Fact]
    public async Task AGamesShorterSaveWithTheSameIconIsLeftAsItIs()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var b = SaveBackupsTests.Kh2Save(2, October.AddDays(1));
        Backups().BackUp(b, Slot(bay, 1), Title);
        await CutRealWriteAsync(bay, [new WriteSave(b) { Title = Title }], BayWire.CommandPathSetInfo, 1);
        var mine = new byte[2_000];
        new Random(5).NextBytes(mine);
        card.Remove(Kh2 + "/data.bin");
        card.Put(Kh2 + "/data.bin", mine, DateTime.UtcNow);
        var game = OnCard(card, Kh2);
        var from = bay.PathRequests.Count;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Null(finding.Question);
        Assert.Equal(ChangedSinceCopy, finding.News);
        AssertLeftAlone(bay, card, game, from);
    }

    // CR2's order: a save of three files cut before or inside each of them leaves the write's first files whole and at most the
    // last one there short: each still asks, and what is there is noted as incomplete.
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task AThreeFileSaveCutBeforeOrInsideEachFileAsks(int cut, bool underWay)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(ThreeFiles) { Title = Title }], BayWire.CommandPathWrite, cut + 1);
        if (underWay)
        {
            var file = ThreeFiles.Files[cut];
            card.Put(Kh2 + "/" + file.Name, file.Data[..Cut], DateTime.UtcNow);
        }

        Assert.Equal(ThreeFiles.Files.Take(cut + (underWay ? 1 : 0)).Select(file => file.Name).Order(), card.Names(Kh2).Order());

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal("A save on memory card 1 may not be whole", finding.Question?.Title);
        Assert.True(Backups().IsIncomplete(OnCard(card, Kh2)));
    }

    // CR2's order the other way: a short file before a whole one, a file missing before one there, or icon.sys alone (written
    // last) isn't what a cut leaves: the save was changed since, and is left as it is.
    [Theory]
    [InlineData("a short file before a whole one")]
    [InlineData("a file missing before one there")]
    [InlineData("icon.sys alone")]
    public async Task FilesOutOfTheWritesOrderWereChangedSince(string left)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(ThreeFiles) { Title = Title }], BayWire.CommandPathSetInfo, 1);
        switch (left)
        {
            case "a short file before a whole one":
                card.Remove(Kh2 + "/icon.sys");
                card.Put(Kh2 + "/data.bin", ThreeFiles.Files[0].Data[..Cut], DateTime.UtcNow);
                break;
            case "a file missing before one there":
                card.Remove(Kh2 + "/icon.sys");
                card.Remove(Kh2 + "/data.bin");
                break;
            default:
                card.Remove(Kh2 + "/data.bin");
                card.Remove(Kh2 + "/extra.bin");
                break;
        }

        var there = OnCard(card, Kh2);
        var from = bay.PathRequests.Count;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Null(finding.Question);
        Assert.Equal(ChangedSinceCopy, finding.News);
        AssertLeftAlone(bay, card, there, from);
    }

    // F6: a cut replace whose backup doesn't read waits, as nothing then proves a part of the save it replaced; the new save's
    // own part is noted all the same while it waits (CR1), as its bytes prove it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplaceCutWhoseBackupDoesntReadWaits(bool newSavesPart)
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(before, Slot(bay), Title);
        CardOp[] ops = [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }];
        if (newSavesPart)
        {
            await CutRealWriteAsync(bay, ops);
        }
        else
        {
            await CutRealWriteAsync(bay, ops, BayWire.CommandPathDelete, 1);
            card.Remove(Kh2 + "/data.bin");
        }

        File.WriteAllBytes(backup.File, [1, 2, 3]);
        var from = bay.PathRequests.Count;

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(newSavesPart, Backups().IsIncomplete(OnCard(card, Kh2)));
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
    }

    // F8: a part of the save a replace or a delete was changing holds only that save's files: one with a file the save never had
    // was changed since, and is left as it is.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APartWithAFileTheSaveNeverHadWasChangedSince(bool delete)
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(before, Slot(bay), Title);
        CardOp[] ops = delete
            ? [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }]
            : [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }];
        await CutRealWriteAsync(bay, ops, BayWire.CommandPathDelete, 1);
        card.Remove(Kh2 + "/data.bin");
        card.WithFile(Kh2 + "/other.bin", [1, 2, 3]);
        var there = OnCard(card, Kh2);
        var from = bay.PathRequests.Count;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Null(finding.Question);
        Assert.Equal((CardNewsKind.Warn, "KINGDOM HEARTS II on memory card 1 was changed since"), (finding.News!.Kind, finding.News.Headline));
        AssertLeftAlone(bay, card, there, from);
    }

    // The rest's icon.sys gets other bytes of its size once the answer has looked at the card again (its second read from
    // now), so the answer reads it otherwise than its backup.
    private static void ChangeTheRestAsTheAnswerReadsIt(FakeLoadoutBay bay, FakeCard card)
    {
        var reads = 0;
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path == "mc0:/" + Kh2 + "/icon.sys" && ++reads == 2)
            {
                var other = (byte[])card.File(Kh2 + "/icon.sys")!.Clone();
                other[^1] ^= 0xFF;
                card.Put(Kh2 + "/icon.sys", other, DateTime.UtcNow);
            }
        };
    }

    // C1's Warn for a copy to memory card 1, its save there left as it is.
    private static CardNews ChangedSinceCopy => new(
        CardNewsKind.Warn,
        "KINGDOM HEARTS II on memory card 1 was changed since",
        "The card was taken out, the PS2 went off or the connection was lost while Loadout was copying it to memory card 1, and the save there was changed after that, so Loadout left it as it is.");

    // The game's own whole save written over the folder, as the PS2 makes it.
    private static void GameSaves(FakeCard card, SaveContent save)
    {
        foreach (var name in card.Names(save.Folder))
        {
            card.Remove(save.Folder + "/" + name);
        }

        foreach (var file in save.Files)
        {
            card.Put(save.Folder + "/" + file.Name, file.Data, DateTime.UtcNow);
        }
    }

    // A save left as it is: nothing deleted or written since, still on the card, never noted as incomplete, the record closed.
    private void AssertLeftAlone(FakeLoadoutBay bay, FakeCard card, SaveContent there, int from)
    {
        Assert.Equal(there.ContentHash, OnCard(card, Kh2).ContentHash);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite or BayWire.CommandPathSetInfo);
        Assert.False(Backups().IsIncomplete(there));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    // C12-18's Warn for the save from before, made on 12 Oct 2026 at 19:02.
    private static CardNews ReplaceCutOctober => new(
        CardNewsKind.Warn,
        "KINGDOM HEARTS II isn't on memory card 1",
        "The card was taken out, the PS2 went off or the connection was lost while Loadout was replacing it, so it is no longer on the card. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back.");

    // Closes the connection unanswered at the next request of command.
    private static void CutAtNext(FakeLoadoutBay bay, uint command) =>
        bay.HangUpOn = (command, bay.Commands.Count(seen => seen == command) + 1);

    // The save deleted from memory card 1 with its backup, the delete cut, then its data.bin gone: the question found.
    private async Task<CardFinding> PartlyDeletedAsync(FakeLoadoutBay bay, FakeCard card, SaveContent save)
    {
        var backup = Backups().BackUp(save, Slot(bay), Title);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);
        card.Remove(Kh2 + "/data.bin");
        return Assert.Single(await FindAsync(bay));
    }

    private static void AssertQuestion(CardQuestion? question, string title, string body, string confirm, string cancel)
    {
        Assert.NotNull(question);
        Assert.Equal(
            (title, body, CardQuestionKind.Warn, true, confirm, cancel),
            (question.Title, question.Body, question.Kind, question.CancelIsDefault, question.Confirm, question.Cancel));
    }

    private static string Key(FakeLoadoutBay bay) => BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey!;

    private static CardSource Slot(FakeLoadoutBay bay, int slot = 0) => new(
        CardSourceKind.Ps2Slot, Key(bay) + "|" + (slot + 1), "Memory card " + (slot + 1), "Memory card " + (slot + 1), "memory card " + (slot + 1));

    private static Func<CancellationToken, Task<LoadoutBayClient>> Connect(FakeLoadoutBay bay) => ct => TestConnections.ConnectAsync(bay, ct);

    // A Loadout Bay new enough for the Memory cards tab, with these cards in its slots.
    private static FakeLoadoutBay CardBay(FakeCard card1, FakeCard? card2 = null)
    {
        var bay = new FakeLoadoutBay(version: RealCard.CutsBayVersion);
        bay.Cards[0] = card1;
        bay.Cards[1] = card2;
        return bay;
    }

    // The card in a slot as the page's one read gives it, without the PS2's setup.
    private static async Task<CardRead> ReadAsync(FakeLoadoutBay bay, int slot = 0)
    {
        using var client = await TestConnections.ConnectAsync(bay);
        var info = await client.GetConsoleInfoAsync();
        return (await Ps2CardReader.ReadAsync(client, info, null, CancellationToken.None)).Cards[slot];
    }

    // A save on the fake card, as a card image's reader gives it.
    private static SaveContent OnCard(FakeCard card, string folder) => card.Contents().Folders.Single(save => save.Folder == folder);

    private SaveBackupStore Store() => new(TestDatabase.At(Path.Combine(Data, "loadout.sqlite")));

    // A change to Loadout's own records, as an older Loadout or a failing disk leaves them.
    private void Sql(string statement)
    {
        using var connection = SqliteFile.Open("Data Source=" + TestDatabase.At(Path.Combine(Data, "loadout.sqlite")) + ";Pooling=False");
        SqliteFile.Execute(connection, statement);
    }

    // How many saves' contents are noted as incomplete (each is noted as its folder lists it too, and a part that reads short with both).
    private long Notes()
    {
        using var connection = SqliteFile.Open("Data Source=" + TestDatabase.At(Path.Combine(Data, "loadout.sqlite")) + ";Pooling=False");
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM incomplete_saves WHERE content_hash NOT LIKE 'part:%' AND content_hash NOT LIKE 'listed:%';";
        return (long)command.ExecuteScalar()!;
    }

    private CardJobs Jobs() => new(Store(), Data);

    private SaveBackups Backups()
    {
        var store = Store();
        return new SaveBackups(store, new CardJobs(store, Data), () => Path.Combine(_root, "PS2 Saves"), _ => null, new StillClock(SaveBackupsTests.NextMorning));
    }

    private RealCard Real(FakeLoadoutBay bay, CardRead read, int slot = 0) => new(Connect(bay), slot, Slot(bay, slot), Jobs(), () => read);

    // The next Connect's put-right, over a connection of its own.
    private async Task<IReadOnlyList<CardFinding>> FindAsync(FakeLoadoutBay bay)
    {
        using var client = await TestConnections.ConnectAsync(bay);
        var info = await client.GetConsoleInfoAsync();
        return await CardPutRight.FindAsync(client, info, Jobs(), Backups(), None);
    }

    // OPL's card for Kingdom Hearts II written with a save added, and the connection cut there.
    private async Task CutOplWriteAsync(FakeLoadoutBay bay, OplCut cut, string cardName = CardName)
    {
        CutAt(bay, cut);
        var card = new OplHddCard(Connect(bay), VmcFolder, cardName, BayMemoryCards.SourceOf(Key(bay), cardName, "Kingdom Hearts II"), Jobs(), Backups())
        {
            Clock = new StillClock(Started),
        };
        await Assert.ThrowsAsync<LoadoutBayException>(() => card.ApplyAsync(AddKh2, null, None));
        Heal(bay);
    }

    // Memory card 1 changed by ops, the connection cut at the request-th next command (by default the second file's write).
    private async Task CutRealWriteAsync(FakeLoadoutBay bay, IReadOnlyList<CardOp> ops, uint command = BayWire.CommandPathWrite, int request = 2)
    {
        var read = await ReadAsync(bay);
        bay.HangUpOn = (command, bay.Commands.Count(seen => seen == command) + request);
        await Assert.ThrowsAsync<LoadoutBayException>(() => Real(bay, read).ApplyAsync(ops, null, None));
        Heal(bay);
    }

    // OPL's card left as it is: no write sent, its backup kept as a whole card, the record closed.
    private async Task AssertLeftAsync(FakeLoadoutBay bay, byte[] there)
    {
        var from = bay.PathRequests.Count;

        var found = await FindAsync(bay);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II was changed since", LeftAsItIs), Assert.Single(found).News);
        Assert.Equal(there, bay.PathFiles[CardFile]);
        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        var kept = Assert.Single(Backups().WholeCards());
        Assert.Equal(WholeCardReason.CutChange, kept.Reason);
        Assert.Equal(McImage.WithEcc(Old), File.ReadAllBytes(kept.File));
    }
}
