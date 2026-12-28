using System.Net;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>
/// What a person meets who connects for the first time: the search for the PS2 by Connect on each page, whose address it sets and when it asks,
/// and the place on the hard disk that Loadout Bay is offered. The network searched is the tests' own: it says what it is told to.
/// </summary>
public sealed class FirstUseTests
{
    private const string Typed = "10.0.0.9";

    public static TheoryData<string> Pages => ["Installed Games", "Apps", "PS2 Setup"];

    // Nothing in Settings: the only PS2 that answers is taken unasked, and the page reads it.
    [Theory]
    [MemberData(nameof(Pages))]
    public Task ConnectWithoutAnAddressTakesTheOnlyPs2Found(string page) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp();
        using var search = new Search(() => [Found(host)]);

        await Press(app, page, find: false);

        Assert.DoesNotContain(app.Questions, question => question.Title.StartsWith("Loadout Bay is at", StringComparison.Ordinal));
        Assert.Equal(host, app.Main.Settings.Host);
        Assert.Contains(BayWire.CommandHello, ps2.Commands);
    });

    // An address in Settings goes only by a yes, whichever page looked, and whether it stood there before the search or was typed while it
    // ran: the PS2 that answers may be another one in the house.
    [Theory]
    [MemberData(nameof(Pages))]
    public Task AnAddressInSettingsGoesOnlyByAYes(string page) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);

        // Typed in Settings during the seconds of Connect's search, which began without one.
        using (var app = new TestApp())
        using (new Search(() =>
        {
            app.Main.Settings.Host = Typed;
            return [Found(host)];
        }))
        {
            await Press(app, page, find: false);
            Asked(app, host);
            Assert.Equal(Typed, app.Main.Settings.Host);
        }

        // There before, and the button that looks was pressed.
        using (var app = new TestApp(before => Ps2Tests.At(before, Typed)))
        using (new Search(() => [Found(host)]))
        {
            await Press(app, page, find: true);
            Asked(app, host);
            Assert.Equal(Typed, app.Main.Settings.Host);
            Assert.Empty(ps2.Commands);

            app.Confirm = question => question.Title.StartsWith("Loadout Bay is at", StringComparison.Ordinal);
            await Press(app, page, find: true);
            Assert.Equal(host, app.Main.Settings.Host);
        }

        static void Asked(TestApp app, string host)
        {
            var asked = Assert.Single(app.Questions, question => question.Title.StartsWith("Loadout Bay is at", StringComparison.Ordinal));
            Assert.Equal("Loadout Bay is at " + host, asked.Title);
            Assert.StartsWith("Settings has another address for it, " + Typed + ".", asked.Body, StringComparison.Ordinal);
            Assert.Equal("_Keep " + Typed, asked.CancelLabel);
        }
    });

    // After a Connect that got no answer the question names the address that didn't answer, but only while that one is still in Settings.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AfterNoAnswerTheQuestionNamesTheAddressThatIsSet(bool typed) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        const string Silent = "127.77.0.1";
        using var app = new TestApp(before => Ps2Tests.At(before, Silent));
        using var search = new Search(() =>
        {
            if (typed)
            {
                app.Main.Settings.Host = Typed;
            }

            return [Found(host)];
        });

        await Press(app, "Installed Games", find: false);

        var asked = Assert.Single(app.Questions);
        Assert.StartsWith(typed ? "Settings has another address for it, " + Typed + "." : "It didn't answer at " + Silent + ", the address in Settings.", asked.Body, StringComparison.Ordinal);
        Assert.Equal(typed ? Typed : Silent, app.Main.Settings.Host);
    });

    // Settings has the button too: its line names it as it is called, says what every page says where there is no PS2, and Logs who ended it.
    [Fact]
    public Task SettingsNamesTheButtonThatLooks() => Ui.Run(async () =>
    {
        const string Enter = "Enter the PS2's address, or press Find the PS2.";
        using var app = new TestApp();
        var settings = app.Main.Settings;
        Assert.Equal((Enter, "_Find the PS2"), (settings.AddressNote, settings.FindLabel));
        using (new Search(() => []))
        {
            settings.FindBayCommand.Execute(null);
            await Ui.Until(() => !settings.IsFinding);
            Assert.Equal((BaySearch.CantFind + ". Check that:", true), (settings.AddressNote, settings.NoteIsNoneFound));
            Assert.Contains(app.Log.Recent, line => line.EndsWith("Find the PS2: no Loadout Bay answered.", StringComparison.Ordinal));
        }

        using (new Search(() =>
        {
            settings.CancelFindCommand.Execute(null);
            return [];
        }))
        {
            settings.FindBayCommand.Execute(null);
            await Ui.Until(() => !settings.IsFinding);
            await Ui.Idle();
            Assert.Equal(Enter, settings.AddressNote);
            Assert.Contains(app.Log.Recent, line => line.EndsWith("The search for the PS2 was cancelled.", StringComparison.Ordinal));
        }

        settings.Host = "192.168.1.50";
        Assert.Equal("The address Loadout Bay shows on the TV. Another PS2's address adds that one.", settings.AddressNote);
    });

    // Games ready to install and no address: Connect finds the PS2, so nobody is sent to Settings first.
    [Fact]
    public Task AnInstallWithoutAnAddressIsSentToConnect() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var search = new Search(() => []);
        await Ps2Tests.Queue(app, "SLUS_200.05");

        // As with the list kept from an earlier Connect, once its news of the games just added is over.
        app.Main.Install.ReplaceInstalled([], null);
        Assert.Equal("1 of 1 ready to install", app.Main.Install.Status.Headline);
        Assert.Equal(BaySearch.NoAddress(StartOptions.Current.Search), app.Main.Install.Status.Detail);
        Assert.StartsWith("Connect on Installed Games finds the PS2.", app.Main.Install.Status.Detail, StringComparison.Ordinal);
    });

    // The same words on Back up discs, whose line goes on in a sentence of its own.
    [Fact]
    public Task BackUpDiscsHearsWhyItsInstallDidntStart() => Ui.Run(async () =>
    {
        using var ps2 = new FakeLoadoutBay(disk: null, at: IPAddress.Parse("127.77.0.2"));
        using var app = new TestApp();
        using var search = new Search(() => []);
        async Task<string?> Install(string host)
        {
            var (result, why) = await app.Main.Install.InstallNowAsync(InstallTarget.Ps2(host), app.Game("SLUS_200.05", "Five"), null, _ => { }, DrivesTests.Quiet, CancellationToken.None);
            Assert.Null(result);
            return why;
        }

        Assert.Equal(BayWire.NoHardDiskForGames, await Install("127.77.0.2") + ".");
        Assert.Equal("No PS2 address. " + BaySearch.NoAddress(StartOptions.Current.Search), await Install(string.Empty) + ".");
    });

    // The line and its button on Installed Games: there after a Connect to a Loadout Bay from the stick, off with the reason while Loadout Bay
    // is busy for the Apps page, which does the work, and gone once it is done. Nothing it says stays after it.
    [Fact]
    public Task LoadoutBayGoesToTheHardDiskFromInstalledGamesOnceNothingElseRuns() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.ConsoleInfo += "bay=mass0:/loadout-bay.elf\n";
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true, BundledBay = [.. Enumerable.Range(0, 70_000).Select(i => (byte)i)] };
        await Ps2Tests.Connect(app);
        var games = app.Main.Installed;
        await Ui.Until(() => games.OffersPutBay && games.CanPutBay && app.Main.BayTurn.Holder is null && app.Main.UpdateWaits() is null);
        Assert.Null(games.PutBayTip);
        var before = games.Status;
        var told = new List<string?>();
        games.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        // The Apps page works.
        Private.Call(app.Main.Apps, "Begin", PageWork.Changes("wLaunchELF"));
        Assert.False(games.CanPutBay);
        Assert.Equal("Loadout Bay is busy. The Apps page is using it. Try again when it's done.", games.PutBayTip);
        Assert.Contains(nameof(games.CanPutBay), told);
        Assert.Contains(nameof(games.PutBayTip), told);
        games.PutBayCommand.Execute(null);
        await Ui.Until(() => !games.IsPuttingBay);
        Assert.Same(before, games.Status);
        told.Clear();
        Private.Call(app.Main.Apps, "End");
        Assert.True(games.CanPutBay);
        Assert.Contains(nameof(games.CanPutBay), told);
        await Ui.Until(() => app.Main.BayTurn.Holder is null);

        // A game installs. One that began while the Apps page read for the button ends the same way: nothing done, and no line that stays.
        app.Main.SelectedPage = app.Main.Pages[4];
        await Ui.Until(() => !app.Main.Apps.IsBusy && app.Main.Apps.Bay is not null && app.Main.BayTurn.Holder is null);
        await Ps2Tests.Queue(app, "SLUS_200.05");
        using (var hold = new Ps2Tests.BayHold(ps2))
        {
            app.Main.Install.InstallCommand.Execute(null);
            await Ui.Until(() => hold.IsHeld);
            Assert.False(games.CanPutBay);
            Assert.Equal("Loadout Bay is installing a game. Apps can change when it's done.", games.PutBayTip);
            var late = await app.Main.Apps.PutBayOnDiskForAsync(_ => { }, null);
            Assert.Equal((true, false), (late!.AppsBusy, late.Touched));
        }

        await Ui.Until(() => !app.Main.Install.IsInstalling && app.Main.Install.Status.Kind != StatusKind.Busy && games.CanPutBay);

        // Put there, the line is gone, without another Connect.
        await Ps2Tests.Connect(app);
        await Ui.Until(() => games.OffersPutBay && games.CanPutBay && app.Main.BayTurn.Holder is null && app.Main.UpdateWaits() is null);
        games.PutBayCommand.Execute(null);
        await Ui.Until(() => !games.IsPuttingBay && games.Status.Kind != StatusKind.Busy && app.Main.BayTurn.Holder is null);
        Assert.Equal("Loadout Bay " + ProductInfo.Version + " is on the hard disk", games.Status.Headline);
        Assert.False(games.OffersPutBay);
    });

    private static FoundBay Found(string host) => new(IPAddress.Parse(host), ProductInfo.Version, BayWire.ProtocolVersion, true);

    // A press of a page's Connect, or of the button that looks, until the page has done all of it.
    private static async Task Press(TestApp app, string page, bool find)
    {
        var (games, apps, setup) = (app.Main.Installed, app.Main.Apps, app.Main.Setup);
        (page switch
        {
            "Apps" => find ? apps.FindBayCommand : apps.RefreshCommand,
            "PS2 Setup" => find ? setup.FindBayCommand : setup.ConnectCommand,
            _ => find ? games.FindBayCommand : games.ConnectCommand,
        }).Execute(null);
        await Ui.Idle();
        await Ui.Until(() => !games.IsConnectRunning && games.CanConnect && !apps.IsBusy && setup.IsIdle && app.Main.BayTurn.Holder is null && app.Main.UpdateWaits() is null);
        await Ui.Idle();
    }

    /// <summary>The network's search as the test says it goes, in place of the one that is off in every other test; off again at its end.</summary>
    private sealed class Search : IDisposable
    {
        private readonly StartOptions _before = StartOptions.Current;

        public Search(Func<IReadOnlyList<FoundBay>> finds) => StartOptions.Current = _before with
        {
            Search = new NetworkSearch(
                off: false,
                () => [new LocalNetwork(IPAddress.Loopback, 24)],
                async (_, _, stop) =>
                {
                    await Task.Yield();
                    var found = finds();
                    stop.ThrowIfCancellationRequested();
                    return found;
                }),
        };

        public void Dispose() => StartOptions.Current = _before;
    }
}
