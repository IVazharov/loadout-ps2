using System.Text;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Files;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// From a message that something had no room in OPL's partition to a bigger one, and back to the page it stood on, which is as it was left. A Cancel goes
/// back by itself, the result has the link.
/// </summary>
public sealed partial class OplTests
{
    private const string Bigger = "Make OPL's partition bigger…";

    private const string BiggerTitle = "Make OPL's partition bigger?";

    // OPL's partition with 2.7 MB free.
    private static void IsFull(FakeLoadoutBay ps2, long free = 2_831_155)
    {
        ps2.OplFreeBytes = free;
        ps2.ConsoleInfo = System.Text.RegularExpressions.Regex.Replace(ps2.ConsoleInfo, "opl_free=[0-9]+", "opl_free=" + free.ToString(System.Globalization.CultureInfo.InvariantCulture));
        ps2.PlaceSpaces["hdd0:+OPL"] = new(128L << 20, free, 8192, true, 0);
    }

    // Whose Loadout Bay is 0.11.2, started from OPL's partition by the menu: it tells nothing of itself. The one this Loadout brings can do all, and one between
    // them, such as 0.12.0-dev.335, all but a change of OPL's partition.
    private static void IsOld(FakeLoadoutBay ps2, string old = "0.11.2")
    {
        void Knows(string version) => (ps2.KnowsPaths, ps2.KnowsOplMove) = (version != "0.11.2", version != old);
        WithMenu(ps2);
        ps2.PutBay("+OPL", old);
        ps2.StartedBy(BayStart.Launcher, "+OPL");
        ps2.Files[(BayFolder.App, "loadout-bay.elf")] = [1];
        ps2.Started = Knows;
        Knows(old);
        IsFull(ps2, 1000);
    }

    // The question about a bigger partition gets this answer, any other question none.
    private static Func<Question, QuestionAnswer?> OnlyBigger(Func<QuestionAnswer?> answer) => question => question.Title == BiggerTitle ? answer() : null;

    // The page the message stands on, its link followed, until the question got its answer and all that follows it is done.
    private static async Task FollowAsync(TestApp app, PageStatus status)
    {
        Assert.Equal(Bigger, status.Link);
        var asked = Asked(app).Count;
        app.Main.Follow(status);
        await Ui.Until(() => Asked(app).Count > asked);
        await QuietAsync(app);
        Assert.Equal(BiggerTitle, Asked(app)[^1]);
    }

    private static object Page(TestApp app) => app.Main.SelectedPage.Content;

