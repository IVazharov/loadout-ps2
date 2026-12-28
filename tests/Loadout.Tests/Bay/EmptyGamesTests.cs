namespace Loadout.Bay;

/// <summary>What Installed Games' card says while the page has no list.</summary>
public sealed class EmptyGamesTests
{
    private static EmptyGames First(bool carriesBay, BayOnStick? onStick = null) => EmptyGames.Of(noGamesOnPs2: false, everConnected: false, carriesBay, onStick);

    // Before any PS2 was ever connected: what Loadout Bay is and how it gets onto the PS2, with the way to the README's Get started.
    [Fact]
    public void TheFirstPageSaysWhatLoadoutBayIsAndPutsItOnAStick()
    {
        var card = First(carriesBay: true);

        Assert.Equal("Connect your PS2", card.Headline);
        Assert.Equal("Loadout Bay is Loadout's program for the PS2. Put it on a USB stick, start it on the PS2 with wLaunchELF, then press Connect.", card.Detail);
        Assert.True(card.OffersGuide && card.OffersStick);
        Assert.Empty(card.Steps);

        // A slim PS2 without a hard disk needs none of it.
        Assert.Equal("No hard disk in your PS2, like a slim one? Plug a USB stick into this PC and pick it at GAMES ON.", card.WithoutHardDisk);
        Assert.Equal(card.WithoutHardDisk, First(carriesBay: false).WithoutHardDisk);
    }

    // A build without the file inside, as a developer's may be, has nothing to put there.
    [Fact]
    public void WithoutLoadoutBayInsideItSaysWhereItIs()
    {
        var card = First(carriesBay: false, new BayOnStick(BayStickThing.Stick, false));

        Assert.Equal(
            "Loadout Bay is Loadout's program for the PS2, a download of its own. Copy its loadout-bay.elf to a USB stick, start it on the PS2 with wLaunchELF, then press Connect.",
            card.Detail);
        Assert.True(card.OffersGuide);
        Assert.False(card.OffersStick);
        Assert.Empty(card.Steps);
    }

    [Theory]
    [InlineData(BayStickThing.Stick, "Plug the stick into the PS2 and turn the PS2 on.")]
    [InlineData(BayStickThing.Disk, "Plug the disk into the PS2 and turn the PS2 on.")]
    [InlineData(BayStickThing.Card, "Put the card in a USB card reader, plug that into the PS2 and turn the PS2 on.")]
    public void OnceItIsOnAStickTheCardIsWhatToDoOnThePs2(BayStickThing on, string first)
    {
        var card = First(carriesBay: true, new BayOnStick(on, ExFat: false));

        Assert.Equal(("Start Loadout Bay on the PS2", ""), (card.Headline, card.Detail));
        Assert.Equal(
            [
                new("1.", first),
                new("2.", "Start wLaunchELF (the PS2's menu may call it LaunchELF or uLaunchELF). Open FileBrowser, then mass:, then loadout-bay.elf. Circle opens."),
                new("3.", "When the TV says \"Ready for the PC\", press Connect here."),
            ],
            card.Steps);
        Assert.True(card.OffersGuide && card.OffersStick);
        Assert.Empty(card.WithoutHardDisk);
    }

    [Fact]
    public void AnExFatStickThatShowsEmptyIsExplainedThere() => Assert.EndsWith(
        "Circle opens.\nIs mass: empty? Then your wLaunchELF can't read exFAT: use a FAT32 stick.",
        First(carriesBay: true, new BayOnStick(BayStickThing.Stick, ExFat: true)).Steps[1].Text,
        StringComparison.Ordinal);

    [Fact]
    public void WhoeverConnectedOnceIsntToldAgain()
    {
        var on = new BayOnStick(BayStickThing.Stick, false);
        Assert.Equal(
            new EmptyGames("No game list yet", "Start Loadout Bay on the PS2, then Connect.", OffersGuide: false),
            EmptyGames.Of(noGamesOnPs2: false, everConnected: true, carriesBay: true, on));

        // Connected, and there are none: Install is the way on, whatever was known before.
        var none = new EmptyGames("No games on the PS2's hard disk yet", "Install sends disc images to Loadout Bay, and they show here.", OffersGuide: false);
        Assert.Equal(none, EmptyGames.Of(noGamesOnPs2: true, everConnected: true, carriesBay: true, null));
        Assert.Equal(none, EmptyGames.Of(noGamesOnPs2: true, everConnected: false, carriesBay: true, on));
        Assert.Empty(none.WithoutHardDisk);
    }
}
