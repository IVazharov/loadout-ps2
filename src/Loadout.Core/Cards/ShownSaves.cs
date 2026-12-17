namespace Loadout.Cards;

/// <summary>
/// The save list of the card shown, as the Memory cards tab lists it (fix round 7b's group C): the card's rows, those the
/// filter box lets show, and the rows selected. A row the list doesn't show is never selected: one the filter hides, or that
/// is no longer on the card, leaves the selection at once, and doesn't come back to it; so what reaches Back up, Copy to…,
/// Restore…, Delete…, Export… and Delete backups… (<see cref="Selected"/>) is always among the rows shown. The filter stays
/// while the same card is read again and goes when another card is picked.
/// </summary>
public sealed class ShownSaves
{
    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);

    // The folders of the saves a job put on the card shown, which the filter it ran under may not hide; none once the user types
    // another filter or picks another card.
    private readonly HashSet<string> _written = new(StringComparer.Ordinal);

    // The card shown, by its key; and whether its list showed the filter box before the read of it under way.
    private string? _card;
    private bool _offered;

    // Whether the filter hid every row the last time the card had rows.
    private bool _noneMatched;

    /// <summary>What the filter box holds, as typed; empty for none.</summary>
    public string Filter { get; private set; } = string.Empty;

    /// <summary>Every row of the card, whatever the filter hides.</summary>
    public IReadOnlyList<SaveListRow> All { get; private set; } = [];

    /// <summary>The rows the list shows (<see cref="SaveList.Matches"/>), in the order given.</summary>
    public IReadOnlyList<SaveListRow> Shown { get; private set; } = [];

    /// <summary>The rows selected, as they are now, always among those shown.</summary>
    public IReadOnlyList<SaveListRow> Selected => [.. Shown.Where(row => _selected.Contains(row.Key))];

    /// <summary>What Ctrl+A selects: every row shown but the locked ones.</summary>
    public IReadOnlyList<SaveListRow> Selectable => [.. Shown.Where(row => !row.IsLocked)];

    /// <summary>
    /// True while the filter box shows: the card's list holds saves, or did until the card began to be read again, so the box
    /// stays, with the keyboard in it, while its rows are gone for a moment; or it still holds a filter.
    /// </summary>
    public bool OffersFilter => All.Count > 0 || Filter.Length > 0 || _offered;

    /// <summary>True when the card holds saves and the filter hides them all.</summary>
    public bool NothingMatches => All.Count > 0 && Shown.Count == 0;

    /// <summary>
    /// True when the last change hid the last row the list showed: it went from some saves to none, which a screen reader is
    /// told once, not again at each letter typed (Tester I's I5); a read of the card under way, with no rows for a moment,
    /// changes nothing.
    /// </summary>
    public bool JustEmptied { get; private set; }

    /// <summary>
    /// The rows of the card with key <paramref name="card"/> (null for none) as read now. Another card than the one shown starts
    /// with no filter and nothing selected; the same card keeps both, but for the rows gone or hidden now, and its filter box
    /// while it is <paramref name="reading"/>, its rows not known yet.
    /// </summary>
    public void Show(string? card, IReadOnlyList<SaveListRow> rows, bool reading = false)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (!string.Equals(card, _card, StringComparison.Ordinal))
        {
            _card = card;
            _selected.Clear();
            _written.Clear();
            Filter = string.Empty;
            _offered = false;
        }
        else
        {
            _offered = reading && OffersFilter;
        }

        All = rows;
        Refresh();
    }

    /// <summary>The filter box's text, as typed: the rows it hides leave the selection at once.</summary>
    public void FilterBy(string filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        Filter = filter;
        _written.Clear();
        Refresh();
    }

    /// <summary>The rows selected in the list, by their keys (<see cref="SaveListRow.Key"/>); one that isn't shown isn't selected.</summary>
    public void Select(IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        _selected.Clear();
        _selected.UnionWith(keys);
        _selected.IntersectWith(Shown.Select(row => row.Key));
    }

    /// <summary>
    /// A job added, copied or restored the saves of <paramref name="folders"/> on the card with key <paramref name="card"/>: when
    /// it is the card shown, a filter that would hide one of them goes, now or as the card is read again with them, so the
    /// result is seen; a filter typed since stays.
    /// </summary>
    public void Written(string? card, IEnumerable<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        if (card is null || !string.Equals(card, _card, StringComparison.Ordinal))
        {
            return;
        }

        _written.UnionWith(folders);
        Refresh();
    }

    /// <summary>The folders of the saves <paramref name="choice"/> writes on its card, for <see cref="Written"/>: those added, copied or restored; none for any other.</summary>
    public static IReadOnlyList<string> WrittenBy(CardChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        return choice switch
        {
            AddChoice add => [.. add.Saves.Select(save => save.Folder)],
            CopyChoice copy => [.. copy.Saves.Select(save => save.Folder)],
            RestoreChoice restore => [restore.Backup.Folder],
            PutBackChoice putBack => [.. putBack.Backups.Select(backup => backup.Folder)],
            _ => [],
        };
    }

    // The rows shown worked out again, the filter gone first when it would hide a save a job wrote, and what isn't shown
    // dropped from the selection.
    private void Refresh()
    {
        if (All.Any(row => _written.Contains(row.Folder) && !SaveList.Matches(row, Filter)))
        {
            Filter = string.Empty;
            _written.Clear();
        }

        Shown = [.. All.Where(row => SaveList.Matches(row, Filter))];
        _selected.IntersectWith(Shown.Select(row => row.Key));
        var none = NothingMatches;
        JustEmptied = none && !_noneMatched;
        if (All.Count > 0 || Filter.Length == 0)
        {
            _noneMatched = none;
        }
    }
}
