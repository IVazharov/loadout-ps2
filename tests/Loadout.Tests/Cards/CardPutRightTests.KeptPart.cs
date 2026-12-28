using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using Loadout.Updates;
using static Loadout.Cards.CardFixtureBuilder;

namespace Loadout.Cards;

/// <summary>
/// The part a card taken out leaves of a copy always reads short (the driver put its size on the
/// card before its bytes), so every job that backs a save up first would refuse it for good once the user kept it, and each
/// automatic backup would call a healthy card damaged. The put-right noted those very bytes as incomplete, so they are backed up
/// as such, kept apart, and the save can be deleted or replaced; it is still no save to copy or export, and any other that
/// reads short is refused as before (CardReadFaultTests).
/// </summary>
public sealed partial class CardPutRightTests
{
    private static readonly SaveContent Copied = Save(Kh2, Title, ("data.bin", 150_000), ("icon.sys", 964));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheAutomaticBackupKeepsThePartACardTakenOutLeftApart(bool answered)
    {
        using var bay = TwoCards(out _, out _);
        await CardTakenOutAsync(bay, answered);

        var news = await AutomaticAsync(bay);

        Assert.Equal((CardNewsKind.Info, "1 save may be incomplete, so Restore… won't use its backup"), (news.Kind, news.Headline));
        AssertPartKept(bay);
    }

    [Theory]
    [InlineData(CardWork.BackUp)]
    [InlineData(CardWork.Delete)]
    [InlineData(CardWork.Copy)]
    [InlineData(CardWork.Add)]
    [InlineData(CardWork.Restore)]
    public async Task ThePartACardTakenOutLeftAndTheUserKeptCanBeBackedUpDeletedAndReplaced(CardWork work)
    {
        using var bay = TwoCards(out var card1, out var card2);
        await CardTakenOutAsync(bay, answered: true);
        var older = Save(Kh2, Title, ("data.bin", 9_000), ("icon.sys", 964)) with { Modified = October };
        if (work == CardWork.Restore)
        {
            Backups().BackUp(older, Slot(bay, 1), Title);
        }

        var (items, news) = await RunPlannedAsync(bay, work);

        if (work is CardWork.Copy or CardWork.Add)
        {
            Assert.Contains("replaces the one there, saved", Assert.Single(items), StringComparison.Ordinal);
        }

        Assert.Equal(CardNewsKind.Ok, news.Kind);
        AssertPartKept(bay);
        Assert.Equal(work == CardWork.Delete ? [Save3] : [Save3, Kh2], card2.Names(string.Empty));
        Assert.Equal(
            work switch { CardWork.Delete => null, CardWork.BackUp => Copied.Files[0].Data[..52], CardWork.Restore => older.Files[0].Data, _ => Copied.Files[0].Data },
            card2.File(DataBin));
        Assert.Equal(Copied.ContentHash, OnCard(card1, Kh2).ContentHash);

        // Never offered back: no link to put it back, and none of its versions is a whole one.
        Assert.NotEqual(CardNewsLinkKind.PutBack, news.Link?.Kind);
        Assert.DoesNotContain(Backups().Versions(Kh2, Slot(bay, 1)), version => !version.Incomplete && version.ContentHash != older.ContentHash);
        if (work == CardWork.BackUp)
        {
            Assert.Contains("It may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can.", news.Detail, StringComparison.Ordinal);
        }
    }

