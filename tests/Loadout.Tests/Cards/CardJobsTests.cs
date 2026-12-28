using System.Security.Cryptography;
using Loadout.Persistence;

namespace Loadout.Cards;

public sealed class CardJobsTests : IDisposable
{
    private static readonly DateTimeOffset Started = SaveBackupsTests.NextMorning;

    private static readonly CardSource Card1 = SaveBackupsTests.Card1;

    private static readonly CardSource OplCard = SaveBackupsTests.OplCard;

    private static readonly CardSource DriveCard = new(
        CardSourceKind.OplOnDrive, "volume:1A2B3C4D|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II");

    // A memory card of a PS2 that gives no console key.
    private static readonly CardSource NoKey = new(CardSourceKind.Unknown, string.Empty, "Memory card 1", "Memory card 1", "memory card 1");

    // OPL's card as it is on the PS2, without ECC.
    private static readonly byte[] OldImage = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-card-jobs-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private string Data => Path.Combine(_root, "data");

    private string Saves => Path.Combine(_root, "PS2 Saves");

    private string JobFolder => Path.Combine(Data, "card-jobs");

    // Opened anew each time, as Loadout opens them on each run.
    private SaveBackupStore Store() => new(TestDatabase.At(Path.Combine(Data, "loadout.sqlite")));

    private CardJobs Jobs() => new(Store(), Data);

    private SaveBackups Backups()
    {
        var store = Store();
        return new SaveBackups(store, new CardJobs(store, Data), () => Saves, _ => null, new StillClock(Started));
    }

    private static CardJobRecord Job(CardJobKind kind, CardSource source) =>
        new(0, kind, source, "SLUS_210.05_0", string.Empty, string.Empty, false, null, null, null, [], [], Started);

