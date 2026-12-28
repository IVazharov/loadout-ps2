using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;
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

/// <summary>A row of Find the PS2's picker: a found Loadout Bay, and whether its address is the one set.</summary>
/// <param name="Name">From two PS2s on, what the PS2 it runs on is called; null where that isn't known, and for one PS2 alone.</param>
public sealed record FoundBayRow(FoundBay Bay, bool IsCurrent, string? Name = null)
{
    /// <summary>The row's first text: its address, or the PS2's name.</summary>
    public string Address => Name ?? Bay.Address.ToString();

    /// <summary>The second, muted: its Loadout Bay's version, or the address of the PS2 named.</summary>
    public string Label => Name is null ? "Loadout Bay " + Bay.Version : Bay.Address.ToString();

    public string AccessibleName => Address + ", " + Label + (IsCurrent ? ", current" : "");
}

// Each setting saves as it changes; there is no Save button.
public sealed partial class SettingsViewModel : ObservableObject
{
    private const string AddressHelp = "The address Loadout Bay shows on the TV. Another PS2's address adds that one.";

    /// <summary>What the disc copies' folder keeps: the row's tooltip, and its Change…'s.</summary>
    public const string DiscCopiesTip = "Back up discs puts its copies here, with their reports and maps.";

    private const string EnterAddress = "Enter the PS2's address, or press " + BaySearch.Button + ".";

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
    private bool _connectAtStart;
    private string _backupFolder;
    private bool _finding;
    private bool _choosing;
    private CancellationTokenSource? _findRun;
    private bool _windowsDark = AppTheme.WindowsIsDark();
    private string _savesFolder;
    private string _savesNote = string.Empty;
    private bool _movingSaves;
    private string _filesFolder;

    // Where the files backups went until the change made last in this session; null where none was, or nothing is in it.
    private string? _filesBefore;

    // Why the folder last picked for them wasn't taken.
    private string? _filesFolderRefused;

    // True while Change… looks at the backups (their folder, totals, whether they can move there), off the UI thread.
    private bool _checkingSaves;

    // The PS2 Loadout connected to last, as the store knew it when Settings last read it; null before it met one.
    private ConsoleAnswer? _lastPs2;
    private bool _autoBackup;

    /// <summary>
    /// Settings, each saved as it changes: the stored settings and their store; the log; Backups on this PC and the PS2s'
    /// answers, for the "Saves" and "Automatic backups" rows; the questions; and what stops a backup of saves that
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
        _filesFolder = stored.FilesFolderOrDefault();
        ChangeFilesFolderCommand = new RelayCommand(ChangeFilesFolder);
        ChangeSavesFolderCommand = new AsyncRelayCommand(ChangeSavesFolderAsync, ex => _log.Add("Couldn't change the saves backups folder: " + ex.Message));
        _ps2Key = Ipv4Text.IsValid(stored.Ps2Host) ? stored.Ps2Key : null;
        ReadAutoBackup();

        // A host name saved by an older Loadout can't go in the editor; the editor starts empty.
        _host = Ipv4Text.IsValid(stored.Ps2Host) ? stored.Ps2Host.Trim() : string.Empty;
        _addressNote = HelpNote;
        _theme = stored.Theme;
        _checkForUpdates = stored.CheckForUpdates;
        _resumeConversions = stored.ResumeConversions;
        _connectAtStart = stored.ConnectAtStart;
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
        Path.Combine(UserFolders.Documents, "PS2 Backups");

    /// <summary>
    /// Asks for the backup folder, starting in the one set or the suggested one, and keeps the answer. Returns the folder,
    /// or null when the choice was cancelled or could not be saved.
    /// </summary>
    public string? ChooseBackupFolder()
    {
        var start = _backupFolder.Length > 0 ? _backupFolder : SuggestedBackupFolder;
        try
        {
            if (!Volumes.OnAServer(start))
            {
                Directory.CreateDirectory(start);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Documents then, where that is there.
        }

        start = DialogFolder.Of(start, UserFolders.Documents);
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose where to keep disc backups",
            InitialDirectory = start,
            FolderName = start,
            Multiselect = false,
        };
        if (!ShowDialog(dialog))
        {
            return null;
        }

        return SetBackupFolder(dialog.FolderName) ? _backupFolder : null;
    }

