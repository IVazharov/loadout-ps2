using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// A backup put on its own card by a job that was cut as it wrote (fix round 9c's R1): whatever the next Connect's question is
/// answered, and after the automatic backup that follows, the backup is still on this PC and can be restored. Through the real
/// runner, <see cref="RealCard"/>, <see cref="CardPutRight"/> and <see cref="AutoBackup"/>, over a fake Loadout Bay.
/// </summary>
public sealed class CutRestoreTests : IDisposable
{
    // Another save on the card, which proves to the put-right the card the cut job wrote to (final review A's C1).
    private static readonly SaveContent OtherSave = CardFixtureBuilder.Save(CardFixtureBuilder.Save2, "Loadout test 2", ("icon.sys", 964));

    private const string Host = "127.0.0.1";
    private const string Kh2 = "BASLUS-21005KH2S00";
    private const string Title = "KINGDOM HEARTS II";

    private static readonly DateTimeOffset Start = new(new DateTime(2026, 11, 28, 9, 0, 0, DateTimeKind.Local));

    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-cut-restore-").FullName;
    private readonly StillClock _clock = new(Start);
    private readonly SaveBackupStore _store;
    private readonly CardJobs _jobs;
    private readonly SaveBackups _backups;

    public CutRestoreTests()
    {
        _store = new SaveBackupStore(Path.Combine(_root, "data", "loadout.sqlite"));
        _jobs = new CardJobs(_store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(_store, _jobs, () => Path.Combine(_root, "PS2 Saves"), _ => null, _clock);
    }

    public void Dispose() => TempDirectory.Delete(_root);

    [Theory]
    [InlineData("Restore…", true)]
    [InlineData("Restore…", false)]
    [InlineData("Copy to…", true)]
    [InlineData("Copy to…", false)]
    [InlineData("Add from a file…", true)]
    [InlineData("Add from a file…", false)]
    public async Task ABackupWhoseWriteWasCutIsStillThereWhateverTheQuestionIsAnswered(string job, bool delete)
    {
        // Seven backups; the card holds a newer save, not backed up yet; the fifth newest goes back, and the connection is lost
        // at its second file.
        var card = new FakeCard().WithSave(OtherSave).WithSave(Save(50));
        using var bay = CardBay(card);
        MakeSeeds(bay, 1, 7);
        await CutAsync(bay, job, seed: 3);
        Assert.Contains(3, Seeds(bay));

        // The next Connect asks, and says what Loadout has.
        var finding = Assert.Single(await FindAsync(bay));
        Assert.Contains("is backed up on this PC", finding.Question!.Body, StringComparison.Ordinal);
        await CardPutRight.ResolveAsync(finding, delete, Connect(bay), _jobs, _backups, None);
        Assert.Contains(3, Seeds(bay));

        // Then the same Connect's automatic backup.
        await BackUpAutomaticallyAsync(bay);
        Assert.Equal([50, 7, 6, 5, 4, 3, 1], Seeds(bay));
        Assert.Empty(_jobs.OpenForConsole(Key(bay)));

        // And it goes back, when the user tries again.
        var chosen = OfSeed(bay, 3);
        var read = await ReadAsync(bay);
        var news = await Runner().RunAsync(new RestoreChoice(Target(bay, read), chosen), _ => throw new InvalidOperationException("No question was expected."), new InlineProgress<CardNews>(_ => { }), None);
        Assert.Equal(CardNewsKind.Ok, news.Kind);
        Assert.Equal(Save(3).ContentHash, card.Contents().Folders.Single(save => save.Folder == Kh2).ContentHash);
    }

    [Fact]
    public async Task WhileTheQuestionCanBeAskedNoBackupTakesTheOneItNames()
    {
        var card = new FakeCard().WithSave(OtherSave).WithSave(Save(50));
        using var bay = CardBay(card);
        MakeSeeds(bay, 1, 7);
        await CutAsync(bay, "Restore…", seed: 3);

        // Two more of the save backed up from that card before the question is answered, as a swapped card's would be.
        MakeSeeds(bay, 60, 61);
        Assert.Equal([61, 60, 50, 7, 6, 3, 1], Seeds(bay));

        // Once the record is closed, it goes as any other.
        var finding = Assert.Single(await FindAsync(bay));
        await CardPutRight.ResolveAsync(finding, confirmed: false, Connect(bay), _jobs, _backups, None);
        MakeSeeds(bay, 62, 62);
        Assert.Equal([62, 61, 60, 50, 7, 1], Seeds(bay));
    }

    [Fact]
    public void ABackupThatMayBeIncompletePushesNoneOut()
    {
        using var bay = CardBay(new FakeCard());
        MakeSeeds(bay, 1, 7);
        _backups.Keep(OfSeed(bay, 3), keep: true);
        MakeSeeds(bay, 8, 8);
        _backups.Keep(OfSeed(bay, 3), keep: false);
        Assert.Equal([8, 7, 6, 5, 4, 3, 1], Seeds(bay));

        _backups.MarkIncomplete(Save(90));
        MakeSeeds(bay, 90, 90);
        Assert.Equal([90, 8, 7, 6, 5, 4, 3, 1], Seeds(bay));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWholeSaveBackedUpAlreadyIsntBackedUpAgainForAnIncompleteOneSince(bool automatic)
    {
        using var bay = CardBay(new FakeCard());
        MakeSeeds(bay, 1, 7);
        _backups.MarkIncomplete(Save(90));
        MakeSeeds(bay, 90, 90);
        var newest = OfSeed(bay, 7);

        Assert.Equal(new BackupOutcome(true, newest.File), Again(7));
        Assert.Equal([7, 90, 6, 5, 4, 3, 1], Seeds(bay));

        // Copied to the other card, the automatic backup doesn't keep it twice (G5).
        if (automatic)
        {
            Assert.True(_backups.BackUpUnlessKept(Save(7), CardSource.OfSlot(Key(bay), 1), null).Same);
        }

        // An incomplete one backed up already isn't again either, nor an older whole one (J2), and a changed whole one is.
        Assert.True(Again(90).Same);
        Assert.True(Again(6).Same);
        Assert.False(Again(8).Same);

        BackupOutcome Again(int seed) =>
            automatic ? _backups.BackUpUnlessKept(Save(seed), Slot(bay), null) : _backups.BackUp(Save(seed), Slot(bay), null);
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

    private CardJobRunner Runner() => new(_backups, _jobs, new OperationLog(), _clock);

    private RealCard Real(FakeLoadoutBay bay, CardRead read) => new(Connect(bay), 0, Slot(bay), _jobs, () => read);

    private CardTarget Target(FakeLoadoutBay bay, CardRead read) => new(Real(bay, read), read, "Memory card 1", null, []);

    // The backup of this seed put on its own card by this job, the connection lost at the second file's write.
    private async Task CutAsync(FakeLoadoutBay bay, string job, int seed)
    {
        var chosen = OfSeed(bay, seed);
        var to = Target(bay, await ReadAsync(bay));
        var row = CardActions.BackupRow(_backups.AllSaves().Single()) with { ContentHash = chosen.ContentHash };
        CardChoice choice = job switch
        {
            "Restore…" => new RestoreChoice(to, chosen),
            "Copy to…" => new CopyChoice(new CopyFrom(null, _backups), to, [row], DeleteAfter: false) { Backup = chosen },
            _ => new AddChoice(to, [SaveFileReader.ReadFile(chosen.File).Save!]),
        };
        bay.HangUpOn = (BayWire.CommandPathWrite, bay.Commands.Count(command => command == BayWire.CommandPathWrite) + 2);

        var news = await Runner().RunAsync(choice, _ => throw new InvalidOperationException("No question was expected."), new InlineProgress<CardNews>(_ => { }), None);

        Assert.Equal(CardNewsKind.Error, news.Kind);
        Assert.Single(_jobs.OpenForConsole(Key(bay)));
        bay.HangUpOn = null;
    }

    // The next Connect's look at what was cut.
    private async Task<IReadOnlyList<CardFinding>> FindAsync(FakeLoadoutBay bay)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await CardPutRight.FindAsync(client, await client.GetConsoleInfoAsync(), _jobs, _backups, None);
    }

    private async Task BackUpAutomaticallyAsync(FakeLoadoutBay bay)
    {
        var read = await ReadAsync(bay);
        _clock.Now = _clock.Now.AddHours(1);
        var end = await AutoBackup.RunAsync(
            new AutoBackupRun(Key(bay), "849098096", "sign1", null), [(Real(bay, read), read)], _backups, _store, _ => null, _clock, new InlineProgress<CardNews>(_ => { }), None, None);
        Assert.Equal(AutoBackupState.Done, end.State);
    }

    private void MakeSeeds(FakeLoadoutBay bay, int from, int to)
    {
        for (var seed = from; seed <= to; seed++)
        {
            _clock.Now = _clock.Now.AddHours(1);
            Assert.False(_backups.BackUp(Save(seed), Slot(bay), Title).Same);
        }
    }

    private SaveBackupRecord OfSeed(FakeLoadoutBay bay, int seed) => _backups.Of(Kh2, Slot(bay)).Single(record => record.ContentHash == Save(seed).ContentHash);

    // The seeds of the card's whole saves backed up that read, newest first, the first last; a part a cut left has no data file.
    private List<int> Seeds(FakeLoadoutBay bay) =>
    [
        .. _backups.Of(Kh2, Slot(bay)).Where(record => record.Usable)
            .Select(record => _backups.Read(record).Files)
            .Where(files => files.Count == 2)
            .Select(files => (int)files[1].Data[0]),
    ];
}
