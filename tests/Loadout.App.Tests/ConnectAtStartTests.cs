using System.Net;
using System.Net.Sockets;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Library;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// Settings' Connect when Loadout starts: off until somebody ticks it, only to the address there, never a search
/// of the network, and nothing red, no question of its own and no window where the PS2 is off.
/// </summary>
public sealed class ConnectAtStartTests
{
    [Fact]
    public Task ItIsOffUntilTickedAndNeedsAnAddress() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using (var none = new TestApp())
        {
            Assert.False(none.Main.Settings.CanConnectAtStart);
            Assert.Equal("Enter the PS2's address first.", none.Main.Settings.ConnectAtStartNote);
            none.Main.Settings.ConnectAtStart = true;
            Assert.False(none.Main.Settings.ConnectAtStart);
            none.Main.Settings.Host = host;
            Assert.True(none.Main.Settings.CanConnectAtStart);
            Assert.False(none.Main.Settings.ConnectAtStart);
            Assert.Equal("Only to the address above. If the PS2 is off, Loadout shows the games it listed last.", none.Main.Settings.ConnectAtStartNote);
        }

        using var app = new TestApp(before => Ps2Tests.At(before, host));
        app.Main.Start(reconnect: false);
        await Ui.Idle();
        Assert.False(app.Main.Installed.IsConnectRunning);
        Assert.Empty(ps2.Commands);

