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
/// letter or disk number meanwhile is refused), the file system, the label, and what the question said is on the disk
/// (<see cref="DiskContents.Fingerprint"/>), so a disk whose partitions or volumes changed since is refused too.
/// </summary>
public sealed record PrepareRequest(string Letter, int DiskNumber, uint VolumeSerial, PreparedFileSystem FileSystem, string Label, bool AllowVirtual, string Contents)
{
    public const string Switch = "--prepare-drive";

    public IReadOnlyList<string> ToArguments() =>
    [
        Switch, Letter, DiskNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
        VolumeSerial.ToString("X8", System.Globalization.CultureInfo.InvariantCulture),
        FileSystem == PreparedFileSystem.Fat32 ? "fat32" : "exfat", Label, AllowVirtual ? "virtual" : "real", Contents,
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

        if (at < 0 || args.Count < at + 8
            || args[at + 1].Length != 2 || !char.IsAsciiLetter(args[at + 1][0]) || args[at + 1][1] != ':'
            || !int.TryParse(args[at + 2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var disk)
            || !uint.TryParse(args[at + 3], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var serial)
            || args[at + 4] is not ("fat32" or "exfat")
            || args[at + 7].Length != 16 || !args[at + 7].All(char.IsAsciiHexDigit))
        {
            return null;
        }

        var fileSystem = args[at + 4] == "fat32" ? PreparedFileSystem.Fat32 : PreparedFileSystem.ExFat;
        return new PrepareRequest(args[at + 1].ToUpperInvariant(), disk, serial, fileSystem, DiskLayout.CleanLabel(fileSystem, args[at + 5]), args[at + 6] == "virtual", args[at + 7]);
    }
}

/// <summary>Why Prepare for PS2 stopped, in words for the user. <see cref="ChangedNothing"/> when the disk was not touched.</summary>
public sealed class PrepareException(string message, bool changedNothing) : Exception(message)
{
    public bool ChangedNothing { get; } = changedNothing;
}

/// <summary>A disk opened for writing while it is prepared: every look and write goes through the one opening.</summary>
internal interface IDiskToPrepare : IDisposable
{
    /// <summary>What it holds now; null when Windows won't say.</summary>
    DiskContents? Read();

    /// <summary>Locks every volume on it, or throws <see cref="PrepareException"/> with nothing changed.</summary>
    void Lock();

    /// <summary>Lays the disk out, and returns the signature it gave it.</summary>
    uint Write(long diskBytes);
}

/// <summary>
/// Prepare for PS2, run with admin rights: checks again that the letter is still the drive the user picked, on a disk
/// that may be listed (USB, SD or removable; never the Windows disk), and that the disk still holds what the question said, with no
/// other volume a person can reach (<see cref="PrepareCheck"/>); locks and dismounts its volumes, writes <see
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
    private const uint IoctlDiskGetDriveGeometryEx = 0x700A0;
    private const uint IoctlVolumeGetDiskExtents = 0x560000;
    private const uint FsctlLockVolume = 0x90018;
    private const uint FsctlDismountVolume = 0x90020;

    public static string Run(PrepareRequest request, Action<string> step) => Run(request, step, Check, OpenForWriting, Finish);

    /// <summary>
    /// The order of the work, with Windows' parts given. The disk is opened for writing once, and everything from the look at what
    /// it holds to the last write goes through that one handle, so a disk that takes its number meanwhile is never written. What it
    /// holds is looked at twice: before anything is locked, and again once everything on it is, right before the first write.
    /// </summary>
    internal static string Run(
        PrepareRequest request,
        Action<string> step,
        Action<PrepareRequest> check,
        Func<PrepareRequest, IDiskToPrepare> open,
        Func<PrepareRequest, uint, Action<string>, string> finish)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(step);
        step("Checking the drive");
        check(request);
        uint signature;
        using (var disk = open(request))
        {
            var before = disk.Read();
            if (PrepareCheck.Refusal(before, request.Letter) is { } why)
            {
                throw new PrepareException(why + " Nothing was changed.", true);
            }

            if (!string.Equals(before!.Fingerprint(), request.Contents, StringComparison.OrdinalIgnoreCase))
            {
                throw new PrepareException("What is on the drive's disk changed since Loadout asked. Nothing was changed. Prepare it again to see what is on it now.", true);
            }

            step("Erasing it and making one partition");
            disk.Lock();
            if (PrepareCheck.ChangedSince(before, disk.Read(), request.Letter) is { } changed)
            {
                throw new PrepareException(changed + " Nothing was changed. Prepare it again to see what is on it now.", true);
            }

            signature = disk.Write(before.DiskBytes);
        }

