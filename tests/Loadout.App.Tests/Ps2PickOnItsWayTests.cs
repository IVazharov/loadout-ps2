using System.Windows.Controls;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// The time between a pick and the moment Loadout leaves the PS2 before, which can be half a minute where that one was switched off as it was read:
/// what changes a PS2 waits until then, so that nothing pressed for the one just picked goes to the one before.
/// </summary>
public sealed class Ps2PickOnItsWayTests
{
    // INSTALL TO and Install on PS2 belong to one another: Bedroom is picked there, and Install pressed at once, while Living room still answers.
    [Theory]
    [InlineData("the automatic backup")]
    [InlineData("a Connect")]
    [InlineData("PS2 Setup")]
    public Task InstallWaitsForThePs2JustPicked(string read) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app => app.SaveStore.SetAnswer(TwoPs2s.LivingKey, read == "the automatic backup"));
        var backups = (AutoBackupSession)Private.Get(two.Main, "_autoBackups")!;
        if (read != "the automatic backup")
        {
            await Ps2Tests.Connect(two.App);
            await two.Quiet();
        }

        await Ps2Tests.Queue(two.App, "SLUS_200.05");
        using var hold = read == "the automatic backup" ? new SeveralPs2sTests.Hold(two.Living, BayWire.CommandPathRead, when: () => backups.IsRunning) : new SeveralPs2sTests.Hold(two.Living);
        if (read == "PS2 Setup")
        {
            two.Main.SelectedPage = two.Main.Pages[5];
        }
        else
        {
            two.Main.Installed.ConnectCommand.Execute(null);
        }

        await Ui.Until(() => hold.IsHeld);
        two.Main.SelectedPage = two.Main.Pages[1];
        await Ui.Idle();
        two.App.Questions.Clear();
        var install = two.Main.Install;
        Assert.True(install.CanInstall);
        two.Main.Target.Selected = two.Main.Target.Choices.Single(choice => choice.OtherPs2 == TwoPs2s.BedroomKey);
        await Ui.Idle();
        Assert.Equal((true, TwoPs2s.LivingKey), (two.Main.IsPicking, two.Main.Ps2s.PickedKey));

        Assert.False(install.CanInstall);
        install.InstallCommand.Execute(null);
        await Ui.Idle();
        Assert.False(install.IsInstalling);

        // The pick isn't lost for it.
        hold.Dispose();
        await two.Quiet();
        Assert.Equal((TwoPs2s.BedroomKey, "Connected to Bedroom"), (two.Main.Ps2s.PickedKey, two.Main.Installed.Status.Headline));
        Assert.Empty(two.App.Questions);
        Assert.True(install.CanInstall);
        install.InstallCommand.Execute(null);
        await Ui.Until(() => install.IsInstalling);
        await Ui.Until(() => !install.IsInstalling);
        await two.Quiet();
        Assert.Equal((0, 1), (two.Living.InstallRequests.Count, two.Bedroom.InstallRequests.Count));
    });

    // The rows a person picks in say it too: GAMES ON's box, or the foot of the rail on a page without one, and Settings' list; and nothing of it stays.
    [Fact]
    public Task APickThatWaitsSaysSoWhereItWasMade() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        two.Main.SelectedPage = two.Main.Pages.Single(page => page.Content == two.Main.Settings);
        using var rail = new PageView(two.Main.Settings, two.Main, framed: true);
        var turn = await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None);
        var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Until(() => two.Main.Ps2s.News is not null);
        await Ui.Idle();
        Assert.Equal(("Living room", "Going to Bedroom…"), (two.Main.Target.Selected.Label, two.Main.Target.Selected.Detail));
        Assert.Equal("Going to Bedroom…", two.Main.Ps2s.Rows[1].Detail);
        Assert.Equal((true, false), (two.Main.Ps2s.Rows[0].IsPicked, two.Main.Ps2s.Rows[1].IsPicked));
        Assert.StartsWith(two.LivingAt, two.Main.Ps2s.Rows[0].Detail, StringComparison.Ordinal);
        Assert.Contains(rail.All<TextBlock>(), text => text is { Text: "Going to Bedroom…", Name: "Ps2News" });
        two.Main.SelectedPage = two.Main.Pages[0];
        Assert.False(two.Main.HasRailNews);
        two.Main.SelectedPage = two.Main.Pages.Single(page => page.Content == two.Main.Settings);
        Assert.True(two.Main.HasRailNews);

        turn.Dispose();
        await pick;
        await two.Quiet();
        Assert.Equal("PS2 at " + two.BedroomAt + " · its hard disk", two.Main.Target.Selected.Detail);
        Assert.DoesNotContain("Going", two.Main.Ps2s.Rows[1].Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(rail.All<TextBlock>(), text => text.Name == "Ps2News");
    });

    // A page that shows nothing of a PS2 says it in its middle and in its status, without a button: "press Connect" is for one that no way goes to. So it
    // does while Loadout connects to that one; after it, what is so then.
    [Theory]
    [InlineData("there")]
    [InlineData("off")]
    [InlineData("stays")]
    public Task EveryEmptyPageSaysWhereLoadoutGoes(string ends) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        AllSay(two, "Living room isn't connected", buttons: true);
        var turn = await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None);
        var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Until(() => two.Main.Ps2s.News is not null);
        await Ui.Idle();
        AllSay(two, "Going to Bedroom…", buttons: false);
        if (ends == "stays")
        {
            two.App.AskText = _ =>
            {
                turn.Dispose();
                Ui.BehindAQuestion(() => !two.Main.IsPicking);
                return null;
            };
            two.Main.Ps2s.Rename(TwoPs2s.BedroomKey);
            await pick;
            await two.Quiet();
            AllSay(two, "Living room isn't connected", buttons: true);
            return;
        }

        if (ends == "off")
        {
            two.TurnOff(two.Bedroom);
            turn.Dispose();
            await pick;
            await two.Quiet();
            AllSay(two, "Bedroom isn't connected", buttons: true);
            return;
        }

        using var hold = new SeveralPs2sTests.Hold(two.Bedroom);
        turn.Dispose();
        await Ui.Until(() => hold.IsHeld);
        await Ui.Idle();
        AllSay(two, "Connecting to Bedroom", buttons: false);
        hold.Dispose();
        await pick;
        await two.Quiet();
        Assert.Equal("Connected to Bedroom", two.Main.Installed.Status.Headline);
        Assert.Null(two.Main.Going);
    });

    // F5 there, which no button's look holds back, says where Loadout goes, never that Installed Games reads; that line goes as Loadout is there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AConnectByTheKeyboardSaysWhereLoadoutGoes(bool connects) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        var (apps, setup) = (two.Main.Apps, two.Main.Setup);
        var turn = await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None);
        var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Until(() => two.Main.Ps2s.News is not null);
        using var hold = new SeveralPs2sTests.Hold(two.Bedroom);
        if (connects)
        {
            turn.Dispose();
            await Ui.Until(() => hold.IsHeld);
        }

        await Ui.Idle();
        Assert.Equal((false, false), (apps.CanConnect, setup.CanConnect));
        apps.RefreshCommand.Execute(null);
        setup.ConnectCommand.Execute(null);
        await Ui.Idle();
        Assert.Equal([Ps2Texts.GoesToAnother.Headline, Ps2Texts.GoesToAnother.Headline], new[] { apps.Status.Headline, setup.Status.Headline });

        turn.Dispose();
        hold.Dispose();
        await pick;
        await two.Quiet();
        Assert.Equal((true, true), (apps.CanConnect, setup.CanConnect));
        Assert.DoesNotContain(Ps2Texts.GoesToAnother.Headline, new[] { apps.Status.Headline, setup.Status.Headline });
    });

    // The one before has a Loadout Bay too old for Apps and PS2 Setup: on the way to another PS2 nothing offers to update it, on any tab; where Loadout stays,
    // both do again.
    [Fact]
    public Task OnTheWayNothingOffersToUpdateTheOneBefore() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        (two.Living.Version, two.Living.KnowsPaths, two.Living.KnowsOplMove) = ("0.11.2", false, false);
        var (apps, setup) = (two.Main.Apps, two.Main.Setup);
        apps.RefreshCommand.Execute(null);
        await Ui.Until(() => apps.IsIdle && apps.NeedsNewerBay && two.Main.BayTurn.Holder is null);
        setup.ConnectCommand.Execute(null);
        await Ui.Until(() => setup.IsIdle && setup.NeedsNewerBay && two.Main.BayTurn.Holder is null);
        var said = (apps.ShownStatus, setup.ShownStatus);
        Assert.Equal((true, true), (apps.ShowsUpdateButton, setup.ShowsUpdateButton));

        var turn = await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None);
        var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Until(() => two.Main.Ps2s.News is not null);
        await Ui.Idle();
        Assert.Equal((false, false), (apps.ShowsUpdateButton, setup.ShowsUpdateButton));
        AllSay(two, "Going to Bedroom…", buttons: false);

        two.App.AskText = _ =>
        {
            turn.Dispose();
            Ui.BehindAQuestion(() => !two.Main.IsPicking);
            return null;
        };
        two.Main.Ps2s.Rename(TwoPs2s.BedroomKey);
        await pick;
        await two.Quiet();
        Assert.Equal((true, true, said), (apps.ShowsUpdateButton, setup.ShowsUpdateButton, (apps.ShownStatus, setup.ShownStatus)));
        Assert.Equal(("Update Loadout Bay to manage apps", CardEmptyKind.TooOld), (apps.EmptyHeadline, setup.MemoryCards.EmptyState.Kind));
    });

    // The pages take long to clear, and the moment after which "Going to Bedroom…" is said runs out just then: it isn't said of a way that is over.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task GoingToIsNeverSaidOnceLoadoutIsThere(bool isOff) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        var slow = false;
        two.Main.Installed.PropertyChanged += (_, e) =>
        {
            if (!slow && two.Main.Installed.Games.Count == 0 && e.PropertyName == nameof(InstalledGamesViewModel.HasGames))
            {
                slow = true;
                Thread.Sleep(700);
            }
        };
        if (isOff)
        {
            two.TurnOff(two.Bedroom);
        }

        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await two.Quiet();
        await Task.Delay(700);
        await two.Quiet();
        Assert.Equal((true, null, null), (slow, two.Main.Going, two.Main.Ps2s.News));
        Assert.Equal(isOff, two.Main.Installed.ShowsConnectButtons && two.Main.Installed.Games.Count == 0);
    });

    // Installed Games, Artwork, Apps and PS2 Setup's four tabs, as the window shows them.
    private static void AllSay(TwoPs2s two, string headline, bool buttons)
    {
        foreach (var (content, tab) in new (object, int?)[] { (two.Main.Installed, null), (two.Main.Artwork, null), (two.Main.Apps, null), (two.Main.Setup, 0), (two.Main.Setup, 1), (two.Main.Setup, 2), (two.Main.Setup, 3) })
        {
            two.Main.Setup.Tab = tab ?? two.Main.Setup.Tab;
            if (tab == 2)
            {
                var row = two.Main.Setup.MemoryCards.Rows.OfType<CardItem>().First(row => row.Kind == CardItemKind.ThePs2);
                two.Main.Setup.MemoryCards.SelectedRow = row;
                Assert.True(row.Detail == headline == !buttons, "The PS2 | " + row.Detail);
            }

            using var view = new PageView(content, two.Main);
            var (at, texts) = (content.GetType().Name + " " + tab + ": ", view.Texts);
            var says = content is ArtworkViewModel && buttons ? "Connect to see your games" : headline;
            Assert.True(texts.Contains(says), at + string.Join(" | ", texts));
            Assert.True(buttons || !texts.Any(text => text.Contains("then press Connect", StringComparison.Ordinal) || text.Contains("isn't connected", StringComparison.Ordinal) || text.Contains("Connect on Installed", StringComparison.Ordinal) || text.Contains("Update Loadout Bay", StringComparison.Ordinal)), at + string.Join(" | ", texts));

            // In the middle; and on the way the one at the top right, the page's own, is off too.
            var top = content switch { AppsViewModel apps => apps.ConnectTip, SetupViewModel setup => setup.ConnectTip, _ => null };
            var on = view.All<Button>().Where(button => button.IsEnabled && (System.Windows.Automation.AutomationProperties.GetName(button) == BaySearch.Button || button.Content is "Connect" or "_Connect")).ToList();
            Assert.True(content is ArtworkViewModel || (buttons ? on.Any(button => top is null || button.ToolTip as string != top) : on.Count == 0), at + on.Count + " buttons");

            // None is amber either, the one at the top right included; and the panel above doesn't say the same once more, but while it has the Connect's progress.
            var (amber, panel, busy) = content switch
            {
                InstalledGamesViewModel games => (games.ConnectIsPrimary, games.ShowsStatus, games.Status.Kind == StatusKind.Busy),
                AppsViewModel apps => (apps.ConnectIsPrimary, apps.ShowsStatus, false),
                SetupViewModel setup => (setup.ConnectIsPrimary, setup.ShowsStatus, false),
                _ => (false, false, false),
            };
            Assert.True(buttons || !amber, at + "amber");
            Assert.True(panel == busy, at + "the panel, " + panel);
        }
    }

    // A question that opens on the way ends it, also in the last wait, for Loadout Bay's turn: behind the window nothing goes, and one line says so.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AQuestionEndsIt(bool inTheLastWait) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        using var hold = new SeveralPs2sTests.Hold(two.Living);
        var turn = inTheLastWait ? await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None) : null;
        if (!inTheLastWait)
        {
            two.Main.Apps.RefreshCommand.Execute(null);
            await Ui.Until(() => hold.IsHeld);
        }

        var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Idle();
        Assert.True(two.Main.IsPicking);
        two.App.Questions.Clear();
        two.App.AskText = _ =>
        {
            hold.Dispose();
            turn?.Dispose();
            Ui.BehindAQuestion(() => !two.Main.IsPicking);
            return null;
        };
        two.Main.Ps2s.Rename(TwoPs2s.BedroomKey);
        await pick;
        await two.Quiet();

        Assert.Equal("Rename Bedroom", Assert.Single(two.App.Questions).Title);
        Assert.Equal((TwoPs2s.LivingKey, two.LivingAt), (two.Main.Ps2s.PickedKey, two.Main.Settings.Host));
        Assert.Equal(["Living one", "Living two"], two.Main.Installed.Games.Select(game => game.Title));
        Assert.Empty(two.Bedroom.Commands);
        Assert.Equal("Still on Living room. To change, pick the other PS2 again.", two.Main.Ps2s.News);
        Assert.Equal(two.Main.Ps2s.News, two.Main.Target.Selected.Detail);
        Assert.Contains("Loadout stayed with Living room, as a question came first.", two.App.Log.Recent);

        // Once on the page: GAMES ON has it, so the foot of the rail doesn't.
        Assert.False(two.Main.HasRailNews);

        // Until the next pick, or another page is opened.
        two.Main.SelectedPage = two.Main.Pages[1];
        Assert.Null(two.Main.Ps2s.News);
        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        Assert.Equal("Connected to Bedroom", two.Main.Installed.Status.Headline);
    });

    // Bedroom, and Living room again before it was left: the last pick counts, and nothing is asked of Bedroom.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task BackBeforeItWasLeft(bool whileItReads) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        using var hold = new SeveralPs2sTests.Hold(two.Living);
        var turn = whileItReads ? null : await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None);
        if (whileItReads)
        {
            two.Main.Installed.ConnectCommand.Execute(null);
            await Ui.Until(() => hold.IsHeld);
        }

        var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Idle();
        _ = two.Main.PickPs2Async(TwoPs2s.LivingKey);
        await Ui.Idle();
        hold.Dispose();
        turn?.Dispose();
        await pick;
        await two.Quiet();

        Assert.Equal((TwoPs2s.LivingKey, "Connected to Living room"), (two.Main.Ps2s.PickedKey, two.Main.Installed.Status.Headline));
        Assert.Equal(["Living one", "Living two"], two.Main.Installed.Games.Select(game => game.Title));
        Assert.Empty(two.Bedroom.Commands);
        Assert.Null(two.Main.Ps2s.News);
        Assert.True(two.Main.Installed.CanConnect);

        // Nor was a page of Living room's cleared for it.
        Assert.Equal(TwoPs2s.LivingKey, two.Main.Setup.Snapshot?.Info.ConsoleKey);
    });

    // What is typed on PS2 Setup in the last wait is asked about as what was typed before, and Save there waits like every job.
    [Fact]
    public Task WhatIsTypedOnTheWayIsAskedAboutToo() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        two.Main.SelectedPage = two.Main.Pages[5];
        two.Main.Setup.Tab = 0;
        await two.Quiet();
        two.App.Questions.Clear();
        two.App.Confirm = _ => true;
        two.App.Answer = question => question.Title.StartsWith("Your changes", StringComparison.Ordinal) ? null : new QuestionAnswer(0, string.Empty);
        var opl = (OplTabViewModel)two.Main.Setup.OplTab!;
        var before = TwoPs2s.Everything(two.Living);
        Task pick;
        using (await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None))
        {
            pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
            await Ui.Idle();
            opl.RememberLast = !opl.RememberLast;
            opl.SaveCommand.Execute(null);
            await Ui.Idle();
            Assert.Empty(two.App.Questions);
            Assert.Equal((StatusKind.Warn, "Loadout is going to another PS2"), (two.Main.Setup.Status.Kind, two.Main.Setup.Status.Headline));
        }

        await pick;
        await two.Quiet();
        Assert.Equal("Your changes are for Living room and aren't saved", Assert.Single(two.App.Questions).Title);
        Assert.Equal((TwoPs2s.LivingKey, 1), (two.Main.Ps2s.PickedKey, opl.Changes));
        Assert.Equal(before, TwoPs2s.Everything(two.Living));
        Assert.NotEqual("Loadout is going to another PS2", two.Main.Setup.Status.Headline);
    });

    // A disc to be installed as it is copied: the copy begins once Loadout is on the PS2 picked, and the game goes there.
    [Fact]
    public Task ADiscForThePs2JustPickedWaitsForIt() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        two.Main.SelectedPage = two.Main.Pages[2];
        two.Main.Backup.AlsoInstall = true;
        await BackupTests.PutIn(two.App, "SLUS_200.05");
        Task pick;
        using (await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None))
        {
            pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
            await Ui.Idle();
            two.Main.Backup.BackUpCommand.Execute(null);
            await Ui.Idle();
            Assert.False(two.Main.Backup.IsWorking);
        }

        await pick;

        // Twice where so small a disc is copied before its install has opened the copy: that one ends, and the finished copy is installed.
        await Ui.Until(() => two.Bedroom.InstallRequests.Count > 0);
        await BackupTests.Ended(two.App);
        await two.Quiet();
        Assert.Equal(StatusKind.Ok, two.Main.Install.Status.Kind);
        Assert.Empty(two.Living.InstallRequests);
    });

    // The tick given as another disc is copied already is for the PS2 just picked, too.
    [Fact]
    public Task ATickOnTheWayIsForThePs2JustPicked() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        two.Main.SelectedPage = two.Main.Pages[2];
        using var copy = BackupTests.Hold(two.App);
        await BackupTests.PutIn(two.App, "SLUS_200.05");
        two.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => copy.IsHeld);
        Task pick;
        using (await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None))
        {
            pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
            await Ui.Idle();
            two.Main.Backup.AlsoInstall = true;
            await Ui.Idle();
        }

        await pick;
        Assert.Equal(TwoPs2s.BedroomKey, two.Main.Ps2s.PickedKey);
        copy.LetGo();
        await Ui.Until(() => two.Bedroom.InstallRequests.Count == 1);
        await BackupTests.Ended(two.App);
        await two.Quiet();
        Assert.Empty(two.Living.InstallRequests);
    });
}
