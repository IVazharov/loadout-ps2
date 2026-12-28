using System.Text.Json;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Microsoft.Data.Sqlite;

namespace Loadout.Persistence;

/// <summary>
/// A save's backup on this PC: its <c>.psu</c> <paramref name="File"/> (full path), the save's <paramref name="Folder"/> on
/// the card (its bytes one character each), the save row's <paramref name="Title"/>, the disc ID in the folder's name,
/// <see cref="SaveContent.ContentHash"/>, when the game saved it (<paramref name="Saved"/>, UTC) and when the backup was
/// made, the card it came from, the files' sizes together (<paramref name="Bytes"/>), the KB it takes on a card
/// (<see cref="CardRoom.SaveKb(SaveContent)"/>) and the <c>.psu</c>'s own size. <paramref name="IsFirst"/> marks the first
/// backup of the save from that card, which is never trimmed. <paramref name="Usable"/> is false for a backup whose file no
/// longer holds the save it recorded (<see cref="SaveBackups.Of"/>), which isn't offered for Restore.
/// <see cref="Incomplete"/> marks a backup of a save known to be incomplete.
/// </summary>
public sealed record SaveBackupRecord(
    string File,
    string Folder,
    string Title,
    DiscId? Disc,
    string ContentHash,
    DateTime Saved,
    DateTimeOffset Made,
    CardSource Source,
    long Bytes,
    int Kb,
    long FileSize,
    bool IsFirst,
    bool Usable)
{
    /// <summary>
    /// True for a backup of a save Loadout knows is incomplete, what a copy to a memory card left when it was cut short:
    /// never offered to go back on a card, never counted among the newest 5 a new backup keeps, nor the first.
    /// </summary>
    public bool Incomplete { get; init; }

    /// <summary>
    /// True for a backup the user keeps for good: never deleted by
    /// the trim, nor counted among the newest 5 it keeps, until the user stops keeping it or deletes it.
    /// </summary>
    public bool Kept { get; init; }
}

/// <summary>Why a whole card was backed up: its item on the tab adds " before formatting" and the like.</summary>
public enum WholeCardReason
{
    /// <summary>Back up of the whole card, or a file without a record.</summary>
    Asked,

    BeforeFormat,

    /// <summary>Before Give memory cards… replaced it.</summary>
    BeforeGiveMemoryCards,

    /// <summary>The card as it was before a change that didn't finish.</summary>
    CutChange,

    /// <summary>Before an install replaced it (rows kept before this value say <see cref="BeforeGiveMemoryCards"/>).</summary>
    BeforeInstall,

    /// <summary>Before Delete this card… deleted it.</summary>
    BeforeDelete,
}

/// <summary>
/// A backup of a whole card: its file (a <c>.ps2</c> with ECC, or a <c>.bin</c> as it was for a file that isn't a card), the
/// card's name when it was made, its saves, why it was made, the card it came from, and the card job whose backup it was.
/// </summary>
public sealed record WholeCardRecord(string File, string CardName, DateTimeOffset Made, int Saves, WholeCardReason Reason, CardSource Source, long? JobId)
{
    /// <summary>True for the raw file of a card, a <c>.bin</c>, kept as it was: unless it reads as a card all the same, its saves can't be listed.</summary>
    public bool IsRaw => Path.GetExtension(File).Equals(".bin", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True for a card that can't be told to hold nothing though it lists no save, as its check fails or its top folder doesn't
    /// read (<see cref="CardRead.Unlisted"/>): the backup may be the only copy of its saves.
    /// </summary>
    public bool Unlisted { get; init; }

    /// <summary>How many saves the list and the heading say it has; null where that can't be told (<see cref="IsRaw"/>, <see cref="Unlisted"/>).</summary>
    public int? SavesShown => Saves == 0 && (IsRaw || Unlisted) ? null : Saves;

    /// <summary>
    /// The SHA-256 (lower-case hex) of the card as it was where it was read, before its backup's ECC was added, by which Put it
    /// back… proves what it writes; null for a backup recorded before 0.12.0-dev.251, or found without a record.
    /// </summary>
    public string? ImageHash { get; init; }

    /// <summary>
    /// For OPL's card on the PS2's hard disk that Delete this card… backed up: who used it and the lines of their settings that
    /// named it, which Put it back… puts back; null for the others, and for one recorded before 0.12.0-dev.251.
    /// </summary>
    public OplCardUsedBy? UsedBy { get; init; }
}

/// <summary>What a card job does.</summary>
public enum CardJobKind
{
    /// <summary>Writes OPL's game card on the PS2's hard disk anew.</summary>
    WriteOplHdd,

    /// <summary>Writes the pages of a card on a drive in place.</summary>
    WriteDrive,

    /// <summary>Writes a save to a memory card in the PS2.</summary>
    WriteRealCard,

    /// <summary>Deletes a save from a memory card in the PS2.</summary>
    DeleteRealCard,

    /// <summary>Formats a memory card in the PS2.</summary>
    FormatRealCard,