    // Apps, on a partition that gets full: a selected app and all are as they were after a Cancel; and after the change the result leads back.
    [Fact]
    public Task FromAppsAndBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        Ps2Tests.PutApp(ps2, "TOOL", "A tool");
        IsFull(ps2);
        QuestionAnswer? answer = null;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => answer) };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        await ShowAsync(app, "Apps");
        apps.SelectedApp = apps.Apps.Single(row => row.View.App?.Title == "A tool");

        var status = apps.ShownStatus;
        Assert.EndsWith(" · OPL's partition is almost full", status.Detail, StringComparison.Ordinal);
        Assert.Equal((Bigger, string.Empty, 0L), (status.Link, status.SecondLink, status.Opl!.Wanted));

        await FollowAsync(app, status);
        Assert.Same(apps, Page(app));
        Assert.Equal(("A tool", status), (apps.SelectedApp?.View.App?.Title, apps.ShownStatus));
        Assert.Equal((true, "+OPL"), (setup.ShowsFilesTab, setup.Files.ShownPlace?.Row.Partition?.Name));

        answer = new QuestionAnswer(0, string.Empty);
        await FollowAsync(app, status);
        Assert.Same(setup, Page(app));
        Assert.Equal((StatusKind.Ok, "Back to Apps", string.Empty), (setup.ShownStatus.Kind, setup.ShownStatus.Link, setup.ShownStatus.SecondLink));
        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Same(apps, Page(app));
        Assert.Equal("+OPL2", apps.ReadInfo!.OplPartition);

        // There is room now, so nothing more is offered.
        Assert.NotEqual(Bigger, apps.ShownStatus.Link);
    });

    // Where Loadout can't make it bigger, no page offers it, and nothing is said of its room.
    [Theory]
    [InlineData("shared")]
    [InlineData("folder")]
    [InlineData("cut")]
    [InlineData("lost")]
    public Task NoPageOffersWhatCantBeDone(string why) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        switch (why)
        {
            case "shared":
                ps2.ConsoleInfo = ps2.ConsoleInfo.Replace("apa_jail=0", "apa_jail=1", StringComparison.Ordinal);
                break;
            case "folder":
                ps2.ConsoleInfo = ps2.ConsoleInfo.Replace("opl_partition=+OPL\n", "opl_partition=__common\n", StringComparison.Ordinal);
                ps2.KnowsOplMove = false;
                break;
            case "cut":
                await CutMoveAsync(ps2, host, after: 20);
                break;
            default:
                Lose(ps2);
                break;
        }

        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await ShowAsync(app, "Apps");
        Assert.NotEqual(Bigger, app.Main.Apps.ShownStatus.Link);
        Assert.Null(app.Main.Apps.Status.Opl);
        Assert.DoesNotContain("OPL's partition is almost full", app.Main.Apps.Status.Detail, StringComparison.Ordinal);
    });

    // An own picture that found no room: its bytes go along.
    [Fact]
    public Task FromArtworkAndBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => null) };
        OwnPicturePageTests.Cached(app);
        await ShowAsync(app, "Installed Games");
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        await QuietAsync(app);
        ps2.FileWriteStatus = BayWire.StatusNoSpace;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Warn);
        await QuietAsync(app);

        Assert.Equal(("Sent 0 of 4 pictures", "OPL's partition is full, so 4 weren't sent.", Bigger), (page.Status.Headline, page.Status.Detail, page.Status.Link));
        Assert.InRange(page.Status.Opl!.Wanted, 4, 1 << 20);
        var status = page.Status;
        await FollowAsync(app, status);
        Assert.Contains("room for the", app.Questions[^1].Picker!.Show(0).Note, StringComparison.Ordinal);
        Assert.Same(page, Page(app));
        Assert.Equal(status, page.Status);
    });

    // An install that had no room for the game's memory card, and so of its size; the queue stays as it is on the way there and back.
    [Fact]
    public Task FromInstallAndBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        ps2.FileWriteStatus = BayWire.StatusNoSpace;
        using var app = new TestApp(before =>
        {
            Ps2Tests.At(before, host, settings => settings with { InstallPage = new InstallOptions(SendArtwork: false, MemoryCards: true) });
        })
        { Answer = OnlyBigger(() => null), Confirm = _ => true };
        await ShowAsync(app, "Installed Games");
        var install = app.Main.Install;
        app.Main.SelectedPage = app.Main.Pages[1];
        await Ps2Tests.Queue(app, "SLUS_200.05");
        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind is StatusKind.Warn or StatusKind.Error);
        await QuietAsync(app);

        Assert.Equal((StatusKind.Warn, "Installed 1 game, without a memory card", Bigger, string.Empty), (install.Status.Kind, install.Status.Headline, install.Status.Link, install.Status.SecondLink));
        Assert.StartsWith("OPL's partition is full. Make it bigger, ", install.Status.Detail, StringComparison.Ordinal);
        Assert.Equal(8L << 20, install.Status.Opl!.Wanted);
        var (status, queue) = (install.Status, install.Items.ToList());
        await FollowAsync(app, status);
        Assert.Same(install, Page(app));
        Assert.Equal((status, queue.Count), (install.Status, install.Items.Count));
    });

    // Give memory cards…, whose button closes it and leads there; the games stay selected.
    [Fact]
    public Task FromGiveMemoryCardsAndBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        Question? asked = null;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => null), Choose = question => (asked = question) is null ? 0 : null };
        await ShowAsync(app, "Installed Games");
        var games = app.Main.Installed;
        games.SetSelection([.. games.Games]);
        games.GiveCardsCommand.Execute(null);
        await Ui.Until(() => asked is not null);
        await QuietAsync(app);

        Assert.Equal(("Make OPL's partition _bigger…", true), (asked!.OpenButton?.Text, asked.IsWide));
        Assert.Equal((true, false), (asked.Picker!.Show(0).OffersOpen, asked.Picker!.Show(0).CanConfirm));
        var before = Asked(app).Count;
        asked.OpenButton!.Open();
        await Ui.Until(() => Asked(app).Count > before);
        await QuietAsync(app);
        Assert.Equal(BiggerTitle, Asked(app)[^1]);
        Assert.Contains("16 MB that didn't fit", app.Questions[^1].Picker!.Show(0).Note, StringComparison.Ordinal);
        Assert.Same(games, Page(app));
        Assert.True(games.Several.IsShown);
    });

    // A game's changed settings that found no room for their file are still there to save.
    [Fact]
    public Task FromAGamesSettingsAndBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.FileWriteStatus = BayWire.StatusNoSpace;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => null) };
        await ShowAsync(app, "Installed Games");
        var games = app.Main.Installed;
        games.SelectedGame = games.Games[0];
        games.SetSelection([games.Games[0]]);
        await Ui.Until(() => games.CanEditSettings);
        games.CompatibilityModes[2].IsSet = true;
        games.SaveEditCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Kind == StatusKind.Error);
        await QuietAsync(app);
        Assert.Contains("OPL's partition on the PS2 has no room for CFG/", games.Status.Detail, StringComparison.Ordinal);
        await FollowAsync(app, games.Status);
        Assert.Same(games, Page(app));
        Assert.True(games.CompatibilityModes[2].IsSet && games.CanSave);
    });

    // "Loadout Bay wasn't updated": this Loadout's own starts from memory, the PS2's stays, and only once the partition is bigger it is saved there.
    [Fact]
    public Task FromAnUpdateWithoutRoomAndBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2);
        QuestionAnswer? answer = null;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => answer), BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version) };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Kind is not (StatusKind.Busy or StatusKind.Idle));
        await QuietAsync(app);
        var status = games.ShownStatus;
        Assert.Equal((StatusKind.Warn, "Loadout Bay wasn't updated", Bigger, true), (status.Kind, status.Headline, status.Link, status.Opl!.StartsBay));
        Assert.Matches("^OPL's partition is too full: .+ is free, and it needs .+\\. Loadout Bay 0\\.11\\.2 works until then\\.$", status.Detail);
        Assert.Empty(ps2.StartedElfs);

        await FollowAsync(app, status);
        Assert.Same(games, Page(app));
        Assert.Equal((1, null, ProductInfo.Version), (ps2.StartedElfs.Count, ps2.SavedElf, ps2.Version));

        // PS2 Setup, which had no read before, says what runs there now.
        Assert.Equal((StatusKind.Ok, "Loadout Bay " + ProductInfo.Version + " runs on the PS2"), (setup.ShownStatus.Kind, setup.ShownStatus.Headline));

        // Its message is still there, and the one that runs isn't started again.
        answer = new QuestionAnswer(0, string.Empty);
        await FollowAsync(app, status);
        Assert.True(setup.ShownStatus.Kind == StatusKind.Ok, setup.ShownStatus.ToString());
        Assert.Equal(("Back to Installed Games", "+OPL2", ProductInfo.Version), (setup.ShownStatus.Link, setup.Snapshot!.Info.OplPartition, ps2.Version));
        Assert.NotNull(ps2.SavedElf);
        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Same(games, Page(app));
        Assert.True(games.IsConnected, games.ShownStatus.ToString());
    });

    // It never answers: nothing is asked, the PS2 has its own, and the way back stands beside why.
    [Fact]
    public Task ANewLoadoutBayThatNeverAnswersLeavesTheOldOne() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2);
        ps2.ElfRunStatus = BayWire.StatusIo;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes, BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version) };
        var (games, setup) = (app.Main.Installed, app.Main.Setup);
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Kind is not (StatusKind.Busy or StatusKind.Idle));
        await QuietAsync(app);
        app.Main.Follow(games.ShownStatus);
        await Ui.Until(() => setup.ShownStatus.Kind == StatusKind.Warn && !setup.Files.JobRuns);
        await QuietAsync(app);

        Assert.Empty(Asked(app));
        Assert.Equal(("OPL's partition wasn't changed", "Back to Installed Games"), (setup.ShownStatus.Headline, setup.ShownStatus.Link));
        Assert.Equal((null, "0.11.2"), (ps2.SavedElf, ps2.Version));
        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Equal((games, "Loadout Bay wasn't updated"), (Page(app), games.ShownStatus.Headline));
    });

    // PS2 Setup has a change that isn't saved: said, with the way back, and the change stays.
    [Fact]
    public Task AnUnsavedChangeStaysAndTheRefusalLeadsBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        await ShowAsync(app, "PS2 Setup");
        setup.ShowsMenuTab = true;
        var menu = (MenuTabViewModel)setup.MenuTab!;
        menu.SelectedRow = 0;
        menu.RemoveCommand.Execute(null);
        Assert.Equal(1, menu.Changes);
        app.Answer = _ => new QuestionAnswer(0, string.Empty);
        app.Confirm = _ => true;
        await ShowAsync(app, "Apps");
        var asked = Asked(app).Count;
        app.Main.Follow(apps.ShownStatus);
        await Ui.Until(() => setup.ShownStatus.Kind == StatusKind.Warn);
        await QuietAsync(app);
        Assert.Equal(("OPL's partition wasn't changed", "First save or undo your changes in PS2 Setup.", "Back to Apps"), (setup.ShownStatus.Headline, setup.ShownStatus.Detail, setup.ShownStatus.Link));
        Assert.Equal((asked, 1), (Asked(app).Count, menu.Changes));
        app.Main.Follow(setup.ShownStatus);
        await QuietAsync(app);
        Assert.Same(apps, Page(app));
    });

    // Another PS2 connected since: no way back to a list of the one before; and none where it is found only as the question is to come.
    [Fact]
    public Task AnotherPs2TakesTheWayBackAway() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => new QuestionAnswer(0, string.Empty)), AskText = TestApp.AddsIt };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        await ShowAsync(app, "Apps");
        await FollowAsync(app, apps.ShownStatus);
        Assert.Equal("Back to Apps", setup.ShownStatus.Link);

        using var second = Moved(out var other, there: false);
        WithMenu(second);
        IsFull(second);
        app.Main.Settings.Host = other;
        app.Main.SelectedPage = app.Main.Pages[0];
        await Ps2Tests.Connect(app);
        await QuietAsync(app);
        app.Main.SelectedPage = app.Main.Pages[5];
        Assert.DoesNotContain("Back to", setup.ShownStatus.Link + setup.ShownStatus.SecondLink, StringComparison.Ordinal);
    });

    // The page's Connect finds it: its name is asked for, and with Not now its answer is said and nothing of it is shown.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnotherPs2AtTheAddressIsSaidAndNothingIsAsked(bool adds) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes, AskText = adds ? TestApp.AddsIt : _ => null };
        var (apps, setup) = (app.Main.Apps, app.Main.Setup);
        await ShowAsync(app, "Apps");
        var status = apps.ShownStatus;
        ps2.ConsoleInfo = System.Text.RegularExpressions.Regex.Replace(ps2.ConsoleInfo, "console_id=[0-9A-F]+", "console_id=FEDCBA9876543210");
        app.Main.Follow(status);
        await Ui.Until(() => adds ? setup.Snapshot is not null : setup.ShownStatus.Detail == Ps2Texts.NotAdded(host));
        await QuietAsync(app);
        Assert.Empty(Asked(app));
        Assert.Equal(adds ? KeyOf(ps2) : null, setup.Snapshot?.Info.ConsoleKey);
        Assert.Equal(string.Empty, setup.ShownStatus.Link);
    });

    // The Files tab's own, where a copy into OPL's partition has no room: the link, and no way back, as it is there.
    [Fact]
    public Task ACopyOnTheFilesTabWithoutRoom() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        IsFull(ps2);
        var answer = (QuestionAnswer?)null;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => answer) };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.Files);
        await FilesAsync(app);
        await OpenAsync(app, "+OPL");
        var file = Path.Combine(app.Folder, "big.bin");
        File.WriteAllBytes(file, new byte[4 << 20]);
        tab.Drop(new DropInto(tab.ShownPlace!.Row.Place!, string.Empty), [file]);
        await Ui.Until(() => setup.ShownStatus.Kind == StatusKind.Error);
        await QuietAsync(app);
        var status = setup.ShownStatus;
        Assert.Equal((Bigger, string.Empty), (status.Link, status.SecondLink));
        Assert.EndsWith("To make room, delete memory cards no game uses, or apps.", status.Detail, StringComparison.Ordinal);
        Assert.True(status.Opl!.Wanted >= 4 << 20);

        await FollowAsync(app, status);
        Assert.Equal((setup, true), (Page(app), setup.ShowsFilesTab));
        answer = new QuestionAnswer(0, string.Empty);
        await FollowAsync(app, status);
        Assert.Equal((StatusKind.Ok, string.Empty), (setup.ShownStatus.Kind, setup.ShownStatus.Link));
    });

    // After a move by another PC, whose menus stayed: the Start-up menu tab says so, and its button does what is left, the old menu kept.
    [Fact]
    public Task TheStartupMenuTabStartsThemFromTheNewPartition() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        await MoveAsync(ps2, host);
        ps2.StepOplJob(100_000);
        var old = Menu(ps2);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = Yes };
        var setup = app.Main.Setup;
        await ShowAsync(app, "PS2 Setup");
        setup.ShowsMenuTab = true;
        var menu = (MenuTabViewModel)setup.MenuTab!;

        var line = Assert.Single(menu.StartsLeft);
        Assert.Equal(("2 items start programs from +OPL, which OPL no longer uses.", "Start them from +OPL2", true), (line.Text, line.Button, line.IsOn));

        // Off while the menu itself has changes, with why.
        menu.SelectedRow = 0;
        menu.MoveDownCommand.Execute(null);
        Assert.Equal(1, menu.Changes);
        line = Assert.Single(menu.StartsLeft);
        Assert.Equal((false, "First save or undo your changes in PS2 Setup."), (line.IsOn, line.Tip));
        menu.UndoCommand.Execute(null);
        line = Assert.Single(menu.StartsLeft);
        Assert.True(line.IsOn);
        line.Run.Execute(null);
        await Ui.Until(() => setup.ShownStatus.Kind == StatusKind.Ok && menu.StartsLeft.Count == 0);
        await QuietAsync(app);

        Assert.True(setup.ShowsMenuTab);
        Assert.Equal("Free HDBoot's menu starts its programs from +OPL2 now", setup.ShownStatus.Headline);
        Assert.Contains("hdd0:+OPL2:pfs:/APPS/Loadout-Bay", Menu(ps2), StringComparison.Ordinal);
        Assert.Contains(ps2.PathFiles.Values, content => Encoding.Latin1.GetString(content) == old);
        Assert.Empty(Asked(app));
    });

    // Put it back of a card deleted from OPL's partition, which has no room for it any more: the question's button leads there from the tab, and Cancel back to it.
    [Fact]
    public Task FromPutItBackOnMemoryCardsAndBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        ps2.Files[(BayFolder.Vmc, "OLD_0.bin")] = ps2.PathFiles["hdd0:+OPL/VMC/OLD_0.bin"] = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => null), Confirm = _ => true };
        var (setup, tab) = (app.Main.Setup, app.Main.Setup.MemoryCards);
        await ShowAsync(app, "PS2 Setup");
        setup.ShowsCardsTab = true;
        await Ui.Until(() => tab.Rows.OfType<CardItem>().Any(card => card.Kind == CardItemKind.OplOnHdd && card.Read is not null) && setup.IsIdle && app.Main.BayTurn.Holder is null);
        tab.SelectedRow = tab.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.OplOnHdd);
        tab.CardMenu.Single(item => item.Command == CardCommand.DeleteCard).Run.Execute(null);
        await Ui.Until(() => setup.ShownStatus.CardLink?.Kind == CardNewsLinkKind.PutCardBack && setup.IsIdle);
        await QuietAsync(app);

        IsFull(ps2);
        var asked = Asked(app).Count;
        app.Main.Follow(setup.ShownStatus);
        await Ui.Until(() => Asked(app).Count > asked + 1);
        await QuietAsync(app);
        Assert.Equal(BiggerTitle, Asked(app)[^1]);
        var refused = app.Questions[^2];
        Assert.StartsWith("There isn't room for ", refused.Title, StringComparison.Ordinal);
        Assert.Equal((Bigger, "OK"), (AccessLabel.Spoken(refused.ConfirmLabel), refused.CancelLabel));
        Assert.Contains("8 MB that didn't fit", app.Questions[^1].Picker!.Show(0).Note, StringComparison.Ordinal);
        Assert.Equal((setup, true), (Page(app), setup.ShowsCardsTab));

        // The card's news still have its Put it back, for when there is room.
        Assert.Equal(CardNewsLinkKind.PutCardBack, setup.ShownStatus.CardLink?.Kind);
    });

    // An app that would fit without the previous versions kept there: the question's note leads to a partition with room for them too.
    [Fact]
    public Task FromTheQuestionBeforePreviousVersionsGoAndBack() => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        WithMenu(ps2);
        Ps2Tests.PutApp(ps2, "TOOL", "A tool");
        IsFull(ps2, 40_000);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = OnlyBigger(() => null) };
        var apps = app.Main.Apps;
        await ShowAsync(app, "Apps");
        var plan = new AppInstallPlan("NEW", "new.elf", AppPlanKind.Install, BayPathClass.Free, string.Empty, Needed: 9_000_000, Free: 40_000, ["hdd0:+OPL/APPS/TOOL/BOOT.ELF.bak"])
        {
            Path = "hdd0:+OPL/APPS/NEW", KeptForLoadoutBay = 4_000_000,
        };
        var asked = apps.AskToMakeRoom("New app", plan, [], apps.Way(plan));
        Assert.Equal((Bigger + " to keep them.", Bigger, true), (asked.Note, asked.NoteLink?.Text, asked.CancelIsDefault));

        // The app's own bytes: the room for Loadout Bay's next update is in every size anyway.
        Assert.Equal(5_000_000, apps.Way(plan)!.Wanted);
        asked.NoteLink!.Open();
        await Ui.Until(() => Asked(app).Contains(BiggerTitle));
        await QuietAsync(app);
        Assert.Same(apps, Page(app));
        Assert.Equal((string.Empty, null), (apps.AskToMakeRoom("New app", plan, [], null).Note, apps.AskToMakeRoom("New app", plan, [], null).NoteLink));
    });

    // The new one runs, and the save failed for want of room, as another program filled the partition since the look: the link is that of what runs now.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task OneThatRunsButHadNoRoomToBeSaved(bool full) => Ui.Run(async () =>
    {
        using var ps2 = Moved(out var host, there: false);
        IsOld(ps2);
        ps2.OplFreeBytes = 100L << 20;
        ps2.ElfSaveStatus = full ? BayWire.StatusNoSpace : BayWire.StatusIo;
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = _ => true, Answer = OnlyBigger(() => null), BundledBay = FakeLoadoutBay.BayElf(ProductInfo.Version) };
        var games = app.Main.Installed;
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.CanConnect && games.Status.Headline.EndsWith("wasn't saved", StringComparison.Ordinal));
        await QuietAsync(app);
        Assert.Equal((full ? Bigger : string.Empty, false), (games.Status.Link, games.Status.Opl?.StartsBay == true));
    });
}
