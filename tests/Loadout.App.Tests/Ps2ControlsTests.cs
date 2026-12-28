using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Files;

namespace Loadout.App;

/// <summary>
/// The controls of several PS2s: GAMES ON's lines, Settings' list with Rename… and Forget, the menu at the foot of the rail, Find the PS2 by name and
/// the name over the questions. With one PS2 none of them is there (<see cref="OnePs2Tests"/> has the texts).
/// </summary>
public sealed class Ps2ControlsTests
{
    // --- GAMES ON ---

    [Fact]
    public Task GamesOnHasALineForEachPs2AndAPickThereConnects() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        var target = two.Main.Target;
        Assert.Equal(
            [("Living room", "PS2 at " + two.LivingAt + " · its hard disk", true), ("Bedroom", "PS2, last connected " + Day(-3), true)],
            target.Choices.Select(choice => (choice.Label, choice.Detail, choice.CanPick)));
        Assert.Same(target.Choices[0], target.Selected);

        target.Selected = target.Choices[1];
        await Ui.Until(() => two.Main.Installed.Status.Headline == "Connected to Bedroom");
        await two.Quiet();
        Assert.Equal(
            [("Living room", "PS2, last connected today"), ("Bedroom", "PS2 at " + two.BedroomAt + " · its hard disk")],
            target.Choices.Select(choice => (choice.Label, choice.Detail)));
        Assert.Equal(("Bedroom", TargetChoice.Ps2Key), (target.Selected.Label, target.Selected.Key));
        Assert.Equal(["Bedroom one", "Bedroom two"], two.Main.Installed.Games.Select(game => game.Title));
    });

    // From a drive, the other PS2 is picked: it is the target then. Stay leaves the drive.
    [Fact]
    public Task FromADriveTheOtherPs2IsTheTarget() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        var stick = TestApp.Drive("STICK", 0x1111);
        two.App.Drives.Now(stick);
        var target = two.Main.Target;
        await two.App.Pick(stick);
        var opl = (OplTabViewModel)two.Main.Setup.OplTab!;
        opl.RememberLast = !opl.RememberLast;

        target.Selected = target.Choices.Single(choice => choice.Label == "Bedroom");
        await two.Quiet();
        Assert.Equal((stick.Key, TwoPs2s.LivingKey), (target.Selected.Key, two.Main.Ps2s.PickedKey));

        two.App.Answer = _ => new QuestionAnswer(0, string.Empty) { Alternate = true };
        target.Selected = target.Choices.Single(choice => choice.Label == "Bedroom");
        await Ui.Until(() => two.Main.Installed.Status.Headline == "Connected to Bedroom");
        await two.Quiet();
        Assert.Equal(("Bedroom", true), (target.Selected.Label, target.Selected.IsPs2));
        Assert.Same(two.Main.Installed, two.Main.Pages[0].Content);
    });

    // Bedroom, then the drive, while Loadout still waits to leave Living room: Loadout is on Bedroom then, and installs go to the drive.
    [Fact]
    public Task ADrivePickedOnTheWayIsTheTarget() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        var stick = TestApp.Drive("STICK", 0x1111);
        two.App.Drives.Now(stick);
        await two.App.Pick(stick);
        two.Main.Target.Pick(TargetChoice.Ps2Key);
        await two.Quiet();
        var target = two.Main.Target;
        using (await two.Main.BayTurn.TakeAsync(BayUse.CardJob, CancellationToken.None))
        {
            target.Selected = target.Choices.Single(choice => choice.Label == "Bedroom");
            await Ui.Idle();
            Assert.True(two.Main.IsPicking);
            target.Selected = target.Choices.Single(choice => choice.Key == stick.Key);
        }

        await two.Quiet();
        Assert.Equal((stick.Key, TwoPs2s.BedroomKey), (target.Selected.Key, two.Main.Ps2s.PickedKey));
    });

    // While something runs on the PS2 picked, or waits for it, each other one says why it can't be picked, on every list, and comes back by itself.
    [Fact]
    public Task WhileAnInstallWaitsTheOthersSayWhy() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        var stick = TestApp.Drive("STICK", 0x1111);
        two.App.Drives.Now(stick);
        using var first = await DrivesTests.Running(two.App, stick);
        var install = two.Main.Install;
        var waits = install.InstallNowAsync(install.Target, two.App.Game("SLUS_200.06", "Second"), null, _ => { }, DrivesTests.Quiet, CancellationToken.None);
        await Ui.Idle();

        const string Why = "Once the install on Living room is done";
        var other = two.Main.Target.Choices.Single(choice => choice.Label == "Bedroom");
        Assert.Equal((Why, false), (other.Detail, other.CanPick));
        var menu = new ContextMenu();
        MainWindow.Fill(menu, two.Main, () => { });
        var rows = two.Main.Ps2s.Rows;
        Assert.Equal([true, false], rows.Select(row => row.CanPick));
        Assert.Equal((Why, "Bedroom, " + Why), (rows[1].Detail, rows[1].Spoken));
        Assert.Equal((false, Why), (rows[0].CanForget, rows[0].ForgetTip));
        Assert.Equal([true, false], menu.Items.OfType<Controls.ChoiceMenuItem>().Select(item => item.IsEnabled));
        two.Main.Target.Selected = other;
        await Ui.Idle();
        Assert.Equal((TwoPs2s.LivingKey, "Living room"), (two.Main.Ps2s.PickedKey, two.Main.Target.Selected.Label));

        // The keys do nothing there either.
        var asked = two.App.Questions.Count;
        Assert.True(rows[1].Press(Key.Space) && rows[1].Press(Key.Enter) && rows[0].Press(Key.Delete));
        await Ui.Idle();
        Assert.Equal((TwoPs2s.LivingKey, asked, 2), (two.Main.Ps2s.PickedKey, two.App.Questions.Count, rows.Count));

        first.LetGo();
        await waits;
        await two.Quiet();
        Assert.True(two.Main.Target.Choices.Single(choice => choice.Label == "Bedroom").CanPick);
        Assert.All(two.Main.Ps2s.Rows, row => Assert.True(row.CanPick && row.CanForget));
    });

    // An address typed that no Connect has reached yet: the first line, as ever, and both PS2s under it.
    [Fact]
    public Task AnAddressTypedStandsOverThePs2sUntilAConnect() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.Main.Settings.Host = "127.0.9.9";
        await Ui.Idle();
        Assert.Equal(["PS2 at 127.0.9.9", "Living room", "Bedroom"], two.Main.Target.Choices.Select(choice => choice.Label));
        Assert.Equal(TargetChoice.Ps2Key, two.Main.Target.Selected.Key);
        Assert.Equal(("127.0.9.9", "PS2: 127.0.9.9, choose another"), (two.Main.Ps2s.RailLabel, two.Main.Ps2s.RailName));
        Assert.DoesNotContain(two.Main.Ps2s.Rows, row => row.IsPicked);
        Assert.StartsWith("Only to the address above.", two.Main.Settings.ConnectAtStartNote, StringComparison.Ordinal);
    });

    // --- Settings' list ---

    [Fact]
    public Task SettingsListsThePs2sWithTheirKeys() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        var ps2s = two.Main.Ps2s;
        Assert.Equal(
            [("Living room", two.LivingAt + " · connected today", true), ("Bedroom", two.BedroomAt + " · last connected " + Day(-3), false)],
            ps2s.Rows.Select(row => (row.Name, row.Detail, row.IsPicked)));
        Assert.Equal("Living room, PS2 at " + two.LivingAt + ", chosen", ps2s.Rows[0].Spoken);
        Assert.StartsWith("Only to the PS2 chosen above. If", two.Main.Settings.ConnectAtStartNote, StringComparison.Ordinal);
        Assert.Equal("For Living room.", two.Main.Settings.AutoBackupNote);

        // The arrows pick nothing; Space does, as Enter.
        var (first, second) = (ps2s.Rows[0], ps2s.Rows[1]);
        ps2s.SelectedRow = second;
        await two.Quiet();
        Assert.Equal(TwoPs2s.LivingKey, ps2s.PickedKey);
        Assert.False(second.Press(Key.Down));
        Assert.True(second.Press(Key.Space));
        await Ui.Until(() => two.Main.Installed.Status.Headline == "Connected to Bedroom");
        Assert.Equal((false, true), (first.IsPicked, second.IsPicked));
        Assert.Equal(two.BedroomAt, two.Main.Settings.Host);
        Assert.Same(second, ps2s.SelectedRow);
        Assert.Equal("For Bedroom.", two.Main.Settings.AutoBackupNote);
        Assert.True(first.Press(Key.Enter));
        await Ui.Until(() => two.Main.Installed.Status.Headline == "Connected to Living room");
    });

    [Fact]
    public Task RenameGivesANameNoOtherHas() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        var row = two.Main.Ps2s.Rows[0];
        Question? asked = null;
        two.App.AskText = question =>
        {
            asked = question;
            return null;
        };
        Assert.True(row.Press(Key.F2));
        Assert.Equal(("Rename Living room", "Give this PS2 another name. Only Loadout uses it.", "_Rename", "Living room", 24), (asked!.Title, asked.Body, asked.ConfirmLabel, asked.Text!.Initial, asked.Text.MaxLength));
        Assert.Equal(("Bedroom has that name already.", true, false), Checked(asked, " bedroom "));
        Assert.False(Checked(asked, "   ").CanConfirm);
        Assert.Equal((string.Empty, false, true), Checked(asked, "Living room"));
        Assert.Equal("Living room", row.Name);

        two.App.AskText = _ => "  Attic ";
        row.RenameCommand.Execute(null);
        Assert.Equal(("Attic", "Attic", "Connected to Attic"), (row.Name, two.Main.Target.Selected.Label, two.Main.Installed.Status.Headline));
        Assert.Equal("Attic", two.App.SaveStore.Ps2s().Single(ps2 => ps2.Key == TwoPs2s.LivingKey).Name);
        Assert.Equal("Attic", two.Main.Ps2s.RailLabel);

        // The other one's name changes nothing on the pages.
        two.App.AskText = _ => "Cellar";
        two.Main.Ps2s.Rows[1].RenameCommand.Execute(null);
        Assert.Equal("Connected to Attic", two.Main.Installed.Status.Headline);
        Assert.Equal(["Attic", "Cellar"], two.Main.Target.Choices.Select(choice => choice.Label));
    });

    // Forgotten, it is only no longer listed: nothing of it is deleted, here or there, and a Connect to it brings it back with its name.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ForgetOnlyStopsListingIt(bool thePicked) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.App.SaveStore.SetAnswer(TwoPs2s.LivingKey, true);
        two.App.SaveStore.SetAnswer(TwoPs2s.BedroomKey, true);
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await two.Quiet();
        await two.Main.PickPs2Async(TwoPs2s.LivingKey);
        await two.Quiet();
        var backups = Directory.EnumerateFiles(Path.Combine(two.App.Folder, "Saves"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(2, two.App.SaveBackups.AllSaves().Count);
        var (living, bedroom, commands) = (TwoPs2s.Everything(two.Living), TwoPs2s.Everything(two.Bedroom), two.Bedroom.Commands.Count);
        var (key, name, other) = thePicked ? (TwoPs2s.LivingKey, "Living room", TwoPs2s.BedroomKey) : (TwoPs2s.BedroomKey, "Bedroom", TwoPs2s.LivingKey);
        var row = two.Main.Ps2s.Rows.Single(each => each.Key == key);

        two.App.Questions.Clear();
        two.App.Confirm = _ => false;
        Assert.True(row.Press(Key.Delete));
        await two.Quiet();
        var question = Assert.Single(two.App.Questions);
        Assert.Equal(
            ("Forget " + name + "?", "Loadout no longer lists it. Backups of its saves, settings and files stay on this PC, and connecting to it brings it back.", "_Forget", true),
            (question.Title, question.Body, question.ConfirmLabel, question.CancelIsDefault));
        Assert.True(two.Main.Ps2s.Several);

        two.App.Confirm = _ => true;
        row.ForgetCommand.Execute(null);
        await two.Quiet();
        Assert.False(two.Main.Ps2s.Several);
        Assert.Empty(two.Main.Ps2s.Rows);
        Assert.Equal(other, two.Main.Ps2s.PickedKey);
        Assert.Equal(commands, two.Bedroom.Commands.Count);
        if (thePicked)
        {
            // The other one is picked, not connected, and there is one PS2 again: the words are those of one.
            Assert.Equal((two.BedroomAt, "Not connected", "Start Loadout Bay on the PS2, then Connect."), (two.Main.Settings.Host, two.Main.Installed.Status.Headline, two.Main.Installed.Status.Detail));
            Assert.Empty(two.Shown());
        }
        else
        {
            Assert.Equal((two.LivingAt, "Connected to the PS2"), (two.Main.Settings.Host, two.Main.Installed.Status.Headline));
        }

        Assert.Equal("PS2 at " + two.Main.Settings.Host, Assert.Single(two.Main.Target.Choices).Label);
        Assert.Equal("Its hard disk, through Loadout Bay over the network", two.Main.Target.Selected.Detail);
        Assert.StartsWith("Only to the address above.", two.Main.Settings.ConnectAtStartNote, StringComparison.Ordinal);

        // No file and no record went.
        Assert.Equal((living, bedroom), (TwoPs2s.Everything(two.Living), TwoPs2s.Everything(two.Bedroom)));
        Assert.Equal(backups, Directory.EnumerateFiles(Path.Combine(two.App.Folder, "Saves"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
        Assert.Equal(2, two.App.SaveBackups.AllSaves().Count);
        Assert.True(two.App.SaveStore.Answer(key)?.AutoBackup);

        // By its address it is back, asked nothing.
        two.App.Questions.Clear();
        two.Main.Settings.Host = thePicked ? two.LivingAt : two.BedroomAt;
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();
        Assert.Empty(two.App.Questions);
        Assert.Equal("Connected to " + name, two.Main.Installed.Status.Headline);
        Assert.Equal(["Living room", "Bedroom"], two.Main.Ps2s.Rows.Select(each => each.Name));
    });

    // A change on it that was cut short is only put right by a Connect: Forget says so.
    [Fact]
    public Task ForgetSaysWhereAChangeDidntFinish() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.App.SetupCopies.Note(new Loadout.Persistence.PendingWrite(two.BedroomAt, "hdd0:+OPL/conf_opl.cfg", 3, new string('0', 64), DateTimeOffset.UtcNow) { ConsoleKey = TwoPs2s.BedroomKey });
        two.App.Confirm = _ => false;
        two.Main.Ps2s.Rows[1].ForgetCommand.Execute(null);
        await Ui.Idle();
        Assert.EndsWith(" A change on it didn't finish. Connect to it first, so Loadout can put it right.", two.App.Questions[^1].Body, StringComparison.Ordinal);
        two.Main.Ps2s.Rows[0].ForgetCommand.Execute(null);
        await Ui.Idle();
        Assert.DoesNotContain("didn't finish", two.App.Questions[^1].Body, StringComparison.Ordinal);
    });

    // --- The rail's menu, and the list as it is drawn ---

    [Fact]
    public Task TheRailsMenuPicksAndLeadsToSettings() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        var (menu, settings) = (new ContextMenu(), 0);
        MainWindow.Fill(menu, two.Main, () => settings++);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Living room", "Bedroom", "PS2s in _Settings…"], items.Select(item => item.Header as string ?? ((TextBlock)((StackPanel)item.Header).Children[0]).Text));
        Assert.Equal([true, false, false], items.Select(item => item.IsChecked));
        Assert.IsType<Separator>(menu.Items[2]);
        items[2].RaiseEvent(new System.Windows.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal(1, settings);

        items[1].Command.Execute(null);
        await Ui.Until(() => two.Main.Installed.Status.Headline == "Connected to Bedroom");
        Assert.Equal(("Bedroom", "At " + two.BedroomAt + ". Choose another PS2.", "PS2: Bedroom, choose another"), (two.Main.Ps2s.RailLabel, two.Main.Ps2s.RailTip, two.Main.Ps2s.RailName));
    });

    [Theory]
    [InlineData(960, 640)]
    [InlineData(1280, 800)]
    public Task TheListAndTheRailFitAlsoWithTheLongestNames(double width, double height) => Ui.AtEach(async () =>
    {
        using var two = new TwoPs2s();
        two.App.AskText = _ => "WWWWWWWWWWWWWWWWWWWWWWWW";
        two.Main.Ps2s.Rows[1].RenameCommand.Execute(null);
        await Ui.Idle();
        two.Main.SelectedPage = two.Main.Pages.Single(page => page.Content == two.Main.Settings);
        using var view = new PageView(two.Main.Settings, two.Main, width, height, framed: true);
        var list = view.Named<ListBox>("Your PS2s");
        Assert.Equal(KeyboardNavigationMode.Once, KeyboardNavigation.GetTabNavigation(list));
        Assert.Equal(2, view.All<ListBoxItem>().Count(item => item.DataContext is Ps2Row));
        Assert.All(PageView.Under<Button>(list), button => Assert.False(button.Focusable));
        Assert.All(PageView.Under<RadioButton>(list), button => Assert.False(button.Focusable));
        Assert.Equal([true, false], PageView.Under<RadioButton>(list).Select(button => button.IsChecked == true));
        foreach (var button in PageView.Under<Button>(list))
        {
            Assert.True(view.Place(button).Right <= width - 16 - 24, (string)button.Content + " ends at " + view.Place(button).Right);
        }

        var rail = view.Named<Button>("PS2: Living room, choose another");
        Assert.InRange(view.Place(rail).Right, 60, 176);
        Assert.DoesNotContain(view.All<Button>(), button => AutomationProperties.GetName(button).StartsWith("PS2 address", StringComparison.Ordinal));

        // The longest line a pick leaves there, under every page's name.
        two.Main.Ps2s.SayStayed(Ps2Texts.StillOn("WWWWWWWWWWWWWWWWWWWWWWWW"));
        view.LayOut();
        var news = Assert.Single(view.All<TextBlock>(), text => text.Name == "Ps2News");
        Assert.DoesNotContain(two.Main.Ps2s.Rows, row => row.Detail.StartsWith("Still on", StringComparison.Ordinal));
        Assert.InRange(view.Place(news).Bottom, 60, height - 8);
        var pages = view.Named<ListBox>("Pages");
        Assert.All(PageView.Under<ListBoxItem>(pages), page => Assert.True(view.Place(page).Bottom <= view.Place(rail).Top, page.Content + " is under the PS2's name"));

        // What Find the PS2 found instead, both names in one line of the note.
        two.App.AskText = _ => "MMMMMMMMMMMMMMMMMMMMMMMM";
        two.Main.Ps2s.Rows[0].RenameCommand.Execute(null);
        await Ui.Idle();
        using var network = TwoPs2s.Network(two.BedroomAt);
        two.Main.Settings.FindBayCommand.Execute(null);
        await Ui.Until(() => two.Main.Settings.NoteIsFound);
        view.LayOut();
        Assert.EndsWith(", not MMMMMMMMMMMMMMMMMMMMMMMM.", two.Main.Settings.AddressNote, StringComparison.Ordinal);
        var note = Assert.Single(view.All<TextBlock>(), text => text.Text == two.Main.Settings.AddressNote && text.ActualWidth > 0);
        Assert.InRange(view.Place(note).Right, 60, width - 16 - 24);
    });

    // The person stays, for the changes on PS2 Setup: the mark is back on the PS2 picked, and the keyboard on the row that was clicked.
    [Fact]
    public Task AClickThatComesToNothingLeavesTheMark() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        await two.OpenEveryPage();
        var opl = (OplTabViewModel)two.Main.Setup.OplTab!;
        opl.RememberLast = !opl.RememberLast;
        using var view = new PageView(two.Main.Settings, two.Main, framed: true);
        var marks = PageView.Under<RadioButton>(view.Named<ListBox>("Your PS2s")).ToList();
        Private.Call(marks[1], "OnClick");
        await two.Quiet();
        Assert.Single(two.App.Questions);
        Assert.Equal([true, false], marks.Select(mark => mark.IsChecked == true));
        Assert.Same(two.Main.Ps2s.Rows[1], two.Main.Ps2s.SelectedRow);

        // Under GAMES ON too.
        using (var games = new PageView(two.Main.Installed, two.Main, framed: true))
        {
            var combo = games.All<ComboBox>().First(each => ReferenceEquals(each.ItemsSource, two.Main.Target.Choices));
            combo.SelectedItem = two.Main.Target.Choices.Single(choice => choice.Label == "Bedroom");
            await two.Quiet();
            Assert.Equal(2, two.App.Questions.Count);
            Assert.Equal("Living room", ((TargetChoice)combo.SelectedItem).Label);
        }

        two.App.Answer = _ => new QuestionAnswer(0, string.Empty) { Alternate = true };
        Private.Call(marks[1], "OnClick");
        await two.Quiet();
        Assert.Equal([false, true], marks.Select(mark => mark.IsChecked == true));
        Assert.Equal("Connected to Bedroom", two.Main.Installed.Status.Headline);
    });

    [Fact]
    public Task WithOnePs2NoneOfThemIsDrawn() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: false);
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        Assert.Single(two.Main.Ps2s.Listed);
        Assert.Empty(two.Main.Ps2s.Rows);
        using var view = new PageView(two.Main.Settings, two.Main, framed: true);
        Assert.DoesNotContain(view.All<ListBox>(), list => AutomationProperties.GetName(list) == "Your PS2s");
        Assert.DoesNotContain("Your PS2s", view.Texts);
        Assert.Equal(two.LivingAt, view.Named<Button>("PS2 address " + two.LivingAt).Content);
        Assert.DoesNotContain(view.All<Button>(), button => AutomationProperties.GetName(button).EndsWith("choose another", StringComparison.Ordinal));
    });

    // --- Find the PS2 ---

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task FindThePs2NamesThemFromTwoOn(bool several) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: several);
        using var third = Ps2Tests.Ps2(out var at);
        third.ConsoleInfo = third.ConsoleInfo.Replace(TwoPs2s.LivingId, "console_id=1111222233334444", StringComparison.Ordinal);
        using var network = TwoPs2s.Network(two.LivingAt, two.BedroomAt, at);
        two.Main.Settings.FindBayCommand.Execute(null);
        await Ui.Until(() => two.Main.Settings.IsChoosing);
        var version = "Loadout Bay " + Loadout.Core.ProductInfo.Version;
        Assert.Equal(
            several ? [("Living room", two.LivingAt), ("Bedroom", two.BedroomAt), ("A PS2 Loadout hasn't met", at)] : [(two.LivingAt, version), (two.BedroomAt, version), (at, version)],
            two.Main.Settings.FoundBays.Select(row => (row.Address, row.Label)));
        Assert.Equal("Found 3 PS2s. Choose one.", two.Main.Settings.AddressNote);

        // With one PS2 none of them was asked anything more.
        Assert.Equal(several, two.Bedroom.Commands.Count > 0);
        two.Main.Settings.Choose(two.Main.Settings.FoundBays[1]);
        Assert.Equal((two.BedroomAt, null), (two.Main.Settings.Host, two.Main.Ps2s.PickedKey));
    });

    // The same on a page's own search: its question calls them that as well.
    [Fact]
    public Task APagesSearchThatFindsSeveralCallsThemPs2s() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(before: app => Ps2Tests.At(app, string.Empty), met: false);
        using var network = TwoPs2s.Network(two.LivingAt, two.BedroomAt);
        two.Main.Installed.ConnectCommand.Execute(null);
        await two.Quiet();

        Assert.Equal("Found 2 PS2s", Assert.Single(two.App.Questions).Title);
    });

    // One alone is found: by its name too, and where it isn't the one picked, that is said before a Connect goes there. With one PS2 it is as ever.
    [Theory]
    [InlineData("Living room", false)]
    [InlineData("Living room", true)]
    [InlineData("Bedroom", false)]
    [InlineData("one not met", false)]
    [InlineData("the only one", false)]
    public Task FindThePs2NamesTheOneItFound(string which, bool elsewhere) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: which != "the only one");
        using var third = Ps2Tests.Ps2(out var thirdAt);
        third.ConsoleInfo = third.ConsoleInfo.Replace(TwoPs2s.LivingId, "console_id=1111222233334444", StringComparison.Ordinal);
        var settings = two.Main.Settings;
        var at = which switch { "Bedroom" => two.BedroomAt, "one not met" => thirdAt, _ => two.LivingAt };
        if (elsewhere)
        {
            // The router gave it another address since.
            settings.SetPs2("10.0.0.9", settings.Ps2Key);
        }

        using var network = TwoPs2s.Network(at);
        settings.FindBayCommand.Execute(null);
        await Ui.Until(() => settings.NoteIsFound);
        Assert.Equal(
            which switch
            {
                "Bedroom" => $"Found Bedroom at {at}, not Living room.",
                "one not met" => $"Found another PS2 at {at}, not Living room.",
                "the only one" => $"Loadout Bay {Loadout.Core.ProductInfo.Version} is at {at}, the address already set.",
                _ => elsewhere ? $"Found Living room at {at}." : $"Living room is at {at}, the address already set.",
            },
            settings.AddressNote);
        Assert.Equal(at, settings.Host);
        Assert.Equal(which == "the only one", two.Living.Commands.Count == 0 && third.Commands.Count == 0 && two.Bedroom.Commands.Count == 0);
    });

    // --- The name over the questions ---

    // Each question that changes something on the PS2 says over its title which one, from two on; those about this PC say nothing.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TheQuestionsSayWhichPs2(bool several) => Ui.Run(async () =>
    {
        using var two = new TwoPs2s(met: several);
        await two.OpenEveryPage();
        var main = two.Main;
        two.App.Questions.Clear();
        two.App.Confirm = _ => false;
        async Task Asks(string title, Action press)
        {
            var from = two.App.Questions.Count;
            press();
            await Ui.Until(() => two.App.Questions.Count > from);
            await two.Quiet();
            Assert.StartsWith(title, two.App.Questions[from].Title, StringComparison.Ordinal);
            Assert.Equal(several ? "Living room" : null, two.App.Questions[from].Over);
        }

        main.Installed.SetSelection([main.Installed.Games[0]]);
        await Asks("Remove Living one", () => main.Installed.RemoveCommand.Execute(null));
        main.SelectedPage = main.Pages[4];
        main.Apps.SelectedApp = main.Apps.Apps.Single(row => row.View.App?.Title == "Living app");
        await Asks("Remove Living app", () => main.Apps.RemoveCommand.Execute(null));
        main.SelectedPage = main.Pages[5];
        main.Setup.Tab = 0;
        var opl = (OplTabViewModel)main.Setup.OplTab!;
        opl.RememberLast = !opl.RememberLast;
        await Asks("Save", () => opl.SaveCommand.Execute(null));
        opl.UndoCommand.Execute(null);
        main.Setup.Tab = 2;
        await two.Quiet();
        var cards = main.Setup.MemoryCards;
        cards.SelectedRow = cards.Rows.OfType<CardItem>().Single(card => card.Key == CardList.SlotKey(0));
        await Ui.Idle();
        await Asks("Format", () => cards.CardMenu.Single(each => each.Command == CardCommand.Format).Run.Execute(null));
        cards.SelectSaves([cards.Saves[0]]);
        await Asks("Delete", () => cards.DeleteItem.Run.Execute(null));
        main.Setup.Tab = 3;
        await two.Quiet();
        await Ui.Until(() => main.Setup.Files.ShowsFolder);
        main.Setup.Files.Select(["Living.txt"]);
        await Ui.Idle();
        await Asks("Delete", () => Ps2Tests.Do(main.Setup.Files, FileCommand.Delete));

        // A backup on this PC is no PS2's.
        main.Setup.Tab = 2;
        await two.Quiet();
        cards.SelectedRow = cards.Rows.OfType<CardItem>().Single(card => card.Key == CardList.SlotKey(0));
        await Ui.Until(() => cards.Saves.Count > 0);
        cards.SelectSaves([cards.Saves[0]]);
        cards.BackUpItem.Run.Execute(null);
        await two.Quiet();
        cards.SelectedRow = cards.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.Backups);
        await two.Quiet();
        await Ui.Until(() => cards.Saves.Count > 0);
        cards.SelectSaves([cards.Saves[0]]);
        await Ui.Idle();
        var from = two.App.Questions.Count;
        cards.DeleteBackupsItem.Run.Execute(null);
        await Ui.Until(() => two.App.Questions.Count > from);
        await two.Quiet();
        Assert.StartsWith("Delete", two.App.Questions[from].Title, StringComparison.Ordinal);
        Assert.Null(two.App.Questions[from].Over);
    });

    private static (string Note, bool Warns, bool CanConfirm) Checked(Question question, string typed)
    {
        var view = question.Text!.Check!(typed);
        return (view.Note, view.NoteIsWarning, view.CanConfirm);
    }

    private static string Day(int days)
    {
        var day = DateTimeOffset.UtcNow.AddDays(days).ToLocalTime();
        return day.ToString(day.Year == DateTime.Now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
    }
}
