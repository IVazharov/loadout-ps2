using Microsoft.Data.Sqlite;

namespace Loadout.Persistence;

public sealed class SaveBackupStoreTests : IDisposable
{
    private static readonly DateTimeOffset Monday = new(new DateTime(2026, 11, 30, 18, 0, 0, DateTimeKind.Local));

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-save-backup-store-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    // Opened anew each time, as Loadout opens it on each run.
    private SaveBackupStore Store() => new(Path.Combine(_root, "data", "loadout.sqlite"));

    [Fact]
    public void SeenKeepsTheNewestHostPerConsole()
    {
        var store = Store();
        store.Seen("c0ffee", "192.168.77.2", Monday);
        store.Seen("beef", "192.168.1.50", Monday.AddMinutes(1));
        store.Seen("c0ffee", "192.168.77.9", Monday.AddHours(1));

        // A Connect that started before the last one was seen changes nothing.
        store.Seen("c0ffee", "192.168.77.5", Monday.AddMinutes(30));

        Assert.Equal(new ConsoleAnswer("c0ffee", "192.168.77.9", Monday.AddHours(1), null, null, null, null, null), Store().Answer("c0ffee"));
        Assert.Equal("192.168.1.50", Store().Answer("beef")?.Host);
        Assert.Null(Store().Answer("dead"));
        Assert.Throws<ArgumentException>(() => store.Seen(string.Empty, "192.168.77.2", Monday));
    }

