using System.Globalization;
using System.Security.Cryptography;
using Loadout.Bay;
using Loadout.Persistence;

namespace Loadout.Setup;

/// <summary>
/// The copies on this PC of the PS2's settings files, kept before a save or a restore replaces them: a folder per save
/// under <see cref="DefaultRoot"/>, named by its date and time, with the PS2's place and folders below it
/// (<c>Settings\2026-11-27 10.42.05\Memory card 1\OPL\conf_opl.cfg</c>), and a record of each in
/// <see cref="SetupCopyStore"/>. The folder is the user's to change, so a copy never replaces another, and a copy whose
/// bytes are no longer those recorded is not offered for Restore.
/// </summary>
public static class SetupCopies
{
    /// <summary>
    /// <c>Documents\PS2 Files\Settings</c>, in the user's Documents wherever Windows keeps it (moved to another drive or a
    /// server), even while it can't be reached, so a copy that can't be written there fails rather than going elsewhere.
    /// </summary>
    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify), "PS2 Files", "Settings");

    /// <summary>
    /// Makes the folder of a save made at <paramref name="when"/> under <paramref name="root"/> and gives its full path:
    /// named by this PC's time, as <c>2026-11-27 10.42.05</c>, or when that name is taken, the first free of
    /// <c>2026-11-27 10.42.05 (2)</c>, <c>(3)</c> and on, so two saves in one second never share a folder.
    /// </summary>
    public static string SaveFolder(string root, DateTimeOffset when)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        var name = when.ToLocalTime().ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture);
        for (var number = 1; ; number++)
        {
            var folder = Path.GetFullPath(Path.Combine(root, number == 1 ? name : string.Create(CultureInfo.InvariantCulture, $"{name} ({number})")));
            if (!Path.Exists(folder))
            {
                Directory.CreateDirectory(folder);
                return folder;
            }
        }
    }

    /// <summary>
    /// Where a copy of a file on the PS2 goes in its save's folder: its place, then its folders and name.
    /// <c>mc0:/OPL/conf_opl.cfg</c> is <c>Memory card 1\OPL\conf_opl.cfg</c>, <c>mc1:/…</c> <c>Memory card 2\…</c>,
    /// <c>mass0:/conf_opl.cfg</c> <c>USB stick\conf_opl.cfg</c>, and on the hard disk the partition's name is the place,
    /// so <c>hdd0:__sysconf/FMCB/FREEHDB.CNF</c> is <c>__sysconf\FMCB\FREEHDB.CNF</c>. Throws an
    /// <see cref="ArgumentException"/> for a path Loadout Bay doesn't take (<see cref="BayWire.IsPath"/>), or one with a name
    /// that ends in '.' or a space, as a memory card's may but no file on Windows, so no name in it leaves the save's folder;
    /// or one that names no file.
    /// </summary>
    public static string RelativePath(string ps2Path)
    {
        if (!BayWire.IsPath(ps2Path))
        {
            throw new ArgumentException($"\"{ps2Path}\" is no path on the PS2.", nameof(ps2Path));
        }

        var colon = ps2Path.IndexOf(':', StringComparison.Ordinal);
        var device = ps2Path[..colon].ToLowerInvariant();
        var names = ps2Path[(colon + 1)..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (names.Any(name => name[^1] is '.' or ' '))
        {
            throw new ArgumentException($"\"{ps2Path}\" holds a name Windows can't keep.", nameof(ps2Path));
        }

        string[] parts = device switch
        {
            "hdd0" => names,
            "mc0" => ["Memory card 1", .. names],
            "mc1" => ["Memory card 2", .. names],
            _ => ["USB stick", .. names],
        };
        if (parts.Length < 2)
        {
            throw new ArgumentException($"\"{ps2Path}\" names no file on the PS2.", nameof(ps2Path));
        }

        return string.Join(Path.DirectorySeparatorChar, parts);
    }

    /// <summary>
    /// Keeps a copy of <paramref name="content"/>, a file on the PS2, in <paramref name="saveFolder"/> (from
    /// <see cref="SaveFolder"/>), then records it. The file is written new, never over one there, and flushed to the disk;
    /// when it can't be written (the folder can't be made, a file is in the way, the disk is full or refuses), this throws
    /// the <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>, leaves none of it behind and records
    /// nothing. The record keeps <paramref name="consoleKey"/>, the PS2's (<see cref="BayConsoleInfo.ConsoleKey"/>), or none
    /// from a Loadout Bay that gives none, which every caller passes so that no copy is taken for any PS2's unawares.
    /// </summary>
    public static SetupCopy Keep(SetupCopyStore store, string saveFolder, string ps2Path, byte[] content, DateTimeOffset when, string? consoleKey)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrEmpty(saveFolder);
        ArgumentNullException.ThrowIfNull(content);
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(saveFolder));
        var file = Path.Combine(folder, RelativePath(ps2Path));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        WriteNew(file, content);
        var copy = new SetupCopy(Path.GetFileName(folder), ps2Path, when, content.LongLength, Sha256(content), file) { ConsoleKey = consoleKey };
        store.Add(copy);
        return copy;
    }

    /// <summary>
    /// The copies of a file on the PS2 that can be restored, newest first: those <see cref="SetupCopyStore.For"/> lists
    /// whose file is still there with the size and SHA-256 recorded. A copy deleted, changed or unreadable is left out.
    /// Every PS2's copies, as Restore previous settings… and Restore previous menu… offer them.
    /// </summary>
    public static IReadOnlyList<SetupCopy> Restorable(SetupCopyStore store, string ps2Path)
    {
        ArgumentNullException.ThrowIfNull(store);
        return [.. store.For(ps2Path).Where(Unchanged)];
    }

    /// <summary>
    /// The copies of a file on the PS2 that can be restored onto the PS2 whose console key is <paramref name="consoleKey"/>
    /// (<see cref="Restorable(SetupCopyStore, string)"/>'s, of the same PS2 by <see cref="SameConsole"/>), newest first:
    /// what a restore after a save cut short may take (<see cref="CutShort"/>).
    /// </summary>
    public static IReadOnlyList<SetupCopy> Restorable(SetupCopyStore store, string ps2Path, string? consoleKey)
    {
        ArgumentNullException.ThrowIfNull(store);
        return [.. store.For(ps2Path).Where(copy => SameConsole(copy.ConsoleKey, consoleKey)).Where(Unchanged)];
    }

    /// <summary>
    /// True when two console keys can be the same PS2's: both alike, or either none, as copies and notes kept before
    /// Loadout kept the key have none, and a Loadout Bay that gives no console ID can't be told from another.
    /// </summary>
    internal static bool SameConsole(string? one, string? other) =>
        one is null || other is null || string.Equals(one, other, StringComparison.OrdinalIgnoreCase);

    // True while a copy's file holds the bytes its record names.
    private static bool Unchanged(SetupCopy copy)
    {
        try
        {
            var file = new FileInfo(copy.File);
            return file.Exists
                && file.Length == copy.Size
                && string.Equals(Sha256(File.ReadAllBytes(copy.File)), copy.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Writes a file that isn't there yet; one written only in part is deleted, as no copy. A file already there, which
    // may be an earlier copy, makes this throw and stays as it is.
    private static void WriteNew(string file, byte[] content)
    {
        var made = false;
        try
        {
            using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            made = true;
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }
        catch (Exception) when (made)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left for the user to delete; it has no record, so it is never offered.
            }

            throw;
        }
    }

    private static string Sha256(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));
}
