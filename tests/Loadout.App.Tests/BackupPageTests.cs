using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Loadout.App.Controls;
using Loadout.Discs;
using Loadout.Persistence;
using Loadout.Vmc;

namespace Loadout.App;

/// <summary>
/// Back up discs as the window lays it out: one line of one height says how new copies are kept and what an install from the page adds, each with a
/// menu to change it, and in the smallest window everything under the status can be reached.
/// </summary>
public sealed class BackupPageTests
{
    // Two rows of pickers and ticks stood here, whatever the page did. What an install adds is said only while something installs or could, and its
    // coming moves nothing: a list that jumps as a copy is selected is clicked beside the next one.
    [Fact]
    public Task TheLineIsOneHeightAndItsRightHalfMovesNothing() => Ui.AtEach(() =>
    {
        using var app = App();
        app.Backup("SLUS_200.01", "First");
        app.Backup("SLUS_200.02", "Second");
        app.Backup("SLUS_200.03", "Third", half: true);
        var page = app.Main.Backup;
        page.RefreshList();
        using var view = new PageView(page, app.Main);
        var list = view.Named<ListView>("Backed-up discs");
        var status = view.All<StatusPanel>().Single();
        list.UnselectAll();
        view.LayOut();
        var (atList, atStatus, atFolder) = (view.Place(list), view.Place(status), view.Place(view.Button("Open _folder")));
        void Stands(bool installs)
        {
            view.LayOut();
            Assert.Equal((atList, atStatus, atFolder), (view.Place(list), view.Place(status), view.Place(view.Button("Open _folder"))));
            Assert.Contains("NEW COPIES", view.Texts);
            Assert.Contains("DVDs as CHD, CDs as BIN/CUE", view.Texts);
            Assert.Equal(installs, view.Texts.Contains("INSTALLS"));
            Assert.Equal(installs, view.Texts.Contains("Artwork, check"));
            Assert.Equal(installs ? 2 : 1, Changes(view).Count);
            Assert.All(Changes(view), button => Assert.InRange(view.Place(button).Top, 0, view.Place(status).Top - 12));
        }

        Stands(installs: false);
        list.SelectedItems.Add(Row(page, "First"));
        Stands(installs: true);
        list.SelectedItems.Add(Row(page, "Second"));
        Stands(installs: true);
        list.UnselectAll();
        list.SelectedItems.Add(Row(page, "Third"));
        Stands(installs: false);
        page.AlsoInstall = true;
        Stands(installs: true);
        page.AlsoInstall = false;
        Stands(installs: false);
        Assert.Equal(12 + 32 + 8, atStatus.Top - Bottom(view, "_Back up this disc"));
        Assert.DoesNotContain(view.All<InfoTip>(), _ => true);
        Assert.Equal(BackupTexts.KeepGoingTip, Tick(view, "_Keep going").ToolTip);
        Assert.Equal("Installs each disc on the PS2 as it is copied, with what INSTALLS below says. If the disc has a weak area, the finished copy is installed instead.", Tick(view, "Also _install on PS2").ToolTip);
    });

