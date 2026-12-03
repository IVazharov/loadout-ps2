using Loadout.Core;

namespace Loadout.Cards;

/// <summary>What a save's folder name and title say about its game.</summary>
public static class SaveNames
{
    private const int DiscIdOffset = 2;
    private const int DiscIdLength = 10;

    /// <summary>
    /// The disc ID in a save's folder name, such as <c>SLUS-21005</c> in <c>BASLUS-21005KH2S00</c>: after a <c>B</c> and
    /// a region's letter. Null for any other name.
    /// </summary>
    public static DiscId? DiscIdOf(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return folder.Length >= DiscIdOffset + DiscIdLength
            && folder[0] == 'B'
            && char.IsAsciiLetterUpper(folder[1])
            && DiscId.TryParse(folder.Substring(DiscIdOffset, DiscIdLength), out var discId)
                ? discId
                : null;
    }

    /// <summary>
    /// Loadout's title for a save's second line, or null when there is none or the first line,
    /// <paramref name="title"/>, already starts with it, whatever its case, spaces and signs.
    /// </summary>
    public static string? SecondLine(string title, string? loadoutTitle)
    {
        ArgumentNullException.ThrowIfNull(title);
        return string.IsNullOrWhiteSpace(loadoutTitle)
            || LettersAndDigits(title).StartsWith(LettersAndDigits(loadoutTitle), StringComparison.OrdinalIgnoreCase)
                ? null
                : loadoutTitle;
    }

    private static string LettersAndDigits(string text) => string.Concat(text.Where(char.IsLetterOrDigit));
}
