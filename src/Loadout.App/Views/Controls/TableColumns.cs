using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.App.Controls;

/// <summary>A column's sort, which its header shows as a chevron.</summary>
public enum TableSort
{
    None,
    Ascending,
    Descending,
}

/// <summary>
/// Sizes a GridView's columns to their data, not to the rows on screen: each column fits its widest
/// value between a minimum and an auto maximum, the fill column takes the rest of the viewport, and
/// a column the user sized keeps its width. The order, the user's widths and the columns the user showed
/// or hid are kept between runs under <c>table.&lt;Key&gt;</c> in <see cref="Store"/>.
/// </summary>
public static class TableColumns
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(TableColumns), new PropertyMetadata(null, OnKeyChanged));

    /// <summary>The id of the column that widens to fill the viewport.</summary>
    public static readonly DependencyProperty FillProperty = DependencyProperty.RegisterAttached(
        "Fill", typeof(string), typeof(TableColumns));

    /// <summary>
    /// True when the fill column narrows, down to its minimum, before the other columns are cut (Core's
    /// <see cref="ColumnSpec.GivesWay"/>): the save list's titles, so Saved shows whole in a narrow window.
    /// </summary>
    public static readonly DependencyProperty FillGivesWayProperty = DependencyProperty.RegisterAttached(
        "FillGivesWay", typeof(bool), typeof(TableColumns), new PropertyMetadata(false));

    /// <summary>True for a column that narrows, down to its minimum, once the fill column has: the widest of them first.</summary>
    public static readonly DependencyProperty GivesWayProperty = DependencyProperty.RegisterAttached(
        "GivesWay", typeof(bool), typeof(TableColumns), new PropertyMetadata(false));

    public static readonly DependencyProperty IdProperty = DependencyProperty.RegisterAttached(
        "Id", typeof(string), typeof(TableColumns));

    /// <summary>The least width; the header's own fitted width (at least 48) when that is wider.</summary>
    public static readonly DependencyProperty MinWidthProperty = DependencyProperty.RegisterAttached(
        "MinWidth", typeof(double), typeof(TableColumns), new PropertyMetadata(48.0));

    /// <summary>The widest a fit makes the column; the user can drag it wider.</summary>
    public static readonly DependencyProperty MaxAutoWidthProperty = DependencyProperty.RegisterAttached(
        "MaxAutoWidth", typeof(double), typeof(TableColumns), new PropertyMetadata(400.0));

    /// <summary>The property to measure for a template column, which has no DisplayMemberBinding.</summary>
    public static readonly DependencyProperty MeasurePathProperty = DependencyProperty.RegisterAttached(
        "MeasurePath", typeof(string), typeof(TableColumns));

    /// <summary>
    /// Room after a right-aligned value, which the cell template's right margin takes, so the next
    /// column's left-aligned text doesn't run into it. A fit counts it in the width.
    /// </summary>
    public static readonly DependencyProperty TrailingGapProperty = DependencyProperty.RegisterAttached(
        "TrailingGap", typeof(double), typeof(TableColumns), new PropertyMetadata(0.0));

    public static double GetTrailingGap(GridViewColumn column) => (double)column.GetValue(TrailingGapProperty);

    public static void SetTrailingGap(GridViewColumn column, double value) => column.SetValue(TrailingGapProperty, value);

    /// <summary>A bool property of the row; where it is true the cell also shows <see cref="ExtraTextProperty"/>.</summary>
    public static readonly DependencyProperty ExtraWhenProperty = DependencyProperty.RegisterAttached(
        "ExtraWhen", typeof(string), typeof(TableColumns));

    public static readonly DependencyProperty ExtraTextProperty = DependencyProperty.RegisterAttached(
        "ExtraText", typeof(string), typeof(TableColumns));

    /// <summary>The cells draw their value as a chip: the label style's capitals, plus <see cref="ChipPadding"/>.</summary>
    public static readonly DependencyProperty ChipProperty = DependencyProperty.RegisterAttached(
        "Chip", typeof(bool), typeof(TableColumns));

    /// <summary>A chip's padding and border, both sides.</summary>
    public const double ChipPadding = 16;

    /// <summary>The column keeps the Width set in XAML and can't be resized.</summary>
    public static readonly DependencyProperty FixedProperty = DependencyProperty.RegisterAttached(
        "Fixed", typeof(bool), typeof(TableColumns));

    /// <summary>The header's menu, and the list's own menu's Columns, show and hide the column; the others always show.</summary>
    public static readonly DependencyProperty OptionalProperty = DependencyProperty.RegisterAttached(
        "Optional", typeof(bool), typeof(TableColumns));

    /// <summary>An <see cref="OptionalProperty"/> column that is hidden until the user shows it.</summary>
    public static readonly DependencyProperty HiddenAtFirstProperty = DependencyProperty.RegisterAttached(
        "HiddenAtFirst", typeof(bool), typeof(TableColumns));

    /// <summary>On the item of the list's own right-click menu that shows and hides the <see cref="OptionalProperty"/> columns: it is filled as that menu opens.</summary>
    public static readonly DependencyProperty HoldsColumnsProperty = DependencyProperty.RegisterAttached(
        "HoldsColumns", typeof(bool), typeof(TableColumns));

    public static readonly DependencyProperty SortDirectionProperty = DependencyProperty.RegisterAttached(
        "SortDirection", typeof(TableSort), typeof(TableColumns), new PropertyMetadata(TableSort.None));

    private static readonly DependencyProperty TableProperty = DependencyProperty.RegisterAttached(
        "Table", typeof(Table), typeof(TableColumns));

    private static readonly DependencyPropertyDescriptor WidthDescriptor =
        DependencyPropertyDescriptor.FromProperty(GridViewColumn.WidthProperty, typeof(GridViewColumn));

    /// <summary>Where the layouts are kept; null keeps nothing.</summary>
    public static UiStateStore? Store { get; set; }

    public static string? GetKey(ListView list) => (string?)list.GetValue(KeyProperty);

    public static void SetKey(ListView list, string? value) => list.SetValue(KeyProperty, value);

    public static string? GetFill(ListView list) => (string?)list.GetValue(FillProperty);

    public static void SetFill(ListView list, string? value) => list.SetValue(FillProperty, value);

    public static bool GetFillGivesWay(ListView list) => (bool)list.GetValue(FillGivesWayProperty);

    public static void SetFillGivesWay(ListView list, bool value) => list.SetValue(FillGivesWayProperty, value);

    public static bool GetGivesWay(GridViewColumn column) => (bool)column.GetValue(GivesWayProperty);

    public static void SetGivesWay(GridViewColumn column, bool value) => column.SetValue(GivesWayProperty, value);

    public static string? GetId(GridViewColumn column) => (string?)column.GetValue(IdProperty);

    public static void SetId(GridViewColumn column, string? value) => column.SetValue(IdProperty, value);

    public static double GetMinWidth(GridViewColumn column) => (double)column.GetValue(MinWidthProperty);

    public static void SetMinWidth(GridViewColumn column, double value) => column.SetValue(MinWidthProperty, value);

    public static double GetMaxAutoWidth(GridViewColumn column) => (double)column.GetValue(MaxAutoWidthProperty);

    public static void SetMaxAutoWidth(GridViewColumn column, double value) => column.SetValue(MaxAutoWidthProperty, value);

    public static string? GetMeasurePath(GridViewColumn column) => (string?)column.GetValue(MeasurePathProperty);

    public static void SetMeasurePath(GridViewColumn column, string? value) => column.SetValue(MeasurePathProperty, value);

    public static string? GetExtraWhen(GridViewColumn column) => (string?)column.GetValue(ExtraWhenProperty);

    public static void SetExtraWhen(GridViewColumn column, string? value) => column.SetValue(ExtraWhenProperty, value);

    public static string? GetExtraText(GridViewColumn column) => (string?)column.GetValue(ExtraTextProperty);

    public static void SetExtraText(GridViewColumn column, string? value) => column.SetValue(ExtraTextProperty, value);

    public static bool GetChip(GridViewColumn column) => (bool)column.GetValue(ChipProperty);

    public static void SetChip(GridViewColumn column, bool value) => column.SetValue(ChipProperty, value);

    public static bool GetFixed(GridViewColumn column) => (bool)column.GetValue(FixedProperty);

    public static void SetFixed(GridViewColumn column, bool value) => column.SetValue(FixedProperty, value);

    public static bool GetOptional(GridViewColumn column) => (bool)column.GetValue(OptionalProperty);

    public static void SetOptional(GridViewColumn column, bool value) => column.SetValue(OptionalProperty, value);

    public static bool GetHiddenAtFirst(GridViewColumn column) => (bool)column.GetValue(HiddenAtFirstProperty);

    public static void SetHiddenAtFirst(GridViewColumn column, bool value) => column.SetValue(HiddenAtFirstProperty, value);

    public static bool GetHoldsColumns(MenuItem item) => (bool)item.GetValue(HoldsColumnsProperty);

    public static void SetHoldsColumns(MenuItem item, bool value) => item.SetValue(HoldsColumnsProperty, value);

    /// <summary>
    /// Fills a menu item of the list's own right-click menu with the check items of its <see cref="OptionalProperty"/>
    /// columns, as the header's menu has them, so the keyboard reaches them too. Called as the menu opens.
    /// </summary>
    public static void FillColumnsMenu(ListView list, MenuItem menu)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(menu);
        menu.Items.Clear();
        foreach (var item in (list.GetValue(TableProperty) as Table)?.ColumnItems() ?? [])
        {
            menu.Items.Add(item);
        }
    }

    public static TableSort GetSortDirection(GridViewColumn column) => (TableSort)column.GetValue(SortDirectionProperty);

    public static void SetSortDirection(GridViewColumn column, TableSort value) => column.SetValue(SortDirectionProperty, value);

    /// <summary>
    /// Leaves a column out while the list has nothing for it, as the Files tab's Changed on the USB stick, whatever the user chose: it isn't
    /// kept with the layout, and comes back at its place and width.
    /// </summary>
    public static void SetAbsent(ListView list, GridViewColumn column, bool absent)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(column);
        (list.GetValue(TableProperty) as Table)?.SetAbsent(column, absent);
    }

    /// <summary>The header's text as drawn: the label style's capitals.</summary>
    public static string HeaderText(object? header) => (header as string ?? string.Empty).ToUpper(CultureInfo.InvariantCulture);

    /// <summary>
    /// The picked rows as text for the clipboard: a line of column names, then a line a row in the order shown, the columns
    /// in their shown order and separated by tabs, each cell the text its column shows (its DisplayMemberBinding's or
    /// MeasurePath's property). A column with neither, such as a cover, is left out. Empty when nothing is picked.
    /// </summary>
    public static string RowsText(ListView list)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (list.View is not GridView view)
        {
            return string.Empty;
        }

        var columns = view.Columns
            .Select(column => (Header: column.Header as string ?? string.Empty, Path: GetMeasurePath(column) ?? (column.DisplayMemberBinding as Binding)?.Path.Path))
            .Where(column => column.Path is not null)
            .ToList();
        var picked = list.Items.Cast<object>().Where(list.SelectedItems.Contains).ToList();
        if (columns.Count == 0 || picked.Count == 0)
        {
            return string.Empty;
        }

        var text = new System.Text.StringBuilder();
        text.AppendJoin('\t', columns.Select(column => column.Header)).Append("\r\n");
        foreach (var item in picked)
        {
            text.AppendJoin('\t', columns.Select(column => Cell(item, column.Path!))).Append("\r\n");
        }

        return text.ToString();
    }

    /// <summary>
    /// A right-click menu's Select all: picks every row of the list the menu was opened on. Its parameter is the menu item
    /// itself, so the list is found when it is chosen.
    /// </summary>
    public static ICommand SelectAllRows { get; } = new SelectAllCommand();

    /// <summary>Ctrl+C in a list: its picked rows go to the clipboard as text (<see cref="RowsText"/>).</summary>
    public static void CopyRows(ListView list)
    {
        var text = RowsText(list);
        if (text.Length == 0)
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another program holds the clipboard; the next try usually works.
        }
    }

    private sealed class SelectAllCommand : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter)
        {
            for (var at = parameter as DependencyObject; at is not null; at = LogicalTreeHelper.GetParent(at) ?? (at as FrameworkElement)?.Parent)
            {
                if (at is ContextMenu { PlacementTarget: ListBox list })
                {
                    list.SelectAll();
                    list.Focus();
                    return;
                }
            }
        }
    }

    // A cell's text on one line: a tab or a line break in it would split the row.
    private static string Cell(object item, string path)
    {
        object? value = item;
        foreach (var name in path.Split('.'))
        {
            value = value?.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(value);
        }

        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        return text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }

    private static void OnKeyChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is ListView list && list.GetValue(TableProperty) is null && e.NewValue is string)
        {
            list.SetValue(TableProperty, new Table(list));
        }
    }

    private sealed class ColumnState
    {
        public double Fitted { get; set; }

        public double Min { get; set; }

        public bool UserSized { get; set; }
    }

    private sealed class Table
    {
        // The GridViewRowPresenter's 6 + 6 cell margin; the header's 6 + 6 padding, which lines its
        // text up with the cells, and the sort chevron (5 + 8).
        private const double CellPadding = 12;
        private const double HeaderPadding = 12 + 13;
        private const int MeasureAll = 5000;
        private const int MeasureLongest = 200;

        private readonly ListView _list;
        private readonly Dictionary<GridViewColumn, ColumnState> _states = [];
        private readonly HashSet<GridViewColumn> _absent = [];
        private readonly Dictionary<(Type, string), PropertyInfo?> _properties = [];
        private readonly HashSet<INotifyPropertyChanged> _followed = new(ReferenceEqualityComparer.Instance);
        private readonly DispatcherTimer _fitTimer;
        private readonly DispatcherTimer _saveTimer;
        private readonly ContextMenu _menu = new();

        // The list's own menu for its rows, from its XAML: shown on the rows and the empty space; the columns' menu is the headers'.
        private ContextMenu? _rowMenu;
        private readonly MenuItem _sortBy = new() { Header = "Sort by" };

        // Under the check items of the columns that can be hidden, which come first in the headers' menu; none without any.
        private readonly Separator _columnsEnd = new() { Visibility = Visibility.Collapsed };
        private readonly MenuItem _fitColumn = new() { Header = "Size column to fit" };
        private GridView? _view;
        private List<GridViewColumn>? _defaultOrder;

        // Every column in its place, the hidden ones too; the view holds those shown.
        private List<GridViewColumn> _order = [];
        private ScrollViewer? _scroller;
        private Window? _window;
        private GridViewColumn? _menuColumn;
        private TextBlock? _cellProbe;
        private TextBlock? _headerProbe;
        private double _probeDpi;
        private FitMode? _pending;
        private DateTime _lastFit;
        private bool _fitting;
        private bool _restoring;

        // True once the columns were first laid out as kept, or as the XAML has them at first.
        private bool _laid;

        public Table(ListView list)
        {
            _list = list;
            _fitTimer = new DispatcherTimer(DispatcherPriority.Background, list.Dispatcher);
            _fitTimer.Tick += (_, _) => RunPendingFit();
            _saveTimer = new DispatcherTimer(DispatcherPriority.Background, list.Dispatcher) { Interval = TimeSpan.FromMilliseconds(500) };
            _saveTimer.Tick += (_, _) => Save();
            _fitColumn.Click += (_, _) =>
            {
                if (_menuColumn is not null)
                {
                    FitColumn(_menuColumn);
                }
            };
            var fitAll = new MenuItem { Header = "Size all columns to fit", InputGestureText = "Ctrl+NumPad +" };
            fitAll.Click += (_, _) => FitAll();
            var reset = new MenuItem { Header = "Reset columns" };
            reset.Click += (_, _) => Reset();
            _menu.Items.Add(_columnsEnd);
            _menu.Items.Add(_sortBy);
            _menu.Items.Add(new Separator());
            _menu.Items.Add(_fitColumn);
            _menu.Items.Add(fitAll);
            _menu.Items.Add(reset);
            list.Loaded += OnLoaded;
            list.Unloaded += OnUnloaded;
        }

        private string StoreKey => "table." + GetKey(_list);

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_list.View is not GridView view || _view is not null)
            {
                return;
            }

            _view = view;
            if (_defaultOrder is null)
            {
                _defaultOrder = [.. view.Columns];
                _order = [.. _defaultOrder];
            }

            _list.ApplyTemplate();
            _scroller = Descendant<ScrollViewer>(_list);
            _window = Window.GetWindow(_list);
            MakeProbes();
            foreach (var column in _order)
            {
                _states[column] = new ColumnState { Min = MinOf(column) };
                WidthDescriptor.AddValueChanged(column, OnWidthChanged);
            }

            Restore();
            Lay(Present());
            view.Columns.CollectionChanged += OnColumnsChanged;
            ((INotifyCollectionChanged)_list.Items).CollectionChanged += OnItemsChanged;
            FollowAll();
            _list.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnDragCompleted), handledEventsToo: true);
            _list.PreviewKeyDown += OnKeyDown;
            _list.ContextMenuOpening += OnMenuOpening;
            if (_list.ContextMenu is { } own && own != _menu)
            {
                _rowMenu = own;
            }

            _list.ContextMenu = _menu;
            if (_scroller is not null)
            {
                _scroller.ScrollChanged += OnScrollChanged;
            }

            if (_window is not null)
            {
                _window.DpiChanged += OnDpiChanged;
                _window.Closing += OnClosing;
            }

            Fit(FitMode.Exact);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_view is null)
            {
                return;
            }

            Flush();
            _fitTimer.Stop();
            _pending = null;
            foreach (var column in _order)
            {
                WidthDescriptor.RemoveValueChanged(column, OnWidthChanged);
            }

            _view.Columns.CollectionChanged -= OnColumnsChanged;
            ((INotifyCollectionChanged)_list.Items).CollectionChanged -= OnItemsChanged;
            Leave(_followed.ToList());
            _list.RemoveHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler(OnDragCompleted));
            _list.PreviewKeyDown -= OnKeyDown;
            _list.ContextMenuOpening -= OnMenuOpening;
            if (_scroller is not null)
            {
                _scroller.ScrollChanged -= OnScrollChanged;
            }

            if (_window is not null)
            {
                _window.DpiChanged -= OnDpiChanged;
                _window.Closing -= OnClosing;
            }

            _view = null;
            _scroller = null;
            _window = null;
        }

        private void OnClosing(object? sender, CancelEventArgs e) => Flush();

        private void OnDpiChanged(object sender, DpiChangedEventArgs e)
        {
            RequestFit(FitMode.Exact);
        }

        private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.ViewportWidthChange != 0)
            {
                Fit(FitMode.FillOnly);
            }
        }

        // A Reset (a new list, a sort's clear-and-refill) fits exactly; rows arriving one by one
        // only grow the columns; a removal changes nothing under the pointer.
        private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Reset:
                    FollowAll();
                    RequestFit(FitMode.Exact);
                    break;
                case NotifyCollectionChangedAction.Remove:
                    Leave(e.OldItems);
                    break;
                case NotifyCollectionChangedAction.Add:
                case NotifyCollectionChangedAction.Replace:
                    Leave(e.Action == NotifyCollectionChangedAction.Replace ? e.OldItems : null);
                    Follow(e.NewItems);
                    RequestFit(FitMode.GrowOnly);
                    break;
            }
        }

        // Some lists write what they learn into the rows that stand there, such as Artwork's "On this PC": the column grows with it, as with a new row.
        private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!_list.Dispatcher.CheckAccess())
            {
                _list.Dispatcher.BeginInvoke(() => OnRowChanged(sender, e));
            }
            else if (_view?.Columns.Any(column => string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == PathOf(column)) == true)
            {
                RequestFit(FitMode.GrowOnly);
            }
        }

        private void FollowAll()
        {
            Leave(_followed.ToList());
            Follow(_list.ItemsSource ?? _list.Items);
        }

        private void Follow(IEnumerable? rows)
        {
            foreach (var row in rows?.OfType<INotifyPropertyChanged>() ?? [])
            {
                if (_followed.Add(row))
                {
                    row.PropertyChanged += OnRowChanged;
                }
            }
        }

        private void Leave(IEnumerable? rows)
        {
            foreach (var row in rows?.OfType<INotifyPropertyChanged>() ?? [])
            {
                if (_followed.Remove(row))
                {
                    row.PropertyChanged -= OnRowChanged;
                }
            }
        }

        // The property of a row the column is as wide as.
        private static string? PathOf(GridViewColumn column) => GetMeasurePath(column) ?? (column.DisplayMemberBinding as Binding)?.Path.Path;

        private void RequestFit(FitMode mode)
        {
            _pending = _pending == FitMode.Exact || mode == FitMode.Exact ? FitMode.Exact : FitMode.GrowOnly;
            if (_fitTimer.IsEnabled)
            {
                return;
            }

            var wait = _lastFit + TimeSpan.FromMilliseconds(250) - DateTime.UtcNow;
            _fitTimer.Interval = mode == FitMode.Exact || wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
            _fitTimer.Start();
        }

        private void RunPendingFit()
        {
            _fitTimer.Stop();
            if (_pending is { } mode)
            {
                _pending = null;
                Fit(mode);
            }
        }

        private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Move && !_restoring && _view is not null)
            {
                // The user dragged a header: the hidden columns keep their places among the others.
                _order = [.. TableLayout.WithHidden(Ids(_order), Ids(_view.Columns)).Select(ById)];
                ScheduleSave();
            }
        }

        // Each column by its id, its place in the XAML for one without.
        private string IdOf(GridViewColumn column) => GetId(column) ?? "#" + _defaultOrder!.IndexOf(column).ToString(CultureInfo.InvariantCulture);

        private List<string> Ids(IEnumerable<GridViewColumn> columns) => [.. columns.Select(IdOf)];

        private GridViewColumn ById(string id) => _order.First(column => string.Equals(IdOf(column), id, StringComparison.Ordinal));

        /// <summary>The check items that show and hide the optional columns, in their order in the XAML: Cover, Icon, Folder.</summary>
        public List<MenuItem> ColumnItems()
        {
            if (_view is null || _defaultOrder is null)
            {
                return [];
            }

            var items = new List<MenuItem>();
            foreach (var column in _defaultOrder.Where(GetOptional))
            {
                var item = new MenuItem { Header = column.Header as string, IsCheckable = true, IsChecked = _view.Columns.Contains(column) };
                item.Click += (_, _) => ShowColumn(column, item.IsChecked);
                items.Add(item);
            }

            return items;
        }

        /// <summary>Leaves a column out, or shows it again (<see cref="TableColumns.SetAbsent"/>).</summary>
        public void SetAbsent(GridViewColumn column, bool absent)
        {
            if ((absent ? _absent.Add(column) : _absent.Remove(column)) && _view is not null)
            {
                Lay(Present());
                Fit(FitMode.Exact);
            }
        }

        // The columns shown now, with those that were absent.
        private List<GridViewColumn> Present() => [.. _order.Where(column => _view!.Columns.Contains(column) || !GetOptional(column))];

        // Shows or hides a column, kept as the order and the widths are.
        private void ShowColumn(GridViewColumn column, bool show)
        {
            if (_view is null || show == _view.Columns.Contains(column))
            {
                return;
            }

            Lay([.. _order.Where(each => each == column ? show : _view.Columns.Contains(each))]);
            SortByOneShown();
            Fit(FitMode.Exact);
            ScheduleSave();
        }

        // Rows sorted by a column hidden now are sorted by the first one shown that has a sort, so a header always says how.
        private void SortByOneShown()
        {
            if (_order.FirstOrDefault(column => !_view!.Columns.Contains(column) && GetSortDirection(column) != TableSort.None) is not { } hidden)
            {
                return;
            }

            SetSortDirection(hidden, TableSort.None);
            if (_view!.Columns.FirstOrDefault(column => GameColumnSort.PathOf(column) is not null) is { } sorted)
            {
                GameColumnSort.Sort(_list, sorted);
            }
        }

        // The view's columns made these but for the absent, in this order, each already there staying the same.
        private void Lay(List<GridViewColumn> columns)
        {
            columns.RemoveAll(_absent.Contains);
            _restoring = true;
            try
            {
                foreach (var gone in _view!.Columns.Where(column => !columns.Contains(column)).ToList())
                {
                    _view.Columns.Remove(gone);
                }

                for (var i = 0; i < columns.Count; i++)
                {
                    var at = _view.Columns.IndexOf(columns[i]);
                    if (at < 0)
                    {
                        _view.Columns.Insert(i, columns[i]);
                    }
                    else if (at != i)
                    {
                        _view.Columns.Move(at, i);
                    }
                }
            }
            finally
            {
                _restoring = false;
            }
        }

        // The built-in gripper double-click sets Width to NaN, which sizes to the rows on screen
        // only; the data fit replaces it. A width below the minimum goes back to the minimum.
        private void OnWidthChanged(object? sender, EventArgs e)
        {
            if (_fitting || _restoring || sender is not GridViewColumn column || !_states.TryGetValue(column, out var state))
            {
                return;
            }

            if (double.IsNaN(column.Width))
            {
                state.UserSized = false;
                _list.Dispatcher.InvokeAsync(() => FitColumn(column), DispatcherPriority.Loaded);
            }
            else if (column.Width < state.Min || (GetFixed(column) && column.Width != state.Min))
            {
                SetWidth(column, state.Min);
            }
        }

        private void OnDragCompleted(object sender, DragCompletedEventArgs e)
        {
            if (e.HorizontalChange == 0 || Ancestor<GridViewColumnHeader>(e.OriginalSource as DependencyObject) is not { Column: { } column }
                || !_states.TryGetValue(column, out var state))
            {
                return;
            }

            state.UserSized = true;
            Fit(FitMode.FillOnly);
            ScheduleSave();
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Add && Keyboard.Modifiers == ModifierKeys.Control)
            {
                FitAll();
                e.Handled = true;
            }
        }

        private void OnMenuOpening(object sender, ContextMenuEventArgs e)
        {
            var header = Ancestor<GridViewColumnHeader>(e.OriginalSource as DependencyObject);
            _list.ContextMenu = _rowMenu is not null && header is null ? _rowMenu : _menu;
            if (_list.ContextMenu != _menu)
            {
                // Here, where the menu is the rows' for sure: a handler of the page's own runs before, when the list may still have the headers'.
                if (_rowMenu!.Items.OfType<MenuItem>().FirstOrDefault(GetHoldsColumns) is { } columnsItem)
                {
                    FillColumnsMenu(_list, columnsItem);
                }

                return;
            }

            while (!ReferenceEquals(_menu.Items[0], _columnsEnd))
            {
                _menu.Items.RemoveAt(0);
            }

            var columns = ColumnItems();
            for (var i = 0; i < columns.Count; i++)
            {
                _menu.Items.Insert(i, columns[i]);
            }

            _columnsEnd.Visibility = columns.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _menuColumn = header?.Column;
            _fitColumn.Visibility = _menuColumn is null || GetFixed(_menuColumn) ? Visibility.Collapsed : Visibility.Visible;
            _sortBy.Items.Clear();
            if (_view is null)
            {
                return;
            }

            foreach (var column in _view.Columns.Where(column => GameColumnSort.PathOf(column) is not null))
            {
                var item = new MenuItem { Header = column.Header as string, IsChecked = GetSortDirection(column) != TableSort.None };
                item.Click += (_, _) => GameColumnSort.Sort(_list, column);
                _sortBy.Items.Add(item);
            }
        }

        private void FitAll()
        {
            foreach (var state in _states.Values)
            {
                state.UserSized = false;
            }

            Fit(FitMode.Exact);
            ScheduleSave();
        }

        private void FitColumn(GridViewColumn column)
        {
            if (!_states.TryGetValue(column, out var state))
            {
                return;
            }

            state.UserSized = false;
            Fit(FitMode.FillOnly, column);
            ScheduleSave();
        }

        private void Reset()
        {
            if (_view is null || _defaultOrder is null)
            {
                return;
            }

            _order = [.. _defaultOrder];
            Lay([.. _order.Where(column => !GetHiddenAtFirst(column))]);
            SortByOneShown();
            foreach (var state in _states.Values)
            {
                state.UserSized = false;
            }

            _saveTimer.Stop();
            Fit(FitMode.Exact);
            try
            {
                Store?.Delete(StoreKey);
            }
            catch (Exception)
            {
                // A layout that stays saved only comes back at the next start.
            }
        }

        // Fits the columns. With `only`, that column fits exactly and the rest keep their fit.
        private void Fit(FitMode mode, GridViewColumn? only = null)
        {
            if (_view is null)
            {
                return;
            }

            if (_probeDpi != VisualTreeHelper.GetDpi(_list).PixelsPerDip)
            {
                MakeProbes();
            }

            var columns = _view.Columns;
            var fill = GetFill(_list);
            var cache = new Dictionary<string, double>(StringComparer.Ordinal);
            var specs = new ColumnSpec[columns.Count];
            for (var i = 0; i < columns.Count; i++)
            {
                var column = columns[i];
                var state = _states[column];
                var measure = !state.UserSized && !GetFixed(column) && (only is null ? mode != FitMode.FillOnly : column == only);
                var natural = measure ? Natural(column, cache) : 0;
                var current = double.IsNaN(column.Width) ? column.ActualWidth : column.Width;
                var fills = string.Equals(GetId(column), fill, StringComparison.Ordinal);
                var spec = new ColumnSpec(
                    natural, state.Min, GetMaxAutoWidth(column), state.Fitted, current, state.UserSized, GetFixed(column), fills,
                    fills ? GetFillGivesWay(_list) : GetGivesWay(column));
                if (column == only)
                {
                    spec = spec with { Fitted = ColumnFit.Compute([spec], 0, FitMode.Exact).Fitted[0] };
                }

                specs[i] = spec;
            }

            var result = ColumnFit.Compute(specs, _scroller?.ViewportWidth ?? 0, mode, 1 / VisualTreeHelper.GetDpi(_list).DpiScaleX);
            _fitting = true;
            try
            {
                for (var i = 0; i < columns.Count; i++)
                {
                    _states[columns[i]].Fitted = result.Fitted[i];
                    if (!GetFixed(columns[i]) && columns[i].Width != result.Widths[i])
                    {
                        columns[i].Width = result.Widths[i];
                    }
                }
            }
            finally
            {
                _fitting = false;
            }

            _lastFit = DateTime.UtcNow;
        }

        private void SetWidth(GridViewColumn column, double width)
        {
            _fitting = true;
            try
            {
                column.Width = width;
            }
            finally
            {
                _fitting = false;
            }
        }

        // The widest of the header and every row's value, padding included: the data, not the
        // realized rows, so a long title below the fold still fits.
        private double Natural(GridViewColumn column, Dictionary<string, double> cache)
        {
            var header = Measure(_headerProbe, HeaderText(column.Header), cache: null) + HeaderPadding;
            var path = PathOf(column);
            var cells = 0.0;
            if (path is not null)
            {
                var extraWhen = GetExtraWhen(column);
                var extra = GetExtraText(column) is { Length: > 0 } text ? 4 + Measure(_cellProbe, text, cache) : 0;

                // Every row of the source, those Find a game hides too: no column moves as it is typed in.
                var all = (_list.ItemsSource ?? _list.Items).Cast<object>().ToList();
                var rows = all.Select(item => (Text: Text(item, path), Extra: extraWhen is not null && Read(item, extraWhen) is true));
                if (all.Count > MeasureAll)
                {
                    rows = rows.OrderByDescending(row => row.Text.Length).Take(MeasureLongest);
                }

                var chips = GetChip(column) ? new Dictionary<string, double>() : null;
                foreach (var (value, hasExtra) in rows)
                {
                    var width = chips is null
                        ? Measure(_cellProbe, value, cache)
                        : Measure(_headerProbe, value.ToUpper(CultureInfo.InvariantCulture), chips) + ChipPadding;
                    cells = Math.Max(cells, width + (hasExtra ? extra : 0));
                }

                cells += CellPadding + GetTrailingGap(column);
            }

            return Math.Ceiling(Math.Max(header, cells)) + 1;
        }

        private double MinOf(GridViewColumn column)
        {
            if (GetFixed(column))
            {
                return column.Width;
            }

            var header = Math.Ceiling(Measure(_headerProbe, HeaderText(column.Header), cache: null) + HeaderPadding) + 1;
            return Math.Max(Math.Max(GetMinWidth(column), 48), header);
        }

        // Off-tree texts in the cell and header styles, as the list draws them. At another scale they are made again.
        private void MakeProbes()
        {
            _probeDpi = VisualTreeHelper.GetDpi(_list).PixelsPerDip;
            _cellProbe = TextProbe.In(_list, _list.TryFindResource("Text.Cell") as Style);
            _headerProbe = TextProbe.In(_list, _list.TryFindResource("Text.Label") as Style);
        }

        private static double Measure(TextBlock? probe, string text, Dictionary<string, double>? cache)
        {
            if (probe is null || text.Length == 0)
            {
                return 0;
            }

            if (cache is not null && cache.TryGetValue(text, out var known))
            {
                return known;
            }

            var width = probe.WidthOf(text);
            cache?.Add(text, width);
            return width;
        }

        private string Text(object item, string path) => Convert.ToString(Read(item, path), CultureInfo.InvariantCulture) ?? string.Empty;

        private object? Read(object item, string path)
        {
            var key = (item.GetType(), path);
            if (!_properties.TryGetValue(key, out var property))
            {
                property = key.Item1.GetProperty(path, BindingFlags.Instance | BindingFlags.Public);
                _properties[key] = property;
            }

            return property?.GetValue(item);
        }

        // The saved order is applied and the saved widths become user-sized, before the first fit.
        private void Restore()
        {
            if (_view is null || _defaultOrder is null)
            {
                return;
            }

            TableLayout? layout = null;
            try
            {
                layout = TableLayout.Parse(Store?.Get(StoreKey));
            }
            catch (Exception)
            {
                // As none kept.
            }

            // No layout kept: the order stays as it is, and a column hidden at first is hidden, unless shown since.
            if (layout is null)
            {
                if (!_laid)
                {
                    Lay([.. _order.Where(column => !GetHiddenAtFirst(column))]);
                }

                _laid = true;
                return;
            }

            _laid = true;
            _order = [.. layout.Arrange(Ids(_defaultOrder)).Select(ById)];
            Lay([.. _order.Where(column => !GetOptional(column) || layout.Shows(IdOf(column), atFirst: !GetHiddenAtFirst(column)))]);
            var byId = _order.ToDictionary(IdOf, StringComparer.Ordinal);
            _restoring = true;
            try
            {
                foreach (var (id, width) in layout.Widths)
                {
                    if (byId.TryGetValue(id, out var column) && !GetFixed(column))
                    {
                        var state = _states[column];
                        state.UserSized = true;
                        column.Width = Math.Max(width, state.Min);
                    }
                }
            }
            finally
            {
                _restoring = false;
            }
        }

        private void ScheduleSave()
        {
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void Flush()
        {
            if (_saveTimer.IsEnabled)
            {
                Save();
            }
        }

        private void Save()
        {
            _saveTimer.Stop();
            if (_view is null || Store is null)
            {
                return;
            }

            var layout = new TableLayout(
                _order.Select(GetId).OfType<string>().ToList(),
                _order
                    .Where(column => GetId(column) is not null && _states.TryGetValue(column, out var state) && state.UserSized)
                    .ToDictionary(column => GetId(column)!, column => Math.Round(_view.Columns.Contains(column) ? column.ActualWidth : column.Width, 2), StringComparer.Ordinal))
            {
                // Only those not as the XAML has them at first, so a table whose columns can't be hidden keeps none.
                Shown = _order
                    .Where(column => GetId(column) is not null && GetOptional(column) && _view.Columns.Contains(column) == GetHiddenAtFirst(column))
                    .ToDictionary(column => GetId(column)!, _view.Columns.Contains, StringComparer.Ordinal),
            };
            try
            {
                Store.Set(StoreKey, layout.ToJson());
            }
            catch (Exception)
            {
                // Losing a layout only costs a re-fit at the next start.
            }
        }

        private static T? Ancestor<T>(DependencyObject? node)
            where T : DependencyObject
        {
            while (node is not null and not T)
            {
                node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
            }

            return node as T;
        }

        private static T? Descendant<T>(DependencyObject node)
            where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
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
    }
}
