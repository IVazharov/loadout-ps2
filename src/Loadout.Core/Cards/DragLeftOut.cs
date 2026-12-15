namespace Loadout.Cards;

/// <summary>
/// The saves selected that a drag out of the list left out (fix round 9b), for the news as it ends
/// (<see cref="CardTexts.LeftOutOfDrag"/>): worked out from the rows and the files <see cref="SaveDrag.WriteAsync"/> made, each
/// under the name <see cref="SaveExport.StemOf"/> gives its save.
/// </summary>
public static class DragLeftOut
{
    /// <summary>
    /// The titles of the rows <paramref name="selected"/> that gave none of <paramref name="files"/>, in their order, each with
    /// whether the save is known to be incomplete (its backup says so, or <paramref name="isIncomplete"/> of what it holds,
    /// <see cref="SaveBackups.IsIncomplete(string)"/>); any other didn't read whole. Only the rows <paramref name="taken"/>
    /// (<see cref="SaveDrag.Rows"/>) can have given one, so a file is never taken for another backup's of the same save.
    /// <paramref name="zone"/> is the one the files are named in.
    /// </summary>
    public static IReadOnlyList<(string Title, bool Incomplete)> Of(
        IReadOnlyList<SaveListRow> selected, IReadOnlyList<SaveListRow> taken, IReadOnlyList<string> files, Func<string, bool> isIncomplete, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(taken);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(isIncomplete);
        var names = files.Select(file => Path.GetFileNameWithoutExtension(file)).ToList();

        // Each row's file by its whole name first; then, for a save that was saved again since it was listed, by its folder's.
        var without = taken.Where(row => !Take(SaveExport.StemOf(row.Folder, row.Saved, zone), " (")).ToList();
        without = [.. without.Where(row => !Take(SaveExport.StemOf(row.Folder, null, zone), " (", " · "))];
        return [.. selected.Where(row => without.Contains(row) || !taken.Contains(row)).Select(row => (row.Name, row.Backup is { } save ? save.Newest.Incomplete : row.Row?.ContentHash is { } hash && isIncomplete(hash)))];

        // A file of that name, or with more after it (" (2)", the time), each one row's alone.
        bool Take(string stem, params string[] more)
        {
            var at = names.FindIndex(name => name.Equals(stem, StringComparison.OrdinalIgnoreCase)
                || more.Any(each => name.StartsWith(stem + each, StringComparison.OrdinalIgnoreCase)));
            if (at >= 0)
            {
                names.RemoveAt(at);
            }

            return at >= 0;
        }
    }
}
