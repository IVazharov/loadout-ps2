using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Loadout.Drives;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;

namespace Loadout.Cards;

public sealed class DriveCardTests : IDisposable
{
    private const string CardName = "SLUS_210.05_0";

    private const string BackAsItWas = "The drive was taken out while Loadout was changing it, so Loadout put back its backup from 27 Nov 2026, 14:05. The change wasn't made; try it again.";

    private const string LeftAsItIs = "The drive was taken out while Loadout was changing it, and the card was changed after that, so Loadout left it as it is. The backup from before the change, of 27 Nov 2026, 14:05, is under WHOLE-CARD BACKUPS.";

    // When the write started, by this PC's clock; the backups are listed the next morning.
    private static readonly DateTimeOffset Started = new(new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Local));

    private static readonly CancellationToken None = CancellationToken.None;

    // OPL's card as it is on the drive, without ECC.
    private static readonly byte[] Old = WithoutEcc(Saves);

    private static readonly IReadOnlyList<CardOp> AddKh2 = [new WriteSave(SaveBackupsTests.Kh2Save())];

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-drive-card-").FullName;

    public DriveCardTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(CardFile)!);
        File.WriteAllBytes(CardFile, Old);
    }

    private DriveTarget Drive => new(Path.Combine(_root, "drive"), "USBSTICK", "FAT32", 16L << 30, 8L << 30, 0x1A2B3C4D, DriveKind.Simulated);

    private CardSource Source => new(
        CardSourceKind.OplOnDrive, Drive.Key + "|" + CardName, "Kingdom Hearts II", "OPL " + CardName, "OPL's card for Kingdom Hearts II on USBSTICK (X:)");

    // H4: a write made in full before the drive went, closed at the next put-right.
    private static CardNews ChangedAfterAll => new(
        CardNewsKind.Ok,
        "OPL's card for Kingdom Hearts II on USBSTICK (X:) was changed after all",
        "The drive was taken out or stopped answering just after Loadout changed it. The change is there.");

    private string CardFile => Path.Combine(_root, "drive", "VMC", CardName + ".bin");

    private string Data => Path.Combine(_root, "data");

    private string JobFolder => Path.Combine(Data, "card-jobs");

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public async Task AWriteChangesOnlyTheChangedRangesInPlace()
    {
        var expected = McChange.Apply(Old, AddKh2);
        var card = OwnCard();
        var written = new List<int>();
        card.AfterRange = written.Add;

        // A handle opened before the write sees what it wrote: the same file, its clusters where they were.
        using var held = new FileStream(CardFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        await card.ApplyAsync(AddKh2, null, None);

        Assert.Equal(expected.Image, File.ReadAllBytes(CardFile));
        var seen = new byte[Old.Length];
        held.ReadExactly(seen);
        Assert.Equal(expected.Image, seen);
        Assert.Equal(Enumerable.Range(0, expected.ChangedRanges.Count), written);

        // Read back, its record, backup and new pages are gone.
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        Assert.Empty(Backups().WholeCards());
    }

    [Fact]
    public async Task ItReadsAsOplsCardOnTheDrive()
    {
        var card = Card();

        var read = await card.ReadAsync(None);

        Assert.Equal((CardKind.OplOnDrive, CardKind.OplOnDrive), (card.Kind, read.Facts!.Kind));
        Assert.Equal((CardState.Ready, 7974, 8000, (string?)null), (read.State, read.FreeKb!.Value, read.TotalKb!.Value, read.ReadOnlyReason));
        Assert.Equal(TheSaves.Select(save => save.ContentHash), read.Saves.Select(row => row.ContentHash));
        var whole = await card.ReadWholeAsPs2Async(null, None);
        Assert.Equal(Old, whole.Image);
        Assert.Equal(3, whole.Saves);
    }

    [Fact]
    public async Task ACutWriteIsPutBackWhenTheDriveIsSeenAgain()
    {
        var expected = McChange.Apply(Old, AddKh2);
        Assert.True(expected.ChangedRanges.Count >= 2);

        var taken = await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));

        Assert.Empty(taken.Done);
        Assert.Equal("OPL's card for Kingdom Hearts II on USBSTICK (X:)", taken.Current);
        Assert.False(taken.BeforeChange);
        var half = File.ReadAllBytes(CardFile);
        Assert.NotEqual(Old, half);
        Assert.NotEqual(expected.Image, half);

        // The record keeps the card as it was, raw, with the hashes of exactly the bytes kept and written.
        var job = Assert.Single(Jobs().OpenFor(Source));
        Assert.Equal((CardJobKind.WriteDrive, CardName, Started), (job.Kind, job.CardName, job.Started));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Old)), job.OldHash);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(expected.Image)), job.NewHash);
        Assert.Equal(Old, File.ReadAllBytes(job.BackupFile!));

        var news = await OwnCard().PutRightAsync(None);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) is back as it was", BackAsItWas), news);
        Assert.Equal(Old, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        Assert.Empty(Backups().WholeCards());
    }

    // Loadout closed while it put a drive's card back as the drive was plugged in leaves the
    // backup's sectors written over part of the half-written card; the next plug-in still takes that for Loadout's own
    // half-write and puts the backup back.
    [Fact]
    public async Task APutBackCutByClosingLoadoutIsPutBackAgainAtTheNextPlugIn()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));

        // The new card's sectors as the cut write and the cut put-back left them: the first put back, the last never written.
        var expected = McChange.Apply(Old, AddKh2).Image;
        var sectors = Enumerable.Range(0, Old.Length / 512).Where(sector => !Old.AsSpan(sector * 512, 512).SequenceEqual(expected.AsSpan(sector * 512, 512))).ToList();
        Assert.True(sectors.Count >= 3);
        var half = (byte[])Old.Clone();
        foreach (var sector in sectors.Skip(1).SkipLast(1))
        {
            Array.Copy(expected, sector * 512, half, sector * 512, 512);
        }

        File.WriteAllBytes(CardFile, half);

        var news = await Card().PutRightAsync(None);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) is back as it was", BackAsItWas), news);
        Assert.Equal(Old, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardAlreadyTheNewImageOrTheOldJustClosesItsRecord(bool newImage)
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var now = newImage ? McChange.Apply(Old, AddKh2).Image : Old;
        File.WriteAllBytes(CardFile, now);

        // H4: the new card whole, as M19 said it may not be, says so once; the old one is quiet.
        Assert.Equal(newImage ? ChangedAfterAll : null, await Card().PutRightAsync(None));
        Assert.Null(await Card().PutRightAsync(None));

        Assert.Equal(now, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        Assert.Empty(Backups().WholeCards());
    }

    [Fact]
    public async Task AllTheNewPagesThereCloseTheRecordWhateverElseChangedSince()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));

        // The write was whole; OPL then changed a page it didn't touch.
        var now = McChange.Apply(Old, AddKh2).Image;
        now[OutsideTheRanges()] ^= 0xFF;
        File.WriteAllBytes(CardFile, now);

        Assert.Equal(ChangedAfterAll, await Card().PutRightAsync(None));

        Assert.Equal(now, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Theory]
    [InlineData("a page outside the write")]
    [InlineData("a page of the write, neither old nor new")]
    [InlineData("the file gone")]
    [InlineData("another size")]
    public async Task ACardChangedSinceIsLeft(string change)
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var half = File.ReadAllBytes(CardFile);
        var first = McChange.Apply(Old, AddKh2).ChangedRanges[0];
        byte[]? now = change switch
        {
            "a page outside the write" => Changed(half, OutsideTheRanges()),
            "a page of the write, neither old nor new" => Changed(half, (int)first.Offset + 3),
            "the file gone" => null,
            _ => [.. half, .. new byte[512]],
        };
        if (now is null)
        {
            File.Delete(CardFile);
        }
        else
        {
            File.WriteAllBytes(CardFile, now);
        }

        var news = await Card().PutRightAsync(None);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) was changed since", LeftAsItIs), news);
        Assert.Equal(now, File.Exists(CardFile) ? File.ReadAllBytes(CardFile) : null);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
        var kept = Assert.Single(Backups().WholeCards());
        Assert.Equal(WholeCardReason.CutChange, kept.Reason);
        Assert.StartsWith("OPL " + CardName + " · ", Path.GetFileName(kept.File), StringComparison.Ordinal);
        Assert.Equal(Old, WithoutEcc(File.ReadAllBytes(kept.File)));
    }

    [Fact]
    public async Task AWriteErrorWithTheDriveStillThereIsPutBackAtOnce()
    {
        var card = Card();
        card.AfterRange = index => throw new IOException("The request could not be performed because of an I/O device error.");

        await Assert.ThrowsAsync<IOException>(() => card.ApplyAsync(AddKh2, null, None));

        Assert.Equal(Old, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
    }

    [Fact]
    public async Task ADriveTakenOutBeforeAnythingChangedIsTakenOutAtEveryStepNotAChangedCard()
    {
        // The drive gone as a job starts (its question open, then the drive taken out). Every read, the whole
        // card's read for a backup, and the write's opening of the card say the drive was taken out, nothing changed, and no
        // record is opened, never that the card changed since Loadout read it.
        var card = Card();
        Directory.Move(Drive.Root, Path.Combine(_root, "away"));

        var steps = new (string Step, Func<Task> Run)[]
        {
            ("the tab's read", () => card.ReadAsync(None)),
            ("a plan's or the job's read of its saves", () => card.ReadSavesAsync([Save1], _ => Task.CompletedTask, None)),
            ("the whole card's read for its backup", () => card.ReadWholeAsPs2Async(null, None)),
            ("the write", () => card.ApplyAsync(AddKh2, null, None)),
            ("the format", () => card.FormatAsync(null, None)),
        };
        foreach (var (step, run) in steps)
        {
            var taken = await Assert.ThrowsAsync<CardTakenOutException>(run);
            Assert.True(taken.BeforeChange, step);
            Assert.Empty(taken.Done);
            Assert.Equal("The drive was taken out.", taken.Message);
        }

        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task ACardWhoseFileIsGoneFromADriveStillPluggedInChangedSinceItsRead()
    {
        // Only a drive that is gone is taken out: its card's file gone with the drive still there is a card that changed (M13).
        File.Delete(CardFile);

        await Assert.ThrowsAsync<CardChangedException>(() => Card().ApplyAsync(AddKh2, null, None));
        Assert.Equal(CardState.CantRead, (await Card().ReadAsync(None)).State);
        var reads = new List<SaveRead>();
        await Card().ReadSavesAsync([Save1], read =>
        {
            reads.Add(read);
            return Task.CompletedTask;
        }, None);
        var only = Assert.Single(reads);
        Assert.Null(only.Save);
        Assert.NotNull(only.Problem);
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADriveTakenOutBetweenTheWritesOpenAndItsReadIsTakenOutNotAChangedCard(bool goes)
    {
        // The card opened for the change, then the read fails. With the drive gone, it was taken out
        // (M19); with it still there, the card isn't as it was read (M13). Nothing is written, and no record opened.
        var card = Card();
        card.BeforeReadAll = () =>
        {
            if (goes)
            {
                card.DriveThere = () => false;
            }

            throw new IOException("The device is not ready.");
        };

        if (goes)
        {
            var taken = await Assert.ThrowsAsync<CardTakenOutException>(() => card.ApplyAsync(AddKh2, null, None));
            Assert.True(taken.BeforeChange);
            Assert.Equal(CardTexts.DriveGoneLog, taken.Message);
        }
        else
        {
            await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync(AddKh2, null, None));
        }

        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Equal(Old, File.ReadAllBytes(CardFile));
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AReadErrorWithTheDriveStillThereKeepsTheRecordAndTheHalfWriteIsPutBackLater()
    {
        // The put-right took the card's file as gone from File.Exists, which is false on any error, so a
        // read error with the drive still there closed the record as a card changed since and left Loadout's half-write as it
        // was. Only a file the drive says isn't there is gone now: any other error keeps the record, for a later check.
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var half = File.ReadAllBytes(CardFile);
        Assert.NotEqual(Old, half);

        CardNews? news;
        using (Unreadable(CardFile))
        {
            // The error File.Exists hides: the file is there, but can't be read now.
            Assert.False(File.Exists(CardFile));
            news = await Card().PutRightAsync(None);
        }

        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II on USBSTICK (X:) may not be whole"), (news!.Kind, news.Headline));
        Assert.Single(Jobs().OpenFor(Source));
        Assert.Equal(half, File.ReadAllBytes(CardFile));
        Assert.DoesNotContain(Backups().WholeCards(), whole => Path.GetFileName(whole.File).StartsWith("OPL " + CardName, StringComparison.Ordinal));

        // Readable again: Loadout's own half-write, put back.
        news = await Card().PutRightAsync(None);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) is back as it was", BackAsItWas), news);
        Assert.Equal(Old, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task ACardFileNotFoundAsTheDriveGoesKeepsTheRecordAndSaysItWasTakenOut()
    {
        // The put-right's open meets "file not found" in the moment the drive goes. That is a drive
        // taken out (M19), the record kept, never a card changed since, which would close it and leave the half-write.
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var half = File.ReadAllBytes(CardFile);
        var card = Card();
        var looked = false;
        card.DriveThere = () =>
        {
            if (looked)
            {
                return false;
            }

            // Seen there as the put-right starts; its card's file goes as the drive does.
            looked = true;
            File.Delete(CardFile);
            return true;
        };

        var news = await card.PutRightAsync(None);

        Assert.Equal((CardNewsKind.Error, "USBSTICK (test folder) was taken out"), (news!.Kind, news.Headline));
        Assert.Single(Jobs().OpenFor(Source));
        Assert.DoesNotContain(Backups().WholeCards(), whole => Path.GetFileName(whole.File).StartsWith("OPL " + CardName, StringComparison.Ordinal));

        // Plugged in again with the card there: Loadout's half-write, put back.
        File.WriteAllBytes(CardFile, half);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) is back as it was", BackAsItWas), await Card().PutRightAsync(None));
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task ACardOnlyARecordNamesCanBeLeftOnceItsVmcFolderIsGone()
    {
        // The drive's VMC folder gone after a cut write, the drive there: each put-right keeps the
        // record ("may not be whole"), as nothing can be checked. Its way out, Use the card as it is…, keeps the backup under ON
        // THIS PC and closes the record, and the put-right says nothing more.
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        Directory.Delete(Path.GetDirectoryName(CardFile)!, recursive: true);

        var news = await Card().PutRightAsync(None);
        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II on USBSTICK (X:) may not be whole"), (news!.Kind, news.Headline));
        var job = Assert.Single(Jobs().OpenFor(Source));

        var left = await Card().AbandonAsync(job, None);

        Assert.Equal((CardNewsKind.Ok, "OPL's card for Kingdom Hearts II on USBSTICK (X:) is used as it is now"), (left.Kind, left.Headline));
        Assert.Empty(Jobs().OpenFor(Source));
        var kept = Assert.Single(Backups().WholeCards(), whole => whole.Reason == WholeCardReason.CutChange);
        Assert.Equal(McImage.WithEcc(Old), File.ReadAllBytes(kept.File));
        Assert.Null(await Card().PutRightAsync(None));
    }

    [Fact]
    public async Task ADriveTakenOutAsTheWriteIsReadBackKeepsTheRecord()
    {
        var card = Card();
        card.ReadBackHash = _ =>
        {
            Directory.Move(Drive.Root, Path.Combine(_root, "away"));
            throw new IOException("The device is not ready.");
        };

        var taken = await Assert.ThrowsAsync<CardTakenOutException>(() => card.ApplyAsync(AddKh2, null, None));

        Assert.False(taken.BeforeChange);
        Assert.Single(Jobs().OpenFor(Source));
    }

    [Theory]
    [InlineData("as its card is read")]
    [InlineData("as the drive gives the card back")]
    [InlineData("as its backup is written back")]
    public async Task ADriveTakenOutWhileItsCutWriteIsPutRightKeepsTheRecordAndSaysItWasTakenOut(string when)
    {
        // H7: the drive gone during the put-right is M19, never a card changed since (whose backup would be kept under ON THIS
        // PC and its record closed) nor one that may not be whole; the record waits for the drive to be plugged in again.
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var card = Card();
        var away = Path.Combine(_root, "away");
        void TakeOut() => Directory.Move(Drive.Root, away);
        switch (when)
        {
            case "as its card is read":
                // Seen there as the put-right starts, gone right after.
                var seen = false;
                card.DriveThere = () =>
                {
                    if (!seen)
                    {
                        seen = true;
                        TakeOut();
                        return true;
                    }

                    return Directory.Exists(Drive.Root);
                };
                break;
            case "as the drive gives the card back":
                // The card as it was: judged so, then the drive's own read-back meets it gone.
                File.WriteAllBytes(CardFile, Old);
                card.ReadBackHash = _ =>
                {
                    TakeOut();
                    throw new IOException("The device is not ready.");
                };
                break;
            default:
                // Loadout's own half-write: the backup is written back, and the drive is gone as it is read back.
                card.ReadBackHash = _ =>
                {
                    TakeOut();
                    throw new IOException("The device is not ready.");
                };
                break;
        }

        var news = await card.PutRightAsync(None);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "USBSTICK (test folder) was taken out",
                "Loadout was checking OPL's card for Kingdom Hearts II on USBSTICK (X:) after a change that didn't finish. Plug the drive in again, and Loadout checks it again."),
            news);
        Assert.Single(Jobs().OpenFor(Source));
        Assert.DoesNotContain(Backups().WholeCards(), whole => Path.GetFileName(whole.File).StartsWith("OPL " + CardName, StringComparison.Ordinal));

        // Plugged in again, it is put right.
        Directory.Move(away, Drive.Root);
        await Card().PutRightAsync(None);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Equal(Old, File.ReadAllBytes(CardFile));
    }

    [Fact]
    public async Task NoWriteWhileAChangeThatDidntFinishIsOpen()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));

        // A card that reads whole again, its record still open until the put-right runs.
        File.WriteAllBytes(CardFile, Old);

        await Assert.ThrowsAsync<CardChangedException>(() => Card().ApplyAsync([new DeleteSave(Save1)], null, None));
        await Assert.ThrowsAsync<CardChangedException>(() => Card().FormatAsync(null, None));

        Assert.Equal(Old, File.ReadAllBytes(CardFile));
        Assert.Single(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task ADriveNotPluggedInKeepsItsRecordUntilItIsSeenAgain()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var away = Path.Combine(_root, "away");
        Directory.Move(Drive.Root, away);

        Assert.Null(await Card().PutRightAsync(None));

        Assert.Single(Jobs().OpenFor(Source));
        Directory.Move(away, Drive.Root);
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) is back as it was", BackAsItWas),
            await Card().PutRightAsync(None));
        Assert.Equal(Old, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task ARefusedChangeLeavesNoRecordAndNoByteWritten()
    {
        var big = Save("BASLUS-20228SH2", "Silent Hill 2", ("data.bin", 7973 * 1024));

        await Assert.ThrowsAsync<CardNoRoomException>(() => Card().ApplyAsync([new WriteSave(big)], null, None));
        await Assert.ThrowsAsync<CardChangedException>(() => Card().ApplyAsync([new DeleteSave("BASLUS-99999GONE")], null, None));
        await Assert.ThrowsAsync<McChangeException>(() => Card().ApplyAsync([new WriteSave(TheSaves[0] with { Folder = "BASLUS-99906FOLDER", Folders = [TheSaves[1]] })], null, None));

        // A card whose check fails; and a multi-install, whose saves may change once its gate passed,
        // but never a folder whose clusters another shares.
        File.WriteAllBytes(CardFile, WithoutEcc(Damaged(Saves, Damage.SizeDisagrees)));
        var damaged = await Card().ReadAsync(None);
        Assert.Equal("Loadout only reads this card: its files don't add up, so changing it could lose saves.", damaged.ReadOnlyReason);
        await Assert.ThrowsAsync<CardChangedException>(() => Card().ApplyAsync([new DeleteSave(Save3)], null, None));
        File.WriteAllBytes(CardFile, WithoutEcc(Damaged(Saves, Damage.MultiInstall)));
        Assert.Null((await Card().ReadAsync(None)).ReadOnlyReason);
        await Assert.ThrowsAsync<McChangeException>(() => Card().ApplyAsync([new DeleteSave("BIEXEC-SYSTEM")], null, None));
        await Assert.ThrowsAsync<McChangeException>(() => Card().ApplyAsync([new DeleteSave(Save3), new DeleteSave("BAEXEC-SYSTEM")], null, None));

        Assert.Equal(WithoutEcc(Damaged(Saves, Damage.MultiInstall)), File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.False(Directory.Exists(JobFolder) && Directory.EnumerateFiles(JobFolder).Any());
    }

    [Fact]
    public async Task ABackupThatCantBeKeptWritesNothing()
    {
        // A file where the jobs' folder should be.
        Directory.CreateDirectory(Data);
        File.WriteAllBytes(JobFolder, []);

        await Assert.ThrowsAsync<SaveBackupException>(() => Card().ApplyAsync(AddKh2, null, None));

        Assert.Equal(Old, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task AFormatIsWrittenInPlaceAtTheCardsClock()
    {
        await Card().FormatAsync(null, None);

        Assert.Equal(McChange.Format(Old, Started), File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
    }

    // A drive's card changed between its whole read (its backup) and the format isn't formatted; as read,
    // it is, and a delete of a save that isn't the one backed up changes nothing.
    [Fact]
    public async Task ACardChangedSinceItsBackupIsntFormattedNorItsSaveDeleted()
    {
        var card = Card();
        var whole = await card.ReadWholeAsPs2Async(null, None);
        var folder = CardFixtureBuilder.Save1;
        File.WriteAllBytes(CardFile, McChange.Apply(Old, [new DeleteSave(folder)]).Image);
        var changed = File.ReadAllBytes(CardFile);

        await Assert.ThrowsAsync<CardChangedException>(() => card.FormatAsync(null, whole.Sign, None));
        Assert.Equal(changed, File.ReadAllBytes(CardFile));

        File.WriteAllBytes(CardFile, Old);
        var there = CardImage.ReadSaves(Old, [folder])[0].Save!;
        var other = McChange.Apply(Old, [new DeleteSave(folder), new WriteSave(there with { Files = [.. there.Files.Select(file => file with { Data = [.. file.Data.Select(b => (byte)(b ^ 0x5A))] })] })]).Image;
        File.WriteAllBytes(CardFile, other);
        await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new DeleteSave(folder) { ContentHash = there.ContentHash }], null, None));
        Assert.Equal(other, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));

        File.WriteAllBytes(CardFile, Old);
        await card.FormatAsync(null, (await card.ReadWholeAsPs2Async(null, None)).Sign, None);
        Assert.Equal(McChange.Format(Old, Started), File.ReadAllBytes(CardFile));
    }

    [Fact]
    public async Task AReadBackThatDoesntMatchIsPutBackAndCheckedOnTheDrive()
    {
        // The drive gives something else back after the write, then reads true again.
        var card = Card();
        var reads = 0;
        card.ReadBackHash = path => ++reads == 1 ? "not what was written" : DriveFileWriter.ReadBack(path, null, None);

        var failed = await Assert.ThrowsAsync<IOException>(() => card.ApplyAsync(AddKh2, null, None));

        Assert.Equal("The card on the drive didn't read back as Loadout wrote it, so Loadout put it back as it was.", failed.Message);
        Assert.Equal(2, reads);
        Assert.Equal(Old, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Empty(Directory.EnumerateFiles(JobFolder));
    }

    [Fact]
    public async Task APutBackThatDoesntReadBackFromTheDriveKeepsTheRecordAndItsBackup()
    {
        var card = Card();
        card.ReadBackHash = _ => "not what was written";

        var failed = await Assert.ThrowsAsync<IOException>(() => card.ApplyAsync(AddKh2, null, None));

        Assert.Equal("The card on the drive didn't read back as Loadout wrote it.", failed.Message);
        var job = Assert.Single(Jobs().OpenFor(Source));
        Assert.Equal(Old, File.ReadAllBytes(job.BackupFile!));

        // Seen again, the card reads as it was: the record closes.
        Assert.Null(await Card().PutRightAsync(None));
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task AWriteErrorWhosePutBackDoesntReadBackKeepsTheRecord()
    {
        var card = Card();
        card.AfterRange = index => throw new IOException("The request could not be performed because of an I/O device error.");
        card.ReadBackHash = _ => "not the card";

        await Assert.ThrowsAsync<IOException>(() => card.ApplyAsync(AddKh2, null, None));

        Assert.Single(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task AReadBackErrorWithTheDriveStillThereKeepsTheRecord()
    {
        var card = Card();
        card.ReadBackHash = _ => throw new IOException("The semaphore timeout period has expired.");

        await Assert.ThrowsAsync<IOException>(() => card.ApplyAsync(AddKh2, null, None));

        Assert.Single(Jobs().OpenFor(Source));

        // H4: the write was whole, only its read-back failed: the drive answers now, and the change is there.
        Assert.Equal(ChangedAfterAll, await Card().PutRightAsync(None));
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task ABackupThatNoLongerMatchesItsRecordIsNeverWrittenBack()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var half = File.ReadAllBytes(CardFile);
        var job = Assert.Single(Jobs().OpenFor(Source));
        var backup = File.ReadAllBytes(job.BackupFile!);
        backup[0x5000] ^= 0xFF;
        File.WriteAllBytes(job.BackupFile!, backup);

        var news = await Card().PutRightAsync(None);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "OPL's card for Kingdom Hearts II on USBSTICK (X:) may not be whole",
                "The drive was taken out during a change, and Loadout can't tell what it left, so it changed nothing. Its backup from 27 Nov 2026, 14:05 is under WHOLE-CARD BACKUPS."),
            news);
        Assert.Equal(half, File.ReadAllBytes(CardFile));
        Assert.Single(Jobs().OpenFor(Source));
    }

    [Theory]
    [InlineData("gone", true)]
    [InlineData("gone", false)]
    [InlineData("empty", true)]
    [InlineData("empty", false)]
    [InlineData("damaged", true)]
    [InlineData("damaged", false)]
    public async Task WithoutItsNewPagesTheCardIsJudgedByItsNewHash(string pages, bool written)
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var ranges = Assert.Single(Directory.EnumerateFiles(JobFolder, "*.ranges"));
        switch (pages)
        {
            case "gone":
                File.Delete(ranges);
                break;
            case "empty":
                File.WriteAllBytes(ranges, []);
                break;
            default:
                File.WriteAllBytes(ranges, [1, 2, 3]);
                break;
        }

        // The write finished after all, or the card is still half-written.
        var now = written ? McChange.Apply(Old, AddKh2).Image : File.ReadAllBytes(CardFile);
        File.WriteAllBytes(CardFile, now);

        var news = await Card().PutRightAsync(None);

        Assert.Equal(now, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        if (written)
        {
            // H4: made in full before the drive went, so it says so.
            Assert.Equal(ChangedAfterAll, news);
            Assert.Empty(Backups().WholeCards());
        }
        else
        {
            Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) was changed since", LeftAsItIs), news);
            Assert.Equal(WholeCardReason.CutChange, Assert.Single(Backups().WholeCards()).Reason);
        }
    }

    [Fact]
    public async Task AHalfWriteOnACardWithEccIsLoadoutsOwnWhereverTheSectorItStoppedAt()
    {
        var old = Saves;
        File.WriteAllBytes(CardFile, old);
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));

        // The drive stopped after the first sector of the write, inside its first 528-byte page.
        var expected = McChange.Apply(old, AddKh2);
        var start = (int)expected.ChangedRanges[0].Offset;
        var end = ((start / 512) + 1) * 512;
        Assert.True(end < start + 528);
        var torn = (byte[])old.Clone();
        expected.Image.AsSpan(start, end - start).CopyTo(torn.AsSpan(start));
        File.WriteAllBytes(CardFile, torn);

        var news = await Card().PutRightAsync(None);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) is back as it was", BackAsItWas), news);
        Assert.Equal(old, File.ReadAllBytes(CardFile));
    }

    [Fact]
    public async Task ABackupThatCantBeKeptInTheSavesFolderLeavesTheRecord()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var now = Changed(File.ReadAllBytes(CardFile), OutsideTheRanges());
        File.WriteAllBytes(CardFile, now);

        // A file where the saves folder should be.
        File.WriteAllBytes(Path.Combine(_root, "PS2 Saves"), []);

        var news = await Card().PutRightAsync(None);

        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II on USBSTICK (X:) was changed since"), (news!.Kind, news.Headline));
        Assert.StartsWith(
            "The drive was taken out while Loadout was changing it, and the card was changed after that, so Loadout left it as it is. Loadout couldn't keep its backup from before the change, of 27 Nov 2026, 14:05, in the saves folder. ",
            news.Detail,
            StringComparison.Ordinal);
        Assert.EndsWith(". It is still under WHOLE-CARD BACKUPS.", news.Detail, StringComparison.Ordinal);
        Assert.Equal(now, File.ReadAllBytes(CardFile));
        Assert.Single(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task ACardLargerThanAnyCardWasChangedSince()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var now = new byte[(64 * 1024 * 1024 / 512 * 528) + 512];
        File.WriteAllBytes(CardFile, now);

        var news = await Card().PutRightAsync(None);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) was changed since", LeftAsItIs), news);
        Assert.Equal(now.Length, new FileInfo(CardFile).Length);
        Assert.Empty(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task ABackupOnThisPcThatCantBeReadSaysSo()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var half = File.ReadAllBytes(CardFile);
        File.Delete(Assert.Single(Jobs().OpenFor(Source)).BackupFile!);

        var news = await Card().PutRightAsync(None);

        // F10: a backup that is gone says so in words, never with .NET's message and the file's path.
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "OPL's card for Kingdom Hearts II on USBSTICK (X:) may not be whole",
                "The drive was taken out while Loadout was changing it, and its backup from before the change is no longer on this PC, so Loadout changed nothing on it. Loadout only reads the card until you choose Use the card as it is… on its right-click menu."),
            news);
        Assert.Equal(half, File.ReadAllBytes(CardFile));
        Assert.Single(Jobs().OpenFor(Source));
    }

    [Fact]
    public async Task ACardWithAChangeThatDidntFinishReadsOnlyRead()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        File.WriteAllBytes(CardFile, Old);
        const string NotPutRight = "A change to this card didn't finish, so Loadout only reads it for now.";

        Assert.Equal(NotPutRight, (await Card().ReadAsync(None)).ReadOnlyReason);
        Assert.Equal(NotPutRight, (await Assert.ThrowsAsync<CardChangedException>(() => Card().ApplyAsync([new DeleteSave(Save1)], null, None))).Message);

        Assert.Null(await Card().PutRightAsync(None));
        Assert.Null((await Card().ReadAsync(None)).ReadOnlyReason);
    }

    [Theory]
    [InlineData("the old card")]
    [InlineData("all the new pages")]
    [InlineData("the new card, its pages gone")]
    [InlineData("Loadout's own half-write")]
    public async Task ARecordClosesOnlyWhenTheDriveItselfGivesBackWhatWasJudged(string card)
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var job = Assert.Single(Jobs().OpenFor(Source));
        switch (card)
        {
            case "the old card":
                File.WriteAllBytes(CardFile, Old);
                break;
            case "all the new pages":
                File.WriteAllBytes(CardFile, McChange.Apply(Old, AddKh2).Image);
                break;
            case "the new card, its pages gone":
                File.Delete(Assert.Single(Directory.EnumerateFiles(JobFolder, "*.ranges")));
                File.WriteAllBytes(CardFile, McChange.Apply(Old, AddKh2).Image);
                break;
        }

        // Windows' cache holds one card, the drive gives back another.
        var reading = Card();
        reading.ReadBackHash = _ => "another card";

        var news = await reading.PutRightAsync(None);

        Assert.Equal(CardNewsKind.Error, news!.Kind);
        if (card != "Loadout's own half-write")
        {
            Assert.Equal(
                new CardNews(
                    CardNewsKind.Error,
                    "OPL's card for Kingdom Hearts II on USBSTICK (X:) may not be whole",
                    "Loadout couldn't check it after a change that didn't finish. The drive didn't give back what Loadout read from it. Its backup from before the change, of 27 Nov 2026, 14:05, is under WHOLE-CARD BACKUPS; plug the drive in again to try once more."),
                news);
        }

        Assert.Equal(job.Id, Assert.Single(Jobs().OpenFor(Source)).Id);
        Assert.Equal(Old, File.ReadAllBytes(job.BackupFile!));
    }

    [Fact]
    public async Task NewPagesThatDontMakeTheNewCardAreTakenAsNone()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var half = File.ReadAllBytes(CardFile);

        // The new pages' file lost its ranges after the first, which is the one the cut write left on the card.
        var ranges = Assert.Single(Directory.EnumerateFiles(JobFolder, "*.ranges"));
        var bytes = File.ReadAllBytes(ranges);
        File.WriteAllBytes(ranges, bytes[..(12 + BitConverter.ToInt32(bytes, 8))]);

        var news = await Card().PutRightAsync(None);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) was changed since", LeftAsItIs), news);
        Assert.Equal(half, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Equal(WholeCardReason.CutChange, Assert.Single(Backups().WholeCards()).Reason);
    }

    [Fact]
    public async Task OneRecordsErrorDoesntStopTheNext()
    {
        var expected = McChange.Apply(Old, AddKh2);
        IReadOnlyList<(long Offset, byte[] Bytes)> pages = [.. expected.ChangedRanges.Select(range => (range.Offset, expected.Image[(int)range.Offset..(int)(range.Offset + range.Length)]))];
        var jobs = Jobs();
        var record = new CardJobRecord(
            0, CardJobKind.WriteDrive, Source, CardName, string.Empty, string.Empty, false, null, Convert.ToHexStringLower(SHA256.HashData(expected.Image)), null, [], [], Started);
        var first = jobs.Open(record, Old, pages);
        jobs.Open(record, Old, pages);

        // The card is the old one: the first record's check throws, the second's reads back.
        var card = Card();
        var (reads, back) = (0, card.ReadBackHash);
        card.ReadBackHash = path => ++reads == 1 ? throw new InvalidOperationException("The drive's controller stopped answering.") : back(path);

        var news = await card.PutRightAsync(None);

        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II on USBSTICK (X:) may not be whole"), (news!.Kind, news.Headline));
        Assert.Contains("The drive's controller stopped answering", news.Detail, StringComparison.Ordinal);
        Assert.Equal([first.Id], Jobs().OpenFor(Source).Select(job => job.Id));
        Assert.Equal(Old, File.ReadAllBytes(CardFile));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AChangeWhoseBackupCantBeUsedCanBeLeftForTheCardAsItIs(bool readable)
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var half = File.ReadAllBytes(CardFile);
        var job = Assert.Single(Jobs().OpenFor(Source));
        var backup = File.ReadAllBytes(job.BackupFile!);
        backup[0x5000] ^= 0xFF;
        if (readable)
        {
            File.WriteAllBytes(job.BackupFile!, backup);
        }
        else
        {
            File.Delete(job.BackupFile!);
        }

        Assert.Equal(CardNewsKind.Error, (await Card().PutRightAsync(None))!.Kind);

        var news = await Card().AbandonAsync(job, None);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Ok,
                "OPL's card for Kingdom Hearts II on USBSTICK (X:) is used as it is now",
                "Loadout leaves it as it is and no longer checks the change that didn't finish. "
                    + (readable ? "Its backup from before that change, of 27 Nov 2026, 14:05, is under WHOLE-CARD BACKUPS." : "Its backup from before that change is no longer on this PC, so Loadout keeps none.")),
            news);
        Assert.Equal(half, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.NotEqual("A change to this card didn't finish, so Loadout only reads it for now.", (await Card().ReadAsync(None)).ReadOnlyReason);
        var kept = Backups().WholeCards();
        if (readable)
        {
            var whole = Assert.Single(kept);
            Assert.Equal(WholeCardReason.CutChange, whole.Reason);
            Assert.Equal(backup, WithoutEcc(File.ReadAllBytes(whole.File)));
        }
        else
        {
            Assert.Empty(kept);
        }
    }

    [Fact]
    public void ADrivesCardsAreTheBinFilesInItsVmcFolder()
    {
        var vmc = Path.GetDirectoryName(CardFile)!;
        File.WriteAllBytes(Path.Combine(vmc, "SLUS_203.12_0.bin"), new byte[16]);
        File.WriteAllBytes(Path.Combine(vmc, "notes.txt"), [1]);
        File.WriteAllBytes(Path.Combine(vmc, ".bin"), [1]);
        Directory.CreateDirectory(Path.Combine(vmc, "Folder.bin"));

        var cards = DriveCard.CardsOn(Drive.Root);

        Assert.Equal([("SLUS_203.12_0", 16L), (CardName, (long)Old.Length)], cards.Select(card => (card.Name, card.Size)));
        Assert.Equal(File.GetLastWriteTimeUtc(CardFile), cards[1].Modified);
        Assert.Empty(DriveCard.CardsOn(Path.Combine(_root, "no drive")));
    }

    [Fact]
    public async Task ADrivePluggedInHasItsOwnCutWritesPutRightAndNoOthers()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var elsewhere = Source with { Key = "folder:elsewhere|" + CardName };
        Jobs().Open(new CardJobRecord(0, CardJobKind.WriteDrive, elsewhere, CardName, string.Empty, string.Empty, false, null, null, null, [], [], Started), Old, []);

        var news = await DriveCard.PutRightOnAsync(Drive, Jobs(), Backups(), None);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "OPL's card for Kingdom Hearts II on USBSTICK (X:) is back as it was", BackAsItWas), news);
        Assert.Equal(Old, File.ReadAllBytes(CardFile));
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Single(Jobs().OpenFor(elsewhere));

        // Nothing left to put right: no news.
        Assert.Null(await DriveCard.PutRightOnAsync(Drive, Jobs(), Backups(), None));
    }

    [Fact]
    public async Task OnlyThisCardsChangeCanBeLeft()
    {
        var other = new CardJobRecord(
            1, CardJobKind.WriteDrive, Source with { Key = "folder:elsewhere|" + CardName }, CardName, string.Empty, string.Empty, false, null, null, null, [], [], Started);

        await Assert.ThrowsAsync<ArgumentException>(() => Card().AbandonAsync(other, None));
    }

    [Theory]
    [InlineData("another kind")]
    [InlineData("no backup")]
    [InlineData("a backup elsewhere")]
    public async Task OnlyAWriteWithABackupOfItsOwnCanBeLeft(string job)
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var open = Assert.Single(Jobs().OpenFor(Source));
        var other = job switch
        {
            "another kind" => open with { Kind = CardJobKind.WriteOplHdd },
            "no backup" => open with { BackupFile = null },
            _ => open with { BackupFile = Path.Combine(_root, "elsewhere.bin") },
        };

        await Assert.ThrowsAsync<ArgumentException>(() => Card().AbandonAsync(other, None));

        Assert.Single(Jobs().OpenFor(Source));
        Assert.True(File.Exists(open.BackupFile));
    }

    [Fact]
    public async Task ALeaveWaitsWhileItsBackupCantBeReadNow()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var half = File.ReadAllBytes(CardFile);
        var job = Assert.Single(Jobs().OpenFor(Source));
        var backup = File.ReadAllBytes(job.BackupFile!);
        backup[0x5000] ^= 0xFF;
        File.WriteAllBytes(job.BackupFile!, backup);

        // Another program holds the backup, shared with none.
        CardNews news;
        using (new FileStream(job.BackupFile!, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            news = await Card().AbandonAsync(job, None);
        }

        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II on USBSTICK (X:) is still only read"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout can't read its backup on this PC now: ", news.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". Close any program that may be using it, then try again.", news.Detail, StringComparison.Ordinal);

        // F10: the message names the backup's file, never its folder.
        Assert.DoesNotContain(Path.GetDirectoryName(job.BackupFile!)!, news.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(half, File.ReadAllBytes(CardFile));
        Assert.Equal(job.Id, Assert.Single(Jobs().OpenFor(Source)).Id);
        Assert.Equal(backup, File.ReadAllBytes(job.BackupFile!));
        Assert.False(Directory.Exists(Path.Combine(_root, "PS2 Saves", SaveBackups.WholeCardsFolder)));

        // Let go, it is left, its backup kept.
        Assert.Equal(CardNewsKind.Ok, (await Card().AbandonAsync(job, None)).Kind);
        Assert.Empty(Jobs().OpenFor(Source));
        Assert.Equal(backup, WithoutEcc(File.ReadAllBytes(Assert.Single(Backups().WholeCards()).File)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheWorstNewsOfTheRecordsIsTold(bool errorFirst)
    {
        // Two records of the same write; the card was changed since outside it, and one record's backup was changed too.
        var expected = McChange.Apply(Old, AddKh2);
        IReadOnlyList<(long Offset, byte[] Bytes)> pages = [.. expected.ChangedRanges.Select(range => (range.Offset, expected.Image[(int)range.Offset..(int)(range.Offset + range.Length)]))];
        var jobs = Jobs();
        var record = new CardJobRecord(
            0, CardJobKind.WriteDrive, Source, CardName, string.Empty, string.Empty, false, null, Convert.ToHexStringLower(SHA256.HashData(expected.Image)), null, [], [], Started);
        var first = jobs.Open(record, Old, pages);
        var second = jobs.Open(record, Old, pages);
        var broken = errorFirst ? first : second;
        File.WriteAllBytes(broken.BackupFile!, Changed(Old, 0x5000));
        File.WriteAllBytes(CardFile, Changed(Old, OutsideTheRanges()));

        var news = await Card().PutRightAsync(None);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "OPL's card for Kingdom Hearts II on USBSTICK (X:) may not be whole",
                "The drive was taken out during a change, and Loadout can't tell what it left, so it changed nothing. Its backup from 27 Nov 2026, 14:05 is under WHOLE-CARD BACKUPS."),
            news);
        Assert.Equal([broken.Id], Jobs().OpenFor(Source).Select(job => job.Id));
    }

    [Fact]
    public async Task ARecordWithoutItsBackupsHashCantVouchForIt()
    {
        await Assert.ThrowsAsync<CardTakenOutException>(() => CutCard().ApplyAsync(AddKh2, null, None));
        var half = File.ReadAllBytes(CardFile);
        var job = Assert.Single(Jobs().OpenFor(Source));

        // The record as a damaged row would have it, its files where they were.
        var store = Store();
        store.RemoveJob(job.Id);
        store.AddJob(job with { OldHash = null });

        var news = await Card().PutRightAsync(None);

        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II on USBSTICK (X:) may not be whole"), (news!.Kind, news.Headline));
        Assert.Contains("Loadout can't tell what it left", news.Detail, StringComparison.Ordinal);
        Assert.Equal(half, File.ReadAllBytes(CardFile));
        Assert.Single(Jobs().OpenFor(Source));
    }

    private static byte[] Changed(byte[] bytes, int at)
    {
        var changed = (byte[])bytes.Clone();
        changed[at] ^= 0xFF;
        return changed;
    }

    // A byte in no page the write changes.
    private static int OutsideTheRanges()
    {
        var ranges = McChange.Apply(Old, AddKh2).ChangedRanges;
        var at = Old.Length - 100;
        Assert.DoesNotContain(ranges, range => at >= range.Offset && at < range.Offset + range.Length);
        return at;
    }

    private SaveBackupStore Store() => new(TestDatabase.At(Path.Combine(Data, "loadout.sqlite")));

    private CardJobs Jobs() => new(Store(), Data);

    private SaveBackups Backups()
    {
        var store = Store();
        return new SaveBackups(store, new CardJobs(store, Data), () => Path.Combine(_root, "PS2 Saves"), _ => null, new StillClock(SaveBackupsTests.NextMorning));
    }

    // Read back from Windows' cache, as a read past it has Windows write all 8 MB to this PC's disk first; a few tests read it as
    // Loadout does (OwnCard).
    private DriveCard Card()
    {
        var card = OwnCard();
        card.ReadBackHash = file => DriveCard.Sha1(File.ReadAllBytes(file));
        return card;
    }

    private DriveCard OwnCard() => new(Drive, CardName, Source, Jobs(), Backups()) { Clock = new StillClock(Started) };

    // A card whose drive is taken out after the first of the write's ranges.
    private DriveCard CutCard()
    {
        var card = Card();
        card.AfterRange = index =>
        {
            card.DriveThere = () => false;
            throw new IOException("The device is not ready.");
        };
        return card;
    }

    // The card's file there but unreadable for the current user, until disposed: its reading and attributes denied, and its
    // folder's listing, so File.Exists says false as it does for any error (J1).
    [SupportedOSPlatform("windows")]
    private static Undo Unreadable(string file)
    {
        var user = WindowsIdentity.GetCurrent().User!;
        var fileInfo = new FileInfo(file);
        var folderInfo = fileInfo.Directory!;
        var onFile = new FileSystemAccessRule(user, FileSystemRights.ReadData | FileSystemRights.ReadAttributes | FileSystemRights.ReadExtendedAttributes, AccessControlType.Deny);
        var onFolder = new FileSystemAccessRule(user, FileSystemRights.ListDirectory, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny);
        var fileSecurity = fileInfo.GetAccessControl();
        fileSecurity.AddAccessRule(onFile);
        fileInfo.SetAccessControl(fileSecurity);
        var folderSecurity = folderInfo.GetAccessControl();
        folderSecurity.AddAccessRule(onFolder);
        folderInfo.SetAccessControl(folderSecurity);
        return new Undo(() =>
        {
            var folderBack = folderInfo.GetAccessControl();
            folderBack.RemoveAccessRule(onFolder);
            folderInfo.SetAccessControl(folderBack);
            var fileBack = fileInfo.GetAccessControl();
            fileBack.RemoveAccessRule(onFile);
            fileInfo.SetAccessControl(fileBack);
        });
    }

    private sealed class Undo(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