    /// <summary>Shows one of Windows' dialogs, true for its OK. The off-screen checks answer it themselves.</summary>
    internal Func<Microsoft.Win32.OpenFolderDialog, bool> ShowDialog { get; set; } = dialog => dialog.ShowDialog() == true;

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

    /// <summary>Settings' "Saves": where Backups on this PC keeps saves and whole cards, a full path.</summary>
    public string SavesFolder => _savesFolder;

    /// <summary>The note under it: how far a move of the backups has got; empty while none runs.</summary>
    public string SavesFolderNote
    {
        get => _savesNote;
        private set
        {
            if (SetField(ref _savesNote, value))
            {
                OnPropertyChanged(nameof(HasSavesFolderNote));
            }
        }
    }

    public bool HasSavesFolderNote => _savesNote.Length > 0;

    /// <summary>True while the saves backups move to another folder: an update waits, and closing Loadout asks.</summary>
    public bool IsMovingSaves => _movingSaves;

    /// <summary>The folder they move to; empty before the first move.</summary>
    public string MovingSavesTo { get; private set; } = string.Empty;

    /// <summary>"Saves"' Change…, off while it looks at the backups and while they move.</summary>
    public bool CanChangeSavesFolder => !_movingSaves && !_checkingSaves;

    /// <summary>
    /// "Saves"' Change…: the folder dialog ("Choose where Loadout keeps saves"), then, when backups exist, the
    /// question to move them, so Backups on this PC and Restore… keep working; Cancel keeps the old folder.
    /// </summary>
    public ICommand ChangeSavesFolderCommand { get; }

    /// <summary>Settings' "Files from the PS2": where Loadout copies what it deletes or replaces on the PS2 first, a full path.</summary>
    public string FilesFolder => _filesFolder;

    /// <summary>The note under it: why a folder wasn't taken, or after a change where the older copies stay; empty for neither.</summary>
    public string FilesFolderNote => _filesFolderRefused is { } why ? why + " The folder stays as it was." : Loadout.Files.FilesFolder.Note(_filesBefore);

    public bool HasFilesFolderNote => FilesFolderNote.Length > 0;

    /// <summary>"Files from the PS2"' Change…, off while a page that copies into the folder works.</summary>
    public bool CanChangeFilesFolder => !FilesFolderIsUsed();

    /// <summary>Why it is off, or what goes into the folder.</summary>
    public string FilesFolderTip => CanChangeFilesFolder ? Loadout.Files.FilesFolder.Tip : Loadout.Files.FilesFolder.InUse;

    /// <summary>"Files from the PS2"' Change…: the folder dialog, then the new folder at once. Nothing moves: the records know where each older copy is.</summary>
    public ICommand ChangeFilesFolderCommand { get; }

    /// <summary>Whether a page that copies into the folder works now (the main view model sets it).</summary>
    public Func<bool> FilesFolderIsUsed { get; set; } = () => false;

    /// <summary>The folder was changed; told is the one before.</summary>
    public event EventHandler<string>? FilesFolderChanged;

