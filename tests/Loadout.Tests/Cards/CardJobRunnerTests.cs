using System.Globalization;
using System.Runtime.CompilerServices;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The card job runner (CardJobRunner): what each choice does to in-memory cards and to Backups on this PC, in which order,
/// and what it tells. Backups are written and read back before any delete, replace or format; a move deletes at its source
/// only after the target's read-back; a save with a folder inside is never written; the questions it asks in the middle of a
/// job; the failures as the design's statuses; the rail lines; and a log that never holds the console's key.
/// </summary>
public sealed class CardJobRunnerTests : IDisposable
{
    // The console's key, which no log line may hold.
    private const string ConsoleKey = "c0ffee5eed";

    private const string Kh2Folder = "BASLUS-21005KH2S00";

    private const string FfxFolder = "BASLUS-20312FFX00";

    private const string Sh2Folder = "BASLUS-20228SH2";

    private const string Dq8Folder = "BASLUS-21207DQ8";

    private const string OkamiFolder = "BASLUS-21115OKAMI";

    private const string Kh2 = "KINGDOM HEARTS II";

    private const string Ffx = "FINAL FANTASY X";

    private const string Sh2 = "SILENT HILL 2";

    private const string Dq8 = "DRAGON QUEST VIII";

    private const string Okami = "OKAMI";

    private const string FolderShown = @"Documents\PS2 Saves";

    private const string StayCard2 = "Leave memory card 2 in the PS2, and the PS2 on, until it's done.";

    // The design's times, by this PC's clock, as a save keeps them (UTC).
    private static readonly DateTime Nov27 = Local(2026, 11, 27, 14, 5).UtcDateTime;

    private static readonly DateTime Nov20 = Local(2026, 11, 20, 21, 30).UtcDateTime;

    private static readonly DateTime Oct12 = Local(2026, 10, 12, 19, 2).UtcDateTime;

    private static readonly CardSource Card1 = new(CardSourceKind.Ps2Slot, ConsoleKey + "|1", "Memory card 1", "Memory card 1", "memory card 1");

    private static readonly CardSource Card2 = new(CardSourceKind.Ps2Slot, ConsoleKey + "|2", "Memory card 2", "Memory card 2", "memory card 2");

    private static readonly CardSource OplKh2 =
        new(CardSourceKind.OplOnHdd, ConsoleKey + "|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II");

    private static readonly CardSource Mcd001 = new(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd001.ps2", "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001");

    private static readonly CardSource Mcd002 = new(CardSourceKind.Pcsx2, @"C:\PCSX2\memcards\Mcd002", "Mcd002", "PCSX2 Mcd002", "PCSX2's Mcd002");

    private static readonly CardSource DriveKh2 = new(
        CardSourceKind.OplOnDrive, "volume:1A2B3C4D|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II on USBSTICK (X:)");

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-card-jobs-").FullName;

    private readonly StillClock _clock = new(Local(2026, 11, 28, 9, 30));

    // The last job's news link.
    private CardNewsLink? _link;

    // Whether the runner is told PCSX2 runs.
    private bool _pcsx2Running;

    private readonly OperationLog _log = new();

    // What the cards did, in order, across cards: "apply Memory card 2", "format Memory card 2".
    private readonly List<string> _events = [];

    // What the jobs told as they ran.
    private readonly List<CardNews> _busy = [];

    private readonly SaveBackupStore _store;

    private readonly CardJobs _jobs;

    public CardJobRunnerTests()
    {
        _store = new SaveBackupStore(TestDatabase.At(Path.Combine(_root, "data", "loadout.sqlite")));
        _jobs = new CardJobs(_store, Path.Combine(_root, "data"));
    }

    public void Dispose() => TempDirectory.Delete(_root);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopyBetweenTwoCardsInSlot1ReadsAndWritesTheCardsItWasGiven(bool fromPcsx2)
    {
        // H8's safety side in the run: PCSX2's card in slot 1 and the PS2's memory card 1 share a slot number but are two
        // cards. A copy from one to the other reads its source and writes its target, each named as it is.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (pcsx2, slot1) = Card(Mcd001, CardKind.Pcsx2File, 7000, fromPcsx2 ? [kh2] : []);
        var (ps2, card1) = Card(Card1, CardKind.Ps2Slot, 6000, fromPcsx2 ? [] : [kh2]);
        var (from, to) = fromPcsx2 ? (slot1, card1) : (card1, slot1);

        var news = await RunAsync(backups, Copy(from, to, [kh2]));

        Assert.Equal((CardNewsKind.Ok, "1 save copied to " + (fromPcsx2 ? "memory card 1" : "PCSX2's Mcd001")), (news.Kind, news.Headline));
        Assert.Equal(
            ["Reading " + (fromPcsx2 ? "PCSX2's Mcd001" : "memory card 1")],
            _busy.Where(line => line.Headline.StartsWith("Reading", StringComparison.Ordinal)).Select(line => line.Headline).Distinct());
        Assert.Equal(["apply " + (fromPcsx2 ? "Memory card 1" : "Mcd001")], _events.Where(each => each.StartsWith("apply", StringComparison.Ordinal)));
        Assert.Equal([Kh2Folder], (fromPcsx2 ? ps2 : pcsx2).Folders);
        Assert.Equal([Kh2Folder], (fromPcsx2 ? pcsx2 : ps2).Folders);
    }

    [Fact]
    public async Task AMoveDeletesAtItsSourceOnlyAfterTheTargetsReadBack()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);

