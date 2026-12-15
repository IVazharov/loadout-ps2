using System.Collections.ObjectModel;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// The save list's rows, kept in the session's sort (Name, A to Z, at first): a header's click sorts them inside each group,
/// the locked group staying last (<see cref="SaveList.Sorted"/>), and the sort stays while another card is shown. A row
/// already shown stays the same object, moved to its place.
/// </summary>
public sealed class SaveRows : ObservableCollection<SaveItem>, ISortsByColumn
{
    private SaveSortKey _key = SaveSortKey.Name;

    /// <summary>The property of <see cref="SaveItem"/> the rows are sorted by, as a column's sort path names it.</summary>
    public string SortPath => _key switch
    {
        SaveSortKey.Size => nameof(SaveItem.Kb),
        SaveSortKey.Saved => nameof(SaveItem.Saved),
        SaveSortKey.Folder => nameof(SaveItem.FolderName),
        _ => nameof(SaveItem.Name),
    };

    public bool SortDescending { get; private set; }

    /// <summary>Sorts by the column of <paramref name="path"/> (Name, Kb, Saved or FolderName), kept for the session.</summary>
    public void SortBy(string path, bool descending)
    {
        _key = path switch
        {
            nameof(SaveItem.Kb) => SaveSortKey.Size,
            nameof(SaveItem.Saved) => SaveSortKey.Saved,
            nameof(SaveItem.FolderName) => SaveSortKey.Folder,
            _ => SaveSortKey.Name,
        };
        SortDescending = descending;
        Show([.. this]);
    }

    /// <summary>Rows in the list's order, the session's sort: those selected, as the toolbar's actions take them.</summary>
    internal List<SaveListRow> InOrder(IEnumerable<SaveListRow> rows) => [.. SaveList.Sorted(rows, _key, SortDescending)];

    /// <summary>Shows <paramref name="items"/>, in the sort; an item is listed once, whatever it is given as.</summary>
    internal void Show(IReadOnlyList<SaveItem> items)
    {
        var shown = items.DistinctBy(item => item.Key, StringComparer.Ordinal).ToList();
        var byKey = shown.ToDictionary(item => item.Key, StringComparer.Ordinal);
        CardsTabViewModel.SyncList(this, [.. SaveList.Sorted(shown.Select(item => item.Row), _key, SortDescending).Select(row => byKey[row.Key])]);
    }
}
