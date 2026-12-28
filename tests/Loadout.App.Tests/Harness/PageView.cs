using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Loadout.App.Controls;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>
/// A page as the window shows it, laid out at a window's size without a window: MainWindow.xaml's own templates over the real view models, in
/// the app's styles. What the window's code does for its lists (telling a page which rows are selected) is done here in its place; its other
/// handlers are left out. The panels with a XAML of their own are the real ones.
/// </summary>
internal sealed class PageView : IDisposable
{
    // What stands around a page: the window's caption and edges, the rail, and the page's own margins.
    private const double AcrossOfPage = 16 + 200 + 48;
    private const double DownOfPage = 39 + 44;

    private readonly AppThemes _themes;
    private readonly bool _framed;
    private readonly List<FrameworkElement> _loaded = [];

    /// <param name="page">The page's view model.</param>
    /// <param name="width">The window's width, 960 at least; and <paramref name="height"/> its height, 640 at least.</param>
    /// <param name="window">The window's view model, for what a page takes from it, such as the target picker.</param>
    /// <param name="framed">With the rail beside it, as the whole window inside its caption.</param>
    public PageView(object page, MainViewModel window, double width = 960, double height = 640, string theme = "Dark", bool framed = false)
    {
        _themes = new AppThemes(theme);
        _framed = framed;
        Root = Ui.At(Window(framed));
        Root.DataContext = window;
        Host = (ContentControl)Root.FindName("PageHost");
        Host.Content = page;
        AsTheWindow(Root);
        Resize(width, height);
    }

    /// <summary>What all that is in a window has from the window's style: its type, the way that is drawn, and that every edge is on whole pixels.</summary>
    internal static void AsTheWindow(FrameworkElement root)
    {
        foreach (var said in ((Style)root.FindResource(typeof(Window))).Setters.OfType<Setter>().Where(said => said.Property != System.Windows.Window.IconProperty))
        {
            if (said.Value is DynamicResourceExtension colour)
            {
                root.SetResourceReference(said.Property, colour.ResourceKey);
            }
            else
            {
                root.SetValue(said.Property, said.Value);
            }
        }
    }

    /// <summary>In the window's place; what a template takes from the window it takes from here.</summary>
    public UserControl Root { get; }

    private ContentControl Host { get; }

    /// <summary>The page's own room in a window of this size.</summary>
    public Size Room { get; private set; }

    /// <summary>Another page in its place, as a press on the rail shows it.</summary>
    public void Show(object page)
    {
        Host.Content = page;
        LayOut();
    }

    /// <summary>Another theme, as Settings changes it. WPF tells only what is in a window that a resource changed, so the page is told here.</summary>
    public void ChangeTheme(string theme)
    {
        var colours = new ResourceDictionary { Source = new Uri("pack://application:,,,/LoadoutPS2;component/Themes/" + theme + ".xaml") };
        Application.Current.Resources.MergedDictionaries[0] = colours;
        Root.Resources.MergedDictionaries.Add(colours);
        LayOut();
    }

    public void Resize(double width, double height)
    {
        Room = _framed ? new Size(width - 16, height - 39) : new Size(width - AcrossOfPage, height - DownOfPage);
        LayOut();
    }

    /// <summary>Lays the page out as it is now, once what was told has reached its controls.</summary>
    public void LayOut()
    {
        for (var again = 0; again < 3; again++)
        {
            Root.Measure(Room);
            Root.Arrange(new Rect(Room));
            Root.UpdateLayout();

            // WPF tells an element that it is loaded, and that it went with its page or tab, only in a window.
            foreach (var gone in _loaded.Where(each => each is OplSettingsPanel && !Root.IsAncestorOf(each)).ToList())
            {
                _loaded.Remove(gone);
                gone.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            }

            foreach (var list in All<FrameworkElement>().Where(each => each is ListView or InstalledGamesListPanel or OplSettingsPanel && !_loaded.Contains(each)).ToList())
            {
                _loaded.Add(list);
                Follow(list as ListView);
                list.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            }

            Dispatched();
        }
    }

