using Loadout.Persistence;
using Microsoft.Data.Sqlite;

namespace Loadout.Files;

/// <summary>The records of the changes under way (<see cref="FilesRecords"/>), and the database they and the copies are in.</summary>
public sealed class FilesRecordsTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    // The USB stick in the PS2.
    private static readonly PlaceMark Stick = new(0x5A3C1E07, 8_000_000_000);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-records-").FullName;

    private string Database => Path.Combine(_root, "loadout.sqlite");

    public void Dispose() => Fakes.TempDirectory.Delete(_root);

    private FilesRecords Records() => new(new FilesStore(Database));

    internal static FilesRecord Record(FilesChange change, string ps2Path, string? batch = null, string? key = "c0ffee", PlaceMark? mark = null) =>
        new(0, key, change, ps2Path, null, null, null, null, null, null, batch, Noon, mark ?? PlaceMark.None);

    [Fact]
    public void ARecordIsKeptWholeUntilItIsClosed()
    {
        var records = Records();
        var batch = new PcCopies(() => Path.Combine(_root, "PS2 Files"), new FilesStore(Database), TimeProvider.System)
            .Start(PcCopyKind.Replaced, Place.Card(0), "BOOT.ELF", folder: true, "c0ffee", PlaceMark.None).Batch;
        var replace = records.Open(new(0, "c0ffee", FilesChange.Replace, "mc0:/BOOT.ELF", null, 4_000_000_000, new('a', 64), 7, new('b', 64), null, batch, Noon, PlaceMark.None));
        var delete = records.Open(Record(FilesChange.Delete, "hdd0:+OPL/CFG") with { Files = 120, Started = Noon.AddMinutes(1) }, withoutCopy: true);
        var rename = records.Open(Record(FilesChange.Rename, "mass0:/a", mark: Stick) with { NewPath = "mass0:/b", Started = Noon.AddMinutes(2) });
        var write = records.Open(Record(FilesChange.Write, "mass0:/c", mark: Stick) with { NewSize = 0, Started = Noon.AddMinutes(3) });

        Assert.Equal([replace, delete, rename, write], Records().OpenFor("c0ffee", Stick));
        Assert.Equal(4, new[] { replace, delete, rename, write }.Select(record => record.Id).Distinct().Count());
        // A folder's count is kept, also for a delete without a copy.
        Assert.Equal((120, (string?)null), (Records().OpenFor("c0ffee", Stick)[1].Files, delete.Batch));

        Records().Close(delete);
        records.Close(delete);
        Assert.Equal([replace, rename, write], records.OpenFor("c0ffee", Stick));
    }

    [Fact]
    public void TwoRecordsForOnePathStayTwoAndCloseEachForItself()
    {
        var records = Records();
        var first = records.Open(Record(FilesChange.Replace, "mc0:/BOOT.ELF"), withoutCopy: true);
        var second = records.Open(Record(FilesChange.Replace, "mc0:/BOOT.ELF"), withoutCopy: true);

        Assert.Equal([first, second], records.OpenFor("c0ffee", Stick));
        records.Close(first);
        Assert.Equal([second], records.OpenFor("c0ffee", Stick));

        // A closed one's number is never another's.
        records.Close(second);
        Assert.True(records.Open(Record(FilesChange.Replace, "mc0:/BOOT.ELF"), withoutCopy: true).Id > second.Id);
    }

    [Fact]
    public void ARecordIsItsPs2sAloneAndOneWithoutAKeyIsNoOnes()
    {
        var records = Records();
        var mine = records.Open(Record(FilesChange.Delete, "mass0:/a", mark: Stick), withoutCopy: true);
        records.Open(Record(FilesChange.Delete, "mass0:/a", mark: Stick, key: "beef"), withoutCopy: true);
        records.Open(Record(FilesChange.Delete, "mass0:/a", mark: Stick, key: null), withoutCopy: true);

        Assert.Equal([mine], records.OpenFor("c0ffee", Stick));
        Assert.Empty(records.OpenFor(null, Stick));
        Assert.Empty(records.OpenFor(string.Empty, Stick));
        Assert.Equal(3L, Scalar("SELECT COUNT(*) FROM files_changes;"));
    }

    [Fact]
    public void ACloseThatCantBeWrittenLeavesTheRecordForTheNextConnect()
    {
        var records = Records();
        var record = records.Open(Record(FilesChange.Delete, "mass0:/a", mark: Stick), withoutCopy: true);
        File.SetAttributes(Database, FileAttributes.ReadOnly);
        try
        {
            records.Close(record);
        }
        finally
        {
            File.SetAttributes(Database, FileAttributes.Normal);
        }

        Assert.Equal([record], records.OpenFor("c0ffee", Stick));
    }

    [Fact]
    public void ARowANewerLoadoutWroteIsPassedOver()
    {
        var records = Records();
        var mine = records.Open(Record(FilesChange.Delete, "mass0:/a", mark: Stick), withoutCopy: true);
        records.Open(Record(FilesChange.Delete, "mass0:/b", mark: Stick), withoutCopy: true);
        Assert.Equal(1L, Scalar("UPDATE files_changes SET change = 'Move' WHERE ps2_path = 'mass0:/b'; SELECT changes();"));

        Assert.Equal([mine], records.OpenFor("c0ffee", Stick));
    }

    [Fact]
    public void ADatabaseFromBeforeGetsItsTablesAndKeepsItsOwn()
    {
        new AppSettingsStore(Database).Save(AppSettings.Defaults with { Ps2Host = "10.0.0.55" });

        var record = Records().Open(Record(FilesChange.Delete, "mass0:/a", mark: Stick), withoutCopy: true);

        Assert.Equal([record], Records().OpenFor("c0ffee", Stick));
        Assert.Equal("10.0.0.55", new AppSettingsStore(Database).Load().Ps2Host);
    }

    [Fact]
    public void AnotherUsbSticksRecordWaitsForItsOwn()
    {
        var records = Records();
        var disk = records.Open(Record(FilesChange.Delete, "hdd0:+OPL/a"), withoutCopy: true);
        var card = records.Open(Record(FilesChange.Delete, "mc1:/a"), withoutCopy: true);
        var stick = records.Open(Record(FilesChange.Delete, "mass0:/BOOT.ELF", mark: Stick), withoutCopy: true);
        // A stick that wasn't known when the change began is never known.
        records.Open(Record(FilesChange.Delete, "mass0:/b"), withoutCopy: true);

        Assert.Equal([disk, card, stick], Records().OpenFor("c0ffee", Stick));
        // Another stick, a copy of it with its serial number on a larger one, and none.
        Assert.Equal([disk, card], records.OpenFor("c0ffee", new(0x11112222, Stick.Total)));
        Assert.Equal([disk, card], records.OpenFor("c0ffee", Stick with { Total = 16_000_000_000 }));
        Assert.Equal([disk, card], records.OpenFor("c0ffee", PlaceMark.None));
        Assert.Equal([disk, card, stick], records.OpenFor("c0ffee", new(Stick.Serial, Stick.Total)));
    }

    [Fact]
    public void AChangeWhoseCopiesArentRecordedDoesntBegin()
    {
        var records = Records();

        var refused = Assert.Throws<PcCopyException>(() => records.Open(Record(FilesChange.Delete, "hdd0:+OPL/CFG", "none such")));

        Assert.Equal("The copies on this PC for this change aren't in Loadout's records any more.", refused.Message);
        Assert.Equal(Database, refused.Path);
        // One without a copy says so.
        Assert.Throws<ArgumentException>(() => records.Open(Record(FilesChange.Delete, "hdd0:+OPL/CFG")));
        Assert.Throws<ArgumentException>(() => records.Open(Record(FilesChange.Replace, "hdd0:+OPL/CFG")));
        Assert.Empty(records.OpenFor("c0ffee", Stick));
        records.Open(Record(FilesChange.Delete, "hdd0:+OPL/CFG"), withoutCopy: true);
        records.Open(Record(FilesChange.Write, "hdd0:+OPL/new"));
        records.Open(Record(FilesChange.Rename, "hdd0:+OPL/new"));
        Assert.Equal(3, records.OpenFor("c0ffee", Stick).Count);
    }

    [Fact]
    public void TheDatabaseOfADevBuildWithoutTheSticksMarksIsUsed()
    {
        var file = Path.Combine(_root, "BOOT.ELF");
        File.WriteAllText(file, "12345");
        Scalar(
            $"""
            CREATE TABLE files_copies (id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, place TEXT NOT NULL, ps2_path TEXT NOT NULL,
                console_key TEXT NULL COLLATE NOCASE, file TEXT NOT NULL COLLATE NOCASE, size INTEGER NOT NULL, sha256 TEXT NOT NULL,
                modified INTEGER NULL, copied INTEGER NOT NULL, batch TEXT NOT NULL, is_item INTEGER NOT NULL, used INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE files_folders (id INTEGER PRIMARY KEY AUTOINCREMENT, kind TEXT NOT NULL, ps2_path TEXT NOT NULL,
                console_key TEXT NULL COLLATE NOCASE, batch TEXT NOT NULL, is_item INTEGER NOT NULL, used INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE files_changes (id INTEGER PRIMARY KEY AUTOINCREMENT, console_key TEXT NULL COLLATE NOCASE, change TEXT NOT NULL,
                ps2_path TEXT NOT NULL, new_path TEXT NULL, old_size INTEGER NULL, old_sha256 TEXT NULL, new_size INTEGER NULL,
                new_sha256 TEXT NULL, files INTEGER NULL, batch TEXT NULL, started INTEGER NOT NULL);
            INSERT INTO files_copies (kind, place, ps2_path, console_key, file, size, sha256, copied, batch, is_item)
                VALUES ('Replaced', 'mass0:/', 'mass0:/BOOT.ELF', 'c0ffee', '{file}', 5, 'aa', 1, 'one', 1),
                       ('Replaced', 'mc0:/', 'mc0:/BOOT.ELF', 'c0ffee', '{file}', 5, 'aa', 1, 'two', 1);
            INSERT INTO files_folders (kind, ps2_path, console_key, batch, is_item) VALUES ('Deleted', 'mass0:/CFG', 'c0ffee', 'three', 1);
            INSERT INTO files_changes (console_key, change, ps2_path, started) VALUES ('c0ffee', 'Delete', 'mass0:/a', 1), ('c0ffee', 'Delete', 'mc0:/a', 1);
            """);

        var records = Records();
        var copies = new PcCopies(() => Path.Combine(_root, "PS2 Files"), new FilesStore(Database), TimeProvider.System);

        // Which stick theirs was can't be told any more: the copy is still in its folder, and its batch still found.
        Assert.Equal("mc0:/a", Assert.Single(records.OpenFor("c0ffee", Stick)).Ps2Path);
        Assert.Empty(copies.Versions("mass0:/BOOT.ELF", "c0ffee", Stick));
        Assert.Empty(copies.Versions("mass0:/BOOT.ELF", "c0ffee", PlaceMark.None));
        Assert.Single(copies.Versions("mc0:/BOOT.ELF", "c0ffee", Stick));
        Assert.Equal((PlaceMark.None, 1), (copies.Batch("one")!.Mark, copies.Batch("one")!.Files.Count));
        Assert.Equal(["mass0:/CFG"], copies.Batch("three")!.Folders);
        var opened = records.Open(Record(FilesChange.Replace, "mass0:/BOOT.ELF", "one", mark: Stick));
        Assert.Equal(["mc0:/a", "mass0:/BOOT.ELF"], Records().OpenFor("c0ffee", Stick).Select(record => record.Ps2Path));
        Assert.Equal(Stick, opened.Mark);
    }

    [Fact]
    public void AnotherProgramsLockOnTheDatabaseHoldsAChangeUpForSecondsOnly()
    {
        var records = Records();
        using var other = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ConnectionString);
        other.Open();
        using var transaction = other.BeginTransaction(deferred: false);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Assert.Throws<PcCopyException>(() => records.Open(Record(FilesChange.Rename, "mc0:/a")));

        // Loadout Bay closes a connection that is silent for 30 s.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(12), clock.Elapsed.ToString());
    }

    [Fact]
    public void ARecordIsntTakenBackByAPowerCutRightAfterIt()
    {
        Records().Open(Record(FilesChange.Rename, "mc0:/a"));

        // The journal emptied, which SQLite brings to the disk, and not deleted, which it doesn't: one that came back undoes the record.
        Assert.Equal(0, new FileInfo(Database + "-journal").Length);
        // The app's other stores read and write the same file.
        new AppSettingsStore(Database).Save(AppSettings.Defaults);
        Assert.Single(Records().OpenFor("c0ffee", Stick));
    }

    private object? Scalar(string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
