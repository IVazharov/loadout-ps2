using System.Globalization;
using System.Text;

namespace Loadout.Core;

/// <summary>
/// The one rule of the boxes that find by what is typed: Find a save on the Memory cards tab, and Find a game on Installed Games, Install and
/// Artwork.
/// </summary>
public static class FindText
{
    /// <summary>
    /// Whether what is <paramref name="typed"/> finds something of these <paramref name="names"/> and disc ID: every word of it is a part of one
    /// of them, whatever its case and accents ("pokemon" finds "Pokémon"), or of the disc ID with or without its signs ("SLUS-21005",
    /// "SLUS_210.05" and "slus21005" are one). No word finds everything.
    /// </summary>
    public static bool Matches(string? typed, string? discId, params IReadOnlyList<string?> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var words = Plain(typed ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return true;
        }

        var parts = names.Append(discId).OfType<string>().Select(Plain).ToList();
        if (DiscId.TryParse(discId, out var disc))
        {
            parts.Add(disc.OplFileStem);
        }

        var bare = Bare(discId ?? string.Empty);
        return words.All(word => parts.Exists(part => part.Contains(word, StringComparison.OrdinalIgnoreCase))

            // Its signs left out, where the word has a letter: "2.1" is no part of a disc ID.
            || (word.Any(char.IsAsciiLetter) && Bare(word) is { Length: > 0 } id && bare.Contains(id, StringComparison.OrdinalIgnoreCase)));
    }

    private static string Bare(string text) => string.Concat(text.Where(char.IsAsciiLetterOrDigit));

    // Letters without their accents, full-width ones as the keyboard has them, and one kind of apostrophe.
    private static string Plain(string text)
    {
        if (text.All(char.IsAscii))
        {
            return text;
        }

        var plain = new StringBuilder(text.Length);
        foreach (var letter in text.Normalize(NormalizationForm.FormKD))
        {
            if (letter is >= '\u0300' and <= '\u036F' && CharUnicodeInfo.GetUnicodeCategory(letter) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            plain.Append(letter is '\u2018' or '\u2019' ? '\'' : letter);
        }

        return plain.ToString();
    }
}
