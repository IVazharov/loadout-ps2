using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Copy to… never lists its own card among its targets: each card the tab makes for a job is
/// frozen to its read (<see cref="ICard.AsRead"/>), so the source and the target of one card are two objects; on a PS2 that gives no
/// console ID their source can't be told by its key either, yet they are still the same card.
/// </summary>
public sealed class CopySourceAmongTargetsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loadout-copy-source-").FullName;
    private readonly CardJobs _jobs;

    public CopySourceAmongTargetsTests() => _jobs = new CardJobs(new SaveBackupStore(TestDatabase.At(Path.Combine(_root, "data", "loadout.sqlite"))), Path.Combine(_root, "data"));

    public void Dispose() => TempDirectory.Delete(_root);

    [Theory]
    [InlineData(null)]
    [InlineData("c0ffee")]
    public void TheSameCardIsTheSourceWhateverItsReadAndAnotherSlotIsNot(string? consoleKey)
    {
        var read = new CardRead(CardState.Ready, 8_000, 8_000, [], null, null, null);
        var (one, two) = (Card(consoleKey, 0, read), Card(consoleKey, 1, read));

        var source = CardActions.Target(one, read, []);

        Assert.True(CardActions.IsSource(source, CardActions.Target(one, read, [])));
        Assert.True(CardActions.IsSource(source, CardActions.Target(one, read with { FreeKb = 7_000 }, [])));
        Assert.False(CardActions.IsSource(source, CardActions.Target(two, read, [])));
        Assert.False(CardActions.IsSource(null, CardActions.Target(one, read, [])));
    }

    private RealCard Card(string? consoleKey, int slot, CardRead read) =>
        new(_ => throw new LoadoutBayException("Not connected in this test."), slot, CardSource.OfSlot(consoleKey, slot), _jobs, () => read);
}