    /// <summary>Asks for a folder: the dialog's title and the folder it starts in; null for Cancel. The off-screen checks answer it themselves.</summary>
    internal Func<string, string, string?> PickFolder { get; set; } = (title, start) =>
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title, InitialDirectory = start, Multiselect = false };
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    };

    /// <summary>A page that copies into the folder began or ended its work.</summary>
    public void FilesFolderUseChanged()
    {
        OnPropertyChanged(nameof(CanChangeFilesFolder));
        OnPropertyChanged(nameof(FilesFolderTip));
    }

    private void ChangeFilesFolder()
    {
        if (!CanChangeFilesFolder || PickFolder(Loadout.Files.FilesFolder.DialogTitle, DialogFolder.Of(_filesFolder, UserFolders.Documents)) is not { } picked
            || !CanChangeFilesFolder || Loadout.Files.FilesFolder.Change(_filesFolder, picked) is not { } change)
        {
            return;
        }

        if (Loadout.Files.FilesFolder.WhyNot(change.Folder) is { } why)
        {
            _filesFolderRefused = why;
            OnFilesNoteChanged();
            return;
        }

        _filesFolderRefused = null;
        if (!Save(Backups, settings => settings with { FilesFolder = change.Kept }))
        {
            return;
        }

        var before = _filesFolder;
        (_filesFolder, _filesBefore) = (change.Folder, change.Before);
        OnPropertyChanged(nameof(FilesFolder));
        OnFilesNoteChanged();
        _log.Add("Files backups are kept in " + change.Folder + "." + (change.Before is { } old ? " Older copies stay in " + old + "." : string.Empty));
        FilesFolderChanged?.Invoke(this, before);
    }

    private void OnFilesNoteChanged()
    {
        OnPropertyChanged(nameof(FilesFolderNote));
        OnPropertyChanged(nameof(HasFilesFolderNote));
    }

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
    public string AutoBackupNote => Ps2Name() is { } name && _lastPs2 is not null ? CardTexts.AutoBackupForNamed(name) : CardTexts.AutoBackupFor(_lastPs2?.Host);

    /// <summary>
    /// Reads the PS2 Loadout connected to last, and its answer, again: as Settings opens, and after a Connect noted a PS2 or
    /// the question was answered.
    /// </summary>
    public void ReadAutoBackup()
    {
        try
        {
            _lastPs2 = PickedAnswer() ?? _saveStore.LastConnected();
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

        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = CardTexts.SavesFolderDialogTitle,
            InitialDirectory = DialogFolder.Of(_savesFolder, UserFolders.Documents),
            Multiselect = false,
        };
        if (!ShowDialog(dialog))
        {
            return;
        }

        var chosen = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dialog.FolderName));
        if (string.Equals(chosen, Path.TrimEndingDirectorySeparator(Path.GetFullPath(_savesFolder)), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        await MoveSavesAsync(chosen);
    }

    /// <summary>Why nothing may be written into a folder now, as its drive "is being prepared for the PS2"; null when it may.</summary>
    public Func<string, string?>? FolderHeld { get; set; }

    // Keeps the saves backups in another folder from now on, those there are moved to it.
    private async Task MoveSavesAsync(string chosen)
    {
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

            // Asked after the question, which the drive's erasing may have begun behind: a backup moved there would be gone from both folders.
            if ((FolderHeld?.Invoke(chosen) ?? FolderHeld?.Invoke(_savesFolder)) is { } held)
            {
                _confirm(CardQuestions.ToQuestion(CardTexts.MoveBackupsLater(held)));
                return;
            }

            MovingSavesTo = chosen;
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
        OnPropertyChanged(nameof(IsMovingSaves));
        SavesFolderNote = moving ? CardTexts.MovingBackups(0) : string.Empty;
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

    public bool CanFind => !_finding && CanEditAddress;

    public string FindLabel => _finding ? BaySearch.Searching : BaySearch.ButtonLabel;

    /// <summary>The button's UIA item status; its name stays <see cref="BaySearch.Button"/>.</summary>
    public string FindStatus => _finding ? "Searching" : "";

    /// <summary>The PS2's IPv4 address, or empty while none is set. The editor only ever sets a valid one.</summary>
    public string Host
    {
        get => _host;
        set
        {
            if (!Ipv4Text.IsValid(value) || value.Trim() == _host || ComesTooLate() || !SetField(ref _host, value.Trim()))
            {
                return;
            }

            // Whichever PS2 is there is the one meant: what somebody typed or found counts, not the PS2 before it.
            SetPs2Key(null);
            SetNote(AddressNoteKind.Plain, AddressHelp);
            OnPropertyChanged(nameof(CanConnectAtStart));
            OnPropertyChanged(nameof(ConnectAtStart));
            OnPropertyChanged(nameof(ConnectAtStartNote));
            if (Save(Ps2, settings => settings with { Ps2Host = _host, Ps2Key = null }))
            {
                _log.Add(string.Create(CultureInfo.InvariantCulture, $"PS2 address set to {_host}."));
            }
        }
    }

    /// <summary>
    /// Whether Loadout connects to the PS2 as it starts: only to this address, without a search of the network. Off until somebody ticks it, and
    /// while there is no address.
    /// </summary>
    public bool ConnectAtStart
    {
        get => _connectAtStart && CanConnectAtStart;
        set
        {
            if (value == ConnectAtStart || !CanConnectAtStart)
            {
                return;
            }

            _connectAtStart = value;
            OnPropertyChanged();
            Save(Ps2, settings => settings with { ConnectAtStart = value });
            _log.Add(value ? "Loadout connects to the PS2 when it starts." : "Loadout no longer connects to the PS2 when it starts.");
        }
    }

    public bool CanConnectAtStart => _host.Length > 0;

    public string ConnectAtStartNote => BaySearch.AtStartNote(CanConnectAtStart, SeveralPs2s() && _ps2Key is not null);

    /// <summary>The line under the address: its help, Find the PS2's progress, or what it found; while a job works on the PS2 there, until when it stays.</summary>
    public string AddressNote
    {
        get => _addressStays ?? _addressNote;
        private set => SetField(ref _addressNote, value);
    }

    public bool NoteIsPlain => _noteKind == AddressNoteKind.Plain || !CanEditAddress;

    public bool NoteIsFound => _noteKind == AddressNoteKind.Found && CanEditAddress;

    public bool NoteIsNoneFound => _noteKind == AddressNoteKind.NoneFound && CanEditAddress;

    /// <summary>True when the note says nothing answered, or that there is no network: both offer Search again.</summary>
    public bool NoteOffersSearch => CanEditAddress && _noteKind is AddressNoteKind.NoneFound or AddressNoteKind.NoNetwork;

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
        if (ComesTooLate())
        {
            return;
        }

        CancelFind();
        IsChoosing = false;
        var run = new CancellationTokenSource();
        _findRun = run;
        IsFinding = true;
        SetNote(AddressNoteKind.Plain, BaySearch.Asking);
        BaySearchResult result;
        IReadOnlyList<string?> names = [];
        try
        {
            result = await BaySearch.RunAsync(
                StartOptions.Current.Search,
                note =>
                {
                    if (_findRun == run)
                    {
                        SetNote(AddressNoteKind.Plain, note);
                    }
                },
                run.Token);
            if (result.Found.Count > 0)
            {
                names = await NamesOf(result.Found, run.Token);
            }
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
            _log.Add(BaySearch.Button + ": " + NetworkSearch.OffLine);
        }
        else if (result.NoNetwork)
        {
            CutNote = "";
            SetNote(AddressNoteKind.NoNetwork, BaySearch.NoNetwork);
            _log.Add(BaySearch.Button + ": " + BaySearch.NoNetwork);
        }
        else if (result.Found.Count == 0)
        {
            CutNote = result.CutNote;
            SetNote(AddressNoteKind.NoneFound, BaySearch.CantFind + ". Check that:");
            _log.Add(BaySearch.Button + ": no Loadout Bay answered." + (result.CutNote.Length > 0 ? " " + result.CutNote : ""));
        }
        else if (result.Found.Count == 1)
        {
            Use(result.Found[0], name: names.ElementAtOrDefault(0));
        }
        else
        {
            foreach (var (bay, at) in result.Found.Select((bay, at) => (bay, at)))
            {
                FoundBays.Add(new FoundBayRow(bay, BaySearch.IsAt(bay, _host), names.ElementAtOrDefault(at)));
            }

            Report(string.Create(CultureInfo.InvariantCulture, $"Found {result.Found.Count} PS2s. Choose one."));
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
        _log.Add(BaySearch.CancelledLine);
    }

    /// <summary>The picker's choice: its address is set and saved.</summary>
    public void Choose(FoundBayRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Use(row.Bay, chosen: true);
        IsChoosing = false;
    }

    /// <summary>
    /// Sets and saves a found Loadout Bay's address, and says so in the note: by the <paramref name="name"/> of the PS2 it runs on where there is one, and
    /// which one is picked where that is another.
    /// </summary>
    public void Use(FoundBay bay, bool chosen = false, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(bay);
        var (address, picked) = (bay.Address.ToString(), Ps2Name());
        var already = address == Host;
        if (!already && ComesTooLate())
        {
            SetNote(AddressNoteKind.Plain, HelpNote);
            return;
        }

        Host = address;
        if (name is not null)
        {
            var found = Ps2Texts.Found(name == Ps2Texts.NotMet ? null : name, address, picked, already);
            SetNote(AddressNoteKind.Found, found);
            _log.Add(found + " It runs Loadout Bay " + bay.Version + ".");
            return;
        }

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
