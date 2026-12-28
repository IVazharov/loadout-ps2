using System.Collections;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Loadout.App.Controls;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// The Memory cards tab's save list and SAVE DETAILS (<see cref="CardsTabViewModel"/>): the list's selection, the LOCKED group
/// last, regrouped live, its keys (Ctrl+A the saves only, Del, Insert, Ctrl+C), its right-click menu, save files dropped on
/// it, and its rows dragged out to File Explorer as save files.
/// </summary>
public partial class SaveListPanel : UserControl
{
    // What marks a drag as Loadout's own, so its list refuses it.
    private const string OwnDrag = "Loadout.SavesDraggedOut";

    // The left button's press on a row, until it is let go or a drag starts (Core's rule); and the drag whose files are being
    // made ready, while this panel has the mouse for it.
    private readonly RowPress<SaveItem> _press = new();
    private CancellationTokenSource? _makingReady;

    private static readonly DependencyPropertyKey IsLowKey = DependencyProperty.RegisterReadOnly(
        nameof(IsLow), typeof(bool), typeof(SaveListPanel), new PropertyMetadata(false));

    public static readonly DependencyProperty IsLowProperty = IsLowKey.DependencyProperty;

    // The window whose height decides it, while the panel is in one.
    private Window? _window;

    public SaveListPanel()
    {
        InitializeComponent();
        Loaded += (_, _) => Follow(Window.GetWindow(this));
        Unloaded += (_, _) => Follow(null);
        LostMouseCapture += (_, _) => LetGo();
        PreviewMouseLeftButtonUp += (_, _) => LetGo();

        // The press as it comes up from the row, which has selected by then, and marked it handled.
        SaveList.AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler((_, _) => _press.Selects(Selected())), handledEventsToo: true);
        ((System.Collections.Specialized.INotifyCollectionChanged)SaveList.Items).CollectionChanged += (_, _) => RowsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The list's rows came, went or moved: the tab's panel places the keyboard again while a job's rule holds.</summary>
    public event EventHandler? RowsChanged;

    /// <summary>True in a low window (Core's <see cref="SaveDetailsRoom"/>): SAVE DETAILS is then three lines high, whatever is selected.</summary>
    public bool IsLow => (bool)GetValue(IsLowProperty);

    /// <summary>True while saves are selected in the list shown: Esc unselects them.</summary>
    public bool HasSelectedSaves => SaveList.IsVisible && SaveList.SelectedItems.Count > 0;

    /// <summary>True while the save list shows with rows: Ctrl+A selects its saves.</summary>
    public bool CanSelectSaves => SaveList.IsVisible && SaveList.Items.Count > 0;

    /// <summary>
    /// Ctrl+A and the menu's Select all: every save shown, never a locked row, so "select all, Delete…" just works, nor one the
    /// filter box hides (Core's <see cref="ShownSaves.Selectable"/>).
    /// </summary>
    public void SelectAllSaves()
    {
        SaveList.SelectedItems.Clear();
        foreach (var item in (DataContext as CardsTabViewModel)?.SelectableSaves ?? [])
        {
            SaveList.SelectedItems.Add(item);
        }

        SaveList.Focus();
    }

    /// <summary>
    /// The keyboard goes to a row of the save list, as after Esc in an empty filter box: the save selected first, else the first
    /// row; never the list itself, where Down would leave it. False when the list shows no row, as of a card without
    /// saves, or its row can't be made.
    /// </summary>
    public bool FocusSaves()
    {
        if (!CanSelectSaves)
        {
            return false;
        }

        var item = SaveList.SelectedItem ?? SaveList.Items[0];
        SaveList.ScrollIntoView(item);
        SaveList.UpdateLayout();
        return RowOf(item) is { } row && row.Focus();
    }

    /// <summary>
    /// After a job (Core's <see cref="KeyboardAfterJob"/> and <see cref="SavesBeforeJob"/>): the keyboard goes to
    /// <paramref name="item"/>'s row, which is selected with it, alone, unless it is selected already, as one of several that stay so.
    /// False when the list doesn't show it, or its row can't be made.
    /// </summary>
    public bool TakeSave(SaveItem item)
    {
        if (!CanSelectSaves || !SaveList.Items.Contains(item))
        {
            return false;
        }

        if (!SaveList.SelectedItems.Contains(item))
        {
            SaveList.SelectedItems.Clear();
            SaveList.SelectedItems.Add(item);
        }

        SaveList.ScrollIntoView(item);
        SaveList.UpdateLayout();
        return RowOf(item) is { } row && row.Focus();
    }

    /// <summary>Down or Enter in the filter box: the first save the list shows is selected, alone, with the keyboard on it. False without one.</summary>
    public bool TakeFirst()
    {
        if (!CanSelectSaves)
        {
            return false;
        }

        SaveList.SelectOnly(SaveList.Items[0]);
        return FocusSaves();
    }

