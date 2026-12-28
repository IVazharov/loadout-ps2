using Microsoft.Data.Sqlite;

namespace Loadout.Persistence;

public sealed class SetupCopyStoreTests : IDisposable
{
    private const string Settings = "mc0:/OPL/conf_opl.cfg";

    private const string Network = "mc0:/OPL/conf_network.cfg";

    private static readonly DateTimeOffset Started = new(2026, 11, 27, 10, 42, 5, TimeSpan.FromHours(2));

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-setup-store-").FullName;

    private string Database => Path.Combine(_root, "loadout.sqlite");

    public void Dispose() => TempDirectory.Delete(_root);

    private static string Hash(char digit) => new(digit, 64);

    private SetupCopy Copy(string saveId, string ps2Path, int day, long size) =>
        new(saveId, ps2Path, new DateTimeOffset(2026, 11, day, 10, 0, 0, TimeSpan.Zero), size, Hash('a'), Path.Combine(_root, saveId, "copy"));

    [Fact]
    public void CopiesAreListedNewestFirst()
    {
        var store = new SetupCopyStore(Database);
        var oldest = Copy("2026-11-25 10.00.00", Settings, 25, 10);
        var newest = Copy("2026-11-27 10.00.00", Settings, 27, 11);
        var newestNetwork = Copy("2026-11-27 10.00.00", Network, 27, 12);
        var middle = Copy("2026-11-26 10.00.00", Settings, 26, 13);
        var elsewhere = Copy("2026-11-27 10.00.00", "hdd0:+OPL/conf_opl.cfg", 27, 14);
        store.Add(oldest);
        store.Add(newest);
        store.Add(newestNetwork);
        store.Add(middle);
        store.Add(elsewhere);

        var reopened = new SetupCopyStore(Database);
        Assert.Equal([newest, middle, oldest], reopened.For(Settings));
        Assert.Equal([newest, middle, oldest], reopened.For("MC0:/OPL/CONF_OPL.CFG"));
        // A save's copies come in the order they were kept.
        Assert.Equal([newest, newestNetwork, elsewhere], reopened.OfSave("2026-11-27 10.00.00"));
        Assert.Empty(reopened.For("mc1:/OPL/conf_opl.cfg"));
    }

    [Fact]
    public void ANoteOfAWriteIsKeptPerAddressAndCleared()
    {
        var store = new SetupCopyStore(Database);
        var first = new PendingWrite("192.168.77.2", Settings, 120, Hash('a'), Started);
        var other = new PendingWrite("192.168.77.3", Settings, 130, Hash('b'), Started);
        store.Note(first);
        store.Note(other);

        Assert.Equal([first], store.Pending("192.168.77.2"));

        // A second note for the same address and file takes the first one's place.
        var again = first with { Size = 140, Sha256 = Hash('c'), Started = Started.AddMinutes(1) };
        store.Note(again);
        Assert.Equal([again], new SetupCopyStore(Database).Pending("192.168.77.2"));

        store.Clear("192.168.77.2", Settings);

        Assert.Empty(store.Pending("192.168.77.2"));
        Assert.Equal([other], store.Pending("192.168.77.3"));
        Assert.Empty(store.Pending("192.168.77.4"));

        // An address's notes come oldest first.
        var earlier = new PendingWrite("192.168.77.3", Network, 150, Hash('d'), Started.AddMinutes(-5));
        store.Note(earlier);
        Assert.Equal([earlier, other], store.Pending("192.168.77.3"));
    }

    [Fact]
    public void ACopyAndANoteKeepThePs2sConsoleKey()
    {
        var store = new SetupCopyStore(Database);
        var copy = Copy("2026-11-27 10.00.00", Settings, 27, 10) with { ConsoleKey = Hash('e') };
        var keyless = Copy("2026-11-26 10.00.00", Settings, 26, 11);
        var note = new PendingWrite("192.168.77.2", Settings, 120, Hash('a'), Started) { ConsoleKey = Hash('e') };
        store.Add(copy);
        store.Add(keyless);
        store.Note(note);

        var reopened = new SetupCopyStore(Database);
        Assert.Equal([copy, keyless], reopened.For(Settings));
        Assert.Equal((Hash('e'), (string?)null), (reopened.For(Settings)[0].ConsoleKey, reopened.For(Settings)[1].ConsoleKey));
        Assert.Equal([copy], reopened.OfSave("2026-11-27 10.00.00"));
        Assert.Equal(Hash('e'), Assert.Single(reopened.Pending("192.168.77.2")).ConsoleKey);

        // A copy recorded again, and a note noted again, take the new record's key, none too.
        store.Add(copy with { ConsoleKey = Hash('f') });
        store.Note(note with { ConsoleKey = null });
        Assert.Equal(Hash('f'), reopened.For(Settings)[0].ConsoleKey);
        Assert.Null(Assert.Single(reopened.Pending("192.168.77.2")).ConsoleKey);
    }

