using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Loadout.App.Controls;
using Loadout.Cards;
using Loadout.Files;

namespace Loadout.App;

/// <summary>
/// The panel of PS2 Setup's tab "Files" (<see cref="FilesTabViewModel"/>): the places' keys and clicks, the rows of the folder shown with
/// what is selected in them, the list's keys, and the menus. The keyboard's place goes by the rule of the Memory cards tab
/// (<see cref="TabKeyboard"/>); a folder opened from its list keeps the keyboard in the list.
/// </summary>
public partial class FilesPanel : UserControl, ITwoLists
{
    private readonly TabKeyboard _keyboard;

    // The rows or the place are being shown: what the lists say of their selection meanwhile isn't a person's.
    private bool _showing;

    // The folder and sort the rows are of, by which the list keeps its place; and that it had the keyboard as its rows went, so that the
    // next ones get it, with a row selected where a key opened them.
    private string _folder = string.Empty;
    private FolderSort? _sort;
    private bool _listHadKeyboard;
    private bool _openedByKey;

    // The place a press of the mouse began on, and whether it was the one shown by then.
    private PlaceItem? _pressed;
    private bool _pressedShown;

    public FilesPanel()
    {
        InitializeComponent();
        PaneWidth.Keep(ListColumn, ListSplitter);
        _keyboard = new TabKeyboard(this, this);
        Loaded += (_, _) =>
        {
            ShowPlace();
            TakeFileAsked();
        };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is FilesTabViewModel old)
            {
                old.RowsShown -= OnRowsShown;
                old.PlaceShown -= OnPlaceShown;
                old.Connected -= OnConnected;
                old.JobEnded -= OnJobEnded;
                old.FileAsked -= OnFileAsked;
                old.PropertyChanged -= OnTabChanged;
            }