    /// <summary>True for the save list itself, not one of its rows.</summary>
    public bool IsListItself(object? element) => ReferenceEquals(element, SaveList);

    /// <summary>True for a row of the save list, or something in one.</summary>
    public bool IsInList(DependencyObject element) => SaveList.IsAncestorOf(element);

    // The row that shows an item, inside its group too.
    private ListViewItem? RowOf(object item)
    {
        if (SaveList.ItemContainerGenerator.ContainerFromItem(item) is ListViewItem row)
        {
            return row;
        }

        var rows = new Stack<DependencyObject>([SaveList]);
        while (rows.TryPop(out var node))
        {
            if (node is ListViewItem found && ReferenceEquals(found.DataContext, item))
            {
                return found;
            }

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                rows.Push(VisualTreeHelper.GetChild(node, i));
            }
        }

        return null;
    }

    /// <summary>Esc: no save selected.</summary>
    public void UnselectSaves() => SaveList.UnselectAll();

    private void Follow(Window? window)
    {
        if (_window is not null)
        {
            _window.SizeChanged -= Window_SizeChanged;
        }

        _window = window;
        if (_window is not null)
        {
            _window.SizeChanged += Window_SizeChanged;
            SetValue(IsLowKey, SaveDetailsRoom.IsLow(_window.ActualHeight));
        }
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => SetValue(IsLowKey, SaveDetailsRoom.IsLow(e.NewSize.Height));

    // Made again as the page shows: its headers sort it as the session does, its header shows the sort, and the locked rows
    // are grouped under LOCKED, last, a row that becomes locked or stops being moved at once (live grouping).
    private void SaveList_Loaded(object sender, RoutedEventArgs e)
    {
        GameColumnSort.Enable(SaveList);
        GameColumnSort.ShowSort(SaveList);
        if (CollectionViewSource.GetDefaultView(SaveList.ItemsSource) is { GroupDescriptions.Count: 0 } view)
        {
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SaveItem.Group)) { CustomSort = new SavesFirst() });
            if (view is ICollectionViewLiveShaping { CanChangeLiveGrouping: true } live)
            {
                live.LiveGroupingProperties.Add(nameof(SaveItem.Group));
                live.IsLiveGrouping = true;
            }
        }

        SaveList_SelectionChanged(SaveList, null!);
    }

    // SelectedItems can't be bound: the toolbar and SAVE DETAILS get the selection from here.
    private void SaveList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DataContext is CardsTabViewModel tab)
        {
            tab.SelectSaves([.. SaveList.SelectedItems.OfType<SaveItem>()]);
        }
    }

    // Ctrl+A selects the saves only; Del is Delete… (Delete backups… on Backups on this PC); Insert is Add from a file….
    private void SaveList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not CardsTabViewModel tab)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.A when Keyboard.Modifiers == ModifierKeys.Control:
                SelectAllSaves();
                e.Handled = true;
                break;
            case Key.Delete when Keyboard.Modifiers == ModifierKeys.None:
                tab.RunSaveKey(CardCommand.Delete);
                tab.RunSaveKey(CardCommand.DeleteBackups);
                e.Handled = true;
                break;
            case Key.Insert when Keyboard.Modifiers == ModifierKeys.None:
                tab.RunSaveKey(CardCommand.AddFromFile);
                e.Handled = true;
                break;
        }
    }

    // Ctrl+C copies the picked rows as text, a line of column names first, as the Apps page's list does.
    private void SaveList_OnCopy(object sender, ExecutedRoutedEventArgs e) => TableColumns.CopyRows(SaveList);

    private void SelectAllSaves_OnClick(object sender, RoutedEventArgs e) => SelectAllSaves();

    // The menu's Columns has the header's check items (Cover, Icon, Folder), so Shift+F10 reaches them too.
    private void SaveList_ContextMenuOpening(object sender, ContextMenuEventArgs e) => TableColumns.FillColumnsMenu(SaveList, ColumnsMenu);

    // Show all hides its own button as it clears the filter box: the keyboard goes to the list first, so it never loses its place.
    private void ShowAll_OnClick(object sender, RoutedEventArgs e) => FocusSaves();

    // That no save matches the filter box is told to a screen reader, as the keyboard is in the box: WPF tells it of a live
    // region's change only when asked to. Once the text is in its place, and only as the list empties, not again at each letter
    // typed (Core's ShownSaves.JustEmptied).
    private void SaveListText_TargetUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is not TextBlock text || DataContext is not CardsTabViewModel { NoSaveMatches: true, SaveListJustEmptied: true })
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            {
                UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
        });
    }

    // --- Rows dragged out to File Explorer ---

    private List<SaveItem> Selected() => [.. SaveList.SelectedItems.OfType<SaveItem>()];

    // A press on a row may begin a drag; one on a scroll bar, a column header or the LOCKED heading never does. A plain press on
    // one of several selected rows leaves them all selected, so they can be dragged together, until the button is let go: the
    // list never sees it.
    private void SaveList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var row = RowAt(e.OriginalSource as DependencyObject);
        var at = e.GetPosition(SaveList);
        if (_press.Down(row?.DataContext as SaveItem, at.X, at.Y, Keyboard.Modifiers == ModifierKeys.None && e.ClickCount == 1, Selected()))
        {
            row?.Focus();
            e.Handled = true;
        }
    }

    // Let go without a drag: the row pressed among several is the one selected now, as a click does.
    private void SaveList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_press.LetGo() is { } item)
        {
            SaveList.SelectOnly(item);
        }
    }

    // The mouse left the list, which then doesn't see the button let go: the press is over. (After a press of its own the list
    // holds the mouse, so it doesn't leave.)
    private void SaveList_MouseLeave(object sender, MouseEventArgs e) => _press.Forget();

    // Past the system's drag distance with the button still down, the drag starts, where the saves' bytes are on this PC.
    private async void SaveList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        var at = e.GetPosition(SaveList);
        if (!_press.Moves(at.X, at.Y, e.LeftButton == MouseButtonState.Pressed, SystemParameters.MinimumHorizontalDragDistance, SystemParameters.MinimumVerticalDragDistance)
            || _makingReady is not null
            || DataContext is not CardsTabViewModel { OffersDrag: true } tab
            || !SelectPressed(tab.Saves)
            || !tab.CanDragSaves)
        {
            return;
        }

        _press.Forget();
        await DragOutAsync(tab);
    }

    // What a drag takes, selected before its files are made: the rows selected as the row was pressed, also with Ctrl or Shift.
    // Never one the mouse only crossed, which the list selects under it meanwhile. False when the row pressed is gone.
    private bool SelectPressed(IReadOnlyCollection<SaveItem> shown)
    {
        var rows = _press.Takes(shown);
        if (rows.Count > 0)
        {
            SaveList.SelectJust(rows);
        }

        return rows.Count > 0;
    }

    // The files made ready off the UI thread, then dragged, copied only. Meanwhile this panel has the mouse, so the list selects
    // no other row under it, and letting the button go before they are ready ends it.
    private async Task DragOutAsync(CardsTabViewModel tab)
    {
        if (!CaptureMouse())
        {
            return;
        }

        using var letGo = new CancellationTokenSource();
        _makingReady = letGo;
        Mouse.OverrideCursor = Cursors.AppStarting;
        DraggedSaves saves;
        try
        {
            saves = await tab.DragFilesAsync(letGo.Token);
        }
        finally
        {
            GiveBackMouse(letGo);
        }

        var dropped = false;
        AsyncDrop? drop = null;
        try
        {
            if (saves.Files.Count > 0 && !letGo.IsCancellationRequested && Mouse.LeftButton == MouseButtonState.Pressed)
            {
                var data = new DataObject();
                data.SetFileDropList([.. saves.Files]);
                data.SetData(OwnDrag, true);

                // File Explorer copies them on its own thread, its questions too, so Loadout goes on at the drop (I1).
                (dropped, drop) = SaveDragOut.Drag(data, DragDropEffects.Copy, tab.Log);
            }
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // The program it was dropped on failed: nothing more to do here.
        }
        finally
        {
            tab.DragEnded(saves, dropped, drop);
        }
    }

    // The button let go, or the mouse lost, before the files are ready: no drag, and the mouse and its cursor are given back at
    // once, though the card's read goes on until it can stop.
    private void LetGo()
    {
        if (_makingReady is { } making && GiveBackMouse(making))
        {
            making.Cancel();
        }
    }

    // The mouse and its cursor given back once for a drag; another one may be getting ready when an earlier one's read ends.
    private bool GiveBackMouse(CancellationTokenSource making)
    {
        if (!ReferenceEquals(_makingReady, making))
        {
            return false;
        }

        _makingReady = null;
        Mouse.OverrideCursor = null;
        ReleaseMouseCapture();
        return true;
    }

    // The list's row an element is in; null outside a row, as on a scroll bar, a header or a group's heading.
    private static ListViewItem? RowAt(DependencyObject? at)
    {
        while (at is not null and not ListViewItem)
        {
            at = at is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        }

        return at as ListViewItem;
    }

    // Files dragged from File Explorer are taken while Add from a file… is on; saves dragged out of this list never are.
    private void SaveList_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = !e.Data.GetDataPresent(OwnDrag) && e.Data.GetDataPresent(DataFormats.FileDrop) && DataContext is CardsTabViewModel { AddItem: { IsShown: true, IsEnabled: true } }
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void SaveList_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(OwnDrag) && DataContext is CardsTabViewModel tab && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            tab.DropFiles(files);
        }

        e.Handled = true;
    }

    // The saves' group (no name) before the LOCKED one.
    private sealed class SavesFirst : IComparer
    {
        public int Compare(object? x, object? y) =>
            string.CompareOrdinal((x as CollectionViewGroup)?.Name as string, (y as CollectionViewGroup)?.Name as string);
    }
}
