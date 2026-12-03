using System.Text.RegularExpressions;

namespace Loadout.Drives;

/// <summary>
/// Loadout's best guess at a drive's setup, which the first-pick question starts with: the device from the drive's bus
/// (an SD card, or a card reader on USB, suggests MX4SIO; anything else a USB port), the loader from what is on the
/// drive (NHDDL's or Neutrino's folders suggest NHDDL, OPL's suggest OPL, both suggest Both, nothing suggests OPL).
/// </summary>
public static partial class DriveSetupGuess
{
    // Folders and files only OPL makes or reads at a drive's root: its settings, USBExtreme's list, themes, cheats, languages, apps.
    private static readonly string[] OplFolders = ["THM", "CHT", "LNG", "APPS"];
    private static readonly string[] OplFiles = ["conf_opl.cfg", "ul.cfg"];

    // NHDDL keeps its settings and cache in nhddl\, Neutrino lives in neutrino\.
    private static readonly string[] NhddlFolders = ["nhddl", "neutrino"];

    public static DriveSetup For(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return DriveSetup.For(drive, DeviceOf(drive), LoaderOf(drive.Root));
    }

    public static DriveDevice DeviceOf(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return drive.Kind is DriveKind.SdCard or DriveKind.Removable || LooksLikeCardReader(drive.Model)
            ? DriveDevice.Mx4sio
            : DriveDevice.UsbPort;
    }

    /// <summary>True for the names card readers give themselves on USB, such as "Generic- SD/MMC" or "USB3.0 CRW-SD".</summary>
    public static bool LooksLikeCardReader(string model) => model is not null && CardReader().IsMatch(model);

    public static DriveLoader LoaderOf(string root)
    {
        var opl = false;
        var nhddl = false;
        try
        {
            var info = new DirectoryInfo(root);
            if (!info.Exists)
            {
                return DriveLoader.Opl;
            }

            foreach (var entry in info.EnumerateFileSystemInfos())
            {
                var name = entry.Name;
                if (entry is DirectoryInfo)
                {
                    opl |= OplFolders.Contains(name, StringComparer.OrdinalIgnoreCase);
                    nhddl |= NhddlFolders.Contains(name, StringComparer.OrdinalIgnoreCase);
                }
                else
                {
                    opl |= OplFiles.Contains(name, StringComparer.OrdinalIgnoreCase);
                    nhddl |= name.StartsWith("nhddl", StringComparison.OrdinalIgnoreCase)
                        && name.EndsWith(".elf", StringComparison.OrdinalIgnoreCase);
                }
            }

            // Games named as OPL names them, such as DVD\SLUS_208.18.Bionicle.iso.
            opl = opl || HasOplNamedGame(Path.Combine(root, "DVD")) || HasOplNamedGame(Path.Combine(root, "CD"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // A drive that can't be read gets the plain guess; the user corrects it.
        }

        return (opl, nhddl) switch
        {
            (true, true) => DriveLoader.Both,
            (false, true) => DriveLoader.Nhddl,
            _ => DriveLoader.Opl,
        };
    }

    private static bool HasOplNamedGame(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return false;
        }

        return Directory.EnumerateFiles(folder).Any(file => OplName().IsMatch(Path.GetFileName(file)));
    }

    [GeneratedRegex(@"^[A-Z]{4}_\d{3}\.\d{2}\..+\.(iso|zso)$", RegexOptions.IgnoreCase)]
    private static partial Regex OplName();

    [GeneratedRegex(@"\bSD\b|\bMMC\b|card|reader|CRW", RegexOptions.IgnoreCase)]
    private static partial Regex CardReader();
}