            if (e.NewValue is FilesTabViewModel tab)
            {
                tab.RowsShown += OnRowsShown;
                tab.PlaceShown += OnPlaceShown;
                tab.Connected += OnConnected;
                tab.JobEnded += OnJobEnded;
                tab.FileAsked += OnFileAsked;
                tab.PropertyChanged += OnTabChanged;
                ShowPlace();
                ShowRows();
            }
        };
    }

    private FilesTabViewModel? Tab => DataContext as FilesTabViewModel;

    ListBox ITwoLists.LeftList => PlacesList;

    bool ITwoLists.RightHasRows => FilesList.IsVisible && FilesList.Items.Count > 0;

    bool ITwoLists.IsRightListItself(object? element) => ReferenceEquals(element, FilesList);

    bool ITwoLists.IsInRightList(DependencyObject element) => FilesList.IsAncestorOf(element);

    void ITwoLists.ToLeftRow() => ToPlace();

    void ITwoLists.ToRightRow() => ToFiles();

    void ITwoLists.TakeRightRow() => ToFiles();

    // ---- The places ----

    private void OnPlaceShown(object? sender, EventArgs e) => ShowPlace();

    private void ShowPlace()
    {
        _showing = true;
        try
        {
            PlacesList.SelectedItem = Tab?.ShownPlace;
            if (PlacesList.SelectedItem is { } shown)
            {
                PlacesList.ScrollIntoView(shown);
            }
        }
        finally
        {
            _showing = false;
        }
    }

    // The read of a Connect of the tab's is shown: the place's row gets the keyboard from nowhere, as the button pressed with the mouse was
    // off meanwhile. A key pressed in the tab leaves it there.
    private void OnConnected(object? sender, EventArgs e)
    {
        if (!IsKeyboardFocusWithin)
        {
            _keyboard.Hold(KeyboardAfterJob.AfterConnect);
        }
    }

    // A job ended: the button or link pressed is off or gone by now, and with it the keyboard, which goes to the row selected.
    private void OnJobEnded(object? sender, KeyboardAfterJob after) => _keyboard.Hold(after);

    private void OnFileAsked(object? sender, EventArgs e) => TakeFileAsked();

    // Another tab showed a file here: its row gets the keyboard once the folder is read, as the item chosen went with that tab. This panel is made as
    // the tab is shown, after the file was asked for.
    private void TakeFileAsked()
    {
        if (IsLoaded && Tab?.TakeFileAsked() == true)
        {
            _keyboard.Hold(KeyboardAfterJob.AfterFileAsked);
        }
    }

    private void ToPlace() => TabKeyboard.ToRow(PlacesList, Tab?.ShownPlace);

    // A place selected shows; a heading, the games' row and that of the PS2's own partitions leave what is shown, the keyboard on them.
    private void PlacesList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_showing || Tab is not { } tab)
        {
            return;
        }

        if (PlacesList.SelectedItem is PlaceItem { Row.ShowsSomething: true } place)
        {
            if (!ReferenceEquals(place, tab.ShownPlace))
            {
                tab.Open(place, byKey: Mouse.LeftButton != MouseButtonState.Pressed);
                if (!ReferenceEquals(place, tab.ShownPlace))
                {
                    // A job of the tab runs, and is about the place shown.
                    ShowPlace();
                }
            }
        }
        else
        {
            ShowPlace();
        }
    }

    private void PlacesList_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Shift && Keyboard.FocusedElement is Button)
        {
            // Back from the heading's button to the places.
            ToPlace();
            e.Handled = true;
            return;
        }

        if (Tab is not { } tab || Keyboard.FocusedElement is not ListBoxItem { DataContext: { } on } || Keyboard.Modifiers != ModifierKeys.None)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Left or Key.Right when on is PlaceItem { Folds: true }:
                tab.Fold(e.Key == Key.Right);
                e.Handled = true;
                break;
            case Key.Enter or Key.Space when on is PlaceItem place:
                tab.Press(place);
                e.Handled = true;
                break;
            case Key.Enter or Key.Space when on is PlacesHeading { HasMenu: true }:
                OpenDiskMenu();
                e.Handled = true;
                break;
            case Key.Tab when DiskMenuButton() is { } button:
                // The list is one Tab stop, so its heading's button is given the next one here; from it Tab goes on by itself.
                e.Handled = button.Focus();
                break;
        }
    }

    private void PlacesList_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = PlaceAt(e.OriginalSource as DependencyObject);
        _pressedShown = _pressed is not null && ReferenceEquals(_pressed, Tab?.ShownPlace);
    }

    // A click, pressed and let go on the same row: the rows that do something by it do it, and the place shown already shows its top again.
    private void PlacesList_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var place = PlaceAt(e.OriginalSource as DependencyObject);
        if (place is not null && ReferenceEquals(place, _pressed) && (_pressedShown || !place.Row.ShowsSomething))
        {
            Tab?.Press(place);
        }

        _pressed = null;
    }

    // The place whose row is under the mouse; null for the heading, its button, and the space under the rows.
    private static PlaceItem? PlaceAt(DependencyObject? at) => Above<ListBoxItem>(at)?.DataContext as PlaceItem;

    private void PlacesList_OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var row = Above<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (row is { DataContext: PlaceItem place } && Tab?.MenuOf(place) is { Count: > 0 } menu)
        {
            PlacesList.ContextMenu!.ItemsSource = menu;
            return;
        }

        e.Handled = true;
        if (row is { DataContext: PlacesHeading { HasMenu: true } })
        {
            OpenDiskMenu();
        }
    }

    private void OpenDiskMenu()
    {
        if (DiskMenuButton() is { } button)
        {
            OpenMenu(button);
        }
    }

    private Button? DiskMenuButton() =>
        Tab?.Rows.OfType<PlacesHeading>().FirstOrDefault() is { HasMenu: true } heading
        && PlacesList.ItemContainerGenerator.ContainerFromItem(heading) is ListBoxItem row
            ? Below<Button>(row).FirstOrDefault(button => button.IsVisible)
            : null;

    private void DiskMenu_OnClick(object sender, RoutedEventArgs e) => OpenByButton((Button)sender);

    private void MenuButton_OnClick(object sender, RoutedEventArgs e) => OpenByButton((Button)sender);

    // By the button itself, or its Alt and a letter from the list: Esc then gives the keyboard to the button, as on every page.
    private static void OpenByButton(Button button)
    {
        MainWindow.FocusToComeBackTo(button);
        OpenMenu(button);
    }

    // A button's menu, under it.
    private static void OpenMenu(Button button)
    {
        if (button.ContextMenu is { } menu)
        {
            menu.DataContext = button.DataContext;
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    // ---- The path ----

    // Answering one message brings the next one's buttons under the mouse: the second half of a double click presses none of those.
    private void Bar_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => e.Handled |= e.ClickCount > 1;

    private void Up_OnClick(object sender, RoutedEventArgs e) => Opening(() => Tab?.Up(), fromList: true);

    private void PathBar_OnChosen(object? sender, FolderCrumb crumb) => Opening(() => Tab?.Open(crumb), fromList: true);

    // ---- The files ----

    // A folder opens by a key or a click in its list or path, which are gone or off until it is read: the keyboard waits for its rows.
    private void Opening(Action open, bool fromList)
    {
        var byKey = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        open();
        _listHadKeyboard |= fromList;
        _openedByKey = byKey;
    }

    private void OnRowsShown(object? sender, EventArgs e) => ShowRows();

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FilesTabViewModel.ShowsChanged):
                ShowColumns();
                break;
            case nameof(FilesTabViewModel.ShowsFolder) when Tab is { ShowsFolder: true, Files.Count: 0 } && _listHadKeyboard:
                // An empty folder has no other rows to show: its list gets the keyboard all the same, for its menu.
                Dispatcher.BeginInvoke(DispatcherPriority.Input, TakeKeyboard);
                break;
            case nameof(FilesTabViewModel.HasCard) when Tab is { HasCard: true } && _listHadKeyboard:
                // No rows come: the place's row, unless a person went elsewhere meanwhile.
                _listHadKeyboard = false;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    if (KeyboardIsNowhere())
                    {
                        ToPlace();
                    }
                });
                break;
        }
    }

    // The rows of the folder shown, those selected again, the list where it was in the same folder, and the keyboard on a row where the
    // list had it.
    private void ShowRows()
    {
        if (Tab is not { } tab)
        {
            return;
        }

        var scroller = Below<ScrollViewer>(FilesList).FirstOrDefault();
        var offset = tab.FolderKey == _folder && tab.Files.Sort == _sort ? scroller?.VerticalOffset ?? 0 : 0;
        _listHadKeyboard |= FilesList.IsKeyboardFocusWithin;
        var selected = tab.Selected.ToHashSet(StringComparer.Ordinal);
        List<FolderRow> rows = [.. tab.Files.Where(row => selected.Contains(row.Name))];
        _showing = true;
        try
        {
            FilesList.ItemsSource = tab.Files;
            FilesList.SelectAtOnce(rows);
        }
        finally
        {
            _showing = false;
        }

        ShowColumns();
        GameColumnSort.ShowSort(FilesList);
        if (tab.Files.Count > 0)
        {
            // Kept while the rows are away for a read of the same folder.
            (_folder, _sort) = (tab.FolderKey, tab.Files.Sort);
            FilesList.UpdateLayout();
            scroller?.ScrollToVerticalOffset(offset);
        }

        if (_listHadKeyboard && tab.Files.Count > 0)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, TakeKeyboard);
        }

        _keyboard.RowsChanged();
    }

    // The keyboard goes to a row, unless a person took it elsewhere meanwhile; one a key opened is selected, so the next key goes on from
    // it and the buttons are of it.
    private void TakeKeyboard()
    {
        if (!_listHadKeyboard || !(KeyboardIsNowhere() || FilesList.IsKeyboardFocusWithin || PathBar.IsKeyboardFocusWithin || UpButton.IsKeyboardFocused))
        {
            _listHadKeyboard = false;
            return;
        }

        _listHadKeyboard = false;
        if (_openedByKey && FilesList.SelectedItem is null && FilesList.Items.Count > 0)
        {
            FilesList.SelectOnly(FilesList.Items[0]);
        }

        _openedByKey = false;
        if (FilesList.Items.Count == 0)
        {
            FilesList.Focus();
        }
        else
        {
            ToFiles();
        }
    }

    private bool KeyboardIsNowhere() =>
        Keyboard.FocusedElement is not UIElement { IsVisible: true, IsEnabled: true } now || now is Window || Window.GetWindow(this)?.IsAncestorOf(now) != true;

    // The row selected first, else the first; the place's where the folder has none.
    private void ToFiles()
    {
        if (FilesList is { IsVisible: true, Items.Count: > 0 })
        {
            TabKeyboard.ToRow(FilesList, FilesList.SelectedItem ?? FilesList.Items[0]);
        }
        else
        {
            ToPlace();
        }
    }

    private void ShowColumns()
    {
        if (Tab is { } tab)
        {
            TableColumns.SetAbsent(FilesList, ChangedColumn, !tab.ShowsChanged);
        }
    }

    private void FilesList_OnLoaded(object sender, RoutedEventArgs e)
    {
        GameColumnSort.Enable(FilesList);
        GameColumnSort.ShowSort(FilesList);
        ShowColumns();
    }

    // SelectedItems can't be bound: the buttons, the menu and the footer get the selection from here.
    private void FilesList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_showing)
        {
            Tab?.Select([.. FilesList.SelectedItems.OfType<FolderRow>().Select(row => row.Name)]);
        }
    }

    private void Row_OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && sender is ListViewItem { DataContext: FolderRow row })
        {
            Opening(() => Tab?.Open(row), fromList: row.IsFolder);
            e.Handled = true;
        }
    }

    // A row's tooltip: what there is to say of it, else its name where the column cuts it, else none.
    private void Row_OnToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (sender is not ListViewItem { DataContext: FolderRow row } item)
        {
            return;
        }

        var name = Below<TextBlock>(item).FirstOrDefault(text => text.Name == "NameText");
        var cut = name is { ActualWidth: var shown } && TextProbe.Like(name).WidthOf(name.Text) > shown + 0.5;
        if ((row.Tip ?? (cut ? row.Shown : null)) is { } tip)
        {
            item.ToolTip = tip;
        }
        else
        {
            e.Handled = true;
        }
    }

    // The note's tooltip only where its line is cut.
    private void Note_OnToolTipOpening(object sender, ToolTipEventArgs e) => e.Handled = sender is TextBlock note && TextProbe.Like(note).WidthOf(note.Text) <= note.ActualWidth + 0.5;

    private void FilesList_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Tab is not { } tab || Above<GridViewColumnHeader>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        // With Alt the key comes as the system's.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key, Keyboard.Modifiers)
        {
            case (Key.Enter, ModifierKeys.None) when (Keyboard.FocusedElement as ListViewItem)?.DataContext is FolderRow row:
                Opening(() => tab.Open(row), fromList: row.IsFolder);
                break;
            case (Key.Back, ModifierKeys.None) or (Key.Up, ModifierKeys.Alt):
                Opening(tab.Up, fromList: tab.CanGoUp);
                break;
            case (Key.F2, ModifierKeys.None):
                tab.RunKey(FileCommand.Rename);
                break;
            case (Key.Delete, ModifierKeys.None):
                tab.RunKey(FileCommand.Delete);
                break;
            case (Key.N, ModifierKeys.Control | ModifierKeys.Shift):
                tab.RunKey(FileCommand.NewFolder);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // A click on the list's empty space unselects everything, as in Explorer; a list without rows takes the keyboard by it, for its menu.
    private void FilesList_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsEmptySpace(e.OriginalSource as DependencyObject))
        {
            FilesList.UnselectAll();
            if (FilesList.Items.Count == 0)
            {
                FilesList.Focus();
            }
        }
    }

    // The rows' menu on a row, the folder's beside them; by a key the rows' while some are selected. A folder still read has none.
    private void FilesList_OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var at = e.OriginalSource as DependencyObject;
        if (Tab is not { } tab || Above<GridViewColumnHeader>(at) is not null)
        {
            // The headers' own menu (TableColumns).
            return;
        }

        var byMouse = e.CursorLeft >= 0;
        if (byMouse && IsEmptySpace(at))
        {
            FilesList.UnselectAll();
        }

        var menu = tab.RowMenu.Count > 0 ? tab.RowMenu : tab.AreaMenu;
        if (menu.Count == 0)
        {
            e.Handled = true;
            return;
        }

        RowsMenu.ItemsSource = menu;
    }

    private static bool IsEmptySpace(DependencyObject? at) => Above<ListViewItem>(at) is null && Above<GridViewColumnHeader>(at) is null && Above<ScrollBar>(at) is null;

    // Ctrl+C copies the rows selected as text, a line of column names first, as the other lists do.
    private void FilesList_OnCopy(object sender, ExecutedRoutedEventArgs e) => TableColumns.CopyRows(FilesList);

    // Why a key did nothing is told to a screen reader: WPF tells it of a live region's change only when asked to.
    private void Footer_TargetUpdated(object? sender, DataTransferEventArgs e) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (IsKeyboardFocusWithin && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(Footer)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    });

    private static T? Above<T>(DependencyObject? at)
        where T : DependencyObject
    {
        while (at is not null and not T)
        {
            at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        }

        return at as T;
    }

    private static IEnumerable<T> Below<T>(DependencyObject at)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var child = VisualTreeHelper.GetChild(at, i);
            if (child is T found)
            {
                yield return found;
            }

            foreach (var deeper in Below<T>(child))
            {
                yield return deeper;
            }
        }
    }
}
