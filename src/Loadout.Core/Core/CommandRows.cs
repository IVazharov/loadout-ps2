namespace Loadout.Core;

/// <summary>One control of a command bar: its width, the room before it included, and how much of that room is left out at a row's start.</summary>
public readonly record struct CommandWidth(double Width, double Lead);

/// <summary>Where a control goes: its row, from 0, and its left edge, the room before it included.</summary>
public readonly record struct CommandPlace(int Row, double X);

/// <summary>
/// A page's command bar: its buttons from the left, going on in a row under it where the window is narrow, and what stands at its
/// right end, which stays on the first row. So no button is ever cut or gone.
/// </summary>
public static class CommandRows
{
    /// <summary>The places of the controls from the left; a collapsed one, of no width, takes no room.</summary>
    /// <param name="available">The bar's width.</param>
    /// <param name="left">The controls from the left, in their order.</param>
    /// <param name="rightWidth">The width of what stands at the right end; 0 for nothing.</param>
    /// <param name="gap">The least room between the two.</param>
    public static (IReadOnlyList<CommandPlace> Places, int Rows) Places(double available, IReadOnlyList<CommandWidth> left, double rightWidth, double gap)
    {
        ArgumentNullException.ThrowIfNull(left);
        var places = new CommandPlace[left.Count];
        var row = 0;
        var x = 0.0;
        for (var i = 0; i < left.Count; i++)
        {
            var (width, lead) = left[i];
            if (width <= 0)
            {
                continue;
            }

            var room = row == 0 && rightWidth > 0 ? available - rightWidth - gap : available;
            var start = x > 0 ? x : -lead;
            if (start + width > room && (x > 0 || row == 0 && rightWidth > 0))
            {
                row++;
                start = -lead;
            }

            places[i] = new CommandPlace(row, start);
            x = start + width;
        }

        return (places, row + 1);
    }

    /// <summary>
    /// The same bar with a box, such as Find a game, before what stands at the right end: as wide as there is room for, between
    /// <paramref name="least"/> and <paramref name="most"/>; where it has no room there, at the right end of the last row, or of one more.
    /// </summary>
    /// <param name="besideRight">The room between the box and what stands at the right end.</param>
    /// <param name="wasBeside">
    /// Whether it stood beside that so far: it then stays there down to its least width, and only comes there at its most. So a Cancel that shows
    /// while something runs takes some of its width, and never pushes the page below down a row.
    /// </param>
    public static (IReadOnlyList<CommandPlace> Places, CommandPlace Box, double BoxWidth, int Rows, bool IsBeside) WithBox(
        double available, IReadOnlyList<CommandWidth> left, double rightWidth, double gap, double least, double most, double besideRight, bool wasBeside)
    {
        var (places, rows) = Places(available, left, rightWidth, gap);
        double EndOf(int row) => places.Select((place, i) => left[i].Width > 0 && place.Row == row ? place.X + left[i].Width : 0).DefaultIfEmpty(0).Max();
        double RoomAfter(double end) => end > 0 ? gap : 0;

        var end = EndOf(0);
        var right = rightWidth > 0 ? rightWidth + besideRight : 0;
        var room = available - right - end - RoomAfter(end);
        if (room >= (wasBeside ? least : most))
        {
            var width = Math.Min(room, most);
            return (places, new CommandPlace(0, available - right - width), width, rows, true);
        }

        end = EndOf(rows - 1);
        room = rows > 1 ? available - end - RoomAfter(end) : 0;
        if (room < least)
        {
            (rows, room) = (rows + 1, available);
        }

        var own = Math.Min(Math.Max(room, 0), most);
        return (places, new CommandPlace(rows - 1, available - own), own, rows, false);
    }
}
