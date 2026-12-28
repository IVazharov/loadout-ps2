using System.Text;
using Loadout.Apps;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Files;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// What the three pages that connect say after OPL's partition was changed, or its setting lost, and the way from there to the Files tab: on a
/// PS2 whose OPL never moved, nothing.
/// </summary>
public sealed partial class OplTests
{
    private const string Lost = "OPL's setting is lost. First choose the partition that has OPL's files.";
    private const string Choose = "Choose the partition…";

    private static readonly string[] Pages = ["Installed Games", "Apps", "PS2 Setup"];

    // ---- OPL's setting is lost ----

    // From each page one link leads to the question, whose answer writes the setting; then nothing is lost any more.
    [Theory]
    [InlineData("Installed Games")]
    [InlineData("Apps")]
    [InlineData("PS2 Setup")]
    public Task ALostSettingLeadsToTheChoiceFromEveryPage(string page) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        Lose(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(1, string.Empty) };
        await ShowAsync(app, page);

        var shown = Shown(app, page);
        Assert.Equal(
            (StatusKind.Warn, "OPL's setting is lost",
                "OPL may show no apps, artwork or saves, or older ones. Your files are still there. Before you start OPL, choose the partition that has them.", Choose),
            (shown.Kind, shown.Headline, shown.Detail, shown.Link));
        Assert.Empty(Asked(app));

