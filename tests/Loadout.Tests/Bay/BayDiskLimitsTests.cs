using Loadout.Library;

namespace Loadout.Bay;

public sealed class BayDiskLimitsTests
{
    private static readonly BayHello Hello = new(BayWire.ProtocolVersion, "0.12.0", HasHardDisk: true);

    private static readonly BayDiskLimit Sony = new(BayDiskLimit.SonySectors, Sony: true, PartitionsPast: true);

    private static BayLibrary Read(BayDiskLimit? limit, bool told) =>
        new(Hello, new BayFreeSpace(BayDiskLimit.SonySectors, 0), Array.Empty<InstalledGameRow>()) { Limit = limit, LimitTold = told };

    [Fact]
    public void APs2IsAskedUntilItsLoadoutBayTellsTheLimit()
    {
        var limits = new BayDiskLimits();
        Assert.True(limits.ShouldAsk("192.168.77.2"));

        // A Loadout Bay before 0.12.0-dev.62, as before the update a Connect sends it: asked again next time.
        Assert.False(limits.Learn("192.168.77.2", Read(null, told: false)));
        Assert.True(limits.ShouldAsk("192.168.77.2"));
        Assert.Null(limits.For("192.168.77.2"));

        // The updated one tells it: learned once, kept for the session's later reads, and not asked again.
        Assert.True(limits.Learn("192.168.77.2", Read(Sony, told: true)));
        Assert.False(limits.ShouldAsk("192.168.77.2"));
        Assert.False(limits.ShouldAsk("192.168.77.2".ToUpperInvariant()));
        Assert.Equal(Sony, limits.For("192.168.77.2"));
        Assert.False(limits.Learn("192.168.77.2", Read(null, told: false)));
        Assert.Equal(Sony, limits.For("192.168.77.2"));
        Assert.True(limits.ShouldAsk("10.10.0.43"));
    }

    [Fact]
    public void ADiskWithNoLimitIsKnownToHaveNone()
    {
        var limits = new BayDiskLimits();

        Assert.True(limits.Learn("192.168.77.2", Read(null, told: true)));

        Assert.False(limits.ShouldAsk("192.168.77.2"));
        Assert.Null(limits.For("192.168.77.2"));
    }
}