        // The target's read-back fails: the source keeps its save.
        var (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (_, _, _) => new IOException("KINGDOM HEARTS II didn't read back from memory card 2 as Loadout wrote it, so Loadout deleted it again.");
        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2)], DeleteAfter: true));

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Copying stopped",
                "KINGDOM HEARTS II didn't read back from memory card 2 as Loadout wrote it, so Loadout deleted it again. Nothing was copied."),
            news);
        Assert.Empty(source.Applied);
        Assert.Equal([Kh2Folder], source.Folders);

        // Read back whole: the save is backed up, written and checked, then deleted at its source.
        (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        _events.Clear();
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2)], DeleteAfter: true));

        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "1 save moved to memory card 2", "It was deleted from memory card 1 once its copy was checked. A backup of it is on this PC."),
            news);
        Assert.Equal(["apply Memory card 2", "apply Memory card 1"], _events.Where(each => each.StartsWith("apply", StringComparison.Ordinal)));
        Assert.Equal([Kh2Folder], target.Folders);
        Assert.Empty(source.Folders);
        var delete = Assert.IsType<DeleteSave>(Assert.Single(Assert.Single(source.Applied)));
        var backup = Assert.Single(backups.Of(Kh2Folder, Card1));
        Assert.Equal((Kh2Folder, Kh2, backup.File), (delete.Folder, delete.Title, delete.BackupFile));
        Assert.Equal(kh2.ContentHash, backup.ContentHash);
    }

    [Fact]
    public async Task AMoveOfSavesAllOnTheTargetAlreadyOnlyDeletesThemAtTheSourceAfterTheirBackup()
    {
        // "Delete from memory card 1" in place of a dead end; the copy exists, and the delete keeps its
        // backup-first rule.
        var backups = Backups();
        var ffx = Save(FfxFolder, Ffx, 412);
        var (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, ffx);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, ffx);

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [], DeleteAfter: true) { AlreadyThere = [Row(ffx)] });

        Assert.Equal(CardNewsKind.Ok, news.Kind);
        Assert.Empty(target.Applied);
        var delete = Assert.IsType<DeleteSave>(Assert.Single(Assert.Single(source.Applied)));
        Assert.Equal(FfxFolder, delete.Folder);
        Assert.Equal(Assert.Single(backups.Of(FfxFolder, Card1)).File, delete.BackupFile);
        Assert.Empty(source.Folders);
    }

    [Fact]
    public async Task ACopyFromBackupsOnThisPcWritesTheBackupPicked()
    {
        // One save of Backups on this PC copies the backup picked of it, not its newest.
        var backups = Backups();
        var older = Save(Kh2Folder, Kh2, 184, seed: 1);
        var newer = Save(Kh2Folder, Kh2, 184, seed: 2);
        backups.BackUp(older, Card1, null);
        _clock.Now = _clock.Now.AddHours(1);
        backups.BackUp(newer, Card1, null);
        var picked = backups.Of(Kh2Folder, Card1).Single(record => record.ContentHash == older.ContentHash);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(null, backups), to, [Row(older) with { ContentHash = older.ContentHash }], DeleteAfter: false) { Backup = picked });

        Assert.Equal(new CardNews(CardNewsKind.Ok, "1 save copied to memory card 2", string.Empty), news);
        Assert.Equal(older.ContentHash, Assert.Single(target.Saves).ContentHash);
    }

    [Fact]
    public async Task AMoveDeletesASaveAlreadyOnTheTargetOnlyWhileItIsTheSame()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, ffx);

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2)], DeleteAfter: true) { AlreadyThere = [Row(ffx)] });

        Assert.Equal(
            new CardNews(
                CardNewsKind.Ok,
                "2 saves moved to memory card 2",
                "They were deleted from memory card 1 once their copies were checked. A backup of each is on this PC. 1 was there already, the same."),
            news);
        Assert.Equal([Kh2Folder], Assert.Single(target.Applied).Select(Folder));
        Assert.Equal([Kh2Folder, FfxFolder], Assert.Single(source.Applied).Select(Folder));
        Assert.All(Assert.Single(source.Applied), op => Assert.True(File.Exists(op.BackupFile)));

        // The one on the target changed since the question: it stays at the source.
        (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, Save(FfxFolder, Ffx, 412, seed: 9));
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2)], DeleteAfter: true) { AlreadyThere = [Row(ffx)] });
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "1 save moved to memory card 2",
                "It was deleted from memory card 1 once its copy was checked. A backup of it is on this PC. FINAL FANTASY X stays on memory card 1: the one on memory card 2 isn't the same now."),
            news);
        Assert.Equal([Kh2Folder], Assert.Single(source.Applied).Select(Folder));
        Assert.Equal([FfxFolder], source.Folders);

        // One whose copy on the target couldn't be read now stays too, told as not checked, never as not the same.
        (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, ffx);
        target.ReadProblems[FfxFolder] = "Loadout Bay couldn't read it";
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2)], DeleteAfter: true) { AlreadyThere = [Row(ffx)] });
        Assert.EndsWith(" FINAL FANTASY X stays on memory card 1: Loadout couldn't check the copy on memory card 2.", news.Detail, StringComparison.Ordinal);
        Assert.Equal([FfxFolder], source.Folders);
    }

    [Fact]
    public async Task ABackupThatFailsChangesNothing()
    {
        // The saves folder can't be made (M20): a file is where it would be.
        var blocked = Path.Combine(_root, "blocked");
        File.WriteAllText(blocked, "not a folder");
        var backups = Backups(Path.Combine(blocked, "PS2 Saves"));
        Assert.NotNull(backups.FolderProblem());
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);

        var (card, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        var news = await RunAsync(backups, new DeleteChoice(on, [Row(kh2)], []));
        AssertM18("Nothing was deleted", Kh2, news);
        Assert.Empty(card.Applied);
        Assert.Equal([Kh2Folder], card.Folders);

        var (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2)], DeleteAfter: true));
        AssertM18("Nothing was moved", Kh2, news);
        Assert.Empty(source.Applied);
        Assert.Empty(target.Applied);

        (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, Save(FfxFolder, Ffx, 412, seed: 1));
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, ffx);
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(source.Saves[0])], DeleteAfter: false));
        AssertM18("Nothing was replaced", Ffx, news);
        Assert.Empty(target.Applied);

        var (formatted, card2) = Card(Card2, CardKind.Ps2Slot, 6100, kh2);
        news = await RunAsync(backups, new FormatChoice(card2, new FormatVerdict(null, [])));
        AssertM18("Memory card 2 wasn't formatted", "memory card 2", news);
        Assert.Empty(formatted.Formats);
        Assert.Equal([Kh2Folder], formatted.Folders);
    }

    [Fact]
    public async Task AReplaceBacksUpTheSaveItReplacesFirst()
    {
        var backups = Backups();
        var old = Save(FfxFolder, Ffx, 412, saved: Oct12);
        var newer = Save(FfxFolder, Ffx, 412, seed: 7);
        var (card, to) = Card(Card2, CardKind.Ps2Slot, 6100, old);

        var news = await RunAsync(backups, new AddChoice(to, [newer]));

        Assert.Equal(new CardNews(CardNewsKind.Ok, "1 save added to memory card 2", "You'll see it in the PS2's memory card browser."), news);
        var backup = Assert.Single(backups.Of(FfxFolder, Card2));
        Assert.Equal(old.ContentHash, backup.ContentHash);
        var ops = Assert.Single(card.Applied);
        Assert.Equal(2, ops.Count);
        Assert.Equal(new DeleteSave(FfxFolder) { Title = Ffx, BackupFile = backup.File, ContentHash = old.ContentHash }, ops[0]);
        Assert.Equal(newer.ContentHash, Assert.IsType<WriteSave>(ops[1]).Save.ContentHash);
        Assert.Equal(newer.ContentHash, Assert.Single(card.Saves).ContentHash);

        // On OPL's card on the PS2 the same, in its one write.
        var (image, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, old);
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, newer);
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), opl, [Row(newer)], DeleteAfter: false));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "1 save copied to OPL's card for Kingdom Hearts II", "It's on memory card 1 as well."), news);
        Assert.Equal(old.ContentHash, Assert.Single(backups.Of(FfxFolder, OplKh2)).ContentHash);
        Assert.IsType<DeleteSave>(Assert.Single(image.Applied)[0]);
    }

    [Theory]
    [InlineData(true, "fails")]
    [InlineData(true, "is cancelled")]
    [InlineData(true, "is refused")]
    [InlineData(true, "fails, another backup made meanwhile")]
    [InlineData(false, "fails")]
    [InlineData(false, "is cancelled")]
    [InlineData(false, "is refused")]
    [InlineData(false, "fails, another backup made meanwhile")]
    public async Task ARestoreThatDoesntGoThroughLosesNoBackup(bool letGo, string write)
    {
        // The card's newer save is backed up first, which would push out the backup being restored: one the user stopped
        // keeping for good, or the fifth newest.
        var backups = Backups();
        MakeSeeds(backups, 1, letGo ? 9 : 7, keeping: letGo ? 2 : null);
        var chosen = OfSeed(backups, letGo ? 2 : 3);
        backups.Keep(chosen, keep: false);
        var (card, target) = Card(Card1, CardKind.Ps2Slot, 3000, Save(Kh2Folder, Kh2, 184, seed: 50));
        using var cts = new CancellationTokenSource();
        card.FailUnit = (_, _, _) => Stops(write, backups, cts);

        var news = await RunAsync(backups, new RestoreChoice(target, chosen), ct: cts.Token);

        Assert.NotEqual(CardNewsKind.Ok, news.Kind);
        Assert.Contains(50, SeedsThere(backups));
        Assert.Contains(letGo ? 2 : 3, SeedsThere(backups));
        if (!write.Contains("meanwhile", StringComparison.Ordinal))
        {
            // The others go by the rule: the newest 5 and the first.
            Assert.Equal(letGo ? [50, 9, 8, 7, 6, 2, 1] : [50, 7, 6, 5, 4, 3, 1], SeedsThere(backups));
        }

        // Once the job is over, the next backup's trim takes it as any other.
        MakeSeeds(backups, 70, 70);
        Assert.DoesNotContain(letGo ? 2 : 3, SeedsThere(backups));
    }

    [Theory]
    [InlineData("fails")]
    [InlineData("is cancelled")]
    [InlineData("is refused")]
    [InlineData("fails, another backup made meanwhile")]
    public async Task ACopyOfAPickedBackupToItsOwnCardThatDoesntGoThroughLosesNoBackup(string write)
    {
        var backups = Backups();
        MakeSeeds(backups, 1, 7);
        var picked = OfSeed(backups, 3);
        var (card, to) = Card(Card1, CardKind.Ps2Slot, 3000, Save(Kh2Folder, Kh2, 184, seed: 50));
        using var cts = new CancellationTokenSource();
        card.FailUnit = (_, _, _) => Stops(write, backups, cts);

        var row = Row(Save(Kh2Folder, Kh2, 184, seed: 3)) with { ContentHash = picked.ContentHash };
        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(null, backups), to, [row], DeleteAfter: false) { Backup = picked }, ct: cts.Token);

        Assert.NotEqual(CardNewsKind.Ok, news.Kind);
        Assert.Contains(50, SeedsThere(backups));
        Assert.Contains(3, SeedsThere(backups));
        MakeSeeds(backups, 70, 70);
        Assert.DoesNotContain(3, SeedsThere(backups));
    }

    [Theory]
    [InlineData("fails")]
    [InlineData("is cancelled")]
    [InlineData("is refused")]
    [InlineData("fails, another backup made meanwhile")]
    public async Task ABackupsFileAddedToItsOwnCardThatDoesntGoThroughIsntLost(string write)
    {
        // Add from a file… with a .psu of the saves folder itself, the fifth newest there: the job has its bytes, not its path.
        var backups = Backups();
        MakeSeeds(backups, 1, 7);
        var file = SaveFileReader.ReadFile(OfSeed(backups, 3).File).Save!;
        var (card, to) = Card(Card1, CardKind.Ps2Slot, 3000, Save(Kh2Folder, Kh2, 184, seed: 50));
        using var cts = new CancellationTokenSource();
        card.FailUnit = (_, _, _) => Stops(write, backups, cts);

        var news = await RunAsync(backups, new AddChoice(to, [file]), ct: cts.Token);

        Assert.NotEqual(CardNewsKind.Ok, news.Kind);
        Assert.Contains(50, SeedsThere(backups));
        Assert.Contains(3, SeedsThere(backups));
        MakeSeeds(backups, 70, 70);
        Assert.DoesNotContain(3, SeedsThere(backups));
    }

    [Theory]
    [InlineData("Restore…")]
    [InlineData("Copy to…")]
    [InlineData("Add from a file…")]
    public async Task ABackupMadeWhileTheQuestionIsOpenLosesNoneTheQuestionLists(string job)
    {
        // As the Memory cards tab runs a job: the backups it may put on a card held from before its plan until it is over. The
        // automatic backup comes to the card's newer save while the question is open; then the fifth newest is picked.
        var backups = Backups();
        MakeSeeds(backups, 1, 7);
        var chosen = OfSeed(backups, 3);
        var bytes = SaveFileReader.ReadFile(chosen.File);
        var (card, to) = Card(Card1, CardKind.Ps2Slot, 3000, Save(Kh2Folder, Kh2, 184, seed: 50));
        var listed = backups.AllSaves();

        var news = await CardJobLife.RunAsync(
            () => job switch
            {
                "Restore…" => CardJobLife.HoldingAsync(
                    () => backups.UseAllOf(Kh2Folder, Card1),
                    async () =>
                    {
                        var plan = await CardActions.PlanRestoreAsync(backups, to, Kh2Folder, Card1, Titles, null, CancellationToken.None);
                        Open();
                        return await RunAsync(backups, plan.Choice(plan.Backups.ToList().FindIndex(each => each.File == chosen.File), false)!);
                    }),
                "Copy to…" => CardJobLife.HoldingAsync(
                    () => backups.UseToCopy(listed),
                    async () =>
                    {
                        var plan = await CardActions.PlanCopyAsync(
                            new CopyFrom(null, backups) { BackedUp = listed }, [CardActions.BackupRow(listed[0])], [to], null, [], Titles, null, CancellationToken.None);
                        Open();
                        return await RunAsync(backups, plan.ChoiceWith(4, 0, false)!);
                    }),
                _ => CardJobLife.HoldingAsync(
                    () => backups.Use((bytes.Save!.Folder, bytes.Save.ContentHash)),
                    async () =>
                    {
                        var plan = await CardActions.PlanAddAsync(to, [("kh2.psu", bytes)], Titles, null, CancellationToken.None);
                        Open();
                        card.FailUnit = (_, _, _) => new IOException("The card couldn't be written.");
                        await RunAsync(backups, plan.Choice(0, false)!);
                        Assert.Contains(3, SeedsThere(backups));
                        return null;
                    }),
            },
            new CardJobFrame(CardWork.Restore, 1, CancellationToken.None) { Card = to },
            ex => throw ex,
            _ => { });

        Assert.Contains(3, SeedsThere(backups));
        if (news is not null)
        {
            Assert.Equal(CardNewsKind.Ok, news.Kind);
            Assert.Equal(3, card.Saves.Single().Files[1].Data[0]);
        }

        // The job over, it is one of the others again.
        MakeSeeds(backups, 70, 70);
        Assert.DoesNotContain(3, SeedsThere(backups));

        // The question is open: the automatic backup backs up what the card holds.
        void Open() => Assert.False(backups.BackUpUnlessKept(Save(Kh2Folder, Kh2, 184, seed: 50), Card1, null).Same);
    }

    [Fact]
    public async Task ARestoresBackupIsntTrimmedAlsoAfterTheBackupsMoved()
    {
        // The picker listed it before Settings moved the backups: its file has another path by now.
        var backups = Backups();
        MakeSeeds(backups, 1, 7);
        var chosen = OfSeed(backups, 3);
        var to = Path.Combine(_root, "Moved");
        await backups.MoveAsync(to, null, CancellationToken.None);
        backups = Backups(to);
        var (card, target) = Card(Card1, CardKind.Ps2Slot, 3000, Save(Kh2Folder, Kh2, 184, seed: 50));
        card.FailUnit = (_, _, _) => new LoadoutBayException("Loadout Bay couldn't write.");

        await RunAsync(backups, new RestoreChoice(target, chosen));

        Assert.Equal([50, 7, 6, 5, 4, 3, 1], SeedsThere(backups));
    }

    [Fact]
    public async Task ARestoreWhoseBackupIsTheCardsSaveWritesNothing()
    {
        var backups = Backups();
        var onCard = Save(Kh2Folder, Kh2, 184);

        // The backup holds the same files, saved at another time: only their hashes tell them the same.
        backups.BackUp(Save(Kh2Folder, Kh2, 184, saved: Nov20), Card1, null);
        var same = Assert.Single(backups.Of(Kh2Folder, Card1));
        var (card, target) = Card(Card1, CardKind.Ps2Slot, 3000, onCard);

        var news = await RunAsync(backups, new RestoreChoice(target, same));

        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is already as saved 20 Nov 2026, 21:30", "This backup is the same as the save on memory card 1, so Loadout changed nothing."),
            news);
        Assert.Empty(card.Applied);

        // Another backup goes back once the save on the card is backed up.
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 4, saved: Oct12), Card1, null);
        var earlier = backups.Of(Kh2Folder, Card1).Single(record => record.Saved == Oct12);
        news = await RunAsync(backups, new RestoreChoice(target, earlier));

        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II is restored as saved 12 Oct 2026, 19:02", "On memory card 1. The one it replaced is in Backups on this PC."),
            news);
        var ops = Assert.Single(card.Applied);
        var delete = Assert.IsType<DeleteSave>(ops[0]);
        Assert.Equal(onCard.ContentHash, backups.Of(Kh2Folder, Card1).Single(record => record.File == delete.BackupFile).ContentHash);
        Assert.Equal(earlier.ContentHash, Assert.IsType<WriteSave>(ops[1]).Save.ContentHash);

        // Its replace carries what it backed up, so a card that changed since is left as it is.
        Assert.Equal(onCard.ContentHash, delete.ContentHash);
    }

    [Fact]
    public async Task TheRulesJudgeWhatIsWrittenByItsOwnFiles()
    {
        // A backup's record holds no file names: Restore… judges it by the files its backup holds, and changes nothing.
        var backups = Backups();
        backups.BackUp(Save("OPENTUNA", "OPENTUNA", 16), Card1, null);
        var (card, target) = Card(Card1, CardKind.Ps2Slot, 3000);

        var news = await RunAsync(backups, new RestoreChoice(target, Assert.Single(backups.Of("OPENTUNA", Card1))));

        Assert.Equal(new CardNews(CardNewsKind.Error, "Nothing was restored", "OPENTUNA was left out: Loadout never puts files that start the PS2 on a card."), news);
        Assert.Empty(card.Applied);

        // Copy to… and Add leave such a save out as they run, and the others go on.
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var opl = Save("OPL", "OPL", 8);
        var (_, from) = Card(Card2, CardKind.Ps2Slot, 3000, kh2, opl);
        (card, target) = Card(Card1, CardKind.Ps2Slot, 3000);
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), target, [Row(kh2), Row(opl)], DeleteAfter: false));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "1 save copied to memory card 1",
                "It's on memory card 2 as well. OPL was left out: OPL's settings on the PS2's memory cards are set on the OPL's settings tab."),
            news);
        Assert.Equal([Kh2Folder], Assert.Single(card.Applied).Select(Folder));
    }

    [Fact]
    public async Task ARestoreThatDoesntFitOnAMemoryCardChangesNothing()
    {
        var backups = Backups();
        backups.BackUp(Save(Kh2Folder, Kh2, 900, seed: 2, saved: Oct12), Card1, null);
        var big = Assert.Single(backups.Of(Kh2Folder, Card1));
        var (card, target) = Card(Card1, CardKind.Ps2Slot, 380, Save(Kh2Folder, Kh2, 184));

        var news = await RunAsync(backups, new RestoreChoice(target, big));

        // It needs 901 KB with the cluster Loadout Bay keeps free, and 380 + 184 KB are free once the one there is deleted.
        Assert.Equal(new CardNews(CardNewsKind.Error, "There isn't room on memory card 1", "KINGDOM HEARTS II needs 901 KB, and 564 KB is free. It wasn't restored."), news);
        Assert.Empty(card.Applied);
        Assert.Single(backups.Of(Kh2Folder, Card1));
    }

    [Fact]
    public async Task PutThemBackWritesEachSaveFromItsBackupInOneChange()
    {
        // The backups a delete of several made, each written back as Restore… writes a save
        // no longer on its card (a write that, cut short, is asked of as a restore), in one change, in the order deleted. The
        // backups stay on this PC.
        var backups = Backups();
        var (kh2, ffx) = (Save(Kh2Folder, Kh2, 184), Save(FfxFolder, Ffx, 412));
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        await RunAsync(backups, new DeleteChoice(from, [Row(kh2), Row(ffx)], []));
        var (card, on) = Card(Card1, CardKind.Ps2Slot, 3596);
        _busy.Clear();

        var news = await RunAsync(backups, new PutBackChoice(on, [Single(backups, Kh2Folder), Single(backups, FfxFolder)]));

        Assert.Equal(new CardNews(CardNewsKind.Ok, "2 saves restored to memory card 1", "Each is as it was when you deleted it."), news);
        Assert.Null(_link);
        var ops = Assert.Single(card.Applied);
        Assert.Equal([Kh2Folder, FfxFolder], ops.Select(Folder));
        Assert.All(ops, op => Assert.True(Assert.IsType<WriteSave>(op).Restores));
        Assert.Equal([kh2.ContentHash, ffx.ContentHash], card.Saves.Select(save => save.ContentHash));
        const string Detail = "Each goes back as it was when you deleted it. Leave memory card 1 in the PS2, and the PS2 on, until it's done.";
        Assert.Equal(
            [
                new CardNews(CardNewsKind.Busy, "Restoring to memory card 1 · 1 of 2", Detail) { RailLine = "Restoring 1 of 2" },
                new CardNews(CardNewsKind.Busy, "Restoring to memory card 1 · 2 of 2", Detail) { RailLine = "Restoring 2 of 2" },
            ],
            _busy.Distinct());
        Assert.Equal((kh2.ContentHash, ffx.ContentHash), (Single(backups, Kh2Folder).ContentHash, Single(backups, FfxFolder).ContentHash));

        // OPL's card on the PS2's hard disk says to leave the PS2 on; a card on this PC, nothing.
        backups.BackUp(kh2, OplKh2, null);
        backups.BackUp(ffx, OplKh2, null);
        (_, on) = Card(OplKh2, CardKind.OplOnHdd, 7910);
        _busy.Clear();
        await RunAsync(backups, new PutBackChoice(on, [Single(backups, Kh2Folder, OplKh2), Single(backups, FfxFolder, OplKh2)]));
        Assert.Equal("Each goes back as it was when you deleted it. Leave the PS2 on until it's done.", _busy[^1].Detail);
        backups.BackUp(kh2, Mcd001, null);
        backups.BackUp(ffx, Mcd001, null);
        (_, on) = Card(Mcd001, CardKind.Pcsx2File, 7000);
        _busy.Clear();
        await RunAsync(backups, new PutBackChoice(on, [Single(backups, Kh2Folder, Mcd001), Single(backups, FfxFolder, Mcd001)]));
        Assert.Equal("Each goes back as it was when you deleted it.", _busy.Last(line => line.Headline.StartsWith("Restoring", StringComparison.Ordinal)).Detail);
    }

    [Fact]
    public async Task PutThemBackLeavesOutASaveOnTheCardAgainAndOnePastTheRoomAndSaysWhich()
    {
        // KINGDOM HEARTS II was saved anew on the card meanwhile: never replaced. FINAL FANTASY X takes 413 KB of the 500 free
        // (with the cluster Loadout Bay keeps free), so SILENT HILL 2's 301 KB don't fit. OPL's settings never go on a memory
        // card in the PS2, by the backup's own files. The plan's own left out come first.
        var backups = Backups();
        var (kh2, ffx, sh2) = (Save(Kh2Folder, Kh2, 184), Save(FfxFolder, Ffx, 412), Save(Sh2Folder, Sh2, 300));
        var opl = Save("OPL", "OPL", 8);
        foreach (var save in (SaveContent[])[kh2, ffx, sh2, opl])
        {
            backups.BackUp(save, Card1, null);
        }

        var anew = Save(Kh2Folder, Kh2, 184, seed: 9);
        var (card, on) = Card(Card1, CardKind.Ps2Slot, 500, anew);
        const string Planned = "OKAMI was left out: its backup on this PC was changed or deleted.";

        var news = await RunAsync(
            backups,
            new PutBackChoice(on, [Single(backups, Kh2Folder), Single(backups, FfxFolder), Single(backups, Sh2Folder), Single(backups, "OPL")]) { LeftOut = [Planned] });

        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "1 of 5 saves restored to memory card 1",
                "It's as it was when you deleted it. " + Planned + " KINGDOM HEARTS II was left out: it's on memory card 1 again. SILENT HILL 2 was left out: it needs 301 KB, and 87 KB is free."
                    + " OPL was left out: OPL's settings on the PS2's memory cards are set on the OPL's settings tab."),
            news);
        Assert.Equal([FfxFolder], Assert.Single(card.Applied).Select(Folder));
        Assert.Equal(anew.ContentHash, card.Saves.Single(save => save.Folder == Kh2Folder).ContentHash);

        // None can go: nothing changes, and the news says why for each.
        (card, on) = Card(Card1, CardKind.Ps2Slot, 100, anew);
        news = await RunAsync(backups, new PutBackChoice(on, [Single(backups, Kh2Folder), Single(backups, FfxFolder)]));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Nothing was restored",
                "KINGDOM HEARTS II was left out: it's on memory card 1 again. FINAL FANTASY X was left out: it needs 413 KB, and 100 KB is free."),
            news);
        Assert.Empty(card.Applied);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PutThemBackCutShortSaysWhatCameBackAndKeepsEveryBackup(bool cancelled)
    {
        var backups = Backups();
        var (kh2, ffx) = (Save(Kh2Folder, Kh2, 184), Save(FfxFolder, Ffx, 412));
        backups.BackUp(kh2, Card1, null);
        backups.BackUp(ffx, Card1, null);
        var (card, on) = Card(Card1, CardKind.Ps2Slot, 3000);
        using var cts = new CancellationTokenSource();
        card.FailUnit = (done, _, _) =>
        {
            if (done < 1)
            {
                return null;
            }

            if (cancelled)
            {
                cts.Cancel();
                return new OperationCanceledException(cts.Token);
            }

            return new IOException("FINAL FANTASY X didn't read back from memory card 1 as Loadout wrote it, so Loadout deleted it again.");
        };

        var news = await RunAsync(backups, new PutBackChoice(on, [Single(backups, Kh2Folder), Single(backups, FfxFolder)]), ct: cts.Token);

        Assert.NotEqual(CardNewsKind.Ok, news.Kind);
        Assert.Contains("1 of 2 saves was restored: KINGDOM HEARTS II.", news.Detail, StringComparison.Ordinal);
        Assert.Equal([Kh2Folder], card.Folders);
        Assert.Equal((kh2.ContentHash, ffx.ContentHash), (Single(backups, Kh2Folder).ContentHash, Single(backups, FfxFolder).ContentHash));
    }

    [Fact]
    public async Task PutThemBacksBackupsArentTrimmedWhileItRuns()
    {
        // KINGDOM HEARTS II's backup going back is the fifth newest; a backup made while the job runs would push it out, but
        // the job holds it until it is over, as Restore… holds its own. Then the next backup's trim takes it as any other.
        var backups = Backups();
        MakeSeeds(backups, 1, 7);
        var ffx = Save(FfxFolder, Ffx, 412);
        backups.BackUp(ffx, Card1, null);
        var (card, on) = Card(Card1, CardKind.Ps2Slot, 3000);
        card.FailUnit = (done, _, _) =>
        {
            if (done == 1)
            {
                backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 60), Card1, null);
            }

            return null;
        };

        var news = await RunAsync(backups, new PutBackChoice(on, [Single(backups, FfxFolder), OfSeed(backups, 3)]));

        Assert.Equal(CardNewsKind.Ok, news.Kind);
        Assert.Equal([60, 7, 6, 5, 4, 3, 1], SeedsThere(backups));
        MakeSeeds(backups, 70, 70);
        Assert.DoesNotContain(3, SeedsThere(backups));
    }

    // The delete's news shows, its link with it, as the PS2's cards begin to be read again, so a click
    // on Put them back, or Put it back, finds the card listed as it was before the delete. Planned on that, each save would be
    // "on memory card 1 again", or its backups all off, which isn't true; so the link's job waits for that read, saying so, and
    // plans on what the delete left. OPL's card on the PS2's hard disk, which the tab reads again only after the memory cards
    // (about 7 seconds after the news on a console), is read by the job itself.
    [Theory]
    [InlineData(CardKind.Ps2Slot, 1)]
    [InlineData(CardKind.Ps2Slot, 3)]
    [InlineData(CardKind.OplOnHdd, 1)]
    [InlineData(CardKind.OplOnHdd, 3)]
    public async Task APutBackLinkClickedBeforeTheCardIsReadAgainGoesByWhatTheDeleteLeft(CardKind kind, int deleted)
    {
        var backups = Backups();
        SaveContent[] saves = [.. Five().Take(deleted)];
        var source = kind == CardKind.Ps2Slot ? Card1 : OplKh2;
        var (card, listed) = Card(source, kind, 3000, saves);
        var landing = new TaskCompletionSource();
        var again = new CardsReadAgain(async () =>
        {
            await landing.Task;
            return () => listed = ReadNow();
        });
        await RunAsync(backups, new DeleteChoice(listed, [.. saves.Select(Row)], []));
        var link = _link!;
        _ = again.ReadAsync();

        // The click, before the read lands: planned on what is listed then, it would be refused.
        var before = await PlanAsync(listed);
        Assert.Null(before.Choice);
        if (deleted > 1)
        {
            Assert.Contains("KINGDOM HEARTS II can't go back: it's on " + link.Card!.SentenceName + " again.", before.Question.Body, StringComparison.Ordinal);
        }

        var told = 0;
        var click = ClickAsync();
        Assert.Equal(1, told);
        if (kind == CardKind.Ps2Slot)
        {
            Assert.False(click.IsCompleted);
            landing.SetResult();
        }

        var (question, choice) = await click.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(deleted == 1 ? "Restore KINGDOM HEARTS II?" : "Put 3 saves back?", question.Title);
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(backups, choice!)).Kind);
        Assert.Equal(saves.Select(save => save.ContentHash), card.Saves.Select(save => save.ContentHash));

        // The card read anew, as it is then.
        CardTarget ReadNow()
        {
            (card, var on) = Card(source, kind, 3000, [.. card.Saves]);
            return on;
        }

        async Task<(CardQuestion Question, CardChoice? Choice)> ClickAsync() => await PlanAsync((await again.CardAsync(
            () => listed,
            _ => Task.FromResult<CardTarget?>(ReadNow()),
            () => told++,
            CancellationToken.None))!);

        async Task<(CardQuestion Question, CardChoice? Choice)> PlanAsync(CardTarget on)
        {
            if (link.Kind == CardNewsLinkKind.PutThemBack)
            {
                var several = CardActions.PlanPutBack(backups, on, link.Card!, link.Saves, Titles);
                return (several.Question, several.Choice(0, false));
            }

            var one = await CardActions.PlanRestoreAsync(backups, on, link.Folder!, link.Card!, Titles, null, CancellationToken.None);
            return (one.Question, one.Choice(0, false));
        }
    }

    // A read after the job that failed (the PS2 couldn't be reached) leaves the card listed as it was before, so a link reads it
    // once more first; when that fails too, it is the job's failure, never a plan on what is no longer there.
    [Fact]
    public async Task ALinkReadsTheCardsAgainWhenTheReadAfterTheJobFailed()
    {
        var (reads, fails) = (0, 1);
        var again = new CardsReadAgain(async () =>
        {
            await Task.Yield();
            if (++reads <= fails)
            {
                throw new LoadoutBayException("The PS2 didn't answer.");
            }

            return null;
        });
        await Assert.ThrowsAsync<LoadoutBayException>(again.ReadAsync);

        Assert.Equal(2, await again.ThenAsync(() => reads, () => { }, CancellationToken.None));

        // Landed: no read more, and nothing to wait for.
        Assert.Equal(2, await again.ThenAsync(() => reads, () => Assert.Fail("It waited."), CancellationToken.None));

        fails = int.MaxValue;
        await Assert.ThrowsAsync<LoadoutBayException>(again.ReadAsync);
        await Assert.ThrowsAsync<LoadoutBayException>(() => again.ThenAsync(() => Failed(), () => { }, CancellationToken.None));
        Assert.Equal(4, reads);

        static int Failed() => throw new InvalidOperationException("Looked up before the cards were read.");
    }

    // A card given on Installed Games, or an install's, is listed once the tab is shown, at once while it is; a
    // Connect reads the cards itself, and nothing is read for a tab nobody opens.
    [Fact]
    public async Task AnotherPagesChangeIsReadWhenTheTabIsShown()
    {
        var reads = 0;
        var again = new CardsReadAgain(() =>
        {
            reads++;
            return Task.FromResult<Action?>(null);
        });

        await again.ShownAsync();
        await again.ChangedAsync(shown: false);
        await again.ChangedAsync(shown: false);
        Assert.Equal(0, reads);
        await again.ShownAsync();
        await again.ShownAsync();
        Assert.Equal(1, reads);

        await again.ChangedAsync(shown: true);
        Assert.Equal(2, reads);
        await again.ShownAsync();
        Assert.Equal(2, reads);

        await again.ChangedAsync(shown: false);
        again.Read();
        await again.ShownAsync();
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task CancelStopsALinksWaitForTheCardsRead()
    {
        var landing = new TaskCompletionSource<Action?>();
        var again = new CardsReadAgain(() => landing.Task);
        _ = again.ReadAsync();
        using var stop = new CancellationTokenSource();

        var click = again.ThenAsync(() => 1, () => { }, stop.Token);
        stop.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => click);
        landing.SetResult(null);
        Assert.Equal(1, await again.ThenAsync(() => 1, () => { }, CancellationToken.None));
    }

    // Cancel stops the wait for the read made once more as well, and that read's failure, which
    // nobody waits for then, is no error of Loadout's own for its error file.
    [Fact]
    public async Task CancelStopsALinksWaitForTheSecondReadWhoseFailureIsNobodysThen()
    {
        const string Failure = "The PS2 didn't answer the second read.";
        var unobserved = 0;
        void Count(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            if (e.Exception.InnerExceptions.Any(inner => inner.Message == Failure))
            {
                Interlocked.Increment(ref unobserved);
                e.SetObserved();
            }
        }

        TaskScheduler.UnobservedTaskException += Count;
        try
        {
            await StoppedAsync();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.Equal(0, unobserved);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= Count;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task StoppedAsync()
        {
            var reads = 0;
            var landing = new TaskCompletionSource();
            var again = new CardsReadAgain(async () =>
            {
                if (++reads == 1)
                {
                    throw new LoadoutBayException("The PS2 didn't answer.");
                }

                await landing.Task;
                throw new LoadoutBayException(Failure);
            });
            await Assert.ThrowsAsync<LoadoutBayException>(again.ReadAsync);
            using var stop = new CancellationTokenSource();

            var click = again.ThenAsync(() => 1, () => { }, stop.Token);
            Assert.Equal((2, false), (reads, click.IsCompleted));
            stop.Cancel();

            // Within ten seconds, so a wait that Cancel doesn't stop fails this test rather than hang the run.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => click.WaitAsync(TimeSpan.FromSeconds(10)));
            landing.SetResult();
        }
    }

    [Fact]
    public async Task EachJobThatDidItsWorkGivesItsNewsLink()
    {
        // Show memory card 2 after a copy or a move, Put it back after a delete of one save, Show in folder
        // after a whole-card backup (Open the backup after a format: FormatBacksUpTheWholeCardFirst…).
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        var (_, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        await RunAsync(backups, Copy(from, to, [kh2]));
        Assert.Equal(new CardNewsLink(CardNewsLinkKind.ShowCard, "Show memory card 2") { Card = Card2 }, _link);

        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        (_, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2)], DeleteAfter: true));
        Assert.Equal(CardNewsLinkKind.ShowCard, _link?.Kind);

        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        await RunAsync(backups, new DeleteChoice(from, [Row(kh2)], []));
        Assert.Equal(new CardNewsLink(CardNewsLinkKind.PutBack, "Put it back") { Card = Card1, Folder = Kh2Folder }, _link);

        // Several deleted, each backed up first: Put them back, each from the backup the delete made, in the order deleted.
        // One deleted for good has no backup: with one other backed up, or alone, none.
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        await RunAsync(backups, new DeleteChoice(from, [Row(kh2), Row(ffx)], []));
        Assert.Equal((CardNewsLinkKind.PutThemBack, "Put them back", Card1, null), (_link?.Kind, _link?.Label, _link?.Card, _link?.Folder));
        Assert.Equal([(Kh2Folder, kh2.ContentHash), (FfxFolder, ffx.ContentHash)], _link!.Saves);
        Assert.Empty(_link.Others);
        var holding = WithFolder(Save(FfxFolder, Ffx, 412));
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, holding);
        await RunAsync(backups, new DeleteChoice(from, [Row(kh2)], [Row(holding)]));
        Assert.Null(_link);
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, holding);
        await RunAsync(backups, new DeleteChoice(from, [], [Row(holding)]));
        Assert.Null(_link);

        // A save known to be incomplete, whose backup never goes back on a card, isn't among them, and of two, one such leaves
        // no link.
        var part = Save(Sh2Folder, Sh2, 300);
        backups.MarkIncomplete(part);
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, part, ffx);
        await RunAsync(backups, new DeleteChoice(from, [Row(kh2), Row(part), Row(ffx)], []));
        Assert.Equal([(Kh2Folder, kh2.ContentHash), (FfxFolder, ffx.ContentHash)], _link!.Saves);

        // The link knows the saves that can't go back, for its question: that one, and one deleted for good (M6).
        Assert.Equal([(Sh2, false)], _link.Others);
        var gone = WithFolder(Save("BASLUS-20021DQ8", "DRAGON QUEST VIII", 64));
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx, gone);
        await RunAsync(backups, new DeleteChoice(from, [Row(kh2), Row(ffx)], [Row(gone)]));
        Assert.Equal([("DRAGON QUEST VIII", true)], _link!.Others);
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, part);
        await RunAsync(backups, new DeleteChoice(from, [Row(kh2), Row(part)], []));
        Assert.Null(_link);

        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        await RunAsync(backups, new BackUpWholeChoice(from));
        Assert.Equal(new CardNewsLink(CardNewsLinkKind.ShowInFolder, "Show in folder") { File = Assert.Single(backups.WholeCards()).File }, _link);

        // A job that didn't do its work has none.
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        var (failing, target) = Card(Card2, CardKind.Ps2Slot, 6100);
        failing.FailUnit = (_, _, _) => new CardChangedException("The card's top folder isn't as Loadout read it.");
        await RunAsync(backups, Copy(from, target, [kh2]));
        Assert.Null(_link);
    }

    [Fact]
    public async Task ForGoodsThirdButtonBacksUpTheWholeCardThenAsksAgainNamingIt()
    {
        // On a card image, whose whole-card backup is the image as it is: "Back up the whole card first"
        // runs the whole-card backup, then the question comes again naming that backup, without the third button; nothing is
        // deleted before. The save is found in that backup first, by its content.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = WithFolder(Save(FfxFolder, Ffx, 412));
        var (card, on) = Card(Mcd001, CardKind.Pcsx2File, 3000, kh2, ffx);

        // The plan's own question, for the save with a folder alone, offers it; answered with it, the run backs up first.
        var plan = CardActions.PlanDelete(on, [RowOn(on, FfxFolder)], Titles);
        Assert.Equal("Back up the _whole card first", plan.Question.Alternate);
        var choice = Assert.IsType<DeleteChoice>(plan.Choice(0, false)) with { BackUpWholeFirst = true };
        var asked = new List<CardQuestion>();
        var news = await RunAsync(backups, choice, question =>
        {
            asked.Add(question);
            Assert.Empty(card.Applied);
            return Task.FromResult<int?>(0);
        });

        var whole = Assert.Single(backups.WholeCards());
        var again = Assert.Single(asked);
        Assert.Null(again.Alternate);
        Assert.Equal(plan.Question.Title, again.Title);
        Assert.Equal(
            "Loadout can't keep a backup of it on its own, but the whole card, with it, is backed up under WHOLE-CARD BACKUPS: "
                + CardTexts.WholeCardItemAt(whole.CardName, whole.Made) + ". Deleting it frees " + Row(ffx).Kb.ToString("N0", CultureInfo.InvariantCulture) + " KB.",
            again.Body);
        Assert.Equal("1 save deleted from PCSX2's Mcd001", news.Headline);
        Assert.Equal([FfxFolder], Assert.Single(card.Applied).Select(Folder));

        // The runner's own question, after a save that reads: its third button (1), then Cancel: the whole card is backed up,
        // and only the save backed up on its own goes.
        _clock.Now = _clock.Now.AddMinutes(1);
        (card, on) = Card(Mcd001, CardKind.Pcsx2File, 3000, kh2, ffx);
        plan = CardActions.PlanDelete(on, [RowOn(on, Kh2Folder), RowOn(on, FfxFolder)], Titles);
        Assert.Equal("Back up the _whole card first", plan.ForGood!.Alternate);
        var answers = new Queue<int?>([1, null]);
        news = await RunAsync(backups, Assert.IsType<DeleteChoice>(plan.Choice(0, false)), _ => Task.FromResult(answers.Dequeue()));
        Assert.Equal(2, backups.WholeCards().Count);
        Assert.Equal([Kh2Folder], Assert.Single(card.Applied).Select(Folder));
        Assert.Equal("1 save deleted from PCSX2's Mcd001", news.Headline);

        // With nothing else to delete, Cancel after the backup says the whole card is backed up.
        _clock.Now = _clock.Now.AddMinutes(1);
        (card, on) = Card(Mcd001, CardKind.Pcsx2File, 3000, ffx);
        news = await RunAsync(backups, new DeleteChoice(on, [], [RowOn(on, FfxFolder)]) { ForGoodAsked = plan.ForGood, BackUpWholeFirst = true }, _ => Task.FromResult<int?>(null));
        Assert.Equal("PCSX2's Mcd001 is backed up", news.Headline);
        Assert.Equal(CardNewsLinkKind.ShowInFolder, _link?.Kind);
        Assert.Empty(card.Applied);
    }

    [Theory]
    [InlineData(CardKind.Pcsx2File)]
    [InlineData(CardKind.OplOnHdd)]
    [InlineData(CardKind.OplOnDrive)]
    public void ForGoodsThirdButtonIsOfferedOnCardImages(CardKind kind)
    {
        // C1: a card image's whole-card backup is its image as it is, so it holds every save, one Loadout can't read too.
        var ffx = WithFolder(Save(FfxFolder, Ffx, 412));
        var (_, on) = Card(kind switch { CardKind.Pcsx2File => Mcd001, CardKind.OplOnHdd => OplKh2, _ => DriveKh2 }, kind, 3000, ffx);

        Assert.Equal("Back up the _whole card first", CardActions.PlanDelete(on, [RowOn(on, FfxFolder)], Titles).Question.Alternate);
        Assert.Equal(
            "Back up the _whole card first",
            CardActions.PlanDelete(on, [RowOn(on, FfxFolder) with { Problem = "A file of it doesn't read whole." }], Titles).Question.Alternate);
    }

    [Theory]
    [InlineData(CardKind.Ps2Slot)]
    [InlineData(CardKind.Pcsx2Folder)]
    public void ForGoodsThirdButtonIsOfferedWhereTheWholeCardBackupBuiltFromReadsKeepsTheSave(CardKind kind)
    {
        // I7 and J4: a memory card's and PCSX2's folder card's whole-card backup is built from the saves that read, folders
        // inside included, so the third button is offered for a save with a folder inside that reads; never for one that
        // doesn't, which that backup leaves out (C1).
        var ffx = WithFolder(Save(FfxFolder, Ffx, 412));
        var (_, on) = Card(kind == CardKind.Ps2Slot ? Card1 : Mcd002, kind, 3000, ffx);

        Assert.Equal("Back up the _whole card first", CardActions.PlanDelete(on, [RowOn(on, FfxFolder)], Titles).Question.Alternate);
        Assert.Null(CardActions.PlanDelete(on, [RowOn(on, FfxFolder) with { Problem = "Windows refused it." }], Titles).Question.Alternate);
    }

    [Theory]
    [InlineData(CardKind.Ps2Slot)]
    [InlineData(CardKind.Pcsx2Folder)]
    public async Task AWholeCardBackupBuiltFromReadsHoldsASaveWithAFolderOnlyWithItsWholeTree(CardKind kind)
    {
        // I7 and J4: the backup's folder for the save must hold the card's own listing of it, every file's name and size and
        // every folder inside it, read back from the backup's file; a whole read that left its inner folder out is "not found".
        var backups = Backups();
        var ffx = WithFolder(Save(FfxFolder, Ffx, 412));
        var (card, on) = Card(kind == CardKind.Ps2Slot ? Card1 : Mcd002, kind, 3000, ffx);
        if (kind == CardKind.Ps2Slot)
        {
            card.Rows[FfxFolder] = Row(ffx) with { Tree = TreeOf(ffx) };
            on = on with { Read = card.Read() };
        }

        var plan = CardActions.PlanDelete(on, [RowOn(on, FfxFolder)], Titles);
        var asked = new List<CardQuestion>();
        async Task AskedAsync()
        {
            _clock.Now = _clock.Now.AddMinutes(1);
            asked.Clear();
            await RunAsync(backups, Assert.IsType<DeleteChoice>(plan.Choice(0, false)) with { BackUpWholeFirst = true }, question =>
            {
                asked.Add(question);
                return Task.FromResult<int?>(null);
            });
        }

        await AskedAsync();
        Assert.StartsWith("Loadout can't keep a backup of it on its own, but the whole card, with it, is backed up under WHOLE-CARD BACKUPS: ", Assert.Single(asked).Body, StringComparison.Ordinal);

        card.Whole = new WholeRead(McChange.BuildPs2(new CardContents([ffx with { Folders = [] }], []), Nov27), 1, []);
        await AskedAsync();
        Assert.Contains("but can't find it in that backup as it is on the card", Assert.Single(asked).Body, StringComparison.Ordinal);

        // A memory card's save listed without its tree (a part of it couldn't be listed) is never found in such a backup.
        if (kind == CardKind.Ps2Slot)
        {
            card.Whole = null;
            card.Rows[FfxFolder] = Row(ffx);
            on = on with { Read = card.Read() };
            plan = CardActions.PlanDelete(on, [RowOn(on, FfxFolder)], Titles);
            await AskedAsync();
            Assert.Contains("but can't find it in that backup as it is on the card", Assert.Single(asked).Body, StringComparison.Ordinal);
        }

        Assert.Empty(card.Applied);
    }

    [Fact]
    public async Task AMemoryCardsWholeBackupHoldsASaveOnlyWithItsBytesAndTheSizesTheCardListed()
    {
        // Names and sizes alone never prove a save is in the backup, and the card's
        // own listing of it, sizes included, must be there too.
        var backups = Backups();
        var ffx = WithFolder(Save(FfxFolder, Ffx, 412));
        var (card, on) = Card(Card1, CardKind.Ps2Slot, 3000, ffx);
        card.Rows[FfxFolder] = Row(ffx) with { Tree = TreeOf(ffx) };
        on = on with { Read = card.Read() };
        var plan = CardActions.PlanDelete(on, [RowOn(on, FfxFolder)], Titles);
        var asked = new List<CardQuestion>();
        async Task<string> AskedAsync()
        {
            _clock.Now = _clock.Now.AddMinutes(1);
            asked.Clear();
            await RunAsync(backups, Assert.IsType<DeleteChoice>(plan.Choice(0, false)) with { BackUpWholeFirst = true }, question =>
            {
                asked.Add(question);
                return Task.FromResult<int?>(null);
            });
            return Assert.Single(asked).Body;
        }

        // The backup's file changed once it was written: the same names and sizes, other bytes.
        var data = (byte[])ffx.Files[1].Data.Clone();
        data[0] ^= 0xFF;
        var other = ffx with { Files = [ffx.Files[0], ffx.Files[1] with { Data = data }] };
        backups.BeforeRecord = file => File.WriteAllBytes(file, McImage.WithEcc(McChange.BuildPs2(new CardContents([other], []), Nov27)));
        Assert.Contains("but can't find it in that backup as it is on the card", await AskedAsync(), StringComparison.Ordinal);
        backups.BeforeRecord = null;

        // A whole read that gave its inner file fewer bytes than the card lists for it: backup and read agree, the listing not.
        var inner = ffx.Folders[0];
        var shorter = ffx with { Folders = [inner with { Files = [inner.Files[0] with { Data = new byte[50] }] }] };
        card.Whole = new WholeRead(McChange.BuildPs2(new CardContents([shorter], []), Nov27), 1, []);
        Assert.Contains("but can't find it in that backup as it is on the card", await AskedAsync(), StringComparison.Ordinal);

        // As read and listed: found.
        card.Whole = null;
        Assert.StartsWith("Loadout can't keep a backup of it on its own, but the whole card, with it, is backed up", await AskedAsync(), StringComparison.Ordinal);
        Assert.Empty(card.Applied);
    }

    // A save's tree as a card lists it: its files, then each folder in it and what that holds.
    internal static List<SaveTreeEntry> TreeOf(SaveContent save, string below = "") =>
    [
        .. save.Files.Select(file => new SaveTreeEntry(below + file.Name, file.Data.Length)),
        .. save.Folders.SelectMany(folder => (List<SaveTreeEntry>)[new(below + folder.Folder + "/", null), .. TreeOf(folder, below + folder.Folder + "/")]),
    ];

    [Fact]
    public async Task AWholeCardBackupThatLeftTheSaveOutClaimsNothing()
    {
        // PCSX2's folder card with a save Windows refuses, which its whole-card backup leaves out. Its
        // plan offers no third button; were it answered with it all the same, the question asked again claims no backup of it.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var (card, on) = Card(Mcd002, CardKind.Pcsx2Folder, 3000, kh2, ffx);
        card.Rows[FfxFolder] = Row(ffx) with { Problem = "Windows refused it." };
        card.Whole = new WholeRead(McChange.BuildPs2(new CardContents([kh2], []), Nov27), 2, [(Ffx, "Windows refused it.")]);
        on = on with { Read = card.Read() };
        var plan = CardActions.PlanDelete(on, [RowOn(on, FfxFolder)], Titles);
        Assert.Null(plan.Question.Alternate);

        var asked = new List<CardQuestion>();
        var news = await RunAsync(
            backups,
            new DeleteChoice(on, [], [RowOn(on, FfxFolder)]) { ForGoodAsked = plan.Question, BackUpWholeFirst = true },
            question =>
            {
                asked.Add(question);
                Assert.Empty(card.Applied);
                return Task.FromResult<int?>(0);
            });

        var whole = Assert.Single(backups.WholeCards());
        var again = Assert.Single(asked);
        Assert.Equal((plan.Question.Title, true, true, (string?)null), (again.Title, again.Destructive, again.CancelIsDefault, again.Alternate));
        Assert.Equal(
            "Loadout backed up the whole card under WHOLE-CARD BACKUPS: " + CardTexts.WholeCardItemAt(whole.CardName, whole.Made)
                + ", but can't find it in that backup as it is on the card, so no backup of it stays on this PC. Deleting it frees "
                + Row(ffx).Kb.ToString("N0", CultureInfo.InvariantCulture) + " KB.",
            again.Body);

        // Its Delete for good, to a question that claims nothing, deletes it, as the first question's would.
        Assert.Equal("1 save deleted from PCSX2's Mcd002", news.Headline);
        Assert.Equal([FfxFolder], Assert.Single(card.Applied).Select(Folder));
    }

    [Fact]
    public async Task AWholeCardBackupThatDoesntReadBackClaimsNothing()
    {
        // C1: the backup's own read, its file read back from this PC, is what finds the save in it: a file that no longer
        // reads as a card once it was recorded proves nothing, and nothing is deleted on Cancel.
        var backups = Backups();
        var ffx = WithFolder(Save(FfxFolder, Ffx, 412));
        var (card, on) = Card(Mcd001, CardKind.Pcsx2File, 3000, ffx);
        backups.BeforeRecord = file => File.WriteAllBytes(file, [1, 2, 3]);
        var plan = CardActions.PlanDelete(on, [RowOn(on, FfxFolder)], Titles);

        var asked = new List<CardQuestion>();
        await RunAsync(backups, Assert.IsType<DeleteChoice>(plan.Choice(0, false)) with { BackUpWholeFirst = true }, question =>
        {
            asked.Add(question);
            return Task.FromResult<int?>(null);
        });

        var whole = Assert.Single(backups.WholeCards());
        Assert.Equal(
            "Loadout backed up the whole card under WHOLE-CARD BACKUPS: " + CardTexts.WholeCardItemAt(whole.CardName, whole.Made)
                + ", but can't find it in that backup as it is on the card, so no backup of it stays on this PC. Deleting it frees "
                + Row(ffx).Kb.ToString("N0", CultureInfo.InvariantCulture) + " KB.",
            Assert.Single(asked).Body);
        Assert.Empty(card.Applied);
    }

    [Fact]
    public async Task OnlyTheSavesTheWholeCardBackupHoldsAsTheyAreAreNamedAsKept()
    {
        // C1, by content: PCSX2's card changed between the tab's read and the whole-card backup's, which holds another
        // DRAGON QUEST VIII than the one asked about: FINAL FANTASY X alone is named as kept, and DRAGON QUEST VIII as not.
        var backups = Backups();
        var ffx = WithFolder(Save(FfxFolder, Ffx, 412));
        var dq8 = WithFolder(Save(Dq8Folder, Dq8, 96));
        var (card, on) = Card(Mcd001, CardKind.Pcsx2File, 3000, ffx, dq8);
        card.Whole = new WholeRead(McChange.BuildPs2(new CardContents([ffx, WithFolder(Save(Dq8Folder, Dq8, 96, seed: 5))], []), Nov27), 2, []);
        var plan = CardActions.PlanDelete(on, [RowOn(on, FfxFolder), RowOn(on, Dq8Folder)], Titles);

        var asked = new List<CardQuestion>();
        await RunAsync(backups, Assert.IsType<DeleteChoice>(plan.Choice(0, false)) with { BackUpWholeFirst = true }, question =>
        {
            asked.Add(question);
            return Task.FromResult<int?>(null);
        });

        var whole = Assert.Single(backups.WholeCards());
        Assert.Equal(
            "Loadout backed up the whole card under WHOLE-CARD BACKUPS: " + CardTexts.WholeCardItemAt(whole.CardName, whole.Made)
                + ", with FINAL FANTASY X, but can't find DRAGON QUEST VIII in that backup as it is on the card, so no backup of it stays on this PC. Deleting them frees "
                + (Row(ffx).Kb + Row(dq8).Kb).ToString("N0", CultureInfo.InvariantCulture) + " KB.",
            Assert.Single(asked).Body);
        Assert.Empty(card.Applied);
    }

    [Fact]
    public async Task ASaveOnlyListedOnACardImageIsFoundByTheBackupBeingTheImage()
    {
        // C1: OPL's card as only listed gives no hash, nor does a save that doesn't read whole. Its whole-card backup is the
        // card's image byte for byte, so a save that image holds is in it as it is on the card; one it doesn't hold isn't.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (card, on) = Card(OplKh2, CardKind.OplOnHdd, 3000, kh2);
        card.Rows[Kh2Folder] = Row(kh2) with { Problem = "A file of it doesn't read whole." };
        on = on with { Read = card.Read() };
        var plan = CardActions.PlanDelete(on, [RowOn(on, Kh2Folder)], Titles);
        Assert.Null(RowOn(on, Kh2Folder).ContentHash);

        var asked = new List<CardQuestion>();
        await RunAsync(backups, Assert.IsType<DeleteChoice>(plan.Choice(0, false)) with { BackUpWholeFirst = true }, question =>
        {
            asked.Add(question);
            return Task.FromResult<int?>(null);
        });

        var whole = Assert.Single(backups.WholeCards());
        Assert.StartsWith(
            "Loadout can't keep a backup of it on its own, but the whole card, with it, is backed up under WHOLE-CARD BACKUPS: " + CardTexts.WholeCardItemAt(whole.CardName, whole.Made),
            Assert.Single(asked).Body,
            StringComparison.Ordinal);

        // The card's whole read doesn't hold it (it went meanwhile): it isn't claimed.
        _clock.Now = _clock.Now.AddMinutes(1);
        card.Whole = new WholeRead(McChange.BuildPs2(new CardContents([], []), Nov27), 0, []);
        asked.Clear();
        await RunAsync(backups, Assert.IsType<DeleteChoice>(plan.Choice(0, false)) with { BackUpWholeFirst = true }, question =>
        {
            asked.Add(question);
            return Task.FromResult<int?>(null);
        });
        Assert.StartsWith("Loadout backed up the whole card under WHOLE-CARD BACKUPS: ", Assert.Single(asked).Body, StringComparison.Ordinal);

        // A backup file that holds the folder but isn't the card's whole read (another card written over it once kept) isn't
        // the card as it is: it isn't claimed either.
        _clock.Now = _clock.Now.AddMinutes(1);
        card.Whole = null;
        backups.BeforeRecord = file => File.WriteAllBytes(file, McImage.WithEcc(McChange.BuildPs2(new CardContents([Save(Kh2Folder, Kh2, 184, seed: 7)], []), Nov27)));
        asked.Clear();
        await RunAsync(backups, Assert.IsType<DeleteChoice>(plan.Choice(0, false)) with { BackUpWholeFirst = true }, question =>
        {
            asked.Add(question);
            return Task.FromResult<int?>(null);
        });
        Assert.StartsWith("Loadout backed up the whole card under WHOLE-CARD BACKUPS: ", Assert.Single(asked).Body, StringComparison.Ordinal);
        Assert.Empty(card.Applied);
    }

    // H-I1: one save backed up and one for good, in one change, and the connection lost.
    [Theory]
    [InlineData(true, "Backups on this PC has 1 of the 2 saves it was deleting. The connection was lost")]
    [InlineData(false, "The connection was lost")]
    public async Task ADeleteForGoodCutByALostConnectionPromisesNoBackupItHasnt(bool withAnother, string begins)
    {
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = WithFolder(Save(FfxFolder, Ffx, 412));
        foreach (var source in new[] { (Card1, CardKind.Ps2Slot), (OplKh2, CardKind.OplOnHdd) })
        {
            var (card, on) = Card(source.Item1, source.Item2, 3000, kh2, ffx);
            card.FailUnit = (_, _, _) => new LoadoutBayException("Loadout Bay closed the connection.");
            var choice = new DeleteChoice(on, withAnother ? [Row(kh2)] : [], [Row(ffx)])
            {
                ForGoodQuestion = CardTexts.DeleteForGoodQuestion([Ffx], Row(ffx).Kb, holdsFolder: true, []),
            };

            var news = await RunAsync(Backups(), choice, _ => Task.FromResult<int?>(0));

            Assert.StartsWith(begins, news.Detail, StringComparison.Ordinal);
            Assert.Equal(CardCancelKind.DeleteForGood, choice.CancelKind);
            Assert.Equal(CardCancelKind.Delete, new DeleteChoice(on, [Row(kh2)], []).CancelKind);
        }
    }

    [Fact]
    public async Task ASaveWithAFolderInsideIsNeverWrittenAndIsDeletedForGoodOnlyAfterAYes()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = WithFolder(Save(FfxFolder, Ffx, 412));
        var forGood = CardTexts.DeleteForGoodQuestion([Ffx], Row(ffx).Kb, holdsFolder: true, []);

        // Cancel to the "for good" question: only the save backed up first goes.
        var (card, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        var asked = new List<CardQuestion>();
        var news = await RunAsync(
            backups,
            new DeleteChoice(on, [Row(kh2)], [Row(ffx)]) { ForGoodQuestion = forGood },
            question =>
            {
                asked.Add(question);
                Assert.Empty(card.Applied);
                Assert.Single(backups.Of(Kh2Folder, Card1));
                return Task.FromResult<int?>(null);
            });

        Assert.Same(forGood, Assert.Single(asked));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "1 save deleted from memory card 1", "3.1 MB free now. Backups on this PC has it."), news);
        var kh2Backup = Assert.Single(backups.Of(Kh2Folder, Card1));
        Assert.Equal<CardOp>([new DeleteSave(Kh2Folder) { Title = Kh2, BackupFile = kh2Backup.File, ContentHash = kh2Backup.ContentHash }], Assert.Single(card.Applied));
        Assert.Equal([FfxFolder], card.Folders);

        // Its yes: both go in one change, the one with a folder inside with no backup.
        (card, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        news = await RunAsync(backups, new DeleteChoice(on, [Row(kh2)], [Row(ffx)]) { ForGoodQuestion = forGood }, _ => Task.FromResult<int?>(0));
        var free = CardTexts.Kb(3000 + 184 + Row(ffx).Kb);
        Assert.Equal(new CardNews(CardNewsKind.Ok, "2 saves deleted from memory card 1", free + " free now. Backups on this PC has 1 of them."), news);
        Assert.Equal([Kh2Folder, FfxFolder], Assert.Single(card.Applied).Select(Folder));
        Assert.Null(Assert.Single(card.Applied)[1].BackupFile);
        Assert.Empty(card.Folders);
        Assert.Empty(backups.Of(FfxFolder, Card1));

        // Never in a write: Copy to… and Add leave it out.
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2), Row(ffx)], DeleteAfter: false));
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "1 save copied to memory card 2", "It's on memory card 1 as well. FINAL FANTASY X was left out: it holds a folder Loadout doesn't copy."),
            news);
        Assert.Equal([Kh2Folder], Assert.Single(target.Applied).Select(Folder));

        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        news = await RunAsync(backups, new AddChoice(to, [ffx]));
        Assert.Equal(new CardNews(CardNewsKind.Error, "Nothing was added", "FINAL FANTASY X was left out: it holds a folder Loadout doesn't copy."), news);
        Assert.Empty(target.Applied);
    }

    [Fact]
    public async Task FormatBacksUpTheWholeCardFirstAndAsksWhenSavesCantBeRead()
    {
        var backups = Backups();
        var saves = Enumerable.Range(1, 9).Select(n => Save("BASLUS-2000" + n.ToString(CultureInfo.InvariantCulture), "Loadout test " + n.ToString(CultureInfo.InvariantCulture), 8)).ToArray();
        var (card, target) = Card(Card2, CardKind.Ps2Slot, 6100, saves);
        card.Whole = new WholeRead(McChange.BuildPs2(new CardContents(saves[..7], []), Local(2026, 11, 28, 9, 30)), 9, [(Sh2, "Loadout Bay couldn't read it"), (Okami, "Loadout Bay couldn't read it")]);
        var choice = new FormatChoice(target, new FormatVerdict(null, []));

        // Cancel to "Format anyway": nothing is formatted, and the backup of the 7 stays.
        CardQuestion? asked = null;
        var news = await RunAsync(backups, choice, question =>
        {
            asked = question;
            Assert.Empty(card.Formats);
            return Task.FromResult<int?>(null);
        });

        Assert.Equal(new CardNews(CardNewsKind.Warn, "Memory card 2 wasn't formatted", "The 7 saves Loadout could read are in its backup under WHOLE-CARD BACKUPS."), news);
        Assert.NotNull(asked);
        Assert.Equal(
            ("Some saves on memory card 2 can't be read", "Loadout backed up 7 of 9 saves to this PC. These 2 can't be read, so formatting loses them. If the card is damaged, formatting may be the only way to use it again.", "_Format anyway"),
            (asked.Title, asked.Body, asked.Confirm));
        Assert.Equal([Sh2, Okami], asked.Items);
        Assert.Empty(card.Formats);
        var kept = Assert.Single(backups.WholeCards());
        Assert.Equal((WholeCardReason.BeforeFormat, 9, ".ps2"), (kept.Reason, kept.Saves, Path.GetExtension(kept.File)));
        Assert.True(File.Exists(kept.File));

        // Its yes formats the card, the backup made before named to it.
        (card, target) = Card(Card2, CardKind.Ps2Slot, 6100, saves);
        card.Whole = new WholeRead(McChange.BuildPs2(new CardContents(saves[..7], []), Local(2026, 11, 28, 9, 30)), 9, [(Sh2, "Loadout Bay couldn't read it"), (Okami, "Loadout Bay couldn't read it")]);
        _busy.Clear();
        news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])), _ => Task.FromResult<int?>(0));

        Assert.Equal(new CardNews(CardNewsKind.Ok, "Memory card 2 is formatted", "It's empty now. Its backup is under WHOLE-CARD BACKUPS."), news);
        var made = backups.WholeCards().Where(each => each.File != kept.File).ToList();
        Assert.Equal([Assert.Single(made).File], card.Formats);

        // The backup it made first is opened from the news; a format cancelled has no link.
        Assert.Equal(new CardNewsLink(CardNewsLinkKind.OpenBackup, "Open the backup") { File = made[0].File }, _link);
        Assert.Empty(card.Folders);
        // The format has no Cancel: its busy line carries what closing Loadout says then.
        Assert.Contains(
            new CardNews(CardNewsKind.Busy, "Formatting memory card 2", "Leave the card in the PS2, and the PS2 on, until it's done.")
            {
                RailLine = "Formatting a card",
                NoStop = CardTexts.WaitFormatting("memory card 2"),
            },
            _busy);
        Assert.All(_busy.Where(line => line.Headline.StartsWith("Backing up", StringComparison.Ordinal)), line => Assert.Null(line.NoStop));
        Assert.Contains(_busy, line => line.Headline.StartsWith("Backing up memory card 2 · ", StringComparison.Ordinal) && line.Detail == @"To Documents\PS2 Saves\Whole cards.");
    }

    [Fact]
    public async Task WindowsCommonFailuresAreToldInLoadoutsWords()
    {
        // I3: Windows' own text for a card file Loadout may not change, a full disk and a file another program holds becomes a
        // sentence of Loadout's own; Logs keeps Windows' text.
        var backups = Backups();
        var saves = Five();
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, saves);
        (Exception Failure, string Said)[] cases =
        [
            (new UnauthorizedAccessException("Access to the path is denied."), "Windows doesn't let Loadout change PCSX2's Mcd001: it may be read-only or open in another program."),
            (new IOException("There is not enough space on the disk.", unchecked((int)0x80070070)), "The disk that holds PCSX2's Mcd001 is full."),
            (new IOException("The process cannot access the file because it is being used by another process.", unchecked((int)0x80070020)), "Another program has PCSX2's Mcd001 open."),
        ];
        foreach (var (failure, said) in cases)
        {
            var (target, to) = Card(Mcd001, CardKind.Pcsx2File, 6100);
            target.FailUnit = (_, _, _) => failure;
            var news = await RunAsync(backups, Copy(from, to, saves));
            Assert.Equal(new CardNews(CardNewsKind.Error, "Copying stopped", said + " Nothing was copied."), news);
            Assert.Contains(_log.Recent, line => line.Contains(failure.Message, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task FailuresAreToldAsAppendixAsStatuses()
    {
        var backups = Backups();
        var saves = Five();

        // Taken out after 2 of 5 (M14).
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, saves);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (unit, done, current) => unit == 2 ? new CardTakenOutException(done, current) : null;
        var news = await RunAsync(backups, Copy(from, to, saves));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Memory card 2 isn't in the PS2",
                "2 of 5 saves were copied before it was taken out: KINGDOM HEARTS II and FINAL FANTASY X. Put it back and choose Connect again; Loadout then checks the save it was copying."),
            news);

        // Changed since the read (M13).
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (_, _, _) => new CardChangedException("The card's top folder isn't as Loadout read it.");
        news = await RunAsync(backups, Copy(from, to, saves));
        Assert.Equal(new CardNews(CardNewsKind.Warn, "Memory card 2 changed since Loadout read it", "Loadout read it again and changed nothing. Check the saves and try again."), news);

        // Held by PCSX2 or another program now: its own words, the reason the card gave.
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (_, _, _) => new CardChangedException(CardTexts.Pcsx2SlotNow) { Held = true };
        news = await RunAsync(backups, Copy(from, to, saves));
        Assert.Equal(new CardNews(CardNewsKind.Warn, "Memory card 2 wasn't changed", "PCSX2 has it in a slot now, and keeps it open while it runs. Save your game and close PCSX2, then try again."), news);

        // No room mid-way (M15).
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (unit, _, current) => unit == 2 ? new CardNoRoomException(current, 1203, 380) : null;
        news = await RunAsync(backups, Copy(from, to, saves));
        Assert.Equal(new CardNews(CardNewsKind.Error, "There isn't room on memory card 2", "SILENT HILL 2 needs 1.2 MB, and 380 KB is free. It wasn't copied; the 2 saves before it were."), news);

        // The connection lost (M17).
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (unit, _, _) => unit == 1 ? new LoadoutBayException("Loadout Bay closed the connection.") : null;
        news = await RunAsync(backups, Copy(from, to, saves));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Some saves may not be copied",
                "The saves are still on memory card 1. The connection was lost while Loadout was writing FINAL FANTASY X to memory card 2. Choose Connect again: Loadout checks what the card has."),
            news);

        // A status Loadout Bay doesn't name: the news without its code, the log with it.
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (_, _, _) => new LoadoutBayException(CardTexts.CardError(1), -51, new LoadoutBayException("Loadout Bay failed with error -51.", -51));
        news = await RunAsync(backups, Copy(from, to, saves));
        Assert.DoesNotContain("-51", news.Detail, StringComparison.Ordinal);
        Assert.StartsWith("Memory card 2 answered with an error. ", news.Detail, StringComparison.Ordinal);
        Assert.Contains(_log.Recent, line => line == "memory card 2: " + CardTexts.CardError(1) + " (Loadout Bay failed with error -51)");

        // The guard refused (M16).
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (_, _, _) => new BayGuardException(BayPathClass.Never, "FreeMcBoot's menu starts BOOT.ELF from this folder", "refused", -13);
        news = await RunAsync(backups, Copy(from, to, saves));
        Assert.Equal(new CardNews(CardNewsKind.Error, "Loadout keeps this as it is", "FreeMcBoot's menu starts BOOT.ELF from this folder. Nothing changed."), news);

        // OPL's card on the PS2: its own news, and M17's.
        var (opl, oplTo) = Card(OplKh2, CardKind.OplOnHdd, 7910);
        var told = new CardNews(CardNewsKind.Error, "OPL's card for Kingdom Hearts II couldn't be written", "Loadout put it back as it was: it didn't read back as Loadout wrote it.");
        opl.FailUnit = (_, _, _) => new CardWriteFailedException(told);
        Assert.Equal(told, await RunAsync(backups, Copy(from, oplTo, saves)));
        (opl, oplTo) = Card(OplKh2, CardKind.OplOnHdd, 7910);
        opl.FailUnit = (_, _, _) => new LoadoutBayException("Loadout Bay closed the connection.");
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Some saves may not be copied",
                "The saves are still on memory card 1. The connection was lost while Loadout was writing OPL's card for Kingdom Hearts II. Choose Connect again: Loadout checks that card and puts it back as it was if needed."),
            await RunAsync(backups, Copy(from, oplTo, saves)));

        // A drive taken out during its in-place write (M19).
        var (drive, driveTo) = Card(DriveKh2, CardKind.OplOnDrive, 8000, where: "USBSTICK (X:)");
        drive.FailUnit = (_, _, _) => new CardTakenOutException([], DriveKh2.SentenceName);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "USBSTICK (X:) was taken out",
                "Loadout was writing OPL's card for Kingdom Hearts II on USBSTICK (X:). Plug the drive in again, and Loadout puts the card back as it was."),
            await RunAsync(backups, Copy(from, driveTo, saves)));
    }

    [Fact]
    public async Task ADriveTakenOutBeforeAnythingChangedIsToldAsTakenOutAtEachStepOfAJob()
    {
        // A drive card's drive gone before anything was changed is M19 ("Nothing was added before that."), never
        // M13, at each step of a job that meets it: the write, the job's fresh read of its source or of the save a write
        // replaces, a save's read for its backup (Back up, Delete…, Restore…), and the whole card's read and opening for a format.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, kh2);

        // The write, as Add from a file… met it.
        var (drive, on) = DriveCardOf();
        drive.FailUnit = (_, _, _) => DriveGone();
        Assert.Equal(DriveTakenOut("Nothing was added before that. Plug it in again to see its cards."), await RunAsync(backups, new AddChoice(on, [ffx])));

        // The job's fresh read of its source, copying or moving, and of the save a copy replaces on it.
        (drive, on) = DriveCardOf(ffx);
        drive.FailRead = DriveGone;
        Assert.Equal(DriveTakenOut("Nothing was copied before that. Plug it in again to see its cards."), await RunAsync(backups, Copy(on, card2, [ffx])));
        Assert.Equal(
            DriveTakenOut("Nothing was moved before that. Plug it in again to see its cards."),
            await RunAsync(backups, new CopyChoice(new CopyFrom(on, null), card2, [Row(ffx)], DeleteAfter: true)));
        (drive, on) = DriveCardOf(Save(Kh2Folder, Kh2, 184, seed: 3));
        drive.FailRead = DriveGone;
        Assert.Equal(DriveTakenOut("Nothing was copied before that. Plug it in again to see its cards."), await RunAsync(backups, Copy(card2, on, [kh2])));

        // A save's read for its backup: Back up, Delete… and Restore….
        (drive, on) = DriveCardOf(ffx);
        drive.FailRead = DriveGone;
        Assert.Equal(DriveTakenOut("Nothing was backed up before that. Plug it in again to see its cards."), await RunAsync(backups, new BackUpChoice(on, [Row(ffx)])));
        Assert.Equal(DriveTakenOut("Nothing was backed up before that. Plug it in again to see its cards."), await RunAsync(backups, new BackUpWholeChoice(on)));
        Assert.Equal(DriveTakenOut("Nothing was deleted before that. Plug it in again to see its cards."), await RunAsync(backups, new DeleteChoice(on, [Row(ffx)], [])));
        backups.BackUp(Save(FfxFolder, Ffx, 412, seed: 5, saved: Oct12), DriveKh2, null);
        var earlier = Assert.Single(backups.Of(FfxFolder, DriveKh2));
        Assert.Equal(DriveTakenOut("Nothing was restored before that. Plug it in again to see its cards."), await RunAsync(backups, new RestoreChoice(on, earlier)));

        // Format…: the whole card's read for its backup, and the format's own opening of the card.
        var notFormatted = new CardNews(
            CardNewsKind.Error, "USBSTICK (X:) was taken out", "OPL's card for Kingdom Hearts II on USBSTICK (X:) wasn't formatted. Plug the drive in again to see its cards.");
        Assert.Equal(notFormatted, await RunAsync(backups, new FormatChoice(on, new FormatVerdict(null, []))));
        (drive, on) = DriveCardOf(ffx);
        drive.FailFormat = DriveGone;
        Assert.Equal(notFormatted, await RunAsync(backups, new FormatChoice(on, new FormatVerdict(null, []))));

        // The log says the drive was taken out, never naming a folder of this PC.
        Assert.Contains(_log.Recent, line => line == DriveKh2.SentenceName + ": The drive was taken out.");
        Assert.DoesNotContain(_log.Recent, line => line.Contains("Could not find a part of the path", StringComparison.Ordinal));

        (MemCard Card, CardTarget Target) DriveCardOf(params SaveContent[] saves) => Card(DriveKh2, CardKind.OplOnDrive, 8000, "USBSTICK (X:)", saves);
    }

    [Fact]
    public async Task ADrivesCardWhoseDriveWasTakenOutAfterItsReadSaysTheDriveWasTakenOut()
    {
        // Add from a file… to "Bully SE" on X:, its question open while the drive was taken out.
        var backups = Backups();
        var drive = new DriveTarget(Path.Combine(_root, "drive"), "USBSTICK", "FAT32", 16L << 30, 8L << 30, 0x1A2B3C4D, DriveKind.Simulated);
        Directory.CreateDirectory(Path.Combine(drive.Root, "VMC"));
        File.WriteAllBytes(Path.Combine(drive.Root, "VMC", "SLUS_210.05_0.bin"), CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Empty));
        var card = new DriveCard(drive, "SLUS_210.05_0", DriveKh2, _jobs, backups);
        var to = CardActions.Target(card, await card.ReadAsync(CancellationToken.None), [], "USBSTICK (X:)");
        Directory.Move(drive.Root, Path.Combine(_root, "away"));

        var news = await RunAsync(backups, new AddChoice(to, [Save(Kh2Folder, Kh2, 184), Save(FfxFolder, Ffx, 412)]));

        Assert.Equal(DriveTakenOut("Nothing was added before that. Plug it in again to see its cards."), news);
        Assert.Empty(_jobs.OpenFor(DriveKh2));
        Assert.DoesNotContain(_log.Recent, line => line.Contains("Could not find a part of the path", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FormatsFailuresAreTold()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);

        var (card, target) = Card(Card2, CardKind.Ps2Slot, 6100, kh2);
        card.FailFormat = () => new CardTakenOutException([], "memory card 2");
        var news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Memory card 2 isn't in the PS2", "It was taken out while Loadout was formatting it. Put it back and choose Connect again; Loadout then checks it."),
            news);

        // Held by PCSX2 or another program now: its own words, the reason the card gave.
        (card, target) = Card(Card2, CardKind.Ps2Slot, 6100, kh2);
        card.FailFormat = () => new CardChangedException(CardTexts.CardFileOpen) { Held = true };
        news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])));
        Assert.Equal(new CardNews(CardNewsKind.Warn, "Memory card 2 wasn't changed", "Another program, such as PCSX2, has its file open. Close it, then try again."), news);

        (card, target) = Card(Card2, CardKind.Ps2Slot, 6100, kh2);
        card.FailFormat = () => new LoadoutBayException("Loadout Bay closed the connection.");
        news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Memory card 2 may not be formatted",
                "The connection was lost while Loadout was formatting memory card 2. Choose Connect again: Loadout checks what the card has."),
            news);

        (card, target) = Card(Card2, CardKind.Ps2Slot, 6100, kh2);
        card.FailFormat = () => new IOException("Memory card 2 isn't empty after its format; Connect again, and Loadout checks it.");
        news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Memory card 2 may not be formatted",
                "Memory card 2 isn't empty after its format; Connect again, and Loadout checks it. Its backup is under WHOLE-CARD BACKUPS."),
            news);

        // Cancel before the format began: its backup stays, and the card as it was.
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        (card, target) = Card(Card2, CardKind.Ps2Slot, 6100, kh2);
        news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])), ct: cancel.Token);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "Memory card 2 wasn't formatted", "Formatting stopped before it began; nothing changed on it."), news);
        Assert.Empty(card.Formats);

        // F5: Cancel while the format's connection still waits for Loadout Bay's turn: nothing was sent, so it stops there too.
        using var waiting = new CancellationTokenSource();
        (card, target) = Card(Card2, CardKind.Ps2Slot, 6100, kh2);
        card.FailFormat = () =>
        {
            waiting.Cancel();
            return new OperationCanceledException(waiting.Token);
        };
        news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])), ct: waiting.Token);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "Memory card 2 wasn't formatted", "Formatting stopped before it began; nothing changed on it."), news);
        Assert.Empty(card.Formats);
    }

    [Fact]
    public async Task AReplyLostWhileTheCardWasOnlyReadSaysNothingWasChanged()
    {
        // A card that lost its connection before it wrote anything (CardReadLostException: a memory
        // card's look at its top folder, OPL's card's read for its backup) is told with the job's words for an end that changed
        // nothing, never M17's "… was writing … Connect again".
        var backups = Backups();
        var saves = Five();
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, saves);
        static Exception Lost() => new CardReadLostException(new LoadoutBayException("Loadout Bay did not answer within 30 seconds."));

        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (unit, _, _) => unit == 0 ? Lost() : null;
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Nothing was copied", "Loadout couldn't read memory card 2: Loadout Bay did not answer within 30 seconds."),
            await RunAsync(backups, Copy(from, to, saves)));
        Assert.Empty(target.Folders);

        var (opl, oplTo) = Card(OplKh2, CardKind.OplOnHdd, 7910);
        opl.FailUnit = (_, _, _) => Lost();
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Nothing was added", "Loadout couldn't read OPL's card for Kingdom Hearts II: Loadout Bay did not answer within 30 seconds."),
            await RunAsync(backups, new AddChoice(oplTo, [Save(FfxFolder, Ffx, 412)])));

        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (card, format) = Card(Card2, CardKind.Ps2Slot, 6100, kh2);
        card.FailFormat = Lost;
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Memory card 2 wasn't formatted",
                "Loadout couldn't read memory card 2: Loadout Bay did not answer within 30 seconds. Its backup is under WHOLE-CARD BACKUPS."),
            await RunAsync(backups, new FormatChoice(format, new FormatVerdict(null, []))));
    }

    [Fact]
    public async Task AMoveCutAtItsSourceSaysWhereTheSavesAre()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        source.FailUnit = (unit, done, current) => unit == 1 ? new CardTakenOutException(done, current) : null;

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2), Row(ffx)], DeleteAfter: true));

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Memory card 1 isn't in the PS2",
                "They're on memory card 2 now, but Loadout couldn't delete them all from memory card 1. 1 of 2 saves was deleted before it was taken out: KINGDOM HEARTS II. Put it back and choose Connect again; Loadout then checks the save it was deleting."),
            news);
        Assert.Equal([Kh2Folder, FfxFolder], target.Folders);
    }

    // What a job took off a card is told by its folders, for the list to let it go at once: no more than is gone.
    [Fact]
    public async Task WhatAJobTookOffACardIsTold()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var (card, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        await RunAsync(backups, new DeleteChoice(on, [Row(kh2)], []));
        Assert.Equal([(Card1, Kh2Folder)], Told());

        // Cut at the second one; and a delete that failed at its first save took nothing.
        (card, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        card.FailUnit = (unit, done, current) => unit == 1 ? new CardTakenOutException(done, current) : null;
        await RunAsync(backups, new DeleteChoice(on, [Row(kh2), Row(ffx)], []));
        Assert.Equal([(Card1, Kh2Folder)], Told());
        (card, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        card.FailUnit = (_, done, current) => new CardTakenOutException(done, current);
        await RunAsync(backups, new DeleteChoice(on, [Row(kh2), Row(ffx)], []));
        Assert.Empty(Told());

        // A move takes them off its source, a copy off nothing.
        (_, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        var (_, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        await RunAsync(backups, new CopyChoice(new CopyFrom(on, null), to, [Row(kh2), Row(ffx)], DeleteAfter: true));
        Assert.Equal([(Card1, Kh2Folder), (Card1, FfxFolder)], Told());

        // Cut at the second one there too, that one is on its source still.
        (card, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        card.FailUnit = (unit, done, current) => unit == 1 ? new CardTakenOutException(done, current) : null;
        (_, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        await RunAsync(backups, new CopyChoice(new CopyFrom(on, null), to, [Row(kh2), Row(ffx)], DeleteAfter: true));
        Assert.Equal([(Card1, Kh2Folder)], Told());
        (_, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        (_, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        await RunAsync(backups, new CopyChoice(new CopyFrom(on, null), to, [Row(kh2)], DeleteAfter: false));
        Assert.Empty(Told());

        List<(CardSource, string)> Told()
        {
            List<(CardSource, string)> told = [.. _tookOff];
            _tookOff.Clear();
            return told;
        }
    }

    [Fact]
    public async Task ADeleteLeavesOutASaveItCantBackUpNow()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var (card, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        card.ReadProblems[FfxFolder] = "Loadout Bay couldn't read it";

        var news = await RunAsync(backups, new DeleteChoice(on, [Row(kh2), Row(ffx)], []));

        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "1 save deleted from memory card 1",
                "3.1 MB free now. Backups on this PC has it. FINAL FANTASY X was left out: Loadout can't back it up to this PC first: Loadout Bay couldn't read it."),
            news);
        Assert.Equal([FfxFolder], card.Folders);
    }

    [Fact]
    public async Task FormatOfACardOnThisPcBacksUpWhatItHoldsNowNotWhatThePageRead()
    {
        // F1: the page read PCSX2's card empty; a save was added since in PCSX2. The backup holds it.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (card, target) = Card(Mcd001, CardKind.Pcsx2File, 7000);
        card.Saves.Add(kh2);

        var news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])));

        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "PCSX2's Mcd001 is formatted", "It's empty now. Its backup is under WHOLE-CARD BACKUPS."),
            news);
        var kept = Assert.Single(backups.WholeCards());
        Assert.Equal((WholeCardReason.BeforeFormat, 1), (kept.Reason, kept.Saves));
        Assert.Equal(kh2.ContentHash, Assert.Single(CardImage.ReadSaves(File.ReadAllBytes(kept.File), [Kh2Folder])).Save!.ContentHash);
        Assert.Equal([kept.File], card.Formats);

        // Still empty: nothing to back up.
        (card, target) = Card(Mcd001, CardKind.Pcsx2File, 7000);
        news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "PCSX2's Mcd001 is formatted", "It's empty now."), news);
        Assert.Single(backups.WholeCards());
        Assert.Equal([null], card.Formats);
    }

    [Fact]
    public async Task FormatOfAnImageThatIsntACardSaysItsKeptAsAFile()
    {
        // OPL's card the page read as not formatted is kept as it is, a .bin Loadout can't open as a
        // card, so the news doesn't send the user to open it.
        var backups = Backups();
        var (card, target) = Card(OplKh2, CardKind.OplOnHdd, 0);
        var unformatted = new byte[8 << 20];
        Array.Fill(unformatted, (byte)0xFF);
        unformatted[0x100] = 0x5A;
        card.Whole = new WholeRead(unformatted, 0, []);
        target = target with { Read = target.Read with { State = CardState.NotFormatted, Saves = [], Facts = null } };

        var news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])));

        Assert.Equal(new CardNews(CardNewsKind.Ok, "OPL's card for Kingdom Hearts II is formatted", "It's empty now. Its contents are kept as a file under WHOLE-CARD BACKUPS."), news);
        var kept = Assert.Single(backups.WholeCards());
        Assert.Equal((WholeCardReason.BeforeFormat, ".bin"), (kept.Reason, Path.GetExtension(kept.File)));
        Assert.Equal(unformatted, File.ReadAllBytes(kept.File));
        Assert.Equal([kept.File], card.Formats);

        // G15: a card of erased bytes alone, as PCSX2 makes a new card file, holds nothing to keep, as its question says.
        (card, target) = Card(Mcd001, CardKind.Pcsx2File, 0);
        var erased = new byte[unformatted.Length / 512 * 528];
        Array.Fill(erased, (byte)0xFF);
        card.Whole = new WholeRead(erased, 0, []);
        target = target with { Read = target.Read with { State = CardState.NotFormatted, Saves = [], Facts = null } };
        news = await RunAsync(backups, new FormatChoice(target, new FormatVerdict(null, [])));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "PCSX2's Mcd001 is formatted", "It's empty now."), news);
        Assert.Single(backups.WholeCards());
        Assert.Equal([null], card.Formats);
    }

    [Fact]
    public async Task ASourceSaveThatReadsAsNothingIsntASaveLoadoutCanRead()
    {
        // F3: a card's read with neither a save nor a problem.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        source.ReadNothing.Add(FfxFolder);
        var (_, to) = Card(Card2, CardKind.Ps2Slot, 6100);

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2), Row(ffx)], DeleteAfter: false));

        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "1 save copied to memory card 2", "It's on memory card 1 as well. FINAL FANTASY X was left out: it isn't a PS2 save Loadout can read."),
            news);
    }

    [Fact]
    public async Task AChoiceThatChangesACardThatCantTakeSavesIsRefused()
    {
        // F5: the runner's own guard (C13-12), whatever the App builds.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        const string Off = "Loadout only reads memory card 2: it can't tell this PS2 from another, so it couldn't undo a change cut short.";
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, kh2);
        var off = to with { CantTake = Off };

        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new CopyChoice(new CopyFrom(from, null), off, [Row(kh2)], DeleteAfter: false)));
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new AddChoice(off, [Save(Kh2Folder, Kh2, 184, seed: 1)])));
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new DeleteChoice(off, [Row(kh2)], [])));
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 2), Card2, null);
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new RestoreChoice(off, Assert.Single(backups.Of(Kh2Folder, Card2)))));
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new CopyChoice(new CopyFrom(off, null), from, [Row(kh2)], DeleteAfter: true)));
        Assert.Empty(target.Applied);

        // Copying from it only reads it; a card that isn't formatted can't take saves, yet is formatted.
        var (copied, card1) = Card(Card1, CardKind.Ps2Slot, 3000);
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(backups, new CopyChoice(new CopyFrom(off, null), card1, [Row(kh2)], DeleteAfter: false))).Kind);
        Assert.Single(copied.Applied);
        var (blank, unformatted) = Card(Card2, CardKind.Ps2Slot, 0);
        unformatted = unformatted with { Read = unformatted.Read with { State = CardState.NotFormatted, Saves = [], Facts = null }, CantTake = "Memory card 2 isn't formatted. Format it to keep PS2 saves on it." };
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "Memory card 2 is formatted", "It's empty now."),
            await RunAsync(backups, new FormatChoice(unformatted, new FormatVerdict(null, []))));
        Assert.Equal([null], blank.Formats);
    }

    [Fact]
    public void ACardsSlotIsToldByItsKey()
    {
        // F6: one rule, null when it can't tell.
        var noKey = new CardSource(CardSourceKind.Unknown, string.Empty, "Memory card 2", "Memory card 2", "memory card 2");
        Assert.Equal<int?>([0, 1, null, null, null], [Card1.Slot, Card2.Slot, OplKh2.Slot, noKey.Slot, CardSource.Unknown.Slot]);
    }

    [Fact]
    public async Task ReplacesOnAMemoryCardGoInTheRoomEachLeaves()
    {
        // F7: a replace that shrinks its save goes before one that grows its own, so both fit; one that can't fit at its
        // turn is left out with M15's words, its save there untouched.
        var backups = Backups();
        var ffx = Save(FfxFolder, Ffx, 600, seed: 1);
        var sh2 = Save(Sh2Folder, Sh2, 100, seed: 1);
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, ffx, sh2);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 50, Save(FfxFolder, Ffx, 412), Save(Sh2Folder, Sh2, 300));

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(ffx), Row(sh2)], DeleteAfter: false));

        Assert.Equal(new CardNews(CardNewsKind.Ok, "2 saves copied to memory card 2", "They're on memory card 1 as well."), news);
        Assert.Equal([Sh2Folder, Sh2Folder, FfxFolder, FfxFolder], Assert.Single(target.Applied).Select(Folder));

        var big = Save(FfxFolder, Ffx, 900, seed: 2);
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, big, sh2);
        var there = Save(FfxFolder, Ffx, 412, seed: 3);
        (target, to) = Card(Card2, CardKind.Ps2Slot, 0, there, Save(Sh2Folder, Sh2, 300));
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(big), Row(sh2)], DeleteAfter: false));

        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "1 save copied to memory card 2",
                "It's on memory card 1 as well. FINAL FANTASY X needs 901 KB, and 612 KB is free. It wasn't copied."),
            news);
        Assert.Equal([Sh2Folder, Sh2Folder], Assert.Single(target.Applied).Select(Folder));
        Assert.Equal(there.ContentHash, target.Saves.Single(save => save.Folder == FfxFolder).ContentHash);

        // The save left out for room isn't backed up either.
        Assert.DoesNotContain(backups.Of(FfxFolder, Card2), backup => backup.ContentHash == there.ContentHash);
    }

    [Fact]
    public async Task ASaveTheSameOnTheTargetIsToldAsThereAlready()
    {
        // F8: the plan called it a replace (only listed there); the card holds it the same.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, ffx);

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2), Row(ffx)], DeleteAfter: false));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "1 save copied to memory card 2", "It's on memory card 1 as well. 1 was there already, the same."), news);
        Assert.Equal([Kh2Folder], Assert.Single(target.Applied).Select(Folder));

        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, ffx);
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(ffx)], DeleteAfter: false));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "Nothing to copy to memory card 2", "It's on memory card 2 already, the same."), news);
        Assert.Empty(target.Applied);

        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, ffx);
        news = await RunAsync(backups, new AddChoice(to, [kh2, ffx]));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "1 save added to memory card 2", "You'll see it in the PS2's memory card browser. 1 was there already, the same."), news);
    }

    [Fact]
    public async Task RestoreRefusesASaveThereItCantDeleteOrBackUp()
    {
        // F10: Restore's own refusals, each changing nothing.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 5, saved: Oct12), Card1, null);
        var record = Assert.Single(backups.Of(Kh2Folder, Card1));

        var (card, target) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        card.Rows[Kh2Folder] = Row(kh2) with { Problem = CardTexts.NameUnread, CanDelete = false };
        var news = await RunAsync(backups, new RestoreChoice(target with { Read = card.Read() }, record));
        Assert.Equal(new CardNews(CardNewsKind.Error, "Nothing was restored", "Loadout can't delete KINGDOM HEARTS II: its name is one Loadout can't read."), news);
        Assert.Empty(card.Applied);

        (card, target) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        card.Rows[Kh2Folder] = Row(WithFolder(kh2));
        news = await RunAsync(backups, new RestoreChoice(target with { Read = card.Read() }, record));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Nothing was restored", "KINGDOM HEARTS II was left out: the one there can't be backed up first."),
            news);
        Assert.Empty(card.Applied);

        (card, target) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        card.ReadProblems[Kh2Folder] = "Loadout Bay couldn't read it";
        news = await RunAsync(backups, new RestoreChoice(target, record));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Nothing was restored", "KINGDOM HEARTS II was left out: the one there can't be backed up first."),
            news);
        Assert.Empty(card.Applied);
        Assert.Single(backups.Of(Kh2Folder, Card1));

        // The card's file held by another program says so, in Loadout's words.
        (card, target) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        card.ReadProblems[Kh2Folder] = "Another program has memory card 1 open.";
        card.CardFails = true;
        news = await RunAsync(backups, new RestoreChoice(target, record));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Nothing was restored", "KINGDOM HEARTS II was left out: another program has memory card 1 open, so the one there can't be backed up first."),
            news);

        // A failure Loadout has no words for is said plainly, Windows' own words going to Logs.
        (card, target) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        card.ReadProblems[Kh2Folder] = "Loadout couldn't read memory card 1";
        card.CardFails = true;
        card.WindowsSaid = "The device is not ready.";
        news = await RunAsync(backups, new RestoreChoice(target, record));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Nothing was restored", "KINGDOM HEARTS II was left out: Loadout couldn't read memory card 1, so the one there can't be backed up first."),
            news);
        Assert.Contains("memory card 1: The device is not ready.", _log.Recent);
        Assert.Empty(card.Applied);
    }

    [Fact]
    public async Task ACancelledMoveToACardImageMovesNothing()
    {
        // F10: a card image is cancelled only before its one write, so nothing was written, nor deleted at the source.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);
        using var cancel = new CancellationTokenSource();
        var (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        source.AfterRead = folder =>
        {
            if (folder == FfxFolder)
            {
                cancel.Cancel();
            }
        };
        var (image, to) = Card(OplKh2, CardKind.OplOnHdd, 7910);
        image.OneWrite = true;

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2), Row(ffx)], DeleteAfter: true), ct: cancel.Token);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "Moving stopped", "Nothing was moved."), news);
        Assert.Empty(image.Saves);
        Assert.Empty(source.Applied);
        Assert.Equal([Kh2Folder, FfxFolder], source.Folders);
    }

    [Fact]
    public async Task ACardGoneOrALostConnectionIsntLookedAtAgain()
    {
        // F10: C13-6's look is skipped when the card can't be reached; the next Connect checks it.
        var backups = Backups();
        var old = Save(FfxFolder, Ffx, 412, saved: Oct12);
        var (card, to) = Card(Card2, CardKind.Ps2Slot, 6100, old);
        card.FailUnit = (_, done, current) =>
        {
            card.Saves.Clear();
            return new CardTakenOutException(done, current);
        };
        var news = await RunAsync(backups, new AddChoice(to, [Save(FfxFolder, Ffx, 412, seed: 3)]));
        Assert.Equal(
            new CardNews(CardNewsKind.Error, "Memory card 2 isn't in the PS2", "It was taken out while Loadout was adding FINAL FANTASY X. Put it back and choose Connect again; Loadout then checks that save."),
            news);
        Assert.Equal(0, card.Looks);

        (card, to) = Card(Card2, CardKind.Ps2Slot, 6100, old);
        card.FailUnit = (_, _, _) =>
        {
            card.Saves.Clear();
            return new LoadoutBayException("Loadout Bay closed the connection.");
        };
        news = await RunAsync(backups, new AddChoice(to, [Save(FfxFolder, Ffx, 412, seed: 3)]));
        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Some saves may not be added",
                "Their files are still on this PC. The connection was lost while Loadout was writing FINAL FANTASY X to memory card 2. Choose Connect again: Loadout checks what the card has."),
            news);
        Assert.Equal(0, card.Looks);
    }

    [Fact]
    public async Task AChoiceNoPlanMakesIsAMisuse()
    {
        // F10: refused with ArgumentException, nothing changed.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        backups.BackUp(kh2, Card1, null);
        var (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        var whole = new CardTarget(new MemCard(Card1, CardKind.WholeBackup, _events), source.Read(), "Memory card 1", CardTexts.WholeBackup, []);

        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new CopyChoice(new CopyFrom(null, backups), to, [Row(kh2) with { ContentHash = kh2.ContentHash }], DeleteAfter: true)));
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new CopyChoice(new CopyFrom(whole, null), to, [Row(kh2)], DeleteAfter: true)));
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new CopyChoice(new CopyFrom(from, null), from, [Row(kh2)], DeleteAfter: false)));
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new FormatChoice(from, new FormatVerdict("Loadout never formats a card that starts the PS2.", []))));
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new RestoreChoice(to, Assert.Single(backups.Of(Kh2Folder, Card1)))));

        // Put them back with one save's backup from another card among them.
        var ffx = Save(FfxFolder, Ffx, 412);
        backups.BackUp(ffx, Card2, null);
        await Assert.ThrowsAsync<ArgumentException>(
            () => RunAsync(backups, new PutBackChoice(to, [Assert.Single(backups.Of(FfxFolder, Card2)), Assert.Single(backups.Of(Kh2Folder, Card1))])));
        Assert.Empty(source.Applied);
        Assert.Empty(source.Formats);
        Assert.Empty(target.Applied);
    }

    [Fact]
    public async Task CancelTellsTheSavesDone()
    {
        var backups = Backups();
        var saves = Five();
        using var cancel = new CancellationTokenSource();

        var (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, saves);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (unit, _, _) =>
        {
            if (unit == 2)
            {
                cancel.Cancel();
            }

            return null;
        };
        var news = await RunAsync(backups, Copy(from, to, saves), ct: cancel.Token);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "Copying stopped", "2 of 5 saves were copied: KINGDOM HEARTS II and FINAL FANTASY X."), news);
        Assert.Equal([Kh2Folder, FfxFolder], target.Folders);
        Assert.Empty(source.Applied);

        // Moving: the saves done are deleted at the source.
        using var again = new CancellationTokenSource();
        (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, saves);
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (unit, _, _) =>
        {
            if (unit == 2)
            {
                again.Cancel();
            }

            return null;
        };
        news = await RunAsync(backups, Copy(from, to, saves) with { DeleteAfter = true }, ct: again.Token);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "Moving stopped", "2 of 5 saves were moved: KINGDOM HEARTS II and FINAL FANTASY X."), news);
        Assert.Equal([Kh2Folder, FfxFolder], Assert.Single(source.Applied).Select(Folder));
        Assert.Equal([Sh2Folder, Dq8Folder, OkamiFolder], source.Folders);

        // Cancelled as the second save ended, before the card took up the third: the second is done, read back as written.
        using var late = new CancellationTokenSource();
        (source, from) = Card(Card1, CardKind.Ps2Slot, 3000, saves);
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.AfterUnit = unit =>
        {
            if (unit == 1)
            {
                late.Cancel();
            }
        };
        news = await RunAsync(backups, Copy(from, to, saves) with { DeleteAfter = true }, ct: late.Token);

        Assert.Equal(new CardNews(CardNewsKind.Warn, "Moving stopped", "2 of 5 saves were moved: KINGDOM HEARTS II and FINAL FANTASY X."), news);
        Assert.Equal([Kh2Folder, FfxFolder], Assert.Single(source.Applied).Select(Folder));
    }

    [Fact]
    public async Task AReplaceThatFailsOrIsCancelledNamesTheSaveItReplaced()
    {
        // C13-6: the card read again finds neither the save replaced nor its replacement.
        var backups = Backups();
        var old = Save(FfxFolder, Ffx, 412, saved: Oct12);
        var (card, to) = Card(Card2, CardKind.Ps2Slot, 6100, old);
        card.FailUnit = (_, _, _) =>
        {
            card.Saves.Clear();
            return new IOException("Loadout Bay couldn't write FINAL FANTASY X.");
        };

        var news = await RunAsync(backups, new AddChoice(to, [Save(FfxFolder, Ffx, 412, seed: 3)]));

        Assert.Equal(
            new CardNews(
                CardNewsKind.Error,
                "Adding stopped",
                "Loadout Bay couldn't write FINAL FANTASY X. Nothing was added. FINAL FANTASY X isn't on memory card 2 now. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back."),
            news);

        using var cancel = new CancellationTokenSource();
        (card, to) = Card(Card2, CardKind.Ps2Slot, 6100, old);
        card.FailUnit = (_, _, _) =>
        {
            card.Saves.Clear();
            cancel.Cancel();
            return null;
        };
        news = await RunAsync(backups, new AddChoice(to, [Save(FfxFolder, Ffx, 412, seed: 3)]), ct: cancel.Token);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "Adding stopped",
                "Nothing was added. FINAL FANTASY X isn't on memory card 2 now. The save it replaced is backed up on this PC, saved 12 Oct 2026, 19:02; Restore… puts it back."),
            news);
    }

    [Fact]
    public async Task ASaveWhoseReplacedSaveCantBeBackedUpIsLeftOut()
    {
        // C13-5 as it runs: the plan knew the target's save only as listed.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412, seed: 1);
        var sh2 = Save(Sh2Folder, Sh2, 300, seed: 1);
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx, sh2);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, Save(FfxFolder, Ffx, 412), Save(Sh2Folder, Sh2, 300));
        target.ReadProblems[FfxFolder] = "Loadout Bay couldn't read it";
        target.Rows[Sh2Folder] = Row(target.Saves[1]) with { CanDelete = false };
        to = to with { Read = target.Read() };

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2), Row(ffx), Row(sh2)], DeleteAfter: false));

        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "1 save copied to memory card 2",
                "It's on memory card 1 as well. FINAL FANTASY X was left out: the one there can't be backed up first. SILENT HILL 2 was left out: the one there can't be backed up first."),
            news);
        var written = Assert.IsType<WriteSave>(Assert.Single(Assert.Single(target.Applied)));
        Assert.Equal((Kh2Folder, Kh2), (written.Save.Folder, written.Title));
        Assert.Empty(backups.Of(FfxFolder, Card2));

        // The card's own read failing for a reason Loadout has no words for: plainly, Windows' to Logs.
        (target, to) = Card(Card2, CardKind.Ps2Slot, 6100, Save(FfxFolder, Ffx, 412));
        target.ReadProblems[FfxFolder] = "Loadout couldn't read memory card 2";
        target.CardFails = true;
        target.WindowsSaid = "The semaphore timeout period has expired.";
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(ffx)], DeleteAfter: false));
        Assert.EndsWith("FINAL FANTASY X was left out: Loadout couldn't read memory card 2, so the one there can't be backed up first.", news.Detail, StringComparison.Ordinal);
        Assert.Contains("memory card 2: The semaphore timeout period has expired.", _log.Recent);
    }

    [Fact]
    public async Task ASaveLoadoutCantDeleteIsNeverSentToTheCard()
    {
        // C13-14.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (card, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        var row = Row(kh2) with { Problem = CardTexts.NameUnread, CanDelete = false };

        var news = await RunAsync(backups, new DeleteChoice(on, [], [row]));

        Assert.Equal(new CardNews(CardNewsKind.Error, "Nothing was deleted", "Loadout can't delete KINGDOM HEARTS II: its name is one Loadout can't read."), news);
        Assert.Empty(card.Applied);

        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        news = await RunAsync(backups, new CopyChoice(new CopyFrom(on, null), to, [Row(kh2) with { CanDelete = false }], DeleteAfter: true));
        Assert.Equal(new CardNews(CardNewsKind.Error, "Nothing was moved", "Loadout can't delete KINGDOM HEARTS II."), news);
        Assert.Empty(target.Applied);
        Assert.Empty(card.Applied);
    }

    [Fact]
    public async Task BackUpTellsASaveWithAProblemInTheAutomaticBackupsWords()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = WithFolder(Save(FfxFolder, Ffx, 412));
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);

        var news = await RunAsync(backups, new BackUpChoice(from, [Row(kh2), Row(ffx)]));

        Assert.Equal(new CardNews(CardNewsKind.Warn, "1 save couldn't be backed up", "FINAL FANTASY X on memory card 1: it holds a folder Loadout doesn't copy. The others are."), news);
        Assert.Equal(kh2.ContentHash, Assert.Single(backups.Of(Kh2Folder, Card1)).ContentHash);

        news = await RunAsync(backups, new BackUpChoice(from, [Row(kh2)]));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "Already backed up", "KINGDOM HEARTS II hasn't changed since its backup of 27 Nov 2026, 14:05."), news);

        var sh2 = Save(Sh2Folder, Sh2, 300);
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, sh2);
        news = await RunAsync(backups, new BackUpChoice(from, [Row(kh2), Row(sh2)]));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "2 saves backed up", @"In Documents\PS2 Saves. Backups on this PC lists them."), news);
        Assert.Single(backups.Of(Kh2Folder, Card1));
        Assert.Single(backups.Of(Sh2Folder, Card1));

        news = await RunAsync(backups, new BackUpChoice(from, [Row(kh2), Row(sh2)]));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "Already backed up", "They haven't changed since their last backups."), news);
    }

    [Fact]
    public async Task BackUpKeepsASaveKnownIncompleteApartMarked()
    {
        // What a copy cut short left, kept, is backed up marked as it may be incomplete,
        // never the save's first backup, so nothing is left out silently, and the news says so.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var sh2 = Save(Sh2Folder, Sh2, 300);
        backups.MarkIncomplete(kh2);
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, sh2);

        var news = await RunAsync(backups, new BackUpChoice(from, [Row(kh2), Row(sh2)]));

        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "2 saves backed up", @"In Documents\PS2 Saves. Backups on this PC lists them. KINGDOM HEARTS II may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can."),
            news);
        var marked = Assert.Single(backups.Of(Kh2Folder, Card1));
        Assert.Equal((true, false), (marked.Incomplete, marked.IsFirst));
        Assert.Single(backups.Of(Sh2Folder, Card1));

        // Backed up again, unchanged, alone: said once more, of it.
        news = await RunAsync(backups, new BackUpChoice(from, [Row(kh2)]));
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "Already backed up", "KINGDOM HEARTS II hasn't changed since its backup of 27 Nov 2026, 14:05. It may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can."),
            news);
        Assert.Single(backups.Of(Kh2Folder, Card1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WritingAPcsx2CardSaysToLeavePcsx2ClosedOnlyWhileItIs(bool running)
    {
        // While PCSX2 runs, a card it has in no slot is written, so the
        // busy line says to leave that card out of its slots, not to leave PCSX2 closed; a format's too.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        var (_, to) = Card(Mcd001, CardKind.Pcsx2File, 7000);
        var line = running ? "Leave this card out of PCSX2's slots until it's done." : "Leave PCSX2 closed until it's done.";
        _pcsx2Running = running;

        await RunAsync(backups, Copy(from, to, [kh2]));
        Assert.Contains(_busy, told => told.Headline == "Writing PCSX2's Mcd001" && told.Detail == line);

        var (_, card) = Card(Mcd001, CardKind.Pcsx2File, 7000, kh2);
        await RunAsync(backups, new FormatChoice(card, new FormatVerdict(null, [])));
        Assert.Contains(_busy, told => told.Headline == "Formatting PCSX2's Mcd001" && told.Detail == line);
    }

    [Fact]
    public async Task NoPutItBackAfterDeletingASaveKnownIncomplete()
    {
        // Restore… never offers a backup of a save known to be incomplete, so its delete
        // leaves no Put it back link, which would lead nowhere.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        backups.MarkIncomplete(kh2);
        var (card, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);

        var news = await RunAsync(backups, new DeleteChoice(from, [Row(kh2)], []));

        Assert.Equal("1 save deleted from memory card 1", news.Headline);
        Assert.Null(_link);
        Assert.Equal([Kh2Folder], Assert.Single(card.Applied).Select(Folder));
        Assert.True(Assert.Single(backups.Of(Kh2Folder, Card1)).Incomplete);
    }

    [Fact]
    public async Task ACopyFromAWholeCardBackupNeverWritesASaveKnownIncomplete()
    {
        // A whole-card backup made after a Keep holds what a cut copy
        // left; Copy to… from it leaves that save out, as Restore… refuses its backup.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var sh2 = Save(Sh2Folder, Sh2, 300);
        backups.MarkIncomplete(kh2);
        var (_, whole) = Card(Card1, CardKind.WholeBackup, 0, kh2, sh2);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(whole, null), to, [RowOn(whole, Kh2Folder), RowOn(whole, Sh2Folder)], DeleteAfter: false));

        Assert.Equal([Sh2Folder], target.Folders);
        Assert.Contains("KINGDOM HEARTS II was left out: it may be incomplete, as a copy to a memory card didn't finish.", news.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task BackUpTheWholeCardKeepsItUnderOnThisPc()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var (card, target) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);

        var news = await RunAsync(backups, new BackUpWholeChoice(target));

        var kept = Assert.Single(backups.WholeCards());
        Assert.Equal((WholeCardReason.Asked, 1), (kept.Reason, kept.Saves));
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "Memory card 1 is backed up", "Its backup is under WHOLE-CARD BACKUPS: " + CardTexts.WholeCardItemAt(kept.CardName, kept.Made) + "."),
            news);

        // Saves it couldn't read are told, and the card is kept without them.
        card.Whole = new WholeRead(McChange.BuildPs2(new CardContents([kh2], []), Local(2026, 11, 28, 9, 30)), 2, [(Ffx, "Loadout Bay couldn't read it")]);
        _clock.Now = _clock.Now.AddMinutes(1);
        news = await RunAsync(backups, new BackUpWholeChoice(target));
        var second = backups.WholeCards().Single(each => each.File != kept.File);
        Assert.Equal(
            new CardNews(
                CardNewsKind.Warn,
                "1 save couldn't be backed up",
                "FINAL FANTASY X on memory card 1: Loadout Bay couldn't read it. The others are. Its backup is under WHOLE-CARD BACKUPS: " + CardTexts.WholeCardItemAt(second.CardName, second.Made) + "."),
            news);
    }

    [Fact]
    public async Task ACopyFromBackupsOnThisPcWritesTheNewestBackup()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        backups.BackUp(kh2, Card1, null);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(null, backups), to, [Row(kh2) with { ContentHash = kh2.ContentHash }], DeleteAfter: false));

        Assert.Equal(new CardNews(CardNewsKind.Ok, "1 save copied to memory card 2", string.Empty), news);
        Assert.Equal(kh2.ContentHash, Assert.Single(target.Saves).ContentHash);
    }

    [Fact]
    public async Task ACopyFromBackupsOnThisPcNeverWritesASaveKnownIncomplete()
    {
        // A save whose backups are all of a part a cut copy left is left out.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        backups.MarkIncomplete(kh2);
        backups.BackUp(kh2, Card1, null);
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);

        var news = await RunAsync(backups, new CopyChoice(new CopyFrom(null, backups), to, [Row(kh2) with { ContentHash = kh2.ContentHash }], DeleteAfter: false));

        Assert.Contains("it may be incomplete, as a copy to a memory card didn't finish", news.Detail, StringComparison.Ordinal);
        Assert.Empty(target.Saves);
    }

    [Fact]
    public async Task ProgressGivesTheRailLines()
    {
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var ffx = Save(FfxFolder, Ffx, 412);

        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        var (_, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2), Row(ffx)], DeleteAfter: false));
        Assert.Contains(new CardNews(CardNewsKind.Busy, "Copying to memory card 2 · 1 of 2", "KINGDOM HEARTS II. " + StayCard2) { RailLine = "Copying 1 of 2" }, _busy);
        Assert.Contains(new CardNews(CardNewsKind.Busy, "Copying to memory card 2 · 2 of 2", "FINAL FANTASY X. " + StayCard2) { RailLine = "Copying 2 of 2" }, _busy);

        _busy.Clear();
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        (_, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), to, [Row(kh2), Row(ffx)], DeleteAfter: true));
        Assert.Equal(
            ["Moving 1 of 2", "Moving 2 of 2", "Deleting 1 of 2", "Deleting 2 of 2"],
            _busy.Select(line => line.RailLine).OfType<string>().Distinct());

        _busy.Clear();
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, kh2, ffx);
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910);
        await RunAsync(backups, new CopyChoice(new CopyFrom(from, null), opl, [Row(kh2)], DeleteAfter: false));
        Assert.Contains(
            new CardNews(CardNewsKind.Busy, "Writing OPL's card for Kingdom Hearts II", "On the PS2's hard disk. Leave the PS2 on until it's done.")
            {
                RailLine = "Writing a card",
                NoStop = CardTexts.WaitWriting("OPL's card for Kingdom Hearts II"),
            },
            _busy);

        _busy.Clear();
        await RunAsync(backups, new BackUpChoice(from, [Row(kh2), Row(ffx)]));
        Assert.Contains(new CardNews(CardNewsKind.Busy, "Backing up 2 saves", @"From memory card 1 to Documents\PS2 Saves.") { RailLine = "Backing up 1 of 2" }, _busy);

        _busy.Clear();
        var (_, on) = Card(Card1, CardKind.Ps2Slot, 3000, kh2);
        await RunAsync(backups, new DeleteChoice(on, [Row(kh2)], []));
        Assert.Contains(
            new CardNews(CardNewsKind.Busy, "Deleting from memory card 1 · 1 of 1", "Each is backed up to this PC first. Leave memory card 1 in the PS2, and the PS2 on, until it's done.")
            {
                RailLine = "Deleting 1 of 1",
            },
            _busy);
    }

    [Fact]
    public async Task LeavingARecordThatWaitsClosesItAndChangesNothing()
    {
        // C13-13: its backups may be deleted again once it is left.
        var backups = Backups();
        var kh2 = Save(Kh2Folder, Kh2, 184);
        var file = backups.BackUp(kh2, Card1, null).File;
        var job = _jobs.Open(
            new CardJobRecord(0, CardJobKind.DeleteRealCard, Card1, string.Empty, Kh2Folder, Kh2, false, null, null, file, [("icon.sys", 964)], [Kh2Folder], Local(2026, 11, 27, 14, 5)),
            null,
            null);
        Assert.Throws<SaveBackupException>(() => backups.Delete(backups.AllSaves()));

        var news = await RunAsync(backups, new LeaveRecordChoice(job));

        Assert.Equal(new CardNews(CardNewsKind.Ok, "KINGDOM HEARTS II on memory card 1 is left as it is", "Loadout no longer checks the change that didn't finish."), news);
        Assert.Empty(_jobs.OpenFor(Card1));
        Assert.True(File.Exists(file));
        backups.Delete(backups.AllSaves());
        Assert.Empty(backups.AllSaves());
    }

    [Fact]
    public async Task UsingADriveCardAsItIsGoesThroughTheDriveCard()
    {
        // C13-4, by the card's type: another card's way out isn't this one's.
        var backups = Backups();
        var drive = new DriveTarget(Path.Combine(_root, "drive"), "USBSTICK", "FAT32", 16L << 30, 8L << 30, 0x1A2B3C4D, DriveKind.Simulated);
        Directory.CreateDirectory(Path.Combine(drive.Root, "VMC"));
        var image = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Empty);
        File.WriteAllBytes(Path.Combine(drive.Root, "VMC", "SLUS_210.05_0.bin"), image);
        var job = _jobs.Open(
            new CardJobRecord(0, CardJobKind.WriteDrive, DriveKh2, "SLUS_210.05_0", string.Empty, string.Empty, false, null, null, null, [], [], Local(2026, 11, 27, 14, 5)),
            image,
            null);
        var card = new DriveCard(drive, "SLUS_210.05_0", DriveKh2, _jobs, backups);
        var target = new CardTarget(card, await card.ReadAsync(CancellationToken.None), "Kingdom Hearts II · only read", CardTexts.DriveNotPutRight, []) { Drive = "USBSTICK (X:)" };

        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        var news = await RunAsync(backups, new AbandonChoice(target, job), ct: cancel.Token);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Ok,
                "OPL's card for Kingdom Hearts II on USBSTICK (X:) is used as it is now",
                "Loadout leaves it as it is and no longer checks the change that didn't finish. Its backup from before that change, of 27 Nov 2026, 14:05, is under WHOLE-CARD BACKUPS."),
            news);
        Assert.Empty(_jobs.OpenFor(DriveKh2));

        var (_, other) = Card(OplKh2, CardKind.OplOnHdd, 7910);
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new AbandonChoice(other, job)));
    }

    [Fact]
    public async Task UsingOplsCardOnTheHardDiskAsItIsGoesThroughItsCard()
    {
        // 13d: OPL's card on the PS2's hard disk, by its own way out, which changes only this PC: no connection, no Cancel.
        var backups = Backups();
        var image = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Empty);
        CardJobRecord Open(CardJobKind kind, CardSource source) => _jobs.Open(
            new CardJobRecord(0, kind, source, "SLUS_210.05_0", string.Empty, string.Empty, false, null, null, null, [], [], Local(2026, 11, 27, 14, 5)),
            image,
            null);
        CardTarget Target(SaveBackups with)
        {
            var card = new OplHddCard(_ => throw new InvalidOperationException("Leaving a change needs no connection."), "hdd0:+OPL/VMC", "SLUS_210.05_0", OplKh2, _jobs, with);
            return new CardTarget(card, new CardRead(CardState.Ready, 7000, 8000, [], null, CardTexts.DriveNotPutRight, null), "Kingdom Hearts II · only read", CardTexts.DriveNotPutRight, []);
        }

        var job = Open(CardJobKind.WriteOplHdd, OplKh2);
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        var news = await RunAsync(backups, new AbandonChoice(Target(backups), job), ct: cancel.Token);

        Assert.Equal(
            new CardNews(
                CardNewsKind.Ok,
                "OPL's card for Kingdom Hearts II is used as it is now",
                "Loadout leaves it as it is and no longer checks the change that didn't finish. Its backup from before that change, of 27 Nov 2026, 14:05, is under WHOLE-CARD BACKUPS."),
            news);
        Assert.Empty(_jobs.OpenFor(OplKh2));
        Assert.Equal(WholeCardReason.CutChange, Assert.Single(backups.WholeCards()).Reason);

        // Its backup can't be kept in the saves folder: the card is still only read, its record kept.
        job = Open(CardJobKind.WriteOplHdd, OplKh2);
        var blocked = Path.Combine(_root, "blocked");
        File.WriteAllText(blocked, "not a folder");
        var nowhere = Backups(Path.Combine(blocked, "PS2 Saves"));
        news = await RunAsync(nowhere, new AbandonChoice(Target(nowhere), job));
        Assert.Equal((CardNewsKind.Error, "OPL's card for Kingdom Hearts II is still only read"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout couldn't keep its backup from before the change on this PC: ", news.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". Check the saves backups folder in Settings.", news.Detail, StringComparison.Ordinal);
        Assert.Equal(job.Id, Assert.Single(_jobs.OpenFor(OplKh2)).Id);
        Assert.True(File.Exists(job.BackupFile));

        // A drive card's write isn't this card's to leave.
        var drive = Open(CardJobKind.WriteDrive, DriveKh2);
        await Assert.ThrowsAsync<ArgumentException>(() => RunAsync(backups, new AbandonChoice(Target(backups), drive)));
        Assert.Single(_jobs.OpenFor(DriveKh2));
    }

    [Fact]
    public async Task DeletingBackupsSaysWhatWasDeleted()
    {
        var backups = Backups();
        backups.BackUp(Save(Kh2Folder, Kh2, 184), Card1, null);
        backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 2, saved: Oct12), Card1, null);

        var news = await RunAsync(backups, new DeleteBackupsChoice(backups.AllSaves()));

        Assert.Equal(new CardNews(CardNewsKind.Ok, "The backups of KINGDOM HEARTS II are deleted", "Its 2 backups are no longer on this PC."), news);
        Assert.Empty(backups.AllSaves());

        var whole = backups.BackUpWholeCard(McChange.BuildPs2(new CardContents([], []), Local(2026, 11, 28, 9, 30)), Card1, 0, WholeCardReason.Asked);
        news = await RunAsync(backups, new DeleteWholeCardChoice(whole));
        Assert.Equal(new CardNews(CardNewsKind.Ok, "This backup of memory card 1 is deleted", "\"" + Path.GetFileName(whole.File) + "\" is no longer on this PC."), news);
        Assert.False(File.Exists(whole.File));
    }

    // The whole card's backup an open format's record names isn't deleted, and the news says why.
    [Fact]
    public async Task AWholeCardBackupAFormatThatDidntFinishNamesIsntDeleted()
    {
        var backups = Backups();
        var whole = backups.BackUpWholeCard(McChange.BuildPs2(new CardContents([], []), Local(2026, 11, 28, 9, 30)), Card1, 0, WholeCardReason.BeforeFormat);
        _jobs.Open(
            new CardJobRecord(0, CardJobKind.FormatRealCard, Card1, string.Empty, string.Empty, string.Empty, false, null, null, whole.File, [], [], _clock.Now),
            null,
            null);

        var news = await RunAsync(backups, new DeleteWholeCardChoice(whole));

        Assert.Equal((CardNewsKind.Error, "This backup of memory card 1 wasn't deleted"), (news.Kind, news.Headline));
        Assert.EndsWith("is the copy from before a change that didn't finish. Loadout needs it to put the card back.", news.Detail, StringComparison.Ordinal);
        Assert.True(File.Exists(whole.File));
    }

    // A format's record that waits is left as it is like a save's, and its whole-card backup
    // can be deleted after that.
    [Fact]
    public async Task LeavingAFormatsRecordThatWaitsLetsItsBackupBeDeleted()
    {
        var backups = Backups();
        var whole = backups.BackUpWholeCard(McChange.BuildPs2(new CardContents([], []), Local(2026, 11, 28, 9, 30)), Card1, 0, WholeCardReason.BeforeFormat);
        var job = _jobs.Open(
            new CardJobRecord(0, CardJobKind.FormatRealCard, Card1, string.Empty, string.Empty, string.Empty, false, null, null, whole.File, [], [], _clock.Now),
            null,
            null);

        var news = await RunAsync(backups, new LeaveRecordChoice(job));

        Assert.Equal(new CardNews(CardNewsKind.Ok, "Memory card 1 is left as it is", "Loadout no longer checks the change that didn't finish."), news);
        Assert.Empty(_jobs.OpenFor(Card1));
        Assert.True(File.Exists(whole.File));
        news = await RunAsync(backups, new DeleteWholeCardChoice(whole));
        Assert.Equal(CardNewsKind.Ok, news.Kind);
        Assert.False(File.Exists(whole.File));
    }

    [Fact]
    public async Task NoLogLineHoldsTheConsolesKey()
    {
        var backups = Backups();
        var saves = Five();
        var (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, saves);

        await RunAsync(backups, new BackUpChoice(from, [.. saves.Select(Row)]));
        var (_, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        await RunAsync(backups, Copy(from, to, saves) with { DeleteAfter = true });
        var (target, card2) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (unit, done, current) => unit == 2 ? new CardTakenOutException(done, current) : null;
        (_, from) = Card(Card1, CardKind.Ps2Slot, 3000, saves);
        await RunAsync(backups, Copy(from, card2, saves));
        (target, card2) = Card(Card2, CardKind.Ps2Slot, 6100);
        target.FailUnit = (_, _, _) => new LoadoutBayException("Loadout Bay closed the connection.");
        await RunAsync(backups, Copy(from, card2, saves));
        var (_, on) = Card(Card1, CardKind.Ps2Slot, 3000, saves);
        await RunAsync(backups, new DeleteChoice(on, [Row(saves[0])], []));
        (_, card2) = Card(Card2, CardKind.Ps2Slot, 6100, saves);
        await RunAsync(backups, new FormatChoice(card2, new FormatVerdict(null, [])));
        var (_, opl) = Card(OplKh2, CardKind.OplOnHdd, 7910, saves[0]);
        await RunAsync(backups, new RestoreChoice(opl, backups.Of(Kh2Folder, Card1)[0] with { Source = OplKh2 }));

        Assert.NotEmpty(_log.Recent);
        Assert.All(_log.Recent, line => Assert.DoesNotContain(ConsoleKey, line, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(_log.Recent, line => line.Contains("memory card 2", StringComparison.Ordinal));
        Assert.Contains(_log.Recent, line => line.Contains(Kh2, StringComparison.Ordinal));
    }

    // What stops a write as this says, before anything on the card changed.
    private static Exception? Stops(string write, SaveBackups backups, CancellationTokenSource cancel)
    {
        switch (write)
        {
            case "is cancelled":
                cancel.Cancel();
                return null;
            case "is refused":
                return new CardChangedException("The card's top folder isn't as Loadout read it.");
            case "fails, another backup made meanwhile":
                backups.BackUp(Save(Kh2Folder, Kh2, 184, seed: 60), Card1, null);
                return new IOException("The card couldn't be written.");
            default:
                return new IOException("The card couldn't be written.");
        }
    }

    // KINGDOM HEARTS II of these seeds backed up from memory card 1, each an hour after the last, one of them kept for good.
    private void MakeSeeds(SaveBackups backups, int from, int to, int? keeping = null)
    {
        for (var seed = from; seed <= to; seed++)
        {
            _clock.Now = _clock.Now.AddHours(1);
            Assert.False(backups.BackUp(Save(Kh2Folder, Kh2, 184, seed), Card1, null).Same);
            if (seed == keeping)
            {
                Assert.True(backups.Keep(OfSeed(backups, seed), keep: true));
            }
        }
    }

    private static SaveBackupRecord OfSeed(SaveBackups backups, int seed) =>
        backups.Of(Kh2Folder, Card1).Single(record => record.ContentHash == Save(Kh2Folder, Kh2, 184, seed).ContentHash);

    // The seeds of memory card 1's backups that read whole, newest first, the first last.
    private static List<int> SeedsThere(SaveBackups backups) =>
        [.. backups.Of(Kh2Folder, Card1).Where(record => record.Usable).Select(record => (int)backups.Read(record).Files[1].Data[0])];

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute) =>
        new(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local));

    private static string? Titles(DiscId disc) => disc.Canonical switch
    {
        "SLUS-21005" => "Kingdom Hearts II",
        "SLUS-20312" => "Final Fantasy X",
        _ => null,
    };

    // A save of kb KB on a card (an icon.sys titled so and a data file), its data's first byte the seed, saved then.
    private static SaveContent Save(string folder, string title, int kb, int seed = 0, DateTime? saved = null)
    {
        var save = CardFixtureBuilder.Save(folder, title, ("icon.sys", 964), ("data.bin", (kb - 3) * 1024));
        var data = (byte[])save.Files[1].Data.Clone();
        data[0] = (byte)seed;
        var at = saved ?? Nov27;
        return save with { Modified = at, Files = [save.Files[0] with { Modified = at }, save.Files[1] with { Data = data, Modified = at }] };
    }

    // The five saves of a job cut after two: KINGDOM HEARTS II, FINAL FANTASY X, SILENT HILL 2, DRAGON QUEST VIII, OKAMI.
    private static SaveContent[] Five() =>
    [
        Save(Kh2Folder, Kh2, 184),
        Save(FfxFolder, Ffx, 412),
        Save(Sh2Folder, Sh2, 300),
        Save(Dq8Folder, Dq8, 96),
        Save(OkamiFolder, Okami, 64),
    ];

    // The save with a folder inside, as homebrew has it.
    private static SaveContent WithFolder(SaveContent save) =>
        save with { Folders = [new SaveContent("DATA", 0x8427, Nov27, Nov27, [new SaveFile("x.bin", new byte[100], 0x8417, Nov27, Nov27)])] };

    // A save's row as a memory card in the PS2 lists it (no hash); one with a folder inside says so.
    private static SaveRow Row(SaveContent save) =>
        new(
            save.Folder,
            IconSys.Parse(save.Files[0].Data),
            CardRoom.SaveKb(save),
            save.Modified,
            [.. save.Files.Select(file => new SaveRowFile(file.Name, file.Data.Length, file.Modified))],
            save.Folders.Count > 0 ? CardTexts.HoldsFolder : null)
        {
            HoldsFolder = save.Folders.Count > 0,
        };

    // A save's row as the card's read lists it: a card image's with its hash.
    private static SaveRow RowOn(CardTarget on, string folder) => on.Read.Saves.Single(row => row.Folder == folder);

    private static string Folder(CardOp op) => op switch
    {
        DeleteSave delete => delete.Folder,
        WriteSave write => write.Save.Folder,
        _ => string.Empty,
    };

    private static CopyChoice Copy(CardTarget from, CardTarget to, IReadOnlyList<SaveContent> saves) =>
        new(new CopyFrom(from, null), to, [.. saves.Select(Row)], DeleteAfter: false);

    // H7: a drive card's drive gone before anything was changed, as DriveCard tells it.
    private static CardTakenOutException DriveGone() =>
        new([], DriveKh2.SentenceName, new DirectoryNotFoundException(@"Could not find a part of the path 'X:\VMC\SLUS_210.05_0.bin'."), "The drive was taken out.")
        {
            BeforeChange = true,
        };

    // M19 for the drive of DriveKh2, with its detail.
    private static CardNews DriveTakenOut(string detail) => new(CardNewsKind.Error, "USBSTICK (X:) was taken out", detail);

    private static void AssertM18(string headline, string name, CardNews news)
    {
        Assert.Equal((CardNewsKind.Error, headline), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout couldn't back up " + name + " to this PC first: ", news.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". Check the saves backups folder in Settings.", news.Detail, StringComparison.Ordinal);
    }

    // ---- A card on this PC changed while a job's question is open ----

    // Delete… of LOADOUT1 (backed up) and LOADOUT2 (for good); while the "for good" question is
    // open, PCSX2 runs and the game saves LOADOUT1 anew. The yes deletes nothing: the version there was never backed up.
    [Fact]
    public async Task APcsx2CardChangedWhileTheForGoodQuestionIsOpenIsLeftAsItWas()
    {
        var (file, target) = await Pcsx2CardAsync();
        string? newHash = null;

        var news = await RunAsync(Backups(), new DeleteChoice(target, [Row(target, CardFixtureBuilder.Save1)], [Row(target, CardFixtureBuilder.Save2)]) { ForGoodQuestion = ForGoodAsked }, _ =>
        {
            newHash = GameSavesAnew(file);
            return Task.FromResult<int?>(0);
        });

        AssertChangedSinceAndKept(news, file, newHash);
    }

    // The same while call 6's second question is open, after the whole card's backup.
    [Fact]
    public async Task APcsx2CardChangedWhileTheQuestionAfterTheWholeCardsBackupIsOpenIsLeftAsItWas()
    {
        var (file, target) = await Pcsx2CardAsync();
        string? newHash = null;
        var answers = 0;

        var news = await RunAsync(
            Backups(),
            new DeleteChoice(target, [Row(target, CardFixtureBuilder.Save1)], [Row(target, CardFixtureBuilder.Save2)]) { ForGoodQuestion = ForGoodAsked with { Alternate = "Back up the _whole card first" } },
            _ =>
            {
                if (++answers == 1)
                {
                    return Task.FromResult<int?>(1);
                }

                newHash = GameSavesAnew(file);
                return Task.FromResult<int?>(0);
            });

        Assert.Equal(2, answers);
        AssertChangedSinceAndKept(news, file, newHash);
    }

    // Format… of a card file that changes between its whole-card backup and the format: nothing is formatted.
    [Fact]
    public async Task APcsx2CardChangedBetweenItsBackupAndItsFormatIsntFormatted()
    {
        var (file, target) = await Pcsx2CardAsync();
        string? newHash = null;
        var runner = new CardJobRunner(Backups(), _jobs, _log, _clock)
        {
            TitleOf = Titles,
            FolderShown = () => FolderShown,

            // Asked just before the format, after the backup: the game saves meanwhile.
            Pcsx2Running = () =>
            {
                newHash ??= GameSavesAnew(file);
                return false;
            },
        };

        var news = await runner.RunAsync(
            new FormatChoice(target, new FormatVerdict(null, [])),
            question => throw new InvalidOperationException("No question was expected: " + question.Title),
            new InlineProgress<CardNews>(_ => { }),
            CancellationToken.None);

        AssertChangedSinceAndKept(news, file, newHash);
    }

    // A move from PCSX2's Mcd001 whose save the game saves anew while the target is written
    // (minutes on the PS2) isn't deleted at its source: the version there now, never backed up, stays.
    [Fact]
    public async Task AMovesSourceSavedAnewWhileTheTargetIsWrittenKeepsTheNewVersion()
    {
        var (file, from) = await Pcsx2CardAsync();
        var (target, to) = Card(Card2, CardKind.Ps2Slot, 6100);
        string? newHash = null;
        target.FailUnit = (_, _, _) =>
        {
            newHash ??= GameSavesAnew(file);
            return null;
        };

        var news = await RunAsync(Backups(), new CopyChoice(new CopyFrom(from, null), to, [Row(from, CardFixtureBuilder.Save1)], DeleteAfter: true));

        Assert.NotNull(newHash);
        Assert.Equal(new CardNews(CardNewsKind.Warn, "PCSX2's Mcd001 changed since Loadout read it", "It's on memory card 2 now, but Loadout couldn't delete it from PCSX2's Mcd001. Loadout read it again and changed nothing. Check the saves and try again."), news);
        Assert.Equal(newHash, CardImage.ReadSaves(File.ReadAllBytes(file), [CardFixtureBuilder.Save1])[0].Save!.ContentHash);
    }

    // The "for good" question a Delete… of a readable and an unreadable save asks.
    private static CardQuestion ForGoodAsked => new("Delete for good?", "body", CardQuestionKind.Warn, true, true, "_Delete for good", "_Cancel");

    // PCSX2's Mcd001 holding the fixture's saves, and its target as the tab read it.
    private async Task<(string File, CardTarget Target)> Pcsx2CardAsync()
    {
        var file = Path.Combine(_root, "Mcd001.ps2");
        File.WriteAllBytes(file, CardFixtureBuilder.Saves);
        var source = new CardSource(CardSourceKind.Pcsx2, file, "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001");
        var card = new ImageFileCard(file, source, CardKind.Pcsx2File, () => false, readOnly: false) { Swap = TestFiles.Swap };
        return (file, new CardTarget(card, await card.ReadAsync(CancellationToken.None), "PCSX2's Mcd001", null, []));
    }

    private static SaveRow Row(CardTarget target, string folder) => target.Read.Saves.Single(row => row.Folder == folder);

    // The game saves LOADOUT1 anew in the card's file, as PCSX2 would; gives the new version's ContentHash.
    private static string GameSavesAnew(string file)
    {
        var image = File.ReadAllBytes(file);
        var save = CardImage.ReadSaves(image, [CardFixtureBuilder.Save1])[0].Save!;
        var changed = save with { Files = [.. save.Files.Select(each => each with { Data = [.. each.Data.Select(b => (byte)(b ^ 0x5A))] })] };
        File.WriteAllBytes(file, CardImage.Change(image, [new DeleteSave(CardFixtureBuilder.Save1), new WriteSave(changed)]).Image);
        return changed.ContentHash;
    }

    // The job's "changed since" news, the card file as the game left it: the new version there, LOADOUT2 too.
    private static void AssertChangedSinceAndKept(CardNews news, string file, string? newHash)
    {
        Assert.Equal(
            new CardNews(CardNewsKind.Warn, "PCSX2's Mcd001 changed since Loadout read it", "Loadout read it again and changed nothing. Check the saves and try again."),
            news);
        var image = File.ReadAllBytes(file);
        Assert.Equal(newHash, CardImage.ReadSaves(image, [CardFixtureBuilder.Save1])[0].Save!.ContentHash);
        Assert.NotNull(CardImage.ReadSaves(image, [CardFixtureBuilder.Save2])[0].Save);
    }

    // The one backup of a save from a card (memory card 1 when none is given).
    private static SaveBackupRecord Single(SaveBackups backups, string folder, CardSource? source = null) => Assert.Single(backups.Of(folder, source ?? Card1));

    // Backups on this PC in the test's folder, or in the one given.
    private SaveBackups Backups(string? folder = null) =>
        new(_store, _jobs, () => folder ?? Path.Combine(_root, "PS2 Saves"), Titles, _clock);

    // A card in memory holding these saves, and its target as the tab read it.
    private (MemCard Card, CardTarget Target) Card(CardSource source, CardKind kind, int freeKb, params SaveContent[] saves) => Card(source, kind, freeKb, null, saves);

    private (MemCard Card, CardTarget Target) Card(CardSource source, CardKind kind, int freeKb, string? where, params SaveContent[] saves)
    {
        var card = new MemCard(source, kind, _events) { FreeKb = freeKb };
        card.Saves.AddRange(saves);
        return (card, new CardTarget(card, card.Read(), source.Name, null, []) { Drive = where });
    }

    private readonly List<(CardSource Card, string Folder)> _tookOff = [];

    // The job's news, its link kept apart in _link, which the link's own cases look at.
    private async Task<CardNews> RunAsync(SaveBackups backups, CardChoice choice, Func<CardQuestion, Task<int?>>? ask = null, CancellationToken ct = default)
    {
        var runner = new CardJobRunner(backups, _jobs, _log, _clock)
        {
            TitleOf = Titles, FolderShown = () => FolderShown, Pcsx2Running = () => _pcsx2Running, TookOff = (card, folders) => _tookOff.AddRange(folders.Select(folder => (card, folder))),
        };
        var news = await runner.RunAsync(
            choice,
            ask ?? (question => throw new InvalidOperationException("No question was expected: " + question.Title)),
            new InlineProgress<CardNews>(_busy.Add),
            ct);
        _link = news.Link;
        return news with { Link = null };
    }

    /// <summary>
    /// A card in memory, changed as RealCard changes one: a delete then a write of one folder is one replace, which needs its
    /// backup on this PC there already; a save Loadout can't delete, or one with a folder inside to write, is refused as
    /// RealCard refuses it; each save is a step; a second change on one read finds the card changed (C13-7). A memory card in
    /// the PS2 counts its free room as RealCard finds it, a save at a time (a write needs one cluster more), and gives no room
    /// once the save it replaces is deleted. In its one-write mode, as a card image, a change is made whole or not at all,
    /// with Cancel only before it.
    /// </summary>
    private sealed class MemCard(CardSource source, CardKind kind, List<string> events) : ICard
    {
        private bool _changed;

        public CardSource Source { get; } = source;

        public CardKind Kind { get; } = kind;

        public List<SaveContent> Saves { get; } = [];

        public IReadOnlyList<string> Folders => [.. Saves.Select(save => save.Folder)];

        public int FreeKb { get; set; }

        /// <summary>A card image's one write: the change is made whole, its Cancel only before it.</summary>
        public bool OneWrite { get; set; }

        /// <summary>Folders whose read gives neither a save nor a problem.</summary>
        public HashSet<string> ReadNothing { get; } = new(StringComparer.Ordinal);

        /// <summary>After each save is read, with its folder.</summary>
        public Action<string>? AfterRead { get; set; }

        /// <summary>How many times the card was read whole again (ReadAsync).</summary>
        public int Looks { get; private set; }

        /// <summary>Rows the card lists in place of its saves' own.</summary>
        public Dictionary<string, SaveRow> Rows { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> ReadProblems { get; } = new(StringComparer.Ordinal);

        /// <summary>True when the problems in <see cref="ReadProblems"/> are the card's own read failing (SaveRead.CardFailed).</summary>
        public bool CardFails { get; set; }

        /// <summary>Windows' own words for the card's read failing, for Logs (SaveRead.WindowsSaid).</summary>
        public string? WindowsSaid { get; set; }

        public List<IReadOnlyList<CardOp>> Applied { get; } = [];

        public List<string?> Formats { get; } = [];

        /// <summary>Before each save's change, with the saves done and its title: an exception to throw, or null to go on.</summary>
        public Func<int, IReadOnlyList<string>, string, Exception?>? FailUnit { get; set; }

        /// <summary>Before a format: an exception to throw, or null to go on.</summary>
        public Func<Exception?>? FailFormat { get; set; }

        /// <summary>Before its saves or the whole card are read: an exception to throw, or null to go on.</summary>
        public Func<Exception?>? FailRead { get; set; }

        /// <summary>After each save's change, with its place.</summary>
        public Action<int>? AfterUnit { get; set; }

        public WholeRead? Whole { get; set; }

        public CardRead Read()
        {
            var rows = Saves.Select(save => Rows.TryGetValue(save.Folder, out var row) ? row : Row(save) with { ContentHash = Kind == CardKind.Ps2Slot ? null : save.ContentHash }).ToList();
            var facts = new CardFacts(
                Kind,
                Kind == CardKind.Ps2Slot ? 0 : null,
                rows.ToDictionary(row => row.Folder, row => (IReadOnlyList<string>)[.. row.Files.Select(file => file.Name)], StringComparer.Ordinal),
                [],
                [],
                [],
                [],
                MultiInstall: false);
            return new CardRead(CardState.Ready, FreeKb, 8000, rows, facts, null, null);
        }

        public Task<CardRead> ReadAsync(CancellationToken ct)
        {
            Looks++;
            return Task.FromResult(Read());
        }

        public async Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct)
        {
            if (folders.Count > 0 && FailRead?.Invoke() is { } failed)
            {
                throw failed;
            }

            foreach (var folder in folders)
            {
                ct.ThrowIfCancellationRequested();
                var save = Saves.FirstOrDefault(each => each.Folder == folder);
                await eachSave(
                    ReadProblems.TryGetValue(folder, out var problem) ? new SaveRead(folder, null, problem) { CardFailed = CardFails, WindowsSaid = WindowsSaid }
                    : ReadNothing.Contains(folder) ? new SaveRead(folder, null, null)
                    : save is null ? new SaveRead(folder, null, "It isn't on the card.")
                    : save.Folders.Count > 0 ? new SaveRead(folder, null, CardTexts.HoldsFolder)
                    : new SaveRead(folder, save, null));
                AfterRead?.Invoke(folder);
            }
        }

        public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct)
        {
            if (FailRead?.Invoke() is { } failed)
            {
                throw failed;
            }

            for (var i = 0; i < Saves.Count; i++)
            {
                progress?.Report(new CardStep(i, Saves.Count, Saves[i].Folder));
            }

            events.Add("whole " + Source.Name);
            return Task.FromResult(Whole ?? new WholeRead(McChange.BuildPs2(new CardContents(Saves, []), Nov27), Saves.Count, []));
        }

        public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct)
        {
            if (_changed)
            {
                throw new CardChangedException("The card's top folder isn't as Loadout read it.");
            }

            var rows = Read().Saves;
            var units = new List<(DeleteSave? Delete, WriteSave? Write)>();
            for (var i = 0; i < ops.Count; i++)
            {
                if (ops[i] is DeleteSave delete && i + 1 < ops.Count && ops[i + 1] is WriteSave next && next.Save.Folder == delete.Folder)
                {
                    Assert.True(delete.BackupFile is not null && File.Exists(delete.BackupFile), "A replace needs its backup on this PC first.");
                    units.Add((delete, next));
                    i++;
                }
                else
                {
                    units.Add((ops[i] as DeleteSave, ops[i] as WriteSave));
                }
            }

            foreach (var (delete, write) in units)
            {
                if (delete is not null && rows.FirstOrDefault(row => row.Folder == delete.Folder) is { CanDelete: false })
                {
                    throw new ArgumentException("Loadout doesn't delete a save its read found it can't delete.", nameof(ops));
                }

                Assert.True(write is null || write.Save.Folders.Count == 0, "A save with a folder inside is never written.");
            }

            if (OneWrite)
            {
                ct.ThrowIfCancellationRequested();
            }

            Applied.Add(ops);
            events.Add("apply " + Source.Name);
            _changed = true;
            var done = new List<string>();
            for (var i = 0; i < units.Count; i++)
            {
                var (delete, write) = units[i];
                var title = (delete?.Title ?? write!.Title) is { Length: > 0 } named ? named : write?.Save.Folder ?? delete!.Folder;
                if (!OneWrite)
                {
                    ct.ThrowIfCancellationRequested();
                    progress?.Report(new CardStep(i, units.Count, title));
                }

                if (FailUnit?.Invoke(i, done, title) is { } failure)
                {
                    throw failure;
                }

                if (!OneWrite)
                {
                    ct.ThrowIfCancellationRequested();
                }

                if (delete is not null)
                {
                    FreeKb += Kind == CardKind.Ps2Slot ? rows.FirstOrDefault(row => row.Folder == delete.Folder)?.Kb ?? 0 : 0;
                    Saves.RemoveAll(save => save.Folder == delete.Folder);
                }

                if (write is not null)
                {
                    if (Kind == CardKind.Ps2Slot)
                    {
                        var needed = CardRoom.NeededKb([.. write.Save.Files.Select(file => (file.Name, (long)file.Data.Length))], realCard: true);
                        if (needed > FreeKb)
                        {
                            throw new CardNoRoomException(title, needed, FreeKb);
                        }

                        FreeKb -= CardRoom.SaveKb(write.Save);
                    }

                    Saves.Add(write.Save);
                }

                done.Add(title);
                AfterUnit?.Invoke(i);
            }

            return Task.CompletedTask;
        }

        public Task FormatAsync(string? backupFile, CancellationToken ct)
        {
            if (_changed)
            {
                throw new CardChangedException("The card's top folder isn't as Loadout read it.");
            }

            Assert.True(backupFile is null || File.Exists(backupFile), "A card is formatted only once its backup is there.");
            if (FailFormat?.Invoke() is { } failure)
            {
                throw failure;
            }

            Formats.Add(backupFile);
            events.Add("format " + Source.Name);
            Saves.Clear();
            _changed = true;
            return Task.CompletedTask;
        }
    }
}
