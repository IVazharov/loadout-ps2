using System.Windows.Input;
using Loadout.Setup;

namespace Loadout.App;

/// <summary>A device as a row's box lists it: "Memory card 1", "USB stick", "None".</summary>
public sealed record PathDeviceOption(PathDevice Device, string Text)
{
    public override string ToString() => Text;
}

/// <summary>
/// One row of the paths dialog: its device, the hard disk's partition, the file's folders and name after the fixed '/',
/// and its check's state with "Use myapp.elf" for a name found in other capitals. Any edit drops the dialog's check.
/// </summary>
public sealed class PathRowViewModel : ObservableObject
{
    private readonly MenuPathsViewModel _owner;
    private PathDeviceOption _device;
    private string _partition = string.Empty;
    private string _path = string.Empty;
    private PathCheck? _check;

    internal PathRowViewModel(MenuPathsViewModel owner, int index, IReadOnlyList<PathDeviceOption> devices)
    {
        _owner = owner;
        Index = index;
        Devices = devices;
        _device = devices[0];
        UseCommand = new RelayCommand(Use);
    }

    /// <summary>Its place, 0 for "Path 1".</summary>
    public int Index { get; }

    /// <summary>"Path 1", "Path 2", "Path 3".</summary>
    public string Label => "Path " + (Index + 1);

    public IReadOnlyList<PathDeviceOption> Devices { get; }

    public PathDeviceOption Device
    {
        get => _device;
        set
        {
            if (value is not null && SetField(ref _device, value))
            {
                if (value.Device == PathDevice.HardDisk && _partition.Length == 0 && _owner.Partitions.Count > 0)
                {
                    _partition = _owner.Partitions[0];
                    OnPropertyChanged(nameof(Partition));
                }

                // A row set back to None makes no value: its path goes, so no greyed path seems to count.
                if (value.Device == PathDevice.None && (_path.Length > 0 || _partition.Length > 0))
                {
                    (_path, _partition) = (string.Empty, string.Empty);
                    OnPropertyChanged(nameof(Path));
                    OnPropertyChanged(nameof(Partition));
                }

                OnPropertyChanged(nameof(ShowsPartition));
                OnPropertyChanged(nameof(TakesPath));
                OnPropertyChanged(nameof(PathHelp));
                OnPropertyChanged(nameof(PathRoom));
                _owner.Edited();
            }
        }
    }

    /// <summary>True while the device is the hard disk: the partition box shows before the '/'.</summary>
    public bool ShowsPartition => _device.Device == PathDevice.HardDisk;

    /// <summary>
    /// False while the device is None: the row makes no value, so its path box takes no typing, only a whole value pasted,
    /// which sets the device (<see cref="MenuPathsViewModel.Paste"/>).
    /// </summary>
    public bool TakesPath => _device.Device != PathDevice.None;

    /// <summary>The path box's tooltip and help text on None, which say why it takes no typing; null on a device.</summary>
    public string? PathHelp => TakesPath ? null : MenuPaths.NoDeviceHelp;

    public IReadOnlyList<string> Partitions => _owner.Partitions;

    /// <summary>True when a partition can be typed, as Loadout couldn't list the hard disk's; else it is picked from the list.</summary>
    public bool PartitionTyped => _owner.PartitionTyped;

    /// <summary>The row as a screen reader names it: "Path 1: mc0:/APPS/WLE.ELF", "Path 3: None".</summary>
    public string AccessibleName => MenuPaths.Named(Row, Index);

    public string Partition
    {
        get => _partition;
        set
        {
            if (SetField(ref _partition, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(PathRoom));
                _owner.Edited();
            }
        }
    }

    /// <summary>The file's folders and name, without the '/' drawn before the box.</summary>
    public string Path
    {
        get => _path;
        set
        {
            if (SetField(ref _path, value ?? string.Empty))
            {
                _owner.Edited();
            }
        }
    }

    /// <summary>The path box's MaxLength: what a launcher's 255 characters leave after the device and partition.</summary>
    public int PathRoom => MenuPaths.PathRoom(Row);

    /// <summary>True while the row can be filled: the first always, another while the one above it holds a path.</summary>
    public bool IsOn => _owner.IsOn(Index);

    /// <summary>The check's state beside the path: "Found", "Not found", "Can't check", "Found as myapp.elf"; empty unchecked.</summary>
    public string StateText => _check?.Text ?? string.Empty;

    /// <summary>True for a state that needs the note under the rows: anything but found.</summary>
    public bool StateWarns => _check is { State: PathState.NotFound or PathState.FoundAs };

    /// <summary>"Use myapp.elf" for a name found in other capitals; null for none.</summary>
    public string? UseText => _check?.Use;

    public bool HasUse => UseText is not null;

    public ICommand UseCommand { get; }

    internal PathRow Row => new(_device.Device, _partition, _path);

