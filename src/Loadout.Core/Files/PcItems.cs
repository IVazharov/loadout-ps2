using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// A file or folder on this PC on its way to the PS2. <paramref name="Parent"/> is the folder it goes in, by its place in
/// <see cref="PcItems.Items"/>, always before it, and -1 for one added itself; <paramref name="Path"/> is where it is on this
/// PC, and <paramref name="Name"/> the name it should have on the PS2, as a person reads it: its own, or for a Restore the one
/// it had there. <paramref name="Modified"/> is in UTC.
/// </summary>
public sealed record PcItem(int Parent, string Path, string Name, bool IsFolder, long Size, DateTime? Modified);

/// <summary>
/// A file or folder on this PC that can't be copied, with the reason in words; a folder stands for all in it.
/// <paramref name="Parent"/> as <see cref="PcItem"/> has it.
/// </summary>
public sealed record PcLeftOut(int Parent, string Name, string Reason);

/// <summary>
/// What is copied from this PC to the PS2, folders whole. A Restore makes its own, whose names aren't those of the copies on
/// this PC.
/// </summary>
public sealed record PcItems(IReadOnlyList<PcItem> Items, IReadOnlyList<PcLeftOut> LeftOut)
{
    /// <summary>For a Restore, the copies on this PC it is made of; null for what a person added.</summary>
    internal IReadOnlyList<FileCopy>? Kept { get; init; }

    /// <summary>
    /// What is at <paramref name="paths"/>, dropped or picked, and in every folder there, nothing of it opened: a file kept in
    /// a cloud isn't fetched. A link to another folder isn't followed, as it may lead back to a folder it is in, and is left
    /// out by name, as is a shortcut in <paramref name="paths"/> itself, and what Windows can't read; a file that is only a link is the file it leads to. A cancel throws
    /// <see cref="OperationCanceledException"/>.
    /// </summary>
    public static PcItems Walk(IReadOnlyList<string> paths, CancellationToken cancellationToken, IProgress<CardNews>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var (items, leftOut, files) = (new List<PcItem>(), new List<PcLeftOut>(), 0);

        // Folder by folder, never a call in a call: a path on this PC may be deeper than the stack.
        var inside = new Queue<(int Folder, List<FileSystemInfo> Entries)>();
        inside.Enqueue((-1, [.. paths.Select(Whole).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(path => Directory.Exists(path) ? new DirectoryInfo(path) : (FileSystemInfo)new FileInfo(path))]));
        while (inside.TryDequeue(out var next))
        {
            foreach (var entry in next.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = NameOf(entry);
                try
                {
                    if (entry is DirectoryInfo listed)
                    {
                        var folder = AsItIs(listed);
                        if (IsLink(folder))
                        {
                            leftOut.Add(new PcLeftOut(next.Folder, name, FilesTexts.LinkToFolder));
                            continue;
                        }

                        progress?.Report(FilesTexts.Counting(name, files));
                        var entries = new List<FileSystemInfo>();
                        foreach (var each in folder.EnumerateFileSystemInfos())
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            entries.Add(each);
                        }

                        inside.Enqueue((items.Count, entries));
                        items.Add(new PcItem(next.Folder, folder.FullName, name, true, 0, folder.LastWriteTimeUtc));
                    }
                    else if (next.Folder < 0 && PcDrop.IsShortcut(entry.FullName))
                    {
                        leftOut.Add(new PcLeftOut(next.Folder, name, FilesTexts.IsShortcut));
                    }
                    else
                    {
                        var (size, modified) = Look((FileInfo)entry);
                        items.Add(new PcItem(next.Folder, entry.FullName, name, false, size, modified));
                        files++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    leftOut.Add(new PcLeftOut(next.Folder, name, FilesTexts.NotRead(ex)));
                }
            }
        }

        return new PcItems(items, leftOut);
    }

    // A path as it is: Windows takes the dots and spaces a name ends in off it, which would be another folder's or file's name.
    private static string Whole(string path)
    {
        var names = path.Split('\\', '/');
        return Path.IsPathFullyQualified(path) && !names.Any(name => name is "." or "..") && names.Any(name => name is [.., '.' or ' '])
            ? PcFile.Extended(Path.TrimEndingDirectorySeparator(path.Replace('/', '\\')))
            : Path.GetFullPath(path);
    }

    // Windows takes the dot off such a name in the middle of a path too: what is in the folders below it would be another folder's. By this path it is its own.
    private static DirectoryInfo AsItIs(DirectoryInfo folder) =>
        folder.Name is [.., '.' or ' '] ? new DirectoryInfo(PcFile.Extended(folder.FullName)) : folder;

    // A folder's or file's own name; a whole drive's letter, a share's name.
    private static string NameOf(FileSystemInfo entry) =>
        entry.Name.Split('\\', StringSplitOptions.RemoveEmptyEntries) is [.., var last] ? last.TrimEnd(':') : entry.Name;

    // A cloud's folders and files are marked as links are, and are none: only what stands for another path is.
    private static bool IsLink(FileSystemInfo entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && PcFile.IsLink(entry.FullName);

    private static (long Size, DateTime Modified) Look(FileInfo file)
    {
        if (!file.Exists || !IsLink(file))
        {
            return (file.Length, file.LastWriteTimeUtc);
        }

        // The link's own size is 0.
        using var target = File.OpenHandle(PcFile.Extended(file.FullName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return (RandomAccess.GetLength(target), File.GetLastWriteTimeUtc(target));
    }
}