    /// <summary>Deletes OPL's game card on the PS2's hard disk, and its line in the settings of the games that name it.</summary>
    DeleteOplHdd,
}

/// <summary>
/// The record of a write to a card, kept until it is done, so a write cut short is put right when the card is seen again.
/// On a memory card in the PS2 there is one for each save: its <paramref name="Folder"/> and <paramref name="Title"/>,
/// whether it replaces one, the replaced or deleted save's backup (<paramref name="BackupFile"/>), the files being written,
/// and the names in the card's top folder at that write (<paramref name="CardFolders"/>); a save's write record also keeps
/// the save's <see cref="SaveContent.ContentHash"/> as its <paramref name="NewHash"/> (modes and times left out), and no
/// <paramref name="OldHash"/>. A card image's record leaves those empty, and keeps the image's SHA-256 before and after
/// (lower-case hex) and its own raw backup of the card.
/// <paramref name="CardName"/> is the card's file name for a card image. <paramref name="Id"/> is given by
/// <see cref="CardJobs.Open"/>.
/// </summary>
public sealed record CardJobRecord(
    long Id,
    CardJobKind Kind,
    CardSource Source,
    string CardName,
    string Folder,
    string Title,
    bool Replacing,
    string? OldHash,
    string? NewHash,
    string? BackupFile,
    IReadOnlyList<(string Name, long Size)> Files,
    IReadOnlyList<string> CardFolders,
    DateTimeOffset Started)
{
    /// <summary>True for a save Restore… writes, so a write cut short is asked of as a restore.</summary>
    public bool Restores { get; init; }

    /// <summary>
    /// The times a save's write gives its entries, the folder's own under the empty name, UTC; null for a record that doesn't
    /// keep them. A write found whole after a cut that came before its times were set gets them then (J7).
    /// </summary>
    public IReadOnlyList<(string Name, DateTime Created, DateTime Modified)>? Times { get; init; }

    /// <summary>
    /// The card's other top folders with their modified times (UTC) as a save's write saw them, those the job changed itself
    /// left out; null for a record that doesn't keep them. The times of a write found whole after a cut are set only on a card
    /// that still has each of them so: folder names alone don't prove the card.
    /// </summary>
    public IReadOnlyList<(string Name, DateTime Modified)>? CardTimes { get; init; }

    /// <summary>
    /// The SHA-256 (lower-case hex) of each file a save's write writes, by name; null for a record that doesn't keep them. The
    /// put-right takes a folder for the cut's remnant only when its files are the write's own by these, but for one file
    /// under way, shorter than the write's.
    /// </summary>
    public IReadOnlyList<(string Name, string Hash)>? FileHashes { get; init; }

    /// <summary>
    /// Each size below its own that a cut may leave a file of the write at (<see cref="Bay.BayWire.CardFileCuts"/>), by the
    /// file's name, with the SHA-256 (lower-case hex) of so much of it; null for a record that doesn't keep them (one made
    /// before 0.12.0-dev.235). The put-right takes a shorter file for the one under way only by these, as a game may save a
    /// shorter one in place.
    /// </summary>
    public IReadOnlyList<(string Name, long Length, string Hash)>? FileCuts { get; init; }

    /// <summary>
    /// The save's folder on the card as listed (each file's name, size and time, as <see cref="CardJobs.NoteListing"/> keeps
    /// it) when the put-right of a record that waits last noted what it holds as incomplete; null until then. While the folder
    /// lists the same, the put-right doesn't read it again.
    /// </summary>
    public string? NotedListing { get; init; }

    /// <summary>
    /// How the job saw its change of a memory card end while the record stayed (<see cref="CardJobs.NoteEnded"/>), for what the
    /// next Connect says cut it short; <see cref="CardJobEnd.NotKnown"/> also for a job recorded before this was kept.
    /// </summary>
    public CardJobEnd Ended { get; init; }

    /// <summary>
    /// For a delete of OPL's card on the hard disk (<see cref="CardJobKind.DeleteOplHdd"/>): the settings files that named it as
    /// the delete began, with the slots and the installed games' titles, whose lines for it are taken out once it is gone, also
    /// at the next Connect; its <see cref="OldHash"/> is the card's, and its <see cref="BackupFile"/> the whole-card backup made
    /// first (null for an empty card). Empty for the others.
    /// </summary>
    public IReadOnlyList<OplCardNamed> NamedBy { get; init; } = [];
}

/// <summary>How a job saw its change of a memory card end (<see cref="CardJobRecord.Ended"/>).</summary>
public enum CardJobEnd
{
    /// <summary>Not seen: the PS2 went off, the connection was lost or the card was taken out, and nothing tells which.</summary>
    NotKnown = 0,

    /// <summary>The card was taken out of the PS2, or another was put in.</summary>
    TakenOut = 1,

    /// <summary>The card, still in its slot, or Loadout Bay answered with an error.</summary>
    Failed = 2,
}

/// <summary>
/// What Loadout knows of one PS2, by its console key: the address it was last seen at and when, the answer to "Back up this
/// PS2's saves at each Connect?" (null until given), and what the last automatic backup saw: Loadout Bay's start, each slot's
/// card sign, and when it ran. The empty key holds an answer given in Settings before any PS2 was met.
/// </summary>
public sealed record ConsoleAnswer(
    string ConsoleKey,
    string Host,
    DateTimeOffset? LastSeen,
    bool? AutoBackup,
    string? BayStarted,
    string? Card1Sign,
    string? Card2Sign,
    DateTimeOffset? LastRun);

/// <summary>
/// The records of Backups on this PC in the app's SQLite file: each save's backup, each whole card's, the card jobs under
/// way, and each PS2's answer. A backup's file is kept by its full path, case aside. <see cref="SaveBackups"/> and
/// <see cref="CardJobs"/> keep the files; the PS2s' rows are this store's alone. Times are kept to the tick and come back in
/// this PC's time. The console's key is a SHA-256, never its ID.
/// </summary>
public sealed class SaveBackupStore
{
    private const string SourceColumns = "source_kind, source_key, source_name, source_stem, source_sentence";

    private const string BackupColumns =
        "file, folder, title, disc_id, content_hash, saved, made, " + SourceColumns + ", bytes, kb, file_size, is_first";

    private const string WholeCardColumns = "file, card_name, made, saves, reason, " + SourceColumns + ", job_id";

    private const string JobColumns =
        "id, kind, " + SourceColumns + ", card_name, folder, title, replacing, old_hash, new_hash, backup_file, files, card_folders, started, restores, times, card_times, file_hashes, noted_listing, file_cuts, taken_out, named_by";

    private const string AnswerColumns = "console_key, host, last_seen, auto_backup, bay_started, card1, card2, last_auto";

    private readonly string _connectionString;

