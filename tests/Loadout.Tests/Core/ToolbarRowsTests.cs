namespace Loadout.Core;

public class ToolbarRowsTests
{
    private const double Gap = 12;

    // The Memory cards tab's toolbar as it measures: Back up, Copy to…, Restore… and Delete…; Add from a file…; Find a save, as
    // narrow and as wide as it gets; "2 selected · 596 KB".
    private const double Buttons = 379;
    private const double Add = 140;
    private const double BoxLeast = 96;
    private const double BoxMost = 180;
    private const double Count = 111;

    [Fact]
    public void AWideToolbarIsOneRowWithTheBoxAtItsRightEnd()
    {
        var places = Places(900, Count);

        Assert.Equal(1, places.Rows);
        Assert.Equal((new ToolbarPlace(0, 720), 180), (places.Box, places.BoxWidth));
        Assert.Equal(new ToolbarPlace(0, 568), places.RightButton);
        Assert.Equal(new ToolbarPlace(0, 391), places.Count);
        Assert.Equal(Buttons, places.ButtonsWidth);
    }

    [Fact]
    public void InTheDefaultWindowTheBoxIsNarrowerAndTheCountIsLeftOut()
    {
        // 1180 px: 644 for the toolbar. SAVE DETAILS says how many are selected.
        var places = Places(644, Count);

        Assert.Equal((1, (ToolbarPlace?)null), (places.Rows, places.Count));
        Assert.Equal((new ToolbarPlace(0, 543), 101), (places.Box, places.BoxWidth));
        Assert.Equal(new ToolbarPlace(0, 391), places.RightButton);
    }

    [Fact]
    public void WithoutRoomForTheBoxItGoesToASecondRowNeverAButton()
    {
        var places = Places(600, Count);

        Assert.Equal(2, places.Rows);
        Assert.Equal(new ToolbarPlace(0, 460), places.RightButton);
        Assert.Equal((new ToolbarPlace(1, 420), 180), (places.Box, places.BoxWidth));
        Assert.Equal(new ToolbarPlace(1, 0), places.Count);
    }

    [Fact]
    public void WithoutRoomForAddItGoesToTheSecondRowBeforeTheBox()
    {
        // A window of 1000 px: 464 for the toolbar, where Add would cover Delete….
        var places = Places(464, Count);

        Assert.Equal(2, places.Rows);
        Assert.Equal((new ToolbarPlace(1, 284), 180), (places.Box, places.BoxWidth));
        Assert.Equal(new ToolbarPlace(1, 132), places.RightButton);
        Assert.Equal(new ToolbarPlace(1, 0), places.Count);
    }

    [Fact]
    public void ButtonsWiderThanTheToolbarWrapInItsWidth()
    {
        var places = ToolbarRows.Places(360, Buttons, Add, BoxLeast, BoxMost, 0, Gap);

        Assert.Equal(360, places.ButtonsWidth);
        Assert.Equal((1, 1, 2), (places.RightButton.Row, places.Box.Row, places.Rows));

        // Narrower than Add and the box together: a row for each.
        places = ToolbarRows.Places(240, Buttons, Add, BoxLeast, BoxMost, 0, Gap);
        Assert.Equal((1, 2, 180, 3), (places.RightButton.Row, places.Box.Row, places.BoxWidth, places.Rows));
    }

    [Fact]
    public void WithoutTheBoxTheToolbarIsAsItWas()
    {
        // A card with no saves has no box: Add at the right end.
        var places = ToolbarRows.Places(644, Buttons, Add, BoxLeast, 0, 0, Gap);
        Assert.Equal((new ToolbarPlace(0, 504), 1), (places.RightButton, places.Rows));

        // Backups on this PC and a whole-card backup have no Add: the box beside the buttons as soon as it fits.
        places = ToolbarRows.Places(644, Buttons, 0, BoxLeast, BoxMost, 0, Gap);
        Assert.Equal((new ToolbarPlace(0, 464), 1), (places.Box, places.Rows));
    }

    [Fact]
    public void NoPartCoversAnotherNorLeavesTheToolbarAndTheCountMovesNothing()
    {
        for (var available = 360.0; available <= 1_400; available += 7)
        {
            foreach (var (add, box) in new[] { (Add, BoxMost), (Add, 0), (0, BoxMost), (0.0, 0.0) })
            {
                var still = ToolbarRows.Places(available, Buttons, add, BoxLeast, box, 0, Gap);
                Assert.Null(still.Count);
                foreach (var count in new[] { 70, Count, 340 })
                {
                    var places = ToolbarRows.Places(available, Buttons, add, BoxLeast, box, count, Gap);
                    Assert.Equal(still, places with { Count = null });
                    Assert.True(box == 0 || places.BoxWidth is >= BoxLeast and <= BoxMost);
                    var parts = new (ToolbarPlace Place, double Width)[]
                        {
                            (new ToolbarPlace(0, 0), places.ButtonsWidth), (places.RightButton, add), (places.Box, places.BoxWidth), (places.Count ?? default, places.Count is null ? 0 : count),
                        }
                        .Where(part => part.Width > 0)
                        .ToList();
                    Assert.All(parts, part => Assert.InRange(part.Place.Left, 0, available - part.Width));
                    Assert.All(parts, part => Assert.InRange(part.Place.Row, 0, places.Rows - 1));
                    foreach (var one in parts)
                    {
                        Assert.DoesNotContain(parts, other => other != one && other.Place.Row == one.Place.Row
                            && other.Place.Left < one.Place.Left + one.Width + Gap && one.Place.Left < other.Place.Left + other.Width + Gap);
                    }
                }
            }
        }
    }

    private static ToolbarPlaces Places(double available, double count) => ToolbarRows.Places(available, Buttons, Add, BoxLeast, BoxMost, count, Gap);
}
