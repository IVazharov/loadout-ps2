using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Fakes;
using Loadout.Files;

namespace Loadout.App;

/// <summary>What the window tests of 25 December found cut, crowded out or untrue at the smallest window, 960 x 640: each page laid out there, without a window.</summary>
public sealed class SmallWindowTests
{
    private const string OneLine = "No save of Quake III - Revolution on the PS2's memory cards";

    // The news takes a line or two over the list; the saves are what the tab is for.
    [Theory]
    [InlineData("")]
    [InlineData("It's in Documents\\PS2 Saves, with the backups of the other cards. Restore… puts it back on memory card 1, also when it is no longer on it.")]
    public Task TheMemoryCardsTabShowsThreeSavesUnderItsNews(string detail) => Ui.AtEach(async () =>
    {
        using var ps2 = Saves(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        using var view = await CardsUnderNews(app, detail);
        var list = SaveList(view, app);
        var rows = PageView.Under<ScrollContentPresenter>(list).Single(each => PageView.Under<ListViewItem>(each).Any());
        var room = view.Place(rows);
        var whole = PageView.Under<ListViewItem>(rows).Count(row => PageView.Under<TextBlock>(row).Select(view.Place).All(text => text.Top >= room.Top && text.Bottom <= room.Bottom));
        Assert.True(whole >= 3, whole + " saves can be read whole in " + room.Height + " px.");

        // More saves than fit bring a scroll bar beside them, never one under them.
        var scroller = PageView.Under<ScrollViewer>(list).First();
        Assert.Equal((Visibility.Visible, 0), (scroller.ComputedVerticalScrollBarVisibility, scroller.ScrollableWidth));
    });

    // The arrow over the column the saves are sorted by, also after a change of theme, here or on Settings.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task AChangeOfThemeKeepsTheArrowOverTheSaves(bool onAnotherPage, bool pressed) => Ui.Run(async () =>
    {
        using var ps2 = Saves(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        using var view = await CardsUnderNews(app, string.Empty);
        if (pressed)
        {
            GameColumnSort.Sort(SaveList(view, app), ((GridView)SaveList(view, app).View).Columns.Single(column => (string)column.Header == "Size"));
            view.LayOut();
        }

        Assert.Equal([pressed ? "Size" : "Name"], Arrows());
        if (onAnotherPage)
        {
            view.Show(app.Main.Settings);
        }

        view.ChangeTheme("Light");
        if (onAnotherPage)
        {
            view.Show(app.Main.Setup);
        }

        await Ui.Idle();
        view.LayOut();

        // It failed once in many runs, where the test before had chosen a theme on Settings, which stayed (Ui.Run takes it away now). It was seen
        // the arrow missing once: what stands there then is said.
        Assert.True(Arrows() is [var sorted] && sorted == (pressed ? "Size" : "Name"), string.Join("; ", PageView.Under<GridViewColumnHeader>(SaveList(view, app)).Where(header => header.Column is not null)
            .Select(header => header.Column.Header + " " + Controls.TableColumns.GetSortDirection(header.Column) + (header.Template?.FindName("Chevron", header) is System.Windows.Shapes.Path arrow
                ? " " + arrow.Visibility + " " + arrow.Fill : " no arrow"))) + "; the rows by " + app.Main.Setup.MemoryCards.Saves.SortPath + ", " + Application.Current.FindResource("AppAccent"));

        // Each in the colour of the theme there is now.
        List<string> Arrows() => [.. PageView.Under<GridViewColumnHeader>(SaveList(view, app))
            .Where(header => header.Template.FindName("Chevron", header) is System.Windows.Shapes.Path { Visibility: Visibility.Visible, Data: not null } arrow
                && arrow.Fill is System.Windows.Media.SolidColorBrush fill && fill.Color == ((System.Windows.Media.SolidColorBrush)Application.Current.FindResource("AppAccent")).Color).Select(header => (string)header.Column.Header)];
    });

    // A PS2 that is off is said in the status; under the game, what that means for it, whole.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ThePs2OffLeavesNothingToAskAndNothingCut(bool connectsAgain) => Ui.AtEach(async () =>
    {
        var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var page = app.Main.Installed;
        ps2.Dispose();
        if (connectsAgain)
        {
            page.ConnectCommand.Execute(null);
            await Ui.Until(() => page.CanConnect && page.Status.Kind == StatusKind.Error);
        }

        using var view = await GameSelected(app);
        Assert.True(page.DetailsHelpIsError);
        Whole(view, page.DetailsHelp);

        var asked = app.Questions.Count;
        Assert.False(page.CanRemove);
        Assert.Contains("didn't answer", page.RemoveTip, StringComparison.Ordinal);
        page.RemoveCommand.Execute(null);
        await Ui.Idle();
        Assert.Equal(asked, app.Questions.Count);

        // Once it is on again, or another one answers, games are removed as ever.
        using var on = Ps2Tests.Ps2(out var there, connectsAgain ? host : null);
        app.Main.Settings.Host = there;
        await Ps2Tests.Connect(app);
        page.SetSelection([page.Games[0]]);
        Assert.True(page.CanRemove);
        Assert.DoesNotContain("didn't answer", page.RemoveTip, StringComparison.Ordinal);
    });