    public SaveBackupStore(string databasePath)
    {
        _connectionString = SqliteFile.Prepare(
            databasePath,
            """
            CREATE TABLE IF NOT EXISTS save_backups (
                file TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
                folder TEXT NOT NULL,
                title TEXT NOT NULL,
                disc_id TEXT NULL,
                content_hash TEXT NOT NULL,
                saved INTEGER NOT NULL,
                made INTEGER NOT NULL,
                source_kind TEXT NOT NULL,
                source_key TEXT NOT NULL,
                source_name TEXT NOT NULL,
                source_stem TEXT NOT NULL,
                source_sentence TEXT NOT NULL,
                bytes INTEGER NOT NULL,
                kb INTEGER NOT NULL,
                file_size INTEGER NOT NULL,
                is_first INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS whole_cards (
                file TEXT NOT NULL PRIMARY KEY COLLATE NOCASE,
                card_name TEXT NOT NULL,
                made INTEGER NOT NULL,
                saves INTEGER NOT NULL,
                reason TEXT NOT NULL,
                source_kind TEXT NOT NULL,
                source_key TEXT NOT NULL,
                source_name TEXT NOT NULL,
                source_stem TEXT NOT NULL,
                source_sentence TEXT NOT NULL,
                job_id INTEGER NULL
            );
            CREATE TABLE IF NOT EXISTS card_jobs (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                kind TEXT NOT NULL,
                source_kind TEXT NOT NULL,
                source_key TEXT NOT NULL,
                source_name TEXT NOT NULL,
                source_stem TEXT NOT NULL,
                source_sentence TEXT NOT NULL,
                card_name TEXT NOT NULL,
                folder TEXT NOT NULL,
                title TEXT NOT NULL,
                replacing INTEGER NOT NULL,
                old_hash TEXT NULL,
                new_hash TEXT NULL,
                backup_file TEXT NULL,
                files TEXT NOT NULL,
                card_folders TEXT NOT NULL,
                started INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS incomplete_saves (
                content_hash TEXT NOT NULL PRIMARY KEY,
                folder TEXT NOT NULL,
                marked INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS console_answers (
                console_key TEXT NOT NULL PRIMARY KEY,
                host TEXT NOT NULL,
                last_seen INTEGER NULL,
                auto_backup INTEGER NULL,
                bay_started TEXT NULL,
                card1 TEXT NULL,
                card2 TEXT NULL,
                last_auto INTEGER NULL
            );
            """);

        // A whole card's file size, so a record follows only its own file when the saves folder moved; null for one recorded
        // before it was kept, which then follows none.
        using var connection = SqliteFile.Open(_connectionString);
        SqliteFile.AddColumnIfMissing(connection, "whole_cards", "file_size", "INTEGER NULL");

        // Whether a whole card's check failed with no save listed; one recorded before it was kept is told by its read alone.
        SqliteFile.AddColumnIfMissing(connection, "whole_cards", "unlisted", "INTEGER NOT NULL DEFAULT 0");

        // The SHA-256 of a whole card as it was read, and for one Delete this card… backed up, who used it, for Put it back… on the
        // backup itself; none for one recorded before.
        SqliteFile.AddColumnIfMissing(connection, "whole_cards", "image_hash", "TEXT NULL");
        SqliteFile.AddColumnIfMissing(connection, "whole_cards", "used_by", "TEXT NULL");

        // The title a save noted as incomplete had, as its own icon.sys may be gone; none for one noted before.
        SqliteFile.AddColumnIfMissing(connection, "incomplete_saves", "title", "TEXT NULL");

        // Whether the user keeps a save's backup for good; none of those recorded before it could be.
        SqliteFile.AddColumnIfMissing(connection, "save_backups", "kept", "INTEGER NOT NULL DEFAULT 0");

        // Whether a save's write is a restore, and the times it gives the save (J3, J7); none for a job recorded before.
        SqliteFile.AddColumnIfMissing(connection, "card_jobs", "restores", "INTEGER NOT NULL DEFAULT 0");
        SqliteFile.AddColumnIfMissing(connection, "card_jobs", "times", "TEXT NULL");
        SqliteFile.AddColumnIfMissing(connection, "card_jobs", "card_times", "TEXT NULL");

        // The SHA-256 of each file a save's write writes; none for a job recorded before.
        SqliteFile.AddColumnIfMissing(connection, "card_jobs", "file_hashes", "TEXT NULL");

        // The save's folder as listed when a record that waits noted it as incomplete; none until then.
        SqliteFile.AddColumnIfMissing(connection, "card_jobs", "noted_listing", "TEXT NULL");

        // The sizes a cut may leave each of those files at, with the SHA-256 of so much of it;
        // none for a job recorded before.
        SqliteFile.AddColumnIfMissing(connection, "card_jobs", "file_cuts", "TEXT NULL");

        // Whether the card was taken out under the job; not known for one recorded before.
        SqliteFile.AddColumnIfMissing(connection, "card_jobs", "taken_out", "INTEGER NOT NULL DEFAULT 0");

        // The settings files that name an OPL card being deleted; none for a job of any other kind.
        SqliteFile.AddColumnIfMissing(connection, "card_jobs", "named_by", "TEXT NULL");

        // A PS2's name, from the second one on, and whether Forget took it out of the list; no PS2 met before either was kept has one.
        SqliteFile.AddColumnIfMissing(connection, "console_answers", "name", "TEXT NULL");
        SqliteFile.AddColumnIfMissing(connection, "console_answers", "forgotten", "INTEGER NOT NULL DEFAULT 0");
    }

    /// <summary>
    /// Notes a Connect to the PS2 with this console key at <paramref name="host"/>: the address of the newest Connect is
    /// kept. The first PS2 met after an answer was given in Settings with no PS2 known takes that answer over, when it has
    /// none of its own, and the answer given ahead is cleared, so only one PS2 ever takes it. One that was forgotten is listed
    /// again, with the name it had where no other has it by then.
    /// </summary>
    public void Seen(string consoleKey, string host, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(consoleKey);
        ArgumentNullException.ThrowIfNull(host);
        using var connection = SqliteFile.Open(_connectionString);
        using var transaction = connection.BeginTransaction(deferred: false);
        Seen(connection, transaction, consoleKey, host, now);
        transaction.Commit();
    }

    private static void Seen(SqliteConnection connection, SqliteTransaction transaction, string consoleKey, string host, DateTimeOffset now)
    {
        var ahead = Answers(connection, transaction, string.Empty).FirstOrDefault()?.AutoBackup;
        var known = Answers(connection, transaction, consoleKey).FirstOrDefault();
        if (known is null)
        {
            Run(
                connection,
                transaction,
                "INSERT INTO console_answers (console_key, host, last_seen, auto_backup) VALUES ($key, $host, $seen, $answer);",
                consoleKey,
                parameters =>
                {
                    parameters.AddWithValue("$host", host);
                    parameters.AddWithValue("$seen", now.UtcTicks);
                    parameters.AddWithValue("$answer", Flag(ahead));
                });
        }
        else
        {
            if (known.LastSeen is null || known.LastSeen <= now)
            {
                Run(
                    connection,
                    transaction,
                    "UPDATE console_answers SET host = $host, last_seen = $seen WHERE console_key = $key;",
                    consoleKey,
                    parameters =>
                    {
                        parameters.AddWithValue("$host", host);
                        parameters.AddWithValue("$seen", now.UtcTicks);
                    });
            }

            if (known.AutoBackup is null && ahead is not null)
            {
                Run(
                    connection,
                    transaction,
                    "UPDATE console_answers SET auto_backup = $answer WHERE console_key = $key;",
                    consoleKey,
                    parameters => parameters.AddWithValue("$answer", Flag(ahead)));
            }
        }

        Run(connection, transaction, "DELETE FROM console_answers WHERE console_key = $key;", string.Empty, _ => { });
        var met = Ps2s(connection, transaction);
        if (met.FirstOrDefault(ps2 => ps2.Is(consoleKey)) is { Forgotten: true } back)
        {
            Run(
                connection,
                transaction,
                "UPDATE console_answers SET forgotten = 0, name = $name WHERE console_key = $key;",
                consoleKey,
                parameters => parameters.AddWithValue("$name", Ps2Names.Taken(back.Name, met, consoleKey) is null ? (object?)back.Name ?? DBNull.Value : DBNull.Value));
        }
    }

