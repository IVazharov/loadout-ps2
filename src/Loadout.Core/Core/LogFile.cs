using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Loadout.Persistence;

namespace Loadout.Core;

/// <summary>One line of the log with the time it was made, by this PC's clock.</summary>
public sealed record LoggedLine(DateTimeOffset At, string Text);

/// <summary>What the file says at its top: the versions, and when it was saved. <c>Bay</c> is null while no Loadout Bay has answered since the start.</summary>
public sealed record LogAbout(string Loadout, string? Bay, Version Windows, DateTimeOffset Saved);

/// <summary>The names on this PC that say whose it is: they never leave it with the log (<see cref="LogFile.Clean"/>).</summary>
public sealed record PcNames(string UserName, string UserFolder, string Documents, string ComputerName)
{
    public static PcNames Here() => new(Environment.UserName, UserFolders.Profile, UserFolders.Documents, Environment.MachineName);

    /// <summary>
    /// The names a line may hold on their own, the longest first; the user's folder has the account's name or another. Left out are a single letter
    /// and "PC" and "PS2", which name nobody and stand in most lines.
    /// </summary>
    internal IEnumerable<string> Words =>
        new[] { UserName, UserFolder.Split('\\', '/')[^1], ComputerName }
            .Select(name => name.Trim())
            .Where(name => name.Length > 1 && !name.Equals("PC", StringComparison.OrdinalIgnoreCase) && !name.Equals("PS2", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(name => name.Length);
}

/// <summary>
/// The Logs page as a text to send with a question: what ran, each line with its time, oldest first, and the unexpected errors since Loadout
/// started. Every line is cleaned of what says whose PC it is (<see cref="Clean"/>); titles, file names, drive letters and the PS2's address on
/// the home network stay, as most questions are about them.
/// </summary>
public static partial class LogFile
{
    public const string SaveButton = "_Save as a file…";

    public const string SaveTip =
        "Saves what this page shows, to send with a question. Game titles, file names and the PS2's address on your network are in it; your Windows user name isn't.";

    public const string CopyTip = "Copies the text that Save as a file… writes, to paste into a message. Ctrl+C copies the selected lines.";

    public const string ShowLink = "Show in folder";

    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>The file's name as the dialog suggests it: "Loadout log 2026-12-25 14.05.txt".</summary>
    public static string Name(DateTimeOffset now) => string.Create(CultureInfo.InvariantCulture, $"Loadout log {now:yyyy-MM-dd HH.mm}.txt");

    /// <summary>"Windows 11 (26300)": Windows 11 still calls itself 10.0, from build 22000 on.</summary>
    public static string Windows(Version os)
    {
        ArgumentNullException.ThrowIfNull(os);
        return string.Create(CultureInfo.InvariantCulture, $"Windows {(os.Build >= 22000 ? 11 : 10)} ({os.Build})");
    }

    /// <summary>"Saved in Documents.", by the folder's name alone.</summary>
    public static string Saved(string file)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(file)) ?? string.Empty;
        var name = Path.GetFileName(folder);
        return name.Length > 0 ? "Saved in " + name + "." : "Saved on " + folder.TrimEnd('\\') + ".";
    }

    public static string NotSaved(string why) => "Not saved. " + UserFacingText.FirstLine(why);

    /// <summary>The whole text. <paramref name="errors"/> are the newest of the <paramref name="errorCount"/> since the start, oldest first.</summary>
    public static string Text(LogAbout about, IReadOnlyList<LoggedLine> newestFirst, IReadOnlyList<string> errors, int errorCount, PcNames names)
    {
        ArgumentNullException.ThrowIfNull(about);
        ArgumentNullException.ThrowIfNull(newestFirst);
        ArgumentNullException.ThrowIfNull(errors);
        var text = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"Loadout {about.Loadout}, Loadout Bay {about.Bay ?? "not connected yet"}, {Windows(about.Windows)}")
            .AppendLine(CultureInfo.InvariantCulture, $"Saved {about.Saved:d MMM yyyy}, {about.Saved:HH:mm}. Times are this PC's.")
            .AppendLine();

        // The days are said only where the lines are of another than the one the file is of.
        var says = newestFirst.Any(line => line.At.Date != about.Saved.Date);
        DateTime? day = null;
        foreach (var line in newestFirst.Reverse())
        {
            if (says && day != line.At.Date)
            {
                if (day is not null)
                {
                    text.AppendLine();
                }

                day = line.At.Date;
                text.AppendLine(CultureInfo.InvariantCulture, $"{day:d MMM yyyy}");
            }

            text.AppendLine(Line(line, names));
        }

        text.AppendLine().Append("Unexpected errors since Loadout started: ");
        if (errorCount == 0)
        {
            return text.AppendLine("none").ToString();
        }

