using System.Runtime.InteropServices;

namespace Loadout.Drives;

/// <summary>What Windows says of the place of a folder on this PC, asked without looking into the folder.</summary>
public static class Volumes
{
    /// <summary>
    /// Whether a folder is on a server, by its path or by its letter: asking for one there takes Windows half a minute while the server is
    /// off, and its dialogs don't open on it at all then.
    /// </summary>
    public static bool OnAServer(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (folder.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return !(folder.StartsWith(@"\\?\", StringComparison.Ordinal) || folder.StartsWith(@"\\.\", StringComparison.Ordinal))
                || folder[4..].StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase);
        }

        return folder.Length > 1 && folder[1] == ':' && char.IsAsciiLetter(folder[0]) && new DriveInfo(folder[..1]).DriveType == DriveType.Network;
    }

    /// <summary>
    /// Whether a folder is on the volume whose root is <paramref name="root"/>, also where that is mounted in a folder too, as
    /// <c>C:\Mount\X</c>, which its letter doesn't tell. False for a folder on a server, and where Windows doesn't say.
    /// </summary>
    public static bool Same(string folder, string root)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(root);
        if (OnAServer(folder) || NameOf(root) is not { } volume)
        {
            return false;
        }

        // Where it is mounted is the folder itself or one it is in.
        var path = new char[folder.Length + 8];
        return NativeMethods.GetVolumePathName(folder, path, path.Length) && string.Equals(NameOf(Text(path)), volume, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// How the drive a folder is on is formatted, such as "FAT32", also where that is mounted in a folder or shared by a server; the folder itself
    /// needn't be there yet. Null where Windows doesn't say or it isn't sure (<see cref="Known"/>). A server that is off takes Windows half a minute.
    /// </summary>
    public static string? FileSystemOf(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var root = new char[folder.Length + 8];
        var said = new char[64];

        // .NET's look at the root first: of a card reader with no card in it Windows itself would ask for one, over Loadout.
        return NativeMethods.GetVolumePathName(folder, root, root.Length)
            && Directory.Exists(Text(root))
            && NativeMethods.GetVolumeInformation(Text(root), null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, said, said.Length)
                ? Known(Text(said), OnAServer(folder))
                : null;
    }

    /// <summary>
    /// Whether the drive a folder is on takes a file over 4 GB, tried on an empty one there, or in the nearest folder that is there: its length is set
    /// over that and taken back at once. A FAT32 drive turns that down before anything is written, and one that takes it only sets the room aside. Null
    /// where the try tells nothing, as with no room for it or no right to write there. Only for a drive that says it is FAT32: one for a cloud's files says so too.
    /// </summary>
    public static bool? TakesOver4Gb(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var place = folder;
        while (!Directory.Exists(place))
        {
            if (Path.GetDirectoryName(place) is not { Length: > 0 } up)
            {
                return null;
            }

            place = up;
        }

        try
        {
            // Windows deletes it as it is closed, also where Loadout ends before that.
            using var file = new FileStream(
                Path.Combine(place, "Loadout-" + Guid.NewGuid().ToString("N") + ".tmp"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return Takes(file.SetLength, () => Files.PcFile.FreeBytes(place));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A drive with no room for it says the same error as FAT32 does.
    internal static bool? Takes(Action<long> setLength, Func<long?> free)
    {
        try
        {
            setLength(DriveGameNames.Fat32FileMax + 1);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return free() > DriveGameNames.Fat32FileMax ? false : null;
        }

        setLength(0);
        return true;
    }

    /// <summary>
    /// What is known of a drive by what Windows says of its format: a server that isn't a Windows PC says NTFS of any drive it shares, a FAT32 stick
    /// in a router too, so of one there only "FAT32" is believed.
    /// </summary>
    internal static string? Known(string? said, bool onAServer) => onAServer && !string.Equals(said, "FAT32", StringComparison.OrdinalIgnoreCase) ? null : said;

    // The volume's own name, which stays the same wherever it is mounted; null for a folder that is no volume's root.
    private static string? NameOf(string root)
    {
        var name = new char[64];
        return NativeMethods.GetVolumeNameForVolumeMountPoint(root.TrimEnd('\\') + "\\", name, name.Length) ? Text(name) : null;
    }

    private static string Text(char[] text) => new(text, 0, Math.Max(0, Array.IndexOf(text, '\0')));

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetVolumePathName(string file, [Out] char[] volumePath, int length);

        [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetVolumeInformation(
            string root, [Out] char[]? label, int labelLength, IntPtr serial, IntPtr longestName, IntPtr flags, [Out] char[] fileSystem, int fileSystemLength);

        [DllImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, [Out] char[] volume, int length);
    }
}
