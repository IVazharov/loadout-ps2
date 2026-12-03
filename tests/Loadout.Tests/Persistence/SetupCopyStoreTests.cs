namespace Loadout.Persistence;

public sealed class SetupCopyStoreTests : IDisposable
{
    private const string Settings = "mc0:/OPL/conf_opl.cfg";

    private const string Network = "mc0:/OPL/conf_network.cfg";

    private static readonly DateTimeOffset Started = new(2026, 11, 27, 10, 42, 5, TimeSpan.FromHours(2));

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-setup-store-").FullName;

    private string Database => Path.Combine(_root, "loadout.sqlite");

    public void Dispose() => TempDirectory.Delete(_root);

    private static string Hash(char digit) => new(digit, 64);

    private SetupCopy Copy(string saveId, string ps2Path, int day, long size) =>
        new(saveId, ps2Path, new DateTimeOffset(2026, 11, day, 10, 0, 0, TimeSpan.Zero), size, Hash('a'), Path.Combine(_root, saveId, "copy"));

    [Fact]
    public void CopiesAreListedNewestFirst()
    {
        var store = new SetupCopyStore(Database);
        var oldest = Copy("2026-11-25 10.00.00", Settings, 25, 10);
        var newest = Copy("2026-11-27 10.00.00", Settings, 27, 11);
        var newestNetwork = Copy("2026-11-27 10.00.00", Network, 27, 12);
        var middle = Copy("2026-11-26 10.00.00", Settings, 26, 13);
        var elsewhere = Copy("2026-11-27 10.00.00", "hdd0:+OPL/conf_opl.cfg", 27, 14);
        store.Add(oldest);
        store.Add(newest);
        store.Add(newestNetwork);
        store.Add(middle);
        store.Add(elsewhere);

        var reopened = new SetupCopyStore(Database);
        Assert.Equal([newest, middle, oldest], reopened.For(Settings));
        Assert.Equal([newest, middle, oldest], reopened.For("MC0:/OPL/CONF_OPL.CFG"));
        // A save's copies come in the order they were kept.
        Assert.Equal([newest, newestNetwork, elsewhere], reopened.OfSave("2026-11-27 10.00.00"));
        Assert.Empty(reopened.For("mc1:/OPL/conf_opl.cfg"));
    }

    [Fact]
    public void ANoteOfAWriteIsKeptPerAddressAndCleared()
    {
        var store = new SetupCopyStore(Database);
        var first = new PendingWrite("192.168.77.2", Settings, 120, Hash('a'), Started);
        var other = new PendingWrite("192.168.77.3", Settings, 130, Hash('b'), Started);
        store.Note(first);
        store.Note(other);

        Assert.Equal([first], store.Pending("192.168.77.2"));

        // A second note for the same address and file takes the first one's place.
        var again = first with { Size = 140, Sha256 = Hash('c'), Started = Started.AddMinutes(1) };
        store.Note(again);
        Assert.Equal([again], new SetupCopyStore(Database).Pending("192.168.77.2"));

        store.Clear("192.168.77.2", Settings);

        Assert.Empty(store.Pending("192.168.77.2"));
        Assert.Equal([other], store.Pending("192.168.77.3"));
        Assert.Empty(store.Pending("192.168.77.4"));

        // An address's notes come oldest first.
        var earlier = new PendingWrite("192.168.77.3", Network, 150, Hash('d'), Started.AddMinutes(-5));
        store.Note(earlier);
        Assert.Equal([earlier, other], store.Pending("192.168.77.3"));
    }
}
