using System.Buffers.Binary;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Cards;

public sealed class ImageFileCardTests : IDisposable
{
    private const string Kh2 = SaveBackupsTests.Kh2;
    private const string Pcsx2Runs = "Save your game and close PCSX2 first: it keeps its memory cards open while it runs.";
    private const string DontAddUp = "Loadout only reads this card: its files don't add up, so changing it could lose saves.";
    private const string NoFormat =
        "Loadout never formats a card that starts the PS2, and FreeMcBoot is on this one. To clear its saves, select them and choose Delete….";
    private const string HoldsFolder = "it holds a folder Loadout doesn't copy";

    // PCSX2's checksum bytes: the first 8 of page 1's data.
    private const int Checksum = 0x210;

    private static readonly DateTimeOffset Now = new(2026, 11, 28, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTime Saved = new(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-image-card-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private string CardFile => Path.Combine(_root, "Mcd001.ps2");

    private string NewFile => CardFile + ".loadout-new";

    [Fact]
    public async Task AReadLeavesANewFileAnotherLoadoutMayStillBeWriting()
    {
        // Two Loadouts at once: the card's new file younger than an hour may be the other one's, being written; one older is
        // what a crash left.
        File.WriteAllBytes(CardFile, Saves);
        File.WriteAllText(NewFile, "another Loadout's change");
        File.SetLastWriteTimeUtc(NewFile, (Now - TimeSpan.FromMinutes(59)).UtcDateTime);
        var card = Card();

        Assert.Equal(CardState.Ready, (await card.ReadAsync(None)).State);
        Assert.Equal("another Loadout's change", File.ReadAllText(NewFile));

        File.SetLastWriteTimeUtc(NewFile, (Now - TimeSpan.FromHours(1)).UtcDateTime);
        Assert.Equal(CardState.Ready, (await card.ReadAsync(None)).State);
        Assert.False(File.Exists(NewFile));
    }

    [Fact]
    public async Task AWriteLeavesTheCardWithTheSaveAndNoNewFile()
    {
        File.WriteAllBytes(CardFile, Saves);
        var card = Card(ownSwap: true);

        await card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None);

        var image = McImage.Open(File.ReadAllBytes(CardFile));
        Assert.True(image.Check.Ok);
        Assert.Equal(SaveBackupsTests.Kh2Save().ContentHash, image.ReadSave(Kh2).ContentHash);
        Assert.False(File.Exists(NewFile));
        Assert.False(File.Exists(CardFile + ".loadout-old"));
        var read = await card.ReadAsync(None);
        Assert.Equal((CardState.Ready, (string?)null, (string?)null), (read.State, read.ReadOnlyReason, read.Problem));
        Assert.Equal([Save1, Save2, Save3, Kh2], read.Saves.Select(row => row.Folder));
        Assert.Equal("KINGDOM HEARTS II", read.Saves[3].Sys!.Title);
        Assert.Equal((image.FreeKb, 8000), (read.FreeKb!.Value, read.TotalKb!.Value));
    }

    [Fact]
    public async Task AReplaceDeletesTheSaveThenWritesItAgain()
    {
        File.WriteAllBytes(CardFile, Saves);
        var changed = TheSaves[1] with { Files = [TheSaves[1].Files[1]] };

        await Card().ApplyAsync([new DeleteSave(Save2), new WriteSave(changed)], null, None);

        Assert.Equal(changed.ContentHash, McImage.Open(File.ReadAllBytes(CardFile)).ReadSave(Save2).ContentHash);
    }

    [Fact]
    public async Task Pcsx2StartedBeforeTheSwapReplacesNothing()
    {
        var before = Saves;
        File.WriteAllBytes(CardFile, before);

        // PCSX2 starts while the new file is written, the card in one of its slots, and runs from then on.
        var started = false;
        var card = Card(() => started |= File.Exists(NewFile), inSlot: true);

        var refused = await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None));

