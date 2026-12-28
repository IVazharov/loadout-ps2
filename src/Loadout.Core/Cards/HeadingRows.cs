namespace Loadout.Cards;

/// <summary>
/// How the Memory cards tab's heading stands over its card's line: the card's name and its
/// links on one row, the muted line under both at full width; the links on a row of their own only where they leave the name too
/// little: less than <see cref="LeastName"/>, or less than the whole name, so what is under the heading stays where it
/// is from one card to the next of names that fit.
/// </summary>
public static class HeadingRows
{
    /// <summary>The least room a card's name keeps beside its links: "MEMORY CARD 1", or the start of a longer one.</summary>
    public const double LeastName = 120;

    /// <summary>True when the links fit beside the name.</summary>
    public static bool Beside(double available, double links) => links <= 0 || available - links >= LeastName;

    /// <summary>
    /// True when the links fit beside the name, <paramref name="name"/> its whole width: they leave it <see cref="LeastName"/>, and
    /// all of it, so a long name with its backup's date is never cut where a row of its own would show it. A name that
    /// fits keeps the links beside it, so cards of short names keep what is under the heading in place.
    /// </summary>
    public static bool Beside(double available, double links, double name) => Beside(available, links) && (links <= 0 || available - links >= name);
}
