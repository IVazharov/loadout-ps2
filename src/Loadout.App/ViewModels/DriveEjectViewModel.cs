using System.Windows.Input;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>
/// Eject for the picked drive: a link beside Change… and Prepare for PS2,
/// and the "Eject X:" links in the Done lines after Loadout wrote to the drive, all off while something writes there; and
/// for any drive plugged in, as PS2 Setup's Memory cards tab ejects a drive's card's own drive (<see cref="EjectAsync(DriveTarget)"/>).
/// Windows' own Eject does the work (<see cref="WindowsDriveEjector"/>); a refusal names the program Windows says is
/// using the drive. The line under the picker says how it went: once ejected, until another drive is picked or this one
/// is plugged in again; a refusal, while the drive stays picked.
/// </summary>
public sealed class DriveEjectViewModel : ObservableObject
{
    // What Eject does, its tooltip while it may.
    private const string WhatItDoes = "Makes sure everything is on the drive and ejects it, as Windows' Eject does, so it can be pulled out.";

    private readonly TargetPicker _target;
    private readonly IDriveEjector _ejector;
    private readonly Func<DriveTarget, bool> _busy;
    private readonly Func<DateTime, EjectStopper?> _whoStopped;
    private readonly OperationLog _log;
    private readonly RelayCommand _eject;
    private string? _running;
    private readonly Func<string, int?> _diskOf;

    // The roots of the drives on the device being ejected: Windows takes them all away together.
    private IReadOnlyList<string> _ejecting = [];

    // Which disk each drive of the last reading is on, where there are several: two letters can be one device.
    private Dictionary<string, int?> _disks = new(StringComparer.OrdinalIgnoreCase);
    private string? _note;
    private string? _noteKey;
    private bool _noteEjected;

    /// <param name="busy">True while Loadout writes to the drive (installs, artwork, NHDDL, Prepare for PS2).</param>
    /// <param name="diskOf">The number of the disk a drive letter is on; null when Windows doesn't say.</param>
    /// <param name="whoStopped">The program Windows recorded as stopping an eject since the given time, or null.</param>
    public DriveEjectViewModel(
        TargetPicker target,
        IDriveEjector ejector,
        Func<DriveTarget, bool> busy,
        Func<DateTime, EjectStopper?> whoStopped,
        OperationLog log,
        Func<string, int?> diskOf)
    {
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _ejector = ejector ?? throw new ArgumentNullException(nameof(ejector));
        _busy = busy ?? throw new ArgumentNullException(nameof(busy));
        _whoStopped = whoStopped ?? throw new ArgumentNullException(nameof(whoStopped));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _diskOf = diskOf ?? throw new ArgumentNullException(nameof(diskOf));
        ReadDisks();
        _eject = new RelayCommand(() => _ = EjectAsync(), () => CanEject);
        _target.Changed += (_, _) => Notify();
        _target.DrivesRead += (_, _) =>
        {
            ReadDisks();

            // A drive that Windows kept and that was then pulled out by hand: once it is back, that is another story.
            if (_running is null && !_noteEjected && !_target.Drives.Any(drive => drive.Key == _noteKey))
            {
                _noteKey = null;
            }

            Notify();
        };
    }

