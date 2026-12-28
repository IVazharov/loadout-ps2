using System.IO;
using System.Windows.Input;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Persistence;
using Microsoft.Data.Sqlite;

namespace Loadout.App;

/// <summary>
/// "Put Loadout Bay on a USB stick…", on Installed Games' card until a PS2 was connected once, and in Settings: it opens the dialog, copies the file
/// this Loadout carries, and says how that ended where it was asked for. On the card that is what to do on the PS2, kept between starts; in Settings,
/// whose person has a list and no card, the row's note.
/// </summary>
public sealed class BayStickOffer : ObservableObject
{
    private readonly Func<byte[]?> _bundledBay;
    private readonly TargetPicker _target;
    private readonly DriveEjectViewModel _eject;
    private readonly Func<DriveTarget, bool> _busy;
    private readonly Action _useChanged;
    private readonly InstalledGamesViewModel _games;
    private readonly UiStateStore _uiState;
    private readonly OperationLog _log;

    // The roots of the drives being written to: a copy whose dialog was closed may still be stopping as the next one begins.
    private readonly List<string> _writing = [];
    private bool _carriesBay;

    // The drive "Eject E:" is for, in Settings or on Installed Games; null for none.
    private DriveTarget? _ejects;
    private bool _inSettings;
    private string _settingsNote = BayStickTexts.SettingsNote;
    private string _ejectLine = string.Empty;

    // The second line of the result on Installed Games once the stick is out: that it can be taken out was so before.
    private string _isOut = string.Empty;

