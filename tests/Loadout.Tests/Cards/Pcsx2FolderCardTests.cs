using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Loadout.Core;
using Loadout.Persistence;
using Loadout.Vmc;
using static Loadout.Cards.CardFixtureBuilder;

namespace Loadout.Cards;

/// <summary>
/// PCSX2's folder memory card (Pcsx2FolderCard): the fixture PCSX2 2.8.2 made through Loadout Bay (CardFixtures/FolderCard,
/// see its SOURCE.txt), and cards made here as PCSX2 lays them out: what it lists, the saves it writes and reads back, the
/// index and meta entries it keeps, the names it can't hold, and that a write is all or nothing as PCSX2 sees it.
/// </summary>
public sealed class Pcsx2FolderCardTests : IDisposable
{
    private const string Bwnetcnf = "BASLUS-99911BWNETCNF";
    private const string DataSystem = "BESLES-99912DATA-SYSTEM";
    private const string Pcsx2Runs = "Save your game and close PCSX2 first: it keeps its memory cards open while it runs.";
    private const string HoldsFolder = "it holds a folder Loadout doesn't copy";
    private const string InUse = "a file in it is open in another program, such as PCSX2";
    private const string CantChange = "Windows couldn't change the card's folder. Another program may be using its files.";
    private const string Mark = " · left out: ";
    private const string Superblock = "_pcsx2_superblock";
    private const string Index = "_pcsx2_index";
    private const string Meta = "_pcsx2_meta";

    // A save's times as Save() makes them.
    private static readonly DateTime Created = new(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Modified = new(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);

    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-folder-card-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "Cards", "CardFixtures", "FolderCard", "Mcd-p3e-folder.ps2");

    private string CardFolder => Path.Combine(_root, "Mcd002.ps2");