    [Fact]
    public void AJobIsOpenUntilClosed()
    {
        var files = new List<(string Name, long Size)> { ("icon.sys", 964), ("BISLPM" + (char)0xE9, 3000), ("empty.dat", 0) };
        var job = new CardJobRecord(
            0, CardJobKind.WriteRealCard, Card1, string.Empty, SaveBackupsTests.Kh2, "KINGDOM HEARTS II", true, "old-hash", "new-hash", null, files, [SaveBackupsTests.Kh2, "BOOT", "GTA3."], Started)
        {
            FileHashes = [("icon.sys", "aa"), ("BISLPM" + (char)0xE9, "bb")],
            FileCuts = [("icon.sys", 0, "cc"), ("icon.sys", 56, "dd"), ("BISLPM" + (char)0xE9, 0, "cc")],
        };

        var opened = Jobs().Open(job, null, null);

        Assert.NotEqual(0, opened.Id);
        var found = Assert.Single(Jobs().OpenFor(Card1));
        Assert.Equal(opened.Id, found.Id);
        Assert.Equal(
            (CardJobKind.WriteRealCard, Card1, string.Empty, SaveBackupsTests.Kh2, "KINGDOM HEARTS II", true, "old-hash", "new-hash", (string?)null, Started),
            (found.Kind, found.Source, found.CardName, found.Folder, found.Title, found.Replacing, found.OldHash, found.NewHash, found.BackupFile, found.Started));
        Assert.Equal(files, found.Files);
        Assert.Equal([SaveBackupsTests.Kh2, "BOOT", "GTA3."], found.CardFolders);
        Assert.Equal(job.FileHashes, found.FileHashes);
        Assert.Equal(job.FileCuts, found.FileCuts);

        // How the job saw its change end is kept once it is noted, and only then.
        Assert.Equal(CardJobEnd.NotKnown, found.Ended);
        foreach (var end in new[] { CardJobEnd.Failed, CardJobEnd.TakenOut })
        {
            Jobs().NoteEnded(found, end);
            Assert.Equal(end, Assert.Single(Jobs().OpenFor(Card1)).Ended);
        }

        // A record without them, as an older Loadout's, says so.
        var without = Jobs().Open(job with { FileHashes = null, FileCuts = null }, null, null);
        Assert.Null(Assert.Single(Jobs().OpenFor(Card1), each => each.Id == without.Id).FileCuts);
        Jobs().Close(without);

        Jobs().Close(found);

        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public void ItsOwnBackupIsDeletedAtCloseASavesBackupNever()
    {
        var psu = Backups().BackUp(SaveBackupsTests.Kh2Save(), Card1, null).File;
        var jobs = Jobs();
        var deleting = jobs.Open(Job(CardJobKind.DeleteRealCard, Card1) with { Folder = SaveBackupsTests.Kh2, BackupFile = psu }, null, null);
        var drive = jobs.Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, [(0x4200, new byte[512])]);

        // The card as it was, raw, in Loadout's data folder, with its SHA-256.
        Assert.Equal(psu, deleting.BackupFile);
        Assert.Equal(JobFolder, Path.GetDirectoryName(drive.BackupFile));
        Assert.Equal(OldImage, File.ReadAllBytes(drive.BackupFile!));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(OldImage)), drive.OldHash);
        Assert.Equal(drive.BackupFile, Assert.Single(Jobs().OpenFor(DriveCard)).BackupFile);

        jobs.Close(deleting);
        jobs.Close(drive);

        Assert.True(File.Exists(psu));
        Assert.Equal(SaveBackupsTests.Kh2Save().ContentHash, Assert.Single(Backups().Of(SaveBackupsTests.Kh2, Card1)).ContentHash);
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        Assert.Empty(Jobs().OpenFor(DriveCard));
        Assert.Empty(Jobs().OpenFor(Card1));
    }

    [Fact]
    public void AnOpenJobListsItsBackupAndDeletingItClosesTheRecord()
    {
        var drive = Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, [(0x4200, new byte[512])]);

        var backups = Backups();
        var listed = Assert.Single(backups.WholeCards());
        Assert.Equal(new WholeCardRecord(drive.BackupFile!, "Kingdom Hearts II", Started, 3, WholeCardReason.CutChange, DriveCard, drive.Id) { ImageHash = drive.OldHash }, listed);
        Assert.Equal(new SaveBackupTotals(0, 0, 0), backups.Totals());

        backups.Delete(listed);

        Assert.Empty(Jobs().OpenFor(DriveCard));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        Assert.Empty(Backups().WholeCards());
    }

    // One whose own files don't add up lists no save though they may be there: its record is told as that, never as "0 saves".
    [Fact]
    public void AnOpenJobsBackupThatCantBeListedSaysSo()
    {
        var damaged = (byte[])OldImage.Clone();
        damaged.AsSpan(0, 512).Clear();
        Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard), damaged, [(0x4200, new byte[512])]);

        var listed = Assert.Single(Backups().WholeCards());

        Assert.Equal((WholeCardReason.CutChange, 0, true, (int?)null), (listed.Reason, listed.Saves, listed.Unlisted, listed.SavesShown));
    }

    [Fact]
    public void KeepJobBackupLeavesACutChangeWholeCard()
    {
        var drive = Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, [(0x4200, new byte[512])]);

        var kept = Backups().KeepJobBackup(drive);

        Assert.Equal(
            new WholeCardRecord(
                Path.Combine(Saves, "Whole cards", "OPL SLUS_210.05_0 · 2026-11-28 09.30.ps2"), "Kingdom Hearts II", Started, 3, WholeCardReason.CutChange, DriveCard, drive.Id) { ImageHash = drive.OldHash },
            kept);
        var image = McImage.Open(File.ReadAllBytes(kept.File));
        Assert.True(image.HasEcc);
        Assert.True(image.Check.Ok);
        Assert.Empty(Jobs().OpenFor(DriveCard));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        Assert.Equal([kept], Backups().WholeCards());
    }

    [Fact]
    public void KeepJobBackupLeavesTheJobOpenWhileTheSavesFoldersDriveIsErased()
    {
        var drive = Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, null);
        var backups = Backups();
        backups.FolderHeld = _ => "it is being prepared for the PS2";

        Assert.Throws<SaveBackupException>(() => backups.KeepJobBackup(drive));

        // The next Connect, or the drive plugged in again, does it then.
        Assert.False(Directory.Exists(Saves));
        Assert.Single(Jobs().OpenFor(DriveCard));
        backups.FolderHeld = _ => null;
        backups.KeepJobBackup(drive);
        Assert.Empty(Jobs().OpenFor(DriveCard));
    }

    [Fact]
    public void AJobWhoseBackupCantBeWrittenIsntOpened()
    {
        // A file where the jobs' folder should be.
        Directory.CreateDirectory(Data);
        File.WriteAllBytes(JobFolder, []);

        Assert.Throws<SaveBackupException>(() => Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, null));

        Assert.Empty(Jobs().OpenFor(DriveCard));

        // The job was never recorded: the first one recorded once the backup can be written is job 1.
        File.Delete(JobFolder);
        Assert.Equal(1, Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, null).Id);
    }

    [Fact]
    public void OpenTakesTheOldImagesOwnHash()
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(OldImage));

        Assert.Throws<ArgumentException>(() => Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard) with { OldHash = new string('0', 64) }, OldImage, null));

        Assert.Empty(Jobs().OpenFor(DriveCard));
        Assert.False(Directory.Exists(JobFolder) && Directory.EnumerateFiles(JobFolder).Any());
        var opened = Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard) with { OldHash = hash.ToUpperInvariant() }, OldImage, null);
        Assert.Equal(hash, opened.OldHash, ignoreCase: true);
    }

    [Fact]
    public void KeepJobBackupRefusesABackupChangedSince()
    {
        var drive = Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, null);
        SaveBackupsTests.Flip(drive.BackupFile!);

        Assert.Throws<SaveBackupException>(() => Backups().KeepJobBackup(drive));

        // The job stays open with its backup, and no whole card was made of it.
        Assert.Equal(drive.Id, Assert.Single(Jobs().OpenFor(DriveCard)).Id);
        Assert.Equal(drive.BackupFile, Assert.Single(Backups().WholeCards()).File);
        Assert.False(Directory.Exists(Path.Combine(Saves, "Whole cards")) && Directory.EnumerateFiles(Path.Combine(Saves, "Whole cards")).Any());
    }

    [Fact]
    public void TwoJobsStartedInTheSameMillisecondKeepTheirOwnFiles()
    {
        CardJobRecord? first = null;
        var second = Jobs();

        // While the second picks its files' name, the first, started at the same time, is opened whole; then the second
        // fails on purpose: a folder where its backup goes.
        second.AfterStem = stem =>
        {
            first ??= Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, [(0x4200, new byte[512])]);
            if (!File.Exists(stem + ".bin"))
            {
                Directory.CreateDirectory(stem + ".bin");
            }
        };

        Assert.Throws<SaveBackupException>(() => second.Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, [(0x4200, new byte[512])]));

        var kept = Assert.Single(Jobs().OpenFor(DriveCard));
        Assert.Equal(first!.Id, kept.Id);
        Assert.Equal(OldImage, File.ReadAllBytes(kept.BackupFile!));
        Assert.Equal(0x4200, Assert.Single(Jobs().NewRanges(kept)).Offset);
    }

    [Fact]
    public void TwoJobsStartedInTheSameMillisecondBothOpen()
    {
        CardJobRecord? first = null;
        var second = Jobs();
        second.AfterStem = _ => first ??= Jobs().Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, [(0x4200, new byte[512])]);

        var opened = second.Open(Job(CardJobKind.WriteOplHdd, OplCard), OldImage, null);

        Assert.NotEqual(first!.BackupFile, opened.BackupFile);
        Assert.Equal(OldImage, File.ReadAllBytes(Assert.Single(Jobs().OpenFor(DriveCard)).BackupFile!));
        Assert.Equal(OldImage, File.ReadAllBytes(Assert.Single(Jobs().OpenFor(OplCard)).BackupFile!));
    }

    [Fact(Timeout = 30_000)]
    public async Task AJobWithNoFreeNameFailsAtOnce()
    {
        // Every name it tries is taken: it fails as a backup that can't be written, never waits.
        var jobs = Jobs();
        jobs.Suffix = () => "00000000";
        Directory.CreateDirectory(JobFolder);
        var name = "job " + Started.UtcDateTime.ToString("yyyy-MM-dd HH.mm.ss.fff", System.Globalization.CultureInfo.InvariantCulture) + " 00000000.bin";
        File.WriteAllBytes(Path.Combine(JobFolder, name), [7]);

        await Assert.ThrowsAsync<SaveBackupException>(() => Task.Run(() => jobs.Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, null)));

        Assert.Empty(Jobs().OpenFor(DriveCard));
        Assert.Equal([7], File.ReadAllBytes(Path.Combine(JobFolder, name)));
    }

    [Fact]
    public void AJobThatFailsNeverDeletesFilesItDidntWrite()
    {
        // Another job's files under the very name this one picked.
        var jobs = Jobs();
        jobs.AfterStem = stem =>
        {
            File.WriteAllBytes(stem + ".bin", [1, 2, 3]);
            File.WriteAllBytes(stem + ".ranges", [4, 5, 6]);
        };

        Assert.Throws<SaveBackupException>(() => jobs.Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, null));

        Assert.Equal(2, Directory.GetFiles(JobFolder).Length);
        Assert.Empty(Jobs().OpenFor(DriveCard));
    }

    [Fact]
    public void OpenForGoesByTheCardsKindAndKey()
    {
        var jobs = Jobs();
        var card1 = jobs.Open(Job(CardJobKind.WriteRealCard, Card1), null, null);
        var card2 = jobs.Open(Job(CardJobKind.FormatRealCard, Card1 with { Key = "c0ffee|2", Name = "Memory card 2" }), null, null);
        var oplHdd = jobs.Open(Job(CardJobKind.WriteOplHdd, OplCard), OldImage, null);
        var drive = jobs.Open(Job(CardJobKind.WriteDrive, DriveCard), null, null);
        var otherPs2 = jobs.Open(Job(CardJobKind.WriteRealCard, Card1 with { Key = "beef|1" }), null, null);
        var noKey = jobs.Open(Job(CardJobKind.DeleteRealCard, NoKey), null, null);

        // Names change with the installed games: the kind and the key tell the card.
        Assert.Equal([card1.Id], jobs.OpenFor(Card1 with { Name = "Memory card 1 (renamed)", SentenceName = "renamed" }).Select(job => job.Id));
        Assert.Equal([oplHdd.Id], jobs.OpenFor(OplCard with { Name = "Kingdom Hearts II Final Mix", FileStem = "OPL other" }).Select(job => job.Id));
        Assert.Equal([drive.Id], jobs.OpenFor(DriveCard).Select(job => job.Id));
        Assert.Empty(jobs.OpenFor(DriveCard with { Kind = CardSourceKind.OplOnHdd }));
        Assert.Empty(jobs.OpenFor(Card1 with { Key = "c0ffee|SLUS_210.05_0" }));

        // A PS2 without a console key: nothing is ever matched to its job.
        Assert.Empty(jobs.OpenFor(NoKey));
        Assert.Empty(jobs.OpenFor(CardSource.Unknown));
        Assert.Empty(jobs.OpenForConsole(string.Empty));

        Assert.Equal([card1.Id, card2.Id, oplHdd.Id], jobs.OpenForConsole("c0ffee").Select(job => job.Id));
        Assert.Equal([otherPs2.Id], jobs.OpenForConsole("beef").Select(job => job.Id));
        Assert.Empty(jobs.OpenForConsole("c0ff"));
        Assert.NotEqual(0, noKey.Id);
    }

    [Fact]
    public void ADrivesOpenRecordsAreThoseOfItsOwnCards()
    {
        // K1: the records a drive's cards are listed by, a card only they name included: writes to a card of that drive, by its
        // key, never another drive's, another kind's, or one whose key only starts the same.
        var jobs = Jobs();
        var mine = jobs.Open(Job(CardJobKind.WriteDrive, DriveCard), null, null);
        var other = jobs.Open(Job(CardJobKind.WriteDrive, DriveCard with { Key = "volume:99999999|SLUS_210.05_0" }), null, null);
        jobs.Open(Job(CardJobKind.WriteOplHdd, OplCard), OldImage, null);

        Assert.Equal([mine.Id], jobs.OpenForDrive("volume:1A2B3C4D").Select(job => job.Id));
        Assert.Equal([other.Id], jobs.OpenForDrive("volume:99999999").Select(job => job.Id));
        Assert.Empty(jobs.OpenForDrive("volume:1A2B3C4"));
        Assert.Empty(jobs.OpenForDrive(string.Empty));
    }

    [Fact]
    public void AConnectLooksForAPs2sRecordsOnlyWhenThereIsOne()
    {
        // A Connect that read no console key yet connects for the put-right only while a PS2's card has an open record.
        var jobs = Jobs();
        Assert.False(jobs.AnyOpenOnAPs2());
        var drive = jobs.Open(Job(CardJobKind.WriteDrive, DriveCard), null, null);
        jobs.Open(Job(CardJobKind.DeleteRealCard, NoKey), null, null);
        Assert.False(jobs.AnyOpenOnAPs2());
        var card1 = jobs.Open(Job(CardJobKind.WriteRealCard, Card1), null, null);
        Assert.True(Jobs().AnyOpenOnAPs2());
        jobs.Close(card1);
        Assert.False(jobs.AnyOpenOnAPs2());
        var opl = jobs.Open(Job(CardJobKind.WriteOplHdd, OplCard), OldImage, null);
        Assert.True(jobs.AnyOpenOnAPs2());
        jobs.Close(opl);
        jobs.Close(drive);
        Assert.False(jobs.AnyOpenOnAPs2());
    }

    [Fact]
    public void NewRangesComeBackAsGiven()
    {
        IReadOnlyList<(long Offset, byte[] Bytes)> ranges = [(0x210, [1, 2, 3]), (0x4200, [.. Enumerable.Repeat((byte)0xAB, 528)]), (8_650_752L - 528, new byte[528])];
        var jobs = Jobs();
        var drive = jobs.Open(Job(CardJobKind.WriteDrive, DriveCard), OldImage, ranges);
        var plain = jobs.Open(Job(CardJobKind.WriteOplHdd, OplCard), OldImage, null);
        var real = jobs.Open(Job(CardJobKind.WriteRealCard, Card1), null, null);

        var back = Jobs().NewRanges(Assert.Single(Jobs().OpenFor(DriveCard)));

        Assert.Equal(ranges.Select(range => range.Offset), back.Select(range => range.Offset));
        Assert.Equal(ranges.Select(range => range.Bytes), back.Select(range => range.Bytes));
        Assert.Empty(jobs.NewRanges(plain));
        Assert.Empty(jobs.NewRanges(real));
        Assert.Equal(drive.Id, Assert.Single(Jobs().OpenFor(DriveCard)).Id);
    }

    [Fact]
    public void OpenRefusesWhatItCantKeep()
    {
        var jobs = Jobs();

        // New pages are kept beside the card's own backup only; a job's backup is either its own or a save's.
        Assert.Throws<ArgumentException>(() => jobs.Open(Job(CardJobKind.WriteDrive, DriveCard), null, [(0, new byte[512])]));
        Assert.Throws<ArgumentException>(() => jobs.Open(Job(CardJobKind.WriteDrive, DriveCard) with { BackupFile = @"C:\elsewhere.psu" }, OldImage, null));

        Assert.Empty(jobs.OpenFor(DriveCard));
    }
}