    // Its backup is never offered back, so neither the question nor the news says that Restore…
    // brings it back; of another save beside it they do.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletingThePartKeptNeverSaysRestoreBringsItBack(bool another)
    {
        using var bay = TwoCards(out _, out var card2);
        await CardTakenOutAsync(bay, answered: true);
        var on = await TargetAsync(bay, 1);
        IReadOnlyList<SaveRow> rows = [.. on.Read.Saves.Where(row => another || row.Folder == Kh2)];
        var busy = new List<CardNews>();

        var plan = await CardActions.PlanDeleteAsync(Backups(), on, rows, _ => Title, new InlineProgress<CardNews>(busy.Add), None);
        var news = await RunAsync(plan.Choice(0, false)!, _ => Title);

        Assert.Equal(
            another
                ? "Loadout backs them up to this PC first, then deletes them from the card. KINGDOM HEARTS II may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can. Backups on this PC and Restore… bring the other back."
                : "Loadout backs it up to this PC first, then deletes it from the card. It may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can.",
            plan.Question.Body[..plan.Question.Body.IndexOf(" Leave memory card 2", StringComparison.Ordinal)]);
        Assert.Equal((CardNewsKind.Ok, another ? "2 saves deleted from memory card 2" : "1 save deleted from memory card 2"), (news.Kind, news.Headline));
        Assert.EndsWith(
            another
                ? " free now. Backups on this PC has them. KINGDOM HEARTS II may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can."
                : " free now. Backups on this PC has it. It may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can.",
            news.Detail,
            StringComparison.Ordinal);
        Assert.Equal(another ? [] : [Save3], card2.Names(string.Empty));

        // Only the part is read before the question, behind the card's busy line.
        Assert.Equal(CardTexts.ReadingCard("memory card 2", 0, 1), busy[0]);
        Assert.Equal(CardTexts.ReadingCard("memory card 2", 1, 1), busy[^1]);
    }

    // The same of a copy or an add that replaces it: what its note or its question promised of Restore… isn't true of it.
    [Theory]
    [InlineData(CardWork.Copy)]
    [InlineData(CardWork.Add)]
    public async Task ReplacingThePartKeptNeverSaysRestoreBringsItBack(CardWork work)
    {
        using var bay = TwoCards(out _, out _);
        await CardTakenOutAsync(bay, answered: true);
        var on = await TargetAsync(bay, 1);
        CardQuestion question;
        if (work == CardWork.Add)
        {
            question = (await CardActions.PlanAddAsync(on, [("KH2.psu", new SaveFileRead(Copied, null))], _ => null, null, None, Backups().IsIncomplete)).Question;
        }
        else
        {
            var from = await TargetAsync(bay, 0);
            question = (await CardActions.PlanCopyAsync(
                new CopyFrom(from, null) { IsIncomplete = Backups().IsIncomplete }, [.. from.Read.Saves.Where(row => row.Folder == Kh2)], [on], null, [], _ => null, null, None)).Question;
        }

        var told = question.Body + " " + question.Note;
        Assert.Contains("The save it replaces is backed up to this PC first. It may be incomplete, so Restore… and Copy to… won't use its backup, but Export… can.", told, StringComparison.Ordinal);
        Assert.DoesNotContain("brings it back", told, StringComparison.Ordinal);
    }

    // The same of a part that reads whole, as of a card's image, known by its content alone; a save no put-right noted is never
    // read for the question, and one saved over the part since says what any save's does.
    [Fact]
    public async Task OnlyASaveKnownToBeIncompleteSaysSoBeforeItsDelete()
    {
        using var bay = TwoCards(out _, out var card2);
        await CardTakenOutAsync(bay, answered: true);
        var on = await TargetAsync(bay, 1);
        var row = on.Read.Saves.Single(each => each.Folder == Kh2);
        async Task<string> Body(SaveRow of) => (await CardActions.PlanDeleteAsync(Backups(), on, [of], _ => null, null, None)).Question.Body;
        const string BringsItBack = "Backups on this PC and Restore… bring it back.";

        Assert.Contains("may be incomplete", await Body(row with { ContentHash = (Copied with { Files = [Copied.Files[0] with { Data = Copied.Files[0].Data[..52] }] }).ContentHash }), StringComparison.Ordinal);
        Assert.Contains("may be incomplete", await Body(row with { Files = [] }), StringComparison.Ordinal);
        Assert.Contains(BringsItBack, await Body(row with { ContentHash = Copied.ContentHash }), StringComparison.Ordinal);

        var reads = bay.Commands.Count(seen => seen == BayWire.CommandPathRead);
        Assert.Contains(BringsItBack, await Body(on.Read.Saves.Single(each => each.Folder == Save3)), StringComparison.Ordinal);
        Assert.Equal(reads, bay.Commands.Count(seen => seen == BayWire.CommandPathRead));

        card2.Remove(DataBin);
        card2.WithSave(Copied);
        Assert.Contains(BringsItBack, await Body(row), StringComparison.Ordinal);
    }

