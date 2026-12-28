using Microsoft.Data.Sqlite;

namespace Loadout.Persistence;

/// <summary>
/// The record of a copy on this PC of a file on the PS2, kept before a save or a restore replaced it
/// (<see cref="Setup.SetupCopies"/>). <paramref name="SaveId"/> is the name of the save's folder, which every file that
/// save replaced shares; <paramref name="File"/> is the copy's full path; <paramref name="Size"/> and
/// <paramref name="Sha256"/> (lower-case hex) are those of the bytes copied, so a copy changed or deleted since is known.
/// </summary>
public sealed record SetupCopy(string SaveId, string Ps2Path, DateTimeOffset Saved, long Size, string Sha256, string File)
{
    /// <summary>
    /// The PS2 the file was on, by its console key (<see cref="Bay.BayConsoleInfo.ConsoleKey"/>, the console ID's hash);
    /// null when its Loadout Bay gave none, and for a copy kept before Loadout kept it.
    /// </summary>
    public string? ConsoleKey { get; init; }
}

/// <summary>
/// A note of a write under way: the file on the PS2 at <paramref name="Host"/>, and the size and SHA-256 of what is about
/// to be written to it. It stays until the file is read back as written, so the next Connect to that address finds a
/// save cut short.
/// </summary>
public sealed record PendingWrite(string Host, string Ps2Path, long Size, string Sha256, DateTimeOffset Started)
{
    /// <summary>
    /// The PS2 written to, by its console key (<see cref="Bay.BayConsoleInfo.ConsoleKey"/>); null when its Loadout Bay
    /// gave none, and for a note made before Loadout kept it.
    /// </summary>
    public string? ConsoleKey { get; init; }
}

/// <summary>
/// The records of the copies on this PC of the PS2's settings files, and the notes of the writes under way. Copies are
/// listed by their PS2 path alone, so two PS2s share one list, and each keeps its PS2's console key; a note belongs to the
/// address it was written through and keeps its PS2's key too: a Connect finds the notes of its address, and those of its PS2
/// at an address it had before. Paths and addresses match in any case. Times are kept to the tick and come back in this PC's time.
/// </summary>
public sealed class SetupCopyStore
{
    private readonly string _connectionString;

    /// <summary>
    /// Why nothing may be kept in a folder now, as its drive "is being prepared for the PS2"; null when it may. Asked before each copy, by
    /// whichever page's save makes it: without its copy no file on the PS2 is replaced.
    /// </summary>
    public Func<string, string?>? FolderHeld { get; set; }

    public SetupCopyStore(string databasePath)
    {
        _connectionString = SqliteFile.Prepare(
            databasePath,
            """
            CREATE TABLE IF NOT EXISTS setup_copies (
                save_id TEXT NOT NULL,
                ps2_path TEXT NOT NULL COLLATE NOCASE,
                saved INTEGER NOT NULL,
                size INTEGER NOT NULL,
                sha256 TEXT NOT NULL,
                file TEXT NOT NULL,
                PRIMARY KEY (save_id, ps2_path)
            );
            CREATE TABLE IF NOT EXISTS setup_pending (
                host TEXT NOT NULL COLLATE NOCASE,
                ps2_path TEXT NOT NULL COLLATE NOCASE,
                size INTEGER NOT NULL,
                sha256 TEXT NOT NULL,
                started INTEGER NOT NULL,
                PRIMARY KEY (host, ps2_path)
            );
            """);

        // Added in 0.12.0: the PS2's console key, so a cut-short Restore offers only that PS2's copies. Copies and notes
        // kept before have none.
        using var connection = SqliteFile.Open(_connectionString);
        SqliteFile.AddColumnIfMissing(connection, "setup_copies", "console_key", "TEXT NULL");
        SqliteFile.AddColumnIfMissing(connection, "setup_pending", "console_key", "TEXT NULL");
    }

    /// <summary>Records a copy, in place of the record of the same save and PS2 path if there is one.</summary>
    public void Add(SetupCopy copy)
    {
        ArgumentNullException.ThrowIfNull(copy);
        ArgumentException.ThrowIfNullOrEmpty(copy.SaveId);
        ArgumentException.ThrowIfNullOrEmpty(copy.Ps2Path);
        SqliteFile.Upsert(
            _connectionString,
            "UPDATE setup_copies SET saved = $saved, size = $size, sha256 = $sha256, file = $file, console_key = $console WHERE save_id = $save AND ps2_path = $path;",
            "INSERT INTO setup_copies (save_id, ps2_path, saved, size, sha256, file, console_key) VALUES ($save, $path, $saved, $size, $sha256, $file, $console);",
            parameters =>
            {
                parameters.AddWithValue("$save", copy.SaveId);
                parameters.AddWithValue("$path", copy.Ps2Path);
                parameters.AddWithValue("$saved", copy.Saved.UtcTicks);
                parameters.AddWithValue("$size", copy.Size);
                parameters.AddWithValue("$sha256", copy.Sha256);
                parameters.AddWithValue("$file", copy.File);
                parameters.AddWithValue("$console", (object?)copy.ConsoleKey ?? DBNull.Value);
            });
    }

    /// <summary>The copies of one file on the PS2, newest first; of two with the same time, the one recorded later first.</summary>
    public IReadOnlyList<SetupCopy> For(string ps2Path)
    {
        ArgumentException.ThrowIfNullOrEmpty(ps2Path);
        return Copies("WHERE ps2_path = $key ORDER BY saved DESC, rowid DESC", ps2Path);
    }