        text.Append(errorCount.ToString(CultureInfo.InvariantCulture)).AppendLine(errorCount > errors.Count ? ", here the newest" : string.Empty);
        foreach (var error in errors)
        {
            text.AppendLine().AppendLine(Clean(error, names).ReplaceLineEndings().TrimEnd());
        }

        return text.ToString();
    }

    /// <summary>Some of the lines as they go to the clipboard, in the order given.</summary>
    public static string Lines(IEnumerable<LoggedLine> lines, PcNames names)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return string.Join(Environment.NewLine, lines.Select(line => Line(line, names)));
    }

    /// <summary>
    /// A line without what is private: the user's folders become "Documents" and "%USERPROFILE%"; "…" stands for another user's folder, the company
    /// in OneDrive's, the computer in a network path, the user's and this PC's names anywhere else, the console's ID and key, a network adapter's
    /// address, and an internet address, which the PS2's own on the home network isn't.
    /// </summary>
    public static string Clean(string text, PcNames names)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(names);
        text = Folder(text, names.Documents, "Documents");
        text = Folder(text, names.UserFolder, "%USERPROFILE%");
        text = OthersFolder().Replace(text, "$1…");
        text = WorkFolder().Replace(text, "$1…");
        text = Computer().Replace(text, "$1…");
        foreach (var word in names.Words)
        {
            text = Regex.Replace(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(word) + @"(?![\p{L}\p{N}])", "…", Plain);
        }

        text = ConsoleId().Replace(text, "$1…");
        text = Adapter().Replace(text, "…");
        return Address().Replace(text, found => IsHome(found.Value) ? found.Value : "…");
    }

    private static string Line(LoggedLine line, PcNames names) =>
        string.Create(CultureInfo.InvariantCulture, $"{line.At:HH:mm:ss}  {Clean(line.Text, names)}");

    // A folder's path, however its slashes are written, and not where it only begins another folder's name. A whole drive says nothing of anybody.
    private static string Folder(string text, string folder, string shown)
    {
        var parts = folder.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return text;
        }

        var path = (folder.StartsWith(@"\\", StringComparison.Ordinal) ? @"[\\/]{2,}" : @"(?<![\p{L}\p{N}])") + string.Join(@"[\\/]+", parts.Select(Regex.Escape));
        return Regex.Replace(text, path + @"(?![\p{L}\p{N}_-]|\.[\p{L}\p{N}])", shown, Plain);
    }

    // An address no other house can reach, or one that is none: 0.12.0.1 is a version, and from 224 on no computer has one.
    private static bool IsHome(string address)
    {
        var parts = address.Split('.').Select(part => int.Parse(part, CultureInfo.InvariantCulture)).ToArray();
        return parts.Any(part => part > 255) || parts[0] is 0 or 10 or 127 or >= 224 || parts is [192, 168, ..] or [169, 254, ..] or [172, >= 16 and <= 31, ..];
    }

    // The name after "Users" on any drive, up to the next slash.
    [GeneratedRegex(@"((?:[A-Z]:|\$)[\\/]+Users[\\/]+)(?!(?:Public|Default|All Users)(?![\p{L}\p{N}]))[^\\/""<>|:*?\r\n]+", Plain)]
    private static partial Regex OthersFolder();

    // OneDrive's folder of a work account has the company's name.
    [GeneratedRegex(@"(OneDrive - )[^\\/""<>|:*?\r\n]+", Plain)]
    private static partial Regex WorkFolder();

    // The computer in \\computer\share and \\?\UNC\computer\share; not a doubled backslash inside a path, nor Windows' own \\.\ and \\?\.
    [GeneratedRegex(@"(\\\\\?\\UNC\\|(?<![\p{L}\p{N}_%)…]|(?<![\p{L}\p{N}])[A-Z]:)\\\\(?!\.[\\/]))[^\\/\s""'<>|:*?]+", Plain)]
    private static partial Regex Computer();

    // As Loadout Bay sends the ID, and an ID (16 digits) or Loadout's key of it (64) anywhere else.
    [GeneratedRegex(@"(console_id\s*=\s*)[^\s,;]+|(?<![\p{L}\p{N}])(?:[0-9A-F]{64}|[0-9A-F]{16})(?![\p{L}\p{N}])", Plain)]
    private static partial Regex ConsoleId();

    [GeneratedRegex(@"(?<![\p{L}\p{N}])[0-9A-F]{2}(?:[:-][0-9A-F]{2}){5}(?![\p{L}\p{N}])", Plain)]
    private static partial Regex Adapter();

    [GeneratedRegex(@"(?<![\p{L}\p{N}.])[0-9]{1,3}(?:\.[0-9]{1,3}){3}(?![\p{L}\p{N}]|\.[0-9])", Plain)]
    private static partial Regex Address();
}
