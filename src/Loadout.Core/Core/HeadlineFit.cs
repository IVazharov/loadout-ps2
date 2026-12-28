namespace Loadout.Core;

/// <summary>
/// A status headline too long for its line, shortened in its middle rather than cut at its end: a long card's or
/// game's name sits in the middle of a headline, and what happened to it at its end ("OPL's card for The Chronicles of Narnia: The
/// Lion, the Witch and the Wardrobe wasn't put back") or at its start ("Deleting from …"), so both ends stay.
/// </summary>
public static class HeadlineFit
{
    /// <summary>The fewest characters of the text kept around the "…"; with less room the text is left as it is, the panel's to cut.</summary>
    public const int Fewest = 8;

    /// <summary>
    /// <paramref name="text"/> as it is where <paramref name="width"/> gives it no wider than <paramref name="room"/>; else the most of
    /// its start and its end, as many characters of each (the start one more where they are odd), around a "…", that fit. As it is
    /// too where fewer than <see cref="Fewest"/> characters would fit, as before the panel is laid out.
    /// </summary>
    public static string Middle(string text, double room, Func<string, double> width)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(width);
        if (text.Length <= Fewest || width(text) <= room || width(Cut(text, Fewest)) > room)
        {
            return text;
        }

        // The most characters kept that fit: the width grows with what is kept.
        var (fits, over) = (Fewest, text.Length);
        while (over - fits > 1)
        {
            var keep = (fits + over) / 2;
            (fits, over) = width(Cut(text, keep)) <= room ? (keep, over) : (fits, keep);
        }

        return Cut(text, fits);
    }

    // The text's first and last characters, keep of them in all, around a "…".
    private static string Cut(string text, int keep)
    {
        var start = (keep + 1) / 2;
        return string.Concat(text.AsSpan(0, start), "…", text.AsSpan(text.Length - (keep - start)));
    }
}
