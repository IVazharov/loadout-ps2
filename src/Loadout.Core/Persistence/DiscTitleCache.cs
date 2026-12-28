using Loadout.Bay;
using Loadout.Core;
using Microsoft.Data.Sqlite;

namespace Loadout.Persistence;

/// <summary>
/// Parsed game titles cached by canonical disc ID. The CFG body is not stored. Beside them, the titles games had when they were
/// removed (<see cref="KeepOfRemoved"/>).
/// </summary>
public sealed record DiscTitleEntry(string CanonicalDiscId, string? Title, bool Found);

public sealed class DiscTitleCache
{
    private readonly string _connectionString;

    public DiscTitleCache(string databasePath)
    {
        _connectionString = SqliteFile.Prepare(
            databasePath,
            """
            CREATE TABLE IF NOT EXISTS disc_titles (
                canonical_disc_id TEXT NOT NULL PRIMARY KEY,
                title TEXT NOT NULL,
                found INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS removed_titles (
                canonical_disc_id TEXT NOT NULL PRIMARY KEY,
                title TEXT NOT NULL
            );
            """);
    }

    public DiscTitleEntry? TryGet(string canonicalDiscId)
    {
        if (string.IsNullOrWhiteSpace(canonicalDiscId))
        {
            return null;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT title, found
            FROM disc_titles
            WHERE canonical_disc_id = $disc;
            """;
        command.Parameters.AddWithValue("$disc", canonicalDiscId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var found = reader.GetInt32(1) != 0;
        var title = reader.GetString(0);
        return new DiscTitleEntry(canonicalDiscId, found ? title : null, found);
    }

    public void Store(DiscTitleEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.CanonicalDiscId))
        {
            throw new ArgumentException("A disc ID is required.", nameof(entry));
        }

        SqliteFile.Upsert(
            _connectionString,
            """
            UPDATE disc_titles SET title = $title, found = $found
            WHERE canonical_disc_id = $disc;
            """,
            """
            INSERT INTO disc_titles (canonical_disc_id, title, found)
            VALUES ($disc, $title, $found);
            """,
            parameters =>
            {
                parameters.AddWithValue("$disc", entry.CanonicalDiscId);
                parameters.AddWithValue("$title", entry.Found ? entry.Title ?? string.Empty : string.Empty);
                parameters.AddWithValue("$found", entry.Found ? 1 : 0);
            });
    }

    /// <summary>
    /// The title Loadout knows for a disc ID, without asking anyone: the one its game had when it was removed
    /// (<see cref="KeepOfRemoved"/>), as its card was named by it, else the one a look-up found; null for none.
    /// </summary>
    public string? KnownTitle(string canonicalDiscId)
    {
        if (string.IsNullOrWhiteSpace(canonicalDiscId))
        {
            return null;
        }

        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT title, 0 AS place FROM removed_titles WHERE canonical_disc_id = $disc
            UNION ALL
            SELECT title, 1 FROM disc_titles WHERE canonical_disc_id = $disc AND found <> 0 AND title <> ''
            ORDER BY place LIMIT 1;
            """;
        command.Parameters.AddWithValue("$disc", canonicalDiscId);
        return command.ExecuteScalar() as string;
    }

    /// <summary>
    /// Keeps the titles of games that are removed, by their disc IDs, so that the memory cards and saves they leave keep their names.
    /// Apart from the look-ups, which go on as if they weren't there: this is no answer of the title database. A game
    /// with no title of its own (an unreadable header, or the ID alone) leaves what is known.
    /// </summary>
    public void KeepOfRemoved(IEnumerable<(string DiscId, string Title)> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        foreach (var (disc, title) in games)
        {
            if (!DiscId.TryParse(disc, out var id) || string.IsNullOrWhiteSpace(title) || title == BayGame.UnreadableTitle || DiscId.TryParse(title, out _))
            {
                continue;
            }

            SqliteFile.Upsert(
                _connectionString,
                "UPDATE removed_titles SET title = $title WHERE canonical_disc_id = $disc;",
                "INSERT INTO removed_titles (canonical_disc_id, title) VALUES ($disc, $title);",
                parameters =>
                {
                    parameters.AddWithValue("$disc", id.Canonical);
                    parameters.AddWithValue("$title", title);
                });
        }
    }

    private SqliteConnection Open() => SqliteFile.Open(_connectionString);
}
