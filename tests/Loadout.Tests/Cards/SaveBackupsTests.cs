using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

public sealed class SaveBackupsTests : IDisposable
{
    public const string Kh2 = "BASLUS-21005KH2S00";

    // When the game saved: 27 Nov 2026 14:05 by this PC's clock. The backups are made the next morning.
    public static readonly DateTime SavedAt = new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Local).ToUniversalTime();

    public static readonly DateTimeOffset NextMorning = new(new DateTime(2026, 11, 28, 9, 30, 0, DateTimeKind.Local));

    public static readonly CardSource Card1 = new(CardSourceKind.Ps2Slot, "c0ffee|1", "Memory card 1", "Memory card 1", "memory card 1");

    public static readonly CardSource OplCard = new(
        CardSourceKind.OplOnHdd, "c0ffee|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II");

    public static readonly CardSource Pcsx2Card = new(
        CardSourceKind.Pcsx2, @"C:\Users\someone\Documents\PCSX2\memcards\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-save-backups-").FullName;
    private readonly StillClock _clock = new(NextMorning);
    private string _saves;

    public SaveBackupsTests() => _saves = Path.Combine(_root, "PS2 Saves");

    public void Dispose() => TempDirectory.Delete(_root);

    private string Data => Path.Combine(_root, "data");

    private string Database => _databaseIsFile ? Path.Combine(Data, "loadout.sqlite") : TestDatabase.At(Path.Combine(Data, "loadout.sqlite"));

    // For a test about the file itself.
    private bool _databaseIsFile;

    private string WholeCards => Path.Combine(_saves, "Whole cards");

    /// <summary>
    /// A save of KINGDOM HEARTS II (its icon.sys titled so) whose data file starts with <paramref name="seed"/>, saved at
    /// <paramref name="saved"/>.
    /// </summary>
    public static SaveContent Kh2Save(int seed = 0, DateTime? saved = null, string folder = Kh2)
    {
        var save = CardFixtureBuilder.Save(folder, "KINGDOM HEARTS II", ("icon.sys", 964), ("data.bin", 3000));
        var data = (byte[])save.Files[1].Data.Clone();
        data[0] = (byte)seed;
        var at = saved ?? SavedAt;
        return save with
        {
            Created = at,
            Modified = at,
            Files = [save.Files[0] with { Created = at, Modified = at }, save.Files[1] with { Data = data, Created = at, Modified = at }],
        };
    }

    /// <summary>Changes one byte of a file: in a .psu, the first byte of the save's first file; in a shorter file, its last.</summary>
    internal static void Flip(string file)
    {
        var bytes = File.ReadAllBytes(file);
        bytes[Math.Min(2048, bytes.Length - 1)] ^= 0xFF;
        File.WriteAllBytes(file, bytes);
    }

    // The store and the backups opened anew each time, as Loadout opens them on each run.
    private SaveBackups Backups(Func<DiscId, string?>? titleOf = null)
    {
        var store = new SaveBackupStore(Database);
        return new SaveBackups(store, new CardJobs(store, Data), () => _saves, titleOf ?? Titles, _clock);
    }

    private static string? Titles(DiscId disc) => disc.Canonical == "SLUS-21005" ? "Kingdom Hearts II" : null;

    [Fact]
    public void BackUpWritesAPsuInTheGamesFolder()
    {
        var backups = Backups();
        var save = Kh2Save();

        var outcome = backups.BackUp(save, Card1, "KINGDOM HEARTS II");

        // Named by when the game saved it, in this PC's time, not by when the backup was made.
        var file = Path.Combine(_saves, "Kingdom Hearts II", "BASLUS-21005KH2S00 · 2026-11-27 14.05.psu");
        Assert.Equal(new BackupOutcome(false, file), outcome);
        var read = SaveFileReader.Read("backup.psu", File.ReadAllBytes(file)).Save!;
        Assert.Equal((save.Folder, save.ContentHash), (read.Folder, read.ContentHash));

        var record = Assert.Single(backups.Of(Kh2, Card1));
        Assert.Equal(file, record.File);
        Assert.Equal(Kh2, record.Folder);
        Assert.Equal("KINGDOM HEARTS II", record.Title);
        Assert.Equal("SLUS-21005", record.Disc?.Canonical);
        Assert.Equal(save.ContentHash, record.ContentHash);
        Assert.Equal(SavedAt, record.Saved);
        Assert.Equal(NextMorning, record.Made);
        Assert.Equal(Card1, record.Source);
        Assert.Equal(save.Bytes, record.Bytes);
        Assert.Equal(CardRoom.SaveKb(save), record.Kb);
        Assert.Equal(new FileInfo(file).Length, record.FileSize);
        Assert.True(record.IsFirst);
        Assert.True(record.Usable);
        Assert.Equal(save.ContentHash, backups.Read(record).ContentHash);
    }

    [Fact]
    public void NothingIsKeptAndNothingCountsAsKeptWhileTheFoldersDriveIsErased()
    {
        var backups = Backups();
        var kept = Kh2Save();
        backups.BackUp(kept, Card1, null);
        var there = Directory.GetFiles(_saves, "*", SearchOption.AllDirectories);
        var asked = new List<string>();
        string? held = "it is being prepared for the PS2";
        backups.FolderHeld = folder =>
        {
            asked.Add(folder);
            return held;
        };

        // One kept there already too: the save is deleted on the strength of it, and it goes with the drive.
        void Refused(Action keep) => Assert.Equal(
            "The drive of the saves backups is busy: it is being prepared for the PS2.", Assert.Throws<SaveBackupException>(keep).Message);
        Refused(() => backups.BackUp(kept, Card1, null));
        Refused(() => backups.BackUpUnlessKept(kept, Card1, null));
        Refused(() => backups.BackUp(Kh2Save(seed: 1), Card1, null));
        Refused(() => backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat));

        Assert.Equal(there, Directory.GetFiles(_saves, "*", SearchOption.AllDirectories));
        Assert.Equal(4, asked.Count);
        Assert.All(asked, folder => Assert.Equal(_saves, folder));
        Assert.Single(backups.Of(Kh2, Card1));

        held = null;
        Assert.True(backups.BackUpUnlessKept(kept, Card1, null).Same);
        backups.BackUp(Kh2Save(seed: 1), Card1, null);
        Assert.Equal(2, backups.Of(Kh2, Card1).Count);
    }

    [Fact]
    public void WithoutLoadoutsTitleTheGamesFolderIsTheIconTitleElseTheFolderName()
    {
        var backups = Backups(_ => null);

        var given = backups.BackUp(Kh2Save(), Card1, "KINGDOM HEARTS II");
        Assert.Equal(Path.Combine(_saves, "KINGDOM HEARTS II"), Path.GetDirectoryName(given.File));

        // Without a title given, the save's own icon.sys gives it.
        var ownIcon = backups.BackUp(Kh2Save(1, folder: "BASLUS-21005KH2S01"), Card1, null);
        Assert.Equal(Path.Combine(_saves, "KINGDOM HEARTS II"), Path.GetDirectoryName(ownIcon.File));

        var noIcon = Kh2Save(folder: "BESLES-50000GAME") with { Files = [Kh2Save().Files[1]] };
        var plain = backups.BackUp(noIcon, Card1, null);
        Assert.Equal(Path.Combine(_saves, "BESLES-50000GAME", "BESLES-50000GAME · 2026-11-27 14.05.psu"), plain.File);
        Assert.Equal("BESLES-50000GAME", Assert.Single(backups.Of("BESLES-50000GAME", Card1)).Title);

        // Cleaned of the characters Windows can't use.
        var odd = backups.BackUp(Kh2Save(2, folder: "BASLUS-99999ODD"), Card1, "Ratchet: \"Going\" <Commando>?");
        Assert.Equal(Path.Combine(_saves, "Ratchet Going Commando"), Path.GetDirectoryName(odd.File));

        // A title cleaned to nothing gives the folder's name, cleaned the same way; a folder's name cleaned to nothing, "Save".
        var dotted = backups.BackUp(Kh2Save(3, folder: "BESLES-50001GTA3."), Card1, "<>");
        Assert.Equal(Path.Combine(_saves, "BESLES-50001GTA3", "BESLES-50001GTA3 · 2026-11-27 14.05.psu"), dotted.File);
        var dots = backups.BackUp(Kh2Save(4, folder: "..."), Card1, "?");
        Assert.Equal(Path.Combine(_saves, "Save", "Save · 2026-11-27 14.05.psu"), dots.File);
    }

    [Theory]
    [InlineData("Kingdom Hearts II", "Kingdom Hearts II")]
    [InlineData("A\\B/C:D*E?F\"G<H>I|J", "ABCDEFGHIJ")]
    [InlineData("GTA III.", "GTA III")]
    [InlineData("Ends in dots and spaces . . ", "Ends in dots and spaces")]
    [InlineData(" Starts with a space", " Starts with a space")]
    [InlineData("CON", "CON_")]
    [InlineData("con.txt", "con_.txt")]
    [InlineData("Prn", "Prn_")]
    [InlineData("aux.psu", "aux_.psu")]
    [InlineData("nul ", "nul_")]
    [InlineData("Com1", "Com1_")]
    [InlineData("COM9.ps2", "COM9_.ps2")]
    [InlineData("lpt1", "lpt1_")]
    [InlineData("LPT9", "LPT9_")]
    [InlineData("CONSOLE", "CONSOLE")]
    [InlineData("COM10", "COM10")]
    [InlineData("LPT", "LPT")]
    [InlineData("COM¹", "COM¹_")]
    [InlineData("com².psu", "com²_.psu")]
    [InlineData("COM³", "COM³_")]
    [InlineData("lpt¹", "lpt¹_")]
    [InlineData("LPT²", "LPT²_")]
    [InlineData("LPT³.ps2", "LPT³_.ps2")]
    [InlineData("CONIN$", "CONIN$_")]
    [InlineData("conout$.txt", "conout$_.txt")]
    [InlineData("COM⁴", "COM⁴")]
    [InlineData("CONIN", "CONIN")]
    [InlineData("?*:", "fallback")]
    [InlineData(" . ", "fallback")]
    [InlineData("", "fallback")]
    public void NamesMadeForThisPcAreCleaned(string name, string expected) => Assert.Equal(expected, BackupFiles.PcName(name, "fallback"));

    [Fact]
    public void NamesMadeForThisPcLoseBytesBelow0x20()
    {
        Assert.Equal("AB C", BackupFiles.PcName("A" + (char)0x01 + "B" + (char)0x1F + " C" + (char)0x09, "fallback"));
        Assert.Equal("fallback", BackupFiles.PcName(string.Empty + (char)0x0A + (char)0x0D, "fallback"));
    }

    [Fact]
    public void TheSameSaveIsntBackedUpAgain()
    {
        var backups = Backups();
        var first = backups.BackUp(Kh2Save(), Card1, null);
        _clock.Now = NextMorning.AddHours(1);

        // The same files, saved at another time.
        var again = backups.BackUp(Kh2Save(saved: SavedAt.AddDays(1)), Card1, null);
        Assert.Equal(new BackupOutcome(true, first.File), again);
        Assert.Single(backups.Of(Kh2, Card1));

        // From another card it is a backup of its own.
        Assert.False(backups.BackUp(Kh2Save(), OplCard, null).Same);

        // One byte changed is a new backup.
        var changed = backups.BackUp(Kh2Save(seed: 9), Card1, null);
        Assert.False(changed.Same);
        Assert.NotEqual(first.File, changed.File);
        Assert.True(File.Exists(first.File));
        Assert.Equal([changed.File, first.File], backups.Of(Kh2, Card1).Select(record => record.File));
    }

    [Fact]
    public void KeepsTheNewestFiveAndTheFirst()
    {
        var backups = Backups();
        var files = new List<string>();
        var others = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            _clock.Now = NextMorning.AddDays(i);
            files.Add(backups.BackUp(Kh2Save(i, SavedAt.AddDays(i)), Card1, null).File);
            if (i % 3 == 0)
            {
                // The same save on OPL's card, backed up between them, counts apart.
                others.Add(backups.BackUp(Kh2Save(i + 100, SavedAt.AddDays(i)), OplCard, null).File);
            }
        }

        var kept = backups.Of(Kh2, Card1);
        Assert.Equal([files[7], files[6], files[5], files[4], files[3], files[0]], kept.Select(record => record.File));
        Assert.Equal([false, false, false, false, false, true], kept.Select(record => record.IsFirst));
        Assert.False(File.Exists(files[1]));
        Assert.False(File.Exists(files[2]));
        Assert.Equal(others.AsEnumerable().Reverse(), backups.Of(Kh2, OplCard).Select(record => record.File));
        Assert.All(others, file => Assert.True(File.Exists(file)));

        // Whole cards are never trimmed.
        for (var i = 0; i < 8; i++)
        {
            _clock.Now = NextMorning.AddDays(10 + i);
            backups.BackUpWholeCard([1, 2, 3, (byte)i], Card1, 0, WholeCardReason.Asked);
        }

        Assert.Equal(8, Backups().WholeCards().Count);
        Assert.Equal(8, Directory.GetFiles(WholeCards).Length);
    }

    [Fact]
    public void BackupsFromACardLoadoutDoesntKnowAreNeverTrimmed()
    {
        // A memory card of a PS2 that gives no console key: which card each backup came from can't be told apart.
        var noKey = new CardSource(CardSourceKind.Unknown, string.Empty, "Memory card 1", "Memory card 1", "memory card 1");
        var backups = Backups();
        for (var i = 0; i < 8; i++)
        {
            _clock.Now = NextMorning.AddDays(i);
            backups.BackUp(Kh2Save(i, SavedAt.AddDays(i)), noKey, null);
        }

        Assert.Equal(8, backups.Of(Kh2, noKey).Count);
        Assert.Equal(8, Assert.Single(backups.AllSaves()).Count);
    }

    [Fact]
    public void ABackupOfASaveKnownIncompleteNeverPushesOutAWholeOneNorIsTheFirst()
    {
        // What a copy cut short left is noted as incomplete; its backups are marked, never counted among
        // the newest 5, never the first, and never stand for the save while it has a whole one.
        var backups = Backups();
        var part = Kh2Save(99, SavedAt.AddDays(-1));
        backups.MarkIncomplete(part);
        Assert.True(Backups().IsIncomplete(part));
        Assert.False(Backups().IsIncomplete(Kh2Save(1)));

        var partFile = backups.BackUp(part, Card1, null).File;
        var files = new List<string>();
        for (var i = 0; i < 6; i++)
        {
            _clock.Now = NextMorning.AddDays(1 + i);
            files.Add(backups.BackUp(Kh2Save(i, SavedAt.AddDays(i)), Card1, null).File);
        }

        var kept = Backups().Of(Kh2, Card1);
        Assert.Equal([files[5], files[4], files[3], files[2], files[1], partFile, files[0]], kept.Select(record => record.File));
        Assert.Equal([false, false, false, false, false, true, false], kept.Select(record => record.Incomplete));
        Assert.Equal(files[0], Assert.Single(kept, record => record.IsFirst).File);

        // A second part trims nothing; a seventh whole one trims the oldest whole one past the first, never a part.
        _clock.Now = NextMorning.AddDays(10);
        backups.MarkIncomplete(Kh2Save(98));
        backups.BackUp(Kh2Save(98), Card1, null);
        Assert.Equal(8, Backups().Of(Kh2, Card1).Count);
        _clock.Now = NextMorning.AddDays(11);
        files.Add(backups.BackUp(Kh2Save(7, SavedAt.AddDays(7)), Card1, null).File);
        var after = Backups().Of(Kh2, Card1);
        Assert.Contains(after, record => record.File == partFile);
        Assert.Equal(5, after.Count(record => !record.Incomplete && !record.IsFirst));
        Assert.Equal(2, after.Count(record => record.Incomplete));
        Assert.False(File.Exists(files[1]));
        Assert.True(File.Exists(files[0]));

        // Backups on this PC stands a save for by its newest whole backup, not the newer part.
        Assert.Equal(files[6], Assert.Single(Backups().AllSaves()).Newest.File);
        _clock.Now = NextMorning.AddDays(12);
        backups.MarkIncomplete(Kh2Save(97));
        backups.BackUp(Kh2Save(97), Card1, null);
        Assert.Equal(files[6], Assert.Single(Backups().AllSaves()).Newest.File);

        // A folder with no files is never a whole save, noted or not.
        var empty = Kh2Save() with { Files = [] };
        Assert.True(Backups().IsIncomplete(empty));
        backups.MarkIncomplete(empty);
        Assert.True(Backups().IsIncomplete(empty));
    }

    [Fact]
    public void AWholeBackupOfASaveIsFoundByWhatItHoldsFromAnyCard()
    {
        var backups = Backups();
        var save = Kh2Save(5);
        Assert.False(backups.HoldsWhole(save.ContentHash));

        var file = backups.BackUp(save, OplCard, null).File;
        Assert.True(Backups().HoldsWhole(save.ContentHash));

        // A backup whose file no longer holds it, or of a save known to be incomplete, doesn't count.
        Flip(file);
        Assert.False(Backups().HoldsWhole(save.ContentHash));
        var part = Kh2Save(6);
        backups.MarkIncomplete(part);
        backups.BackUp(part, Card1, null);
        Assert.False(Backups().HoldsWhole(part.ContentHash));
    }

    [Fact]
    public void TwoBackupsInTheSameMinuteGetANumber()
    {
        var backups = Backups();
        var first = backups.BackUp(Kh2Save(1), Card1, null);
        var second = backups.BackUp(Kh2Save(2), Card1, null);
        var third = backups.BackUp(Kh2Save(3), OplCard, null);

        var folder = Path.Combine(_saves, "Kingdom Hearts II");
        Assert.Equal(Path.Combine(folder, "BASLUS-21005KH2S00 · 2026-11-27 14.05.psu"), first.File);
        Assert.Equal(Path.Combine(folder, "BASLUS-21005KH2S00 · 2026-11-27 14.05 (2).psu"), second.File);
        Assert.Equal(Path.Combine(folder, "BASLUS-21005KH2S00 · 2026-11-27 14.05 (3).psu"), third.File);

        var card = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);
        var cardAgain = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat);
        Assert.Equal(Path.Combine(WholeCards, "Memory card 1 · 2026-11-28 09.30.ps2"), card.File);
        Assert.Equal(Path.Combine(WholeCards, "Memory card 1 · 2026-11-28 09.30 (2).ps2"), cardAgain.File);

        // A file Loadout didn't make is never written over either.
        File.WriteAllBytes(Path.Combine(WholeCards, "Memory card 1 · 2026-11-28 09.30 (3).ps2"), [7]);
        var fourth = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);
        Assert.Equal(Path.Combine(WholeCards, "Memory card 1 · 2026-11-28 09.30 (4).ps2"), fourth.File);
        Assert.Equal([7], File.ReadAllBytes(Path.Combine(WholeCards, "Memory card 1 · 2026-11-28 09.30 (3).ps2")));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void AFailedWriteThrowsAndLeavesNoRecord()
    {
        Directory.CreateDirectory(_saves);
        using (DenyWrites(_saves))
        {
            var backups = Backups();
            var failed = Assert.Throws<SaveBackupException>(() => backups.BackUp(Kh2Save(), Card1, null));
            Assert.False(string.IsNullOrWhiteSpace(failed.Message));
            Assert.Throws<SaveBackupException>(() => backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat));
        }

        var after = Backups();
        Assert.Empty(after.AllSaves());
        Assert.Empty(after.WholeCards());
        Assert.Empty(Directory.EnumerateFileSystemEntries(_saves, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void AReadBackThatDiffersThrows()
    {
        var backups = Backups();
        backups.AfterWrite = file => Flip(file);

        Assert.Throws<SaveBackupException>(() => backups.BackUp(Kh2Save(), Card1, null));
        Assert.Throws<SaveBackupException>(() => backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat));
        Assert.Throws<SaveBackupException>(() => backups.BackUpWholeCard([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16], Card1, 0, WholeCardReason.Asked));

        // Nothing of them is left, and nothing is recorded.
        Assert.Empty(Directory.EnumerateFiles(_saves, "*", SearchOption.AllDirectories));
        Assert.Empty(Backups().AllSaves());
        Assert.Empty(Backups().WholeCards());
    }

    [Fact]
    public void ASaveWithAFolderInsideThrows()
    {
        var backups = Backups();
        var inside = Kh2Save() with { Folders = [Kh2Save(folder: "INSIDE")] };

        var failed = Assert.Throws<SaveBackupException>(() => backups.BackUp(inside, Card1, null));

        Assert.False(string.IsNullOrWhiteSpace(failed.Message));
        Assert.False(Directory.Exists(_saves));
        Assert.Empty(backups.AllSaves());
    }

    [Fact]
    public void ASaveWithANameAPsuCantHoldThrows()
    {
        var backups = Backups();

        // A backslash (0x5C), which a .psu Loadout reads refuses, and a file name of 32 bytes.
        var backslash = Kh2Save(folder: "BASLUS-21005KH2\\00");
        var longName = Kh2Save() with { Files = [.. Kh2Save().Files, new SaveFile(new string('L', 32), [1, 2, 3], 0x8417, SavedAt, SavedAt)] };
        var backslashFile = Kh2Save() with { Files = [.. Kh2Save().Files, new SaveFile("A\\B", [1, 2, 3], 0x8417, SavedAt, SavedAt)] };

        foreach (var save in new[] { backslash, longName, backslashFile })
        {
            var failed = Assert.Throws<SaveBackupException>(() => backups.BackUp(save, Card1, null));
            Assert.False(string.IsNullOrWhiteSpace(failed.Message));
        }

        Assert.False(Directory.Exists(_saves));
        Assert.Empty(backups.AllSaves());
    }

    [Fact]
    public void ABackupEditedSinceIsntOffered()
    {
        var backups = Backups();
        var older = backups.BackUp(Kh2Save(1), Card1, null);
        _clock.Now = NextMorning.AddHours(1);
        var newest = backups.BackUp(Kh2Save(2), Card1, null);

        Flip(newest.File);

        var records = backups.Of(Kh2, Card1);
        Assert.Equal([newest.File, older.File], records.Select(record => record.File));
        Assert.Equal([false, true], records.Select(record => record.Usable));
        Assert.Throws<InvalidDataException>(() => backups.Read(records[0]));
        Assert.Equal(Kh2Save(1).ContentHash, backups.Read(records[1]).ContentHash);

        // A save the same as the edited backup was is backed up again, as the edited one no longer holds it.
        var again = backups.BackUp(Kh2Save(2), Card1, null);
        Assert.False(again.Same);
        Assert.True(backups.Of(Kh2, Card1)[0].Usable);
    }

    [Fact]
    public void ABackupTheUserDeletedDropsItsRecord()
    {
        var backups = Backups();
        backups.BackUp(Kh2Save(1), Card1, null);
        var deleted = backups.BackUp(Kh2Save(folder: "BASLUS-21005KH2S01"), Card1, null);
        var deletedCard = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);

        File.Delete(deleted.File);
        File.Delete(deletedCard.File);

        Assert.Equal([Kh2], Backups().AllSaves().Select(save => save.Folder));
        Assert.Empty(Backups().WholeCards());
        var store = new SaveBackupStore(Database);
        Assert.Equal([Kh2], store.Backups().Select(record => record.Folder));
        Assert.Empty(store.WholeCards());
    }

    [Fact]
    public void ABackupTheUserRenamedListsFromACardLoadoutDoesntKnow()
    {
        var made = Backups().BackUp(Kh2Save(), Card1, null);
        var renamed = Path.Combine(Path.GetDirectoryName(made.File)!, "my save.psu");
        File.Move(made.File, renamed);

        var save = Assert.Single(Backups().AllSaves());
        Assert.Equal((renamed, CardSourceKind.Unknown, Kh2), (save.Newest.File, save.Source.Kind, save.Folder));
        Assert.Empty(Backups().Of(Kh2, Card1));
    }

    [Fact]
    public void RecordsStayWhileTheFolderIsAway()
    {
        var backups = Backups();
        var save = backups.BackUp(Kh2Save(), Card1, null);
        var card = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);
        var away = Path.Combine(_root, "Away");

        // As a drive taken out, or a server that can't be reached.
        Directory.Move(_saves, away);
        Backups().AllSaves();
        Backups().WholeCards();
        Directory.Move(away, _saves);

        Assert.Equal(save.File, Assert.Single(Backups().AllSaves()).Newest.File);
        Assert.Equal(Card1, Assert.Single(Backups().WholeCards()).Source);
        Assert.Equal(card.File, Assert.Single(Backups().WholeCards()).File);
    }

    [Fact]
    public void AFolderMovedOutsideLoadoutKeepsWhereItsBackupsCameFrom()
    {
        var backups = Backups();
        backups.BackUp(Kh2Save(), Card1, null);
        backups.BackUpWholeCard(CardFixtureBuilder.Saves, OplCard, 3, WholeCardReason.BeforeGiveMemoryCards);

        // As Windows moves Documents to another place, and the default folder with it.
        var moved = Path.Combine(_root, "OneDrive", "Documents", "PS2 Saves");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(_saves, moved);
        _saves = moved;

        var save = Assert.Single(Backups().AllSaves());
        Assert.Equal(Card1, save.Source);
        Assert.Equal(Path.Combine(moved, "Kingdom Hearts II", "BASLUS-21005KH2S00 · 2026-11-27 14.05.psu"), save.Newest.File);
        Assert.True(Assert.Single(Backups().Of(Kh2, Card1)).Usable);
        var card = Assert.Single(Backups().WholeCards());
        Assert.Equal((OplCard, WholeCardReason.BeforeGiveMemoryCards), (card.Source, card.Reason));
        Assert.Equal(Path.Combine(moved, "Whole cards", "OPL SLUS_210.05_0 · 2026-11-28 09.30.ps2"), card.File);
    }

    [Fact]
    public void AFolderCopiedThenDeletedOutsideLoadoutKeepsWhereItsBackupsCameFrom()
    {
        var made = Backups().BackUp(Kh2Save(), Card1, null);
        Backups().BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat);
        var old = _saves;
        var copy = Path.Combine(_root, "Copy", "PS2 Saves");
        foreach (var file in Directory.EnumerateFiles(old, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(copy, Path.GetRelativePath(old, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        // While both are there, the copies list as files without a record.
        _saves = copy;
        Assert.Equal(2, Backups().AllSaves().Count);
        Assert.Equal(2, Backups().WholeCards().Count);

        Directory.Delete(old, recursive: true);

        var save = Assert.Single(Backups().AllSaves());
        Assert.Equal((Card1, Path.Combine(copy, "Kingdom Hearts II", Path.GetFileName(made.File))), (save.Source, save.Newest.File));
        var card = Assert.Single(Backups().WholeCards());
        Assert.Equal((Card1, WholeCardReason.BeforeFormat), (card.Source, card.Reason));
        Assert.Single(new SaveBackupStore(Database).Backups());
    }

    [Fact]
    public void ARecordWhoseFileIsGoneNeverTakesAnotherRecordsFile()
    {
        // Memory card 1's backup made while the saves folder was elsewhere, then OPL's card's of the same save, saved at the
        // same time, here: the same folder and name.
        var fromCard1 = Backups().BackUp(Kh2Save(), Card1, null);
        _saves = Path.Combine(_root, "Here", "PS2 Saves");
        var fromOpl = Backups().BackUp(Kh2Save(), OplCard, null);
        Assert.Equal(Path.GetFileName(fromCard1.File), Path.GetFileName(fromOpl.File));

        File.Delete(fromCard1.File);

        Assert.Equal(OplCard, Assert.Single(Backups().AllSaves()).Source);
        Assert.Empty(Backups().Of(Kh2, Card1));
        Assert.Equal([fromOpl.File], Backups().Of(Kh2, OplCard).Select(record => record.File));
    }

    // A card's file put in the folder by hand whose top folder can't be listed is never said to hold no saves.
    [Fact]
    public void ADamagedCardsFileWithoutARecordIsKnownNotToBeListed()
    {
        Directory.CreateDirectory(WholeCards);
        var editor = new CardEditor(CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves));
        editor.Write(editor.AllocOffset, 4, [2, 0, 0, 0]);
        File.WriteAllBytes(Path.Combine(WholeCards, "Mcd002.ps2"), editor.Image);

        foreach (var _ in new[] { "found", "recorded" })
        {
            var card = Assert.Single(Backups().WholeCards());
            Assert.Equal((0, true, (int?)null), (card.Saves, card.Unlisted, card.SavesShown));
        }
    }

    [Fact]
    public void FilesWithoutARecordStillList()
    {
        _databaseIsFile = true;
        // A .psu from a save site, and a card copied in by hand.
        var web = Path.Combine(_saves, "From the web");
        Directory.CreateDirectory(web);
        var stray = Path.Combine(web, "kh2.psu");
        File.WriteAllBytes(stray, Psu.Write(Kh2Save(5)));
        File.WriteAllBytes(Path.Combine(web, "notes.psu"), [1, 2, 3]);
        Directory.CreateDirectory(WholeCards);
        var strayCard = Path.Combine(WholeCards, "Mcd002.ps2");
        File.WriteAllBytes(strayCard, CardFixtureBuilder.Saves);

        var backups = Backups();
        var save = Assert.Single(backups.AllSaves());
        Assert.Equal((Kh2, "KINGDOM HEARTS II", CardSourceKind.Unknown, stray, 1), (save.Folder, save.Title, save.Source.Kind, save.Newest.File, save.Count));
        Assert.Equal(Kh2Save(5).ContentHash, backups.Read(save.Newest).ContentHash);
        var card = Assert.Single(backups.WholeCards());
        Assert.Equal((strayCard, "Mcd002", 3, CardSourceKind.Unknown, (long?)null), (card.File, card.CardName, card.Saves, card.Source.Kind, card.JobId));

        // Both again with an empty database, as after it was lost, the backups Loadout made among them.
        var made = backups.BackUp(Kh2Save(6, folder: "BASLUS-21005KH2S01"), Card1, null);
        File.Delete(Database);

        var fresh = Backups();
        var saves = fresh.AllSaves();
        Assert.Equal(new[] { made.File, stray }.Order(StringComparer.Ordinal), saves.Select(item => item.Newest.File).Order(StringComparer.Ordinal));
        Assert.All(saves, item => Assert.Equal(CardSourceKind.Unknown, item.Source.Kind));
        Assert.Equal(strayCard, Assert.Single(fresh.WholeCards()).File);
    }

    [Fact]
    public void TotalsCountSavesBackupsAndBytes()
    {
        var backups = Backups();
        Assert.Equal(new SaveBackupTotals(0, 0, 0), backups.Totals());

        var first = backups.BackUp(Kh2Save(1), Card1, null);
        var second = backups.BackUp(Kh2Save(2), Card1, null);
        var other = backups.BackUp(Kh2Save(folder: "BASLUS-21005KH2S01"), Card1, null);
        var card = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);

        var bytes = new[] { first.File, second.File, other.File, card.File }.Sum(file => new FileInfo(file).Length);
        Assert.Equal(new SaveBackupTotals(2, 3, bytes), Backups().Totals());
    }

    [Fact]
    public void FolderProblemSaysWhy()
    {
        // A file where the folder should be.
        File.WriteAllBytes(_saves, []);

        Assert.False(string.IsNullOrWhiteSpace(Backups().FolderProblem()));
        Assert.Throws<SaveBackupException>(() => Backups().BackUp(Kh2Save(), Card1, null));
        Assert.Empty(Backups().AllSaves());

        File.Delete(_saves);
        Assert.Null(Backups().FolderProblem());
        Assert.True(Directory.Exists(_saves));
    }

    [Fact]
    public void WholeCardNamesAndReasons()
    {
        var backups = Backups();
        var ps2 = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat);
        var opl = backups.BackUpWholeCard(CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves), OplCard, 3, WholeCardReason.BeforeGiveMemoryCards);
        var damaged = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Damaged(CardFixtureBuilder.Saves, Damage.ChainLoops));
        Assert.False(McImage.Open(damaged).Check.Ok);
        var oplDamaged = backups.BackUpWholeCard(damaged, OplCard, 3, WholeCardReason.BeforeGiveMemoryCards);
        var pcsx2 = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Pcsx2Card, 3, WholeCardReason.Asked);
        var notACard = backups.BackUpWholeCard([1, 2, 3], OplCard, 5, WholeCardReason.CutChange);

        Assert.Equal(Path.Combine(WholeCards, "Memory card 1 · 2026-11-28 09.30.ps2"), ps2.File);
        Assert.Equal(Path.Combine(WholeCards, "OPL SLUS_210.05_0 · 2026-11-28 09.30.ps2"), opl.File);
        Assert.Equal(Path.Combine(WholeCards, "OPL SLUS_210.05_0 · 2026-11-28 09.30 (2).ps2"), oplDamaged.File);
        Assert.Equal(Path.Combine(WholeCards, "PCSX2 Mcd001 · 2026-11-28 09.30.ps2"), pcsx2.File);
        Assert.Equal(Path.Combine(WholeCards, "OPL SLUS_210.05_0 · 2026-11-28 09.30.bin"), notACard.File);

        // Each card with ECC, as PCSX2 opens it, a damaged one too; a file that isn't a card as it was.
        Assert.Equal(CardFixtureBuilder.Saves, File.ReadAllBytes(ps2.File));
        Assert.Equal(CardFixtureBuilder.Saves, File.ReadAllBytes(pcsx2.File));
        var oplImage = McImage.Open(File.ReadAllBytes(opl.File));
        Assert.True(oplImage.HasEcc);
        Assert.True(oplImage.Check.Ok);
        Assert.Equal(CardFixtureBuilder.TheSaves.Select(save => save.ContentHash), oplImage.ReadAll().Folders.Select(save => save.ContentHash));
        var damagedImage = McImage.Open(File.ReadAllBytes(oplDamaged.File));
        Assert.True(damagedImage.HasEcc);
        Assert.False(damagedImage.Check.Ok);
        Assert.Equal(CardFixtureBuilder.Saves.Length, new FileInfo(oplDamaged.File).Length);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(notACard.File));

        // Each with the hash of what it was made of, the card's ECC only where the card had it.
        static string Hash(byte[] image) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(image));
        Assert.Equal(
            [
                new WholeCardRecord(notACard.File, "Kingdom Hearts II", NextMorning, 0, WholeCardReason.CutChange, OplCard, null) { ImageHash = Hash([1, 2, 3]) },
                new WholeCardRecord(pcsx2.File, "Mcd001", NextMorning, 3, WholeCardReason.Asked, Pcsx2Card, null) { ImageHash = Hash(CardFixtureBuilder.Saves) },
                new WholeCardRecord(oplDamaged.File, "Kingdom Hearts II", NextMorning, 3, WholeCardReason.BeforeGiveMemoryCards, OplCard, null) { ImageHash = Hash(damaged) },
                new WholeCardRecord(opl.File, "Kingdom Hearts II", NextMorning, 3, WholeCardReason.BeforeGiveMemoryCards, OplCard, null) { ImageHash = Hash(CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves)) },
                new WholeCardRecord(ps2.File, "Memory card 1", NextMorning, 3, WholeCardReason.BeforeFormat, Card1, null) { ImageHash = Hash(CardFixtureBuilder.Saves) },
            ],
            Backups().WholeCards());
    }

    [Fact]
    public void AFileOfACardsSizeThatIsntACardGoesInAsItIs()
    {
        var blank = new byte[8 * 1024 * 1024];
        Assert.ThrowsAny<IOException>(() => McImage.Open(blank));

        var card = Backups().BackUpWholeCard(blank, Card1, 4, WholeCardReason.BeforeFormat);

        Assert.Equal(Path.Combine(WholeCards, "Memory card 1 · 2026-11-28 09.30.bin"), card.File);
        Assert.Equal(0, card.Saves);
        Assert.Equal(blank, File.ReadAllBytes(card.File));
    }

    [Fact]
    public void DeleteTakesTheBackupsChosen()
    {
        var backups = Backups();
        var first = backups.BackUp(Kh2Save(1), Card1, null);
        var second = backups.BackUp(Kh2Save(2), Card1, null);
        var fromOpl = backups.BackUp(Kh2Save(3), OplCard, null);
        var other = backups.BackUp(Kh2Save(folder: "BASLUS-21005KH2S01"), Card1, null);
        var card = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat);
        var keptCard = backups.BackUpWholeCard(CardFixtureBuilder.Saves, OplCard, 3, WholeCardReason.Asked);

        // Every backup of the save from memory card 1, by a listing whose names have changed since.
        var chosen = Assert.Single(backups.AllSaves(), save => save.Folder == Kh2 && save.Source.Is(Card1));
        backups.Delete([chosen with { Source = Card1 with { Name = "Memory card 1 (renamed)" } }]);
        backups.Delete(card);

        Assert.False(File.Exists(first.File));
        Assert.False(File.Exists(second.File));
        Assert.False(File.Exists(card.File));
        Assert.True(File.Exists(fromOpl.File));
        Assert.True(File.Exists(other.File));
        Assert.Empty(Backups().Of(Kh2, Card1));
        Assert.Equal([fromOpl.File], Backups().Of(Kh2, OplCard).Select(record => record.File));
        Assert.Equal([keptCard], Backups().WholeCards());
        Assert.Equal(2, Backups().AllSaves().Count);
    }

    [Fact]
    public async Task AKeepStartedDuringAMoveWaitsForItAndLandsInTheNewFolder()
    {
        var backups = Backups();
        backups.BackUp(Kh2Save(1), Card1, null);
        _clock.Now = NextMorning.AddHours(1);
        backups.BackUp(Kh2Save(2), Card1, null);
        var to = Path.Combine(_root, "Elsewhere", "PS2 Saves");
        Task<BackupOutcome>? save = null;
        Task<WholeCardRecord>? card = null;

        // As the move writes its first file, a save and a whole card are kept from other threads (the automatic backup's,
        // an install's), while Settings still names the old folder.
        backups.AfterWrite = file =>
        {
            if (save is null && file.StartsWith(to, StringComparison.OrdinalIgnoreCase))
            {
                save = Task.Run(() => backups.BackUp(Kh2Save(3), Card1, null));
                card = Task.Run(() => backups.BackUpWholeCard(CardFixtureBuilder.Saves, OplCard, 3, WholeCardReason.BeforeInstall));
            }
        };

        // The move dwells after its first file, out of the gate, so a keep that didn't wait for it would be written then.
        var dwelt = false;
        await backups.MoveAsync(
            to,
            new InlineProgress<int>(_ =>
            {
                if (!dwelt)
                {
                    dwelt = true;
                    Thread.Sleep(300);
                }
            }),
            CancellationToken.None);
        var kept = await save!.WaitAsync(TimeSpan.FromSeconds(30));
        var whole = await card!.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.StartsWith(to + Path.DirectorySeparatorChar, kept.File, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(to + Path.DirectorySeparatorChar, whole.File, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.EnumerateFiles(_saves, "*", SearchOption.AllDirectories));
        Assert.Equal(3, backups.Of(Kh2, Card1).Count);
    }

    [Fact]
    public async Task ADeleteOfAWholeCardThatWaitsOutAMoveDeletesItWhereTheMoveTookIt()
    {
        // C17-10: Delete this backup… with the record the tab listed before the move, started as the move writes its first
        // file: it waits, then looks its file up again, so it never deletes nothing silently.
        var backups = Backups();
        var whole = backups.BackUpWholeCard(CardFixtureBuilder.Saves, OplCard, 3, WholeCardReason.Asked);
        backups.BackUp(Kh2Save(1), Card1, null);
        var to = Path.Combine(_root, "Elsewhere", "PS2 Saves");
        Task? delete = null;
        backups.AfterWrite = file =>
        {
            if (delete is null && file.StartsWith(to, StringComparison.OrdinalIgnoreCase))
            {
                delete = Task.Run(() => backups.Delete(whole));
            }
        };

        var dwelt = false;
        await backups.MoveAsync(
            to,
            new InlineProgress<int>(_ =>
            {
                if (!dwelt)
                {
                    dwelt = true;
                    Thread.Sleep(300);
                }
            }),
            CancellationToken.None);
        await delete!.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Empty(backups.WholeCards());
        Assert.Empty(Directory.EnumerateFiles(to, "*.ps2", SearchOption.AllDirectories));
        Assert.Single(backups.Of(Kh2, Card1));
    }

    [Fact]
    public async Task AMoveIsForgottenOnceSettingsNamesAnotherFolder()
    {
        var backups = Backups();
        var from = _saves;
        backups.BackUp(Kh2Save(1), Card1, null);
        var to = Path.Combine(_root, "Elsewhere", "PS2 Saves");
        await backups.MoveAsync(to, null, CancellationToken.None);

        // Settings names the new folder, looking at the backups there before it names the old one again with nothing to
        // move (C15-7): a keep then goes where Settings says, not where the move went.
        _saves = to;
        Assert.Null(backups.FolderProblem());
        _saves = from;
        var kept = backups.BackUp(Kh2Save(2), Card1, null);

        Assert.StartsWith(from + Path.DirectorySeparatorChar, kept.File, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AFolderInTheSavesFolderOrHoldingItIsOneTheBackupsCantMoveTo()
    {
        var backups = Backups();

        Assert.Equal($"\"{Path.Combine(_saves, "Inside")}\" is in the saves folder itself.", backups.CantMoveTo(Path.Combine(_saves, "Inside")));
        Assert.Equal($"\"{_root}\" holds the saves folder itself.", backups.CantMoveTo(_root));
        Assert.Null(backups.CantMoveTo(Path.Combine(_root, "Elsewhere")));
    }

    // A whole card's backup an open format's record names moves with its record, and Delete this backup…
    // refuses it while that record is open, as Delete backups… does a save's.
    [Fact]
    public async Task AWholeCardBackupAFormatsRecordNamesFollowsAMoveAndIsntDeleted()
    {
        var backups = Backups();
        var card = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat);
        var jobs = new CardJobs(new SaveBackupStore(Database), Data);
        jobs.Open(
            new CardJobRecord(0, CardJobKind.FormatRealCard, Card1, string.Empty, string.Empty, string.Empty, false, null, null, card.File, [], [Kh2], NextMorning),
            null,
            null);

        var to = Path.Combine(_root, "Elsewhere", "PS2 Saves");
        await backups.MoveAsync(to, new InlineProgress<int>(_ => { }), CancellationToken.None);

        var named = Assert.Single(jobs.OpenFor(Card1)).BackupFile!;
        Assert.Equal(Path.Combine(to, "Whole cards", Path.GetFileName(card.File)), named);
        Assert.True(File.Exists(named));

        _saves = to;
        var whole = Assert.Single(Backups().WholeCards());
        var refused = Assert.Throws<SaveBackupException>(() => Backups().Delete(whole));
        Assert.Equal("The backup of Memory card 1 made 28 Nov 2026, 09:30 is the copy from before a change that didn't finish. Loadout needs it to put the card back.", refused.Message);
        Assert.True(File.Exists(named));
        Assert.Single(Backups().WholeCards());
    }

    [Fact]
    public async Task MoveTakesEveryBackupAndItsRecords()
    {
        var backups = Backups();
        var save = backups.BackUp(Kh2Save(1), Card1, null);
        _clock.Now = NextMorning.AddHours(1);
        var newer = backups.BackUp(Kh2Save(2), Card1, null);
        var card = backups.BackUpWholeCard(CardFixtureBuilder.Saves, OplCard, 3, WholeCardReason.BeforeGiveMemoryCards);
        var web = Path.Combine(_saves, "From the web");
        Directory.CreateDirectory(web);
        File.WriteAllBytes(Path.Combine(web, "kh2.psu"), Psu.Write(Kh2Save(5)));

        // A job on a memory card names the save's backup it made first.
        var jobs = new CardJobs(new SaveBackupStore(Database), Data);
        jobs.Open(
            new CardJobRecord(0, CardJobKind.DeleteRealCard, Card1, string.Empty, Kh2, "KINGDOM HEARTS II", false, null, null, newer.File, [], [Kh2], NextMorning),
            null,
            null);

        var to = Path.Combine(_root, "Elsewhere", "PS2 Saves");
        var reported = new List<int>();
        await backups.MoveAsync(to, new InlineProgress<int>(reported.Add), CancellationToken.None);

        // Nothing is left behind, and the records follow before the folder is changed in Settings.
        Assert.Empty(Directory.EnumerateFiles(_saves, "*", SearchOption.AllDirectories));
        Assert.Equal(
            [Path.Combine(to, "Kingdom Hearts II", Path.GetFileName(newer.File)), Path.Combine(to, "Kingdom Hearts II", Path.GetFileName(save.File))],
            Backups().Of(Kh2, Card1).Select(record => record.File));
        Assert.Equal(100, reported[^1]);
        Assert.Equal(Path.Combine(to, "Kingdom Hearts II", Path.GetFileName(newer.File)), Assert.Single(jobs.OpenFor(Card1)).BackupFile);

        _saves = to;
        var moved = Backups();
        var records = moved.Of(Kh2, Card1);
        Assert.Equal([true, true], records.Select(record => record.Usable));
        Assert.Equal([false, true], records.Select(record => record.IsFirst));
        Assert.Equal(Kh2Save(1).ContentHash, moved.Read(records[1]).ContentHash);
        var movedCard = Assert.Single(moved.WholeCards());
        Assert.Equal(card with { File = Path.Combine(to, "Whole cards", Path.GetFileName(card.File)) }, movedCard);
        Assert.Equal(CardFixtureBuilder.Saves, File.ReadAllBytes(movedCard.File));
        var stray = Assert.Single(moved.AllSaves(), item => item.Source.Kind == CardSourceKind.Unknown);
        Assert.Equal(Path.Combine(to, "From the web", "kh2.psu"), stray.Newest.File);
        Assert.Equal(new SaveBackupTotals(2, 3, Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length)), moved.Totals());
    }

    [Fact]
    public void BackingUpAgainAfterTheFolderWasDeletedRecordsTheNewCopy()
    {
        var first = Backups().BackUp(Kh2Save(1), Card1, null);
        var card = Backups().BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);

        // The user deletes the whole folder; its records stay until the folder is there again.
        Directory.Delete(_saves, recursive: true);
        var again = Backups().BackUp(Kh2Save(1), Card1, null);
        var cardAgain = Backups().BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat);

        Assert.Equal(new BackupOutcome(false, first.File), again);
        Assert.Equal(card.File, cardAgain.File);
        var record = Assert.Single(Backups().Of(Kh2, Card1));
        Assert.Equal((true, true), (record.Usable, record.IsFirst));
        Assert.Equal(WholeCardReason.BeforeFormat, Assert.Single(Backups().WholeCards()).Reason);

        // Another save made in the same minute after the folder was deleted again.
        Directory.Delete(_saves, recursive: true);
        var changed = Backups().BackUp(Kh2Save(2), Card1, null);

        Assert.Equal(first.File, changed.File);
        Assert.Equal(Kh2Save(2).ContentHash, Assert.Single(Backups().Of(Kh2, Card1), item => item.Usable).ContentHash);
        Assert.Single(new SaveBackupStore(Database).Backups());
    }

    [Fact]
    public void AListingWhileABackupIsRecordedDoesntTakeItsSource()
    {
        var backups = Backups();

        // Another listing (the tab, while the automatic backup runs) finds the new file before its record is written.
        backups.BeforeRecord = _ =>
        {
            Backups().AllSaves();
            Backups().WholeCards();
        };
        var made = backups.BackUp(Kh2Save(), Card1, null);
        var card = backups.BackUpWholeCard(CardFixtureBuilder.Saves, OplCard, 3, WholeCardReason.BeforeGiveMemoryCards);

        var save = Assert.Single(Backups().AllSaves());
        Assert.Equal((Card1, made.File), (save.Source, save.Newest.File));
        Assert.Equal(card, Assert.Single(Backups().WholeCards()));
    }

    [Fact]
    public void ACrashBeforeABackupIsCompleteLeavesNothingListed()
    {
        var backups = Backups();
        backups.AfterWrite = _ => throw new InvalidOperationException("The PC went off.");

        Assert.Throws<InvalidOperationException>(() => backups.BackUp(Kh2Save(), Card1, null));
        Assert.Throws<InvalidOperationException>(() => backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.BeforeFormat));

        // Each listing deletes what was left of them, an hour after or later (a younger one may be another Loadout's).
        foreach (var left in Directory.EnumerateFiles(_saves, "*" + BackupFiles.Partial, SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(left, (_clock.Now - BackupFiles.PartialAge).UtcDateTime);
        }

        var after = Backups();
        Assert.Empty(after.AllSaves());
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(_saves, "Kingdom Hearts II")));
        Assert.Empty(after.WholeCards());
        Assert.Empty(Directory.EnumerateFiles(_saves, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task AMoveFromAFolderThatIsAwayMovesNothing()
    {
        var backups = Backups();
        var save = backups.BackUp(Kh2Save(), Card1, null);
        var card = backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);
        Directory.Move(_saves, Path.Combine(_root, "Away"));
        var to = Path.Combine(_root, "Elsewhere", "PS2 Saves");

        var failed = await Assert.ThrowsAsync<SaveBackupException>(() => backups.MoveAsync(to, null, CancellationToken.None));

        Assert.False(string.IsNullOrWhiteSpace(failed.Message));
        Assert.False(Directory.Exists(to));
        var store = new SaveBackupStore(Database);
        Assert.Equal([save.File], store.Backups().Select(record => record.File));
        Assert.Equal([card.File], store.WholeCards().Select(item => item.File));
    }

    [Fact]
    public void AMovedFolderWithAnotherFileUnderTheSameNameKeepsThemApart()
    {
        var made = Backups().BackUp(Kh2Save(1), Card1, null);
        var card = Backups().BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);
        var moved = Path.Combine(_root, "Moved", "PS2 Saves");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(_saves, moved);
        _saves = moved;

        // Another version of the save, saved in the same minute, and another file, under the same names.
        File.WriteAllBytes(Path.Combine(moved, "Kingdom Hearts II", Path.GetFileName(made.File)), Psu.Write(Kh2Save(2)));
        File.WriteAllBytes(Path.Combine(moved, "Whole cards", Path.GetFileName(card.File)), [1, 2, 3]);

        var save = Assert.Single(Backups().AllSaves());
        Assert.Equal((CardSourceKind.Unknown, Kh2Save(2).ContentHash), (save.Source.Kind, save.Newest.ContentHash));
        Assert.Empty(Backups().Of(Kh2, Card1));
        Assert.Equal(CardSourceKind.Unknown, Assert.Single(Backups().WholeCards()).Source.Kind);
    }

    [Fact]
    public void AJobsBackupIsNeitherTrimmedNorDeleted()
    {
        var backups = Backups();
        var jobs = new CardJobs(new SaveBackupStore(Database), Data);
        var files = new List<string>();
        for (var i = 0; i < 8; i++)
        {
            _clock.Now = NextMorning.AddDays(i);
            files.Add(backups.BackUp(Kh2Save(i, SavedAt.AddDays(i)), Card1, null).File);
            if (i == 1)
            {
                // A delete of the save from memory card 1 that didn't finish names this backup.
                jobs.Open(
                    new CardJobRecord(0, CardJobKind.DeleteRealCard, Card1, string.Empty, Kh2, "KINGDOM HEARTS II", false, null, null, files[1], [], [Kh2], NextMorning),
                    null,
                    null);
            }
        }

        Assert.True(File.Exists(files[1]));
        Assert.False(File.Exists(files[2]));
        Assert.Contains(files[1], backups.Of(Kh2, Card1).Select(record => record.File));

        var chosen = Assert.Single(backups.AllSaves());
        var refused = Assert.Throws<SaveBackupException>(() => backups.Delete([chosen]));

        Assert.EndsWith("before a change that didn't finish. Loadout needs it to put the card back.", refused.Message, StringComparison.Ordinal);
        Assert.All(new[] { files[0], files[1], files[3], files[4], files[5], files[6], files[7] }, file => Assert.True(File.Exists(file)));
        Assert.Equal(7, Backups().Of(Kh2, Card1).Count);
    }

    [Fact]
    public void TotalsNeverGoBelowNothingWhileTheFolderIsAway()
    {
        var backups = Backups();
        backups.BackUp(Kh2Save(), Card1, null);
        backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);
        Directory.Move(_saves, Path.Combine(_root, "Away"));

        Assert.Equal(new SaveBackupTotals(1, 1, 0), Backups().Totals());
    }

    [Fact]
    public async Task AMoveCancelledMidwayGoesOnWhenRunAgain()
    {
        var backups = Backups();
        backups.BackUp(Kh2Save(), Card1, null);
        backups.BackUp(Kh2Save(folder: "BASLUS-21005KH2S01"), Card1, null);
        backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);
        var to = Path.Combine(_root, "Elsewhere", "PS2 Saves");
        using var cancel = new CancellationTokenSource();

        // Cancelled once the first file is moved.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => backups.MoveAsync(to, new InlineProgress<int>(_ => cancel.Cancel()), cancel.Token));

        Assert.Single(Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories));
        Assert.Equal(2, Backups().AllSaves().Count);
        Assert.Single(Backups().WholeCards());

        await backups.MoveAsync(to, null, CancellationToken.None);

        var moved = Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories).ToList();
        Assert.Equal(3, moved.Count);
        Assert.DoesNotContain(moved, file => file.Contains(" (2)", StringComparison.Ordinal));
        Assert.Empty(Directory.EnumerateFiles(_saves, "*", SearchOption.AllDirectories));
        Assert.All(Backups().AllSaves(), save => Assert.StartsWith(to, save.Newest.File, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AMoveThatFailsMidwayLeavesEveryBackupListed()
    {
        var backups = Backups();
        backups.BackUp(Kh2Save(), Card1, null);
        backups.BackUp(Kh2Save(folder: "BASLUS-21005KH2S01"), Card1, null);
        backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);
        var to = Path.Combine(_root, "Elsewhere", "PS2 Saves");
        var writes = 0;
        backups.AfterWrite = _ =>
        {
            if (++writes == 2)
            {
                throw new IOException("There is not enough space on the disk.");
            }
        };

        await Assert.ThrowsAsync<SaveBackupException>(() => backups.MoveAsync(to, null, CancellationToken.None));

        var after = Backups();
        var saves = after.AllSaves();
        Assert.Equal(2, saves.Count);
        Assert.All(saves, save => Assert.True(after.Of(save.Folder, Card1).Single().Usable));
        Assert.True(File.Exists(Assert.Single(after.WholeCards()).File));
        Assert.Empty(Directory.EnumerateFiles(_root, "*.loadout-new", SearchOption.AllDirectories));
    }

    [Fact]
    public void AListingLeavesAFileAnotherLoadoutMayStillBeWriting()
    {
        // Two Loadouts at once: a backup's file still being written younger than an hour may be the other one's; one older is
        // what a crash left, and a listing deletes it, beside the saves and the whole cards.
        var backups = Backups();
        backups.BackUp(Kh2Save(), Card1, null);
        backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked);
        string[] young = [Path.Combine(_saves, Guid.NewGuid().ToString("N") + BackupFiles.Partial), Path.Combine(WholeCards, Guid.NewGuid().ToString("N") + BackupFiles.Partial)];
        string[] old = [Path.Combine(_saves, Guid.NewGuid().ToString("N") + BackupFiles.Partial), Path.Combine(WholeCards, Guid.NewGuid().ToString("N") + BackupFiles.Partial)];
        foreach (var file in young.Concat(old))
        {
            File.WriteAllText(file, "half a backup");
            File.SetLastWriteTimeUtc(file, (_clock.Now - (young.Contains(file) ? TimeSpan.FromMinutes(59) : TimeSpan.FromHours(1))).UtcDateTime);
        }

        Assert.Single(backups.AllSaves());
        Assert.Single(backups.WholeCards());

        Assert.All(young, file => Assert.Equal("half a backup", File.ReadAllText(file)));
        Assert.All(old, file => Assert.False(File.Exists(file)));
    }

    [Fact]
    public async Task ASavesFolderThatIsntAFullPathIsAProblem()
    {
        const string Relative = "PS2 Saves of a Loadout test";
        var stray = Path.GetFullPath(Relative);
        _saves = Relative;
        try
        {
            var backups = Backups();

            Assert.Contains(Relative, backups.FolderProblem(), StringComparison.Ordinal);
            Assert.Throws<SaveBackupException>(() => backups.BackUp(Kh2Save(), Card1, null));
            Assert.Throws<SaveBackupException>(() => backups.BackUpWholeCard(CardFixtureBuilder.Saves, Card1, 3, WholeCardReason.Asked));
            Assert.Empty(backups.AllSaves());
            Assert.Empty(backups.WholeCards());
            await Assert.ThrowsAsync<SaveBackupException>(() => backups.MoveAsync(Path.Combine(_root, "To"), null, CancellationToken.None));
            Assert.False(Directory.Exists(stray));
        }
        finally
        {
            TempDirectory.Delete(stray);
        }
    }

    [Fact]
    public async Task AMoveGoesOnlyToAFullPath()
    {
        const string Relative = "Elsewhere of a Loadout test";
        var stray = Path.GetFullPath(Relative);
        try
        {
            var backups = Backups();
            var made = backups.BackUp(Kh2Save(), Card1, null);

            await Assert.ThrowsAsync<ArgumentException>(() => backups.MoveAsync(Relative, null, CancellationToken.None));

            Assert.Equal(made.File, Assert.Single(Backups().AllSaves()).Newest.File);
            Assert.False(Directory.Exists(stray));
        }
        finally
        {
            TempDirectory.Delete(stray);
        }
    }

    [Fact]
    public async Task AMoveNeverGoesIntoOrAroundTheSavesFolder()
    {
        _saves = Path.Combine(_root, "Documents", "PS2 Saves");
        var backups = Backups();
        var made = backups.BackUp(Kh2Save(), Card1, null);

        // Documents holds the saves folder; a folder in it, and the folder itself, are in it: each says which (10a's P5, G1).
        foreach (var (to, why) in new[] { (Path.Combine(_root, "Documents"), "holds"), (Path.Combine(_saves, "sub"), "is in"), (_saves, "is") })
        {
            var refused = await Assert.ThrowsAsync<SaveBackupException>(() => backups.MoveAsync(to, null, CancellationToken.None));
            Assert.Equal("\"" + to + "\" " + why + " the saves folder itself.", refused.Message);
            Assert.Equal(refused.Message, backups.CantMoveTo(to));
        }

        Assert.Equal(made.File, Assert.Single(Backups().AllSaves()).Newest.File);
        Assert.True(File.Exists(made.File));
        Assert.False(Directory.Exists(Path.Combine(_saves, "sub")));
    }

    [Fact]
    public void AFileThatCantBeReadNowKeepsTheRecordThatWouldFollowIt()
    {
        var made = Backups().BackUp(Kh2Save(), Card1, null);
        var moved = Path.Combine(_root, "OneDrive", "Documents", "PS2 Saves");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(_saves, moved);
        _saves = moved;
        var file = Path.Combine(moved, "Kingdom Hearts II", Path.GetFileName(made.File));

        // A sync client holds the file without sharing it: the record stays as it is, and the file isn't taken for another.
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var held = Assert.Single(Backups().AllSaves());
            Assert.Equal((Card1, made.File), (held.Source, held.Newest.File));
        }

        var save = Assert.Single(Backups().AllSaves());
        Assert.Equal((Card1, file), (save.Source, save.Newest.File));
        Assert.True(Assert.Single(Backups().Of(Kh2, Card1)).Usable);
    }

    [Fact]
    public void AFileThatCouldntBeReadWhenItsRecordWasFollowedIsntTakenForOneWithoutARecord()
    {
        var made = Backups().BackUp(Kh2Save(), Card1, null);
        var moved = Path.Combine(_root, "OneDrive", "Documents", "PS2 Saves");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(_saves, moved);
        _saves = moved;
        var file = Path.Combine(moved, "Kingdom Hearts II", Path.GetFileName(made.File));
        var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var backups = Backups();

        // The sync client lets go of the file once the records are read, before the folder is looked through for files
        // without one: that file is still the one the record would follow.
        backups.BeforeScan = held.Dispose;
        var save = Assert.Single(backups.AllSaves());

        Assert.Equal((Card1, made.File), (save.Source, save.Newest.File));
        Assert.DoesNotContain(new SaveBackupStore(Database).Backups(), record => record.Source.Kind == CardSourceKind.Unknown);
        Assert.Equal(file, Assert.Single(Backups().AllSaves()).Newest.File);
    }

    [Fact]
    public async Task AMoveLeavesAFileItCantReadNowWhereItIsWithItsRecordThere()
    {
        var made = Backups().BackUp(Kh2Save(), Card1, null);
        var moved = Path.Combine(_root, "OneDrive", "Documents", "PS2 Saves");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        Directory.Move(_saves, moved);
        _saves = moved;
        var file = Path.Combine(moved, "Kingdom Hearts II", Path.GetFileName(made.File));
        var to = Path.Combine(_root, "Elsewhere", "PS2 Saves");

        // A sync client holds the file without sharing it while the backups move: it can't go, so the move stops there.
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.ThrowsAsync<SaveBackupException>(() => Backups().MoveAsync(to, null, CancellationToken.None));
        }

        // The file stays where it was, and its record names it there: neither folder's listing drops it.
        Assert.True(File.Exists(file));
        Assert.Equal(file, Assert.Single(new SaveBackupStore(Database).Backups()).File);
        foreach (var root in new[] { to, moved })
        {
            _saves = root;
            var save = Assert.Single(Backups().AllSaves());
            Assert.Equal((Card1, file), (save.Source, save.Newest.File));
        }

        // Moved again once it can be read, it goes with its record.
        _saves = moved;
        await Backups().MoveAsync(to, null, CancellationToken.None);
        _saves = to;
        var there = Assert.Single(Backups().AllSaves());
        Assert.Equal((Card1, Path.Combine(to, "Kingdom Hearts II", Path.GetFileName(made.File))), (there.Source, there.Newest.File));
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void AListingByAnotherInstanceNeverReplacesABackupsRecord()
    {
        var writer = Backups();
        var lister = Backups();
        Directory.CreateDirectory(_saves);
        BackupOutcome? made = null;
        WholeCardRecord? card = null;

        // The writer records a backup after the lister read the records and before it looks for files without one.
        lister.BeforeScan = () => made ??= writer.BackUp(Kh2Save(), Card1, null);
        lister.AllSaves();
        Directory.CreateDirectory(WholeCards);
        lister.BeforeScan = () => card ??= writer.BackUpWholeCard(CardFixtureBuilder.Saves, OplCard, 3, WholeCardReason.BeforeGiveMemoryCards);
        lister.WholeCards();

        var save = Assert.Single(Backups().AllSaves());
        Assert.Equal((Card1, made!.File), (save.Source, save.Newest.File));
        Assert.Equal(card, Assert.Single(Backups().WholeCards()));
    }

    [Fact]
    public void ABackupStaysASuccessWhenItsTrimCantReadTheJobs()
    {
        var backups = Backups();

        // The jobs can't be read once the backup is written and before it is trimmed.
        backups.BeforeRecord = _ =>
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Database, Pooling = false }.ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE card_jobs RENAME TO card_jobs_away;";
            command.ExecuteNonQuery();
        };

        var made = backups.BackUp(Kh2Save(), Card1, null);

        Assert.False(made.Same);
        Assert.True(File.Exists(made.File));
        Assert.Equal(made.File, Assert.Single(new SaveBackupStore(Database).Backups()).File);
    }

    // Takes writing away from the current user on a folder and all it holds, until disposed.
    [SupportedOSPlatform("windows")]
    private static Undo DenyWrites(string folder)
    {
        var info = new DirectoryInfo(folder);
        var rule = new FileSystemAccessRule(
            WindowsIdentity.GetCurrent().User!,
            FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes | FileSystemRights.WriteAttributes,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Deny);
        var security = info.GetAccessControl();
        security.AddAccessRule(rule);
        info.SetAccessControl(security);
        return new Undo(() =>
        {
            var back = info.GetAccessControl();
            back.RemoveAccessRule(rule);
            info.SetAccessControl(back);
        });
    }

    private sealed class Undo(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}

/// <summary>A clock that stands still until a test moves it.</summary>
internal sealed class StillClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Progress reported at once, on the thread that reports it.</summary>
internal sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
