using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// A backup never stands twice for one content, and the trim never deletes the only copy of a version:
/// backing up a save that a backup from that card holds already makes no new file and counts that backup
/// as the newest; the trim keeps the newest 5 contents, one file each, besides the first, the kept and those in use; the
/// pickers list each content once. Through the real runner, <see cref="RealCard"/> and <see cref="AutoBackup"/>, over a fake
/// Loadout Bay, and against a model.
/// </summary>
public sealed class BackupVersionsTests : IDisposable
{
    private const string Host = "127.0.0.1";
    private const string Kh2 = "BASLUS-21005KH2S00";
    private const string Title = "KINGDOM HEARTS II";

    private static readonly DateTimeOffset Start = new(new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Local));

    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly CardSource Card1 = SaveBackupsTests.Card1;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-backup-versions-").FullName;
    private readonly StillClock _clock = new(Start);
    private readonly SaveBackupStore _store;
    private readonly CardJobs _jobs;
    private readonly SaveBackups _backups;

    public BackupVersionsTests()
    {
        _store = new SaveBackupStore(TestDatabase.At(Path.Combine(_root, "data", "loadout.sqlite")));
        _jobs = new CardJobs(_store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(_store, _jobs, () => Path.Combine(_root, "PS2 Saves"), _ => null, _clock);
    }

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public async Task TestersRestoresAndAutomaticBackupsKeepEveryVersionOnce()
    {
        // Six versions backed up (2 … 7, 2 the first), the card holding an eighth; Restore… of 7, of 5,
        // the automatic backup at the next Connect, Restore… of 6 and the automatic backup again. dev.218 backed the card's
        // save up again before a restore and after it although a backup held it already, and the trim then deleted 4, the only
        // copy of that version, while files that duplicate others stayed.
        var card = new FakeCard().WithSave(Save(8));
        using var bay = CardBay(card);
        MakeSeeds(bay, 2, 7);

        await RestoreAsync(bay, 7);
        await RestoreAsync(bay, 5);
        var first = await BackUpAutomaticallyAsync(bay);
        await RestoreAsync(bay, 6);
        var second = await BackUpAutomaticallyAsync(bay);

        // Every version among the newest 5 is there once, the one confirmed last the newest, and the first last.
        Assert.Equal([6, 5, 7, 8, 4, 2], Seeds(bay));
        Assert.Equal(6, _backups.Of(Kh2, Slot(bay)).Count);
        Assert.Equal(6, Directory.GetFiles(Path.Combine(_root, "PS2 Saves"), "*.psu", SearchOption.AllDirectories).Length);

        // The automatic backups found each save backed up already: nothing new or changed.
        Assert.All([first, second], news => Assert.StartsWith("Nothing new or changed", news.Detail, StringComparison.Ordinal));

        // Restore…'s picker lists each version once.
        var plan = CardActions.PlanRestore(_backups, Target(bay, await ReadAsync(bay)), Kh2, Slot(bay), _ => null);
        Assert.Equal(6, plan.Question.Picker!.Options.Distinct().Count());
    }

    [Fact]
    public void ASaveABackupFromThatCardHoldsMakesNoNewFileAndThatBackupCountsAsTheNewest()
    {
        var one = Backup(1);
        var two = Backup(2);
        Assert.True(_backups.Keep(Of().Single(record => record.File == two), keep: true));
        Backup(3);

        // The same files, listed in another order (J's "13.02 (3).psu"): no new file, and that backup is the newest now.
        _clock.Now = Start.AddHours(10);
        var reordered = Save(1) with { Files = [.. Save(1).Files.Reverse()] };
        Assert.Equal(Save(1).ContentHash, reordered.ContentHash);
        Assert.Equal(new BackupOutcome(true, one), _backups.BackUp(reordered, Card1, null));
        var listed = Of();
        Assert.Equal(3, listed.Count);
        Assert.Equal(Start.AddHours(10), Assert.Single(listed, record => record.File == one).Made);
        Assert.Equal(one, _backups.AllSaves().Single().Newest.File);

        // The marks stay: the first is still the first, the kept one still kept, also when it is found again.
        Assert.True(Assert.Single(listed, record => record.File == one).IsFirst);
        _clock.Now = Start.AddHours(11);
        Assert.Equal(new BackupOutcome(true, two), _backups.BackUpUnlessKept(Save(2), Card1, null));
        Assert.True(Assert.Single(Of(), record => record.File == two).Kept);
        Assert.Equal(two, _backups.AllSaves().Single().Newest.File);

        // From another card it is a backup of its own.
        Assert.False(_backups.BackUp(Save(1), SaveBackupsTests.OplCard, null).Same);
    }

    [Fact]
    public void ABackupThatNoLongerReadsAsItsSaveIsntTakenForIt()
    {
        var one = Backup(1);
        Backup(2);
        SaveBackupsTests.Flip(one);

        _clock.Now = Start.AddHours(10);
        var again = _backups.BackUp(Save(1), Card1, null);
        Assert.False(again.Same);
        Assert.NotEqual(one, again.File);

        // The changed one stays, with its record, as nothing reads it as a backup of anything.
        Assert.True(File.Exists(one));
        Assert.Equal(3, Of().Count);
    }

    [Fact]
    public void DuplicatesFromBeforeGoAtTheNextBackupOfThatSaveNeverAVersion()
    {
        // As dev.218 left them: 1 (the first) … 6, then 2 and 3 again, as its restores and automatic backups made them.
        for (var seed = 1; seed <= 6; seed++)
        {
            Backup(seed);
        }

        var twoAgain = Duplicate(2);
        var threeAgain = Duplicate(3);
        Assert.Equal(8, Of().Count);

        // The next backup of that save, the card holding 6: no new file, 6 the newest, and each version once, the newest copy
        // of each kept. dev.218 made a ninth and deleted 5 and 4, the only copies of those versions.
        _clock.Now = Start.AddDays(2);
        Assert.True(_backups.BackUp(Save(6), Card1, null).Same);
        Assert.Equal([6, 3, 2, 5, 4, 1], SeedsOf(Of()));
        Assert.True(File.Exists(twoAgain));
        Assert.True(File.Exists(threeAgain));
        Assert.Equal(6, Directory.GetFiles(Path.Combine(_root, "PS2 Saves"), "*.psu", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void AnOlderCopyGoesOnlyOnceTheOneKeptForItsVersionReadsAsIt()
    {
        Backup(1);
        var two = Backup(2);
        var twoAgain = Duplicate(2);
        SaveBackupsTests.Flip(twoAgain);

        // The newer copy of 2 doesn't read as it: the older one, all that holds 2 now, stays, and both are listed.
        _clock.Now = Start.AddDays(2);
        Backup(3);
        Assert.True(File.Exists(two));
        Assert.Equal(4, Of().Count);

        // Once it reads again, the next backup takes the older one.
        SaveBackupsTests.Flip(twoAgain);
        _clock.Now = Start.AddDays(3);
        Backup(4);
        Assert.Equal([4, 3, 2, 1], SeedsOf(Of()));
        Assert.Equal(twoAgain, Assert.Single(Of(), record => record.ContentHash == Save(2).ContentHash).File);
    }

    [Fact]
    public void ACopyOfAVersionTheFirstOrAKeptOneHoldsGoesAsAnOlderOne()
    {
        Backup(1);
        var two = Backup(2);
        Assert.True(_backups.Keep(Of().Single(record => record.File == two), keep: true));
        var oneAgain = Duplicate(1);
        var twoAgain = Duplicate(2);
        for (var seed = 3; seed <= 7; seed++)
        {
            Backup(seed);
        }

        // 1 and 2 stand beside the newest 5, as their first and kept backups do; their copies are gone.
        Assert.Equal([7, 6, 5, 4, 3, 2, 1], SeedsOf(Of()));
        Assert.False(File.Exists(oneAgain));
        Assert.False(File.Exists(twoAgain));
    }

    [Fact]
    public void ASaveTheFirstHoldsIsFoundInTheFirstAndItsCopyGoes()
    {
        var one = Backup(1);
        Backup(2);
        var oneAgain = Duplicate(1);

        _clock.Now = Start.AddDays(2);
        Assert.Equal(new BackupOutcome(true, one), _backups.BackUp(Save(1), Card1, null));
        Assert.False(File.Exists(oneAgain));
        Assert.Equal([2, 1], SeedsOf(Of()));
    }

    [Fact]
    public void TheFileABackupGivesIsNeverTrimmed()
    {
        // The first didn't read as the save when the backup looked, so a new file was made, and reads again as it is trimmed:
        // the new file, which the caller's job names, stays.
        var one = Backup(1);
        Backup(2);
        SaveBackupsTests.Flip(one);
        var flipped = false;
        _backups.AfterWrite = _ =>
        {
            if (!flipped)
            {
                flipped = true;
                SaveBackupsTests.Flip(one);
            }
        };

        _clock.Now = Start.AddDays(2);
        var again = _backups.BackUp(Save(1), Card1, null);
        Assert.False(again.Same);
        Assert.True(File.Exists(again.File));
        Assert.True(File.Exists(one));
    }

    [Fact]
    public void AKeepAskedOfABackupListedBeforeItWasFoundAgainStillKeepsIt()
    {
        Backup(1);
        var two = Backup(2);
        Backup(3);
        var listed = Of().Single(record => record.File == two);

        _clock.Now = Start.AddDays(2);
        Assert.True(_backups.BackUp(Save(2), Card1, null).Same);
        Assert.True(_backups.Keep(listed, keep: true));
        Assert.True(Of().Single(record => record.File == two).Kept);
    }

    [Fact]
    public void AVersionWhoseFileTheUserEditedHoldsNoPlaceAmongTheNewestFive()
    {
        // 1 (the first) to 6, then 6's only file edited by the user. It is never deleted,
        // but holds none of the 5 places: a new version 7 trims nothing, as 7, 5, 4, 3 and 2 are the newest 5 that read.
        var files = new List<string>();
        for (var seed = 1; seed <= 6; seed++)
        {
            files.Add(Backup(seed));
        }

        SaveBackupsTests.Flip(files[5]);
        Backup(7);

        Assert.All(files, file => Assert.True(File.Exists(file)));
        var listed = Of();
        Assert.Equal(7, listed.Count);
        Assert.False(Assert.Single(listed, record => record.File == files[5]).Usable);

        // Another new one now trims the oldest version that reads past the first, never the edited one.
        Backup(8);
        Assert.False(File.Exists(files[1]));
        Assert.True(File.Exists(files[5]));
    }

    [Fact]
    public void KeepABackupListsAKeptBackupAsItselfAlsoWhenItsFileDoesntRead()
    {
        // 2 kept for good, its file then edited, and a readable copy of 2 beside it. Keep a
        // backup… lists the kept one, so it can be stopped; Restore… the copy, which can go back.
        Backup(1);
        var two = Backup(2);
        Assert.True(_backups.Keep(Of().Single(record => record.File == two), keep: true));
        var twoAgain = Duplicate(2);
        SaveBackupsTests.Flip(two);

        var keep = CardActions.PlanKeep(_backups, Kh2, Card1, Title);
        var kept = Assert.Single(keep.Backups, record => record.ContentHash == Save(2).ContentHash);
        Assert.Equal((two, true), (kept.File, kept.Kept));
        Assert.Equal(twoAgain, Assert.Single(CardActions.PlanRestore(_backups, null, Kh2, Card1, _ => null).Backups, record => record.ContentHash == Save(2).ContentHash).File);
    }

    [Fact]
    public void ACopyInUseStays()
    {
        Backup(1);
        Backup(2);
        var twoAgain = Duplicate(2);
        using (_backups.Use((Kh2, Save(2).ContentHash)))
        {
            Backup(3);
            Assert.True(File.Exists(twoAgain));
        }

        Backup(4);
        Assert.Equal([4, 3, 2, 1], SeedsOf(Of()));
    }

    [Fact]
    public void ThePickersListEachVersionOnce()
    {
        Backup(1);
        Backup(2);
        var twoAgain = Duplicate(2);
        Duplicate(1);
        var kept = Of().First(record => record.File != twoAgain && record.ContentHash == Save(2).ContentHash);
        Assert.True(_backups.Keep(kept, keep: true));

        var restore = CardActions.PlanRestore(_backups, null, Kh2, Card1, _ => null);
        Assert.Equal(2, restore.Backups.Count);
        Assert.Equal(2, restore.Question.Picker!.Options.Count);

        // Keep a backup… shows the kept one, and the first as the oldest.
        var keep = CardActions.PlanKeep(_backups, Kh2, Card1, Title);
        Assert.Equal([kept.File, Of().Single(record => record.IsFirst).File], keep.Backups.Select(record => record.File));
        Assert.EndsWith(" · kept for good", keep.Question.Picker!.Options[0], StringComparison.Ordinal);
        Assert.EndsWith(" · the oldest, always kept", keep.Question.Picker.Options[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void NoVersionAmongTheNewestFiveIsEverWithoutAFile(int seed)
    {
        // A model: when each version was last backed up or found backed up. Back up, the automatic backup, a copy as dev.218
        // made them (every file of the version unreadable for a moment), and keeping a backup for good or no more, at random.
        var random = new Random(seed);
        var last = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var keptFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? firstVersion = null;
        for (var step = 0; step < 150; step++)
        {
            _clock.Now = Start.AddMinutes(step);
            var save = Save(random.Next(10));
            var backedUp = false;
            var isNew = false;
            var action = random.Next(12);
            if (action < 9)
            {
                var outcome = action < 5 ? _backups.BackUp(save, Card1, null) : _backups.BackUpUnlessKept(save, Card1, null);
                Assert.Equal(save.ContentHash, _backups.Read(Of().Single(record => record.File == outcome.File)).ContentHash);
                last[save.ContentHash] = step;
                firstVersion ??= save.ContentHash;
                backedUp = true;
                isNew = !outcome.Same;
            }
            else if (action < 11 && last.ContainsKey(save.ContentHash))
            {
                var files = Of().Where(record => record.ContentHash == save.ContentHash).Select(record => record.File).ToList();
                files.ForEach(SaveBackupsTests.Flip);
                _backups.BackUp(save, Card1, null);
                files.ForEach(SaveBackupsTests.Flip);
                last[save.ContentHash] = step;
            }
            else if (Of().Where(record => !record.IsFirst).ToList() is { Count: > 0 } some)
            {
                var record = some[random.Next(some.Count)];
                Assert.True(_backups.Keep(record, !record.Kept));
                _ = record.Kept ? keptFiles.Remove(record.File) : keptFiles.Add(record.File);
            }

            if (firstVersion is null)
            {
                continue;
            }

            var listed = Of();
            Assert.All(listed, record => Assert.True(record.Usable && File.Exists(record.File)));
            foreach (var version in last.OrderByDescending(each => each.Value).Take(5).Select(each => each.Key).Append(firstVersion))
            {
                Assert.Contains(listed, record => record.ContentHash == version);
            }

            Assert.Equal(firstVersion, Assert.Single(listed, record => record.IsFirst).ContentHash);
            Assert.All(keptFiles, file => Assert.Contains(listed, record => record.File == file && record.Kept));
            if (backedUp)
            {
                OneFileEach(isNew);
            }
        }

        // Each version once but where the first or one kept holds it; after a new backup no more than 5 of them, as one found
        // again deletes no version.
        void OneFileEach(bool isNew)
        {
            var listed = Of();
            var beside = listed.Where(record => record.IsFirst || record.Kept).Select(record => record.ContentHash).ToHashSet();
            var others = listed.Where(record => !record.IsFirst && !record.Kept).GroupBy(record => record.ContentHash).ToList();
            Assert.All(others, group => Assert.Equal(beside.Contains(group.Key) ? 0 : 1, group.Count()));
            Assert.True(!isNew || others.Count(group => !beside.Contains(group.Key)) <= 5);
        }
    }

    // A save of KINGDOM HEARTS II of this seed, saved that many hours after the first.
    private static SaveContent Save(int seed) => SaveBackupsTests.Kh2Save(seed, Start.UtcDateTime.AddHours(seed));

    private static string Key(FakeLoadoutBay bay) => BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey!;

    private static CardSource Slot(FakeLoadoutBay bay) => CardSource.OfSlot(Key(bay), 0);

    private static Func<CancellationToken, Task<LoadoutBayClient>> Connect(FakeLoadoutBay bay) => ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct);

    private static FakeLoadoutBay CardBay(FakeCard card)
    {
        var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.Cards[0] = card;
        bay.Cards[1] = null;
        return bay;
    }

    private static async Task<CardRead> ReadAsync(FakeLoadoutBay bay)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return (await Ps2CardReader.ReadAsync(client, await client.GetConsoleInfoAsync(), null, None)).Cards[0];
    }

    // The seeds of the backups listed, newest first, the first last.
    private List<int> SeedsOf(IReadOnlyList<SaveBackupRecord> records) =>
        [.. records.Select(record => (int)_backups.Read(record).Files.Single(file => file.Name == "data.bin").Data[0])];

    private IReadOnlyList<SaveBackupRecord> Of() => _backups.Of(Kh2, Card1);

    // A backup of this seed from memory card 1, an hour after the last.
    private string Backup(int seed)
    {
        _clock.Now = _clock.Now.AddHours(1);
        return _backups.BackUp(Save(seed), Card1, null).File;
    }

    // A second file and record of this seed's newest backup, an hour after the last, as dev.218 made them.
    private string Duplicate(int seed)
    {
        _clock.Now = _clock.Now.AddHours(1);
        var newest = Of().First(record => record.ContentHash == Save(seed).ContentHash);
        var file = Path.Combine(Path.GetDirectoryName(newest.File)!, Path.GetFileNameWithoutExtension(newest.File) + " (9).psu");
        File.Copy(newest.File, file);
        _store.AddBackup(newest with { File = file, Made = _clock.GetUtcNow(), IsFirst = false, Kept = false });
        return file;
    }

    // Memory cards' Restore… with the card taken out in the bytes of one of the save's files: out, never full.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ACardTakenOutInTheMiddleOfARestoresBytesIsToldAsTakenOut(int request)
    {
        using var bay = CardBay(new FakeCard());
        MakeSeeds(bay, 1, 1);
        bay.TakenOutIn = (BayWire.CommandPathWrite, request);

        var news = await Runner().RunAsync(
            new RestoreChoice(Target(bay, await ReadAsync(bay)), _backups.Of(Kh2, Slot(bay))[0]), _ => throw new InvalidOperationException("No question was expected."),
            new InlineProgress<CardNews>(_ => { }), None);

        Assert.Equal((CardNewsKind.Error, "Memory card 1 isn't in the PS2"), (news.Kind, news.Headline));
    }

    private CardJobRunner Runner() => new(_backups, _jobs, new OperationLog(), _clock);

    private RealCard Real(FakeLoadoutBay bay, CardRead read) => new(Connect(bay), 0, Slot(bay), _jobs, () => read);

    private CardTarget Target(FakeLoadoutBay bay, CardRead read) => new(Real(bay, read), read, "Memory card 1", null, []);

    // Restore… of the backup of this seed, which backs up the card's save first.
    private async Task RestoreAsync(FakeLoadoutBay bay, int seed)
    {
        var chosen = _backups.Of(Kh2, Slot(bay)).First(record => record.ContentHash == Save(seed).ContentHash);
        var news = await Runner().RunAsync(
            new RestoreChoice(Target(bay, await ReadAsync(bay)), chosen), _ => throw new InvalidOperationException("No question was expected."), new InlineProgress<CardNews>(_ => { }), None);
        Assert.Equal(CardNewsKind.Ok, news.Kind);
    }

    // The automatic backup at the next Connect, an hour later; its news.
    private async Task<CardNews> BackUpAutomaticallyAsync(FakeLoadoutBay bay)
    {
        var read = await ReadAsync(bay);
        _clock.Now = _clock.Now.AddHours(1);
        var end = await AutoBackup.RunAsync(
            new AutoBackupRun(Key(bay), "849098096", "sign1", null), [(Real(bay, read), read)], _backups, _store, _ => null, _clock, new InlineProgress<CardNews>(_ => { }), None, None);
        Assert.Equal(AutoBackupState.Done, end.State);
        return end.News!;
    }

    private void MakeSeeds(FakeLoadoutBay bay, int from, int to)
    {
        for (var seed = from; seed <= to; seed++)
        {
            _clock.Now = _clock.Now.AddHours(1);
            Assert.False(_backups.BackUp(Save(seed), Slot(bay), Title).Same);
        }
    }

    // The seeds of the card's backups, newest first, the first last.
    private List<int> Seeds(FakeLoadoutBay bay) => SeedsOf(_backups.Of(Kh2, Slot(bay)));
}
