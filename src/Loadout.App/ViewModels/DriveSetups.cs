using System.IO;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>How a drive setup's choices read in the first-pick question, Settings and the target picker.</summary>
public static class DriveSetupText
{
    public static readonly IReadOnlyList<DriveDevice> Devices = [DriveDevice.UsbPort, DriveDevice.Mx4sio, DriveDevice.Mmce, DriveDevice.InternalHdd];

    public static readonly IReadOnlyList<DriveLoader> Loaders = [DriveLoader.Opl, DriveLoader.Nhddl, DriveLoader.Both];

    public static string Name(DriveDevice device) => device switch
    {
        DriveDevice.UsbPort => "USB port",
        DriveDevice.Mx4sio => "MX4SIO",
        DriveDevice.Mmce => "Memory card device (MMCE)",
        DriveDevice.InternalHdd => "Internal hard disk (exFAT)",
        _ => device.ToString(),
    };

    public static string Detail(DriveDevice device) => device switch
    {
        DriveDevice.UsbPort => "A USB stick, card reader or disk in one of the PS2's USB ports.",
        DriveDevice.Mx4sio => "An SD card in an MX4SIO adapter, in memory card slot 2.",
        DriveDevice.Mmce => "SD2PSX, MemCard PRO 2 and the like, in a memory card slot. It keeps a memory card for each game itself.",
        DriveDevice.InternalHdd => "A fat PS2's own hard disk formatted as exFAT, in a USB case while this PC writes to it.",
        _ => string.Empty,
    };

    /// <summary>The device in the target picker's second line.</summary>
    public static string InPicker(DriveDevice device) => device switch
    {
        DriveDevice.UsbPort => "USB port",
        DriveDevice.Mx4sio => "MX4SIO",
        DriveDevice.Mmce => "MMCE",
        DriveDevice.InternalHdd => "internal hard disk",
        _ => device.ToString(),
    };

    public static string Name(DriveLoader loader) => loader switch
    {
        DriveLoader.Opl => "Open PS2 Loader (OPL)",
        DriveLoader.Nhddl => "NHDDL",
        DriveLoader.Both => "OPL and NHDDL",
        _ => loader.ToString(),
    };

    public static string Detail(DriveLoader loader) => loader switch
    {
        DriveLoader.Opl => "Games are named like SLUS_208.18.Title.iso, as every OPL lists them.",
        DriveLoader.Nhddl => "With Neutrino. Games are named by their Redump name.",
        DriveLoader.Both => "Games are named as OPL names them, which NHDDL reads too.",
        _ => string.Empty,
    };

    /// <summary>The loader in the target picker's second line.</summary>
    public static string InPicker(DriveLoader loader) => loader switch
    {
        DriveLoader.Opl => "OPL",
        DriveLoader.Nhddl => "NHDDL",
        DriveLoader.Both => "OPL and NHDDL",
        _ => loader.ToString(),
    };
}

/// <summary>
/// The drives' remembered setups, shared by the target picker, its first-pick question and Settings. Changes are saved
/// at once; one that can't be saved is logged and changes nothing.
/// </summary>
public sealed class DriveSetups
{
    private readonly DriveSetupStore _store;
    private readonly OperationLog _log;
    private readonly Dictionary<string, DriveSetup> _setups = new(StringComparer.Ordinal);

    public DriveSetups(DriveSetupStore store, OperationLog log)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        try
        {
            foreach (var setup in store.All())
            {
                _setups[setup.Key] = setup;
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            log.Add("The drives' setups could not be read: " + ex.Message);
        }
    }

    /// <summary>Raised after a setup is saved or forgotten.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised after a setup is saved (before <see cref="Changed"/>), with what it was before, if anything.</summary>
    public event EventHandler<DriveSetupSaved>? Saved;

    /// <summary>Every remembered drive, by name.</summary>
    public IReadOnlyList<DriveSetup> All =>
        [.. _setups.Values.OrderBy(setup => setup.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(setup => setup.Key, StringComparer.Ordinal)];

    public DriveSetup? Get(string key) => _setups.GetValueOrDefault(key);

    public bool Save(DriveSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        try
        {
            _store.Save(setup);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            _log.Add("How the PS2 reads " + setup.Name + " could not be saved: " + ex.Message);
            return false;
        }

        var before = _setups.GetValueOrDefault(setup.Key);
        _setups[setup.Key] = setup;
        Saved?.Invoke(this, new DriveSetupSaved(before, setup));
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Forget(string key)
    {
        if (!_setups.TryGetValue(key, out var setup))
        {
            return true;
        }

        try
        {
            _store.Forget(key);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            _log.Add(setup.Name + " could not be forgotten: " + ex.Message);
            return false;
        }

        _setups.Remove(key);
        _log.Add("Forgot how the PS2 reads " + setup.Name + ". Picking it again asks again.");
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }
}

/// <summary>A drive's setup as saved, and what it was before (null the first time).</summary>
public sealed record DriveSetupSaved(DriveSetup? Before, DriveSetup After);
