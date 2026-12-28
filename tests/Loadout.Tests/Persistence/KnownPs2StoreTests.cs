using Loadout.Bay;
using Microsoft.Data.Sqlite;

namespace Loadout.Persistence;

/// <summary>Several PS2s: the name, the forgotten mark and the key of the PS2 picked, in the stores that were there.</summary>
public sealed class KnownPs2StoreTests : IDisposable
{
    private static readonly DateTimeOffset Monday = new(2026, 12, 21, 18, 30, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-ps2s-").FullName;

    private string Database => Path.Combine(_root, "loadout.sqlite");

    public void Dispose() => TempDirectory.Delete(_root);

    private SaveBackupStore Store() => new(Database);

    private static string[] Listed(SaveBackupStore store) => [.. store.Ps2s().Where(ps2 => !ps2.Forgotten).Select(ps2 => ps2.Name + "=" + ps2.Key + "@" + ps2.Host)];

    [Fact]
    public void OnePs2HasNoNameUntilThereIsASecond()
    {
        var store = Store();
        Assert.Empty(store.Ps2s());

        store.Seen("a", "192.168.1.50", Monday);
        var only = Assert.Single(store.Ps2s());
        Assert.Null(only.Name);
        Assert.False(only.Forgotten);
        Assert.Equal(("a", "192.168.1.50", Monday), (only.Key, only.Host, only.LastConnected.ToUniversalTime()));

        Assert.True(store.AddPs2("b", "192.168.1.51", " Bedroom ", Monday.AddMinutes(1)));
        Assert.Equal(["PS2 1=a@192.168.1.50", "Bedroom=b@192.168.1.51"], Listed(store));
        Assert.Equal(["PS2 1=a@192.168.1.50", "Bedroom=b@192.168.1.51"], Listed(Store()));

        // The answers kept beside them stand as they were.
        Assert.Null(store.Answer("b")!.AutoBackup);
        Assert.Equal("192.168.1.51", store.Answer("b")!.Host);
    }

    [Fact]
    public void APs2AddedTwiceIsOneAndItsAutomaticBackupAnswerStays()
    {
        var store = Store();
        store.Seen("a", "192.168.1.50", Monday);
        store.SetAnswer("b", true);
        Assert.Single(store.Ps2s());    // an answer alone is no PS2 met

        Assert.True(store.AddPs2("b", "192.168.1.51", "PS2 2", Monday));
        Assert.True(store.AddPs2("b", "192.168.1.51", "PS2 2", Monday));
        Assert.Equal(["PS2 1=a@192.168.1.50", "PS2 2=b@192.168.1.51"], Listed(store));
        Assert.True(store.Answer("b")!.AutoBackup);
    }

    // A database from before has every PS2 it met without a name: with two or more they get theirs in the order they were met.
    [Fact]
    public void Ps2sMetBeforeThereWereNamesGetThemInTheOrderTheyWereMet()
    {
        var store = Store();
        store.Seen("a", "192.168.1.50", Monday);
        store.Seen("b", "192.168.1.51", Monday.AddDays(-1));
        store.Seen("c", "192.168.1.52", Monday.AddDays(1));

        Assert.Equal(["PS2 1=a@192.168.1.50", "PS2 2=b@192.168.1.51", "PS2 3=c@192.168.1.52"], Listed(Store()));
    }

    [Fact]
    public void ANameIsKeptAndNoTwoAreAlike()
    {
        var store = Store();
        store.Seen("a", "192.168.1.50", Monday);
        Assert.True(store.AddPs2("b", "192.168.1.51", "Bedroom", Monday));

        Assert.True(store.RenamePs2("a", "Living room"));
        Assert.False(store.RenamePs2("a", "bedroom"));
        Assert.False(store.RenamePs2("a", "  "));
        Assert.False(store.RenamePs2("none", "Kitchen"));
        Assert.True(store.RenamePs2("b", "BEDROOM"));   // its own, in capitals
        Assert.Equal(["Living room=a@192.168.1.50", "BEDROOM=b@192.168.1.51"], Listed(Store()));

        // A Connect later keeps the name, and a new PS2 can't take one that is there.
        store.Seen("a", "192.168.1.60", Monday.AddDays(1));
        Assert.False(store.AddPs2("c", "192.168.1.52", "living ROOM", Monday));
        Assert.Equal(["Living room=a@192.168.1.60", "BEDROOM=b@192.168.1.51"], Listed(Store()));
    }

    // Forget is a mark: the row, its answer and what the automatic backup saw stay, and the next Connect brings it back with its name.
    [Fact]
    public void AForgottenPs2KeepsItsRecordsAndComesBackWithItsName()
    {
        var store = Store();
        store.Seen("a", "192.168.1.50", Monday);
        Assert.True(store.AddPs2("b", "192.168.1.51", "Bedroom", Monday));
        store.SetAnswer("b", true);
        store.Ran("b", "2026", "one", null, Monday);
        var before = store.Answer("b");

        store.ForgetPs2("b");
        Assert.Equal(["PS2 1=a@192.168.1.50"], Listed(store));
        Assert.Equal(before, store.Answer("b"));
        Assert.True(Store().Ps2s().Single(ps2 => ps2.Key == "b").Forgotten);

        store.Seen("b", "192.168.1.70", Monday.AddDays(1));
        Assert.Equal(["PS2 1=a@192.168.1.50", "Bedroom=b@192.168.1.70"], Listed(Store()));
    }

    // Its name may be another one's by then: it comes back with a new one, and no two are alike.
    [Fact]
    public void AForgottenPs2WhoseNameIsTakenByThenComesBackWithAnother()
    {
        var store = Store();
        store.Seen("a", "192.168.1.50", Monday);
        Assert.True(store.AddPs2("b", "192.168.1.51", "Bedroom", Monday));
        store.ForgetPs2("b");
        Assert.True(store.RenamePs2("a", "Bedroom"));

        store.Seen("b", "192.168.1.51", Monday.AddDays(1));
        Assert.Equal(["Bedroom=a@192.168.1.50", "PS2 1=b@192.168.1.51"], Listed(store));
    }

    // Of an older Loadout: its table, its rows, and what it goes on writing beside the new columns.
    [Fact]
    public void AnOlderLoadoutOpensTheDatabaseAndADatabaseFromBeforeIsRead()
    {
        using var older = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ConnectionString);
        older.Open();
        SqliteFile.Execute(
            older,
            "CREATE TABLE console_answers (console_key TEXT NOT NULL PRIMARY KEY, host TEXT NOT NULL, last_seen INTEGER NULL, auto_backup INTEGER NULL,"
            + " bay_started TEXT NULL, card1 TEXT NULL, card2 TEXT NULL, last_auto INTEGER NULL);"
            + $"INSERT INTO console_answers (console_key, host, last_seen, auto_backup) VALUES ('a', '192.168.1.50', {Monday.UtcTicks}, 1);");

        var store = Store();
        var only = Assert.Single(store.Ps2s());
        Assert.Equal(("a", null, false), (only.Key, only.Name, only.Forgotten));
        Assert.True(store.AddPs2("b", "192.168.1.51", "Bedroom", Monday));

        // What the older one writes at a Connect of its own, to a PS2 it knows and to a new one.
        SqliteFile.Execute(older, $"UPDATE console_answers SET host = '192.168.1.61', last_seen = {Monday.AddDays(1).UtcTicks} WHERE console_key = 'b';");
        SqliteFile.Execute(older, $"INSERT INTO console_answers (console_key, host, last_seen, auto_backup) VALUES ('c', '192.168.1.52', {Monday.UtcTicks}, NULL);");
        Assert.Equal(["PS2 1=a@192.168.1.50", "Bedroom=b@192.168.1.61", "PS2 2=c@192.168.1.52"], Listed(Store()));
    }

