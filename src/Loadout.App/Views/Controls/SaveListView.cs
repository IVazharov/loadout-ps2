using System.Windows.Controls;

namespace Loadout.App.Controls;

/// <summary>
/// The save list's <see cref="ListView"/>, with what its panel does to the selection itself: a click on one of several selected
/// rows, which the list never sees (<see cref="Loadout.Cards.RowPress{T}"/>), and the rows a drag takes.
/// </summary>
public sealed class SaveListView : ListView
{
    /// <summary>
    /// Selects <paramref name="row"/> alone, as the list's own click does: it is the row Shift+click and Shift+Down go on from
    /// as well (the list's anchor, which setting the selection leaves where the last click of its own put it). Nothing is selected for
    /// a row no longer in the list.
    /// </summary>
    public void SelectOnly(object row)
    {
        ArgumentNullException.ThrowIfNull(row);
        SelectedItem = null;
        if (!Items.Contains(row))
        {
            AnchorItem = null;
            return;
        }

        SelectedItem = row;

        // The list refuses an anchor that isn't drawn (scrolled away meanwhile); without one it goes on from the selected row.
        AnchorItem = ItemContainerGenerator.ContainerFromItem(row) is null ? null : row;
    }

    /// <summary>
    /// Selects <paramref name="rows"/>, all of them in the list, and no other: one as <see cref="SelectOnly"/> does; of several,
    /// the row Shift goes on from stays the one the press made it. Nothing changes where they are what is selected.
    /// </summary>
    public void SelectJust(IReadOnlyCollection<object> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var now = SelectedItems.Cast<object>().ToList();
        var others = now.Where(row => !rows.Contains(row)).ToList();
        var missing = rows.Where(row => !now.Contains(row)).ToList();
        if (others.Count == 0 && missing.Count == 0)
        {
            return;
        }

        if (rows.Count == 1)
        {
            SelectOnly(rows.First());
            return;
        }

        others.ForEach(SelectedItems.Remove);
        missing.ForEach(row => SelectedItems.Add(row));
    }
}
