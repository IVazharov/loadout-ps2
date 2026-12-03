using System.Globalization;

namespace Loadout.Drives;

/// <summary>How a drive is attached, as Windows reports its bus.</summary>
public enum DriveKind
{
    /// <summary>On the USB bus: a USB stick, a card reader, a USB disk.</summary>
    Usb,

    /// <summary>On the SD or MMC bus: an SD card in a built-in reader.</summary>
    SdCard,

    /// <summary>Another bus with removable media, such as some built-in card readers.</summary>
    Removable,

    /// <summary>A virtual disk (a mounted .vhd or .vhdx), listed only for testing.</summary>
    Virtual,

    /// <summary>A folder standing in for a drive, for testing (<c>--simulate-drive</c>).</summary>
    Simulated,
}

/// <summary>
/// A drive Loadout may install to: a USB stick, an SD card or a removable disk, never an internal disk. A drive the PS2
/// can't read as it is (another file system, or none) is still listed, with <see cref="Problem"/> saying why.
/// </summary>
public sealed record DriveTarget(
    string Root,
    string Label,
    string FileSystem,
    long TotalBytes,
    long FreeBytes,
    uint VolumeSerial,
    DriveKind Kind,
    string Model = "")
{
    /// <summary>True for FAT32 and exFAT, the file systems OPL and NHDDL read.</summary>
    public bool IsReadableByPs2 =>
        string.Equals(FileSystem, "FAT32", StringComparison.OrdinalIgnoreCase)
        || string.Equals(FileSystem, "exFAT", StringComparison.OrdinalIgnoreCase);

    /// <summary>Why the PS2 can't read the drive as it is, or null when it can.</summary>
    public string? Problem => IsReadableByPs2
        ? null
        : FileSystem.Length == 0
            ? "It isn't formatted. The PS2 reads FAT32 and exFAT drives."
            : "It is " + FileSystem + ". The PS2 reads FAT32 and exFAT drives.";

    /// <summary>
    /// What the drive is remembered by: its volume serial number, which formatting changes, or the folder of a
    /// simulated drive.
    /// </summary>
    public string Key => Kind == DriveKind.Simulated
        ? "folder:" + Root
        : "volume:" + VolumeSerial.ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>The drive letter with its colon, such as <c>X:</c>; "test folder" for a simulated drive.</summary>
    public string Letter => Kind == DriveKind.Simulated ? "test folder" : Root.TrimEnd('\\');

    /// <summary>The name Loadout shows: the label, else the device's model, else what kind of drive it is.</summary>
    public string Name
    {
        get
        {
            if (Label.Length > 0)
            {
                return Label;
            }

            if (Model.Length > 0)
            {
                return Model;
            }

            return Kind switch
            {
                DriveKind.SdCard => "SD card",
                DriveKind.Virtual => "Virtual disk",
                DriveKind.Simulated => "Simulated drive",
                _ => "USB drive",
            };
        }
    }
}