    /// <summary>
    /// Every PS2 Loadout has connected to, in the order it met them, also those it forgot (<see cref="ForgetPs2"/>). From the second one
    /// listed on, each has a name: one that has none, as each of a database from before, is given "PS2 1", "PS2 2", ... here.
    /// </summary>
    public IReadOnlyList<KnownPs2> Ps2s()
    {
        using var connection = SqliteFile.Open(_connectionString);
        var met = Ps2s(connection, null);
        if (!Unnamed(met))
        {
            return met;
        }

        using var transaction = connection.BeginTransaction(deferred: false);
        NameThem(connection, transaction);
        met = Ps2s(connection, transaction);
        transaction.Commit();
        return met;
    }

    /// <summary>
    /// Lists the PS2 with this console key, which answered at <paramref name="host"/> and which the person called
    /// <paramref name="name"/>: Loadout has met it from now on. False, and nothing kept, when another one listed has that name, or it is
    /// none (<see cref="Ps2Names"/>). One listed already keeps its name.
    /// </summary>
    public bool AddPs2(string consoleKey, string host, string name, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(consoleKey);
        ArgumentNullException.ThrowIfNull(host);
        using var connection = SqliteFile.Open(_connectionString);
        using var transaction = connection.BeginTransaction(deferred: false);
        var met = Ps2s(connection, transaction);
        var listed = met.FirstOrDefault(ps2 => ps2.Is(consoleKey)) is { Forgotten: false, Name: not null };
        if (!listed && (Ps2Names.Clean(name).Length == 0 || Ps2Names.Taken(name, met, consoleKey) is not null))
        {
            return false;
        }

        Seen(connection, transaction, consoleKey, host, now);
        if (!listed)
        {
            SetName(connection, transaction, consoleKey, Ps2Names.Clean(name));
        }

        NameThem(connection, transaction);
        transaction.Commit();
        return true;
    }

    /// <summary>Gives a listed PS2 another name; false, and nothing changed, when another one listed has it, or it is none.</summary>
    public bool RenamePs2(string consoleKey, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(consoleKey);
        using var connection = SqliteFile.Open(_connectionString);
        using var transaction = connection.BeginTransaction(deferred: false);
        var met = Ps2s(connection, transaction);
        if (Ps2Names.Clean(name).Length == 0 || Ps2Names.Taken(name, met, consoleKey) is not null || !met.Any(ps2 => ps2.Is(consoleKey) && !ps2.Forgotten))
        {
            return false;
        }

        SetName(connection, transaction, consoleKey, Ps2Names.Clean(name));
        transaction.Commit();
        return true;
    }

    /// <summary>
    /// Takes a PS2 out of the list: a mark, no more. Its row stays, with its name and its answers, and so does every record and file of it;
    /// the next Connect to it lists it again (<see cref="Seen(string, string, DateTimeOffset)"/>).
    /// </summary>
    public void ForgetPs2(string consoleKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(consoleKey);
        Execute("UPDATE console_answers SET forgotten = 1 WHERE console_key = $key;", parameters => parameters.AddWithValue("$key", consoleKey));
    }

    // Two listed or more, one of them without a name.
    private static bool Unnamed(IReadOnlyList<KnownPs2> met) => met.Count(ps2 => !ps2.Forgotten) > 1 && met.Any(ps2 => ps2 is { Forgotten: false, Name: null });

    private static void NameThem(SqliteConnection connection, SqliteTransaction transaction)
    {
        var met = Ps2s(connection, transaction);
        if (!Unnamed(met))
        {
            return;
        }

        var names = met.Where(ps2 => !ps2.Forgotten).Select(ps2 => ps2.Name).ToList();
        foreach (var ps2 in met.Where(ps2 => ps2 is { Forgotten: false, Name: null }))
        {
            names.Add(Ps2Names.Next(names));
            SetName(connection, transaction, ps2.Key, names[^1]!);
        }
    }

    private static void SetName(SqliteConnection connection, SqliteTransaction transaction, string consoleKey, string name) =>
        Run(connection, transaction, "UPDATE console_answers SET name = $name WHERE console_key = $key;", consoleKey, parameters => parameters.AddWithValue("$name", name));

    private static List<KnownPs2> Ps2s(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "SELECT console_key, host, last_seen, name, forgotten FROM console_answers WHERE console_key <> '' AND last_seen IS NOT NULL ORDER BY rowid;";
        using var reader = command.ExecuteReader();
        var met = new List<KnownPs2>();
        while (reader.Read())
        {
            met.Add(new KnownPs2(
                reader.GetString(0),
                reader.GetString(1),
                Time(reader.GetInt64(2)),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetInt32(4) != 0));
        }

        return met;
    }

    /// <summary>What Loadout knows of the PS2 with this console key, or null; the empty key gives an answer given ahead.</summary>
    public ConsoleAnswer? Answer(string consoleKey)
    {
        ArgumentNullException.ThrowIfNull(consoleKey);
        using var connection = SqliteFile.Open(_connectionString);
        return Answers(connection, null, consoleKey).FirstOrDefault();
    }

    /// <summary>The PS2 Loadout connected to last, or null before it has met one.</summary>
    public ConsoleAnswer? LastConnected()
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT {AnswerColumns} FROM console_answers WHERE console_key <> '' AND last_seen IS NOT NULL ORDER BY last_seen DESC, rowid DESC LIMIT 1;";
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadAnswer(reader) : null;
    }

