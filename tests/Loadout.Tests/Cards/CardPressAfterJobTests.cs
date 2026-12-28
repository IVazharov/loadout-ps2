using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;

namespace Loadout.Cards;

/// <summary>
/// A job on a memory card pressed while the tab's read after the last job is still under way:
/// on a console that read takes seconds, and until it lands the tab lists the card as it was before the last job. The job waits
/// for that read, as the news' links do (<see cref="CardsReadAgain.PressWaits"/>, then <see cref="CardsReadAgain.ThenAsync"/>),
/// and is pressed again by what it lists, so it is never refused for the change the last job made ("changed since Loadout read
/// it"), and never judged against an older read.
/// </summary>
public sealed class CardPressAfterJobTests : IDisposable
{
    private const string Host = "127.0.0.1";

    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-press-").FullName;
    private readonly StillClock _clock = new(SaveBackupsTests.NextMorning);
    private readonly CardJobs _jobs;
    private readonly SaveBackups _backups;

    // The tab's last read of each slot.
    private readonly CardRead[] _listed = new CardRead[2];

    public CardPressAfterJobTests()
    {
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(_root, "data", "loadout.sqlite")));
        _jobs = new CardJobs(store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(store, _jobs, () => Path.Combine(_root, "PS2 Saves"), _ => null, _clock);
    }

    public enum First
    {
        Delete,
        Add,
        Copy,
    }

    public enum Second
    {
        Delete,
        CopyTo,
        Format,
    }

    public void Dispose() => TempDirectory.Delete(_root);

    // Delete… after a delete, Copy to… and Delete… after an add, Format… after a copy; the second pressed
    // as the tab presses it, while the read after the first is under way, its yes once that read landed.
    [Theory]
    [InlineData(First.Delete, Second.Delete)]
    [InlineData(First.Add, Second.CopyTo)]
    [InlineData(First.Add, Second.Delete)]
    [InlineData(First.Copy, Second.Format)]
    public async Task AJobPressedWhileTheReadAfterTheLastIsUnderWayWaitsForItAndGoesByIt(First first, Second second)
    {
        using var bay = Bay();
        await ListAsync(bay);
        var landing = new TaskCompletionSource();
        var again = new CardsReadAgain(async () =>
        {
            var (one, two) = (await ReadAsync(bay, 0), await ReadAsync(bay, 1));
            await landing.Task;
            return () => (_listed[0], _listed[1]) = (one, two);
        });

        again.JobBegins();
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(FirstChoice(first, bay))).Kind);
        again.JobEnded();
        var reading = again.ReadAsync();

        // Pressed now: the job waits for the read, behind its busy line, then is pressed again by what the tab lists.
        var command = second switch { Second.Delete => CardCommand.Delete, Second.CopyTo => CardCommand.CopyTo, _ => CardCommand.Format };
        Assert.True(again.PressWaits(command, [CardKind.Ps2Slot]));
        var told = 0;
        again.JobBegins();
        var wait = again.ThenAsync(() => 0, () => told++, None);
        landing.SetResult();
        await wait.WaitAsync(TimeSpan.FromSeconds(30));
        again.JobEnded();
        await reading.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(1, told);
        Assert.False(again.PressWaits(command, [CardKind.Ps2Slot]));

        again.JobBegins();
        var news = await RunAsync(SecondChoice(second, bay));
        again.JobEnded();

        Assert.Equal(CardNewsKind.Ok, news.Kind);
        Assert.NotEqual(CardTexts.CardChanged("memory card 1").Headline, news.Headline);
        Assert.NotEqual(CardTexts.CardChanged("memory card 2").Headline, news.Headline);
        Assert.Empty(_jobs.OpenFor(CardSource.OfSlot(Key(bay), 0)));
    }

    // The control: the same press judged by the read from before the first job is refused for nothing, as before this round.
    [Fact]
    public async Task ByTheReadFromBeforeTheLastJobItWouldBeRefused()
    {
        using var bay = Bay();
        await ListAsync(bay);
        Assert.Equal(CardNewsKind.Ok, (await RunAsync(FirstChoice(First.Delete, bay))).Kind);

        Assert.Equal(CardTexts.CardChanged("memory card 1"), await RunAsync(SecondChoice(Second.Delete, bay)));
    }

    // Which presses wait: a job that reads or changes a memory card in the PS2, while the read after the last job hasn't landed,
    // or failed, or is owed; never one that changes only this PC or works on OPL's cards alone, nor what opens a folder.
    [Fact]
    public async Task OnlyAJobOnAMemoryCardWaitsAndOnlyWhileTheReadIsBehind()
    {
        var (fails, landing) = (false, new TaskCompletionSource());
        var again = new CardsReadAgain(async () =>
        {
            await landing.Task;
            return fails ? throw new LoadoutBayException("The connection to Loadout Bay was lost.") : () => { };
        });
        Assert.False(again.PressWaits(CardCommand.Delete, [CardKind.Ps2Slot]));

        var reading = again.ReadAsync();
        foreach (var command in new[] { CardCommand.BackUp, CardCommand.BackUpWholeCard, CardCommand.Export, CardCommand.CopyTo, CardCommand.Restore, CardCommand.Delete, CardCommand.AddFromFile, CardCommand.Format })
        {
            Assert.True(again.PressWaits(command, [CardKind.OplOnDrive, CardKind.Ps2Slot]));
            Assert.False(again.PressWaits(command, [CardKind.OplOnHdd, CardKind.Pcsx2File, CardKind.Pcsx2Folder, CardKind.OplOnDrive, CardKind.WholeBackup]));
            Assert.NotNull(CardsReadAgain.WaitsAs(command));
        }

        foreach (var command in new[] { CardCommand.DeleteCard, CardCommand.PutCardBack, CardCommand.DeleteBackups, CardCommand.DeleteThisBackup, CardCommand.KeepBackup, CardCommand.WayOut, CardCommand.Eject, CardCommand.OpenFolder, CardCommand.ShowInFolder, CardCommand.ShowTheBackups })
        {
            Assert.False(again.PressWaits(command, [CardKind.Ps2Slot]));
            Assert.Null(CardsReadAgain.WaitsAs(command));
        }

        landing.SetResult();
        await reading;
        Assert.False(again.PressWaits(CardCommand.Delete, [CardKind.Ps2Slot]));

        // A read that failed leaves the cards listed from before: the next press reads them again first.
        fails = true;
        await Assert.ThrowsAsync<LoadoutBayException>(again.ReadAsync);
        Assert.True(again.PressWaits(CardCommand.Delete, [CardKind.Ps2Slot]));
        fails = false;
        Assert.Equal(1, await again.ThenAsync(() => 1, () => { }, None));
        Assert.False(again.PressWaits(CardCommand.Delete, [CardKind.Ps2Slot]));

        // Owed, as after another page gave the PS2 a card while the tab wasn't shown.
        await again.ChangedAsync(shown: false);
        Assert.True(again.PressWaits(CardCommand.Format, [CardKind.Ps2Slot]));
    }

    // Cancel during "Reading the PS2's memory cards" ends with the news of the job pressed, stopped with nothing done,
    // never with the news of the job before it, which could read as if the save just cancelled was deleted.
    [Fact]
    public async Task ACancelledWaitEndsWithItsOwnStoppedNews()
    {
        var again = new CardsReadAgain(() => new TaskCompletionSource<Action?>().Task);
        _ = again.ReadAsync();
        using var stop = new CancellationTokenSource();
        var waiting = again.ThenAsync(() => 0, stop.Cancel, stop.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        Assert.Equal((CardNewsKind.Warn, "Deleting stopped", "Nothing was deleted."), CardsReadAgain.Stopped(CardWork.Delete) is var news ? (news.Kind, news.Headline, news.Detail) : default);
        Assert.Equal(("Formatting stopped", "Nothing on the card changed."), CardsReadAgain.Stopped(CardWork.Format) is var format ? (format.Headline, format.Detail) : default);
        Assert.Null(CardsReadAgain.Stopped(CardWork.Delete).Link);
    }

    // A format of a card swapped since the read its question was made from reads and backs up nothing of the card in the
    // slot: it stops at the card's top folder, before its first save, and counts no save of that card.
    [Fact]
    public async Task AFormatOfACardSwappedSinceItsReadBacksUpNothing()
    {
        using var bay = Bay();
        await ListAsync(bay);
        var on = Target(bay, 0);
        bay.Cards[0] = new FakeCard().WithSave(Game(7)).WithSave(Game(8));
        var told = new List<CardNews>();

        var news = await new CardJobRunner(_backups, _jobs, new OperationLog(), _clock)
            .RunAsync(new FormatChoice(on, new FormatVerdict(null, [])), _ => throw new InvalidOperationException("No question was expected."), new InlineProgress<CardNews>(told.Add), None);

        Assert.Equal(CardTexts.CardChanged("memory card 1"), news);
        Assert.Empty(_backups.WholeCards());
        Assert.DoesNotContain(told, each => (each.Headline + " " + each.Detail).Contains(" of 2", StringComparison.Ordinal));
        Assert.Equal(["BASLUS-99907LOADOUT7", "BASLUS-99908LOADOUT8"], bay.Cards[0]!.Names(string.Empty));
    }

    private static SaveContent Game(int n) => Save($"BASLUS-9990{n}LOADOUT{n}", "Loadout test " + n, ("icon.sys", 964), ("list.ico", 1_000), ("data.bin", 2_000));

    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.Cards[0] = new FakeCard().WithSave(Game(1)).WithSave(Game(2)).WithSave(Game(3));
        bay.Cards[1] = new FakeCard().WithSave(Game(5));
        return bay;
    }

    private static string Key(FakeLoadoutBay bay) => BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey!;

    private static async Task<CardRead> ReadAsync(FakeLoadoutBay bay, int slot)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return (await Ps2CardReader.ReadAsync(client, await client.GetConsoleInfoAsync(), null, None)).Cards[slot];
    }

    private async Task ListAsync(FakeLoadoutBay bay) => (_listed[0], _listed[1]) = (await ReadAsync(bay, 0), await ReadAsync(bay, 1));

    // The card of a slot as the tab makes it for a job: by what the tab lists now, frozen to that read.
    private CardTarget Target(FakeLoadoutBay bay, int slot)
    {
        var card = new RealCard(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), slot, CardSource.OfSlot(Key(bay), slot), _jobs, () => _listed[slot]);
        return CardActions.Target(card, _listed[slot], []) with { CantTake = null };
    }

    private SaveRow Row(int slot, int game) => _listed[slot].Saves.Single(row => row.Folder == Game(game).Folder);

    private CardChoice FirstChoice(First first, FakeLoadoutBay bay) => first switch
    {
        First.Delete => new DeleteChoice(Target(bay, 0), [Row(0, 1)], []),
        First.Add => new AddChoice(Target(bay, 0), [Game(6)]),
        _ => new CopyChoice(new CopyFrom(Target(bay, 0), null), Target(bay, 1), [Row(0, 1)], false),
    };

    private CardChoice SecondChoice(Second second, FakeLoadoutBay bay) => second switch
    {
        Second.Delete => new DeleteChoice(Target(bay, 0), [Row(0, 2)], []),
        Second.CopyTo => new CopyChoice(new CopyFrom(Target(bay, 0), null), Target(bay, 1), [Row(0, 2)], false),
        _ => new FormatChoice(Target(bay, 1), new FormatVerdict(null, [])),
    };

    private Task<CardNews> RunAsync(CardChoice choice) =>
        new CardJobRunner(_backups, _jobs, new OperationLog(), _clock)
            .RunAsync(choice, _ => throw new InvalidOperationException("No question was expected."), new InlineProgress<CardNews>(_ => { }), None);
}
