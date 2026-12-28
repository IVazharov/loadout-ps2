using System.Text;
using System.Windows.Controls;
using Loadout.Bay;
using Loadout.Persistence;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>
/// Several PS2s: Loadout goes to no other PS2 than the one picked without a yes, and every page of the one before is cleared before anything of the
/// next one shows. <see cref="TwoPs2s"/> looks at every page as each test goes on.
/// </summary>
public sealed class SeveralPs2sTests
{
    // --- Picking another ---

    [Fact]
    public Task APickClearsEveryPageThenConnects() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        var main = two.Main;
        Assert.Equal(["Apps", "Artwork", "Files", "Installed Games", "Memory cards", "PS2 Setup"], two.Shown().Where(shown => shown.Of == "Living").Select(shown => shown.Page).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal("Connected to Living room", main.Installed.Status.Headline);
        var (before, questions) = (two.Living.Commands.Count, two.App.Questions.Count);

        // Before the other one has answered a word, nothing of the first is left on any page.
        using var hold = new Hold(two.Bedroom, BayWire.CommandHello);
        var pick = main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Until(() => hold.IsHeld);
        Assert.Empty(two.Shown());
        Assert.Empty(main.Installed.Games);
        Assert.Empty(main.Apps.Apps);
        Assert.Null(main.Setup.Snapshot);
        Assert.Empty(main.Artwork.Games);
        Assert.Equal((StatusKind.Busy, "Connecting to Bedroom"), (main.Installed.Status.Kind, main.Installed.Status.Headline));
        foreach (var status in new[] { main.Apps.Status, main.Setup.Status })
        {
            Assert.Equal((StatusKind.Idle, "Connecting to Bedroom", "This page shows that one once Loadout is there."), (status.Kind, status.Headline, status.Detail));
        }

        Assert.Equal("Connecting to Bedroom", main.Apps.EmptyHeadline);
        Assert.Equal("Connecting to Bedroom", main.Setup.EmptyHeadline);
        Assert.Equal("Connecting to Bedroom", main.Setup.Files.CardTitle);

        // Once on each page: its card says it, so the panel above doesn't stand there.
        Assert.Equal((true, false, false), (main.Installed.ShowsStatus, main.Apps.ShowsStatus, main.Setup.ShowsStatus));
        Assert.Equal(two.BedroomAt, main.Settings.Host);
        hold.Dispose();
        await pick;

        Assert.Equal((StatusKind.Ok, "Connected to Bedroom"), (main.Installed.Status.Kind, main.Installed.Status.Headline));
        Assert.Equal(["Bedroom one", "Bedroom two"], main.Installed.Games.Select(game => game.Title));
        await two.Quiet();

        // Nothing was asked, and the first PS2 heard nothing more. Opened, each page is the second one's.
        Assert.Equal(questions, two.App.Questions.Count);
        Assert.Equal(before, two.Living.Commands.Count);
        await two.OpenEveryPage();
        Assert.Equal(["Apps", "Artwork", "Files", "Installed Games", "Memory cards", "PS2 Setup"], two.Shown().Where(shown => shown.Of == "Bedroom").Select(shown => shown.Page).Distinct().Order(StringComparer.Ordinal));
        Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Living");

        // Kept for the next start.
        var kept = two.App.SettingsStore.Load();
        Assert.Equal((two.BedroomAt, TwoPs2s.BedroomKey), (kept.Ps2Host, kept.Ps2Key));
    });

    // Apps or PS2 Setup is the page shown: it reads by itself once the other PS2 is connected.
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public Task ThePageShownReadsTheOneItWentTo(int page) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        two.Main.SelectedPage = two.Main.Pages[page];

        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await two.Quiet();

        Assert.Equal(TwoPs2s.BedroomKey, page == 4 ? two.Main.Apps.ListedOn?.ConsoleKey : two.Main.Setup.Snapshot?.Info.ConsoleKey);
        Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Living");
    });

    [Fact]
    public Task OneThatIsOffSaysSoAndTheOldListDoesNotComeBack() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        two.TurnOff(two.Bedroom);

        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await two.Quiet();

        var installed = two.Main.Installed;
        Assert.Equal((StatusKind.Idle, "Bedroom isn't connected", "Start Loadout Bay on it, then press Connect."), (installed.Status.Kind, installed.Status.Headline, installed.Status.Detail));
        Assert.Equal(("Bedroom isn't connected", "Start Loadout Bay on it, then press Connect."), (installed.EmptyHeadline, installed.EmptyDetail));
        Assert.Empty(two.Shown());
        Assert.False(installed.ShowsStatus);
        foreach (var page in two.Main.Pages.Where(page => page.Content == installed || page.Content == two.Main.Apps || page.Content == two.Main.Setup).ToList())
        {
            using var view = new PageView(page.Content, two.Main);
            var there = view.All<TextBlock>().Count(text => text.Text == "Bedroom isn't connected");
            Assert.True(there == 1, page.Title + " says it " + there + " times");
        }

        // Connect pressed is a person's own: that one says what went wrong.
        installed.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Equal((StatusKind.Error, "Couldn't reach Bedroom"), (installed.Status.Kind, installed.Status.Headline));
        Assert.Empty(two.Shown());

        await two.Main.PickPs2Async(TwoPs2s.LivingKey);
        Assert.Equal("Connected to Living room", installed.Status.Headline);
        Assert.Equal("Living one", installed.Games[0].Title);
    });

    [Fact]
    public Task OneThenTheOtherAtOnceTheLastPickCounts() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        using var hold = new Hold(two.Bedroom, BayWire.CommandListGames);
        var first = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Until(() => hold.IsHeld);

        var last = two.Main.PickPs2Async(TwoPs2s.LivingKey);
        await Ui.Until(() => two.Main.Installed.IsConnected);
        hold.Dispose();
        await Task.WhenAll(first, last);
        await two.Quiet();

        Assert.Equal(TwoPs2s.LivingKey, two.Main.Ps2s.PickedKey);
        Assert.Equal("Connected to Living room", two.Main.Installed.Status.Headline);
        Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Bedroom");
    });

    [Fact]
    public Task TheOnePickedAlreadyIsPickedForNothing() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        var before = two.Living.Commands.Count;

        await two.Main.PickPs2Async(TwoPs2s.LivingKey);
        await two.Main.PickPs2Async("nobody");

        Assert.Equal(before, two.Living.Commands.Count);
        Assert.NotEmpty(two.Main.Installed.Games);
    });

    // --- What a Connect does with the PS2 that answers ---

    // The one gain with one PS2 too: its address changed, and it is found by itself.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task ThePickedOneIsFoundAtItsNewAddressWithoutAQuestion(bool several, bool anotherHasItsAddress) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: several);
        if (!several)
        {
            await Ps2Tests.Connect(two.App);
            await two.Quiet();
        }

        // The router gave Living room Bedroom's address, and Bedroom Living room's, or none.
        if (anotherHasItsAddress)
        {
            two.Swap();
        }
        else
        {
            two.MoveTheOther(two.Bedroom);
            two.TurnOff(two.Living);
        }

        using var network = anotherHasItsAddress ? TwoPs2s.Network(two.LivingAt, two.BedroomAt) : TwoPs2s.Network(two.BedroomAt);
        var asked = two.App.Questions.Count;
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();

        Assert.Equal(asked, two.App.Questions.Count);
        Assert.True(two.Main.Installed.IsConnected, two.Main.Installed.Status.Headline);
        Assert.Equal((two.BedroomAt, TwoPs2s.LivingKey), (two.Main.Settings.Host, two.Main.Ps2s.PickedKey));
        Assert.Equal(several ? "Connected to Living room" : "Connected to the PS2", two.Main.Installed.Status.Headline);
        Assert.Equal(two.BedroomAt, two.App.SaveStore.Ps2s().Single(ps2 => ps2.Key == TwoPs2s.LivingKey).Host);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task AnotherKnownOneIsOnlyGoneToWithAYes(bool atItsAddress, bool yes) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        if (atItsAddress)
        {
            two.MoveTheOther(two.Living);
        }
        else
        {
            two.TurnOff(two.Living);
        }

        using var network = atItsAddress ? TwoPs2s.Network(two.LivingAt) : TwoPs2s.Network(two.BedroomAt);
        two.App.Confirm = _ => yes;
        two.App.Questions.Clear();
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();

        var question = Assert.Single(two.App.Questions);
        Assert.Equal("Bedroom answers, not Living room", question.Title);
        Assert.Equal("Living room isn't on your network. Is it on, with Loadout Bay running?", question.Body);
        Assert.Equal(("_Use Bedroom", "_Cancel", true), (question.ConfirmLabel, question.CancelLabel, question.CancelIsDefault));
        var installed = two.Main.Installed;
        if (yes)
        {
            Assert.Equal(TwoPs2s.BedroomKey, two.Main.Ps2s.PickedKey);
            Assert.Equal("Connected to Bedroom", installed.Status.Headline);
            Assert.Equal(atItsAddress ? two.LivingAt : two.BedroomAt, two.Main.Settings.Host);
            return;
        }

        // Nothing of Bedroom shows, and Living room is still the one picked, at its address.
        Assert.Equal((two.LivingAt, TwoPs2s.LivingKey), (two.Main.Settings.Host, two.Main.Ps2s.PickedKey));
        Assert.Equal((StatusKind.Idle, "Not connected", "Living room isn't on your network. Is it on, with Loadout Bay running?"), (installed.Status.Kind, installed.Status.Headline, installed.Status.Detail));
        Assert.False(installed.IsConnected);
        Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Bedroom");
    });

    // One Loadout hasn't met answers in place of the one picked: Not now is the default, and nothing of it is shown.
    [Theory]
    [InlineData(null)]
    [InlineData("Attic")]
    public Task OneNotMetInPlaceOfThePickedOneAsksForItsName(string? name) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: false);
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        two.TurnOff(two.Living);
        using var network = TwoPs2s.Network(two.BedroomAt);
        two.App.Questions.Clear();
        two.App.AskText = _ => name;
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();

        var question = Assert.Single(two.App.Questions, asked => asked.Text is not null);
        Assert.Same(two.App.Questions[0], question);
        Assert.Equal(("This is another PS2", "Loadout hasn't met the PS2 at " + two.BedroomAt + ". Give it a name to keep both.", true), (question.Title, question.Body, question.CancelIsDefault));
        Assert.Equal("PS2 2", question.Text!.Initial);
        Assert.Equal("The other one is PS2 1. You can rename both in Settings.", question.Text.Check!("PS2 2").Note);
        if (name is null)
        {
            Assert.Equal((two.LivingAt, TwoPs2s.LivingKey), (two.Main.Settings.Host, two.Main.Ps2s.PickedKey));
            Assert.Equal((StatusKind.Idle, "Not connected", "The PS2 at " + two.BedroomAt + " wasn't added."), (two.Main.Installed.Status.Kind, two.Main.Installed.Status.Headline, two.Main.Installed.Status.Detail));
            Assert.Single(two.Main.Ps2s.Listed);
            return;
        }

        Assert.Equal(["PS2 1", "Attic"], two.Main.Ps2s.Listed.Select(ps2 => ps2.Name));
        Assert.Equal("Connected to Attic", two.Main.Installed.Status.Headline);
        Assert.Equal("Bedroom one", two.Main.Installed.Games[0].Title);
    });

    // Its address typed, or taken from Find the PS2: what the person typed is what they meant.
    [Theory]
    [InlineData(null)]
    [InlineData("Bedroom")]
    public Task TheSecondOneIsAddedByConnectingToIt(string? name) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: false);
        await two.OpenEveryPage();
        Assert.Equal("Connected to the PS2", two.Main.Installed.Status.Headline);
        two.App.Questions.Clear();
        two.App.AskText = _ => name;

        two.Main.Settings.Host = two.BedroomAt;
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();

        var question = Assert.Single(two.App.Questions, asked => asked.Text is not null);
        Assert.False(question.CancelIsDefault);
        if (name is null)
        {
            // The PS2 and address from before are back, with the list.
            Assert.Equal((two.LivingAt, TwoPs2s.LivingKey), (two.Main.Settings.Host, two.Main.Ps2s.PickedKey));
            Assert.Equal("Living one", two.Main.Installed.Games[0].Title);
            Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Bedroom");
            Assert.Null(two.Main.Ps2s.Name);
            TwoPs2s.NothingChangedOn(two.Bedroom, 0);
            return;
        }

        Assert.Equal("Connected to Bedroom", two.Main.Installed.Status.Headline);
        Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Living");

        // Back to the first, by its address typed: it is known, so nothing is asked.
        two.App.Questions.Clear();
        two.Main.Settings.Host = two.LivingAt;
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Empty(two.App.Questions);
        Assert.Equal("Connected to PS2 1", two.Main.Installed.Status.Headline);
        Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Bedroom");
    });

    // The Apps page's own Connect and PS2 Setup's: they ask and clear as Installed Games' does, and show nothing of the other one before.
    [Theory]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(5, true)]
    public Task ConnectOnAppsAndPs2SetupGoesByTheSameRule(int page, bool yes) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        two.Main.SelectedPage = two.Main.Pages[page];
        two.MoveTheOther(two.Living);
        two.App.Confirm = question => yes && question.Title == "Bedroom answers, not Living room";
        two.App.Questions.Clear();

        (page == 4 ? two.Main.Apps.RefreshCommand : two.Main.Setup.ConnectCommand).Execute(null);
        await two.Quiet();

        Assert.Single(two.App.Questions, question => question.Title == "Bedroom answers, not Living room");
        var status = page == 4 ? two.Main.Apps.Status : two.Main.Setup.Status;
        var shows = page == 4 ? two.Main.Apps.ListedOn?.ConsoleKey : two.Main.Setup.Snapshot?.Info.ConsoleKey;
        Assert.Equal(yes ? TwoPs2s.BedroomKey : TwoPs2s.LivingKey, shows);
        if (yes && page == 4)
        {
            Assert.Equal((StatusKind.Ok, "Connected to Bedroom"), (status.Kind, status.Headline));
        }

        if (!yes)
        {
            Assert.Equal((StatusKind.Idle, "Not connected"), (status.Kind, status.Headline));
            Assert.Equal(TwoPs2s.LivingKey, two.Main.Ps2s.PickedKey);
            Assert.Equal(two.LivingAt, two.Main.Settings.Host);
        }
    });

    // Find the PS2, beside Connect on every cleared page, is no way round it: with Living room off, Bedroom, or one of several, only comes by a yes.
    [Theory]
    [InlineData(0, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(0, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(0, false, true)]
    [InlineData(5, true, true)]
    public Task FindThePs2GoesByTheSameRule(int page, bool yes, bool twoFound = false) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.TurnOff(two.Living);
        two.Main.SelectedPage = two.Main.Pages[page];
        using var network = twoFound ? TwoPs2s.Network(two.BedroomAt, "127.9.9.9") : TwoPs2s.Network(two.BedroomAt);
        two.App.Confirm = _ => yes;
        two.App.Choose = _ => yes ? 0 : null;
        (page switch { 0 => two.Main.Installed.FindBayCommand, 4 => two.Main.Apps.FindBayCommand, _ => two.Main.Setup.FindBayCommand }).Execute(null);
        await two.Quiet();

        var question = Assert.Single(two.App.Questions);
        Assert.Equal((twoFound ? "Other PS2s answer, not Living room" : "Bedroom answers, not Living room", true), (question.Title, question.CancelIsDefault));
        Assert.True(!twoFound || question.Items![0] == "Bedroom · " + two.BedroomAt);
        Assert.Equal((yes ? TwoPs2s.BedroomKey : TwoPs2s.LivingKey, yes ? two.BedroomAt : two.LivingAt), (two.Main.Ps2s.PickedKey, two.Main.Settings.Host));
        var (status, shows) = page switch
        {
            0 => (two.Main.Installed.Status, two.Main.Installed.Listed),
            4 => (two.Main.Apps.Status, two.Main.Apps.ListedOn),
            _ => (two.Main.Setup.Status, two.Main.Setup.MadeFor),
        };
        Assert.Equal(yes ? TwoPs2s.BedroomKey : null, shows?.ConsoleKey);
        if (!yes)
        {
            Assert.Equal((StatusKind.Idle, "Not connected", "Living room isn't on your network. Is it on, with Loadout Bay running?"), (status.Kind, status.Headline, status.Detail));
        }
    });

    // The one picked, found at the address it has by now, is what was looked for.
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(5)]
    public Task FindThePs2FindsThePickedOneWithoutAQuestion(int page) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.Swap();
        two.TurnOff(two.Living);
        two.Main.SelectedPage = two.Main.Pages[page];
        using var network = TwoPs2s.Network(two.BedroomAt);
        (page switch { 0 => two.Main.Installed.FindBayCommand, 4 => two.Main.Apps.FindBayCommand, _ => two.Main.Setup.FindBayCommand }).Execute(null);
        await two.Quiet();

        Assert.Empty(two.App.Questions);
        Assert.Equal((TwoPs2s.LivingKey, two.BedroomAt, "Connected to Living room"), (two.Main.Ps2s.PickedKey, two.Main.Settings.Host, two.Main.Installed.Status.Headline));
        Assert.Equal(TwoPs2s.LivingKey, (page switch { 0 => two.Main.Installed.Listed, 4 => two.Main.Apps.ListedOn, _ => two.Main.Setup.MadeFor })?.ConsoleKey);
    });

    // One page alone shows Living room, as the one Loadout connected to there: it is cleared as well before anything of Bedroom comes.
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public Task APageThatAloneShowsTheOtherOneIsClearedToo(int page) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.Main.SelectedPage = two.Main.Pages[page];
        (page == 4 ? two.Main.Apps.RefreshCommand : two.Main.Setup.ConnectCommand).Execute(null);
        await two.Quiet();
        two.Main.SelectedPage = two.Main.Pages[0];
        Assert.Contains(two.Shown(), shown => shown.Of == "Living");
        Assert.DoesNotContain(two.Shown(), shown => shown.Page == "Installed Games");

        two.Main.Settings.Host = two.BedroomAt;
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Equal("Connected to Bedroom", two.Main.Installed.Status.Headline);
        Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Living");
    });

    // Bedroom's address typed and a Connect on Apps, while Installed Games still says that Living room isn't connected.
    [Fact]
    public Task AfterAConnectElsewhereNoPageKeepsTheOldName() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        Assert.Equal("Living room isn't connected", two.Main.Installed.Status.Headline);
        two.Main.SelectedPage = two.Main.Pages[4];
        two.Main.Settings.Host = two.BedroomAt;
        two.Main.Apps.RefreshCommand.Execute(null);
        await two.Quiet();

        Assert.Equal("Connected to Bedroom", two.Main.Apps.Status.Headline);
        Assert.Equal(("Bedroom isn't connected", "Bedroom isn't connected"), (two.Main.Installed.Status.Headline, two.Main.Setup.Status.Headline));
    });

    // An address typed while the Connect to another still read stays.
    [Fact]
    public Task AnAddressTypedDuringAConnectStays() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        using var hold = new Hold(two.Living);
        two.Main.Installed.ConnectCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld);
        two.Main.Settings.Host = "127.0.9.9";
        hold.Dispose();
        await two.Quiet();
        Assert.Equal(("127.0.9.9", null), (two.Main.Settings.Host, two.Main.Ps2s.PickedKey));
    });

    // A Connect still read as a question of another job was opened: what it meets waits for a Connect after the answer, behind it nothing is asked.
    [Fact]
    public Task BehindAQuestionAnotherPs2IsOnlySaid() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        two.MoveTheOther(two.Living);
        var games = two.Main.Installed;
        games.SetSelection([games.Games[0]]);
        two.App.Questions.Clear();
        two.App.Confirm = question =>
        {
            games.ConnectCommand.Execute(null);
            Ui.BehindAQuestion(() => !games.IsConnected && !games.IsConnectRunning && games.CanConnect && two.Main.BayTurn.Holder is null);
            return true;
        };
        var from = two.Living.Commands.Count;
        games.RemoveCommand.Execute(null);
        await two.Quiet();

        Assert.Single(two.App.Questions);
        Assert.Equal(TwoPs2s.LivingKey, two.Main.Ps2s.PickedKey);
        Assert.DoesNotContain(two.Shown(), shown => shown.Of == "Bedroom");
        TwoPs2s.NothingChangedOn(two.Living, from);
    });

    // Between the last read stopped and the pages cleared Loadout waits for its turn of Loadout Bay: a page opened meanwhile begins no read of the
    // PS2 it is about to leave, which would come after it.
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(5)]
    public Task APageOpenedOnTheWayReadsOnlyTheNextOne(int page) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        if (page == 1)
        {
            // The games are due to be read again as Install shows, after a change the Files tab made to the hard disk.
            two.Main.SelectedPage = two.Main.Pages[6];
            Private.Call(two.Main, "DiskChanged", ListedPs2.WithoutOpl(two.LivingAt, TwoPs2s.LivingKey));
            await two.Quiet();
        }

        var from = two.Living.Commands.Count;
        Task pick;
        string? late = null;
        using (await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None))
        {
            pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
            await Ui.Idle();
            two.Main.SelectedPage = two.Main.Pages[page];
            await Ui.Idle();

            // While something still has Loadout Bay nothing is cleared, and what it told the window last comes before that too.
            Assert.Equal(TwoPs2s.LivingKey, two.Main.Ps2s.PickedKey);
            Assert.NotEmpty(two.Main.Installed.Games);
            _ = System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() => late = two.Main.Ps2s.PickedKey, System.Windows.Threading.DispatcherPriority.Background);
        }

        await pick;
        await two.Quiet();
        Assert.Equal(TwoPs2s.LivingKey, late);
        Assert.Equal(from, two.Living.Commands.Count);
        Assert.Empty(two.App.Questions);
        Assert.Equal("Connected to Bedroom", two.Main.Installed.Status.Headline);
    });

    // PS2 Setup on screen reads as the Apps page is done: not where a pick stopped that page's read.
    [Fact]
    public Task AReadAPickStoppedBeginsNoOtherOfThatPs2() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        using var hold = new Hold(two.Living, BayWire.CommandHello);
        two.Main.SelectedPage = two.Main.Pages[4];
        await Ui.Until(() => hold.IsHeld);
        two.Main.SelectedPage = two.Main.Pages[5];
        await Ui.Idle();
        var from = two.Living.Commands.Count;
        var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Idle();
        hold.Dispose();
        await pick;
        await two.Quiet();

        Assert.All(two.Living.Commands.Skip(from), command => Assert.Equal(BayWire.CommandHello, command));
        Assert.Empty(two.App.Questions);
        Assert.Equal(TwoPs2s.BedroomKey, two.Main.Setup.Snapshot?.Info.ConsoleKey);
    });

    // Whether the one picked is on the network isn't known then.
    [Fact]
    public Task ASearchForItCancelledSaysWhoAnswered() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.MoveTheOther(two.Living);
        using var network = TwoPs2s.NetworkWithoutAnEnd();
        var games = two.Main.Installed;
        games.ConnectCommand.Execute(null);
        await Ui.Until(() => games.IsFinding);
        Assert.StartsWith("Bedroom answers at " + two.LivingAt + " now, not Living room.", games.Status.Detail, StringComparison.Ordinal);
        games.CancelSearchCommand.Execute(null);
        await two.Quiet();

        Assert.Equal((StatusKind.Idle, "Bedroom answers at " + two.LivingAt + " now, not Living room. Connect looks for Living room."), (games.Status.Kind, games.Status.Detail));
        Assert.Empty(two.App.Questions);
        Assert.Equal(TwoPs2s.LivingKey, two.Main.Ps2s.PickedKey);
    });

    [Fact]
    public Task AsLoadoutStartsItNeitherSearchesNorAsksNorSwitches() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.MoveTheOther(two.Living);
        using var network = TwoPs2s.Network(two.LivingAt, two.BedroomAt);

        two.Main.Installed.ConnectAtStartCommand.Execute(null);
        await two.Quiet();

        Assert.Empty(two.App.Questions);
        Assert.Equal(
            (StatusKind.Idle, "Not connected", "Bedroom answers at " + two.LivingAt + " now, not Living room. Connect looks for Living room."),
            (two.Main.Installed.Status.Kind, two.Main.Installed.Status.Headline, two.Main.Installed.Status.Detail));
        Assert.Equal((two.LivingAt, TwoPs2s.LivingKey), (two.Main.Settings.Host, two.Main.Ps2s.PickedKey));
        Assert.Empty(two.Shown());
        Assert.Empty(two.Bedroom.Commands);
    });

    // A PS2 whose Loadout Bay gives no key works by its address, as before there were several.
    [Fact]
    public Task OneWithoutAKeyWorksByItsAddress() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: false);
        two.Living.ConsoleInfo = two.Living.ConsoleInfo.Replace(TwoPs2s.LivingId + "\n", string.Empty, StringComparison.Ordinal);
        await Ps2Tests.Connect(two.App);
        await two.Quiet();

        Assert.Empty(two.App.Questions);
        Assert.Null(two.Main.Ps2s.PickedKey);
        Assert.Empty(two.Main.Ps2s.Listed);
        Assert.Equal("Connected to the PS2", two.Main.Installed.Status.Headline);
        Assert.Equal("Living one", two.Main.Installed.Games[0].Title);
    });

    // --- What waits on a page ---

    [Theory]
    [InlineData("stay", false)]
    [InlineData("drop", false)]
    [InlineData("save", false)]
    [InlineData("stay", true)]
    [InlineData("drop", true)]
    [InlineData("save", true)]
    public Task UnsavedChangesOnPs2SetupAreAskedAboutFirst(string answer, bool byConnect) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        var setup = two.Main.Setup;
        var opl = Assert.IsType<OplTabViewModel>(setup.OplTab);
        var menu = Assert.IsType<MenuTabViewModel>(setup.MenuTab);
        opl.RememberLast = !opl.RememberLast;
        menu.SelectedRow = 1;
        menu.RemoveCommand.Execute(null);
        await Ui.Idle();
        Assert.Equal((1, 1), (opl.Changes, menu.Changes));
        var (living, bedroom) = (TwoPs2s.Everything(two.Living), TwoPs2s.Everything(two.Bedroom));
        two.App.Questions.Clear();
        two.App.Confirm = _ => true;
        two.App.Answer = question => answer switch
        {
            "stay" => null,
            "drop" => new QuestionAnswer(0, string.Empty) { Alternate = true },
            _ => new QuestionAnswer(0, string.Empty),
        };

        if (byConnect)
        {
            two.Main.Settings.Host = two.BedroomAt;
            two.Main.Installed.ConnectCommand.Execute(null);
            await two.Quiet();
        }
        else
        {
            await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        }

        var question = two.App.Questions[0];
        Assert.Equal("Your changes are for Living room and aren't saved", question.Title);
        Assert.Equal(("_Save changes", "_Don't save", "S_tay", true), (question.ConfirmLabel, question.Alternate, question.CancelLabel, question.CancelIsDefault));
        Assert.Equal(bedroom, TwoPs2s.Everything(two.Bedroom));
        TwoPs2s.NothingChangedOn(two.Bedroom, 0);
        if (answer == "stay")
        {
            Assert.Single(two.App.Questions);
            Assert.Equal((two.LivingAt, TwoPs2s.LivingKey), (two.Main.Settings.Host, two.Main.Ps2s.PickedKey));
            Assert.Equal((1, 1), (opl.Changes, menu.Changes));
            Assert.Equal(living, TwoPs2s.Everything(two.Living));
            Assert.Equal(TwoPs2s.LivingKey, setup.Snapshot?.Info.ConsoleKey);
            return;
        }

        Assert.Equal(TwoPs2s.BedroomKey, two.Main.Ps2s.PickedKey);
        Assert.Equal("Connected to Bedroom", two.Main.Installed.Status.Headline);
        Assert.Equal((0, 0), (opl.Changes, menu.Changes));
        Assert.False(setup.HasUnsavedEdits);
        if (answer == "drop")
        {
            Assert.Equal(living, TwoPs2s.Everything(two.Living));
        }
        else
        {
            Assert.Contains("remember_last=1", Encoding.ASCII.GetString(two.Living.PathFiles["hdd0:+OPL/conf_opl.cfg"]), StringComparison.Ordinal);
            Assert.DoesNotContain("Living item", Encoding.ASCII.GetString(two.Living.PathFiles[SetupScenes.FreeHdBootCnf]), StringComparison.Ordinal);
        }

        // The other one's settings come without a word of the first's changes.
        two.Main.SelectedPage = two.Main.Pages[5];
        await two.Quiet();
        Assert.Equal(TwoPs2s.BedroomKey, setup.Snapshot?.Info.ConsoleKey);
        Assert.Equal((0, 0), (opl.Changes, menu.Changes));
        Assert.Equal(["Open PS2 Loader", "Bedroom item"], menu.Rows.Select(row => row.Name));
    });

    // Bedroom's address typed and Connect pressed on PS2 Setup itself, with changes for Living room there: one question, which says whose they are.
    [Fact]
    public Task UnsavedChangesAreAskedAboutOnce() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        two.Main.SelectedPage = two.Main.Pages[5];
        two.Main.Setup.Tab = 0;
        await two.Quiet();
        var opl = (OplTabViewModel)two.Main.Setup.OplTab!;
        opl.RememberLast = !opl.RememberLast;
        two.App.Questions.Clear();
        two.App.Confirm = _ => true;
        two.Main.Settings.Host = two.BedroomAt;
        two.Main.Setup.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Equal(["Your changes are for Living room and aren't saved"], two.App.Questions.Select(question => question.Title));
        Assert.Equal((TwoPs2s.LivingKey, 1), (two.Main.Ps2s.PickedKey, opl.Changes));

        // The same PS2 at a new address, which is typed, keeps them; a Connect again to the same address asks as ever.
        two.App.Questions.Clear();
        two.Swap();
        two.Main.Settings.Host = two.BedroomAt;
        two.Main.Setup.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Empty(two.App.Questions);
        Assert.Equal((TwoPs2s.LivingKey, two.BedroomAt, 1), (two.Main.Ps2s.PickedKey, two.Main.Settings.Host, ((OplTabViewModel)two.Main.Setup.OplTab!).Changes));
        two.App.Confirm = _ => false;
        two.Main.Setup.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.StartsWith("Read the PS2's setup again?", Assert.Single(two.App.Questions).Title, StringComparison.Ordinal);
    });

    // A title or OPL's modes typed for a game and not saved wait for their own PS2's list.
    [Fact]
    public Task WhatWasTypedForAGameWaitsForItsOwnPs2() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.Bedroom.Games = two.Living.Games;
        await two.OpenEveryPage();
        var installed = two.Main.Installed;
        installed.SelectedGame = installed.Games[0];
        installed.EditorTitle = "A name of my own";
        Assert.True(installed.IsDirty);

        two.Bedroom.Games = [.. two.Living.Games.Select(game => (game.Partition, BayGameTests.Synthetic("Bedroom copy", "SLUS_200.01")))];
        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        installed.SelectedGame = installed.Games[0];
        Assert.False(installed.IsDirty);
        Assert.Equal("Bedroom copy", installed.EditorTitle);

        await two.Main.PickPs2Async(TwoPs2s.LivingKey);
        installed.SelectedGame = installed.Games[0];
        Assert.Equal("A name of my own", installed.EditorTitle);
        Assert.True(installed.IsDirty);
    });

    // The queue stays; what it says is on the PS2, and the room there, are the one's picked.
    // Install and Artwork say that another PS2 answered and where to connect. Once the PS2 meant answers a Connect, that has been done and goes.
    [Fact]
    public Task TheNewsThatAnotherAnsweredGoesOnceYoursDoes() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app => app.Artwork = (_, kind) => kind == Loadout.Artwork.OplArtKind.Cover ? TinyImages.Png((1, 2, 3), (4, 5, 6)) : null);
        await two.OpenEveryPage();
        await Ps2Tests.Queue(two.App, "SLUS_200.05");
        var (install, artwork) = (two.Main.Install, two.Main.Artwork);
        artwork.DownloadCommand.Execute(null);
        await Ui.Until(() => artwork.IsIdle && artwork.Status.Kind != StatusKind.Busy);
        two.Swap();
        install.InstallCommand.Execute(null);
        await two.Quiet();
        artwork.SendCommand.Execute(null);
        await two.Quiet();
        var headline = "Bedroom answers at " + two.LivingAt + " now, not Living room";
        Assert.Equal((StatusKind.Warn, headline, "Nothing was installed on it. Connect again on Installed Games, then install."), (install.Status.Kind, install.Status.Headline, install.Status.Detail));
        Assert.Equal((StatusKind.Warn, headline, "Nothing was sent to it. Connect again on Installed Games, then send."), (artwork.Status.Kind, artwork.Status.Headline, artwork.Status.Detail));

        // A Connect that meets the other one still, and is cancelled, changes neither.
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Equal((headline, headline), (install.Status.Headline, artwork.Status.Headline));

        two.Swap();
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Equal("Connected to Living room", two.Main.Installed.Status.Headline);
        Assert.Equal((StatusKind.Idle, StatusKind.Idle), (install.Status.Kind, artwork.Status.Kind));

        // Any other news stays.
        artwork.SendCommand.Execute(null);
        await two.Quiet();
        var sent = artwork.Status;
        Assert.Equal(StatusKind.Ok, sent.Kind);
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Equal(sent, artwork.Status);
    });

    // The address boxes of OPL's settings are emptied as their panel goes, which is no change anybody made: a Connect on another tab that meets a
    // PS2 Loadout can't tell from this one drops nothing, and says so of nothing.
    [Fact]
    public Task ThePanelOfOplsSettingsThatGoesLeavesNoChange() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.WithFile("hdd0:+OPL/conf_opl.cfg", Encoding.ASCII.GetBytes("eth_mode=1\r\napp_mode=1\r\n"));
        ps2.WithFile("hdd0:+OPL/conf_network.cfg", Encoding.ASCII.GetBytes("ps2_ip_use_dhcp=0\r\nps2_ip_addr=192.168.1.10\r\nps2_netmask=255.255.255.0\r\nps2_gateway=192.168.1.1\r\nps2_dns=192.168.1.1\r\npc_ip=192.168.1.2\r\n"));
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        app.Main.SelectedPage = app.Main.Pages[5];
        var setup = app.Main.Setup;
        async Task Settled()
        {
            await Ui.Idle();
            await Ui.Until(() => setup.IsIdle && setup.HasRead && app.Main.BayTurn.Holder is null);
        }

        await Settled();
        setup.Tab = 0;
        using var view = new PageView(setup, app.Main);
        Assert.True(view.All<Controls.AddressEditor>().Count() >= 4, "The address boxes don't show.");
        var opl = (OplTabViewModel)setup.OplTab!;
        Assert.False(opl.CanUndo);

        setup.Tab = 2;
        view.LayOut();
        Assert.Empty(view.All<Controls.AddressEditor>());
        Assert.False(opl.CanUndo);

        ps2.ConsoleInfo = ps2.ConsoleInfo.Replace(TwoPs2s.LivingId + "\n", string.Empty, StringComparison.Ordinal);
        setup.ConnectCommand.Execute(null);
        await Settled();
        Assert.DoesNotContain("weren't kept", setup.Status.Detail, StringComparison.Ordinal);
        Assert.NotEqual("This may be another PS2", setup.Status.Headline);
    });

    [Fact]
    public Task TheQueueStaysAndItsMarksFollow() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.Bedroom.Disk = new BayFreeSpace(976_773_168, 1_000_000);
        await two.OpenEveryPage();
        await Ps2Tests.Queue(two.App, "SLUS_300.01");
        var install = two.Main.Install;
        Assert.Equal(Loadout.Images.QueueItemStatus.Ready, Assert.Single(install.Items).Status);
        Assert.Equal(ListedPs2.WithoutOpl(two.LivingAt, TwoPs2s.LivingKey), install.Target.Listed);
        var room = install.Summary;

        // The news of the game just added is over, and the page names the PS2 as the box above it does, not its address.
        install.ReplaceInstalled([], null);
        Assert.Equal(("1 of 1 ready to install", "Install sends it to Living room."), (install.Status.Headline, install.Status.Detail));

        using var hold = new Hold(two.Bedroom, BayWire.CommandHello);
        var pick = two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await Ui.Until(() => hold.IsHeld);
        Assert.Equal(Loadout.Images.QueueItemStatus.Ready, Assert.Single(install.Items).Status);
        hold.Dispose();
        await pick;

        Assert.Equal((Loadout.Images.QueueItemStatus.Duplicate, Loadout.Images.DuplicateMatch.InLibrary), (Assert.Single(install.Items).Status, install.Items[0].DuplicateStatus));
        Assert.NotEqual(room, install.Summary);
        Assert.Equal(ListedPs2.WithoutOpl(two.BedroomAt, TwoPs2s.BedroomKey), install.Target.Listed);
        await two.Main.PickPs2Async(TwoPs2s.LivingKey);
        Assert.Equal(Loadout.Images.QueueItemStatus.Ready, Assert.Single(install.Items).Status);
    });

    // Loadout knows two, and which one is at the address typed isn't known before a Connect: the install doesn't guess.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnInstallToAnAddressTypedSinceGoesNowhereBeforeAConnect(bool isOn) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        if (!isOn)
        {
            two.TurnOff(two.Bedroom);
        }

        var from = two.Bedroom.Commands.Count;
        two.Main.Settings.Host = two.BedroomAt;
        await Ui.Idle();
        var install = two.Main.Install;
        Assert.Equal(ListedPs2.WithoutOpl(two.BedroomAt, null), install.Target.Listed);
        var (result, why) = await install.InstallNowAsync(install.Target, two.App.Game("SLUS_200.05", "Five"), null, _ => { }, DrivesTests.Quiet, CancellationToken.None);

        Assert.Null(result);
        Assert.False(string.IsNullOrEmpty(why));
        Assert.Empty(two.Bedroom.InstallRequests);
        TwoPs2s.NothingChangedOn(two.Bedroom, from);
        if (!isOn)
        {
            return;
        }

        // A Connect, and it goes there.
        await Ps2Tests.Connect(two.App);
        (result, why) = await install.InstallNowAsync(install.Target, two.App.Game("SLUS_200.05", "Five"), null, _ => { }, DrivesTests.Quiet, CancellationToken.None);
        Assert.True(result?.Outcome == BayInstallOutcome.Installed, why);
        Assert.Single(two.Bedroom.InstallRequests);
    });

    // Of three, the one that was picked is forgotten while another's address stands in Settings, and that one isn't added: the forgotten one doesn't
    // come back for it.
    [Fact]
    public Task AForgottenOneIsNotGoneBackTo() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app =>
        {
            Assert.True(app.SaveStore.AddPs2("AAAA000011112222", "127.8.8.8", "Attic", DateTimeOffset.UtcNow.AddDays(-9)));
        });
        using var fresh = Ps2Tests.Ps2(out var at);
        fresh.ConsoleInfo = fresh.ConsoleInfo.Replace(TwoPs2s.LivingId, "console_id=1111222233334444", StringComparison.Ordinal);
        two.Main.Settings.Host = at;
        two.App.Confirm = _ => true;
        await two.Main.Ps2s.ForgetAsync(TwoPs2s.LivingKey);
        two.App.AskText = _ => null;
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();

        Assert.Equal((StatusKind.Idle, "The PS2 at " + at + " wasn't added."), (two.Main.Installed.Status.Kind, two.Main.Installed.Status.Detail));
        Assert.Equal((null, null), (two.Main.Ps2s.PickedKey, two.Main.Ps2s.Name));
        Assert.Equal(["PS2 at " + at, "Bedroom", "Attic"], two.Main.Target.Choices.Select(choice => choice.Label));
    });

    // Settings' tick is about the PS2 picked, also while another one is the one connected to last.
    [Fact]
    public Task TheAutomaticBackupsTickIsThePickedOnes() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        two.TurnOff(two.Bedroom);
        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await two.Quiet();
        two.Main.Settings.ReadAutoBackup();
        Assert.Equal("For Bedroom.", two.Main.Settings.AutoBackupNote);
        two.Main.Settings.AutoBackupForLastPs2 = true;
        Assert.Equal((false, true), (two.App.SaveStore.Answer(TwoPs2s.LivingKey)!.AutoBackup, two.App.SaveStore.Answer(TwoPs2s.BedroomKey)!.AutoBackup));
    });

    // The question whether that PS2's saves are backed up at each Connect says over its title which one it is about, as each question about a PS2 does.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TheQuestionAboutEachConnectSaysWhichPs2(bool several) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(
            app =>
            {
                if (several)
                {
                    app.SaveStore.AddPs2(TwoPs2s.LivingKey, app.SettingsStore.Load().Ps2Host, "Living room", DateTimeOffset.UtcNow.AddDays(-2));
                    app.SaveStore.AddPs2(TwoPs2s.BedroomKey, "127.0.9.9", "Bedroom", DateTimeOffset.UtcNow.AddDays(-3));
                }
            },
            met: false);
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        await Ui.Until(() => two.App.Questions.Count > 0);
        var question = Assert.Single(two.App.Questions);
        Assert.Equal(("Back up this PS2's saves at each Connect?", several ? "Living room" : null), (question.Title, question.Over));
    });

    // --- As Loadout starts ---

    // An address kept without its PS2, as by a Loadout from before there were several: it is of the one that was there last, so another there is asked about.
    [Fact]
    public Task AnAddressKeptWithoutItsPs2IsOfTheOneThatWasThere() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(app => app.SettingsStore.Save(app.SettingsStore.Load() with { Ps2Key = null }));
        Assert.Equal(TwoPs2s.LivingKey, two.Main.Ps2s.PickedKey);
        two.MoveTheOther(two.Living);
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Equal("Bedroom answers, not Living room", Assert.Single(two.App.Questions).Title);
        Assert.Equal(TwoPs2s.LivingKey, two.Main.Ps2s.PickedKey);
    });

    // The one connected to last is forgotten, as it was sold: its games don't come back under the other one as Loadout starts again.
    [Fact]
    public Task AForgottenPs2sListStaysAway() => Ui.Run(async () =>
    {
        SavedInstalledGames saved;
        string other;
        using (var first = new TwoPs2s())
        {
            await Ps2Tests.Connect(first.App);
            await first.Quiet();
            first.App.Confirm = _ => true;
            await first.Main.Ps2s.ForgetAsync(TwoPs2s.LivingKey);
            await first.Quiet();
            (saved, other) = (first.App.SavedList.Load()!, first.BedroomAt);
            Assert.Equal((other, TwoPs2s.BedroomKey, TwoPs2s.LivingKey), (first.App.SettingsStore.Load().Ps2Host, first.App.SettingsStore.Load().Ps2Key, saved.Ps2?.ConsoleKey));
        }

        using var two = new TwoPs2s(app =>
        {
            app.SavedList.Replace(saved.Games, saved.SavedAt, saved.Ps2);
            app.SaveStore.ForgetPs2(TwoPs2s.LivingKey);
            app.SettingsStore.Save(app.SettingsStore.Load() with { Ps2Host = other, Ps2Key = TwoPs2s.BedroomKey });
        });
        Assert.Empty(two.Main.Installed.Games);
        Assert.Equal("Not connected", two.Main.Installed.Status.Headline);

        // Nor does Install mark a game as there that only the sold one has.
        await Ps2Tests.Queue(two.App, "SLUS_200.01");
        Assert.DoesNotContain(two.Main.Install.Items, item => item.DuplicateStatus == Loadout.Images.DuplicateMatch.InLibrary);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(true, true)]
    public Task ASavedListOfAnotherIsNotShown(bool ofThePicked, bool byAnOlderLoadout = false) => Ui.Run(async () =>
    {
        SavedInstalledGames? saved = null;
        using (var first = new TwoPs2s())
        {
            await Ps2Tests.Connect(first.App);
            saved = first.App.SavedList.Load();
            Assert.Equal(TwoPs2s.LivingKey, saved!.Ps2?.ConsoleKey);
        }

        using var two = new TwoPs2s(app =>
        {
            app.SavedList.Replace(saved.Games, saved.SavedAt, byAnOlderLoadout ? null : saved.Ps2);
            if (!ofThePicked)
            {
                app.SettingsStore.Save(app.SettingsStore.Load() with { Ps2Host = "127.77.1.1", Ps2Key = TwoPs2s.BedroomKey });
            }
        });

        // An older Loadout doesn't say whose list it is, and it may be the other one's.
        Assert.Equal(ofThePicked && !byAnOlderLoadout ? 2 : 0, two.Main.Installed.Games.Count);
        Assert.Equal(ofThePicked ? "Living room isn't connected" : "Bedroom isn't connected", two.Main.Installed.Status.Headline);
        Assert.Equal(ofThePicked ? "Living room isn't connected" : "Bedroom isn't connected", two.Main.Apps.Status.Headline);
        Assert.Equal(ofThePicked ? "Living room isn't connected" : "Bedroom isn't connected", two.Main.Setup.Status.Headline);
    });

    /// <summary>A PS2 that doesn't answer one command until it is let go.</summary>
    internal sealed class Hold : IDisposable
    {
        private readonly ManualResetEventSlim _go = new();
        private readonly FakeLoadoutBay _ps2;
        private volatile bool _held;

        /// <param name="nth">Which of those commands from now on, the first by itself.</param>
        /// <param name="when">Counts only those sent while this is true.</param>
        public Hold(FakeLoadoutBay ps2, uint? command = null, int nth = 1, Func<bool>? when = null)
        {
            _ps2 = ps2;
            var seen = 0;
            ps2.BeforeCommand = got =>
            {
                if ((command is null || got == command) && when?.Invoke() != false && Interlocked.Increment(ref seen) == nth)
                {
                    _held = true;
                    _go.Wait(TimeSpan.FromSeconds(20));
                }
            };
        }

        public bool IsHeld => _held;

        public void Dispose()
        {
            _ps2.BeforeCommand = null;
            _go.Set();
        }
    }
}