    [Fact]
    public void ADatabaseFromBeforeTheConsoleKeyGetsItsColumnsAndItsRowsHaveNone()
    {
        // The tables as Loadout made them before this version, with a copy and a note in them.
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                CREATE TABLE setup_copies (
                    save_id TEXT NOT NULL,
                    ps2_path TEXT NOT NULL COLLATE NOCASE,
                    saved INTEGER NOT NULL,
                    size INTEGER NOT NULL,
                    sha256 TEXT NOT NULL,
                    file TEXT NOT NULL,
                    PRIMARY KEY (save_id, ps2_path)
                );
                CREATE TABLE setup_pending (
                    host TEXT NOT NULL COLLATE NOCASE,
                    ps2_path TEXT NOT NULL COLLATE NOCASE,
                    size INTEGER NOT NULL,
                    sha256 TEXT NOT NULL,
                    started INTEGER NOT NULL,
                    PRIMARY KEY (host, ps2_path)
                );
                INSERT INTO setup_copies VALUES ('2026-11-26 10.00.00', 'mc0:/OPL/conf_opl.cfg', 639000000000000000, 11, 'aaaa', 'C:\copy');
                INSERT INTO setup_pending VALUES ('192.168.77.2', 'mc0:/OPL/conf_opl.cfg', 120, 'bbbb', 639000000000000000);
                """;
            command.ExecuteNonQuery();
        }

        var store = new SetupCopyStore(Database);

        var old = Assert.Single(store.For(Settings));
        Assert.Equal(("2026-11-26 10.00.00", 11L, (string?)null), (old.SaveId, old.Size, old.ConsoleKey));
        Assert.Null(Assert.Single(store.Pending("192.168.77.2")).ConsoleKey);

        // New records keep their key beside the old ones, and the store opens again as it is.
        var copy = Copy("2026-11-27 10.00.00", Settings, 27, 12) with { ConsoleKey = Hash('e') };
        store.Add(copy);
        store.Note(new PendingWrite("192.168.77.3", Settings, 130, Hash('b'), Started) { ConsoleKey = Hash('e') });
        var reopened = new SetupCopyStore(Database);
        Assert.Equal([copy, old], reopened.For(Settings));
        Assert.Equal(Hash('e'), Assert.Single(reopened.Pending("192.168.77.3")).ConsoleKey);
    }

    // Two PS2s that swapped addresses each keep their note, and one's end never takes the other's.
    [Fact]
    public void AnotherPs2sNoteAtTheSameAddressIsKept()
    {
        var store = new SetupCopyStore(Database);
        var a = new PendingWrite("192.168.77.2", Settings, 120, Hash('a'), Started) { ConsoleKey = Hash('1') };
        var b = new PendingWrite("192.168.77.2", Settings, 130, Hash('b'), Started.AddMinutes(1)) { ConsoleKey = Hash('2') };
        store.Note(a);
        store.Note(b);

        Assert.Equal(Hash('a'), Assert.Single(store.Pending("192.168.77.9", Hash('1'))).Sha256);
        Assert.Equal(Hash('b'), Assert.Single(store.Pending("192.168.77.2")).Sha256);

        store.Clear("192.168.77.2", Settings, Hash('2'));

        var left = Assert.Single(store.Pending("192.168.77.9", Hash('1')));
        Assert.Equal((Hash('a'), 120), (left.Sha256, left.Size));

        // Again, and its own end takes it wherever it is.
        store.Note(a with { Size = 121 });
        store.Note(b);
        Assert.Equal([121L], store.Pending("192.168.77.9", Hash('1')).Select(note => note.Size));
        store.Clear("192.168.77.3", Settings, Hash('1'));
        Assert.Empty(store.Pending("192.168.77.9", Hash('1')));
        Assert.Single(store.Pending("192.168.77.2"));
    }

    // A write to a PS2 that gives no key may be another PS2's: the note there keeps waiting for its own.
    [Fact]
    public void AWriteWithoutAKeyKeepsAnotherPs2sNote()
    {
        var store = new SetupCopyStore(Database);
        store.Note(new PendingWrite("192.168.77.2", Settings, 120, Hash('a'), Started) { ConsoleKey = Hash('1') });
        store.Note(new PendingWrite("192.168.77.2", Settings, 130, Hash('b'), Started));

        Assert.Equal(120, Assert.Single(store.Pending("192.168.77.9", Hash('1'))).Size);
        Assert.Equal(130, Assert.Single(store.Pending("192.168.77.2")).Size);
    }
}
