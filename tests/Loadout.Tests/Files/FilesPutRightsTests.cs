using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using static Loadout.Files.PutRightRig;

namespace Loadout.Files;

/// <summary>
/// The look after a Connect (<see cref="FilesPutRights"/>), as the App's three pages share it: it gives way to anyone, can be cancelled,
/// makes no connection for nothing, and keeps what it found.
/// </summary>
public sealed class FilesPutRightsTests : IDisposable
{
    private const string Name = "BOOT.ELF";
    private const string Host = "ps2";

    private readonly PutRightRig _rig = new();
    private readonly byte[] _old = Made(5000, 1);
    private readonly byte[] _new = Made(7000, 2);
    private readonly List<string> _hosts = [];
    private readonly List<CardNews?> _lines = [];
    private int _found;

    public void Dispose() => _rig.Dispose();

    private FilesPutRights Look()
    {
        var look = new FilesPutRights(
            _rig.Rig.Turn,
            (host, ct) =>
            {
                _hosts.Add(host);
                return _rig.Rig.ConnectAsync(ct);
            },
            _rig.Rig.Records, _rig.Rig.Copies, _rig.Rig.Log);
        look.LineChanged += (_, _) => _lines.Add(look.Line);
        look.Found += (_, _) => _found++;
        return look;
    }

    // On a window's thread, as the App has it, within a time limit.
    private static async Task RunAsync(Func<Task> test)
    {
        using var window = new OneThread();
        await window.Run(test).WaitAsync(Limit);
    }

    private void Lost(string root, string name = Name)
    {
        _rig.Set(root + name + ".bak", _old);
        _rig.Set(root + name + ".part", _new);
        _rig.Cut(FilesChange.Replace, root + name, _old, _new);
    }

    // A new card file cut short, told once; each kind of page's work reads about so long.
    private void CutNew(string name)
    {
        _rig.Set(Card + name, _new[..3000]);
        _rig.Set(Card + name + ".part", _new);
        _rig.Cut(FilesChange.Write, Card + name, null, _new);
    }

    private string[] Logged() => [.. _rig.Rig.Log.Recent];

    // The pages say again that some wait only after a look: an answer to one never puts that line over their own news.
    [Fact]
    public Task OnlyALookSaysThatItLooked() => RunAsync(async () =>
    {
        CutNew("a");
        CutNew("b");
        var look = Look();
        var looked = 0;
        look.Looked += (_, _) => looked++;
        await look.LookAsync(Host, _rig.Key);
        Assert.Equal((1, 1, 2), (looked, _found, look.Finds.Count));
        look.Answered(look.Finds[0]);
        Assert.Equal((1, 2, 1), (looked, _found, look.Finds.Count));
    });

