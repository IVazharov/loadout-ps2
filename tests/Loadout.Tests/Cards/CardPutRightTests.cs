using Loadout.Bay;
using Loadout.Persistence;
using Loadout.Vmc;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

public sealed class CardPutRightTests : IDisposable
{
    private const string Kh2 = SaveBackupsTests.Kh2;

    private const string Title = "KINGDOM HEARTS II";

    private const string BackAsItWas =
        "The PS2 went off or the connection was lost while Loadout was changing it, so Loadout put back its backup from 27 Nov 2026, 14:05. The change wasn't made; try it again.";

    private const string LeftAsItIs =
        "The PS2 went off or the connection was lost while Loadout was changing it, and the card on the PS2 was changed after that, so Loadout left it as it is. The backup from before the change, of 27 Nov 2026, 14:05, is under ON THIS PC.";

    private const string StayCard = "Leave the card in the PS2, and the PS2 on, until Loadout says it's done.";

    private const string HalfWrittenBody =
        "The PS2 went off or the connection was lost while Loadout was copying KINGDOM HEARTS II to memory card 1, so the save there may be incomplete. Keep it only if you'll check it in the PS2's browser.";

    private static readonly CancellationToken None = CancellationToken.None;

    // A save the game made on 12 Oct 2026 at 19:02, by this PC's clock.
    private static readonly DateTime October = new DateTime(2026, 10, 12, 19, 2, 0, DateTimeKind.Local).ToUniversalTime();