    private void ReadDisks()
    {
        var drives = _target.Drives.Where(drive => drive.Kind != DriveKind.Simulated).ToList();
        _disks = drives.Count < 2 ? new(StringComparer.OrdinalIgnoreCase) : drives.ToDictionary(drive => drive.Root, drive => _diskOf(drive.Letter), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The drive, and any other letter of the same disk.</summary>
    public IEnumerable<DriveTarget> OnSameDevice(DriveTarget drive) =>
        _disks.GetValueOrDefault(drive.Root) is { } disk
            ? _target.Drives.Where(other => other.Root != drive.Root && _disks.GetValueOrDefault(other.Root) == disk).Prepend(drive)
            : [drive];

    /// <summary>Raised once a drive is ejected, so the pages drop their offers for it.</summary>
    public event EventHandler<DriveTarget>? Ejected;

    /// <summary>Ejects the picked drive.</summary>
    public ICommand EjectCommand => _eject;

    /// <summary>True while a drive is picked: the link shows.</summary>
    public bool IsOffered => _target.Drive is not null;

    /// <summary>True while the picked drive can be ejected now: nothing writes to it and no eject is going on.</summary>
    public bool CanEject => _target.Drive is { } drive && CanEjectDrive(drive);

    /// <summary>True while a drive is being ejected: nothing else may write to it then.</summary>
    public bool IsEjecting => _running is not null;

    /// <summary>True while this drive, or another letter of the same device, is being ejected.</summary>
    public bool IsEjectingDrive(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return _running is not null && _ejecting.Contains(drive.Root, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The link's tooltip, which says why it is off while Loadout writes to the drive.</summary>
    public string Tip => _target.Drive is { } drive ? TipFor(drive) : WhatItDoes;

    /// <summary>The eject going on, or how the last one ended.</summary>
    public string Text => _running ?? (NoteShows ? _note ?? string.Empty : string.Empty);

    public bool HasText => Text.Length > 0;

    public bool TextWarns => _running is null && !_noteEjected;

    private bool NoteShows => _noteKey is not null && (_noteEjected
        ? _target.Drive is null && !_target.Drives.Any(drive => drive.Key == _noteKey)
        : _target.Drive?.Key == _noteKey);

    /// <summary>True while <paramref name="drive"/> can be ejected now: nothing writes to it and no eject is going on.</summary>
    public bool CanEjectDrive(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return _running is null && !OnSameDevice(drive).Any(_busy);
    }

    /// <summary>Eject's tooltip for <paramref name="drive"/>, which says why it is off while Loadout writes to it.</summary>
    public string TipFor(DriveTarget drive)
    {
        ArgumentNullException.ThrowIfNull(drive);
        return OnSameDevice(drive).FirstOrDefault(_busy) is { } written ? "Loadout is writing to " + written.Letter + ". Eject once it has finished." : WhatItDoes;
    }

    /// <summary>Tells the bindings to ask again (a page started or stopped writing to the drive).</summary>
    public void Notify()
    {
        OnPropertyChanged(nameof(IsOffered));
        OnPropertyChanged(nameof(CanEject));
        OnPropertyChanged(nameof(IsEjecting));
        OnPropertyChanged(nameof(Tip));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(HasText));
        OnPropertyChanged(nameof(TextWarns));
        _eject.RaiseCanExecuteChanged();
    }

    /// <summary>Ejects the picked drive, from the link under the picker or a Done line.</summary>
    public Task EjectAsync() => _target.Drive is { } drive ? EjectAsync(drive) : Task.CompletedTask;

    /// <summary>
    /// Ejects <paramref name="drive"/>, the picked one or another plugged in: true with the line under the picker once it is
    /// ejected, false with why not when Windows kept it; null when it couldn't start (Loadout writes there, or another eject
    /// is going on).
    /// </summary>
    public async Task<(bool Ejected, string Note)?> EjectAsync(DriveTarget drive)
    {
        if (!CanEjectDrive(drive))
        {
            return null;
        }

        var where = drive.Name + " (" + drive.Letter + ")";
        _running = DriveEjectText.Ejecting(where);
        _ejecting = [.. OnSameDevice(drive).Select(other => other.Root)];
        _noteKey = drive.Key;
        _note = null;
        Notify();

        // Windows' record of who stopped it is written at the refusal: anything older is about another eject.
        var started = DateTime.Now.AddSeconds(-1);
        DriveEjectResult result;
        try
        {
            result = await Task.Run(() => _ejector.Eject(drive)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Whatever went wrong, the line says so and Eject is offered again.
            result = DriveEjectResult.Failed(ex.Message.TrimEnd());
        }

        _running = null;
        _noteEjected = result.Outcome == DriveEjectOutcome.Ejected;
        string note;
        switch (result.Outcome)
        {
            case DriveEjectOutcome.Ejected:
                note = DriveEjectText.Ejected(where);
                _log.Add(where + " was ejected.");
                break;
            case DriveEjectOutcome.InUse:
                var stopper = drive.Kind == DriveKind.Simulated ? null : await Task.Run(() => _whoStopped(started)).ConfigureAwait(true);
                note = DriveEjectText.InUse(where, stopper?.Program, stopper?.IsLoadout == true);
                _log.Add(note);
                break;
            default:
                note = DriveEjectText.Failed(where, result.Reason);
                _log.Add(note);
                break;
        }

        _note = note;

        if (_noteEjected)
        {
            // The drive leaves the picker, which shows the PS2 until it is plugged in again.
            _target.Refresh();
            Ejected?.Invoke(this, drive);
        }

        Notify();
        return (_noteEjected, note);
    }
}
