using System.Globalization;

namespace Loadout.Images;

/// <summary>
/// What became of the files and folders added to Install's queue, from the first of them to the last that came while Loadout still looked at those
/// before: the games ready to install, the files that can't be installed, whose rows say why, and what was left out, with the reason.
/// </summary>
public sealed record QueueAddition
{
    /// <summary>The games added, ready to install.</summary>
    public int Games { get; init; }

    /// <summary>The files, or folders Windows stopped reading, that are in the queue with why they can't be installed.</summary>
    public int Refused { get; init; }

    /// <summary>The games left out as they are on the PS2, or the drive, already.</summary>
    public int OnTarget { get; init; }

    /// <summary>The files left out as they are in the queue already, or another file of the same game is.</summary>
    public int InQueue { get; init; }

    /// <summary>The games left out as they were given no name.</summary>
    public int Unnamed { get; init; }

    /// <summary>The folders that hold no file Loadout installs.</summary>
    public IReadOnlyList<string> EmptyFolders { get; init; } = [];

    /// <summary>True while the queue got nothing.</summary>
    public bool IsNothing => Games + Refused == 0;

    /// <summary>
    /// Such as "Added 3 games, left out 1 already on the PS2. 2 files can't be installed: the Detail column says why.", with
    /// <paramref name="target"/> as "the PS2" or "E:"; empty for nothing added at all.
    /// </summary>
    public string Say(string target)
    {
        var left = new[] { (OnTarget, "already on " + target), (InQueue, "already in the queue"), (Unnamed, "given no name") }
            .Where(part => part.Item1 > 0).Select(part => Number(part.Item1) + " " + part.Item2).ToList();
        var leftOut = left.Count == 0 ? string.Empty : "left out " + (left.Count < 2 ? left[0] : string.Join(", ", left[..^1]) + " and " + left[^1]);
        var sentences = new[]
        {
            Games > 0 ? "Added " + (Games == 1 ? "1 game" : Number(Games) + " games") + (leftOut.Length > 0 ? ", " + leftOut : string.Empty)
                : leftOut.Length > 0 ? "L" + leftOut[1..] : string.Empty,
            Refused == 0 ? string.Empty : (Refused == 1 ? "1 file" : Number(Refused) + " files") + " can't be installed: the Detail column says why",
            EmptyFolders.Count == 0 ? string.Empty
                : "There is no ISO, BIN, CUE or CHD file in " + (EmptyFolders.Count == 1 ? NameOf(EmptyFolders[0]) : Number(EmptyFolders.Count) + " of the folders"),
        };
        return string.Join(" ", sentences.Where(sentence => sentence.Length > 0).Select(sentence => sentence + "."));
    }

    // A whole drive has no name but its letter.
    private static string NameOf(string folder) => Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } name ? name : folder.TrimEnd('\\', '/');

    private static string Number(int count) => count.ToString("N0", CultureInfo.InvariantCulture);
}
