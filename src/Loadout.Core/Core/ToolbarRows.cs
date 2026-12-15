namespace Loadout.Core;

/// <summary>A toolbar part's place: its row, from 0, and how far from the left it starts.</summary>
public readonly record struct ToolbarPlace(int Row, double Left);

/// <summary>
/// Where a toolbar's parts go (<see cref="ToolbarRows.Places"/>): its buttons, at the start of the first row, with the width
/// they get, in which they wrap; the button at its right; its filter box, with its width; its count, null when it is left
/// out; and how many rows there are.
/// </summary>
public sealed record ToolbarPlaces(double ButtonsWidth, ToolbarPlace RightButton, ToolbarPlace Box, double BoxWidth, ToolbarPlace? Count, int Rows);

/// <summary>
/// The arithmetic of the Memory cards tab's toolbar, kept free of WPF so it can be tested: no part ever covers another or is
/// pushed out of sight, and nothing moves as the selection, and with it the count, changes, the list under the toolbar
/// neither, so a second Ctrl+click never lands on another row than the one aimed at.
/// </summary>
public static class ToolbarRows
{
    /// <summary>
    /// The places in <paramref name="available"/>, <paramref name="gap"/> between parts; a part of width 0 isn't there. All on one
    /// row, the box at its right end, between <paramref name="boxLeast"/> and <paramref name="boxMost"/> wide, and the right
    /// button before it, when they fit; else the box at the right end of a second row; else the right button there too, before
    /// the box. The count goes after the buttons, else to the left end of the second row, where it fits beside the others;
    /// nowhere, it is left out, as SAVE DETAILS says it too.
    /// </summary>
    public static ToolbarPlaces Places(double available, double buttons, double rightButton, double boxLeast, double boxMost, double count, double gap)
    {
        var room = Math.Max(0, available);
        var left = Math.Min(Math.Max(0, buttons), room);
        var hasButton = rightButton > 0;
        var hasBox = boxMost > 0;

        // The right button and the box by what the buttons leave; the count is never asked, so it moves neither.
        var used = hasButton ? buttons + gap + rightButton : buttons;
        var buttonRow = used <= room ? 0 : 1;
        var boxRow = 0;
        var boxRoom = room - used - gap;
        if (boxRoom < boxLeast)
        {
            boxRow = 1;
            boxRoom = hasButton && buttonRow == 1 ? room - rightButton - gap : room;
            if (boxRoom < boxLeast)
            {
                boxRow = 2;
                boxRoom = room;
            }
        }

        var boxWidth = hasBox ? Math.Min(boxMost, boxRoom) : 0;
        var boxLeft = room - boxWidth;
        var buttonLeft = Math.Max(0, (hasBox && boxRow == buttonRow ? boxLeft - gap : room) - rightButton);
        var rows = 1 + Math.Max(hasButton ? buttonRow : 0, hasBox ? boxRow : 0);

        ToolbarPlace? countPlace = null;
        for (var row = 0; count > 0 && countPlace is null && row < rows; row++)
        {
            var from = row == 0 ? left + gap : 0;
            var to = hasButton && buttonRow == row ? buttonLeft - gap : hasBox && boxRow == row ? boxLeft - gap : room;
            countPlace = from + count <= to ? new ToolbarPlace(row, from) : null;
        }

        return new ToolbarPlaces(left, new ToolbarPlace(buttonRow, buttonLeft), new ToolbarPlace(boxRow, boxLeft), boxWidth, countPlace, rows);
    }
}
