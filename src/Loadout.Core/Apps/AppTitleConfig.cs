using System.Text;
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

    /// <summary>
    /// An app's own <c>title.cfg</c> (<paramref name="old"/>) with this title and ELF: only the line that gives each, the last
    /// one as <see cref="Read"/> takes it, and only when it says another, in UTF-8; one it lacks goes at the end. Every other
    /// byte stays as it was, such as an <c>argv1=</c> line, with which OPL starts the app with an argument, the lines other menus
    /// read, line ends and a title in another encoding. With <paramref name="keepTitle"/> the file's own title stays, whatever it
    /// is, and <paramref name="title"/> is only for a file without one. Throws as <see cref="Write"/> does for a title or an ELF
    /// it has to write.
    /// </summary>
    public static byte[] Update(byte[] old, string title, bool keepTitle, string boot)
    {
        ArgumentNullException.ThrowIfNull(old);
        var text = Encoding.Latin1.GetString(old);
        var mark = text.StartsWith(Utf8Mark, StringComparison.Ordinal) ? Utf8Mark : string.Empty;
        var lines = text[mark.Length..].Split('\n').ToList();
        var newline = lines.Count > 1 && lines[0].EndsWith('\r') ? "\r\n" : "\n";
        Set("title", title, keepTitle);
        Set("boot", boot, keep: false);
        return Encoding.Latin1.GetBytes(mark + string.Join('\n', lines));

        void Set(string key, string value, bool keep)
        {
            var at = lines.FindLastIndex(line => KeyOf(line) == key);
            var own = at < 0 ? string.Empty : Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(lines[at][(lines[at].IndexOf('=', StringComparison.Ordinal) + 1)..])).Trim();
            if (own.Length > 0 && (keep || own == value))
            {
                return;
            }

            // Checked as a new file's: one line OPL shows, and a name in the app's folder.
            _ = key == "title" ? Write(value, "A.ELF") : Write("A", value);
            var written = key + "=" + Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(value));
            if (at >= 0)
            {
                lines[at] = written + (lines[at].EndsWith('\r') ? "\r" : string.Empty);
                return;
            }

            // The last piece is what follows the last LF: a line without its end, or nothing.
            if (lines[^1].Length > 0)
            {
                lines[^1] = lines[^1].TrimEnd('\r') + newline[..^1];
                lines.Add(string.Empty);
            }

            lines.Insert(lines.Count - 1, written + newline[..^1]);
        }
    }

    // A UTF-8 byte order mark as Latin-1, byte for byte.
    private const string Utf8Mark = "\u00EF\u00BB\u00BF";

    // The key of a line, or null for one without.
    private static string? KeyOf(string line) => line.IndexOf('=', StringComparison.Ordinal) is > 0 and var equals ? line[..equals].Trim() : null;

    /// <summary>
    /// The title and the ELF a <c>title.cfg</c> names, in LF or CRLF lines, after a byte order mark, which OPL skips; null when it
    /// lacks either.
    /// </summary>
    public static (string Title, string Boot)? Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string? title = null;
        string? boot = null;
        foreach (var line in text.TrimStart('\uFEFF').Split('\n'))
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
