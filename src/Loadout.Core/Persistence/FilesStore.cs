using Loadout.Files;
using Microsoft.Data.Sqlite;

namespace Loadout.Persistence;

/// <summary>
/// The records of the Files tab in the app's SQLite file: each copy on this PC of a file on the PS2, the folders kept with
/// them, and the changes under way. <see cref="PcCopies"/> keeps the files, <see cref="FilesRecords"/> the changes; both turn
/// a <see cref="SqliteException"/> of this store into words. Times are kept to the tick and come back in this PC's time. The
/// console's key is a SHA-256, never its ID. A USB stick's serial number and size (<see cref="PlaceMark"/>) are null for
/// another place, for a stick not known, and in the rows of a dev build from before them.
/// </summary>
public sealed class FilesStore
{
    private readonly string _connectionString;

    public FilesStore(string databasePath)
    {
        DatabasePath = databasePath;
        var connectionString = SqliteFile.Prepare(
            databasePath,
            """
            CREATE TABLE IF NOT EXISTS files_copies (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                kind TEXT NOT NULL,
                place TEXT NOT NULL,
                ps2_path TEXT NOT NULL,
                console_key TEXT NULL COLLATE NOCASE,
                file TEXT NOT NULL COLLATE NOCASE,
                size INTEGER NOT NULL,
                sha256 TEXT NOT NULL,
                modified INTEGER NULL,
                copied INTEGER NOT NULL,
                batch TEXT NOT NULL,
                is_item INTEGER NOT NULL,
                used INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS files_copies_place ON files_copies (place, console_key);
            CREATE INDEX IF NOT EXISTS files_copies_batch ON files_copies (batch);
            CREATE INDEX IF NOT EXISTS files_copies_file ON files_copies (file);
            CREATE TABLE IF NOT EXISTS files_folders (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                kind TEXT NOT NULL,
                ps2_path TEXT NOT NULL,
                console_key TEXT NULL COLLATE NOCASE,
                batch TEXT NOT NULL,
                is_item INTEGER NOT NULL,
                used INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS files_folders_batch ON files_folders (batch);
            CREATE TABLE IF NOT EXISTS files_changes (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                console_key TEXT NULL COLLATE NOCASE,
                change TEXT NOT NULL,
                ps2_path TEXT NOT NULL,
                new_path TEXT NULL,
                old_size INTEGER NULL,
                old_sha256 TEXT NULL,
                new_size INTEGER NULL,
                new_sha256 TEXT NULL,
                files INTEGER NULL,
                batch TEXT NULL,
                started INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS files_parts (
                console_key TEXT NOT NULL COLLATE NOCASE,
                ps2_path TEXT NOT NULL,
                sha256 TEXT NOT NULL COLLATE NOCASE,
                PRIMARY KEY (console_key, ps2_path, sha256)
            );
            CREATE TABLE IF NOT EXISTS files_wholes (
                console_key TEXT NOT NULL COLLATE NOCASE,
                ps2_path TEXT NOT NULL,
                sha256 TEXT NOT NULL COLLATE NOCASE,
                PRIMARY KEY (console_key, ps2_path, sha256)
            );
            CREATE TABLE IF NOT EXISTS files_left (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                console_key TEXT NOT NULL COLLATE NOCASE,
                ps2_path TEXT NOT NULL COLLATE NOCASE,
                size INTEGER NOT NULL,
                stick_serial INTEGER NULL,
                stick_total INTEGER NULL
            );
            """);

        // Another program's lock is waited for so many seconds, not the 30 of Microsoft.Data.Sqlite: Loadout Bay closes a
        // connection that is silent for 30.
        _connectionString = new SqliteConnectionStringBuilder(connectionString) { DefaultTimeout = 2 }.ConnectionString;
        using var connection = Connect();
        foreach (var table in new[] { "files_copies", "files_folders", "files_changes" })
        {
            SqliteFile.AddColumnIfMissing(connection, table, "stick_serial", "INTEGER NULL");
            SqliteFile.AddColumnIfMissing(connection, table, "stick_total", "INTEGER NULL");
        }

        SqliteFile.AddColumnIfMissing(connection, "files_changes", "found", "INTEGER NULL");
        SqliteFile.AddColumnIfMissing(connection, "files_parts", "proven", "INTEGER NOT NULL DEFAULT 0");
    }

