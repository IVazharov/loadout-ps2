using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The automatic backup (AutoBackup): asked once per PS2 that gives its console key and holds a save, never while Loadout
/// Bay installs; run at a Connect after Loadout Bay was started again or a card changed (a null sign or start is "can't
/// tell", and runs); copying only new or changed saves; giving way between two saves and going on without reading the done
/// ones again; Cancel; a failed save as a Warn while the rest go on; what it records, and only once it finished; its texts;
/// and no news or misuse message holding the console's key.
/// </summary>
public sealed class AutoBackupTests : IDisposable
{
    // The console's key (a SHA-256 in lower-case hex), which no news may hold.
    private const string Key = "c0ffee5eedc0ffee5eedc0ffee5eedc0ffee5eedc0ffee5eedc0ffee5eedc0ff";

    private const string OtherKey = "beefbeefbeefbeefbeefbeefbeefbeefbeefbeefbeefbeefbeefbeefbeefbeef";

    private const string Started = "849098096";

    private const string Kh2Folder = "BASLUS-21005KH2S00";

    private const string FfxFolder = "BASLUS-20312FFX00";

    private const string Sh2Folder = "BASLUS-20228SH2";

    private const string Dq8Folder = "BASLUS-21207DQ8";

    private const string Kh2 = "KINGDOM HEARTS II";

    private const string Ffx = "FINAL FANTASY X";

    private const string Sh2 = "SILENT HILL 2";

    private const string Dq8 = "DRAGON QUEST VIII";

    private static readonly CardSource Card1 = new(CardSourceKind.Ps2Slot, Key + "|1", "Memory card 1", "Memory card 1", "memory card 1");

    private static readonly CardSource Card2 = new(CardSourceKind.Ps2Slot, Key + "|2", "Memory card 2", "Memory card 2", "memory card 2");

    private static readonly CardSource OplKh2 =
        new(CardSourceKind.OplOnHdd, Key + "|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II");

    private static readonly DateTime Saved = Local(2026, 11, 27, 14, 5).UtcDateTime;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-auto-backup-").FullName;

    private readonly StillClock _clock = new(Local(2026, 11, 28, 14, 5));

    private readonly List<CardNews> _told = [];

    private readonly SaveBackupStore _store;

    private readonly CardJobs _jobs;

    private readonly SaveBackups _backups;

    public AutoBackupTests()
    {
        _store = new SaveBackupStore(Path.Combine(_root, "data", "loadout.sqlite"));
        _jobs = new CardJobs(_store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(_store, _jobs, () => Path.Combine(_root, "PS2 Saves"), Titles, _clock);
    }

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void ItIsAskedOnceForEachPs2()
    {
        var read = Read(Cards(Save(Kh2Folder, Kh2)));

        // Never met, or met and not answered: asked.
        Assert.True(AutoBackup.ShouldAsk(null, Info(), read, oplCardHoldsSave: false, installing: false));
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        Assert.True(AutoBackup.ShouldAsk(_store.Answer(Key), Info(), read, oplCardHoldsSave: false, installing: false));

        // A second Connect, with an answer of either kind, doesn't ask.
        _store.SetAnswer(Key, true);
        Assert.False(AutoBackup.ShouldAsk(_store.Answer(Key), Info(), read, oplCardHoldsSave: false, installing: false));
        _store.SetAnswer(Key, false);
        Assert.False(AutoBackup.ShouldAsk(_store.Answer(Key), Info(), read, oplCardHoldsSave: false, installing: false));

        // Another PS2 is asked for itself.
        Assert.True(AutoBackup.ShouldAsk(_store.Answer(OtherKey), Info(OtherKey), Read(Cards(Save(Kh2Folder, Kh2)), OtherKey), oplCardHoldsSave: false, installing: false));
    }

    [Fact]
    public void ItIsNotAskedWithoutAConsoleKeyWithNoSavesAnywhereOrWhileInstallingAndIsWhenOnlyAnOplCardHoldsOne()
    {
        var withSave = Read(Cards(Save(Kh2Folder, Kh2)));

        // A Loadout Bay that gives no console_id=.
        Assert.False(AutoBackup.ShouldAsk(null, Info(key: null), withSave with { ConsoleKey = null }, oplCardHoldsSave: true, installing: false));

        // No save on a memory card, and none on OPL's cards; memory cards that hold no card, or one that can't be read.
        var none = Read([Empty(CardState.Ready), Empty(CardState.NoCard)]);
        Assert.False(AutoBackup.ShouldAsk(null, Info(), none, oplCardHoldsSave: false, installing: false));
        Assert.False(AutoBackup.ShouldAsk(null, Info(), Read([Empty(CardState.CantRead), Empty(CardState.PlayStation)]), oplCardHoldsSave: false, installing: false));

        // While Loadout Bay installs a game.
        Assert.False(AutoBackup.ShouldAsk(null, Info(), withSave, oplCardHoldsSave: true, installing: true));

        // Only an OPL card on the hard disk holds a save.
        Assert.True(AutoBackup.ShouldAsk(null, Info(), none, oplCardHoldsSave: true, installing: false));
        Assert.True(AutoBackup.ShouldAsk(null, Info(), withSave, oplCardHoldsSave: false, installing: false));
    }

    [Fact]
    public void ItRunsAfterANewBayStartANullOneOrAChangedOrUnreadableCardSignAndNotAfterAnF5WithNeither()
    {
        var answer = new ConsoleAnswer(Key, "192.168.77.2", _clock.Now, true, Started, "sign1", string.Empty, _clock.Now);
        var same = ("sign1", string.Empty);

        // F5 within the same run of Loadout Bay, the same cards.
        Assert.False(AutoBackup.ShouldRun(answer, Info(), same));

        // Loadout Bay started again, or a start Loadout can't tell.
        Assert.True(AutoBackup.ShouldRun(answer, Info(started: "849099999"), same));
        Assert.True(AutoBackup.ShouldRun(answer, Info(started: null), same));

        // A card put in, swapped or taken out, or one whose top folder can't be listed.
        Assert.True(AutoBackup.ShouldRun(answer, Info(), ("sign2", string.Empty)));
        Assert.True(AutoBackup.ShouldRun(answer, Info(), ("sign1", "sign3")));
        Assert.True(AutoBackup.ShouldRun(answer, Info(), (null, string.Empty)));
        Assert.True(AutoBackup.ShouldRun(answer, Info(), ("sign1", null)));

        // Can't tell now, as the last run couldn't either: it runs all the same.
        Assert.True(AutoBackup.ShouldRun(answer with { BayStarted = null }, Info(started: null), same));
        Assert.True(AutoBackup.ShouldRun(answer with { Card1Sign = null }, Info(), (null, string.Empty)));
        Assert.True(AutoBackup.ShouldRun(answer with { Card2Sign = null }, Info(), ("sign1", null)));

        // Never run before.
        Assert.True(AutoBackup.ShouldRun(answer with { BayStarted = null, Card1Sign = null, Card2Sign = null, LastRun = null }, Info(), same));

        // Only with a yes, and only with a console key.
        Assert.False(AutoBackup.ShouldRun(answer with { AutoBackup = false }, Info(started: "849099999"), (null, null)));
        Assert.False(AutoBackup.ShouldRun(answer with { AutoBackup = null }, Info(started: "849099999"), (null, null)));
        Assert.False(AutoBackup.ShouldRun(answer, Info(key: null, started: "849099999"), (null, null)));
    }

    [Fact]
    public async Task ItCopiesOnlyNewOrChangedSavesAndRecordsWhatItSaw()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        _store.SetAnswer(Key, true);
        var card1 = new FakeCard(Card1);
        card1.Saves.AddRange([Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx)]);
        var card2 = new FakeCard(Card2);
        card2.Saves.Add(Save(Sh2Folder, Sh2));

