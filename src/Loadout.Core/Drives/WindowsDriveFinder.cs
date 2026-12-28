using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Loadout.Drives;

/// <summary>
/// The PC's drives that may be install targets: each drive letter's device is asked for its bus with
/// IOCTL_STORAGE_QUERY_PROPERTY (no admin rights needed), and <see cref="DriveEligibility"/> keeps USB, SD and
/// removable-media drives only. The Windows drive is never listed. A volume Windows can't read (unformatted) has no
/// usable letter yet and isn't listed.
/// </summary>
public sealed class WindowsDriveFinder(bool allowVirtual) : IDriveFinder
{
    private const uint IoctlStorageQueryProperty = 0x2D1400;
    private const uint FileShareReadWrite = 3;
    private const uint OpenExisting = 3;

    public IReadOnlyList<DriveTarget> Find()
    {
        var system = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        var found = new List<DriveTarget>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is not (DriveType.Removable or DriveType.Fixed)
                    || string.Equals(drive.Name, system, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!drive.IsReady)
                {
                    // An unformatted drive (Windows: "unrecognized volume") is listed, so it can be prepared for the PS2;
                    // a card reader with no card in it is not.
                    if (Unformatted(drive.Name))
                    {
                        var blank = QueryDevice(drive.Name);
                        var blankRemovable = blank.RemovableMedia || (blank.Bus == StorageBus.Unknown && drive.DriveType == DriveType.Removable);
                        if (DriveEligibility.KindOf(blank.Bus, blankRemovable, allowVirtual) is { } blankKind)
                        {
                            found.Add(new DriveTarget(drive.Name, string.Empty, string.Empty, 0, 0, 0, blankKind, blank.Model)
                            {
                                IsFixedDisk = DriveEligibility.IsFixedDisk(blankKind, blankRemovable, drive.DriveType == DriveType.Fixed),
                            });
                        }
                    }

                    continue;
                }

                var device = QueryDevice(drive.Name);
                var removable = device.RemovableMedia || (device.Bus == StorageBus.Unknown && drive.DriveType == DriveType.Removable);
                if (DriveEligibility.KindOf(device.Bus, removable, allowVirtual) is not { } kind)
                {
                    continue;
                }

                var volume = Volume(drive.Name);
                found.Add(new DriveTarget(
                    drive.Name,
                    drive.VolumeLabel,
                    drive.DriveFormat,
                    drive.TotalSize,
                    drive.AvailableFreeSpace,
                    volume.Serial,
                    kind,
                    device.Model)
                {
                    IsFixedDisk = DriveEligibility.IsFixedDisk(kind, removable, drive.DriveType == DriveType.Fixed),
                    IsWriteProtected = volume.ReadOnly,
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Unplugged meanwhile, or a drive Windows won't describe: not listed.
            }
        }

        return found;
    }

    /// <summary>The bus, removable-media flag and model of the device behind a drive letter; Unknown when it won't say.</summary>
    internal static (StorageBus Bus, bool RemovableMedia, string Model) QueryDevice(string root)
    {
        var path = @"\\.\" + root.TrimEnd('\\');
        using var handle = NativeMethods.CreateFile(path, 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            return (StorageBus.Unknown, false, "");
        }

        // STORAGE_PROPERTY_QUERY: StorageDeviceProperty (0), PropertyStandardQuery (0).
        var query = new byte[12];
        var output = new byte[1024];
        if (!NativeMethods.DeviceIoControl(handle, IoctlStorageQueryProperty, query, query.Length, output, output.Length, out var returned, IntPtr.Zero)
            || returned < 32)
        {
            return (StorageBus.Unknown, false, "");
        }

        // STORAGE_DEVICE_DESCRIPTOR: RemovableMedia at 10, VendorIdOffset at 12, ProductIdOffset at 16, BusType at 28.
        var removable = output[10] != 0;
        var bus = (StorageBus)BitConverter.ToInt32(output, 28);
        var model = (Text(output, returned, BitConverter.ToInt32(output, 12)) + " " + Text(output, returned, BitConverter.ToInt32(output, 16))).Trim();
        return (bus, removable, model);
    }

    private static string Text(byte[] buffer, int length, int offset)
    {
        if (offset <= 0 || offset >= length)
        {
            return "";
        }

        var end = Array.IndexOf(buffer, (byte)0, offset, length - offset);
        return Encoding.ASCII.GetString(buffer, offset, (end < 0 ? length : end) - offset).Trim();
    }

    private static bool Unformatted(string root) =>
        !NativeMethods.GetVolumeInformation(root, IntPtr.Zero, 0, out _, out _, out _, IntPtr.Zero, 0)
        && Marshal.GetLastWin32Error() == 1005;

    // Its serial number, 0 when Windows doesn't say, and whether Windows only reads it (FILE_READ_ONLY_VOLUME).
    private static (uint Serial, bool ReadOnly) Volume(string root) =>
        NativeMethods.GetVolumeInformation(root, IntPtr.Zero, 0, out var serial, out _, out var flags, IntPtr.Zero, 0) ? (serial, (flags & 0x00080000) != 0) : (0, false);

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[]? output, int outputSize, out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetVolumeInformation(
            string root, IntPtr name, int nameSize, out uint serial, out uint maxComponent, out uint flags, IntPtr fileSystem, int fileSystemSize);
    }
}
