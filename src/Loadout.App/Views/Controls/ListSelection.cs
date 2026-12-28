using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Loadout.Drives;

namespace Loadout.App.Controls;

/// <summary>The rows selected in a list, set and heard by its page: SelectedItems can't be bound.</summary>
internal static class ListSelection
{
    /// <summary>Selects these rows and no others, as those of several games just changed or read again.</summary>
    public static void Select<T>(ListView list, IReadOnlyList<T> rows)
    {
        list.SelectedItems.Clear();
        foreach (var row in rows)
        {
            list.SelectedItems.Add(row);
        }
    }

    /// <summary>
    /// A drive's list just made with its page, which has back from the binding the one game selected last: the several selected before are selected
    /// again, or else the page hears of that one. From here on, until the list goes, the page hears what is selected in it, for Remove and Give memory
    /// cards, and selects in it.
    /// </summary>
    public static void Shown(ListView list, DriveGamesViewModel drive)
    {
        Action<IReadOnlyList<DriveGame>> select = games => Select(list, games);
        drive.SelectInList = select;
        list.SelectionChanged += Tell;
        list.Unloaded += Gone;
        if (!drive.SelectSeveralAgain())
        {
            Tell(list, null);
        }

        // WPF takes from a list whose page goes what its template gave it, before it is unloaded: the games, or the row selected first, which of the two
        // depends on what the process used first. That nothing is selected in it then is nobody's click.
        void Tell(object sender, SelectionChangedEventArgs? e)
        {
            if (list.ItemsSource is not null && BindingOperations.GetBindingExpression(list, Selector.SelectedItemProperty) is not null)
            {
                drive.SetSelection([.. list.SelectedItems.OfType<DriveGame>()]);
            }
        }

        // The page is made again before the old one goes: that one's own stays.
        void Gone(object sender, RoutedEventArgs e)
        {
            list.Unloaded -= Gone;
            list.SelectionChanged -= Tell;
            if (drive.SelectInList == select)
            {
                drive.SelectInList = null;
            }
        }
    }
}
