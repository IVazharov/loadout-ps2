using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Files;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>What the ways to a bigger OPL partition meet once it was changed, or where another PS2 or partition is about than PS2 Setup shows.</summary>
public sealed partial class OplTests
{
    // PS2 Setup shows one PS2, and "Loadout Bay wasn't updated" is about another at another address: that one gets the new Loadout Bay, which tells first
    // that Loadout hasn't met it, and with its name the question; with Not now nothing more is asked, and the page still shows the first.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TheNewLoadoutBayStartsOnThePs2OfTheMessage(bool adds) => Ui.Run(async () =>
    {
        using var first = Moved(out var host, there: false);
        WithMenu(first);
        first.Version = ProductInfo.Version;
        using var second = Moved(out var other, there: false);
        IsOld(second);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => null), BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version), Confirm = _ => true, AskText = adds ? TestApp.AddsIt : _ => null };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        await ShowAsync(app, "PS2 Setup");
        app.Main.Settings.Host = other;
        app.Main.SelectedPage = app.Main.Pages[0];
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Headline == "Loadout Bay wasn't updated");
        await QuietAsync(app);

        app.Questions.Clear();
        if (adds)
        {
            await FollowAsync(app, games.ShownStatus);
            Assert.Equal((other, games), (setup.Snapshot!.Host, Page(app)));
        }
        else
        {
            app.Main.Follow(games.ShownStatus);
            await Ui.Until(() => app.Questions.Count > 0);
            await QuietAsync(app);
            Assert.Equal((Ps2Texts.NotAdded(other), host), (setup.Status.Detail, setup.Snapshot!.Host));
        }

        Assert.Equal((0, 1), (first.StartedElfs.Count, second.StartedElfs.Count));
        Assert.Equal(adds ? [Ps2Texts.AddTitle, BiggerTitle] : [Ps2Texts.AddTitle], app.Questions.Select(question => question.Title).Where(title => !title.StartsWith("Back up this PS2's saves", StringComparison.Ordinal)));
    });

    // Put it back had no room, and the way from its question led to a bigger partition: back on the tab, it goes there, though the card was read in the old one.
    [Fact]
    public Task PutItBackGoesIntoTheBiggerPartition() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.Files[(BayFolder.Vmc, "OLD_0.bin")] = ps2.PathFiles["hdd0:+OPL/VMC/OLD_0.bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => new QuestionAnswer(0, string.Empty)), Confirm = _ => true };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.MemoryCards);
        await ShowAsync(app, "PS2 Setup");
        setup.ShowsCardsTab = true;
        await Ui.Until(() => tab.Rows.OfType<CardItem>().Any(card => card.Kind == CardItemKind.OplOnHdd && card.Read is not null) && setup.IsIdle && app.Main.BayTurn.Holder is null);
        tab.SelectedRow = tab.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.OplOnHdd);
        tab.CardMenu.Single(item => item.Command == CardCommand.DeleteCard).Run.Execute(null);
        await Ui.Until(() => setup.ShownStatus.CardLink?.Kind == CardNewsLinkKind.PutCardBack && setup.IsIdle);
        await QuietAsync(app);

        IsFull(ps2);
        app.Main.Follow(setup.ShownStatus);
        await Ui.Until(() => Asked(app).Contains(BiggerTitle));
        await QuietAsync(app);
        ps2.OplFreeBytes = 1900L << 20;
        Assert.Equal(("+OPL2", "Back to Memory cards"), (setup.Snapshot!.Info.OplPartition, setup.ShownStatus.Link));
        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Equal((true, CardNewsLinkKind.PutCardBack), (setup.ShowsCardsTab, setup.ShownStatus.CardLink?.Kind));

        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Equal((StatusKind.Ok, "OPL's card for OLD_0 is back"), (setup.ShownStatus.Kind, setup.ShownStatus.Headline));
        Assert.Equal(["hdd0:+OPL2/VMC/OLD_0.bin"], ps2.PathFiles.Keys.Where(path => path.EndsWith("/OLD_0.bin", StringComparison.Ordinal)));
    });

    // The connection goes right after the move, so PS2 Setup has no read any more: Finish beside its news connects first, and the way back to Apps goes along.
    [Fact]
    public Task TheWayBackOutlivesALostRead() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        await ShowAsync(app, "Apps");
        Unplug(ps2, BayWire.CommandConsoleInfo, () => !ps2.OplJobRuns && ps2.OplRequests.Count > 0);
        app.Main.Follow(apps.ShownStatus);
        await Ui.Until(() => ps2.OplRequests.Count > 0 && !setup.Files.JobRuns);
        await QuietAsync(app);
        ps2.BeforeCommand = null;
        Assert.Equal(("Finish", "Back to Apps", false), (setup.ShownStatus.Link, setup.ShownStatus.SecondLink, setup.HasRead));

        app.Main.Follow(setup.ShownStatus);
        await Ui.Until(() => Menu(ps2).Contains("hdd0:+OPL2:", StringComparison.Ordinal));
        await QuietAsync(app);
        Assert.Equal((StatusKind.Ok, "Back to Apps", "+OPL2"), (setup.ShownStatus.Kind, setup.ShownStatus.Link, setup.Snapshot!.Info.OplPartition));
        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Same(apps, Page(app));
    });

    // The way from "Loadout Bay wasn't updated" went well. Installed Games' list is from the old Loadout Bay, which told no console key, and is read again all the same.
    [Fact]
    public Task InstalledGamesIsReadAgainAfterTheWayOfItsUpdate() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => new QuestionAnswer(0, string.Empty)), BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version) };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Headline == "Loadout Bay wasn't updated");
        await QuietAsync(app);
        games.SelectedGame = games.Games[1];
        await FollowAsync(app, games.ShownStatus);
        Assert.Equal(("OPL's partition is 2 GB now", "Back to Installed Games"), (setup.ShownStatus.Headline, setup.ShownStatus.Link));

        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Same(games, Page(app));
        Assert.Equal((StatusKind.Ok, "Connected to the PS2", null), (games.ShownStatus.Kind, games.ShownStatus.Headline, games.ShownStatus.Opl));
        Assert.Equal((ProductInfo.Version, "+OPL2", "Two"), (games.BayVersion, games.ReadInfo?.OplPartition, games.SelectedGame?.Title));
    });

    // Install's result stays word for word, as that is what happened then; its link says how OPL's partition is now, asks nothing, and leads back.
    [Fact]
    public Task AMessageFromBeforeTheChangeAsksForNoOther() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        ps2.FileWriteStatus = BayWire.StatusNoSpace;
        using var app = new TestApp(before => Ps2Tests.At(before, host, settings => settings with { InstallPage = new InstallOptions(SendArtwork: false, MemoryCards: true) }))
        {
            Answer = OnlyBigger(() => new QuestionAnswer(0, string.Empty)), Confirm = _ => true,
        };
        var (install, setup) = (app.Main.Install, app.Main.Setup);
        await ShowAsync(app, "Installed Games");
        app.Main.SelectedPage = app.Main.Pages[1];
        await Ps2Tests.Queue(app, "SLUS_200.05");
        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind is StatusKind.Warn or StatusKind.Error);
        await QuietAsync(app);
        ps2.FileWriteStatus = 0;
        var said = install.Status;
        await FollowAsync(app, said);
        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Equal((install, said), (Page(app), install.Status));

        var asked = Asked(app).Count;
        app.Main.Follow(install.Status);
        await QuietAsync(app);
        Assert.Equal((asked, setup, "+OPL2"), (Asked(app).Count, Page(app), setup.Snapshot!.Info.OplPartition));
        Assert.Equal((StatusKind.Idle, "OPL's partition is 2 GB now", "Back to Install", string.Empty), (setup.ShownStatus.Kind, setup.ShownStatus.Headline, setup.ShownStatus.Link, setup.ShownStatus.SecondLink));
        Assert.EndsWith(" is free.", setup.ShownStatus.Detail, StringComparison.Ordinal);
        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Same(install, Page(app));
    });

    // Pressed on Apps while OPL's partition is being changed, from there or on the Files tab: it leads to how far that is. Nothing is asked after it, also where it
    // failed, and its own news lead back.
    [Theory]
    [InlineData("Apps", false)]
    [InlineData("Files", false)]
    [InlineData("Files", true)]
    public Task ASecondPressWhileTheChangeRunsAsksNothing(string from, bool fails) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        ps2.OplStepsPerStatus = 0;
        if (fails)
        {
            ps2.FailOplStep(OplMoveStep.Copy, BayWire.StatusIo);
        }

        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (apps, setup, tab) = (app.Main.Apps, app.Main.Setup, app.Main.Setup.Files);
        await ShowAsync(app, "Apps");
        var status = apps.ShownStatus;
        if (from == "Apps")
        {
            app.Main.Follow(status);
        }
        else
        {
            await FilesAsync(app);
            await OpenAsync(app, "+OPL");
            tab.HeaderLinkCommand.Execute(null);
        }

        await Ui.Until(() => ps2.OplJobRuns && setup.ShownStatus.Kind == StatusKind.Busy);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == apps);
        await Ui.Idle();
        app.Main.Follow(status);
        await Ui.Idle();
        Assert.Equal((setup, true, StatusKind.Busy), (Page(app), setup.ShowsFilesTab, setup.ShownStatus.Kind));

        ps2.OplStepsPerStatus = 1000;
        await QuietAsync(app);
        Assert.Single(Asked(app));
        Assert.Equal(fails ? "+OPL" : "+OPL2", setup.Snapshot!.Info.OplPartition);
        Assert.Equal(
            fails ? (StatusKind.Warn, "Try again…", "Back to Apps") : (StatusKind.Ok, "Back to Apps", string.Empty),
            (setup.ShownStatus.Kind, setup.ShownStatus.Link, setup.ShownStatus.SecondLink));
        Assert.Contains(fails ? "hard disk gave an error" : "The old partition, +OPL (", setup.ShownStatus.Detail, StringComparison.Ordinal);
        app.Main.Follow(setup.ShownStatus, second: fails);
        await QuietAsync(app);
        Assert.Same(apps, Page(app));
    });

    // OPL uses +OPL2, with much room, and the menu still starts the Loadout Bay in +OPL, which is full: a bigger partition is no help to the update. Finish is, where
    // it can be done, also after its "Leave it"; else the message says no more than before.
    [Theory]
    [InlineData("offered")]
    [InlineData("left")]
    [InlineData("nothing to finish")]
    public Task AnUpdateWithoutRoomInTheOldPartition(string finish) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.PutBay("+OPL", "0.12.0-dev.360");
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        ps2.StartedBy(BayStart.Launcher, "+OPL");
        ps2.ElfSaveStatus = BayWire.StatusNoSpace;
        if (finish == "nothing to finish")
        {
            foreach (var path in ps2.PathFiles.Keys.Where(path => path.StartsWith("hdd0:+OPL2/APPS/", StringComparison.Ordinal)).ToList())
            {
                ps2.PathFiles.Remove(path);
            }
        }

        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true, Answer = _ => null };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        await ShowAsync(app, "Installed Games");
        if (finish == "left")
        {
            await FilesAsync(app);
            setup.Files.BarButtons.Single(button => button.Label == "Leave it").Run.Execute(null);
            await QuietAsync(app);
            Assert.False(setup.Files.HasBar);
            app.Main.SelectedPage = app.Main.Pages[0];
        }

        app.BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version);
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Headline.EndsWith("wasn't saved", StringComparison.Ordinal));
        await QuietAsync(app);
        Assert.Equal(("+OPL2", "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf"), (games.ReadInfo!.OplPartition, games.ReadInfo.BayPath));
        Assert.Null(games.Status.Opl);
        if (finish == "nothing to finish")
        {
            Assert.Equal((string.Empty, true), (games.Status.Link, games.Status.Detail.StartsWith("There isn't room for the new Loadout Bay beside the old one", StringComparison.Ordinal)));
            return;
        }

        Assert.Equal(
            ("The old partition, +OPL, is full, and the start-up menu still starts programs from there. Finish, on PS2 Setup's Files tab, changes that.", FilesTexts.OpenFiles),
            (games.Status.Detail, games.Status.Link));
        var asked = Asked(app).Count;
        app.Main.Follow(games.Status);
        await QuietAsync(app);

        // The tab opens where Finish is: in the partition OPL uses, not the USB stick.
        await Ui.Until(() => setup.Files.ShowsFolder);
        Assert.Equal("+OPL2", setup.Files.ShownPlace?.Row.Name);
        Assert.Equal((setup, true, asked), (Page(app), setup.ShowsFilesTab, Asked(app).Count));
        Assert.Equal(finish == "left", setup.Files.Note?.LinkText == "Finish");
        Assert.Equal(finish == "offered", setup.Files.HasBar);
        app.Answer = Yes;
        (finish == "left" ? setup.Files.NoteLinkCommand : setup.Files.BarButtons[0].Run).Execute(null);
        await Ui.Until(() => Menu(ps2).Contains("hdd0:+OPL2:", StringComparison.Ordinal));
        await QuietAsync(app);
        Assert.Equal(StatusKind.Ok, setup.ShownStatus.Kind);
    });

    // A message from before another Loadout's change was cut short: that is answered first, and nothing is asked for this one.
    [Fact]
    public Task WhatTheConnectFoundIsAnsweredFirst() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        await ShowAsync(app, "Apps");
        var status = apps.ShownStatus;
        await CutMoveAsync(ps2, host, after: 20);
        app.Main.SelectedPage = app.Main.Pages[0];
        await Ps2Tests.Connect(app);
        await QuietAsync(app);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == apps);
        await QuietAsync(app);
        app.Main.Follow(status);
        await QuietAsync(app);
        Assert.Empty(Asked(app));
        Assert.Equal((setup, true, "+OPL"), (Page(app), setup.Files.HasBar, setup.Snapshot!.Info.OplPartition));
        Assert.Equal(("OPL's partition wasn't changed", "First answer the message below.", "Back to Apps"), (setup.ShownStatus.Headline, setup.ShownStatus.Detail, setup.ShownStatus.Link));
    });

    // A replace of a game's settings from the Files tab, cut right before the new file got its name.
    private static void CutIn(TestApp app, FakeLoadoutBay ps2, string partition)
    {
        var path = "hdd0:" + partition + "/CFG/SLUS_200.62.cfg";
        ps2.WithFile(path + ".bak", [1, 2, 3]);
        ps2.WithFile(path + ".part", [4, 5]);
        new FilesRecords(new FilesStore(app.Database)).Open(
            new FilesRecord(0, KeyOf(ps2), FilesChange.Replace, path, null, 3, null, 2, null, null, null, DateTimeOffset.UtcNow, PlaceMark.None), withoutCopy: true);
    }

    // A move would leave the file behind, and putting it back would then write into the partition OPL left. The answer is in view, and with
    // it given the same way leads on.
    [Fact]
    public Task AFileCutInOplsPartitionIsAnsweredBeforeItGetsBigger() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => null };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        await ShowAsync(app, "Apps");
        var status = apps.ShownStatus;
        CutIn(app, ps2, "+OPL");
        app.Main.SelectedPage = app.Main.Pages[0];
        await Ps2Tests.Connect(app);
        await QuietAsync(app);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == apps);
        await QuietAsync(app);

        app.Main.Follow(status);
        await QuietAsync(app);

        Assert.Empty(Asked(app));
        Assert.Equal(("OPL's partition wasn't changed", "First answer the message below.", "Back to Apps"), (setup.ShownStatus.Headline, setup.ShownStatus.Detail, setup.ShownStatus.Link));
        Assert.Contains("SLUS_200.62.cfg", setup.Files.BarTitle + setup.Files.BarDetail, StringComparison.Ordinal);
        setup.Files.BarButtons.Single(button => button.Label == "Leave it").Run.Execute(null);
        await QuietAsync(app);
        Assert.False(setup.Files.HasBar);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == apps);
        await QuietAsync(app);
        await FollowAsync(app, status);
    });

    // After a move by another PC, what is left to do waits for the file, whose message the bar shows first: with Finish in its place it could never be answered.
    [Fact]
    public Task AFileCutInOplsPartitionIsAnsweredBeforeFinish() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        using var app = new TestApp(before =>
        {
            Ps2Tests.At(before, host);
            CutIn(before, ps2, "+OPL2");
        }) { Answer = Yes };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        await ShowAsync(app, "PS2 Setup");
        setup.ShowsMenuTab = true;
        MenuStartsLeft Line() => Assert.Single(((MenuTabViewModel)setup.MenuTab!).StartsLeft);
        Assert.Equal((false, "First answer the message on the Files tab."), (Line().IsOn, Line().Tip));

        setup.ShowsFilesTab = true;
        await QuietAsync(app);
        await OpenAsync(app, "+OPL2");
        Assert.Equal(["Put it back", "Leave it"], tab.BarButtons.Select(button => button.Label));
        Assert.Equal(("Finish", false), (tab.Note?.LinkText, tab.NoteLinkIsOn));

        tab.BarButtons[1].Run.Execute(null);
        await QuietAsync(app);
        Assert.Equal(["Finish", "Leave it"], tab.BarButtons.Select(button => button.Label));
        Assert.True(Line().IsOn);
        tab.BarButtons[0].Run.Execute(null);
        await Ui.Until(() => Menu(ps2).Contains("hdd0:+OPL2:", StringComparison.Ordinal));
        await QuietAsync(app);
        Assert.Equal(StatusKind.Ok, setup.ShownStatus.Kind);
    });

    // A partition that isn't OPL's is full: a bigger one for OPL is no help there.
    [Fact]
    public Task ACopyIntoAnotherFullPartitionLeadsNowhere() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.PlaceSpaces["hdd0:__common"] = new(128L << 20, 1L << 20, 8192, true, 0);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        await FilesAsync(app);
        tab.Fold(open: true);
        await OpenAsync(app, "__common");
        var file = Path.Combine(app.Folder, "big.bin");
        File.WriteAllBytes(file, new byte[4 << 20]);
        tab.Drop(new DropInto(tab.ShownPlace!.Row.Place!, string.Empty), [file]);
        await Ui.Until(() => setup.ShownStatus.Kind == StatusKind.Error);
        await QuietAsync(app);
        Assert.Contains("room", setup.ShownStatus.Headline + setup.ShownStatus.Detail, StringComparison.Ordinal);
        Assert.Equal((string.Empty, null), (setup.ShownStatus.Link, setup.ShownStatus.Opl));
    });

    // OPL's partition changed since PS2 Setup read it, and a game installs: said at once, with the way back, and nothing is asked once the install has ended.
    [Fact]
    public Task APressWhileLoadoutBayIsBusyIsRefused() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host, settings => settings with { InstallPage = new InstallOptions(SendArtwork: false, MemoryCards: false) })) { Answer = Yes, Confirm = _ => true };
        var (apps, setup, install) = (app.Main.Apps, app.Main.Setup, app.Main.Install);
        await ShowAsync(app, "PS2 Setup");
        await ShowAsync(app, "Apps");
        var status = apps.ShownStatus;
        app.Main.SelectedPage = app.Main.Pages[1];
        await Ps2Tests.Queue(app, "SLUS_200.05");
        using (var hold = new Ps2Tests.BayHold(ps2))
        {
            install.InstallCommand.Execute(null);
            await Ui.Until(() => hold.IsHeld);
            setup.OplChanged(ListedPs2.Of(host, setup.Snapshot!.Info));
            app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == apps);
            app.Main.Follow(status);
            await Ui.Idle();
            Assert.Equal((setup, StatusKind.Warn, "Back to Apps"), (Page(app), setup.ShownStatus.Kind, setup.ShownStatus.Link));
            Assert.Contains("install", setup.ShownStatus.Headline + setup.ShownStatus.Detail, StringComparison.Ordinal);
        }

        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);
        await QuietAsync(app);
        Assert.Empty(Asked(app));
    });

    // The connection goes right before the new Loadout Bay is saved in the new partition: the menu starts the old one from +OPL again, and the next Connect's update has
    // no room there. OPL's own partition has much, so the message leads to Finish.
    [Fact]
    public Task AfterALostSaveTheNextConnectLeadsToFinish() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host))
        {
            Answer = OnlyBigger(() => new QuestionAnswer(0, string.Empty)), BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version), Confirm = _ => true,
        };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Headline == "Loadout Bay wasn't updated");
        await QuietAsync(app);
        var sent = 0;
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandElfBegin && ++sent == 2)
            {
                ps2.StartedBy(BayStart.Launcher, "+OPL");
            }
        };
        await FollowAsync(app, games.ShownStatus);
        ps2.BeforeCommand = null;
        Assert.Equal((StatusKind.Warn, "OPL's partition is 2 GB now, but Loadout Bay wasn't updated", "0.11.2"), (setup.ShownStatus.Kind, setup.ShownStatus.Headline, ps2.Version));

        ps2.StartedBy(BayStart.Launcher, "+OPL");
        ps2.ElfSaveStatus = BayWire.StatusNoSpace;
        ps2.OplFreeBytes = 1900L << 20;
        app.Main.SelectedPage = app.Main.Pages[0];
        await QuietAsync(app);
        if (!games.Status.Headline.EndsWith("wasn't saved", StringComparison.Ordinal))
        {
            games.ConnectCommand.Execute(null);
            await QuietAsync(app);
        }

        Assert.Equal(("Loadout Bay " + ProductInfo.Version + " runs, but wasn't saved", FilesTexts.OpenFiles, null), (games.Status.Headline, games.Status.Link, games.Status.Opl));
        Assert.StartsWith("The old partition, +OPL, is full, ", games.Status.Detail, StringComparison.Ordinal);
        Assert.Equal("OPL uses its new partition; one step is left", setup.Files.BarTitle);
    });
}
