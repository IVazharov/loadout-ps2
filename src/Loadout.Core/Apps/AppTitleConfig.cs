using Loadout.Bay;

namespace Loadout.Apps;

/// <summary>
/// An app's <c>title.cfg</c>, which OPL's Apps tab reads from each folder in <c>APPS</c>: <c>title=</c> names the app,
/// <c>boot=</c> its ELF in the same folder. Lines end in LF, as in <see cref="BayUpgrade.HardDiskTitleConfig"/>.
/// </summary>
public static class AppTitleConfig
{
    public const string FileName = "title.cfg";

    /// <summary>The longest title Loadout writes.</summary>
    public const int TitleMaxLength = 64;

    /// <summary>True for a title OPL shows as it is: one line of 1 to 64 characters, none of them a control character.</summary>
    public static bool IsTitle(string? title) =>
        !string.IsNullOrWhiteSpace(title) && title.Length <= TitleMaxLength && title == title.Trim() && !title.Any(char.IsControl);

    public static string Write(string title, string boot)
    {
        if (!IsTitle(title))
        {
            throw new ArgumentException("An app's title is one line of 1 to 64 characters.", nameof(title));
        }

        if (!BayWire.IsPathName(boot))
        {
            throw new ArgumentException("An app's ELF is a file in its folder, named with letters, digits, spaces, '_', '.', '-', '+', '(' or ')'.", nameof(boot));
        }

        return "title=" + title + "\nboot=" + boot + "\n";
    }

    /// <summary>The title and the ELF a <c>title.cfg</c> names, in LF or CRLF lines; null when it lacks either.</summary>
    public static (string Title, string Boot)? Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string? title = null;
        string? boot = null;
        foreach (var line in text.Split('\n'))
        {
            var equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                continue;
            }

            var value = line[(equals + 1)..].Trim();
            switch (line[..equals].Trim())
            {
                case "title":
                    title = value;
                    break;
                case "boot":
                    boot = value;
                    break;
            }
        }

        return string.IsNullOrEmpty(title) || string.IsNullOrEmpty(boot) ? null : (title, boot);
    }
}
