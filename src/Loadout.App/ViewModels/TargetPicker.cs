using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>One place to install to: the PS2 over the network, or a drive plugged into this PC. From two PS2s on, each of them has a line.</summary>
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
        Detail = drive.ProblemInPicker ?? drive.FileSystem + " · " + BackupViewModel.Size(drive.FreeBytes) + " free of " + BackupViewModel.Size(drive.TotalBytes) + " · " + how;
    }

    private TargetChoice(string label, string detail, string? otherPs2, bool canPick)
    {
        (Label, Detail, OtherPs2, CanPick) = (label, detail, otherPs2, canPick);
    }

    /// <summary>The PS2 picked, by its name, with what a pick of another one has to say (<see cref="Ps2sViewModel.News"/>).</summary>
    public static TargetChoice Picked(string name, string host, string? news) => new(name, news ?? Ps2Texts.PickedRow(host), null, canPick: true);

    /// <summary>Another PS2 Loadout has met; <paramref name="why"/> says why it can't be picked now, null when it can.</summary>
    public static TargetChoice Other(KnownPs2 ps2, string? why, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ps2);
        return new(ps2.Called, why ?? Ps2Texts.OtherRow(ps2.LastConnected, now), ps2.Key, canPick: why is null);
    }

    /// <summary>The key of a PS2 that isn't the one picked: picking it goes there and connects. Null for the one picked, and for a drive.</summary>
    public string? OtherPs2 { get; }

    /// <summary>False for another PS2 while something runs on the one picked, as the second line says.</summary>
    public bool CanPick { get; } = true;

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
    public string Key => Drive?.Key ?? (OtherPs2 is null ? Ps2Key : Ps2Key + " " + OtherPs2);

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
    private IReadOnlyList<DriveTarget> _drives = [];
    private string _wanted;
    private bool _refreshing;
    private bool _asking;
    private int _reads;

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

    /// <summary>The drives plugged in at the last reading, set up or not. A list of its own for each reading, so any thread may ask.</summary>
    public IReadOnlyList<DriveTarget> Drives { get; private set; } = [];

    /// <summary>The drives plugged in now, read off the UI thread, for an install whose turn has come; none when they can't be listed.</summary>
    public Task<IReadOnlyList<DriveTarget>> ReadNowAsync() => Task.Run(ReadNow);

    /// <summary>The same for a caller that is off the UI thread already; it touches nothing of the picker's.</summary>
    public IReadOnlyList<DriveTarget> ReadNow()
    {
        try
        {
            return _finder.Find();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            _log.Add("The drives could not be listed: " + ex.Message);
            return [];
        }
    }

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

            if (value.OtherPs2 is { } key)
            {
                // Once the list has closed, as a question may come first; the picker shows the target from before until Loadout is there.
                _later(() =>
                {
                    ShowAgain();
                    if (value.CanPick)
                    {
                        _ = PickPs2(key);
                    }
                });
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
                // last read, so it would keep showing the drive.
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
            Picks();
            Select(value);
        }
    }

    /// <summary>The PS2s to choose from, the one picked among them under <see cref="TargetChoice.Ps2Key"/>; MainViewModel sets it, else there is one.</summary>
    internal Func<IReadOnlyList<TargetChoice>>? Ps2Choices { get; set; }

    /// <summary>A person picks a drive, or the PS2 picked in place of one; not when the picker changes by itself.</summary>
    internal Action Picks { get; set; } = () => { };

    /// <summary>Goes to another PS2, by its key: its pages are cleared, and the target is that one (<see cref="GoToPs2"/>).</summary>
    internal Func<string, Task> PickPs2 { get; set; } = _ => Task.CompletedTask;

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
        _reads++;
        Show(ReadNow());
    }

    /// <summary>The same, read off the UI thread: Loadout doesn't stand still for a drive that hangs. A reading begun later takes its place.</summary>
    public async Task RefreshAsync()
    {
        var mine = ++_reads;
        var drives = await ReadNowAsync().ConfigureAwait(true);
        if (mine == _reads)
        {
            Show(drives);
        }
    }

    /// <summary>Loadout went to another PS2, picked here: it is the target, in place of a drive too.</summary>
    internal void GoToPs2()
    {
        if (_wanted != TargetChoice.Ps2Key)
        {
            _wanted = TargetChoice.Ps2Key;
            Save();
        }

        ShowAgain();
    }

    /// <summary>The choices made anew over the drives read last, without reading them.</summary>
    internal void ShowAgain() => Show(_drives);

    /// <summary>The PS2s, their names or whether they can be picked may have changed: the choices are made anew where one of their lines did.</summary>
    internal void Ps2sChanged()
    {
        var ps2s = Ps2sNow();
        if (!ps2s.Select(Line).SequenceEqual(Choices.Where(choice => choice.IsPs2).Select(Line)))
        {
            ShowAgain();
        }

        static (string, string, string, bool) Line(TargetChoice choice) => (choice.Key, choice.Label, choice.Detail, choice.CanPick);
    }

    private IReadOnlyList<TargetChoice> Ps2sNow() => Ps2Choices?.Invoke() ?? [new TargetChoice(null, _host())];

    private void Show(IReadOnlyList<DriveTarget> drives)
    {
        _drives = drives;
        var choices = new List<TargetChoice>(Ps2sNow());
        choices.AddRange(drives.Select(drive => new TargetChoice(drive, _host(), _setups.Get(drive.Key))));

        // A drive being erased has no volume for a while, then a new one: the picker stays on it until Prepare says how it went, so
        // that nothing asked for meanwhile goes to the PS2 in its place. Install is off for it until then.
        if (_selected.Drive is { } picked && Prepare?.IsPreparing(picked) == true)
        {
            choices.RemoveAll(choice => choice.Drive?.Root == picked.Root);
            choices.Add(_selected);
        }

        var next = choices.FirstOrDefault(choice => choice.Key == _wanted && choice.IsReady) ?? choices.First(choice => choice.Key == TargetChoice.Ps2Key);
        var changed = next.Key != _selected.Key || (!next.IsPs2 && next.Detail != _selected.Detail);
        Drives = [.. choices.Select(choice => choice.Drive).OfType<DriveTarget>()];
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
