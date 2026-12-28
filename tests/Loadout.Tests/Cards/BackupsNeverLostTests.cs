using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// No backup goes but by the user's hand or the trim's rule: the trim deletes a file only while it holds what
/// its record says and nobody keeps it, and leaves a file without a record rather than a record without its file; a backup
/// kept for good is found again under the name of one the user deleted; and two Loadouts listing at once lose no record.
/// </summary>
public sealed class BackupsNeverLostTests : IDisposable
{
    private const string Kh2Folder = "BASLUS-21005KH2S00";

    private const string Kh2 = "KINGDOM HEARTS II";

    // Two Loadouts started at the same instant lost the record in almost every round.
    private const int Rounds = 40;

    private static readonly DateTimeOffset Start = new(new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Local));

    private static readonly CardSource Card1 = new(CardSourceKind.Ps2Slot, "c0ffee|1", "Memory card 1", "Memory card 1", "memory card 1");

    private static readonly CardSource Card2 = new(CardSourceKind.Ps2Slot, "c0ffee|2", "Memory card 2", "Memory card 2", "memory card 2");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-never-lost-").FullName;
    private readonly StillClock _clock = new(Start);
    private string _saves;

    public BackupsNeverLostTests() => _saves = Path.Combine(_root, "PS2 Saves");

    private string Data => Path.Combine(_root, "data");

    public void Dispose() => TempDirectory.Delete(_root);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void ABackupKeptForGoodIsFoundUnderTheNameOfOneTheUserDeleted(bool twoCards, bool sameContents, bool folderMoved)
    {
        // Two saved in the same minute, "X.psu" and "X (2).psu", the second kept for good.
        var backups = Backups();
        var keptCard = twoCards ? Card2 : Card1;
        Make(backups, 1, Card1);
        var ordinary = Make(backups, 2, Card1, savedAs: 2);
        Make(backups, 3, Card1);
        var keptSeed = sameContents ? 2 : 4;
        var kept = MakeAgain(backups, keptSeed, keptCard, savedAs: 2);
        Assert.EndsWith(" (2).psu", kept, StringComparison.Ordinal);
        Assert.True(backups.Keep(Record(backups, kept, keptCard), keep: true));

        // In File Explorer: the first deleted, the kept one given its name, and with folderMoved the whole folder moved too.
        File.Delete(ordinary);
        File.Move(kept, ordinary);
        if (folderMoved)
        {
            Directory.Move(_saves, Path.Combine(_root, "Elsewhere"));
            _saves = Path.Combine(_root, "Elsewhere");
            ordinary = Path.Combine(_saves, "Kingdom Hearts II", Path.GetFileName(ordinary));
        }

        // The kept record takes the file, with its card; when both name the same contents, one of them has it and the mark.
        Backups().AllSaves();
        var found = Assert.Single(new SaveBackupStore(Database).Backups(), record => record.File == ordinary);
        Assert.True(found.Kept);
        Assert.Equal(Save(keptSeed).ContentHash, found.ContentHash);
        Assert.True(found.Source.Is(keptCard) || (sameContents && found.Source.Is(Card1)));
        Assert.Single(new SaveBackupStore(Database).Backups(), record => record.Kept);

        // Eight more backups on each card, and the kept save's bytes are still there.
        for (var seed = 10; seed < 18; seed++)
        {
            Make(Backups(), seed, Card1);
            Make(Backups(), seed, Card2);
        }

        Assert.Equal(keptSeed, SeedIn(ordinary));
        Assert.True(Record(Backups(), ordinary, found.Source).Kept);
    }

    [Fact]
    public void KeptBackupsRenamedOneOntoAnotherAllKeepTheirMarks()
    {
        // "X.psu", and "X (2).psu" and "X (3).psu" kept: the first deleted, and each of the others given the name before its own.
        var backups = Backups();
        Make(backups, 1, Card1);
        var first = Make(backups, 2, Card1, savedAs: 2);
        var second = Make(backups, 3, Card1, savedAs: 2);
        var third = Make(backups, 4, Card1, savedAs: 2);
        backups.Keep(Record(backups, second, Card1), keep: true);
        backups.Keep(Record(backups, third, Card1), keep: true);
        File.Delete(first);
        File.Move(second, first);
        File.Move(third, second);

        for (var seed = 10; seed < 18; seed++)
        {
            Make(Backups(), seed, Card1);
        }

        var records = Backups().Of(Kh2Folder, Card1);
        Assert.Equal((3, true, true), Told(first));
        Assert.Equal((4, true, true), Told(second));
        Assert.Equal(2, records.Count(record => record.Kept));

        (int Seed, bool Kept, bool Usable) Told(string file)
        {
            var record = records.Single(each => each.File == file);
            return (SeedIn(file), record.Kept, record.Usable);
        }
    }

    [Fact]
    public void KeptBackupsThatSwappedNamesAreAllFoundAgain()
    {
        // Three kept, the first and the third of the same save; the third deleted, the second given its name, and the first the
        // second's: each save kept is under a record of its own contents, with the mark.
        var backups = Backups();
        Make(backups, 1, Card1);
        var first = Make(backups, 2, Card1, savedAs: 2);
        var second = Make(backups, 3, Card1, savedAs: 2);
        var third = MakeAgain(backups, 2, Card1, savedAs: 2);
        foreach (var file in new[] { first, second, third })
        {
            backups.Keep(Record(backups, file, Card1), keep: true);
        }

        File.Delete(third);
        File.Move(second, third);
        File.Move(first, second);

        var kept = Backups().Of(Kh2Folder, Card1).Where(record => record.Kept).ToList();
        Assert.Equal(2, kept.Count);
        Assert.All(kept, record => Assert.True(record.Usable));
        Assert.Equal(Save(2).ContentHash, kept.Single(record => record.File == second).ContentHash);
        Assert.Equal(Save(3).ContentHash, kept.Single(record => record.File == third).ContentHash);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheMarkGoesToABackupOfTheSameCardFirst(bool ownFirst)
    {
        // The kept file is gone, and a backup from each card holds the same save, whichever comes first in the folder.
        var backups = Backups();
        Make(backups, 1, Card1);
        var first = Make(backups, 2, ownFirst ? Card1 : Card2, savedAs: 2);
        var second = Make(backups, 2, ownFirst ? Card2 : Card1, savedAs: 2);
        var (own, other) = ownFirst ? (first, second) : (second, first);
        Make(backups, 3, Card1);
        var kept = MakeAgain(backups, 2, Card1, savedAs: 2);
        backups.Keep(Record(backups, kept, Card1), keep: true);
        File.Delete(kept);

        Assert.True(Record(Backups(), own, Card1).Kept);
        Assert.False(Record(Backups(), other, Card2).Kept);
    }

    [Fact]
    public void AKeptBackupWaitsForAFileThatCantBeReadNow()
    {
        var backups = Backups();
        Make(backups, 1, Card1);
        var ordinary = Make(backups, 2, Card1, savedAs: 2);
        var kept = Make(backups, 3, Card1, savedAs: 2);
        backups.Keep(Record(backups, kept, Card1), keep: true);
        File.Delete(ordinary);
        File.Move(kept, ordinary);
        using (new FileStream(ordinary, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Backups().AllSaves();
            Assert.True(Assert.Single(new SaveBackupStore(Database).Backups(), record => record.File == kept).Kept);
        }

        var found = Record(Backups(), ordinary, Card1);
        Assert.Equal((Save(3).ContentHash, true, true), (found.ContentHash, found.Kept, found.Usable));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AKeptBackupTheUserDeletedGoesAlsoBesideAFileThatIsNoSave(bool underARecord)
    {
        var backups = Backups();
        Make(backups, 1, Card1);
        var other = Make(backups, 2, Card1);
        var kept = Make(backups, 3, Card1);
        backups.Keep(Record(backups, kept, Card1), keep: true);

        // A file of its size that opens and holds no save, under another backup's name or one of its own.
        var size = new FileInfo(kept).Length;
        File.Delete(kept);
        File.WriteAllBytes(underARecord ? other : Path.Combine(Path.GetDirectoryName(kept)!, "notes.psu"), new byte[size]);

        Assert.DoesNotContain(Backups().Of(Kh2Folder, Card1), record => record.Kept);
        Assert.Equal(0, Backups().AllSaves().Sum(save => save.Kept));
    }

    [Fact]
    public void AKeptBackupTakesNoFileACardJobStillNames()
    {
        // The job would put back, as the save it replaced, whatever the record of the file it names says.
        var backups = Backups();
        Make(backups, 1, Card1);
        var ordinary = Make(backups, 2, Card1, savedAs: 2);
        var kept = Make(backups, 3, Card1, savedAs: 2);
        backups.Keep(Record(backups, kept, Card1), keep: true);
        var jobs = new CardJobs(new SaveBackupStore(Database), Data);
        var job = jobs.Open(
            new CardJobRecord(0, CardJobKind.DeleteRealCard, Card1, string.Empty, Kh2Folder, Kh2, false, null, null, ordinary, [], [Kh2Folder], Start),
            null,
            null);
        File.Delete(ordinary);
        File.Move(kept, ordinary);

        Make(Backups(), 4, Card1);
        Assert.Equal(Save(2).ContentHash, Assert.Single(new SaveBackupStore(Database).Backups(), record => record.File == ordinary).ContentHash);

        // Nothing is lost meanwhile, and once the job is closed the kept backup has its file.
        for (var seed = 10; seed < 18; seed++)
        {
            Make(Backups(), seed, Card1);
        }

        Assert.Equal(3, SeedIn(ordinary));
        jobs.Close(job);
        var found = Record(Backups(), ordinary, Card1);
        Assert.Equal((Save(3).ContentHash, true, true), (found.ContentHash, found.Kept, found.Usable));
    }

    [Fact]
    public void TheTrimDeletesOnlyAFileThatStillHoldsWhatItsRecordSays()
    {
        var backups = Backups();
        Make(backups, 1, Card1);
        var edited = Make(backups, 2, Card1);
        var unread = Make(backups, 3, Card1);
        var broken = Make(backups, 4, Card1);
        var whole = Make(backups, 5, Card1);
        File.WriteAllBytes(edited, SaveExport.PsuOf(Save(99)));
        File.WriteAllText(broken, "notes about this save");

        // One another program holds so that it can be deleted but not read.
        using (new FileStream(unread, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            for (var seed = 10; seed < 16; seed++)
            {
                Make(backups, seed, Card1);
            }

            Assert.True(File.Exists(unread));
        }

        Assert.Equal(99, SeedIn(edited));
        Assert.Equal("notes about this save", File.ReadAllText(broken));
        Assert.False(File.Exists(whole));

        // The one that couldn't be read goes at the next backup, as it reads again.
        Make(backups, 16, Card1);
        Assert.False(File.Exists(unread));
        Assert.Equal(99, SeedIn(edited));
    }

    [Fact]
    public void TheTrimLeavesTheOnlyFileThatHoldsWhatTheUserKeeps()
    {
        // "X.psu" from card 1 and "X (2).psu" from card 2, kept, hold the same save; "X (3).psu" another. The first deleted and
        // the others moved up by one: the kept record has a file under its name, which holds another save.
        var backups = Backups();
        Make(backups, 1, Card1);
        var first = Make(backups, 2, Card1, savedAs: 2);
        var second = Make(backups, 2, Card2, savedAs: 2);
        var third = Make(backups, 3, Card2, savedAs: 2);
        backups.Keep(Record(backups, second, Card2), keep: true);
        File.Delete(first);
        File.Move(second, first);
        File.Move(third, second);

        for (var seed = 10; seed < 18; seed++)
        {
            Make(Backups(), seed, Card1);
            Make(Backups(), seed, Card2);
        }

        Assert.Equal(2, SeedIn(first));
    }

    [Fact]
    public void ABackupAnotherLoadoutKeepsRightBeforeItWouldGoStays()
    {
        var backups = Backups();
        Make(backups, 1, Card1);
        var two = Make(backups, 2, Card1);
        for (var seed = 3; seed < 7; seed++)
        {
            Make(backups, seed, Card1);
        }

        var asked = 0;
        backups.BeforeTrim = file =>
        {
            asked++;
            Assert.Equal(two, file);
            Assert.True(Backups().Keep(Record(Backups(), two, Card1), keep: true));
        };
        Make(backups, 7, Card1);

        Assert.Equal(1, asked);
        Assert.Equal(2, SeedIn(two));
        Assert.True(Record(Backups(), two, Card1).Kept);
    }

    [Fact]
    public void ABackupAnotherLoadoutFindsAgainRightBeforeItWouldGoStays()
    {
        // Another Loadout backs up the save the trim is about to take, which a backup holds already: that backup is the newest
        // there, and its job names the file.
        var backups = Backups();
        Make(backups, 1, Card1);
        var two = Make(backups, 2, Card1);
        for (var seed = 3; seed < 7; seed++)
        {
            Make(backups, seed, Card1);
        }

        var asked = 0;
        backups.BeforeTrim = file =>
        {
            asked++;
            Assert.Equal(two, file);
            Assert.Equal(new BackupOutcome(true, two), Backups().BackUp(Save(2), Card1, null));
        };
        Make(backups, 7, Card1);

        Assert.Equal(1, asked);
        Assert.Equal(2, SeedIn(two));
        Assert.Equal(two, Backups().AllSaves().Single(save => save.Source.Is(Card1)).Newest.File);
    }

    [Fact]
    public void ATrimCutShortLeavesAFileWithoutARecordNeverARecordWithoutItsFile()
    {
        var backups = Backups();
        Make(backups, 1, Card1);
        var two = Make(backups, 2, Card1);
        for (var seed = 3; seed < 7; seed++)
        {
            Make(backups, seed, Card1);
        }

        backups.BeforeTrimDelete = file =>
        {
            Assert.Equal(two, file);
            Assert.True(File.Exists(two));
            Assert.DoesNotContain(new SaveBackupStore(Database).Backups(), record => record.File == two);
            throw new InvalidOperationException("Loadout ends here.");
        };
        Assert.Throws<InvalidOperationException>(() => Make(backups, 7, Card1));

        // It lists as one from a card Loadout doesn't know, which no trim takes.
        Assert.Equal(two, Assert.Single(Backups().AllSaves(), save => save.Source.Kind == CardSourceKind.Unknown).Newest.File);
        Assert.Equal(2, SeedIn(two));
    }

    [Fact]
    public void ABackupTheTrimCantDeleteKeepsItsRecord()
    {
        var backups = Backups();
        Make(backups, 1, Card1);
        var two = Make(backups, 2, Card1);
        for (var seed = 3; seed < 7; seed++)
        {
            Make(backups, seed, Card1);
        }

        var before = Record(backups, two, Card1);
        File.SetAttributes(two, FileAttributes.ReadOnly);
        Make(backups, 7, Card1);

        Assert.True(File.Exists(two));
        Assert.Equal(before, Record(Backups(), two, Card1));
        Assert.DoesNotContain(Backups().AllSaves(), save => save.Source.Kind == CardSourceKind.Unknown);

        // And goes at the next, once it can.
        File.SetAttributes(two, FileAttributes.Normal);
        Make(backups, 8, Card1);
        Assert.False(File.Exists(two));
    }

    [Fact]
    public void TwoLoadoutsThatFollowAKeptFileAtOnceLoseNeitherItsRecordNorItsMark()
    {
        var backups = Backups();
        Make(backups, 1, Card1);
        var file = Make(backups, 2, Card1);
        Make(backups, 3, Card1);
        backups.Keep(Record(backups, file, Card1), keep: true);
        for (var round = 0; round < Rounds; round++)
        {
            var renamed = Path.Combine(Path.GetDirectoryName(file)!, "my save " + round + ".psu");
            File.Move(file, renamed);
            file = renamed;

            AtOnce(Backups(), Backups(), each => each.AllSaves());

            var record = Assert.Single(new SaveBackupStore(Database).Backups(), each => each.File == file);
            Assert.True(record.Kept && record.Source.Is(Card1), "Round " + round);
            Assert.Equal(3, new SaveBackupStore(Database).Backups().Count);
        }
    }

    [Fact]
    public void TwoLoadoutsThatFollowAFolderMovedOutsideLoadoutAtOnceLoseNoRecord()
    {
        var backups = Backups();
        for (var seed = 1; seed <= 4; seed++)
        {
            Make(backups, seed, Card1);
        }

        backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat);
        for (var round = 0; round < Rounds; round++)
        {
            var moved = Path.Combine(_root, "Saves " + round);
            Directory.Move(_saves, moved);
            _saves = moved;

            AtOnce(Backups(), Backups(), each =>
            {
                each.AllSaves();
                each.WholeCards();
            });

            var records = new SaveBackupStore(Database).Backups();
            Assert.Equal(4, records.Count);
            Assert.All(records, record => Assert.True(record.Source.Is(Card1) && File.Exists(record.File), "Round " + round));
            var card = Assert.Single(new SaveBackupStore(Database).WholeCards());
            Assert.True(card.Source.Is(Card1) && card.Reason == WholeCardReason.BeforeFormat && File.Exists(card.File), "Round " + round);
        }
    }

    [Theory]
    [InlineData("one")]
    [InlineData("all its backups")]
    [InlineData("the save to copy")]
    public void ABackupInUseIsntTrimmedByAnotherLoadoutEither(string used)
    {
        var backups = Backups();
        var files = Enumerable.Range(1, 6).Select(seed => Make(backups, seed, Card1)).ToList();
        var save = Save(2);

        // Loadout opened a second time, on the same data.
        var second = Backups();
        using (used switch
               {
                   "one" => backups.Use((save.Folder, save.ContentHash)),
                   "all its backups" => backups.UseAllOf(Kh2Folder, Card1),
                   _ => backups.UseToCopy(backups.AllSaves()),
               })
        {
            Make(second, 7, Card1);
            Assert.Equal(2, SeedIn(files[1]));
            Assert.True(Record(Backups(), files[1], Card1).Usable);
        }

        Make(second, 8, Card1);
        Assert.False(File.Exists(files[1]));
        Assert.False(File.Exists(files[2]));
    }

    // Keep a backup… holds the save's backups while its picker is open, as Restore… does: the 5th newest
    // picked survives a new version's trim meanwhile, and Keep then keeps it for good; without the hold it is gone.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABackupPickedToKeepWhileItsBackupsAreHeldSurvivesANewVersionAndIsKept(bool held)
    {
        var backups = Backups();
        var files = Enumerable.Range(1, 6).Select(seed => Make(backups, seed, Card1)).ToList();
        var picked = Record(backups, files[1], Card1);

        using (held ? backups.UseAllOf(Kh2Folder, Card1) : null)
        {
            Make(backups, 7, Card1);
            Assert.Equal(held, backups.Keep(picked, true));
        }

        Make(backups, 8, Card1);
        Assert.Equal(held, File.Exists(files[1]));
    }

    [Fact]
    public void OfSeveralSavesToCopyTheNewestOfEachIsInUse()
    {
        var backups = Backups();
        Make(backups, 1, Card1);
        var newest = Make(backups, 2, Card1);
        Make(backups, 1, Card2);
        Make(backups, 3, Card2);
        var saves = backups.AllSaves();
        Assert.Equal(2, saves.Count);
        using (backups.UseToCopy(saves))
        {
            for (var seed = 10; seed < 16; seed++)
            {
                Make(backups, seed, Card1);
            }

            Assert.Equal(2, SeedIn(newest));
        }

        Make(backups, 16, Card1);
        Assert.False(File.Exists(newest));
    }

    [Fact]
    public async Task ABackupInUseStandsInNothingsWayInLoadout()
    {
        var backups = Backups();
        var files = Enumerable.Range(1, 6).Select(seed => Make(backups, seed, Card1)).ToList();

        // A file given another name before it is used: its record follows it, and it is held there.
        backups.Keep(Record(backups, files[1], Card1), keep: true);
        var renamed = Path.Combine(Path.GetDirectoryName(files[1])!, "my save.psu");
        File.Move(files[1], renamed);
        using var used = backups.UseAllOf(Kh2Folder, Card1);
        var record = Record(backups, renamed, Card1);

        // Read for the job, listed, kept and let go.
        Assert.Equal(Save(2).ContentHash, backups.Read(record).ContentHash);
        Assert.Equal(6, backups.Of(Kh2Folder, Card1).Count(each => each.Usable));
        Assert.True(backups.Keep(record, keep: false));

        // Another program can read it, and not delete it.
        Assert.Equal(2, SeedIn(renamed));
        Assert.Throws<IOException>(() => File.Delete(renamed));

        // Settings' move takes every file along and leaves none behind, and it is held where it went, from another Loadout too.
        var old = _saves;
        var to = Path.Combine(_root, "Moved");
        await backups.MoveAsync(to, null, CancellationToken.None);
        _saves = to;
        Assert.Empty(Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories));
        var there = Path.Combine(to, "Kingdom Hearts II", "my save.psu");
        Make(Backups(), 7, Card1);
        Assert.Equal(2, SeedIn(there));
        used.Dispose();
        used.Dispose();
        Make(Backups(), 8, Card1);
        Assert.False(File.Exists(there));

        // Delete backups… once the job is over.
        var gone = backups.AllSaves();
        backups.Delete(gone);
        Assert.Empty(Directory.EnumerateFiles(to, "*.psu", SearchOption.AllDirectories));
    }

    [Fact]
    public void AFileOrADatabaseThatCantBeOpenedStopsNoJob()
    {
        _databaseIsFile = true;
        var backups = Backups();
        var files = Enumerable.Range(1, 6).Select(seed => Make(backups, seed, Card1)).ToList();
        var save = Save(2);
        using (new FileStream(files[1], FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (backups.Use((save.Folder, save.ContentHash)))
        using (backups.UseAllOf(Kh2Folder, Card1))
        {
        }

        // Not held by its file, it is still not trimmed by this Loadout.
        var opened = new FileStream(files[1], FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        using (backups.Use((save.Folder, save.ContentHash)))
        {
            opened.Dispose();
            Make(backups, 7, Card1);
            Assert.Equal(2, SeedIn(files[1]));
        }

        File.WriteAllText(Database, "this isn't a database, and no listing can read it any more");
        backups.Use((save.Folder, save.ContentHash)).Dispose();
        backups.UseAllOf(Kh2Folder, Card1).Dispose();
        backups.UseToCopy([new BackedUpSave(Kh2Folder, Kh2, Card1, null!, 1)]).Dispose();
    }

    [Fact]
    public void ARecordMovedTwiceToTheSamePlaceIsThere()
    {
        // What the second of two Loadouts does, one after the other: the record the first moved stays.
        var backups = Backups();
        var file = Make(backups, 1, Card1);
        backups.Keep(Record(backups, file, Card1), keep: true);
        var card = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);
        var store = new SaveBackupStore(Database);
        store.MoveBackup(file, file + ".new");
        store.MoveBackup(file, file + ".new");
        store.MoveWholeCard(card.File, card.File + ".new");
        store.MoveWholeCard(card.File, card.File + ".new");

        var record = Assert.Single(store.Backups());
        Assert.Equal((file + ".new", true), (record.File, record.Kept));
        Assert.Equal(card.File + ".new", Assert.Single(store.WholeCards()).File);

        // A record at the new place still gives way to one that moves there.
        store.AddBackup(record with { File = file, ContentHash = "another" });
        store.MoveBackup(file, file + ".new");
        Assert.Equal((file + ".new", "another"), (Assert.Single(store.Backups()).File, store.Backups()[0].ContentHash));
    }

    private string Database => _databaseIsFile ? Path.Combine(Data, "loadout.sqlite") : TestDatabase.At(Path.Combine(Data, "loadout.sqlite"));

    // For a test about the file itself.
    private bool _databaseIsFile;

    private static string? Titles(DiscId disc) => disc.Canonical == "SLUS-21005" ? "Kingdom Hearts II" : null;

    // The same done with two Loadouts' backups, started at the same instant.
    private static void AtOnce(SaveBackups one, SaveBackups other, Action<SaveBackups> act)
    {
        using var start = new Barrier(2);
        var threads = new[] { one, other }.Select(backups => Task.Factory.StartNew(
            () =>
            {
                Assert.True(start.SignalAndWait(TimeSpan.FromSeconds(30)));
                act(backups);
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default)).ToArray();
        Assert.True(Task.WaitAll(threads, TimeSpan.FromSeconds(60)));
    }

    // The store and the backups opened anew each time, as another Loadout opens them.
    private SaveBackups Backups()
    {
        var store = new SaveBackupStore(Database);
        return new SaveBackups(store, new CardJobs(store, Data), () => _saves, Titles, _clock);
    }

    // A save of KINGDOM HEARTS II that holds its seed, saved that many hours after the first, or as another was.
    private static SaveContent Save(int seed, int? savedAs = null)
    {
        var save = SaveBackupsTests.Kh2Save(seed, Start.UtcDateTime.AddHours(savedAs ?? seed));
        var data = (byte[])save.Files[1].Data.Clone();
        BitConverter.TryWriteBytes(data, seed);
        return save with { Files = [save.Files[0], save.Files[1] with { Data = data }] };
    }

    // Backs up the save of this seed an hour after the last, and gives its file.
    private string Make(SaveBackups backups, int seed, CardSource card, int? savedAs = null)
    {
        _clock.Now = _clock.Now.AddHours(1);
        var outcome = backups.BackUp(Save(seed, savedAs), card, null);
        Assert.False(outcome.Same);
        return outcome.File;
    }

    // As Make, for a save a backup from that card holds already: another file of it, as one made while that backup didn't read
    // as it.
    private string MakeAgain(SaveBackups backups, int seed, CardSource card, int? savedAs = null)
    {
        var same = backups.Of(Kh2Folder, card).Where(record => record.ContentHash == Save(seed, savedAs).ContentHash).Select(record => record.File).ToList();
        same.ForEach(SaveBackupsTests.Flip);
        var file = Make(backups, seed, card, savedAs);
        same.ForEach(SaveBackupsTests.Flip);
        return file;
    }

    private static SaveBackupRecord Record(SaveBackups backups, string file, CardSource card) => backups.Of(Kh2Folder, card).Single(record => record.File == file);

    // The seed of the save a file holds.
    private static int SeedIn(string file) => BitConverter.ToInt32(Psu.Read(File.ReadAllBytes(file)).Files[1].Data);
}