        // The first run, on 20 Nov 2026: each save is new.
        _clock.Now = Local(2026, 11, 20, 21, 30);
        var end = await RunAsync(new AutoBackupRun(Key, Started, "sign1", "sign2"), card1, card2);
        Assert.Equal(new AutoBackupEnd(AutoBackupState.Done, new CardNews(CardNewsKind.Ok, "The PS2's saves are backed up", "3 new or changed, today at 21:30. Backups on this PC has them.")), end);
        Assert.Equal(
            [
                Busy("memory card 1", 1, 3),
                Busy("memory card 1", 2, 3),
                Busy("memory card 2", 3, 3),
            ],
            _told.Distinct());
        Assert.Equal(
            new ConsoleAnswer(Key, "192.168.77.2", Local(2026, 11, 28, 14, 5), true, Started, "sign1", "sign2", Local(2026, 11, 20, 21, 30)),
            _store.Answer(Key));
        Assert.False(AutoBackup.ShouldRun(_store.Answer(Key)!, Info(), ("sign1", "sign2")));

        // Loadout Bay started again; FINAL FANTASY X was played since: only it is copied.
        _clock.Now = Local(2026, 11, 28, 14, 5);
        card1.Saves[1] = Save(FfxFolder, Ffx, seed: 1);
        end = await RunAsync(new AutoBackupRun(Key, "849099999", "sign1", "sign2"), card1, card2);
        Assert.Equal(new CardNews(CardNewsKind.Ok, "The PS2's saves are backed up", "1 new or changed, today at 14:05. Backups on this PC has it."), end.News);
        Assert.Equal(2, _backups.Of(FfxFolder, Card1).Count);
        Assert.Single(_backups.Of(Kh2Folder, Card1));
        Assert.Single(_backups.Of(Sh2Folder, Card2));

