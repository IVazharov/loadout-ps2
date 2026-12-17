using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>
/// I2 of fix round 15's re-review: a card with a read fault (an unreadable page, a dirty contact). Loadout Bay then gives a file
/// short, with no error, as fileXio hides a read the card's driver failed; so a file that reads less far than it lists is
/// never taken for the whole one, whatever job asked for it: no backup of it, no copy, and nothing deleted, replaced or
/// formatted on the strength of one. A read that comes whole at a second try is as good as any.
/// </summary>
public sealed class CardReadFaultTests : IDisposable
{
    private const string Kh2 = SaveBackupsTests.Kh2;

    private const string Title = "KINGDOM HEARTS II";

    private const string Data = "mc0:/" + Kh2 + "/data.bin";

    private const string DiskError = "The PS2's hard disk driver reported an error.";

    private static readonly CancellationToken None = CancellationToken.None;

    private static readonly CardSource Card1 = SaveBackupsTests.Card1;

    private static readonly CardSource Card2 = new(CardSourceKind.Ps2Slot, "c0ffee|2", "Memory card 2", "Memory card 2", "memory card 2");

    // The save on memory card 1, its data.bin three chunks long, and another one there.
    private static readonly SaveContent Big = Save(Kh2, Title, ("icon.sys", 964), ("data.bin", 150_000));

    private static readonly SaveContent Other = Save(Save2, "Loadout test 2", ("icon.sys", 964), ("data.bin", 500));

    private const string ReadShort = "Memory card 1 didn't give all of it. Take the card out, put it back and try again; if it happens again, the card may be damaged.";

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-read-fault-").FullName;

    private readonly List<CardQuestion> _asked = [];

    private string DataFolder => Path.Combine(_root, "data");

    public void Dispose() => TempDirectory.Delete(_root);

    // ---- A memory card in the PS2 ----

    [Theory]
    [InlineData(0)]
    [InlineData(16_436)]
    [InlineData(65_400)]
    [InlineData(149_999)]
    public async Task ASaveWithAFileThatReadsShortIsntRead(int at)
    {
        using var bay = CardBay(out _, out _);
        bay.FailReads(Data, at);

        var read = await ReadSaveAsync(bay);

        Assert.Null(read.Save);
        Assert.Equal(ReadShort, read.Problem);
        Assert.False(read.Swapped);

        // What did read of it is there for the put-right alone, which keeps a part apart before it deletes it.
        Assert.Equal(["icon.sys", "data.bin"], read.Part!.Files.Select(file => file.Name));
        Assert.Equal(Big.Files[1].Data[..at], read.Part.Files[1].Data);
        Assert.Equal((Big.Mode, Big.Modified), (read.Part.Mode, read.Part.Modified));

        // Its other files, and it is read twice, no more.
        Assert.Equal(1, Reads(bay, "mc0:/" + Kh2 + "/icon.sys"));
        Assert.Equal(2, Reads(bay, Data));
    }

    // Wherever in the save the short file is, not only last in its folder.
    [Theory]
    [InlineData("icon.sys")]
    [InlineData("data.bin")]
    [InlineData("extra.bin")]
    public async Task AnyFileOfASaveThatReadsShortFailsIt(string name)
    {
        using var bay = CardBay(out var card1, out _);
        card1.WithFile(Kh2 + "/extra.bin", new byte[900]);
        bay.FailReads("mc0:/" + Kh2 + "/" + name, 52);

        var read = await ReadSaveAsync(bay);

        Assert.Null(read.Save);
        Assert.Equal(ReadShort, read.Problem);
    }

    [Fact]
    public async Task AFileThatReadsShortOnceIsReadAgain()
    {
        using var bay = CardBay(out _, out _);
        bay.FailReads(Data, 16_436, times: 1);

        var read = await ReadSaveAsync(bay);

        Assert.Equal((Big.ContentHash, (string?)null, (SaveContent?)null), (read.Save?.ContentHash, read.Problem, read.Part));
        Assert.Equal(2, Reads(bay, Data));
    }

