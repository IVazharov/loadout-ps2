using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;

namespace Loadout.Cards;

/// <summary>
/// A read of the PS2's memory cards that comes while a job of the Memory cards tab asks or runs:
/// the card in the slot was swapped, the tab reads the new one between the press and the yes, and the yes, said of the old
/// card, must never reach the new one. Two guards, each enough alone: such a read is kept owed until the job ends
/// (<see cref="CardsReadAgain"/>), and the job checks the card against the read its question was made from
/// (<see cref="ICard.AsRead"/>).
/// </summary>
public sealed class CardReadWhileAskedTests : IDisposable
{
    private const string Host = "127.0.0.1";

    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-asked-").FullName;
    private readonly StillClock _clock = new(SaveBackupsTests.NextMorning);
    private readonly CardJobs _jobs;
    private readonly SaveBackups _backups;

    // The tab's last read of the slot.
    private CardRead _listed = null!;

    public CardReadWhileAskedTests()
    {
        var store = new SaveBackupStore(TestDatabase.At(Path.Combine(_root, "data", "loadout.sqlite")));
        _jobs = new CardJobs(store, Path.Combine(_root, "data"));
        _backups = new SaveBackups(store, _jobs, () => Path.Combine(_root, "PS2 Saves"), _ => null, _clock);
    }

    public enum Job
    {
        Format,
        Delete,
        DeleteForGood,
    }

    /// <summary>When the read comes: not at all, while the question is open, or begun before the press and landing then.</summary>
    public enum Comes
    {
        Never,
        WhileAsked,
        BegunBefore,
    }

    public static TheoryData<Job, Comes> Kept => new()
    {
        { Job.Format, Comes.Never },
        { Job.Format, Comes.WhileAsked },
        { Job.Format, Comes.BegunBefore },
        { Job.Delete, Comes.Never },
        { Job.Delete, Comes.WhileAsked },
        { Job.Delete, Comes.BegunBefore },
        { Job.DeleteForGood, Comes.Never },
        { Job.DeleteForGood, Comes.WhileAsked },
        { Job.DeleteForGood, Comes.BegunBefore },
    };

    public void Dispose() => TempDirectory.Delete(_root);

    // The first guard alone: the job's card goes by whatever the tab lists.
    [Theory]
    [MemberData(nameof(Kept))]
    public async Task AReadThatComesWhileAJobAsksWaitsForItsEnd(Job job, Comes comes)
    {
        using var bay = Bay(OldCard());
        _listed = await ReadAsync(bay);
        var other = OtherCard();
        var landing = new TaskCompletionSource();
        var again = new CardsReadAgain(async () =>
        {
            var read = await ReadAsync(bay);
            await landing.Task;
            return () => _listed = read;
        });
        Task reads = Task.CompletedTask;
        if (comes == Comes.BegunBefore)
        {
            bay.Cards[0] = other;
            reads = again.ChangedAsync(shown: true);
        }

        again.JobBegins();
        var on = new CardTarget(Real(bay), _listed, "Memory card 1", null, []);
        bay.Cards[0] = other;
        if (comes == Comes.WhileAsked)
        {
            reads = again.ChangedAsync(shown: true);
        }

        landing.SetResult();
        await reads.WaitAsync(TimeSpan.FromSeconds(30));

        await ChangesNothingAsync(bay, other, job, on);

        // The job over, the tab lists the card that is in the slot now; nothing is read for a read that never came.
        Assert.Equal(3, _listed.Saves.Count);
        again.JobEnded();
        await again.ShownAsync();
        Assert.Equal(comes == Comes.Never ? 3 : 2, _listed.Saves.Count);
    }

    // The second guard alone: the tab lists the new card, yet the job's question was made from the old one's read.
    [Theory]
    [InlineData(Job.Format)]
    [InlineData(Job.Delete)]
    [InlineData(Job.DeleteForGood)]
    public async Task AJobChecksTheCardAgainstTheReadItsQuestionWasMadeFrom(Job job)
    {
        using var bay = Bay(OldCard());
        _listed = await ReadAsync(bay);
        var on = CardActions.Target(Real(bay), _listed, []) with { CantTake = null };
        var other = OtherCard();
        bay.Cards[0] = other;
        _listed = await ReadAsync(bay);

        await ChangesNothingAsync(bay, other, job, on);
    }

