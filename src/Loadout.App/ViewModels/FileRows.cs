using System.Collections.ObjectModel;
using Loadout.Files;

namespace Loadout.App;

/// <summary>
/// The rows of a folder as Core sorted them (<see cref="FolderPane.Rows"/>); a header's click asks the tab to sort them, so the list never
/// moves a row itself.
/// </summary>
public sealed class FileRows(IReadOnlyList<FolderRow> rows, FolderSort sort, Action<FileColumn> sortBy) : ReadOnlyCollection<FolderRow>([.. rows]), ISortsByColumn
{
    /// <summary>No rows, of no folder.</summary>
    public static FileRows None { get; } = new([], FolderSort.First, _ => { });

    /// <summary>The sort they have.</summary>
    internal FolderSort Sort => sort;

    /// <summary>The property of <see cref="FolderRow"/> a column's cells show, by which the list names the column.</summary>
    public string SortPath => sort.By switch
    {
        FileColumn.Size => nameof(FolderRow.Size),
        FileColumn.Changed => nameof(FolderRow.Changed),
        _ => nameof(FolderRow.Shown),
    };

    public bool SortDescending => sort.Descending;

    /// <summary>Asks for the column's sort. Which way round is Core's to say (<see cref="FolderSort.Choose"/>), as the header does it too.</summary>
    public void SortBy(string path, bool descending) => sortBy(path switch
    {
        nameof(FolderRow.Size) => FileColumn.Size,
        nameof(FolderRow.Changed) => FileColumn.Changed,
        _ => FileColumn.Name,
    });
}