    internal void Show(PathCheck? check)
    {
        _check = check;
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(StateWarns));
        OnPropertyChanged(nameof(UseText));
        OnPropertyChanged(nameof(HasUse));
    }

    internal void RaiseIsOn()
    {
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(AccessibleName));
    }

    /// <summary>Fills the row from a whole value pasted (<see cref="MenuPaths.Paste"/>).</summary>
    internal void Fill(PathRow row)
    {
        _device = Devices.First(option => option.Device == row.Device);
        _partition = row.Partition;
        _path = row.Path;
        OnPropertyChanged(nameof(Device));
        OnPropertyChanged(nameof(Partition));
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(ShowsPartition));
        OnPropertyChanged(nameof(TakesPath));
        OnPropertyChanged(nameof(PathHelp));
        OnPropertyChanged(nameof(PathRoom));
        _owner.Edited();
    }

    // "Use myapp.elf": the name as the device holds it goes in the box, and the dialog checks again.
    private void Use()
    {
        if (_check is { FoundName: { Length: > 0 } found })
        {
            Path = MenuPaths.UseName(_path, found);
            _owner.CheckAgain();
        }
    }
}

/// <summary>
/// The paths dialog of Add item…'s "Another program on the PS2…" and PS2BBL Add…'s: up to three rows, the values they
/// make, the check on the PS2 through the page's Loadout Bay connection, and the button's label and state, all as
/// <see cref="MenuPaths"/> rules. Confirm checks first; every row found closes the dialog with the values
/// (<see cref="Result"/>), else it offers "Add anyway" or says why it can't. Closing it any other way, during the check
/// too, is Cancel: the check stops and nothing is added (<see cref="Closed"/>).
/// </summary>
public sealed class MenuPathsViewModel : ObservableObject
{
    private readonly MenuPaths _rules;
    private readonly Func<IReadOnlyList<PathRow>, CancellationToken, Task<(IReadOnlyList<PathCheck>? Checks, PathsTrouble Trouble)>> _check;
    private readonly Func<IReadOnlyList<string>, string?> _refusal;
    private IReadOnlyList<PathCheck>? _checks;
    private PathsTrouble _trouble;
    private CancellationTokenSource? _checking;
    private PathsView _view;
    private string? _refused;
    private string? _pasteRefused;
    private bool _cancelled;

    /// <param name="rules">The rules for the menu the item goes into.</param>
    /// <param name="name">The item's name, for the title.</param>
    /// <param name="check">Checks rows on the PS2, or says why it couldn't.</param>
    /// <param name="refusal">Why values can't be added though they are right (PA7, the 512 files), or null.</param>
    public MenuPathsViewModel(
        MenuPaths rules,
        string name,
        Func<IReadOnlyList<PathRow>, CancellationToken, Task<(IReadOnlyList<PathCheck>? Checks, PathsTrouble Trouble)>> check,
        Func<IReadOnlyList<string>, string?> refusal)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        ArgumentNullException.ThrowIfNull(name);
        _check = check ?? throw new ArgumentNullException(nameof(check));
        _refusal = refusal ?? throw new ArgumentNullException(nameof(refusal));
        Title = rules.Title(name);
        Partitions = rules.Partitions;
        PathDeviceOption[] devices = [.. rules.Devices.Select(device => new PathDeviceOption(device, MenuPaths.DeviceText(device)))];
        PathDeviceOption[] withNone = [.. devices, new PathDeviceOption(PathDevice.None, MenuPaths.DeviceText(PathDevice.None))];
        Rows = [.. Enumerable.Range(0, MenuPaths.RowCount).Select(at => new PathRowViewModel(this, at, at == 0 ? devices : withNone))];
        foreach (var row in Rows.Skip(1))
        {
            row.Device = row.Devices[^1];
        }

