namespace Loadout.Cards;

/// <summary>
/// The save list of the card shown as a job of the Memory cards tab began, for the row the keyboard goes to after it (Core's
/// <see cref="KeyboardAfterJob"/> gives the list, this its row): the card's key, its rows' keys in the list's
/// order, the rows selected, and whether the job deletes them (Delete…, Delete backups…).
/// </summary>
public sealed record SavesBeforeJob(string? Card, IReadOnlyList<string> Order, IReadOnlyList<string> Selected, bool Deletes)
{
    /// <summary>Nothing known of the list before: a job that began with no card shown.</summary>
    public static SavesBeforeJob None { get; } = new(null, [], [], false);

    /// <summary>
    /// The row, by its key, the keyboard goes to and that is selected with it, of the rows the card with key <paramref name="card"/>
    /// lists now (<paramref name="now"/>, in the list's order, <paramref name="selected"/> selected); null where it lists none, the
    /// card's row then. After a delete, once the saves it deleted are gone from the list, the one after the last of them, else the
    /// one before; else a row selected now, the first in the list's order, which keeps the selection as it is; else the first of
    /// those selected as the job began, as the card's list made again after its read has lost them; else the first row.
    /// </summary>
    public string? RowNow(string? card, IReadOnlyList<string> now, IReadOnlyList<string> selected)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(selected);
        if (now.Count == 0)
        {
            return null;
        }

        var listed = now.ToHashSet(StringComparer.Ordinal);
        var same = Card is not null && string.Equals(card, Card, StringComparison.Ordinal);
        if (same && Deletes)
        {
            var last = -1;
            for (var at = 0; at < Order.Count; at++)
            {
                if (!listed.Contains(Order[at]) && Selected.Contains(Order[at], StringComparer.Ordinal))
                {
                    last = at;
                }
            }

            if (last >= 0)
            {
                return Order.Skip(last + 1).FirstOrDefault(listed.Contains) ?? Order.Take(last).LastOrDefault(listed.Contains) ?? now[0];
            }
        }

        var chosen = selected.ToHashSet(StringComparer.Ordinal);
        if (!same || chosen.Count > 0)
        {
            return now.FirstOrDefault(chosen.Contains) ?? now[0];
        }

        var before = Selected.ToHashSet(StringComparer.Ordinal);
        return now.FirstOrDefault(before.Contains) ?? now[0];
    }
}