    /// <summary>The SQLite file, which a failure to write it names.</summary>
    internal string DatabasePath { get; }

    /// <summary>
    /// Records a copy and gives it with its number. <paramref name="item"/> marks a file copied by itself, not as a part of a
    /// folder. An older copy recorded under the same file goes from the list: its file was taken away, or this one couldn't
    /// have its name.
    /// </summary>
    internal FileCopy AddCopy(FileCopy copy, string place, bool item)
    {
        using var connection = Connect();
        using var transaction = connection.BeginTransaction(deferred: false);
        Run(connection, transaction, "DELETE FROM files_copies WHERE file = $file;", ("$file", copy.File));
        var id = Insert(
            connection,
            transaction,
            """
            INSERT INTO files_copies (kind, place, ps2_path, console_key, file, size, sha256, modified, copied, batch, is_item, stick_serial, stick_total)
            VALUES ($kind, $place, $path, $console, $file, $size, $sha256, $modified, $copied, $batch, $item, $serial, $total);
            """,
            ("$kind", copy.Kind.ToString()),
            ("$place", place),
            ("$path", copy.Ps2Path),
            ("$console", copy.ConsoleKey),
            ("$file", copy.File),
            ("$size", copy.Size),
            ("$sha256", copy.Sha256),
            ("$modified", copy.Modified?.Ticks),
            ("$copied", copy.Copied.UtcTicks),
            ("$batch", copy.Batch),
            ("$item", item ? 1 : 0),
            Serial(copy.Mark),
            Total(copy.Mark));
        transaction.Commit();
        return copy with { Id = id };
    }

    /// <summary>Records a folder kept with the copies of its batch, and gives its number.</summary>
    internal long AddFolder(PcCopyKind kind, string ps2Path, string? consoleKey, PlaceMark mark, string batch, bool item)
    {
        using var connection = Connect();
        using var transaction = connection.BeginTransaction(deferred: false);
        var id = Insert(
            connection,
            transaction,
            """
            INSERT INTO files_folders (kind, ps2_path, console_key, batch, is_item, stick_serial, stick_total)
            VALUES ($kind, $path, $console, $batch, $item, $serial, $total);
            """,
            ("$kind", kind.ToString()),
            ("$path", ps2Path),
            ("$console", consoleKey),
            ("$batch", batch),
            ("$item", item ? 1 : 0),
            Serial(mark),
            Total(mark));
        transaction.Commit();
        return id;
    }

    /// <summary>
    /// The copies made from one place of one PS2, with <paramref name="ps2Path"/> only that path's, spelled as it was recorded,
    /// and with <paramref name="stick"/> only that USB stick's, newest first; of two of one moment, the one recorded later first.
    /// </summary>
    internal IReadOnlyList<FileCopy> Copies(string place, string consoleKey, string? ps2Path, PlaceMark? stick)
    {
        using var connection = Connect();
        return [.. ReadCopies(
            connection,
            "WHERE place = $place AND console_key = $console"
                + (ps2Path is null ? string.Empty : " AND ps2_path = $path")
                + (stick is null ? string.Empty : " AND stick_serial = $serial AND stick_total = $total")
                + " ORDER BY copied DESC, id DESC",
            ("$place", place),
            ("$console", consoleKey),
            ("$path", ps2Path),
            Serial(stick ?? PlaceMark.None),
            Total(stick ?? PlaceMark.None)).Select(row => row.Copy)];
    }

