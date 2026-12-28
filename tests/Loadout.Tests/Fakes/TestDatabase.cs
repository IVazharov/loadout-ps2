using System.Collections.Concurrent;
using Loadout.Persistence;
using Microsoft.Data.Sqlite;

namespace Loadout.Fakes;

/// <summary>
/// A test's database in memory, in place of a file on the disk: thousands of tests each make one and change it a few bytes at a time, and
/// those many small writes, with what Windows notes of each, were most of what a run wrote to the disk. SQLite itself is the same, with its
/// locks between connections. Tests about the file itself, as one that is damaged, locked, or of an older Loadout, keep a file.
/// </summary>
internal static class TestDatabase
{
    // SQLite's "memdb" gives connections one database by a name that begins with a slash, since 3.36. Older ones, as Windows 10's, get a file.
    private static readonly bool InMemoryWorks = Works();

    // By path. Each is kept open until its folder goes, as the database goes with its last connection.
    private static readonly ConcurrentDictionary<string, Lazy<SqliteConnection>> Kept = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What a store opens in place of the file at <paramref name="path"/>, in the test's own folder: the same database for the same path, until
    /// that folder is deleted (<see cref="TempDirectory.Delete"/>).
    /// </summary>
    public static string At(string path)
    {
        if (!InMemoryWorks)
        {
            return path;
        }

        var name = Name(path);
        _ = Kept.GetOrAdd(path, _ => new Lazy<SqliteConnection>(() => Open(name))).Value;
        return name;
    }

    /// <summary>The databases in this folder go with it.</summary>
    public static void Release(string folder)
    {
        var inside = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        foreach (var path in Kept.Keys.Where(path => path.StartsWith(inside, StringComparison.OrdinalIgnoreCase)))
        {
            if (Kept.TryRemove(path, out var kept))
            {
                kept.Value.Dispose();
            }
        }
    }

    // As one name without a folder, which a store would else make on the disk.
    private static string Name(string path) => "file:%2F" + Uri.EscapeDataString(path) + "?vfs=memdb";

    private static SqliteConnection Open(string name)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = name, Pooling = false }.ConnectionString);
        connection.Open();

        // SQLite opens it only once it is used.
        SqliteFile.Execute(connection, "PRAGMA user_version;");
        return connection;
    }

    private static bool Works()
    {
        try
        {
            var name = Name("probe" + Guid.NewGuid().ToString("N"));
            using var one = Open(name);
            SqliteFile.Execute(one, "CREATE TABLE t (a);");
            using var other = Open(name);
            SqliteFile.Execute(other, "INSERT INTO t VALUES (1);");
            return true;
        }
        catch (SqliteException)
        {
            return false;
        }
    }
}
