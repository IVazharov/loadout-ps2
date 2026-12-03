using System.Globalization;

namespace Loadout.Drives;

/// <summary>
/// A folder that stands in for a drive, for testing: <c>--simulate-drive &lt;folder&gt;[|&lt;file system&gt;[|&lt;GB&gt;]]</c>,
/// FAT32 and 16 GB unless given. Its free space is its size less what the folder holds.
/// </summary>
public sealed record SimulatedDriveSpec(string Folder, string FileSystem, long SizeBytes)
{
    public const long DefaultSize = 16L << 30;

    /// <summary>Reads a --simulate-drive value; throws <see cref="FormatException"/> for a file system or size it can't use.</summary>
    public static SimulatedDriveSpec Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var parts = text.Split('|', StringSplitOptions.TrimEntries);
        if (parts[0].Length == 0)
        {
            throw new FormatException("A simulated drive needs a folder.");
        }

        var fileSystem = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : "FAT32";
        fileSystem = fileSystem.ToUpperInvariant() switch
        {
            "FAT32" => "FAT32",
            "EXFAT" => "exFAT",
            "NTFS" => "NTFS",
            _ => throw new FormatException("A simulated drive is FAT32, exFAT or NTFS, not " + fileSystem + "."),
        };
        var size = DefaultSize;
        if (parts.Length > 2 && parts[2].Length > 0)
        {
            if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var gb) || gb <= 0)
            {
                throw new FormatException("A simulated drive's size is a number of GB, not " + parts[2] + ".");
            }

            size = (long)(gb * (1L << 30));
        }

        return new SimulatedDriveSpec(Path.GetFullPath(parts[0]), fileSystem, size);
    }
}

/// <summary>
/// The simulated drives given on the command line. Ejecting one takes it out of the list until Loadout starts again,
/// as pulling out a drive would.
/// </summary>
public sealed class SimulatedDriveFinder(IReadOnlyList<SimulatedDriveSpec> drives) : IDriveFinder, IDriveEjector
{
    private readonly HashSet<string> _ejected = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    public IReadOnlyList<DriveTarget> Find()
    {
        var found = new List<DriveTarget>();
        foreach (var spec in drives)
        {
            lock (_gate)
            {
                if (_ejected.Contains(spec.Folder.TrimEnd('\\') + @"\"))
                {
                    continue;
                }
            }

            Directory.CreateDirectory(spec.Folder);
            var used = new DirectoryInfo(spec.Folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
            var root = spec.Folder.TrimEnd('\\') + @"\";
            var label = Path.GetFileName(spec.Folder.TrimEnd('\\')).ToUpperInvariant();
            found.Add(new DriveTarget(
                root,
                label.Length > 11 ? label[..11] : label,
                spec.FileSystem,
                spec.SizeBytes,
                Math.Max(0, spec.SizeBytes - used),
                0,
                DriveKind.Simulated));
        }

        return found;
    }

    public DriveEjectResult Eject(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        lock (_gate)
        {
            _ejected.Add(drive.Root);
        }

        return DriveEjectResult.Done;
    }
}