    // Each job that keeps, copies, replaces or deletes a save: none takes the short file for the save, nothing on either card
    // changes, no backup is made, and the news say why.
    [Theory]
    [InlineData(CardWork.BackUp)]
    [InlineData(CardWork.Delete)]
    [InlineData(CardWork.Copy)]
    [InlineData(CardWork.Move)]
    [InlineData(CardWork.Restore)]
    public async Task NoJobTakesASaveThatReadsShortForAWholeOne(CardWork work)
    {
        using var bay = CardBay(out var card1, out var card2);
        var older = SaveBackupsTests.Kh2Save(3);
        if (work == CardWork.Restore)
        {
            Backups().BackUp(older, Card1, Title);
        }

        bay.FailReads(Data, 16_436);

        var news = await RunAsync(await ChoiceAsync(bay, work));

        Assert.Equal((work == CardWork.BackUp ? CardNewsKind.Warn : CardNewsKind.Error, Headline(work)), (news.Kind, news.Headline));
        Assert.Equal(Big.ContentHash, OnCard(card1, Kh2).ContentHash);
        Assert.Empty(card2.Names(string.Empty));
        Assert.Equal(work == CardWork.Restore ? [older.ContentHash] : [], Backups().Versions(Kh2, Card1).Select(version => version.ContentHash));
        Assert.Null(news.Link);
        if (work != CardWork.Restore)
        {
            Assert.Contains(ReadShort, news.Detail, StringComparison.Ordinal);
        }
    }

    // The same jobs when the first read alone fell short: each does its work with the whole save.
    [Theory]
    [InlineData(CardWork.BackUp)]
    [InlineData(CardWork.Delete)]
    [InlineData(CardWork.Copy)]
    [InlineData(CardWork.Move)]
    [InlineData(CardWork.Restore)]
    public async Task EachJobGoesOnWithASaveThatReadsWholeAtASecondTry(CardWork work)
    {
        using var bay = CardBay(out var card1, out var card2);
        var older = SaveBackupsTests.Kh2Save(3);
        if (work == CardWork.Restore)
        {
            Backups().BackUp(older, Card1, Title);
        }

        bay.FailReads(Data, 16_436, times: 1);

        var news = await RunAsync(await ChoiceAsync(bay, work));

        Assert.Equal(CardNewsKind.Ok, news.Kind);
        if (work != CardWork.Copy)
        {
            Assert.Contains(Big.ContentHash, Backups().Versions(Kh2, Card1).Where(version => version is { Usable: true, Incomplete: false }).Select(version => version.ContentHash));
        }

        if (work is CardWork.Copy or CardWork.Move)
        {
            Assert.Equal(Big.ContentHash, OnCard(card2, Kh2).ContentHash);
        }

        Assert.Equal(work is not (CardWork.Delete or CardWork.Move), card1.Names(string.Empty).Contains(Kh2));
    }

    // A copy read back from its card: one short read of it doesn't delete a copy that is whole; one that stays short does, as
    // the copy isn't proven.
    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public async Task ACopyThatReadsBackShortOnceIsReadAgain(int times)
    {
        using var bay = CardBay(out var card1, out var card2);
        bay.FailReads("mc1:/" + Kh2 + "/data.bin", 56, times);

        var news = await RunAsync(await ChoiceAsync(bay, CardWork.Move));

        Assert.Equal(times == 1 ? CardNewsKind.Ok : CardNewsKind.Error, news.Kind);
        Assert.Equal(times == 1, card2.Names(string.Empty).Contains(Kh2));
        Assert.Equal(times != 1, card1.Names(string.Empty).Contains(Kh2));
    }

    // (A drag takes no save off a card of the PS2: SaveDrag.CanDrag.)
    [Fact]
    public async Task AnExportWritesNoFileOfASaveThatReadsShort()
    {
        using var bay = CardBay(out _, out _);
        bay.FailReads(Data, 16_436);
        var from = await TargetAsync(bay, 0);
        var to = Path.Combine(_root, "KH2.psu");
        var news = await RunAsync(new ExportChoice(from, [RowOf(from, Kh2)], new ExportPlace(to, IsFolder: false)));
        Assert.NotEqual(CardNewsKind.Ok, news.Kind);
        Assert.Contains(ReadShort, news.Detail, StringComparison.Ordinal);
        Assert.False(File.Exists(to));
    }