    /// <summary>What waits for the window's thread, such as a table's fit and a status's second line, done now.</summary>
    private static void Dispatched() => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);

    /// <summary>Every shown element of this kind, in the order of the page.</summary>
    public IEnumerable<T> All<T>()
        where T : DependencyObject => Under<T>(Root);

    /// <summary>The one shown element of this kind with this name for a screen reader.</summary>
    public T Named<T>(string name)
        where T : FrameworkElement => Assert.Single(All<T>(), each => AutomationProperties.GetName(each) == name);

    /// <summary>The one shown button with this label, its access key left out.</summary>
    public Button Button(string label) => Assert.Single(All<Button>(), button => (button.Content switch { AccessText text => text.Text, var content => content as string }) == label);

    /// <summary>Where an element is on the page.</summary>
    public Rect Place(FrameworkElement element) => new(element.TranslatePoint(default, Root), element.RenderSize);

    /// <summary>The texts shown, for "is this said anywhere".</summary>
    public IReadOnlyList<string> Texts => [.. All<TextBlock>().Select(text => text.Text)];

    public static IEnumerable<T> Under<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { Visibility: not Visibility.Visible })
            {
                continue;
            }

            if (child is T found)
            {
                yield return found;
            }

            foreach (var deeper in Under<T>(child))
            {
                yield return deeper;
            }
        }
    }

    public void Dispose()
    {
        foreach (var list in _loaded)
        {
            list.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        }

        Host.Content = null;
        _themes.Dispose();
    }

    // MainWindow.xaml.cs, for the lists whose XAML is the window's own.
    private static void Follow(ListView? list)
    {
        void Tell()
        {
            switch (list!.DataContext)
            {
                case BackupViewModel backup:
                    backup.SetPicked([.. list.SelectedItems.OfType<BackupRow>()]);
                    break;
            }
        }

        if (list is not null)
        {
            list.SelectionChanged += (_, _) => Tell();
            Tell();
            if (list.DataContext is DriveGamesViewModel drive)
            {
                ListSelection.Shown(list, drive);
            }
        }
    }

    // The window's templates, and its rail when that is asked for, without the handlers in its code, which its XAML names.
    private static UserControl Window(bool framed)
    {
        const string End = "</Window.Resources>";
        var views = Path.Combine(Repository(), "src", "Loadout.App", "Views");
        var xaml = File.ReadAllText(Path.Combine(views, "MainWindow.xaml"));
        var from = xaml.IndexOf("<Window.Resources>", StringComparison.Ordinal) + "<Window.Resources>".Length;
        var to = xaml.IndexOf(End, StringComparison.Ordinal);
        var inside = "<UserControl.Resources>" + xaml[from..to] + "</UserControl.Resources>"
            + (framed ? xaml[(to + End.Length)..xaml.LastIndexOf("</", StringComparison.Ordinal)]
                : "<ContentControl x:Name=\"PageHost\" Focusable=\"False\" HorizontalContentAlignment=\"Stretch\" VerticalContentAlignment=\"Stretch\" />");
        var handlers = Directory.GetFiles(views, "MainWindow*.cs")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"void (?<name>\w+)\(object\??\s+\w+, \w+ \w+\)").Select(match => match.Groups["name"].Value))
            .ToHashSet(StringComparer.Ordinal);
        inside = Regex.Replace(inside, @"\s[\w:.]+=""(?<value>\w+)""", match => handlers.Contains(match.Groups["value"].Value) ? string.Empty : match.Value);
        var names = Regex.Matches(xaml[..from], @"xmlns(:\w+)?=""[^""]*""").Select(match => Regex.IsMatch(match.Value, "clr-namespace:[^;\"]*\"$") ? match.Value[..^1] + ";assembly=LoadoutPS2\"" : match.Value);
        return (UserControl)XamlReader.Parse(
            "<UserControl " + string.Join(' ', names) + ">" + inside.Replace("AncestorType=Window}", "AncestorType=UserControl}", StringComparison.Ordinal) + "</UserControl>");
    }

    internal static string Repository()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        return root.FullName;
    }
}
