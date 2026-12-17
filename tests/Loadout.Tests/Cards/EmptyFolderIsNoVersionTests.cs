using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// A folder with no files is never a version of a save (task 18's fix round 10c, the review of fix round 10a's C1): a cut
/// during a save's first file leaves its folder empty, and no backup takes that for a version, counts it among the newest 5,
/// or lets it push a real one out. Tester J's cut restores through the real runner, <see cref="RealCard"/>,
/// <see cref="CardPutRight"/> and <see cref="AutoBackup"/>, over a fake Loadout Bay (the reviewer's probe).
/// </summary>
public sealed class EmptyFolderIsNoVersionTests : IDisposable
{
    // Another save on the card, which proves to the put-right the card the cut job wrote to (final review A's C1).
    private static readonly SaveContent OtherSave = CardFixtureBuilder.Save(CardFixtureBuilder.Save2, "Loadout test 2", ("icon.sys", 964));

    private const string Host = "127.0.0.1";
    private const string Kh2 = "BASLUS-21005KH2S00";

    private static readonly DateTimeOffset Start = new(new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Local));

    private static readonly CancellationToken None = CancellationToken.None;

    // The versions kept once 7 is backed up after 1 (the first) to 6: the newest 5 and the first.
    private static readonly int[] Kept = [7, 6, 5, 4, 3, 1];

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-empty-folder-").FullName;
    private readonly StillClock _clock = new(Start);
    private readonly SaveBackupStore _store;
    private readonly CardJobs _jobs;
    private readonly SaveBackups _backups;

    // The model: the whole versions backed up from the card or found backed up again, in order.
    private readonly List<int> _order = [];
    private readonly List<string> _problems = [];

    public EmptyFolderIsNoVersionTests()
    {
        _store = new SaveBackupStore(Path.Combine(_root, "data", "loadout.sqlite"));
        _jobs = new CardJobs(_store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(_store, _jobs, () => Path.Combine(_root, "PS2 Saves"), _ => null, _clock);
    }

    public void Dispose() => TempDirectory.Delete(_root);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TestersCutRestoresKeepEveryNewestVersionAlsoWhenACutLeavesTheFolderEmpty(int run4Cut)
    {
        // C1 of the review of fix round 10a: tester J's runs 1 to 4 as he did them, run 4 (Restore… of v5 over the kept
        // incomplete part) cut at its first file, which leaves the save's folder empty, or at its second. The automatic backup
        // before the answer took the empty folder for a whole version, and its trim deleted v4, the only copy of a version
        // among the newest 5. A folder with no files is no version: every newest version keeps a file, also after six more.
        var card = new FakeCard().WithSave(OtherSave).WithSave(Save(0));
        using var bay = CardBay(card);

        // Add from a file… of v1 … v6, each backing up the one it replaced.
        for (var v = 1; v <= 6; v++)
        {
            await AddAsync(bay, v);
            Note(v - 1);
            Check(bay, $"add {v}");
        }

        // Run 1: Restore… of v2 cut; Connect: question, automatic backup, "Delete it and restore the one before".
        await CutRestoreAsync(bay, 2);
        Note(6);
        Check(bay, "run 1 cut");
        var finding = Assert.Single(await FindAsync(bay));
        await AutoAsync(bay);
        Check(bay, "run 1 auto");
        await CardPutRight.ResolveAsync(finding, true, Connect(bay), _jobs, _backups, None);
        Check(bay, "run 1 answer");
        Assert.Equal(Save(6).ContentHash, OnCard(card));
        await RestoreAsync(bay, 2);
        Note(6);
        Check(bay, "run 1 restore again");
        await AutoAsync(bay);
        Note(2);
        Check(bay, "run 1 auto 2");

        // Run 2: Restore… of v3 cut; Keep it; Connect again; Restore… of v3 over the kept part.
        await CutRestoreAsync(bay, 3);
        Note(2);
        finding = Assert.Single(await FindAsync(bay));
        await AutoAsync(bay);
        await CardPutRight.ResolveAsync(finding, false, Connect(bay), _jobs, _backups, None);
        await AutoAsync(bay);
        Check(bay, "run 2 kept");
        await RestoreAsync(bay, 3);
        Check(bay, "run 2 restore over the part");
        await AutoAsync(bay);
        Note(3);
        Check(bay, "run 2 auto");

        // Run 3: Restore… of v5 cut; Esc (Keep it).
        await CutRestoreAsync(bay, 5);
        Note(3);
        finding = Assert.Single(await FindAsync(bay));
        await AutoAsync(bay);
        await CardPutRight.ResolveAsync(finding, false, Connect(bay), _jobs, _backups, None);
        Check(bay, "run 3");

        // Run 4: Restore… of v5 over the kept part, cut; "Delete it"; Restore… of v5.
        await CutRestoreAsync(bay, 5, request: run4Cut);
        Check(bay, "run 4 cut");
        var findings = await FindAsync(bay);
        await AutoAsync(bay);
        Check(bay, "run 4 auto before the answer");
        if (findings.Count == 1)
        {
            await CardPutRight.ResolveAsync(findings[0], true, Connect(bay), _jobs, _backups, None);
        }
        else
        {
            await DeleteAsync(bay);
        }

        Check(bay, "run 4 answer");
        await RestoreAsync(bay, 5);
        await AutoAsync(bay);
        Note(5);
        Check(bay, "run 4 done");

        // A new version, then each older one restored and found again, then new versions: never a newest-5 version lost.
        for (var v = 7; v <= 12; v++)
        {
            var was = OnCardSeed(card, before: true);
            await AddAsync(bay, v);
            Note(was);
            Check(bay, $"add {v}");
            var back = _order.AsEnumerable().Reverse().Distinct().Skip(2).First(seed => Usable(bay, seed));
            await RestoreAsync(bay, back);
            Note(v);
            await AutoAsync(bay);
            Note(back);
            Check(bay, $"restore {back}");
        }

        Assert.True(_problems.Count == 0, string.Join(" || ", _problems.Distinct()));

        // Each version once in the pickers.
        var versions = _backups.Versions(Kh2, Slot(bay));
        Assert.Equal(versions.Count, versions.Select(record => record.ContentHash).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void AFolderWithNoFilesIsKeptApartAndNeverPushesAVersionOut()
    {
        // Five versions and the first; an empty folder backed up is kept apart as incomplete, never the first, and trims none.
        var card = SaveBackupsTests.Card1;
        for (var seed = 1; seed <= 6; seed++)
        {
            _clock.Now = _clock.Now.AddHours(1);
            _backups.BackUp(Save(seed), card, null);
        }

        var empty = Save(9) with { Files = [] };
        Assert.True(_backups.IsIncomplete(empty));
        Assert.True(_backups.IsIncomplete(SaveContent.EmptyHash));
        _clock.Now = _clock.Now.AddHours(1);
        Assert.False(_backups.BackUp(empty, card, null).Same);
        var listed = _backups.Of(Kh2, card);
        Assert.Equal(7, listed.Count);
        Assert.True(Assert.Single(listed, record => record.ContentHash == empty.ContentHash).Incomplete);
        Assert.Equal(Save(1).ContentHash, Assert.Single(listed, record => record.IsFirst).ContentHash);

        // A new version then trims the oldest past the first, as with no empty folder: the newest 5 whole versions stay.
        _clock.Now = _clock.Now.AddHours(1);
        _backups.BackUp(Save(7), card, null);
        var whole = _backups.Of(Kh2, card).Where(record => !record.Incomplete).Select(record => record.ContentHash).ToList();
        Assert.Equal(Kept.Select(seed => Save(seed).ContentHash).ToList(), whole);

        // A folder holding only empty folders is no version either (and, a folder inside, never backed up on its own).
        Assert.True(_backups.IsIncomplete(Save(9) with { Files = [], Folders = [new SaveContent("DATA", 0x8427, default, default, [])] }));
    }

    [Fact]
    public void AnEmptyFolderRecordedBeforeNeverPushesAVersionOut()
    {
        // As dev.221 recorded it: an empty folder's backup as a whole version, the newest; then a new version.
        var card = SaveBackupsTests.Card1;
        for (var seed = 1; seed <= 6; seed++)
        {
            _clock.Now = _clock.Now.AddHours(1);
            _backups.BackUp(Save(seed), card, null);
        }

        var newest = _backups.Of(Kh2, card)[0];
        var file = Path.Combine(Path.GetDirectoryName(newest.File)!, "empty.psu");
        File.WriteAllBytes(file, SaveExport.PsuOf(Save(9) with { Files = [] }));
        _clock.Now = _clock.Now.AddHours(1);
        _store.AddBackup(newest with { File = file, ContentHash = (Save(9) with { Files = [] }).ContentHash, Made = _clock.GetUtcNow(), Bytes = 0, FileSize = new FileInfo(file).Length });
        Assert.True(Assert.Single(_backups.Of(Kh2, card), record => record.File == file).Incomplete);

        _clock.Now = _clock.Now.AddHours(1);
        _backups.BackUp(Save(7), card, null);
        var whole = _backups.Of(Kh2, card).Where(record => !record.Incomplete).Select(record => record.ContentHash).ToList();
        Assert.Equal(Kept.Select(seed => Save(seed).ContentHash).ToList(), whole);
    }

    private void Note(int seed) => _order.Add(seed);

    private void Check(FakeLoadoutBay bay, string at)
    {
        var listed = _backups.Of(Kh2, Slot(bay));
        var newest = _order.AsEnumerable().Reverse().Distinct().Take(5).Append(0).ToList();
        foreach (var version in newest)
        {
            if (!listed.Any(record => record.ContentHash == Save(version).ContentHash && record.Usable && !record.Incomplete))
            {
                _problems.Add($"{at}: version {version} (newest 5 {string.Join(",", newest)}) has no file; there: {string.Join(",", Seeds(bay))}; order {string.Join(",", _order)}");
            }
        }
    }

    private bool Usable(FakeLoadoutBay bay, int seed) => _backups.Of(Kh2, Slot(bay)).Any(record => record.ContentHash == Save(seed).ContentHash && record.Usable && !record.Incomplete);

    private static string OnCard(FakeCard card) => card.Contents().Folders.Single(save => save.Folder == Kh2).ContentHash;

    private static int OnCardSeed(FakeCard card, bool before) =>
        Enumerable.Range(0, 20).FirstOrDefault(seed => Save(seed).ContentHash == OnCard(card));

    private static SaveContent Save(int seed) => SaveBackupsTests.Kh2Save(seed, Start.UtcDateTime.AddMinutes(seed));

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

    private async Task AddAsync(FakeLoadoutBay bay, int seed)
    {
        _clock.Now = _clock.Now.AddMinutes(1);
        var news = await Runner().RunAsync(new AddChoice(Target(bay, await ReadAsync(bay)), [Save(seed)]), _ => Task.FromResult<int?>(0), new InlineProgress<CardNews>(_ => { }), None);
        Assert.Equal(CardNewsKind.Ok, news.Kind);
    }

    private async Task RestoreAsync(FakeLoadoutBay bay, int seed)
    {
        _clock.Now = _clock.Now.AddMinutes(1);
        var chosen = _backups.Versions(Kh2, Slot(bay)).First(record => record.ContentHash == Save(seed).ContentHash && record.Usable);
        var news = await Runner().RunAsync(new RestoreChoice(Target(bay, await ReadAsync(bay)), chosen), _ => Task.FromResult<int?>(0), new InlineProgress<CardNews>(_ => { }), None);
        Assert.True(news.Kind == CardNewsKind.Ok, news.Headline + " / " + news.Detail);
    }

    private async Task CutRestoreAsync(FakeLoadoutBay bay, int seed, int request = 2)
    {
        _clock.Now = _clock.Now.AddMinutes(1);
        var chosen = _backups.Versions(Kh2, Slot(bay)).First(record => record.ContentHash == Save(seed).ContentHash && record.Usable);
        var to = Target(bay, await ReadAsync(bay));
        bay.HangUpOn = (BayWire.CommandPathWrite, bay.Commands.Count(command => command == BayWire.CommandPathWrite) + request);
        var news = await Runner().RunAsync(new RestoreChoice(to, chosen), _ => Task.FromResult<int?>(0), new InlineProgress<CardNews>(_ => { }), None);
        bay.HangUpOn = null;
        Assert.Equal(CardNewsKind.Error, news.Kind);
    }

    private async Task DeleteAsync(FakeLoadoutBay bay)
    {
        _clock.Now = _clock.Now.AddMinutes(1);
        var read = await ReadAsync(bay);
        var row = read.Saves.Single(each => each.Folder == Kh2);
        var news = await Runner().RunAsync(new DeleteChoice(Target(bay, read), [row], []), _ => Task.FromResult<int?>(0), new InlineProgress<CardNews>(_ => { }), None);
        Assert.Equal(CardNewsKind.Ok, news.Kind);
    }

    private async Task<IReadOnlyList<CardFinding>> FindAsync(FakeLoadoutBay bay)
    {
        _clock.Now = _clock.Now.AddMinutes(1);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await CardPutRight.FindAsync(client, await client.GetConsoleInfoAsync(), _jobs, _backups, None);
    }

    private async Task AutoAsync(FakeLoadoutBay bay)
    {
        var read = await ReadAsync(bay);
        _clock.Now = _clock.Now.AddMinutes(1);
        var end = await AutoBackup.RunAsync(
            new AutoBackupRun(Key(bay), "849098096", "sign1", null), [(Real(bay, read), read)], _backups, _store, _ => null, _clock, new InlineProgress<CardNews>(_ => { }), None, None);
        Assert.Equal(AutoBackupState.Done, end.State);
    }

    private List<string> Seeds(FakeLoadoutBay bay) =>
    [
        .. _backups.Of(Kh2, Slot(bay)).Select(record =>
            !record.Usable ? "x" : record.Incomplete ? "i" : (record.IsFirst ? "F" : record.Kept ? "K" : string.Empty) + (Enumerable.Range(0, 20).Where(seed => Save(seed).ContentHash == record.ContentHash).Select(seed => seed.ToString(System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault() ?? "?" + record.ContentHash[..6] + "/" + _backups.Read(record).Files.Count + "files")),
    ];
}
