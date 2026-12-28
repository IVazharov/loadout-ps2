using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Loadout.Files;

/// <summary>
/// What <see cref="PcCopies"/> does to files on this PC: a file is named and deleted through the handle it is open with, never
/// by its name, which may be another file's by then. Failures are an <see cref="IOException"/> with Windows' error.
/// </summary>
internal static class PcFile
{
    private const int FileExists = 80;
    private const int AlreadyExists = 183;

    /// <summary>True for Windows' failure on a drive that isn't there any more, or doesn't answer.</summary>
    public static bool DriveGone(Exception failure) =>
        // ERROR_NOT_READY, ERROR_REM_NOT_LIST, ERROR_BAD_NETPATH, ERROR_DEV_NOT_EXIST, ERROR_UNEXP_NET_ERR, ERROR_NETNAME_DELETED,
        // ERROR_BAD_NET_NAME, ERROR_SEM_TIMEOUT, ERROR_NO_SUCH_DEVICE, ERROR_DEVICE_NOT_CONNECTED, ERROR_NETWORK_UNREACHABLE.
        WindowsError(failure) is 21 or 51 or 53 or 55 or 59 or 64 or 67 or 121 or 433 or 1167 or 1231;

    /// <summary>True for Windows' failure on a full drive (ERROR_HANDLE_DISK_FULL, ERROR_DISK_FULL).</summary>
    public static bool DriveFull(Exception failure) => WindowsError(failure) is 39 or 112;

    // Windows' error in an IOException; -1 for one with none.
    private static int WindowsError(Exception failure) =>
        failure is IOException && (failure.HResult & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000) ? failure.HResult & 0xFFFF : -1;