    // Nothing is wrong with the card of the part kept, so Back up the whole card, whose backup can't
    // hold it, says of it what the automatic backup does, and keeps it apart as that does.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackUpTheWholeCardKeepsThePartApartAndDoesntCallTheCardDamaged(bool anotherFails)
    {
        using var bay = TwoCards(out _, out _);
        await CardTakenOutAsync(bay, answered: true);
        if (anotherFails)
        {
            bay.FailReads("mc1:/" + Save3 + "/data.bin", 100);
        }

        var news = await RunAsync(new BackUpWholeChoice(await TargetAsync(bay, 1)));

        var whole = Assert.Single(Backups().WholeCards());
        var at = "WHOLE-CARD BACKUPS: " + CardTexts.WholeCardItemAt(whole.CardName, whole.Made) + ".";
        Assert.Equal(
            anotherFails
                ? (CardNewsKind.Warn, "1 save couldn't be backed up", "Loadout test 3 on memory card 2: " + CardTexts.ReadShort(1) + " Its backup is under " + at + " 1 save may be incomplete, so Restore… won't use its backup.")
                : (CardNewsKind.Info, "1 save may be incomplete, so Restore… won't use its backup", "The rest of the card is backed up under " + at),
            (news.Kind, news.Headline, news.Detail));
        Assert.Equal(CardNewsLinkKind.ShowInFolder, news.Link?.Kind);
        AssertPartKept(bay);
    }

