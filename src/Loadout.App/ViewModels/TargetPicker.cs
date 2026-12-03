using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>One place to install to: the PS2 over the network, or a drive plugged into this PC.</summary>
public sealed class TargetChoice
{
    public const string Ps2Key = "ps2";

    public TargetChoice(DriveTarget? drive, string ps2Host, DriveSetup? setup = null)
    {
        Drive = drive;
        if (drive is null)
        {
            Label = ps2Host.Length == 0 ? "PS2" : "PS2 at " + ps2Host;
            Detail = "Its hard disk, through Loadout Bay over the network";
            return;
        }

        Setup = setup;
        Label = drive.Name + " (" + drive.Letter + ")";
        var how = setup is null
            ? drive.Kind switch
            {
                DriveKind.Usb => "USB",
                DriveKind.SdCard => "SD card",
                DriveKind.Virtual => "virtual disk, for testing",
                DriveKind.Simulated => "simulated, for testing",
                _ => "removable",
            }
            : DriveSetupText.InPicker(setup.Device) + " · " + DriveSetupText.InPicker(setup.Loader);
        Detail = drive.Problem ?? drive.FileSystem + " · " + BackupViewModel.Size(drive.FreeBytes) + " free of " + BackupViewModel.Size(drive.TotalBytes) + " · " + how;
    }

    /// <summary>The drive, or null for the PS2.</summary>
    public DriveTarget? Drive { get; }

    /// <summary>How the PS2 reads the drive, once the user has said; null for the PS2 and for a drive not set up yet.</summary>
    public DriveSetup? Setup { get; }

    public bool IsPs2 => Drive is null;

    /// <summary>
    /// False for a drive the PS2 can read but nobody has said how: picking it asks first. The PS2, and a drive the PS2
    /// can't read as it is, need no setup.
    /// </summary>
    public bool IsReady => Drive is not { IsReadableByPs2: true } || Setup is not null;

    /// <summary>What the choice is remembered by between starts.</summary>
    public string Key => Drive?.Key ?? Ps2Key;

    /// <summary>The picker's first line, such as "USBSTICK (X:)".</summary>
    public string Label { get; }

    /// <summary>The picker's second line: the file system, space and setup, or why the PS2 can't read the drive.</summary>
    public string Detail { get; }

    /// <summary>What a screen reader and the closed picker say.</summary>
    public override string ToString() => Label;
}

/// <summary>
/// The target picker that Installed Games and Install share: the PS2 or one of the drives <see cref="IDriveFinder"/>
/// lists (never an internal disk). The first pick of a drive the PS2 can read asks how the PS2 reads it (through what,
/// and with which loader), with Loadout's guess chosen; Cancel keeps the old target. The pick is remembered between
/// starts; while a remembered drive is unplugged, or forgotten in Settings, the PS2 is shown, and a plugged-in drive
/// comes back unless another pick was made meanwhile.
/// </summary>
public sealed class TargetPicker : ObservableObject
{
    private readonly IDriveFinder _finder;
    private readonly Func<string> _host;
    private readonly Action<string> _save;
    private readonly OperationLog _log;
    private readonly DriveSetups _setups;
    private readonly Func<DriveTarget, DriveSetup, bool, DriveSetup?> _ask;
    private readonly Action<Action> _later;
    private readonly RelayCommand _changeSetup;
    private TargetChoice _selected;
    private string _wanted;
    private bool _refreshing;
    private bool _asking;

    /// <param name="ask">
    /// Asks how the PS2 reads a drive, starting from the given setup; true the first time. Returns the answer, or null
    /// for Cancel.
    /// </param>
    /// <param name="later">Runs an action once the current input is handled (the question opens after the list closes).</param>
    public TargetPicker(
        IDriveFinder finder,
        Func<string> host,
        string? saved,
        Action<string> save,
        OperationLog log,
        DriveSetups setups,
        Func<DriveTarget, DriveSetup, bool, DriveSetup?> ask,
        Action<Action> later)
    {
        _finder = finder ?? throw new ArgumentNullException(nameof(finder));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _save = save ?? throw new ArgumentNullException(nameof(save));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _setups = setups ?? throw new ArgumentNullException(nameof(setups));
        _ask = ask ?? throw new ArgumentNullException(nameof(ask));
        _later = later ?? throw new ArgumentNullException(nameof(later));
        _wanted = string.IsNullOrEmpty(saved) ? TargetChoice.Ps2Key : saved;
        _selected = new TargetChoice(null, host());
        _changeSetup = new RelayCommand(ChangeSetup, () => _selected.Drive is { IsReadableByPs2: true });
        Choices.Add(_selected);
        Refresh();
        _setups.Changed += (_, _) => Refresh();
    }

    public ObservableCollection<TargetChoice> Choices { get; } = new();

    /// <summary>Raised when the pick moves to another target, or the picked drive's facts or setup change.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised after each reading of the drives, so Settings can say which remembered drives are plugged in.</summary>
    public event EventHandler? DrivesRead;