    [Fact]
    public Task WhatTheFilesTabSaysOfAFolderIsWhole() => Ui.AtEach(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        using var view = await OplsFiles(app);
        Assert.Equal("OPL's own files. Games aren't here: they're on Installed Games.", app.Main.Setup.Files.Note!.Text);
        Whole(view, app.Main.Setup.Files.Note.Text);
    });

    // Names Loadout can't list are counted over the folder, with what they keep.
    [Fact]
    public Task WhatAFoldersHiddenNamesKeepIsWhole() => Ui.AtEach(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        using var view = await HiddenNames(ps2, app);
        var note = app.Main.Setup.Files.Note!.Text;
        Assert.EndsWith("this folder can't be deleted here.", note, StringComparison.Ordinal);
        Whole(view, note);
    });

    // A removal cut short: what comes next is said whole, and once; the long path of the copies comes after it, and "Show on this PC" leads there.
    [Fact]
    public Task WhatComesNextAfterACutRemovalIsWhole() => Ui.AtEach(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host, settings => settings with { FilesFolder = before.Made("PS2 Files") })) { Answer = _ => new QuestionAnswer(0, "") };
        using var view = await CutRemoval(ps2, app);
        var status = app.Main.Apps.Status;
        const string Next = "Connect again to see what's there.";
        Assert.Equal((1, StatusKind.Error), (status.Detail.Split("Connect again").Length - 1, status.Kind));
        Whole(view, status.Detail, status.Detail.IndexOf(Next, StringComparison.Ordinal) + Next.Length);
    });

    // Del in the queue: what was left alone is where the games were to go.
    [Fact]
    public Task WhatIsTakenOutOfTheQueueIsSaidOfItsTarget() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var app = new TestApp(x);
        var install = app.Main.Install;
        Remove("SLUS_200.05");
        Assert.Equal("Removed 1 game from the queue. Nothing was deleted on the PS2.", install.Status.Detail);
        await app.Pick(x);
        Remove("SLUS_200.06");
        Assert.Equal("Removed 1 game from the queue. Nothing was deleted on STICK (" + x.Letter + ").", install.Status.Detail);

        void Remove(string id)
        {
            var file = Path.Combine(app.Made("Images"), id + ".iso");
            File.WriteAllBytes(file, TestApp.Disc(id));
            Private.Call(install, "PutInQueue", app.Game(id, "Game"));
            install.SetSelection([.. install.Items]);
            install.RemoveCommand.Execute(null);
        }
    });

    // --- The scenes, which the pictures are drawn of too ---

    internal static FakeLoadoutBay Saves(out string host)
    {
        var ps2 = Ps2Tests.Ps2(out host);
        var card = new FakeCard();
        string[] names = ["BASLUS-20035BGDA", "BASLUS-20675BGDA2S0", "BASLUS-20062GTA30", "BASLUS-20312-FFX", "BASLUS-21005KH2S00", "BASLUS-20484DMC3"];
        foreach (var (name, i) in names.Select((name, i) => (name, i)))
        {
            card.WithFolder(name, new DateTime(2026, 10, 16 + i, 13, 23, 0, DateTimeKind.Utc)).WithFile(name + "/icon.sys", new byte[964]).WithFile(name + "/" + name, new byte[60_000 + (40_000 * i)]);
        }

        ps2.Cards[0] = card;
        return ps2;
    }

    internal static async Task<PageView> CardsUnderNews(TestApp app, string detail, string theme = "Dark", bool framed = false)
    {
        await Ps2Tests.Connect(app);
        var setup = app.Main.Setup;
        app.Main.SelectedPage = app.Main.Pages[5];
        setup.ShowsCardsTab = true;
        await Ui.Until(() => setup.MemoryCards.SelectedCard is not null && setup.MemoryCards.Saves.Count == 6 && setup.IsIdle && app.Main.BayTurn.Holder is null);
        setup.Show(setup.MemoryCards, detail.Length == 0 ? PageStatus.Idle(OneLine, string.Empty) : PageStatus.Ok("1 save backed up", detail));
        var view = new PageView(setup, app.Main, 960, 640, theme, framed);
        Low(view);
        return view;
    }

    // The window's height decides it in the app.
    internal static void Low(PageView view)
    {
        var low = (DependencyPropertyKey)typeof(SaveListPanel).GetField("IsLowKey", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        view.All<SaveListPanel>().Single().SetValue(low, true);
        view.LayOut();
    }

    internal static async Task<PageView> GameSelected(TestApp app, string theme = "Dark", bool framed = false)
    {
        var page = app.Main.Installed;
        var view = new PageView(page, app.Main, 960, 640, theme, framed);
        var list = view.Named<ListView>("Installed games");
        list.SelectedItem = null;
        await Ui.Idle();
        list.SelectedItem = page.Games[0];
        await Ui.Until(() => page.DetailsHelp.Length > 0 && !page.DetailsHelp.StartsWith("Reading", StringComparison.Ordinal));
        view.LayOut();
        return view;
    }

    internal static async Task<PageView> OplsFiles(TestApp app, string theme = "Dark", bool framed = false)
    {
        var tab = await Ps2Tests.OpenFiles(app);
        tab.Open(tab.Rows.OfType<PlaceItem>().Single(item => item.Row.Name == "+OPL"), byKey: false);
        await Ui.Until(() => tab.HasNote && tab.ShowsFolder && app.Main.BayTurn.Holder is null);
        return new PageView(app.Main.Setup, app.Main, 960, 640, theme, framed);
    }

    internal static async Task<PageView> HiddenNames(FakeLoadoutBay ps2, TestApp app, string theme = "Dark", bool framed = false)
    {
        ps2.PathFolders.UnionWith(["hdd0:+OPL/Old saves"]);
        ps2.PathFiles["hdd0:+OPL/Old saves/zelda.srm"] = new byte[8192];
        ps2.PathFiles["hdd0:+OPL/Old saves/" + new string('x', 250)] = new byte[10];
        var tab = await Ps2Tests.OpenFiles(app);
        tab.Open(tab.Rows.OfType<PlaceItem>().Single(item => item.Row.Name == "+OPL"), byKey: false);
        await Ui.Until(() => tab.HasNote && tab.ShowsFolder && app.Main.BayTurn.Holder is null);
        tab.ShowFile("hdd0:+OPL/Old saves/zelda.srm");
        await Ui.Until(() => tab.Selected is ["zelda.srm"] && tab.HasNote && app.Main.BayTurn.Holder is null);
        return new PageView(app.Main.Setup, app.Main, 960, 640, theme, framed);
    }

    // An app's removal cut as the PS2 went off, so the list couldn't be read again either.
    internal static async Task<PageView> CutRemoval(FakeLoadoutBay ps2, TestApp app, string theme = "Dark", bool framed = false)
    {
        Ps2Tests.PutApp(ps2, "Wave-Box", "Wave Box", [.. Enumerable.Range(0, 9).Select(i => ("data/" + i + ".dat", new byte[100]))]);
        var page = await Ps2Tests.OpenApps(app, "Wave Box");
        ps2.CutAfterSteps(4);
        ps2.BeforeCommand = _ =>
        {
            if (ps2.WasCut)
            {
                ps2.DropConnection();
            }
        };
        page.RemoveCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Error);
        return new PageView(page, app.Main, 960, 640, theme, framed);
    }

    private static ListView SaveList(PageView view, TestApp app) => view.All<ListView>().Single(each => ReferenceEquals(each.ItemsSource, app.Main.Setup.MemoryCards.Saves));

    /// <summary>The one line with this text shows all of it, or its first <paramref name="most"/> characters: laid out again with room for more, it takes no more.</summary>
    internal static void Whole(PageView view, string text, int? most = null)
    {
        var line = Assert.Single(view.All<TextBlock>(), each => each.Text == text);
        var free = Controls.TextProbe.Like(line);
        (free.Text, free.TextWrapping) = (most is { } first ? text[..first] : text, line.TextWrapping);
        var wraps = line.TextWrapping != TextWrapping.NoWrap;
        free.Measure(new Size(wraps ? line.ActualWidth + 0.01 : double.PositiveInfinity, double.PositiveInfinity));
        Assert.True(
            wraps ? free.DesiredSize.Height <= line.ActualHeight + 0.5 : free.DesiredSize.Width <= line.ActualWidth + 0.5,
            "\"" + text + "\" needs " + free.DesiredSize + " and has " + line.ActualWidth + "," + line.ActualHeight + ".");
    }
}
