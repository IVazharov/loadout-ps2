using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Loadout.Drives;

/// <summary>How an eject ended.</summary>
public enum DriveEjectOutcome
{
    /// <summary>Windows let the drive go: it can be pulled out.</summary>
    Ejected,

    /// <summary>A program (or Loadout) is using the drive, so Windows kept it.</summary>
    InUse,

    /// <summary>Windows refused for another reason, or can't eject this kind of drive.</summary>
    Failed,
}

/// <summary>How an eject ended, and why not when it didn't.</summary>
public sealed record DriveEjectResult(DriveEjectOutcome Outcome, string Reason = "")
{
    public static DriveEjectResult Done { get; } = new(DriveEjectOutcome.Ejected);

    public static DriveEjectResult Busy { get; } = new(DriveEjectOutcome.InUse);

    public static DriveEjectResult Failed(string reason) => new(DriveEjectOutcome.Failed, reason);
}

/// <summary>Ejects a drive the target picker lists, as Windows' own Eject does.</summary>
public interface IDriveEjector
{
    DriveEjectResult Eject(DriveTarget drive);
}

/// <summary>Real and virtual drives go through Windows, folders standing in for drives through their finder.</summary>
public sealed class DriveEjector(IDriveEjector windows, IDriveEjector? simulated = null) : IDriveEjector
{
    public DriveEjectResult Eject(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return drive.Kind == DriveKind.Simulated
            ? simulated?.Eject(drive) ?? DriveEjectResult.Failed("it is a test folder.")
            : windows.Eject(drive);
    }
}

/// <summary>
/// The program Windows names for an eject it refused: Kernel-PnP's event 225 in the System log ("The application
/// … with process id … stopped the removal or ejection for the device …"), whose values are the process id, the
/// length and path of its program, and the length and instance of the device.
/// </summary>
public sealed record EjectBlocker(int ProcessId, string ImagePath, string Device)
{
    /// <summary>Reads an event 225's values; null when they aren't laid out as Windows writes them.</summary>
    public static EjectBlocker? FromEvent(IReadOnlyList<object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count < 3 || values[2] is not string { Length: > 0 } image)
        {
            return null;
        }

        var id = values[0] switch
        {
            uint number => (int)number,
            int number => number,
            _ => -1,
        };
        return id < 0 ? null : new EjectBlocker(id, image, values.Count > 4 && values[4] is string device ? device : string.Empty);
    }

    /// <summary>The program's file name, such as <c>explorer.exe</c>, from Windows' device path to it.</summary>
    public string FileName
    {
        get
        {
            var slash = ImagePath.LastIndexOfAny(['\\', '/']);
            return slash < 0 ? ImagePath : ImagePath[(slash + 1)..];
        }
    }

    /// <summary>
    /// The name to show: File Explorer for explorer.exe (its own description says Windows Explorer), else the program's
    /// description when it has one, else its file name without .exe.
    /// </summary>
    public string Program(string? description)
    {
        var file = FileName;
        if (file.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            return "File Explorer";
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            return description.Trim();
        }

        return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
    }
}

/// <summary>What Loadout says about an eject, under the target picker and on the Logs page.</summary>
public static class DriveEjectText
{
    public static string Ejecting(string where) => "Ejecting " + where + "…";

    public static string Ejected(string where) => where + " is ejected: you can pull it out.";

    /// <param name="program">The program Windows named, or null when it named none.</param>
    /// <param name="isLoadout">True when the program is Loadout itself.</param>
    public static string InUse(string where, string? program, bool isLoadout)
    {
        if (isLoadout)
        {
            return where + " wasn't ejected: Loadout itself is still using it. Wait until what it does there has finished, then press Eject again.";
        }

        if (program is null)
        {
            return where + " wasn't ejected: a program is using it. Close any window or file open on the drive, then press Eject again.";
        }

        return program == "File Explorer"
            ? where + " wasn't ejected: File Explorer is using it. Close its windows on the drive, then press Eject again."
            : where + " wasn't ejected: " + program + " is using it. Close what " + program + " has open on the drive, then press Eject again.";
    }

    public static string Failed(string where, string reason) => where + " wasn't ejected: " + reason;
}

