namespace Loadout.Cards;

/// <summary>
/// The heading over a card's line: the links stand beside the name while they leave it room, by
/// their own width alone, so what is under the heading never moves from one card to the next of the same links.
/// </summary>
public sealed class HeadingRowsTests
{
    [Theory]

    // The smallest window: one link of a card a game uses, two of an unused one's, and a whole-card backup's three.
    [InlineData(426, 150, true)]
    [InlineData(426, 276, true)]
    [InlineData(426, 326, false)]
    [InlineData(360, 276, false)]

    // The usual one.
    [InlineData(646, 326, true)]
    [InlineData(420, 300, true)]
    [InlineData(419.9, 300, false)]

    // None: nothing to put anywhere.
    [InlineData(50, 0, true)]
    public void TheLinksAreBesideTheNameWhileTheyLeaveItRoom(double available, double links, bool beside) => Assert.Equal(beside, HeadingRows.Beside(available, links));

    // A name the links would cut, such as a long title with its backup's date, gets the row to itself; one that fits
    // beside them keeps them there, whatever its length.
    [Theory]
    [InlineData(846, 326, 600, false)]
    [InlineData(846, 326, 520, true)]
    [InlineData(846, 326, 900, false)]
    [InlineData(646, 326, 120, true)]
    [InlineData(426, 0, 900, true)]
    public void ANameTheLinksWouldCutGetsTheRowToItself(double available, double links, double name, bool beside) =>
        Assert.Equal(beside, HeadingRows.Beside(available, links, name));
}
