namespace Loadout.Core;

/// <summary>
/// A status headline too long for its line is shortened in its middle, where a long card's name is, never at its end,
/// where the verb is: "OPL's card for The Chronicles of Narnia: The Lion, the Witch and the Wardrobe wasn't put back" at 960 × 640.
/// </summary>
public sealed class HeadlineFitTests
{
    private const string Narnia = "OPL's card for The Chronicles of Narnia: The Lion, the Witch and the Wardrobe wasn't put back";

    // One unit a character, as a measure that stands in for the panel's type.
    private static double Width(string text) => text.Length;

    [Fact]
    public void P6TheVerbStaysAndTheNameIsShortenedInItsMiddle()
    {
        var shown = HeadlineFit.Middle(Narnia, 76, Width);

        Assert.True(shown.Length <= 76, shown);
        Assert.StartsWith("OPL's card for The Chronicles", shown, StringComparison.Ordinal);
        Assert.EndsWith("the Wardrobe wasn't put back", shown, StringComparison.Ordinal);
        Assert.Single(shown, c => c == '…');
        Assert.Equal("OPL's card for The Chronicles of Narnia:…e Witch and the Wardrobe wasn't put back", HeadlineFit.Middle(Narnia, 81, Width));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(93)]
    public void AHeadlineThatFitsIsAsItIs(double room) => Assert.Same(Narnia, HeadlineFit.Middle(Narnia, room, Width));

    // No room to speak of (the panel not laid out yet): the text as it is, which the panel then cuts at its end as before.
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void NoRoomLeavesItAsItIs(double room) => Assert.Same(Narnia, HeadlineFit.Middle(Narnia, room, Width));

    // As much as the room holds, the cut in the middle: what is kept of the start and of the end differ by one character at most.
    [Theory]
    [InlineData(60)]
    [InlineData(61)]
    public void TheCutIsInTheMiddleAndKeepsAllItCan(double room)
    {
        const string Busy = "Deleting from OPL's card for Tom Clancy's Splinter Cell: Chaos Theory · 3 of 12";
        var shown = HeadlineFit.Middle(Busy, room, Width);
        var at = shown.IndexOf('…', StringComparison.Ordinal);
        Assert.Equal(room, shown.Length);
        Assert.InRange(at - (shown.Length - at - 1), 0, 1);
        Assert.Equal((Busy[..at], Busy[(Busy.Length - (shown.Length - at - 1))..]), (shown[..at], shown[(at + 1)..]));
    }
}