    [Fact]
    public async Task TheFixtureReadsItsTwoSavesWithTheirTimesAndOrder()
    {
        CopyFixture();
        var card = Card();

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.Ready, (string?)null, (string?)null), (read.State, read.ReadOnlyReason, read.Problem));
        Assert.Equal([Bwnetcnf, DataSystem], read.Saves.Select(row => row.Folder));
        Assert.Equal(["list.ico", "data.bin", "icon.sys"], read.Saves[0].Files.Select(file => file.Name));
        Assert.Equal([2500L, 4097, 964], read.Saves[0].Files.Select(file => file.Size));
        Assert.Equal(["list.ico", "SAVE0.DAT", "icon.sys"], read.Saves[1].Files.Select(file => file.Name));
        Assert.Equal([Japan(1797019750), Japan(1797019752), Japan(1797019753)], read.Saves[0].Files.Select(file => file.Modified!.Value));
        Assert.Equal([Japan(1797019753), Japan(1797019759)], read.Saves.Select(row => row.Modified!.Value));
        Assert.Equal(["LOADOUT TEST FOLDER SAVE 1", "LOADOUT TEST FOLDER SAVE 2"], read.Saves.Select(row => row.Sys!.Title));
        Assert.All(read.Saves, row => Assert.Equal((false, true, (string?)null), (row.HoldsFolder, row.CanDelete, row.Problem)));

        // 12 and 8 KB, and a cluster more for the root's entries, of the 7,998 KB PCSX2 loads saves into on a folder card.
        Assert.Equal([12, 8], read.Saves.Select(row => row.Kb));
        Assert.Equal((7977, 7998), (read.FreeKb!.Value, read.TotalKb!.Value));
        Assert.Equal(CardKind.Pcsx2Folder, read.Facts!.Kind);
        Assert.Equal(["list.ico", "SAVE0.DAT", "icon.sys"], read.Facts.TopFolders[DataSystem]);
        Assert.Empty(read.Facts.RootFiles);
        Assert.Equal(8, read.Facts.FolderKb[DataSystem]);

        // C11b-6a: Loadout's rules take only B?DATA-SYSTEM itself as the PS2's own folder, so this save is a save.
        Assert.Equal(SaveLockKind.None, CardRules.Lock(read.Facts, DataSystem).Kind);

        var saves = await ReadSavesAsync(card, Bwnetcnf, DataSystem);
        var first = saves[0].Save!;
        Assert.Equal((Bwnetcnf, (ushort)0x8427, Japan(1797019748), Japan(1797019753)), (first.Folder, first.Mode, first.Created, first.Modified));
        Assert.All(first.Files, file => Assert.Equal(0x8417, file.Mode));
        Assert.Equal(Pattern(2500, 1), first.Files[0].Data);
        Assert.Equal(Pattern(4097, 2), first.Files[1].Data);
        Assert.Equal((Japan(1797019750), Japan(1797019750)), (first.Files[0].Created, first.Files[0].Modified));
        var second = saves[1].Save!;
        Assert.Equal((Japan(1797019755), Japan(1797019759)), (second.Created, second.Modified));
        Assert.Equal((Japan(1797019757), Japan(1797019758)), (second.Files[1].Created, second.Files[1].Modified));
        Assert.Equal(Pattern(3000, 2), second.Files[1].Data);
        Assert.Equal(read.Saves.Select(row => row.ContentHash), saves.Select(save => (string?)save.Save!.ContentHash));
    }

    [Fact]
    public async Task AWholeCardBackupIsACardWithEccHoldingItsSaves()
    {
        CopyFixture();
        var card = Card();
        var saves = await ReadSavesAsync(card, Bwnetcnf, DataSystem);

        var whole = await card.ReadWholeAsPs2Async(null, None);

        Assert.Equal((2, 0), (whole.Saves, whole.Unread.Count));
        Assert.Equal((8, true), McSuperblock.SizeOf(whole.Image.Length));
        var image = McImage.Open(whole.Image);
        Assert.True(image.Check.Ok);
        foreach (var save in saves.Select(read => read.Save!))
        {
            var kept = image.ReadSave(save.Folder);
            Assert.Equal(save.ContentHash, kept.ContentHash);
            Assert.Equal((save.Created, save.Modified), (kept.Created, kept.Modified));
            Assert.Equal(save.Files.Select(file => (file.Name, file.Mode, file.Modified)), kept.Files.Select(file => (file.Name, file.Mode, file.Modified)));
        }
    }

    [Fact]
    public async Task ASaveWrittenThenReadGivesTheSame()
    {
        EmptyCard();
        var card = Card();

        // A 0-byte file and a mode other than 0x8497 keep theirs in a meta entry, and so does a name PCSX2 changes on this
        // PC; a file of PCSX2's default mode and a plain name has none. A folder whose name changes gives each of its files one.
        var built = Save("BASLUS-99920LOADOUT", "Loadout test 20", ("icon.sys", 964), ("A:B", 100), ("empty.dat", 0), ("plain.bin", 3000), ("END. ", 10));
        var save = built with
        {
            Files = [built.Files[0], built.Files[1] with { Mode = 0x8497 }, built.Files[2], built.Files[3] with { Mode = 0x8497 }, built.Files[4] with { Mode = 0x8413 }],
        };
        var named = Save("BASLUS-99921:LOADOUT", "Loadout test 21", ("icon.sys", 964), ("data.bin", 500)) with { Mode = 0x8427 };

        await card.ApplyAsync([new WriteSave(save), new WriteSave(named)], null, None);

        var read = await card.ReadAsync(None);
        Assert.Equal(["BASLUS-99920LOADOUT", "BASLUS-99921:LOADOUT"], read.Saves.Select(row => row.Folder));
        Assert.Equal([save.ContentHash, named.ContentHash], read.Saves.Select(row => row.ContentHash!));
        var back = await ReadSavesAsync(card, save.Folder, named.Folder);
        AssertSame(save, back[0].Save!);
        AssertSame(named, back[1].Save!);

        var host = Path.Combine(CardFolder, "BASLUS-99920LOADOUT");
        Assert.Equal(["A_B", "END__", "empty.dat", "icon.sys", "plain.bin"], Names(Directory.GetFiles(host)));
        Assert.Equal(["A_B", "END__", "empty.dat", "icon.sys"], Names(Directory.GetFiles(Path.Combine(host, Meta))));
        Assert.False(File.Exists(Path.Combine(host, "_pcsx2_meta_directory")));
        var meta = File.ReadAllBytes(Path.Combine(host, Meta, "A_B"));
        Assert.Equal((512, "A:B", (ushort)0x8497, 100u), (meta.Length, McLayout.ReadName(meta), Mode(meta), Length(meta)));
        Assert.Equal((Created, Modified), (McLayout.ReadTime(meta.AsSpan(8)), McLayout.ReadTime(meta.AsSpan(0x18))));
        Assert.Equal(("empty.dat", (ushort)0x8417, 0u), Entry(Path.Combine(host, Meta, "empty.dat")));
        Assert.Equal(("END. ", (ushort)0x8413, 10u), Entry(Path.Combine(host, Meta, "END__")));

        var renamed = Path.Combine(CardFolder, "BASLUS-99921_LOADOUT");
        var directory = Entry(Path.Combine(renamed, "_pcsx2_meta_directory"));
        Assert.Equal(("BASLUS-99921:LOADOUT", (ushort)0x8427), (directory.Name, directory.Mode));
        Assert.Equal(["data.bin", "icon.sys"], Names(Directory.GetFiles(Path.Combine(renamed, Meta))));

        // Nothing of Loadout's own is left, and no file is read-only, which PCSX2 would give the game as 0xFF.
        Assert.Empty(LoadoutFolders());
        Assert.All(Directory.GetFiles(CardFolder, "*", SearchOption.AllDirectories), file => Assert.False(File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly)));
    }

    [Fact]
    public async Task TheIndexListsTheSaveWithUniqueOrdersFromOneAndJapanTimeSeconds()
    {
        EmptyCard();
        var save = Save("BASLUS-99920LOADOUT", "Loadout test 20", ("icon.sys", 964), ("A:B", 100), ("it's.dat", 10));

        await Card().ApplyAsync([new WriteSave(save)], null, None);

        var c = Seconds(Created);
        var m = Seconds(Modified);
        Assert.Equal(
            "{'$ROOT': {timeCreated: " + c + ",timeModified: " + m + "},"
            + "'icon.sys': {order: 1,timeCreated: " + c + ",timeModified: " + m + "},"
            + "'A_B': {order: 2,timeCreated: " + c + ",timeModified: " + m + "},"
            + "'it''s.dat': {order: 3,timeCreated: " + c + ",timeModified: " + m + "}}",
            File.ReadAllText(Path.Combine(CardFolder, save.Folder, Index)));
        Assert.Equal(1_795_168_800L + 32_400, c);
    }

    [Fact]
    public async Task AReplaceLeavesNoLoadoutFolder()
    {
        CopyFixture();
        var card = Card();
        var old = (await ReadSavesAsync(card, Bwnetcnf))[0].Save!;
        var changed = old with { Files = [old.Files[0], old.Files[1] with { Data = Pattern(5000, 9) }, old.Files[2]] };

        await card.ApplyAsync([new DeleteSave(Bwnetcnf) { BackupFile = "backup.psu" }, new WriteSave(changed)], null, None);

        Assert.Empty(LoadoutFolders());
        Assert.Equal(changed.ContentHash, (await ReadSavesAsync(card, Bwnetcnf))[0].Save!.ContentHash);
        Assert.Equal([Bwnetcnf, DataSystem], (await card.ReadAsync(None)).Saves.Select(row => row.Folder));
    }

    [Fact]
    public async Task AReplaceWhoseNewSaveCantTakeItsPlaceKeepsTheOldOne()
    {
        CopyFixture();
        var before = Tree();
        var old = (await ReadSavesAsync(Card(), Bwnetcnf))[0].Save!;
        var changed = old with { Files = [old.Files[0], old.Files[1] with { Data = Pattern(5000, 9) }, old.Files[2]] };

        // Another program opens a file of the new save once it is written whole, so Windows won't move its folder.
        FileStream? held = null;
        var card = Card(() =>
        {
            if (held is null && LoadoutFolders().FirstOrDefault() is { } written)
            {
                held = new FileStream(Directory.GetFiles(written).First(), FileMode.Open, FileAccess.Read, FileShare.None);
            }

            return false;
        });
        try
        {
            var refused = await Assert.ThrowsAsync<IOException>(() => card.ApplyAsync([new DeleteSave(Bwnetcnf) { BackupFile = "backup.psu" }, new WriteSave(changed)], null, None));
            Assert.Equal(CantChange, refused.Message);
            Assert.NotNull(held);
            Assert.Equal(old.ContentHash, (await ReadSavesAsync(Card(), Bwnetcnf))[0].Save!.ContentHash);
        }
        finally
        {
            held?.Dispose();
        }

        // The new save's folder, once let go, goes at the next read.
        await Card().ReadAsync(None);
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task Pcsx2StartedBeforeTheSavesTakeTheirPlaceChangesNothing()
    {
        CopyFixture();
        var before = Tree();

        // PCSX2 starts once the new save is written, the card in one of its slots, and runs from then on.
        var started = false;
        var card = Card(() => started |= LoadoutFolders().Length > 0, inSlot: true);

        var refused = await Assert.ThrowsAsync<CardChangedException>(
            () => card.ApplyAsync([new DeleteSave(DataSystem) { BackupFile = "backup.psu" }, new WriteSave(SaveBackupsTests.Kh2Save())], null, None));

        Assert.True(started);
        Assert.Equal(Pcsx2Runs, refused.Message);
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task WhilePcsx2RunsACardInItsSlotsIsOnlyRead()
    {
        CopyFixture();
        var before = Tree();
        var card = Card(() => true, inSlot: true);

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.Ready, Pcsx2Runs), (read.State, read.ReadOnlyReason));
        Assert.Equal(2, read.Saves.Count);
        Assert.Equal(Pcsx2Runs, (await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new DeleteSave(Bwnetcnf)], null, None))).Message);
        Assert.Equal(Pcsx2Runs, (await Assert.ThrowsAsync<CardChangedException>(() => card.FormatAsync(null, None))).Message);
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task WhilePcsx2RunsAFolderCardInNoSlotIsChangedAsWhenItIsClosed()
    {
        // The owner's call 7: PCSX2 holds only the cards its settings put in a slot.
        CopyFixture();
        var card = Card(() => true, inSlotNow: () => false);

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.Ready, (string?)null), (read.State, read.ReadOnlyReason));
        await card.ApplyAsync([new DeleteSave(Bwnetcnf) { BackupFile = "backup.psu" }], null, None);
        Assert.Equal([DataSystem], (await card.ReadAsync(None)).Saves.Select(row => row.Folder));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AFolderCardPutInAPcsx2SlotAfterItWasReadIsntChanged(int asked)
    {
        // Put in a slot between the read and the write (asked first as the write starts), or once the new save is written
        // (asked again just before the saves take their place).
        CopyFixture();
        var before = Tree();
        var asks = 0;
        var card = Card(() => true, inSlotNow: () => ++asks >= asked);

        var refused = await Assert.ThrowsAsync<CardChangedException>(
            () => card.ApplyAsync([new DeleteSave(DataSystem) { BackupFile = "backup.psu" }, new WriteSave(SaveBackupsTests.Kh2Save())], null, None));

        Assert.Equal((true, CardTexts.Pcsx2SlotNow, asked), (refused.Held, refused.Message, asks));
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task WhilePcsx2RunsAFolderCardWithAFileAnotherProgramHoldsIsntChanged()
    {
        // A file of a save the change doesn't touch, held as PCSX2 holds a card in its slot: the card isn't changed.
        CopyFixture();
        var before = Tree();
        var card = Card(() => true, inSlotNow: () => false);
        using (new FileStream(Path.Combine(CardFolder, Bwnetcnf, "data.bin"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var refused = await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new DeleteSave(DataSystem) { BackupFile = "backup.psu" }], null, None));
            Assert.Equal((true, CardTexts.CardFileOpen), (refused.Held, refused.Message));
        }

        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task ACutWriteLeavesOnlyLoadoutsFoldersWhichTheNextReadPutsRight()
    {
        CopyFixture();
        var before = Tree();

        // A replace cut once its old save was moved aside; a new save written whole, and the old save of a replace that ended,
        // not yet deleted; and a format's new superblock not yet in its place.
        Directory.Move(Path.Combine(CardFolder, Bwnetcnf), Path.Combine(CardFolder, "_pcsx2_loadout_old_" + Bwnetcnf));
        CopyDirectory(Path.Combine(Fixture, DataSystem), Path.Combine(CardFolder, "_pcsx2_loadout_1"));
        File.SetAttributes(Path.Combine(CardFolder, "_pcsx2_loadout_1", "SAVE0.DAT"), FileAttributes.ReadOnly);
        CopyDirectory(Path.Combine(Fixture, DataSystem), Path.Combine(CardFolder, "_pcsx2_loadout_old_" + DataSystem));
        File.WriteAllBytes(Path.Combine(CardFolder, "_pcsx2_loadout_superblock"), new byte[8192]);

        // While PCSX2 runs, the old save of a card in its slot isn't put back, as PCSX2 wouldn't know it.
        var running = await Card(() => true, inSlot: true).ReadAsync(None);
        Assert.Equal([DataSystem], running.Saves.Select(row => row.Folder));
        Assert.True(Directory.Exists(Path.Combine(CardFolder, "_pcsx2_loadout_old_" + Bwnetcnf)));

        var read = await Card().ReadAsync(None);

        Assert.Equal([Bwnetcnf, DataSystem], read.Saves.Select(row => row.Folder));
        Assert.Equal(before, Tree());
    }

    [Theory]
    [InlineData("flow")]
    [InlineData("block")]
    [InlineData("block CRLF, quoted")]
    [InlineData("old root")]
    [InlineData("NUL-padded")]
    public async Task IndexesOfEachShapeRead(string shape)
    {
        EmptyCard();
        var folder = Path.Combine(CardFolder, "BASLUS-99960INDEX");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "a.bin"), Pattern(10, 1));
        File.WriteAllBytes(Path.Combine(folder, "b.bin"), Pattern(20, 2));
        File.WriteAllBytes(Path.Combine(folder, "c.bin"), Pattern(30, 3));
        File.WriteAllText(Path.Combine(folder, Index), IndexText(shape));

        var save = (await ReadSavesAsync(Card(), "BASLUS-99960INDEX"))[0].Save!;

        Assert.Equal((Japan(1797000000), Japan(1797000300)), (save.Created, save.Modified));
        Assert.Equal(["c.bin", "a.bin", "b.bin"], save.Files.Select(file => file.Name));
        Assert.Equal(
            [(Japan(1797000050), Japan(1797000060)), (Japan(1797000010), Japan(1797000020)), (Japan(1797000030), Japan(1797000040))],
            save.Files.Select(file => (file.Created, file.Modified)));
        Assert.All(save.Files, file => Assert.Equal(0x8497, file.Mode));
    }

    [Fact]
    public async Task AnIndexThatDoesntReadCountsAsMissing()
    {
        EmptyCard();
        var folder = Path.Combine(CardFolder, "BASLUS-99960INDEX");
        Directory.CreateDirectory(folder);
        var hostTime = new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc);
        foreach (var name in new[] { "a.bin", "b.bin", "c.bin" })
        {
            File.WriteAllBytes(Path.Combine(folder, name), Pattern(10, 1));
            File.SetCreationTimeUtc(Path.Combine(folder, name), hostTime);
            File.SetLastWriteTimeUtc(Path.Combine(folder, name), hostTime);
        }

        File.WriteAllText(Path.Combine(folder, Index), "{$ROOT: {timeCreated: 1797000000,timeMod");

        var save = (await ReadSavesAsync(Card(), "BASLUS-99960INDEX"))[0].Save!;

        // Files the index doesn't order come last found first; a time PCSX2 takes from this PC is put on the card as it is,
        // so it reads 9 hours early.
        Assert.Equal(["c.bin", "b.bin", "a.bin"], save.Files.Select(file => file.Name));
        Assert.All(save.Files, file => Assert.Equal((hostTime.AddHours(-9), hostTime.AddHours(-9)), (file.Created, file.Modified)));
    }

    [Fact]
    public async Task AFileTheIndexDoesntOrderComesFirstAndASecondFileOfOneOrderIsLeftOut()
    {
        EmptyCard();
        var folder = Path.Combine(CardFolder, "BASLUS-99961ORDER");
        Directory.CreateDirectory(folder);
        foreach (var name in new[] { "a.bin", "b.bin", "c.bin", "d.bin" })
        {
            File.WriteAllBytes(Path.Combine(folder, name), Pattern(10, 1));
        }

        File.WriteAllText(
            Path.Combine(folder, Index),
            "{$ROOT: {timeCreated: 1797000000,timeModified: 1797000300},a.bin: {order: 1,timeCreated: 1797000010,timeModified: 1797000020},b.bin: {order: 1,timeCreated: 1797000030,timeModified: 1797000040}}");

        var read = await Card().ReadAsync(None);

        Assert.Equal(["d.bin", "c.bin", "a.bin"], read.Saves[0].Files.Select(file => file.Name));
    }

    [Fact]
    public async Task NamesPcsx2CantHoldAreLeftOutWithTheirReason()
    {
        CopyFixture();
        var facts = (await Card().ReadAsync(None)).Facts!;
        string? LeftOut(string folder, params string[] files) => CardRules.LeftOut(facts, "PCSX2's Mcd002", folder, files, targetIsRealCard: false);
        var shiftJis = "BISLPS-12345" + Latin1(0x82, 0xA0);
        var utf8 = "BASLUS-99930" + Latin1(0xC3, 0xA9);

        // Names PCSX2 changes on this PC go, their true name in a meta entry; UTF-8 beyond ASCII too, and a replace.
        Assert.Null(LeftOut("BASLUS-99930X", "icon.sys", "A:B", "END. ", "it's.dat"));
        Assert.Null(LeftOut(utf8, "icon.sys"));
        Assert.Null(LeftOut(Bwnetcnf, "icon.sys"));

        Assert.Equal(Mark + "PCSX2's folder card can't hold its file a_b", LeftOut("BASLUS-99930X", "a:b", "a_b"));
        Assert.Equal(Mark + "PCSX2's folder card can't hold its file DATA.BIN", LeftOut("BASLUS-99930X", "data.bin", "DATA.BIN"));
        Assert.Equal(Mark + "PCSX2's folder card can't hold a save named " + shiftJis, LeftOut(shiftJis, "icon.sys"));
        Assert.Equal(Mark + "PCSX2's folder card can't hold its file " + Latin1(0x82, 0xA0) + ".dat", LeftOut("BASLUS-99930X", Latin1(0x82, 0xA0) + ".dat"));
        Assert.Equal(Mark + "PCSX2's folder card can't hold a save named basLUS-99911BWNETCNF", LeftOut("basLUS-99911BWNETCNF", "icon.sys"));
        Assert.Equal(Mark + "PCSX2's folder card can't hold a save named CON", LeftOut("CON", "icon.sys"));
        Assert.Equal(Mark + "PCSX2's folder card can't hold its file aux.dat", LeftOut("BASLUS-99930X", "aux.dat"));
        Assert.Equal(Mark + "PCSX2's folder card can't hold its file LPT1", LeftOut("BASLUS-99930X", "LPT1"));
        Assert.Equal(Mark + "PCSX2's folder card can't hold a save named _pcsx2_x", LeftOut("_pcsx2_x", "icon.sys"));
        Assert.Equal(Mark + "PCSX2's folder card can't hold its file _pcsx2_index", LeftOut("BASLUS-99930X", "_pcsx2_index"));
        Assert.Equal(Mark + "PCSX2's folder card can't hold its file a?b", LeftOut("BASLUS-99930X", "a?b"));

        // A card file takes them all.
        var image = new CardFacts(CardKind.Pcsx2File, null, facts.TopFolders, [], [], [], [], false);
        Assert.Null(CardRules.LeftOut(image, "PCSX2's Mcd001", shiftJis, ["data.bin", "DATA.BIN"], targetIsRealCard: false));

        // The card itself refuses them, and writes nothing.
        var before = Tree();
        await Assert.ThrowsAsync<McChangeException>(() => Card().ApplyAsync([new WriteSave(Save(shiftJis, "Loadout test 30", ("data.bin", 100)))], null, None));
        await Assert.ThrowsAsync<McChangeException>(() => Card().ApplyAsync([new WriteSave(Save("BASLUS-99930X", "Loadout test 30", ("data.bin", 100), ("DATA.BIN", 100)))], null, None));
        await Assert.ThrowsAsync<McChangeException>(() => Card().ApplyAsync([new WriteSave(Save("basLUS-99911BWNETCNF", "Loadout test 30", ("data.bin", 100)))], null, None));
        Assert.Equal(before, Tree());

        // UTF-8 is the name on this PC, and the card's bytes again when read.
        await Card().ApplyAsync([new WriteSave(Save(utf8, "Loadout test 31", ("data.bin", 100)))], null, None);
        Assert.True(Directory.Exists(Path.Combine(CardFolder, "BASLUS-99930é")));
        Assert.Contains(utf8, (await Card().ReadAsync(None)).Saves.Select(row => row.Folder));
    }

    [Fact]
    public async Task ASaveWithAFolderInsideIsListedDeletedAndBackedUpWholeButNeverWritten()
    {
        EmptyCard();
        var folder = Path.Combine(CardFolder, "BASLUS-99905FOLDER");
        Directory.CreateDirectory(Path.Combine(folder, "INSIDE"));
        File.WriteAllBytes(Path.Combine(folder, "data.bin"), Pattern(500, 1));
        File.WriteAllBytes(Path.Combine(folder, "INSIDE", "inner.bin"), Pattern(300, 2));
        var expected = new SaveContent("BASLUS-99905FOLDER", 0x8427, Created, Created, [new SaveFile("data.bin", Pattern(500, 1), 0x8497, Created, Created)])
        {
            Folders = [new SaveContent("INSIDE", 0x8427, Created, Created, [new SaveFile("inner.bin", Pattern(300, 2), 0x8497, Created, Created)])],
        };
        var card = Card();

        var row = Assert.Single((await card.ReadAsync(None)).Saves);
        Assert.Equal(("BASLUS-99905FOLDER", true, HoldsFolder, expected.ContentHash, CardRoom.SaveKb(expected)), (row.Folder, row.HoldsFolder, row.Problem, row.ContentHash, row.Kb));
        Assert.Equal(new SaveRead("BASLUS-99905FOLDER", null, HoldsFolder), (await ReadSavesAsync(card, "BASLUS-99905FOLDER"))[0]);
        var whole = await card.ReadWholeAsPs2Async(null, None);
        Assert.Equal(1, whole.Saves);
        Assert.Equal(expected.ContentHash, McImage.Open(whole.Image).ReadSave("BASLUS-99905FOLDER").ContentHash);

        await Assert.ThrowsAsync<McChangeException>(() => card.ApplyAsync([new WriteSave(expected with { Folder = "BASLUS-99906FOLDER" })], null, None));
        Assert.Single((await card.ReadAsync(None)).Saves);

        await card.ApplyAsync([new DeleteSave("BASLUS-99905FOLDER")], null, None);
        Assert.Empty((await card.ReadAsync(None)).Saves);
        Assert.Empty(Directory.GetDirectories(CardFolder));
    }

    [Fact]
    public async Task WhatPcsx2SkipsIsNeitherListedNorChanged()
    {
        CopyFixture();
        var deleted = Path.Combine(CardFolder, "_pcsx2_deleted_BASLUS-99950OLD");
        Directory.CreateDirectory(deleted);
        File.WriteAllBytes(Path.Combine(deleted, "p.bin"), Pattern(100, 1));
        File.WriteAllText(Path.Combine(CardFolder, "notes.txt"), "mine");
        File.WriteAllText(Path.Combine(CardFolder, Bwnetcnf, "_pcsx2_index.invalid.bak"), "{");

        var read = await Card().ReadAsync(None);

        Assert.Equal([Bwnetcnf, DataSystem], read.Saves.Select(row => row.Folder));
        Assert.Equal(["list.ico", "data.bin", "icon.sys"], read.Saves[0].Files.Select(file => file.Name));
        Assert.Empty(read.Facts!.RootFiles);

        await Card().FormatAsync(null, None);

        Assert.Equal("mine", File.ReadAllText(Path.Combine(CardFolder, "notes.txt")));
        Assert.Equal(Pattern(100, 1), File.ReadAllBytes(Path.Combine(deleted, "p.bin")));
        Assert.Equal([deleted], Directory.GetDirectories(CardFolder));
    }

    [Fact]
    public async Task AFormatEmptiesTheCard()
    {
        CopyFixture();

        await Card().FormatAsync(null, None);

        var read = await Card().ReadAsync(None);
        Assert.Equal((CardState.Ready, 0, 7998, 7998), (read.State, read.Saves.Count, read.FreeKb!.Value, read.TotalKb!.Value));
        Assert.Equal(VmcImage.Create(8, Now)[..8192], File.ReadAllBytes(Path.Combine(CardFolder, Superblock)));
        Assert.Empty(Directory.GetDirectories(CardFolder));
        Assert.Equal([Superblock], Directory.GetFiles(CardFolder).Select(Path.GetFileName));
    }

    [Fact]
    public async Task ACardThatIsntFormattedIsUntilItsFormat()
    {
        // PCSX2 makes a folder card with an empty superblock, and loads nothing of it until it is formatted.
        Directory.CreateDirectory(Path.Combine(CardFolder, "BASLUS-99970HIDDEN"));
        File.WriteAllBytes(Path.Combine(CardFolder, Superblock), []);
        File.WriteAllBytes(Path.Combine(CardFolder, "BASLUS-99970HIDDEN", "data.bin"), Pattern(100, 1));
        var card = Card();

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.NotFormatted, (int?)null, 0, (CardFacts?)null), (read.State, read.FreeKb, read.Saves.Count, read.Facts));
        await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None));

        // What this PC holds of it is in its whole-card backup, and the format leaves it empty.
        Assert.Equal(1, (await card.ReadWholeAsPs2Async(null, None)).Saves);
        await card.FormatAsync(null, None);
        read = await card.ReadAsync(None);
        Assert.Equal((CardState.Ready, 0), (read.State, read.Saves.Count));
        Assert.False(Directory.Exists(Path.Combine(CardFolder, "BASLUS-99970HIDDEN")));

        // A superblock without the format's mark isn't formatted either.
        var superblock = File.ReadAllBytes(Path.Combine(CardFolder, Superblock));
        superblock[0x16] = 0xFF;
        File.WriteAllBytes(Path.Combine(CardFolder, Superblock), superblock);
        Assert.Equal(CardState.NotFormatted, (await card.ReadAsync(None)).State);
    }

    [Fact]
    public async Task ACardFolderThatIsGoneCantBeRead()
    {
        var read = await Card().ReadAsync(None);

        Assert.Equal(CardState.CantRead, read.State);
        Assert.False(string.IsNullOrEmpty(read.Problem));
        Assert.DoesNotContain(_root, read.Problem, StringComparison.OrdinalIgnoreCase);
        await Assert.ThrowsAsync<CardChangedException>(() => Card().ApplyAsync([new DeleteSave(Bwnetcnf)], null, None));
    }

    [Fact]
    public async Task ASaveOfExactlyTheFreeRoomFitsAndOneMoreDoesnt()
    {
        EmptyCard();

        // 7,998 KB free: a save of 2 KB of entries and 7,996 of file needs one more for the root's new entry.
        var refused = await Assert.ThrowsAsync<CardNoRoomException>(
            () => Card().ApplyAsync([new WriteSave(Save("BASLUS-20228SH2", "Silent Hill 2", ("data.bin", 7996 * 1024))) { Title = "SILENT HILL 2" }], null, None));
        Assert.Equal(("SILENT HILL 2", 7999, 7998), (refused.Save, refused.NeededKb, refused.FreeKb));
        Assert.Empty(Directory.GetDirectories(CardFolder));

        await Card().ApplyAsync([new WriteSave(Save("BASLUS-20228SH2", "Silent Hill 2", ("data.bin", 7995 * 1024)))], null, None);
        Assert.Equal(0, (await Card().ReadAsync(None)).FreeKb);
    }

    [Fact]
    public async Task ADeleteRemovesTheSaveWhole()
    {
        CopyFixture();
        var card = Card();

        await card.ApplyAsync([new DeleteSave(Bwnetcnf)], null, None);

        var read = await card.ReadAsync(None);
        Assert.Equal([DataSystem], read.Saves.Select(row => row.Folder));
        Assert.Equal(7998 - 8 - 1, read.FreeKb);
        Assert.False(Directory.Exists(Path.Combine(CardFolder, Bwnetcnf)));
        Assert.Empty(LoadoutFolders());

        await card.ApplyAsync([new DeleteSave(DataSystem)], null, None);
        Assert.Equal(7998, (await card.ReadAsync(None)).FreeKb);
    }

    [Fact]
    public async Task AChangeThatDoesntMatchTheCardMeansItChanged()
    {
        CopyFixture();
        var before = Tree();
        var card = Card();
        var there = (await ReadSavesAsync(card, Bwnetcnf))[0].Save!;

        await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new DeleteSave("BASLUS-99999GONE")], null, None));
        await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new WriteSave(there)], null, None));
        await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new DeleteSave(Bwnetcnf), new DeleteSave(Bwnetcnf)], null, None));

        Assert.Equal(before, Tree());
        var missing = Assert.Single(await ReadSavesAsync(card, "BASLUS-99999GONE"));
        Assert.Null(missing.Save);
        Assert.False(string.IsNullOrEmpty(missing.Problem));
    }

    [Fact]
    public async Task FilesPcsx2HoldsOpenForWritingAreRead()
    {
        // G1: while it runs, PCSX2 keeps a folder card's files open for reading and writing, sharing both.
        CopyFixture();
        var expected = (await Card().ReadAsync(None)).Saves.Select(row => (row.Folder, row.ContentHash, row.Problem, row.Sys?.Title)).ToList();
        var held = Directory.EnumerateFiles(CardFolder, "*", SearchOption.AllDirectories)
            .Select(file => new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            .ToList();
        try
        {
            var card = Card(() => true, inSlot: true);

            var read = await card.ReadAsync(None);

            Assert.Equal(expected, read.Saves.Select(row => (row.Folder, row.ContentHash, row.Problem, row.Sys?.Title)));
            Assert.All(expected, save => Assert.NotNull(save.ContentHash));
            Assert.NotNull(Assert.Single(await ReadSavesAsync(card, Bwnetcnf)).Save);
        }
        finally
        {
            held.ForEach(stream => stream.Dispose());
        }
    }

    [Fact]
    public async Task ASlotFolderCardPcsx2WritesWhileItIsReadCantBeReadRightNow()
    {
        // H1: while PCSX2 runs, a folder card in its slot stands only when its files (their list, sizes, times and bytes) are
        // the same before and after the read; a card not in a slot is read once, as PCSX2 doesn't hold it.
        CopyFixture();
        var data = Path.Combine(CardFolder, Bwnetcnf, "data.bin");
        var between = 0;
        void Save()
        {
            between++;
            var bytes = File.ReadAllBytes(data);
            bytes[0] ^= 0x5A;
            File.WriteAllBytes(data, bytes);
        }

        var card = Card(() => true, inSlot: true, betweenReads: Save);

        var read = await card.ReadAsync(None);

        Assert.Equal((CardState.CantRead, true, CardTexts.Pcsx2WritingIt, CardTexts.Pcsx2Running), (read.State, read.ForNow, read.Problem, read.ReadOnlyReason));
        Assert.True(read.Pcsx2Holds);
        Assert.Equal(new SaveRead(DataSystem, null, CardTexts.Pcsx2WritingIt), Assert.Single(await ReadSavesAsync(card, DataSystem)));
        Assert.Equal(CardTexts.Pcsx2WritingIt, (await Assert.ThrowsAsync<IOException>(() => card.ReadWholeAsPs2Async(null, None))).Message);
        Assert.Equal(3, between);

        // Not in a slot, or with PCSX2 closed: read once.
        var notInSlot = await Card(() => true, betweenReads: Save).ReadAsync(None);
        Assert.Equal((CardState.Ready, false, false), (notInSlot.State, notInSlot.ForNow, notInSlot.Pcsx2Holds));
        Assert.Equal(CardState.Ready, (await Card(inSlot: true, betweenReads: Save).ReadAsync(None)).State);
        Assert.Equal(3, between);
    }

    [Theory]
    [InlineData("a save's file")]
    [InlineData("its superblock")]
    public async Task ASlotFolderCardPcsx2HoldsWhileItRunsSaysSoOnceWithNoRowsOfErrors(string held)
    {
        // Tester H's H1: PCSX2 2.8.2 holds a folder card in its slot with no sharing while it runs, so its files can't be read
        // even shared for writing: the card says once that PCSX2 is using it, read-only for M12's reason, with no saves listed,
        // and neither its saves nor the whole card are read for a copy or a backup.
        CopyFixture();
        var path = held == "its superblock" ? Path.Combine(CardFolder, Superblock) : Path.Combine(CardFolder, Bwnetcnf, "data.bin");
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var card = Card(() => true, inSlot: true);

            var read = await card.ReadAsync(None);

            Assert.Equal((CardState.CantRead, true, false), (read.State, read.InUse, read.ForNow));
            Assert.Equal((CardTexts.Pcsx2UsingCard, CardTexts.Pcsx2Running, true), (read.Problem, read.ReadOnlyReason, read.Pcsx2Holds));
            Assert.Empty(read.Saves);
            Assert.Equal(new SaveRead(DataSystem, null, CardTexts.Pcsx2UsingCard), Assert.Single(await ReadSavesAsync(card, DataSystem)));
            Assert.Equal(CardTexts.Pcsx2UsingCard, (await Assert.ThrowsAsync<IOException>(() => card.ReadWholeAsPs2Async(null, None))).Message);

            // A folder card not in a slot reads as before: only the save whose file is held is unread.
            var notInSlot = await Card(() => true).ReadAsync(None);
            Assert.False(notInSlot.InUse);
            if (held == "a save's file")
            {
                Assert.Equal((CardState.Ready, InUse), (notInSlot.State, notInSlot.Saves[0].Problem));
            }

            // PCSX2 closed: the file another program holds leaves its save unread, as before.
            Assert.False((await Card(inSlot: true).ReadAsync(None)).InUse);
        }

        // Once PCSX2 lets the files go, the card in its slot reads while PCSX2 runs, only read.
        var free = await Card(() => true, inSlot: true).ReadAsync(None);
        Assert.Equal((CardState.Ready, false, 2, CardTexts.Pcsx2Running), (free.State, free.InUse, free.Saves.Count, free.ReadOnlyReason));
        Assert.True(free.Pcsx2Holds);
    }

    [Fact]
    public async Task AFileAnotherProgramHoldsLeavesItsSaveUnreadNotTheCard()
    {
        CopyFixture();
        using var held = new FileStream(Path.Combine(CardFolder, Bwnetcnf, "data.bin"), FileMode.Open, FileAccess.Read, FileShare.None);
        var card = Card();

        var read = await card.ReadAsync(None);

        Assert.Equal(CardState.Ready, read.State);
        Assert.Equal((InUse, (string?)null, 12), (read.Saves[0].Problem, read.Saves[0].ContentHash, read.Saves[0].Kb));
        Assert.Equal("LOADOUT TEST FOLDER SAVE 1", read.Saves[0].Sys!.Title);
        Assert.Null(read.Saves[1].Problem);
        Assert.Equal(new SaveRead(Bwnetcnf, null, InUse), (await ReadSavesAsync(card, Bwnetcnf))[0]);
        var whole = await card.ReadWholeAsPs2Async(null, None);
        Assert.Equal((2, ("LOADOUT TEST FOLDER SAVE 1", InUse)), (whole.Saves, Assert.Single(whole.Unread)));
        Assert.Equal([DataSystem], McImage.Open(whole.Image).List(string.Empty).Select(entry => entry.Name));
    }

    [Fact]
    public async Task TheJobRunnersFormatBacksTheCardUpWholeFirst()
    {
        CopyFixture();
        var (runner, backups) = Runner();
        var card = Card();
        var saves = await ReadSavesAsync(card, Bwnetcnf, DataSystem);
        var target = CardActions.Target(card, await card.ReadAsync(None), [], "Folder card · slot 2");

        var news = await runner.RunAsync(
            new FormatChoice(target, new FormatVerdict(null, [])),
            question => throw new InvalidOperationException("No question was expected: " + question.Title),
            new InlineProgress<CardNews>(_ => { }),
            None);

        Assert.Equal(new CardNews(CardNewsKind.Ok, "PCSX2's Mcd002 is formatted", "It's empty now. Its backup is under ON THIS PC."), news with { Link = null });
        var kept = Assert.Single(backups.WholeCards());
        Assert.Equal(new CardNewsLink(CardNewsLinkKind.OpenBackup, "Open the backup") { File = kept.File }, news.Link);
        Assert.Equal((WholeCardReason.BeforeFormat, 2, ".ps2"), (kept.Reason, kept.Saves, Path.GetExtension(kept.File)));
        var image = McImage.Open(File.ReadAllBytes(kept.File));
        Assert.Equal(saves.Select(read => read.Save!.ContentHash), saves.Select(read => image.ReadSave(read.Folder).ContentHash));
        Assert.Empty((await card.ReadAsync(None)).Saves);
    }

    [Fact]
    public async Task CopyToTheCardLeavesOutASaveItCantHold()
    {
        EmptyCard();

        // "い" in Shift-JIS, which isn't UTF-8.
        var shiftJis = Save("BISLPS-12345" + Latin1(0x82, 0xA2), "Loadout test 32", ("icon.sys", 964), ("data.bin", 100));
        var file = Path.Combine(_root, "Mcd001.ps2");
        File.WriteAllBytes(file, McChange.Apply(Saves, [new WriteSave(shiftJis)]).Image);
        var from = new ImageFileCard(file, new CardSource(CardSourceKind.Pcsx2, file, "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001"), CardKind.Pcsx2File, () => false, readOnly: false);
        var fromRead = await from.ReadAsync(None);
        var card = Card();
        var (runner, _) = Runner();

        var news = await runner.RunAsync(
            new CopyChoice(new CopyFrom(CardActions.Target(from, fromRead, [], "Slot 1"), null), CardActions.Target(card, await card.ReadAsync(None), [], "Folder card · slot 2"), [fromRead.Saves[0], fromRead.Saves[3]], DeleteAfter: false),
            question => throw new InvalidOperationException("No question was expected: " + question.Title),
            new InlineProgress<CardNews>(_ => { }),
            None);

        Assert.Equal(CardNewsKind.Warn, news.Kind);
        Assert.EndsWith(" was left out: PCSX2's folder card can't hold a save named " + shiftJis.Folder + ".", news.Detail, StringComparison.Ordinal);
        Assert.Equal([Save1], (await card.ReadAsync(None)).Saves.Select(row => row.Folder));
        Assert.Equal(TheSaves[0].ContentHash, (await ReadSavesAsync(card, Save1))[0].Save!.ContentHash);
    }

    [Fact]
    public async Task ACardHoldingMoreThanOneGameSeesTakesAnotherGamesSave()
    {
        // F1: PCSX2 loads, for each game, only its own folders and the PS2's (DATA-SYSTEM, BWNETCNF), up to 8 MB.
        EmptyCard();
        var card = Card();
        await card.ApplyAsync([new WriteSave(Save("BASLUS-20001AAA", "Loadout test 41", ("data.bin", 6000 * 1024)))], null, None);
        await card.ApplyAsync([new WriteSave(Save("BASLUS-20002BBB", "Loadout test 42", ("data.bin", 6000 * 1024)))], null, None);
        await card.ApplyAsync([new WriteSave(Save("BASLUS-20003CCC", "Loadout test 43", ("data.bin", 100 * 1024)))], null, None);

        // 6,002 + 6,002 + 102 KB and 2 more for the root's entries: no single free figure, and never "Full".
        var read = await card.ReadAsync(None);
        Assert.Equal((3, (int?)null, (int?)7998), (read.Saves.Count, read.FreeKb, read.TotalKb));
        var item = Assert.Single(CardList.Build(new CardListInput { BackedUpSaves = 0, Pcsx2 = [new Pcsx2Shown(Mcd002, read, false)] })[1].Items);
        Assert.Equal(("Folder · slot 2 · 12,108 KB used", false), (item.Detail, item.IsWarn));
        var pane = CardPane.Of(new CardPaneInput { Kind = CardItemKind.Pcsx2, Name = "Mcd002", Card = card, Read = read, SlotText = Mcd002.SlotText });
        Assert.Equal("PCSX2's folder card in slot 2 · 3 saves · 12,108 KB used · up to 8 MB for each game", pane.Line);
        Assert.False(pane.LineIsWarn);

        // Add from a file… takes a fourth game's save.
        var target = CardActions.Target(card, read, [], Mcd002.SlotText);
        var plan = await CardActions.PlanAddAsync(target, [("other.psu", new SaveFileRead(Save("BASLUS-20004DDD", "Loadout test 44", ("data.bin", 18 * 1024)), null))], _ => null, null, None);
        Assert.NotNull(plan.Choice(0, false));
    }

    [Fact]
    public async Task AGamesOwnFoldersAtTheLimitRefuseItsNextSaveWithTheGamesFigures()
    {
        // F1: the game's own save of 7,990 KB, another game's of 6,002 KB. The game's next save of 20 KB needs 20 KB of the 7
        // its own folders leave; another game's fits.
        EmptyCard();
        var card = Card();
        await card.ApplyAsync([new WriteSave(Save("BASLUS-21005KH2S00", "Loadout test 45", ("data.bin", 7988 * 1024)))], null, None);
        await card.ApplyAsync([new WriteSave(Save("BASLUS-20001AAA", "Loadout test 46", ("data.bin", 6000 * 1024)))], null, None);
        var next = Save("BASLUS-21005KH2S01", "Loadout test 47", ("data.bin", 18 * 1024));
        const string Room = "20 KB, and PCSX2's Mcd002 has 7 KB free for its game (PCSX2 gives each game 8 MB).";

        var refused = await Assert.ThrowsAsync<CardNoRoomException>(() => card.ApplyAsync([new WriteSave(next)], null, None));
        Assert.Equal(("BASLUS-21005KH2S01", 20, 7), (refused.Save, refused.NeededKb, refused.FreeKb));

        var read = await card.ReadAsync(None);
        var target = CardActions.Target(card, read, [], Mcd002.SlotText);
        var add = await CardActions.PlanAddAsync(target, [("next.psu", new SaveFileRead(next, null))], _ => null, null, None);
        Assert.Null(add.Choice(0, false));
        Assert.Equal(("There isn't room on PCSX2's Mcd002", "This save needs " + Room + " Delete saves you don't need, or add it to another card."), (add.Question.Title, add.Question.Body));
        var other = await CardActions.PlanAddAsync(target, [("other.psu", new SaveFileRead(Save("BASLUS-20003CCC", "Loadout test 48", ("data.bin", 18 * 1024)), null))], _ => null, null, None);
        Assert.NotNull(other.Choice(0, false));

        // Copy to… from a card file.
        var file = Path.Combine(_root, "Mcd001.ps2");
        File.WriteAllBytes(file, McChange.BuildPs2(new CardContents([next], []), Now));
        var from = new ImageFileCard(file, new CardSource(CardSourceKind.Pcsx2, file, "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001"), CardKind.Pcsx2File, () => false, readOnly: false);
        var fromRead = await from.ReadAsync(None);
        var copy = await CardActions.PlanCopyAsync(new CopyFrom(CardActions.Target(from, fromRead, [], "Slot 1"), null), fromRead.Saves, [target], null, [], _ => null, null, None);
        var view = copy.Question.Show!(0, false);
        Assert.Equal(("It needs " + Room + " Delete saves you don't need there, or choose another card.", false), (view.Note, view.CanConfirm));

        // Restore… of its backup.
        var (_, backups) = Runner();
        backups.BackUp(next, card.Source, null);
        var restore = CardActions.PlanRestore(backups, target, next.Folder, card.Source, _ => null);
        Assert.EndsWith(" needs 20 KB, and 7 KB is free for its game (PCSX2 gives each game 8 MB). Delete saves you don't need there, then try again.", restore.Refusal, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SavesOfSeveralGamesFitWhenEachGameHasRoomThoughOneSeesTheWholeCard()
    {
        // G1: a card of Kingdom Hearts II's saves alone (5,000 KB) takes one more of its saves (500 KB) and another game's
        // (3,000 KB): 8,500 KB in all, but Kingdom Hearts II sees 5,500 KB and the other game 3,000 KB.
        EmptyCard();
        var card = Card();
        await card.ApplyAsync([new WriteSave(Save("BASLUS-21005KH2S00", "Loadout test 55", ("data.bin", 4998 * 1024)))], null, None);
        var kh2 = Save("BASLUS-21005KH2S01", "Loadout test 56", ("data.bin", 498 * 1024));
        var other = Save("BASLUS-20001AAA", "Loadout test 57", ("data.bin", 2998 * 1024));
        var target = CardActions.Target(card, await card.ReadAsync(None), [], Mcd002.SlotText);

        var file = Path.Combine(_root, "Mcd001.ps2");
        File.WriteAllBytes(file, McChange.BuildPs2(new CardContents([kh2, other], []), Now));
        var from = new ImageFileCard(file, new CardSource(CardSourceKind.Pcsx2, file, "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001"), CardKind.Pcsx2File, () => false, readOnly: false);
        var fromRead = await from.ReadAsync(None);
        var copy = await CardActions.PlanCopyAsync(new CopyFrom(CardActions.Target(from, fromRead, [], "Slot 1"), null), fromRead.Saves, [target], null, [], _ => null, null, None);
        var view = copy.Question.Show!(0, false);
        Assert.True(view.CanConfirm, view.Note);
        // They fit, so the room isn't said (UX-023).
        Assert.DoesNotContain("KB", view.Note, StringComparison.Ordinal);
        var add = await CardActions.PlanAddAsync(target, [("kh2.psu", new SaveFileRead(kh2, null)), ("other.psu", new SaveFileRead(other, null))], _ => null, null, None);
        Assert.NotNull(add.Choice(0, false));

        await card.ApplyAsync([new WriteSave(kh2), new WriteSave(other)], null, None);
        Assert.Equal(3, (await card.ReadAsync(None)).Saves.Count);
    }

    [Fact]
    public void TheRoomOfNoSaveOnACardPastWhatAGameSeesIsTheCards()
    {
        // G2: Copy to… asks for it when every save chosen is there already or left out.
        var room = Pcsx2FolderCard.RoomFor([("BASLUS-20001AAA", 6002), ("BASLUS-20002BBB", 6002)], 7998, [], []);

        Assert.NotNull(room);
        Assert.Equal((0, 0, false, true), (room.NeededKb, room.FreeKb, room.PerGame, room.Fits));
    }

    [Fact]
    public async Task ASaveWithoutADiscIdIsItsOwnGameOnACardPastWhatAGameSees()
    {
        // G3: OPL's folder holds no disc ID, so PCSX2 loads it only for a game whose folders' names hold "OPL"; a name every
        // folder holds ("BASLUS") counts them all, which is the safe side.
        EmptyCard();
        var card = Card();
        await card.ApplyAsync([new WriteSave(Save("BASLUS-20001AAA", "Loadout test 58", ("data.bin", 6000 * 1024)))], null, None);
        await card.ApplyAsync([new WriteSave(Save("BASLUS-20002BBB", "Loadout test 59", ("data.bin", 6000 * 1024)))], null, None);

        await card.ApplyAsync([new WriteSave(Save("OPL", "Loadout test 60", ("conf_opl.cfg", 100 * 1024)))], null, None);
        var refused = await Assert.ThrowsAsync<CardNoRoomException>(() => card.ApplyAsync([new WriteSave(Save("BASLUS", "Loadout test 61", ("data.bin", 18 * 1024)))], null, None));

        Assert.Equal((21, 0), (refused.NeededKb, refused.FreeKb));
        Assert.Equal(["BASLUS-20001AAA", "BASLUS-20002BBB", "OPL"], (await card.ReadAsync(None)).Saves.Select(row => row.Folder));
    }

    [Fact]
    public async Task AJobThatMeetsAGamesFullRoomSaysItsGamesFigures()
    {
        // G4: the card refuses a save for its game as the job runs, as its plan would have.
        EmptyCard();
        var card = Card();
        await card.ApplyAsync([new WriteSave(Save("BASLUS-21005KH2S00", "Loadout test 62", ("data.bin", 7988 * 1024)))], null, None);
        await card.ApplyAsync([new WriteSave(Save("BASLUS-20001AAA", "Loadout test 63", ("data.bin", 6000 * 1024)))], null, None);
        var (runner, _) = Runner();
        var target = CardActions.Target(card, await card.ReadAsync(None), [], Mcd002.SlotText);

        var news = await runner.RunAsync(
            new AddChoice(target, [Save("BASLUS-21005KH2S01", "Loadout test 64", ("data.bin", 18 * 1024))]),
            question => throw new InvalidOperationException("No question was expected: " + question.Title),
            new InlineProgress<CardNews>(_ => { }),
            None);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "There isn't room on PCSX2's Mcd002",
                "BASLUS-21005KH2S01 needs 20 KB, and 7 KB is free for its game (PCSX2 gives each game 8 MB). It wasn't added."),
            news);
    }

    [Fact]
    public async Task ThePs2sOwnFoldersCountForEveryGame()
    {
        // F1: a folder whose name holds BWNETCNF or DATA-SYSTEM is loaded for every game, so it counts in each game's room, and a
        // new one is checked against every game. The game's 6,982 KB and the network settings' 1,002 KB leave it 13 KB.
        EmptyCard();
        var card = Card();
        await card.ApplyAsync([new WriteSave(Save("BASLUS-21005KH2S00", "Loadout test 50", ("data.bin", 6980 * 1024)))], null, None);
        await card.ApplyAsync([new WriteSave(Save(Bwnetcnf, "Loadout test 51", ("data.bin", 1000 * 1024)))], null, None);
        await card.ApplyAsync([new WriteSave(Save("BASLUS-20001AAA", "Loadout test 52", ("data.bin", 6000 * 1024)))], null, None);

        var game = await Assert.ThrowsAsync<CardNoRoomException>(
            () => card.ApplyAsync([new WriteSave(Save("BASLUS-21005KH2S01", "Loadout test 53", ("data.bin", 18 * 1024)))], null, None));
        var everyGame = await Assert.ThrowsAsync<CardNoRoomException>(
            () => card.ApplyAsync([new WriteSave(Save("BASLUS-99913BWNETCNF", "Loadout test 54", ("data.bin", 18 * 1024)))], null, None));

        Assert.Equal((21, 13), (game.NeededKb, game.FreeKb));
        Assert.Equal((21, 13), (everyGame.NeededKb, everyGame.FreeKb));
        Assert.Equal(3, (await card.ReadAsync(None)).Saves.Count);
    }

    [Fact]
    public async Task AnIndexNestedPastAMapOfMapsDoesntReadAndCrashesNothing()
    {
        // F2: 100,000 maps one in another would take the reader as deep.
        EmptyCard();
        var folder = Path.Combine(CardFolder, "BASLUS-99960INDEX");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "a.bin"), Pattern(10, 1));
        File.WriteAllBytes(Path.Combine(folder, "b.bin"), Pattern(10, 2));
        File.WriteAllText(Path.Combine(folder, Index), string.Concat(Enumerable.Repeat("{a: ", 100_000)));

        var save = (await ReadSavesAsync(Card(), "BASLUS-99960INDEX"))[0].Save!;

        // As an index that doesn't read: last found first.
        Assert.Equal(["b.bin", "a.bin"], save.Files.Select(file => file.Name));
    }

    [Fact]
    public async Task FoldersPastSixtyFourLevelsAreRefusedWithAReason()
    {
        // F2: a card's folders are read 64 levels deep from its root, as a card file's are, so a save holds folders 62 deep.
        EmptyCard();
        var deep = Path.Combine(CardFolder, "BASLUS-99961DEEP");
        Directory.CreateDirectory(Path.Combine([deep, .. Enumerable.Repeat("d", 65)]));
        File.WriteAllBytes(Path.Combine(deep, "data.bin"), Pattern(10, 1));
        var fine = Path.Combine(CardFolder, "BASLUS-99962FINE");
        Directory.CreateDirectory(Path.Combine([fine, .. Enumerable.Repeat("d", 62)]));
        var card = Card();

        var read = await card.ReadAsync(None);

        Assert.Equal(("its folders go deeper than Loadout reads", "it holds a folder Loadout doesn't copy"), (read.Saves[0].Problem, read.Saves[1].Problem));
        Assert.Equal(("BASLUS-99961DEEP", (string?)null), (read.Saves[0].Folder, read.Saves[0].ContentHash));
        Assert.Equal(new SaveRead("BASLUS-99961DEEP", null, "its folders go deeper than Loadout reads"), (await ReadSavesAsync(card, "BASLUS-99961DEEP"))[0]);
        Assert.Equal("BASLUS-99961DEEP", Assert.Single((await card.ReadWholeAsPs2Async(null, None)).Unread).Title);
    }

    [Fact]
    public async Task AWholeCardBackupPutsBackWhatACutReplaceMovedAsideFirst()
    {
        // F4: so a format never deletes a save its backup doesn't hold.
        CopyFixture();
        Directory.Move(Path.Combine(CardFolder, Bwnetcnf), Path.Combine(CardFolder, "_pcsx2_loadout_old_" + Bwnetcnf));

        var whole = await Card().ReadWholeAsPs2Async(null, None);

        Assert.Equal(2, whole.Saves);
        Assert.Equal([Bwnetcnf, DataSystem], McImage.Open(whole.Image).List(string.Empty).Select(entry => entry.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AFormatCutBeforeItsSuperblockLeavesItsSavesToBePutBack()
    {
        // F5: the format stops, as if Loadout ended, once its saves are moved aside and before its superblock takes its place.
        CopyFixture();
        var before = Tree();
        var card = Card(() => LoadoutFolders().Length > 0 ? throw new InvalidOperationException("Loadout ended here.") : false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => card.FormatAsync(null, None));

        Assert.True(Directory.GetDirectories(CardFolder).Length > 0);
        await Card().ReadAsync(None);
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task AChangeInsideASaveSinceTheCardWasReadMeansItChanged()
    {
        // F6: another program changes a save in place while Loadout writes its new save beside the card.
        CopyFixture();
        var changed = false;
        var card = Card(() =>
        {
            if (!changed && LoadoutFolders().Length > 0)
            {
                File.AppendAllText(Path.Combine(CardFolder, DataSystem, "list.ico"), "x");
                changed = true;
            }

            return false;
        });

        var refused = await Assert.ThrowsAsync<CardChangedException>(() => card.ApplyAsync([new WriteSave(SaveBackupsTests.Kh2Save())], null, None));

        Assert.True(changed);
        Assert.Equal("The card's folder changed while Loadout wrote to it.", refused.Message);
        Assert.False(Directory.Exists(Path.Combine(CardFolder, SaveBackupsTests.Kh2)));
        Assert.Empty(LoadoutFolders());
    }

    [Fact]
    public async Task AFormatWhoseSaveCantBeMovedAwayPutsTheOthersBack()
    {
        // F7: another program holds a file of the second save.
        CopyFixture();
        var before = Tree();
        IOException refused;
        using (new FileStream(Path.Combine(CardFolder, DataSystem, "SAVE0.DAT"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            refused = await Assert.ThrowsAsync<IOException>(() => Card().FormatAsync(null, None));
        }

        Assert.Equal(CantChange, refused.Message);
        await Card().ReadAsync(None);
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task ADeleteOrReplaceWhoseSaveCantBeMovedChangesNothing()
    {
        // F7: another program holds a file of the save.
        CopyFixture();
        var before = Tree();
        var old = (await ReadSavesAsync(Card(), Bwnetcnf))[0].Save!;
        var changed = old with { Files = [old.Files[0], old.Files[1] with { Data = Pattern(5000, 9) }, old.Files[2]] };
        IOException deleted;
        IOException replaced;
        using (new FileStream(Path.Combine(CardFolder, Bwnetcnf, "data.bin"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            deleted = await Assert.ThrowsAsync<IOException>(() => Card().ApplyAsync([new DeleteSave(Bwnetcnf)], null, None));
            replaced = await Assert.ThrowsAsync<IOException>(() => Card().ApplyAsync([new DeleteSave(Bwnetcnf) { BackupFile = "backup.psu" }, new WriteSave(changed)], null, None));
        }

        Assert.Equal((CantChange, CantChange), (deleted.Message, replaced.Message));
        await Card().ReadAsync(None);
        Assert.Equal(before, Tree());
    }

    [Fact]
    public async Task FormatOfACardNotFormattedWhoseFolderHoldsSavesSaysItBacksThemUpFirst()
    {
        // F9: PCSX2 shows nothing on it, but the format backs up what its folder holds.
        Directory.CreateDirectory(Path.Combine(CardFolder, "BASLUS-99970HIDDEN"));
        File.WriteAllBytes(Path.Combine(CardFolder, Superblock), []);
        File.WriteAllBytes(Path.Combine(CardFolder, "BASLUS-99970HIDDEN", "data.bin"), Pattern(100, 1));
        var card = Card();
        var target = CardActions.Target(card, await card.ReadAsync(None), [], Mcd002.SlotText);

        var question = CardActions.PlanFormat(target, new FormatVerdict(null, []), _ => null).Question!;

        Assert.Equal(
            (
                "PCSX2 shows nothing on it, but its folder holds 4 KB. Loadout backs that up to this PC first, then makes it an empty PS2 memory card.",
                "_Back up and format"),
            (question.Body, question.Confirm));

        // An empty one is as before.
        Directory.Delete(Path.Combine(CardFolder, "BASLUS-99970HIDDEN"), recursive: true);
        question = CardActions.PlanFormat(CardActions.Target(card, await card.ReadAsync(None), [], Mcd002.SlotText), new FormatVerdict(null, []), _ => null).Question!;
        Assert.Equal(("PCSX2's Mcd002 isn't formatted, so there's nothing on it to read or back up. Formatting makes it an empty PS2 memory card.", "_Format"), (question.Body, question.Confirm));
    }

    private static Pcsx2Card Mcd002 => new(@"C:\PCSX2\memcards\Mcd002.ps2", true, "Mcd002", "Folder card · slot 2");

    private static DateTime Japan(long seconds) => DateTimeOffset.FromUnixTimeSeconds(seconds - 32_400).UtcDateTime;

    private static long Seconds(DateTime utc) => new DateTimeOffset(utc).ToUnixTimeSeconds() + 32_400;

    private static byte[] Pattern(int size, int file) => [.. Enumerable.Range(0, size).Select(k => (byte)((k * 7) + file))];

    private static string Latin1(params byte[] bytes) => Encoding.Latin1.GetString(bytes);

    private static ushort Mode(byte[] entry) => BinaryPrimitives.ReadUInt16LittleEndian(entry);

    private static uint Length(byte[] entry) => BinaryPrimitives.ReadUInt32LittleEndian(entry.AsSpan(4));

    private static (string Name, ushort Mode, uint Length) Entry(string file)
    {
        var entry = File.ReadAllBytes(file);
        Assert.Equal(512, entry.Length);
        return (McLayout.ReadName(entry), Mode(entry), Length(entry));
    }

    private static string[] Names(IEnumerable<string> paths) =>
        [.. paths.Select(path => Path.GetFileName(path)).Where(name => !name.StartsWith("_pcsx2_", StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    private static void AssertSame(SaveContent written, SaveContent read)
    {
        Assert.Equal((written.Folder, written.Mode, written.Created, written.Modified), (read.Folder, read.Mode, read.Created, read.Modified));
        Assert.Equal(written.Files.Select(file => (file.Name, file.Mode, file.Created, file.Modified)), read.Files.Select(file => (file.Name, file.Mode, file.Created, file.Modified)));
        Assert.Equal(written.Files.Select(file => file.Data), read.Files.Select(file => file.Data));
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (var folder in Directory.GetDirectories(from))
        {
            CopyDirectory(folder, Path.Combine(to, Path.GetFileName(folder)));
        }
    }

    // The index of a.bin, b.bin and c.bin, ordered c, a, b, in each shape PCSX2's builds have written.
    private static string IndexText(string shape)
    {
        const string Root = "timeCreated: 1797000000,timeModified: 1797000300";
        const string A = "order: 2,timeCreated: 1797000010,timeModified: 1797000020";
        const string B = "order: 3,timeCreated: 1797000030,timeModified: 1797000040";
        const string C = "order: 1,timeCreated: 1797000050,timeModified: 1797000060";
        static string Block(string root, string fields, string newLine) => root + ":" + newLine + "  " + fields.Replace(",", newLine + "  ", StringComparison.Ordinal) + newLine;
        return shape switch
        {
            "flow" => "{$ROOT: {" + Root + "},a.bin: {" + A + "},b.bin: {" + B + "},c.bin: {" + C + "}}",
            "block" => Block("$ROOT", Root, "\n") + Block("a.bin", A, "\n") + Block("b.bin", B, "\n") + Block("c.bin", C, "\n"),
            "block CRLF, quoted" => Block("'$ROOT'", Root, "\r\n") + Block("'a.bin'", A, "\r\n") + Block("\"b.bin\"", B, "\r\n") + Block("c.bin", C, "\r\n"),
            "old root" => Block("%ROOT", Root, "\n") + Block("a.bin", A, "\n") + Block("b.bin", B, "\n") + Block("c.bin", C, "\n"),
            "NUL-padded" => "{$ROOT: {" + Root + "},a.bin" + new string('\0', 27) + ": {" + A + "},\"b.bin" + string.Concat(Enumerable.Repeat("\\0", 27)) + "\": {" + B + "},c.bin: {" + C + "}}",
            _ => throw new ArgumentException("No such shape.", nameof(shape)),
        };
    }

    private static async Task<List<SaveRead>> ReadSavesAsync(Pcsx2FolderCard card, params string[] folders)
    {
        var reads = new List<SaveRead>();
        await card.ReadSavesAsync(
            folders,
            read =>
            {
                reads.Add(read);
                return Task.CompletedTask;
            },
            None);
        return reads;
    }

    // Final review A's I1 on a folder card: Delete… of one save backed up and one for good; while the "for good" question is
    // open the game saves the first anew. The yes changes nothing.
    [Fact]
    public async Task AFolderCardChangedWhileAJobsQuestionIsOpenIsLeftAsItWas()
    {
        CopyFixture();
        var (runner, _) = Runner();
        var card = Card();
        var read = await card.ReadAsync(None);
        var target = CardActions.Target(card, read, [], "Folder card · slot 2");
        SortedDictionary<string, string>? changed = null;

        var news = await runner.RunAsync(
            new DeleteChoice(target, [read.Saves.Single(row => row.Folder == Bwnetcnf)], [read.Saves.Single(row => row.Folder == DataSystem)])
            {
                ForGoodQuestion = new CardQuestion("Delete for good?", "body", CardQuestionKind.Warn, true, true, "_Delete for good", "_Cancel"),
            },
            _ =>
            {
                changed = GameSavesAnew(Bwnetcnf);
                return Task.FromResult<int?>(0);
            },
            new InlineProgress<CardNews>(_ => { }),
            None);

        Assert.Equal("PCSX2's Mcd002 changed since Loadout read it", news.Headline);
        Assert.Equal(changed, Tree());
    }

    // The same between Format…'s whole-card backup and the format.
    [Fact]
    public async Task AFolderCardChangedBetweenItsBackupAndItsFormatIsntFormatted()
    {
        CopyFixture();
        var (_, backups) = Runner();
        var store = new SaveBackupStore(Path.Combine(_root, "data", "loadout.sqlite"));
        SortedDictionary<string, string>? changed = null;
        var runner = new CardJobRunner(backups, new CardJobs(store, Path.Combine(_root, "data")), new OperationLog(), new StillClock(Now))
        {
            // Asked just before the format, after the backup: the game saves meanwhile.
            Pcsx2Running = () =>
            {
                changed ??= GameSavesAnew(Bwnetcnf);
                return false;
            },
        };
        var card = Card();
        var target = CardActions.Target(card, await card.ReadAsync(None), [], "Folder card · slot 2");

        var news = await runner.RunAsync(
            new FormatChoice(target, new FormatVerdict(null, [])),
            question => throw new InvalidOperationException("No question was expected: " + question.Title),
            new InlineProgress<CardNews>(_ => { }),
            None);

        Assert.Equal("PCSX2's Mcd002 changed since Loadout read it", news.Headline);
        Assert.Equal(changed, Tree());
        Assert.Equal(2, (await card.ReadAsync(None)).Saves.Count);
    }

    // The game saves a save anew in the card's folder, as PCSX2 would, each file's bytes other at its size; gives the tree then.
    private SortedDictionary<string, string> GameSavesAnew(string folder)
    {
        foreach (var file in Directory.GetFiles(Path.Combine(CardFolder, folder)))
        {
            File.WriteAllBytes(file, [.. File.ReadAllBytes(file).Select(b => (byte)(b ^ 0x5A))]);
        }

        return Tree();
    }

    private void CopyFixture() => CopyDirectory(Fixture, CardFolder);

    // A folder card PCSX2's format would leave: its superblock, nothing else.
    private void EmptyCard()
    {
        Directory.CreateDirectory(CardFolder);
        File.WriteAllBytes(Path.Combine(CardFolder, Superblock), VmcImage.Create(8, Now)[..8192]);
    }

    private string[] LoadoutFolders() => Directory.GetDirectories(CardFolder, "_pcsx2_loadout_*");

    // Every folder and file of the card, with each file's SHA-256.
    private SortedDictionary<string, string> Tree()
    {
        var tree = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var folder in Directory.EnumerateDirectories(CardFolder, "*", SearchOption.AllDirectories))
        {
            tree[Path.GetRelativePath(CardFolder, folder) + "\\"] = string.Empty;
        }

        foreach (var file in Directory.EnumerateFiles(CardFolder, "*", SearchOption.AllDirectories))
        {
            tree[Path.GetRelativePath(CardFolder, file)] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        }

        return tree;
    }

    private Pcsx2FolderCard Card(Func<bool>? pcsx2Running = null, bool inSlot = false, Action? betweenReads = null, Func<bool>? inSlotNow = null) =>
        new(CardFolder, new CardSource(CardSourceKind.Pcsx2, CardFolder, "Mcd002", "PCSX2 Mcd002", "PCSX2's Mcd002"), pcsx2Running ?? (() => false))
        {
            Clock = new StillClock(Now),
            InSlot = inSlot,
            InSlotNow = inSlotNow,
            BetweenReads = betweenReads,
        };

    private (CardJobRunner Runner, SaveBackups Backups) Runner()
    {
        var store = new SaveBackupStore(Path.Combine(_root, "data", "loadout.sqlite"));
        var jobs = new CardJobs(store, Path.Combine(_root, "data"));
        var clock = new StillClock(Now);
        var backups = new SaveBackups(store, jobs, () => Path.Combine(_root, "PS2 Saves"), _ => null, clock);
        return (new CardJobRunner(backups, jobs, new OperationLog(), clock), backups);
    }
}