    /// <summary>
    /// Makes a file that isn't there and opens it to be written. Until it is closed no other program can open it, move it or
    /// take it away.
    /// </summary>
    public static FileStream Create(string file)
    {
        var handle = Open(file, Native.GenericRead | Native.GenericWrite | Native.Delete, FileShare.None, Native.CreateNew, 0);
        try
        {
            return new FileStream(handle, FileAccess.ReadWrite, bufferSize: 0, isAsync: false);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Gives an open file (<see cref="Create"/>) another path on its drive; false, and it keeps its own, where anything has that path.</summary>
    public static bool TryRename(SafeFileHandle file, string path)
    {
        // FILE_RENAME_INFO: replace (no), the folder's handle (none), the name's length in bytes, the name.
        var name = Encoding.Unicode.GetBytes(Extended(path));
        var lengthAt = 2 * IntPtr.Size;
        var info = new byte[lengthAt + sizeof(int) + name.Length + sizeof(char)];
        BinaryPrimitives.WriteInt32LittleEndian(info.AsSpan(lengthAt), name.Length);
        name.CopyTo(info, lengthAt + sizeof(int));
        if (Native.SetFileInformationByHandle(file, Native.FileRenameInfo, info, info.Length))
        {
            return true;
        }

        var error = Marshal.GetLastPInvokeError();
        return error is FileExists or AlreadyExists ? false : throw Failure(error);
    }

    /// <summary>Deletes the file a handle with the right to is open on, whatever its name is now; false when Windows doesn't.</summary>
    public static bool TryDelete(SafeFileHandle file) =>
        // Its name goes as this handle closes, where the drive's format can (NTFS), else as the last program closes it.
        Native.SetFileInformationByHandle(file, Native.FileDispositionInfoEx, [Native.DispositionDelete | Native.DispositionPosix, 0, 0, 0], sizeof(int))
        || Native.SetFileInformationByHandle(file, Native.FileDispositionInfo, [1], sizeof(byte));

    /// <summary>
    /// Deletes the file at a path when <paramref name="ours"/> says so of it, looked at through the handle it is deleted by, while
    /// no other program can write to it, or with <see cref="FileShare.None"/> have it open at all. A link is looked at itself,
    /// not what it leads to. False when the file stays; throws where it can't be opened, or isn't there.
    /// </summary>
    public static bool Delete(string file, FileShare share, Func<SafeFileHandle, bool> ours)
    {
        using var handle = Open(file, Native.GenericRead | Native.Delete, share, Native.OpenExisting, Native.OpenReparsePoint);
        return ours(handle) && TryDelete(handle);
    }

    /// <summary>The same, and false for whatever keeps the file.</summary>
    public static bool TryDelete(string file, FileShare share, Func<SafeFileHandle, bool> ours)
    {
        try
        {
            return Delete(file, share, ours);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Makes one folder; false when something has the name already, so that a folder Loadout made is known from one it found.
    /// <see cref="Directory.CreateDirectory(string)"/> doesn't tell the two apart.
    /// </summary>
    public static bool TryMakeFolder(string folder)
    {
        if (Native.CreateDirectory(Extended(Path.GetFullPath(folder)), IntPtr.Zero))
        {
            return true;
        }

        var error = Marshal.GetLastPInvokeError();
        return error == AlreadyExists ? false : throw Failure(error);
    }

    /// <summary>Where a folder is once every link on the way to it is followed; the path itself where Windows has no letter or share for that.</summary>
    public static string Final(string folder)
    {
        try
        {
            using var handle = Look(folder, 0);
            var name = new char[short.MaxValue];
            var length = Native.GetFinalPathNameByHandle(handle, name, name.Length, 0);
            var final = length > 0 && length < name.Length ? new string(name, 0, length) : string.Empty;
            return final.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + final[8..]
                : final is ['\\', '\\', '?', '\\', _, ':', ..] ? final[4..]
                : folder;
        }
        catch (IOException)
        {
            return folder;
        }
    }

    /// <summary>What Windows says is free for this user where a folder is, a link followed; null where it doesn't tell.</summary>
    public static long? FreeBytes(string folder) =>
        Native.GetDiskFreeSpaceEx(Extended(Path.TrimEndingDirectorySeparator(folder) + "\\"), out var free, IntPtr.Zero, IntPtr.Zero) ? free : null;

    // Opens what is at a path with no right to what is in it, which no other program's hold on it is in the way of.
    private static SafeFileHandle Look(string path, uint flags) => Open(
        path, Native.ReadAttributes, FileShare.ReadWrite | FileShare.Delete, Native.OpenExisting, flags | Native.BackupSemantics);

    /// <summary>
    /// Whether what is at a path only stands for another path: a symbolic link, a junction or a drive mounted in a folder. A
    /// cloud's file or folder has a mark of its own on the disk, and is none.
    /// </summary>
    public static bool IsLink(string path)
    {
        using var handle = Look(path, Native.OpenReparsePoint);
        // FILE_ATTRIBUTE_TAG_INFO: the attributes, the mark (0 for none).
        var info = new byte[2 * sizeof(uint)];
        return Native.GetFileInformationByHandleEx(handle, Native.FileAttributeTagInfo, info, info.Length)
            ? (BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(sizeof(uint))) & Native.StandsForAnother) != 0
            : throw Failure(Marshal.GetLastPInvokeError());
    }

    private static SafeFileHandle Open(string file, uint access, FileShare share, uint disposition, uint flags)
    {
        var handle = Native.CreateFile(Extended(file), access, (uint)share, IntPtr.Zero, disposition, flags, IntPtr.Zero);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw Failure(error);
    }

    private static IOException Failure(int error) => new(Marshal.GetPInvokeErrorMessage(error), unchecked((int)0x80070000) | error);

    /// <summary>A full path as Windows takes it at any length, and as it is: a dot or a space a name ends in stays.</summary>
    public static string Extended(string full) =>
        full.StartsWith(@"\\?\", StringComparison.Ordinal) ? full
        : full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..]
        : @"\\?\" + full;

    private static class Native
    {
        public const uint GenericRead = 0x80000000;
        public const uint GenericWrite = 0x40000000;
        public const uint Delete = 0x00010000;
        public const uint ReadAttributes = 0x80;
        public const uint CreateNew = 1;
        public const uint OpenExisting = 3;
        public const uint OpenReparsePoint = 0x00200000;
        public const uint BackupSemantics = 0x02000000;

        /// <summary>IsReparseTagNameSurrogate's bit.</summary>
        public const uint StandsForAnother = 0x20000000;
        public const int FileRenameInfo = 3;
        public const int FileAttributeTagInfo = 9;
        public const int FileDispositionInfo = 4;
        public const int FileDispositionInfoEx = 21;
        public const byte DispositionDelete = 1;
        public const byte DispositionPosix = 2;

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetFileInformationByHandle(SafeFileHandle file, int kind, byte[] info, int size);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, byte[] info, int size);

        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, int size, uint flags);

        [DllImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetDiskFreeSpaceEx(string folder, out long free, IntPtr total, IntPtr allFree);

        [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateDirectory(string name, IntPtr security);
    }
}
