using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Loadout.App.Controls;

namespace Loadout.App;

/// <summary>
/// Rows that sort themselves (the Memory cards tab's save list, whose locked group stays last): a header's click, or the
/// header menu's Sort by, hands them the column's path and direction instead of sorting the list in place.
/// </summary>
public interface ISortsByColumn
{
    /// <summary>The path the rows are sorted by now.</summary>
    string SortPath { get; }

    /// <summary>True while they are sorted from last to first.</summary>
    bool SortDescending { get; }

    /// <summary>Sorts them by the column of <paramref name="path"/>.</summary>
    void SortBy(string path, bool descending);
}

public static class GameColumnSort
{
    private static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled",
        typeof(bool),
        typeof(GameColumnSort));

    /// <summary>
    /// The property a column sorts by when it draws its cells with a template, which leaves it
    /// without a DisplayMemberBinding to take the property from.
    /// </summary>
    public static readonly DependencyProperty SortPathProperty = DependencyProperty.RegisterAttached(
        "SortPath",
        typeof(string),
        typeof(GameColumnSort));

    public static string? GetSortPath(GridViewColumn column) => (string?)column?.GetValue(SortPathProperty);

    public static void SetSortPath(GridViewColumn column, string? value) => column?.SetValue(SortPathProperty, value);

    /// <summary>The property a column sorts by: its SortPath, or else its DisplayMemberBinding's.</summary>
    public static string? PathOf(GridViewColumn column)
    {
        ArgumentNullException.ThrowIfNull(column);
        var path = GetSortPath(column) ?? (column.DisplayMemberBinding as Binding)?.Path.Path;
        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    public static void Enable(ListView list)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (list.GetValue(EnabledProperty) is true)
        {
            return;
        }

        list.SetValue(EnabledProperty, true);
        list.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(OnClick));
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is ListView list && e.OriginalSource is GridViewColumnHeader { Column: { } column })
        {
            Sort(list, column);
        }
    }

    /// <summary>
    /// Sorts the rows by the column, ascending, or descending when it is already sorted ascending,
    /// and marks the column's direction for the header's chevron.
    /// </summary>
    public static void Sort(ListView list, GridViewColumn column)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(column);
        var path = PathOf(column);
        var sorts = list.ItemsSource as ISortsByColumn;
        if (path is null || list.ItemsSource is not IList source || (source.Count == 0 && sorts is null))
        {
            return;
        }

        var descending = TableColumns.GetSortDirection(column) == TableSort.Ascending;
        MarkSorted(list, column, descending);
        if (sorts is not null)
        {
            sorts.SortBy(path, descending);
            return;
        }

        var rows = new object[source.Count];
        source.CopyTo(rows, 0);
        Array.Sort(rows, (left, right) =>
        {
            var compared = Compare(Read(left, path), Read(right, path));
            return descending ? -compared : compared;
        });
        source.Clear();
        foreach (var row in rows)
        {
            source.Add(row);
        }
    }

    /// <summary>
    /// Marks, for the header's chevron, the column rows that sort themselves (<see cref="ISortsByColumn"/>) are sorted by: a
    /// list made again as its page shows gets the session's sort back on its header.
    /// </summary>
    public static void ShowSort(ListView list)
    {
        ArgumentNullException.ThrowIfNull(list);
        if (list.ItemsSource is ISortsByColumn sorts && list.View is GridView view
            && view.Columns.FirstOrDefault(column => PathOf(column) == sorts.SortPath) is { } sorted)
        {
            MarkSorted(list, sorted, sorts.SortDescending);
        }
    }

    // The column's chevron set, the others' cleared.
    private static void MarkSorted(ListView list, GridViewColumn column, bool descending)
    {
        if (list.View is GridView view)
        {
            foreach (var other in view.Columns)
            {
                TableColumns.SetSortDirection(other, TableSort.None);
            }
        }

        TableColumns.SetSortDirection(column, descending ? TableSort.Descending : TableSort.Ascending);
    }

    // Values of one comparable type (numbers, dates) compare as themselves, so Size sorts by its
    // sectors and not by its text. Anything else compares as text, ignoring case.
    private static int Compare(object? left, object? right)
    {
        if (left is IComparable comparable && right is not null && left.GetType() == right.GetType())
        {
            return comparable.CompareTo(right);
        }

        return string.Compare(Text(left), Text(right), StringComparison.OrdinalIgnoreCase);
    }

    private static string Text(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

    private static object? Read(object? item, string path) =>
        item?.GetType().GetProperty(path, BindingFlags.Instance | BindingFlags.Public)?.GetValue(item);
}
