using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>Who stopped an eject, with the name to show and whether it is Loadout itself.</summary>
public sealed record EjectStopper(string Program, bool IsLoadout);

/// <summary>
/// Reads which program stopped an eject from the System log, where Windows writes Kernel-PnP's event 225 each time a
/// program's open file keeps a device from being removed (readable without admin rights).
/// </summary>
public static class EjectBlockers
{
    private const string Query = "*[System[Provider[@Name='Microsoft-Windows-Kernel-PnP'] and (EventID=225)]]";

    /// <summary>The newest refusal Windows recorded since the eject began, or null when it recorded none.</summary>
    public static EjectStopper? Since(DateTime started)
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, Query) { ReverseDirection = true });
            for (var record = reader.ReadEvent(); record is not null; record = reader.ReadEvent())
            {
                using (record)
                {
                    if (record.TimeCreated is { } time && time < started)
                    {
                        return null;
                    }

                    if (EjectBlocker.FromEvent([.. record.Properties.Select(value => value.Value)]) is { } blocker)
                    {
                        return new EjectStopper(blocker.Program(Description(blocker.ProcessId)), blocker.ProcessId == Environment.ProcessId);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or InvalidOperationException)
        {
            // No log to read: the plain line says a program is using the drive.
        }

        return null;
    }

    // The running program's own description, such as "Notepad"; null once it has quit or when Windows won't say.
    private static string? Description(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.MainModule?.FileVersionInfo.FileDescription;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return null;
        }
    }
}
