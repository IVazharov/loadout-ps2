using System.Globalization;
using System.Text;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The files Backups on this PC, the card jobs and Export… write on this PC: names made for Windows, files written new and read back,
/// and the first free name. A file is written under a name of its own ending in <see cref="Partial"/>, which no listing takes
/// for a backup and no other file has, and gets its own name only once it reads back as written; one a crash left in the
/// saves folder is deleted at the next listing.
/// </summary>
internal static class BackupFiles
{
    /// <summary>The end of the name of a file still being written.</summary>
    internal const string Partial = ".loadout-new";

    /// <summary>The characters no name on Windows holds, beside those below 0x20.</summary>
    internal const string NotOnWindows = "\\/:*?\"<>|";

    // The names Windows keeps for devices, in any case, with or without an extension.
    private static readonly HashSet<string> Reserved = new(
        ["CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A name for this PC made from a title or a card's name: without <c>\ / : * ? " &lt; &gt; |</c>, bytes below 0x20, and the
    /// dots and spaces it ends in, which Windows drops; a name Windows keeps for a device (CON, PRN, AUX, NUL, CONIN$,
    /// CONOUT$, COM1 to COM9, LPT1 to LPT9, COM¹ to COM³ and LPT¹ to LPT³, in any case, with or without an extension) gets "_"
    /// after it. One left empty is <paramref name="fallback"/>.
    /// </summary>
    internal static string PcName(string name, string fallback)
    {
        ArgumentNullException.ThrowIfNull(name);
        var kept = new StringBuilder(name.Length);
        foreach (var character in name)
        {
            if (character >= ' ' && !NotOnWindows.Contains(character, StringComparison.Ordinal))
            {
                kept.Append(character);
            }
        }

        var text = kept.ToString().TrimEnd('.', ' ');
        if (text.Length == 0)
        {
            return fallback;
        }

        var stem = DeviceStem(text);
        return Reserved.Contains(stem) ? text[..stem.Length] + "_" + text[stem.Length..] : text;
    }

    /// <summary>True for a name Windows keeps for a device, as <see cref="PcName"/> lists them.</summary>
    internal static bool IsDeviceName(string name) => Reserved.Contains(DeviceStem(name));

    // The part of a name Windows looks at for a device: up to its first dot, without the spaces before it.
    private static string DeviceStem(string name)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        return (dot < 0 ? name : name[..dot]).TrimEnd(' ');
    }

    /// <summary>
    /// Writes a new file in <paramref name="directory"/> (made if need be) as <see cref="WriteChecked"/> does, under a
    /// <see cref="Partial"/> name, then gives it the first free name of <paramref name="stem"/> and
    /// <paramref name="extension"/> (" (2)" and on), and gives that path. Without <paramref name="make"/> (an export to a folder
    /// the user chose), a directory that isn't there, as on a drive taken out, isn't made and fails it.
    /// <paramref name="beforeMove"/> is called with the file once it has read back, before it gets its name, and may throw to
    /// stop it there. Throws <see cref="SaveBackupException"/>, nothing of the file left.
    /// </summary>
    internal static string WriteNew(
        string directory, string stem, string extension, byte[] bytes, Action<string>? afterWrite, Func<byte[], bool>? holds, bool make = true, Action<string>? beforeMove = null)
    {
        string? partial = null;
        try
        {
            if (make)
            {
                Directory.CreateDirectory(directory);
            }

            partial = PartialIn(directory);
            WriteChecked(partial, bytes, afterWrite, holds);
            beforeMove?.Invoke(partial);
            for (var attempt = 1; ; attempt++)
            {
                var file = FreePath(directory, stem, extension);
                try
                {
                    File.Move(partial, file, overwrite: false);
                    return file;
                }
                catch (IOException) when (attempt < 10 && Path.Exists(file))
                {
                    // Another file took that name meanwhile: the next free one.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SaveBackupException)
        {
            if (partial is not null)
            {
                TryDelete(partial);
            }

            throw Failed(ex, partial, stem + extension);
        }
    }

    /// <summary>
    /// Writes <paramref name="file"/>, with <paramref name="replace"/> in place of one there already, which the user agreed to
    /// replace: as <see cref="WriteChecked"/> does, under a <see cref="Partial"/> name beside it, then moved into its place, the
    /// one step that replaces it. Without <paramref name="replace"/>, a file that is there by then stays and fails it
    /// (<see cref="CardTexts.ExportFileThere"/>). <paramref name="beforeMove"/> is <see cref="WriteNew"/>'s. Gives its full path.
    /// Throws <see cref="SaveBackupException"/>, the older file whole and nothing of the new one left.
    /// </summary>
    internal static string WriteOver(string file, bool replace, byte[] bytes, Action<string>? afterWrite, Action<string>? beforeMove = null)
    {
        string? partial = null;
        try
        {
            var full = Path.GetFullPath(file);
            partial = PartialIn(Path.GetDirectoryName(full)!);
            WriteChecked(partial, bytes, afterWrite);
            beforeMove?.Invoke(partial);
            try
            {
                File.Move(partial, full, overwrite: replace);
            }
            catch (IOException ex) when (!replace && Path.Exists(full))
            {
                throw new SaveBackupException(CardTexts.ExportFileThere, ex);
            }

            return full;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or SaveBackupException)
        {
            if (partial is not null)
            {
                TryDelete(partial);
            }

            throw Failed(ex, partial, Path.GetFileName(file));
        }
    }

    /// <summary>
    /// Writes a new file, flushed to the disk, and reads it back: the same bytes, and when <paramref name="holds"/> is given,
    /// bytes it takes. A file that doesn't read back so, or is written only in part, is deleted; a file already there makes
    /// this throw and stays. <paramref name="afterWrite"/> is called with the file once it is written, before it is read back.
    /// Throws <see cref="SaveBackupException"/>.
    /// </summary>
    internal static void WriteChecked(string file, byte[] bytes, Action<string>? afterWrite, Func<byte[], bool>? holds = null)
    {
        var made = false;
        try
        {
            using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                made = true;
                stream.Write(bytes);
                DiskFlush.ToDisk(stream);
            }

            afterWrite?.Invoke(file);
            var back = File.ReadAllBytes(file);
            if (!back.AsSpan().SequenceEqual(bytes) || (holds is not null && !holds(back)))
            {
                throw new SaveBackupException("The copy on this PC didn't read back as Loadout wrote it.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SaveBackupException)
        {
            if (made)
            {
                TryDelete(file);
            }

            throw ex as SaveBackupException ?? new SaveBackupException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Deletes a file still being written that a crash left, written last <see cref="PartialAge"/> or longer before
    /// <paramref name="now"/>; one younger may be another Loadout's, and stays.
    /// </summary>
    internal static void TryDeleteLeft(string file, DateTimeOffset now)
    {
        try
        {
            if (File.GetLastWriteTimeUtc(file) <= (now - PartialAge).UtcDateTime)
            {
                TryDelete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next listing.
        }
    }

    /// <summary>Deletes a file if it can; false when it can't now. A file that isn't there is no failure.</summary>
    internal static bool TryDelete(string file)
    {
        try
        {
            File.Delete(file);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A write's failure, its message naming the file by its own name, never by the one it was written under.
    private static SaveBackupException Failed(Exception ex, string? partial, string name)
    {
        var message = partial is null ? ex.Message : ex.Message.Replace(Path.GetFileName(partial), name, StringComparison.OrdinalIgnoreCase);
        return ex is SaveBackupException failed && message == ex.Message ? failed : new SaveBackupException(message, ex);
    }

    // A file still being written in a directory, under a name no other file has anywhere, and no longer than any name fits.
    private static string PartialIn(string directory) => Path.Combine(directory, Guid.NewGuid().ToString("N") + Partial);

    /// <summary>The first name in <paramref name="directory"/> no file or folder has: the stem, then " (2)", " (3)" and on.</summary>
    internal static string FreePath(string directory, string stem, string extension)
    {
        for (var number = 1; ; number++)
        {
            var file = Path.Combine(directory, number == 1 ? stem + extension : string.Create(CultureInfo.InvariantCulture, $"{stem} ({number}){extension}"));
            if (!Path.Exists(file))
            {
                return file;
            }
        }
    }

    /// <summary>
    /// How long a file still being written is left alone by a listing: one younger may be another Loadout's, writing it now
    /// (two Loadouts at once); one older is what a crash left.
    /// </summary>
    internal static TimeSpan PartialAge { get; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Deletes the files a crash left half written in a folder and the folders in it, those written last
    /// <see cref="PartialAge"/> or longer before <paramref name="now"/>.
    /// </summary>
    internal static void Sweep(string folder, DateTimeOffset now)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
            foreach (var file in Directory.EnumerateFiles(folder, "*" + Partial, options).ToList())
            {
                TryDeleteLeft(file, now);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the next listing.
        }
    }
}