        Assert.True(started);
        Assert.Equal(Pcsx2Runs, refused.Message);
        Assert.Equal(before, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));
        var read = await card.ReadAsync(None);
        Assert.Equal(Pcsx2Runs, read.ReadOnlyReason);
        Assert.Equal([Save1, Save2, Save3], read.Saves.Select(row => row.Folder));
    }

    [Fact]
    public async Task ACardChangedWhileItsNewFileIsWrittenIsLeftAsItIs()
    {
        File.WriteAllBytes(CardFile, Saves);
        var meanwhile = McChange.Apply(Saves, [new DeleteSave(Save2)]).Image;

        // PCSX2 isn't running, but the card's file changes once the new file is written.
        var card = Card(() =>
        {
            if (File.Exists(NewFile))
            {
                File.WriteAllBytes(CardFile, meanwhile);
            }

            return false;
        });

        await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None));

        Assert.Equal(meanwhile, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));
    }

    [Fact]
    public async Task WhilePcsx2RunsNothingIsWrittenToACardInItsSlots()
    {
        var before = Saves;
        File.WriteAllBytes(CardFile, before);
        var card = Card(() => true, inSlot: true);

        Assert.Equal(Pcsx2Runs, (await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new DeleteSave(Save1)], null, None))).Message);
        Assert.Equal(Pcsx2Runs, (await Assert.ThrowsAsync<CardChangedException>(() => card.FormatAsync(null, None))).Message);

        Assert.Equal(before, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));
    }

    [Fact]
    public async Task WhilePcsx2RunsACardInNoSlotIsChangedAsWhenItIsClosed()
    {
        // PCSX2 holds only the cards its settings put in a slot.
        File.WriteAllBytes(CardFile, Saves);
        var card = Card(() => true, inSlotNow: () => false);

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.Ready, (string?)null), (read.State, read.ReadOnlyReason));
        await card.ApplyAsync([new DeleteSave(Save1)], null, None);
        Assert.Equal([Save2, Save3], (await card.ReadAsync(None)).Saves.Select(row => row.Folder));
        await card.FormatAsync(null, None);
        Assert.Empty((await card.ReadAsync(None)).Saves);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ACardPutInAPcsx2SlotAfterItWasReadIsntWritten(int asked)
    {
        // Put in a slot between the read and the write (asked first as the write starts), or while its new file is written
        // (asked again just before it takes the card's place).
        var before = Saves;
        File.WriteAllBytes(CardFile, before);
        Assert.Null((await Card(() => true, inSlotNow: () => false).ReadAsync(None)).ReadOnlyReason);
        var asks = 0;
        var card = Card(() => true, inSlotNow: () => ++asks >= asked);

        var refused = await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new DeleteSave(Save1)], null, None));

        Assert.Equal((true, CardTexts.Pcsx2SlotNow, asked), (refused.Held, refused.Message, asks));
        Assert.Equal(before, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));
    }

    [Fact]
    public async Task WhilePcsx2RunsACardFileAnotherProgramHasOpenIsntWritten()
    {
        var before = Saves;
        File.WriteAllBytes(CardFile, before);
        var card = Card(() => true, inSlotNow: () => false, ownSwap: true);
        using (new FileStream(CardFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var refused = await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new DeleteSave(Save1)], null, None));
            Assert.Equal((true, CardTexts.CardFileOpen), (refused.Held, refused.Message));
        }

        Assert.Equal(before, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));

        // Let go, it is written.
        await card.ApplyAsync([new DeleteSave(Save1)], null, None);
        Assert.Equal(2, (await card.ReadAsync(None)).Saves.Count);
    }

    [Fact]
    public async Task ALeftoverNewFileIsDeletedAtTheNextRead()
    {
        File.WriteAllBytes(CardFile, Saves);
        File.WriteAllBytes(NewFile, [1, 2, 3]);

        // Left by a crash an hour ago or more (a younger one may be another Loadout's).
        File.SetLastWriteTimeUtc(NewFile, (Now - TimeSpan.FromHours(1)).UtcDateTime);
        var read = await Card().ReadAsync(None);

        Assert.False(File.Exists(NewFile));
        Assert.Equal(3, read.Saves.Count);
    }

    [Fact]
    public async Task AWholeCardBackupIsOnlyRead()
    {
        var before = Saves;
        File.WriteAllBytes(CardFile, before);
        var card = Card(readOnly: true, kind: CardKind.WholeBackup);

        var read = await card.ReadAsync(None);

        Assert.Equal(CardKind.WholeBackup, card.Kind);
        Assert.Equal(CardKind.WholeBackup, read.Facts!.Kind);
        Assert.Equal("Loadout only reads a backup of a whole card: Copy to… puts its saves on a card.", read.ReadOnlyReason);
        Assert.Equal(TheSaves.Select(save => save.ContentHash), read.Saves.Select(row => row.ContentHash));
        await Assert.ThrowsAsync<NotSupportedException>(() => card.ApplyAsync([new DeleteSave(Save1)], null, None));
        await Assert.ThrowsAsync<NotSupportedException>(() => card.FormatAsync(null, None));
        Assert.Equal(before, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));
    }

    [Theory]
    [InlineData(Damage.SizeDisagrees, DontAddUp)]
    [InlineData(Damage.SharedBetweenSaves, DontAddUp)]
    public async Task ALastingReasonComesBeforePcsx2Running(Damage damage, string reason)
    {
        File.WriteAllBytes(CardFile, Damaged(Saves, damage));

        Assert.Equal(reason, (await Card(() => true).ReadAsync(None)).ReadOnlyReason);

        // PCSX2 holding it is a fact of the read beside that reason.
        var held = await Card(() => true, inSlot: true).ReadAsync(None);
        Assert.Equal((reason, true), (held.ReadOnlyReason, held.Pcsx2Holds));
        Assert.False((await Card(() => true).ReadAsync(None)).Pcsx2Holds);
        Assert.False((await Card(() => false, inSlot: true).ReadAsync(None)).Pcsx2Holds);
    }

    [Fact]
    public async Task EveryReadOfACardPcsx2HoldsSaysItDoes()
    {
        // A card that isn't formatted, a file that isn't a card, and one that isn't there.
        File.WriteAllBytes(CardFile, [.. Enumerable.Repeat((byte)0xFF, Saves.Length)]);
        var card = Card(() => true, inSlot: true);
        var read = await card.ReadAsync(None);
        Assert.Equal((CardState.NotFormatted, true), (read.State, read.Pcsx2Holds));
        File.WriteAllBytes(CardFile, [1, 2, 3]);
        read = await card.ReadAsync(None);
        Assert.Equal((CardState.CantRead, true), (read.State, read.Pcsx2Holds));
        File.Delete(CardFile);
        read = await card.ReadAsync(None);
        Assert.Equal((CardState.CantRead, true), (read.State, read.Pcsx2Holds));
    }

    [Fact]
    public async Task ACardFilePcsx2HoldsOpenForWritingIsReadAsItIs()
    {
        // G1: PCSX2 keeps the card files in its slots open for reading and writing while it runs, sharing both.
        File.WriteAllBytes(CardFile, Saves);
        using var held = new FileStream(CardFile, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var card = Card(() => true, inSlot: true);

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.Ready, Pcsx2Runs, (string?)null, false), (read.State, read.ReadOnlyReason, read.Problem, read.ForNow));
        Assert.Equal([Save1, Save2, Save3], read.Saves.Select(row => row.Folder));
        var copies = new List<SaveRead>();
        await card.ReadSavesAsync([Save2], each => Task.Run(() => copies.Add(each)), None);
        Assert.Equal(TheSaves[1].ContentHash, Assert.Single(copies).Save!.ContentHash);
        Assert.Equal(Saves, (await card.ReadWholeAsPs2Async(null, None)).Image);
    }

    [Fact]
    public async Task ASlotCardPcsx2WritesBetweenItsTwoReadsCantBeReadRightNow()
    {
        // H1: while PCSX2 runs, a card in its slot is read twice and stands only when both reads are the same, as a game may
        // be saving into it in place; neither its saves nor the whole card are taken from reads that differ.
        var bytes = Saves;
        File.WriteAllBytes(CardFile, bytes);
        var between = 0;
        var card = Card(() => true, inSlot: true, betweenReads: () =>
        {
            between++;
            bytes[0x4000 + between] ^= 0x5A;
            File.WriteAllBytes(CardFile, bytes);
        });

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.CantRead, true, CardTexts.Pcsx2WritingIt, Pcsx2Runs), (read.State, read.ForNow, read.Problem, read.ReadOnlyReason));
        Assert.Empty(read.Saves);
        var copies = new List<SaveRead>();
        await card.ReadSavesAsync([Save2], each => Task.Run(() => copies.Add(each)), None);
        Assert.Equal(((SaveContent?)null, CardTexts.Pcsx2WritingIt), (Assert.Single(copies).Save, copies[0].Problem));
        Assert.Equal(CardTexts.Pcsx2WritingIt, (await Assert.ThrowsAsync<IOException>(() => card.ReadWholeAsPs2Async(null, None))).Message);
        Assert.Equal(3, between);
    }

    [Fact]
    public async Task ADamagedSlotCardReadTheSameTwiceIsToldAsItIs()
    {
        // H1: two equal reads whose check fails are the card's own state, as with PCSX2 closed, never one for now.
        File.WriteAllBytes(CardFile, Damaged(Saves, Damage.SizeDisagrees));
        var between = 0;
        var card = Card(() => true, inSlot: true, betweenReads: () => between++);

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.Ready, DontAddUp, false), (read.State, read.ReadOnlyReason, read.ForNow));
        Assert.Contains(read.Saves, row => row.Folder == Save1);
        Assert.Equal(1, between);
    }

    [Fact]
    public async Task ADamagedCardNotInASlotIsReadOnceAndItsSavesCopiedWhilePcsx2Runs()
    {
        // H1: PCSX2 holds only the cards in its slots, so another card's failures are its own, never for now.
        File.WriteAllBytes(CardFile, Damaged(Saves, Damage.SizeDisagrees));
        var between = 0;
        var card = Card(() => true, betweenReads: () => between++);

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.Ready, DontAddUp, false), (read.State, read.ReadOnlyReason, read.ForNow));
        var copies = new List<SaveRead>();
        await card.ReadSavesAsync([Save2], each => Task.Run(() => copies.Add(each)), None);
        Assert.Equal(TheSaves[1].ContentHash, Assert.Single(copies).Save!.ContentHash);
        Assert.Equal(0, between);
    }

    [Fact]
    public async Task AReadWaitsForAWriteSoItNeverDeletesTheWritesNewFile()
    {
        // H3: a read of the same card (another card object, as the tab's read of this PC makes one) deletes a new file a
        // write left only once no write is under way, as Pcsx2FolderCard's per-folder gate does.
        File.WriteAllBytes(CardFile, Saves);
        Task<CardRead>? other = null;
        var waited = true;
        var card = Card(beforeSwap: () =>
        {
            other = Card().ReadAsync(None);
            waited = !other.Wait(TimeSpan.FromSeconds(1));
        });

        await card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None);

        Assert.True(waited);
        Assert.Equal(SaveBackupsTests.Kh2Save().ContentHash, McImage.Open(File.ReadAllBytes(CardFile)).ReadSave(Kh2).ContentHash);
        Assert.Contains((await other!.WaitAsync(TimeSpan.FromSeconds(30))).Saves, row => row.Folder == Kh2);
        Assert.False(File.Exists(NewFile));
    }

    // D-I2: ReplaceFile may take the card's name from the old file and give it to none (ERROR_UNABLE_TO_MOVE_REPLACEMENT, which
    // without a name for the old file has deleted it by then).
    [Fact]
    public async Task ASwapThatTookTheCardAwayPutsTheOldOneBack()
    {
        File.WriteAllBytes(CardFile, Saves);
        var card = Card();
        card.Swap = (_, old, kept) =>
        {
            File.Move(old, kept);
            throw new IOException("The file can't be moved.");
        };

        var failure = await Assert.ThrowsAsync<IOException>(() => card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None));

        Assert.Equal("The file can't be moved.", failure.Message);
        Assert.Equal(Saves, File.ReadAllBytes(CardFile));
        Assert.Equal([CardFile], Directory.GetFiles(Path.GetDirectoryName(CardFile)!, Path.GetFileName(CardFile) + "*"));
    }

    [Fact]
    public async Task ASwapThatDeletedTheCardGivesItsNameToTheNewOne()
    {
        File.WriteAllBytes(CardFile, Saves);
        var card = Card();
        card.Swap = (_, old, _) =>
        {
            File.Delete(old);
            throw new IOException("The file can't be moved.");
        };

        // The new file is the whole card with the change, so the change was made.
        await card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None);

        Assert.Equal(SaveBackupsTests.Kh2Save().ContentHash, McImage.Open(File.ReadAllBytes(CardFile)).ReadSave(Kh2).ContentHash);
        Assert.False(File.Exists(NewFile));
    }

    [Fact]
    public async Task AWholeCardThatCantGetItsNameBackIsNeverDeleted()
    {
        File.WriteAllBytes(CardFile, Saves);
        var card = Card();

        // A folder in the card's place: neither file can take its name.
        card.Swap = (_, old, _) =>
        {
            File.Delete(old);
            Directory.CreateDirectory(old);
            throw new IOException("The file can't be moved.");
        };

        var failure = await Assert.ThrowsAsync<IOException>(() => card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None));

        var whole = CardFile + ".loadout-old";
        Assert.Contains("is in " + whole + ".", failure.Message, StringComparison.Ordinal);
        Assert.Equal(SaveBackupsTests.Kh2Save().ContentHash, McImage.Open(File.ReadAllBytes(whole)).ReadSave(Kh2).ContentHash);

        // PCSX2 makes a new card there: no later read or write takes the whole one away.
        Directory.Delete(CardFile);
        File.WriteAllBytes(CardFile, Saves);
        File.SetLastWriteTimeUtc(whole, (Now - TimeSpan.FromDays(9)).UtcDateTime);
        await Card().ReadAsync(None);
        await Card(ownSwap: true).ApplyAsync([new DeleteSave(Save2)], null, None);
        Assert.True(File.Exists(whole));
    }

    [Fact]
    public async Task ANewFileIsKeptWhileThereIsNoCard()
    {
        File.WriteAllBytes(NewFile, Saves);
        File.SetLastWriteTimeUtc(NewFile, (Now - TimeSpan.FromHours(9)).UtcDateTime);

        await Card().ReadAsync(None);

        Assert.True(File.Exists(NewFile));
    }

    [Fact]
    public async Task ACardFileOfErasedBytesIsNotFormattedAndFormatsAsAnEmptyCard()
    {
        // G15: PCSX2 makes a new card file of erased bytes, which its slot shows as an unformatted card.
        var erased = new byte[Saves.Length];
        Array.Fill(erased, (byte)0xFF);
        File.WriteAllBytes(CardFile, erased);
        var card = Card(ownSwap: true);

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.NotFormatted, (string?)null, (string?)null), (read.State, read.ReadOnlyReason, read.Problem));
        Assert.Empty(read.Saves);
        Assert.Equal(Pcsx2Runs, (await Card(() => true, inSlot: true).ReadAsync(None)).ReadOnlyReason);

        await card.FormatAsync(null, None);

        var formatted = McImage.Open(File.ReadAllBytes(CardFile));
        Assert.True(formatted.Check.Ok);
        Assert.Empty(formatted.List(string.Empty));
        read = await card.ReadAsync(None);
        Assert.Equal((CardState.Ready, 0), (read.State, read.Saves.Count));

        // A whole-card backup of erased bytes is no card, and only read.
        File.WriteAllBytes(CardFile, erased);
        Assert.Equal(CardState.CantRead, (await Card(readOnly: true, kind: CardKind.WholeBackup).ReadAsync(None)).State);
    }

    [Fact]
    public async Task ASaveOfExactlyTheFreeRoomFitsAndOneMoreDoesnt()
    {
        File.WriteAllBytes(CardFile, Saves);

        // 7.8 MB free and room in the root for one more entry: 2 KB of entries and 7,972 of file fit, 7,973 don't.
        var oneMore = await Assert.ThrowsAsync<CardNoRoomException>(
            () => Card().ApplyAsync([new WriteSave(Save("BASLUS-20228SH2", "Silent Hill 2", ("data.bin", 7973 * 1024)))], null, None));
        Assert.Equal((7975, 7974), (oneMore.NeededKb, oneMore.FreeKb));
        await Card().ApplyAsync([new WriteSave(Save("BASLUS-20228SH2", "Silent Hill 2", ("data.bin", 7972 * 1024)))], null, None);
        Assert.Equal(0, McImage.Open(File.ReadAllBytes(CardFile)).FreeKb);
    }

    [Fact]
    public async Task ASaveOfExactlyTheFreeRoomDoesntFitWhenTheRootNeedsAClusterForIt()
    {
        // After KINGDOM HEARTS II the root's three clusters are full, and 7.8 MB are free: the save needs one more.
        var before = McChange.Apply(Saves, [new WriteSave(SaveBackupsTests.Kh2Save())]).Image;
        File.WriteAllBytes(CardFile, before);

        var refused = await Assert.ThrowsAsync<CardNoRoomException>(
            () => Card().ApplyAsync([new WriteSave(Save("BASLUS-20228SH2", "Silent Hill 2", ("data.bin", 7966 * 1024)))], null, None));

        Assert.Equal(("BASLUS-20228SH2", 7969, 7968), (refused.Save, refused.NeededKb, refused.FreeKb));
        Assert.Equal(before, File.ReadAllBytes(CardFile));
    }

    [Theory]
    [InlineData(Damage.SizeDisagrees)]
    [InlineData(Damage.ClusterInTwoChains)]
    [InlineData(Damage.FreeCountWrong)]
    [InlineData(Damage.CutWriteInBackupBlock)]
    [InlineData(Damage.SharedBetweenSaves)]
    [InlineData(Damage.CutShort)]
    public async Task ACardWhoseCheckFailsIsListedAndOnlyRead(Damage damage)
    {
        var before = Damaged(Saves, damage);
        File.WriteAllBytes(CardFile, before);
        var card = Card();

        var read = await card.ReadAsync(None);

        Assert.Equal(CardState.Ready, read.State);
        Assert.Equal(DontAddUp, read.ReadOnlyReason);
        Assert.False(string.IsNullOrEmpty(read.Problem));
        Assert.Contains(read.Saves, row => row.Folder == Save1);
        Assert.Equal(DontAddUp, (await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new DeleteSave(Save1)], null, None))).Message);
        Assert.Equal(DontAddUp, (await Assert.ThrowsAsync<CardChangedException>(() => card.FormatAsync(null, None))).Message);
        Assert.Equal(before, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));
    }

    /// <summary>
    /// Once the multi-install gate passed: such a card isn't only read, a save on it changes as on any
    /// card, and the folders whose clusters another shares are never deleted, nor the card formatted.
    /// </summary>
    [Fact]
    public async Task AMultiInstallsSavesChangeOnceItsGatePassedButNotItsSharedFolders()
    {
        var before = Damaged(Saves, Damage.MultiInstall);
        File.WriteAllBytes(CardFile, before);
        var card = Card();

        var read = await card.ReadAsync(None);

        Assert.True(CardRules.MultiInstallWritable);
        Assert.True(read.Facts!.MultiInstall);
        Assert.Null(read.Problem);
        Assert.Null(read.ReadOnlyReason);

        // While PCSX2 holds it, PCSX2's reason alone.
        var held = await Card(() => true, inSlot: true).ReadAsync(None);
        Assert.Equal((Pcsx2Runs, true), (held.ReadOnlyReason, held.Pcsx2Holds));

        foreach (var folder in new[] { "BIEXEC-SYSTEM", "BAEXEC-SYSTEM" })
        {
            await Assert.ThrowsAsync<McChangeException>(() => card.ApplyAsync([new DeleteSave(folder)], null, None));
        }

        Assert.Equal(NoFormat, (await Assert.ThrowsAsync<CardChangedException>(() => card.FormatAsync(null, None))).Message);
        Assert.Equal(before, File.ReadAllBytes(CardFile));

        await card.ApplyAsync([new DeleteSave(Save3)], null, None);

        var after = McImage.Open(File.ReadAllBytes(CardFile));
        Assert.Equal(new McCheckResult(Ok: true, Problem: null, MultiInstall: true, CutWrite: false), after.Check);
        Assert.Equal(["BIEXEC-SYSTEM", "BAEXEC-SYSTEM"], after.List(string.Empty).Select(entry => entry.Name));
        Assert.Equal(McImage.Open(before).ReadSave("BIEXEC-SYSTEM").ContentHash, after.ReadSave("BIEXEC-SYSTEM").ContentHash);
    }

    [Fact]
    public async Task EveryRowHasItsContentHashRoomAndFiles()
    {
        File.WriteAllBytes(CardFile, Saves);

        var read = await Card().ReadAsync(None);

        Assert.Equal(TheSaves.Select(save => save.ContentHash), read.Saves.Select(row => row.ContentHash));
        Assert.Equal(TheSaves.Select(CardRoom.SaveKb), read.Saves.Select(row => row.Kb));
        Assert.Equal(TheSaves.Select(save => (DateTime?)save.Modified), read.Saves.Select(row => row.Modified));
        Assert.Equal(TheSaves[1].Files.Select(file => new SaveRowFile(file.Name, file.Data.Length, file.Modified)), read.Saves[1].Files);
        Assert.All(read.Saves, row => Assert.Equal((false, true, (string?)null, (IconSys?)null), (row.HoldsFolder, row.CanDelete, row.Problem, row.Sys)));
        Assert.Equal(TheSaves.Select(CardRoom.SaveKb), TheSaves.Select(save => read.Facts!.FolderKb[save.Folder]));
        Assert.Equal(TheSaves.Select(save => save.Files.Select(file => file.Name).ToArray()), TheSaves.Select(save => read.Facts!.TopFolders[save.Folder].ToArray()));
    }

    [Fact]
    public async Task ASaveWithAFolderInsideIsListedDeletedAndBackedUpWholeButNeverWritten()
    {
        var holding = Holding("BASLUS-99905FOLDER");
        var before = McChange.BuildPs2(new CardContents([TheSaves[0], holding], []), Now);
        File.WriteAllBytes(CardFile, before);
        var card = Card();

        var read = await card.ReadAsync(None);
        Assert.Null(read.ReadOnlyReason);
        Assert.False(read.Saves[0].HoldsFolder);
        var row = read.Saves[1];
        Assert.Equal((holding.Folder, true, HoldsFolder), (row.Folder, row.HoldsFolder, row.Problem));
        Assert.Equal(holding.ContentHash, row.ContentHash);
        Assert.Equal(CardRoom.SaveKb(holding), row.Kb);
        Assert.Equal(["icon.sys", "data.bin"], row.Files.Select(file => file.Name));

        var reads = new List<SaveRead>();
        await card.ReadSavesAsync(
            [holding.Folder, Save1],
            save =>
            {
                reads.Add(save);
                return Task.CompletedTask;
            },
            None);
        Assert.Equal(new SaveRead(holding.Folder, null, HoldsFolder), reads[0]);
        Assert.Equal((Save1, TheSaves[0].ContentHash, (string?)null), (reads[1].Folder, reads[1].Save!.ContentHash, reads[1].Problem));

        var whole = await card.ReadWholeAsPs2Async(null, None);
        Assert.Equal(before, whole.Image);
        Assert.Equal(2, whole.Saves);
        Assert.Empty(whole.Unread);
        Assert.Single(McImage.Open(whole.Image).ReadSave(holding.Folder).Folders);

        await Assert.ThrowsAsync<McChangeException>(() => card.ApplyAsync([new WriteSave(Holding("BASLUS-99906FOLDER"))], null, None));
        Assert.Equal(before, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));

        await card.ApplyAsync([new DeleteSave(holding.Folder)], null, None);

        Assert.Equal([Save1], (await card.ReadAsync(None)).Saves.Select(each => each.Folder));
    }

    [Fact]
    public async Task ASaveThatIsntThereGivesItsReason()
    {
        File.WriteAllBytes(CardFile, Saves);
        var reads = new List<SaveRead>();

        await Card().ReadSavesAsync(
            ["BASLUS-99999GONE"],
            save =>
            {
                reads.Add(save);
                return Task.CompletedTask;
            },
            None);

        var read = Assert.Single(reads);
        Assert.Equal(("BASLUS-99999GONE", (SaveContent?)null), (read.Folder, read.Save));
        Assert.False(string.IsNullOrEmpty(read.Problem));
    }

    [Fact]
    public async Task ARowWithoutIconSysAndOneWhoseIconSysCantBeReadDifferInTheirFiles()
    {
        var broken = Save("BASLUS-99907BROKEN", "Broken", ("icon.sys", 10), ("data.bin", 100));
        File.WriteAllBytes(CardFile, McChange.Apply(Saves, [new WriteSave(broken)]).Image);

        var read = await Card().ReadAsync(None);

        var without = read.Saves[0];
        var unreadable = read.Saves[3];
        Assert.Equal((Save1, "BASLUS-99907BROKEN"), (without.Folder, unreadable.Folder));
        Assert.Null(without.Sys);
        Assert.Null(unreadable.Sys);
        Assert.DoesNotContain(without.Files, file => file.Name == "icon.sys");
        Assert.Contains(unreadable.Files, file => file.Name == "icon.sys");
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(8 * 1024 * 1024)]
    public async Task AFileThatIsntACardIsOnlyRead(int bytes)
    {
        var before = new byte[bytes];
        File.WriteAllBytes(CardFile, before);
        var card = Card();

        var read = await card.ReadAsync(None);

        Assert.Equal(CardState.CantRead, read.State);
        Assert.False(string.IsNullOrEmpty(read.Problem));
        Assert.Empty(read.Saves);
        Assert.Null(read.Facts);
        var whole = await card.ReadWholeAsPs2Async(null, None);
        Assert.Equal(before, whole.Image);
        Assert.Equal(0, whole.Saves);
        await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new DeleteSave(Save1)], null, None));
        await Assert.ThrowsAsync<CardChangedException>(() => card.FormatAsync(null, None));
        Assert.Equal(before, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));
    }

    [Fact]
    public async Task ACardFileThatIsGoneCantBeRead()
    {
        var read = await Card().ReadAsync(None);

        Assert.Equal(CardState.CantRead, read.State);
        Assert.False(string.IsNullOrEmpty(read.Problem));
        await Assert.ThrowsAsync<CardChangedException>(() => Card().ApplyAsync([new DeleteSave(Save1)], null, None));
    }

    [Fact]
    public async Task ASaveThatDoesntFitIsRefusedWithItsRoom()
    {
        var before = Saves;
        File.WriteAllBytes(CardFile, before);

        // 7.8 MB free; the save of KINGDOM HEARTS II takes 6 KB, and this one 2 KB for its entries and 7,973 for its file.
        var big = Save("BASLUS-20228SH2", "Silent Hill 2", ("data.bin", 7973 * 1024));
        var titled = await Assert.ThrowsAsync<CardNoRoomException>(
            () => Card().ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save()), new WriteSave(big) { Title = "SILENT HILL 2" }], null, None));
        var untitled = await Assert.ThrowsAsync<CardNoRoomException>(() => Card().ApplyAsync([new WriteSave(big)], null, None));

        Assert.Equal(("SILENT HILL 2", 7975, 7968), (titled.Save, titled.NeededKb, titled.FreeKb));
        Assert.Equal(("BASLUS-20228SH2", 7975, 7974), (untitled.Save, untitled.NeededKb, untitled.FreeKb));
        Assert.Equal(before, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));
    }

    [Fact]
    public async Task ASaveNotThereOrThereAlreadyMeansTheCardChanged()
    {
        var before = Saves;
        File.WriteAllBytes(CardFile, before);

        await Assert.ThrowsAsync<CardChangedException>(() => Card().ApplyAsync([new DeleteSave("BASLUS-99999GONE")], null, None));
        await Assert.ThrowsAsync<CardChangedException>(() => Card().ApplyAsync([new WriteSave(TheSaves[0])], null, None));
        await Assert.ThrowsAsync<CardChangedException>(() => Card().ApplyAsync([new DeleteSave(Save1), new DeleteSave(Save1)], null, None));

        Assert.Equal(before, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(NewFile));
    }

    [Fact]
    public async Task Pcsx2sChecksumChangesOnEveryWriteAndFormatByTheChangedWords()
    {
        var before = Saves;
        File.WriteAllBytes(CardFile, before);
        var card = Card();

        await card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None);
        var written = File.ReadAllBytes(CardFile);
        await card.FormatAsync(null, None);
        var formatted = File.ReadAllBytes(CardFile);

        AssertChecksumChanged(before, written);
        AssertChecksumChanged(written, formatted);

        // The format is McChange's, at the card's clock, with only the checksum changed.
        var expected = McChange.Format(written, Now);
        formatted.AsSpan(Checksum, 8).CopyTo(expected.AsSpan(Checksum));
        Assert.Equal(expected, formatted);
        Assert.True(McImage.Open(formatted).Check.Ok);
        Assert.Empty(McImage.Open(formatted).List(""));
    }

    [Fact]
    public void AWriteWhoseChangesCancelOutStillChangesTheChecksum()
    {
        var before = Saves;

        var same = (byte[])before.Clone();
        ImageFileCard.ChangeChecksum(before, same);

        // Two words changed alike cancel out as well.
        var twice = (byte[])before.Clone();
        twice[0x4000] ^= 0x10;
        twice[0x4008] ^= 0x10;
        var changedTwice = (byte[])twice.Clone();
        ImageFileCard.ChangeChecksum(before, changedTwice);

        // One word changed gives its change.
        var once = (byte[])before.Clone();
        once[0x4001] ^= 0x20;
        var changedOnce = (byte[])once.Clone();
        ImageFileCard.ChangeChecksum(before, changedOnce);

        Assert.Equal(Word(before, Checksum) ^ 1, Word(same, Checksum));
        Assert.Equal(Word(before, Checksum) ^ 1, Word(changedTwice, Checksum));
        Assert.Equal(Word(before, Checksum) ^ 0x2000, Word(changedOnce, Checksum));
        foreach (var (expected, actual) in new[] { (before, same), (twice, changedTwice), (once, changedOnce) })
        {
            Assert.Equal(expected[..Checksum], actual[..Checksum]);
            Assert.Equal(expected[(Checksum + 8)..], actual[(Checksum + 8)..]);
        }
    }

    [Fact]
    public async Task ACardWithoutEccKeepsItsSecondPage()
    {
        var before = WithoutEcc(Saves);
        File.WriteAllBytes(CardFile, before);
        IReadOnlyList<CardOp> ops = [new WriteSave(SaveBackupsTests.Kh2Save())];

        await Card().ApplyAsync(ops, null, None);

        Assert.Equal(McChange.Apply(before, ops).Image, File.ReadAllBytes(CardFile));
    }

    [Fact]
    public async Task TheFactsComeFromTheCardsOwnLauncherSettings()
    {
        var sysConf = new SaveContent("SYS-CONF", 0x8427, Saved, Saved, [new SaveFile("FREEMCB.CNF", Latin1(MenuText("wLaunchELF|mc?:/BOOT/BOOT.ELF")), 0x8417, Saved, Saved)]);
        var boot = new SaveContent("BOOT", 0x8427, Saved, Saved, [new SaveFile("BOOT.ELF", new byte[100], 0x8417, Saved, Saved)]);
        File.WriteAllBytes(CardFile, McChange.Apply(Saves, [new WriteSave(sysConf), new WriteSave(boot)]).Image);

        var facts = (await Card().ReadAsync(None)).Facts!;

        Assert.Equal(CardKind.Pcsx2File, facts.Kind);
        Assert.Equal(["BOOT/BOOT.ELF"], facts.LaunchPaths);
        Assert.Equal("FreeMcBoot", facts.LaunchedBy["BOOT/BOOT.ELF"]);
        Assert.Contains("FreeMcBoot", facts.Launchers);
        Assert.Equal(["FREEMCB.CNF"], facts.TopFolders["SYS-CONF"]);
        Assert.Empty(facts.RootFiles);
        Assert.Equal(SaveLockKind.OtherTab, CardRules.Lock(facts, "BOOT").Kind);
    }

    private static SaveContent Holding(string folder) =>
        Save(folder, "Loadout test 5", ("icon.sys", 964), ("data.bin", 500)) with { Folders = [Save("INSIDE", "Inside", ("inner.bin", 300))] };

    private static ulong Word(byte[] card, int at) => BinaryPrimitives.ReadUInt64LittleEndian(card.AsSpan(at));

    // PCSX2's checksum changed by every other 8-byte word's change, and the rest of page 1 (its data and spare bytes,
    // 528 to 1,056) as it was.
    private static void AssertChecksumChanged(byte[] before, byte[] after)
    {
        var changes = 0UL;
        for (var at = 0; at < before.Length; at += 8)
        {
            changes ^= at == Checksum ? 0 : Word(before, at) ^ Word(after, at);
        }

        Assert.NotEqual(0UL, changes);
        Assert.Equal(Word(before, Checksum) ^ changes, Word(after, Checksum));
        Assert.Equal(before[(Checksum + 8)..1056], after[(Checksum + 8)..1056]);
    }

    [Fact]
    public async Task ACardFileWindowsCantReadForAnotherReasonIsSaidPlainlyWithWindowsWordsForLogs()
    {
        // A failure Loadout has no words of its own for never puts Windows' text in the sentence.
        File.WriteAllBytes(CardFile, Saves);
        var card = Card(pcsx2Running: () => true, inSlot: true, betweenReads: () => throw new IOException("The device is not ready.", unchecked((int)0x80070015)));
        var copies = new List<SaveRead>();
        await card.ReadSavesAsync([Save2], each => Task.Run(() => copies.Add(each)), None);

        var copy = Assert.Single(copies);
        Assert.Equal(("Loadout couldn't read PCSX2's Mcd001", true, "The device is not ready."), (copy.Problem, copy.CardFailed, copy.WindowsSaid));
        Assert.Equal(
            "Loadout couldn't read PCSX2's Mcd001, so the one there can't be backed up first",
            CardTexts.ThereNotBackedUpFor(copy));
    }

    [Fact]
    public async Task ACardFileAnotherProgramHoldsIsSaidInLoadoutsWords()
    {
        // A read of the card's file another program holds gives each save Loadout's words, marked as the card's.
        File.WriteAllBytes(CardFile, Saves);
        var card = Card();
        await card.ReadAsync(None);
        var copies = new List<SaveRead>();
        using (new FileStream(CardFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await card.ReadSavesAsync([Save2], each => Task.Run(() => copies.Add(each)), None);
        }

        var copy = Assert.Single(copies);
        Assert.Equal(("Another program has PCSX2's Mcd001 open", true), (copy.Problem, copy.CardFailed));
    }

    private ImageFileCard Card(
        Func<bool>? pcsx2Running = null,
        bool readOnly = false,
        CardKind kind = CardKind.Pcsx2File,
        bool inSlot = false,
        Action? betweenReads = null,
        Action? beforeSwap = null,
        Func<bool>? inSlotNow = null,
        bool ownSwap = false)
    {
        var card = new ImageFileCard(CardFile, new CardSource(CardSourceKind.Pcsx2, CardFile, "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001"), kind, pcsx2Running ?? (() => false), readOnly)
        {
            Clock = new StillClock(Now),
            InSlot = inSlot,
            InSlotNow = inSlotNow,
            BetweenReads = betweenReads,
            BeforeSwap = beforeSwap,
        };
        if (!ownSwap)
        {
            card.Swap = TestFiles.Swap;
        }

        return card;
    }

    // Another program's file under the card's name after a swap that failed is no proof that the card is there.
    [Fact]
    public async Task AnotherFileUnderTheCardsNameNeverCostsTheWholeCard()
    {
        File.WriteAllBytes(CardFile, Saves);
        var card = Card();
        card.Swap = (_, own, kept) =>
        {
            File.Move(own, kept);
            File.WriteAllBytes(own, new byte[16]);
            throw new IOException("The file can't be moved.");
        };

        var failure = await Assert.ThrowsAsync<IOException>(() => card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None));

        var whole = CardFile + ".loadout-old";
        Assert.Equal(16, new FileInfo(CardFile).Length);
        Assert.Equal(Saves, File.ReadAllBytes(whole));

        // That file may hold newer saves by the time it is read, so the advice says what goes.
        Assert.Equal(
            "Windows took Mcd001.ps2 away, and another file has its name now. The whole card, as it was before this change, is in " + whole
                + ". To use it again, copy any new saves off the card that is there now, as they go with it, then close PCSX2 and give that file the name Mcd001.ps2.",
            failure.Message);

        // Nor does a later read, with that file there, or the next write.
        File.SetLastWriteTimeUtc(whole, (Now - TimeSpan.FromDays(9)).UtcDateTime);
        await Card().ReadAsync(None);
        Assert.True(File.Exists(whole));
    }

    // R1: Windows refused the swap as PCSX2 had the card open, and a game saved to it before Loadout looked. The card never left.
    [Fact]
    public async Task ACardAGameSavedToWhileTheSwapFailedIsNeverCalledTakenAway()
    {
        File.WriteAllBytes(CardFile, Saves);
        var saved = CardFixtureBuilder.Empty;
        var card = Card();
        card.Swap = (_, own, _) =>
        {
            File.WriteAllBytes(own, saved);
            throw new IOException("Another program has the file open.");
        };

        var failure = await Assert.ThrowsAsync<IOException>(() => card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None));

        Assert.Equal("Another program has the file open.", failure.Message);
        Assert.Equal(saved, File.ReadAllBytes(CardFile));
        Assert.False(File.Exists(CardFile + ".loadout-old"));
    }

    // R5 and R7: a left old file is known by its time too, and one is found though the one before it is gone.
    [Fact]
    public async Task ALeftOldFileIsKnownByMoreThanItsNameAndPlace()
    {
        File.WriteAllBytes(CardFile, Saves);
        var old = CardFile + ".loadout-old";
        var card = Card();
        FileStream? open = null;
        card.Swap = (file, own, kept) =>
        {
            File.Move(own, kept);
            File.Move(file, own);
            open = new FileStream(kept, FileMode.Open, FileAccess.Read, FileShare.Read);
        };
        await card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None);
        await open!.DisposeAsync();

        // Another Loadout's failed write left the only whole card there since.
        File.WriteAllBytes(old, CardFixtureBuilder.Empty);
        File.SetLastWriteTimeUtc(old, Now.UtcDateTime);
        await Card().ReadAsync(None);
        Assert.True(File.Exists(old));

        File.Delete(old);
        var third = CardFile + " (3).loadout-old";
        File.Copy(CardFile, third);
        await Card().ReadAsync(None);
        Assert.False(File.Exists(third));
    }

    [Fact]
    public async Task ASwapThatFailedAfterTheNewCardTookItsPlaceMadeTheChange()
    {
        File.WriteAllBytes(CardFile, Saves);
        var card = Card();
        card.Swap = (file, own, kept) =>
        {
            File.Move(own, kept);
            File.Move(file, own);
            throw new IOException("The file's rights can't be copied.");
        };

        await card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None);

        Assert.Equal(SaveBackupsTests.Kh2Save().ContentHash, McImage.Open(File.ReadAllBytes(CardFile)).ReadSave(Kh2).ContentHash);
        Assert.Equal([CardFile], Directory.GetFiles(Path.GetDirectoryName(CardFile)!, Path.GetFileName(CardFile) + "*"));
    }

    // An old file left beside the card goes at a read once it is known to be needed by nobody.
    [Fact]
    public async Task AnOldFileLeftBesideTheCardGoesOnlyWhereItIsKnownToBeNoLoss()
    {
        File.WriteAllBytes(CardFile, Saves);
        var same = CardFile + ".loadout-old";
        var other = CardFile + " (2).loadout-old";
        File.WriteAllBytes(same, Saves);
        File.WriteAllBytes(other, CardFixtureBuilder.Empty);

        await Card().ReadAsync(None);

        Assert.Equal((false, true), (File.Exists(same), File.Exists(other)));

        // One a good write couldn't delete, as another program had it open.
        var card = Card();
        FileStream? open = null;
        card.Swap = (file, own, kept) =>
        {
            File.Move(own, kept);
            File.Move(file, own);
            open = new FileStream(kept, FileMode.Open, FileAccess.Read, FileShare.Read);
        };
        await card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None);
        Assert.True(File.Exists(same));
        await open!.DisposeAsync();

        await Card().ReadAsync(None);

        Assert.Equal((false, true), (File.Exists(same), File.Exists(other)));
    }
}
