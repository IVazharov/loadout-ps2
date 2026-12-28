using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;

namespace Loadout.App.Controls;

/// <summary>
/// A list whose selection its bound source may refuse, as the page rail's when "Leave PS2 Setup?" is answered Stay
/// (<c>MainViewModel.SelectedPage</c>): with <c>Selections.FollowsSource</c> set, once a selection change is over and
/// the source has answered, the list shows the source's item again, and the row clicked is no longer selected, so a click
/// on it again is a new change, which asks again. WPF's selector otherwise keeps the row clicked selected while its
/// selected item goes back.
/// </summary>
public static class Selections
{
    public static readonly DependencyProperty FollowsSourceProperty = DependencyProperty.RegisterAttached(
        "FollowsSource",
        typeof(bool),
        typeof(Selections),
        new PropertyMetadata(false, OnFollowsSourceChanged));

    public static bool GetFollowsSource(ListBox list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return (bool)list.GetValue(FollowsSourceProperty);
    }

    public static void SetFollowsSource(ListBox list, bool value)
    {
        ArgumentNullException.ThrowIfNull(list);
        list.SetValue(FollowsSourceProperty, value);
    }

    private static void OnFollowsSourceChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not ListBox list)
        {
            return;
        }

        list.SelectionChanged -= OnSelectionChanged;
        if (e.NewValue is true)
        {
            list.SelectionChanged += OnSelectionChanged;
        }
    }

    /// <summary>
    /// Selects one row and no other. Where it is selected already, only the others go: unselected in between, a game would lose the changes
    /// typed for it and not saved.
    /// </summary>
    public static void SelectAlone(this ListBox list, object item)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(item);
        if (!list.SelectedItems.Contains(item))
        {
            list.SelectedItem = item;
            return;
        }

        foreach (var other in list.SelectedItems.Cast<object>().Where(row => !Equals(row, item)).ToList())
        {
            list.SelectedItems.Remove(other);
        }
    }

    // After the source's answer, which it may give later (MainViewModel tells the rail again at Background priority).
    private static void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var list = (ListBox)sender;
        list.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => Follow(list));
    }

    // The source's item selected, and each row's own selection as it says: its row first, so the list never has none.
    private static void Follow(ListBox list)
    {
        BindingOperations.GetBindingExpression(list, Selector.SelectedItemProperty)?.UpdateTarget();
        var selected = list.SelectedItem;
        if (selected is not null && list.ItemContainerGenerator.ContainerFromItem(selected) is ListBoxItem { IsSelected: false } own)
        {
            own.SetCurrentValue(ListBoxItem.IsSelectedProperty, true);
        }

        foreach (var item in list.Items)
        {
            if (!Equals(item, selected) && list.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem { IsSelected: true } row)
            {
                row.SetCurrentValue(ListBoxItem.IsSelectedProperty, false);
            }
        }
    }
}
