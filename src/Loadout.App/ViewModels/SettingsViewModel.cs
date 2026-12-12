using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Persistence;
using Microsoft.Data.Sqlite;

namespace Loadout.App;

/// <summary>What the line under the address says: help or progress, a Bay found, or why none was.</summary>
public enum AddressNoteKind
{
    Plain,
    Found,
    NoneFound,
    NoNetwork,
}

/// <summary>A row of Find Bay's picker: a found Loadout Bay, and whether its address is the one set.</summary>
public sealed record FoundBayRow(FoundBay Bay, bool IsCurrent)
{
    public string Address => Bay.Address.ToString();

    public string Label => "Loadout Bay " + Bay.Version;

    public string AccessibleName => Address + ", " + Label + (IsCurrent ? ", current" : "");
}

// Each setting saves as it changes; there is no Save button.
public sealed class SettingsViewModel : ObservableObject
{
    private const string AddressHelp = "The address Loadout Bay shows on the TV.";

    private const string EnterAddress = "Enter the PS2's address, or Find Bay.";

    private readonly AppSettingsStore _store;
    private readonly OperationLog _log;
    private readonly SaveBackupStore _saveStore;
    private readonly SaveBackups _saves;
    private readonly Func<Question, bool> _confirm;
    private readonly Action _stopSaveBackups;
    private string _host;
    private string _addressNote;
    private AddressNoteKind _noteKind;
    private string _cutNote = "";
    private ThemeChoice _theme;
    private bool _checkForUpdates;
    private bool _resumeConversions;
    private string _backupFolder;
    private bool _finding;
    private bool _choosing;
    private CancellationTokenSource? _findRun;
    private bool _windowsDark = AppTheme.WindowsIsDark();
    private string _savesFolder;
    private string _savesNote = CardTexts.SavesBackupsNote;
    private bool _movingSaves;

    // True while Change… looks at the backups (their folder, totals, whether they can move there), off the UI thread.
    private bool _checkingSaves;

    // The PS2 Loadout connected to last, as the store knew it when Settings last read it; null before it met one.
    private ConsoleAnswer? _lastPs2;
    private bool _autoBackup;

    /// <summary>
    /// Settings, each saved as it changes: the stored settings and their store; the log; Backups on this PC and the PS2s'
    /// answers, for the "Saves backups" and "Automatic backups" rows; the questions; and what stops a backup of saves that
    /// runs meanwhile (the automatic backup) before the saves backups move.
    /// </summary>
    public SettingsViewModel(
        AppSettingsStore store,
        AppSettings stored,
        OperationLog log,
        SaveBackupStore saveStore,
        SaveBackups saves,
        Func<Question, bool> confirm,
        Action stopSaveBackups)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        ArgumentNullException.ThrowIfNull(stored);
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _saveStore = saveStore ?? throw new ArgumentNullException(nameof(saveStore));
        _saves = saves ?? throw new ArgumentNullException(nameof(saves));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _stopSaveBackups = stopSaveBackups ?? throw new ArgumentNullException(nameof(stopSaveBackups));
        _savesFolder = stored.SavesFolderOrDefault();
        ChangeSavesFolderCommand = new AsyncRelayCommand(ChangeSavesFolderAsync, ex => _log.Add("Couldn't change the saves backups folder: " + ex.Message));
        ReadAutoBackup();