    // A job that waits for the read gets it, with a change another page made meanwhile, and after that wait no other is shown.
    [Fact]
    public async Task AJobThatWaitsForTheReadGetsTheNewestAndNoneAfterIt()
    {
        var (there, listed, reads) = (1, 0, 0);
        TaskCompletionSource? hold = null;
        var again = new CardsReadAgain(async () =>
        {
            reads++;
            var read = there;
            if (hold is { } wait)
            {
                await wait.Task;
            }

            return () => listed = read;
        });
        await again.ReadAsync();
        again.JobBegins();
        there = 2;
        await again.ChangedAsync(shown: true);
        Assert.Equal((1, 1), (listed, reads));

        var told = 0;
        Assert.Equal(2, await again.ThenAsync(() => listed, () => told++, None));
        Assert.Equal((1, 2), (told, reads));

        // Its question is asked now: what comes due is kept for its end, where one read is enough.
        there = 3;
        await again.ChangedAsync(shown: true);
        await again.ReadAsync();
        Assert.Equal((2, 2), (listed, reads));
        again.JobEnded();
        await again.ShownAsync();
        Assert.Equal((3, 3), (listed, reads));
        await again.ShownAsync();
        Assert.Equal(3, reads);

        // A wait that Cancel stops leaves the read to the job's end too, also one already under way.
        again.JobBegins();
        there = 4;
        hold = new TaskCompletionSource();
        await again.ChangedAsync(shown: true);
        using var stop = new CancellationTokenSource();
        var click = again.ThenAsync(() => listed, () => { }, stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => click);
        hold.SetResult();
        Assert.Equal(3, listed);
        hold = null;
        again.JobEnded();
        await again.ShownAsync();
        Assert.Equal(4, listed);
    }

    // A read already under way doesn't settle what another page changed after it began.
    [Fact]
    public async Task AReadUnderWayDoesNotSettleAChangeMadeSince()
    {
        var (there, listed) = (1, 0);
        var landing = new TaskCompletionSource();
        var again = new CardsReadAgain(async () =>
        {
            var read = there;
            await landing.Task;
            return () => listed = read;
        });
        var first = again.ReadAsync();
        there = 2;
        await again.ChangedAsync(shown: false);
        landing.SetResult();
        await first;
        Assert.Equal(1, listed);

        await again.ShownAsync();
        Assert.Equal(2, listed);
    }

    private static SaveContent Game(int n) => Save($"BASLUS-9990{n}LOADOUT{n}", "Loadout test " + n, ("icon.sys", 964), ("list.ico", 1_000), ("data.bin", 2_000));

    // The card the question is about: its first save is on the other card too, by its name, as any game's is.
    private static FakeCard OldCard() => new FakeCard().WithSave(Game(1)).WithSave(Game(2)).WithSave(Game(3));

    private static FakeCard OtherCard() => new FakeCard().WithSave(Game(1)).WithSave(Game(4));

    private static FakeLoadoutBay Bay(FakeCard card)
    {
        var bay = new FakeLoadoutBay(version: Ps2CardReader.MinBayVersion);
        bay.Cards[0] = card;
        bay.Cards[1] = null;
        return bay;
    }

    private static async Task<CardRead> ReadAsync(FakeLoadoutBay bay)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return (await Ps2CardReader.ReadAsync(client, await client.GetConsoleInfoAsync(), null, None)).Cards[0];
    }

    private RealCard Real(FakeLoadoutBay bay) => new(
        ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), 0, CardSource.OfSlot(BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey!, 0), _jobs, () => _listed);

    // The yes: "changed since Loadout read it", and the card in the slot as it was.
    private async Task ChangesNothingAsync(FakeLoadoutBay bay, FakeCard there, Job job, CardTarget on)
    {
        var first = on.Read.Saves[0];
        CardChoice choice = job switch
        {
            Job.Format => new FormatChoice(on, new FormatVerdict(null, [])),
            Job.Delete => new DeleteChoice(on, [first], []),
            _ => new DeleteChoice(on, [], [first]),
        };

        var news = await new CardJobRunner(_backups, _jobs, new OperationLog(), _clock)
            .RunAsync(choice, _ => throw new InvalidOperationException("No question was expected."), new InlineProgress<CardNews>(_ => { }), None);

        Assert.Equal(CardTexts.CardChanged("memory card 1"), news);
        Assert.Equal(["BASLUS-99901LOADOUT1", "BASLUS-99904LOADOUT4"], there.Names(string.Empty));
        Assert.DoesNotContain(bay.Commands, command => command is BayWire.CommandPathDelete or BayWire.CommandCardFormat);
        Assert.Empty(_jobs.OpenFor(on.Card.Source));
    }
}
