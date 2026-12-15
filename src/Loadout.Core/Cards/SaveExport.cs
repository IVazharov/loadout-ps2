using System.Globalization;
using Loadout.Bay;

namespace Loadout.Cards;

/// <summary>
/// Where an export goes: one save to the file the user named in the Save As dialog, whose replacing they agreed to there, or
/// several to a folder, each under a free name of its own.
/// </summary>
public sealed record ExportPlace(string Path, bool IsFolder)
{
    /// <summary>
    /// True for a file that was there when the user chose its name, so they agreed to replace it: looked at as the place is
    /// made, which is as the Save As dialog closes. One that appeared since is never replaced.
    /// </summary>
    public bool Replaces { get; init; } = !IsFolder && File.Exists(Path);

    /// <summary>The file's or folder's name, as the news says it; a drive's own ("X:\") as it is.</summary>
    public string Name => System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path)) is { Length: > 0 } name ? name : Path;
}

/// <summary>
/// Export… (the owner's extra, fix round 7b's group D): a save as a <c>.psu</c> of the user's own, the bytes and the name a
/// backup of it has. It is never a backup: nothing records it, and nothing that backs up first takes it for one.
/// </summary>
public static class SaveExport
{
    /// <summary>The file's extension, which the Save As dialog gives a name without one.</summary>
    public const string Extension = ".psu";

    private const string NameTimeFormat = "yyyy-MM-dd HH.mm";

    /// <summary>
    /// The name a backup of the save gets, without its extension: its folder's name made one for Windows
    /// (<see cref="BackupFiles.PcName"/>) and when the game saved it, in this PC's time: "BASLUS-21005KH2S00 · 2026-11-27
    /// 14.05"; the folder's name alone for a save whose card gives no time.
    /// </summary>
    public static string StemOf(string folder, DateTime? saved, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(zone);
        var name = BackupFiles.PcName(BayWire.NameText(folder), "Save");
        return saved is { } time ? name + " · " + Stamp(time, zone) : name;
    }

    /// <summary>When a save was saved, or a backup made, as a file's name has it: "2026-11-27 14.05", in this PC's time.</summary>
    internal static string Stamp(DateTime utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString(NameTimeFormat, CultureInfo.InvariantCulture);

    /// <summary>The save as a <c>.psu</c>, a backup's and an export's alike; throws <see cref="SaveBackupException"/> with why it can't be one.</summary>
    internal static byte[] PsuOf(SaveContent save)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (save.Folders.Count > 0)
        {
            throw new SaveBackupException("The save holds a folder, which a .psu file can't keep.");
        }

        try
        {
            return Psu.Write(save);
        }
        catch (InvalidOperationException ex)
        {
            throw new SaveBackupException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Writes a save's <paramref name="psu"/> at <paramref name="to"/> and gives the file's path: under a name of its own there
    /// first (<see cref="BackupFiles.Partial"/>), read back, then moved into place, which alone replaces the file the user
    /// agreed to replace (<see cref="ExportPlace.Replaces"/>), and no other; in a folder, under the first free name, never
    /// replacing one. <paramref name="beforeMove"/> is called with the file written, before it is moved, and may throw to stop it.
    /// Throws <see cref="SaveBackupException"/>, the old file whole and nothing of the new one left.
    /// </summary>
    internal static string Write(ExportPlace to, string stem, byte[] psu, Action<string>? afterWrite, Action<string>? beforeMove = null)
    {
        ArgumentNullException.ThrowIfNull(to);
        try
        {
            return to.IsFolder
                ? BackupFiles.WriteNew(to.Path, stem, Extension, psu, afterWrite, null, make: false, beforeMove)
                : BackupFiles.WriteOver(to.Path, to.Replaces, psu, afterWrite, beforeMove);
        }
        catch (SaveBackupException ex)
        {
            // A message of Windows' names the file by its whole path: by its name alone.
            var folder = Path.TrimEndingDirectorySeparator((to.IsFolder ? to.Path : Path.GetDirectoryName(Path.GetFullPath(to.Path))) ?? string.Empty);
            throw folder.Length == 0 ? ex : new SaveBackupException(ex.Message.Replace(folder + Path.DirectorySeparatorChar, string.Empty, StringComparison.OrdinalIgnoreCase), ex);
        }
    }
}
