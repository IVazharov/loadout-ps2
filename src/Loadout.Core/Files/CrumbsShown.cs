namespace Loadout.Files;

/// <summary>Which parts of a folder's path show where not all fit: the last ones, "… ›" before them.</summary>
public static class CrumbsShown
{
    /// <summary>
    /// The first part shown of those with <paramref name="widths"/>, each with the mark after it, in <paramref name="available"/>: the first of
    /// all where they fit, else as many of the last as fit beside the <paramref name="ellipsis"/>. The last always shows, cut where even
    /// that is too long.
    /// </summary>
    public static int From(IReadOnlyList<double> widths, double ellipsis, double available)
    {
        ArgumentNullException.ThrowIfNull(widths);
        if (widths.Sum() <= available)
        {
            return 0;
        }

        var (from, used) = (widths.Count - 1, ellipsis + widths[^1]);
        while (from > 1 && used + widths[from - 1] <= available)
        {
            used += widths[--from];
        }

        return from;
    }
}
