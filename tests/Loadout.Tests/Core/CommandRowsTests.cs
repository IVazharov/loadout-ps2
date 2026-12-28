namespace Loadout.Core;

public sealed class CommandRowsTests
{
    private static readonly CommandWidth[] Three = [new(100, 0), new(108, 8), new(108, 8)];

    [Fact]
    public void WhatFitsStaysOnOneRow()
    {
        var (places, rows) = CommandRows.Places(500, Three, 100, 16);

        Assert.Equal(1, rows);
        Assert.Equal([new CommandPlace(0, 0), new CommandPlace(0, 100), new CommandPlace(0, 208)], places);
    }

    [Fact]
    public void AButtonThatWouldTouchTheRightEndGoesOnTheNextRowAtItsStart()
    {
        var (places, rows) = CommandRows.Places(431, Three, 100, 16);

        Assert.Equal(2, rows);
        Assert.Equal(new CommandPlace(0, 100), places[1]);

        // Its own room before it is left out, so it lines up with the first.
        Assert.Equal(new CommandPlace(1, -8), places[2]);
    }

    [Fact]
    public void TheNextRowsHaveTheWholeWidth()
    {
        var (places, rows) = CommandRows.Places(320, [new(100, 0), new(158, 8), new(158, 8)], 150, 16);

        Assert.Equal(2, rows);
        Assert.Equal([0, 1, 1], places.Select(place => place.Row));
    }

    [Fact]
    public void ACollapsedButtonTakesNoRoom()
    {
        var (places, rows) = CommandRows.Places(500, [new(0, 0), new(108, 8)], 0, 16);

        Assert.Equal(1, rows);
        Assert.Equal(new CommandPlace(0, -8), places[1]);
    }

    // Find a game: before what stands at the right end, at the last row's right end where there is no room for all of it there, else on a row more.
    [Theory]
    [InlineData(700, 412, 0, 180, 1, true)] // 316 for the buttons, 100 and 8 for the right end
    [InlineData(621, 333, 0, 180, 1, true)] // 621 - 316 - 16 - 108 = 181
    [InlineData(619, 439, 1, 180, 2, false)]
    [InlineData(320, 224, 1, 96, 2, false)] // the second row, whose two buttons leave it 96
    [InlineData(230, 50, 2, 180, 3, false)] // one row more
    [InlineData(150, 0, 4, 150, 5, false)] // no wider than the bar
    public void TheBoxGoesWhereItHasRoom(double available, double left, int row, double width, int rows, bool beside)
    {
        var (_, box, boxWidth, count, isBeside) = CommandRows.WithBox(available, Three, 100, 16, 96, 180, 8, wasBeside: false);

        Assert.Equal((new CommandPlace(row, left), width, rows, beside), (box, boxWidth, count, isBeside));
    }

    // Cancel shows at the right end while something runs: the box gives way to it, and the page below never moves down a row for it.
    [Fact]
    public void ACancelThatComesAndGoesMovesNoRow()
    {
        var without = CommandRows.WithBox(640, Three, 100, 16, 96, 180, 8, wasBeside: false);
        var with = CommandRows.WithBox(640, Three, 180, 16, 96, 180, 8, without.IsBeside);
        Assert.Equal((1, 180), (without.Rows, without.BoxWidth));
        Assert.Equal((1, 120), (with.Rows, with.BoxWidth));
        Assert.Equal(without.Box, CommandRows.WithBox(640, Three, 100, 16, 96, 180, 8, with.IsBeside).Box);
    }

    [Fact]
    public void TheBoxCoversNoButtonHoweverNarrowTheBar()
    {
        foreach (var width in Enumerable.Range(50, 700))
        {
            foreach (var was in new[] { false, true })
            {
                var (places, box, boxWidth, _, _) = CommandRows.WithBox(width, Three, 100, 16, 96, 180, 8, was);
                Assert.True(box.X >= 0 && box.X + boxWidth <= (box.Row == 0 ? width - 108 : width), width + " " + was);
                Assert.All(places.Select((place, i) => (place, To: place.X + Three[i].Width)).Where(at => at.place.Row == box.Row), at => Assert.True(at.To <= box.X));
            }
        }
    }

    [Fact]
    public void NothingIsLeftOutHoweverNarrowTheBar()
    {
        foreach (var width in Enumerable.Range(50, 700))
        {
            var (places, _) = CommandRows.Places(width, Three, 100, 16);
            var taken = places.Select((place, i) => (place.Row, From: place.X + Three[i].Lead, To: place.X + Three[i].Width)).ToList();

            Assert.All(taken, at => Assert.True(at.From >= 0));
            foreach (var row in taken.GroupBy(at => at.Row))
            {
                Assert.True(row.Count() == 1 || row.Max(at => at.To) <= (row.Key == 0 ? width - 116 : width));
                Assert.True(row.Zip(row.Skip(1)).All(pair => pair.First.To <= pair.Second.From));
            }
        }
    }
}
