using System.Net;

namespace Loadout.Bay;

public sealed class NetworkSearchTests
{
    private static readonly LocalNetwork Network = new(IPAddress.Parse("127.0.0.5"), 29);

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("0", false)]
    [InlineData("yes", false)]
    [InlineData("1", true)]
    [InlineData(" 1 ", true)]
    public void OnlyTheVariableSetToOneTurnsTheSearchOff(string? value, bool off)
    {
        var search = NetworkSearch.FromEnvironment(name => name == NetworkSearch.Variable ? value : null);

        Assert.Equal(off, search.Off);
    }

    [Fact]
    public async Task WithTheSwitchTheSearchIsNeverCalled()
    {
        var calls = 0;
        var asked = 0;
        var search = new NetworkSearch(
            off: true,
            () =>
            {
                asked++;
                return [Network];
            },
            (_, _, _) =>
            {
                calls++;
                return Task.FromResult<IReadOnlyList<FoundBay>>([new FoundBay(IPAddress.Parse("10.10.0.43"), "0.12.0", BayWire.ProtocolVersion, true)]);
            });

        Assert.Empty(search.Networks());
        Assert.Empty(await search.FindAsync([Network], null, CancellationToken.None));
        Assert.Equal(0, calls);
        Assert.Equal(0, asked);
    }

    [Fact]
    public async Task WithoutTheSwitchTheSearchRunsAsBefore()
    {
        var calls = 0;
        var bay = new FoundBay(IPAddress.Parse("10.10.0.43"), "0.12.0", BayWire.ProtocolVersion, true);
        var search = new NetworkSearch(
            off: false,
            () => [Network],
            (networks, _, _) =>
            {
                calls++;
                Assert.Equal([Network], networks);
                return Task.FromResult<IReadOnlyList<FoundBay>>([bay]);
            });

        Assert.Equal([Network], search.Networks());
        Assert.Equal([bay], await search.FindAsync([Network], null, CancellationToken.None));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void TheOffLineNamesTheSwitch()
    {
        Assert.Contains(NetworkSearch.Variable + "=1", NetworkSearch.OffLine, StringComparison.Ordinal);
    }
}
