using Loadout.Apps;
using Loadout.Bay;
using Loadout.Fakes;
using Loadout.Files;
using static Loadout.App.Ps2Tests;

namespace Loadout.App;

/// <summary>What one page finds out about the PS2 and another shows: a hard disk's list that can't be read, and a connection that is back.</summary>
public sealed class FilesNewsTests
{
    private const string Lost = "onnection to Loadout Bay was lost";

    // F5 of the big test: the way to Check it… and Repair… is on Installed Games as well. Also where PS2 Setup shows the PS2 as it was before.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AListOfGamesThatCantBeReadLeadsToTheFilesTab(bool readBefore) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host));
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        if (readBefore)
        {
            await OpenFiles(app);
            app.Main.SelectedPage = app.Main.Pages[0];
        }

        ps2.PartListStatus = BayWire.StatusIo;
        ps2.PartitionListState = BayPartitionListState.Repairable;
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => !games.IsConnectRunning && games.CanConnect && games.Status.Kind == StatusKind.Error && app.Main.BayTurn.Holder is null);
        Assert.Equal(("Couldn't read the game list", FilesTexts.OpenFiles), (games.Status.Headline, games.Status.Link));
        Assert.StartsWith("The PS2's hard disk driver reported an error. " + FilesTexts.FilesChecksList, games.Status.Detail, StringComparison.Ordinal);

        app.Main.Follow(games.Status);

        await Ui.Until(() => setup.IsIdle && setup.ShownStatus.Link == FilesTexts.CheckList && app.Main.BayTurn.Holder is null);
        Assert.Equal((true, "Loadout can't read the hard disk's list of games"), (setup.ShowsFilesTab, setup.ShownStatus.Headline));

        // The panel has the headline, the text and the button, so the card has only when there is something to see.
        setup.Files.Open(setup.Files.Rows.OfType<PlaceItem>().Single(item => item.Row.Card?.Buttons.Contains(FilesTexts.CheckList) == true), byKey: false);
        await Ui.Idle();
        Assert.Equal(("", "Nothing to show until it's checked.", 0), (setup.Files.CardTitle, setup.Files.CardDetail, setup.Files.CardButtons.Count));

        // And the look there finds what is wrong.
        app.Main.Follow(setup.ShownStatus);
        await Ui.Until(() => setup.ShownStatus.Link == FilesTexts.RepairLink && app.Main.BayTurn.Holder is null);
        Assert.Equal(("", "Nothing to show until it's repaired.", 0), (setup.Files.CardTitle, setup.Files.CardDetail, setup.Files.CardButtons.Count));
    });

    // What isn't the list's own error isn't mended there.
    [Fact]
    public Task AnotherErrorLeadsNowhere() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host));
        var games = app.Main.Installed;
        ps2.ListGamesStatus = BayWire.StatusBusy;
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => !games.IsConnectRunning && games.CanConnect && games.Status.Kind != StatusKind.Busy && app.Main.BayTurn.Holder is null);
        Assert.False(games.IsConnected);
        Assert.Equal((false, string.Empty), (games.Status.Detail.Contains(FilesTexts.FilesChecksList, StringComparison.Ordinal), games.Status.Link));
    });

    // That nothing answered is over once a Connect reached the PS2, on whichever page: the others say so no more, also beside a list from before.
    [Theory]
    [InlineData("Installed Games", false)]
    [InlineData("Installed Games", true)]
    [InlineData("Apps", false)]
    [InlineData("Apps", true)]
    [InlineData("PS2 Setup", false)]
    [InlineData("PS2 Setup", true)]
    public Task ThatNothingAnsweredGoesOnceAnyPageReachedThePs2(string page, bool readBefore) => Ui.Run(async () =>
    {
        var ps2 = Ps2(out var host);
        Task? off = null;
        FakeLoadoutBay? back = null;
        try
        {
            PutApp(ps2, "SNES", "SNES Station");
            using var app = new TestApp(before => At(before, host));
            var (games, apps, setup) = (app.Main.Installed, app.Main.Apps, app.Main.Setup);
            if (readBefore)
            {
                await OpenApps(app, "SNES Station");
                await OpenFiles(app);
            }

            async Task Press(string name)
            {
                (name == "Apps" ? apps.RefreshCommand : name == "PS2 Setup" ? setup.ConnectCommand : games.ConnectCommand).Execute(null);
                await Ui.Until(() => !games.IsConnectRunning && games.CanConnect && !apps.IsBusy && setup.IsIdle && app.Main.BayTurn.Holder is null);
                await Ui.Idle();
            }

            app.Main.SelectedPage = app.Main.Pages[^1];
            await (off = Task.Run(ps2.Dispose));
            string[] pages = ["Installed Games", "Apps", "PS2 Setup"];
            foreach (var each in pages)
            {
                await Press(each);
            }

            PageStatus Of(string name) => name == "Apps" ? apps.Status : name == "PS2 Setup" ? setup.ShownStatus : games.Status;
            Assert.All(pages, each => Assert.Equal((StatusKind.Error, "Couldn't reach the PS2"), (Of(each).Kind, Of(each).Headline)));

            back = Ps2(out _, again: host);
            PutApp(back, "SNES", "SNES Station");
            await Press(page);

            Assert.All(pages, each => Assert.NotEqual(StatusKind.Error, Of(each).Kind));
            Assert.All(pages, each => Assert.DoesNotContain("answered", Of(each).Detail, StringComparison.Ordinal));
            if (page != "Installed Games")
            {
                Assert.Equal(
                    ("Not connected", readBefore ? "The list is from before; Connect reads it again." : BaySearch.Start(hasAddress: true)), (games.Status.Headline, games.Status.Detail));
            }

            if (page != "Apps")
            {
                Assert.Equal(("Not connected", readBefore ? "The list is from before; Connect again reads it." : BaySearch.Start(hasAddress: true)), (apps.Status.Headline, apps.Status.Detail));

                // Opened, it reads what it shows from before again.
                app.Main.SelectedPage = app.Main.Pages[4];
                await Ui.Until(() => (page != "Installed Games" && !readBefore) || (apps.Status.Kind == StatusKind.Ok && !apps.IsBusy));
            }

            if (page != "PS2 Setup" && !readBefore)
            {
                Assert.Equal(("The PS2", "Not connected"), (setup.MemoryCards.Groups[0].Items[0].Name, setup.MemoryCards.Groups[0].Items[0].Detail));
            }
        }
        finally
        {
            back?.Dispose();
            await (off ?? Task.Run(ps2.Dispose));
        }
    });

    // It is of the PS2 at that address alone: a Connect to another one, elsewhere or at the same address by now, says nothing of it.
    [Fact]
    public Task ThatNothingAnsweredStaysAfterAConnectToAnotherPs2() => Ui.Run(async () =>
    {
        var ps2 = Ps2(out var host);
        Task? off = null;
        try
        {
            PutApp(ps2, "SNES", "SNES Station");
            using var app = new TestApp(before => At(before, host));
            var (games, apps) = (app.Main.Installed, app.Main.Apps);
            await OpenApps(app, "SNES Station");
            var key = games.ReadInfo!.ConsoleKey;
            app.Main.SelectedPage = app.Main.Pages[^1];
            await (off = Task.Run(ps2.Dispose));
            games.ConnectCommand.Execute(null);
            await Quiet(app);
            apps.RefreshCommand.Execute(null);
            await Quiet(app);
            var said = (games.Status, apps.Status);
            Assert.Equal(("Couldn't reach the PS2", "Couldn't reach the PS2"), (said.Item1.Headline, said.Item2.Headline));

            foreach (var other in new[] { ListedPs2.Of("127.0.0.250", key, null), ListedPs2.Of(host, "FEDCBA9876543210", null) })
            {
                games.ConnectionIsBack(other);
                apps.ConnectionIsBack(other);
                Assert.Equal(said, (games.Status, apps.Status));
            }

            games.ConnectionIsBack(ListedPs2.Of(host, key, null));
            apps.ConnectionIsBack(ListedPs2.Of(host, key, null));
            Assert.Equal(("Not connected", "Not connected"), (games.Status.Headline, apps.Status.Headline));
        }
        finally
        {
            await (off ?? Task.Run(ps2.Dispose));
        }
    });

    // A Connect takes back only what a Connect or a read said. What became of a job stays, though the connection it lost is back, also where nobody saw it yet.
    [Theory]
    [InlineData("PS2 Setup", true)]
    [InlineData("Installed Games", true)]
    [InlineData("Installed Games", false)]
    public Task ThatAnAppWasntPutBackStaysOnceAnotherPageConnected(string other, bool seen) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        PutApp(ps2, "SNES", "SNES Station", ("BOOT.ELF.bak", AppFixtures.Elf(3000, 9)));
        using var app = new TestApp(before => At(before, host)) { Confirm = _ => true, Answer = _ => null };
        var (apps, setup) = (await OpenApps(app, "SNES Station"), app.Main.Setup);
        ps2.CutAfterSteps(1);
        apps.RestoreCommand.Execute(null);
        app.Main.SelectedPage = app.Main.Pages[seen ? 4 : 0];
        await Ui.Until(() => apps.IsIdle && apps.Status.Kind == StatusKind.Error);
        await Quiet(app);
        var said = apps.Status;
        Assert.Equal("SNES Station wasn't put back", said.Headline);
        Assert.Contains(Lost, said.Detail, StringComparison.Ordinal);

        app.Main.SelectedPage = app.Main.Pages[other == "PS2 Setup" ? 5 : 0];
        await Quiet(app);
        if (other == "PS2 Setup")
        {
            await Ui.Until(() => setup.HasRead);
        }
        else
        {
            await Connect(app);
        }

        await Quiet(app);
        app.Main.SelectedPage = app.Main.Pages[4];
        await Quiet(app);
        Assert.Equal((said.Headline, said.Detail), (apps.ShownStatus.Headline, apps.ShownStatus.Detail));
    });

    [Fact]
    public Task WhichGamesGotACardStaysOnceAnotherPageConnected() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host)) { Choose = _ => 0, Confirm = _ => true, Answer = _ => new QuestionAnswer(0, string.Empty) };
        await Connect(app);
        var games = app.Main.Installed;
        games.SetSelection([.. games.Games]);
        ps2.HangUpOn = (BayWire.CommandFileCommit, 3);
        games.GiveCardsCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Kind == StatusKind.Error);
        await Quiet(app);
        var said = games.Status;
        Assert.Equal("1 of 2 games have a memory card", said.Headline);
        Assert.Contains(Lost, said.Detail, StringComparison.Ordinal);

        app.Main.SelectedPage = app.Main.Pages[5];
        await Quiet(app);
        await Ui.Until(() => app.Main.Setup.HasRead);
        Assert.Equal((said.Headline, said.Detail), (games.Status.Headline, games.Status.Detail));
    });

    // A copy that stopped while the person was on another page: how far it came is told on Files first, whatever Connect came meanwhile. Seen there, the next one
    // ends it, as the tab shows what is on the PS2.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ACopysEndStaysUntilItWasSeen(bool seen) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host)) { Answer = _ => new QuestionAnswer(0, string.Empty), Confirm = _ => true };
        var tab = await OpenFiles(app);
        var setup = app.Main.Setup;
        var from = app.Made("From");
        foreach (var name in "xyz")
        {
            File.WriteAllBytes(Path.Combine(from, name + ".txt"), new byte[3000]);
        }

        ps2.CutAfterSteps(4);
        tab.Drop(new DropInto(Place.Stick, string.Empty), [.. Directory.GetFiles(from)]);
        app.Main.SelectedPage = app.Main.Pages[seen ? 5 : 0];
        await Ui.Until(() => ps2.WasCut && !tab.JobRuns);
        await Quiet(app);
        var said = setup.ShownStatus;
        Assert.Equal((StatusKind.Error, "The copy stopped: the connection to Loadout Bay was lost"), (said.Kind, said.Headline));
        Assert.Contains("1 of 3 files", said.Detail, StringComparison.Ordinal);

        for (var connects = 0; connects < 2; connects++)
        {
            app.Main.SelectedPage = app.Main.Pages[0];
            await Connect(app);
            await Quiet(app);
            app.Main.SelectedPage = app.Main.Pages[5];
            await Ui.Until(() => setup.IsIdle && tab.ShowsFolder && app.Main.BayTurn.Holder is null);
            await Quiet(app);
            Assert.Equal(!seen && connects == 0, setup.ShownStatus.Headline == said.Headline && setup.ShownStatus.Detail == said.Detail);
            Assert.Equal(!seen && connects == 0, setup.ShownStatus.Kind == StatusKind.Error);
        }

        // What a read of the tab's own said goes, seen or not.
        app.Main.SelectedPage = app.Main.Pages[0];
        await Quiet(app);
        setup.Show(tab, PageStatus.Of(FilesTexts.PlacesNotRead(new LoadoutBayException("The connection to Loadout Bay was lost.") { NoAnswer = true })));
        Assert.Contains(Lost, setup.Status.Headline, StringComparison.Ordinal);
        await Connect(app);
        Assert.DoesNotContain(Lost, setup.Status.Headline, StringComparison.Ordinal);
    });

    // Nothing reads the PS2 any more, nor waits for it.
    private static async Task Quiet(TestApp app)
    {
        await Ui.Idle();
        await Ui.Until(() => app.Main.BayTurn.Holder is null && app.Main.UpdateWaits() is null && !app.Main.Apps.IsBusy && app.Main.Setup.IsIdle
            && !app.Main.Installed.IsConnectRunning && app.Main.Installed.CanConnect);
        await Ui.Idle();
    }

    // F6 of the big test: a job lost the connection, then Installed Games' Connect went well. With another PS2 picked there, the news goes with the pages of the first.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheNewsOfALostConnectionGoesOnceAnotherPageConnected(bool another) => Ui.Run(async () =>
    {
        var ps2 = Ps2(out var host);
        Task? off = null;
        FakeLoadoutBay? back = null;
        try
        {
            using var app = new TestApp(before => At(before, host)) { Answer = _ => new QuestionAnswer(0, "My folder"), AskText = TestApp.AddsIt };
            var tab = await OpenFiles(app);
            var setup = app.Main.Setup;

            // The PS2 goes off as the folder is made, and doesn't answer any more.
            ps2.BeforePathRequest = (command, _) =>
            {
                if (command == BayWire.CommandPathMkdir && off is null)
                {
                    off = Task.Run(ps2.Dispose);
                    Thread.Sleep(100);
                    ps2.DropConnection();
                }
            };
            Do(tab, FileCommand.NewFolder);
            await Ui.Until(() => !tab.JobRuns && setup.IsIdle && tab.HasCard && app.Main.BayTurn.Holder is null);
            Assert.Contains(Lost, setup.ShownStatus.Headline, StringComparison.Ordinal);
            Assert.Equal(("", "Connect again to see what's there.", 0, true), (tab.CardTitle, tab.CardDetail, tab.CardButtons.Count, setup.ConnectIsPrimary));

            app.Main.SelectedPage = app.Main.Pages[0];
            back = Ps2(out _, again: host);
            if (another)
            {
                Another(back);
            }

            await Connect(app);
            Assert.DoesNotContain(Lost, setup.ShownStatus.Headline, StringComparison.Ordinal);
            if (another)
            {
                Assert.Null(setup.Snapshot);
                return;
            }

            app.Main.SelectedPage = app.Main.Pages[5];
            await Ui.Until(() => setup.IsIdle && tab.ShowsFolder && app.Main.BayTurn.Holder is null);
            Assert.NotEqual(StatusKind.Error, setup.ShownStatus.Kind);
            Assert.DoesNotContain(Lost, setup.ShownStatus.Headline + setup.ShownStatus.Detail, StringComparison.Ordinal);
        }
        finally
        {
            back?.Dispose();
            await (off ?? Task.Run(ps2.Dispose));
        }
    });
}