        // Kept as it is ticked, and by a change of anything else.
        app.Main.Settings.ConnectAtStart = true;
        app.Main.Settings.Theme = ThemeChoice.Light;
        Assert.True(app.SettingsStore.Load().ConnectAtStart);
        Assert.Contains("Loadout connects to the PS2 when it starts.", app.Log.Recent);
        app.Main.Settings.ConnectAtStart = false;
        Assert.False(app.SettingsStore.Load().ConnectAtStart);
    });

    [Fact]
    public Task TickedItConnectsAsConnectDoesAndKeepsTheGameSelectedMeanwhile() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var search = new Searches();
        var saved = await Saved(host);
        using var app = Ticked(host, saved);
        var games = app.Main.Installed;

        app.Main.Start(reconnect: false);
        Assert.True(games.IsConnectRunning);
        Assert.True(games.IsSearching);
        games.SelectedGame = games.Games.Single(game => game.DiscId == "SLUS-20002");
        await Done(app);

        Assert.True(games.IsConnected);
        Assert.Equal(GamesTexts.Connected, games.Status.Headline);
        Assert.False(games.IsSearching);
        Assert.Equal("SLUS-20002", games.SelectedGame?.DiscId);
        Assert.Contains(games.SelectedGame!, games.Games);
        Assert.Equal(0, search.Count);
    });

    [Fact]
    public Task APs2ThatIsOffIsSaidInGreyWithTheListFromBeforeAndNoSearch() => Ui.Run(async () =>
    {
        string host;
        SavedInstalledGames saved;
        using (Ps2Tests.Ps2(out host))
        {
            saved = await Saved(host);
        }

        using var search = new Searches();
        using var app = Ticked(host, saved);
        var games = app.Main.Installed;
        var shown = new List<StatusKind>();
        games.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InstalledGamesViewModel.Status))
            {
                shown.Add(games.Status.Kind);
            }
        };

        app.Main.Start(reconnect: false);
        await Done(app);

        Assert.Equal((StatusKind.Idle, "Not connected"), (games.Status.Kind, games.Status.Headline));
        Assert.Equal("The PS2 didn't answer at " + host + ". Turn it on, start Loadout Bay, then Connect.", games.Status.Detail);
        Assert.Equal("", games.Status.Link);
        Assert.DoesNotContain(StatusKind.Error, shown);
        Assert.DoesNotContain(StatusKind.Warn, shown);
        Assert.Equal(2, games.Games.Count);
        Assert.Contains("SAVED LIST", games.Summary, StringComparison.Ordinal);
        Assert.Equal(0, search.Count);
        Assert.Empty(app.Questions);
        Assert.Contains(app.Log.Recent, line => line.StartsWith("Not connected. The PS2 didn't answer at " + host, StringComparison.Ordinal));

        // A press is another matter: that one looks on the network.
        games.ConnectCommand.Execute(null);
        await Done(app);
        Assert.Equal(1, search.Count);
        Assert.Equal(StatusKind.Error, games.Status.Kind);
    });

    // Nobody pressed anything, and somebody may be typing: what a Connect asks after its read waits for the next one, or for PS2 Setup being opened.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task WhatFollowsItAsksNothingUntilConnectIsPressed(bool connect) => Ui.Run(async () =>
    {
        const string AutoBackup = "Back up this PS2's saves at each Connect?";
        const string NotWhole = "A save on memory card 1 may not be whole";
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Cards[0] = new FakeCard().WithSave(SaveBackupsTests.Kh2Save(folder: "BASLUS-20675SAVE"));
        using var app = Ticked(host, null);
        await CutWrite(app, ps2, host);
        var games = app.Main.Installed;

        app.Main.Start(reconnect: false);
        await Done(app);
        await Ui.Until(() => app.Questions.Count > 0 || (games.Status.Headline == NotWhole && app.Main.BayTurn.Holder is null));
        await Done(app);
        Assert.Empty(app.Questions);
        Assert.True(games.IsConnected);
        Assert.Equal((StatusKind.Warn, NotWhole, "Connect again: Loadout then asks what to do with it."), (games.Status.Kind, games.Status.Headline, games.Status.Detail));
        Assert.Single(app.Log.Recent, line => line.StartsWith(NotWhole, StringComparison.Ordinal));

        if (connect)
        {
            games.ConnectCommand.Execute(null);
        }
        else
        {
            app.Main.SelectedPage = app.Main.Pages[5];
        }

        await Ui.Until(() => app.Questions.Count == 2);
        await Done(app);
        Assert.Equal([NotWhole, AutoBackup], app.Questions.Select(question => question.Title));
    });

    [Fact]
    public Task CancelStopsItAndNothingFollows() => Ui.Run(async () =>
    {
        // Something takes the connection and says nothing, as a PS2 that hangs.
        var address = new IPAddress([127, 77, 251, (byte)(Environment.ProcessId % 250 + 1)]);
        using var silent = new TcpListener(address, BayWire.Port);
        silent.Start();
        using var search = new Searches();
        using var app = Ticked(address.ToString(), null);
        var games = app.Main.Installed;

        app.Main.Start(reconnect: false);
        await Ui.Until(() => silent.Pending());
        Assert.True(games.IsSearching);

        // The other pages work meanwhile, and a second Connect can't begin.
        app.Main.SelectedPage = app.Main.Pages[6];
        Assert.False(games.CanConnect);
        games.CancelSearchCommand.Execute(null);
        await Done(app);

        Assert.Equal("Connect cancelled", games.Status.Headline);
        Assert.False(games.IsSearching);
        Assert.True(games.CanConnect);
        Assert.Equal(0, search.Count);
    });

    [Fact]
    public Task WithADrivePickedItWaitsForAPress() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        var x = TestApp.Drive("STICK", 0x1111);
        using var app = new TestApp(before => Ps2Tests.At(before, host, settings => settings with { ConnectAtStart = true }), x);
        await app.Pick(x);

        app.Main.Start(reconnect: false);
        await Ui.Idle();

        Assert.False(app.Main.Installed.IsConnectRunning);
        Assert.Empty(ps2.Commands);
    });

    [Fact]
    public Task AfterAnUpdateThereIsOneConnectAndItLooksOnTheNetwork() => Ui.Run(async () =>
    {
        string host;
        using (Ps2Tests.Ps2(out host))
        {
        }

        using var search = new Searches();
        using var app = Ticked(host, null);
        app.Main.Start(reconnect: true);
        await Done(app);
        Assert.Equal(1, search.Count);
        Assert.Equal(StatusKind.Error, app.Main.Installed.Status.Kind);
        Assert.Single(app.Log.Recent, line => line.Contains(host, StringComparison.Ordinal) && !line.Contains("search", StringComparison.Ordinal));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnotherLoadoutBayIsSaidWithoutAQuestionUntilConnectIsPressed(bool anotherProtocol) => Ui.Run(async () =>
    {
        // A newer one, which Loadout never replaces unasked.
        using var ps2 = Another(out var host, "99.0.0", anotherProtocol ? BayWire.ProtocolVersion + 1 : BayWire.ProtocolVersion);
        using var app = Ticked(host, null);
        app.BundledBay = [1, 2, 3];
        var games = app.Main.Installed;

        app.Main.Start(reconnect: false);
        await Done(app);
        Assert.Equal((StatusKind.Warn, "The PS2 has another version of Loadout Bay", "Connect again to change it."), (games.Status.Kind, games.Status.Headline, games.Status.Detail));
        Assert.DoesNotContain(app.Questions, question => question.Title.Contains("Loadout Bay", StringComparison.Ordinal));
        Assert.Equal(!anotherProtocol, games.IsConnected);

        // Nor where the games are read again by themselves, as after a change of the disk that the PS2 cleared up.
        games.ReadAgainCommand.Execute(null);
        await Done(app);
        Assert.Equal("The PS2 has another version of Loadout Bay", games.Status.Headline);
        Assert.DoesNotContain(app.Questions, question => question.Title.Contains("Loadout Bay", StringComparison.Ordinal));

        games.ConnectCommand.Execute(null);
        await Done(app);
        Assert.Contains(app.Questions, question => question.Title == "Put an older Loadout Bay on the PS2?");
        Assert.Empty(ps2.StartedElfs);
    });

    [Fact]
    public Task AnOlderLoadoutBayFollowsAsSettingsSayAndNoSearchComesAfterItEither() => Ui.Run(async () =>
    {
        // Not disposed at the end: it goes off below.
        var ps2 = Another(out var host, "0.0.1", BayWire.ProtocolVersion);
        using var search = new Searches();
        using var app = Ticked(host, null, settings => settings with { CheckForUpdates = true });
        app.BundledBay = [0x7F, (byte)'E', (byte)'L', (byte)'F', .. new byte[1000]];

        // It takes the new one and starts it, and goes off as that is saved: the Connect after it finds nobody, and doesn't look for one.
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandElfSave)
            {
                ps2.Dispose();
            }
        };
        app.Main.Start(reconnect: false);
        await Done(app);

        Assert.Single(ps2.StartedElfs);
        Assert.Contains(app.Log.Recent, line => line.StartsWith("Couldn't reach the PS2", StringComparison.Ordinal));
        Assert.Equal(0, search.Count);
        Assert.Empty(app.Questions);
    });

    // As after each update of Loadout: the new Loadout Bay runs, and the Connect after it is still the start's, so what follows that one asks nothing either.
    [Fact]
    public Task TheConnectAfterLoadoutBaysUpdateAsksNothingEither() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Version = "0.12.0-dev.1";
        ps2.Cards[0] = new FakeCard().WithSave(SaveBackupsTests.Kh2Save());
        using var app = Ticked(host, null, settings => settings with { CheckForUpdates = true });
        app.BundledBay = AppFixtures.Elf(70_000, 7);
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandElfRun)
            {
                ps2.Version = ProductInfo.Version;
            }
        };

        app.Main.Start(reconnect: false);
        await Done(app);
        await Ui.Until(() => app.Main.UpdateWaits() is null);
        await Done(app);
        Assert.Single(ps2.StartedElfs);
        Assert.Equal((true, ProductInfo.Version), (app.Main.Installed.IsConnected, app.Main.Installed.BayVersion));
        Assert.Empty(app.Questions);

        app.Main.Installed.ConnectCommand.Execute(null);
        await Ui.Until(() => app.Questions.Count > 0);
        await Done(app);
        Assert.Equal(["Back up this PS2's saves at each Connect?"], app.Questions.Select(question => question.Title));
    });

    // A save written to memory card 1 whose connection was lost, as an earlier Loadout left it.
    private static async Task CutWrite(TestApp app, FakeLoadoutBay ps2, string host)
    {
        Task<LoadoutBayClient> Reach(CancellationToken ct) => LoadoutBayClient.ConnectAsync(host, BayWire.Port, ct);
        CardRead read;
        string key;
        using (var bay = await Reach(CancellationToken.None))
        {
            var info = await bay.GetConsoleInfoAsync();
            key = info.ConsoleKey!;
            read = (await Ps2CardReader.ReadAsync(bay, info, null, CancellationToken.None)).Cards[0];
        }

        ps2.HangUpOn = (BayWire.CommandPathWrite, 2);
        var card = new RealCard(Reach, 0, CardSource.OfSlot(key, 0), new CardJobs(app.SaveStore, app.Folder), () => read);
        await Assert.ThrowsAsync<LoadoutBayException>(() => card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save()) { Title = "KINGDOM HEARTS II" }], null, CancellationToken.None));
        ps2.HangUpOn = null;
    }

    private static FakeLoadoutBay Another(out string host, string version, uint protocol)
    {
        var address = new IPAddress([127, 78, (byte)(Environment.ProcessId % 250 + 1), (byte)(Interlocked.Increment(ref _last) % 250 + 1)]);
        host = address.ToString();
        return new FakeLoadoutBay(protocolVersion: protocol, version: version, disk: new BayFreeSpace(976_773_168, 864_000_000), games: [("PP.SLUS-20001.HDL.One", BayGameTests.Synthetic("One", "SLUS_200.01"))], at: address);
    }

    private static int _last;

    private static TestApp Ticked(string host, SavedInstalledGames? saved, Func<AppSettings, AppSettings>? change = null) => new(before =>
    {
        Ps2Tests.At(before, host, settings => (change?.Invoke(settings) ?? settings) with { ConnectAtStart = true });
        if (saved is not null)
        {
            before.SavedList.Replace(saved.Games, saved.SavedAt, saved.Ps2);
        }
    });

    // The list a Loadout before this one left behind.
    private static async Task<SavedInstalledGames> Saved(string host)
    {
        using var first = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(first);
        return first.SavedList.Load()!;
    }

    private static async Task Done(TestApp app)
    {
        await Ui.Idle();
        await Ui.Until(() => !app.Main.Installed.IsConnectRunning && app.Main.Installed.CanConnect && app.Main.Installed.Status.Kind != StatusKind.Busy && app.Main.BayTurn.Holder is null);
        await Ui.Idle();
    }

    /// <summary>The search of the network, on and counted in place of off: it finds nothing, and none may come from the tick.</summary>
    private sealed class Searches : IDisposable
    {
        private readonly StartOptions _before = StartOptions.Current;
        private int _count;

        public Searches() => StartOptions.Current = _before with
        {
            Search = new NetworkSearch(
                off: false,
                () => [new LocalNetwork(IPAddress.Loopback, 24)],
                (_, _, _) =>
                {
                    Interlocked.Increment(ref _count);
                    return Task.FromResult<IReadOnlyList<FoundBay>>([]);
                }),
        };

        public int Count => Volatile.Read(ref _count);

        public void Dispose() => StartOptions.Current = _before;
    }
}