        return finish(request, signature, step);
    }

    // The new partition's volume, formatted as exFAT when chosen, and its letter.
    private static string Finish(PrepareRequest request, uint signature, Action<string> step)
    {
        step(request.FileSystem == PreparedFileSystem.ExFat ? "Formatting it as exFAT" : "Waiting for Windows to show it");
        var volume = WaitForVolume(request.DiskNumber, signature, TimeSpan.FromSeconds(30))
            ?? throw new PrepareException("The drive was erased and partitioned, but Windows didn't show its new partition. Unplug it, plug it in again and prepare it again.", false);
        if (request.FileSystem == PreparedFileSystem.ExFat)
        {
            FormatExFat(volume, request.Label);
        }

        var root = MountPoint(volume, request.Letter)
            ?? throw new PrepareException("The drive was prepared, but Windows gave it no drive letter. Unplug it and plug it in again.", false);
        return root;
    }

    // The letter is still the drive picked, and not on Windows' disk.
    private static void Check(PrepareRequest request)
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

        // An unformatted drive has no serial (0), and still must have none: a formatted one there now is another.
        if (!SameVolume(request.VolumeSerial, VolumeSerial(root)))
        {
            throw new PrepareException(request.Letter + " is no longer the drive you picked. Nothing was changed.", true);
        }
    }

    // The disk opened for writing, and one that may be prepared: on a USB, SD or removable bus, from 64 MB to 2 TB.
    private static WindowsDisk OpenForWriting(PrepareRequest request)
    {
        var handle = NativeMethods.CreateFile(DiskPath(request.DiskNumber), GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, WriteThrough, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var reason = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            handle.Dispose();
            throw new PrepareException("Windows didn't let Loadout write to the drive (" + reason + "). Nothing was changed.", true);
        }

        try
        {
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

            return new WindowsDisk(request, handle);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Whether the serial a volume has now (null when Windows can't read it) is the one it had when the question was asked (0 for none).</summary>
    internal static bool SameVolume(uint asked, uint? now) => (now ?? 0) == asked;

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
            return DiskAnswers.DiskNumber(number);
        }

        // A volume that spans disks has no single number; its extents say which.
        return Extents(handle) is [var only] ? only.Disk : null;
    }

    // The pieces of an open volume; none when Windows won't say.
    private static IReadOnlyList<(int Disk, long Offset, long Bytes)> Extents(SafeFileHandle volume)
    {
        var extents = new byte[1024];
        return NativeMethods.DeviceIoControl(volume, IoctlVolumeGetDiskExtents, null, 0, extents, extents.Length, out var returned, IntPtr.Zero)
            ? DiskAnswers.Extents(extents, returned)
            : [];
    }

    /// <summary>
    /// What a disk holds, asked without admin rights and with nothing written: null when Windows won't list its partitions or
    /// this PC's volumes, or doesn't say how large it is. The disk is opened with no access at all, neither to read nor to write;
    /// Microsoft's page asks read access for IOCTL_DISK_GET_DRIVE_LAYOUT_EX, but Windows 11 answered it and
    /// IOCTL_DISK_GET_DRIVE_GEOMETRY_EX so without admin rights, tried on two virtual disks.
    /// </summary>
    public static DiskContents? ReadContents(int disk)
    {
        using var handle = NativeMethods.CreateFile(DiskPath(disk), 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        return ReadContents(disk, handle, new Dictionary<string, SafeFileHandle>());
    }

    // Through the disk's open handle, and through those of the volumes locked already, which no other may open to read.
    private static DiskContents? ReadContents(int disk, SafeFileHandle handle, IReadOnlyDictionary<string, SafeFileHandle> locked)
    {
        var geometry = new byte[256];
        if (handle.IsInvalid
            || !NativeMethods.DeviceIoControl(handle, IoctlDiskGetDriveGeometryEx, null, 0, geometry, geometry.Length, out var returned, IntPtr.Zero) || returned < 32
            || Layout(handle) is not { } layout
            || AllVolumes() is not { Count: > 0 } volumes)
        {
            return null;
        }

        var (diskBytes, sectorBytes) = DiskAnswers.Geometry(geometry);
        return DiskContents.From(
            disk, diskBytes, sectorBytes, layout.TableId, [.. layout.Partitions.Select(partition => partition.Partition)], volumes.Select(name => PlaceOf(name, locked.GetValueOrDefault(name))), LookInside);
    }

    // Where a volume is and how it is reached: its pieces, else the disk's number; a CD or DVD drive's is on no disk.
    private static VolumeAnswer PlaceOf(string volume, SafeFileHandle? locked)
    {
        if (locked is not null)
        {
            return Place(volume, locked);
        }

        using var handle = NativeMethods.CreateFile(volume.TrimEnd('\\'), 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        return handle.IsInvalid ? new VolumeAnswer(volume, [], null, false, MountsOf(volume)) : Place(volume, handle);
    }

    private static VolumeAnswer Place(string volume, SafeFileHandle handle)
    {
        var number = new byte[12];
        var answered = NativeMethods.DeviceIoControl(handle, IoctlStorageGetDeviceNumber, null, 0, number, number.Length, out _, IntPtr.Zero);
        var disk = answered ? DiskAnswers.DiskNumber(number) : null;
        return new VolumeAnswer(volume, Extents(handle), disk, answered && disk is null, MountsOf(volume));
    }

    // A volume's label and serial; null when Windows can't read it.
    private static (string Label, uint Serial)? LookInside(string volume)
    {
        var label = new char[64];
        return NativeMethods.GetVolumeInformation(volume, label, label.Length, out var serial, out _, out _, IntPtr.Zero, 0)
            ? (new string(label).Split('\0')[0].Trim(), serial)
            : null;
    }

    // The letters and folders a volume is reached through, null when Windows won't say; a longer list than fits is asked for
    // again at its size.
    private static string[]? MountsOf(string volume)
    {
        var names = new char[1024];
        if (!NativeMethods.GetVolumePathNamesForVolumeName(volume, names, names.Length, out var needed))
        {
            if (needed <= names.Length)
            {
                return null;
            }

            names = new char[needed];
            if (!NativeMethods.GetVolumePathNamesForVolumeName(volume, names, names.Length, out _))
            {
                return null;
            }
        }

        return new string(names).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    private static string DiskPath(int disk) => @"\\.\PhysicalDrive" + disk.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static uint? VolumeSerial(string root) =>
        NativeMethods.GetVolumeInformation(root, null, 0, out var serial, out _, out _, IntPtr.Zero, 0) ? serial : null;

    /// <summary>The disk being prepared, held open for writing from before the first look at it to its last write.</summary>
    private sealed class WindowsDisk(PrepareRequest request, SafeFileHandle disk) : IDiskToPrepare
    {
        private readonly List<SafeFileHandle> _locks = [];
        private readonly Dictionary<string, SafeFileHandle> _volumes = new(StringComparer.OrdinalIgnoreCase);

        public DiskContents? Read() => ReadContents(request.DiskNumber, disk, _volumes);

        // Every volume on the disk, locked and dismounted, so the disk's sectors may be written; the handles keep the locks.
        // Windows lists no volume for a partition marked hidden (such as the UEFI:NTFS partition Rufus puts at the end of a
        // Windows installer stick), and writing over an unlocked one fails, so every partition in the disk's table is locked
        // through its own device too, unless a listed volume starts where it does.
        public void Lock()
        {
            var starts = new HashSet<long>();
            var locked = PrepareSteps.LockAll(
                Volumes().Where(volume => DiskNumberOf(volume) == request.DiskNumber),
                volume =>
                {
                    var extent = ExtentOf(volume);
                    var handle = LockOne(volume.TrimEnd('\\'));
                    if (handle is not null && extent is { } start)
                    {
                        starts.Add(start.Offset);
                    }

                    return handle;
                },
                MountsOf);
            foreach (var (volume, handle) in locked)
            {
                _volumes[volume] = handle;
            }

            foreach (var (number, _) in (Layout(disk)?.Partitions ?? []).Where(partition => !starts.Contains(partition.Partition.Offset)))
            {
                LockOne(@"\\.\Harddisk" + request.DiskNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) + "Partition" + number.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        public uint Write(long diskBytes)
        {
            var signature = RandomUInt();
            PrepareSteps.Write(new HandleDiskWriter(disk), writer => DiskLayout.Write(writer, diskBytes, request.FileSystem, request.Label, signature, RandomUInt()));
            NativeMethods.FlushFileBuffers(disk);
            NativeMethods.DeviceIoControl(disk, IoctlDiskUpdateProperties, null, 0, null, 0, out _, IntPtr.Zero);
            return signature;
        }

        public void Dispose()
        {
            foreach (var handle in _locks)
            {
                handle.Dispose();
            }

            disk.Dispose();
        }

        // Opens one volume, locks it (trying for 10 seconds) and dismounts it, keeping the handle; null when it won't open.
        private SafeFileHandle? LockOne(string path)
        {
            var handle = NativeMethods.CreateFile(path, GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                handle.Dispose();
                return null;
            }

            _locks.Add(handle);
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
            return handle;
        }
    }

    // The disk's table: its ID, its signature when it is an MBR, and its partitions, hidden ones included; null when Windows won't say.
    private static (string TableId, uint? Signature, IReadOnlyList<(int Number, DiskPartition Partition)> Partitions)? Layout(SafeFileHandle disk)
    {
        var layout = new byte[48 + (144 * 256)];
        return !disk.IsInvalid && NativeMethods.DeviceIoControl(disk, IoctlDiskGetDriveLayoutEx, null, 0, layout, layout.Length, out var returned, IntPtr.Zero)
            ? (DiskAnswers.TableId(layout, returned), DiskAnswers.MbrSignature(layout, returned), DiskAnswers.Layout(layout, returned))
            : null;
    }

    // The volume of the new partition: on the disk, starting at 1 MiB. Windows may keep the old partition's volume
    // when the new one has the same place and size, so it is found by where it is, not by being new.
    private static string? WaitForVolume(int disk, uint signature, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        Thread.Sleep(1000);
        while (clock.Elapsed < limit)
        {
            if (PrepareSteps.NewVolume(disk, signature, () => SignatureOf(disk), Volumes(), ExtentOf) is { } volume)
            {
                return volume;
            }

            Thread.Sleep(500);
        }

        return null;
    }

    private static uint? SignatureOf(int disk)
    {
        using var handle = NativeMethods.CreateFile(DiskPath(disk), 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        return Layout(handle)?.Signature;
    }

    // The disk and byte offset where a volume of one extent starts.
    private static (int Disk, long Offset)? ExtentOf(string volume)
    {
        using var handle = NativeMethods.CreateFile(volume.TrimEnd('\\'), 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return null;
        }

        return Extents(handle) is [var only] ? (only.Disk, only.Offset) : null;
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

    // Windows' formatting, in a PowerShell with admin rights. Its command is always the same text: the volume and the label, which a
    // stick may have had from anywhere, are given as environment variables, so no character in them can end a string.
    internal static ProcessStartInfo FormatCommand(string volume, string label)
    {
        const string Script = "$ErrorActionPreference='Stop'; try { Format-Volume -Path $env:LOADOUT_VOLUME -FileSystem exFAT -NewFileSystemLabel ([string]$env:LOADOUT_LABEL)"
            + " -Force -Confirm:$false | Out-Null } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }";
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", Script })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["LOADOUT_VOLUME"] = volume;
        start.Environment["LOADOUT_LABEL"] = label;
        return start;
    }

    private static void FormatExFat(string volume, string label)
    {
        var start = FormatCommand(volume, label);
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

    private static List<string> Volumes() => AllVolumes() ?? [];

    // Every volume of this PC, or null when Windows stopped before the last.
    private static List<string>? AllVolumes()
    {
        const int NoMoreFiles = 18;
        var volumes = new List<string>();
        var name = new char[64];
        using var find = NativeMethods.FindFirstVolume(name, name.Length);
        if (find.IsInvalid)
        {
            return null;
        }

        do
        {
            volumes.Add(new string(name).TrimEnd('\0'));
            Array.Clear(name);
        }
        while (NativeMethods.FindNextVolume(find, name, name.Length));
        return Marshal.GetLastWin32Error() == NoMoreFiles ? volumes : null;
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
            string root, [Out] char[]? name, int nameSize, out uint serial, out uint maxComponent, out uint flags, IntPtr fileSystem, int fileSystemSize);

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
