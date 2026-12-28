using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The automatic backups at the App's Connects (AutoBackupSession), against FakeLoadoutBay and a real BayTurn: the PS2 noted
/// first, so an answer given ahead in Settings is taken over; asked once, only for a PS2 with a console key and a save on a
/// memory card or OPL's card, never while Loadout Bay installs; "Don't back up" (and Esc) reading nothing afterwards; the run
/// giving way to a page between two saves and going on, with the cards read afresh, once the turn is free again, only from
/// the same PS2; Cancel and closing Loadout; one Connect's work at a time; and nothing it tells or logs holding the console's
/// key or ID.
/// </summary>
public sealed class AutoBackupSessionTests : IDisposable
{
    private const string Host = "127.0.0.1";

    private const string ConsoleId = "0123456789ABCDEF";


    private const string Vmc = "hdd0:+OPL/VMC";

    private const string OplCard = "SLUS_210.05_0";

    private const string First = "BASLUS-21005KH2S00";

    private const string Second = "BASLUS-20312FFX00";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-auto-session-").FullName;

    private readonly StillClock _clock = new(new DateTimeOffset(2026, 11, 28, 14, 5, 0, TimeSpan.Zero));

    private readonly BayTurn _turn = new();

    private readonly OneThread _ui = new();

    private readonly OperationLog _log = new();

    private readonly List<CardQuestion> _asked = [];

    private readonly List<CardNews> _news = [];

    private readonly SaveBackupStore _store;

    private readonly CardJobs _jobs;

    private readonly SaveBackups _backups;

    private bool _yes = true;

    private volatile bool _canAsk = true;

    private int _noted;

    private volatile bool _installing;

    public AutoBackupSessionTests()
    {
        _store = new SaveBackupStore(TestDatabase.At(Path.Combine(_root, "data", "loadout.sqlite")));
        _jobs = new CardJobs(_store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(_store, _jobs, () => Path.Combine(_root, "PS2 Saves"), _ => null, _clock);
    }

    public void Dispose()
    {
        _ui.Dispose();
        TempDirectory.Delete(_root);
    }

    [Fact]
    public async Task AConnectNotesThePs2AsksOnceAndBacksUpItsSavesOnYes()
    {
        using var bay = Bay(Save(First, "Loadout test 1"), Save(Second, "Loadout test 2"));
        using var session = Session(bay);

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        var key = Key(bay);
        Assert.Equal((key, Host), (_store.LastConnected()?.ConsoleKey, _store.LastConnected()?.Host));
        var asked = Assert.Single(_asked);
        Assert.Equal(CardTexts.AutoBackupQuestion().Title, asked.Title);
        Assert.Equal(CardTexts.AutoBackupQuestion().Body, asked.Body);
        var answer = _store.Answer(key);
        Assert.NotNull(answer);
        Assert.True(answer.AutoBackup);
        Assert.Equal("849098096", answer.BayStarted);
        Assert.NotNull(answer.LastRun);
        Assert.Equal([Second, First], _backups.AllSaves().Select(save => save.Folder).Order());
        Assert.All(_backups.AllSaves(), save => Assert.Equal(CardSource.OfSlot(key, 0), save.Source));
        Assert.Equal(CardTexts.AutoBackedUp(2, _clock.Now, since: null), Ended()[^1]);
        Assert.Contains(Told(), news => news.Kind == CardNewsKind.Busy && news.RailLine is not null);
        Assert.False(session.IsRunning);
        Assert.Contains(CardTexts.AutoBackupOn, _log.Recent);
        Assert.Contains(_log.Recent, line => line.StartsWith("The PS2's saves are backed up. 2 new or changed", StringComparison.Ordinal));
        AssertNoKey(key);

        // Settings hears of the PS2 noted, then of its answer.
        Assert.Equal(2, _noted);

        // Another Connect in the same run of Loadout Bay, with the same cards: not asked again, and nothing read.
        var reads = bay.PathReads.Count;
        var told = Told().Count;
        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);
        Assert.Single(_asked);
        Assert.Equal(reads, bay.PathReads.Count);
        Assert.Equal(told, Told().Count);
    }

    // The Connect as Loadout starts: the PS2 is noted, but neither asked about nor read, until a Connect that somebody pressed. One with a yes
    // is backed up all the same.
    [Fact]
    public async Task AConnectNobodyPressedAsksNothing()
    {
        using var bay = Bay(Save(First, "Loadout test 1"));
        using var session = Session(bay);

        await ConnectedAsync(session, Host, null, [], asks: false).WaitAsync(Limit);
        Assert.Empty(_asked);
        Assert.Empty(bay.PathRequests);
        Assert.Null(_store.Answer(Key(bay))?.AutoBackup);
        Assert.Equal(Key(bay), _store.LastConnected()?.ConsoleKey);

        // Pressed while that one still waits for Loadout Bay: its work covers this one's question.
        var held = await _turn.TakeAsync(BayUse.Setup, CancellationToken.None);
        var first = ConnectedAsync(session, Host, null, [], asks: false);
        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);
        held.Dispose();
        await first.WaitAsync(Limit);
        Assert.Single(_asked);
        Assert.Single(_backups.AllSaves());