    // The sign that a card was swapped holds for its connection: a new one tells. A card that shows it again waits for the next Connect.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public Task ACardThatSeemedSwappedIsLookedAtOnceMore(int times) => RunAsync(async () =>
    {
        CutNew("a");
        Lost(Card, "b");
        var (look, left) = (Look(), times);
        _rig.Bay.BeforePathRequest = (_, path) =>
        {
            if (path == Card + "b" && left-- > 0)
            {
                _rig.Bay.SwapCard(0, _rig.Bay.Cards[0]);
            }
        };
        await look.LookAsync(Host, _rig.Key);
        Assert.Equal([Host, Host], _hosts);
        Assert.Equal(times == 1 ? ["a", "b"] : ["a"], look.Finds.Select(find => find.Record.Ps2Path[Card.Length..]).Order(StringComparer.Ordinal));
        Assert.Equal(times - 1, Logged().Count(line => line.Contains("Loadout couldn't check a change to b that didn't finish: ", StringComparison.Ordinal)));
    });

    [Fact]
    public Task ItLooksOnceInTheBackgroundAndTellsWhatItReads() => RunAsync(async () =>
    {
        Lost(Card);
        var look = Look();
        BayUse? holder = null;
        _rig.Bay.BeforePathRequest = (_, _) => holder = _rig.Rig.Turn.Holder;
        await look.LookAsync(Host, _rig.Key);
        Assert.Equal((BayUse.FilesLook, 1, 1), (holder!.Value, look.Finds.Count, _found));
        Assert.Equal([Host], _hosts);
        Assert.Null(_rig.Rig.Turn.Holder);
        Assert.True(look is { IsLooking: false, Line: null });
        Assert.Contains(Logged(), line => line.Contains("Copying BOOT.ELF to ", StringComparison.Ordinal));
    });

    // Installed Games' Connect knows by its own connection which PS2 it is: another PS2's open change makes none.
    [Theory]
    [InlineData("another")]
    [InlineData(null)]
    public Task WithoutAnOpenChangeOfThisPs2NothingConnects(string? key) => RunAsync(async () =>
    {
        Lost(Disk);
        var look = Look();
        Assert.True(look.AnyOpen);
        await look.LookAsync(Host, key);
        Assert.Empty(_hosts);
        Assert.Empty(look.Finds);
    });

    [Fact]
    public async Task InstalledGamesReadsWhichPs2ItIsOnItsOwnConnection()
    {
        using var bay = new FakeLoadoutBay(disk: new BayFreeSpace(1_953_525_168, 1_000_000_000));
        var read = await BayLibrary.ReadAsync("127.0.0.1", bay.Port);
        Assert.Equal((_rig.Key, false), (read.ConsoleKey, read.LimitTold));
        Assert.Single(bay.Commands, command => command == BayWire.CommandHello);
    }

    // A click on any page: it has Loadout Bay after one read at most, and the look goes on by itself afterwards.
    [Theory]
    [InlineData(BayUse.Install)]
    [InlineData(BayUse.InstalledGames)]
    [InlineData(BayUse.Apps)]
    [InlineData(BayUse.Setup)]
    [InlineData(BayUse.FilesJob)]
    public Task AJobStartedMeanwhileGoesFirstAndTheLookComesAfterIt(BayUse job) => RunAsync(async () =>
    {
        // Two reads of a pair, each 600 KB.
        var big = Made(600_000, 4);
        _rig.Set(Stick + Name, big);
        _rig.Set(Stick + Name + ".part", big);
        _rig.Cut(FilesChange.Write, Stick + Name, null, big);
        var look = Look();
        var reading = new TaskCompletionSource();
        using var asks = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (command, _) =>
        {
            // Its first read is under way as the click comes.
            if (command == BayWire.CommandPathRead)
            {
                reading.TrySetResult();
                asks.Wait(Limit);
            }
        };
        var looking = look.LookAsync(Host, _rig.Key);
        await reading.Task;
        var asked = _rig.Rig.Turn.TakeAsync(job, CancellationToken.None);
        asks.Set();
        using (await asked)
        {
            var reads = _rig.Bay.PathRequests.Count(request => request.Command == BayWire.CommandPathRead);
            Assert.Equal(1, reads);
            Assert.True(look is { Line: null, IsLooking: true });
            Assert.Empty(look.Finds);
            Assert.Single(_rig.Open);
        }

        await looking;
        Assert.Equal(2, _hosts.Count);
        Assert.Single(look.Finds);
        Assert.False(look.IsLooking);
    });

    [Fact]
    public Task TheAutomaticBackupWaitsForItAndTheCardsReadGivesWay() => RunAsync(async () =>
    {
        Lost(Disk);
        var cards = await _rig.Rig.Turn.TakeInBackgroundAsync(BayUse.CardContents, CancellationToken.None);
        var look = Look();
        var looking = look.LookAsync(Host, _rig.Key);
        Assert.True(cards.Wanted.IsCancellationRequested);
        var backup = _rig.Rig.Turn.TakeInBackgroundAsync(BayUse.AutoBackup, CancellationToken.None);
        cards.Dispose();
        Assert.False(backup.IsCompleted);
        (await backup).Dispose();
        await looking;
        Assert.Single(_hosts);
        Assert.Single(look.Finds);
    });

    // A Cancel on any of the three pages, as it reads and as it waits for its turn. Loadout Bay answers nothing before the Cancel
    // is pressed: on a slow PC the whole look was over before this window's thread came to press it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ACancelStopsItAndTheNextConnectLooksAgain(bool reads) => RunAsync(async () =>
    {
        CutNew(Name);
        var look = Look();
        var began = new TaskCompletionSource();
        using var pressed = new ManualResetEventSlim();
        _rig.Bay.BeforePathRequest = (_, _) =>
        {
            began.TrySetResult();
            pressed.Wait(Limit);
        };
        var held = reads ? null : await _rig.Rig.Turn.TakeAsync(BayUse.Apps, CancellationToken.None);
        var looking = look.LookAsync(Host, _rig.Key);
        if (reads)
        {
            await began.Task;
        }

        Assert.True(look.IsLooking);
        look.Cancel();
        pressed.Set();
        await looking;
        held?.Dispose();
        Assert.True(look is { IsLooking: false, Line: null });
        Assert.Null(_rig.Rig.Turn.Holder);
        Assert.Empty(look.Finds);
        Assert.Single(_rig.Open);
        Assert.Contains(Logged(), line => line.Contains("cut short: It was cancelled. The next Connect checks them.", StringComparison.Ordinal));

        await look.LookAsync(Host, _rig.Key);
        Assert.Single(look.Finds);
        Assert.Empty(_rig.Open);
    });

    // The PS2 goes off as it looks, and a failure of any other kind: both only logged.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AFailureIsOnlyLogged(bool off) => RunAsync(async () =>
    {
        Lost(Disk);
        var look = off ? Look() : new FilesPutRights(
            _rig.Rig.Turn, (_, _) => throw new InvalidOperationException("Something else."), _rig.Rig.Records, _rig.Rig.Copies, _rig.Rig.Log);
        _rig.Bay.HangUpOn = (BayWire.CommandPathTree, 1);
        await look.LookAsync(Host, _rig.Key);
        Assert.Null(_rig.Rig.Turn.Holder);
        Assert.False(look.IsLooking);
        Assert.Single(_rig.Open);
        Assert.Contains(Logged(), line => line.Contains("Loadout didn't check the PS2's files", StringComparison.Ordinal) && (off || line.Contains("Something else.", StringComparison.Ordinal)));

        _rig.Bay.HangUpOn = null;
        if (off)
        {
            await look.LookAsync(Host, _rig.Key);
            Assert.Single(look.Finds);
        }
    });

    [Fact]
    public Task AnotherPs2AtTheAddressIsNotLookedAt() => RunAsync(async () =>
    {
        Lost(Disk);
        var look = Look();
        await look.LookAsync(Host, _rig.Key);
        var other = _rig.Rig.Records.Open(_rig.Open[0] with { ConsoleKey = "another" });
        _rig.Bay.PathRequests.Clear();
        await look.LookAsync(Host, "another");
        Assert.Empty(_rig.Bay.PathRequests);
        Assert.Empty(look.Finds);
        _rig.Rig.Records.Close(other);

        // What was found on the first is there again with it.
        await look.LookAsync(Host, _rig.Key);
        Assert.Single(look.Finds);
    });

    // Two pages' Connects one right after the other: the later one's look is the one.
    [Fact]
    public Task ALaterConnectTakesTheLooksPlace() => RunAsync(async () =>
    {
        Lost(Disk);
        var look = Look();
        var held = await _rig.Rig.Turn.TakeAsync(BayUse.InstalledGames, CancellationToken.None);
        var first = look.LookAsync("first", _rig.Key);
        var second = look.LookAsync("second", _rig.Key);
        held.Dispose();
        await first;
        await second;
        Assert.Equal(["second"], _hosts);
        Assert.Single(look.Finds);
        Assert.DoesNotContain(Logged(), line => line.Contains("cancelled", StringComparison.Ordinal));
    });

    // News told once stay over the next Connects, until they were read; what is answered goes.
    [Fact]
    public Task WhatIsToldOnceStaysUntilItIsAnswered() => RunAsync(async () =>
    {
        CutNew("a");
        var look = Look();
        await look.LookAsync(Host, _rig.Key);
        var once = Assert.Single(look.Finds);
        Assert.Empty(_rig.Open);

        Lost(Disk);
        await look.LookAsync(Host, _rig.Key);
        Assert.Equal([Card + "a", Disk + Name], look.Finds.Select(find => find.Record.Ps2Path));
        await look.LookAsync(Host, _rig.Key);
        Assert.Equal(2, look.Finds.Count);

        // Answered elsewhere, with nothing open any more.
        await _rig.RestoreAsync(look.Finds[1]);
        await look.LookAsync(Host, _rig.Key);
        Assert.Equal([once], look.Finds);
        look.Answered(once);
        Assert.Empty(look.Finds);
        Assert.Equal(5, _found);
    });

    // A memory card nothing tells of: in the bar until it is answered, over the Connects of any page, but in the log once; after a No
    // nothing in this session; the card that tells is found.
    [Fact]
    public Task ACardNothingTellsOfStaysInTheBarUntilItIsAnswered() => RunAsync(async () =>
    {
        Lost(Card);
        var mine = _rig.Bay.Cards[0];
        var theirs = new FakeCard().WithFile(Name, Made(300, 60));
        _rig.Bay.Cards[0] = theirs;
        var look = Look();
        await look.LookAsync(Host, _rig.Key);
        Assert.Equal(look.Finds[0], FindsBar.Of(look.Finds)!.Find);
        for (var connect = 0; connect < 3; connect++)
        {
            await look.LookAsync(Host, _rig.Key);
            Assert.Equal(Assert.Single(look.Finds), FindsBar.Of(look.Finds)?.Find);
            Assert.Null(FindsBar.Line(look.Finds));
        }

        // A Connect of a page that couldn't tell the PS2 takes it from that page alone.
        await look.LookAsync(Host, null);
        Assert.NotNull(FindsBar.Of(look.FindsOf(_rig.Key)));
        await look.LookAsync(Host, _rig.Key);
        Assert.Single(Logged(), line => line.Contains("may not be whole", StringComparison.Ordinal));

        look.Declined(look.Finds[0]);
        Assert.Empty(look.Finds);
        await look.LookAsync(Host, _rig.Key);
        Assert.Empty(look.Finds);
        Assert.Single(_rig.Open);

        _rig.Bay.Cards[0] = mine;
        await look.LookAsync(Host, _rig.Key);
        Assert.True(Assert.Single(look.Finds) is { RestoresVersion: true, Unsure: false, News.Kind: CardNewsKind.Warn });

        // A No to a Restore leaves its find.
        look.Declined(look.Finds[0]);
        Assert.Single(look.Finds);

        // A later change of the file is asked about by itself, and so is every one in the next session.
        _rig.Bay.Cards[0] = theirs;
        Assert.Empty(await FindsAsync(look));
        _rig.Cut(FilesChange.Replace, Card + Name, _new, _old);
        Assert.NotNull(FindsBar.Of(await FindsAsync(look)));
        Assert.NotNull(FindsBar.Of(await FindsAsync(Look())));
    });

    private async Task<IReadOnlyList<FilesFind>> FindsAsync(FilesPutRights look)
    {
        await look.LookAsync(Host, _rig.Key);
        return look.Finds;
    }

    [Fact]
    public Task ClosingLoadoutEndsItWithoutAWord() => RunAsync(async () =>
    {
        Lost(Disk);
        var look = Look();
        var held = await _rig.Rig.Turn.TakeAsync(BayUse.Apps, CancellationToken.None);
        var looking = look.LookAsync(Host, _rig.Key);
        look.Dispose();
        await looking;
        held.Dispose();
        await look.LookAsync(Host, _rig.Key);
        Assert.Empty(_hosts);
        Assert.DoesNotContain(Logged(), line => line.Contains("didn't check", StringComparison.Ordinal));
    });

    // What it reads shows as a line, which is gone as soon as it ends or gives way.
    [Fact]
    public Task ItsLineIsWhatItReadsAndGoesWithIt() => RunAsync(async () =>
    {
        var big = Made(300_000, 4);
        _rig.Set(Card + Name, big);
        _rig.Cut(FilesChange.Write, Card + Name, null, big);
        await Look().LookAsync(Host, _rig.Key);
        await Task.Yield();
        Assert.Contains(_lines, line => line is { Kind: CardNewsKind.Busy, Headline: "Checking BOOT.ELF on memory card 1" });
        Assert.Null(_lines[^1]);
    });

    [Fact]
    public void AnotherPageThatWaitsForItIsToldWhatItDoes()
    {
        Assert.Equal("Loadout is checking files after a change that didn't finish.", BayTurn.UsingIt(BayUse.FilesLook, BayUse.Setup));
        Assert.Equal("Loadout is checking files after a change that didn't finish.", BayTurn.UsingIt(BayUse.FilesLook));
    }
}