    /// <summary>
    /// Keeps the answer to "Back up this PS2's saves at each Connect?" for the PS2 with this console key; with the empty key,
    /// an answer given before any PS2 was met, which the first one met takes over (<see cref="Seen"/>).
    /// </summary>
    public void SetAnswer(string consoleKey, bool autoBackup)
    {
        ArgumentNullException.ThrowIfNull(consoleKey);
        SqliteFile.Upsert(
            _connectionString,
            "UPDATE console_answers SET auto_backup = $answer WHERE console_key = $key;",
            "INSERT INTO console_answers (console_key, host, auto_backup) VALUES ($key, '', $answer);",
            parameters =>
            {
                parameters.AddWithValue("$key", consoleKey);
                parameters.AddWithValue("$answer", autoBackup ? 1 : 0);
            });
    }

    /// <summary>
    /// Keeps what the automatic backup of the PS2 with this console key saw once it finished: Loadout Bay's start, each slot's
    /// card sign (null for one it couldn't tell) and when it ran, in place of the last run's; a PS2 not seen yet gets a row
    /// with no address.
    /// </summary>
    internal void Ran(string consoleKey, string? bayStarted, string? card1Sign, string? card2Sign, DateTimeOffset at)
    {
        ArgumentException.ThrowIfNullOrEmpty(consoleKey);
        SqliteFile.Upsert(
            _connectionString,
            "UPDATE console_answers SET bay_started = $started, card1 = $card1, card2 = $card2, last_auto = $at WHERE console_key = $key;",
            "INSERT INTO console_answers (console_key, host, bay_started, card1, card2, last_auto) VALUES ($key, '', $started, $card1, $card2, $at);",
            parameters =>
            {
                parameters.AddWithValue("$key", consoleKey);
                parameters.AddWithValue("$started", (object?)bayStarted ?? DBNull.Value);
                parameters.AddWithValue("$card1", (object?)card1Sign ?? DBNull.Value);
                parameters.AddWithValue("$card2", (object?)card2Sign ?? DBNull.Value);
                parameters.AddWithValue("$at", at.UtcTicks);
            });
    }

