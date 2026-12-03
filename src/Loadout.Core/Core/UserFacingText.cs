namespace Loadout.Core;

/// <summary>
/// Sentences for failures the app already detects. Logs keep one line.
/// A stack trace is not the message.
/// </summary>
public static class UserFacingText
{
    public const string UnsupportedMultiTrack =
        "Unsupported multi-track image. A PS2 game partition holds one data track, so the audio tracks would be lost. The tracks were not removed.";

    /// <summary>
    /// A text with U+2060 WORD JOINER after each slash that a letter, a digit or another slash follows, so a line of a
    /// dialog doesn't break in the middle of a path or a link, as after "PS2_HDD/" in "PS2_HDD/PS2BBL.ELF". For text
    /// that is shown, never for one that is copied, logged or compared.
    /// </summary>
    public static string KeepPathsWhole(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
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