        app.Main.FollowLink(shown.Link);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);

        Assert.Equal("Which partition has OPL's files?", Assert.Single(Asked(app)));
        Assert.Equal("hdd_partition=+OPL2", Encoding.ASCII.GetString(ps2.PathFiles[FakeLoadoutBay.OplSettingPath]).TrimEnd());
        Assert.Same(app.Main.Setup, app.Main.SelectedPage!.Content);
        Assert.True(app.Main.Setup.ShowsFilesTab);
        Assert.Equal(
            (StatusKind.Ok, "OPL uses +OPL2 again", "If this happens again, the hard disk may be failing: back up your saves on Memory cards."),
            (app.Main.Setup.ShownStatus.Kind, app.Main.Setup.ShownStatus.Headline, app.Main.Setup.ShownStatus.Detail));
        Assert.False(app.Main.Setup.Files.HasBar);

        // Each page read again has nothing of it left.
        await ShowAsync(app, "Installed Games");
        await Ps2Tests.Connect(app);
        await QuietAsync(app);
        Assert.Same(app.Main.Installed.Status, app.Main.Installed.ShownStatus);
    });

    // The Files tab's message on top has the button; a No changes nothing, and it stays, as only the choice ends it.
    [Fact]
    public Task TheFilesTabsMessageHasTheOneButton() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        Lose(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await ShowAsync(app, "PS2 Setup");
        app.Main.Setup.ShowsFilesTab = true;
        await QuietAsync(app);
        var tab = app.Main.Setup.Files;

        Assert.Equal((true, "OPL's setting is lost", true, string.Empty), (tab.HasBar, tab.BarTitle, tab.BarWarns, tab.BarCount));
        var button = Assert.Single(tab.BarButtons);
        Assert.Equal((Choose, true, null), (button.Label, button.IsEnabled, button.Tip));

        button.Run.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);

        Assert.Equal("nothing here", Encoding.ASCII.GetString(ps2.PathFiles[FakeLoadoutBay.OplSettingPath]));
        Assert.True(tab.HasBar);
        Assert.Equal(Choose, Assert.Single(tab.BarButtons).Label);
    });

    // A copy refused there says it in the panel, with the same button: the message under it waits until another tab or a Connect takes the panel away.
    [Fact]
    public Task TwoPanelsNeverSayThatTheSettingIsLost() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        Lose(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await FilesAsync(app);
        var tab = app.Main.Setup.Files;
        await OpenAsync(app, "+OPL");
        Assert.True(tab.HasBar);
        var note = System.IO.Path.Combine(app.Folder, "note.txt");
        System.IO.File.WriteAllText(note, "a note");
        tab.Drop(new DropInto(tab.ShownPlace!.Row.Place!, string.Empty), [note]);
        await QuietAsync(app);
        Assert.Equal(("This has to wait", Choose, false), (app.Main.Setup.ShownStatus.Headline, app.Main.Setup.ShownStatus.Link, tab.HasBar));

        app.Main.Setup.ConnectCommand.Execute(null);
        await QuietAsync(app);
        Assert.Equal((false, true), (app.Main.Setup.ShownStatus.Link == Choose, tab.HasBar));
    });

    // Whatever has to wait for it, on whichever page, has the way there beside it: no text of a page needs to say so itself.
    [Fact]
    public void WhateverWaitsForTheSettingLeadsToTheChoice()
    {
        var statuses = new[]
        {
            PageStatus.Warn("wLaunchELF wasn't updated", Lost),
            PageStatus.Error("Couldn't send the artwork", "Its artwork could not be sent: " + Lost),
            PageStatus.Of(new CardNews(CardNewsKind.Warn, "This has to wait", Lost + " Nothing was copied.")),
            PageStatus.Of(FilesTexts.OplNotBegun("OPL still uses +OPL", Lost)),
        };
        Assert.All(statuses, status => Assert.Equal(Choose, status.Link));

        Assert.Equal(string.Empty, PageStatus.Warn("wLaunchELF wasn't updated", FilesTexts.OplSettingUnread).Link);
        Assert.Equal(string.Empty, PageStatus.Warn("wLaunchELF wasn't updated", FilesTexts.OplSettingHasNoPlace).Link);
        Assert.Equal("Open Memory cards", (PageStatus.Warn("Installed 1 game, without a memory card", Lost) with { Link = "Open Memory cards" }).Link);
    }

    // What the Apps page does to an app says so at once, with the way there: it asks nothing first, and downloads nothing.
    [Theory]
    [InlineData("Remove…", "wLaunchELF wasn't removed")]
    [InlineData("Install", "NHDDL wasn't installed")]
    [InlineData("Update…", "wLaunchELF wasn't updated")]
    [InlineData("Restore…", "wLaunchELF wasn't put back")]
    public Task WhatTheAppsPageDoesLeadsThereToo(string button, string says) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        ps2.PathFolders.UnionWith(["hdd0:+OPL/APPS", "hdd0:+OPL/APPS/wLaunchELF"]);
        ps2.PathFiles["hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF"] = AppFixtures.Elf(3000, 4);
        ps2.PathFiles["hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF.bak"] = AppFixtures.Elf(3000, 5);
        ps2.PathFiles["hdd0:+OPL/APPS/wLaunchELF/title.cfg"] = Encoding.ASCII.GetBytes("title=wLaunchELF\nboot=BOOT.ELF\n");
        Lose(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true, Answer = _ => new QuestionAnswer(0, string.Empty) };
        await ShowAsync(app, "Apps");
        var page = app.Main.Apps;
        page.SelectedApp = page.Apps.Single(row => row.View.App?.Title == "wLaunchELF");
        Assert.True(page.SelectedApp.View.App is { HasBackup: true, Known: not null });
        var asked = app.Net.Asked.Count;

        (button switch
        {
            "Install" => page.Available.Single(known => known.Title == "NHDDL").InstallCommand,
            "Update…" => page.UpdateCommand,
            "Restore…" => page.RestoreCommand,
            _ => page.RemoveCommand,
        }).Execute(null);
        await QuietAsync(app);

        Assert.Equal((StatusKind.Warn, says, Lost, Choose), (page.ShownStatus.Kind, page.ShownStatus.Headline, page.ShownStatus.Detail, page.ShownStatus.Link));
        Assert.Empty(Asked(app));
        Assert.Equal(asked, app.Net.Asked.Count);
        Assert.True(ps2.PathFiles.ContainsKey("hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF"));
    });

    // OPL's folder has no room for it: the setting is lost still, and each page goes on saying so, with the way back to the choice.
    [Fact]
    public Task AChoiceThatFailsLeavesTheWayToItOnEveryPage() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        Lose(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(1, string.Empty) };
        await ShowAsync(app, "PS2 Setup");
        app.Main.Setup.ShowsFilesTab = true;
        await QuietAsync(app);
        var tab = app.Main.Setup.Files;
        ps2.OplFolderGrew = true;

        tab.BarButtons[0].Run.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);

        Assert.Equal((StatusKind.Warn, "OPL's partition wasn't changed"), (app.Main.Setup.ShownStatus.Kind, app.Main.Setup.ShownStatus.Headline));
        Assert.DoesNotContain("works as before", app.Main.Setup.ShownStatus.Detail, StringComparison.Ordinal);
        Assert.Equal((true, "OPL's setting is lost"), (tab.HasBar, tab.BarTitle));
        Assert.Equal(Choose, Assert.Single(tab.BarButtons).Label);
        app.Main.SelectedPage = app.Main.Pages[0];
        await QuietAsync(app);
        Assert.Equal(("OPL's setting is lost", Choose), (app.Main.Installed.ShownStatus.Headline, app.Main.Installed.ShownStatus.Link));
    });

    // A game's install, on another page, keeps the choice off, with why, and no longer than it lasts.
    [Fact]
    public Task TheChoiceWaitsForAnInstallOnAnotherPage() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        Lose(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await ShowAsync(app, "PS2 Setup");
        app.Main.Setup.ShowsFilesTab = true;
        await QuietAsync(app);
        var tab = app.Main.Setup.Files;
        Assert.True(Assert.Single(tab.BarButtons).IsEnabled);
        using var goes = new ManualResetEventSlim();
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandInstallBegin)
            {
                goes.Wait(TimeSpan.FromSeconds(30));
            }
        };

        await Ps2Tests.Queue(app, "SLUS_200.05");
        app.Main.Install.InstallCommand.Execute(null);
        await Ui.Until(() => app.Main.Install.IsInstalling);
        await Ui.Idle();
        var button = Assert.Single(tab.BarButtons);
        Assert.Equal((false, "Loadout Bay is installing a game. OPL's partition can be changed when it's done."), (button.IsEnabled, button.Tip));

        goes.Set();
        await Ui.Until(() => !app.Main.Install.IsInstalling);
        await QuietAsync(app);
        Assert.True(Assert.Single(tab.BarButtons).IsEnabled);
    });

    // ---- A PS2 whose OPL never moved ----

    // Nothing is said, asked, kept or done, page by page; also where OPL's setting can't be read, or has no place on the disk.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public Task OnAPs2ThatNeverMovedOplNothingIsNew(bool unread, bool noPlace) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        (ps2.OplSettingUnreadable, ps2.CommonHasNoFiles) = (unread, noPlace);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        foreach (var page in Pages)
        {
            await ShowAsync(app, page);
            Assert.True(Shown(app, page).Kind is StatusKind.Idle or StatusKind.Ok, Shown(app, page).Headline);
            Assert.Equal(string.Empty, Shown(app, page).Link);
        }

        Assert.Same(app.Main.Installed.Status, app.Main.Installed.ShownStatus);
        Assert.Same(app.Main.Apps.Status, app.Main.Apps.ShownStatus);
        Assert.Same(app.Main.Setup.Status, app.Main.Setup.ShownStatus);
        app.Main.Setup.ShowsFilesTab = true;
        await QuietAsync(app);
        Assert.False(app.Main.Setup.Files.HasBar);
        Assert.Empty(Asked(app));
        Assert.Empty(ps2.OplCancels);
        Assert.Empty(ps2.OplRequests);
        Assert.Empty(new UiStateStore(app.Database).All("opl."));
        Assert.DoesNotContain(app.Log.Recent, line => line.Contains("OPL's setting", StringComparison.Ordinal) || line.Contains("change of OPL's partition", StringComparison.Ordinal));
    });

    // ---- A change that was cut short ----

    // It is cleared up before a page says a word of it, and told on each page with the way to the Files tab, until its OK there.
    [Fact]
    public Task AChangeCutShortIsClearedUpAndToldOnEveryPage() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await CutMoveAsync(ps2, host, after: 20);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        foreach (var page in Pages)
        {
            await ShowAsync(app, page);
            var shown = Shown(app, page);
            Assert.Equal(
                (StatusKind.Warn, "OPL's partition wasn't changed",
                    "It was cut short before the copy was done, as when the PS2 goes off. OPL works as before, and the unfinished copy is gone.", FilesTexts.OpenFiles),
                (shown.Kind, shown.Headline, shown.Detail, shown.Link));
        }

        Assert.Single(ps2.OplCancels);
        Assert.DoesNotContain(ps2.Partitions!, partition => partition.Name == "+OPL2");
        Assert.Empty(Asked(app));

        app.Main.FollowLink(FilesTexts.OpenFiles);
        await QuietAsync(app);
        var tab = app.Main.Setup.Files;
        Assert.Equal((true, "OPL's partition wasn't changed", true), (tab.HasBar, tab.BarTitle, tab.BarWarns));
        Assert.Equal(["Try again…", "OK"], tab.BarButtons.Select(button => button.Label));
        tab.BarButtons[1].Run.Execute(null);
        Assert.False(tab.HasBar);

        // Told once: the next Connect, and the next run of Loadout, say nothing of it.
        await Ps2Tests.Connect(app);
        await QuietAsync(app);
        Assert.Same(app.Main.Installed.Status, app.Main.Installed.ShownStatus);
        Assert.False(tab.HasBar);
        Assert.Single(ps2.OplCancels);
    });

    // Connected on the Files tab, where the change was begun: the look comes after the page's own read, so what that read is shown again as the PS2
    // has it now. The list has no unfinished copy any more, and what it says of the old partition isn't of a cut change.
    [Theory]
    [InlineData(12, false)]
    [InlineData(20, false)]
    [InlineData(20, true)]
    public Task TheFilesTabShowsWhatIsThereAfterTheClearUp(int after, bool switched) => Ui.Run(async () =>
    {
        // The first step after it at which OPL was switched, or wasn't yet.
        var (ps2, host) = (Moved(out var first, there: false), first);
        await CutMoveAsync(ps2, host, after);
        while (switched && await NowAsync(ps2, host) != OplMoveNow.Switched)
        {
            Assert.True(ps2.WasCut);
            ps2.Dispose();
            ps2 = Moved(out host, there: false);
            await CutMoveAsync(ps2, host, ++after);
        }

        using var gone = ps2;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        app.Main.Setup.ShowsFilesTab = true;
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == app.Main.Setup);
        await Ui.Idle();
        var (looks, looking) = (0, false);
        var look = app.Main.Setup.OplLook!;
        look.LineChanged += (_, _) => (looks, looking) = (look.IsLooking && !looking ? looks + 1 : looks, look.IsLooking);

        app.Main.Setup.ConnectCommand.Execute(null);
        await Ui.Until(() => ps2.OplCancels.Count > 0 && app.Main.Setup.Snapshot is not null);
        await QuietAsync(app);
        await Ui.Until(() => app.Main.Setup.Snapshot!.Info.OplMove!.Now == OplMoveNow.Ended);
        await QuietAsync(app);

        var tab = app.Main.Setup.Files;
        var rows = tab.Rows.OfType<PlaceItem>().Select(item => item.Row.Partition).OfType<BayPartition>().Where(partition => partition.Name.StartsWith('+')).ToList();
        Assert.Equal(ps2.Partitions!.Select(each => each.Name).Where(name => name.StartsWith('+')).Order(), rows.Select(partition => partition.Name).Order());
        Assert.Equal(switched ? 2 : 1, rows.Count);
        Assert.All(rows, partition => Assert.DoesNotContain("cut short", PartitionRemoval.Off(partition, app.Main.Setup.Snapshot!) ?? string.Empty, StringComparison.Ordinal));
        Assert.True(tab.HasBar);
        Assert.Equal(switched ? "OPL's partition is 1 GB now" : "OPL's partition wasn't changed", tab.BarTitle);
        Assert.Single(ps2.OplCancels);
        Assert.Equal(1, looks);
        Assert.Equal((false, string.Empty), (app.Main.Setup.HasUnsavedEdits, app.Main.Setup.ShownStatus.Link));
        Assert.NotEqual(StatusKind.Busy, app.Main.Setup.ShownStatus.Kind);
    });

    // The room the unfinished copy took is free again, on Installed Games and on Install, whichever page connected, and what was found stays shown.
    [Theory]
    [InlineData("Installed Games")]
    [InlineData("PS2 Setup")]
    public Task TheFreeRoomIsReadAgainAfterTheClearUp(string page) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await ShowAsync(app, "Installed Games");
        await Ps2Tests.Queue(app, "SLUS_200.05");
        var (games, install) = (app.Main.Installed.Summary, app.Main.Install.Summary);

        // At its first Connect after the cut the PS2 can't clear it up, so both pages show the disk with the copy on it.
        await CutMoveAsync(ps2, host, after: 20);
        (ps2.OplFolderGrew, ps2.OplWritesRefused) = (true, true);
        await Ps2Tests.Connect(app);
        await QuietAsync(app);
        Assert.NotEqual(games, app.Main.Installed.Summary);
        Assert.NotEqual(install, app.Main.Install.Summary);
        Assert.Single(ps2.OplCancels);
        (ps2.OplFolderGrew, ps2.OplWritesRefused) = (false, false);

        if (page == "PS2 Setup")
        {
            await ShowAsync(app, page);
            app.Main.SelectedPage = app.Main.Pages[1];
        }
        else
        {
            await Ps2Tests.Connect(app);
        }

        await Ui.Until(() => app.Main.Installed.Summary == games);
        await QuietAsync(app);
        Assert.Equal(install, app.Main.Install.Summary);
        Assert.Equal("OPL's partition wasn't changed", app.Main.Installed.ShownStatus.Headline);
        Assert.Equal(2, ps2.OplCancels.Count);
        var commands = ps2.Commands.Count;
        await Task.Delay(300);
        await QuietAsync(app);
        Assert.Equal(commands, ps2.Commands.Count);
    });

    // The Connect as Loadout starts leads to the clear-up too, after which Installed Games reads the PS2 again. Nobody pressed either, so neither asks:
    // not whether the saves are to be backed up at each Connect, which waits for a Connect that is pressed.
    [Fact]
    public Task TheConnectAtTheStartClearsUpWithoutAQuestion() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        ps2.Cards[0] = new FakeCard().WithSave(SaveBackupsTests.Kh2Save());
        await CutMoveAsync(ps2, host, after: 20);
        using var app = new TestApp(before => Ps2Tests.At(before, host, settings => settings with { ConnectAtStart = true }));
        var games = app.Main.Installed;
        var ran = 0;
        games.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InstalledGamesViewModel.IsConnectRunning) && games.IsConnectRunning)
            {
                ran++;
            }
            else if (e.PropertyName == nameof(InstalledGamesViewModel.IsConnectRunning) && ran == 1)
            {
                games.SelectedGame = games.Games[1];
            }
        };

        // As the window's list does once its rows go.
        games.Games.CollectionChanged += (_, _) => games.SelectedGame = games.Games.Count == 0 ? null : games.SelectedGame;

        app.Main.Start(reconnect: false);
        await Ui.Until(() => ran == 2);
        await QuietAsync(app);
        Assert.Single(ps2.OplCancels);
        Assert.Equal("OPL's partition wasn't changed", games.ShownStatus.Headline);
        Assert.Equal("Open Files", games.ShownStatus.Link);
        Assert.Empty(app.Questions);

        // Nor does it take the game selected meanwhile.
        Assert.Equal(games.Games[1], games.SelectedGame);

        await Ps2Tests.Connect(app);
        await QuietAsync(app);
        Assert.Equal(["Back up this PS2's saves at each Connect?"], app.Questions.Select(question => question.Title));
        Assert.Equal(3, ran);
    });

    // Back up discs' install meets that change: "Connect, then Install on PS2" was no help, as Loadout Bay answers.
    [Fact]
    public Task AnInstallFromBackUpDiscsWaitsForTheChange() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.OplStepsPerStatus = 0;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        app.Backup("SLUS_200.05", "Kept");
        await MoveAsync(ps2, host);
        Assert.True(ps2.OplJobRuns);
        var page = app.Main.Backup;
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        page.RefreshList();
        page.SetPicked([.. page.Backups]);
        page.InstallBackupCommand.Execute(null);
        await Ui.Until(() => page.Status.Kind == StatusKind.Warn);
        Assert.Equal("Game SLUS-20005 wasn't installed", page.Status.Headline);
        Assert.Equal("Loadout Bay is changing OPL's partition. The copy stays on this PC: once that's done, press Install on PS2.", page.Status.Detail);

        // And the way to it, as beside whatever else waits for it: the Files tab shows it to its end.
        Assert.Equal(Watch, page.Status.Link);
        app.Main.FollowLink(page.Status.Link);
        var setup = app.Main.Setup;
        await Ui.Until(() => setup.Files.JobRuns && setup.ShownStatus.Kind == StatusKind.Busy);
        ps2.StepOplJob(100_000);
        await Ui.Until(() => !setup.Files.JobRuns);
        await QuietAsync(app);
        Assert.Equal((true, "+OPL2"), (setup.ShowsFilesTab, setup.Snapshot!.Info.OplPartition));
    });

    // PS2 Setup was read before OPL moved, by another PC, and another page connects then: the way to the Files tab shows the partitions as they are.
    [Fact]
    public Task TheFilesTabShowsAMoveThatAnotherPagesConnectTold() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await ShowAsync(app, "PS2 Setup");
        app.Main.SelectedPage = app.Main.Pages[0];
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);

        await Ps2Tests.Connect(app);
        await QuietAsync(app);
        Assert.Equal(("OPL's partition is 1 GB now", FilesTexts.OpenFiles), (app.Main.Installed.ShownStatus.Headline, app.Main.Installed.ShownStatus.Link));
        Assert.Equal("+OPL", app.Main.Setup.Snapshot!.Info.OplPartition);

        app.Main.FollowLink(FilesTexts.OpenFiles);
        await Ui.Until(() => app.Main.Setup.Snapshot!.Info.OplPartition == "+OPL2");
        await QuietAsync(app);
        Assert.Contains(app.Main.Setup.Files.Rows.OfType<PlaceItem>(), item => item.Row.Partition?.Name == "+OPL2");
        Assert.Equal((true, "OPL's partition is 1 GB now"), (app.Main.Setup.Files.HasBar, app.Main.Setup.Files.BarTitle));
        var commands = ps2.Commands.Count;
        await Task.Delay(300);
        await QuietAsync(app);
        Assert.Equal(commands, ps2.Commands.Count);
    });

    // Something else than Loadout changed which partition OPL uses, after every page was read: whichever connects then, the others are read again as they
    // are shown, though nothing had to be cleared up, and each once.
    [Theory]
    [InlineData("Installed Games", true)]
    [InlineData("Installed Games", false)]
    [InlineData("Apps", true)]
    [InlineData("PS2 Setup", true)]
    [InlineData("PS2 Setup", false)]
    public Task WhereOplIsElsewhereTheOtherPagesAreReadAgain(string page, bool moved) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: !moved);
        ps2.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=" + (moved ? "+OPL" : "+OPL2") + "\r\n");
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        foreach (var each in Pages)
        {
            await ShowAsync(app, each);
        }

        var (was, now) = moved ? ("+OPL", "+OPL2") : ("+OPL2", "+OPL");
        BayConsoleInfo[] Read() => [app.Main.Installed.ReadInfo!, app.Main.Apps.ReadInfo!, app.Main.Setup.Snapshot!.Info];
        Assert.All(Read(), info => Assert.Equal(was, info.OplPartition));
        if (moved)
        {
            await MoveAsync(ps2, host);
            ps2.StepOplJob(100_000);
        }
        else
        {
            ps2.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL\r\n");
        }

        var content = Content(app, page);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await Ui.Idle();
        (page == Pages[0] ? app.Main.Installed.ConnectCommand : page == Pages[1] ? app.Main.Apps.RefreshCommand : app.Main.Setup.ConnectCommand).Execute(null);
        await Ui.Until(() => Read()[Array.IndexOf(Pages, page)].OplPartition == now);
        await QuietAsync(app);
        Assert.Single(Read(), info => info.OplPartition == now);

        foreach (var other in Pages.Where(each => each != page))
        {
            var to = Content(app, other);
            app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == to);
            await Ui.Until(() => Read()[Array.IndexOf(Pages, other)].OplPartition == now);
            await QuietAsync(app);
        }

        var commands = ps2.Commands.Count;
        foreach (var each in Pages)
        {
            await ShowAsync(app, each);
        }

        await Task.Delay(300);
        await QuietAsync(app);
        Assert.Equal(commands, ps2.Commands.Count);
    });

    // Until PS2 Setup has read the PS2 again, its Files tab shows no partition at all: the one OPL left would stand there as OPL's, under a bar that
    // says OPL's files are in another.
    [Theory]
    [InlineData("reads")]
    [InlineData("fails")]
    [InlineData("installs")]
    public Task TheFilesTabNeverShowsTheOldPartitionAsOpls(string how) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await ShowAsync(app, "PS2 Setup");
        app.Main.Setup.ShowsFilesTab = true;
        await QuietAsync(app);
        var tab = app.Main.Setup.Files;
        string[] Opls() => [.. tab.Rows.OfType<PlaceItem>().Where(item => item.Row.Detail.StartsWith(FilesTexts.OplHolds, StringComparison.Ordinal)).Select(item => item.Row.Name)];
        Assert.Equal(["+OPL"], Opls());
        app.Main.SelectedPage = app.Main.Pages[0];
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        await Ps2Tests.Connect(app);
        await QuietAsync(app);

        using var goes = new ManualResetEventSlim();
        ps2.BeforeCommand = command =>
        {
            if (command == (how == "installs" ? BayWire.CommandInstallBegin : BayWire.CommandConsoleInfo))
            {
                goes.Wait(TimeSpan.FromSeconds(30));
                if (how == "fails")
                {
                    ps2.DropConnection();
                }
            }
        };
        if (how == "installs")
        {
            await Ps2Tests.Queue(app, "SLUS_200.05");
            app.Main.Install.InstallCommand.Execute(null);
            await Ui.Until(() => app.Main.Install.IsInstalling);
        }

        app.Main.FollowLink(FilesTexts.OpenFiles);
        await Ui.Idle();
        await Task.Delay(100);
        await Ui.Idle();
        Assert.Equal((true, "OPL's partition is 1 GB now"), (tab.HasBar, tab.BarTitle));
        Assert.Empty(Opls());
        Assert.Equal(how == "installs" ? FilesTexts.InstallingCard.Headline : string.Empty, tab.CardTitle);

        goes.Set();
        if (how == "fails")
        {
            await QuietAsync(app);
            Assert.Empty(Opls());
            Assert.Equal(FilesTexts.NotConnectedCard().Headline, tab.CardTitle);
            ps2.BeforeCommand = null;
            tab.CardButtons[0].Run.Execute(null);
        }

        await Ui.Until(() => Opls().Length > 0);
        await QuietAsync(app);
        Assert.Equal(["+OPL2"], Opls());
    });

    // PS2 Setup was read while OPL's setting was there: the question comes once it has read that it is lost.
    [Fact]
    public Task TheChoiceIsAskedOncePs2SetupHasReadThatItIsLost() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        ps2.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("hdd_partition=+OPL2\r\n");
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(0, string.Empty) };
        await ShowAsync(app, "PS2 Setup");
        app.Main.SelectedPage = app.Main.Pages[0];
        Lose(ps2);
        await Ps2Tests.Connect(app);
        await QuietAsync(app);

        app.Main.FollowLink(app.Main.Installed.ShownStatus.Link);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);
        Assert.Equal("Which partition has OPL's files?", Assert.Single(Asked(app)));
        Assert.Equal("hdd_partition=+OPL2", Encoding.ASCII.GetString(ps2.PathFiles[FakeLoadoutBay.OplSettingPath]).TrimEnd());
        Assert.Contains(app.Main.Setup.Files.Rows.OfType<PlaceItem>(), item => item.Row.Name == "+OPL2" && item.Row.Detail.StartsWith(FilesTexts.OplHolds, StringComparison.Ordinal));
    });

    // The automatic backup's green news come after the look, on PS2 Setup alone: what was found stands over them until its OK.
    [Fact]
    public Task TheBackupsNewsDontCoverWhatWasFound() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await CutMoveAsync(ps2, host, after: 20);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true };
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == app.Main.Setup);
        await Ui.Idle();
        app.Main.Setup.ConnectCommand.Execute(null);
        await Ui.Until(() => app.Main.Setup.Status.Headline == "The PS2's saves are backed up");
        await QuietAsync(app);

        Assert.Equal(("OPL's partition wasn't changed", FilesTexts.OpenFiles), (app.Main.Setup.ShownStatus.Headline, app.Main.Setup.ShownStatus.Link));
        app.Main.Setup.ShowsFilesTab = true;
        app.Main.Setup.Files.BarButtons[0].Run.Execute(null);
        app.Main.Setup.Tab = 0;
        Assert.Equal("The PS2's saves are backed up", app.Main.Setup.ShownStatus.Headline);
    });

    // Its grey news give way too; its amber ones, each of which says that saves weren't copied, never do.
    [Fact]
    public Task OnlyTheBackupsWarningStandsBeforeWhatWasFound() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await CutMoveAsync(ps2, host, after: 20);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await ShowAsync(app, "PS2 Setup");

        app.Main.Setup.ShowAutoBackup(PageStatus.Of(CardTexts.AutoBackupGaveWay(null)), runs: false);
        Assert.Equal("OPL's partition wasn't changed", app.Main.Setup.ShownStatus.Headline);
        app.Main.Setup.ShowAutoBackup(PageStatus.Of(CardTexts.AutoBackupCut("Another PS2 answers")), runs: false);
        Assert.Equal("The PS2's saves weren't all backed up", app.Main.Setup.ShownStatus.Headline);
    });

    // While the PS2 changes OPL's partition it tells a page nothing else, and each says why.
    [Fact]
    public Task WhileAChangeRunsEveryPageSaysSo() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        ps2.OplStepsPerStatus = 0;
        await MoveAsync(ps2, host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var games = app.Main.Installed;

        games.ConnectCommand.Execute(null);
        await Ui.Until(() => !games.IsConnectRunning && games.CanConnect && games.Status.Kind != StatusKind.Busy && app.Main.BayTurn.Holder is null);
        Assert.Equal((FilesTexts.OplChangesNow.Headline, FilesTexts.OplChangesNow.Detail), (games.ShownStatus.Headline, games.ShownStatus.Detail));

        // A page opened without a Connect waits for its own.
        foreach (var (content, connect) in new (object, System.Windows.Input.ICommand)[] { (app.Main.Apps, app.Main.Apps.RefreshCommand), (app.Main.Setup, app.Main.Setup.ConnectCommand) })
        {
            app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
            await Ui.Idle();
            connect.Execute(null);
            await Ui.Until(() => Status(app, content).Headline == FilesTexts.OplChangesNow.Headline);
        }

        Assert.True(ps2.OplJobRuns);
        Assert.Empty(ps2.OplCancels);
        ps2.StepOplJob(100_000);
    });

    // ---- The settings of several games ----

    // Said before anything is asked where the Connect found it, and at the save where it came since; once OPL's partition is chosen the save goes on.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TheSettingsOfSeveralGamesWaitToo(bool atConnect) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        if (atConnect)
        {
            Lose(ps2);
        }

        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(1, string.Empty), Confirm = question => question.Title.StartsWith("Change ", StringComparison.Ordinal) };
        await ShowAsync(app, "Installed Games");
        if (!atConnect)
        {
            Lose(ps2);
        }

        var page = app.Main.Installed;
        page.SetSelection([.. page.Games]);
        page.Several.CompatibilityModes[2].IsSet = true;
        page.Several.SaveCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.Status.Kind != StatusKind.Busy);
        await QuietAsync(app);
        Assert.Equal((StatusKind.Warn, "No game was changed", FilesTexts.OplChooseFirst, Choose), (page.ShownStatus.Kind, page.ShownStatus.Headline, page.ShownStatus.Detail, page.ShownStatus.Link));
        Assert.Equal(atConnect ? [] : ["Change 2 games?"], Asked(app));
        Assert.True(page.Several.IsDirty);
        Assert.Empty(ps2.Files);

        app.Main.FollowLink(page.ShownStatus.Link);
        await Ui.Until(() => Asked(app).Contains("Which partition has OPL's files?"));
        await QuietAsync(app);
        await ShowAsync(app, "Installed Games");
        Assert.True(page.Several.IsDirty);
        page.Several.SaveCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.Status.Kind != StatusKind.Busy);
        Assert.Equal((StatusKind.Ok, "Changed 2 games"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal(2, ps2.Files.Count);
    });

    // ---- Artwork ----

    // Where it isn't known which partition OPL uses, a picture of one's own stays on this PC, with the reason and the way to the choice; and Send says so
    // before it asks whether to replace what is there. Once OPL's partition is chosen, all of it goes there.
    [Fact]
    public Task ArtworkWaitsForTheChoiceToo() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(1, string.Empty), Confirm = _ => true };
        OwnPicturePageTests.Cached(app);
        await ShowAsync(app, "Installed Games");
        const string There = "SLUS_200.01_COV.png";
        ps2.Files[(BayFolder.Art, There)] = [1, 2, 3];
        Lose(ps2);

        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        page.ShowPicture = OwnPicturePageTests.Uses(app, OplArtKind.Background);
        await page.ChangePictureAsync(OwnPicturePageTests.Row(page, 1), null);
        Assert.Equal(
            (StatusKind.Warn, "Your background isn't on the PS2 yet", FilesTexts.OplChooseFirst + " It's kept on this PC. Send to PS2 tries again.", Choose),
            (page.Status.Kind, page.Status.Headline, page.Status.Detail, page.Status.Link));

        page.ReplaceExisting = true;
        await Send();
        Assert.Equal((StatusKind.Warn, "Artwork wasn't sent", FilesTexts.OplChooseFirst, Choose), (page.Status.Kind, page.Status.Headline, page.Status.Detail, page.Status.Link));
        Assert.DoesNotContain(Asked(app), title => title.StartsWith("Replace ", StringComparison.Ordinal));
        Assert.Equal([There], ps2.Files.Keys.Select(file => file.Name));
        Assert.Equal(3, ps2.Files[(BayFolder.Art, There)].Length);

        app.Main.FollowLink(page.Status.Link);
        await Ui.Until(() => Asked(app).Contains("Which partition has OPL's files?"));
        await QuietAsync(app);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        await Send();
        Assert.Equal((StatusKind.Ok, "Sent 5 of 5 pictures"), (page.Status.Kind, page.Status.Headline));
        Assert.Contains("Replace 1 picture on the PS2?", Asked(app));
        Assert.Equal(5, ps2.Files.Count);

        async Task Send()
        {
            page.SendCommand.Execute(null);
            await Ui.Until(() => page.IsIdle && page.Status.Kind != StatusKind.Busy);
        }
    });

    // While the partition OPL left goes, a picture of one's own waits its turn and then goes into the one OPL uses. What Loadout sent before is asked about
    // again: Send is the next step once the disk is another one.
    [Fact]
    public Task AnOwnPictureWaitsWhileTheOldPartitionGoes() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await LeaveAsync(ps2, host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(0, string.Empty), Confirm = _ => true, Choose = _ => 0, Artwork = (_, kind) => kind == OplArtKind.Cover ? TinyImages.Png((1, 2, 3), (4, 5, 6)) : null };
        var (page, setup) = (app.Main.Artwork, app.Main.Setup);
        await ShowAsync(app, "Installed Games");
        void Open() => app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        Open();
        page.DownloadCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Ok);
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline.StartsWith("Sent", StringComparison.Ordinal));
        Assert.False(page.SendIsPrimary);

        await ShowAsync(app, "PS2 Setup");
        setup.ShowsFilesTab = true;
        await QuietAsync(app);
        setup.Files.BarButtons.Single().Run.Execute(null);
        using var goesOn = new ManualResetEventSlim();
        var waits = false;
        ps2.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathWrite && path.StartsWith(SetupScenes.FreeHdBootCnf, StringComparison.Ordinal) && !waits)
            {
                waits = true;
                goesOn.Wait(TimeSpan.FromSeconds(30));
            }
        };
        setup.Files.BarButtons[1].Run.Execute(null);
        await Ui.Until(() => waits);

        Open();
        page.ShowPicture = OwnPicturePageTests.Uses(app, OplArtKind.Background);
        var change = page.ChangePictureAsync(OwnPicturePageTests.Row(page, 1), null);
        await Ui.Until(() => page.Status.Headline == BayTurn.Waiting);
        Assert.Equal("Loadout is removing OPL's old partition.", page.Status.Detail);
        goesOn.Set();
        await change;
        Assert.DoesNotContain(ps2.Partitions!, partition => partition.Name == "+OPL");
        Assert.Equal((StatusKind.Ok, "Background sent for One"), (page.Status.Kind, page.Status.Headline));
        Assert.True(ps2.Files.ContainsKey((BayFolder.Art, "SLUS_200.01_BG.png")));
        await QuietAsync(app);
        Assert.Equal("Background sent for One", page.Status.Headline);
        Assert.True(page.SendIsPrimary);
    });

    // ---- The memory cards ----

    // Until the choice OPL's cards are those Loadout Bay goes by, only read, and Show its saves says no more than that. Then they are the chosen
    // partition's, though one there has the name, size and time of the other's, and may be changed.
    [Theory]
    [InlineData("+OPL")]
    [InlineData("+OPL2")]
    public Task TheMemoryCardsAreThoseOfThePartitionChosen(string chosen) => Ui.Run(async () =>
    {
        const string Card = "SLUS_200.01_0";
        using var ps2 = Moved(out var host);
        ps2.PathFiles["hdd0:+OPL/VMC/" + Card + ".bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Empty);
        ps2.PathFiles["hdd0:+OPL2/VMC/" + Card + ".bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        Lose(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(chosen == "+OPL" ? 0 : 1, string.Empty) };
        var setup = app.Main.Setup;
        CardRead? Read() => setup.MemoryCards.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.OplOnHdd).Read;
        await ShowAsync(app, "PS2 Setup");
        setup.ShowsCardsTab = true;
        await Ui.Until(() => Read() is not null);
        Assert.Equal((true, 0), (Read()!.WaitsForOpl, Read()!.Saves.Count));

        await ShowAsync(app, "Installed Games");
        app.Main.Installed.SetSelection([app.Main.Installed.Games[0]]);
        app.Main.Installed.ShowSavesCommand.Execute(null);
        await Ui.Until(() => setup.MemoryCards.TakeUnusedToShow());
        await Ui.Until(() => Read() is not null);
        await QuietAsync(app);
        Assert.Equal(
            (StatusKind.Warn, "Loadout can't tell which memory card " + app.Main.Installed.Games[0].Title + " uses", FilesTexts.OplChooseFirst, Choose),
            (setup.ShownStatus.Kind, setup.ShownStatus.Headline, setup.ShownStatus.Detail, setup.ShownStatus.Link));

        app.Main.FollowLink(setup.ShownStatus.Link);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);
        Assert.Equal("hdd_partition=" + chosen, Encoding.ASCII.GetString(ps2.PathFiles[FakeLoadoutBay.OplSettingPath]).TrimEnd());
        setup.ShowsCardsTab = true;
        await QuietAsync(app);
        await Ui.Until(() => Read() is not null);
        Assert.Equal((false, chosen == "+OPL2"), (Read()!.WaitsForOpl, Read()!.Saves.Count > 0));
    });

    // ---- The partition OPL left ----

    // The offer stands on every page after a Connect nobody pressed, and nothing is asked before its button is pressed. Afterwards the pages are read
    // again and say nothing of it.
    [Fact]
    public Task TheOfferToRemoveTheOldPartitionAsksNothingByItself() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await LeaveAsync(ps2, host);

        // That OPL's partition is another now was told, and got its OK, at the Connect before.
        using var told = new TestApp(before => Ps2Tests.At(before, host));
        await ShowAsync(told, "Installed Games");
        var known = new UiStateStore(told.Database).All("opl.");
        using var app = new TestApp(before =>
        {
            Ps2Tests.At(before, host, settings => settings with { ConnectAtStart = true });
            foreach (var (key, value) in known)
            {
                new UiStateStore(before.Database).Set(key, value);
            }
        }) { Answer = _ => new QuestionAnswer(0, string.Empty) };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);

        app.Main.Start(reconnect: false);
        await Ui.Until(() => games.IsConnected);
        await QuietAsync(app);
        Assert.Equal((StatusKind.Idle, "OPL's old partition can go, if you like", FilesTexts.OpenFiles), (games.ShownStatus.Kind, games.ShownStatus.Headline, games.ShownStatus.Link));
        Assert.Empty(app.Questions);

        app.Main.FollowLink(games.ShownStatus.Link);
        await Ui.Until(() => setup.Snapshot is not null && setup.Files.HasBar);
        await QuietAsync(app);
        Assert.Equal(["Keep it", "Remove the old partition…"], setup.Files.BarButtons.Select(button => button.Label));
        Assert.Empty(Asked(app));

        setup.Files.BarButtons[1].Run.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);
        Assert.Equal(["Remove OPL's old partition, +OPL?"], Asked(app));
        Assert.Equal((StatusKind.Ok, "OPL's old partition is removed", false), (setup.ShownStatus.Kind, setup.ShownStatus.Headline, setup.Files.HasBar));
        Assert.DoesNotContain(ps2.Partitions!, partition => partition.Name == "+OPL");
        Assert.DoesNotContain("hdd0:+OPL:", Encoding.Latin1.GetString(ps2.PathFiles[SetupScenes.FreeHdBootCnf]), StringComparison.Ordinal);

        // Installed Games reads the disk again as it is shown, for its free room.
        ps2.Commands.Clear();
        app.Main.SelectedPage = app.Main.Pages[0];
        await QuietAsync(app);
        Assert.Contains(BayWire.CommandFreeSpace, ps2.Commands);
        Assert.Same(games.Status, games.ShownStatus);
    });

    // What Installed Games changes meanwhile waits for the removal's last step, then goes into the partition OPL uses. How it went stays told, though the
    // games are read again for the free room, and the games stay selected.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AChangeOfGamesWaitsWhileTheOldPartitionGoes(bool cards) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await LeaveAsync(ps2, host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(0, string.Empty), Confirm = _ => true, Choose = _ => 0 };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        await ShowAsync(app, "Installed Games");
        await ShowAsync(app, "PS2 Setup");
        setup.ShowsFilesTab = true;
        await QuietAsync(app);
        Assert.Equal("OPL's partition is 1 GB now", setup.Files.BarTitle);
        setup.Files.BarButtons.Single().Run.Execute(null);

        // The PS2 waits right before the start-up menu gets its new file.
        using var goesOn = new ManualResetEventSlim();
        var waits = false;
        ps2.BeforePathRequest = (command, path) =>
        {
            if (command == BayWire.CommandPathWrite && path.StartsWith(SetupScenes.FreeHdBootCnf, StringComparison.Ordinal) && !waits)
            {
                waits = true;
                goesOn.Wait(TimeSpan.FromSeconds(30));
            }
        };
        setup.Files.BarButtons[1].Run.Execute(null);
        await Ui.Until(() => waits);

        app.Main.SelectedPage = app.Main.Pages[0];
        games.SetSelection([.. games.Games]);
        games.Several.CompatibilityModes[2].IsSet = true;
        (cards ? games.GiveCardsCommand : games.Several.SaveCommand).Execute(null);
        await Ui.Until(() => games.Status.Headline == BayTurn.Waiting);
        Assert.Equal("Loadout is removing OPL's old partition.", games.ShownStatus.Detail);
        Assert.Contains(ps2.Partitions!, partition => partition.Name == "+OPL");
        goesOn.Set();

        await Ui.Until(() => games.CanConnect && games.Status.Kind != StatusKind.Busy);
        await QuietAsync(app);
        Assert.DoesNotContain(ps2.Partitions!, partition => partition.Name == "+OPL");
        Assert.Equal((StatusKind.Ok, cards ? "2 games have a memory card" : "Changed 2 games"), (games.Status.Kind, games.Status.Headline));
        Assert.Equal((true, cards), (games.Several.IsShown, games.Several.IsDirty));
        if (cards)
        {
            // And Show its saves finds the new card, as PS2 Setup's cards are read again. The fake keeps the files of these commands apart.
            foreach (var ((_, name), content) in ps2.Files.Where(file => file.Key.Folder == BayFolder.Vmc))
            {
                ps2.PathFiles["hdd0:+OPL2/VMC/" + name] = content;
            }

            games.Several.UndoCommand.Execute(null);
            games.SetSelection([games.Games[0]]);
            games.ShowSavesCommand.Execute(null);
            await Ui.Until(() => setup.MemoryCards.TakeUnusedToShow());
            await QuietAsync(app);
            Assert.Equal((CardList.OplKey(games.Games[0].MemoryCard!.Card!), "+OPL2"), (setup.MemoryCards.SelectedCard?.Key, setup.Snapshot!.Info.OplPartition));
        }
    });

    // OPL moved eight days ago, by another PC, and Free HDBoot's menu, which looks in both partitions, started Loadout Bay from the new one since.
    private static async Task LeaveAsync(FakeLoadoutBay ps2, string host)
    {
        ps2.PutBay("+OPL", ProductInfo.Version);
        ps2.WithFile("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", [0x7F, (byte)'E', (byte)'L', (byte)'F', 1]);
        await MoveAsync(ps2, host, DateOnly.FromDateTime(DateTime.Now).AddDays(-8));
        ps2.StepOplJob(100_000);
        ps2.WithLauncher("fmcb", SetupScenes.FreeHdBootCnf, Encoding.Latin1.GetBytes(
            SetupScenes.MenuText("Open PS2 Loader|hdd0:+OPL2:pfs:/APPS/OPL/OPNPS2LD.ELF", "Loadout Bay|hdd0:+OPL2:pfs:/APPS/Loadout-Bay/loadout-bay.elf")
            + "path2_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\r\npath2_OSDSYS_ITEM_2 = hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf\r\n"));
        ps2.StartedBy(BayStart.Launcher, "+OPL2");
    }

    // ---- The start, before Loadout updates Loadout Bay ----

    // The update starts the new Loadout Bay itself, so how the PS2's menu started the old one is known only before it.
    [Fact]
    public Task HowThePs2StartedLoadoutBayIsReadBeforeItsUpdate() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        ps2.PutBay("+OPL2", "0.12.0-dev.360");
        ps2.StartedBy(BayStart.Launcher, "+OPL2");
        string? before = null;

        // The update goes no further than that: it is refused at its start.
        ps2.ElfRunStatus = BayWire.StatusIo;
        using var app = new TestApp(at => Ps2Tests.At(at, host)) { Confirm = _ => true, BundledBay = AppFixtures.Elf(70_000, 7) };
        ps2.BeforeCommand = command => before ??= command == BayWire.CommandElfBegin ? string.Concat(new UiStateStore(app.Database).All("opl.").Values) + " " : null;

        app.Main.Installed.ConnectCommand.Execute(null);
        await Ui.Until(() => before is not null);
        await Ui.Until(() => app.Main.BayTurn.Holder is null && !app.Main.Installed.IsConnectRunning);

        Assert.Contains("\"Start\":{", before, StringComparison.Ordinal);
    });

    // ---- The PS2 and the app ----

    // A PS2 whose OPL has moved to +OPL2, or has yet to: with an ID no other test has, as what this PC knows of its partition is the process's.
    private static FakeLoadoutBay Moved(out string host, bool there = true)
    {
        var ps2 = Ps2Tests.Ps2(out host);
        ps2.ConsoleInfo = ps2.ConsoleInfo.Replace("0123456789ABCDEF", Guid.NewGuid().ToString("N")[..16].ToUpperInvariant(), StringComparison.Ordinal);
        ps2.PathFolders.UnionWith(["hdd0:__common/OPL", "hdd0:+OPL/ART", "hdd0:+OPL/VMC"]);
        ps2.PathFiles["hdd0:+OPL/conf_opl.cfg"] = [1];
        if (there)
        {
            ps2.Partitions!.Add(new("+OPL2", 1024));
            ps2.PlaceSpaces["hdd0:+OPL2"] = new(1L << 30, 1L << 29, 8192, true, 0);
            ps2.PathFolders.UnionWith(["hdd0:+OPL2", "hdd0:+OPL2/ART", "hdd0:+OPL2/VMC"]);
            ps2.PathFiles["hdd0:+OPL2/conf_opl.cfg"] = [1];
        }

        return ps2;
    }

    private static void Lose(FakeLoadoutBay ps2) => ps2.PathFiles[FakeLoadoutBay.OplSettingPath] = Encoding.ASCII.GetBytes("nothing here");

    // A move that a PC began and left alone.
    private static Task MoveAsync(FakeLoadoutBay ps2, string host, DateOnly? day = null) => Task.Run(async () =>
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host, ps2.Port);
        await bay.MoveOplAsync("+OPL2", 1024, "+OPL", day ?? new DateOnly(2026, 12, 25), BayUpgrade.NewTag(), OplDisk.NoEarlier);
    });

    private static async Task CutMoveAsync(FakeLoadoutBay ps2, string host, int after)
    {
        await MoveAsync(ps2, host);
        ps2.CutOplJobAfter(after);
        ps2.StepOplJob(100_000);
        ps2.OplCancels.Clear();
    }

    private static Task<OplMoveNow> NowAsync(FakeLoadoutBay ps2, string host) => Task.Run(async () =>
    {
        using var bay = await LoadoutBayClient.ConnectAsync(host, ps2.Port);
        return (await bay.GetConsoleInfoAsync()).OplMove!.Now;
    });

    // The questions, without those of each PS2's first Connect, for its name and about the automatic backup of its saves.
    private static List<string> Asked(TestApp app) =>
        [.. app.Questions.Select(question => question.Title).Where(title => title != Ps2Texts.AddTitle && !title.StartsWith("Back up this PS2's saves", StringComparison.Ordinal))];

    private static object Content(TestApp app, string page) => page switch
    {
        "Installed Games" => app.Main.Installed,
        "Apps" => app.Main.Apps,
        _ => app.Main.Setup,
    };

    private static PageStatus Status(TestApp app, object content) =>
        content == app.Main.Installed ? app.Main.Installed.ShownStatus : content == app.Main.Apps ? app.Main.Apps.ShownStatus : app.Main.Setup.ShownStatus;

    private static PageStatus Shown(TestApp app, string page) => Status(app, Content(app, page));

    // The page opened, connected, and all that follows a Connect done.
    private static async Task ShowAsync(TestApp app, string page)
    {
        if (!app.Main.Installed.IsConnected)
        {
            await Ps2Tests.Connect(app);
        }

        var content = Content(app, page);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await Ui.Until(() => content is not AppsViewModel || app.Main.Apps.ShowsList);
        await Ui.Until(() => content is not SetupViewModel || app.Main.Setup.Snapshot is not null);
        await QuietAsync(app);
    }

    private static async Task QuietAsync(TestApp app)
    {
        await Ui.Idle();
        await Ui.Until(() => app.Main.BayTurn.Holder is null && app.Main.UpdateWaits() is null && !app.Main.Apps.IsBusy && app.Main.Setup.IsIdle && !app.Main.Setup.Files.JobRuns
            && app.Main.Installed.CanConnect);
        await Ui.Idle();
    }
}