    // Another save on the card, there before and after every write.
    private static readonly SaveContent Other = Save(Save2, "Loadout test 2", ("icon.sys", 964), ("data.bin", 500));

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
        // Round 3a's Minor 4 (J2): the next Connect's put-back of OPL's card, a whole write and read again (about 2 minutes on
        // PCSX2), is told before it writes anything, so closing Loadout asks meanwhile; a card that only needs checking isn't.
        using var bay = OplBay(Old);
        await CutOplWriteAsync(bay, cut);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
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
            new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II is back as it was", BackAsItWas + " The card that was there is under ON THIS PC too."),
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
        Assert.EndsWith(". The backup is under ON THIS PC; Connect again to try once more.", news.Detail, StringComparison.Ordinal);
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
                "The PS2 went off or the connection was lost while Loadout was changing it. Loadout put back its backup from 27 Nov 2026, 14:05, but OPL won't use it in so many pieces: the PS2's hard disk has no single free stretch big enough for it. The backup is under ON THIS PC."),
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
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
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
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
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
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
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
            new CardNews(CardNewsKind.Ok, "Memory card 1 was changed after all", "The connection was lost just after Loadout changed it. The change is there."),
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
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + Path.Combine(Data, "loadout.sqlite")))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE card_jobs SET times = NULL;";
            Assert.Equal(1, command.ExecuteNonQuery());
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Assert.NotEqual(Times(save), Times(OnCard(card, Kh2)));
        Assert.Equal("Memory card 1 was changed after all", Assert.Single(await FindAsync(bay)).News!.Headline);
        Assert.Equal(Times(save), Times(OnCard(card, Kh2)));
    }

    [Fact]
    public async Task TheTimesGoOnlyToTheCardTheJobWroteTo()
    {
        // M2 of the review of fix round 10a: after the cut another card goes in, with the same folders, its own copy of the
        // save (the same bytes, saved in 2020) and its own other save. Folder names alone don't prove the card: nothing is
        // written to it, and its save keeps its times.
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);

        var at = new DateTime(2020, 1, 2, 3, 4, 0, DateTimeKind.Utc);
        SaveContent Then(SaveContent each) => each with { Created = at, Modified = at, Files = [.. each.Files.Select(file => file with { Created = at, Modified = at })] };
        var other = new FakeCard().WithSave(Then(Other)).WithSave(Then(save));
        bay.Cards[0] = other;
        var before = bay.PathRequests.Count;
        Assert.Equal("Memory card 1 was changed after all", Assert.Single(await FindAsync(bay)).News!.Headline);
        Assert.DoesNotContain(bay.PathRequests.Skip(before), request => request.Command == BayWire.CommandPathSetInfo);
        Assert.Equal(Times(Then(save)), Times(OnCard(other, Kh2)));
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

        Assert.Equal("Memory card 1 was changed after all", Assert.Single(await FindAsync(bay)).News!.Headline);
        Assert.Equal(Times(save), Times(OnCard(card, Kh2)));
    }

    [Fact]
    public async Task ACardWithNothingElseToProveItGetsNoTimes()
    {
        // M2: a card holding no other save gives nothing that proves it is the one written to: nothing is written.
        var card = new FakeCard();
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);

        var before = bay.PathRequests.Count;
        Assert.Equal("Memory card 1 was changed after all", Assert.Single(await FindAsync(bay)).News!.Headline);
        Assert.DoesNotContain(bay.PathRequests.Skip(before), request => request.Command == BayWire.CommandPathSetInfo);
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

        Assert.Equal("Memory card 1 was changed after all", Assert.Single(await FindAsync(bay)).News!.Headline);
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

    [Fact]
    public async Task AFullSetOfFilesThatIsntTheSaveStillAsks()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var save = SaveBackupsTests.Kh2Save();
        await CutRealWriteAsync(bay, [new WriteSave(save) { Title = Title }], BayWire.CommandPathSetInfo, 1);

        // Every name at its size, but not the bytes written.
        card.Put(Kh2 + "/data.bin", new byte[3_000], DateTime.UtcNow);

        var before = bay.PathRequests.Count;
        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal("A save on memory card 1 may not be whole", finding.Question!.Title);

        // R5 of the review of fix round 10a: times go only to a save found whole by its hash, never to one like it.
        Assert.DoesNotContain(bay.PathRequests.Skip(before), request => request.Command == BayWire.CommandPathSetInfo);
    }

    public static TheoryData<string> NotTheCard => ["another folder gone", "a file not written", "a file larger"];

    [Theory]
    [MemberData(nameof(NotTheCard))]
    public async Task ACardThatIsntTheOneWrittenKeepsTheRecordWaiting(string change)
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
        switch (change)
        {
            case "another folder gone":
                card.Remove(Save2);
                break;
            case "a file not written":
                card.WithFile(Kh2 + "/other.bin", [1, 2, 3]);
                break;
            default:
                card.Put(Kh2 + "/data.bin", new byte[3_001], DateTime.UtcNow);
                break;
        }

        var from = bay.PathRequests.Count;

        Assert.Empty(await FindAsync(bay));

        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command is BayWire.CommandPathDelete or BayWire.CommandPathWrite);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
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
                "The PS2 went off or the connection was lost while Loadout was replacing it, so it is no longer on the card. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back."),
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

        Assert.Equal("Memory card 1 was changed after all", Assert.Single(await FindAsync(bay)).News!.Headline);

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
            "The PS2 went off or the connection was lost while Loadout was deleting KINGDOM HEARTS II from memory card 1. Its backup on this PC is whole. " + StayCard,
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
                new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II was deleted from memory card 1 after all", "The connection was lost just after Loadout deleted it. Backups on this PC has it."),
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
            new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II was deleted from memory card 1 after all", "The connection was lost just after Loadout deleted it."),
            Assert.Single(await FindAsync(bay)).News);
        Assert.DoesNotContain(Kh2, card.Names(string.Empty));
    }

    [Fact]
    public async Task ADeletedSaveWhoseFilesWereChangedSinceWaits()
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var backup = Backups().BackUp(save, Slot(bay), Title);
        await CutRealWriteAsync(bay, [new DeleteSave(Kh2) { Title = Title, BackupFile = backup.File }], BayWire.CommandPathDelete, 1);

        // The game saved again, the same files at the same sizes.
        card.Put(Kh2 + "/data.bin", new byte[3_000], DateTime.UtcNow);

        Assert.Empty(await FindAsync(bay));

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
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
        await Assert.ThrowsAsync<LoadoutBayException>(() => Real(bay, read).FormatAsync(Path.Combine(_root, "Memory card 1 · 2026-11-27 14.05.ps2"), None));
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
                    "The PS2 went off while it was formatted. Its backup is under ON THIS PC: format the card again, then Copy to… puts saves back."),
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
        bay.PathReadStatus = path => path.StartsWith("mc0:/" + Kh2 + "/", StringComparison.Ordinal) ? BayWire.StatusIo : 0;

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

    // ---- Fix round 1 ----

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
                    "The PS2 went off or the connection was lost while Loadout was changing it. The card is as it was before the change, but in too many pieces for OPL: the PS2's hard disk has no single free stretch big enough for it. Its backup from 27 Nov 2026, 14:05, is under ON THIS PC."),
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
                "The PS2 went off or the connection was lost while Loadout was replacing it, so it is no longer on the card."),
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
        var iconSys = card.File(Kh2 + "/icon.sys")!;
        if (differs)
        {
            // Another icon.sys of the same size: not the backed-up save's.
            var other = (byte[])iconSys.Clone();
            other[^1] ^= 0xFF;
            card.Put(Kh2 + "/icon.sys", other, DateTime.UtcNow);
        }

        var finding = Assert.Single(await FindAsync(bay));
        int? backupsAtDelete = null;
        bay.BeforePathRequest = (command, path) =>
        {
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
        var other = (byte[])card.File(Kh2 + "/icon.sys")!.Clone();
        other[^1] ^= 0xFF;
        card.Put(Kh2 + "/icon.sys", other, DateTime.UtcNow);
        var finding = Assert.Single(await FindAsync(bay));
        var store = Store();
        var noFolder = new SaveBackups(store, new CardJobs(store, Data), () => "PS2 Saves", _ => null, new StillClock(SaveBackupsTests.NextMorning));
        var from = bay.PathRequests.Count;

        await Assert.ThrowsAsync<SaveBackupException>(() => CardPutRight.ResolveAsync(finding, true, Connect(bay), Jobs(), noFolder, None));

        Assert.DoesNotContain(bay.PathRequests.Skip(from), request => request.Command == BayWire.CommandPathDelete);
        Assert.Equal(other, card.File(Kh2 + "/icon.sys"));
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
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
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
        bay.PathReadStatus = path => path.StartsWith("mc0:/" + Kh2 + "/", StringComparison.Ordinal) ? BayWire.StatusIo : 0;

        var found = await FindAsync(bay);

        Assert.Equal(2, found.Count);
        Assert.Equal((CardNewsKind.Error, "Loadout couldn't check memory card 1"), (found[0].News!.Kind, found[0].News!.Headline));
        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II is back as it was", BackAsItWas), found[1].News);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(CardJobKind.WriteRealCard, Assert.Single(Jobs().OpenForConsole(Key(bay))).Kind);
    }

    [Fact]
    public async Task AFormatWhoseCardDoesntListGivesTheWarn()
    {
        var card = new FakeCard().WithSave(Other);
        using var bay = CardBay(card);
        var read = await ReadAsync(bay);
        bay.HangUpOn = (BayWire.CommandCardFormat, bay.Commands.Count(command => command == BayWire.CommandCardFormat) + 1);
        await Assert.ThrowsAsync<LoadoutBayException>(() => Real(bay, read).FormatAsync(Path.Combine(_root, "Memory card 1 · 2026-11-27 14.05.ps2"), None));
        Heal(bay);
        bay.PathListStatus = path => path == "mc0:/" ? BayWire.StatusIo : 0;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Equal("Memory card 1 may not be formatted whole", finding.News!.Headline);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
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

    // ---- Fix round 2 ----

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

    [Fact]
    public async Task AReplacesRestThatDoesntReadStillAsks()
    {
        var before = SaveBackupsTests.Kh2Save(1, October);
        var card = new FakeCard().WithSave(Other).WithSave(before);
        using var bay = CardBay(card);
        var replaced = Backups().BackUp(before, Slot(bay), Title);
        await CutRealWriteAsync(
            bay,
            [new DeleteSave(Kh2) { Title = Title, BackupFile = replaced.File }, new WriteSave(SaveBackupsTests.Kh2Save(2)) { Title = Title }]);
        bay.PathReadStatus = path => path.StartsWith("mc0:/" + Kh2 + "/", StringComparison.Ordinal) ? BayWire.StatusIo : 0;

        var finding = Assert.Single(await FindAsync(bay));

        Assert.Null(finding.News);
        Assert.Equal("_Delete it and restore the one before", finding.Question!.Confirm);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APartlyDeletedRestThatDoesntReadIsStillSettled(bool finish)
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var finding = await PartlyDeletedAsync(bay, card, save);
        UnreadableRest(bay);

        var news = await CardPutRight.ResolveAsync(finding, finish, Connect(bay), Jobs(), Backups(), None);

        if (finish)
        {
            Assert.Equal(new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is deleted from memory card 1", "Backups on this PC has it."), news);
            Assert.Equal([Save2], card.Names(string.Empty));
        }
        else
        {
            Assert.Equal("KINGDOM HEARTS II is restored as saved 27 Nov 2026, 14:05", news!.Headline);
            Assert.Equal(save.ContentHash, OnCard(card, Kh2).ContentHash);
        }

        // Nothing of the rest could be kept, and nothing more was.
        Assert.Single(Backups().Of(Kh2, Slot(bay)));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APartlyDeletedRestThatDoesntReadIsntDeletedWhereLoadoutBayRefuses(bool finish)
    {
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);
        var finding = await PartlyDeletedAsync(bay, card, save);
        UnreadableRest(bay);
        card.Places = path => path == Kh2 ? (BayPathClass.Never, "Loadout Bay never deletes this folder.") : (BayPathClass.Free, string.Empty);

        await Assert.ThrowsAsync<BayGuardException>(() => CardPutRight.ResolveAsync(finding, finish, Connect(bay), Jobs(), Backups(), None));

        Assert.Equal(["icon.sys"], card.Names(Kh2));
        Assert.Equal(finding.Job.Id, Assert.Single(Jobs().OpenForConsole(Key(bay))).Id);
    }

    // ---- Fix round 7a, the owner's call 2: the cut copy's question ----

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
                safe + ", so deleting this copy loses nothing. Copy it again afterwards. The PS2 went off or the connection was lost while Loadout was copying it to memory card 1, so the copy there may be incomplete. " + StayCard,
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
            "The PS2 went off or the connection was lost while Loadout was deleting KINGDOM HEARTS II from memory card 1. Its backup on this PC may be incomplete, as a copy that didn't finish left it, so Loadout doesn't put it back. " + StayCard,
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
    public async Task TheAnswerNotesThePartItBacksUpEvenWhenTheQuestionCouldntNoteIt(bool partlyDeleted)
    {
        // The part couldn't be read as the question was found, nor as the answer looked at the card again, so neither noted it:
        // Delete it, and Finish deleting it for a part that isn't the deleted save's, note the part before its backup is made.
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
            card.Remove(Kh2 + "/icon.sys");
            card.WithFile(Kh2 + "/icon.sys", [1, 2, 3]);
            part = "mc0:/" + Kh2 + "/icon.sys";
        }
        else
        {
            await CutRealWriteAsync(bay, [new WriteSave(SaveBackupsTests.Kh2Save()) { Title = Title }]);
            part = "mc0:/" + Kh2 + "/data.bin";
        }

        // The part doesn't read for the question, nor for the answer's look at the card again, only for its change.
        var reads = 0;
        bay.PathReadStatus = path => path == part && ++reads <= 2 ? BayWire.StatusIo : 0;
        var finding = Assert.Single(await FindAsync(bay));
        Assert.False(Backups().IsIncomplete(OnCard(card, Kh2)));

        await CardPutRight.ResolveAsync(finding, true, Connect(bay), Jobs(), Backups(), None);

        Assert.Contains(Backups().Of(Kh2, Slot(bay)), backup => backup.Incomplete);
    }

    [Fact]
    public async Task ACutReplaceWhoseSaveIsStillOnTheOtherCardMakesDeleteAndRestoreTheDefault()
    {
        // The review of fix round 7a's M1: a copy over an older version cut short while memory card 2 still holds the save:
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
                "KINGDOM HEARTS II is still on memory card 2, so deleting this copy loses nothing. Copy it again afterwards. The PS2 went off or the connection was lost while Loadout was copying it to memory card 1, so the copy there may be incomplete. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02. "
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
        // The review of fix round 7a's M1: what a cut delete left of a save is noted as incomplete as soon as its question is
        // found, before any answer, so the same Connect's automatic backup keeps it apart; the whole save isn't.
        var save = SaveBackupsTests.Kh2Save();
        var card = new FakeCard().WithSave(Other).WithSave(save);
        using var bay = CardBay(card);

        var finding = await PartlyDeletedAsync(bay, card, save);

        Assert.NotNull(finding.Question);
        Assert.True(Backups().IsIncomplete(OnCard(card, Kh2)));
        Assert.False(Backups().IsIncomplete(save));
    }

    // C12-18's Warn for the save from before, made on 12 Oct 2026 at 19:02.
    private static CardNews ReplaceCutOctober => new(
        CardNewsKind.Warn,
        "KINGDOM HEARTS II isn't on memory card 1",
        "The PS2 went off or the connection was lost while Loadout was replacing it, so it is no longer on the card. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back.");

    // Closes the connection unanswered at the next request of command.
    private static void CutAtNext(FakeLoadoutBay bay, uint command) =>
        bay.HangUpOn = (command, bay.Commands.Count(seen => seen == command) + 1);

    // The rest's file can't be read until something on the card is deleted.
    private static void UnreadableRest(FakeLoadoutBay bay)
    {
        var deleted = false;
        bay.BeforePathRequest = (command, _) => deleted |= command == BayWire.CommandPathDelete;
        bay.PathReadStatus = path => !deleted && path == "mc0:/" + Kh2 + "/icon.sys" ? BayWire.StatusIo : 0;
    }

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

    private static Func<CancellationToken, Task<LoadoutBayClient>> Connect(FakeLoadoutBay bay) => ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct);

    // A Loadout Bay new enough for the Memory cards tab, with these cards in its slots.
    private static FakeLoadoutBay CardBay(FakeCard card1, FakeCard? card2 = null)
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

    // A save on the fake card, as a card image's reader gives it.
    private static SaveContent OnCard(FakeCard card, string folder) => card.Contents().Folders.Single(save => save.Folder == folder);

    private SaveBackupStore Store() => new(Path.Combine(Data, "loadout.sqlite"));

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
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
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
