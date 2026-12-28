using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Loadout.App;

/// <summary>
/// The panel of PS2 Setup's tab "Start-up menu" (<see cref="MenuTabViewModel"/>). What stays here is what a binding
/// can't do: the keys (Alt+Up and Alt+Down move the item, F2 is Rename…, Del is Remove, Insert is Add item…), the first
/// column's header ("Name", PS2BBL's "Hold"), and the keyboard on the row selected after an edit, whose list is made again.
/// </summary>
public partial class StartupMenuPanel : UserControl
{
    private MenuTabViewModel? _model;

    // True when an edit came from a key in the list: the row it selects takes the keyboard afterwards.
    private bool _focusRow;

    // How many times the row selected was given, which tells whether a key's command made an edit.
    private int _rowShows;

    // The room the list keeps beside the details panel: its top margin, its header and five rows of 32 px; and the room
    // the panel takes besides its text (its margin, padding and border), and the fewest of its lines it shows (four).
    private const double ListRoom = 12 + (6 * 32);

    private const double PanelChrome = 8 + 12 + 2;

    private const double PanelLeast = 4 * 18;

    private const double PanelMost = 220;

    public StartupMenuPanel()
    {
        InitializeComponent();

        // Fitted again when the room changes: the tab's size, or a row the panel's room depends on (the menu's head, the
        // toolbar row, the save bar), never on every layout pass in the window.
        MenuGrid.SizeChanged += (_, _) => FitDetails();
        foreach (var row in MenuGrid.Children.OfType<FrameworkElement>().Where(child => Grid.GetRow(child) is 0 or 2 or 4))
        {
            row.SizeChanged += (_, _) => FitDetails();
        }

        // The selected row stays in view whenever the list's height changes: Show details opens or closes, the panel is
        // fitted, the window is resized (U1); the toolbar acts on it, so it is never out of sight.
        RowList.SizeChanged += (_, e) =>
        {
            if (e.HeightChanged)
            {
                KeepSelectedInView();
            }
        };
    }

    // The details panel takes up to 220 px, and no more than leaves the list five rows; on a small page it shrinks to
    // about four lines and scrolls. The other rows' heights don't depend on it, so this settles.
    private void FitDetails()
    {
        var rows = MenuGrid.RowDefinitions;
        var others = rows[0].ActualHeight + rows[2].ActualHeight + rows[4].ActualHeight;
        var most = Math.Clamp(MenuGrid.ActualHeight - others - ListRoom - PanelChrome, PanelLeast, PanelMost);
        if (Math.Abs(DetailsScroll.MaxHeight - most) > 0.5)
        {
            DetailsScroll.MaxHeight = most;
        }
    }

    private void Panel_OnLoaded(object sender, RoutedEventArgs e) => Attach(DataContext as MenuTabViewModel);

    private void Panel_OnUnloaded(object sender, RoutedEventArgs e) => Attach(null);

    private void Panel_OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded)
        {
            Attach(DataContext as MenuTabViewModel);
        }
    }

    // Follows the tab's menu (the header) and its row selected after an edit while the panel shows.
    private void Attach(MenuTabViewModel? model)
    {
        if (_model is not null)
        {
            _model.PropertyChanged -= Model_OnPropertyChanged;
        }

        _model = model;
        if (_model is not null)
        {
            _model.PropertyChanged += Model_OnPropertyChanged;
            ShowHeader();
        }
    }

    private void Model_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(MenuTabViewModel.IsButtons))
        {
            ShowHeader();
        }

        // Raised after the rows of every edit: once the list is made again, the row selected shows, and takes the
        // keyboard when the edit came from the list or the button pressed is off now.
        if (e.PropertyName == nameof(MenuTabViewModel.SelectedRow))
        {
            _rowShows++;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, AfterEdit);
        }

        // After a read the rows are made again: the row selected shows (U1).
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(MenuTabViewModel.Rows))
        {
            KeepSelectedInView();
        }
    }

    // Brings the selected row into view once the list is laid out (a list with no height, not shown, is left); a row in
    // view already doesn't move.
    private void KeepSelectedInView() =>
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var index = RowList.SelectedIndex;
            if (index >= 0 && RowList.ActualHeight > 0 && Descendant<VirtualizingStackPanel>(RowList) is { } rows)
            {
                rows.BringIndexIntoViewPublic(index);
            }
        });

    // "Start them from +OPL2" goes with its line, once it is done: the keyboard then is on the menu's row.
    private void StartsLeft_OnClick(object sender, RoutedEventArgs e) => _focusRow = true;

    private void ShowHeader() => NameColumn.Header = _model?.IsButtons == true ? "Hold" : "Name";

    // By the row's index, not its value: two rows can be equal (OSDMenu's separators of one name, an item twice).
    private void AfterEdit()
    {
        var index = RowList.SelectedIndex;
        var focus = _focusRow || Keyboard.FocusedElement is UIElement { IsEnabled: false }
            || (Keyboard.FocusedElement is ListViewItem item && RowList.ItemContainerGenerator.IndexFromContainer(item) != index);
        _focusRow = false;
        if (index < 0 || !RowList.IsVisible)
        {
            return;
        }

        if (Descendant<VirtualizingStackPanel>(RowList) is { } rows)
        {
            rows.BringIndexIntoViewPublic(index);
        }

        if (!focus)
        {
            return;
        }

        RowList.UpdateLayout();
        if (RowList.ItemContainerGenerator.ContainerFromIndex(index) is ListViewItem row)
        {
            row.Focus();
        }
        else
        {
            RowList.Focus();
        }
    }

    private static T? Descendant<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found)
            {
                return found;
            }

            if (Descendant<T>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    // The tab's keys, from anywhere on it but a box or a list of choices, which take their own; a key is taken only while
    // what it does can be done, and the keyboard goes to the row only when an edit followed (not after a dialog cancelled).
    private void Panel_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (_model is null || Keyboard.FocusedElement is TextBoxBase or ComboBox or ComboBoxItem)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        (ICommand? Command, bool Can) action = (key, Keyboard.Modifiers) switch
        {
            (Key.Up, ModifierKeys.Alt) => (_model.MoveUpCommand, _model.CanMoveUp),
            (Key.Down, ModifierKeys.Alt) => (_model.MoveDownCommand, _model.CanMoveDown),
            (Key.F2, ModifierKeys.None) => (_model.RenameCommand, _model.CanRename),
            (Key.Delete, ModifierKeys.None) => (_model.RemoveCommand, _model.CanRemove),
            (Key.Insert, ModifierKeys.None) => (_model.AddCommand, _model.CanAdd),
            _ => (null, false),
        };
        if (action is not { Command: { } command, Can: true })
        {
            return;
        }

        e.Handled = true;
        var shown = _rowShows;
        _focusRow = RowList.IsKeyboardFocusWithin;
        command.Execute(null);
        if (_rowShows == shown)
        {
            _focusRow = false;
        }
    }
}
