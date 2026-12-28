using System.Runtime.CompilerServices;

namespace Loadout.Cards;

/// <summary>A save noted as incomplete: its note's key (its contents' hash, or its folder as listed), its folder, and the title it had (null for none kept).</summary>
public sealed record IncompleteNote(string Key, string Folder, string? Title);

/// <summary>
/// The saves Loadout knows may be incomplete, as a change to them didn't finish (<see cref="SaveBackups.MarkIncomplete(SaveContent, string)"/>),
/// by which a card's read shows them so, under the name the questions about them use. A save is told by what it holds,
/// or, on a memory card in the PS2, which only lists it, by its folder as listed: a game's save over it since is never taken for it.
/// </summary>
public sealed class IncompleteSaves
{
    // Each read as it was marked last, with what was marked, so it stays the same object while that is the same.
    private static readonly ConditionalWeakTable<CardRead, Marked> Kept = [];

    private readonly Dictionary<string, IncompleteNote> _notes;

    internal IncompleteSaves(IReadOnlyList<IncompleteNote> notes) => _notes = notes.ToDictionary(note => note.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>None.</summary>
    public static IncompleteSaves None { get; } = new([]);

    /// <summary>
    /// The read with those of its saves marked (<see cref="SaveRow.Incomplete"/>, <see cref="SaveRow.NotedTitle"/>), and those whose change
    /// waits with its record (<paramref name="waiting"/>); the read itself with none to mark, and the same object for the same ones.
    /// </summary>
    public CardRead Mark(CardRead read, IReadOnlyList<(string Folder, string Title)>? waiting = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (_notes.Count == 0 && waiting is not { Count: > 0 })
        {
            return read;
        }

        var titles = new Dictionary<int, string?>();
        for (var at = 0; at < read.Saves.Count; at++)
        {
            // The second save of one folder name is never the one a note or a record is of: Loadout reads the first alone.
            var row = read.Saves[at];
            if (row.SharesName)
            {
                continue;
            }

            if (NoteOf(row) is { } note)
            {
                titles[at] = note.Title;
            }

            if (titles.GetValueOrDefault(at) is null && waiting?.FirstOrDefault(change => change.Folder == row.Folder) is { Folder: not null } change)
            {
                titles[at] = string.IsNullOrWhiteSpace(change.Title) ? null : change.Title;
            }
        }

        if (titles.Count == 0)
        {
            return read;
        }

        var what = string.Join('\n', titles.Select(title => title.Key + "\t" + title.Value));
        if (Kept.TryGetValue(read, out var kept) && kept.What == what)
        {
            return kept.Read;
        }

        var marked = new Marked(
            what,
            read with { Saves = [.. read.Saves.Select((row, at) => titles.TryGetValue(at, out var title) ? row with { Incomplete = true, NotedTitle = title } : row)] });
        Kept.AddOrUpdate(read, marked);
        return marked.Read;
    }

    // What a save holds where that is read, else its folder as listed. A folder with nothing in it holds what any other such does, so its
    // own name must be the note's.
    private IncompleteNote? NoteOf(SaveRow row) =>
        (row.ContentHash ?? row.ListedKey) is { } key && _notes.GetValueOrDefault(key) is { } note && (key != SaveContent.EmptyHash || note.Folder == row.Folder) ? note : null;

    private sealed record Marked(string What, CardRead Read);
}