    /// <param name="busy">Whether Loadout writes to a drive, prepares or ejects it.</param>
    /// <param name="useChanged">Told as a copy begins and ends.</param>
    /// <param name="uiState">Keeps what the file was put on, for the card's steps after a restart.</param>
    public BayStickOffer(
        Func<byte[]?> bundledBay,
        TargetPicker target,
        DriveEjectViewModel eject,
        Func<DriveTarget, bool> busy,
        Action useChanged,
        InstalledGamesViewModel games,
        UiStateStore uiState,
        OperationLog log)
    {
        _bundledBay = bundledBay ?? throw new ArgumentNullException(nameof(bundledBay));
        _target = target ?? throw new ArgumentNullException(nameof(target));
        _eject = eject ?? throw new ArgumentNullException(nameof(eject));
        _busy = busy ?? throw new ArgumentNullException(nameof(busy));
        _useChanged = useChanged ?? throw new ArgumentNullException(nameof(useChanged));
        _games = games ?? throw new ArgumentNullException(nameof(games));
        _uiState = uiState ?? throw new ArgumentNullException(nameof(uiState));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        PutCommand = new RelayCommand(() => Open(inSettings: false));
        PutFromSettingsCommand = new RelayCommand(() => Open(inSettings: true));
        EjectCommand = new AsyncRelayCommand(EjectAsync);
        _games.CarriesBay = () => IsOffered;
        _games.OnStick = Kept();
        _target.DrivesRead += (_, _) =>
        {
            // Out of the PC, however it went.
            if (_ejects is { } drive && BayStick.Now(drive, _target.Drives) is null)
            {
                ItIsOut();
            }
        };
        _eject.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DriveEjectViewModel.CanEject))
            {
                OnPropertyChanged(nameof(CanEject));
                OnPropertyChanged(nameof(EjectTip));
            }
        };
    }

    /// <summary>Shows the dialog and returns once it is closed; the window sets it.</summary>
    public Action<BayStickViewModel> ShowDialog { get; set; } = dialog => dialog.Dispose();

    /// <summary>The copy itself; a test may hold it.</summary>
    internal Func<DriveTarget, Func<IReadOnlyList<DriveTarget>>, ReadOnlyMemory<byte>, CancellationToken, BayStickResult> Copy { get; set; } = BayStickCopy.Run;

    /// <summary>The look at a drive that the dialog's note goes by; a test may watch it.</summary>
    internal Func<DriveTarget, BayStickLook> Look { get; set; } = BayStickLook.Of;

    /// <summary>The folder Loadout runs from: its stick can't be ejected while it does.</summary>
    internal string AppFolder { get; set; } = AppContext.BaseDirectory;

    /// <summary>False for a build that carries no loadout-bay.elf: there is nothing to put on a stick.</summary>
    public bool IsOffered => _carriesBay |= _bundledBay() is not null;

    /// <summary>The card's link.</summary>
    public ICommand PutCommand { get; }

    /// <summary>The link in Settings.</summary>
    public ICommand PutFromSettingsCommand { get; }

    /// <summary>"Eject E:", beside the result.</summary>
    public ICommand EjectCommand { get; }

    /// <summary>The note under Settings' link: what it is for, or how it ended.</summary>
    public string SettingsNote
    {
        get => _settingsNote;
        private set => SetField(ref _settingsNote, value);
    }

    /// <summary>True while Settings' note offers to eject the stick.</summary>
    public bool OffersEject => _inSettings && _ejects is not null;

    public string EjectLabel => _ejects is { } drive ? "Eject " + drive.Letter : string.Empty;

    public bool CanEject => _ejects is { } drive && _eject.CanEjectDrive(drive);

    public string? EjectTip => _ejects is { } drive ? _eject.TipFor(drive) : null;

    /// <summary>In Settings: the eject under way, or how it ended; empty for none.</summary>
    public string EjectLine
    {
        get => _ejectLine;
        private set
        {
            if (SetField(ref _ejectLine, value))
            {
                OnPropertyChanged(nameof(HasEjectLine));
            }
        }
    }

    public bool HasEjectLine => _ejectLine.Length > 0;

    /// <summary>The drives a copy writes to now.</summary>
    public IReadOnlyList<string> Writes => _writing;

    private void Open(bool inSettings)
    {
        if (_bundledBay() is not { } elf)
        {
            return;
        }

        _ = _target.RefreshAsync();
        ShowDialog(new BayStickViewModel(_target, _busy, elf.Length, (drive, stop) => CopyAsync(drive, elf, inSettings, stop), Look));
    }

    // It says how it went also after its dialog was closed: a Cancel that came too late leaves the file there.
    private async Task<BayStickResult> CopyAsync(DriveTarget drive, byte[] elf, bool inSettings, CancellationToken stop)
    {
        _writing.Add(drive.Root);
        _useChanged();
        BayStickResult result;
        try
        {
            result = await Task.Run(() => Copy(drive, _target.ReadNow, elf, stop), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Whatever it was, the dialog says so and Copy is on again.
            result = new BayStickResult(BayStickOutcome.Failed, ex.Message);
        }
        finally
        {
            _writing.Remove(drive.Root);
            _useChanged();
        }

        _log.Add(BayStickTexts.LogLine(drive, result));
        if (result.IsThere)
        {
            Finished(drive, result.Outcome == BayStickOutcome.Already, inSettings);
        }

        return result;
    }

    private void Finished(DriveTarget drive, bool already, bool inSettings)
    {
        var on = BayOnStick.Of(drive);
        Keep(on);
        _games.OnStick = on;
        var runsHere = RunningJobs.IsOn(AppFolder, drive.Root);
        _inSettings = inSettings;
        EjectLine = string.Empty;
        if (inSettings)
        {
            SettingsNote = BayStickTexts.SettingsDone(drive, already, runsHere);
        }
        else
        {
            _isOut = BayStickTexts.IsOut(drive);
            _games.ShowOnStick(PageStatus.Ok(BayStickTexts.Done(drive, already), BayStickTexts.TakeOut(drive, runsHere)));
        }

        ShowEject(runsHere ? null : drive);
        _target.Refresh();
    }

    private void ShowEject(DriveTarget? drive)
    {
        _ejects = drive;
        _games.ShowStickEject(_inSettings ? null : drive);
        OnPropertyChanged(nameof(OffersEject));
        OnPropertyChanged(nameof(EjectLabel));
        OnPropertyChanged(nameof(CanEject));
        OnPropertyChanged(nameof(EjectTip));
    }

    // Once it is ejected the picker's line says so, as after any eject, and in Settings the row; a refusal, which that line has only for the drive
    // picked, is said here.
    private async Task EjectAsync()
    {
        if (_ejects is not { } drive)
        {
            return;
        }

        if (!_eject.CanEjectDrive(drive))
        {
            Say(_eject.TipFor(drive));
            return;
        }

        ShowEject(null);
        EjectLine = _inSettings ? DriveEjectText.Ejecting(InstallTarget.NameOf(drive)) : string.Empty;
        if (await _eject.EjectAsync(drive).ConfigureAwait(true) is not { } ended)
        {
            ShowEject(drive);
            return;
        }

        if (!ended.Ejected && BayStick.Now(drive, _target.Drives) is { } still)
        {
            ShowEject(still);
            Say(ended.Note);
        }
        else if (!ended.Ejected)
        {
            ItIsOut();
        }
        else
        {
            // Settings has no steps under it, and says it as every eject does.
            Say(_inSettings ? ended.Note : BayStickTexts.CanComeOut(drive));
        }
    }

    // Pulled out by hand: nothing is left to eject, nor what a refused eject said.
    private void ItIsOut()
    {
        ShowEject(null);
        Say(_inSettings ? string.Empty : _isOut);
    }

    private void Say(string line)
    {
        if (_inSettings)
        {
            EjectLine = line;
        }
        else
        {
            _games.ShowStickLine(line);
        }
    }

    // Losing it costs the card's steps after a restart, and no more.
    private void Keep(BayOnStick on)
    {
        try
        {
            _uiState.Set(BayOnStick.Key, on.Kept);
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            _log.Add("Loadout couldn't keep that Loadout Bay is on a stick for its next start: " + ex.Message);
        }
    }

    private BayOnStick? Kept()
    {
        try
        {
            return BayOnStick.Read(_uiState.Get(BayOnStick.Key));
        }
        catch (Exception ex) when (ex is SqliteException or IOException)
        {
            return null;
        }
    }
}
