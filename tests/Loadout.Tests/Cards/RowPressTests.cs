namespace Loadout.Cards;

/// <summary>
/// A press of the mouse on the save list's rows (fix round 9b): what a click on one of several selected rows selects, when a
/// drag starts, and that it never takes a row the mouse only crossed.
/// </summary>
public sealed class RowPressTests
{
    private static readonly string[] All = ["A", "B", "C", "D", "E", "F"];

    private readonly RowPress<string> _press = new();

    [Fact]
    public void AClickOnOneOfSeveralSelectedLeavesThemSelectedUntilItIsLetGoThenSelectsItAlone()
    {
        Assert.True(_press.Down("C", 10, 10, plain: true, ["A", "B", "C", "D"]));
        Assert.Equal("C", _press.LetGo());

        // Once.
        Assert.Null(_press.LetGo());
    }

    [Fact]
    public void AnyOtherPressIsTheListsOwn()
    {
        Assert.False(_press.Down("E", 10, 10, plain: true, ["A", "B"]));
        Assert.Null(_press.LetGo());
        Assert.False(_press.Down("A", 10, 10, plain: true, ["A"]));
        Assert.Null(_press.LetGo());

        // Ctrl or Shift, or a double click.
        Assert.False(_press.Down("A", 10, 10, plain: false, ["A", "B"]));
        Assert.Null(_press.LetGo());

        // A scroll bar, a column header or the LOCKED heading.
        Assert.False(_press.Down(null, 10, 10, plain: true, ["A", "B"]));
        Assert.Null(_press.LetGo());
        Assert.False(_press.Moves(90, 90, down: true, 4, 4));
        Assert.Empty(_press.Takes(All));
    }

    [Fact]
    public void AButtonLetGoOutsideTheListSelectsNothingWhenItLaterComesUpInIt()
    {
        // The mouse comes back with the button up.
        Assert.True(_press.Down("C", 10, 10, plain: true, ["A", "C"]));
        Assert.False(_press.Moves(11, 10, down: false, 4, 4));
        Assert.Null(_press.LetGo());

        // Or a press elsewhere is dragged into the list: the list forgot its own as the mouse left it.
        Assert.True(_press.Down("C", 10, 10, plain: true, ["A", "C"]));
        _press.Forget();
        Assert.False(_press.Moves(90, 10, down: true, 4, 4));
        Assert.Null(_press.LetGo());
        Assert.Empty(_press.Takes(All));

        // A press on no row ends the one before it too.
        Assert.True(_press.Down("C", 10, 10, plain: true, ["A", "C"]));
        Assert.False(_press.Down(null, 10, 10, plain: true, ["A", "C"]));
        Assert.Null(_press.LetGo());
    }

    [Theory]
    [InlineData(13.9, 13.9, false)]
    [InlineData(14, 10, true)]
    [InlineData(10, 6, true)]
    [InlineData(5.5, 10, true)]
    public void ADragStartsOnceAsTheMousePassesTheSystemsDragDistance(double x, double y, bool starts)
    {
        _press.Down("B", 10, 10, plain: true, []);
        _press.Selects(["B"]);

        Assert.Equal(starts, _press.Moves(x, y, down: true, 4, 4));
        Assert.Equal(!starts, _press.Moves(50, 50, down: true, 4, 4));
        Assert.False(_press.Moves(90, 90, down: true, 4, 4));
    }

    [Fact]
    public void WhereNoDragMayStartAClickOnOneOfSeveralStillSelectsItAlone()
    {
        // The PS2's cards: their saves aren't dragged out, whatever the mouse does before it is let go.
        _press.Down("C", 10, 10, plain: true, ["A", "C"]);
        Assert.True(_press.Moves(30, 10, down: true, 4, 4));
        Assert.Equal("C", _press.LetGo());
    }

    [Fact]
    public void ADragTakesTheRowPressedNeverANeighbourTheMouseCrossed()
    {
        // B pressed at its edge: the list selects C as the mouse crosses it, before the drag distance is reached; what the list
        // selects after the press isn't asked for.
        _press.Down("B", 10, 10, plain: true, ["F"]);
        _press.Selects(["B"]);
        Assert.Equal(["B"], _press.Takes(All));
    }