        // And again with nothing played: nothing is copied, since the last run.
        _clock.Now = Local(2026, 11, 30, 9, 0);
        end = await RunAsync(new AutoBackupRun(Key, "849100000", "sign1", "sign2"), card1, card2);
        Assert.Equal(new AutoBackupEnd(AutoBackupState.Done, new CardNews(CardNewsKind.Ok, "The PS2's saves are backed up", "Nothing new or changed since 28 Nov 2026.")), end);
        Assert.Equal("849100000", _store.Answer(Key)?.BayStarted);
        Assert.Equal(Local(2026, 11, 30, 9, 0), _store.Answer(Key)?.LastRun);
    }

    [Fact]
    public async Task ASaveKnownIncompleteIsBackedUpMarkedAndPushesOutNoBackup()
    {
        // The review of fix round 7a's I1: what a copy cut short left, kept on the card, is backed up marked as it may be
        // incomplete, so nothing is left out silently; it is never counted among the save's newest 5 nor its first, so it
        // pushes out no whole backup, and the news says so once, never that all the saves are backed up.
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        _store.SetAnswer(Key, true);
        for (var seed = 1; seed <= 6; seed++)
        {
            _clock.Now = Local(2026, 11, 20 + seed, 9, 0);
            _backups.BackUp(Save(Kh2Folder, Kh2, seed) with { Modified = _clock.Now.UtcDateTime }, Card1, null);
        }

        var whole = _backups.Of(Kh2Folder, Card1).Select(backup => backup.File).ToList();
        Assert.Equal(6, whole.Count);
        _clock.Now = Local(2026, 11, 28, 14, 5);
        var part = Save(Kh2Folder, Kh2, seed: 9);
        _backups.MarkIncomplete(part);
        var card1 = new FakeCard(Card1);
        card1.Saves.AddRange([part, Save(FfxFolder, Ffx)]);

        var end = await RunAsync(new AutoBackupRun(Key, Started, "sign1", "sign2"), card1);

        Assert.Equal(
            new AutoBackupEnd(
                AutoBackupState.Done,
                new CardNews(CardNewsKind.Info, "1 save may be incomplete, so it's kept apart", "The others are backed up. 1 new or changed, today at 14:05. Backups on this PC has it.")),
            end);
        var kept = _backups.Of(Kh2Folder, Card1);
        Assert.Equal(7, kept.Count);
        Assert.All(whole, file => Assert.Contains(kept, backup => backup.File == file));
        var marked = Assert.Single(kept, backup => backup.Incomplete);
        Assert.Equal((part.ContentHash, false), (marked.ContentHash, marked.IsFirst));
        Assert.Single(_backups.Of(FfxFolder, Card1));

        // The next run copies it no more, and still says it.
        _clock.Now = Local(2026, 11, 30, 9, 0);
        end = await RunAsync(new AutoBackupRun(Key, "849100000", "sign1", "sign2"), card1);
        Assert.Equal(new CardNews(CardNewsKind.Info, "1 save may be incomplete, so it's kept apart", "The others are backed up. Nothing new or changed since 28 Nov 2026."), end.News);
        Assert.Equal(7, _backups.Of(Kh2Folder, Card1).Count);

        // With a save that couldn't be backed up, its Warn says it once too, last.
        card1.Saves.Add(Save(Sh2Folder, Sh2));
        card1.ReadProblems[FfxFolder] = "Loadout Bay couldn't read it.";
        end = await RunAsync(new AutoBackupRun(Key, "849100001", "sign1", "sign2"), card1);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "1 save couldn't be backed up",
                "FINAL FANTASY X on memory card 1: Loadout Bay couldn't read it. The others are. 1 save may be incomplete, so it's kept apart."),
            end.News);

        // The review of fix round 8's Minor 1: with no other save on the card, no news says that others are backed up.
        var alone = new FakeCard(Card1);
        alone.Saves.Add(part);
        end = await RunAsync(new AutoBackupRun(Key, "849100002", "sign1", "sign2"), alone);
        Assert.Equal((CardNewsKind.Info, "1 save may be incomplete, so it's kept apart"), (end.News!.Kind, end.News.Headline));
        Assert.StartsWith("Nothing new or changed since ", end.News.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ItCoversOplsCardsReadingThoseNotReadYetAndSkipsSlotsWithoutACard()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var card1 = new FakeCard(Card1) { State = CardState.NoCard };
        var opl = new FakeCard(OplKh2);
        opl.Saves.Add(Save(Kh2Folder, Kh2));

        var end = await AutoBackup.RunAsync(
            new AutoBackupRun(Key, Started, string.Empty, string.Empty),
            [(card1, card1.Read()), (opl, null)],
            _backups,
            _store,
            Titles,
            _clock,
            new InlineProgress<CardNews>(_told.Add),
            CancellationToken.None,
            CancellationToken.None);

        Assert.Equal(AutoBackupState.Done, end.State);
        Assert.Equal("1 new or changed, today at 14:05. Backups on this PC has it.", end.News?.Detail);
        Assert.Equal(1, opl.Looks);
        Assert.Single(_backups.Of(Kh2Folder, OplKh2));
        Assert.Equal(Busy("OPL's card for Kingdom Hearts II", 1, 1), Assert.Single(_told.Distinct()));
    }

    [Fact]
    public async Task ItGivesWayBetweenTwoSavesAndTheSameRunGoesOnWithoutReadingTheDoneOnesAgain()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var turn = new BayTurn();
        var card1 = new FakeCard(Card1);
        card1.Saves.AddRange([Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx), Save(Sh2Folder, Sh2)]);
        var card2 = new FakeCard(Card2);
        card2.Saves.Add(Save(Dq8Folder, Dq8));

        // An install asks for Loadout Bay while FINAL FANTASY X is being read: its Wanted is cancelled on the install's
        // thread, at once, and the run stops once that save is kept, before the next request.
        Task<IDisposable>? install = null;
        card1.BeforeRead = folder =>
        {
            if (folder == FfxFolder && install is null)
            {
                install = turn.TakeAsync(BayUse.Install, CancellationToken.None);
                Assert.False(install.IsCompleted);
            }
        };
        var run = new AutoBackupRun(Key, Started, "sign1", "sign2");
        var background = await turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        var end = await RunAsync(run, background.Wanted, CancellationToken.None, card1, card2);

        Assert.Equal(new AutoBackupEnd(AutoBackupState.GaveWay, CardTexts.AutoBackupGaveWay(null)), end);
        Assert.Equal(new CardNews(CardNewsKind.Info, "Backing up the PS2's saves waits", "Another page is using Loadout Bay; the saves are backed up when it's done."), end.News);
        Assert.Equal(new Dictionary<string, int> { [Kh2Folder] = 1, [FfxFolder] = 1 }, card1.Reads);
        Assert.Empty(card2.Reads);

        // What it did is kept whole, and nothing is recorded yet.
        Assert.True(Assert.Single(_backups.Of(Kh2Folder, Card1)).Usable);
        Assert.True(Assert.Single(_backups.Of(FfxFolder, Card1)).Usable);
        Assert.Empty(_backups.Of(Sh2Folder, Card1));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_root, "PS2 Saves"), "*", SearchOption.AllDirectories).Length);
        Assert.Null(_store.Answer(Key)?.LastRun);
        Assert.Null(_store.Answer(Key)?.BayStarted);

        // The install has its turn once the run lets go of its own.
        Assert.False(install!.IsCompleted);
        background.Dispose();
        Assert.True(install.IsCompletedSuccessfully);
        (await install).Dispose();

        // Loadout Bay is free again in this session: the same run goes on with the rest, and records once it finished.
        _told.Clear();
        background = await turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        end = await RunAsync(run, background.Wanted, CancellationToken.None, card1, card2);
        background.Dispose();

        Assert.Equal(new AutoBackupEnd(AutoBackupState.Done, new CardNews(CardNewsKind.Ok, "The PS2's saves are backed up", "4 new or changed, today at 14:05. Backups on this PC has them.")), end);
        Assert.Equal(new Dictionary<string, int> { [Kh2Folder] = 1, [FfxFolder] = 1, [Sh2Folder] = 1 }, card1.Reads);
        Assert.Equal(new Dictionary<string, int> { [Dq8Folder] = 1 }, card2.Reads);
        Assert.Equal([Busy("memory card 1", 3, 4), Busy("memory card 2", 4, 4)], _told.Distinct());
        var recorded = _store.Answer(Key)!;
        Assert.Equal((Started, "sign1", "sign2", _clock.Now), (recorded.BayStarted, recorded.Card1Sign, recorded.Card2Sign, recorded.LastRun!.Value));
        Assert.Null(turn.Holder);
    }

    [Fact]
    public async Task ItGivesWayAtOnceWhenWantedBeforeItStartsAndBeforeTheNextCard()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var card1 = new FakeCard(Card1);
        card1.Saves.Add(Save(Kh2Folder, Kh2));
        var card2 = new FakeCard(Card2);
        card2.Saves.Add(Save(Sh2Folder, Sh2));
        using var wanted = new CancellationTokenSource();

        // Wanted already: nothing is read.
        wanted.Cancel();
        var end = await RunAsync(new AutoBackupRun(Key, Started, "sign1", "sign2"), wanted.Token, CancellationToken.None, card1, card2);
        Assert.Equal(AutoBackupState.GaveWay, end.State);
        Assert.Empty(card1.Reads);
        Assert.Empty(card2.Reads);

        // Wanted as the last save of memory card 1 is read: memory card 2 isn't connected to.
        using var later = new CancellationTokenSource();
        card1.BeforeRead = _ => later.Cancel();
        end = await RunAsync(new AutoBackupRun(Key, Started, "sign1", "sign2"), later.Token, CancellationToken.None, card1, card2);
        Assert.Equal(AutoBackupState.GaveWay, end.State);
        Assert.Single(card1.Reads);
        Assert.Empty(card2.Reads);
        Assert.Equal(0, card2.Connects);
        Assert.Null(_store.Answer(Key)?.LastRun);
    }

    [Fact]
    public async Task ANewSessionsRunCopiesTheRest()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var card1 = new FakeCard(Card1);
        card1.Saves.AddRange([Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx), Save(Sh2Folder, Sh2)]);
        using var wanted = new CancellationTokenSource();
        card1.BeforeRead = folder =>
        {
            if (folder == FfxFolder)
            {
                wanted.Cancel();
            }
        };
        Assert.Equal(AutoBackupState.GaveWay, (await RunAsync(new AutoBackupRun(Key, Started, "sign1", string.Empty), wanted.Token, CancellationToken.None, card1)).State);

        // Loadout was closed; the next Connect's run reads every save again and copies the one left.
        card1.BeforeRead = null;
        var end = await RunAsync(new AutoBackupRun(Key, Started, "sign1", string.Empty), card1);

        Assert.Equal(new CardNews(CardNewsKind.Ok, "The PS2's saves are backed up", "1 new or changed, today at 14:05. Backups on this PC has it."), end.News);
        Assert.Equal(new Dictionary<string, int> { [Kh2Folder] = 2, [FfxFolder] = 2, [Sh2Folder] = 1 }, card1.Reads);
        Assert.Single(_backups.Of(Sh2Folder, Card1));
        Assert.Equal(_clock.Now, _store.Answer(Key)?.LastRun);
    }

    [Fact]
    public async Task CancelStopsItAndRecordsNothing()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var card1 = new FakeCard(Card1);
        card1.Saves.AddRange([Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx), Save(Sh2Folder, Sh2)]);
        using var cancel = new CancellationTokenSource();
        card1.BeforeRead = folder =>
        {
            if (folder == FfxFolder)
            {
                cancel.Cancel();
            }
        };

        var end = await RunAsync(new AutoBackupRun(Key, Started, "sign1", string.Empty), CancellationToken.None, cancel.Token, card1);

        Assert.Equal(new AutoBackupEnd(AutoBackupState.Cancelled, null), end);
        Assert.Single(_backups.Of(Kh2Folder, Card1));
        Assert.Empty(_backups.Of(FfxFolder, Card1));
        Assert.Empty(_backups.Of(Sh2Folder, Card1));
        Assert.Equal(new ConsoleAnswer(Key, "192.168.77.2", _clock.Now, null, null, null, null, null), _store.Answer(Key));

        // Cancelled before it starts: nothing is read.
        var card2 = new FakeCard(Card2);
        card2.Saves.Add(Save(Dq8Folder, Dq8));
        Assert.Equal(AutoBackupState.Cancelled, (await RunAsync(new AutoBackupRun(Key, Started, "sign1", string.Empty), CancellationToken.None, cancel.Token, card2)).State);
        Assert.Empty(card2.Reads);
    }

    [Fact]
    public async Task ASaveThatFailsOrHasAProblemIsAWarnAndTheRestGoOn()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var card1 = new FakeCard(Card1);
        card1.Saves.AddRange([Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx), Save(Sh2Folder, Sh2)]);
        card1.ReadProblems[FfxFolder] = "Loadout Bay couldn't read data.bin.";

        var end = await RunAsync(new AutoBackupRun(Key, Started, "sign1", string.Empty), card1);

        Assert.Equal(
            new AutoBackupEnd(
                AutoBackupState.Done,
                new CardNews(CardNewsKind.Warn, "1 save couldn't be backed up", "FINAL FANTASY X on memory card 1: Loadout Bay couldn't read data.bin. The others are.")),
            end);
        Assert.Single(_backups.Of(Kh2Folder, Card1));
        Assert.Single(_backups.Of(Sh2Folder, Card1));

        // It finished: what it saw is recorded, so an F5 doesn't read the cards again.
        Assert.Equal(_clock.Now, _store.Answer(Key)?.LastRun);

        // A save the read found with a problem is told, never read; one this PC can't keep is told with why.
        var card2 = new FakeCard(Card2);
        card2.Saves.AddRange([Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx), Save(Dq8Folder, Dq8)]);
        card2.Rows[Kh2Folder] = Row(card2.Saves[0]) with { Problem = CardTexts.HoldsFolder, HoldsFolder = true };
        _backups.AfterWrite = file =>
        {
            if (file.Contains("Final Fantasy X", StringComparison.Ordinal))
            {
                File.WriteAllBytes(file, [1, 2, 3]);
            }
        };

        end = await RunAsync(new AutoBackupRun(Key, "849099999", "sign1", "sign2"), card2);

        Assert.Equal(AutoBackupState.Done, end.State);
        Assert.Equal((CardNewsKind.Warn, "2 saves couldn't be backed up"), (end.News!.Kind, end.News.Headline));
        Assert.StartsWith("KINGDOM HEARTS II on memory card 2: " + CardTexts.HoldsFolder.TrimEnd('.') + ". FINAL FANTASY X on memory card 2: ", end.News?.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". The others are.", end.News?.Detail, StringComparison.Ordinal);
        Assert.Equal(new Dictionary<string, int> { [FfxFolder] = 1, [Dq8Folder] = 1 }, card2.Reads);
        Assert.Single(_backups.Of(Dq8Folder, Card2));
        Assert.Empty(_backups.Of(FfxFolder, Card2));

        // One save kept on this PC and one that failed there: recorded, as with the save's own problem.
        Assert.Equal("849099999", _store.Answer(Key)?.BayStarted);

        // Only a save that failed: no "The others are.".
        _backups.AfterWrite = null;
        var lone = new FakeCard(Card2);
        lone.Saves.Add(Save(Sh2Folder, Sh2));
        lone.ReadProblems[Sh2Folder] = "Loadout Bay couldn't read it.";
        end = await RunAsync(new AutoBackupRun(Key, "849100000", "sign1", "sign2"), lone);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "1 save couldn't be backed up", "SILENT HILL 2 on memory card 2: Loadout Bay couldn't read it."), end.News);

        // Nothing copied, but the save's problem isn't this PC's: recorded all the same.
        Assert.Equal("849100000", _store.Answer(Key)?.BayStarted);
    }

    [Fact]
    public async Task ACardThatFailsAsItIsReadIsToldAndTheRunIsNotRecorded()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var card1 = new FakeCard(Card1);
        card1.Saves.AddRange([Save(Kh2Folder, Kh2), Save(Sh2Folder, Sh2), Save(Dq8Folder, Dq8)]);
        card1.FailAt = folder => folder == Sh2Folder ? new LoadoutBayException("Loadout Bay didn't answer.") : null;
        var card2 = new FakeCard(Card2);
        card2.Saves.Add(Save(FfxFolder, Ffx));

        var end = await RunAsync(new AutoBackupRun(Key, Started, "sign1", "sign2"), card1, card2);

        Assert.Equal(
            new AutoBackupEnd(
                AutoBackupState.Done,
                new CardNews(CardNewsKind.Warn, "2 saves couldn't be backed up", "Loadout couldn't read memory card 1: Loadout Bay didn't answer. The others are.")),
            end);
        Assert.Single(_backups.Of(Kh2Folder, Card1));
        Assert.Single(_backups.Of(FfxFolder, Card2));

        // It didn't finish: the next Connect runs it again.
        Assert.Null(_store.Answer(Key)?.LastRun);
        Assert.True(AutoBackup.ShouldRun(_store.Answer(Key)! with { AutoBackup = true }, Info(), ("sign1", "sign2")));

        // A card swapped while it was read is one such card too.
        card1.FailAt = folder => folder == Kh2Folder ? new CardChangedException(CardTexts.SwappedWhileRead(0)) : null;
        end = await RunAsync(new AutoBackupRun(Key, Started, "sign1", "sign2"), card1);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "3 saves couldn't be backed up", CardTexts.CardNotRead("memory card 1", CardTexts.SwappedWhileRead(0))), end.News);
        Assert.Null(_store.Answer(Key)?.LastRun);

        // A connection lost for good: each card is told once, after the saves that failed on their own.
        var lost = new LoadoutBayException("The connection to Loadout Bay was lost.");
        card1.FailAt = folder => folder == Sh2Folder ? lost : null;
        card1.ReadProblems[Kh2Folder] = "Loadout Bay couldn't read data.bin.";
        card2.FailAt = _ => lost;
        end = await RunAsync(new AutoBackupRun(Key, Started, "sign1", "sign2"), card1, card2);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "4 saves couldn't be backed up",
                "KINGDOM HEARTS II on memory card 1: Loadout Bay couldn't read data.bin. Loadout couldn't read memory card 1: The connection to Loadout Bay was lost. Loadout couldn't read memory card 2: The connection to Loadout Bay was lost."),
            end.News);
    }

    [Fact]
    public async Task OplsCardReadWholeIsCopiedThroughAndGoingOnReadsItNoMore()
    {
        // OPL's card on the hard disk is read whole over its own connection before any save is handed over: a page that
        // asks meanwhile has waited out that read already, so its saves are all copied, and the run gives way before the
        // next card. Going on, the card isn't read again.
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var opl = new FakeCard(OplKh2);
        opl.Saves.AddRange([Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx), Save(Sh2Folder, Sh2)]);
        var card1 = new FakeCard(Card1);
        card1.Saves.Add(Save(Dq8Folder, Dq8));
        using var wanted = new CancellationTokenSource();
        opl.BeforeRead = folder =>
        {
            if (folder == FfxFolder)
            {
                wanted.Cancel();
            }
        };
        var run = new AutoBackupRun(Key, Started, "sign1", string.Empty);

        var end = await AutoBackup.RunAsync(run, [(opl, null), (card1, card1.Read())], _backups, _store, Titles, _clock, new InlineProgress<CardNews>(_told.Add), wanted.Token, CancellationToken.None);

        Assert.Equal(AutoBackupState.GaveWay, end.State);
        Assert.Equal(new Dictionary<string, int> { [Kh2Folder] = 1, [FfxFolder] = 1, [Sh2Folder] = 1 }, opl.Reads);
        Assert.Equal((1, 1), (opl.Looks, opl.WholeReads));
        Assert.Empty(card1.Reads);
        Assert.Equal(0, card1.Connects);

        // Going on: OPL's card isn't listed or read again.
        _told.Clear();
        end = await AutoBackup.RunAsync(run, [(opl, null), (card1, card1.Read())], _backups, _store, Titles, _clock, new InlineProgress<CardNews>(_told.Add), CancellationToken.None, CancellationToken.None);

        Assert.Equal(new AutoBackupEnd(AutoBackupState.Done, new CardNews(CardNewsKind.Ok, "The PS2's saves are backed up", "4 new or changed, today at 14:05. Backups on this PC has them.")), end);
        Assert.Equal((1, 1), (opl.Looks, opl.WholeReads));
        Assert.Equal(new Dictionary<string, int> { [Dq8Folder] = 1 }, card1.Reads);
        Assert.Equal([Busy("memory card 1", 4, 4)], _told.Distinct());
        Assert.Equal(_clock.Now, _store.Answer(Key)?.LastRun);
    }

    [Fact]
    public async Task ARunWhoseSavesThatNeededCopyingAllFailedOnThisPcIsNotRecorded()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var folder = "PS2 Saves";
        var backups = new SaveBackups(_store, _jobs, () => folder, Titles, _clock);
        var card1 = new FakeCard(Card1);
        card1.Saves.AddRange([Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx)]);
        Task<AutoBackupEnd> RunOnceAsync() => AutoBackup.RunAsync(
            new AutoBackupRun(Key, Started, "sign1", string.Empty),
            [(card1, card1.Read())],
            backups,
            _store,
            Titles,
            _clock,
            new InlineProgress<CardNews>(_told.Add),
            CancellationToken.None,
            CancellationToken.None);

        // The saves folder can't be written (here, it isn't a full path): nothing is kept, and the next Connect tries again.
        var end = await RunOnceAsync();
        Assert.Equal((CardNewsKind.Warn, "2 saves couldn't be backed up"), (end.News!.Kind, end.News.Headline));
        Assert.DoesNotContain("The others are.", end.News.Detail, StringComparison.Ordinal);
        Assert.Null(_store.Answer(Key)?.LastRun);

        // Put right: both are copied, and the run is recorded.
        folder = Path.Combine(_root, "PS2 Saves");
        end = await RunOnceAsync();
        Assert.Equal("2 new or changed, today at 14:05. Backups on this PC has them.", end.News?.Detail);
        Assert.Equal(_clock.Now, _store.Answer(Key)?.LastRun);

        // FINAL FANTASY X changed and the folder can't be written again: the one save that needed copying failed, so the
        // run isn't recorded, though KINGDOM HEARTS II is the same as its backup.
        _clock.Now = _clock.Now.AddDays(1);
        card1.Saves[1] = Save(FfxFolder, Ffx, seed: 1);
        folder = "PS2 Saves";
        end = await RunOnceAsync();
        Assert.Equal((CardNewsKind.Warn, "1 save couldn't be backed up"), (end.News!.Kind, end.News.Headline));
        Assert.Equal(_clock.Now.AddDays(-1), _store.Answer(Key)?.LastRun);
    }

    [Fact]
    public async Task ACardThatCantBeReadIsToldAfterTheSaves()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var card1 = new FakeCard(Card1);
        card1.Saves.Add(Save(Kh2Folder, Kh2));
        var card2 = new FakeCard(Card2) { State = CardState.CantRead };
        var opl = new FakeCard(OplKh2) { FailLook = new LoadoutBayException("The connection to Loadout Bay was lost.") };

        var end = await AutoBackup.RunAsync(
            new AutoBackupRun(Key, Started, "sign1", null),
            [(card1, card1.Read()), (card2, new CardRead(CardState.CantRead, null, null, [], null, null, "Its top folder can't be read.")), (opl, null)],
            _backups,
            _store,
            Titles,
            _clock,
            new InlineProgress<CardNews>(_told.Add),
            CancellationToken.None,
            CancellationToken.None);

        Assert.Equal(
            new AutoBackupEnd(
                AutoBackupState.Done,
                new CardNews(
                    CardNewsKind.Warn,
                    "The PS2's saves are backed up",
                    "1 new or changed, today at 14:05. Backups on this PC has it. Loadout couldn't read memory card 2: Its top folder can't be read. Loadout couldn't read OPL's card for Kingdom Hearts II: The connection to Loadout Bay was lost.")),
            end);
        Assert.Single(_backups.Of(Kh2Folder, Card1));

        // OPL's card wasn't read: the next Connect runs it again. A card that can't be read stays so, and doesn't.
        Assert.Null(_store.Answer(Key)?.LastRun);
        opl.FailLook = null;
        end = await AutoBackup.RunAsync(
            new AutoBackupRun(Key, Started, "sign1", null),
            [(card1, card1.Read()), (card2, new CardRead(CardState.CantRead, null, null, [], null, null, "Its top folder can't be read.")), (opl, null)],
            _backups,
            _store,
            Titles,
            _clock,
            new InlineProgress<CardNews>(_told.Add),
            CancellationToken.None,
            CancellationToken.None);
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "The PS2's saves are backed up", "Nothing new or changed. Loadout couldn't read memory card 2: Its top folder can't be read."),
            end.News);
        Assert.Equal(_clock.Now, _store.Answer(Key)?.LastRun);
    }

    [Fact]
    public async Task ACardThatFailedAsAWholeIsTriedAgainWhenTheSameRunGoesOn()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var card1 = new FakeCard(Card1);
        card1.Saves.AddRange([Save(Kh2Folder, Kh2), Save(Sh2Folder, Sh2), Save(Dq8Folder, Dq8)]);
        card1.FailAt = folder => folder == Sh2Folder ? new LoadoutBayException("Loadout Bay didn't answer.") : null;
        var card2 = new FakeCard(Card2);
        card2.Saves.AddRange([Save(FfxFolder, Ffx), Save(Kh2Folder, Kh2), Save(Sh2Folder, Sh2)]);
        using var wanted = new CancellationTokenSource();
        card2.BeforeRead = folder =>
        {
            if (folder == Kh2Folder)
            {
                wanted.Cancel();
            }
        };
        var run = new AutoBackupRun(Key, Started, "sign1", "sign2");

        // Memory card 1 fails at SILENT HILL 2; the run gives way on memory card 2.
        Assert.Equal(AutoBackupState.GaveWay, (await RunAsync(run, wanted.Token, CancellationToken.None, card1, card2)).State);

        // Going on, memory card 1 reads again from the saves it didn't reach, and nothing failed is told. G5: memory card 2's
        // KINGDOM HEARTS II and SILENT HILL 2 are memory card 1's, byte for byte, so they aren't backed up again.
        card1.FailAt = null;
        card2.BeforeRead = null;
        var end = await RunAsync(run, card1, card2);

        Assert.Equal(new AutoBackupEnd(AutoBackupState.Done, new CardNews(CardNewsKind.Ok, "The PS2's saves are backed up", "4 new or changed, today at 14:05. Backups on this PC has them.")), end);
        Assert.Equal(new Dictionary<string, int> { [Kh2Folder] = 1, [Sh2Folder] = 1, [Dq8Folder] = 1 }, card1.Reads);
        Assert.Equal(new Dictionary<string, int> { [FfxFolder] = 1, [Kh2Folder] = 1, [Sh2Folder] = 1 }, card2.Reads);
        Assert.Equal(_clock.Now, _store.Answer(Key)?.LastRun);
    }

    [Fact]
    public async Task NoNewsOrMisuseMessageHoldsTheConsoleKey()
    {
        _store.Seen(Key, "192.168.77.2", _clock.Now);
        var card1 = new FakeCard(Card1);
        card1.Saves.AddRange([Save(Kh2Folder, Kh2), Save(FfxFolder, Ffx)]);
        card1.ReadProblems[FfxFolder] = "Loadout Bay couldn't read it.";
        var info = Info();
        var run = new AutoBackupRun(Key, info.BayStarted, "sign1", "sign2");

        var end = await RunAsync(run, card1);

        var said = _told.Append(end.News!).SelectMany(news => new[] { news.Headline, news.Detail, news.RailLine ?? string.Empty }).Append(run.ToString()!).ToList();
        Assert.NotEmpty(said);
        Assert.All(said, line => Assert.DoesNotContain(Key, line, StringComparison.OrdinalIgnoreCase));
        Assert.All(said, line => Assert.DoesNotContain(info.ToString(), line, StringComparison.Ordinal));

        // Another PS2's answer, read or card is a misuse, and its message names no key either.
        var misuses = new[]
        {
            Assert.Throws<ArgumentException>(() => AutoBackup.ShouldAsk(_store.Answer(Key), Info(OtherKey), Read(Cards(Save(Kh2Folder, Kh2)), OtherKey), false, false)),
            Assert.Throws<ArgumentException>(() => AutoBackup.ShouldAsk(null, Info(), Read(Cards(Save(Kh2Folder, Kh2)), OtherKey), false, false)),
            Assert.Throws<ArgumentException>(() => AutoBackup.ShouldRun(_store.Answer(Key)! with { AutoBackup = true }, Info(OtherKey), (null, null))),
            await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(new AutoBackupRun(OtherKey, Started, null, null), card1)),
        };
        Assert.All(misuses, misuse => Assert.DoesNotContain(Key, misuse.Message, StringComparison.OrdinalIgnoreCase));
        Assert.All(misuses, misuse => Assert.DoesNotContain(OtherKey, misuse.Message, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TheQuestionIsTheSpecsAndEscIsDontBackUp()
    {
        var question = CardTexts.AutoBackupQuestion(@"Documents\PS2 Saves");

        Assert.Equal("Back up this PS2's saves at each Connect?", question.Title);
        Assert.Equal(
            "Each time Loadout connects to this PS2, it copies the saves that are new or changed since their last backup to this PC, from its memory cards and OPL's game cards on its hard disk. It only reads them. The newest 5 backups of each save, its first, and those you keep for good, are kept in Documents\\PS2 Saves. The first time can take a few minutes; Loadout works as usual meanwhile. Settings can change this later.",
            question.Body);
        Assert.Equal((CardQuestionKind.Question, false), (question.Kind, question.Destructive));

        // "_Back up at each Connect" is the default; Esc is the dialog's Cancel, "_Don't back up".
        Assert.False(question.CancelIsDefault);
        Assert.Equal(("_Back up at each Connect", "_Don't back up"), (question.Confirm, question.Cancel));
    }

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute) =>
        new(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local));

    private static string? Titles(DiscId disc) => disc.Canonical switch
    {
        "SLUS-21005" => "Kingdom Hearts II",
        "SLUS-20312" => "Final Fantasy X",
        _ => null,
    };

    // CONSOLE_INFO of a PS2 that gives its key and Loadout Bay's start.
    private static BayConsoleInfo Info(string? key = Key, string? started = Started) =>
        new("0160EC20020319", null, "+OPL", 0, false, [], []) { ConsoleKey = key, BayStarted = started };

    private static Ps2CardsRead Read(IReadOnlyList<CardRead> cards, string? key = Key) => new([], cards, [], key);

    private static CardRead[] Cards(params SaveContent[] saves) =>
        [new CardRead(CardState.Ready, 1000, null, [.. saves.Select(Row)], null, null, null), Empty(CardState.NoCard)];

    private static CardRead Empty(CardState state) => new(state, null, null, [], null, null, state == CardState.CantRead ? "It can't be read." : null);

    // A save on a card (an icon.sys titled so and a data file), its data's first byte the seed.
    private static SaveContent Save(string folder, string title, int seed = 0)
    {
        var save = CardFixtureBuilder.Save(folder, title, ("icon.sys", 964), ("data.bin", 4096));
        var data = (byte[])save.Files[1].Data.Clone();
        data[0] = (byte)seed;
        return save with { Modified = Saved, Files = [save.Files[0] with { Modified = Saved }, save.Files[1] with { Data = data, Modified = Saved }] };
    }

    // A save's row as a memory card in the PS2 lists it (no hash).
    private static SaveRow Row(SaveContent save) =>
        new(save.Folder, IconSys.Parse(save.Files[0].Data), CardRoom.SaveKb(save), save.Modified, [.. save.Files.Select(file => new SaveRowFile(file.Name, file.Data.Length, file.Modified))], null);

    private static CardNews Busy(string card, int done, int of) => CardTexts.AutoBackupBusy(card, done, of);

    private Task<AutoBackupEnd> RunAsync(AutoBackupRun run, params FakeCard[] cards) => RunAsync(run, CancellationToken.None, CancellationToken.None, cards);

    private Task<AutoBackupEnd> RunAsync(AutoBackupRun run, CancellationToken wanted, CancellationToken cancel, params FakeCard[] cards) =>
        AutoBackup.RunAsync(
            run,
            [.. cards.Select(card => ((ICard)card, (CardRead?)card.Read()))],
            _backups,
            _store,
            Titles,
            _clock,
            new InlineProgress<CardNews>(_told.Add),
            wanted,
            cancel);

    /// <summary>
    /// A card in memory that only reads, as the PS2's cards do through Loadout Bay: each call connects (counted), each save
    /// read is counted by its folder, and a Cancel stops a save's read in its middle, as a request would.
    /// </summary>
    private sealed class FakeCard(CardSource source) : ICard
    {
        public CardSource Source { get; } = source;

        public CardKind Kind => Source.Kind == CardSourceKind.OplOnHdd ? CardKind.OplOnHdd : CardKind.Ps2Slot;

        public CardState State { get; init; } = CardState.Ready;

        public List<SaveContent> Saves { get; } = [];

        /// <summary>Rows the card lists in place of its saves' own.</summary>
        public Dictionary<string, SaveRow> Rows { get; } = new(StringComparer.Ordinal);

        /// <summary>Saves whose read gives this problem.</summary>
        public Dictionary<string, string> ReadProblems { get; } = new(StringComparer.Ordinal);

        /// <summary>How many times each save was read, by its folder.</summary>
        public Dictionary<string, int> Reads { get; } = new(StringComparer.Ordinal);

        /// <summary>How many times the card was read whole again (ReadAsync).</summary>
        public int Looks { get; private set; }

        /// <summary>How many connections the card opened.</summary>
        public int Connects { get; private set; }

        /// <summary>As a save's read begins, with its folder.</summary>
        public Action<string>? BeforeRead { get; set; }

        /// <summary>As a save's read begins: a failure of the whole read (a lost connection, a card swapped), or null.</summary>
        public Func<string, Exception?>? FailAt { get; set; }

        public CardRead Read() =>
            State == CardState.Ready
                ? new CardRead(CardState.Ready, 1000, 8000, [.. Saves.Select(save => Rows.GetValueOrDefault(save.Folder) ?? Row(save))], null, null, null)
                : new CardRead(State, null, null, [], null, null, null);

        /// <summary>A failure of the card's own read (ReadAsync), or null.</summary>
        public Exception? FailLook { get; set; }

        public Task<CardRead> ReadAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Looks++;
            Connects++;
            return FailLook is { } failure ? Task.FromException<CardRead>(failure) : Task.FromResult(Read());
        }

        /// <summary>How many times its saves were read (ReadSavesAsync): for OPL's card, its whole file each time.</summary>
        public int WholeReads { get; private set; }

        public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Connects++;
            WholeReads++;
            foreach (var folder in folders)
            {
                BeforeRead?.Invoke(folder);
                ct.ThrowIfCancellationRequested();
                if (FailAt?.Invoke(folder) is { } failure)
                {
                    throw failure;
                }

                Reads[folder] = Reads.GetValueOrDefault(folder) + 1;
                var save = Saves.FirstOrDefault(each => each.Folder == folder);
                await eachSave(
                    ReadProblems.TryGetValue(folder, out var problem) ? new SaveRead(folder, null, problem)
                    : save is null ? new SaveRead(folder, null, "It isn't on the card.")
                    : new SaveRead(folder, save, null));
            }
        }

        public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => throw new InvalidOperationException("The automatic backup reads saves only.");

        public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct) => throw new InvalidOperationException("The automatic backup only reads.");

        public Task FormatAsync(string? backupFile, CancellationToken ct) => throw new InvalidOperationException("The automatic backup only reads.");
    }
}
