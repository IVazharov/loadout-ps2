using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Files;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>OPL's partition changed on the Files tab: its header, rows and message, the way there from the other pages, and closing Loadout meanwhile.</summary>
public sealed partial class OplTests
{
    private const string Watch = "Show its progress";

    // Free HDBoot's menu starts OPL and Loadout Bay, which run from OPL's partition. OPL has no title.cfg, as where its folder was made by hand.
    private static void WithMenu(FakeLoadoutBay ps2)
    {
        ps2.PutBay("+OPL", ProductInfo.Version);
        ps2.WithFile("hdd0:+OPL/APPS/Loadout-Bay/title.cfg", Encoding.ASCII.GetBytes("title=Loadout Bay for PS2\nboot=loadout-bay.elf\n"));
        ps2.ConsoleInfo += "launch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\nlaunch_by=" + SetupScenes.FreeHdBootCnf + "|hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n";
        ps2.WithFile("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", [0x7F, (byte)'E', (byte)'L', (byte)'F', 1]);
        ps2.WithLauncher("fmcb", SetupScenes.FreeHdBootCnf, Encoding.Latin1.GetBytes(
            SetupScenes.MenuText("Open PS2 Loader|hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF", "Loadout Bay|hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf")));
        ps2.StartedBy(BayStart.Launcher, "+OPL");
        ps2.OplStepsPerStatus = 1000;
    }

    private static string Menu(FakeLoadoutBay ps2) => Encoding.Latin1.GetString(ps2.PathFiles[SetupScenes.FreeHdBootCnf]);

    private static async Task FilesAsync(TestApp app)
    {
        await ShowAsync(app, "PS2 Setup");
        app.Main.Setup.ShowsFilesTab = true;
        await QuietAsync(app);
    }

    private static PlaceItem Row(TestApp app, string partition) => app.Main.Setup.Files.Rows.OfType<PlaceItem>().Single(item => item.Row.Partition?.Name == partition);

    private static async Task OpenAsync(TestApp app, string partition)
    {
        app.Main.Setup.Files.Open(Row(app, partition), byKey: false);
        await QuietAsync(app);
        await Ui.Until(() => app.Main.Setup.Files.ShowsFolder);
    }

    // The answer to every question with a yes, its first size among them.
    private static QuestionAnswer? Yes(Question question) => new(0, string.Empty);

