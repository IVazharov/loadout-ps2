using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Loadout.App.Controls;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Images;
using Loadout.Library;

namespace Loadout.App;

/// <summary>
/// Find a game on Installed Games (the PS2's and a drive's), Install and Artwork: with something typed in it, no button of these pages acts on
/// a game it hides, but for Install, which takes the whole queue and says so. Each page's list is the real control, bound as the window binds
/// it, without the window.
/// </summary>
public sealed class FindGameTests
{
    private static readonly string[] Titles =
        ["Burnout 3", "Kingdom Hearts", "Kingdom Hearts II", "Okami", "Pokémon Colosseum", "Rez", "Tekken 4", "Tekken 5", "Vib-Ribbon 2", "Wipeout Fusion", "XIII", "Zone of the Enders"];

    [Fact]
    public Task RemoveTakesOnlyTheGamesShown() => Ui.Run(async () =>
    {
        using var ps2 = Twelve(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Confirm = question => question.Title.StartsWith("Remove", StringComparison.Ordinal) };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        Assert.True(page.Find.IsOffered);
        Assert.StartsWith("12 GAMES · ", page.Summary, StringComparison.Ordinal);
        var list = List(page.Games, nameof(page.SelectedGame), page, rows => page.SetSelection([.. rows.Cast<InstalledGameRow>()]));
        list.SelectAll();
        Assert.Equal(12, Selected(page));

        // What it hides leaves the selection at once, and Ctrl+A takes only what it shows.
        page.Find.Text = "tekken";
        Assert.StartsWith("2 OF 12 GAMES · ", page.Summary, StringComparison.Ordinal);
        Assert.Equal((2, 2, 2), (list.Items.Count, list.SelectedItems.Count, Selected(page)));
        list.UnselectAll();
        list.SelectAll();
        Assert.Equal(2, Selected(page));

        // Nor does the page take a hidden one that it is told of.
        page.SetSelection([.. page.Games]);
        Assert.Equal(2, Selected(page));

        page.RemoveCommand.Execute(null);
        await Ui.Until(() => ps2.Games.Count == 10 && page.CanConnect && page.Status.Headline.StartsWith("Removed", StringComparison.Ordinal));
        Assert.Single(app.Questions, question => question.Title.StartsWith("Remove 2 games", StringComparison.Ordinal));
        Assert.DoesNotContain(ps2.Games, game => game.Partition.Contains("Tekken", StringComparison.Ordinal));

        // The list read again after it holds nothing of what is typed: the page says so, and Show all shows the others.
        Assert.Equal((10, 0, true, "No game here matches \"tekken\"."), (page.Games.Count, list.Items.Count, page.Find.NothingMatches, page.Find.NothingText));
        page.Find.ShowAllCommand.Execute(null);
        Assert.Equal((10, string.Empty, false), (list.Items.Count, page.Find.Text, page.Find.NothingMatches));
        Assert.StartsWith("10 GAMES · ", page.Summary, StringComparison.Ordinal);
    });

