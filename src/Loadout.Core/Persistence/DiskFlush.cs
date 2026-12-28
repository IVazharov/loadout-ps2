namespace Loadout.Persistence;

/// <summary>
/// What Loadout writes flushed to the disk itself before it goes on, so a PC that goes off can't take it back.
/// </summary>
internal static class DiskFlush
{
    /// <summary>
    /// Set by Loadout's own tests alone, which write thousands of files a run, 8 MB memory cards among them, and delete each a
    /// moment later: left to Windows, most never reach the disk. A PC that goes off could leave such a file broken. Loadout
    /// itself never sets it, so each flush goes to the disk, and SQLite keeps its own (<see cref="SqliteFile.Open"/>).
    /// </summary>
    internal static bool OffForTests { get; set; }

    /// <summary>Told each file flushed, for a test to see that it was, and when; for the test's own work alone.</summary>
    internal static AsyncLocal<Action<string>?> Flushed { get; } = new();

    /// <summary>Flushes the file to the disk.</summary>
    public static void ToDisk(FileStream stream)
    {
        stream.Flush(flushToDisk: !OffForTests);
        Flushed.Value?.Invoke(stream.Name);
    }

    /// <summary>Writes a small text file, as <see cref="File.WriteAllText(string, string?)"/> does, and flushes it to the disk.</summary>
    public static void WriteAllText(string path, string text)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
        ToDisk(stream);
    }
}