        _view = Compute();
    }

    /// <summary>Fills the first row, with a program picked elsewhere.</summary>
    internal void Fill(PathRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Rows[0].Fill(row);
    }

    public string Title { get; }

    public string Body => _rules.Body;

    /// <summary>PA8's note when the hard disk isn't offered; empty when it is.</summary>
    public string DevicesNote => _rules.DevicesNote;

    public bool HasDevicesNote => DevicesNote.Length > 0;

    public string Hint { get; } = MenuPaths.Hint;

    public IReadOnlyList<string> Partitions { get; }

    /// <summary>True when the partition box takes typing: Loadout couldn't list the hard disk's partitions (<see cref="MenuPaths.PartitionsListed"/>).</summary>
    public bool PartitionTyped => !_rules.PartitionsListed;

    public IReadOnlyList<PathRowViewModel> Rows { get; }

    /// <summary>False while the check runs: the rows are off, so no row changes under it; Cancel stays on.</summary>
    public bool RowsOn => !IsChecking;

    /// <summary>"In FREEHDB.CNF: mc0:/APPS/MYAPP.ELF, mass:/MYAPP.ELF"; empty with no value yet.</summary>
    public string Values => _view.Values;

    /// <summary>
    /// The note under the rows: why the last paste was refused, until the next edit (<see cref="MenuPaths.PasteRefusal"/>);
    /// else why right values can't be added (PA7), else the view's.
    /// </summary>
    public string Note => _pasteRefused ?? _refused ?? _view.Note;

    public bool NoteIsWarning => _pasteRefused is null && (_refused is not null || _view.NoteIsWarning);

    public string ConfirmLabel => _view.ConfirmLabel;

    public bool CanConfirm => _refused is null && _view.CanConfirm;

    public bool IsChecking => _checking is not null;

    /// <summary>The values the item starts, once the dialog closed with them; null else.</summary>
    public IReadOnlyList<string>? Result { get; private set; }

    /// <summary>
    /// Confirm: after a check that found a row, or with "Add anyway", it adds as checked; else the check runs, and the item
    /// goes in when every row is found. True when the
    /// dialog closes with <see cref="Result"/>.
    /// </summary>
    public async Task<bool> ConfirmAsync()
    {
        if (!CanConfirm || IsChecking || _cancelled)
        {
            return false;
        }

        if (_checks is not null && _trouble == PathsTrouble.None && _view.AddsAsChecked)
        {
            Result = MenuPaths.Values(RowsNow());
            return true;
        }

        await RunCheckAsync().ConfigureAwait(true);
        if (_view.AddsNow && CanConfirm && !_cancelled)
        {
            Result = MenuPaths.Values(RowsNow());
            return true;
        }

        return false;
    }

    /// <summary>
    /// The dialog closed: a check still running stops; closed by Confirm (<paramref name="confirmed"/>), it keeps
    /// <see cref="Result"/>, so the item is added; closed any other way (X, Esc, Cancel), nothing is added, also by a
    /// check that ends after.
    /// </summary>
    public void Closed(bool confirmed)
    {
        _checking?.Cancel();
        if (!confirmed)
        {
            _cancelled = true;
            Result = null;
        }
    }

    /// <summary>
    /// A paste into row <paramref name="index"/>'s path box (<see cref="MenuPaths.Paste"/>): a whole value fills the row
    /// and the paste goes no further (true); a path is the text to paste (<paramref name="text"/>); else refused, and the
    /// note says why where the user can do something about it.
    /// </summary>
    public bool Paste(int index, string pasted, out string? text)
    {
        // A row on None takes only a whole value, which sets its device.
        var (row, path) = _rules.Paste(pasted);
        text = Rows[index].TakesPath ? path : null;
        if (row is not null)
        {
            Rows[index].Fill(row);
            return true;
        }

        _pasteRefused = text is null ? _rules.PasteRefusal(pasted, Rows[index].Row.Device) : null;
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(NoteIsWarning));
        return false;
    }

    internal bool IsOn(int index) => MenuPaths.IsOn(RowsNow(), index);

    // Any edit drops the check: Confirm checks again.
    internal void Edited()
    {
        _checks = null;
        _trouble = PathsTrouble.None;
        _pasteRefused = null;
        foreach (var row in Rows)
        {
            row.Show(null);
            row.RaiseIsOn();
        }

        Refresh();
    }

    internal async void CheckAgain()
    {
        if (_cancelled)
        {
            return;
        }

        try
        {
            await RunCheckAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Closed while it checked: nothing to show.
        }
    }

    private async Task RunCheckAsync()
    {
        var rows = RowsNow();
        using var checking = new CancellationTokenSource();
        _checking = checking;
        Refresh();
        try
        {
            var (checks, trouble) = await _check(rows, checking.Token).ConfigureAwait(true);

            // Closed meanwhile, or a row edited while it checked: what it found is for other rows.
            if (checking.IsCancellationRequested || !rows.SequenceEqual(RowsNow()))
            {
                return;
            }

            (_checks, _trouble) = (checks, trouble);
            var used = Rows.Where(row => row.Row.Device != PathDevice.None && MenuPaths.IsOn(rows, row.Index)).ToList();
            for (var at = 0; at < used.Count; at++)
            {
                used[at].Show(checks is not null && at < checks.Count ? checks[at] : null);
            }
        }
        catch (OperationCanceledException)
        {
            // The dialog closed: it shows nothing more.
        }
        finally
        {
            _checking = null;
            Refresh();
        }
    }

    private List<PathRow> RowsNow() => [.. Rows.Select(row => row.Row)];

    private PathsView Compute() => _rules.View(RowsNow(), _checks, IsChecking, _trouble);

    private void Refresh()
    {
        _view = Compute();
        var values = MenuPaths.Values(RowsNow());
        _refused = _view.CanConfirm && !IsChecking && values.Count > 0 ? _refusal(values) : null;
        OnPropertyChanged(nameof(Values));
        OnPropertyChanged(nameof(Note));
        OnPropertyChanged(nameof(NoteIsWarning));
        OnPropertyChanged(nameof(ConfirmLabel));
        OnPropertyChanged(nameof(CanConfirm));
        OnPropertyChanged(nameof(IsChecking));
        OnPropertyChanged(nameof(RowsOn));
    }
}