/// <summary>
/// Ejects a drive as Windows' Eject does: what Windows still holds for it goes to the drive, then the first device from
/// the disk up that Windows can remove (the USB stick, or the whole USB card reader) is removed as Safely Remove
/// Hardware does, and Windows refuses while a program uses it; a drive with no such device (a card in a reader built
/// into the PC) has its card ejected instead, once its volume could be locked and dismounted.
/// </summary>
public sealed class WindowsDriveEjector : IDriveEjector
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const uint FsctlLockVolume = 0x00090018;
    private const uint FsctlDismountVolume = 0x00090020;
    private const uint IoctlStorageMediaRemoval = 0x002D4804;
    private const uint IoctlStorageEjectMedia = 0x002D4808;
    private const uint IoctlStorageGetDeviceNumber = 0x002D1080;
    private const int CrSuccess = 0;
    private const int CmGetDeviceInterfaceListPresent = 0;
    private const int CmDrpCapabilities = 0x10;
    private const uint CmDevcapRemovable = 0x4;
    private const int MaxPath = 260;

    private static readonly Guid DiskInterface = new("53f56307-b6bf-11d0-94f2-00a0c91efb8b");

    public DriveEjectResult Eject(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        DriveFileWriter.Flush(drive.Root);
        var letter = drive.Root.TrimEnd('\\');
        if (WindowsDiskPreparer.DiskNumberOf(letter) is not { } disk)
        {
            return DriveEjectResult.Failed("Windows didn't say which disk it is. Unplug it, plug it in again, and try again.");
        }

        var node = DiskNode(disk);
        if (node != 0 && RemovableAncestor(node) is var device and not 0)
        {
            return RemoveDevice(device);
        }

        return EjectMedia(letter, drive.Kind);
    }

    /// <summary>What a refusal of Windows' that isn't about a program using the drive means (PNP_VETO_TYPE).</summary>
    public static string VetoReason(int veto) => veto switch
    {
        1 or 6 or 7 or 11 => "Windows said another device or its driver still needs it.",
        8 => "Windows can't eject this kind of drive.",
        9 => "Windows said the device lacks the power to be ejected safely.",
        10 => "Windows needs it to keep running.",
        12 => "Windows wants admin rights to eject it.",
        _ => "Windows refused (reason " + veto.ToString(System.Globalization.CultureInfo.InvariantCulture) + ").",
    };

    /// <summary>
    /// Whether a refusal (PNP_VETO_TYPE) means something holds the drive open: PendingClose 2, WindowsApp 3,
    /// WindowsService 4, OutstandingOpen 5; or Device 6 naming a volume (<c>STORAGE\Volume\…</c>), as Windows reports a
    /// program with a file open on a USB stick: only the drive's own volumes stand in the way of removing it.
    /// </summary>
    public static bool MeansInUse(int veto, string vetoName)
    {
        ArgumentNullException.ThrowIfNull(vetoName);
        return veto is 2 or 3 or 4 or 5
            || (veto == 6 && vetoName.StartsWith(@"STORAGE\Volume", StringComparison.OrdinalIgnoreCase));
    }

    // A program that has just closed a file, or Windows' indexer or a virus scanner reading what was written, can hold
    // the drive for a moment: Windows is asked three times, half a second apart.
    private static DriveEjectResult RemoveDevice(uint device)
    {
        var veto = 0;
        var vetoName = string.Empty;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (attempt > 0)
            {
                Thread.Sleep(500);
            }

            var name = new char[MaxPath];
            var result = NativeMethods.CM_Request_Device_EjectW(device, out veto, name, name.Length, 0);
            if (result == CrSuccess || veto == 13)
            {
                return DriveEjectResult.Done;
            }

            var end = Array.IndexOf(name, '\0');
            vetoName = new string(name, 0, end < 0 ? name.Length : end);
            if (!MeansInUse(veto, vetoName))
            {
                break;
            }
        }

        return MeansInUse(veto, vetoName) ? DriveEjectResult.Busy : DriveEjectResult.Failed(VetoReason(veto));
    }

    private static DriveEjectResult EjectMedia(string letter, DriveKind kind)
    {
        using var volume = NativeMethods.CreateFile(@"\\.\" + letter, GenericRead | GenericWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (volume.IsInvalid)
        {
            return DriveEjectResult.Failed("Windows didn't let Loadout open it.");
        }

        var locked = false;
        for (var attempt = 0; attempt < 10 && !locked; attempt++)
        {
            if (attempt > 0)
            {
                Thread.Sleep(300);
            }

            locked = NativeMethods.DeviceIoControl(volume, FsctlLockVolume, null, 0, null, 0, out _, IntPtr.Zero);
        }

        if (!locked)
        {
            return DriveEjectResult.Busy;
        }

        NativeMethods.DeviceIoControl(volume, FsctlDismountVolume, null, 0, null, 0, out _, IntPtr.Zero);

        // A virtual disk (testing only) says yes to ejecting its media and mounts again at once: Windows let go of it,
        // but only Disk Management's Detach takes it away.
        if (kind == DriveKind.Virtual)
        {
            return DriveEjectResult.Failed("it is a virtual disk. Windows let go of it, but only Disk Management's Detach VHD takes it away.");
        }

        NativeMethods.DeviceIoControl(volume, IoctlStorageMediaRemoval, [0], 1, null, 0, out _, IntPtr.Zero);
        return NativeMethods.DeviceIoControl(volume, IoctlStorageEjectMedia, null, 0, null, 0, out _, IntPtr.Zero)
            ? DriveEjectResult.Done
            : DriveEjectResult.Failed("Windows can't eject this drive. Pull it out once its light has stopped flashing.");
    }

    // The disk's device node, found by its number among the disks Windows lists.
    private static uint DiskNode(int disk)
    {
        var guid = DiskInterface;
        if (NativeMethods.CM_Get_Device_Interface_List_SizeW(out var length, ref guid, null, CmGetDeviceInterfaceListPresent) != CrSuccess || length <= 1)
        {
            return 0;
        }

        var list = new char[length];
        if (NativeMethods.CM_Get_Device_Interface_ListW(ref guid, null, list, length, CmGetDeviceInterfaceListPresent) != CrSuccess)
        {
            return 0;
        }

        foreach (var path in new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            if (DiskNumberOfInterface(path) != disk)
            {
                continue;
            }

            var key = new DevPropKey { FormatId = new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"), PropertyId = 256 };
            var size = 2048;
            var buffer = new byte[size];
            if (NativeMethods.CM_Get_Device_Interface_PropertyW(path, ref key, out _, buffer, ref size, 0) != CrSuccess)
            {
                return 0;
            }

            var instance = System.Text.Encoding.Unicode.GetString(buffer, 0, Math.Max(0, size)).TrimEnd('\0');
            return NativeMethods.CM_Locate_DevNodeW(out var node, instance, 0) == CrSuccess ? node : 0;
        }

        return 0;
    }

    private static int DiskNumberOfInterface(string path)
    {
        using var handle = NativeMethods.CreateFile(path, 0, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        var number = new byte[12];
        return !handle.IsInvalid && NativeMethods.DeviceIoControl(handle, IoctlStorageGetDeviceNumber, null, 0, number, number.Length, out _, IntPtr.Zero)
            ? BitConverter.ToInt32(number, 4)
            : -1;
    }

    // The disk itself or the nearest device above it that Windows can remove: a USB stick's USB device, a USB card
    // reader, an SD card a built-in reader lists; zero when none is (a virtual disk, a card a reader only ejects). The
    // climb stops at the drive's own USB device: when that isn't removable, nothing above it (a hub, a dock) is taken.
    private static uint RemovableAncestor(uint node)
    {
        for (var depth = 0; node != 0 && depth < 8; depth++)
        {
            var caps = new byte[4];
            var size = caps.Length;
            if (NativeMethods.CM_Get_DevNode_Registry_PropertyW(node, CmDrpCapabilities, out _, caps, ref size, 0) == CrSuccess
                && (BitConverter.ToUInt32(caps, 0) & CmDevcapRemovable) != 0)
            {
                return node;
            }

            var id = new char[MaxPath];
            if (NativeMethods.CM_Get_Device_IDW(node, id, id.Length, 0) == CrSuccess
                && new string(id).StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            node = NativeMethods.CM_Get_Parent(out var parent, node, 0) == CrSuccess ? parent : 0;
        }

        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey
    {
        public Guid FormatId;
        public uint PropertyId;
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

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int CM_Get_Device_Interface_List_SizeW(out int length, ref Guid interfaceClass, string? device, int flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int CM_Get_Device_Interface_ListW(ref Guid interfaceClass, string? device, [Out] char[] buffer, int length, int flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int CM_Get_Device_Interface_PropertyW(string path, ref DevPropKey key, out uint type, [Out] byte[] buffer, ref int size, int flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int CM_Locate_DevNodeW(out uint node, string instance, int flags);

        [DllImport("cfgmgr32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int CM_Get_Parent(out uint parent, uint node, int flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int CM_Get_Device_IDW(uint node, [Out] char[] buffer, int length, int flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int CM_Get_DevNode_Registry_PropertyW(uint node, int property, out uint type, [Out] byte[] buffer, ref int length, int flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int CM_Request_Device_EjectW(uint node, out int veto, [Out] char[] vetoName, int nameLength, int flags);
    }
}
