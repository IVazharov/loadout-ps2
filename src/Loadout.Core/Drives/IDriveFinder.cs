namespace Loadout.Drives;

/// <summary>Lists the drives Loadout may install to.</summary>
public interface IDriveFinder
{
    /// <summary>The drives plugged in now, in drive letter order; never the Windows drive or an internal disk.</summary>
    IReadOnlyList<DriveTarget> Find();
}

/// <summary>The drives of several finders together, such as the PC's and simulated ones.</summary>
public sealed class CombinedDriveFinder(IReadOnlyList<IDriveFinder> finders) : IDriveFinder
{
    public IReadOnlyList<DriveTarget> Find() => [.. finders.SelectMany(finder => finder.Find())];
}
