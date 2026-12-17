using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using Loadout.Updates;
using static Loadout.Cards.CardFixtureBuilder;

namespace Loadout.Cards;

/// <summary>
/// I1 of fix round 16's re-review: the part a card taken out leaves of a copy always reads short (the driver put its size on the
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

        Assert.Equal((CardNewsKind.Info, "1 save may be incomplete, so it's kept apart"), (news.Kind, news.Headline));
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
            Assert.Contains("It may be incomplete, so it's kept apart.", news.Detail, StringComparison.Ordinal);
        }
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
    }

    // A KINGDOM HEARTS II on memory card 1, and another save on each card.
    private static FakeLoadoutBay TwoCards(out FakeCard card1, out FakeCard card2)
    {
        card1 = new FakeCard().WithSave(Other).WithSave(Copied);
        card2 = new FakeCard().WithSave(Save(Save3, "Loadout test 3", ("icon.sys", 964), ("data.bin", 900)));
        return CardBay(card1, card2);
    }

    // The save copied to memory card 2, the card taken out in its first file's write: the card lists the file at 16,440 bytes and
    // reads 52, as the owner's did. The next Connect asks, and when answered, with Keep it, the default.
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

    private Task<CardNews> RunAsync(CardChoice choice) =>
        new CardJobRunner(Backups(), Jobs(), new OperationLog(), new StillClock(OplHddCardTests.Started)).RunAsync(
            choice, _ => Task.FromResult<int?>(null), new InlineProgress<CardNews>(_ => { }), None);
}