    // From the header of OPL's partition to the new one, and back from the old one's; every page reads again as it is shown.
    [Fact]
    public Task TheHeaderChangesTheSizeAndGoesBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        await ShowAsync(app, "Apps");
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        Assert.Equal(("Change size…", true, "Loadout shows the sizes that fit, and what it copies, before anything is changed."), (tab.HeaderLinkText, tab.HeaderLinkIsOn, tab.HeaderLinkTip));

        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);

        Assert.Equal("Change OPL's partition size?", Assert.Single(Asked(app)));
        Assert.Equal(StatusKind.Ok, setup.ShownStatus.Kind);
        var news = setup.ShownStatus;
        Assert.Contains("hdd0:+OPL2:pfs:/APPS/Loadout-Bay", Menu(ps2), StringComparison.Ordinal);
        Assert.Equal("+OPL2", setup.Snapshot!.Info.OplPartition);
        Assert.Equal(["+OPL2", "+OPL"], tab.Rows.OfType<PlaceItem>().Where(item => item.Row.Partition is not null).Take(2).Select(item => item.Row.Name));
        Assert.False(tab.HasBar);

        // The tab showed OPL's files, and still does.
        Assert.Equal(("+OPL2", "Change size…"), (tab.ShownPlace!.Row.Name, tab.HeaderLinkText));

        // No page goes on with what was in the old one.
        ps2.Commands.Clear();
        await ShowAsync(app, "Installed Games");
        Assert.Contains(BayWire.CommandFreeSpace, ps2.Commands);
        await ShowAsync(app, "Apps");
        Assert.Equal("+OPL2", app.Main.Apps.ReadInfo!.OplPartition);

        // What was told stays told where it was.
        await FilesAsync(app);
        Assert.Equal(news.Headline, setup.ShownStatus.Headline);

        await OpenAsync(app, "+OPL");
        Assert.Equal(("Switch OPL back to +OPL…", true), (tab.HeaderLinkText, tab.HeaderLinkIsOn));
        Assert.Equal("A backup: OPL uses +OPL2 now, and doesn't see what changes here.", tab.Note!.Text);
        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => Asked(app).Count > 1);
        await QuietAsync(app);
        Assert.Equal("Switch OPL back to +OPL?", Asked(app)[1]);
        Assert.Equal((StatusKind.Ok, "+OPL"), (setup.ShownStatus.Kind, setup.Snapshot!.Info.OplPartition));

        // A folder below, and another partition, have no such link.
        await OpenAsync(app, "+OPL");
        Assert.Equal("Change size…", tab.HeaderLinkText);
        tab.Open(tab.Files.First(row => row.IsFolder));
        await QuietAsync(app);
        Assert.Equal((string.Empty, false, null), (tab.HeaderLinkText, tab.HasHeaderLink, tab.HeaderLinkTip));
    });

    // A row's own menu is about its partition, whatever is shown.
    [Fact]
    public Task ARowsMenuDoesItForItsOwnPartition() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await LeaveAsync(ps2, host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => null };
        var tab = app.Main.Setup.Files;
        await FilesAsync(app);
        while (tab.HasBar)
        {
            // The offer to remove the old one, and that OPL is in the new one.
            tab.BarButtons[0].Run.Execute(null);
        }

        await QuietAsync(app);
        foreach (var (row, command, title) in new[]
        {
            ("+OPL", FileCommand.SwitchOpl, "Switch OPL back to +OPL?"), ("+OPL2", FileCommand.ChangeOplSize, "Change OPL's partition size?"), ("+OPL", FileCommand.RemovePartition, "Remove OPL's old partition, +OPL?"),
        })
        {
            var asked = Asked(app).Count;
            var item = tab.MenuOf(Row(app, row)).Single(each => each.Command == command);
            Assert.True(item.IsEnabled, item.Reason);
            item.Run.Execute(null);
            await Ui.Until(() => Asked(app).Count > asked);
            await QuietAsync(app);
            Assert.Equal(title, Asked(app)[^1]);
        }
    });

    // ---- The message at the tab's top ----

    // While it stands, what else would change OPL's partition says to answer it; its Finish does what is left.
    [Fact]
    public Task FinishIsTheMessagesButton() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var tab = app.Main.Setup.Files;

        // Another page says where that button is, and leads there.
        await ShowAsync(app, "Installed Games");
        Assert.Equal(
            ("Free HDBoot's menu still starts the programs in the old one. Finish, on the Files tab, changes that, and keeps the old menu.", FilesTexts.OpenFiles),
            (Shown(app, "Installed Games").Detail, Shown(app, "Installed Games").Link));
        await FilesAsync(app);
        Assert.Equal("Free HDBoot's menu still starts the programs in the old one. Finish changes that, and keeps the old menu.", tab.BarDetail);
        await OpenAsync(app, "+OPL2");

        Assert.Equal(["Finish", "Leave it"], tab.BarButtons.Select(button => button.Label));
        Assert.Equal((true, true), (tab.BarButtons[0].IsEnabled, tab.BarButtons[0].Tip is { Length: > 0 }));
        Assert.Equal((false, "First answer the message above."), (tab.HeaderLinkIsOn, tab.HeaderLinkTip));
        Assert.NotEqual(FolderNoteLink.FinishOpl, tab.Note?.Link);

        tab.BarButtons[0].Run.Execute(null);
        await Ui.Until(() => Menu(ps2).Contains("hdd0:+OPL2:", StringComparison.Ordinal));
        await QuietAsync(app);

        Assert.Empty(Asked(app));
        Assert.Equal((false, true, StatusKind.Ok), (tab.HasBar, tab.HeaderLinkIsOn, app.Main.Setup.ShownStatus.Kind));
    });

    // Left as it is, it can still be done where the news say, and from the menus.
    [Fact]
    public Task FinishStaysAfterLeaveIt() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var tab = app.Main.Setup.Files;
        await FilesAsync(app);

        tab.BarButtons[1].Run.Execute(null);
        await QuietAsync(app);
        Assert.Equal(
            ("The start-up menu stays as it is", "Everything works. To change it later, open +OPL2 on this tab and press Finish. The old partition can't be removed before that."),
            (app.Main.Setup.ShownStatus.Headline, app.Main.Setup.ShownStatus.Detail));
        Assert.False(tab.HasBar);

        await OpenAsync(app, "+OPL2");
        Assert.Equal(("The start-up menu still starts programs from the old partition.", "Finish", true, true), (tab.Note!.Text, tab.Note.LinkText, tab.NoteLinkIsOn, tab.NoteLinkTip is { Length: > 0 }));
        Assert.Contains(tab.MenuOf(Row(app, "+OPL")), item => item.Command == FileCommand.FinishOpl && item.IsEnabled);
        await OpenAsync(app, "+OPL");
        Assert.Equal("Start them from +OPL2", tab.Note!.LinkText);
        tab.NoteLinkCommand.Execute(null);
        await Ui.Until(() => Menu(ps2).Contains("hdd0:+OPL2:", StringComparison.Ordinal));
        await QuietAsync(app);
        Assert.Equal((StatusKind.Ok, FolderNoteLink.None), (app.Main.Setup.ShownStatus.Kind, tab.Note!.Link));
    });

    // A move that failed on the PS2 with nobody there: its message leads to the question again.
    [Fact]
    public Task TryAgainAsksAgain() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.FailOplStep(OplMoveStep.Copy, BayWire.StatusIo);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => null };
        var tab = app.Main.Setup.Files;
        await FilesAsync(app);
        Assert.Equal(["Try again…", "OK"], tab.BarButtons.Select(button => button.Label));

        tab.BarButtons[0].Run.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);

        Assert.Equal("Change OPL's partition size?", Assert.Single(Asked(app)));

        // A No leaves the message.
        Assert.True(tab.HasBar);
    });

    // Something else put OPL back on its old partition: the message has the way back to the new one.
    [Fact]
    public Task OplBackOnItsOldPartitionHasTheWayBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        ps2.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var tab = app.Main.Setup.Files;
        await FilesAsync(app);
        Assert.Equal("OPL is back on its old partition", tab.BarTitle);
        Assert.Equal(["Switch OPL to +OPL2…", "OK"], tab.BarButtons.Select(button => button.Label));

        tab.BarButtons[0].Run.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);

        Assert.Equal("Switch OPL to +OPL2?", Assert.Single(Asked(app)));
        Assert.Equal((StatusKind.Ok, "+OPL2", false), (app.Main.Setup.ShownStatus.Kind, app.Main.Setup.Snapshot!.Info.OplPartition, tab.HasBar));
    });

    // The first click of a double click answers one message; the second would press the next one's button, which comes under the mouse.
    [Fact]
    public Task TheSecondHalfOfADoubleClickPressesNothingInTheMessage() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await LeaveAsync(ps2, host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await FilesAsync(app);
        using var view = new PageView(app.Main.Setup, app.Main);
        var button = view.Button("OK");

        bool Taken(int clicks)
        {
            var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent };
            typeof(MouseButtonEventArgs).GetProperty("ClickCount")!.GetSetMethod(nonPublic: true)!.Invoke(down, [clicks]);
            button.RaiseEvent(down);
            return down.Handled;
        }

        Assert.Equal((false, true), (Taken(1), Taken(2)));
    });

    // ---- A change that runs ----

    // Each page that is told nothing else leads to it, and the Files tab shows it to its end, with or without a read of its own; then all is read again.
    [Theory]
    [InlineData("Installed Games", false)]
    [InlineData("Apps", false)]
    [InlineData("PS2 Setup", false)]
    [InlineData("Installed Games", true)]
    [InlineData("PS2 Setup", true)]
    public Task AChangeThatRunsIsShownToItsEnd(string page, bool read) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.OplStepsPerStatus = 0;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        if (read)
        {
            await ShowAsync(app, "PS2 Setup");
        }

        await MoveAsync(ps2, host);
        var content = Content(app, page);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await Ui.Idle();
        (page == Pages[0] ? app.Main.Installed.ConnectCommand : page == Pages[1] ? app.Main.Apps.RefreshCommand : app.Main.Setup.ConnectCommand).Execute(null);
        await Ui.Until(() => Shown(app, page).Headline == "The PS2 is changing OPL's partition");
        await QuietAsync(app);
        Assert.Equal(Watch, Shown(app, page).Link);

        app.Main.FollowLink(Watch);
        var setup = app.Main.Setup;
        await Ui.Until(() => setup.Files.JobRuns && setup.ShownStatus.Kind == StatusKind.Busy && setup.CanCancel);
        Assert.Equal((true, "Stops and removes the new partition. OPL stays as it was."), (setup.ShowsFilesTab, setup.CancelTip));

        ps2.OplStepsPerStatus = 1000;
        await Ui.Until(() => !setup.Files.JobRuns);
        await QuietAsync(app);
        Assert.Empty(ps2.OplCancels);
        Assert.Equal((true, "+OPL2"), (setup.HasRead, setup.Snapshot!.Info.OplPartition));
        Assert.Equal(["+OPL2", "+OPL"], setup.Files.Rows.OfType<PlaceItem>().Where(item => item.Row.Partition is not null).Take(2).Select(item => item.Row.Name));
        Assert.NotEqual("The PS2 is changing OPL's partition", setup.ShownStatus.Headline);
    });

    // ---- Closing Loadout ----

    // The window goes, by its close box or with Windows: the PS2 goes on, and nothing of the new partition is taken away.
    [Fact]
    public Task ClosingLoadoutLeavesTheChangeToThePs2() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.OplStepsPerStatus = 0;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        app.Main.Setup.Files.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => ps2.OplJobRuns && app.Main.Setup.ShownStatus.Kind == StatusKind.Busy);
        await Ui.Idle();

        Assert.Null(app.Main.CloseWaits());
        var asks = app.Main.CloseWarning()!;
        Assert.Equal(("Close Loadout while OPL's partition changes?", "_Close Loadout", "_Keep Loadout open", true), (asks.Title, asks.Close, asks.Stay, asks.LosesNothing));

        app.Main.Setup.Dispose();
        await Ui.Until(() => !app.Main.Setup.Files.JobRuns);

        Assert.Equal((0, true), (ps2.OplCancels.Count, ps2.OplJobRuns));
        ps2.StepOplJob(100_000);
        Assert.Contains(ps2.Partitions!, partition => partition.Name == "+OPL2");
        Assert.Equal("hdd_partition=+OPL2", Encoding.ASCII.GetString(ps2.PathFiles[FakeLoadoutBay.OplSettingPath]).TrimEnd());
    });

    // Another job of the tab is still stopped by it.
    [Fact]
    public Task ClosingLoadoutStillStopsAnyOtherJob() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        await FilesAsync(app);
        var stop = app.Main.Setup.BeginFilesJob()!;

        app.Main.Setup.Dispose();

        Assert.True(stop.IsCancellationRequested);
        app.Main.Setup.EndFilesJob();
    });

    // ---- A read that can't be made ----

    // The PS2 is gone right after OPL was switched: what the tab showed as OPL's files may be the old ones, and it shows none.
    [Fact]
    public Task WithoutAReadAfterItTheTabShowsNoFiles() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var tab = app.Main.Setup.Files;
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        ps2.BeforeCommand = command =>
        {
            if (!ps2.OplJobRuns && ps2.OplRequests.Count > 0 && command == BayWire.CommandConsoleInfo)
            {
                throw new IOException("The cable is out.");
            }
        };

        tab.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => ps2.OplRequests.Count > 0 && !tab.JobRuns);
        await QuietAsync(app);

        Assert.Equal((FilesTexts.NotConnectedCard().Headline, false), (tab.CardTitle, tab.ShowsPlaces));
        Assert.Contains("Connect", app.Main.Setup.ShownStatus.Detail, StringComparison.Ordinal);
        ps2.BeforeCommand = null;
        tab.CardButtons[0].Run.Execute(null);
        await Ui.Until(() => tab.ShowsPlaces);
        await QuietAsync(app);
        Assert.Equal("+OPL2", app.Main.Setup.Snapshot!.Info.OplPartition);
    });

    // "Choose the partition…" after a read that failed: it connects first, then asks.
    [Fact]
    public Task TheChoiceConnectsWhereTheTabHasNoRead() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        Lose(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        await FilesAsync(app);
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandConsoleInfo)
            {
                throw new IOException("The cable is out.");
            }
        };
        app.Main.Setup.OplChanged(ListedPs2.Of(host, app.Main.Setup.Snapshot!.Info));
        await Ui.Until(() => app.Main.Setup.Files.HasCard);
        await QuietAsync(app);
        ps2.BeforeCommand = null;

        app.Main.FollowLink(Choose);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);

        Assert.Equal("Which partition has OPL's files?", Assert.Single(Asked(app)));
    });

    // Asked for on the page of one PS2 while Settings has another's address by now: neither connected to nor asked about.
    [Fact]
    public Task TheChoiceIsNotAskedOfAnotherPs2() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        using var other = Moved(out var there);
        Lose(ps2);
        Lose(other);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes, AskText = TestApp.AddsIt };

        // Apps alone is connected, as after a start on that page, so PS2 Setup reads nothing by itself.
        var page = app.Main.Apps;
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        await Ui.Idle();
        page.RefreshCommand.Execute(null);
        await Ui.Until(() => page.ShowsList);
        await QuietAsync(app);
        Assert.Equal(Choose, page.ShownStatus.Link);
        app.Main.Settings.Host = there;

        app.Main.FollowLink(Choose);
        await Task.Delay(300);
        await QuietAsync(app);
        Assert.Equal((app.Main.Setup, true), (app.Main.SelectedPage?.Content, app.Main.Setup.ShowsFilesTab));
        Assert.Empty(other.Commands);
        Assert.Empty(Asked(app));

        // Nor does it come up later, as a person connects to that one.
        app.Main.Setup.ConnectCommand.Execute(null);
        await Ui.Until(() => app.Main.Setup.Snapshot is not null);
        await QuietAsync(app);
        Assert.Empty(Asked(app));
    });

    // Installed Games knows the PS2 whose list of games it couldn't read: the choice opens on that one, and never on another at an address typed since.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheChoiceIsOfThePs2WhoseGamesCouldntBeRead(bool another) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        using var other = Moved(out var there);
        Lose(ps2);
        Lose(other);
        ps2.ListGamesStatus = BayWire.StatusIo;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var page = app.Main.Installed;
        page.ConnectCommand.Execute(null);
        await Ui.Until(() => page.Status.Kind == StatusKind.Error);
        await QuietAsync(app);
        Assert.Equal((false, FilesTexts.OpenFiles), (page.IsConnected, page.ShownStatus.Link));
        app.Main.Settings.Host = another ? there : host;

        app.Main.FollowLink(Choose);
        if (another)
        {
            await Task.Delay(300);
            await QuietAsync(app);
            Assert.Equal((app.Main.Setup, true), (app.Main.SelectedPage?.Content, app.Main.Setup.ShowsFilesTab));
            Assert.Empty(other.Commands);
            Assert.Empty(Asked(app));
            return;
        }

        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);
        Assert.Equal("Which partition has OPL's files?", Assert.Single(Asked(app)));
        Assert.Equal(host, app.Main.Setup.Snapshot!.Host);
    });

    // Modes set for several games and not saved before the move: they wait with the games, and go to the partition OPL uses by then.
    [Fact]
    public Task ModesNotSavedOutliveTheMove() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes, Confirm = question => question.Title == "Change 2 games?" };
        await ShowAsync(app, "Installed Games");
        var page = app.Main.Installed;
        page.SetSelection([.. page.Games]);
        page.Several.CompatibilityModes[2].IsSet = true;
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        app.Main.Setup.Files.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);
        Assert.Equal("+OPL2", app.Main.Setup.Snapshot!.Info.OplPartition);
        var writes = new List<string>();
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandFileCommit)
            {
                writes.Add(ps2.OplPartitionName);
            }
        };

        await ShowAsync(app, "Installed Games");
        Assert.Equal((true, Loadout.Library.GamesTexts.StillHere), (page.Several.IsDirty, page.Several.Help));
        Assert.Equal("+OPL2", page.ReadInfo!.OplPartition);
        Assert.Empty(ps2.Files);
        page.Several.SaveCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.Status.Kind != StatusKind.Busy);

        Assert.Equal((StatusKind.Ok, "Changed 2 games"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal(["+OPL2", "+OPL2"], writes);
    });

    // ---- What was told stays told ----

    // PS2 Setup reads the PS2 again by itself: that saves weren't backed up is still so, and still the backup's news.
    [Fact]
    public Task ThePagesOwnReadKeepsTheBackupsWarning() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var setup = app.Main.Setup;
        await ShowAsync(app, "PS2 Setup");
        setup.ShowAutoBackup(PageStatus.Of(CardTexts.AutoBackupCut("Another PS2 answers")), runs: false);
        var read = setup.Snapshot;

        setup.OplChanged(ListedPs2.Of(host, read!.Info));
        await Ui.Until(() => !ReferenceEquals(setup.Snapshot, read));
        await QuietAsync(app);
        Assert.Equal((StatusKind.Warn, "The PS2's saves weren't all backed up"), (setup.ShownStatus.Kind, setup.ShownStatus.Headline));

        // Its own next news take their place, as they would have.
        setup.ShowAutoBackup(null, runs: false);
        Assert.NotEqual("The PS2's saves weren't all backed up", setup.ShownStatus.Headline);

        // Green ones are over with the read they came after.
        setup.ShowAutoBackup(PageStatus.Ok("The PS2's saves are backed up"), runs: false);
        read = setup.Snapshot;
        setup.OplChanged(ListedPs2.Of(host, read!.Info));
        await Ui.Until(() => !ReferenceEquals(setup.Snapshot, read));
        await QuietAsync(app);
        Assert.NotEqual("The PS2's saves are backed up", setup.ShownStatus.Headline);
    });

    // News a person saw, before going to another page, give way to what a Connect found, also after a read of the page's own.
    [Fact]
    public Task SeenNewsStaySeenAfterThePagesOwnRead() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await CutMoveAsync(ps2, host, after: 20);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var setup = app.Main.Setup;
        await ShowAsync(app, "PS2 Setup");
        Assert.Equal("OPL's partition wasn't changed", setup.ShownStatus.Headline);
        setup.Show(PageStatus.Ok("Loadout Bay is updated"));
        Assert.Equal("Loadout Bay is updated", setup.ShownStatus.Headline);
        app.Main.SelectedPage = app.Main.Pages[0];
        await QuietAsync(app);
        var read = setup.Snapshot;

        setup.OplChanged(ListedPs2.Of(host, read!.Info));
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == setup);
        await Ui.Until(() => !ReferenceEquals(setup.Snapshot, read));
        await QuietAsync(app);

        Assert.Equal("OPL's partition wasn't changed", setup.ShownStatus.Headline);
    });
}
