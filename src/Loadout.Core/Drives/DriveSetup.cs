namespace Loadout.Drives;

/// <summary>What the PS2 reads a drive through. It decides the memory cards Loadout makes for the drive's games.</summary>
public enum DriveDevice
{
    /// <summary>A USB port: a USB stick, a card reader or a USB disk.</summary>
    UsbPort,

    /// <summary>An MX4SIO adapter: an SD card in memory card slot 2.</summary>
    Mx4sio,

    /// <summary>A memory card device (MMCE), such as SD2PSX or MemCard PRO 2, which keeps its own memory card per game.</summary>
    Mmce,

    /// <summary>The PS2's internal hard disk formatted as exFAT, in a USB case while this PC writes to it.</summary>
    InternalHdd,
}

/// <summary>What starts the games on the drive. It decides how Loadout names their files.</summary>
public enum DriveLoader
{
    /// <summary>Open PS2 Loader: files named like <c>SLUS_208.18.Title.iso</c>, as every OPL lists them.</summary>
    Opl,

    /// <summary>NHDDL with Neutrino: files named by their Redump name.</summary>
    Nhddl,

    /// <summary>Both: OPL's names, which NHDDL reads too.</summary>
    Both,
}

/// <summary>
/// What the user said about a drive when it was first picked: what the PS2 reads it through and what starts its games.
/// Remembered by <see cref="DriveTarget.Key"/>, with the drive's name and size so Settings can list it unplugged.
/// </summary>
public sealed record DriveSetup(string Key, string Name, long TotalBytes, DriveDevice Device, DriveLoader Loader)
{
    public static DriveSetup For(DriveTarget drive, DriveDevice device, DriveLoader loader)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return new DriveSetup(drive.Key, drive.Name, drive.TotalBytes, device, loader);
    }

    /// <summary>The device as the database keeps it.</summary>
    public static string CodeOf(DriveDevice device) => device switch
    {
        DriveDevice.UsbPort => "usb",
        DriveDevice.Mx4sio => "mx4sio",
        DriveDevice.Mmce => "mmce",
        DriveDevice.InternalHdd => "hdd",
        _ => throw new ArgumentOutOfRangeException(nameof(device)),
    };

    /// <summary>The loader as the database keeps it.</summary>
    public static string CodeOf(DriveLoader loader) => loader switch
    {
        DriveLoader.Opl => "opl",
        DriveLoader.Nhddl => "nhddl",
        DriveLoader.Both => "both",
        _ => throw new ArgumentOutOfRangeException(nameof(loader)),
    };

    /// <summary>The device a code names, or null for a code this version doesn't know.</summary>
    public static DriveDevice? DeviceOf(string code) => code switch
    {
        "usb" => DriveDevice.UsbPort,
        "mx4sio" => DriveDevice.Mx4sio,
        "mmce" => DriveDevice.Mmce,
        "hdd" => DriveDevice.InternalHdd,
        _ => null,
    };

    /// <summary>The loader a code names, or null for a code this version doesn't know.</summary>
    public static DriveLoader? LoaderOf(string code) => code switch
    {
        "opl" => DriveLoader.Opl,
        "nhddl" => DriveLoader.Nhddl,
        "both" => DriveLoader.Both,
        _ => null,
    };
}
