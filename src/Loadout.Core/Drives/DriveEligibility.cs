namespace Loadout.Drives;

/// <summary>Windows' STORAGE_BUS_TYPE values that decide whether a drive is listed.</summary>
public enum StorageBus
{
    Unknown = 0,
    Scsi = 1,
    Atapi = 2,
    Ata = 3,
    Ieee1394 = 4,
    Ssa = 5,
    Fibre = 6,
    Usb = 7,
    Raid = 8,
    IScsi = 9,
    Sas = 10,
    Sata = 11,
    Sd = 12,
    Mmc = 13,
    Virtual = 14,
    FileBackedVirtual = 15,
    Spaces = 16,
    Nvme = 17,
    Scm = 18,
    Ufs = 19,
}

/// <summary>
/// Which drives may be install targets. Only drives on the USB, SD or MMC bus, or with removable media, are listed:
/// never an internal disk, whatever its file system ("additional internal drives formatted
/// with FAT32 or exFAT are excluded. This may be dangerous."). Virtual disks are listed only for testing.
/// </summary>
public static class DriveEligibility
{
    /// <summary>The kind of a listed drive, or null when it is not listed.</summary>
    public static DriveKind? KindOf(StorageBus bus, bool removableMedia, bool allowVirtual)
    {
        return bus switch
        {
            StorageBus.Usb => DriveKind.Usb,
            StorageBus.Sd or StorageBus.Mmc => DriveKind.SdCard,
            StorageBus.Virtual or StorageBus.FileBackedVirtual => allowVirtual ? DriveKind.Virtual : null,
            // An internal bus only for media that come out, such as a built-in card reader; never a fixed disk.
            StorageBus.Sata or StorageBus.Ata or StorageBus.Nvme or StorageBus.Sas or StorageBus.Raid
                or StorageBus.Spaces or StorageBus.Scm or StorageBus.Ufs => removableMedia ? DriveKind.Removable : null,
            _ => removableMedia ? DriveKind.Removable : null,
        };
    }

    /// <summary>
    /// Whether a listed drive is a disk rather than a stick or a card: the device says its medium doesn't come out, and Windows takes the drive
    /// for a fixed one. On the SD and MMC bus that is a chip built into the PC. A test drive counts as a stick.
    /// </summary>
    public static bool IsFixedDisk(DriveKind kind, bool removableMedia, bool windowsSaysFixed) =>
        kind is DriveKind.Usb or DriveKind.SdCard && !removableMedia && windowsSaysFixed;
}