    // The automatic backup keeps no short version, so the newest whole one stays the save's newest.
    [Fact]
    public async Task TheAutomaticBackupKeepsNoShortVersion()
    {
        using var bay = CardBay(out _, out _);
        var older = SaveBackupsTests.Kh2Save(3, Big.Modified.AddDays(-3));
        Backups().BackUp(older, Card1, Title);
        bay.FailReads(Data, 65_400);
        var store = Store();
        store.Seen("c0ffee", "192.168.77.2", Started);

        var end = await AutoBackup.RunAsync(
            new AutoBackupRun("c0ffee", "849098096", "sign1", string.Empty),
            [(Real(bay, 0, (await TargetAsync(bay, 0)).Read), null)],
            Backups(),
            store,
            _ => null,
            new StillClock(Started),
            new InlineProgress<CardNews>(_ => { }),
            None,
            None);

        Assert.Equal((CardNewsKind.Warn, "1 save couldn't be backed up"), (end.News!.Kind, end.News.Headline));
        Assert.Equal([older.ContentHash], Backups().Versions(Kh2, Card1).Select(version => version.ContentHash));
        Assert.Single(Backups().Versions(Save2, Card1));
    }

    // A whole card: a save with such a file, in a folder inside it too, and such a file beside the saves are left out and named;
    // Format… then asks before it loses them, and formats nothing when told not to.
    [Theory]
    [InlineData("a save", Title)]
    [InlineData("a folder inside a save", Title)]
    [InlineData("a file beside the saves", "notes.txt")]
    public async Task AWholeCardsBackupNamesWhatReadsShort(string what, string named)
    {
        using var bay = CardBay(out var card1, out _);
        var path = Data;
        switch (what)
        {
            case "a folder inside a save":
                card1.WithFolder(Kh2 + "/INSIDE").WithFile(Kh2 + "/INSIDE/more.bin", new byte[70_000]);
                path = "mc0:/" + Kh2 + "/INSIDE/more.bin";
                break;
            case "a file beside the saves":
                card1.WithFile("notes.txt", new byte[70_000]);
                path = "mc0:/notes.txt";
                break;
        }

        bay.FailReads(path, 65_400);
        var target = await TargetAsync(bay, 0);

        var whole = await target.Card.ReadWholeAsPs2Async(null, None);

        Assert.Equal([(named, ReadShort)], whole.Unread);
        Assert.Equal(what == "a file beside the saves" ? [Kh2, Save2] : [Save2], McImage.Open(whole.Image).List(string.Empty).Where(entry => entry.IsFolder).Select(entry => entry.Name));

        var news = await RunAsync(new FormatChoice(target, new FormatVerdict(null, [])));
        Assert.Equal([named], Assert.Single(_asked).Items);
        Assert.Equal((CardNewsKind.Warn, "Memory card 1 wasn't formatted"), (news.Kind, news.Headline));
        Assert.Equal(Big.ContentHash, OnCard(card1, Kh2) with { Folders = [] } is var there ? there.ContentHash : null);

        // Short once only: all of it is in the backup, with nothing to ask.
        bay.FailReads(path, 65_400, times: 1);
        Assert.Empty((await target.Card.ReadWholeAsPs2Async(null, None)).Unread);
    }

    // The save's name and icon in the list, read whole at a second try; an icon.sys or an icon that stays short is one Loadout
    // can't read, and no still of it is kept.
    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public async Task ASavesNameAndIconAreReadAgainToo(int times)
    {
        using var bay = CardBay(out var card1, out _);
        card1.WithFile(Kh2 + "/list.ico", IconFixtures.Box());
        bay.FailReads("mc0:/" + Kh2 + "/icon.sys", 900, times);
        Assert.Equal(times == 1 ? Title : null, RowOf(await TargetAsync(bay, 0), Kh2).Sys?.Title);

        bay.FailReads("mc0:/" + Kh2 + "/icon.sys", 0, times: 0);
        var row = RowOf(await TargetAsync(bay, 0), Kh2);
        bay.FailReads("mc0:/" + Kh2 + "/list.ico", 60, times);
        var cache = new IconCache(Path.Combine(_root, "icons"));
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        Assert.Equal(times == 1, await Ps2CardReader.ReadIconAsync(client, 0, row, 40, cache, None) is not null);
        bay.FailReads("mc0:/" + Kh2 + "/list.ico", 0, times: 0);
        Assert.NotNull(await Ps2CardReader.ReadIconAsync(client, 0, row, 40, cache, None));
    }

