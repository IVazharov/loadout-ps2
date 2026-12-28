using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Loadout.App.Controls;
using Loadout.Bay;
using Loadout.Drives;
using Loadout.Library;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// Installed Games' list and its GAME DETAILS, on the PS2 and on a drive: the modes and the transfer are those OPL goes by, its settings file's, in
/// both; and the page as the window lays it out, at its smallest above all.
/// </summary>
public sealed class InstalledPageTests
{
    private const string Long = "Shin Megami Tensei: Persona 3 FES: The Journey and The Answer";

    // The list showed the header's modes, which OPL doesn't read, so a mode saved below it never came.
    [Fact]
    public Task AModeSavedInGameDetailsShowsInTheList() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        Assert.Equal(("–", "UDMA 4"), Shown(page, "One"));

        Select(page, "One");
        await Ui.Until(() => page.CanEditSettings);
        page.CompatibilityModes[2].IsSet = true;
        page.EditorDma = 2;
        page.SaveEditCommand.Execute(null);
        await Ui.Until(() => page.CanConnect && page.DetailsHelp == "Saved One.");
        Assert.Equal("$Compatibility=4\r\n$DMA=2\r\n", Encoding.ASCII.GetString(ps2.Files[(BayFolder.Cfg, "SLUS_200.01.cfg")]));
        Assert.Equal(("3", "MDMA 2"), Shown(page, "One"));
        Assert.Equal(("–", "UDMA 4"), Shown(page, "Two"));
    });

    // What another tool wrote into a game's header is nobody's setting: OPL doesn't read it.
    [Fact]
    public Task TheHeadersModesShowInNoColumn() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Games = [("PP.SLUS-20001.HDL.One", WithHeaderModes("One", "SLUS_200.01", 0b101)), .. ps2.Games.Skip(1)];
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        Assert.Equal(("–", "UDMA 4"), Shown(page, "One"));
        Select(page, "One");
        await Ui.Until(() => page.CanEditSettings);
        Assert.Equal("OPL has no settings for this game: no modes, UDMA 4. It carries modes 1, 3 from another tool, which OPL doesn't read.", page.DetailsHelp);
        Assert.Empty(Modes(page));
    });

    // While a game's settings are read, the grey boxes show what the list has for this game, or nothing: never those of the game selected before.
    [Fact]
    public Task WhileTheSettingsAreReadNoOtherGamesShow() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Cfg, "SLUS_200.01.cfg")] = Encoding.ASCII.GetBytes("$Compatibility=4\r\n$DMA=2\r\n");
        ps2.Files[(BayFolder.Cfg, "SLUS_200.02.cfg")] = Encoding.ASCII.GetBytes("$Compatibility=129\r\n");
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        Select(page, "One");
        await Ui.Until(() => page.CanEditSettings);
        Assert.Equal([3], Modes(page));
        Assert.Equal(2, page.EditorDma);

        using var held = new ManualResetEventSlim();
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandFileRead)
            {
                held.Wait(TimeSpan.FromSeconds(20));
            }
        };
        Select(page, "Two");
        Assert.False(page.CanEditSettings);
        Assert.Equal([1, 8], Modes(page));
        Assert.Equal(7, page.EditorDma);

        // The list doesn't know this one's, as where its file couldn't be read.
        var two = page.Games.Single(game => game.Title == "Two");
        page.Games[page.Games.IndexOf(two)] = two with { Opl = null };
        Select(page, "One");
        Select(page, "Two");
        Assert.Empty(Modes(page));
        Assert.Equal(-1, page.EditorDma);
        Assert.False(page.IsDirty);
        held.Set();
        await Ui.Until(() => page.CanEditSettings);
        Assert.Equal([1, 8], Modes(page));
        Assert.Equal(7, page.EditorDma);
        Assert.False(page.IsDirty);
        Assert.Equal(GamesTexts.ModesNeeded, page.DetailsHelp);
        Assert.Contains("(SLUS_200.02.cfg)", page.DetailsTip, StringComparison.Ordinal);
    });

    // Somebody set a mode on the TV since the last Connect: the panel shows it and says why the list doesn't.
    [Fact]
    public Task AModeSetOnTheTvSinceTheLastConnectIsSaid() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        ps2.Files[(BayFolder.Cfg, "SLUS_200.01.cfg")] = Encoding.ASCII.GetBytes("$Compatibility=4\r\n");
        Select(page, "One");
        await Ui.Until(() => page.CanEditSettings);
        Assert.Equal([3], Modes(page));
        Assert.Equal("Changed since the last Connect. This is what SLUS_200.01.cfg says now; Connect again shows it in the list.", page.DetailsHelp);
        Assert.Equal(("–", "UDMA 4"), Shown(page, "One"));
        await Ps2Tests.Connect(app);
        Assert.Equal(("3", "UDMA 4"), Shown(page, "One"));
    });

    // Modes, transfer and partition took so much room that the list scrolled sideways in the usual window. A long title gives way to the rest.
    [Fact]
    public Task TheListFitsTheSmallestWindow() => Ui.AtEach(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Games = [("PP.SLUS-20001.HDL.One", BayGameTests.Synthetic(Long, "SLUS_200.01")), .. ps2.Games.Skip(1)];
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        using var view = new PageView(app.Main.Installed, app.Main);
        var list = view.Named<ListView>("Installed games");
        Assert.Equal(["Art", "Disc ID", "Title", "Type", "Size", "Memory card"], Headers(list));
        Assert.Equal(0, Sideways(list));
        var title = Assert.Single(PageView.Under<TextBlock>(list), text => text.Text == Long);
        Assert.Equal(Long, title.ToolTip);
        Assert.InRange(Width(list, "title"), 280, 345);

        ShowColumn(list, "Modes", true);
        ShowColumn(list, "Transfer", true);
        view.LayOut();
        Assert.Equal(0, Sideways(list));
        Assert.InRange(Width(list, "title"), 120, 200);
    });

    // A layout from before: Partition was there, 500 wide. It is hidden once for everybody, and comes back as wide as it was.
    [Fact]
    public Task AnOldLayoutStartsWithoutThePartitionAndKeepsItsWidth() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var store = new UiStateStore(app.Database);
        store.Set("table.installed", """{"order":["art","discId","title","modes","transfer","type","size","memorycard","partition"],"widths":{"partition":500}}""");
        TableColumns.Store = store;
        try
        {
            using var view = new PageView(app.Main.Installed, app.Main);
            var list = view.Named<ListView>("Installed games");
            Assert.Equal(["Art", "Disc ID", "Title", "Type", "Size", "Memory card"], Headers(list));
            ShowColumn(list, "Partition", true);
            view.LayOut();
            Assert.Equal(["Art", "Disc ID", "Title", "Type", "Size", "Memory card", "Partition"], Headers(list));
            Assert.Equal(500, Width(list, "partition"));
        }
        finally
        {
            TableColumns.Store = null;
        }
    });

    // Ctrl+C has the columns shown, in both lists.
    [Fact]
    public Task CtrlCCopiesTheColumnsShown() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        using var view = new PageView(app.Main.Installed, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectAll();
        Assert.Equal("Disc ID\tTitle\tType\tSize\tMemory card\r\n", TableColumns.RowsText(list)[..(TableColumns.RowsText(list).IndexOf('\n') + 1)]);
        ShowColumn(list, "Partition", true);
        ShowColumn(list, "Modes", true);
        Assert.StartsWith("Disc ID\tTitle\tModes\tType\tSize\tMemory card\tPartition\r\nSLUS-20001\tOne\t–\t", TableColumns.RowsText(list), StringComparison.Ordinal);
        Assert.Contains(list.CommandBindings.OfType<CommandBinding>(), binding => binding.Command == ApplicationCommands.Copy);
    });

    // The first right-click on a row found Columns empty, and what belongs in it under the headers' Reset columns, which then did nothing: until
    // the menu opened, the list had the headers' menu.
    [Fact]
    public Task ColumnsIsFilledFromTheFirstRightClick() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        app.Main.Install.Add([app.Game("SLUS_200.05", "Five").SourceFile]);
        await Ui.Until(() => app.Main.Install.Items.Count == 1);
        foreach (var (page, columns) in new (object, string[])[] { (app.Main.Installed, ["Modes", "Transfer", "Partition"]), (app.Main.Install, InstallColumns) })
        {
            using var view = new PageView(page, app.Main);
            var list = Assert.Single(view.All<ListView>());
            for (var time = 0; time < 2; time++)
            {
                OpenMenu(list, list);
                var rows = list.ContextMenu!.Items.OfType<MenuItem>().ToList();
                Assert.Equal("_Columns", rows[^1].Header);
                Assert.Equal(columns, rows[^1].Items.OfType<MenuItem>().Select(item => (string)item.Header));
                Assert.All(rows.SkipLast(1), item => Assert.Empty(item.Items));
            }

            OpenMenu(list, PageView.Under<GridViewColumnHeader>(list).First(header => header.Column is not null));
            var headers = list.ContextMenu!.Items.OfType<MenuItem>().ToList();
            Assert.Equal(columns, headers.Where(item => item.IsCheckable && columns.Contains(item.Header)).Select(item => (string)item.Header));
            Assert.Empty(headers.Single(item => item.Header is "Reset columns").Items);
        }
    });

    // GAME DETAILS keeps its height: the title and the disc type on one row, OPL's settings on the next, the game's name on the disk in the heading.
    [Fact]
    public Task TheDetailsFitTheirPanel() => Ui.AtEach(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);

        // The longest a partition's name can be.
        const string Partition = "PP.SLUS-20001.HDL.WWWWWWWWWWWWWW";
        ps2.Games = [(Partition, BayGameTests.Synthetic(Long, "SLUS_200.01")), .. ps2.Games.Skip(1)];
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        Assert.Contains("Select a game to change its title or settings.", view.Texts);
        Assert.DoesNotContain("GAME DETAILS", view.Texts);
        var list = view.Named<ListView>("Installed games");
        var place = view.Place(list);

        list.SelectedItem = page.Games.Single(game => game.Title == Long);
        await Ui.Until(() => page.CanEditSettings);
        view.LayOut();
        Assert.Equal(place, view.Place(list));
        var line = Assert.Single(view.All<TextBlock>(), text => text.Text == "SLUS-20001 · Partition " + Partition);
        Assert.False(IsCut(line));
        Assert.Equal(GamesTexts.PartitionTip, line.ToolTip);

        var title = view.Named<TextBox>("Title");
        var type = view.Named<ComboBox>("Disc type");
        var modes = view.Named<ItemsControl>("Modes");
        var transfer = view.Named<ComboBox>("Transfer");
        var save = view.Button("_Save changes");
        Assert.InRange(title.ActualWidth, 370, 400);
        Assert.Equal((128, 128), (type.ActualWidth, transfer.ActualWidth));
        Assert.Equal(view.Place(type).Left, view.Place(transfer).Left);
        Assert.Equal(type.ActualHeight, transfer.ActualHeight);
        Assert.Equal(Middle(title), Middle(type), 1.0);
        var boxes = PageView.Under<CheckBox>(modes).ToList();
        Assert.Equal(8, boxes.Count);
        Assert.Single(boxes.Select(box => view.Place(box).Top).Distinct());
        Assert.True(view.Place(modes).Top >= view.Place(title).Bottom + 8);
        Assert.True(view.Place(save).Top >= view.Place(transfer).Bottom + 6, view.Place(transfer) + " " + view.Place(save));
        Assert.True(view.Place(save).Bottom <= view.Room.Height - 14);

        // Every line it can say stands in the two there are.
        var help = Assert.Single(view.All<TextBlock>(), text => text.Text == page.DetailsHelp);
        var plain = new OplModes(0, OplGameSettings.DefaultDma);
        foreach (var say in new[]
                 {
                     GamesTexts.SettingsRead("SLUS_200.01.cfg", true, plain, plain, 0), GamesTexts.SettingsRead("SLUS_200.01.cfg", true, plain, plain with { Modes = 4 }, 0),
                     GamesTexts.SettingsRead("SLUS_200.01.cfg", false, plain, plain with { Modes = 4 }, 0), GamesTexts.SettingsRead("SLUS_200.01.cfg", false, plain, plain, 0xFF),
                 })
        {
            var lines = TextProbe.Like(help).LinesOf(say, help.ActualWidth);
            Assert.True(lines <= 2, say + " takes " + lines + " lines at " + help.ActualWidth);
        }

        // What is off is greyed, a picker as every other control.
        Assert.Equal(Application.Current.FindResource("AppText"), transfer.Foreground);
        transfer.IsEnabled = false;
        Assert.Equal(Application.Current.FindResource("AppDisabled"), transfer.Foreground);

        // Tooltips say what they are for, also while they are off.
        Assert.Equal((GamesTexts.ModesTip, GamesTexts.TransferTip), (modes.ToolTip, transfer.ToolTip));
        Assert.Equal("Mode 3", boxes[2].ToolTip);
        Assert.All<DependencyObject>([modes, transfer, .. boxes], each => Assert.True(ToolTipService.GetShowOnDisabled(each)));
        Assert.Equal(["Title", "Disc type", "Modes", "Transfer", "_Undo changes", "_Save changes"], TabStops(view));

        double Middle(FrameworkElement each) => view.Place(each) is var place ? place.Top + (place.Height / 2) : 0;
    });

    // One that can't be changed is still named: its line may say that its partition has another name than it should.
    [Fact]
    public Task AnUnfinishedInstallIsNamedOverItsLine() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Games = [("PP.SLUS-20001.HDL.One", new byte[1024]), .. ps2.Games.Skip(1)];
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        list.SelectedItem = page.Games.Single(game => game.Incomplete);
        view.LayOut();
        Assert.False(page.CanEdit);
        Assert.Contains("GAME DETAILS", view.Texts);
        Assert.Contains("SLUS-20001 · Partition PP.SLUS-20001.HDL.One", view.Texts);
        Assert.Contains("An incomplete install can't be changed. Installing the game again replaces it.", view.Texts);
        Assert.DoesNotContain(view.All<InfoTip>(), tip => AutomationProperties.GetName(tip) == "More about game details");

        // With the others it is left out by itself, by its name.
        list.SelectAll();
        view.LayOut();
        Assert.Contains("2 games · Not for Game SLUS-20001.", view.Texts);
        Assert.DoesNotContain(view.Texts, text => text.Contains("Partition", StringComparison.Ordinal));
    });

    // The same page with a drive picked: the file is its partition.
    [Fact]
    public Task ADrivesListAndItsDetailsAreTheSame() => Ui.AtEach(async () =>
    {
        var drive = TestApp.Drive("GAMES", 0x5A3C1E07);
        var title = Long.Replace(":", " -", StringComparison.Ordinal);
        TestApp.GameOn(drive, "SLUS_200.01", title);
        TestApp.GameOn(drive, "SLUS_200.02", "Two");
        using var app = new TestApp(drive);
        await app.Pick(drive);
        var page = app.Main.DriveGames;
        await Ui.Until(() => page.Games.Count == 2);
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Installed games");
        Assert.Equal(["Art", "Disc ID", "Title", "Type", "Size"], Headers(list));
        Assert.Equal(0, Sideways(list));
        Assert.Equal(title, Assert.Single(PageView.Under<TextBlock>(list), text => text.Text == title).ToolTip);
        Assert.Contains(list.CommandBindings.OfType<CommandBinding>(), binding => binding.Command == ApplicationCommands.Copy);
        OpenMenu(list, list);
        var columns = list.ContextMenu!.Items.OfType<MenuItem>().Last();
        Assert.Equal(("_Columns", "File"), (columns.Header, Assert.Single(columns.Items.OfType<MenuItem>()).Header));

        var place = view.Place(list);
        list.SelectedItem = page.Games.Single(game => game.Title == title);
        view.LayOut();
        Assert.Equal(place, view.Place(list));
        var line = Assert.Single(view.All<TextBlock>(), text => text.Text == "DVD\\SLUS_200.01." + title + ".iso");
        Assert.Equal(line.Text, line.ToolTip);
        Assert.Equal(["Title", "Modes", "_Undo changes", "_Save changes"], TabStops(view));
        var modes = view.Named<ItemsControl>("Modes");
        Assert.True(view.Place(modes).Top >= view.Place(view.Named<TextBox>("Title")).Bottom + 8);
        Assert.Single(PageView.Under<CheckBox>(modes).Select(box => view.Place(box).Top).Distinct());
    });

    private static readonly string[] InstallColumns = ["Media", "Installation", "Duplicate"];

    private static List<string> Headers(ListView list) => [.. ((GridView)list.View).Columns.Select(column => (string)column.Header)];

    private static double Width(ListView list, string id) => ((GridView)list.View).Columns.Single(column => TableColumns.GetId(column) == id).ActualWidth;

    private static double Sideways(ListView list) => PageView.Under<ScrollViewer>(list).First(viewer => viewer.Name.Length == 0 || viewer.TemplatedParent == list).ScrollableWidth;

    // By the headers' menu, as a person does it.
    private static void ShowColumn(ListView list, string header, bool show)
    {
        OpenMenu(list, PageView.Under<GridViewColumnHeader>(list).First(each => each.Column is not null));
        var item = list.ContextMenu!.Items.OfType<MenuItem>().Single(each => each.IsCheckable && each.Header is string text && text == header);
        item.IsChecked = show;
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    // A right-click there, but for the menu's window.
    private static void OpenMenu(ListView list, UIElement at)
    {
        var args = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null, [at, true], null)!;
        args.RoutedEvent = ContextMenuService.ContextMenuOpeningEvent;
        at.RaiseEvent(args);
        Assert.NotNull(list.ContextMenu);
    }

    private static bool IsCut(TextBlock text) => TextProbe.Like(text).WidthOf(text.Text) > text.ActualWidth + 0.5;

    // The details panel's fields and buttons by their place in the order of Tab, which goes round in the panel itself.
    private static List<string> TabStops(PageView view)
    {
        var title = view.Named<TextBox>("Title");
        var panel = Assert.Single(view.All<DockPanel>(), each => KeyboardNavigation.GetTabNavigation(each) == KeyboardNavigationMode.Local && each.IsAncestorOf(title));
        return [.. PageView.Under<FrameworkElement>(panel)
            .Where(each => KeyboardNavigation.GetTabIndex(each) != int.MaxValue)
            .OrderBy(KeyboardNavigation.GetTabIndex)
            .Select(each => AutomationProperties.GetName(each) is { Length: > 0 } name ? name : (string)((Button)each).Content)];
    }

    private static (string Modes, string Transfer) Shown(InstalledGamesViewModel page, string title)
    {
        var row = page.Games.Single(game => game.Title == title);
        return (row.ModesLabel, row.TransferLabel);
    }

    private static void Select(InstalledGamesViewModel page, params string[] titles)
    {
        var rows = titles.Select(title => page.Games.Single(game => game.Title == title)).ToList();
        page.SelectedGame = rows.FirstOrDefault();
        page.SetSelection(rows);
    }

    private static int[] Modes(InstalledGamesViewModel page) => [.. page.CompatibilityModes.Where(mode => mode.IsSet).Select(mode => int.Parse(mode.Label, System.Globalization.CultureInfo.InvariantCulture))];

    private static byte[] WithHeaderModes(string title, string startup, byte modes)
    {
        var header = BayGameTests.Synthetic(title, startup);
        header[169] = modes;
        return header;
    }
}