    // The two signs beside the ticks made Also install fall to a second row as a copy began, and the page jump under the mouse.
    [Fact]
    public Task WhileItCopiesTheButtonsStayOnOneRow() => Ui.AtEach(async () =>
    {
        using var app = App();
        var page = app.Main.Backup;
        app.Backup("SLUS_200.01", "First", TestApp.Disc("SLUS_200.01", 1200), half: true);
        page.RefreshList();
        using var hold = BackupTests.Hold(app);
        await BackupTests.PutIn(app);
        using var view = new PageView(page, app.Main);
        var before = view.Place(view.All<StatusPanel>().Single());
        page.BackUpCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld && page.CanPauseToClean);
        view.LayOut();
        FrameworkElement[] bar = [Tick(view, "_Keep going"), Tick(view, "Also _install on PS2"), view.Button("_Stop"), view.Button("_Pause to clean the disc"), view.Button("_Resume this disc")];
        for (var i = 1; i < bar.Length; i++)
        {
            Assert.True(view.Place(bar[i]).Left >= view.Place(bar[i - 1]).Right + 8, i + ": " + view.Place(bar[i - 1]) + " " + view.Place(bar[i]));
            Assert.InRange(view.Place(bar[i]).Top - view.Place(bar[0]).Top, -8, 8);
        }

        Assert.True(view.Place(bar[^1]).Right <= view.Room.Width);
        Assert.Equal(before.Top, view.Place(view.All<StatusPanel>().Single()).Top);
        Assert.Equal(["Disc to back up", "_Keep going", "Also _install on PS2", "_Stop", "_Pause to clean the disc", "Back up _again", "_Resume this disc"], TabOrder(view));
        hold.LetGo();
        await BackupTests.Ended(app);
    });

    // At 960 x 640 with a disc in, the copies' buttons and the list stood outside the window: no Install, no Cancel install, and "Select its copy
    // below" couldn't be done.
    [Fact]
    public Task InTheSmallestWindowTheCopiesCanBeReached() => Ui.AtEach(async () =>
    {
        using var app = App();
        for (var i = 1; i < 9; i++)
        {
            app.Backup("SLUS_200.0" + i, "Game " + i);
        }

        var page = app.Main.Backup;
        page.RefreshList();
        await BackupTests.PutIn(app, "SLUS_200.99");
        using var view = new PageView(page, app.Main);
        var rest = Assert.Single(view.All<RestOfPage>());
        var list = view.Named<ListView>("Backed-up discs");
        Assert.True(page.HasMap);
        Assert.Equal(100, list.ActualHeight);
        Assert.True(rest.ScrollableHeight > 0);

        // Its bar stands in the page's margin: the rows keep the status' width.
        var bar = PageView.Under<System.Windows.Controls.Primitives.ScrollBar>(rest).First(each => each.TemplatedParent == rest);
        Assert.Equal(view.Place(view.All<StatusPanel>().Single()).Right, view.Place(list).Right);
        Assert.InRange(view.Place(bar).Left, view.Room.Width + 4, view.Room.Width + 24 - 12);
        rest.ScrollToEnd();
        view.LayOut();
        Assert.True(view.Place(list).Bottom <= view.Room.Height + 0.5, view.Place(list) + " in " + view.Room);
        Assert.True(view.Place(view.Button("Open _folder")).Top >= view.Place(rest).Top);

        // The wheel in the list turns the list; at its end the page.
        var inner = PageView.Under<ScrollViewer>(list).First();
        Wheel(list, up: false);
        view.LayOut();
        Assert.True(inner.VerticalOffset > 0);
        Assert.Equal(rest.ScrollableHeight, rest.VerticalOffset);
        inner.ScrollToTop();
        view.LayOut();
        Wheel(list, up: true);
        view.LayOut();
        Assert.True(rest.VerticalOffset < rest.ScrollableHeight);

        // A click on a row half in sight doesn't scroll the page under the mouse; the keyboard's way there does.
        rest.ScrollToTop();
        view.LayOut();
        var rows = Assert.Single(view.All<RestRows>());
        rows.MouseIsDown = () => true;
        list.BringIntoView();
        view.LayOut();
        Assert.Equal(0, rest.VerticalOffset);
        rows.MouseIsDown = () => false;
        list.BringIntoView();
        view.LayOut();
        Assert.True(rest.VerticalOffset > 0);

        // The usual window needs no scrolling, and shows four copies.
        view.Resize(1280, 800);
        Assert.Equal(0, rest.ScrollableHeight);
        Assert.InRange(list.ActualHeight, 160, 260);
        Assert.Equal(view.Room.Height, view.Place(list).Bottom, 1.0);
    });

    // Every pair of the two texts fits beside its label and its Change in the smallest window, a longer one with the short word for the card, whose
    // tooltip has the whole; a little wider it is said whole.
    [Fact]
    public Task TheLineFitsTheSmallestWindow() => Ui.AtEach(() =>
    {
        using var app = App();
        var page = app.Main.Backup;
        page.AlsoInstall = true;
        using var view = new PageView(page, app.Main);
        foreach (var (dvd, cd) in new[] { (CopyFormats.Chd, CopyFormats.BinCue), (CopyFormats.Iso, CopyFormats.BinCue), (CopyFormats.Chd, CopyFormats.Chd), (CopyFormats.Iso, CopyFormats.Chd) })
        {
            (page.Formats.DvdFormat, page.Formats.CdFormat, page.CardChoice) = (dvd, cd, 64);
            view.LayOut();
            foreach (var ways in new string[][] { ["DVDs as " + dvd + ", CDs as " + cd], ["Artwork, 64 MB memory card, check", "Artwork, 64 MB card, check"] })
            {
                var text = Assert.Single(view.All<TextBlock>(), each => ways.Contains(each.Text) && IsShown(each));
                var whole = TextProbe.Like(text).WidthOf(text.Text);
                Assert.True(text.ActualWidth >= whole - 0.5, text.Text + " is cut: " + text.ActualWidth + " of " + whole);
            }

            Assert.True(view.Place(Changes(view)[1]).Right <= view.Room.Width);
            Assert.StartsWith("Artwork, 64 MB memory card, check. What Also install and Install on PS2 on this page add", page.AddsNarrowTip, StringComparison.Ordinal);
        }

        view.Resize(1020, 640);
        Assert.True(IsShown(Assert.Single(view.All<TextBlock>(), each => each.Text == "Artwork, 64 MB memory card, check")));
        Assert.False(IsShown(Assert.Single(view.All<TextBlock>(), each => each.Text == "Artwork, 64 MB card, check")));
    });

    // Choosing the ticked one unticked it, as WPF does, and then the menu said neither.
    [Fact]
    public Task TheTickedChoiceStaysTickedAndAsksNothing() => Ui.Run(async () =>
    {
        using var app = App();
        app.Backup("SLUS_200.01", "First");
        app.Backup("SLUS_200.02", "Second");
        var page = app.Main.Backup;
        page.RefreshList();
        using var view = new PageView(page, app.Main);
        var menu = Menu(view, 0);
        Assert.Equal(["Keep a _DVD as CHD, about 40% smaller", "Keep a D_VD as ISO, as read from the disc", "Keep a _CD as BIN/CUE, as read from the disc", "Keep a CD as C_HD, smaller"], menu.Items.OfType<MenuItem>().Select(item => (string)item.Header));
        Assert.Equal([true, false, true, false], Ticked(menu));
        Choose(menu, 0);
        Choose(menu, 2);
        await Ui.Idle();
        Assert.Equal([true, false, true, false], Ticked(menu));
        Assert.Empty(app.Questions);
        Assert.Equal((CopyFormats.Chd, CopyFormats.BinCue), (page.Formats.DvdFormat, page.Formats.CdFormat));

        // The other of the pair: it counts at once, the line says so, and nothing is asked where no copy is kept the other way.
        Choose(menu, 3);
        await Ui.Idle();
        Assert.Equal([true, false, false, true], Ticked(menu));
        Assert.Equal("DVDs as CHD, CDs as CHD", page.KeptLine);
        Assert.Equal("Change how new copies are kept: DVDs as CHD, CDs as CHD", AutomationProperties.GetName(Changes(view)[0]));
        Assert.Empty(app.Questions);
        Choose(menu, 1);
        await Ui.Idle();
        Assert.Equal([false, true, false, true], Ticked(menu));
        Assert.Empty(app.Questions);
        Assert.Equal(new BackupFormats(DvdAsChd: false, CdAsChd: true), app.SettingsStore.Load().BackupFormats);

        // The two there are ISOs: back to CHD asks about them, and says where to do it later.
        Choose(menu, 0);
        await Ui.Until(() => app.Questions.Count > 0);
        var question = Assert.Single(app.Questions);
        Assert.Equal("Also convert the 2 DVD copies kept as ISO?", question.Title);
        Assert.EndsWith(" Later: select them, then More ▾, Convert to CHD.", question.Body, StringComparison.Ordinal);
    });

    // The three ticks and the card's size, in their menu: the ticks keep it open, a size closes it, and None is the tick off.
    [Fact]
    public Task TheInstallsMenuIsTheTicksThereWere() => Ui.Run(() =>
    {
        using var app = App();
        var page = app.Main.Backup;
        page.AlsoInstall = true;
        using var view = new PageView(page, app.Main);
        var menu = Menu(view, 1);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Send each game's _artwork", "_Check each game after installing", "_Memory card for each game: none"], items.Select(item => (string)item.Header));
        Assert.Equal([true, true, false], items.Select(item => item.StaysOpenOnClick));
        Assert.Equal([true, true, false], items.Select(item => item.IsChecked));
        Assert.All(items, item => Assert.False(string.IsNullOrEmpty((string)item.ToolTip)));
        Choose(menu, 0);
        Assert.False(page.Ticks.SendArtwork);
        Assert.Equal("Check", page.AddsLine);
        Choose(menu, 1);
        Assert.Equal("The game alone", page.AddsLine);
        Assert.Equal("Change what installs from this page add: the game alone", AutomationProperties.GetName(Changes(view)[1]));

        var sizes = items[2].Items.OfType<MenuItem>().ToList();
        Assert.Equal(["_None", .. VmcImage.Sizes.Select(size => "_" + size + " MB")], sizes.Select(item => (string)item.Header));
        Assert.All(sizes, item => Assert.False(item.StaysOpenOnClick));
        Assert.Equal([true, false, false, false, false], sizes.Select(item => item.IsChecked));
        Private.Call(sizes[2], "OnClick");
        Assert.Equal([false, false, true, false, false], sizes.Select(item => item.IsChecked));
        Assert.Equal("_Memory card for each game: 16 MB", items[2].Header);
        Assert.Equal("16 MB memory card", page.AddsLine);
        Assert.Equal(new InstallOptions(SendArtwork: false, MemoryCards: true, MemoryCardSize: 16, Check: false), page.Ticks.Options);

        // None keeps the size for the next time, and the other page's ticks are its own.
        Private.Call(sizes[0], "OnClick");
        Private.Call(sizes[0], "OnClick");
        Assert.Equal([true, false, false, false, false], sizes.Select(item => item.IsChecked));
        Assert.Equal(new InstallOptions(SendArtwork: false, MemoryCards: false, MemoryCardSize: 16, Check: false), page.Ticks.Options);
        Assert.Equal(new InstallOptions(SendArtwork: false), app.Main.Install.Ticks.Options);
    });

    // "The copy under way too", as the line's tooltip says: a change while a disc is copied holds for that copy.
    [Fact]
    public Task AFormatChangedDuringACopyHoldsForThatCopy() => Ui.Run(async () =>
    {
        using var app = App();
        var page = app.Main.Backup;
        using var hold = BackupTests.Hold(app);
        await BackupTests.PutIn(app);
        using var view = new PageView(page, app.Main);
        page.BackUpCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld);
        view.LayOut();
        Assert.All(Changes(view), button => Assert.True(button.IsEnabled));
        Choose(Menu(view, 0), 1);
        hold.LetGo();
        await BackupTests.Ended(app);
        await Ui.Until(() => page.Writes.Count == 0);
        Assert.Equal("ISO", Assert.Single(page.Backups).FormatLabel);
    });

    // With the page as somebody gets it: DVDs as CHD, artwork and the check.
    private static TestApp App() => new(before => before.SettingsStore.Save(before.SettingsStore.Load() with { BackupPage = InstallOptions.Defaults, BackupFormats = BackupFormats.Defaults }));

    private static BackupRow Row(BackupViewModel page, string name) => page.Backups.Single(row => row.Name == name);

    private static CheckBox Tick(PageView view, string label) => Assert.Single(view.All<CheckBox>(), tick => tick.Content as string == label);

    private static double Bottom(PageView view, string label) => view.Place(view.Button(label)).Bottom;

    // Of a text's two forms (FirstThatFits), the one with room.
    private static bool IsShown(TextBlock text) => System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(text).Width > 0;

    // The line's buttons, NEW COPIES' first.
    private static List<Button> Changes(PageView view) => [.. view.All<Button>().Where(button => AutomationProperties.GetName(button).StartsWith("Change ", StringComparison.Ordinal))];

    // A Change's menu, filled as its click fills it, but for the window it opens in.
    private static ContextMenu Menu(PageView view, int change)
    {
        var button = Changes(view)[change];
        button.ContextMenu!.DataContext = button.DataContext;
        return button.ContextMenu;
    }

    private static List<bool> Ticked(ContextMenu menu) => [.. menu.Items.OfType<MenuItem>().Select(item => item.IsChecked)];

    private static void Choose(ContextMenu menu, int item) => Private.Call(menu.Items.OfType<MenuItem>().ElementAt(item), "OnClick");

    private static void Wheel(ListView list, bool up)
    {
        var row = PageView.Under<ListViewItem>(list).First();
        foreach (var wheel in new[] { UIElement.PreviewMouseWheelEvent, UIElement.MouseWheelEvent })
        {
            var args = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, up ? 120 : -120) { RoutedEvent = wheel };
            row.RaiseEvent(args);
            if (args.Handled)
            {
                return;
            }
        }
    }

    // The command bar's controls, also those hidden now, by their place in the order of Tab.
    private static List<string> TabOrder(PageView view)
    {
        var bar = view.All<CommandBarPanel>().First();
        Assert.Equal(KeyboardNavigationMode.Local, KeyboardNavigation.GetTabNavigation(bar));
        return [.. bar.Children.OfType<Control>().OrderBy(control => control.TabIndex).Select(control => (control as ContentControl)?.Content as string ?? AutomationProperties.GetName(control))];
    }
}