    [Fact]
    public Task GiveMemoryCardsGivesNoHiddenGameOne() => Ui.Run(async () =>
    {
        using var ps2 = Twelve(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Choose = _ => 0 };
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        var list = List(page.Games, nameof(page.SelectedGame), page, rows => page.SetSelection([.. rows.Cast<InstalledGameRow>()]));
        list.SelectAll();
        page.Find.Text = "slus20007";
        Assert.True(page.CanGiveCards);
        page.GiveCardsCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.Status.Kind == StatusKind.Ok && ps2.Files.Keys.Any(file => file.Folder == BayFolder.Vmc));
        Assert.Equal(["SLUS_200.07_0.bin"], ps2.Files.Keys.Where(file => file.Folder == BayFolder.Vmc).Select(file => file.Name));

        // Nothing found: nothing to act on.
        page.Find.Text = "gran turismo";
        Assert.Equal((0, false, false, null), (Selected(page), page.CanRemove, page.CanGiveCards, page.SelectedGame));
    });

    // Connect again reads every game and keeps what is typed, but for a game that is new there and would be hidden; F5 the same.
    [Fact]
    public Task ConnectAgainReadsEveryGame() => Ui.Run(async () =>
    {
        using var ps2 = Twelve(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        page.Find.Text = "kingdom";
        await Ps2Tests.Connect(app);
        Assert.Equal((12, "kingdom", 2), (page.Games.Count, page.Find.Text, page.Find.Found));
        Assert.Equal(12, app.SavedList.Load()!.Games.Count);

        ps2.Games = [.. ps2.Games, ("PP.SLUS-20099.HDL.New", BayGameTests.Synthetic("Ico", "SLUS_200.99"))];
        await Ps2Tests.Connect(app);
        Assert.Equal((13, string.Empty), (page.Games.Count, page.Find.Text));
    });

    // Typing in the box never drops what was typed for a game and not saved: its game stays shown, and selected. Save and Undo are for it.
    [Fact]
    public Task SaveAndUndoAreForTheGameThatStaysShown() => Ui.Run(async () =>
    {
        using var ps2 = Twelve(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        var list = List(page.Games, nameof(page.SelectedGame), page, rows => page.SetSelection([.. rows.Cast<InstalledGameRow>()]));
        list.SelectedItem = page.Games.Single(game => game.Title == "Burnout 3");
        await Ui.Until(() => page.CanEdit);
        page.EditorTitle = "Burnout 3: Takedown";
        page.Find.Text = "tekken";
        Assert.Equal((3, "Burnout 3", "Burnout 3: Takedown", true), (list.Items.Count, page.SelectedGame?.Title, page.EditorTitle, page.CanSave));
        list.SelectAlone(list.SelectedItem);
        Assert.Equal("Burnout 3: Takedown", page.EditorTitle);

        // Undone, it goes with the next letter.
        page.RevertCommand.Execute(null);
        Assert.Equal("Burnout 3", page.EditorTitle);
        page.Find.Text = "tekken 5";
        Assert.Equal((1, null), (list.Items.Count, page.SelectedGame));

        // Saved under a title that what is typed doesn't find: every game is shown again, with this one selected.
        list.SelectedItem = list.Items[0];
        await Ui.Until(() => page.CanEdit);
        page.EditorTitle = "Iron Fist";
        page.SaveEditCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.Games.Any(game => game.Title == "Iron Fist"));
        await Ui.Idle();
        Assert.Equal((12, string.Empty, "Iron Fist"), (list.Items.Count, page.Find.Text, page.SelectedGame?.Title));
        Assert.Equal(1, ps2.Games.Count(game => HdlGameHeader.TryRead(game.Header)?.Title == "Iron Fist"));
        Assert.Contains(page.Games, game => game.Title == "Tekken 4");
    });

    [Fact]
    public Task ADrivesButtonsAreForTheGamesShown() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var app = new TestApp(x) { Confirm = _ => true, Choose = _ => 0 };
        var files = Titles.Select((title, i) => TestApp.GameOn(x, Id(i), title)).ToArray();
        await app.Pick(x);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 12);
        Assert.True(page.Find.IsOffered);
        var list = List(page.Games, nameof(page.SelectedGame), page, rows => page.SetSelection([.. rows.Cast<DriveGame>()]));

        // Give memory cards…, with all selected before something was typed.
        list.SelectAll();
        page.Find.Text = "SLUS_200.07";
        Assert.Equal("1 OF 12 GAMES", page.Summary);
        page.GiveCardsCommand.Execute(null);
        await Ui.Until(() => !page.IsWorking && Cards(x).Length > 0);
        Assert.Equal(["SLUS_200.07_0.bin"], Cards(x).Select(Path.GetFileName));

        // Read drive: every game, what is typed stays.
        page.ReadCommand.Execute(null);
        await Ui.Until(() => !page.IsWorking && page.Games.Count == 12);
        Assert.Equal(("SLUS_200.07", 1), (page.Find.Text, list.Items.Count));

        // Undo and Save changes: the game that stays shown, and its new title is what is seen after it.
        page.Find.Clear();
        list.SelectAlone(page.Games.Single(game => game.Title == "Okami"));
        await Ui.Until(() => page.CanEdit);
        page.EditorTitle = "Okami HD";
        page.Find.Text = "tekken";
        Assert.Equal((3, "Okami", "Okami HD"), (list.Items.Count, page.SelectedGame?.Title, page.EditorTitle));
        page.RevertCommand.Execute(null);
        Assert.Equal("Okami", page.EditorTitle);
        page.EditorTitle = "Okami HD";
        page.SaveEditCommand.Execute(null);
        await Ui.Until(() => !page.IsWorking && page.Games.Any(game => game.Title == "Okami HD"));
        await Ui.Idle();
        Assert.Equal((string.Empty, "Okami HD"), (page.Find.Text, page.SelectedGame?.Title));

        // Remove…, by a file's name too.
        page.Find.Text = "slus_200.08.tekken";
        page.SetSelection([.. page.Games]);
        page.RemoveCommand.Execute(null);
        await Ui.Until(() => !page.IsWorking && page.Games.Count == 11);
        Assert.False(File.Exists(files[7]));
        Assert.Equal(11, DrivesTests.Isos(x).Length);
    });

    [Fact]
    public Task RemoveFromTheQueueTakesOnlyTheGamesShownAndInstallTakesThemAll() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Install;
        page.Add([.. Enumerable.Range(5, 3).Select(i => Named(app, "SLUS_200.0" + i, "disc " + i + ".iso"))]);
        await Ui.Until(() => !page.IsScanning && page.Items.Count == 3);
        var list = List(page.Items, null, page, rows => page.SetSelection([.. rows.Cast<QueuePreviewItem>()]));
        Assert.Equal(("_Install on PS2", false), (page.InstallLabel, page.Find.IsOffered));

        // By a file's name. Show in folder is for the selection too, which a hidden game never is in.
        list.SelectAll();
        page.Find.Text = "disc 6";
        Assert.Equal((1, 1, "_Install all 3 on PS2"), (list.Items.Count, list.SelectedItems.Count, page.InstallLabel));
        Assert.StartsWith("1 OF 3 GAMES · 3 READY · ", page.Summary, StringComparison.Ordinal);
        page.Find.Text = "disc 9";
        Assert.False(page.HasSelection);
        page.RemoveCommand.Execute(null);
        Assert.Equal(3, page.Items.Count);
        page.Find.Text = "disc 6";
        page.SetSelection([.. page.Items]);
        page.RemoveCommand.Execute(null);
        Assert.Equal(["SLUS-20005", "SLUS-20007"], page.Items.Select(item => item.DiscId).Order());
        Assert.Equal((0, "_Install all 2 on PS2"), (list.Items.Count, page.InstallLabel));

        // A game added that it would hide is seen, one it finds leaves it.
        page.Add([Named(app, "SLUS_200.06", "disc 6 again.iso")]);
        await Ui.Until(() => !page.IsScanning && page.Items.Count == 3);
        Assert.Equal(("disc 6", 1), (page.Find.Text, list.Items.Count));
        page.Add([Named(app, "SLUS_200.08", "disc 8.iso")]);
        await Ui.Until(() => !page.IsScanning && page.Items.Count == 4);
        Assert.Equal((string.Empty, 4, "_Install on PS2"), (page.Find.Text, list.Items.Count, page.InstallLabel));

        // Install takes every one of them, and shows them all as it goes.
        page.Find.Text = "disc 5";
        Assert.Equal("_Install all 4 on PS2", page.InstallLabel);
        page.InstallCommand.Execute(null);
        await Ui.Until(() => page.IsInstalling);
        await Ui.Until(() => page.Find.Text.Length == 0);
        await Ui.Until(() => !page.IsInstalling && page.Status.Kind != StatusKind.Busy);
        Assert.Equal(("Installed 4 games", 4), (page.Status.Headline, ps2.InstallRequests.Count));
    });

    // Download and Send are for the games selected, else for those shown; each says how many.
    [Fact]
    public Task ArtworkIsFetchedAndSentForTheGamesShown() => Ui.Run(async () =>
    {
        using var ps2 = Twelve(out var host);
        var asked = new HashSet<string>();
        using var app = new TestApp(before => Ps2Tests.At(before, host))
        {
            Artwork = (disc, kind) =>
            {
                asked.Add(disc.Canonical);
                return kind == OplArtKind.Cover ? TinyImages.Png((1, 2, 3), (4, 5, 6)) : null;
            },
        };
        await Ps2Tests.Connect(app);
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        var list = List(page.Games, null, page, rows => page.SetPicked([.. rows.Cast<ArtworkRow>()]));
        Assert.Equal(("_Download artwork", "_Send to PS2", true), (page.DownloadLabel, page.SendLabel, page.CanWork));

        async Task Press(ICommand button, string begins)
        {
            await Ui.Until(() => page.IsIdle && app.Main.BayTurn.Holder is null);
            button.Execute(null);
            await Ui.Until(() => page.IsIdle && page.Status.Headline.StartsWith(begins, StringComparison.Ordinal));
        }

        page.Find.Text = "tekken";
        Assert.Equal(("_Download artwork (2)", "_Send to PS2 (2)", "2 OF 12 GAMES · 0 WITH ARTWORK"), (page.DownloadLabel, page.SendLabel, page.Summary));
        await Press(page.DownloadCommand, "Found artwork for 2 games");
        Assert.Equal(["SLUS-20007", "SLUS-20008"], asked.Order());

        // All have a picture now; sent are only those of the games shown, and Send stays the next step for the others.
        page.Find.Clear();
        await Press(page.DownloadCommand, "Found artwork for 10 games");
        page.Find.Text = "tekken";
        await Press(page.SendCommand, "Sent");
        Assert.Equal(["SLUS_200.07_COV.png", "SLUS_200.08_COV.png"], Pictures(ps2));
        Assert.True(page.SendIsPrimary);

        // One of them selected: that one alone, until it is hidden.
        list.SelectedItem = page.Games.Single(game => game.Title == "Tekken 5");
        Assert.Equal("_Send to PS2 (1)", page.SendLabel);
        page.Find.Text = "xiii";
        Assert.Equal((0, "_Send to PS2 (1)"), (list.SelectedItems.Count, page.SendLabel));
        await Press(page.SendCommand, "Sent");
        Assert.Equal(["SLUS_200.07_COV.png", "SLUS_200.08_COV.png", "SLUS_200.11_COV.png"], Pictures(ps2));

        page.SetPicked([.. page.Games]);
        Assert.Equal("_Send to PS2 (1)", page.SendLabel);

        // Nothing found, nothing to do it for: both are off, and do nothing.
        page.Find.Text = "gran turismo";
        Assert.False(page.CanWork);
        asked.Clear();
        page.DownloadCommand.Execute(null);
        await Ui.Idle();
        Assert.True(page.IsIdle);
        Assert.Empty(asked);
    });

    [Fact]
    public Task AnotherDriveOrPs2ShowsAllItsGames() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Twelve(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host), x);
        TestApp.GameOn(x, "SLUS_200.01", "One");
        await Ps2Tests.Connect(app);
        app.Main.Installed.Find.Text = "tekken";
        app.Main.Artwork.Find.Text = "tekken";
        app.Main.Target.Refresh();
        await Ui.Idle();
        Assert.Equal("tekken", app.Main.Installed.Find.Text);
        await app.Pick(x);
        Assert.Equal((string.Empty, string.Empty), (app.Main.Installed.Find.Text, app.Main.Artwork.Find.Text));
    });

    [Fact]
    public Task TheBoxesKeys() => Ui.Run(() =>
    {
        var box = new FindBox { Text = "kh" };
        var went = new List<string>();
        box.ToList += (_, _) => went.Add("list");
        box.ToFirst += (_, _) => went.Add("first");
        Assert.True(box.Press(Key.Down, ModifierKeys.None));
        Assert.True(box.Press(Key.Enter, ModifierKeys.None));
        Assert.True(box.Press(Key.Escape, ModifierKeys.None));
        Assert.Equal((string.Empty, "first, first"), (box.Text, string.Join(", ", went)));
        Assert.True(box.Press(Key.Escape, ModifierKeys.None));
        Assert.Equal("list", went[^1]);
        Assert.False(box.Press(Key.A, ModifierKeys.None));
        Assert.False(box.Press(Key.Enter, ModifierKeys.Control));
        Assert.Equal(3, went.Count);
    });

    // By the app's own styles: the cross shows with the first letter and empties the box, and the bar has the box before its amber button, or on
    // a row more where the buttons leave it no room.
    [Fact]
    public Task TheBoxHasItsCrossAndItsPlaceInTheBar() => Ui.AtEach(() =>
    {
        var themes = Application.Current.Resources.MergedDictionaries;
        try
        {
            foreach (var theme in "Dark Type Shapes Controls".Split(' '))
            {
                themes.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/LoadoutPS2;component/Themes/" + theme + ".xaml") });
            }

            var box = new FindBox { MinWidth = 96, MaxWidth = 180 };
            var (remove, give, connect) = (new Button { Width = 90 }, new Button { Width = 180, Margin = new Thickness(8, 0, 0, 0) }, new Button { Width = 130 });
            CommandBarPanel.SetIsBox(box, true);
            DockPanel.SetDock(connect, Dock.Right);
            var bar = Ui.At(new CommandBarPanel { Children = { connect, remove, give, box } });
            PageView.AsTheWindow(bar);
            (double Height, double X, double Width) At(double width)
            {
                bar.Measure(new Size(width, double.PositiveInfinity));
                bar.Arrange(new Rect(0, 0, width, bar.DesiredSize.Height));
                bar.UpdateLayout();
                return (bar.DesiredSize.Height, box.TranslatePoint(default, bar).X, box.ActualWidth);
            }

            Placed((32, 712 - 130 - 8 - 180, 180), At(712));
            Placed((72, 90 + 16, 176), At(420));
            Placed((72, 330 - 134, 134), At(330));

            // By the pixel: every edge is on a whole one of the display's.
            static void Placed((double Height, double X, double Width) where, (double Height, double X, double Width) it) =>
                Assert.True(Math.Abs(where.Height - it.Height) < 1 && Math.Abs(where.X - it.X) < 1 && Math.Abs(where.Width - it.Width) < 1, it + " and not " + where);

            var cross = (System.Windows.Controls.Button)box.Template.FindName("PART_Clear", box);
            Assert.Equal(Visibility.Collapsed, cross.Visibility);
            box.Text = "kh";
            Assert.Equal(Visibility.Visible, cross.Visibility);
            cross.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal((string.Empty, Visibility.Collapsed), (box.Text, cross.Visibility));
        }
        finally
        {
            themes.Clear();
        }
    });

    // A list as the window has it: the view of the page's collection, its selected row bound, and each change of the selection told to the page.
    private static ListView List(IEnumerable games, string? selected, object page, Action<IList> select)
    {
        var list = new ListView { SelectionMode = SelectionMode.Extended, ItemsSource = games };
        if (selected is not null)
        {
            list.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding(selected) { Source = page, Mode = BindingMode.TwoWay });
        }

        list.SelectionChanged += (_, _) => select(list.SelectedItems);
        return list;
    }

    // What the page's buttons act on.
    private static int Selected(object page) => ((Array)Private.Get(page, "_selection")!).Length;

    private static string Id(int i) => "SLUS_200." + (i + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    private static FakeLoadoutBay Twelve(out string host)
    {
        var ps2 = Ps2Tests.Ps2(out host);
        ps2.Games = [.. Titles.Select((title, i) => ("PP.SLUS-200" + Id(i)[^2..] + ".HDL." + title.Replace(' ', '_'), BayGameTests.Synthetic(title, Id(i))))];
        return ps2;
    }

    private static string Named(TestApp app, string id, string name)
    {
        var file = Path.Combine(app.Made("Images"), name);
        File.WriteAllBytes(file, TestApp.Disc(id));
        return file;
    }

    private static string[] Cards(DriveTarget drive) =>
        Directory.Exists(Path.Combine(drive.Root, "VMC")) ? Directory.GetFiles(Path.Combine(drive.Root, "VMC"), "*.bin") : [];

    private static string[] Pictures(FakeLoadoutBay ps2) => [.. ps2.Files.Keys.Where(file => file.Folder == BayFolder.Art).Select(file => file.Name).Order(StringComparer.Ordinal)];
}
