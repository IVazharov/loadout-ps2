using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Loadout.Drives;

/// <summary>
/// What Prepare for PS2 is to do, as the Loadout that asked passes it to the one Windows starts with admin rights:
/// the drive letter the user picked, the disk number and volume serial it had then (so another drive plugged in at that
/// letter or disk number meanwhile is refused), the file system and the label.
/// </summary>
public sealed record PrepareRequest(string Letter, int DiskNumber, uint VolumeSerial, PreparedFileSystem FileSystem, string Label, bool AllowVirtual)
{
    public const string Switch = "--prepare-drive";

    public IReadOnlyList<string> ToArguments() =>
    [
        Switch, Letter, DiskNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
        VolumeSerial.ToString("X8", System.Globalization.CultureInfo.InvariantCulture),
        FileSystem == PreparedFileSystem.Fat32 ? "fat32" : "exfat", Label, AllowVirtual ? "virtual" : "real",
    ];

    public static PrepareRequest? Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var at = -1;
        for (var index = 0; index < args.Count; index++)
        {
            if (args[index] == Switch)
            {
                at = index;
            }
        }

        if (at < 0 || args.Count < at + 7
            || args[at + 1].Length != 2 || !char.IsAsciiLetter(args[at + 1][0]) || args[at + 1][1] != ':'
            || !int.TryParse(args[at + 2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var disk)
            || !uint.TryParse(args[at + 3], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var serial)
            || args[at + 4] is not ("fat32" or "exfat"))
        {
            return null;
        }

        var fileSystem = args[at + 4] == "fat32" ? PreparedFileSystem.Fat32 : PreparedFileSystem.ExFat;
        return new PrepareRequest(args[at + 1].ToUpperInvariant(), disk, serial, fileSystem, DiskLayout.CleanLabel(fileSystem, args[at + 5]), args[at + 6] == "virtual");
    }
}

/// <summary>Why Prepare for PS2 stopped, in words for the user. <see cref="ChangedNothing"/> when the disk was not touched.</summary>
public sealed class PrepareException(string message, bool changedNothing) : Exception(message)
{
    public bool ChangedNothing { get; } = changedNothing;
}