    [Fact]
    public async Task TwoLoadoutsOpeningAnOlderDatabaseAtOnceBothFindItsNewColumns()
    {
        // The first start after an update, twice at once: each finds a column missing, and only one can add it.
        for (var round = 0; round < 40; round++)
        {
            var database = Path.Combine(_root, "older " + round + ".sqlite");
            var connections = new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ConnectionString;
            using (var older = new SqliteConnection(connections))
            {
                older.Open();
                SqliteFile.Execute(older, "CREATE TABLE save_backups (file TEXT NOT NULL PRIMARY KEY); CREATE TABLE whole_cards (file TEXT NOT NULL PRIMARY KEY);");
            }

            using var start = new Barrier(2);
            var both = Enumerable.Range(0, 2).Select(_ => Task.Factory.StartNew(
                () =>
                {
                    Assert.True(start.SignalAndWait(TimeSpan.FromSeconds(30)));
                    return new SaveBackupStore(database);
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default)).ToArray();
            await Task.WhenAll(both).WaitAsync(TimeSpan.FromSeconds(60));

            using var connection = new SqliteConnection(connections);
            connection.Open();
            SqliteFile.Execute(connection, "INSERT INTO save_backups (file) VALUES ('a'); INSERT INTO whole_cards (file, file_size) VALUES ('a', 1);");
            Assert.False(SqliteFile.AddColumnIfMissing(connection, "save_backups", "kept", "INTEGER NOT NULL DEFAULT 0"));

            // What fails for another reason still does.
            Assert.Throws<SqliteException>(() => SqliteFile.AddColumnIfMissing(connection, "none", "kept", "INTEGER NULL"));
        }
    }

    [Fact]
    public async Task AColumnAddedBetweenTheLookAndTheTryIsFoundThere()
    {
        // The same without chance: the other Loadout holds the database, so this one's look finds no column and its try waits;
        // then the other adds the column and lets go.
        var connections = new SqliteConnectionStringBuilder { DataSource = Path.Combine(_root, "older.sqlite"), Pooling = false }.ConnectionString;
        using var other = SqliteFile.Open(connections);
        SqliteFile.Execute(other, "CREATE TABLE save_backups (file TEXT NOT NULL PRIMARY KEY); BEGIN IMMEDIATE;");
        var added = Task.Run(() =>
        {
            using var connection = SqliteFile.Open(connections);
            return SqliteFile.AddColumnIfMissing(connection, "save_backups", "kept", "INTEGER NOT NULL DEFAULT 0");
        });
        await Task.Delay(500);
        Assert.False(added.IsCompleted);
        SqliteFile.Execute(other, "ALTER TABLE save_backups ADD COLUMN kept INTEGER NOT NULL DEFAULT 0; COMMIT;");

        Assert.False(await added.WaitAsync(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void AnswersAreKeptPerConsole()
    {
        var store = Store();
        store.Seen("c0ffee", "192.168.77.2", Monday);
        store.Seen("beef", "192.168.1.50", Monday);

        store.SetAnswer("c0ffee", false);
        Assert.False(Store().Answer("c0ffee")?.AutoBackup);
        store.SetAnswer("c0ffee", true);

        Assert.True(Store().Answer("c0ffee")?.AutoBackup);
        Assert.Null(Store().Answer("beef")?.AutoBackup);
        Assert.Equal("192.168.77.2", Store().Answer("c0ffee")?.Host);

        // An answer for a PS2 Loadout hasn't met has no address and no time yet.
        store.SetAnswer("dead", false);
        Assert.Equal(new ConsoleAnswer("dead", string.Empty, null, false, null, null, null, null), Store().Answer("dead"));
    }

    [Fact]
    public void AnAutomaticBackupsRunIsKeptPerConsoleWithItsAnswerAndAddress()
    {
        var store = Store();
        store.Seen("c0ffee", "192.168.77.2", Monday);
        store.SetAnswer("c0ffee", true);
        store.Seen("beef", "192.168.1.50", Monday);

        store.Ran("c0ffee", "849098096", "sign1", string.Empty, Monday.AddMinutes(5));
        Assert.Equal(new ConsoleAnswer("c0ffee", "192.168.77.2", Monday, true, "849098096", "sign1", string.Empty, Monday.AddMinutes(5)), Store().Answer("c0ffee"));
        Assert.Equal(new ConsoleAnswer("beef", "192.168.1.50", Monday, null, null, null, null, null), Store().Answer("beef"));

        // The next run's replaces it, "can't tell" (null) included.
        store.Ran("c0ffee", null, null, "sign2", Monday.AddDays(1));
        Assert.Equal(new ConsoleAnswer("c0ffee", "192.168.77.2", Monday, true, null, null, "sign2", Monday.AddDays(1)), Store().Answer("c0ffee"));

        // A run of a PS2 not seen yet is kept too, with no address.
        store.Ran("dead", "1", string.Empty, string.Empty, Monday);
        Assert.Equal(new ConsoleAnswer("dead", string.Empty, null, null, "1", string.Empty, string.Empty, Monday), Store().Answer("dead"));
        Assert.Throws<ArgumentException>(() => store.Ran(string.Empty, "1", null, null, Monday));
    }

    [Fact]
    public void AnAnswerGivenBeforeAnyPs2IsTakenOverByTheFirstMetOnce()
    {
        var store = Store();
        store.SetAnswer(string.Empty, true);
        Assert.True(Store().Answer(string.Empty)?.AutoBackup);
        Assert.Null(Store().LastConnected());

        store.Seen("c0ffee", "192.168.77.2", Monday);

        Assert.True(Store().Answer("c0ffee")?.AutoBackup);
        Assert.Null(Store().Answer(string.Empty));

        // Only once: the next PS2 is asked itself.
        store.Seen("beef", "192.168.1.50", Monday.AddDays(1));
        Assert.Null(Store().Answer("beef")?.AutoBackup);

        // An answer a PS2 has stays its own; the one given ahead is cleared all the same.
        store.SetAnswer("beef", false);
        store.SetAnswer(string.Empty, true);
        store.Seen("beef", "192.168.1.50", Monday.AddDays(2));
        Assert.False(Store().Answer("beef")?.AutoBackup);
        Assert.Null(Store().Answer(string.Empty));
    }

    [Fact]
    public void LastConnectedIsTheConsoleSeenLast()
    {
        var store = Store();
        Assert.Null(store.LastConnected());

        // Answers alone aren't a Connect.
        store.SetAnswer("dead", false);
        store.SetAnswer(string.Empty, true);
        Assert.Null(Store().LastConnected());

        store.Seen("c0ffee", "192.168.77.2", Monday);
        store.Seen("beef", "192.168.1.50", Monday.AddDays(1));
        Assert.Equal(("beef", "192.168.1.50"), (Store().LastConnected()?.ConsoleKey, Store().LastConnected()?.Host));

        store.Seen("c0ffee", "192.168.77.2", Monday.AddDays(2));
        Assert.Equal("c0ffee", Store().LastConnected()?.ConsoleKey);
        Assert.Equal(Monday.AddDays(2), Store().LastConnected()?.LastSeen);
    }
}
