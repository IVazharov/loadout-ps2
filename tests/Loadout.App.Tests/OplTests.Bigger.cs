using System.IO;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Files;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>When a bigger partition for OPL is offered, and what goes with it.</summary>
public sealed partial class OplTests
{
    // ---- A bigger partition offered whichever read showed the games ----

    // In a run where nobody pressed Connect, as the list comes from the install itself: its result and Give memory cards… lead to a bigger partition too, not
    // to deleting cards.
    [Fact]
    public Task WithoutAConnectAnInstallsListOffersItToo() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        ps2.FileWriteStatus = BayWire.StatusNoSpace;
        Question? asked = null;
        using var app = new TestApp(before =>
        {
            Ps2Tests.At(before, host, settings => settings with { InstallPage = new InstallOptions(SendArtwork: false, MemoryCards: true) });
        })
        { Answer = OnlyBigger(() => null), Confirm = _ => true, Choose = question => (asked = question) is null ? 0 : null };
        var (install, games) = (app.Main.Install, app.Main.Installed);
        app.Main.SelectedPage = app.Main.Pages[1];
        await Ps2Tests.Queue(app, "SLUS_200.05");
        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind is StatusKind.Warn or StatusKind.Error);
        await QuietAsync(app);
        Assert.Equal("Installed 1 game, without a memory card", install.Status.Headline);
        Assert.Equal((Bigger, 8L << 20, "+OPL"), (install.Status.Link, install.Status.Opl?.Wanted, install.Status.Opl?.Ps2?.OplPartition));
        Assert.Equal((true, "+OPL", ProductInfo.Version), (games.IsConnected, games.ReadInfo?.OplPartition, games.BayVersion));

        app.Main.SelectedPage = app.Main.Pages[0];
        await QuietAsync(app);
        games.SetSelection([.. games.Games]);
        games.GiveCardsCommand.Execute(null);
        await Ui.Until(() => asked is not null);
        Assert.Equal("Make OPL's partition _bigger…", asked!.OpenButton?.Text);
        Assert.True(asked.Picker!.Show(0).OffersOpen);
        await QuietAsync(app);
    });

    // ---- The old partition gone, and the connection with it ----

    // The connection goes right after the PS2 removed it. The Files tab says that it is lost; the next Connect, on another page, says once what was done and where
    // the copies are, until its OK on the Files tab.
    [Fact]
    public Task WhatWasRemovedAsTheConnectionWentIsToldByTheNextConnect() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await LeaveAsync(ps2, host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(0, string.Empty) };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        await ShowAsync(app, "Installed Games");
        await FilesAsync(app);
        setup.Files.BarButtons.Single().Run.Execute(null);
        await QuietAsync(app);
        Assert.Equal("Remove the old partition…", setup.Files.BarButtons[1].Label);

        ps2.BeforeCommand = _ =>
        {
            if (!ps2.Partitions!.Exists(partition => partition.Name == "+OPL"))
            {
                throw new IOException("The cable is out.");
            }
        };
        setup.Files.BarButtons[1].Run.Execute(null);
        await Ui.Until(() => !ps2.Partitions!.Exists(partition => partition.Name == "+OPL"));
        await Ui.Until(() => !setup.Files.JobRuns && setup.IsIdle && setup.ShownStatus.Kind == StatusKind.Error);
        Assert.Equal("The connection to Loadout Bay was lost", setup.ShownStatus.Headline);
        Assert.False(setup.Files.HasBar);

        ps2.BeforeCommand = null;
        for (var connects = 0; connects < 2; connects++)
        {
            await ShowAsync(app, "Installed Games");
            await Ps2Tests.Connect(app);
            await QuietAsync(app);
            Assert.Equal((StatusKind.Ok, "OPL's old partition is removed", "Show on this PC"), (games.ShownStatus.Kind, games.ShownStatus.Headline, games.ShownStatus.Link));
            Assert.StartsWith("Its files are on this PC, in ", games.ShownStatus.Detail, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(games.ShownStatus.Files!.ShowOnPc!, "conf_opl.cfg")) || Directory.EnumerateFiles(games.ShownStatus.Files.ShowOnPc!, "*", SearchOption.AllDirectories).Any());
        }

        await FilesAsync(app);
        Assert.Equal((true, "OPL's old partition is removed", false), (setup.Files.HasBar, setup.Files.BarTitle, setup.Files.BarWarns));
        Assert.Equal(["Show on this PC", "OK"], setup.Files.BarButtons.Select(button => button.Label));
        setup.Files.BarButtons[1].Run.Execute(null);
        Assert.False(setup.Files.HasBar);
        await ShowAsync(app, "Installed Games");
        await Ps2Tests.Connect(app);
        await QuietAsync(app);
        Assert.Same(games.Status, games.ShownStatus);
    });

    // A removal whose end was seen isn't told again, though the connection is lost much later.
    [Fact]
    public Task WhatWasSeenIsntToldAgain() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await LeaveAsync(ps2, host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(0, string.Empty) };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        await ShowAsync(app, "Installed Games");
        await FilesAsync(app);
        setup.Files.BarButtons.Single().Run.Execute(null);
        await QuietAsync(app);
        setup.Files.BarButtons[1].Run.Execute(null);
        await Ui.Until(() => setup.ShownStatus.Headline == "OPL's old partition is removed");
        await QuietAsync(app);

        ps2.BeforeCommand = _ => throw new IOException("The cable is out.");
        await Ui.Until(() => setup.Files.ShowsFolder);
        setup.Files.Open(Row(app, "+OPL2"), byKey: false);
        await Ui.Until(() => setup.ShownStatus.Kind == StatusKind.Error);
        ps2.BeforeCommand = null;
        await ShowAsync(app, "Installed Games");
        await Ps2Tests.Connect(app);
        await QuietAsync(app);
        Assert.Same(games.Status, games.ShownStatus);
    });

    // ---- What is known of the start, told at once ----

    // "Keep it" took the offer away; Remove partition… asks how Loadout Bay was started, and after "I'm not sure" it is off at once, with what to do.
    [Fact]
    public Task AfterImNotSureRemoveIsOffAtOnce() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);

        // Past 128 GiB, where only the person can tell which start it was.
        ps2.Disk = new BayFreeSpace(300UL << 21, 0);
        ps2.Partitions!.Add(new("PP.SLUS-20312..GAME", 140 * 1024, FakePartitionKind.Game));
        await LeaveAsync(ps2, host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(0, string.Empty) };
        var setup = app.Main.Setup;
        await ShowAsync(app, "Installed Games");
        await FilesAsync(app);
        while (setup.Files.HasBar)
        {
            setup.Files.BarButtons[0].Run.Execute(null);
            await QuietAsync(app);
        }

        FileCommandItem Remove() => setup.Files.MenuOf(Row(app, "+OPL")).Single(item => item.Command == FileCommand.RemovePartition);
        Assert.True(Remove().IsEnabled);
        Remove().Run.Execute(null);
        await QuietAsync(app);
        Assert.Equal(["How did you start Loadout Bay this time?"], Asked(app));
        await QuietAsync(app);

        Assert.Equal("The old partition stays for now", setup.ShownStatus.Headline);
        Assert.False(Remove().IsEnabled);
    });

    // ---- Try again ----

    // Two Loadouts: the other one makes OPL's partition 1 GB while this one's question stands. "Try again…" asks nothing more: it has the size asked for.
    [Fact]
    public Task TryAgainSaysThatOplHasTheSizeByNow() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.Partitions![ps2.Partitions.FindIndex(partition => partition.Name == "+OPL")] = new("+OPL", 512);
        var others = 0;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        app.Answer = question =>
        {
            if (question.Title.Contains("OPL's partition", StringComparison.Ordinal) && others++ == 0)
            {
                MoveAsync(ps2, host).GetAwaiter().GetResult();
                ps2.StepOplJob(100_000);
            }

            return new QuestionAnswer(question.Picker!.Options.ToList().FindIndex(size => size.StartsWith("1 GB", StringComparison.Ordinal)), string.Empty);
        };
        var setup = app.Main.Setup;
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        setup.Files.HeaderLinkCommand.Execute(null);
        await Ui.Until(() => setup.ShownStatus.Headline == "Something in OPL's partition changed meanwhile");
        await QuietAsync(app);
        Assert.Equal((1, "Try again…"), (others, setup.ShownStatus.Link));

        app.Main.Follow(setup.ShownStatus);
        await Ui.Until(() => setup.IsIdle && setup.ShownStatus.Headline != "Something in OPL's partition changed meanwhile" && setup.ShownStatus.Kind != StatusKind.Busy);
        await QuietAsync(app);
        Assert.Equal((1, StatusKind.Idle, "OPL's partition is 1 GB now", string.Empty), (others, setup.ShownStatus.Kind, setup.ShownStatus.Headline, setup.ShownStatus.Link));
        Assert.Empty(ps2.OplRequests.Skip(1));
    });

    // ---- While the PS2 changes it ----

    // Another PC watches the change, so Loadout Bay takes the next Connect and doesn't answer, or the PS2 is switched off then: "The PS2" on the Memory cards tab says
    // that, and no longer that OPL's partition changes, nor only that it isn't connected.
    [Theory]
    [InlineData(true, "Doesn't answer")]
    [InlineData(false, "Couldn't be reached")]
    public Task AfterThatThePs2SaysWhyThereIsNoAnswer(bool silent, string says) => Ui.Run(async () =>
    {
        using var held = new ManualResetEventSlim();
        var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.OplStepsPerStatus = 0;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var setup = app.Main.Setup;
        string? ThePs2() => setup.MemoryCards.Rows.OfType<CardItem>().SingleOrDefault(card => card.Kind == CardItemKind.ThePs2)?.Detail;
        await MoveAsync(ps2, host);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == setup);
        await Ui.Idle();
        setup.ConnectCommand.Execute(null);
        await Ui.Until(() => ThePs2() == "Changing OPL's partition" && setup.IsIdle);

        if (silent)
        {
            ps2.BeforeCommand = _ => held.Wait(TimeSpan.FromSeconds(20));
            LoadoutBayClient.GreetingWait.Value = TimeSpan.FromMilliseconds(300);
        }
        else
        {
            ps2.Dispose();
        }

        setup.ConnectCommand.Execute(null);
        await Ui.Until(() => setup.IsIdle && setup.ShownStatus.Kind == StatusKind.Error);
        Assert.Equal(says, ThePs2());
        held.Set();
        if (silent)
        {
            ps2.Dispose();
        }
    });

    // A page that has nothing of the PS2 to show says that it is at work, and nothing of starting Loadout Bay, for which it would be switched off: no button in
    // the card, a plain Connect above, and the panel's way to its progress. Nothing of the page reads the PS2 by itself once that is done, so the card says to
    // Connect; but while this Loadout follows it to its end, which reads the games and the setup then, never the apps.
    [Theory]
    [InlineData("Installed Games", "Connect once it's done to see its games.", "Its games show here once it's done.")]
    [InlineData("Apps", "Connect once it's done to see its apps.", "Connect once it's done to see its apps.")]
    [InlineData("PS2 Setup", "Connect once it's done to see its settings, memory cards and files.", "Its settings, memory cards and files show here once it's done.")]
    public Task NoPageTellsToStartLoadoutBayThen(string page, string detail, string followed) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.OplStepsPerStatus = 0;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (games, apps, setup) = (app.Main.Installed, app.Main.Apps, app.Main.Setup);
        var content = Content(app, page);
        await MoveAsync(ps2, host);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await Ui.Idle();
        (string Headline, string Detail, bool Buttons, bool Primary) Card() => page switch
        {
            "Installed Games" => (games.EmptyHeadline, games.EmptyDetail, games.ShowsConnectButtons, games.ConnectIsPrimary),
            "Apps" => (apps.EmptyHeadline, apps.EmptyDetail, apps.ShowsConnectButtons || apps.ShowsUpdateButton, apps.ConnectIsPrimary),
            _ => (setup.EmptyHeadline, setup.EmptyDetail, setup.ShowsConnectButtons || setup.ShowsUpdateButton, setup.ConnectIsPrimary),
        };
        Assert.Equal((true, false), (Card().Buttons, Card().Primary));
        (page switch { "Installed Games" => games.ConnectCommand, "Apps" => apps.RefreshCommand, _ => setup.ConnectCommand }).Execute(null);
        await Ui.Until(() => Status(app, content).Headline == FilesTexts.OplChangesNow.Headline);
        await Ui.Idle();

        Assert.Equal((FilesTexts.OplChangesNow.Headline, detail, false, false), Card());
        Assert.Equal(Watch, Status(app, content).Link);
        if (page == "PS2 Setup")
        {
            var cards = setup.MemoryCards;
            cards.SelectedRow = cards.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.ThePs2);
            Assert.Equal("Changing OPL's partition", ((CardItem)cards.SelectedRow).Detail);
            foreach (var tab in new Action[] { () => setup.ShowsFilesTab = true, () => setup.ShowsCardsTab = true, () => setup.ShowsOplTab = true })
            {
                tab();
                await Ui.Idle();
                Assert.Equal((FilesTexts.OplChangesNow.Headline, Watch), (setup.ShownStatus.Headline, setup.ShownStatus.Link));
            }

            Assert.Equal((FilesTexts.OplChangesNow.Headline, detail, 0), (setup.Files.CardTitle, setup.Files.CardDetail, setup.Files.CardButtons.Count));
            Assert.Equal((FilesTexts.OplChangesNow.Headline, detail), (cards.EmptyState.Title, cards.EmptyState.Detail));
        }

        // The way to its progress, and to its end: then nothing of it is left on the page.
        var told = detail;
        ((System.ComponentModel.INotifyPropertyChanged)content).PropertyChanged += (_, e) => told = e.PropertyName is null or nameof(games.EmptyDetail) ? Card().Detail : told;
        app.Main.FollowLink(Watch);
        await Ui.Until(() => setup.Files.JobRuns);
        await Ui.Idle();
        Assert.Equal((FilesTexts.OplChangesNow.Headline, followed, followed), (Card().Headline, Card().Detail, told));
        if (page == "PS2 Setup")
        {
            Assert.Equal((followed, followed), (setup.Files.CardDetail, setup.MemoryCards.EmptyState.Detail));
        }

        ps2.StepOplJob(100_000);
        await Ui.Until(() => !setup.Files.JobRuns);
        await QuietAsync(app);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await QuietAsync(app);
        Assert.Equal(page != "Apps", page switch { "Installed Games" => games.IsConnected, "Apps" => apps.ShowsList, _ => setup.HasRead });
        (page switch { "Installed Games" => games.ConnectCommand, "Apps" => apps.RefreshCommand, _ => setup.ConnectCommand }).Execute(null);
        await QuietAsync(app);
        await Ui.Until(() => page switch { "Installed Games" => games.IsConnected, "Apps" => apps.ShowsList, _ => setup.HasRead });
        Assert.False(Card().Primary);
    });

    // ---- What comes first is the amber button ----

    // An older Loadout Bay without room for the new one: Update Loadout Bay, which would only say that again, is the plain button while that news stands.
    [Theory]
    [InlineData("Apps")]
    [InlineData("PS2 Setup")]
    public Task WithoutRoomForTheUpdateTheWayToABiggerPartitionIsAmber(string page) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version), Answer = OnlyBigger(() => null), Confirm = _ => true };
        var (apps, setup, games) = (app.Main.Apps, app.Main.Setup, app.Main.Installed);
        var content = Content(app, page);
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == content);
        await Ui.Idle();
        (page == "Apps" ? apps.RefreshCommand : setup.ConnectCommand).Execute(null);
        await QuietAsync(app);
        Assert.Equal((true, true), page == "Apps" ? (apps.ShowsUpdateButton, apps.UpdateIsPrimary) : (setup.ShowsUpdateButton, setup.UpdateIsPrimary));

        (page == "Apps" ? apps.UpdateBayCommand : setup.UpdateBayCommand).Execute(null);
        await Ui.Until(() => games.Status.Headline == TooFull);
        await Ui.Until(() => !setup.ShowsUpdating);
        await QuietAsync(app);
        Assert.Equal((TooFull, Bigger, true), (Shown(app, page).Headline, Shown(app, page).Link, Shown(app, page).LinkIsNext));
        Assert.Equal((true, false), page == "Apps" ? (apps.ShowsUpdateButton, apps.UpdateIsPrimary) : (setup.ShowsUpdateButton, setup.UpdateIsPrimary));
        Assert.Equal((true, false), (games.Status.LinkIsNext, games.ConnectIsPrimary));
    });

    // ---- An offer isn't a question ----

    // "OPL's old partition can go, if you like" waits for no answer: Change size… works beside it, and so does the way there from a message about room. What a cut
    // change left still comes first.
    [Fact]
    public Task TheOfferToRemoveTheOldPartitionHoldsNothingUp() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await LeaveAsync(ps2, host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var setup = app.Main.Setup;
        await ShowAsync(app, "Installed Games");
        await FilesAsync(app);
        FileCommandItem Size() => setup.Files.MenuOf(Row(app, "+OPL2")).Single(item => item.Command == FileCommand.ChangeOplSize);
        Assert.Equal(("OPL's partition is 1 GB now", false), (setup.Files.BarTitle, Size().IsEnabled));
        setup.Files.BarButtons.Single().Run.Execute(null);
        await QuietAsync(app);

        Assert.Equal(("OPL's old partition can go, if you like", true), (setup.Files.BarTitle, Size().IsEnabled));
        Size().Run.Execute(null);
        await Ui.Until(() => Asked(app).Count > 0);
        await QuietAsync(app);
        Assert.Equal(["Change OPL's partition size?"], Asked(app));
        Assert.Equal("OPL's old partition can go, if you like", setup.Files.BarTitle);
    });

    // A change to a file in the partition OPL uses does hold the size up, and "First answer the message below." means that file's message: so it stands before the
    // offer, which waits for nobody.
    [Fact]
    public Task AFileCutInOplsPartitionIsAnsweredBeforeTheOffer() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        await LeaveAsync(ps2, host);
        using var app = new TestApp(before =>
        {
            Ps2Tests.At(before, host);
            CutIn(before, ps2, "+OPL2");
        });
        var tab = app.Main.Setup.Files;
        await ShowAsync(app, "Installed Games");
        await FilesAsync(app);
        FileCommandItem Size() => tab.MenuOf(Row(app, "+OPL2")).Single(item => item.Command == FileCommand.ChangeOplSize);
        Assert.Equal("OPL's partition is 1 GB now", tab.BarTitle);
        tab.BarButtons.Single().Run.Execute(null);
        await QuietAsync(app);

        Assert.Equal(["Put it back", "Leave it"], tab.BarButtons.Select(button => button.Label));
        Assert.Contains("SLUS_200.62.cfg", tab.BarTitle + tab.BarDetail, StringComparison.Ordinal);
        Assert.False(Size().IsEnabled);
        tab.BarButtons[1].Run.Execute(null);
        await QuietAsync(app);
        Assert.Equal(("OPL's old partition can go, if you like", true), (tab.BarTitle, Size().IsEnabled));
    });

    // ---- The last step, once on a page ----

    // On the Start-up menu tab the line under the menu's name has the button that does it, so the panel doesn't tell of it there too; on the other tabs it does.
    [Fact]
    public Task TheLastStepIsToldOnceWhereItsButtonIs() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var setup = app.Main.Setup;
        await ShowAsync(app, "PS2 Setup");
        await QuietAsync(app);
        Assert.Equal(("OPL uses its new partition; one step is left", FilesTexts.OpenFiles), (setup.ShownStatus.Headline, setup.ShownStatus.Link));

        setup.ShowsMenuTab = true;
        await QuietAsync(app);
        var menu = Assert.IsType<MenuTabViewModel>(setup.MenuTab);
        Assert.Contains(menu.StartsLeft, line => line.Button.EndsWith(" from +OPL2", StringComparison.Ordinal));
        Assert.Same(setup.Status, setup.ShownStatus);

        setup.ShowsOplTab = true;
        Assert.Equal("OPL uses its new partition; one step is left", setup.ShownStatus.Headline);
    });

    // What is said of a partition's row on the Files tab names that tab on the others.
    [Fact]
    public Task AnUnfinishedCopysWayOutNamesTheTabElsewhere() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        await CutMoveAsync(ps2, host, 20);

        // Somebody's file, and no mark of the job: Loadout Bay leaves it as it clears up.
        ps2.PathFiles.Remove("hdd0:+OPL2/" + FakeLoadoutBay.OplMark);
        ps2.PathFiles["hdd0:+OPL2/mine.txt"] = [1];
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        await ShowAsync(app, "Installed Games");
        await QuietAsync(app);
        Assert.Contains("+OPL2, is still there: remove it on the Files tab.", games.ShownStatus.Detail, StringComparison.Ordinal);
        await FilesAsync(app);
        Assert.Contains("+OPL2, is still there: right-click it to remove it.", setup.Files.BarDetail, StringComparison.Ordinal);
    });

    // ---- A disk whose list needs a repair ----

    // Nothing is offered to be put on it before that, once the Files tab has found it.
    [Fact]
    public Task LoadoutBayIsntPutOnADiskWhoseListNeedsARepair() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.ConsoleInfo += "bay=mass0:/loadout-bay.elf\n";
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version) };
        var setup = app.Main.Setup;
        await ShowAsync(app, "PS2 Setup");
        Assert.True(setup.OffersPutBay);

        ps2.PartListStatus = BayWire.StatusIo;
        ps2.PartitionListState = BayPartitionListState.Repairable;
        setup.ShowsFilesTab = true;
        await Ui.Until(() => setup.ShownStatus.Link == FilesTexts.CheckList || setup.Files.ListIsBroken);
        await QuietAsync(app);
        Assert.False(setup.OffersPutBay);

        app.Main.Follow(PageStatus.Error("x", "y") with { Link = FilesTexts.CheckList });
        await Ui.Until(() => setup.ShownStatus.Link == FilesTexts.RepairLink && app.Main.BayTurn.Holder is null);
        Assert.False(setup.OffersPutBay);
        ps2.PartListStatus = 0;
        ps2.PartitionListState = BayPartitionListState.Whole;
        setup.ConnectCommand.Execute(null);
        await QuietAsync(app);
        await Ui.Until(() => setup.OffersPutBay);
    });
}