    [Fact]
    public void ADragOfSeveralTakesThoseSelectedAsItWasPressed()
    {
        _press.Down("C", 10, 10, plain: true, ["A", "B", "C", "D"]);
        Assert.Equal(["A", "B", "C", "D"], _press.Takes(All));

        // Shift and a press on D, A the anchor, whether the mouse then crosses E, which the list selects too, or C, which takes D
        // out of its selection.
        _press.Down("D", 10, 10, plain: false, ["A"]);
        _press.Selects(["A", "B", "C", "D"]);
        Assert.Equal(["A", "B", "C", "D"], _press.Takes(All));

        // Ctrl and a press on B, which wasn't selected: both.
        _press.Down("B", 10, 10, plain: false, ["A"]);
        _press.Selects(["A", "B"]);
        Assert.Equal(["A", "B"], _press.Takes(All));
    }

    [Fact]
    public void ADragWithCtrlOfRowsSelectedTakesThemAll()
    {
        // Ctrl is how Windows' users ask for a copy; the press itself takes the row pressed out of the selection.
        _press.Down("C", 10, 10, plain: false, ["A", "B", "C"]);
        _press.Selects(["A", "B"]);
        Assert.Equal(["A", "B", "C"], _press.Takes(All));

        // The only one selected.
        _press.Down("B", 10, 10, plain: false, ["B"]);
        _press.Selects([]);
        Assert.Equal(["B"], _press.Takes(All));

        // Those before the press only for that: a plain press left the row pressed alone.
        _press.Down("B", 10, 10, plain: false, ["A", "B"]);
        _press.Selects(["B"]);
        Assert.Equal(["B"], _press.Takes(All));
    }

    [Fact]
    public void WhatTheListDidntSayIsNeverTaken()
    {
        // The row pressed is in neither selection known: it is all that is sure.
        _press.Down("B", 10, 10, plain: true, ["E", "F"]);
        Assert.Equal(["B"], _press.Takes(All));

        // Nor is anything of the press before.
        _press.Down("D", 10, 10, plain: false, ["A"]);
        _press.Selects(["A", "B", "C", "D"]);
        _press.Down("D", 10, 10, plain: true, ["F"]);
        Assert.Equal(["D"], _press.Takes(All));
    }

    [Fact]
    public void ARowGoneFromTheListIsNeverDragged()
    {
        // The card read again while the button is down.
        _press.Down("C", 10, 10, plain: true, ["A", "C"]);
        Assert.Empty(_press.Takes(["A", "B"]));

        // One of the others gone isn't taken, whichever selection the drag takes.
        _press.Down("C", 10, 10, plain: true, ["A", "B", "C"]);
        Assert.Equal(["B", "C"], _press.Takes(["B", "C"]));
        _press.Down("D", 10, 10, plain: false, ["A"]);
        _press.Selects(["A", "B", "C", "D"]);
        Assert.Equal(["A", "C", "D"], _press.Takes(["A", "C", "D", "E"]));
        Assert.Empty(_press.Takes(["A", "B", "C"]));
        _press.Down("C", 10, 10, plain: false, ["A", "B", "C"]);
        _press.Selects(["A", "B"]);
        Assert.Equal(["B", "C"], _press.Takes(["B", "C"]));
    }

    [Fact]
    public void WhateverTheMouseDoesADragTakesTheRowsSelectedByThePressThatStillShow()
    {
        var random = new Random(9);
        for (var round = 0; round < 2_000; round++)
        {
            var before = Some();
            var row = All[random.Next(All.Length)];
            var plain = random.Next(2) == 0;
            var pressed = before;
            if (!_press.Down(row, 10, 10, plain, before))
            {
                pressed = Some();
                _press.Selects(pressed);
            }

            var chosen = pressed.Contains(row) ? pressed : before.Contains(row) ? before : [row];
            var shown = Some();
            var takes = _press.Takes(shown);

            Assert.Equal(shown.Contains(row) ? chosen.Where(shown.Contains) : [], takes);
        }

        string[] Some() => [.. All.Where(_ => random.Next(2) == 0)];
    }
}
