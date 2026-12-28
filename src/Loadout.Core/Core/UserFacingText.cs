namespace Loadout.Core;

/// <summary>
/// Sentences for failures the app already detects. Logs keep one line.
/// A stack trace is not the message.
/// </summary>
public static partial class UserFacingText
{
    public const string UnsupportedMultiTrack =
        "Unsupported multi-track image. A PS2 game partition holds one data track, so the audio tracks would be lost. The tracks were not removed.";

    /// <summary>
    /// A text with U+2060 WORD JOINER after each slash that a letter, a digit or another slash follows, so a line of a
    /// dialog doesn't break in the middle of a path or a link, as after "PS2_HDD/" in "PS2_HDD/PS2BBL.ELF", and each "KB", "MB" or
    /// "GB" kept beside its number (<see cref="KeepUnitsWhole"/>). For text that is shown, never for one that is copied, logged or
    /// compared.
    /// </summary>
    public static string KeepPathsWhole(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = KeepUnitsWhole(text);
        if (!text.Contains('/', StringComparison.Ordinal))
        {
            return text;
        }

        var kept = new System.Text.StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length; i++)
        {
            kept.Append(text[i]);
            if (text[i] == '/' && i + 1 < text.Length && (char.IsLetterOrDigit(text[i + 1]) || text[i + 1] is '/' or '_' or '.' or '[' or '('))
            {
                kept.Append('\u2060');
            }
        }

        return kept.ToString();
    }

    /// <summary>
    /// A text as it is shown, each "KB", "MB" or "GB" after its number joined to it by a no-break space, so no line breaks between
    /// them: "7,974\u00A0KB free of 8,000\u00A0KB"; so too a count of saves or games ("3\u00A0saves"),
    /// a date ("27\u00A0Nov\u00A02026") and "WHOLE\u2011CARD", with a no-break hyphen.
    /// </summary>
    public static string KeepUnitsWhole(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = Counted().Replace(text, "\u00A0");
        text = Dated().Replace(text, "$1\u00A0$2\u00A0$3");
        text = text.Replace("WHOLE-CARD", "WHOLE\u2011CARD", StringComparison.Ordinal);
        var shown = text.ToCharArray();
        for (var i = 1; i + 2 < shown.Length; i++)
        {
            if (shown[i] == ' ' && char.IsAsciiDigit(shown[i - 1]) && shown[i + 1] is 'K' or 'M' or 'G' && shown[i + 2] == 'B'
                && (i + 3 == shown.Length || !char.IsLetterOrDigit(shown[i + 3])))
            {
                shown[i] = '\u00A0';
            }
        }

        return new string(shown);
    }

    /// <summary>
    /// A question's text as it is shown, its last word joined to the one before by a no-break space where it is one short word, so a
    /// line never holds "done." alone. For text that is shown, never for one that is copied, logged or compared.
    /// </summary>
    /// <param name="longest">How long a word counts as short, its full stop included.</param>
    public static string NoLoneLastWord(string text, int longest = 5)
    {
        ArgumentNullException.ThrowIfNull(text);
        var trimmed = text.TrimEnd();
        var space = trimmed.LastIndexOf(' ');
        return space > 0 && trimmed.Length - space - 1 <= longest ? string.Concat(text.AsSpan(0, space), "\u00A0", text.AsSpan(space + 1)) : text;
    }

    // The space between a number and "saves", "save", "games" or "game" ending a word.
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<=\d) (?=(?:saves?|games?)(?![\p{L}\p{N}]))", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex Counted();

    // A date as Loadout writes it, "27 Nov 2026".
    [System.Text.RegularExpressions.GeneratedRegex(@"(?<![\p{L}\p{N}])(\d{1,2}) (Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec) (\d{4})(?![\p{L}\p{N}])", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex Dated();

    public static string Describe(string? detail)
    {
        var line = FirstLine(detail);
        if (line.Length == 0)
        {
            return "The operation finished with no detail.";
        }

        if (line.Contains("multi-track", StringComparison.OrdinalIgnoreCase))
        {
            return UnsupportedMultiTrack;
        }

        return line.Length <= 300 ? line : line[..300];
    }

    public static string FirstLine(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return string.Empty;
        }

        var text = detail.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var line = text.Split('\n')[0].Trim();
        var at = line.IndexOf("   at ", StringComparison.Ordinal);
        if (at >= 0)
        {
            line = line[..at].Trim();
        }

        return line;
    }
}
