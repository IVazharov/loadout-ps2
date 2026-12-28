using System.Net;

namespace Loadout.Bay;

/// <summary>Each Loadout Bay found on the network is asked for its console key, in the one turn there is.</summary>
public sealed class Ps2SearchTests
{
    private static string Info(string id) =>
        "romver=0160EC20020319\nhdd_boot=unknown\nopl_partition=+OPL\nopl_free=66756608\napa_jail=0\n" + (id.Length == 0 ? "" : "console_id=" + id + "\n");

    private static string? Key(string id) => BayConsoleInfo.Parse(Info(id)).ConsoleKey;

    private static FoundBay At(string address) => new(IPAddress.Parse(address), "0.12.0", 4, true);

    [Fact]
    public async Task EachOneFoundIsAskedForItsKeyAndNothingElse()
    {
        using var first = new FakeLoadoutBay(at: IPAddress.Parse("127.79.4.1")) { ConsoleInfo = Info("AAAA") };
        using var second = new FakeLoadoutBay(at: IPAddress.Parse("127.79.4.2")) { ConsoleInfo = Info("BBBB") };
        using var keyless = new FakeLoadoutBay(at: IPAddress.Parse("127.79.4.3")) { ConsoleInfo = Info("") };
        var turn = new BayTurn();

        var asked = await Ps2Search.AskAsync(turn, [At("127.79.4.1"), At("127.79.4.2"), At("127.79.4.3"), At("127.79.4.4")], TimeSpan.FromSeconds(3), CancellationToken.None);

        Assert.Equal([Key("AAAA"), Key("BBBB"), null, null], asked.Select(ps2 => ps2.Key));
        Assert.Equal(["127.79.4.1", "127.79.4.2", "127.79.4.3", "127.79.4.4"], asked.Select(ps2 => ps2.Bay.Address.ToString()));
        Assert.Null(turn.Holder);
        foreach (var bay in new[] { first, second, keyless })
        {
            Assert.Equal([BayWire.CommandHello, BayWire.CommandConsoleInfo], bay.Commands);
        }
    }

    // One that takes the connection and says no more doesn't hold the others up for its whole wait.
    [Fact]
    public async Task OneThatDoesntSayInTimeIsFoundWithoutItsKey()
    {
        using var silent = new FakeLoadoutBay(at: IPAddress.Parse("127.79.4.1"));
        using var let = new ManualResetEventSlim();
        silent.BeforeCommand = command =>
        {
            if (command == BayWire.CommandConsoleInfo)
            {
                let.Wait(TimeSpan.FromSeconds(20));
            }
        };
        using var second = new FakeLoadoutBay(at: IPAddress.Parse("127.79.4.2")) { ConsoleInfo = Info("BBBB") };

        var asked = await Ps2Search.AskAsync(new BayTurn(), [At("127.79.4.1"), At("127.79.4.2")], TimeSpan.FromSeconds(1), CancellationToken.None);
        let.Set();

        Assert.Equal([null, Key("BBBB")], asked.Select(ps2 => ps2.Key));
    }

    [Fact]
    public async Task ACancelledAskEndsAndGivesTheTurnBack()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var turn = new BayTurn();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ps2Search.AskAsync(turn, [At("127.79.4.1")], TimeSpan.FromSeconds(1), stop.Token));
        Assert.Null(turn.Holder);
    }
}