    /// <summary>The drives plugged in at the last reading, set up or not.</summary>
    public IReadOnlyList<DriveTarget> Drives => [.. Choices.Where(choice => choice.Drive is not null).Select(choice => choice.Drive!)];

    public TargetChoice Selected
    {
        get => _selected;
        set
        {
            // A list being rebuilt sets null and old items; only a person's pick counts.
            if (_refreshing || value is null || ReferenceEquals(value, _selected))
            {
                return;
            }

            if (!value.IsReady && value.Drive is { } drive)
            {
                // One question at a time: a list still open while the choices are made anew can pick the drive again.
                if (_asking)
                {
                    return;
                }

                // Asked once the list has closed; the picker shows the old target until the answer comes. The choices are
                // made anew to show it: the combo box's binding ignores a change notice that gives it the same object it
                // last read, so it would keep showing the drive (seen 2026-11-20).
                _asking = true;
                _later(() =>
                {
                    try
                    {
                        Refresh();
                        AskFirst(drive);
                        Refresh();
                    }
                    finally
                    {
                        _asking = false;
                    }
                });
                return;
            }

            _wanted = value.Key;
            Save();
            Select(value);
        }
    }

    /// <summary>The line under the picker that offers NHDDL and Neutrino for a drive set up for NHDDL.</summary>
    public NhddlOfferViewModel? Nhddl { get; set; }

    /// <summary>Prepare for PS2 for the picked drive: its link beside the picker and the line showing its steps.</summary>
    public DrivePrepareViewModel? Prepare { get; set; }

    /// <summary>Eject for the picked drive: its link beside the picker and the line saying how it went.</summary>
    public DriveEjectViewModel? Eject { get; set; }

    /// <summary>Picks a drive by its key as a person would (a drive not set up yet asks first), after reading the drives.</summary>
    public void Pick(string key)
    {
        Refresh();
        if (Choices.FirstOrDefault(choice => choice.Key == key) is { } choice)
        {
            Selected = choice;
        }
    }

    /// <summary>The picked drive, or null when the target is the PS2.</summary>
    public DriveTarget? Drive => _selected.Drive;

    /// <summary>True while the picked drive is set up, so the picker offers to change how the PS2 reads it.</summary>
    public bool CanChangeSetup => _selected.Setup is not null;

    /// <summary>Asks again how the PS2 reads the picked drive, starting from what was said.</summary>
    public ICommand ChangeSetupCommand => _changeSetup;

    /// <summary>Reads the drives again (at start, when the picker opens, and when Windows adds or removes a drive).</summary>
    public void Refresh()
    {
        IReadOnlyList<DriveTarget> drives;
        try
        {
            drives = _finder.Find();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            _log.Add("The drives could not be listed: " + ex.Message);
            drives = [];
        }

        var choices = new List<TargetChoice> { new(null, _host()) };
        choices.AddRange(drives.Select(drive => new TargetChoice(drive, _host(), _setups.Get(drive.Key))));
        var next = choices.FirstOrDefault(choice => choice.Key == _wanted && choice.IsReady) ?? choices[0];
        var changed = next.Key != _selected.Key || next.Detail != _selected.Detail;
        _refreshing = true;
        try
        {
            Choices.Clear();
            foreach (var choice in choices)
            {
                Choices.Add(choice);
            }
        }
        finally
        {
            _refreshing = false;
        }

        _selected = next;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(Drive));
        OnPropertyChanged(nameof(CanChangeSetup));
        _changeSetup.RaiseCanExecuteChanged();
        DrivesRead?.Invoke(this, EventArgs.Empty);
        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void AskFirst(DriveTarget drive)
    {
        var answer = _ask(drive, DriveSetupGuess.For(drive), true);
        if (answer is null)
        {
            return;
        }

        // Saving the setup raises Changed, whose reading of the drives moves the pick to the drive, now ready.
        // When it can't be saved, the pick stays where it was.
        var previous = _wanted;
        _wanted = drive.Key;
        if (!_setups.Save(answer))
        {
            _wanted = previous;
            return;
        }

        Save();
        _log.Add(drive.Name + " (" + drive.Letter + ") is read through " + DriveSetupText.InPicker(answer.Device)
            + ", with " + DriveSetupText.InPicker(answer.Loader) + ".");
    }

    private void ChangeSetup()
    {
        if (_selected.Drive is not { } drive)
        {
            return;
        }

        var answer = _ask(drive, _selected.Setup ?? DriveSetupGuess.For(drive), _selected.Setup is null);
        if (answer is not null && answer != _selected.Setup && _setups.Save(answer))
        {
            _log.Add(drive.Name + " (" + drive.Letter + ") is now read through " + DriveSetupText.InPicker(answer.Device)
                + ", with " + DriveSetupText.InPicker(answer.Loader) + ".");
        }
    }

    private void Select(TargetChoice choice)
    {
        _selected = choice;
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(Drive));
        OnPropertyChanged(nameof(CanChangeSetup));
        _changeSetup.RaiseCanExecuteChanged();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Save()
    {
        try
        {
            _save(_wanted);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            _log.Add("The target pick could not be saved for the next start.");
        }
    }
}