    /// <summary>The copies one save kept, in the order they were kept.</summary>
    public IReadOnlyList<SetupCopy> OfSave(string saveId)
    {
        ArgumentException.ThrowIfNullOrEmpty(saveId);
        return Copies("WHERE save_id = $key ORDER BY rowid", saveId);
    }

    /// <summary>
    /// Notes a write about to start, in place of an older note for the same address and file; one of another PS2, which had the
    /// address before, is kept under its key alone, where <see cref="Pending"/> still finds it for that PS2.
    /// </summary>
    public void Note(PendingWrite write)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentException.ThrowIfNullOrEmpty(write.Host);
        ArgumentException.ThrowIfNullOrEmpty(write.Ps2Path);
        using (var connection = SqliteFile.Open(_connectionString))
        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "UPDATE OR REPLACE setup_pending SET host = 'key:' || console_key "
                + "WHERE host = $host AND ps2_path = $path AND console_key IS NOT NULL AND ($console IS NULL OR console_key <> $console);";
            command.Parameters.AddWithValue("$host", write.Host);
            command.Parameters.AddWithValue("$path", write.Ps2Path);
            command.Parameters.AddWithValue("$console", (object?)write.ConsoleKey ?? DBNull.Value);
            command.ExecuteNonQuery();
        }

        SqliteFile.Upsert(
            _connectionString,
            "UPDATE setup_pending SET size = $size, sha256 = $sha256, started = $started, console_key = $console WHERE host = $host AND ps2_path = $path;",
            "INSERT INTO setup_pending (host, ps2_path, size, sha256, started, console_key) VALUES ($host, $path, $size, $sha256, $started, $console);",
            parameters =>
            {
                parameters.AddWithValue("$host", write.Host);
                parameters.AddWithValue("$path", write.Ps2Path);
                parameters.AddWithValue("$size", write.Size);
                parameters.AddWithValue("$sha256", write.Sha256);
                parameters.AddWithValue("$started", write.Started.UtcTicks);
                parameters.AddWithValue("$console", (object?)write.ConsoleKey ?? DBNull.Value);
            });
    }

    /// <summary>
    /// Clears the note of a write to one file through one address; the same file's note through another stays, but with
    /// <paramref name="consoleKey"/>, once the file is written whole, those of the PS2 with that key go too.
    /// </summary>
    public void Clear(string host, string ps2Path, string? consoleKey = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(host);
        ArgumentException.ThrowIfNullOrEmpty(ps2Path);
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM setup_pending WHERE ps2_path = $path AND (host = $host OR ($console IS NOT NULL AND console_key = $console));";
        command.Parameters.AddWithValue("$host", host);
        command.Parameters.AddWithValue("$console", string.IsNullOrEmpty(consoleKey) ? DBNull.Value : consoleKey);
        command.Parameters.AddWithValue("$path", ps2Path);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// The notes of writes through one address that weren't read back as written, oldest first; with
    /// <paramref name="consoleKey"/>, also those of the PS2 with that key through any other address, as a PS2 may get a new one.
    /// </summary>
    public IReadOnlyList<PendingWrite> Pending(string host, string? consoleKey = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(host);
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT host, ps2_path, size, sha256, started, console_key FROM setup_pending WHERE host = $host OR ($console IS NOT NULL AND console_key = $console) ORDER BY started, rowid;";
        command.Parameters.AddWithValue("$host", host);
        command.Parameters.AddWithValue("$console", string.IsNullOrEmpty(consoleKey) ? DBNull.Value : consoleKey);
        using var reader = command.ExecuteReader();
        var pending = new List<PendingWrite>();
        while (reader.Read())
        {
            pending.Add(new PendingWrite(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetString(3), Time(reader.GetInt64(4)))
            {
                ConsoleKey = Key(reader, 5),
            });
        }

        return pending;
    }

    /// <summary>The note a write through this address to this file would take the place of, of the same PS2 as far as its key tells; null for none.</summary>
    public PendingWrite? NoteOf(string host, string ps2Path, string? consoleKey) =>
        Pending(host).FirstOrDefault(note => string.Equals(note.Ps2Path, ps2Path, StringComparison.OrdinalIgnoreCase) && Setup.SetupCopies.SameConsole(note.ConsoleKey, consoleKey));

    /// <summary>True while a write through any address waits to be looked at.</summary>
    public bool AnyPending()
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM setup_pending;";
        return (long)command.ExecuteScalar()! > 0;
    }

    private List<SetupCopy> Copies(string filter, string key)
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT save_id, ps2_path, saved, size, sha256, file, console_key FROM setup_copies {filter};";
        command.Parameters.AddWithValue("$key", key);
        using var reader = command.ExecuteReader();
        var copies = new List<SetupCopy>();
        while (reader.Read())
        {
            copies.Add(Read(reader));
        }

        return copies;
    }

    private static SetupCopy Read(SqliteDataReader reader) =>
        new(reader.GetString(0), reader.GetString(1), Time(reader.GetInt64(2)), reader.GetInt64(3), reader.GetString(4), reader.GetString(5))
        {
            ConsoleKey = Key(reader, 6),
        };

    // A console key, or none for a row kept before Loadout kept it or from a PS2 that gave none.
    private static string? Key(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    private static DateTimeOffset Time(long utcTicks) => new DateTimeOffset(utcTicks, TimeSpan.Zero).ToLocalTime();
}
