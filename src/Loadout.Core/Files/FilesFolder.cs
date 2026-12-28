using Loadout.Persistence;

namespace Loadout.Files;

/// <summary>Settings' row "Files from the PS2": the folder of the copies Loadout keeps before it deletes or replaces something on the PS2.</summary>
public static class FilesFolder
{
    /// <summary>The row's label.</summary>
    public const string Row = "Files from the PS2";

    /// <summary>The AutomationProperties name of its Change….</summary>
    public const string ChangeName = "Change the files backups folder";

    /// <summary>The title of the folder dialog.</summary>
    public const string DialogTitle = "Choose where Loadout keeps files from the PS2";

    /// <summary>What goes there: the row's tooltip, and Change…'s while it is on.</summary>
    public const string Tip = "Loadout copies what it deletes or replaces on the PS2 here first. It never deletes these copies itself.";

    /// <summary>The tooltip of Change… while it is off.</summary>
    public const string InUse = "Loadout is working with the PS2. Wait until that is done.";

    /// <summary>The note under the row; <paramref name="before"/> is the folder until the change just made. Empty where none was, or nothing is in it.</summary>
    public static string Note(string? before) => before is null ? string.Empty : "Older copies stay in " + FilesTexts.Shown(before) + ", and Loadout still finds them there.";

    /// <summary>
    /// What a change from <paramref name="now"/> to the folder <paramref name="picked"/> comes to: null where it is the same one. <c>Kept</c> is
    /// what the settings keep, null for the default, which follows Documents wherever Windows moves it; <c>Before</c> is the old folder where copies stay in it.
    /// </summary>
    public static (string Folder, string? Kept, string? Before)? Change(string now, string picked)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(now);
        ArgumentException.ThrowIfNullOrWhiteSpace(picked);
        var (old, chosen) = (Whole(now), Whole(picked));
        return Same(old, chosen) ? null : (chosen, Same(chosen, Whole(AppSettings.DefaultFilesFolder)) ? null : chosen, HoldsSomething(old) ? old : null);
    }

    /// <summary>Why copies can't be kept in <paramref name="folder"/>, by making and removing a small file there; null where they can.</summary>
    public static string? WhyNot(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        try
        {
            var probe = Path.Combine(folder, ".loadout-" + Guid.NewGuid().ToString("N") + ".tmp");
            using var made = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return PcCopyException.Of(ex, folder).Message;
        }
    }

    private static string Whole(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    // One that can't be read, as on a drive that is out, may hold copies.
    private static bool HoldsSomething(string folder)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder).Any();
        }
        catch (DirectoryNotFoundException)
        {
            // Where the whole drive is out, nobody can tell.
            return Path.GetPathRoot(folder) is { Length: > 0 } root && !Directory.Exists(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