        bay.Cards[0]!.WithSave(Save(Second, "Loadout test 2"));
        await ConnectedAsync(session, Host, null, [], asks: false).WaitAsync(Limit);
        Assert.Equal(2, _backups.AllSaves().Count);
        Assert.Single(_asked);
    }

    // Without OPL's setting Loadout Bay goes by +OPL. After a move that is the partition OPL left, whose cards hold the saves of before it: nothing is
    // asked or backed up, and the log says why. On a PS2 that never moved OPL, it asks and runs as ever.
    [Theory]
    [InlineData(true, false, "OPL's setting is lost. First choose the partition that has OPL's files")]
    [InlineData(true, true, "Loadout can't tell where OPL keeps its files. Switch the PS2 off and on, start Loadout Bay, then connect")]
    [InlineData(false, false, null)]
    [InlineData(false, true, null)]
    public async Task ItDoesntRunWhileOplMayUseAnotherPartition(bool moved, bool unread, string? why)
    {
        using var bay = With(new FakeLoadoutBay(version: "0.12.0", disk: new BayFreeSpace(80418240, 0)), Save(First, "Loadout test 1"));
        bay.Partitions = [new("__common", 128), new("+OPL", 128)];
        if (moved)
        {
            bay.Partitions.Add(new("+OPL2", 1024));
        }

        bay.ConsoleInfo += "opl_move=unread\nopl_setting=" + (unread ? "unread" : "lost") + "\n";
        using var session = Session(bay);

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        Assert.Equal(why is null ? 1 : 0, _asked.Count);
        Assert.Equal(why is null ? 1 : 0, _backups.AllSaves().Count);
        Assert.Equal(why is not null, _log.Recent.Any(line => line.EndsWith("The automatic backup of the PS2's saves didn't run: " + why + ". The next Connect tries again.", StringComparison.Ordinal)));
        Assert.Empty(why is null ? [] : Told());

        // One that was asked for before is no different.
        _store.SetAnswer(Key(bay), autoBackup: true);
        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);
        Assert.Equal(why is null ? 1 : 0, _backups.AllSaves().Count);
    }

    [Fact]
    public async Task DontBackUpOrEscIsKeptAndNothingIsReadAfterIt()
    {
        _yes = false;
        using var bay = Bay(Save(First, "Loadout test 1"));
        using var session = Session(bay);

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        Assert.Single(_asked);
        Assert.False(_store.Answer(Key(bay))?.AutoBackup);
        Assert.Empty(_backups.AllSaves());
        Assert.Empty(Told());
        Assert.Contains(CardTexts.AutoBackupOff, _log.Recent);

        var requests = bay.PathRequests.Count;
        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);
        Assert.Single(_asked);
        Assert.Equal(requests, bay.PathRequests.Count);
    }

    [Fact]
    public async Task TheQuestionWaitsWhileAnotherWindowIsOpenThenIsAsked()
    {
        _canAsk = false;
        using var bay = Bay(Save(First, "Loadout test 1"));
        using var session = Session(bay);

        var connect = ConnectedAsync(session, Host, null, []);
        await Task.Delay(300);

        Assert.False(connect.IsCompleted);
        Assert.Empty(_asked);
        Assert.Null(_store.Answer(Key(bay))?.AutoBackup);

        _canAsk = true;
        await connect.WaitAsync(Limit);
        Assert.Single(_asked);
        Assert.Single(_backups.AllSaves());
    }

    [Fact]
    public async Task AnInstallThatBeganBeforeTheQuestionCouldOpenSkipsItAndKeepsNothing()
    {
        _canAsk = false;
        using var bay = Bay(Save(First, "Loadout test 1"));
        using var session = Session(bay);

        var connect = ConnectedAsync(session, Host, null, []);
        await Task.Delay(300);
        _installing = true;
        _canAsk = true;
        await connect.WaitAsync(Limit);

        Assert.Empty(_asked);
        Assert.Null(_store.Answer(Key(bay))?.AutoBackup);
        Assert.Empty(_backups.AllSaves());
    }

    [Fact]
    public async Task APs2WithoutAConsoleKeyGetsNothingAndOneWithNoSaveIsNotAsked()
    {
        using var keyless = Bay(Save(First, "Loadout test 1"));
        keyless.ConsoleInfo = keyless.ConsoleInfo.Replace("console_id=" + ConsoleId + "\n", string.Empty, StringComparison.Ordinal);
        using var session = Session(keyless);

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        Assert.Empty(_asked);
        Assert.Null(_store.LastConnected());
        Assert.Empty(keyless.PathRequests);

        // The page's read gave the console's setup, with no key: nothing is sent at all.
        var commands = keyless.Commands.Count;
        await ConnectedAsync(session, Host, BayConsoleInfo.Parse(keyless.ConsoleInfo), []).WaitAsync(Limit);
        Assert.Equal(commands, keyless.Commands.Count);

        // A PS2 whose memory cards hold no save, and that has no OPL card: noted, not asked.
        using var empty = Bay();
        using var other = Session(empty);
        await ConnectedAsync(other, Host, null, []).WaitAsync(Limit);
        Assert.Empty(_asked);
        Assert.Equal(Key(empty), _store.LastConnected()?.ConsoleKey);
        Assert.Null(_store.Answer(Key(empty))?.AutoBackup);
    }

    [Fact]
    public async Task NothingIsReadOrAskedWhileLoadoutBayInstallsAndItIsAskedOnceTheInstallIsOver()
    {
        _installing = true;
        using var bay = Bay(Save(First, "Loadout test 1"));
        using var session = Session(bay);

        var connect = ConnectedAsync(session, Host, null, []);
        await Task.Delay(300);

        Assert.False(connect.IsCompleted);
        Assert.Empty(_asked);
        Assert.Empty(bay.PathRequests);

        _installing = false;
        await connect.WaitAsync(Limit);
        Assert.Single(_asked);
        Assert.Single(_backups.AllSaves());
    }

    [Fact]
    public async Task APageThatReadThePs2NotesItAtOnceEvenWhileLoadoutBayInstalls()
    {
        _installing = true;
        using var bay = Bay(Save(First, "Loadout test 1"));
        using var session = Session(bay);

        var connect = ConnectedAsync(session, Host, BayConsoleInfo.Parse(bay.ConsoleInfo), []);

        Assert.Equal((Key(bay), Host), (_store.LastConnected()?.ConsoleKey, _store.LastConnected()?.Host));
        Assert.Equal(1, _noted);
        Assert.False(connect.IsCompleted);
        _installing = false;
        await connect.WaitAsync(Limit);
        Assert.Single(_asked);
    }

    [Fact]
    public async Task AnInstallThatBeganAsTheTurnCameEndsTheLegBeforeTheCardsAreRead()
    {
        using var bay = Bay(Save(First, "Loadout test 1"));
        using var session = Session(bay);
        var page = await _turn.TakeAsync(BayUse.Install, CancellationToken.None);

        var connect = ConnectedAsync(session, Host, BayConsoleInfo.Parse(bay.ConsoleInfo), []);
        _installing = true;
        page.Dispose();
        await Task.Delay(300);

        Assert.Empty(bay.PathRequests);
        Assert.Empty(_asked);
        Assert.False(connect.IsCompleted);
        _installing = false;
        await connect.WaitAsync(Limit);
        Assert.Single(_asked);
    }

    [Fact]
    public async Task ALoadoutBayTooOldForTheCardsIsNotedButNeitherReadNorAsked()
    {
        using var bay = new FakeLoadoutBay(version: "0.12.0-dev.130");
        bay.Cards[0] = new FakeCard().WithSave(Save(First, "Loadout test 1"));
        using var session = Session(bay);

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        Assert.Equal(Key(bay), _store.LastConnected()?.ConsoleKey);
        Assert.Empty(_asked);
        Assert.Empty(bay.PathRequests);
        Assert.Empty(Told());
    }

    [Fact]
    public async Task ALoadoutBayThatCantBeReachedIsLoggedBeforeARunAndToldInOne()
    {
        // Before a run: nothing to tell, a line in the log.
        var gone = Bay(Save(First, "Loadout test 1"));
        var port = gone.Port;
        gone.Dispose();
        using (var session = Session(port))
        {
            await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);
        }

        Assert.Empty(Told());
        Assert.Contains(_log.Recent, line => line.StartsWith("The automatic backup of the PS2's saves didn't run: ", StringComparison.Ordinal));

        // In a run that gave way, Loadout Bay gone when it goes on: told, unrecorded, and no longer running.
        var bay = Bay(Save(First, "Loadout test 1"), Save(Second, "Loadout test 2"));
        var key = AnsweredYes(bay);
        using var running = Session(bay);
        var page = TakeTurnAt(bay, "mc0:/" + First + "/data.bin");
        var connect = ConnectedAsync(running, Host, null, []);
        using (await TakenAsync(() => page.Task))
        {
            bay.Dispose();
        }

        await connect.WaitAsync(Limit);
        Assert.Equal("The PS2's saves weren't all backed up", Ended()[^1].Headline);
        Assert.EndsWith("The next Connect backs up the rest.", Ended()[^1].Detail, StringComparison.Ordinal);
        Assert.Null(_store.Answer(key)?.LastRun);
        Assert.False(running.IsRunning);
    }

    [Fact]
    public async Task ASaveOnOplsCardAloneIsEnoughToAskAndItsSavesAreBackedUpUnderItsGamesName()
    {
        using var bay = Bay();
        bay.PathFolders.UnionWith(["hdd0:+OPL", Vmc]);
        bay.PathFiles[Vmc + "/" + OplCard + ".bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        Assert.True(DiscId.TryParse("SLUS-21005", out var kh2));
        using var session = Session(bay);

        await ConnectedAsync(session, Host, null, [new CardGame(kh2, "Kingdom Hearts II", OplCard)]).WaitAsync(Limit);

        Assert.Single(_asked);
        Assert.Equal(3, _backups.AllSaves().Count);
        Assert.All(_backups.AllSaves(), save => Assert.Equal(BayMemoryCards.SourceOf(Key(bay), OplCard, "Kingdom Hearts II"), save.Source));
        Assert.Equal(CardTexts.AutoBackedUp(3, _clock.Now, since: null), Ended()[^1]);
    }

    [Fact]
    public async Task AnAnswerGivenInSettingsBeforeAnyPs2IsTakenOverByTheFirstOneConnected()
    {
        _store.SetAnswer(string.Empty, true);
        using var bay = Bay(Save(First, "Loadout test 1"));
        using var session = Session(bay);

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        Assert.Empty(_asked);
        Assert.True(_store.Answer(Key(bay))?.AutoBackup);
        Assert.Null(_store.Answer(string.Empty));
        Assert.Single(_backups.AllSaves());

        // Noted before its answer was looked at: the cards were read once, for the run (its title, then the save), never
        // first for a question.
        Assert.Equal(2, Reads(bay, First, "icon.sys"));
    }

    [Fact]
    public async Task ItGivesWayToAPageBetweenTwoSavesAndGoesOnWithTheCardsReadAfreshOnceTheTurnIsFree()
    {
        using var bay = Bay(Save(First, "Loadout test 1"), Save(Second, "Loadout test 2"));
        var key = AnsweredYes(bay);
        using var session = Session(bay);
        var page = TakeTurnAt(bay, "mc0:/" + First + "/data.bin");

        var connect = ConnectedAsync(session, Host, null, []);
        int icons, data;
        using (var hold = await TakenAsync(() => page.Task))
        {
            // The save being copied is kept whole, the next isn't asked for, and nothing is recorded yet.
            Assert.Equal(CardTexts.AutoBackupGaveWay(BayUse.Setup), Ended()[^1]);
            Assert.True(session.IsRunning);
            Assert.Equal([First], _backups.AllSaves().Select(save => save.Folder));
            Assert.Null(_store.Answer(key)?.LastRun);
            Assert.False(connect.IsCompleted);

            // Counted while the page holds the turn, before the run can go on and read the cards again.
            icons = Reads(bay, First, "icon.sys");
            data = Reads(bay, First, "data.bin");
        }

        await connect.WaitAsync(Limit);

        // It went on by itself: the cards read again, the save done not read again, the rest copied, then recorded.
        Assert.Equal(icons + 1, Reads(bay, First, "icon.sys"));
        Assert.Equal(data, Reads(bay, First, "data.bin"));
        Assert.Equal([Second, First], _backups.AllSaves().Select(save => save.Folder).Order());
        Assert.NotNull(_store.Answer(key)?.LastRun);
        Assert.Equal(CardTexts.AutoBackedUp(2, _clock.Now, since: null), Ended()[^1]);
        Assert.False(session.IsRunning);
        AssertNoKey(key);
    }

    [Fact]
    public async Task ItGoesOnOnlyWithTheSamePs2()
    {
        using var bay = Bay(Save(First, "Loadout test 1"), Save(Second, "Loadout test 2"));
        var key = AnsweredYes(bay);
        using var session = Session(bay);
        var page = TakeTurnAt(bay, "mc0:/" + First + "/data.bin");

        var connect = ConnectedAsync(session, Host, null, []);
        using (await TakenAsync(() => page.Task))
        {
            bay.ConsoleInfo = bay.ConsoleInfo.Replace(ConsoleId, "FEDCBA9876543210", StringComparison.Ordinal);
        }

        await connect.WaitAsync(Limit);

        Assert.Equal(CardTexts.AutoBackupCut(Ps2Texts.AnswersAt(Host)), Ended()[^1]);
        Assert.Equal([First], _backups.AllSaves().Select(save => save.Folder));
        Assert.Null(_store.Answer(key)?.LastRun);
        Assert.False(session.IsRunning);
    }

    // The page connected to one PS2, and another one has the address by the time its setup is read here: that one is neither noted, asked about nor
    // read.
    [Fact]
    public async Task APs2ThatTookTheAddressSinceTheConnectIsLeftAlone()
    {
        using var bay = Bay(Save(First, "Loadout test 1"));
        using var session = Session(bay);

        await ConnectedAsync(session, Host, null, [], consoleKey: "0011").WaitAsync(Limit);
        Assert.Empty(_asked);
        Assert.Empty(_backups.AllSaves());
        Assert.Null(_store.LastConnected());

        await ConnectedAsync(session, Host, null, [], consoleKey: Key(bay)).WaitAsync(Limit);
        Assert.Single(_asked);
        Assert.Equal([First], _backups.AllSaves().Select(save => save.Folder));
    }

    // Another PS2 has the address by the time the next card is read, with the run still on its first turn: each card's connection asks again, so
    // nothing of that one's is kept as the first one's.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoCardOfAnotherPs2IsBackedUpAsThisOnes(bool oplCard)
    {
        using var bay = Bay(Save(First, "Loadout test 1"));
        if (oplCard)
        {
            bay.PathFolders.UnionWith(["hdd0:+OPL", Vmc]);
            bay.PathFiles[Vmc + "/" + OplCard + ".bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        }
        else
        {
            bay.Cards[1] = new FakeCard().WithSave(Save(Second, "Loadout test 2"));
        }

        var key = AnsweredYes(bay);
        using var session = Session(bay);
        bay.BeforePathRequest = (command, asked) =>
        {
            if (command == BayWire.CommandPathRead && asked == "mc0:/" + First + "/data.bin")
            {
                bay.ConsoleInfo = bay.ConsoleInfo.Replace(ConsoleId, "FEDCBA9876543210", StringComparison.Ordinal);
            }
        };

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        Assert.Equal([First], _backups.AllSaves().Select(save => save.Folder));
        Assert.Equal(CardTexts.AutoBackupCut(Ps2Texts.AnswersAt(Host)), Ended()[^1]);
        Assert.Null(_store.Answer(key)?.LastRun);
        Assert.False(session.IsRunning);
    }

    [Fact]
    public async Task ARunWhoseAnswerWasTurnedOffWhileItWaitedEndsWithoutAWord()
    {
        using var bay = Bay(Save(First, "Loadout test 1"), Save(Second, "Loadout test 2"));
        var key = AnsweredYes(bay);
        using var session = Session(bay);
        var quiet = 0;
        session.EndedWithoutNews += (_, _) => Interlocked.Increment(ref quiet);
        var page = TakeTurnAt(bay, "mc0:/" + First + "/data.bin");

        var connect = ConnectedAsync(session, Host, null, []);
        using (await TakenAsync(() => page.Task))
        {
            _store.SetAnswer(key, false);
        }

        await connect.WaitAsync(Limit);
        Assert.Equal(CardTexts.AutoBackupGaveWay(BayUse.Setup), Ended()[^1]);
        Assert.False(session.IsRunning);
        Assert.Equal(1, quiet);
        Assert.Equal([First], _backups.AllSaves().Select(save => save.Folder));
    }

    [Fact]
    public async Task BackupsOnThisPcIsReadAgainOnceARunEndsWithTheSavesItKept()
    {
        // G2: as after a card job, the saves it kept are there when Backups on this PC is told to read again.
        using var bay = Bay(Save(First, "Loadout test 1"), Save(Second, "Loadout test 2"));
        AnsweredYes(bay);
        using var session = Session(bay);
        var seen = new List<int>();
        session.BackupsChanged += (_, _) => seen.Add(_backups.AllSaves().Count);

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        Assert.Equal([2], seen);

        // A Connect that runs nothing says nothing.
        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);
        Assert.Equal([2], seen);

        // A run stopped after its first save: that one is read.
        using var other = Bay(Save("BASLUS-21005KH2S01", "Loadout test 3"), Save("BASLUS-20312FFX01", "Loadout test 4"));
        AnsweredYes(other);
        using var stopped = Session(other);
        stopped.BackupsChanged += (_, _) => seen.Add(_backups.AllSaves().Count);
        other.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path == "mc0:/BASLUS-20312FFX01/data.bin")
            {
                stopped.Cancel();
            }
        };
        await ConnectedAsync(stopped, Host, null, []).WaitAsync(Limit);
        Assert.Equal(CardTexts.AutoBackupStopped(), Ended()[^1]);
        Assert.Equal([2, 3], seen);
    }

    [Fact]
    public async Task ASaveCopiedToTheOtherCardWithAnIdenticalBackupIsntBackedUpAgain()
    {
        // G5: the save on memory card 2 is the one memory card 1's backup holds, byte for byte: no "(2)" copy of it.
        var kh2 = Save(First, "Loadout test 1");
        using var bay = Bay(kh2);
        bay.Cards[1] = new FakeCard().WithSave(kh2).WithSave(Save(Second, "Loadout test 2"));
        var key = AnsweredYes(bay);
        _backups.BackUp(kh2, CardSource.OfSlot(key, 0), null);
        using var session = Session(bay);

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        Assert.Equal(CardTexts.AutoBackedUp(1, _clock.Now, since: null), Ended()[^1]);
        Assert.Equal(2, _backups.Totals().Backups);
        Assert.Equal([(Second, CardSource.OfSlot(key, 1)), (First, CardSource.OfSlot(key, 0))], _backups.AllSaves().Select(save => (save.Folder, save.Source)).OrderBy(save => save.Folder, StringComparer.Ordinal));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(_root, "PS2 Saves"), First + "*.psu", SearchOption.AllDirectories));

        // A save card jobs back up keeps its own backup from its card, which Restore… and the put-right go by.
        Assert.False(_backups.BackUp(kh2, CardSource.OfSlot(key, 1), null).Same);
    }

    [Fact]
    public async Task CancelStopsTheRunAtOnceSaysSoAndTheNextConnectCopiesTheRest()
    {
        using var bay = Bay(Save(First, "Loadout test 1"), Save(Second, "Loadout test 2"));
        var key = AnsweredYes(bay);
        using var session = Session(bay);
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path == "mc0:/" + Second + "/data.bin")
            {
                session.Cancel();
            }
        };

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        Assert.Equal(CardTexts.AutoBackupStopped(), Ended()[^1]);
        Assert.False(session.IsRunning);
        Assert.Equal([First], _backups.AllSaves().Select(save => save.Folder));
        Assert.Null(_store.Answer(key)?.LastRun);
        Assert.Contains(_log.Recent, line => line.StartsWith("Backing up the PS2's saves stopped.", StringComparison.Ordinal));

        // The next Connect, to the same PS2 (the fake ends with the connection the Cancel cut).
        using var again = Bay(Save(First, "Loadout test 1"), Save(Second, "Loadout test 2"));
        using var next = Session(again);
        await ConnectedAsync(next, Host, null, []).WaitAsync(Limit);
        Assert.Equal([Second, First], _backups.AllSaves().Select(save => save.Folder).Order());
        Assert.NotNull(_store.Answer(key)?.LastRun);
        Assert.Equal(CardTexts.AutoBackedUp(1, _clock.Now, since: null), Ended()[^1]);
    }

    [Fact]
    public async Task ClosingLoadoutStopsItWithoutAWordAndNothingRunsAfterIt()
    {
        using var bay = Bay(Save(First, "Loadout test 1"), Save(Second, "Loadout test 2"));
        var key = AnsweredYes(bay);
        var session = Session(bay);
        bay.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathRead && path == "mc0:/" + Second + "/data.bin")
            {
                session.Dispose();
            }
        };

        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);

        Assert.DoesNotContain(CardTexts.AutoBackupStopped(), Told());
        Assert.Empty(Ended());
        Assert.False(session.IsRunning);
        Assert.Null(_store.Answer(key)?.LastRun);

        var commands = bay.Commands.Count;
        await ConnectedAsync(session, Host, null, []).WaitAsync(Limit);
        Assert.Equal(commands, bay.Commands.Count);
    }

    [Fact]
    public async Task AConnectWhileAnotherConnectsWorkRunsIsCoveredByIt()
    {
        using var bay = Bay(Save(First, "Loadout test 1"));
        using var session = Session(bay);
        var page = await _turn.TakeAsync(BayUse.InstalledGames, CancellationToken.None);

        var first = ConnectedAsync(session, Host, null, []);
        var second = ConnectedAsync(session, Host, null, []);

        Assert.True(second.IsCompletedSuccessfully);
        Assert.False(first.IsCompleted);
        page.Dispose();
        await first.WaitAsync(Limit);
        Assert.Single(_asked);
        Assert.Single(_backups.AllSaves());
    }

    [Fact]
    public async Task AConnectToAnotherAddressIsNotedAndBackedUpForItsOwnPs2()
    {
        using var one = Bay(Save(First, "Loadout test 1"));
        using var other = Bay(Save(Second, "Loadout test 2"));
        other.ConsoleInfo = other.ConsoleInfo.Replace(ConsoleId, "FEDCBA9876543210", StringComparison.Ordinal);
        using var session = Session(host => host == "ps2-b" ? other.Port : one.Port);
        var page = await _turn.TakeAsync(BayUse.InstalledGames, CancellationToken.None);

        var first = ConnectedAsync(session, "ps2-a", null, []);
        var second = ConnectedAsync(session, "ps2-b", BayConsoleInfo.Parse(other.ConsoleInfo), []);

        // Noted at once, as the page read it, and not covered by the other address's work.
        Assert.Equal((Key(other), "ps2-b"), (_store.LastConnected()?.ConsoleKey, _store.LastConnected()?.Host));
        Assert.False(second.IsCompleted);
        page.Dispose();
        await Task.WhenAll(first, second).WaitAsync(Limit);

        Assert.Equal(2, _asked.Count);
        Assert.True(_store.Answer(Key(one))?.AutoBackup);
        Assert.True(_store.Answer(Key(other))?.AutoBackup);
        Assert.Equal([Second, First], _backups.AllSaves().Select(save => save.Folder).Order());
    }

    [Fact]
    public void TheBackupsNewsLeavesASaveCutShortAndThePagesOwnWarningsInPs2SetupsStatus()
    {
        // The page's own run keeps its status.
        Assert.Equal(AutoBackupInSetup.Keep, AutoBackupSession.InPs2Setup(pageIdle: false, cutShortShown: false, statusIsOwnWarning: false, statusIsBackups: true));

        // A save cut short (P12) stays; the backup's line shown before it goes back to it.
        Assert.Equal(AutoBackupInSetup.Keep, AutoBackupSession.InPs2Setup(pageIdle: true, cutShortShown: true, statusIsOwnWarning: true, statusIsBackups: false));
        Assert.Equal(AutoBackupInSetup.Base, AutoBackupSession.InPs2Setup(pageIdle: true, cutShortShown: true, statusIsOwnWarning: false, statusIsBackups: true));

        // A warning or error of the page's own (the OPL tab's dropped changes, a read that failed) stays.
        Assert.Equal(AutoBackupInSetup.Keep, AutoBackupSession.InPs2Setup(pageIdle: true, cutShortShown: false, statusIsOwnWarning: true, statusIsBackups: false));

        // Else it is the latest news: over the read's status, or the backup's line before it.
        Assert.Equal(AutoBackupInSetup.Show, AutoBackupSession.InPs2Setup(pageIdle: true, cutShortShown: false, statusIsOwnWarning: false, statusIsBackups: false));
        Assert.Equal(AutoBackupInSetup.Show, AutoBackupSession.InPs2Setup(pageIdle: true, cutShortShown: false, statusIsOwnWarning: false, statusIsBackups: true));

        // The Memory cards tab's news that came by itself, such as a put-right's or a change made after all, stays until it is
        // read, whatever its kind: never replaced by the backup's busy line.
        Assert.Equal(AutoBackupInSetup.Keep, AutoBackupSession.InPs2Setup(pageIdle: true, cutShortShown: false, statusIsOwnWarning: false, statusIsBackups: false, statusIsCardNews: true));

        // The backup's warning or error goes after that news, or after a warning of the page's own, so
        // it never shows only in the rail and the log; never over a save cut short, nor while the page runs something.
        Assert.Equal(AutoBackupInSetup.Append, AutoBackupSession.InPs2Setup(pageIdle: true, cutShortShown: false, statusIsOwnWarning: false, statusIsBackups: false, statusIsCardNews: true, newsWarns: true));
        Assert.Equal(AutoBackupInSetup.Append, AutoBackupSession.InPs2Setup(pageIdle: true, cutShortShown: false, statusIsOwnWarning: true, statusIsBackups: false, newsWarns: true));
        Assert.Equal(AutoBackupInSetup.Keep, AutoBackupSession.InPs2Setup(pageIdle: true, cutShortShown: true, statusIsOwnWarning: true, statusIsBackups: false, statusIsCardNews: true, newsWarns: true));
        Assert.Equal(AutoBackupInSetup.Show, AutoBackupSession.InPs2Setup(pageIdle: true, cutShortShown: false, statusIsOwnWarning: false, statusIsBackups: false, newsWarns: true));
    }

    [Fact]
    public void TheBackupsWarningAfterKeptNewsIsOneSentenceNamingTheBackup()
    {
        Assert.Equal(
            "Its backup is under WHOLE-CARD BACKUPS. Automatic backup: the PS2's saves weren't all backed up.",
            CardTexts.AfterKeptNews("Its backup is under WHOLE-CARD BACKUPS.", CardTexts.AutoBackupCut("Loadout Bay stopped answering").Headline));
        Assert.Equal("Automatic backup: 4 saves couldn't be backed up.", CardTexts.AfterKeptNews(string.Empty, "4 saves couldn't be backed up"));
        Assert.Equal("Automatic backup: backing up the PS2's saves stopped.", CardTexts.AfterKeptNews("  ", CardTexts.AutoBackupStopped().Headline));
    }

    [Fact]
    public void AMemoryCardInASlotIsToldAgainByTheConsoleKeyAndTheSlot()
    {
        Assert.Equal(new CardSource(CardSourceKind.Ps2Slot, "c0ffee|1", "Memory card 1", "Memory card 1", "memory card 1"), CardSource.OfSlot("c0ffee", 0));
        Assert.Equal(new CardSource(CardSourceKind.Ps2Slot, "c0ffee|2", "Memory card 2", "Memory card 2", "memory card 2"), CardSource.OfSlot("c0ffee", 1));
        Assert.Equal(1, CardSource.OfSlot("c0ffee", 1).Slot);
        Assert.Equal(new CardSource(CardSourceKind.Unknown, string.Empty, "Memory card 2", "Memory card 2", "memory card 2"), CardSource.OfSlot(null, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => CardSource.OfSlot("c0ffee", 2));
    }

    // A Loadout Bay new enough for the Memory cards tab, with these saves on memory card 1 and no card in slot 2.
    private static FakeLoadoutBay Bay(params SaveContent[] saves) => With(new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion), saves);

    private static FakeLoadoutBay With(FakeLoadoutBay bay, params SaveContent[] saves)
    {
        var card = new FakeCard();
        foreach (var save in saves)
        {
            card.WithSave(save);
        }

        bay.Cards[0] = card;
        return bay;
    }

    private static SaveContent Save(string folder, string title) => CardFixtureBuilder.Save(folder, title, ("icon.sys", 964), ("data.bin", 3_000));

    private static string Key(FakeLoadoutBay bay) => BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey!;

    // How many times a file of a save on memory card 1 was asked for.
    private static int Reads(FakeLoadoutBay bay, string folder, string file) => bay.PathReads.Count(read => read.Path == "mc0:/" + folder + "/" + file);

    // A page asks for Loadout Bay's turn as the fake is asked for this path: the run gives way after the save it is copying.
    private TaskCompletionSource<Task<IDisposable>> TakeTurnAt(FakeLoadoutBay bay, string path)
    {
        var page = new TaskCompletionSource<Task<IDisposable>>(TaskCreationOptions.RunContinuationsAsynchronously);
        bay.BeforePathRequest = (command, asked) =>
        {
            if (command == BayWire.CommandPathRead && asked == path)
            {
                page.TrySetResult(_turn.TakeAsync(BayUse.Setup, CancellationToken.None));
            }
        };
        return page;
    }

    private static async Task<IDisposable> TakenAsync(Func<Task<Task<IDisposable>>> page) => await (await page().WaitAsync(Limit)).WaitAsync(Limit);

    // The PS2 noted and answered yes, as after an earlier Connect.
    private string AnsweredYes(FakeLoadoutBay bay)
    {
        var key = Key(bay);
        _store.Seen(key, Host, _clock.Now);
        _store.SetAnswer(key, true);
        return key;
    }

    // A Connect as the App makes it, from its one UI thread: what the run tells comes there in order, its busy lines before its
    // end. On the tests' thread pool, a busy PC could run a busy line after that end, when the session drops it. Back once the
    // call has returned there, with the Connect's own task.
    private Task ConnectedAsync(AutoBackupSession session, string host, BayConsoleInfo? info, IReadOnlyList<CardGame> games, bool asks = true, string? consoleKey = null)
    {
        var connect = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(_ => connect.SetResult(session.ConnectedAsync(host, info, games, asks, consoleKey)), null);
        Assert.True(connect.Task.Wait(Limit));
        return connect.Task.Result;
    }

    private AutoBackupSession Session(FakeLoadoutBay bay) => Session(_ => bay.Port);

    private AutoBackupSession Session(int port) => Session(_ => port);

    // Each address the session connects to reaches a fake on loopback by its port.
    private AutoBackupSession Session(Func<string, int> portOf)
    {
        var session = new AutoBackupSession(
            _turn,
            _store,
            _backups,
            _jobs,
            _ => null,
            _clock,
            question =>
            {
                lock (_asked)
                {
                    _asked.Add(question);
                }

                return _yes;
            },
            () => _canAsk,
            () => _installing,
            _log)
        {
            ConnectTo = (host, ct) => LoadoutBayClient.ConnectAsync(Host, portOf(host), ct),
            Poll = TimeSpan.FromMilliseconds(20),
        };
        session.Noted += (_, _) => Interlocked.Increment(ref _noted);
        session.News += (_, news) =>
        {
            lock (_news)
            {
                _news.Add(news);
            }
        };
        return session;
    }

    private List<CardNews> Told()
    {
        lock (_news)
        {
            return [.. _news];
        }
    }

    // The news that isn't a busy line: how a run ended, or that it waits.
    private List<CardNews> Ended() => [.. Told().Where(news => news.Kind != CardNewsKind.Busy)];

    private void AssertNoKey(string key)
    {
        foreach (var line in _log.Recent.Concat(Told().SelectMany(news => new[] { news.Headline, news.Detail, news.RailLine ?? string.Empty })))
        {
            Assert.DoesNotContain(key, line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(ConsoleId, line, StringComparison.OrdinalIgnoreCase);
        }
    }
}