    // The PS2 picked is kept with the address it was picked at: an address typed since, or one an older Loadout wrote, is of any PS2.
    [Fact]
    public void ThePs2PickedIsKeptWithItsAddressAlone()
    {
        var store = new AppSettingsStore(Database);
        Assert.Null(store.Load().Ps2Key);
        store.Save(AppSettings.Defaults with { Ps2Host = "192.168.1.50" });
        Assert.Null(store.Load().Ps2Key);

        store.Save(store.Load() with { Ps2Key = "a" });
        Assert.Equal("a", new AppSettingsStore(Database).Load().Ps2Key);
        store.Save(store.Load() with { Theme = ThemeChoice.Light });
        Assert.Equal("a", store.Load().Ps2Key);

        // An older Loadout: it knows the address alone.
        using (var older = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ConnectionString))
        {
            older.Open();
            SqliteFile.Execute(older, "UPDATE app_settings SET ps2_host = '192.168.1.51' WHERE id = 1;");
        }

        Assert.Equal(("192.168.1.51", null), (store.Load().Ps2Host, store.Load().Ps2Key));
        store.Save(store.Load() with { Ps2Key = "b" });
        Assert.Equal("b", store.Load().Ps2Key);
        store.Save(store.Load() with { Ps2Key = null });
        Assert.Null(store.Load().Ps2Key);
    }

    [Theory]
    [InlineData("PS2 1")]
    [InlineData("PS2 2", "PS2 1")]
    [InlineData("PS2 1", "Living room", "PS2 2")]
    [InlineData("PS2 3", "ps2 1", "PS2 2", "Bedroom")]
    public void TheNameOfferedIsTheFirstNumberFree(string offered, params string[] taken) =>
        Assert.Equal(offered, Ps2Names.Next(taken));

    [Fact]
    public void ANameHasOneToTwentyFourCharactersAndNoSpacesAtItsEnds()
    {
        Assert.Equal(24, Ps2Names.Longest);
        Assert.Equal("Living room", Ps2Names.Clean("  Living room "));
        Assert.Equal("", Ps2Names.Clean(" \t "));
        Assert.Equal("ab", Ps2Names.Clean("a\r\nb"));
        Assert.Equal(new string('x', 24), Ps2Names.Clean(new string('x', 30)));

        KnownPs2[] known = [Ps2("a", "Living room"), Ps2("b", "Bedroom"), Ps2("c", "Attic") with { Forgotten = true }];
        Assert.Equal("Bedroom has that name already.", Ps2Names.Taken(" bedroom", known, "a"));
        Assert.Null(Ps2Names.Taken("bedroom", known, "b"));
        Assert.Null(Ps2Names.Taken("Attic", known, "a"));     // one no longer listed holds no name
        Assert.Null(Ps2Names.Taken("Kitchen", known, null));
    }

    private static KnownPs2 Ps2(string key, string name) => new(key, "192.168.1.50", Monday, name, Forgotten: false);
}
