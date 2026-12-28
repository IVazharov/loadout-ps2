namespace Loadout.Files;

/// <summary>A column of the file list.</summary>
public enum FileColumn
{
    Name,
    Size,
    Changed,
}

/// <summary>
/// What the file list is sorted by, folders first whatever it is. One for all folders, kept for the session as the Memory cards tab's
/// is, not beyond it.
/// </summary>
public sealed record FolderSort(FileColumn By, bool Descending)
{
    /// <summary>The session's first: by name, A to Z.</summary>
    public static FolderSort First { get; } = new(FileColumn.Name, false);

    /// <summary>
    /// The sort a place's folders show. The USB stick tells no dates, so by Changed they are by name there, and the next place that has
    /// some is by Changed again.
    /// </summary>
    public FolderSort In(Place place) => By == FileColumn.Changed && place == Place.Stick ? First : this;

    /// <summary>
    /// The sort after a header or a Sort by item was chosen in a folder of <paramref name="place"/> (null where none is shown): the column
    /// from its first to its last, and the other way round when it is the one the folder is sorted by already.
    /// </summary>
    public FolderSort Choose(FileColumn column, Place? place)
    {
        var now = place is null ? this : In(place);
        return column == FileColumn.Changed && place == Place.Stick ? this : new FolderSort(column, column == now.By && !now.Descending);
    }

    /// <summary>The Sort by items of the empty area's menu, the one the folder is sorted by checked, with its order.</summary>
    internal IEnumerable<FileCommandState> Menu(Place place)
    {
        var now = In(place);
        FileCommandState[] all =
        [
            Item(FileCommand.SortByName, FileColumn.Name, "Sort by _name") with { StartsGroup = true }, Item(FileCommand.SortBySize, FileColumn.Size, "Sort by _size"),
            Item(FileCommand.SortByChanged, FileColumn.Changed, "Sort by _changed"),
        ];
        return place == Place.Stick ? all[..2] : all;

        FileCommandState Item(FileCommand command, FileColumn column, string label) => now.By != column ? new(command, label, null, true, null)
            : new(command, label + " · " + FilesTexts.Capital(FilesTexts.Order(now)), FilesTexts.OtherOrder(now with { Descending = !now.Descending }), true, null) { Checked = true };
    }
}
