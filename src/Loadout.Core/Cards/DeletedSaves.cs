using System.Runtime.CompilerServices;

namespace Loadout.Cards;

/// <summary>
/// The saves the Memory cards tab's jobs deleted, for the lists made of a read from before that. A card is read again only after the job, 0.8 s later on
/// a stick and longer on a slow one, and until then its list still had the save: Delete… asked about it again, and ended in red with "There is no such
/// folder on the card", though it was deleted. Another read of the card lists what is there.
/// </summary>
public sealed class DeletedSaves
{
    // By the read, which is of one card: its saves' folders, or the rows' keys on Backups on this PC. They go with it.
    private readonly ConditionalWeakTable<object, HashSet<string>> _gone = [];

    /// <summary>Those saves of the card <paramref name="read"/> is of were deleted; nothing where it wasn't read.</summary>
    public void Took(object? read, IEnumerable<string> saves)
    {
        ArgumentNullException.ThrowIfNull(saves);
        if (read is not null)
        {
            _gone.GetValue(read, static _ => new(StringComparer.Ordinal)).UnionWith(saves);
        }
    }

    /// <summary>Those saves were put on the card <paramref name="read"/> is of, as by Put it back: it lists them again.</summary>
    public void PutOn(object? read, IEnumerable<string> saves)
    {
        ArgumentNullException.ThrowIfNull(saves);
        if (read is not null && _gone.TryGetValue(read, out var gone))
        {
            gone.ExceptWith(saves);
        }
    }

    /// <summary>The rows <paramref name="read"/> gives, without the saves deleted since.</summary>
    public IReadOnlyList<SaveListRow> Left(object read, IReadOnlyList<SaveListRow> rows)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(rows);
        return _gone.TryGetValue(read, out var gone) && gone.Count > 0 ? [.. rows.Where(row => !gone.Contains(row.Backup is null ? row.Folder : row.Key))] : rows;
    }
}
