namespace Loadout.Core;

/// <summary>
/// A part laid out under a list: <see cref="Height"/> is the height it asks for; given less than <see cref="Least"/>
/// (its label and one row, say) it gets none, so no sliver of it shows.
/// </summary>
public readonly record struct ListPart(double Height, double Least = 0);

/// <summary>
/// The arithmetic of a list with parts under it, top to bottom (the Apps page's list, APP DETAILS and MORE APPS), kept
/// free of WPF so it can be tested. Every height is the one its part is laid out at and none is more than there is room
/// for, so a list's scroll viewer sees what is visible and each of its rows can be scrolled to.
/// </summary>
public static class ListThenRest
{
    /// <summary>
    /// The heights of the list and of each part in <paramref name="parts"/>, in <paramref name="available"/> (which may be
    /// infinite). The list gets its floor first (<paramref name="listFloor"/>, its label, header and four rows), or what
    /// the first part leaves when that is less; the first part (APP DETAILS) gets its height; the others (MORE APPS) get
    /// what is left, in turn, each at most its height and none when that is less than its least; then the list grows
    /// towards <paramref name="list"/>, the height of its rows, and what is still free stays at the bottom.
    /// </summary>
    public static double[] Heights(double available, double list, double listFloor, IReadOnlyList<ListPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var heights = new double[parts.Count + 1];
        var wanted = Math.Max(Math.Max(0, list), Math.Max(0, listFloor));
        if (double.IsPositiveInfinity(available))
        {
            heights[0] = wanted;
            for (var i = 0; i < parts.Count; i++)
            {
                heights[i + 1] = Math.Max(0, parts[i].Height);
            }

            return heights;
        }

        var room = double.IsNaN(available) ? 0 : Math.Max(0, available);
        var under = parts.Count > 0 ? Math.Max(0, parts[0].Height) : 0;
        var floor = Math.Min(Math.Max(0, listFloor), Math.Max(0, room - under));
        var left = room - floor;
        for (var i = 0; i < parts.Count; i++)
        {
            var height = Math.Min(Math.Max(0, parts[i].Height), left);
            if (i > 0 && height < parts[i].Height && height < parts[i].Least)
            {
                height = 0;
            }

            heights[i + 1] = height;
            left -= height;
        }

        heights[0] = floor + Math.Min(wanted - floor, left);
        return heights;
    }
}