    // Saved over by the game since, a save that comes short is no part: the card is said to have failed, as for any other.
    [Fact]
    public async Task BackUpTheWholeCardTellsAGamesSaveOverThePartAsAnyOther()
    {
        using var bay = TwoCards(out _, out var card2);
        await CardTakenOutAsync(bay, answered: true);
        card2.PutUnreadable(DataBin, 16_440, Copied.Files[0].Data[..52], DateTime.UtcNow.AddMinutes(10));

        var news = await RunAsync(new BackUpWholeChoice(await TargetAsync(bay, 1)));

        Assert.Equal((CardNewsKind.Warn, "1 save couldn't be backed up"), (news.Kind, news.Headline));
        Assert.Contains(CardTexts.ReadShort(1), news.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("may be incomplete", news.Detail, StringComparison.Ordinal);
        Assert.Empty(Backups().Versions(Kh2, Slot(bay, 1)));
    }

    // Restore… reads the save there first when a backup is of its saved time and size: the part is no backup's, so that one may
    // go back.
    [Fact]
    public async Task RestoresPlanTakesThePartKeptForOneItCanBackUpFirst()
    {
        using var bay = TwoCards(out _, out var card2);
        await CutRealWriteToAsync(bay, 1, [new WriteSave(Copied) { Title = Title }], request: 4);
        card2.PutUnreadable(Kh2 + "/icon.sys", 964, Copied.Files[1].Data[..52], DateTime.UtcNow);
        await AnswerAsync(bay, keep: true);
        var there = (await TargetAsync(bay, 1)).Read.Saves.Single(row => row.Folder == Kh2);
        var whole = Copied with { Modified = there.Modified!.Value };
        Backups().BackUp(whole, Slot(bay, 1), Title);

        var plan = await CardActions.PlanRestoreAsync(Backups(), await TargetAsync(bay, 1), Kh2, Slot(bay, 1), _ => null, null, None);

        Assert.Null(plan.Refusal);
        Assert.True(plan.Question.Show!(0, false).CanConfirm);
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan.Choice(0, false)!)).Kind);
        Assert.Equal(Copied.Files[1].Data, card2.File(Kh2 + "/icon.sys"));
    }

    // The game then saved over the part kept, in place as games do, and the card reads its file no further than the part's: the
    // folder lists otherwise, its size or its time alone, so nothing takes it for the part, and it is neither backed up as one
    // nor deleted or replaced.
    [Theory]
    [InlineData(CardWork.BackUp, 16_440)]
    [InlineData(CardWork.Delete, 16_440)]
    [InlineData(CardWork.Delete, 150_000)]
    [InlineData(CardWork.Restore, 16_440)]
    public async Task AGamesSaveOverThePartKeptIsNeverTakenForIt(CardWork work, int size)
    {
        using var bay = TwoCards(out _, out var card2);
        await CardTakenOutAsync(bay, answered: true);
        card2.PutUnreadable(DataBin, size, Copied.Files[0].Data[..52], DateTime.UtcNow.AddMinutes(10));
        if (work == CardWork.Restore)
        {
            Backups().BackUp(Copied, Slot(bay, 1), Title);
        }

        var (_, news) = await RunPlannedAsync(bay, work);

        Assert.NotEqual(CardNewsKind.Ok, news.Kind);
        Assert.Equal(52, card2.File(DataBin)!.Length);
        Assert.DoesNotContain(Backups().Versions(Kh2, Slot(bay, 1)), version => version.Incomplete);
        var automatic = await AutomaticAsync(bay);
        Assert.Equal((CardNewsKind.Warn, "1 save couldn't be backed up"), (automatic.Kind, automatic.Headline));
    }

    // The same on a PS2 whose clock has stopped, which gives every file one time: a small part listed at its whole size, kept, then
    // saved over by the game at the same size. A game's card driver closes its files with a mark (0x0080) no part has, so the
    // folder doesn't list as the part did.
    [Fact]
    public async Task AGamesSaveOfTheSameSizeAndTimeAsThePartKeptIsNeverTakenForIt()
    {
        var small = Save(Kh2, Title, ("data.bin", 9_000), ("icon.sys", 964));
        var card2 = new FakeCard().WithSave(Save(Save3, "Loadout test 3", ("icon.sys", 964), ("data.bin", 900)));
        using var bay = CardBay(new FakeCard().WithSave(Other).WithSave(small), card2);
        await CutRealWriteToAsync(bay, 1, [new WriteSave(small) { Title = Title }], request: 1);
        var stopped = new DateTime(2000, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        card2.PutUnreadable(DataBin, 9_000, [], stopped);
        await AnswerAsync(bay, keep: true);
        card2.Remove(DataBin);
        card2.WithFile(DataBin, [.. Enumerable.Range(0, 9_000).Select(i => (byte)(i * 7))], stopped, 0x8497);
        bay.FailReads("mc1:/" + DataBin, 0);

        var (_, news) = await RunPlannedAsync(bay, CardWork.Delete);

        Assert.NotEqual(CardNewsKind.Ok, news.Kind);
        Assert.Contains(Kh2, card2.Names(string.Empty));
        Assert.Empty(Backups().Versions(Kh2, Slot(bay, 1)));
    }

    // The part kept, of which the card then gives less than the put-right noted: those bytes aren't known to be incomplete, so a
    // backup of them would count as a whole version of the save. Refused, as any other read that comes short.
    [Theory]
    [InlineData(CardWork.BackUp)]
    [InlineData(CardWork.Delete)]
    public async Task LessOfThePartThanWasNotedIsNeverKeptAsAVersion(CardWork work)
    {
        using var bay = TwoCards(out _, out var card2);
        await CardTakenOutAsync(bay, answered: true);
        bay.FailReads("mc1:/" + DataBin, 30);

        Assert.NotEqual(CardNewsKind.Ok, (await RunPlannedAsync(bay, work)).News.Kind);
        Assert.Contains(Kh2, card2.Names(string.Empty));
        var automatic = await AutomaticAsync(bay);
        Assert.Equal((CardNewsKind.Warn, "1 save couldn't be backed up"), (automatic.Kind, automatic.Headline));
        Assert.Empty(Backups().Versions(Kh2, Slot(bay, 1)));
    }

    // The list says of the part kept that it may be incomplete, under the title the questions use, though its icon.sys is
    // gone; known by its folder as the card lists it, so nothing is read for it, and a game's save over it since is no such part.
    [Fact]
    public async Task ThePartKeptIsListedAsOneThatMayBeIncompleteUnderItsTitle()
    {
        using var bay = TwoCards(out _, out var card2);
        await CardTakenOutAsync(bay, answered: true);

        var read = await MarkedAsync(bay, 1);
        Assert.Equal([(Kh2, true, Title), (Save3, false, null)], read.Read.Saves.OrderBy(row => row.Folder, StringComparer.Ordinal).Select(row => (row.Folder, row.Incomplete, row.NotedTitle)));

        // The same object while nothing changed, so what goes by the read isn't done again; and the read itself with none to mark.
        var plain = await TargetAsync(bay, 1);
        var notes = Backups().Incomplete();
        Assert.Same(notes.Mark(plain.Read), Backups().Incomplete().Mark(plain.Read));
        Assert.Same(plain.Read, IncompleteSaves.None.Mark(plain.Read));
        Assert.NotSame(plain.Read, notes.Mark(plain.Read));

        // Named so in what is asked and told of it, and on Backups on this PC.
        var plan = await CardActions.PlanDeleteAsync(Backups(), read, [read.Read.Saves.Single(row => row.Folder == Kh2)], _ => "A game", null, None);
        Assert.Equal("Delete " + Title + " from memory card 2?", plan.Question.Title);
        await RunAsync(plan.Choice(0, false)!);
        Assert.Equal(Title, Assert.Single(Backups().Versions(Kh2, Slot(bay, 1))).Title);

        card2.WithSave(Copied);
        Assert.All((await MarkedAsync(bay, 1)).Read.Saves, row => Assert.False(row.Incomplete));
    }

    // While its record still waits, nothing noted: by the record.
    [Fact]
    public async Task ASaveWhoseChangeWaitsIsListedAsOneThatMayBeIncomplete()
    {
        using var bay = TwoCards(out _, out _);
        var read = (await TargetAsync(bay, 0)).Read;

        var marked = IncompleteSaves.None.Mark(read, [(Kh2, "Loadout test 44")]);

        Assert.Equal((true, "Loadout test 44"), marked.Saves.Single(row => row.Folder == Kh2) is var row ? (row.Incomplete, row.NotedTitle) : default);
        Assert.Single(marked.Saves, each => each.Incomplete);
        Assert.Same(marked, IncompleteSaves.None.Mark(read, [(Kh2, "Loadout test 44")]));
    }

    // A part that reads to its listed end can be copied: the question and the news say what it is, the copy is known for one on its
    // card, though its files list otherwise there (the mode 0x0080 a card's driver marks a closed file with), and a whole save beside
    // it isn't.
    [Fact]
    public async Task ACopyOfThePartKeptIsToldAndListedAsOneToo()
    {
        using var bay = TwoCards(out var card1, out var card2);
        await CutRealWriteToAsync(bay, 1, [new WriteSave(Copied) { Title = Title }], request: 4);
        card1.Remove(Kh2);
        card2.Remove(DataBin);
        card2.WithFile(DataBin, Copied.Files[0].Data, DateTime.UtcNow, 0x8497);
        await AnswerAsync(bay, keep: true);
        var from = await MarkedAsync(bay, 1);

        var plan = await CardActions.PlanCopyAsync(
            new CopyFrom(from, null) { IsIncomplete = Backups().IsIncomplete }, [.. from.Read.Saves], [await TargetAsync(bay, 0)], null, [], _ => null, null, None);
        Assert.Equal("They stay on memory card 2 as well. " + Title + " may be incomplete, so a game may not load its copy either.", plan.Question.Body);
        Assert.Contains(" " + Title + " may be incomplete, so a game may not load its copy either. Leave both memory cards", plan.Question.Show!(0, true).Body, StringComparison.Ordinal);

        plan = await CardActions.PlanCopyAsync(
            new CopyFrom(from, null) { IsIncomplete = Backups().IsIncomplete }, [from.Read.Saves.Single(row => row.Folder == Kh2)], [await TargetAsync(bay, 0)], null, [], _ => null, null, None);
        Assert.Equal(("Copy " + Title + " to another card", "It stays on memory card 2 as well. It may be incomplete, so a game may not load the copy either."), (plan.Question.Title, plan.Question.Body));
        var news = await RunAsync(plan.Choice(0, false)!);

        Assert.Equal((CardNewsKind.Ok, "1 save copied to memory card 1", "It may be incomplete, as on memory card 2."), (news.Kind, news.Headline, news.Detail));
        Assert.Equal((true, Title), (await MarkedAsync(bay, 0)).Read.Saves.Single(row => row.Folder == Kh2) is var copy ? (copy.Incomplete, copy.NotedTitle) : default);
        Assert.Single((await MarkedAsync(bay, 0)).Read.Saves, row => row.Incomplete);
    }

    // It is no save to copy, move or export, and the words say what it is, not that the card is damaged.
    [Theory]
    [InlineData(CardWork.Copy)]
    [InlineData(CardWork.Move)]
    [InlineData(CardWork.Export)]
    public async Task ThePartKeptIsNoSaveToCopyMoveOrExport(CardWork work)
    {
        using var bay = TwoCards(out var card1, out var card2);
        await CardTakenOutAsync(bay, answered: true);
        card1.Remove(Kh2);
        var from = await TargetAsync(bay, 1);
        var row = from.Read.Saves.Single(each => each.Folder == Kh2);
        var file = Path.Combine(_root, "KH2.psu");

        var news = await RunAsync(work == CardWork.Export
            ? new ExportChoice(from, [row], new ExportPlace(file, IsFolder: false))
            : new CopyChoice(new CopyFrom(from, null), await TargetAsync(bay, 0), [row], DeleteAfter: work == CardWork.Move));

        Assert.NotEqual(CardNewsKind.Ok, news.Kind);
        Assert.Contains("it may be incomplete", news.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("damaged", news.Detail, StringComparison.Ordinal);
        Assert.False(File.Exists(file));
        Assert.DoesNotContain(Kh2, card1.Names(string.Empty));
        Assert.Contains(Kh2, card2.Names(string.Empty));

        // As the list marks it, Copy to… reads it and says so before anything is asked.
        if (work == CardWork.Copy)
        {
            var marked = await MarkedAsync(bay, 1);
            var plan = await CardActions.PlanCopyAsync(
                new CopyFrom(marked, null) { IsIncomplete = Backups().IsIncomplete }, [marked.Read.Saves.Single(each => each.Folder == Kh2)], [await TargetAsync(bay, 0)], null, [], _ => null, null, None);
            Assert.Equal([Title + " · left out: it may be incomplete, as a copy to a memory card didn't finish"], plan.Question.Items);
            Assert.Equal("It stays on memory card 2 as well.", plan.Question.Body);
            Assert.Null(plan.Choice(0, false));
        }
    }

    // A KINGDOM HEARTS II on memory card 1, and another save on each card.
    private static FakeLoadoutBay TwoCards(out FakeCard card1, out FakeCard card2)
    {
        card1 = new FakeCard().WithSave(Other).WithSave(Copied);
        card2 = new FakeCard().WithSave(Save(Save3, "Loadout test 3", ("icon.sys", 964), ("data.bin", 900)));
        return CardBay(card1, card2);
    }

    // The save copied to memory card 2, the card taken out in its first file's write: the card lists the file at 16,440 bytes and
    // reads 52. The next Connect asks, and when answered, with Keep it, the default.
    private async Task CardTakenOutAsync(FakeLoadoutBay bay, bool answered)
    {
        await CutRealWriteToAsync(bay, 1, [new WriteSave(Copied) { Title = Title }], request: 1);
        bay.Cards[1]!.PutUnreadable(DataBin, 16_440, Copied.Files[0].Data[..52], DateTime.UtcNow);
        await AnswerAsync(bay, keep: answered);
    }

    private async Task AnswerAsync(FakeLoadoutBay bay, bool keep)
    {
        var finding = Assert.Single(await FindAsync(bay));
        Assert.True(finding.Question!.CancelIsDefault);
        if (keep)
        {
            Assert.Null(await CardPutRight.ResolveAsync(finding, false, Connect(bay), Jobs(), Backups(), None));
            Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        }
    }

    private async Task CutRealWriteToAsync(FakeLoadoutBay bay, int slot, IReadOnlyList<CardOp> ops, int request)
    {
        var read = await ReadAsync(bay, slot);
        bay.HangUpOn = (BayWire.CommandPathWrite, bay.Commands.Count(seen => seen == BayWire.CommandPathWrite) + request);
        await Assert.ThrowsAsync<LoadoutBayException>(() => Real(bay, read, slot).ApplyAsync(ops, null, None));
        OplHddCardTests.Heal(bay);
    }

    // The part backed up once, apart: the bytes that did read.
    private void AssertPartKept(FakeLoadoutBay bay)
    {
        var kept = Assert.Single(Backups().Versions(Kh2, Slot(bay, 1)), version => version.Incomplete);
        Assert.Equal((52L, true), (kept.Bytes, kept.Usable));
    }

    // Memory card 2's automatic backup, as Connect runs it.
    private async Task<CardNews> AutomaticAsync(FakeLoadoutBay bay)
    {
        var store = Store();
        store.Seen(Key(bay), "192.168.77.2", OplHddCardTests.Started);
        var end = await AutoBackup.RunAsync(
            new AutoBackupRun(Key(bay), "849098096", "sign1", string.Empty),
            [(Real(bay, (await TargetAsync(bay, 1)).Read, 1), null)],
            Backups(),
            store,
            _ => null,
            new StillClock(OplHddCardTests.Started),
            new InlineProgress<CardNews>(_ => { }),
            None,
            None);
        return end.News!;
    }

    // A memory card as the tab reads it, with what its rules need.
    private async Task<CardTarget> TargetAsync(FakeLoadoutBay bay, int slot)
    {
        var read = await ReadAsync(bay, slot);
        var files = read.Saves.ToDictionary(row => row.Folder, row => (IReadOnlyList<string>)[.. row.Files.Select(file => file.Name)], StringComparer.Ordinal);
        read = read with { Facts = new CardFacts(CardKind.Ps2Slot, slot, files, [], [], [], [], MultiInstall: false) };
        return CardActions.Target(Real(bay, read, slot), read, []);
    }

    // The same, the saves known to be incomplete marked, as the tab's list has them.
    private async Task<CardTarget> MarkedAsync(FakeLoadoutBay bay, int slot)
    {
        var target = await TargetAsync(bay, slot);
        return target with { Read = Backups().Incomplete().Mark(target.Read) };
    }

    // What the user asks of the save on memory card 2, as the App plans it and the runner does it.
    private async Task<(IReadOnlyList<string> Items, CardNews News)> RunPlannedAsync(FakeLoadoutBay bay, CardWork work)
    {
        var on = await TargetAsync(bay, 1);
        var row = on.Read.Saves.Single(each => each.Folder == Kh2);
        switch (work)
        {
            case CardWork.BackUp:
                return ([], await RunAsync(new BackUpChoice(on, [row])));
            case CardWork.Delete:
                return ([], await RunAsync(CardActions.PlanDelete(on, [row], _ => null).Choice(0, false)!));
            case CardWork.Restore:
                var restore = await CardActions.PlanRestoreAsync(Backups(), on, Kh2, Slot(bay, 1), _ => null, null, None);
                return ([], await RunAsync(restore.Choice(0, false)!));
            case CardWork.Add:
                var add = await CardActions.PlanAddAsync(on, [("KH2.psu", new SaveFileRead(Copied, null))], _ => null, null, None, Backups().IsIncomplete);
                return (add.Question.Items, await RunAsync(add.Choice(0, false)!));
            default:
                var from = await TargetAsync(bay, 0);
                var copy = await CardActions.PlanCopyAsync(
                    new CopyFrom(from, null) { IsIncomplete = Backups().IsIncomplete }, [from.Read.Saves.Single(each => each.Folder == Kh2)], [on], null, [], _ => null, null, None);
                var shown = copy.Question.Show!(0, false);
                Assert.True(shown.CanConfirm, string.Join(" | ", shown.Items));
                return (shown.Items, await RunAsync(copy.Choice(0, false)!));
        }
    }

    private Task<CardNews> RunAsync(CardChoice choice, Func<DiscId, string?>? titleOf = null) =>
        new CardJobRunner(Backups(), Jobs(), new OperationLog(), new StillClock(OplHddCardTests.Started)) { TitleOf = titleOf ?? (_ => null) }.RunAsync(
            choice, _ => Task.FromResult<int?>(null), new InlineProgress<CardNews>(_ => { }), None);
}
