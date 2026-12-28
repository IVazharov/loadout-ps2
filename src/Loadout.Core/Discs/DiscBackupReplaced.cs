namespace Loadout.Discs;

/// <summary>
/// The image files a chd took the place of, as they are when the chd is made: removing them waits while something installs from
/// them, and a new copy may have taken their names meanwhile.
/// </summary>
public sealed class DiscBackupReplaced
{
    private readonly DiscBackupFiles _files;
    private readonly List<(string Path, long Length, DateTime Written)> _was;

    public DiscBackupReplaced(DiscBackupFiles files)
    {
        ArgumentNullException.ThrowIfNull(files);
        _files = files;
        _was = [.. files.Uncompressed.Where(File.Exists).Select(path => Stamp(path))];
    }

    public IReadOnlyList<string> Paths => [.. _was.Select(file => file.Path)];

    /// <summary>True while the files are still those, and the chd that holds the same is still there: only then may they go.</summary>
    public bool MayGo() => File.Exists(_files.Chd) && _was.All(file => !File.Exists(file.Path) || Stamp(file.Path) == file);

    /// <summary>
    /// What a Replace that failed says of the two copies: that both are kept only while the earlier one is still there, else where it
    /// went and which name the new one has.
    /// </summary>
    public static string ReplaceFailed(DiscBackupFiles earlier, DiscBackupFiles added, bool recycleBin, string why)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        ArgumentNullException.ThrowIfNull(added);
        return File.Exists(earlier.Image) || File.Exists(earlier.Chd)
            ? $"The earlier copy could not be replaced ({why}), so both are kept."
            : $"The earlier copy {(recycleBin ? "is in the Recycle Bin" : "is deleted for good, as this drive has no Recycle Bin")}, but the new one could not take its name ({why}), so it stays {added.Name}.";
    }

    private static (string Path, long Length, DateTime Written) Stamp(string path)
    {
        var file = new FileInfo(path);
        return (path, file.Length, file.LastWriteTimeUtc);
    }
}
