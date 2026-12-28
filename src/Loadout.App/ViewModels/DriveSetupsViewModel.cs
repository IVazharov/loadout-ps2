using System.Collections.ObjectModel;
using System.Windows.Input;
using Loadout.Drives;

namespace Loadout.App;

/// <summary>
/// Settings' Drives section: every drive the user has said how the PS2 reads, plugged in or not, with its two choices
/// and Forget. A change is saved at once.
/// </summary>
public sealed class DriveSetupsViewModel : ObservableObject
{
    private readonly DriveSetups _setups;
    private IReadOnlyList<DriveTarget> _plugged = [];

    public DriveSetupsViewModel(DriveSetups setups)
    {
        _setups = setups ?? throw new ArgumentNullException(nameof(setups));
        _setups.Changed += (_, _) => Refresh();
        Refresh();
    }

    public SettingsSection Section { get; } = new("Drives");

    public ObservableCollection<DriveSetupRow> Rows { get; } = new();

    public bool HasRows => Rows.Count > 0;

    public IReadOnlyList<string> DeviceNames { get; } = [.. DriveSetupText.Devices.Select(DriveSetupText.Name)];

    public IReadOnlyList<string> LoaderNames { get; } = [.. DriveSetupText.Loaders.Select(DriveSetupText.Name)];

    /// <summary>Prepare for PS2 for a plugged-in drive, from its row.</summary>
    public Action<DriveTarget>? PrepareDrive { get; set; }

    /// <summary>Takes the drives plugged in now, so each row says whether its drive is.</summary>
    public void ShowPlugged(IReadOnlyList<DriveTarget> plugged)
    {
        _plugged = plugged ?? [];
        Refresh();
    }

    // Rows are kept and updated by key, so a picker isn't rebuilt while it is in use.
    private void Refresh()
    {
        var setups = _setups.All;
        for (var i = Rows.Count - 1; i >= 0; i--)
        {
            if (setups.All(setup => setup.Key != Rows[i].Key))
            {
                Rows.RemoveAt(i);
            }
        }

        for (var i = 0; i < setups.Count; i++)
        {
            var setup = setups[i];
            var plugged = _plugged.FirstOrDefault(drive => drive.Key == setup.Key);
            var row = Rows.FirstOrDefault(r => r.Key == setup.Key);
            if (row is null)
            {
                Rows.Insert(Math.Min(i, Rows.Count), new DriveSetupRow(setup, plugged, Save, Forget, drive => PrepareDrive?.Invoke(drive)));
            }
            else
            {
                row.Update(setup, plugged);
                var at = Rows.IndexOf(row);
                if (at != i && i < Rows.Count)
                {
                    Rows.Move(at, i);
                }
            }
        }

        OnPropertyChanged(nameof(HasRows));
    }

    private void Save(DriveSetup setup)
    {
        if (_setups.Save(setup))
        {
            Section.ShowSaved();
        }
        else
        {
            Section.ShowError();
            Refresh();
        }
    }

    private void Forget(string key)
    {
        if (!_setups.Forget(key))
        {
            Section.ShowError();
        }
    }
}

/// <summary>One remembered drive in Settings: its name, whether it is plugged in, and its two choices.</summary>
public sealed class DriveSetupRow : ObservableObject
{
    private readonly Action<DriveSetup> _save;
    private DriveSetup _setup;
    private DriveTarget? _plugged;

    public DriveSetupRow(DriveSetup setup, DriveTarget? plugged, Action<DriveSetup> save, Action<string> forget, Action<DriveTarget> prepare)
    {
        _setup = setup;
        _plugged = plugged;
        _save = save;
        ForgetCommand = new RelayCommand(() => forget(_setup.Key));
        _prepare = new RelayCommand(() => { if (_plugged is { } drive) { prepare(drive); } }, () => _plugged is { Kind: not DriveKind.Simulated });
    }

    private readonly RelayCommand _prepare;

    /// <summary>Prepare for PS2, while the drive is plugged in.</summary>
    public ICommand PrepareCommand => _prepare;

    public bool IsPlugged => _plugged is not null;

    public string Key => _setup.Key;

    public string Name => _setup.Name;

    // What a screen reader names the row: its words, not the class's.
    public override string ToString() => Name + ", " + Detail;

    /// <summary>Its letter and size when plugged in; else that it isn't, and its size.</summary>
    public string Detail => (_plugged is null ? "Not plugged in" : _plugged.Letter) + " · " + BackupViewModel.Size(_setup.TotalBytes);

    public int DeviceIndex
    {
        get => IndexOf(DriveSetupText.Devices, _setup.Device);
        set
        {
            if (value >= 0 && value < DriveSetupText.Devices.Count && DriveSetupText.Devices[value] != _setup.Device)
            {
                _save(_setup with { Device = DriveSetupText.Devices[value] });
            }
        }
    }

    public int LoaderIndex
    {
        get => IndexOf(DriveSetupText.Loaders, _setup.Loader);
        set
        {
            if (value >= 0 && value < DriveSetupText.Loaders.Count && DriveSetupText.Loaders[value] != _setup.Loader)
            {
                _save(_setup with { Loader = DriveSetupText.Loaders[value] });
            }
        }
    }

    public ICommand ForgetCommand { get; }

    public void Update(DriveSetup setup, DriveTarget? plugged)
    {
        _setup = setup;
        _plugged = plugged;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(DeviceIndex));
        OnPropertyChanged(nameof(LoaderIndex));
        OnPropertyChanged(nameof(IsPlugged));
        _prepare.RaiseCanExecuteChanged();
    }

    private static int IndexOf<T>(IReadOnlyList<T> list, T value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (EqualityComparer<T>.Default.Equals(list[i], value))
            {
                return i;
            }
        }

        return -1;
    }
}
