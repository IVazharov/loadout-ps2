using Loadout.Drives;

namespace Loadout.Fakes;

/// <summary>A folder that stands for a drive, as Loadout's own test folder does.</summary>
internal static class TestDrive
{
    public static DriveTarget At(string folder) => new(folder, "STICK", "exFAT", 16L << 30, 8L << 30, 1, DriveKind.Simulated);
}