    /// <summary>Every save's backup recorded, newest first; of two made at the same time, the one recorded later first.</summary>
    internal IReadOnlyList<SaveBackupRecord> Backups()
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText =
            $"SELECT {BackupColumns}, content_hash IN (SELECT content_hash FROM incomplete_saves), kept FROM save_backups ORDER BY made DESC, rowid DESC;";
        using var reader = command.ExecuteReader();
        var backups = new List<SaveBackupRecord>();
        while (reader.Read())
        {
            backups.Add(new SaveBackupRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                !reader.IsDBNull(3) && DiscId.TryParse(reader.GetString(3), out var disc) ? disc : null,
                reader.GetString(4),
                new DateTime(reader.GetInt64(5), DateTimeKind.Utc),
                Time(reader.GetInt64(6)),
                ReadSource(reader, 7),
                reader.GetInt64(12),
                reader.GetInt32(13),
                reader.GetInt64(14),
                reader.GetInt32(15) != 0,
                Usable: true)
            {
                // A folder with nothing in it is never a whole save, also one recorded before.
                Incomplete = reader.GetInt64(16) != 0 || string.Equals(reader.GetString(4), SaveContent.EmptyHash, StringComparison.OrdinalIgnoreCase),
                Kept = reader.GetInt64(17) != 0,
            });
        }

        return backups;
    }

    /// <summary>
    /// Notes that a save of these contents (<see cref="SaveContent.ContentHash"/>) is known to be incomplete: what a copy to a
    /// memory card left when it was cut short. Noted once; never taken back.
    /// </summary>
    internal void MarkIncomplete(string contentHash, string folder, DateTimeOffset at, string? title = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(contentHash);
        ArgumentNullException.ThrowIfNull(folder);
        SqliteFile.Upsert(
            _connectionString,
            "UPDATE incomplete_saves SET title = coalesce(title, $title) WHERE content_hash = $hash;",
            "INSERT INTO incomplete_saves (content_hash, folder, marked, title) VALUES ($hash, $folder, $at, $title);",
            parameters =>
            {
                parameters.AddWithValue("$hash", contentHash);
                parameters.AddWithValue("$folder", folder);
                parameters.AddWithValue("$at", at.UtcTicks);
                parameters.AddWithValue("$title", (object?)title ?? DBNull.Value);
            });
    }

    /// <summary>Every save noted as incomplete (<see cref="MarkIncomplete"/>).</summary>
    internal IReadOnlyList<IncompleteNote> IncompleteNotes()
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT content_hash, folder, title FROM incomplete_saves;";
        using var reader = command.ExecuteReader();
        var notes = new List<IncompleteNote>();
        while (reader.Read())
        {
            notes.Add(new IncompleteNote(reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
        }

        return notes;
    }

    /// <summary>True when a save of these contents is known to be incomplete (<see cref="MarkIncomplete"/>).</summary>
    internal bool IsIncomplete(string contentHash)
    {
        ArgumentNullException.ThrowIfNull(contentHash);
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM incomplete_saves WHERE content_hash = $hash;";
        command.Parameters.AddWithValue("$hash", contentHash);
        return command.ExecuteScalar() is long count && count > 0;
    }

    /// <summary>True when a save of this folder, whichever its contents, was ever noted as incomplete (<see cref="MarkIncomplete"/>).</summary>
    internal bool HasIncomplete(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM incomplete_saves WHERE folder = $folder;";
        command.Parameters.AddWithValue("$folder", folder);
        return command.ExecuteScalar() is long count && count > 0;
    }

    /// <summary>
    /// Records a save's backup, in place of a record that names the same file already (one whose file was gone, or a file a
    /// listing recorded meanwhile as from a card Loadout doesn't know).
    /// </summary>
    internal void AddBackup(SaveBackupRecord backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        Execute(
            $"""
            DELETE FROM save_backups WHERE file = $file;
            INSERT INTO save_backups ({BackupColumns}) VALUES ({BackupValues});
            """,
            parameters => BindBackup(parameters, backup));
    }

    /// <summary>
    /// Records a file a listing found without a record, unless a record names it already (one another call made meanwhile),
    /// which stays. True when it was recorded.
    /// </summary>
    internal bool AddStrayBackup(SaveBackupRecord backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        return Execute($"INSERT OR IGNORE INTO save_backups ({BackupColumns}) VALUES ({BackupValues});", parameters => BindBackup(parameters, backup)) == 1;
    }

    /// <summary>Marks a backup as kept for good, or no more (<see cref="SaveBackupRecord.Kept"/>); false when no record names the file.</summary>
    internal bool KeepBackup(string file, bool keep) => Execute(
        "UPDATE save_backups SET kept = $kept WHERE file = $file;",
        parameters =>
        {
            parameters.AddWithValue("$file", file);
            parameters.AddWithValue("$kept", keep ? 1 : 0);
        }) == 1;

    /// <summary>
    /// Makes a save's backup the newest of that save's backups: a backup made again would hold the
    /// same, so its record's time moves to <paramref name="at"/>, or just past the newest of that save's records when that is
    /// later; the file, its name and its marks stay. False when no record names the file any more (another Loadout's trim).
    /// </summary>
    internal bool TouchBackup(string file, string folder, DateTimeOffset at) => Execute(
        "UPDATE save_backups SET made = MAX($at, (SELECT MAX(made) + 1 FROM save_backups WHERE folder = $folder)) WHERE file = $file;",
        parameters =>
        {
            parameters.AddWithValue("$file", file);
            parameters.AddWithValue("$folder", folder);
            parameters.AddWithValue("$at", at.UtcTicks);
        }) == 1;

    /// <summary>
    /// Removes the record of a backup the trim deletes, unless the user keeps it for good as the records say now, or it was made
    /// the newest since the trim listed it (<see cref="TouchBackup"/>, in another Loadout too), in one statement, so a keep or a
    /// touch elsewhere comes before it or finds no record. True when it was removed, and only then may the file go.
    /// </summary>
    internal bool TrimBackup(string file, DateTimeOffset made) => Execute(
        "DELETE FROM save_backups WHERE file = $file AND kept = 0 AND made = $made;",
        parameters =>
        {
            parameters.AddWithValue("$file", file);
            parameters.AddWithValue("$made", made.UtcTicks);
        }) == 1;

    internal void RemoveBackup(string file) => Execute("DELETE FROM save_backups WHERE file = $file;", parameters => parameters.AddWithValue("$file", file));

    /// <summary>
    /// Points a save's backup, and a card job that names it, at the file's new place, in place of a record there already (a
    /// file without one, recorded while this one was being looked for). With no record at the old place, as when another
    /// Loadout moved it a moment before, the one at the new place is that record, and stays.
    /// </summary>
    internal void MoveBackup(string from, string to) => Execute(
        """
        DELETE FROM save_backups WHERE file = $to AND file <> $from AND EXISTS (SELECT 1 FROM save_backups WHERE file = $from);
        UPDATE save_backups SET file = $to WHERE file = $from;
        UPDATE card_jobs SET backup_file = $to WHERE backup_file = $from COLLATE NOCASE;
        """,
        parameters =>
        {
            parameters.AddWithValue("$from", from);
            parameters.AddWithValue("$to", to);
        });

    /// <summary>Every whole card's backup recorded, newest first; of two made at the same time, the one recorded later first.</summary>
    internal IReadOnlyList<WholeCardRecord> WholeCards()
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {WholeCardColumns}, unlisted, image_hash, used_by FROM whole_cards ORDER BY made DESC, rowid DESC;";
        using var reader = command.ExecuteReader();
        var cards = new List<WholeCardRecord>();
        while (reader.Read())
        {
            cards.Add(new WholeCardRecord(
                reader.GetString(0),
                reader.GetString(1),
                Time(reader.GetInt64(2)),
                reader.GetInt32(3),
                Enum.TryParse<WholeCardReason>(reader.GetString(4), out var reason) && Enum.IsDefined(reason) ? reason : WholeCardReason.Asked,
                ReadSource(reader, 5),
                reader.IsDBNull(10) ? null : reader.GetInt64(10))
            {
                Unlisted = reader.GetInt64(11) != 0,
                ImageHash = reader.IsDBNull(12) ? null : reader.GetString(12),
                UsedBy = reader.IsDBNull(13) ? null : ReadUsedBy(reader.GetString(13)),
            });
        }

        return cards;
    }

    /// <summary>Records a whole card's backup and its file's size, in place of a record that names the same file already.</summary>
    internal void AddWholeCard(WholeCardRecord card, long fileSize)
    {
        ArgumentNullException.ThrowIfNull(card);
        Execute(
            $"""
            DELETE FROM whole_cards WHERE file = $file;
            INSERT INTO whole_cards ({WholeCardColumns}, file_size, unlisted, image_hash, used_by) VALUES ({WholeCardValues}, $unlisted, $imageHash, $usedBy);
            """,
            parameters => BindWholeCard(parameters, card, fileSize));
    }

    /// <summary>Records a whole card a listing found without a record, unless a record names it already, which stays. True when it was recorded.</summary>
    internal bool AddStrayWholeCard(WholeCardRecord card, long fileSize)
    {
        ArgumentNullException.ThrowIfNull(card);
        return Execute(
            $"INSERT OR IGNORE INTO whole_cards ({WholeCardColumns}, file_size, unlisted, image_hash, used_by) VALUES ({WholeCardValues}, $unlisted, $imageHash, $usedBy);",
            parameters => BindWholeCard(parameters, card, fileSize)) == 1;
    }

    /// <summary>The size a whole card's file had when it was recorded; null for none recorded.</summary>
    internal long? WholeCardSize(string file)
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT file_size FROM whole_cards WHERE file = $file;";
        command.Parameters.AddWithValue("$file", file);
        return command.ExecuteScalar() is long size ? size : null;
    }

    /// <summary>
    /// A whole card's backup whose card is on the PS2 again as it holds it (Put it back): it is a backup of that card as any
    /// other, no longer the only copy of one that was deleted.
    /// </summary>
    internal void WholeCardIsBack(string file) => Execute(
        "UPDATE whole_cards SET reason = $reason WHERE file = $file;",
        parameters =>
        {
            parameters.AddWithValue("$file", file);
            parameters.AddWithValue("$reason", nameof(WholeCardReason.Asked));
        });

    internal void RemoveWholeCard(string file) => Execute("DELETE FROM whole_cards WHERE file = $file;", parameters => parameters.AddWithValue("$file", file));

    /// <summary>
    /// Points a whole card's backup, and a card job that names it (a format's), at the file's new place, in place of a record
    /// there already, as <see cref="MoveBackup"/> does.
    /// </summary>
    internal void MoveWholeCard(string from, string to) => Execute(
        """
        DELETE FROM whole_cards WHERE file = $to AND file <> $from AND EXISTS (SELECT 1 FROM whole_cards WHERE file = $from);
        UPDATE whole_cards SET file = $to WHERE file = $from;
        UPDATE card_jobs SET backup_file = $to WHERE backup_file = $from COLLATE NOCASE;
        """,
        parameters =>
        {
            parameters.AddWithValue("$from", from);
            parameters.AddWithValue("$to", to);
        });

    /// <summary>Records a card job, its <see cref="CardJobRecord.Id"/> left aside, and gives the id it gets.</summary>
    internal long AddJob(CardJobRecord job)
    {
        ArgumentNullException.ThrowIfNull(job);
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText =
            $"""
            INSERT INTO card_jobs (kind, {SourceColumns}, card_name, folder, title, replacing, old_hash, new_hash, backup_file, files, card_folders, started, restores, times, card_times, file_hashes, file_cuts, named_by)
            VALUES ($kind, {SourceValues}, $card, $folder, $title, $replacing, $old, $new, $backup, $files, $folders, $started, $restores, $times, $cardTimes, $hashes, $cuts, $namedBy);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$kind", job.Kind.ToString());
        BindSource(command.Parameters, job.Source);
        command.Parameters.AddWithValue("$card", job.CardName);
        command.Parameters.AddWithValue("$folder", job.Folder);
        command.Parameters.AddWithValue("$title", job.Title);
        command.Parameters.AddWithValue("$replacing", job.Replacing ? 1 : 0);
        command.Parameters.AddWithValue("$old", (object?)job.OldHash ?? DBNull.Value);
        command.Parameters.AddWithValue("$new", (object?)job.NewHash ?? DBNull.Value);
        command.Parameters.AddWithValue("$backup", (object?)job.BackupFile ?? DBNull.Value);
        command.Parameters.AddWithValue("$files", JsonSerializer.Serialize(job.Files.Select(file => new JobFile(file.Name, file.Size))));
        command.Parameters.AddWithValue("$folders", JsonSerializer.Serialize(job.CardFolders));
        command.Parameters.AddWithValue("$started", job.Started.UtcTicks);
        command.Parameters.AddWithValue("$restores", job.Restores ? 1 : 0);
        command.Parameters.AddWithValue(
            "$times",
            job.Times is { } times ? JsonSerializer.Serialize(times.Select(time => new JobTime(time.Name, time.Created.Ticks, time.Modified.Ticks))) : DBNull.Value);
        command.Parameters.AddWithValue(
            "$cardTimes",
            job.CardTimes is { } seen ? JsonSerializer.Serialize(seen.Select(folder => new JobTime(folder.Name, 0, folder.Modified.Ticks))) : DBNull.Value);
        command.Parameters.AddWithValue(
            "$hashes",
            job.FileHashes is { } hashes ? JsonSerializer.Serialize(hashes.Select(file => new JobHash(file.Name, file.Hash))) : DBNull.Value);
        command.Parameters.AddWithValue(
            "$cuts",
            job.FileCuts is { } cuts ? JsonSerializer.Serialize(cuts.Select(cut => new JobCut(cut.Name, cut.Length, cut.Hash))) : DBNull.Value);
        command.Parameters.AddWithValue("$namedBy", job.NamedBy.Count > 0 ? JsonSerializer.Serialize(job.NamedBy) : DBNull.Value);
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Every card job under way, oldest first. A job of a kind this Loadout doesn't know is left out.</summary>
    internal IReadOnlyList<CardJobRecord> Jobs()
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {JobColumns} FROM card_jobs ORDER BY id;";
        using var reader = command.ExecuteReader();
        var jobs = new List<CardJobRecord>();
        while (reader.Read())
        {
            if (!Enum.TryParse<CardJobKind>(reader.GetString(1), out var kind) || !Enum.IsDefined(kind))
            {
                continue;
            }

            jobs.Add(new CardJobRecord(
                reader.GetInt64(0),
                kind,
                ReadSource(reader, 2),
                reader.GetString(7),
                reader.GetString(8),
                reader.GetString(9),
                reader.GetInt32(10) != 0,
                reader.IsDBNull(11) ? null : reader.GetString(11),
                reader.IsDBNull(12) ? null : reader.GetString(12),
                reader.IsDBNull(13) ? null : reader.GetString(13),
                [.. (JsonSerializer.Deserialize<List<JobFile>>(reader.GetString(14)) ?? []).Select(file => (file.Name, file.Size))],
                JsonSerializer.Deserialize<List<string>>(reader.GetString(15)) ?? [],
                Time(reader.GetInt64(16)))
            {
                Restores = reader.GetInt64(17) != 0,
                Times = reader.IsDBNull(18)
                    ? null
                    : [.. (JsonSerializer.Deserialize<List<JobTime>>(reader.GetString(18)) ?? [])
                        .Select(time => (time.Name, new DateTime(time.Created, DateTimeKind.Utc), new DateTime(time.Modified, DateTimeKind.Utc)))],
                CardTimes = reader.IsDBNull(19)
                    ? null
                    : [.. (JsonSerializer.Deserialize<List<JobTime>>(reader.GetString(19)) ?? []).Select(folder => (folder.Name, new DateTime(folder.Modified, DateTimeKind.Utc)))],
                FileHashes = reader.IsDBNull(20)
                    ? null
                    : [.. (JsonSerializer.Deserialize<List<JobHash>>(reader.GetString(20)) ?? []).Select(file => (file.Name, file.Hash))],
                NotedListing = reader.IsDBNull(21) ? null : reader.GetString(21),
                FileCuts = reader.IsDBNull(22)
                    ? null
                    : [.. (JsonSerializer.Deserialize<List<JobCut>>(reader.GetString(22)) ?? []).Select(cut => (cut.Name, cut.Length, cut.Hash))],
                Ended = (CardJobEnd)reader.GetInt64(23),
                NamedBy = reader.IsDBNull(24) ? [] : JsonSerializer.Deserialize<List<OplCardNamed>>(reader.GetString(24)) ?? [],
            });
        }

        return jobs;
    }

    internal void RemoveJob(long id) => Execute("DELETE FROM card_jobs WHERE id = $id;", parameters => parameters.AddWithValue("$id", id));

    /// <summary>Keeps the save's folder as listed when a record that waits noted it (<see cref="CardJobRecord.NotedListing"/>).</summary>
    internal void NoteListing(long id, string listing) => Execute(
        "UPDATE card_jobs SET noted_listing = $listing WHERE id = $id;",
        parameters =>
        {
            parameters.AddWithValue("$id", id);
            parameters.AddWithValue("$listing", listing);
        });

    /// <summary>Keeps how a job saw its change end (<see cref="CardJobRecord.Ended"/>), as its number in <c>taken_out</c>.</summary>
    internal void NoteEnded(long id, CardJobEnd end) => Execute(
        "UPDATE card_jobs SET taken_out = $end WHERE id = $id;",
        parameters =>
        {
            parameters.AddWithValue("$id", id);
            parameters.AddWithValue("$end", (int)end);
        });

    private const string SourceValues = "$sourceKind, $sourceKey, $sourceName, $sourceStem, $sourceSentence";

    private const string BackupValues = "$file, $folder, $title, $disc, $hash, $saved, $made, " + SourceValues + ", $bytes, $kb, $size, $first";

    private const string WholeCardValues = "$file, $name, $made, $saves, $reason, " + SourceValues + ", $job, $size";

    private static void BindBackup(SqliteParameterCollection parameters, SaveBackupRecord backup)
    {
        parameters.AddWithValue("$file", backup.File);
        parameters.AddWithValue("$folder", backup.Folder);
        parameters.AddWithValue("$title", backup.Title);
        parameters.AddWithValue("$disc", (object?)backup.Disc?.Canonical ?? DBNull.Value);
        parameters.AddWithValue("$hash", backup.ContentHash);
        parameters.AddWithValue("$saved", backup.Saved.Ticks);
        parameters.AddWithValue("$made", backup.Made.UtcTicks);
        BindSource(parameters, backup.Source);
        parameters.AddWithValue("$bytes", backup.Bytes);
        parameters.AddWithValue("$kb", backup.Kb);
        parameters.AddWithValue("$size", backup.FileSize);
        parameters.AddWithValue("$first", backup.IsFirst ? 1 : 0);
    }

    private static void BindWholeCard(SqliteParameterCollection parameters, WholeCardRecord card, long fileSize)
    {
        parameters.AddWithValue("$file", card.File);
        parameters.AddWithValue("$name", card.CardName);
        parameters.AddWithValue("$made", card.Made.UtcTicks);
        parameters.AddWithValue("$saves", card.Saves);
        parameters.AddWithValue("$reason", card.Reason.ToString());
        BindSource(parameters, card.Source);
        parameters.AddWithValue("$job", (object?)card.JobId ?? DBNull.Value);
        parameters.AddWithValue("$size", fileSize);
        parameters.AddWithValue("$unlisted", card.Unlisted ? 1 : 0);
        parameters.AddWithValue("$imageHash", (object?)card.ImageHash ?? DBNull.Value);
        parameters.AddWithValue(
            "$usedBy",
            card.UsedBy is { } used ? JsonSerializer.Serialize(new UsedBy([.. used.Users.Select(user => new UsedByGame(user.Id.Canonical, user.Title, user.Slot))], [.. used.Settings])) : DBNull.Value);
    }

    // Who used a card that was deleted; null for what this Loadout can't read, as for a backup without it: the card comes back alone.
    private static OplCardUsedBy? ReadUsedBy(string kept)
    {
        try
        {
            return JsonSerializer.Deserialize<UsedBy>(kept) is { Games: { } games, Settings: { } settings }
                ? new OplCardUsedBy([.. games.Select(game => DiscId.TryParse(game.Disc, out var id) ? new CardUser(id, game.Title, game.Slot) : null).OfType<CardUser>()], settings)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void BindSource(SqliteParameterCollection parameters, CardSource source)
    {
        parameters.AddWithValue("$sourceKind", source.Kind.ToString());
        parameters.AddWithValue("$sourceKey", source.Key);
        parameters.AddWithValue("$sourceName", source.Name);
        parameters.AddWithValue("$sourceStem", source.FileStem);
        parameters.AddWithValue("$sourceSentence", source.SentenceName);
    }

    // A source of a kind this Loadout doesn't know is one it can't tell again.
    private static CardSource ReadSource(SqliteDataReader reader, int at) => new(
        Enum.TryParse<CardSourceKind>(reader.GetString(at), out var kind) && Enum.IsDefined(kind) ? kind : CardSourceKind.Unknown,
        reader.GetString(at + 1),
        reader.GetString(at + 2),
        reader.GetString(at + 3),
        reader.GetString(at + 4));

    private static List<ConsoleAnswer> Answers(SqliteConnection connection, SqliteTransaction? transaction, string consoleKey)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT {AnswerColumns} FROM console_answers WHERE console_key = $key;";
        command.Parameters.AddWithValue("$key", consoleKey);
        using var reader = command.ExecuteReader();
        var answers = new List<ConsoleAnswer>();
        while (reader.Read())
        {
            answers.Add(ReadAnswer(reader));
        }

        return answers;
    }

    private static ConsoleAnswer ReadAnswer(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : Time(reader.GetInt64(2)),
        reader.IsDBNull(3) ? null : reader.GetInt32(3) != 0,
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetString(5),
        reader.IsDBNull(6) ? null : reader.GetString(6),
        reader.IsDBNull(7) ? null : Time(reader.GetInt64(7)));

    private static void Run(SqliteConnection connection, SqliteTransaction transaction, string sql, string consoleKey, Action<SqliteParameterCollection> bind)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("$key", consoleKey);
        bind(command.Parameters);
        command.ExecuteNonQuery();
    }

    private static object Flag(bool? value) => value is { } flag ? flag ? 1 : 0 : DBNull.Value;

    private static DateTimeOffset Time(long utcTicks) => new DateTimeOffset(utcTicks, TimeSpan.Zero).ToLocalTime();

    // Runs one or more statements in one transaction, and gives the rows they changed.
    private int Execute(string sql, Action<SqliteParameterCollection> bind)
    {
        using var connection = SqliteFile.Open(_connectionString);
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        bind(command.Parameters);
        var changed = command.ExecuteNonQuery();
        transaction.Commit();
        return changed;
    }

    // A file a job writes, as its record keeps it.
    private sealed record JobFile(string Name, long Size);

    // An entry's times a save's write gives it, as its record keeps them (UTC ticks); the folder's own under the empty name.
    private sealed record JobTime(string Name, long Created, long Modified);

    // A file's SHA-256 a save's write writes, as its record keeps it.
    private sealed record JobHash(string Name, string Hash);

    // A size a cut may leave such a file at, with the SHA-256 of so much of it, as its record keeps it.
    private sealed record JobCut(string Name, long Length, string Hash);

    // Who used a card Delete this card… backed up, and the lines of the settings files that named it, as that backup's record keeps them.
    private sealed record UsedBy(List<UsedByGame> Games, List<OplCardSettingsChange> Settings);

    private sealed record UsedByGame(string Disc, string Title, int Slot);
}