/// <summary>
/// Prepare for PS2, run with admin rights: checks again that the letter is still the drive the user picked, on a disk
/// that may be listed (USB, SD or removable; never the Windows disk), locks and dismounts its volumes, writes <see
/// cref="DiskLayout"/> to the disk, has Windows read its new partition, and for exFAT has Windows format it
/// (Format-Volume). Returns the prepared drive's root.
/// </summary>
public static class WindowsDiskPreparer
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const uint WriteThrough = 0x80000000;
    private const uint IoctlStorageGetDeviceNumber = 0x2D1080;
    private const uint IoctlStorageQueryProperty = 0x2D1400;
    private const uint IoctlDiskGetLengthInfo = 0x7405C;
    private const uint IoctlDiskUpdateProperties = 0x70140;
    private const uint IoctlDiskGetDriveLayoutEx = 0x70050;
    private const uint IoctlVolumeGetDiskExtents = 0x560000;
    private const uint FsctlLockVolume = 0x90018;
    private const uint FsctlDismountVolume = 0x90020;

    public static string Run(PrepareRequest request, Action<string> step)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(step);
        step("Checking the drive");
        var diskBytes = Check(request);

        step("Erasing it and making one partition");
        var locks = LockVolumes(request.DiskNumber);
        try
        {
            using var disk = NativeMethods.CreateFile(@"\\.\PhysicalDrive" + request.DiskNumber, GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, WriteThrough, IntPtr.Zero);
            if (disk.IsInvalid)
            {
                throw new PrepareException("Windows didn't let Loadout write to the drive (" + new Win32Exception(Marshal.GetLastWin32Error()).Message + "). Nothing was changed.", true);
            }

            try
            {
                DiskLayout.Write(new HandleDiskWriter(disk), diskBytes, request.FileSystem, request.Label, RandomUInt(), RandomUInt());
                NativeMethods.FlushFileBuffers(disk);
            }
            catch (IOException ex)
            {
                throw new PrepareException("Writing to the drive failed: " + ex.Message + " Prepare it again before using it.", false);
            }

            NativeMethods.DeviceIoControl(disk, IoctlDiskUpdateProperties, null, 0, null, 0, out _, IntPtr.Zero);
        }
        finally
        {
            foreach (var handle in locks)
            {
                handle.Dispose();
            }
        }

        step(request.FileSystem == PreparedFileSystem.ExFat ? "Formatting it as exFAT" : "Waiting for Windows to show it");
        var volume = WaitForVolume(request.DiskNumber, TimeSpan.FromSeconds(30))
            ?? throw new PrepareException("The drive was erased and partitioned, but Windows didn't show its new partition. Unplug it, plug it in again and prepare it again.", false);
        if (request.FileSystem == PreparedFileSystem.ExFat)
        {
            FormatExFat(volume, request.Label);
        }

        var root = MountPoint(volume, request.Letter)
            ?? throw new PrepareException("The drive was prepared, but Windows gave it no drive letter. Unplug it and plug it in again.", false);
        return root;
    }

    private static long Check(PrepareRequest request)
    {
        var root = request.Letter + @"\";
        var system = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        if (string.Equals(root, system, StringComparison.OrdinalIgnoreCase))
        {
            throw new PrepareException("That is the Windows drive. Nothing was changed.", true);
        }

        if (DiskNumberOf(request.Letter) is not { } disk || disk != request.DiskNumber)
        {
            throw new PrepareException(request.Letter + " is no longer the drive you picked. Nothing was changed.", true);
        }

        if (DiskNumberOf(system.TrimEnd('\\')) == disk)
        {
            throw new PrepareException("That drive is on the same disk as Windows. Nothing was changed.", true);
        }

        if (request.VolumeSerial != 0 && VolumeSerial(root) is { } serial && serial != request.VolumeSerial)
        {
            throw new PrepareException(request.Letter + " is no longer the drive you picked. Nothing was changed.", true);
        }

        using var handle = NativeMethods.CreateFile(@"\\.\PhysicalDrive" + disk, GenericRead, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new PrepareException("Windows didn't let Loadout read the drive. Nothing was changed.", true);
        }

        var (bus, removable) = Bus(handle);
        if (DriveEligibility.KindOf(bus, removable, request.AllowVirtual) is null)
        {
            throw new PrepareException("Loadout prepares only USB drives and SD cards, and this one isn't. Nothing was changed.", true);
        }

        var length = new byte[8];
        if (!NativeMethods.DeviceIoControl(handle, IoctlDiskGetLengthInfo, null, 0, length, length.Length, out _, IntPtr.Zero))
        {
            throw new PrepareException("Windows didn't say how large the drive is. Nothing was changed.", true);
        }

        var bytes = BitConverter.ToInt64(length, 0);
        if (bytes < 64L * DiskLayout.Mebibyte)
        {
            throw new PrepareException("The drive is smaller than 64 MB, too small for PS2 games. Nothing was changed.", true);
        }

        if (bytes > DiskLayout.MaxDiskBytes)
        {
            throw new PrepareException("The drive is larger than 2 TB, which one MBR partition can't hold. Nothing was changed.", true);
        }

        return bytes;
    }

    private static (StorageBus Bus, bool Removable) Bus(SafeFileHandle handle)
    {
        var query = new byte[12];
        var output = new byte[1024];
        return NativeMethods.DeviceIoControl(handle, IoctlStorageQueryProperty, query, query.Length, output, output.Length, out var returned, IntPtr.Zero) && returned >= 32
            ? ((StorageBus)BitConverter.ToInt32(output, 28), output[10] != 0)
            : (StorageBus.Unknown, false);
    }

    /// <summary>The number of the disk a drive letter (<c>X:</c>) or volume is on; null when Windows won't say.</summary>
    public static int? DiskNumberOf(string device)
    {
        ArgumentNullException.ThrowIfNull(device);
        var path = device.StartsWith(@"\\", StringComparison.Ordinal) ? device.TrimEnd('\\') : @"\\.\" + device.TrimEnd('\\');
        using var handle = NativeMethods.CreateFile(path, 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return null;
        }

        var number = new byte[12];
        if (NativeMethods.DeviceIoControl(handle, IoctlStorageGetDeviceNumber, null, 0, number, number.Length, out _, IntPtr.Zero))
        {
            return BitConverter.ToInt32(number, 4);
        }

        // A volume that spans disks has no single number; its extents say which.
        var extents = new byte[256];
        return NativeMethods.DeviceIoControl(handle, IoctlVolumeGetDiskExtents, null, 0, extents, extents.Length, out var returned, IntPtr.Zero) && returned >= 32
            && BitConverter.ToInt32(extents, 0) == 1
            ? BitConverter.ToInt32(extents, 8)
            : null;
    }

    private static uint? VolumeSerial(string root) =>
        NativeMethods.GetVolumeInformation(root, IntPtr.Zero, 0, out var serial, out _, out _, IntPtr.Zero, 0) ? serial : null;

    // Every volume on the disk, locked and dismounted, so the disk's sectors may be written; the handles keep the locks.
    // Windows lists no volume for a partition marked hidden (such as the UEFI:NTFS partition Rufus puts at the end of a
    // Windows installer stick), and writing over an unlocked one fails, so every partition in the disk's table is locked
    // through its own device too, unless a listed volume starts where it does.
    private static List<SafeFileHandle> LockVolumes(int disk)
    {
        var locked = new List<SafeFileHandle>();
        try
        {
            var starts = new HashSet<long>();
            foreach (var volume in Volumes().Where(volume => DiskNumberOf(volume) == disk))
            {
                var extent = ExtentOf(volume);
                if (Lock(volume.TrimEnd('\\'), locked) && extent is { } start)
                {
                    starts.Add(start.Offset);
                }
            }

            foreach (var (number, _) in Partitions(disk).Where(partition => !starts.Contains(partition.Offset)))
            {
                Lock(@"\\.\Harddisk" + disk.ToString(System.Globalization.CultureInfo.InvariantCulture) + "Partition" + number.ToString(System.Globalization.CultureInfo.InvariantCulture), locked);
            }

            return locked;
        }
        catch
        {
            foreach (var handle in locked)
            {
                handle.Dispose();
            }

            throw;
        }
    }

    // Opens one volume, locks it (trying for 10 seconds) and dismounts it, keeping the handle; false when it won't open.
    private static bool Lock(string path, List<SafeFileHandle> locked)
    {
        var handle = NativeMethods.CreateFile(path, GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return false;
        }

        locked.Add(handle);
        var done = false;
        for (var attempt = 0; attempt < 20 && !done; attempt++)
        {
            done = NativeMethods.DeviceIoControl(handle, FsctlLockVolume, null, 0, null, 0, out _, IntPtr.Zero);
            if (!done)
            {
                Thread.Sleep(500);
            }
        }

        if (!done)
        {
            throw new PrepareException("Something on this PC is using the drive (an Explorer window, or a program with a file open on it). Close it and prepare the drive again. Nothing was changed.", true);
        }

        NativeMethods.DeviceIoControl(handle, FsctlDismountVolume, null, 0, null, 0, out _, IntPtr.Zero);
        return true;
    }

    // The partitions in the disk's table (number and start), hidden ones included; none when Windows won't say.
    private static List<(int Number, long Offset)> Partitions(int disk)
    {
        const int header = 48;
        const int entry = 144;
        var partitions = new List<(int Number, long Offset)>();
        using var handle = NativeMethods.CreateFile(@"\\.\PhysicalDrive" + disk.ToString(System.Globalization.CultureInfo.InvariantCulture), GenericRead, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        var layout = new byte[header + (entry * 256)];
        if (handle.IsInvalid || !NativeMethods.DeviceIoControl(handle, IoctlDiskGetDriveLayoutEx, null, 0, layout, layout.Length, out var returned, IntPtr.Zero) || returned < header)
        {
            return partitions;
        }

        var count = BitConverter.ToInt32(layout, 4);
        for (var index = 0; index < count && header + ((index + 1) * entry) <= returned; index++)
        {
            var at = header + (index * entry);
            var number = BitConverter.ToInt32(layout, at + 24);
            if (number > 0 && BitConverter.ToInt64(layout, at + 16) > 0)
            {
                partitions.Add((number, BitConverter.ToInt64(layout, at + 8)));
            }
        }

        return partitions;
    }

    // The volume of the new partition: on the disk, starting at 1 MiB. Windows may keep the old partition's volume
    // when the new one has the same place and size, so it is found by where it is, not by being new.
    private static string? WaitForVolume(int disk, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        Thread.Sleep(1000);
        while (clock.Elapsed < limit)
        {
            if (Volumes().FirstOrDefault(volume => ExtentOf(volume) is { } extent && extent.Disk == disk
                && extent.Offset == DiskLayout.PartitionStartSector * DiskLayout.SectorBytes) is { } volume)
            {
                return volume;
            }

            Thread.Sleep(500);
        }

        return null;
    }

    // The disk and byte offset where a volume of one extent starts.
    private static (int Disk, long Offset)? ExtentOf(string volume)
    {
        using var handle = NativeMethods.CreateFile(volume.TrimEnd('\\'), 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return null;
        }

        var extents = new byte[256];
        return NativeMethods.DeviceIoControl(handle, IoctlVolumeGetDiskExtents, null, 0, extents, extents.Length, out var returned, IntPtr.Zero) && returned >= 32
            && BitConverter.ToInt32(extents, 0) == 1
            ? (BitConverter.ToInt32(extents, 8), BitConverter.ToInt64(extents, 16))
            : null;
    }

    // The volume's drive letter (X:\), giving it the old letter when Windows gave it none.
    private static string? MountPoint(string volume, string preferred)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var names = new char[1024];
            if (NativeMethods.GetVolumePathNamesForVolumeName(volume, names, names.Length, out _))
            {
                var first = new string(names).Split('\0', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(name => name.Length == 3);
                if (first is not null)
                {
                    return first;
                }
            }

            if (attempt == 10 && !Directory.Exists(preferred + @"\"))
            {
                NativeMethods.SetVolumeMountPoint(preferred + @"\", volume);
            }

            Thread.Sleep(500);
        }

        return null;
    }

    private static void FormatExFat(string volume, string label)
    {
        var quoted = "'" + label.Replace("'", "''", StringComparison.Ordinal) + "'";
        var script = "$ErrorActionPreference='Stop'; try { Format-Volume -Path '" + volume + "' -FileSystem exFAT -NewFileSystemLabel " + quoted
            + " -Force -Confirm:$false | Out-Null } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new PrepareException("Windows' formatting could not be started. Prepare the drive again.", false);
        var error = process.StandardError.ReadToEndAsync();
        _ = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromMinutes(5)))
        {
            process.Kill();
            throw new PrepareException("Windows' formatting took too long and was stopped. Prepare the drive again.", false);
        }

        if (process.ExitCode != 0)
        {
            throw new PrepareException("Windows couldn't format the drive as exFAT: " + error.Result.Trim() + " Prepare it again.", false);
        }
    }

    private static IEnumerable<string> Volumes()
    {
        var name = new char[64];
        using var find = NativeMethods.FindFirstVolume(name, name.Length);
        if (find.IsInvalid)
        {
            yield break;
        }

        do
        {
            yield return new string(name).TrimEnd('\0');
            Array.Clear(name);
        }
        while (NativeMethods.FindNextVolume(find, name, name.Length));
    }

    private static uint RandomUInt() => BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));

    private sealed class HandleDiskWriter(SafeFileHandle handle) : IDiskWriter
    {
        public void Write(long offset, ReadOnlySpan<byte> data) => RandomAccess.Write(handle, data, offset);
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[]? output, int outputSize, out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FlushFileBuffers(SafeFileHandle file);

        [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetVolumeInformation(
            string root, IntPtr name, int nameSize, out uint serial, out uint maxComponent, out uint flags, IntPtr fileSystem, int fileSystemSize);

        [DllImport("kernel32.dll", EntryPoint = "FindFirstVolumeW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern FindVolumeHandle FindFirstVolume([Out] char[] name, int length);

        [DllImport("kernel32.dll", EntryPoint = "FindNextVolumeW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FindNextVolume(FindVolumeHandle find, [Out] char[] name, int length);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool FindVolumeClose(IntPtr find);

        [DllImport("kernel32.dll", EntryPoint = "GetVolumePathNamesForVolumeNameW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetVolumePathNamesForVolumeName(string volume, [Out] char[] names, int length, out int returned);

        [DllImport("kernel32.dll", EntryPoint = "SetVolumeMountPointW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetVolumeMountPoint(string mountPoint, string volume);
    }

    private sealed class FindVolumeHandle() : SafeHandleZeroOrMinusOneIsInvalid(true)
    {
        protected override bool ReleaseHandle() => NativeMethods.FindVolumeClose(handle);
    }
}
