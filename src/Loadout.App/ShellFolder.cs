using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Loadout.App;

/// <summary>Opens Explorer with files or folders picked, as its own Show in folder does: those of one folder in one window.</summary>
internal static class ShellFolder
{
    /// <summary>
    /// Opens one Explorer window for each folder the files (or folders, such as PCSX2's folder card) are in, with those picked.
    /// Ones that are gone are left out, also one gone while the shell is asked for it: Explorer never opens on its folder alone.
    /// False when none was there, with nothing opened.
    /// </summary>
    public static bool ShowFiles(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var folders = paths
            .Where(Path.Exists)
            .Select(path => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .GroupBy(path => Path.GetDirectoryName(path)!, StringComparer.OrdinalIgnoreCase);
        var shown = false;
        foreach (var folder in folders)
        {
            if (Show(folder.Key, [.. folder]))
            {
                shown = true;
            }
            else if (folder.FirstOrDefault(Path.Exists) is { } file)
            {
                // Explorer's command line picks one file.
                Process.Start("explorer.exe", "/select,\"" + file + "\"")?.Dispose();
                shown = true;
            }
        }

        return shown;
    }

    /// <summary>
    /// <see cref="ShowFiles"/> off the caller's thread, files asked for included, which a drive asleep or a folder on a network
    /// that is gone can hold up for long. False when none of the paths is there any more, with nothing opened.
    /// </summary>
    public static Task<bool> ShowFilesAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return OffTheUiThread(() => ShowFiles(paths));
    }

    /// <summary>
    /// File Explorer at <paramref name="folder"/>, off the caller's thread, the folder asked for included. False when it isn't
    /// there, with nothing opened.
    /// </summary>
    public static Task<bool> OpenFolderAsync(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return OffTheUiThread(() => OpenFolder(folder));
    }

    /// <summary>
    /// The files that are still there picked in File Explorer, else <paramref name="folder"/> opened, off the caller's thread.
    /// False when neither is there, with nothing opened.
    /// </summary>
    public static Task<bool> ShowFilesOrFolderAsync(IReadOnlyList<string> files, string folder)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(folder);
        return OffTheUiThread(() => ShowFiles(files) || OpenFolder(folder));
    }

    /// <summary>"Show on this PC": File Explorer in the folder at <paramref name="path"/>, or with the file there picked. False when it isn't there any more, with nothing opened.</summary>
    public static Task<bool> ShowAsync(string path) => Directory.Exists(path) ? OpenFolderAsync(path) : ShowFilesAsync([path]);

    private static bool OpenFolder(string folder)
    {
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            return false;
        }

        Process.Start("explorer.exe", "\"" + folder + "\"")?.Dispose();
        return true;
    }

    // The shell's calls need COM, started on their thread as a single-threaded apartment. Each call has a thread of its own for
    // that, made STA before it starts: .NET then starts COM on it before its first line and ends it after its last. The thread
    // pool's are MTA, so Task.Run won't do.
    private static Task<bool> OffTheUiThread(Func<bool> work)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                done.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "File Explorer",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static bool Show(string folder, IReadOnlyList<string> files)
    {
        var folderItem = IntPtr.Zero;
        var items = new List<IntPtr>();
        try
        {
            if (NativeMethods.SHParseDisplayName(folder, IntPtr.Zero, out folderItem, 0, out _) != 0)
            {
                return false;
            }

            foreach (var file in files)
            {
                if (NativeMethods.SHParseDisplayName(file, IntPtr.Zero, out var item, 0, out _) == 0)
                {
                    items.Add(item);
                }
            }

            return items.Count > 0 && NativeMethods.SHOpenFolderAndSelectItems(folderItem, (uint)items.Count, [.. items], 0) == 0;
        }
        finally
        {
            foreach (var item in items)
            {
                Marshal.FreeCoTaskMem(item);
            }

            if (folderItem != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(folderItem);
            }
        }
    }

    private static class NativeMethods
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int SHParseDisplayName(string name, IntPtr bindingContext, out IntPtr item, uint attributesIn, out uint attributesOut);

        [DllImport("shell32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr[] items, uint flags);
    }
}