    // A change the card's driver answers with an error though it made it, read back short once: whole at the second read, the copy
    // goes on.
    [Fact]
    public async Task AFileWrittenAfterAllIsReadBackAgainWhenItReadsShort()
    {
        using var bay = CardBay(out _, out var card2);
        var choice = await ChoiceAsync(bay, CardWork.Copy);
        bay.StatusAfterDoing = (command, path) =>
        {
            if (command != BayWire.CommandPathCommit || !path.EndsWith("data.bin", StringComparison.Ordinal))
            {
                return 0;
            }

            bay.FailReads(path, 16_436, times: 1);
            return -51;
        };

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(choice)).Kind);
        Assert.Equal(Big.ContentHash, OnCard(card2, Kh2).ContentHash);
    }

    // ---- OPL's card on the PS2's hard disk ----

    [Theory]
    [InlineData(CardWork.BackUp)]
    [InlineData(CardWork.Delete)]
    [InlineData(CardWork.Copy)]
    [InlineData(CardWork.Move)]
    public async Task NoJobTakesASaveOfOplsCardThatReadsShort(CardWork work)
    {
        using var bay = OplBay(Old);
        bay.Cards[0] = new FakeCard();
        bay.Cards[1] = new FakeCard();
        var opl = await OplTargetAsync(bay);
        bay.FailReads(CardFile, 5_000_000);

        var news = await RunAsync(await ChoiceAsync(bay, work, opl, Save1));

        Assert.Equal((work == CardWork.BackUp ? CardNewsKind.Warn : CardNewsKind.Error, Headline(work)), (news.Kind, news.Headline));
        Assert.Contains(DiskError[..^1], news.Detail, StringComparison.Ordinal);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(bay.Cards[1]!.Names(string.Empty));
        Assert.Empty(Backups().AllSaves());

        bay.FailReads(CardFile, 5_000_000, times: 1);
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(await ChoiceAsync(bay, work, opl, Save1))).Kind);
    }

    // Its whole-card backup before a format, and one asked for: never the short file, which isn't the card.
    [Fact]
    public async Task OplsCardThatReadsShortIsNeitherBackedUpWholeNorFormatted()
    {
        using var bay = OplBay(Old);
        var opl = await OplTargetAsync(bay);

        // Short for the backup's read, twice over, and whole for the format's own.
        bay.FailReads(CardFile, 5_000_000, times: 2);
        var news = await RunAsync(new FormatChoice(opl, new FormatVerdict(null, [])));

        Assert.Equal(
            (CardNewsKind.Error, "OPL's card for Kingdom Hearts II wasn't formatted", "Loadout couldn't read it to back it up first: " + DiskError),
            (news.Kind, news.Headline, news.Detail));
        Assert.Equal(Old, bay.PathFiles[CardFile]);

        bay.FailReads(CardFile, 5_000_000, times: 2);
        news = await RunAsync(new BackUpWholeChoice(opl));
        Assert.Equal((CardNewsKind.Error, "Loadout couldn't read it: " + DiskError), (news.Kind, news.Detail));
        Assert.Empty(Backups().WholeCards());

        // Once: the format goes on, its backup the card.
        bay.FailReads(CardFile, 5_000_000, times: 1);
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(new FormatChoice(opl, new FormatVerdict(null, [])))).Kind);
        Assert.Equal(McImage.WithEcc(Old), File.ReadAllBytes(Assert.Single(Backups().WholeCards()).File));
    }

    // A write to it, the card read short for its own backup: nothing is written and no record opened. Read back short once, the
    // card just written isn't put back.
    [Fact]
    public async Task AWriteToOplsCardThatReadsShortChangesNothing()
    {
        using var bay = OplBay(Old);
        var opl = await OplTargetAsync(bay);
        bay.FailReads(CardFile, 5_000_000, times: 2);

        Assert.NotEqual(CardNewsKind.Ok, (await RunAsync(new AddChoice(opl, [SaveBackupsTests.Kh2Save()]))).Kind);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Empty(Jobs().OpenFor(SaveBackupsTests.OplCard));

        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathCommit)
            {
                bay.FailReads(CardFile, 5_000_000, times: 1);
            }
        };
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(new AddChoice(opl, [SaveBackupsTests.Kh2Save()]))).Kind);
        Assert.Equal(New, bay.PathFiles[CardFile]);
    }

    private static string Headline(CardWork work) => work switch
    {
        CardWork.BackUp => "1 save couldn't be backed up",
        CardWork.Delete => "Nothing was deleted",
        CardWork.Copy => "Nothing was copied",
        CardWork.Move => "Nothing was moved",
        _ => "Nothing was restored",
    };

    // How many times a file was read, each time from its start.
    private static int Reads(FakeLoadoutBay bay, string path) => bay.PathReads.Count(read => read.Path == path && read.Offset == 0);

    private static SaveRow RowOf(CardTarget target, string folder) => target.Read.Saves.Single(row => row.Folder == folder);

    private static SaveContent OnCard(FakeCard card, string folder) => card.Contents().Folders.Single(save => save.Folder == folder);

    private static FakeLoadoutBay CardBay(out FakeCard card1, out FakeCard card2)
    {
        var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.Cards[0] = card1 = new FakeCard().WithSave(Big).WithSave(Other);
        bay.Cards[1] = card2 = new FakeCard();
        return bay;
    }

    private static Func<CancellationToken, Task<LoadoutBayClient>> Connect(FakeLoadoutBay bay) => ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct);

    private static async Task<SaveRead> ReadSaveAsync(FakeLoadoutBay bay)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await Ps2CardReader.ReadSaveAsync(client, 0, new SaveRow(Kh2, null, 0, null, [], null), None);
    }

    private SaveBackupStore Store() => new(Path.Combine(DataFolder, "loadout.sqlite"));

    private CardJobs Jobs() => new(Store(), DataFolder);

    private SaveBackups Backups()
    {
        var store = Store();
        return new SaveBackups(store, new CardJobs(store, DataFolder), () => Path.Combine(_root, "PS2 Saves"), _ => null, new StillClock(SaveBackupsTests.NextMorning));
    }

    private RealCard Real(FakeLoadoutBay bay, int slot, CardRead read) => new(Connect(bay), slot, slot == 0 ? Card1 : Card2, Jobs(), () => read);

    // A memory card as the tab reads it, with what its rules need.
    private async Task<CardTarget> TargetAsync(FakeLoadoutBay bay, int slot)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var read = await Ps2CardReader.ReadCardAsync(client, slot, None);
        var facts = new CardFacts(
            CardKind.Ps2Slot, slot, read.Saves.ToDictionary(row => row.Folder, row => (IReadOnlyList<string>)[.. row.Files.Select(file => file.Name)], StringComparer.Ordinal), [], [], [], [], MultiInstall: false);
        read = read with { Facts = facts };
        return CardActions.Target(Real(bay, slot, read), read, []);
    }

    private async Task<CardTarget> OplTargetAsync(FakeLoadoutBay bay)
    {
        var card = new OplHddCard(Connect(bay), VmcFolder, CardName, SaveBackupsTests.OplCard, Jobs(), Backups()) { Clock = new StillClock(Started) };
        return CardActions.Target(card, await card.ReadAsync(None), []);
    }

    // What the user chose for the save on memory card 1 (or on from), a copy or a move going to memory card 2.
    private async Task<CardChoice> ChoiceAsync(FakeLoadoutBay bay, CardWork work, CardTarget? from = null, string folder = Kh2)
    {
        from ??= await TargetAsync(bay, 0);
        var row = RowOf(from, folder);
        return work switch
        {
            CardWork.BackUp => new BackUpChoice(from, [row]),
            CardWork.Delete => new DeleteChoice(from, [row], []),
            CardWork.Restore => new RestoreChoice(from, Assert.Single(Backups().Versions(Kh2, Card1))),
            _ => new CopyChoice(new CopyFrom(from, null), await TargetAsync(bay, 1), [row], DeleteAfter: work == CardWork.Move),
        };
    }

    // Runs a choice, each question answered with Cancel.
    private Task<CardNews> RunAsync(CardChoice choice) =>
        new CardJobRunner(Backups(), Jobs(), new OperationLog(), new StillClock(Started)).RunAsync(
            choice,
            question =>
            {
                _asked.Add(question);
                return Task.FromResult<int?>(null);
            },
            new InlineProgress<CardNews>(_ => { }),
            None);
}