        // A host name saved by an older Loadout can't go in the editor; the editor starts empty.
        _host = Ipv4Text.IsValid(stored.Ps2Host) ? stored.Ps2Host.Trim() : string.Empty;
        _addressNote = HelpNote;
        _theme = stored.Theme;
        _checkForUpdates = stored.CheckForUpdates;
        _resumeConversions = stored.ResumeConversions;
        _backupFolder = stored.BackupFolder;
        ChangeBackupFolderCommand = new RelayCommand(() => ChooseBackupFolder());
        FindBayCommand = new AsyncRelayCommand(FindBayAsync, ex => Report(ex.Message));
        CancelFindCommand = new RelayCommand(CancelFind);
        // The user's own input wins over a search, and ends what the last one said.
        AddressEditedCommand = new RelayCommand(() =>
        {
            CancelFind();
            if (_noteKind != AddressNoteKind.Plain)
            {
                SetNote(AddressNoteKind.Plain, HelpNote);
            }
        });
        AppTheme.WindowsModeChanged += () =>
        {
            _windowsDark = AppTheme.WindowsIsDark();
            OnPropertyChanged(nameof(ThemeHelp));
        };
    }

    public SettingsSection Ps2 { get; } = new("PS2");

    public SettingsSection Appearance { get; } = new("Appearance");

    public SettingsSection Updates { get; } = new("Updates");

    public SettingsSection Backups { get; } = new("Backups");

    /// <summary>Where Back up discs keeps its copies; empty until the first backup asks for one.</summary>
    public string BackupFolder => _backupFolder;

    public string BackupFolderText => _backupFolder.Length == 0 ? "Not chosen yet. The first backup asks for one." : _backupFolder;

    public ICommand ChangeBackupFolderCommand { get; }

    /// <summary>The folder Windows' documents folder suggests: Documents\PS2 Backups.</summary>
    public static string SuggestedBackupFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PS2 Backups");

    /// <summary>
    /// Asks for the backup folder, starting in the one set or the suggested one, and keeps the answer. Returns the folder,
    /// or null when the choice was cancelled or could not be saved.
    /// </summary>
    public string? ChooseBackupFolder()
    {
        var start = _backupFolder.Length > 0 ? _backupFolder : SuggestedBackupFolder;
        try
        {
            Directory.CreateDirectory(start);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            start = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose where to keep disc backups",
            InitialDirectory = start,
            FolderName = start,
            Multiselect = false,
        };
        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        return SetBackupFolder(dialog.FolderName) ? _backupFolder : null;
    }

    /// <summary>Keeps a new backup folder. Returns false when it could not be saved.</summary>
    public bool SetBackupFolder(string folder)
    {
        var value = folder.Trim();
        if (string.Equals(value, _backupFolder, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!Save(Backups, settings => settings with { BackupFolder = value }))
        {
            return false;
        }

        _backupFolder = value;
        OnPropertyChanged(nameof(BackupFolder));
        OnPropertyChanged(nameof(BackupFolderText));
        _log.Add("Disc backups are kept in " + value + ".");
        return true;
    }

    /// <summary>Settings' "Saves backups": where Backups on this PC keeps saves and whole cards, a full path.</summary>
    public string SavesFolder => _savesFolder;

    /// <summary>The note under it: what the folder keeps, or how far a move of the backups has got.</summary>
    public string SavesFolderNote
    {
        get => _savesNote;
        private set => SetField(ref _savesNote, value);
    }

    /// <summary>"Saves backups"' Change…, off while it looks at the backups and while they move.</summary>
    public bool CanChangeSavesFolder => !_movingSaves && !_checkingSaves;

    /// <summary>
    /// "Saves backups"' Change…: the folder dialog ("Choose where Loadout keeps saves"), then, when backups exist, the
    /// question to move them, so Backups on this PC and Restore… keep working; Cancel keeps the old folder.
    /// </summary>
    public ICommand ChangeSavesFolderCommand { get; }

    /// <summary>
    /// Settings' "Automatic backups": the answer to "Back up this PS2's saves at each Connect?" for the PS2 Loadout connected
    /// to last; before Loadout has met one, the answer given ahead, which the first PS2 it connects to takes over. Ticking or
    /// clearing it answers for that PS2, so it isn't asked any more.
    /// </summary>
    public bool AutoBackupForLastPs2
    {
        get => _autoBackup;
        set
        {
            if (value == _autoBackup)
            {
                return;
            }

            try
            {
                _saveStore.SetAnswer(_lastPs2?.ConsoleKey ?? string.Empty, value);
                _autoBackup = value;
                Backups.ShowSaved();
                _log.Add((value ? "Automatic backups are on. " : "Automatic backups are off. ") + AutoBackupNote);
            }
            catch (SqliteException ex)
            {
                Backups.ShowError();
                _log.Add("Couldn't save the settings: " + ex.Message);
            }

            OnPropertyChanged();
        }
    }

    /// <summary>The note under it: "For the PS2 at 192.168.77.2.", or "Loadout asks the first time it connects to a PS2.".</summary>
    public string AutoBackupNote => CardTexts.AutoBackupFor(_lastPs2?.Host);

    /// <summary>
    /// Reads the PS2 Loadout connected to last, and its answer, again: as Settings opens, and after a Connect noted a PS2 or
    /// the question was answered.
    /// </summary>
    public void ReadAutoBackup()
    {
        try
        {
            _lastPs2 = _saveStore.LastConnected();
            _autoBackup = (_lastPs2 ?? _saveStore.Answer(string.Empty))?.AutoBackup == true;
        }
        catch (SqliteException ex)
        {
            _log.Add("Couldn't read whether the PS2's saves are backed up at each Connect: " + ex.Message);
        }

        OnPropertyChanged(nameof(AutoBackupForLastPs2));
        OnPropertyChanged(nameof(AutoBackupNote));
    }

    // Change…: when backups exist in a folder that can be read, they move first, after the question: to a folder in the
    // saves folder, or holding it, they can't, which a message says. The automatic backup running meanwhile is stopped, so
    // Loadout Bay is free; any other keep waits for the move in SaveBackups, then goes to the new folder. The new folder is
    // kept once they are there. Backups in a folder that can't be read can't move, and the new folder is kept at once. A
    // move that fails keeps the old folder, those moved staying moved, and says so. The backups are looked at off the UI
    // thread, as a move or a run of the automatic backup may hold them meanwhile.
    private async Task ChangeSavesFolderAsync()
    {
        if (!CanChangeSavesFolder)
        {
            return;
        }

        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = CardTexts.SavesFolderDialogTitle,
            InitialDirectory = Directory.Exists(_savesFolder) ? _savesFolder : documents,
            Multiselect = false,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var chosen = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dialog.FolderName));
        if (string.Equals(chosen, Path.TrimEndingDirectorySeparator(Path.GetFullPath(_savesFolder)), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SaveBackupTotals totals;
        string? refused;
        SetCheckingSaves(true);
        try
        {
            (totals, refused) = await Task.Run(() => _saves.FolderProblem() is null ? (_saves.Totals(), _saves.CantMoveTo(chosen)) : (new SaveBackupTotals(0, 0, 0), (string?)null));
        }
        finally
        {
            SetCheckingSaves(false);
        }

        if (totals.Backups > 0 || totals.Bytes > 0)
        {
            if (refused is not null)
            {
                _confirm(CardQuestions.ToQuestion(CardTexts.MoveBackupsRefused(refused)));
                return;
            }

            if (!_confirm(CardQuestions.ToQuestion(CardTexts.MoveBackupsQuestion(totals.Saves, totals.Bytes, _savesFolder))))
            {
                return;
            }

            SetMovingSaves(true);
            try
            {
                _stopSaveBackups();
                await _saves.MoveAsync(chosen, new Progress<int>(percent => SavesFolderNote = CardTexts.MovingBackups(percent)), CancellationToken.None);
            }
            catch (Exception ex) when (ex is SaveBackupException or SqliteException or IOException or UnauthorizedAccessException)
            {
                _log.Add("Not all saves backups were moved to " + chosen + ": " + ex.Message);
                _confirm(CardQuestions.ToQuestion(CardTexts.MoveBackupsFailed(ex.Message, _savesFolder)));
                return;
            }
            finally
            {
                SetMovingSaves(false);
            }
        }

        // The default folder is kept as none, so it follows Documents wherever Windows moves it.
        var kept = string.Equals(chosen, AppSettings.DefaultSavesFolder, StringComparison.OrdinalIgnoreCase) ? null : chosen;
        if (Save(Backups, settings => settings with { SavesFolder = kept }))
        {
            _savesFolder = chosen;
            OnPropertyChanged(nameof(SavesFolder));
            _log.Add("Saves backups are kept in " + chosen + ".");
        }
    }

    private void SetCheckingSaves(bool checking)
    {
        _checkingSaves = checking;
        OnPropertyChanged(nameof(CanChangeSavesFolder));
    }

    private void SetMovingSaves(bool moving)
    {
        _movingSaves = moving;
        SavesFolderNote = moving ? CardTexts.MovingBackups(0) : CardTexts.SavesBackupsNote;
        OnPropertyChanged(nameof(CanChangeSavesFolder));
    }

    /// <summary>
    /// Whether compressing and converting copies that closing Loadout stopped, or left waiting, goes on by itself when
    /// Loadout starts. Off, they wait until Convert to CHD or Convert to ISO/BIN is pressed for them.
    /// </summary>
    public bool ResumeConversions
    {
        get => _resumeConversions;
        set
        {
            if (value == _resumeConversions)
            {
                return;
            }

            _resumeConversions = value;
            OnPropertyChanged();
            Save(Backups, settings => settings with { ResumeConversions = value });
            _log.Add(value
                ? "Compressing and converting copies goes on by itself when Loadout starts."
                : "Compressing and converting copies no longer goes on by itself when Loadout starts.");
        }
    }

    /// <summary>Whether Loadout asks GitHub for a newer version when it starts. The update dialog changes it too.</summary>
    public bool CheckForUpdates
    {
        get => _checkForUpdates;
        set
        {
            if (value == _checkForUpdates)
            {
                return;
            }

            _checkForUpdates = value;
            OnPropertyChanged();
            Save(Updates, settings => settings with { CheckForUpdates = value });
            _log.Add(value ? "Loadout checks for updates when it starts." : "Loadout no longer checks for updates when it starts.");
        }
    }

    public ICommand FindBayCommand { get; }

    public ICommand CancelFindCommand { get; }

    public ICommand AddressEditedCommand { get; }

    /// <summary>The Loadout Bays the last search found, when it found more than one, sorted by address.</summary>
    public ObservableCollection<FoundBayRow> FoundBays { get; } = [];

    /// <summary>True while the picker of several found Loadout Bays is open. Closing it without a choice changes nothing.</summary>
    public bool IsChoosing
    {
        get => _choosing;
        set
        {
            if (SetField(ref _choosing, value) && !value && FoundBays.Count > 0)
            {
                FoundBays.Clear();
                if (_noteKind == AddressNoteKind.Plain)
                {
                    SetNote(AddressNoteKind.Plain, HelpNote);
                }
            }
        }
    }

    public bool IsFinding
    {
        get => _finding;
        private set
        {
            if (SetField(ref _finding, value))
            {
                OnPropertyChanged(nameof(CanFind));
                OnPropertyChanged(nameof(FindLabel));
                OnPropertyChanged(nameof(FindStatus));
            }
        }
    }

    public bool CanFind => !_finding;

    public string FindLabel => _finding ? "Searching…" : "_Find Bay";

    /// <summary>The button's UIA item status; its name stays "Find Bay".</summary>
    public string FindStatus => _finding ? "Searching" : "";

    /// <summary>The PS2's IPv4 address, or empty while none is set. The editor only ever sets a valid one.</summary>
    public string Host
    {
        get => _host;
        set
        {
            if (!Ipv4Text.IsValid(value) || !SetField(ref _host, value.Trim()))
            {
                return;
            }

            SetNote(AddressNoteKind.Plain, AddressHelp);
            if (Save(Ps2, settings => settings with { Ps2Host = _host }))
            {
                _log.Add(string.Create(CultureInfo.InvariantCulture, $"PS2 address set to {_host}."));
            }
        }
    }

    /// <summary>The line under the address: its help, Find Bay's progress, or what it found.</summary>
    public string AddressNote
    {
        get => _addressNote;
        private set => SetField(ref _addressNote, value);
    }

    public bool NoteIsPlain => _noteKind == AddressNoteKind.Plain;

    public bool NoteIsFound => _noteKind == AddressNoteKind.Found;

    public bool NoteIsNoneFound => _noteKind == AddressNoteKind.NoneFound;

    /// <summary>True when the note says nothing answered, or that there is no network: both offer Search again.</summary>
    public bool NoteOffersSearch => _noteKind is AddressNoteKind.NoneFound or AddressNoteKind.NoNetwork;

    /// <summary>After a search that found nothing: which part of a larger network was swept, or empty.</summary>
    public string CutNote
    {
        get => _cutNote;
        private set
        {
            if (SetField(ref _cutNote, value))
            {
                OnPropertyChanged(nameof(HasCutNote));
            }
        }
    }

    public bool HasCutNote => _cutNote.Length > 0;

    private string HelpNote => _host.Length == 0 ? EnterAddress : AddressHelp;

    /// <summary>
    /// Keeps a page's own choices as they are changed there: the install ticks (Install, Back up discs) and how Back up
    /// discs keeps its copies. A failure goes to the Logs page, as the page has no Saved mark of its own.
    /// </summary>
    public void SaveInstallOptions(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        try
        {
            var stored = _store.Load();
            if (!Ipv4Text.IsValid(stored.Ps2Host))
            {
                stored = stored with { Ps2Host = _host };
            }

            _store.Save(change(stored));
        }
        catch (Exception ex) when (ex is ArgumentException or SqliteException or IOException or UnauthorizedAccessException)
        {
            _log.Add("Couldn't save the page's options: " + ex.Message);
        }
    }

    public ThemeChoice Theme
    {
        get => _theme;
        set
        {
            if (!SetField(ref _theme, value))
            {
                return;
            }

            AppTheme.Apply(value);
            Save(Appearance, settings => settings with { Theme = value });
        }
    }

    public string ThemeHelp => AppTheme.HighContrast
        ? "A Windows contrast theme is on, so Loadout uses its colours."
        : _windowsDark
            ? "System follows Windows' app mode (now dark)."
            : "System follows Windows' app mode (now light).";

    // Writes one change over what is stored. An old host name the editor couldn't show is not kept.
    private bool Save(SettingsSection section, Func<AppSettings, AppSettings> change)
    {
        try
        {
            var stored = _store.Load();
            if (!Ipv4Text.IsValid(stored.Ps2Host))
            {
                stored = stored with { Ps2Host = _host };
            }

            _store.Save(change(stored));
            section.ShowSaved();
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or SqliteException or IOException or UnauthorizedAccessException)
        {
            section.ShowError();
            _log.Add("Couldn't save the settings: " + ex.Message);
            return false;
        }
    }

    // The probe, then the sweep, with the progress in the note.
    private async Task FindBayAsync()
    {
        CancelFind();
        IsChoosing = false;
        var run = new CancellationTokenSource();
        _findRun = run;
        IsFinding = true;
        SetNote(AddressNoteKind.Plain, BaySearch.Asking);
        BaySearchResult result;
        try
        {
            result = await BaySearch.RunAsync(
                note =>
                {
                    if (_findRun == run)
                    {
                        SetNote(AddressNoteKind.Plain, note);
                    }
                },
                run.Token);
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            if (_findRun == run)
            {
                _findRun = null;
                IsFinding = false;
            }

            run.Dispose();
        }

        if (result.Off)
        {
            CutNote = "";
            SetNote(AddressNoteKind.Plain, NetworkSearch.OffLine);
            _log.Add("Find Bay: " + NetworkSearch.OffLine);
        }
        else if (result.NoNetwork)
        {
            CutNote = "";
            SetNote(AddressNoteKind.NoNetwork, BaySearch.NoNetwork);
            _log.Add("Find Bay: " + BaySearch.NoNetwork);
        }
        else if (result.Found.Count == 0)
        {
            CutNote = result.CutNote;
            SetNote(AddressNoteKind.NoneFound, "No Loadout Bay answered. Check that:");
            _log.Add("Find Bay: no Loadout Bay answered." + (result.CutNote.Length > 0 ? " " + result.CutNote : ""));
        }
        else if (result.Found.Count == 1)
        {
            Use(result.Found[0]);
        }
        else
        {
            foreach (var bay in result.Found)
            {
                FoundBays.Add(new FoundBayRow(bay, BaySearch.IsAt(bay, _host)));
            }

            Report(string.Create(CultureInfo.CurrentCulture, $"Found {result.Found.Count} Loadout Bays. Choose one."));
            IsChoosing = true;
        }
    }

    // Stops a search at once; what it still finds is dropped, and the note shows the help again.
    private void CancelFind()
    {
        if (_findRun is not { } run)
        {
            return;
        }

        _findRun = null;
        run.Cancel();
        IsFinding = false;
        SetNote(AddressNoteKind.Plain, HelpNote);
        _log.Add("Find Bay cancelled.");
    }

    /// <summary>The picker's choice: its address is set and saved.</summary>
    public void Choose(FoundBayRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Use(row.Bay, chosen: true);
        IsChoosing = false;
    }

    /// <summary>Sets and saves a found Loadout Bay's address, and says so in the note.</summary>
    public void Use(FoundBay bay, bool chosen = false)
    {
        ArgumentNullException.ThrowIfNull(bay);
        var address = bay.Address.ToString();
        var already = address == Host;
        Host = address;
        var note = chosen ? string.Create(CultureInfo.InvariantCulture, $"Using Loadout Bay {bay.Version} at {address}.")
            : already ? string.Create(CultureInfo.InvariantCulture, $"Loadout Bay {bay.Version} is at {address}, the address already set.")
            : string.Create(CultureInfo.InvariantCulture, $"Found Loadout Bay {bay.Version} at {address}.");
        SetNote(AddressNoteKind.Found, note);
        _log.Add(note);
    }

    private void Report(string note)
    {
        SetNote(AddressNoteKind.Plain, note);
        _log.Add(note);
    }

    private void SetNote(AddressNoteKind kind, string note)
    {
        AddressNote = note;
        if (_noteKind != kind)
        {
            _noteKind = kind;
            OnPropertyChanged(nameof(NoteIsPlain));
            OnPropertyChanged(nameof(NoteIsFound));
            OnPropertyChanged(nameof(NoteIsNoneFound));
            OnPropertyChanged(nameof(NoteOffersSearch));
        }
    }
}
