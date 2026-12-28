using System.Diagnostics;
using System.Globalization;
using Loadout.Bay;

namespace Loadout.App;

/// <summary>
/// What the Loadout that updated itself tells the new one on its command line: the version it replaced, its
/// process (which the new one waits for, so they don't share the window or the database), and whether it was
/// connected to Loadout Bay, so the new one connects again. For testing, <c>--simulate-disc &lt;image&gt;</c> gives Back
/// up discs a simulated drive S: with that image as a scratched disc, and <c>--simulate-dirt from-to,...</c> its dirty
/// sectors; <c>--simulate-drive &lt;folder&gt;</c> gives the target picker a folder as a drive, and <c>--test-drives</c>
/// lets it list virtual disks. And from the environment, read once here: <c>LOADOUT_NO_NETWORK_SEARCH=1</c> turns every
/// network search for Loadout Bay off (<see cref="Search"/>), for test copies.
/// </summary>
public sealed record StartOptions(string? UpdatedFrom, int? WaitFor, bool Reconnect)
{
    public const string UpdatedFromSwitch = "--updated-from";
    public const string WaitForSwitch = "--wait-for";
    public const string ReconnectSwitch = "--reconnect";
    public const string SimulateDiscSwitch = "--simulate-disc";
    public const string SimulateDirtSwitch = "--simulate-dirt";
    public const string SimulateSpinUpSwitch = "--simulate-spinup";
    public const string SimulateDriveSwitch = "--simulate-drive";
    public const string TestDrivesSwitch = "--test-drives";

    /// <summary>
    /// Every --simulate-drive given: a folder the target picker lists as a drive, for testing, as
    /// <c>&lt;folder&gt;[|&lt;file system&gt;[|&lt;GB&gt;]]</c> (FAT32 and 16 GB unless given).
    /// </summary>
    public IReadOnlyList<string> SimulatedDrives { get; init; } = [];

    /// <summary>--test-drives: the target picker also lists virtual disks (mounted .vhd files), for testing.</summary>
    public bool TestDrives { get; init; }

    /// <summary>A disc image for a simulated drive on Back up discs, for testing; null for the PC's own drives.</summary>
    public string? SimulatedDisc { get; init; }

    /// <summary>The simulated disc's dirty sectors, such as "568320-568720,1482880-1483280"; null for two default stretches.</summary>
    public string? SimulatedDirt { get; init; }

    /// <summary>
    /// Every --simulate-disc given: each is a simulated drive (S:, T:, ...), and one that names several images with |
    /// between them holds them in turn, the next disc in it each time its tray closes.
    /// </summary>
    public IReadOnlyList<string> SimulatedDiscs { get; init; } = [];

    /// <summary>--simulate-spinup: seconds a simulated drive refuses to read after a disc goes in; 0 for none.</summary>
    public double SimulatedSpinUpSeconds { get; init; }

    /// <summary>
    /// The search for Loadout Bay on this PC's networks, which Find the PS2 runs, and Connect where Settings has no address or no Loadout Bay
    /// answers at it (<see cref="BaySearch"/>); off while <see cref="NetworkSearch.Variable"/> is 1 in Loadout's environment.
    /// </summary>
    public NetworkSearch Search { get; init; } = NetworkSearch.FromEnvironment(_ => null);

    public static StartOptions Current { get; internal set; } = new(null, null, false);

    public static StartOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        string? from = null;
        int? waitFor = null;
        var reconnect = false;
        string? simulated = null;
        string? dirt = null;
        var discs = new List<string>();
        var drives = new List<string>();
        var testDrives = false;
        double spinUp = 0;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == UpdatedFromSwitch && i + 1 < args.Count)
            {
                from = args[++i];
            }
            else if (args[i] == WaitForSwitch && i + 1 < args.Count
                && int.TryParse(args[++i], NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                waitFor = pid;
            }
            else if (args[i] == ReconnectSwitch)
            {
                reconnect = true;
            }
            else if (args[i] == SimulateDiscSwitch && i + 1 < args.Count)
            {
                simulated ??= args[i + 1];
                discs.Add(args[++i]);
            }
            else if (args[i] == SimulateSpinUpSwitch && i + 1 < args.Count
                && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            {
                spinUp = seconds;
            }
            else if (args[i] == SimulateDirtSwitch && i + 1 < args.Count)
            {
                dirt = args[++i];
            }
            else if (args[i] == SimulateDriveSwitch && i + 1 < args.Count)
            {
                drives.Add(args[++i]);
            }
            else if (args[i] == TestDrivesSwitch)
            {
                testDrives = true;
            }
        }

        return new StartOptions(from, waitFor, reconnect)
        {
            SimulatedDisc = simulated,
            SimulatedDirt = dirt,
            SimulatedDiscs = discs,
            SimulatedSpinUpSeconds = spinUp,
            SimulatedDrives = drives,
            TestDrives = testDrives,
        };
    }

    /// <summary>
    /// Reads this process's command line and its environment's <see cref="NetworkSearch.Variable"/>, and waits up to 20 s
    /// for the Loadout it replaced to close.
    /// </summary>
    public static void Load(IReadOnlyList<string> args)
    {
        Current = Parse(args) with { Search = NetworkSearch.FromEnvironment(Environment.GetEnvironmentVariable) };
        if (Current.WaitFor is not { } pid)
        {
            return;
        }

        try
        {
            using var old = Process.GetProcessById(pid);
            old.WaitForExit(TimeSpan.FromSeconds(20));
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
        catch (InvalidOperationException)
        {
        }
    }

    /// <summary>The command line for the new Loadout after an update.</summary>
    public static IReadOnlyList<string> AfterUpdate(string oldVersion, bool reconnect)
    {
        var args = new List<string> { UpdatedFromSwitch, oldVersion, WaitForSwitch, Environment.ProcessId.ToString(CultureInfo.InvariantCulture) };
        if (reconnect)
        {
            args.Add(ReconnectSwitch);
        }

        return args;
    }
}
