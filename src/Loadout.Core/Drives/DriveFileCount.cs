using System.IO.Enumeration;

namespace Loadout.Drives;

/// <summary>
/// How many files a drive holds, as the question before it is erased says it: hidden and system ones too, as malware hides a
/// person's folders so on USB sticks. Only Windows' own two folders at the root are left out.
/// </summary>
public static class DriveFileCount
{
    /// <summary>Where the count stops: there may be more.</summary>
    public const int Most = 1_000_000;

    private static readonly string[] WindowsOwn = ["System Volume Information", "$RECYCLE.BIN"];

    /// <summary>The files under <paramref name="root"/>, up to a million; null when a folder can't be opened, so nobody says there are none.</summary>
    public static int? Of(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = 0 };
            return new FileSystemEnumerable<bool>(root, (ref FileSystemEntry _) => true, options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory,

                // A link's files are elsewhere: on this drive they are counted there.
                ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                    (entry.Attributes & FileAttributes.ReparsePoint) == 0 && !IsWindowsOwn(ref entry),
            }.Take(Most).Count();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whether a folder, by its whole path, is one of Windows' own two: right at its drive's root, by their name.</summary>
    public static bool IsWindowsOwn(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return Path.GetDirectoryName(folder) is { } parent && parent == Path.GetPathRoot(folder) && IsOwnName(Path.GetFileName(folder.AsSpan()));
    }

    private static bool IsWindowsOwn(ref FileSystemEntry entry) =>
        entry.Directory.TrimEnd('\\').Equals(entry.RootDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) && IsOwnName(entry.FileName);

    private static bool IsOwnName(ReadOnlySpan<char> folder)
    {
        foreach (var name in WindowsOwn)
        {
            if (folder.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
