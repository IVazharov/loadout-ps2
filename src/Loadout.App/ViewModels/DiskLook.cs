using Loadout.Drives;

namespace Loadout.App;

/// <summary>What Windows says of the PC's disks, for Prepare for PS2 and Eject.</summary>
/// <param name="NumberOf">The number of the disk a drive letter is on; null when Windows doesn't say.</param>
/// <param name="Contents">What a disk holds, by its number; null when it can't be read.</param>
public sealed record DiskLook(Func<string, int?> NumberOf, Func<int, DiskContents?> Contents)
{
    public static DiskLook Windows { get; } = new(WindowsDiskPreparer.DiskNumberOf, WindowsDiskPreparer.ReadContents);
}
