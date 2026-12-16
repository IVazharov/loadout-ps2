namespace Loadout.Cards;

/// <summary>
/// Tester J's J6 (fix round 10b): while the Memory cards tab is shown, a cheap check every <see cref="Pcsx2Watch.Every"/> sees
/// PCSX2 close or start, and this PC's cards are read again once for each change, so its slot cards become writable or only
/// read without another tab opened.
/// </summary>
public sealed class Pcsx2WatchTests
{
    private readonly Pcsx2Watch _watch = new();

    [Fact]
    public void BeforeThisPcIsReadNothingIsAsked()
    {
        Assert.False(_watch.Changed(true));
        Assert.False(_watch.Changed(false));
        Assert.InRange(Pcsx2Watch.Every, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void Pcsx2ClosingOrStartingAsksForOneReadEach()
    {
        _watch.Listed(true);
        Assert.False(_watch.Changed(true));

        // PCSX2 closed: one read, not one per check while it runs.
        Assert.True(_watch.Changed(false));
        Assert.False(_watch.Changed(false));
        Assert.False(_watch.Changed(false));

        // The read lists it closed: nothing more until it starts again.
        _watch.Listed(false);
        Assert.False(_watch.Changed(false));
        Assert.True(_watch.Changed(true));
        Assert.False(_watch.Changed(true));
    }

    [Fact]
    public void AChangeUndoneBeforeTheReadAsksNothingAndAnotherAsksAgain()
    {
        // Closed and started again before the read came: that read lists it as it is then, so nothing more is asked; closed
        // once more, it is asked again.
        _watch.Listed(true);
        Assert.True(_watch.Changed(false));
        Assert.False(_watch.Changed(true));
        Assert.True(_watch.Changed(false));
        _watch.Listed(false);
        Assert.False(_watch.Changed(false));
    }
}
