using System.Windows.Controls;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Files;
using static Loadout.App.Ps2Tests;

namespace Loadout.App;

/// <summary>A Loadout Bay that takes the connection and doesn't answer, as each page's Connect says it: in one voice, with nothing older over it.</summary>
public sealed class SilentPs2Tests
{
    // Reset: connections wait for a Loadout Bay at work already, as those of the pages before gave up, so the PS2 takes the next one only to end it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task EveryPagesConnectSaysToLookAtTheTv(bool readBefore, bool reset = false) => Ui.Run(async () =>
    {
        using var held = new ManualResetEventSlim();
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host));
        var (games, apps, setup) = (app.Main.Installed, app.Main.Apps, app.Main.Setup);
        if (readBefore)
        {
            PutApp(ps2, "SNES", "SNES Station");
            await OpenApps(app, "SNES Station");
            await OpenFiles(app);
        }

        var asked = app.Questions.Count;
        ps2.BeforeCommand = _ => held.Wait(TimeSpan.FromSeconds(20));
        ps2.ConnectionsReset = reset ? int.MaxValue : 0;
        LoadoutBayClient.GreetingWait.Value = reset ? null : TimeSpan.FromMilliseconds(300);

        // Each press is one connection, whatever it comes to: another PC's work on this PS2 goes on beside it. It shows that it tried, and it is in Logs.
        // Going to a page asks nothing of a PS2 that didn't answer.
        async Task Press(object page, System.Windows.Input.ICommand connect, Func<PageStatus> says)
        {
            var (taken, said) = (ps2.ConnectionsTaken, Said());
            app.Main.SelectedPage = app.Main.Pages.Single(each => ReferenceEquals(each.Content, page));
            await Quiet();
            Assert.Equal(taken, ps2.ConnectionsTaken);
            var before = says();
            connect.Execute(null);
            Assert.Equal(StatusKind.Busy, says().Kind);
            await Quiet();
            Assert.NotSame(before, says());
            Assert.Equal((said + 1, "Loadout Bay doesn't answer"), (Said(), says().Headline));
            if (reset)
            {
                // One that is held waits behind the first until Loadout Bay goes on (SilentBayTests counts those).
                Assert.Equal(taken + 1, ps2.ConnectionsTaken);
            }
        }

        int Said() => app.Log.Recent.Count(line => line.StartsWith("Loadout Bay doesn't answer", StringComparison.Ordinal));
        async Task Quiet()
        {
            await Ui.Idle();
            await Ui.Until(() => app.Main.BayTurn.Holder is null && !games.IsConnectRunning && games.CanConnect && !apps.IsBusy && setup.IsIdle);
            await Ui.Idle();
        }

        for (var press = 0; press < 2; press++)
        {
            await Press(games, games.ConnectCommand, () => games.Status);
            await Press(apps, apps.RefreshCommand, () => apps.Status);
            await Press(setup, setup.ConnectCommand, () => setup.ShownStatus);
        }

        Assert.All(new[] { games.Status, apps.Status, setup.ShownStatus }, status =>
        {
            Assert.Equal((StatusKind.Error, "Loadout Bay doesn't answer", string.Empty), (status.Kind, status.Headline, status.Link));
            Assert.StartsWith(BaySearch.OnButSilent, status.Detail, StringComparison.Ordinal);
        });
        Assert.Equal(readBefore ? " The list is from before." : string.Empty, games.Status.Detail[BaySearch.OnButSilent.Length..]);
        Assert.Equal(asked, app.Questions.Count);
        if (!readBefore)
        {
            Assert.Equal(("The PS2", "Doesn't answer"), (setup.MemoryCards.Groups[0].Items[0].Name, setup.MemoryCards.Groups[0].Items[0].Detail));
        }

        // The PS2 is free: one page's Connect reads it, and the others say so no more.
        held.Set();
        ps2.ConnectionsReset = 0;
        LoadoutBayClient.GreetingWait.Value = null;
        await Connect(app);
        Assert.All(new[] { apps.Status, setup.ShownStatus }, status => Assert.NotEqual(StatusKind.Error, status.Kind));
    });

    // It waits up to half a minute for the answer: Cancel stops it at once, on Installed Games as on the other pages.
    [Fact]
    public Task ThePressedConnectOfInstalledGamesCanBeCancelled() => Ui.Run(async () =>
    {
        using var held = new ManualResetEventSlim();
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host));
        var games = app.Main.Installed;
        ps2.BeforeCommand = _ => held.Wait(TimeSpan.FromSeconds(20));
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => app.Main.BayTurn.Holder is not null);
        Assert.Equal((StatusKind.Busy, true), (games.Status.Kind, games.IsSearching));

        var pressed = System.Diagnostics.Stopwatch.StartNew();
        games.CancelSearchCommand.Execute(null);
        await Ui.Until(() => !games.IsConnectRunning);
        Assert.True(pressed.Elapsed < TimeSpan.FromSeconds(5), pressed.Elapsed.ToString());
        Assert.Equal((StatusKind.Warn, "Connect cancelled", false, true), (games.Status.Kind, games.Status.Headline, games.IsSearching, games.CanConnect));

        held.Set();
        await Connect(app);
        Assert.False(games.IsSearching);
    });

    // A job's connection too: one, and what to do under what became of the job.
    [Fact]
    public Task AJobsConnectionIsOneToo() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host)) { Answer = _ => new QuestionAnswer(0, string.Empty), Confirm = _ => true };
        PutApp(ps2, "SNES", "SNES Station");
        await OpenApps(app, "SNES Station");
        var files = await OpenFiles(app);
        await app.Settled();
        var (games, apps, setup) = (app.Main.Installed, app.Main.Apps, app.Main.Setup);
        games.SetSelection([games.Games[0]]);
        var file = Path.Combine(app.Made("From"), "x.txt");
        File.WriteAllBytes(file, new byte[3000]);
        foreach (var (job, status) in new (Action, Func<PageStatus>)[]
        {
            (() => games.RemoveCommand.Execute(null), () => games.Status), (() => apps.RemoveCommand.Execute(null), () => apps.Status),
            (() => files.Drop(new DropInto(Place.Stick, string.Empty), [file]), () => setup.ShownStatus),
        })
        {
            var taken = ps2.ConnectionsTaken;
            ps2.ConnectionsReset = int.MaxValue;
            job();
            await Ui.Until(() => ps2.ConnectionsTaken > taken);
            await app.Settled();
            await Ui.Until(() => status().Kind == StatusKind.Error);
            Assert.Contains(BaySearch.OnButSilent, status().Detail, StringComparison.Ordinal);
            Assert.Equal(taken + 1, ps2.ConnectionsTaken);
            ps2.ConnectionsReset = 0;
            await app.Settled();
        }
    });

    // A game selected has its OPL settings read by itself. Each connection that a PS2 at work refuses brings another PC's install nearer its end, so once a read of
    // the page got no answer, going down the list asks nothing more. GAME DETAILS says why it shows no settings, and to connect.
    [Theory]
    [InlineData("reset")]
    [InlineData("held")]
    [InlineData("the page's Connect")]
    public Task GoingDownTheListAsksAPs2ThatDidntAnswerOnlyOnce(string how) => Ui.Run(async () =>
    {
        using var held = new ManualResetEventSlim();
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host));
        await Connect(app);
        var games = app.Main.Installed;
        void Select(int at)
        {
            games.SelectedGame = games.Games[at % games.Games.Count];
            games.SetSelection([games.SelectedGame]);
        }

        async Task Read() => await Ui.Until(() => !games.IsReadingSettings && app.Main.BayTurn.Holder is null);
        Select(0);
        await Read();
        Assert.True(games.CanEditSettings, games.DetailsHelp);
        var taken = ps2.ConnectionsTaken;
        ps2.ConnectionsReset = how == "held" ? 0 : int.MaxValue;
        if (how == "held")
        {
            ps2.BeforeCommand = _ => held.Wait(TimeSpan.FromSeconds(20));
            LoadoutBayClient.GreetingWait.Value = TimeSpan.FromMilliseconds(300);
        }
        else if (how == "the page's Connect")
        {
            games.ConnectCommand.Execute(null);
            await Ui.Until(() => games.Status.Kind == StatusKind.Error && !games.IsConnectRunning && games.CanConnect);
        }

        // Quickly, as with the key held down, and slowly.
        var said = new HashSet<string>(StringComparer.Ordinal);
        for (var at = 1; at <= 60; at++)
        {
            Select(at);
            if (at > 20)
            {
                await Read();
                Assert.Equal((false, true), (games.CanEditSettings, games.DetailsHelpIsError));
                said.Add(games.DetailsHelp);
            }
        }

        held.Set();
        (ps2.BeforeCommand, LoadoutBayClient.GreetingWait.Value) = (null, null);
        await Task.Delay(300);
        Assert.Equal(taken + 1, ps2.ConnectionsTaken);
        Assert.Equal("The PS2 didn't answer, so this game's modes and transfer can't be changed. Connect first.", Assert.Single(said));

        // A Connect that went well, on whichever page, reads the settings of the game selected, and going down the list reads them again.
        ps2.ConnectionsReset = 0;
        if (how == "held")
        {
            app.Main.SelectedPage = app.Main.Pages[5];
            app.Main.Setup.ConnectCommand.Execute(null);
            await Ui.Until(() => app.Main.Setup.HasRead && app.Main.Setup.IsIdle);
            app.Main.SelectedPage = app.Main.Pages[0];
        }
        else
        {
            // The new list selects the game anew: on screen its rows went and came back.
            await Connect(app);
            games.SelectedGame = null;
            Select(60);
        }

        await Ui.Until(() => games.CanEditSettings && !games.IsReadingSettings);
        await app.Settled();
        taken = ps2.ConnectionsTaken;
        Select(61);
        await Ui.Until(() => games.CanEditSettings && !games.IsReadingSettings);
        Assert.Equal(taken + 1, ps2.ConnectionsTaken);
    });

    // Loadout Bay answered a connection, whoever made it: no page stays silent after that. The settings of the game selected are read as the page is opened, those
    // of the next one as it is selected, and Apps and PS2 Setup read by themselves again.
    [Theory]
    [InlineData("several games' modes")]
    [InlineData("an app removed")]
    [InlineData("a file copied")]
    [InlineData("a card's save backed up")]
    [InlineData("an install")]
    [InlineData("an update of Loadout Bay")]
    public Task AnyJobThatWasAnsweredEndsTheSilenceOfEveryPage(string job) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host))
        {
            Answer = _ => new QuestionAnswer(0, string.Empty), Confirm = _ => true, BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version),
        };
        PutApp(ps2, "SNES", "SNES Station");
        await OpenApps(app, "SNES Station");
        var (games, apps, setup) = (app.Main.Installed, app.Main.Apps, app.Main.Setup);
        async Task Open(object page)
        {
            app.Main.SelectedPage = app.Main.Pages.Single(each => ReferenceEquals(each.Content, page));
            await Quiet();
        }

        async Task Quiet()
        {
            await app.Settled();
            await Ui.Until(() => app.Main.BayTurn.Holder is null && !games.IsReadingSettings && games.CanConnect && !apps.IsBusy && setup.IsIdle);
            await app.Settled();
        }

        async Task Select(int at)
        {
            games.SelectedGame = games.Games[at];
            games.SetSelection([games.SelectedGame]);
            await Quiet();
        }

        var readsSetup = job is "a file copied" or "a card's save backed up";
        if (readsSetup)
        {
            await OpenFiles(app);
        }

        if (job == "an install")
        {
            await Queue(app, "SLUS_200.05");
        }

        // Each page asks once, and gets no answer.
        await Open(games);
        ps2.ConnectionsReset = int.MaxValue;
        await Select(0);
        apps.RefreshCommand.Execute(null);
        await Quiet();
        apps.IsOutdated();
        await Open(setup);
        var taken = ps2.ConnectionsTaken;
        await Open(games);
        await Select(1);
        await Open(apps);
        await Open(setup);
        await Open(games);
        Assert.Equal((taken, false, StatusKind.Error, readsSetup), (ps2.ConnectionsTaken, games.CanEditSettings, apps.Status.Kind, setup.HasRead));

        // The PS2 is free again, and a job goes well.
        ps2.ConnectionsReset = 0;
        switch (job)
        {
            case "several games' modes":
                games.SetSelection([.. games.Games]);
                games.Several.CompatibilityModes[2].IsSet = true;
                games.Several.SaveCommand.Execute(null);
                await Ui.Until(() => games.Status.Headline == "Changed 2 games");
                break;
            case "an app removed":
                apps.SelectedApp = apps.Apps.Single(row => row.View.App?.Title == "SNES Station");
                apps.RemoveCommand.Execute(null);
                await Ui.Until(() => apps.IsIdle && apps.Status.Kind == StatusKind.Ok);
                apps.IsOutdated();
                break;
            case "a file copied":
                var file = Path.Combine(app.Made("From"), "x.txt");
                File.WriteAllBytes(file, new byte[3000]);
                setup.Files.Drop(new DropInto(Place.Stick, string.Empty), [file]);
                await Ui.Until(() => ps2.PathFiles.ContainsKey("mass0:/x.txt") && !setup.Files.JobRuns);
                break;
            case "a card's save backed up":
                await Open(setup);
                setup.ShowsCardsTab = true;
                var cards = setup.MemoryCards;
                cards.SelectedRow = cards.Rows.OfType<CardItem>().Single(card => card.Key == CardList.SlotKey(0));
                await Ui.Until(() => cards.Saves.Count > 0);
                cards.SelectSaves([cards.Saves[0]]);
                var before = setup.ShownStatus;
                cards.BackUpItem.Run.Execute(null);
                await Ui.Until(() => setup.IsIdle && setup.ShownStatus.Kind != StatusKind.Busy && !ReferenceEquals(setup.ShownStatus, before));
                Assert.True(setup.ShownStatus.Kind == StatusKind.Ok, setup.ShownStatus.LogLine);
                break;
            case "an install":
                app.Main.Install.InstallCommand.Execute(null);
                await Ui.Until(() => !app.Main.Install.IsInstalling && app.Main.Install.Status.Headline == "Installed 1 game");
                break;
            default:
                ps2.Version = "0.12.0-dev.390";
                games.ConnectCommand.Execute(null);
                await Ui.Until(() => ps2.Version == ProductInfo.Version && !games.IsConnectRunning, "the update");
                break;
        }

        await Quiet();
        await Open(setup);
        Assert.Equal((true, true), (setup.HasRead, setup.ShownStatus.Kind != StatusKind.Error));
        taken = ps2.ConnectionsTaken;
        await Open(apps);
        Assert.True(ps2.ConnectionsTaken > taken, apps.Status.LogLine);
        Assert.NotEqual(StatusKind.Error, apps.Status.Kind);

        // The game that was selected all the while (that job took both), then each as it is selected.
        await Open(games);
        if (job != "several games' modes")
        {
            Assert.True(games.CanEditSettings, games.DetailsHelp);
        }

        await Select(0);
        Assert.True(games.CanEditSettings, games.DetailsHelp);
        await Select(1);
        Assert.True(games.CanEditSettings, games.DetailsHelp);
    });

    // The list comes again while another page is shown, so nothing on the screen selects the game anew.
    [Fact]
    public Task TheGameSelectedIsReadAfterAConnectThatEndedOnAnotherPage() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host));
        await Connect(app);
        var games = app.Main.Installed;
        ps2.ConnectionsReset = int.MaxValue;
        games.SelectedGame = games.Games[0];
        games.SetSelection([games.Games[0]]);
        await Ui.Until(() => !games.IsReadingSettings && app.Main.BayTurn.Holder is null);
        app.Main.SelectedPage = app.Main.Pages[^1];
        ps2.ConnectionsReset = 0;
        await Connect(app);
        await app.Settled();
        app.Main.SelectedPage = app.Main.Pages[0];
        await Ui.Until(() => !games.IsReadingSettings && app.Main.BayTurn.Holder is null);
        Assert.True(games.CanEditSettings, games.DetailsHelp);
    });

    // Modes typed for a game, which is selected again while the PS2 doesn't answer: nothing is asked, and they come back with the next Connect.
    [Theory]
    [InlineData("here")]
    [InlineData("on PS2 Setup")]
    public Task WhatWasTypedComesBackAfterTheSilence(string connects) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host)) { Confirm = _ => true };
        await Connect(app);
        var games = app.Main.Installed;
        using var view = new PageView(games, app.Main);
        var list = view.Named<ListView>("Installed games");
        async Task Read()
        {
            await app.Settled();
            await Ui.Until(() => !games.IsReadingSettings && app.Main.BayTurn.Holder is null);
            await app.Settled();
        }

        list.SelectedItem = games.Games[0];
        await Ui.Until(() => games.CanEditSettings);
        (games.EditorTitle, games.CompatibilityModes[2].IsSet) = ("Typed", true);
        list.SelectedItems.Add(games.Games[1]);
        await Connect(app);
        await Read();
        ps2.ConnectionsReset = int.MaxValue;
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.Status.Kind == StatusKind.Error && !games.IsConnectRunning && games.CanConnect);
        var taken = ps2.ConnectionsTaken;
        list.SelectedItem = null;
        list.SelectedItem = games.Games[0];
        await Read();
        Assert.Equal((taken, "Typed", false), (ps2.ConnectionsTaken, games.EditorTitle, games.CanEditSettings));

        ps2.ConnectionsReset = 0;
        if (connects == "here")
        {
            await Connect(app);
        }
        else
        {
            app.Main.SelectedPage = app.Main.Pages[5];
            app.Main.Setup.ConnectCommand.Execute(null);
            await Ui.Until(() => app.Main.Setup.HasRead && app.Main.Setup.IsIdle);
            app.Main.SelectedPage = app.Main.Pages[0];
        }

        await Read();
        Assert.True(games.CanEditSettings, games.DetailsHelp);
        Assert.Equal(("One", "Typed", "00100000", true), (games.SelectedGame!.Title, games.EditorTitle, string.Concat(games.CompatibilityModes.Select(mode => mode.IsSet ? '1' : '0')), games.IsDirty));
    });

    // Apps and PS2 Setup read by themselves as they are opened, once Loadout has connected. One that got no answer waits for a Connect.
    [Fact]
    public Task GoingBackToAPageAsksAPs2ThatDidntAnswerOnlyOnce() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host));
        await Connect(app);
        await app.Settled();
        var (games, apps, setup) = (app.Main.Installed, app.Main.Apps, app.Main.Setup);
        async Task Open(object page)
        {
            app.Main.SelectedPage = app.Main.Pages.Single(each => ReferenceEquals(each.Content, page));
            await app.Settled();
        }

        var taken = ps2.ConnectionsTaken;
        ps2.ConnectionsReset = int.MaxValue;
        for (var visit = 0; visit < 5; visit++)
        {
            await Open(apps);
            await Open(setup);
            await Open(games);
        }

        Assert.Equal(taken + 2, ps2.ConnectionsTaken);
        Assert.All(new[] { apps.Status, setup.ShownStatus }, status => Assert.Equal((StatusKind.Error, "Loadout Bay doesn't answer"), (status.Kind, status.Headline)));

        // After a Connect that went well they read again as they are opened.
        ps2.ConnectionsReset = 0;
        await Connect(app);
        await app.Settled();
        await Open(apps);
        await Ui.Until(() => apps.IsIdle && !apps.Status.NotReached && apps.ShowsList);
        await Open(setup);
        await Ui.Until(() => setup.HasRead && setup.IsIdle);
    });

    // The list is read again after a change of the page's own. Nobody pressed that Connect: a Cancel would leave its words in place of what the job came to, over a
    // list from before it.
    [Theory]
    [InlineData("Remove")]
    [InlineData("Give memory cards")]
    public Task TheReadAfterAJobHasNoCancel(string job) => Ui.Run(async () =>
    {
        using var held = new ManualResetEventSlim();
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host))
        {
            Choose = _ => 0, Answer = _ => new QuestionAnswer(0, string.Empty), Confirm = question => !question.Title.Contains("artwork", StringComparison.Ordinal),
        };
        await Connect(app);
        var games = app.Main.Installed;
        games.SetSelection([games.Games[0]]);
        var done = false;
        ps2.BeforeCommand = command =>
        {
            done |= command is BayWire.CommandDeleteGame or BayWire.CommandFileCommit;
            if (done && command == BayWire.CommandHello)
            {
                held.Wait(TimeSpan.FromSeconds(20));
            }
        };
        (job == "Remove" ? games.RemoveCommand : games.GiveCardsCommand).Execute(null);
        await Ui.Until(() => done && games.IsConnectRunning && app.Main.BayTurn.Holder is not null);
        Assert.Equal((StatusKind.Busy, false), (games.Status.Kind, games.IsSearching));

        held.Set();
        await Ui.Until(() => games.CanConnect && !games.IsConnectRunning && games.Status.Kind != StatusKind.Busy);

        // The news come back after the read, and then a save of PS2 Setup cut short is looked for, during which Connect is off.
        await app.Settled();
        Assert.Equal(StatusKind.Ok, games.Status.Kind);
        Assert.Matches(job == "Remove" ? "^Removed 1 game$" : " has a memory card$", games.Status.Headline);
        Assert.Equal(job == "Remove" ? 1 : 2, games.Games.Count);

        // The Connect after it, pressed, has it again.
        held.Reset();
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => app.Main.BayTurn.Holder is not null);
        await Ui.Idle();
        Assert.True(games.IsSearching);
        held.Set();
        await Ui.Until(() => games.CanConnect && !games.IsConnectRunning);
    });
}