    /// <summary>What one job kept, the folders first, each in the order it was kept; null when nothing is recorded of it.</summary>
    internal PcCopyBatch? Batch(string batch)
    {
        using var connection = Connect();
        var copies = ReadCopies(connection, "WHERE batch = $batch ORDER BY id", ("$batch", batch));
        List<(PcCopyKind Kind, string Path, string? ConsoleKey, bool IsItem, PlaceMark Mark)> folders = [];
        using var command = Command(
            connection,
            null,
            "SELECT kind, ps2_path, console_key, is_item, stick_serial, stick_total FROM files_folders WHERE batch = $batch ORDER BY id;",
            ("$batch", batch));
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (Enum.TryParse<PcCopyKind>(reader.GetString(0), out var kind))
            {
                folders.Add((kind, reader.GetString(1), Text(reader, 2), reader.GetInt64(3) != 0, Mark(reader, 4)));
            }
        }

        if (folders.Count == 0 && copies.Count == 0)
        {
            return null;
        }

        var (of, key, mark) = folders.Count > 0 ? (folders[0].Kind, folders[0].ConsoleKey, folders[0].Mark)
            : (copies[0].Copy.Kind, copies[0].Copy.ConsoleKey, copies[0].Copy.Mark);
        return new PcCopyBatch(
            batch,
            of,
            key,
            [
                .. folders.Where(folder => folder.IsItem).Select(folder => new PcCopyItem(folder.Path, IsFolder: true)),
                .. copies.Where(row => row.IsItem).Select(row => new PcCopyItem(row.Copy.Ps2Path, IsFolder: false)),
            ],
            [.. folders.Select(folder => folder.Path)],
            [.. copies.Select(row => row.Copy)],
            mark);
    }

    /// <summary>
    /// Notes that a file at a path of a PS2 had a content that is no whole file (<see cref="PcCopies.KeepAsPart"/>); one noted as
    /// <paramref name="proven"/> stays so.
    /// </summary>
    internal void AddPart(string consoleKey, string ps2Path, string sha256, bool proven)
    {
        (string Name, object? Value)[] values = [("$console", consoleKey), ("$path", ps2Path), ("$sha256", sha256), ("$proven", proven ? 1 : 0)];
        using var connection = Connect();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (Run(
            connection,
            transaction,
            "UPDATE files_parts SET proven = max(proven, $proven) WHERE console_key = $console AND ps2_path = $path AND sha256 = $sha256;",
            values) == 0)
        {
            Run(connection, transaction, "INSERT INTO files_parts (console_key, ps2_path, sha256, proven) VALUES ($console, $path, $sha256, $proven);", values);
        }

        transaction.Commit();
    }

    /// <summary>The SHA-256 of each content noted so for one path, or only of the proven ones.</summary>
    internal IReadOnlySet<string> Parts(string consoleKey, string ps2Path, bool proven = false) => Hashes(
        "SELECT sha256 FROM files_parts WHERE console_key = $console AND ps2_path = $path AND proven >= $proven;",
        ("$console", consoleKey), ("$path", ps2Path), ("$proven", proven ? 1 : 0));

    /// <summary>The SHA-256 of each content Loadout sent whole to one path, or renamed to it (<see cref="Open"/>).</summary>
    internal IReadOnlySet<string> Wholes(string consoleKey, string ps2Path) => Hashes(
        "SELECT sha256 FROM files_wholes WHERE console_key = $console AND ps2_path = $path;", ("$console", consoleKey), ("$path", ps2Path));

    /// <summary>
    /// Notes that a change Loadout closed left the unfinished copy <c>.part</c> of the file at <paramref name="ps2Path"/>, as long as one of
    /// <paramref name="sizes"/>, in place of what was noted of that file before. The next change of it forgets that (<see cref="Open"/>).
    /// </summary>
    internal void AddLeft(string consoleKey, PlaceMark mark, string ps2Path, IEnumerable<long> sizes)
    {
        using var connection = Connect();
        using var transaction = connection.BeginTransaction(deferred: false);
        Forget(connection, transaction, consoleKey, mark, ps2Path);
        foreach (var size in sizes)
        {
            Run(
                connection,
                transaction,
                "INSERT INTO files_left (console_key, ps2_path, size, stick_serial, stick_total) VALUES ($console, $path, $size, $serial, $total);",
                ("$console", consoleKey), ("$path", ps2Path), ("$size", size), Serial(mark), Total(mark));
        }

        transaction.Commit();
    }

    /// <summary>Forgets what <see cref="AddLeft"/> noted for these files.</summary>
    internal void ForgetLeft(string consoleKey, PlaceMark mark, IReadOnlyList<string> ps2Paths)
    {
        using var connection = Connect();
        using var transaction = connection.BeginTransaction(deferred: false);
        foreach (var path in ps2Paths)
        {
            Forget(connection, transaction, consoleKey, mark, path);
        }

        transaction.Commit();
    }

    /// <summary>What <see cref="AddLeft"/> noted for one PS2: each file's path, the USB stick it is on, and a size its <c>.part</c> may have.</summary>
    internal IReadOnlyList<(string Ps2Path, PlaceMark Mark, long Size)> Left(string consoleKey)
    {
        using var connection = Connect();
        using var command = Command(connection, null, "SELECT ps2_path, size, stick_serial, stick_total FROM files_left WHERE console_key = $console;", ("$console", consoleKey));
        using var reader = command.ExecuteReader();
        var left = new List<(string, PlaceMark, long)>();
        while (reader.Read())
        {
            left.Add((reader.GetString(0), Mark(reader, 2), reader.GetInt64(1)));
        }

        return left;
    }

    /// <summary>
    /// True once a change on the PS2 began that one of these copies or folders was kept for (<see cref="Open"/>,
    /// <see cref="MarkUsed"/>), and for one that isn't recorded any more, as nothing tells then: its file may be another job's.
    /// </summary>
    internal bool AnyUsed(IEnumerable<long> copies, IEnumerable<long> folders)
    {
        using var connection = Connect();
        return copies.Any(id => Used("files_copies", id)) || folders.Any(id => Used("files_folders", id));

        bool Used(string table, long id)
        {
            using var command = Command(connection, null, $"SELECT used FROM {table} WHERE id = $id;", ("$id", id));
            return command.ExecuteScalar() is not 0L;
        }
    }

    /// <summary>Marks copies and folders as used by a change on the PS2 about to begin; false, and none is, when one isn't recorded.</summary>
    internal bool MarkUsed(IEnumerable<long> copies, IEnumerable<long> folders)
    {
        using var connection = Connect();
        using var transaction = connection.BeginTransaction(deferred: false);
        if (!copies.All(id => MarkOne("files_copies", id)) || !folders.All(id => MarkOne("files_folders", id)))
        {
            return false;
        }

        transaction.Commit();
        return true;

        bool MarkOne(string table, long id) => Run(connection, transaction, $"UPDATE {table} SET used = 1 WHERE id = $id;", ("$id", id)) > 0;
    }

    /// <summary>Takes copies and folders that are gone from this PC from the records.</summary>
    internal void Remove(IEnumerable<long> copies, IEnumerable<long> folders)
    {
        using var connection = Connect();
        using var transaction = connection.BeginTransaction(deferred: false);
        foreach (var (table, ids) in new[] { ("files_copies", copies), ("files_folders", folders) })
        {
            foreach (var id in ids)
            {
                Run(connection, transaction, $"DELETE FROM {table} WHERE id = $id;", ("$id", id));
            }
        }

        transaction.Commit();
    }

    /// <summary>
    /// Records a change about to begin and gives it with its number. In the same step the item of its batch it is about counts
    /// as used, and all of the batch where none has the record's path, so that what the change may take from the PS2 is never
    /// dropped on this PC. Null, and nothing is recorded, when nothing of its batch is. With <paramref name="wholeAt"/> the
    /// content the change gives that path is remembered as a whole one there for good, unless it was noted as part-written
    /// before (<see cref="AddPart"/>). With <paramref name="partOf"/> the change writes, moves or deletes the <c>.part</c> of
    /// these files: what was noted of older ones (<see cref="AddLeft"/>) is forgotten.
    /// </summary>
    internal FilesRecord? Open(FilesRecord record, string? wholeAt = null, IReadOnlyList<string>? partOf = null)
    {
        using var connection = Connect();
        using var transaction = connection.BeginTransaction(deferred: false);
        var id = Insert(
            connection,
            transaction,
            """
            INSERT INTO files_changes (console_key, change, ps2_path, new_path, old_size, old_sha256, new_size, new_sha256, files, batch, started, stick_serial, stick_total)
            VALUES ($console, $change, $path, $newPath, $oldSize, $oldSha256, $newSize, $newSha256, $files, $batch, $started, $serial, $total);
            """,
            ("$console", record.ConsoleKey),
            ("$change", record.Change.ToString()),
            ("$path", record.Ps2Path),
            ("$newPath", record.NewPath),
            ("$oldSize", record.OldSize),
            ("$oldSha256", record.OldSha256),
            ("$newSize", record.NewSize),
            ("$newSha256", record.NewSha256),
            ("$files", record.Files),
            ("$batch", record.Batch),
            ("$started", record.Started.UtcTicks),
            Serial(record.Mark),
            Total(record.Mark));
        if (record.Batch is not null && MarkBatch(" AND is_item = 1 AND ps2_path = $path") == 0 && MarkBatch(string.Empty) == 0)
        {
            return null;
        }

        if (wholeAt is not null)
        {
            Run(
                connection,
                transaction,
                """
                INSERT OR IGNORE INTO files_wholes (console_key, ps2_path, sha256)
                SELECT $console, $path, $sha256
                WHERE NOT EXISTS (SELECT 1 FROM files_parts WHERE console_key = $console AND ps2_path = $path AND sha256 = $sha256);
                """,
                ("$console", record.ConsoleKey), ("$path", wholeAt), ("$sha256", record.NewSha256));
        }

        foreach (var file in partOf ?? [])
        {
            Forget(connection, transaction, record.ConsoleKey, record.Mark, file);
        }

        transaction.Commit();
        return record with { Id = id };

        int MarkBatch(string which) => MarkIn("files_copies", which) + MarkIn("files_folders", which);

        int MarkIn(string table, string which) =>
            Run(connection, transaction, $"UPDATE {table} SET used = 1 WHERE batch = $batch{which};", ("$batch", record.Batch), ("$path", record.Ps2Path));
    }

    /// <summary>Takes a change from the records; one that isn't there is no failure.</summary>
    internal void Close(long id)
    {
        using var connection = Connect();
        Run(connection, null, "DELETE FROM files_changes WHERE id = $id;", ("$id", id));
    }

    /// <summary>Notes that a Connect found a change cut short (<see cref="FilesRecord.Found"/>).</summary>
    internal void MarkFound(long id)
    {
        using var connection = Connect();
        Run(connection, null, "UPDATE files_changes SET found = 1 WHERE id = $id;", ("$id", id));
    }

    /// <summary>Whether any PS2's change is still recorded.</summary>
    internal bool AnyChange()
    {
        using var connection = Connect();
        using var command = Command(connection, null, "SELECT EXISTS (SELECT 1 FROM files_changes WHERE console_key IS NOT NULL);");
        return command.ExecuteScalar() is 1L;
    }

    /// <summary>The changes of one PS2 still recorded, oldest first. A kind of change this Loadout doesn't know, a newer one's, is left out.</summary>
    internal IReadOnlyList<FilesRecord> Changes(string consoleKey)
    {
        using var connection = Connect();
        using var command = Command(
            connection,
            null,
            """
            SELECT id, console_key, change, ps2_path, new_path, old_size, old_sha256, new_size, new_sha256, files, batch, started, stick_serial, stick_total, found
            FROM files_changes WHERE console_key = $console ORDER BY id;
            """,
            ("$console", consoleKey));
        using var reader = command.ExecuteReader();
        var changes = new List<FilesRecord>();
        while (reader.Read())
        {
            if (Enum.TryParse<FilesChange>(reader.GetString(2), out var change))
            {
                changes.Add(new FilesRecord(
                    reader.GetInt64(0), Text(reader, 1), change, reader.GetString(3), Text(reader, 4), Number(reader, 5), Text(reader, 6), Number(reader, 7),
                    Text(reader, 8), (int?)Number(reader, 9), Text(reader, 10), Time(reader.GetInt64(11)), Mark(reader, 12))
                {
                    Found = Number(reader, 14) is 1,
                });
            }
        }

        return changes;
    }

    private static List<(FileCopy Copy, bool IsItem)> ReadCopies(SqliteConnection connection, string filter, params (string Name, object? Value)[] values)
    {
        using var command = Command(
            connection,
            null,
            $"SELECT id, kind, ps2_path, console_key, file, size, sha256, modified, copied, batch, is_item, stick_serial, stick_total FROM files_copies {filter};",
            values);
        using var reader = command.ExecuteReader();
        var copies = new List<(FileCopy, bool)>();
        while (reader.Read())
        {
            if (Enum.TryParse<PcCopyKind>(reader.GetString(1), out var kind))
            {
                var modified = Number(reader, 7) is { } ticks ? new DateTime(ticks, DateTimeKind.Utc) : (DateTime?)null;
                copies.Add((
                    new FileCopy(
                        reader.GetInt64(0), kind, reader.GetString(2), Text(reader, 3), reader.GetString(4), reader.GetInt64(5), reader.GetString(6),
                        modified, Time(reader.GetInt64(8)), reader.GetString(9), Mark(reader, 11)),
                    reader.GetInt64(10) != 0));
            }
        }

        return copies;
    }

    private HashSet<string> Hashes(string sql, params (string Name, object? Value)[] values)
    {
        using var connection = Connect();
        using var command = Command(connection, null, sql, values);
        using var reader = command.ExecuteReader();
        var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            hashes.Add(reader.GetString(0));
        }

        return hashes;
    }

    private static void Forget(SqliteConnection connection, SqliteTransaction transaction, string? consoleKey, PlaceMark mark, string ps2Path) => Run(
        connection,
        transaction,
        "DELETE FROM files_left WHERE console_key = $console AND ps2_path = $path AND stick_serial IS $serial AND stick_total IS $total;",
        ("$console", consoleKey), ("$path", ps2Path), Serial(mark), Total(mark));

    // A commit empties the journal, which SQLite then brings to the disk, where it only deletes it otherwise: a journal that
    // came back after a power cut would undo the last record, of a change the PS2 may be in the middle of.
    private SqliteConnection Connect()
    {
        var connection = SqliteFile.Open(_connectionString);
        try
        {
            SqliteFile.Execute(connection, "PRAGMA journal_mode = TRUNCATE;");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static (string Name, object? Value) Serial(PlaceMark mark) => ("$serial", mark == PlaceMark.None ? null : (long)mark.Serial);

    private static (string Name, object? Value) Total(PlaceMark mark) => ("$total", mark == PlaceMark.None ? null : mark.Total);

    // A row's USB stick, its serial number in the column given and its size in the next.
    private static PlaceMark Mark(SqliteDataReader reader, int column) =>
        Number(reader, column) is { } serial && Number(reader, column + 1) is { } total ? new((uint)serial, total) : PlaceMark.None;

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] values)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in values)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }

    private static int Run(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] values)
    {
        using var command = Command(connection, transaction, sql, values);
        return command.ExecuteNonQuery();
    }

    private static long Insert(SqliteConnection connection, SqliteTransaction transaction, string sql, params (string Name, object? Value)[] values)
    {
        Run(connection, transaction, sql, values);
        using var id = Command(connection, transaction, "SELECT last_insert_rowid();");
        return (long)id.ExecuteScalar()!;
    }

    private static string? Text(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    private static long? Number(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetInt64(column);

    private static DateTimeOffset Time(long utcTicks) => new DateTimeOffset(utcTicks, TimeSpan.Zero).ToLocalTime();
}
