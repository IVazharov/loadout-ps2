using System.Dynamic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Loadout.App.Controls;

namespace Loadout.App;

/// <summary>
/// The Artwork page's buttons in the smallest window, 960 px wide: with Change picture… among them they stand on one row still. Find a game, from
/// ten games on, has a row of its own there, as before; and nothing that runs or is selected changes the rows, so the list under them never moves.
/// The bar is the window's own, cut out of MainWindow.xaml, over the page's own labels; nothing is shown for it.
/// </summary>
public sealed class ArtworkBarTests
{
    // The window's own edges, the rail and the page's margins off.
    private const double Bar = 960 - 16 - 200 - 48;

    private static readonly bool[] OffAndOn = [false, true];

    // A page that opens before a Connect has nothing to send: the button follows the games as they come, and the PS2 as Loadout goes to another.
    [Fact]
    public Task SendComesOnWithTheGames() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        var page = two.Main.Artwork;
        two.Main.SelectedPage = two.Main.Pages.First(each => each.Content == page);
        await Ui.Idle();
        bool? shown = page.CanSend;
        Assert.False(shown);
        page.PropertyChanged += (_, change) => shown = change.PropertyName == nameof(page.CanSend) ? page.CanSend : shown;
        await Ps2Tests.Connect(two.App);
        await two.Quiet();
        Assert.Equal((true, true), (page.HasGames, shown));

        two.TurnOff(two.Bedroom);
        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await two.Quiet();
        Assert.Equal((false, false), (page.HasGames, shown));
    });

    [Fact]
    public Task TheBarStaysOnOneRow() => Ui.AtEach(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var address);
        using var app = new TestApp(before => Ps2Tests.At(before, address));
        await Ps2Tests.Connect(app);
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        using var themes = new AppThemes();
        foreach (var drive in OffAndOn)
        {
            foreach (var find in OffAndOn)
            {
                // As the page opens; then with games picked, or found; and while it sends, when Cancel comes.
                var (host, bar, values) = await Shown(page, find, drive);
                var rows = find ? 32 + 8 + 32 : 32;
                foreach (var busy in OffAndOn)
                {
                    foreach (var count in new[] { string.Empty, " (1)", " (12)", " (123)" })
                    {
                        (values["IsBusy"], values["IsIdle"]) = (busy, !busy);
                        values["DownloadLabel"] = "_Download artwork" + count;
                        values["SendLabel"] = (drive ? "_Copy to E:" : "_Send to PS2") + count;
                        await Ui.Idle();
                        host.Measure(new Size(Bar, double.PositiveInfinity));
                        host.Arrange(new Rect(host.DesiredSize));
                        host.UpdateLayout();
                        Assert.True(bar.DesiredSize.Height == rows + bar.Margin.Top, $"drive {drive}, find {find}, busy {busy},{count}: {bar.DesiredSize.Height - bar.Margin.Top} high; "
                            + string.Join(", ", bar.Children.Cast<FrameworkElement>().Where(child => child.Visibility == Visibility.Visible).Select(child => $"{child.GetType().Name} {child.DesiredSize.Width:0}")));

                        // The box itself stays in its row too, where the person types.
                        Assert.True(!find || bar.Children.Cast<UIElement>().Single(CommandBarPanel.GetIsBox).TranslatePoint(default, bar).Y == 32 + 8, $"drive {drive}, busy {busy},{count}: the box moved.");
                    }
                }
            }
        }
    });

    private static async Task<(FrameworkElement Host, CommandBarPanel Bar, IDictionary<string, object?> Values)> Shown(ArtworkViewModel page, bool find, bool drive)
    {
        var fragment = Fragment();
        var values = (IDictionary<string, object?>)new ExpandoObject();
        foreach (Match name in Regex.Matches(fragment, "\\{Binding (\\w+)[},]"))
        {
            values[name.Groups[1].Value] = typeof(ArtworkViewModel).GetProperty(name.Groups[1].Value)!.GetValue(page);
        }

        dynamic offered = new ExpandoObject();
        offered.IsOffered = find;
        values["Find"] = offered;
        if (drive)
        {
            Assert.Contains("the PS2", (string)values["ReplaceLabel"]!, StringComparison.Ordinal);
            values["ReplaceLabel"] = ((string)values["ReplaceLabel"]!).Replace("the PS2", "E:", StringComparison.Ordinal);
        }

        var bar = Load<CommandBarPanel>(fragment);
        bar.DataContext = values;

        var host = Ui.At(new Border { Child = bar });
        PageView.AsTheWindow(host);
        await Ui.Idle();
        host.Measure(new Size(Bar, double.PositiveInfinity));
        Assert.Contains(bar.Children.OfType<Button>(), button => (string)button.Content == Loadout.Artwork.OwnPictureTexts.Change);
        return (host, bar, values);
    }

    /// <summary>A window's XAML as it is written.</summary>
    internal static string View(string file)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        return File.ReadAllText(Path.Combine(root.FullName, "src", "Loadout.App", "Views", file));
    }

    /// <summary>One element of it, in <see cref="AppThemes"/>.</summary>
    internal static T Load<T>(string fragment) => (T)XamlReader.Parse(fragment.Insert(fragment.IndexOfAny([' ', '\r', '\n']),
        " xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\""
        + " xmlns:c=\"clr-namespace:Loadout.App.Controls;assembly=LoadoutPS2\" xmlns:art=\"clr-namespace:Loadout.Artwork;assembly=Loadout.Core\""));

    private static string Fragment()
    {
        var window = View("MainWindow.xaml");
        const string End = "</c:CommandBarPanel>";
        var from = window.IndexOf("<c:CommandBarPanel", window.IndexOf("DataType=\"{x:Type local:ArtworkViewModel}\"", StringComparison.Ordinal), StringComparison.Ordinal);

        // The box's own look needs the window; its room is what counts here.
        return window[from..(window.IndexOf(End, from, StringComparison.Ordinal) + End.Length)]
            .Replace("Content=\"{Binding Find}\"", string.Empty, StringComparison.Ordinal).Replace("ContentTemplate=\"{StaticResource FindGame}\"", string.Empty, StringComparison.Ordinal);
    }
}
