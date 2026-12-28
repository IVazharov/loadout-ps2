using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Files;
using Loadout.Images;
using Loadout.Library;
using Loadout.Metadata;
using Loadout.Persistence;
using Loadout.Vmc;

namespace Loadout.App;

/// <summary>
/// The Install page: scans disc images into a local queue, then installs the Ready ones on the
/// PS2 through Loadout Bay at the address in Settings. Games already on the PS2, by the saved
/// installed-game list, are marked; the install reads the PS2's list again and skips them. With
/// memory cards chosen, each game installed gets a virtual memory card in OPL's VMC folder; a card
/// that is already there is kept unless the user chooses, twice, to replace it, and one that holds
/// saves is then backed up whole to this PC first.
/// </summary>
public sealed class InstallViewModel : ObservableObject, IDisposable, IFindsGames
{
    private readonly InstalledGameIndex _installed = new();
    private readonly InstalledGameIndex _incomplete = new();

    // The picked drive's games, which the queue marks as installed while that drive is the target.
    private readonly InstalledGameIndex _onDrive = new();

    // What the user chose for each queued game over 4 GB on the picked FAT32 drive, by its file, and the games that
    // were still too large as ZSO.
    private readonly Dictionary<string, LargeGames> _largeWays = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _tooLargeAsZso = new(StringComparer.OrdinalIgnoreCase);
    private readonly InstalledGameIndex _noneIncomplete = new();
    private readonly List<QueuePreviewItem> _scanned = new();
    private readonly OperationLog _log;
    private readonly Func<string> _hostFor;
    private readonly Func<BayLibrary, Task> _onLibraryRead;
    private readonly IDiscTitleCatalog _titles;
    private readonly Func<Question, bool> _confirm;
    private readonly GameNamer _namer;
    private readonly ArtworkCache _artworkCache;
    private readonly ArtworkDownloader _artworkDownloader;
    private readonly Loadout.Cards.SaveBackups _saveBackups;
    private readonly BayTurn _turn;
    private QueuePreviewItem[] _selection = [];

    // One install at a time in the whole app, taken before its questions; the ones that wait keep the target they were given.
    private readonly InstallPlace _place = new();
    private readonly InstallCourse _course;

    // The last result on a drive while it is shown: what it says to do goes by whether something writes to the drive still, and whether NHDDL is on it.
    private (InstallTarget Target, DriveTarget Drive, IReadOnlyList<BayQueueResult> Results, PageStatus Shown)? _onDriveLast;

    // How the look for each game's artwork went, by its disc ID, for those that end up with none.
    private readonly Dictionary<string, ArtworkLook> _artworkLooks = new(StringComparer.OrdinalIgnoreCase);

    // The install this page's Cancel stops, until it is over, and what the page says meanwhile.
    private (InstallHold Hold, PageStatus Shown)? _cancelled;
    private Loadout.Drives.DriveTarget? _targetDrive;
    private Loadout.Drives.DriveSetup? _targetSetup;
    private readonly Func<Loadout.Discs.RedumpDat?> _redump;

    // The sizes of a drive batch's games, in order, for its whole-queue line.
    private long[] _batchBytes = [];
    private QueuePreviewItem[] _batchItems = [];
    private System.Windows.Shell.TaskbarItemProgressState _taskbarState;
    private double _taskbarProgress;
    private string? _activity;
    private bool _checkingAfter;
    private BayCheckSkip? _checkSkip;
    private bool _canSkipCheck;

    // What was added and still has to be looked at, in the order it came: one look at a time, and none ends another.
    private readonly Queue<IReadOnlyList<ScanInput>> _toScan = new();
    private CancellationTokenSource? _scan;
    private bool _scanning;

    // The look's own line on the panel; and the install last seen with the place, during or before which it began. The panel is the install's
    // then, and the line under it says what the look came to.
    private PageStatus? _scanShown;
    private InstallHold? _holdSeen;
    private bool _besideInstall;
    private string _addNote = "";

    // What waits for the look at the files that runs now.
    private Action? _afterScan;

    // Whether some of them were to be copied on the Files tab, which the look's end then says.
    private bool _insteadOfACopy;

    // What the line under the panel says was added, and of how many games it says to press Install; null while it says something else.
    private (string Words, int Games)? _added;
    private PageStatus _status;
    private BayFreeSpace? _space;
    private int _spaceReading;
    private ulong _sentSinceReading;

    public InstallViewModel(
        OperationLog log,
        Func<string> hostFor,
        Func<BayLibrary, Task> onLibraryRead,
        IDiscTitleCatalog titles,
        Func<Question, bool> confirm,
        GameNamer namer,
        ArtworkCache artworkCache,
        ArtworkDownloader artworkDownloader,
        InstallTicks ticks,
        Func<Loadout.Discs.RedumpDat?> redump,
        Loadout.Cards.SaveBackups saveBackups,
        BayTurn turn)
    {
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        Ticks = ticks ?? throw new ArgumentNullException(nameof(ticks));
        _redump = redump ?? throw new ArgumentNullException(nameof(redump));
        _saveBackups = saveBackups ?? throw new ArgumentNullException(nameof(saveBackups));
        _artworkCache = artworkCache ?? throw new ArgumentNullException(nameof(artworkCache));
        _artworkDownloader = artworkDownloader ?? throw new ArgumentNullException(nameof(artworkDownloader));
        _titles = titles ?? throw new ArgumentNullException(nameof(titles));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _namer = namer ?? throw new ArgumentNullException(nameof(namer));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _hostFor = hostFor ?? throw new ArgumentNullException(nameof(hostFor));
        _onLibraryRead = onLibraryRead ?? throw new ArgumentNullException(nameof(onLibraryRead));
        Items = new ObservableCollection<QueuePreviewItem>();
        Find = new FindGameViewModel(Items, NamesOf, GamesTexts.FindFilesTip, OnFound);
        AddFilesCommand = new AsyncRelayCommand(AddFiles, OnScanFailed);
        AddFolderCommand = new AsyncRelayCommand(AddFolder, OnScanFailed);
        CancelCommand = new RelayCommand(Cancel, () => _place.Held is not null || _scanning);
        _course = new InstallCourse(_place, () => DrivesNow?.Invoke() ?? Task.FromResult<IReadOnlyList<DriveTarget>>([]), drive => SetupOf?.Invoke(drive));
        _place.Changed += (_, _) =>
        {
            if (_place.Held is { } held && !ReferenceEquals(held, _holdSeen))
            {
                // Another install begins: from here on the panel is its own, and what was added before it is said.
                _holdSeen = held;
                _besideInstall = _scanning;
                AddNote = _scanning ? AddNote : string.Empty;
            }

            // The install cancelled here is over. One that ended before it wrote anything left no other news: the page doesn't stay on
            // "Cancelling".
            if (_cancelled is { } cancelled && _place.Held != cancelled.Hold)
            {
                _cancelled = null;
                if (ReferenceEquals(Status, cancelled.Shown))
                {
                    Status = PageStatus.Warn("Install cancelled", "No game was copied.");
                }
            }

            // The line under the panel says what to do now, not what to do once an install is done that is.
            if (_added is { } added)
            {
                SayAdded(added.Words, added.Games);
            }

            DriveMayBeFree();
            OnPropertyChanged(nameof(IsInstalling));
            OnPropertyChanged(nameof(InstallingTo));
            OnPropertyChanged(nameof(CanInstall));
            OnPropertyChanged(nameof(CanChangeTitle));
            SetWorking();
        };
        SkipCheckCommand = new RelayCommand(SkipCheck);
        RemoveCommand = new RelayCommand(RemoveSelected);
        ChangeTitleCommand = new RelayCommand(ChangeTitle);
        ShowInFolderCommand = new RelayCommand(() => _ = ShellFolder.ShowFilesAsync([.. _selection.Select(item => item.SourceFile)]));
        InstallCommand = new AsyncRelayCommand(InstallAsync, OnInstallFailed);
        _status = QueueStatus();
    }

    /// <summary>The whole queue, which Install takes, whatever <see cref="Find"/> hides.</summary>
    public ObservableCollection<QueuePreviewItem> Items { get; }

    /// <summary>
    /// Find a game, over the queue, by its files' names too. What it hides leaves the selection, so Remove never reaches it; Install installs it
    /// all the same, and says so (<see cref="InstallLabel"/>).
    /// </summary>
    public FindGameViewModel Find { get; }

    private static FindableGame NamesOf(object row) =>
        row is QueuePreviewItem game ? new(game.SourceFile, game.DetectedTitle, game.DiscId, game.FileName) : new(string.Empty, null, null);

    // With the window's list the hidden rows have left the selection already, and it has told the page.
    private void OnFound()
    {
        var shown = Find.Among(_selection);
        if (shown.Length != _selection.Length)
        {
            SetSelection(shown);
        }

        OnPropertyChanged(nameof(InstallLabel));
        OnPropertyChanged(nameof(Summary));
    }

    public AsyncRelayCommand AddFilesCommand { get; }

    /// <summary>Add folder…: a folder's games, with those in the folders inside it.</summary>
    public AsyncRelayCommand AddFolderCommand { get; }

    public RelayCommand CancelCommand { get; }

    /// <summary>Skips the rest of the running check: the game stays installed on the PS2, not checked.</summary>
    public ICommand SkipCheckCommand { get; }

    /// <summary>
    /// True while Loadout Bay checks a game it says how far it has got with (0.11.0 and later), so the check can be
    /// skipped. Cancel then cancels that game's install, and Loadout Bay removes it.
    /// </summary>
    public bool CanSkipCheck
    {
        get => _canSkipCheck;
        private set => SetField(ref _canSkipCheck, value);
    }

    public ICommand RemoveCommand { get; }

    public AsyncRelayCommand InstallCommand { get; }

    /// <summary>True while games are being installed, on the PS2 or a drive, a question before it included.</summary>
    public bool IsInstalling => _place.Held is not null;

    /// <summary>
    /// True when nothing is being installed, the target can take games (the PS2, or a drive the PS2 reads that the user
    /// has set up) and is the one picked, not one Loadout is about to leave, and the queue holds a game that is ready to install.
    /// </summary>
    public bool CanInstall => _place.Held is null && LeavesPs2?.Invoke() != true && TargetReady && (_targetDrive is null || DriveHeld?.Invoke(_targetDrive) is null) && Items.Any(item => item.Status == QueueItemStatus.Ready);

    /// <summary>Tells the button to ask again: the drive began or ended being prepared or ejected, or Loadout goes to another PS2, or is there.</summary>
    public void TargetHeldChanged() => OnPropertyChanged(nameof(CanInstall));

    private bool TargetReady => _targetDrive is null || (_targetDrive.IsReadableByPs2 && _targetSetup is not null);

    /// <summary>The drive the target picker names, or null for the PS2.</summary>
    public Loadout.Drives.DriveTarget? TargetDrive
    {
        get => _targetDrive;
        set
        {
            var other = _targetDrive?.Key != value?.Key;
            var leavesPs2 = _targetDrive is null;
            if (SetField(ref _targetDrive, value))
            {
                if (other)
                {
                    _onDrive.Clear();
                    _largeWays.Clear();
                    _tooLargeAsZso.Clear();
                }

                OnPropertyChanged(nameof(TargetName));
                TargetChanged();

                // What an install on the PS2 came to, with its link to more room there, isn't about the drive picked since; Logs has it.
                if (leavesPs2 && !IsWorking && Status.Kind is not (StatusKind.Idle or StatusKind.Busy))
                {
                    Status = QueueStatus();
                }
            }
        }
    }

    /// <summary>Takes the games on the picked drive, so the queue marks those as installed while it is the target.</summary>
    public void ReplaceDriveGames(IEnumerable<string> discIds)
    {
        ArgumentNullException.ThrowIfNull(discIds);
        _onDrive.Clear();
        foreach (var discId in discIds)
        {
            _onDrive.TryAdd(discId, null);
        }

        Publish();
    }

    // The games the queue compares with: the picked drive's, or the PS2's.
    private InstalledGameIndex OnTarget => _targetDrive is null ? _installed : _onDrive;

    /// <summary>How the PS2 reads the picked drive (its device and loader), or null.</summary>
    public Loadout.Drives.DriveSetup? TargetSetup
    {
        get => _targetSetup;
        set
        {
            if (SetField(ref _targetSetup, value))
            {
                TargetChanged();
            }
        }
    }

    private void TargetChanged()
    {
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(TargetNote));
        OnPropertyChanged(nameof(HasTargetNote));
        OnPropertyChanged(nameof(InstallLabel));
        OnPropertyChanged(nameof(CardsLabel));
        OnPropertyChanged(nameof(CardsTip));
        OnPropertyChanged(nameof(CheckTip));
        OnPropertyChanged(nameof(Summary));
        Publish();
    }

    /// <summary>The memory card tick, naming the loader that will use the cards.</summary>
    public string CardsLabel => "Give each game a memory card in " + (_targetDrive is null ? "OPL" : _targetSetup?.Loader switch
    {
        Loadout.Drives.DriveLoader.Nhddl => "NHDDL",
        Loadout.Drives.DriveLoader.Both => "OPL and NHDDL",
        _ => "OPL",
    });

    public string CardsTip => _targetDrive is null
        ? "Each game installed gets a memory card of its own in OPL's VMC folder, named as OPL names it, and set in slot 1 of its OPL settings. 8 MB is the size of Sony's cards and holds any game's saves; larger cards only help games that share one, and some games accept only 8 MB. A card that is already on the PS2 is kept with its saves unless you choose to replace it."
        : "Each game installed gets a memory card of its own in the drive's VMC folder, named as OPL names it, and set in slot 1 of its OPL settings (CFG folder) or its NHDDL settings (nhddl folder); with both loaders, both use the one card, so saves carry over. 8 MB is the size of Sony's cards and holds any game's saves. A card already on the drive is kept with its saves, and settings that already name a card keep it. A memory card device keeps a card for each game itself, so it gets none.";

    /// <summary>The check's tick's tooltip, naming the drive picked.</summary>
    public string CheckTip => InstallTexts.CheckTip(_targetDrive?.Letter);

    /// <summary>The install button: "Install on PS2", or "Install to X:" while a drive is picked; with how many games it installs while some are hidden.</summary>
    public string InstallLabel
    {
        get
        {
            var ready = Items.Where(item => item.Status == QueueItemStatus.Ready).ToList();
            return InstallTexts.Install(_targetDrive?.Letter, ready.Count, ready.Exists(item => !Find.Shows(item)));
        }
    }

    /// <summary>Asks a choose-one question (games over 4 GB for a FAT32 drive); null when Loadout can't ask.</summary>
    public Func<Question, int?>? Choose { get; set; }

    /// <summary>
    /// Prepare for PS2 for the target drive, chosen in that question: it ends once the drive is prepared or not. The install that asked still
    /// has the place, so Prepare must not count it among what writes to the drive.
    /// </summary>
    public Func<Loadout.Drives.DriveTarget, Task>? PrepareDrive { get; set; }

    public bool HasTargetNote => TargetNote is not null;

    /// <summary>
    /// The taskbar button while installs run: green with the whole queue's progress, yellow when some games were not
    /// installed, red when the install failed; nothing otherwise.
    /// </summary>
    public System.Windows.Shell.TaskbarItemProgressState TaskbarState
    {
        get => _taskbarState;
        private set => SetField(ref _taskbarState, value);
    }

    /// <summary>How much of the queue is done, 0 to 1, writing and checking each game.</summary>
    public double TaskbarProgress
    {
        get => _taskbarProgress;
        private set => SetField(ref _taskbarProgress, value);
    }

    /// <summary>The side rail's line while installs run, such as "Installing 2 of 3 · 42%"; null otherwise.</summary>
    public string? Activity
    {
        get => _activity;
        private set
        {
            if (SetField(ref _activity, value))
            {
                OnPropertyChanged(nameof(HasActivity));
            }
        }
    }

    public bool HasActivity => _activity is not null;

    /// <summary>Raised when a batch of installs ends, with the page's last status, for a notification; not when cancelled.</summary>
    public event EventHandler<PageStatus>? Ended;

    /// <summary>The line under the target picker when the picked drive can't take games as it is, or null.</summary>
    public string? TargetNote => _targetDrive is { } drive && !TargetReady
        ? drive.Name + " (" + drive.Letter + ") can't take games as it is. " + (drive.ProblemToPrepare ?? "Pick it again to say how the PS2 reads it.")
        : null;

    /// <summary>Raised after a batch of installs to a drive, so the drive's list and free space are read again.</summary>
    public event EventHandler? DriveInstalled;

    /// <summary>An install that gives memory cards installed a game on the PS2: PS2 Setup's Memory cards tab reads OPL's cards again.</summary>
    public event EventHandler? Ps2CardsChanged;

    /// <summary>True while a scan or an install runs, when Cancel shows beside Install.</summary>
    public bool IsWorking => _place.Held is not null || _scanning;

    /// <summary>True while disc images are read for the queue.</summary>
    public bool IsScanning => _scanning;

    /// <summary>
    /// What became of the files added while an install runs, whose own progress has the status panel: a line under it, until the next install
    /// begins or something else is added or removed. Empty for none.
    /// </summary>
    public string AddNote
    {
        get => _addNote;
        private set
        {
            _added = null;
            if (SetField(ref _addNote, value))
            {
                OnPropertyChanged(nameof(HasAddNote));
            }
        }
    }

    public bool HasAddNote => _addNote.Length > 0;

    /// <summary>True while nothing is queued, when the page shows its empty state instead of the table.</summary>
    public bool IsEmpty => Items.Count == 0;

    /// <summary>The card in the place of an empty queue: that games can be dropped there, or that Windows brings an administrator's Loadout no drops.</summary>
    public string EmptyHeadline { get; } = InstallTexts.EmptyCard(Environment.IsPrivilegedProcess).Headline;

    public string EmptyDetail { get; } = InstallTexts.EmptyCard(Environment.IsPrivilegedProcess).Detail;

    /// <summary>The page header's summary, such as "5 IN QUEUE · 3 READY · 3.8 GB OF 17.9 GB FREE".</summary>
    public string Summary => _targetDrive is { } drive
        ? InstallQueueSummary.Describe(Items, drive.IsReadableByPs2 ? new BayFreeSpace((ulong)drive.TotalBytes / 512, (ulong)Math.Max(drive.FreeBytes, 0) / 512) : null, 0, Find.Found)
        : InstallQueueSummary.Describe(Items, _space, _sentSinceReading, Find.Found);

    public bool HasSelection => _selection.Length > 0;

    /// <summary>
    /// Whether the one game selected can get another title (Change title…, F2): one that is ready, and not while games install, as those go by
    /// what the queue was when Install was pressed.
    /// </summary>
    public bool CanChangeTitle => !IsInstalling && _selection is [{ Status: QueueItemStatus.Ready }];

    public ICommand ChangeTitleCommand { get; }

    /// <summary>A game got another title: its row, which may be at another place now, is selected and brought into view, with the keyboard on it.</summary>
    public event EventHandler<QueuePreviewItem>? TitleChanged;

    /// <summary>Opens Explorer with the selected games' files picked, one window for each folder they are in.</summary>
    public ICommand ShowInFolderCommand { get; }

    /// <summary>The page's ticks: artwork, memory cards and the check, which its installs use.</summary>
    public InstallTicks Ticks { get; }

    public PageStatus Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    /// <summary>Drops the Done line's Eject when another target is picked or the drive is gone.</summary>
    public void KeepEjectFor(Loadout.Drives.DriveTarget? picked) => Status = Status.KeepEjectFor(picked);

    /// <summary>Cancels a scan that is still running and releases the commands.</summary>
    public void Dispose()
    {
        _toScan.Clear();
        _scan?.Cancel();
        _place.Held?.Cancel();
        AddFilesCommand.Dispose();
        AddFolderCommand.Dispose();
        InstallCommand.Dispose();
    }

    public void SetSelection(IReadOnlyList<QueuePreviewItem> selected)
    {
        _selection = selected.Count == 0 ? [] : Find.Among(selected);
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanChangeTitle));
    }

    /// <summary>Takes the PS2's list, and its free space when it comes from a Connect rather than the saved list.</summary>
    public void ReplaceInstalled(IReadOnlyList<InstalledGameRow> games, BayFreeSpace? space)
    {
        _space = space;
        _spaceReading++;
        _sentSinceReading = 0;
        _installed.Clear();
        _incomplete.Clear();
        // An incomplete install is not a game on the PS2: installing its image replaces it.
        foreach (var game in games)
        {
            (game.Incomplete ? _incomplete : _installed).TryAdd(game.DiscId, game.PartitionName);
        }

        Publish();
        if (!IsWorking && Status.Kind == StatusKind.Idle)
        {
            Status = QueueStatus();
        }
    }

    // The queue's own line, while the status is it, and the detail it was asked with: it follows the queue and the target picked, whose games may be read later.
    private (PageStatus Said, string? Detail)? _queueSaid;

    /// <summary>What the queue holds, for when nothing runs. The detail says what just happened, if anything.</summary>
    private PageStatus QueueStatus(string? detail = null)
    {
        var said = QueueLine(detail);
        _queueSaid = (said, detail);
        return said;
    }

    private PageStatus QueueLine(string? detail)
    {
        var ready = Items.Count(item => item.Status == QueueItemStatus.Ready);
        if (Items.Count == 0)
        {
            // What to do about it is the card's, under the panel.
            return PageStatus.Idle("Nothing to install yet", detail ?? string.Empty);
        }

        if (Items.All(item => item.Status == QueueItemStatus.Installed))
        {
            return PageStatus.Idle(Items.Count == 1 ? "The game in the queue is installed" : "Every game in the queue is installed", detail ?? "Add disc images: ISO, BIN, CUE or CHD.");
        }

        if (ready == 0)
        {
            return PageStatus.Warn(
                Items.Count == 1 ? "The game in the queue isn't ready to install" : string.Create(CultureInfo.InvariantCulture, $"None of the {Items.Count} games is ready to install"),
                detail ?? "The Status and Detail columns say why.");
        }

        var host = _hostFor().Trim();
        var them = ready == 1 ? "it" : "them";

        // Of a drive that can't take games as it is, the line under the picker says why: Install is off.
        return PageStatus.Idle(
            string.Create(CultureInfo.InvariantCulture, $"{ready} of {Items.Count} ready to install"),
            detail ?? (_targetDrive is { } drive ? TargetReady ? "Install copies " + them + " to " + drive.Letter + "." : string.Empty
                : host.Length == 0 ? BaySearch.NoAddress(StartOptions.Current.Search)
                : "Install sends " + them + " to " + (Ps2Name?.Invoke() ?? "Loadout Bay at " + host) + "."));
    }

    private void SetWorking()
    {
        OnPropertyChanged(nameof(IsWorking));
        CancelCommand.RaiseCanExecuteChanged();
    }

    private Task AddFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select disc images",
            Filter = "Disc images (*.iso;*.bin;*.cue;*.chd)|*.iso;*.bin;*.cue;*.chd|All files|*.*",
            Multiselect = true,
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() == true)
        {
            Begin(dialog.FileNames.Select(path => new ScanInput(path, ScanDepth.File)).ToArray());
        }

        return Task.CompletedTask;
    }

    private Task AddFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = InstallTexts.ChooseFolder,
            Multiselect = false,
        };
        if (dialog.ShowDialog() == true)
        {
            Begin([new ScanInput(dialog.FolderName, ScanDepth.DirectoryRecursive)]);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Whether the page takes what is dragged over it: files and folders, a whole drive too, and shortcuts, whose rows say why they can't be
    /// installed. Not files that are on none of this PC's drives, as in a zip.
    /// </summary>
    public static bool TakesDrop(PcDrag dragged) => (dragged & ~PcDrag.Elsewhere) != PcDrag.Other;

    /// <summary>
    /// Adds files, and folders with the folders in them: dropped on the page, or games a person dropped on PS2 Setup's Files tab.
    /// <paramref name="then"/> runs once they are looked at; <paramref name="insteadOfACopy"/> for that tab's, which weren't copied there.
    /// </summary>
    public void Add(IReadOnlyList<string> paths, Action? then = null, bool insteadOfACopy = false)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count > 0)
        {
            _afterScan += then;
            _insteadOfACopy |= insteadOfACopy;
            Begin([.. paths.Select(path => new ScanInput(path, ScanDepth.Dropped))]);
        }
    }

    /// <summary>Files that are in no folder on this PC were dropped on the page, which can't take those.</summary>
    public void NothingDropped()
    {
        if (IsWorking)
        {
            AddNote = InstallTexts.NothingAdded + ". " + InstallTexts.NotInAFolder;
        }
        else
        {
            Status = PageStatus.Warn(InstallTexts.NothingAdded, InstallTexts.NotInAFolder);
        }
    }

    // Nobody waits for it, a button least of all: the next Add files… opens its dialog while this one is still looked at.
    private async void Begin(IReadOnlyList<ScanInput> inputs)
    {
        try
        {
            await ScanAsync(inputs);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            OnScanFailed(ex);
        }
    }

    // One look at a time: what is added meanwhile waits for it and is looked at next, by the same run. The end is that of all of them.
    private async Task ScanAsync(IReadOnlyList<ScanInput> inputs)
    {
        _toScan.Enqueue(inputs);
        if (_scanning)
        {
            return;
        }

        (_scanning, _besideInstall, AddNote) = (true, _place.Held is not null, string.Empty);
        SetWorking();
        try
        {
            while (_toScan.Count > 0)
            {
                await ScanWaitingAsync();
            }
        }
        finally
        {
            (_scanning, _scanShown) = (false, null);
            SetWorking();
            var then = _afterScan;
            _afterScan = null;
            then?.Invoke();
        }
    }

    // All that waits, and what comes until that is done, then what it came to. A Cancel drops what waits; what is added after it is a new run's.
    private async Task ScanWaitingAsync()
    {
        var added = new QueueAddition();
        string? failed = null;
        bool cancelled;
        using (var stop = new CancellationTokenSource())
        {
            _scan = stop;
            try
            {
                while (!stop.IsCancellationRequested && _toScan.TryDequeue(out var inputs))
                {
                    try
                    {
                        added = await ScanQueueAsync(inputs, added, stop.Token);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        // Nothing known gets here. Whatever it is, what was added after these files is looked at all the same.
                        failed = UserFacingText.Describe(ex.Message);
                        _log.Add("Scan failed. " + failed);
                    }
                }
            }
            finally
            {
                _scan = null;
                cancelled = stop.IsCancellationRequested;
            }
        }

        var words = added.Say(_targetDrive?.Letter ?? "the PS2");
        words += _insteadOfACopy && added.Games > 0 ? " " + InstallTexts.InsteadOfACopy(added.Games) : string.Empty;
        _insteadOfACopy = false;
        var end = failed is not null ? PageStatus.Error("Scan failed", (failed + " " + words).TrimEnd())
            : cancelled ? PageStatus.Warn("Scan cancelled", words.Length > 0 ? words : "Nothing was added to the queue.")
            : added.IsNothing ? PageStatus.Warn(InstallTexts.NothingAdded, words)
            : QueueStatus(words);
        var said = end.Kind != StatusKind.Error && !cancelled && !added.IsNothing;
        ShowScan(end, said ? words : end.LogLine);
        if (_besideInstall && said && added.Games > 0)
        {
            SayAdded(words, added.Games);
        }

        _log.Add(end.LogLine);
    }

    private void SayAdded(string words, int games)
    {
        AddNote = words + " " + InstallTexts.PressInstall(games, IsInstalling);
        _added = (words, games);
    }

    // The panel is the look's, unless an install runs or began meanwhile: then the line under it says the same, and the panel only as long as it
    // still shows the look's last line.
    private void ShowScan(PageStatus said, string note)
    {
        if (!_besideInstall || (_scanShown is not null && ReferenceEquals(Status, _scanShown)))
        {
            Status = said;
            _scanShown = Status;
        }

        if (_besideInstall)
        {
            AddNote = note;
        }
    }

    private void ShowScanning(string headline, string detail, double percent = double.NaN) =>
        ShowScan(PageStatus.Busy(headline, detail, percent), headline + ": " + detail);

    private async Task<QueueAddition> ScanQueueAsync(IReadOnlyList<ScanInput> inputs, QueueAddition added, CancellationToken token)
    {
        ShowScanning("Scanning", inputs.Count == 1 ? inputs[0].Path : inputs.Count.ToString(CultureInfo.InvariantCulture) + " files");
        var options = new DiscScanOptions
        {
            // Not a file that couldn't be installed: it may have been half a download then.
            Queued = new HashSet<string>(_scanned.Where(item => item.Preliminary == QueueItemStatus.Ready).Select(item => item.SourceFile), StringComparer.OrdinalIgnoreCase),
        };
        var runs = true;
        var progress = new Progress<ScanProgress>(step =>
        {
            if (runs && step.Total > 1 && !token.IsCancellationRequested)
            {
                ShowScanning(
                    "Scanning",
                    string.Create(CultureInfo.InvariantCulture, $"{step.Completed + 1} of {step.Total}: {Path.GetFileName(step.CurrentPath)}"),
                    step.Completed * 100.0 / step.Total);
            }
        });

        // On a worker thread: walking folders and reading images would hold the window.
        // It gets no list of installed games, which a connect can change meanwhile; WithoutDuplicates and Publish
        // below compare against it here on the UI thread.
        DiscScanResult result;
        try
        {
            result = await Task.Run(() => DiscScanner.ScanAsync(inputs, null, options, progress, token), CancellationToken.None);
        }
        finally
        {
            runs = false;
        }

        // The disc gives only its volume label, so each title comes from the OPL CFG database
        // when it knows the disc ID. That title is what an install writes to the PS2.
        var items = result.Items;
        if (!token.IsCancellationRequested && items.Any(item => item.DiscId is not null))
        {
            ShowScanning("Looking up titles", "In OPL's list of game titles, by disc ID.");
            _titles.AskAgain();
            try
            {
                // Also on a worker thread: titles already cached never wait, so the whole list would hold the window.
                var scanned = items;
                items = await Task.Run(() => QueueTitleLookup.ApplyAsync(scanned, _titles, token), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                // Cancelled while looking up: the titles read from the discs stay.
            }
        }

        // The rows of these files that said why they couldn't be installed.
        var again = items.Select(item => item.SourceFile).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _scanned.RemoveAll(row => row.Preliminary != QueueItemStatus.Ready && again.Contains(row.SourceFile));

        // A disc already in the queue or on the target would only show as a duplicate that never installs.
        var (kept, leftOut) = DiscScanner.WithoutDuplicates(_scanned, items, OnTarget);
        var (named, unnamed) = Named(kept);
        _scanned.AddRange(named);
        Publish();
        foreach (var path in result.AlreadyQueued)
        {
            _log.Add("Left out " + path + ": it is already in the queue.");
        }

        foreach (var item in leftOut)
        {
            _log.Add("Left out " + item.SourceFile + ": " + item.DetectedTitle
                + (item.DuplicateStatus != DuplicateMatch.InLibrary ? " is already in the queue."
                    : _targetDrive is { } drive ? " is already on " + drive.Name + " (" + drive.Letter + ")."
                    : " is already on the PS2."));
        }

        foreach (var item in unnamed)
        {
            _log.Add("Left out " + item.SourceFile + ": " + item.DiscId + " was given no name.");
        }

        foreach (var folder in result.EmptyFolders)
        {
            _log.Add("Found no ISO, BIN, CUE or CHD file in " + folder + ".");
        }

        foreach (var item in Items.Where(item => again.Contains(item.SourceFile)))
        {
            // The exact reason, which the table says in plain words (Refusal).
            if (!string.IsNullOrWhiteSpace(item.Detail))
            {
                _log.Add(item.SourceFile + ": " + item.Detail);
            }
        }

        var games = named.Count(item => item.Preliminary == QueueItemStatus.Ready);
        var there = leftOut.Count(item => item.DuplicateStatus == DuplicateMatch.InLibrary);
        return added with
        {
            Games = added.Games + games,
            Refused = added.Refused + named.Count - games,
            OnTarget = added.OnTarget + there,
            InQueue = added.InQueue + result.AlreadyQueued.Count + leftOut.Count - there,
            Unnamed = added.Unnamed + unnamed.Count,
            EmptyFolders = [.. added.EmptyFolders, .. result.EmptyFolders],
        };
    }

    // Asked once for every game over FAT32's 4 GB: split them for OPL (first), compress them as ZSO for OPL 1.2, prepare
    // the drive as exFAT, or leave them out. Returns the answer, and the options with it, which the games' rows then show.
    private (InstallAnswer Answer, InstallOptions Options) AskLarge(InstallTarget target, List<QueuePreviewItem> large, InstallOptions options)
    {
        if (Choose is not { } choose || target is not { Drive: { } drive, Setup: { } setup })
        {
            return (InstallAnswer.Unasked, options);
        }

        var opl = setup.Loader != Loadout.Drives.DriveLoader.Nhddl;
        var them = large.Count == 1 ? "it" : "them";
        var split = "Split " + them + " for OPL in 1 GB parts (USBExtreme)";
        var compress = "Compress " + them + " as ZSO for OPL 1.2";
        var prepare = "Prepare the drive as exFAT…";
        var leave = "Leave " + them + " out";
        string[] choices = opl ? [split, compress, prepare, leave] : [prepare, leave];
        var titles = string.Join(", ", large.Take(5).Select(item => item.DetectedTitle)) + (large.Count > 5 ? ", …" : string.Empty);
        var pick = choose(new Question(
            (large.Count == 1 ? "A game is" : large.Count.ToString(CultureInfo.InvariantCulture) + " games are") + " over 4 GB",
            titles + (large.Count == 1 ? " is" : " are") + " larger than the 4 GB that " + drive.Name + " (" + drive.Letter + "), a FAT32 drive, holds in one file. "
                + (opl
                    ? "Every OPL plays a game split into 1 GB parts (USBExtreme); OPL 1.2 also plays one compressed as ZSO, when that brings it under 4 GB. NHDDL lists neither. "
                    : "NHDDL doesn't read split or compressed games. ")
                + "An exFAT drive holds them as they are, but preparing it erases the drive."
                + (_place.Waiting.Any(waiting => waiting.Is(drive)) ? " The installs that wait for this drive aren't started then." : string.Empty)
                + " The other games install either way.",
            "_Install",
            "Cancel",
            Items: choices,
            ChooseItem: true));
        if (pick is not { } chosen)
        {
            return (InstallAnswer.No, options);
        }

        if (choices[chosen] == prepare)
        {
            return (InstallAnswer.Prepare, options);
        }

        var answered = options with
        {
            Large = choices[chosen] == split ? LargeGames.Split : choices[chosen] == compress ? LargeGames.Zso : LargeGames.LeaveOut,
        };

        // The rows of those games say what was chosen.
        foreach (var item in large)
        {
            _largeWays[item.SourceFile] = answered.Large;
            _tooLargeAsZso.Remove(item.SourceFile);
        }

        Publish();
        return (InstallAnswer.Yes, answered);
    }

    // A game over 4 GB for a FAT32 drive: its row says that Install asks what to do with it, then what was chosen.
    private QueuePreviewItem LargeDetail(QueuePreviewItem row)
    {
        // While and after it is written, the row keeps saying how.
        var chosen = _largeWays.TryGetValue(row.SourceFile, out var way) ? way : (LargeGames?)null;
        if (_targetDrive is not { } drive
            || !string.IsNullOrEmpty(row.Detail)
            || !Loadout.Drives.DriveGameNames.TooLargeFor(drive.FileSystem, row.InstallBytes)
            || !(row.Status == QueueItemStatus.Ready || (chosen is LargeGames.Split or LargeGames.Zso && row.Status is QueueItemStatus.Installing or QueueItemStatus.Installed)))
        {
            return row;
        }

        var nhddl = _targetSetup?.Loader == Loadout.Drives.DriveLoader.Nhddl;
        return row with
        {
            Detail = chosen switch
            {
                LargeGames.Zso when _tooLargeAsZso.Contains(row.SourceFile) => "Still over 4 GB as ZSO: split it, or use exFAT",
                LargeGames.Split when !nhddl => "Over 4 GB: split for OPL (USBExtreme)",
                LargeGames.Zso when !nhddl => "Over 4 GB: compressed as ZSO for OPL 1.2",
                LargeGames.LeaveOut => "Over 4 GB for FAT32: left out, as chosen",
                _ when nhddl => "Over 4 GB for FAT32: NHDDL needs " + drive.Letter + " as exFAT",
                _ => "Over 4 GB for FAT32: Install asks how to fit it",
            },
        };
    }

    // Games with only their disc ID for a title are named by the user, one question each; one given no name stays out.
    private (List<QueuePreviewItem> Named, List<QueuePreviewItem> Unnamed) Named(IReadOnlyList<QueuePreviewItem> items)
    {
        var named = new List<QueuePreviewItem>(items.Count);
        var unnamed = new List<QueuePreviewItem>();
        foreach (var item in items)
        {
            if (item is not { NeedsName: true, Status: QueueItemStatus.Ready })
            {
                named.Add(item);
            }
            else if (_namer.ForInstall(item, "_Add", "Leave it out") is { } given)
            {
                _log.Add($"{item.DiscId} is named {given.DetectedTitle}, as given.");
                named.Add(given);
            }
            else
            {
                unnamed.Add(item);
            }
        }

        return (named, unnamed);
    }

    private void Publish()
    {
        var rows = GameListSort.ByTitle(
            (_targetDrive is { } drive
                ? DiscScanner.ApplyDuplicates(_scanned, OnTarget, _noneIncomplete, "on " + drive.Letter)
                : DiscScanner.ApplyDuplicates(_scanned, OnTarget, _incomplete)).Select(LargeDetail),
            row => row.DetectedTitle);
        Find.Read(rows);
        if (rows.Select(row => row.SourceFile).SequenceEqual(Items.Select(item => item.SourceFile)))
        {
            // The same games, so only the rows that changed: a batch moves on while the user may have scrolled the list.
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i] != Items[i])
                {
                    Items[i] = rows[i];
                }
            }
        }
        else
        {
            Items.Clear();
            foreach (var row in rows)
            {
                Items.Add(row);
            }
        }

        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(InstallLabel));
        OnPropertyChanged(nameof(Summary));
        if (!IsWorking && _queueSaid is { } queue && Status.Equals(queue.Said))
        {
            Status = QueueStatus(queue.Detail);
        }
    }

    private async Task InstallAsync()
    {
        var target = Target;
        if (LeavesPs2?.Invoke() == true || (target.Drive is not null && !TargetReady))
        {
            return;
        }

        if (target.Drive is null && target.Host.Length == 0)
        {
            Status = PageStatus.NoAddress;
            return;
        }

        var ready = Items.Where(item => item.Status == QueueItemStatus.Ready).ToList();
        if (ready.Count == 0)
        {
            return;
        }

        var options = Ticks.Options;
        var (end, why) = await _course.RunAsync(
            target,
            wait: false,
            waits: null,
            now =>
            {
                var large = LargeFor(now, ready);
                if (large.Count == 0)
                {
                    return InstallAnswer.Unasked;
                }

                (var answer, options) = AskLarge(now, large, options);

                // Games left out don't join the batch.
                if (answer == InstallAnswer.Yes && options.Large == LargeGames.LeaveOut)
                {
                    ready = [.. ready.Except(large)];
                    if (ready.Count == 0)
                    {
                        Status = PageStatus.Warn("Nothing was installed", (large.Count == 1 ? "The game over 4 GB was" : "The games over 4 GB were") + " left out, as chosen.");
                        return InstallAnswer.No;
                    }
                }

                return answer;
            },
            (hold, now) =>
            {
                // Its games are all in view from here on, with how far each has got.
                Find.Clear();
                return now.Drive is null
                    ? RunInstallAsync(hold, now.Host, now.Listed, ready, options, open: null, follow: null)
                    : RunDriveInstallAsync(hold, now, ready, options);
            },
            PrepareDrive,
            CancellationToken.None);
        if (end == InstallEnd.NotStarted)
        {
            Status = PageStatus.Error("Nothing was installed on " + target.Where, char.ToUpperInvariant(why![0]) + why[1..] + ".");
            _log.Add(Status.LogLine);
        }
    }

    // The games over 4 GB for a target whose file system can't hold them, when Loadout can ask about them.
    private List<QueuePreviewItem> LargeFor(InstallTarget target, IEnumerable<QueuePreviewItem> items) =>
        target.Drive is { } drive && Choose is not null ? [.. items.Where(item => DriveGameNames.TooLargeFor(drive.FileSystem, item.InstallBytes))] : [];

    /// <summary>Where an install begun now goes, which it keeps while it waits: the PS2 shown at Settings' address, or the picked drive.</summary>
    public InstallTarget Target => _targetDrive is { } drive ? InstallTarget.On(drive, _targetSetup) : InstallTarget.Ps2(_hostFor().Trim(), Ps2Shown?.Invoke(), SeveralPs2s?.Invoke() == true);

    /// <summary>The PS2 whose list of games Loadout shows now, which an install started now goes to and no other; null for none.</summary>
    public Func<ListedPs2?>? Ps2Shown { get; set; }

    /// <summary>Whether Loadout knows several PS2s, so that an install goes only to the one it is told is there (<see cref="InstallTarget.Ps2"/>).</summary>
    public Func<bool>? SeveralPs2s { get; set; }

    /// <inheritdoc cref="InstalledGamesViewModel.LeavesPs2"/>
    internal Func<bool>? LeavesPs2 { get; set; }

    /// <inheritdoc cref="AppsViewModel.Ps2Name"/>
    internal Func<string?>? Ps2Name { get; set; }

    /// <summary>Whether an install to the PS2 waits for its turn, or is still looked at (<see cref="Coming"/>): no other PS2 is picked then.</summary>
    public bool WaitsForPs2 => _place.Waiting.Any(waiting => waiting.Drive is null);

    // The news that another PS2 answered, while it may still show.
    private PageStatus? _otherPs2;

    /// <summary>The PS2 meant answered a Connect: the news that another one did has been followed, and goes.</summary>
    public void Ps2Answers()
    {
        if (_otherPs2 is not null && Status == _otherPs2 && !IsWorking)
        {
            Status = QueueStatus();
        }

        _otherPs2 = null;
    }

    /// <summary>Another PS2 is picked: the queue stays, and what it says of this one's games and room goes, with the news of its installs.</summary>
    public void ClearPs2()
    {
        ReplaceInstalled([], null);
        if (_targetDrive is null && !IsWorking)
        {
            Status = QueueStatus();
        }
    }

    /// <summary>The drives plugged in now, read off the UI thread, for an install whose turn has come.</summary>
    public Func<Task<IReadOnlyList<DriveTarget>>>? DrivesNow { get; set; }

    /// <summary>How the PS2 reads a drive, as Settings keeps it now.</summary>
    public Func<DriveTarget, DriveSetup?>? SetupOf { get; set; }

    /// <summary>Why a drive can't take an install now, as "it is being ejected"; asked for each install's own drive, at its turn and after its question.</summary>
    public Func<DriveTarget, string?>? DriveHeld
    {
        get => _course.DriveHeld;
        set => _course.DriveHeld = value;
    }

    /// <summary>Why no memory card can be backed up on this PC now, as the saves folder's drive "is being prepared for the PS2"; null when it can.</summary>
    public Func<string?>? SavesFolderHeld { get; set; }

    /// <summary>Whether anything but an install writes to a drive now.</summary>
    public Func<DriveTarget, bool>? OthersWriteTo { get; set; }

    /// <summary>What the installs are for closing Loadout, an update and Eject: the one under way and those that wait; null without any.</summary>
    public RunningJob? Running(string savesFolder) => RunningJobs.Installs(_place.Held is { Prepares: false } hold ? hold.Target : null, _place.Waiting, savesFolder);

    /// <summary>Back up discs looks at an install it was told to start: it counts among those that wait until the result is disposed.</summary>
    public IDisposable Coming(InstallTarget target) => _place.Coming(target);

    // Whether a drive just written to is written to still, or will be at once by an install that waits.
    // Another letter of the same device counts: Windows takes them away together, and so does who pulls it out.
    public bool StillWritten(DriveTarget drive) => (OnDevice?.Invoke(drive) ?? [drive]).Any(on =>
        _place.Waiting.Any(waiting => waiting.Is(on)) || OthersWriteTo?.Invoke(on) == true || (on.Root != drive.Root && _place.Held?.Target.Is(on) == true));

    /// <summary>A drive with every other letter of its device.</summary>
    public Func<DriveTarget, IEnumerable<DriveTarget>>? OnDevice { get; set; }

    /// <summary>
    /// Something that wrote to a drive ended: a result still shown that said to leave its drive in says now that it can go, and one that said to get
    /// NHDDL and Neutrino first, how to play, once they are there.
    /// </summary>
    public void DriveMayBeFree()
    {
        if (_onDriveLast is not { } last)
        {
            return;
        }

        if (Status != last.Shown)
        {
            _onDriveLast = null;
        }
        else if (_place.Held?.Target.Is(last.Drive) != true && !StillWritten(last.Drive))
        {
            SayOnDrive(last.Target.LacksNhddl ? last.Target.AsItIsNow() : last.Target, last.Drive, last.Results);
        }
    }

    // The result of an install on a drive, which stays in while anything else writes to it, or another game goes there next.
    private void SayOnDrive(InstallTarget target, DriveTarget drive, IReadOnlyList<BayQueueResult> results)
    {
        var (finished, play) = Finished(results, target, way: null);
        var still = StillWritten(drive);
        Status = finished with { Detail = target.Finished(finished.Detail, play, still), Eject = !still && _targetDrive?.Key == drive.Key ? drive : null };
        _onDriveLast = (target, drive, results, Status);
    }

    /// <summary>
    /// Installs one game for Back up discs, with that page's own <paramref name="options"/> (artwork, memory cards, the
    /// install check), as a row of this queue, on the <paramref name="target"/> it was started for, whatever the target picker shows by then. It
    /// waits for the installs before it to end first, as one runs at a time. <paramref name="open"/>, when given, gives the game's sectors instead of
    /// its file: a disc copy still being read. <paramref name="follow"/> gets its progress. Returns its result, or why it did not start.
    /// </summary>
    public async Task<(BayQueueResult? Result, string? NotStarted)> InstallNowAsync(
        InstallTarget target,
        QueuePreviewItem item,
        Func<QueuePreviewItem, Stream>? open,
        Action<BayInstallStatus?> follow,
        InstallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(follow);
        ArgumentNullException.ThrowIfNull(options);
        (BayQueueResult? Result, string? NotStarted) said = default;
        try
        {
            var (end, why) = await _course.RunAsync(
                target,
                wait: true,

                // Null: waiting for the install under way.
                () => follow(null),
                now =>
                {
                    PutInQueue(item);
                    if (LargeFor(now, [item]) is not { Count: > 0 } large)
                    {
                        return InstallAnswer.Unasked;
                    }

                    (var answer, options) = AskLarge(now, large, options);
                    if (answer == InstallAnswer.Yes && options.Large == LargeGames.LeaveOut)
                    {
                        said = (null, "it is over the 4 GB that " + now.Where + " holds in one file, and was left out, as chosen");
                        return InstallAnswer.No;
                    }

                    if (answer != InstallAnswer.Yes)
                    {
                        said = (null, "it is over the 4 GB that " + now.Where + " holds in one file, and was not split or compressed");
                    }

                    return answer;
                },
                async (hold, now) => said = await InstallOneAsync(hold, now, item, open, follow, options),
                PrepareDrive,
                cancellationToken);
            return end == InstallEnd.NotStarted ? (null, why) : said;
        }
        catch (OperationCanceledException)
        {
            return (new BayQueueResult(item, BayInstallOutcome.Cancelled, item.DetectedTitle + " was cancelled before it started."), null);
        }
    }

    // The disc's row replaces any other of it: the queue keeps one row per disc.
    private void PutInQueue(QueuePreviewItem item)
    {
        _scanned.RemoveAll(row => !row.Installing && string.Equals(row.DiscId, item.DiscId, StringComparison.OrdinalIgnoreCase));
        _scanned.Add(item);
        Publish();
    }

    private async Task<(BayQueueResult? Result, string? NotStarted)> InstallOneAsync(
        InstallHold hold, InstallTarget target, QueuePreviewItem item, Func<QueuePreviewItem, Stream>? open, Action<BayInstallStatus?> follow, InstallOptions options)
    {
        var host = target.Host.Length > 0 ? target.Host : _hostFor().Trim();
        if (target.Drive is null && host.Length == 0)
        {
            return (null, BaySearch.NoAddressHeadline + ". " + BaySearch.NoAddress(StartOptions.Current.Search).TrimEnd('.'));
        }

        try
        {
            var results = target.Drive is null
                ? (await RunInstallAsync(hold, host, target.Listed, [item], options, open, follow)).Results
                : await RunDriveInstallAsync(hold, target, [item], options, open, follow);
            return (results.Count > 0 ? results[0] : null, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Whatever it was, the page doesn't stay on its busy line.
            OnInstallFailed(ex);
            return ex switch
            {
                OperationCanceledException => (new BayQueueResult(item, BayInstallOutcome.Cancelled, item.DetectedTitle + " was cancelled before it started."), null),
                OtherPs2Exception other => (null, other.InstallReason),
                LoadoutBayException bay => (null, PageStatus.BayReason(bay).TrimEnd('.')),
                _ => (null, UserFacingText.Describe(ex.Message).TrimEnd('.')),
            };
        }
    }

    /// <summary>The drive an install under way writes to ("USBSTICK (X:)"), or null for none or the PS2.</summary>
    public string? InstallingTo => _place.Held?.Target is { Drive: not null } target ? target.Where : null;

    /// <summary>Where installs go now: the picked drive's name and letter, or "the PS2".</summary>
    public string TargetName => _targetDrive is { } drive ? InstallTarget.NameOf(drive) : "the PS2";

    /// <summary>Takes a game's row out of the queue, unless it is installing: one Back up discs put there that no longer applies.</summary>
    public void Forget(QueuePreviewItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_scanned.RemoveAll(row => !row.Installing && !row.InstalledFromQueue && row.SourceFile == item.SourceFile) > 0)
        {
            Publish();
        }
    }

    /// <summary>Whether a row being installed reads one of these files: a backup's image waits for it before it goes.</summary>
    public bool IsReading(IReadOnlyCollection<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return _scanned.Any(row => row.Installing && Reads(row, paths));
    }

    /// <summary>Whether a row is of one of these files, whatever became of it, or files are being added, which may be these: a backup's keep their names then.</summary>
    public bool GoesBy(IReadOnlyCollection<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return _scanning || _scanned.Exists(row => Reads(row, paths));
    }

    /// <summary>
    /// Takes out the rows waiting with one of these files, which are about to go: a backup's image once its chd is made.
    /// Adding the backup folder again finds the chd.
    /// </summary>
    public void ForgetFiles(IReadOnlyCollection<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (_scanned.RemoveAll(row => !row.Installing && !row.InstalledFromQueue && Reads(row, paths)) > 0)
        {
            Publish();
        }
    }

    private static bool Reads(QueuePreviewItem row, IReadOnlyCollection<string> paths) =>
        new[] { row.SourceFile, row.DataFile }
            .Concat(row.RelatedFiles)
            .Any(file => file is not null && paths.Contains(file, StringComparer.OrdinalIgnoreCase));

    // An install on the PS2 with the place it holds, which it gives back at its end.
    private async Task<BayQueueRun> RunInstallAsync(
        InstallHold hold,
        string host,
        ListedPs2? listed,
        List<QueuePreviewItem> queue,
        InstallOptions options,
        Func<QueuePreviewItem, Stream>? open,
        Action<BayInstallStatus?>? follow)
    {
        BayQueueRun run;
        var reading = _spaceReading;
        Status = PageStatus.Busy("Connecting to Loadout Bay", host);
        _checkingAfter = options.Check;
        TaskbarProgress = 0;
        TaskbarState = System.Windows.Shell.TaskbarItemProgressState.Indeterminate;
        Activity = "Installing · connecting";
        _checkSkip = new BayCheckSkip();
        _batchItems = [.. queue];
        _batchBytes = [.. queue.Select(item => item.InstallBytes)];
        var progress = TrackProgress(follow);
        try
        {
            var cards = options.MemoryCards ? await PlanMemoryCardsAsync(host, listed, queue, options.MemoryCardSize, hold.Token) : default;
            var artwork = options.SendArtwork ? _artworkCache : null;
            if (artwork is not null)
            {
                await DownloadArtworkAsync(queue, hold.Token);
            }

            // The install holds Loadout Bay's turn for its whole connection, games, checks and the list read back included.
            Status = PageStatus.Busy("Connecting to Loadout Bay", host);
            using (await TakeTurnAsync(hold.Token))
            {
                run = await BayQueueInstaller.RunAsync(
                    host,
                    queue,
                    progress,
                    options.Check,
                    memoryCards: cards.Request,
                    artwork: artwork,
                    finished: new Progress<BayQueueResult>(result => ShowResult(result, reading)),
                    open: open,
                    checkSkip: _checkSkip,
                    backUpReplaced: cards.BackUp,
                    ps2: listed,
                    cancellationToken: hold.Token);
            }

            run = run with { Results = [.. run.Results.Select(WithArtworkWhy)] };
            if (run.Library is not null)
            {
                await _onLibraryRead(run.Library);
            }

            if (cards.Request is not null && run.Results.Any(result => result.Outcome == BayInstallOutcome.Installed))
            {
                Ps2CardsChanged?.Invoke(this, EventArgs.Empty);
            }

            var target = InstallTarget.Ps2(host);
            var wanted = InstallQueueSummary.NoRoomFor(run.Results);
            var (finished, play) = Finished(run.Results, target, wanted > 0 ? Bigger(wanted) : null);
            Status = finished with { Detail = target.Finished(finished.Detail, play) };
            if (run.Library is null)
            {
                // The install used some of the free space, and the new figure could not be read.
                _space = null;
                OnPropertyChanged(nameof(Summary));
                _log.Add(Status.LogLine);

                // When each game has its own result, only reading the list back failed: the results stay the news.
                Status = run.LostConnection
                    ? PageStatus.Error("Lost the connection to Loadout Bay", "Connect on Installed Games to see the PS2's list.")
                    : run.Results.All(result => result.Outcome == BayInstallOutcome.Installed)
                        ? PageStatus.Warn(Status.Headline, "Loadout Bay stopped answering afterwards. Connect on Installed Games to see the PS2's list.")
                        : PageStatus.Warn(Status.Headline, Status.Detail + " Then Loadout Bay stopped answering: connect on Installed Games to see the PS2's list.");
            }
        }
        finally
        {
            // A game's result clears its row. This is for a batch that ended without one.
            foreach (var item in queue)
            {
                MarkInstalling(item, false);
            }

            _batchBytes = [];
            _batchItems = [];
            _checkSkip?.Dispose();
            _checkSkip = null;
            CanSkipCheck = false;
            hold.Dispose();
            Activity = null;

            // A batch that failed: OnInstallFailed (Install's button) or Back up discs says so; the button is not left busy.
            if (TaskbarState is System.Windows.Shell.TaskbarItemProgressState.Normal or System.Windows.Shell.TaskbarItemProgressState.Indeterminate)
            {
                TaskbarState = System.Windows.Shell.TaskbarItemProgressState.None;
            }
        }

        _log.Add(Status.LogLine);
        EndOutside(Status);
        return run;
    }

    // Each game's progress, for the status panel, the rows, the taskbar and the rail: a game's clock restarts when it
    // starts and when its check starts, so the speed is that step's.
    private Progress<BayQueueProgress> TrackProgress(Action<BayInstallStatus?>? follow)
    {
        var clock = new Stopwatch();
        var checkClock = new Stopwatch();
        var current = -1;
        var checking = false;
        return new Progress<BayQueueProgress>(step =>
        {
            follow?.Invoke(step.Status);
            if (step.Index != current)
            {
                current = step.Index;
                checking = false;
                clock.Restart();
                MarkInstalling(step.Item, true);
            }

            // The last report after a check is not more sending: it would put the check's time in the speed.
            if (checking && !step.Status.Checking)
            {
                CanSkipCheck = false;
                return;
            }

            if (step.Status.Checking && !checking)
            {
                checkClock.Restart();
            }

            checking = step.Status.Checking;
            CanSkipCheck = checking && step.Status.CheckedBytes is not null;
            ShowProgress(step, checking ? checkClock.Elapsed : clock.Elapsed);
        });
    }

    // Installs the queue on a drive plugged into this PC, in the layout its loader reads (DriveInstaller). The page,
    // the rows, the rail, the taskbar and the notification follow it as they follow installs on the PS2. For Back up
    // discs, open gives a copy still being read and follow gets the progress.
    private async Task<IReadOnlyList<BayQueueResult>> RunDriveInstallAsync(
        InstallHold hold,
        InstallTarget target,
        List<QueuePreviewItem> queue,
        InstallOptions options,
        Func<QueuePreviewItem, Stream>? open = null,
        Action<BayInstallStatus?>? follow = null)
    {
        if (target is not { Drive: { } drive, Setup: { } setup })
        {
            throw new ArgumentException("An install to a drive needs the drive and how the PS2 reads it.", nameof(target));
        }

        IReadOnlyList<BayQueueResult> results = [];
        var where = target.Where;
        _batchItems = [.. queue];
        _batchBytes = [.. queue.Select(item => item.InstallBytes)];
        Status = PageStatus.Busy("Getting ready to install to " + where, "Reading what is on it already.");
        _checkingAfter = options.Check;
        TaskbarProgress = 0;
        TaskbarState = System.Windows.Shell.TaskbarItemProgressState.Indeterminate;
        Activity = "Installing · getting ready";
        _checkSkip = new BayCheckSkip();
        var progress = TrackProgress(follow);
        try
        {
            var artwork = options.SendArtwork ? _artworkCache : null;
            if (artwork is not null)
            {
                await DownloadArtworkAsync(queue, hold.Token);
            }

            // Redump's list, when Loadout has it, names an NHDDL drive's games.
            var redump = await Task.Run(_redump, hold.Token);
            results = await Loadout.Drives.DriveInstaller.RunAsync(
                drive,
                setup,
                queue,
                options,
                artwork,
                redump,
                progress,
                new Progress<BayQueueResult>(result => ShowResult(result, reading: -1, drive)),
                open,
                checkSkip: _checkSkip,
                cancellationToken: hold.Token);

            // What Windows still holds of the folders' entries goes to the drive before it is called safe to remove.
            Status = PageStatus.Busy("Finishing on " + where, "Making sure everything is on the drive.");
            await Task.Run(() => Loadout.Drives.DriveFileWriter.Flush(drive.Root), CancellationToken.None);
            results = [.. results.Select(WithArtworkWhy)];
            SayOnDrive(target.AsItIsNow(), drive, results);
        }
        finally
        {
            foreach (var item in queue)
            {
                MarkInstalling(item, false);
            }

            _batchBytes = [];
            _batchItems = [];
            _checkSkip?.Dispose();
            _checkSkip = null;
            CanSkipCheck = false;
            hold.Dispose();
            Activity = null;
            if (TaskbarState is System.Windows.Shell.TaskbarItemProgressState.Normal or System.Windows.Shell.TaskbarItemProgressState.Indeterminate)
            {
                TaskbarState = System.Windows.Shell.TaskbarItemProgressState.None;
            }

            DriveInstalled?.Invoke(this, EventArgs.Empty);
        }

        _log.Add(Status.LogLine);
        EndOutside(Status);
        return results;
    }

    /// <summary>Skips the rest of the running check, for Skip the check here and on Back up discs.</summary>
    public void SkipCheck()
    {
        if (CanSkipCheck)
        {
            _checkSkip?.Skip();
            _log.Add("Skipped the check of the game being installed: it stays on the PS2, not checked.");
        }
    }

    private void MarkInstalling(QueuePreviewItem item, bool installing)
    {
        var index = _scanned.FindIndex(row => row.SourceFile == item.SourceFile);
        if (index >= 0 && _scanned[index].Installing != installing)
        {
            _scanned[index] = _scanned[index] with { Installing = installing };
            Publish();
        }
    }

    // As each game finishes, so the rows and the Logs page follow the batch.
    /// <param name="reading">The free space reading the batch started from. A result that arrives after a newer reading is already counted in it.</param>
    /// <param name="drive">The drive it was installed to, or null for the PS2: only the picked drive's games are marked as there.</param>
    private void ShowResult(BayQueueResult result, int reading, DriveTarget? drive = null)
    {
        // A game the batch passes over (already there, no room, not ready) leaves the whole queue's line.
        if (result.Outcome is BayInstallOutcome.AlreadyOnPs2 or BayInstallOutcome.DoesNotFit or BayInstallOutcome.NotReady
            or BayInstallOutcome.NotRun or BayInstallOutcome.TooLargeForFileSystem
            && Array.IndexOf(_batchItems, result.Item) is >= 0 and var skipped && skipped < _batchBytes.Length)
        {
            _batchBytes[skipped] = 0;
        }

        _log.Add(result.Message);
        if (result.Outcome == BayInstallOutcome.Installed && reading == _spaceReading)
        {
            _sentSinceReading += (ulong)result.Item.InstallBytes;
            OnPropertyChanged(nameof(Summary));
        }

        var index = _scanned.FindIndex(row => row.SourceFile == result.Item.SourceFile);
        if (index < 0)
        {
            return;
        }

        var row = _scanned[index] with { Installing = false };
        if (result.Outcome == BayInstallOutcome.Installed)
        {
            // What it was left without is its row's detail while it is there: why it got no memory card, and that it has no artwork.
            row = row with
            {
                InstalledFromQueue = true,
                CardLeftOut = result.CardLeftOut?.Row,
                ArtworkLeftOut = result.ArtworkMissing ? WithArtworkWhy(result).ArtworkWhy ?? ArtworkTexts.NoneFound : null,
            };
            if (drive is null)
            {
                _installed.TryAdd(row.DiscId, result.PartitionName);
            }
            else if (_targetDrive?.Key == drive.Key)
            {
                _onDrive.TryAdd(row.DiscId, result.PartitionName);
            }
        }
        else if (result.Outcome == BayInstallOutcome.TooLargeForFileSystem && _largeWays.TryGetValue(row.SourceFile, out var way) && way == LargeGames.Zso)
        {
            _tooLargeAsZso.Add(row.SourceFile);
        }
        else if (result.PartialCopyLeft && drive is null)
        {
            // Loadout Bay could not remove its partial copy, so the row says installing replaces it before the list is read again.
            _incomplete.TryAdd(row.DiscId, null);
        }

        _scanned[index] = row;
        Publish();
    }

    // A game without artwork, with why there was none on this PC to send it, where that is more than that the website has none.
    private BayQueueResult WithArtworkWhy(BayQueueResult result) =>
        result is { ArtworkMissing: true, ArtworkWhy: null, Item.DiscId: { } id } && _artworkLooks.TryGetValue(id, out var look)
            ? result with { ArtworkWhy = ArtworkTexts.NotDownloaded(look) }
            : result;

    private async Task DownloadArtworkAsync(List<QueuePreviewItem> queue, CancellationToken cancellationToken)
    {
        _artworkLooks.Clear();
        var asks = true;
        for (var i = 0; i < queue.Count; i++)
        {
            if (DiscId.TryParse(queue[i].DiscId, out var discId))
            {
                Status = PageStatus.Busy(
                    "Downloading artwork",
                    string.Create(CultureInfo.InvariantCulture, $"{queue[i].DetectedTitle} ({i + 1} of {queue.Count})"),
                    i * 100.0 / queue.Count);

                // A website that didn't answer in time is waited for once in the whole install, not once more for each game. One whose pictures fail at once is
                // asked for the next game's all the same: that costs no wait.
                var look = await _artworkDownloader.LookAsync(discId, asks, cancellationToken);
                asks = asks && !look.NotInTime;
                _artworkLooks[queue[i].DiscId!] = look;
                if (look.Ready.Count == 0 && ArtworkTexts.NotDownloaded(look) is { } why)
                {
                    _log.Add(queue[i].DetectedTitle + ": " + why);
                }
            }
        }
    }

    // Reads which games already have a card before anything is copied, so the user decides about those
    // once. Keeping them is the answer unless the user chooses Replace and then confirms it; the cards replaced are then
    // backed up on this PC first (BackUp), by the PS2's console key, and the install goes only to the PS2 asked about.
    private async Task<(MemoryCardRequest? Request, Func<string, byte[], CancellationToken, Task<WholeCardRecord?>>? BackUp)> PlanMemoryCardsAsync(
        string host, ListedPs2? listed, IReadOnlyList<QueuePreviewItem> queue, int size, CancellationToken cancellationToken)
    {
        Status = PageStatus.Busy("Reading the memory cards on the PS2", "So that a card already there keeps its saves unless you choose otherwise.");
        IReadOnlyList<MemoryCardPlan> plans;
        ListedPs2 ps2;
        string? waits;
        using (await TakeTurnAsync(cancellationToken))
        {
            (plans, ps2, waits) = await BayMemoryCards.PlanWithPs2Async(host, queue, cancellationToken: cancellationToken);
        }

        // Nobody is asked about the cards of a PS2 the games don't go to.
        if (listed?.Other(ps2) is { } other)
        {
            throw other;
        }

        if (waits is not null)
        {
            // Which partition OPL uses isn't known: the games install, each result says why its card isn't there, and no old card is asked about.
            _log.Add("The install gives no memory cards. " + waits);
            return (new MemoryCardRequest(size, plans, ReplaceExisting: false) { Ps2 = ps2 }, null);
        }

        // Only a card the new size can replace by OPL's free room is asked about; the others stay as their games'.
        var all = plans.Where(plan => plan.State == MemoryCardState.CardThere).ToList();
        List<MemoryCardPlan> there = [];
        if (all.Count > 0)
        {
            using (await TakeTurnAsync(cancellationToken))
            {
                there = [.. await BayMemoryCards.ReplaceableAsync(host, plans, size, cancellationToken: cancellationToken)];
            }
        }

        var kept = all.Where(plan => !there.Contains(plan)).Select(plan => plan.Card).ToHashSet(StringComparer.Ordinal);
        if (kept.Count > 0)
        {
            _log.Add("The install keeps " + Cards(kept.Count) + " already on the PS2, with their saves: OPL's partition has no room for " + size.ToString(CultureInfo.InvariantCulture) + " MB ones in their place.");
        }

        var replace = there.Count > 0
            && _confirm(KeepCardsQuestion(there, queue) with { Over = Ps2Name?.Invoke() })
            && _confirm(ReplaceCardsQuestion(there, queue) with { Over = Ps2Name?.Invoke() });

        // Asked after the yes and before anything is copied: the card's backup would go with a drive that is erased, and the card be empty.
        // Once the install runs, that drive can't be prepared (RunningJobs.Installs).
        if (replace && SavesFolderHeld?.Invoke() is { } held)
        {
            throw new Loadout.Cards.SaveBackupException(Loadout.Cards.CardTexts.ReplaceDriveBusy(held));
        }

        if (there.Count > 0)
        {
            _log.Add(replace
                ? "The install replaces " + Cards(there.Count) + " already on the PS2 with empty ones."
                : "The install keeps " + Cards(there.Count) + " already on the PS2, with their saves.");
        }

        Func<string, byte[], CancellationToken, Task<WholeCardRecord?>>? backUp = null;
        if (replace)
        {
            backUp = BackUpReplaced(ps2.ConsoleKey, plans, queue);
        }

        return (new MemoryCardRequest(size, plans, replace) { KeptForRoom = kept, Ps2 = ps2 }, backUp);
    }

    // Loadout Bay's turn (BayTurn) for one call of the install, to dispose right after it: at once while nothing else uses
    // Loadout Bay; else, once the wait has lasted about a second (TurnWait), the status says "Waiting for Loadout Bay" and
    // for what, Cancel stopping the install as ever, and what it said before comes back once the wait ends.
    private async Task<IDisposable> TakeTurnAsync(CancellationToken cancellationToken)
    {
        PageStatus? shown = null;
        var waiting = new TurnWait(null, holder =>
        {
            shown ??= Status;
            Status = holder is { } other ? PageStatus.WaitingFor(other, BayUse.Install) : shown;
        });
        return await _turn.TakeAsync(BayUse.Install, waiting, cancellationToken);
    }

    // Backs up a card the install is about to replace, on this PC, when it holds anything; the status says so meanwhile. A
    // card is named by the first game of the queue that has it, as the queue's results name that game.
    private Func<string, byte[], CancellationToken, Task<WholeCardRecord?>> BackUpReplaced(string? consoleKey, IReadOnlyList<MemoryCardPlan> plans, IReadOnlyList<QueuePreviewItem> queue)
    {
        IProgress<Loadout.Cards.CardSource> backingUp = new Progress<Loadout.Cards.CardSource>(
            source => Status = PageStatus.Of(Loadout.Cards.CardTexts.ReplacedCardBusy(source.SentenceName, install: true)));
        return BayMemoryCards.BackUpReplaced(
            _saveBackups,
            card =>
            {
                var plan = plans.First(candidate => candidate.Card == card);
                var item = queue.FirstOrDefault(queued => queued.DiscId == plan.DiscId);
                var title = item is null ? plan.DiscId
                    : string.IsNullOrWhiteSpace(item.DetectedTitle) ? Path.GetFileName(item.SourceFile)
                    : item.DetectedTitle;
                return BayMemoryCards.SourceOf(consoleKey, card, title);
            },
            backingUp.Report);
    }

    // Replace is not destructive yet (the next question confirms it), but it leads there, so Keep is the default.
    private static Question KeepCardsQuestion(List<MemoryCardPlan> there, IReadOnlyList<QueuePreviewItem> queue) =>
        there.Count == 1
            ? new("A game already has a memory card on the PS2",
                "The install can keep it, with the saves on it, for the game in the queue, or replace it with an empty card.",
                "_Replace with an empty card…",
                "_Keep card and saves",
                Destructive: true,
                Items: CardList(there, queue))
            : new(there.Count.ToString(CultureInfo.InvariantCulture) + " games already have a memory card on the PS2",
                "The install can keep them, with the saves on them, for the games in the queue, or replace them with empty cards.",
                "_Replace with empty cards…",
                "_Keep cards and saves",
                Destructive: true,
                Items: CardList(there, queue));

    private static Question ReplaceCardsQuestion(List<MemoryCardPlan> there, IReadOnlyList<QueuePreviewItem> queue) =>
        new(there.Count == 1
                ? "Replace the memory card with an empty one?"
                : "Replace " + there.Count.ToString(CultureInfo.InvariantCulture) + " memory cards with empty ones?",
            Loadout.Cards.CardTexts.ReplaceWithEmptyBody(there.Count),
            there.Count == 1 ? "_Replace with an empty card" : "_Replace with empty cards",
            there.Count == 1 ? "_Keep it" : "_Keep them",
            QuestionKind.Warn,
            Destructive: true,
            Items: CardList(there, queue));

    private static List<string> CardList(IReadOnlyList<MemoryCardPlan> plans, IReadOnlyList<QueuePreviewItem> queue) =>
        plans.Select(plan => "VMC/" + plan.FileName + " (" + (queue.FirstOrDefault(item => item.DiscId == plan.DiscId)?.DetectedTitle ?? plan.DiscId) + ")").ToList();

    private static string Cards(int count) => count == 1 ? "1 memory card" : count.ToString(CultureInfo.InvariantCulture) + " memory cards";

    private void ShowProgress(BayQueueProgress step, TimeSpan elapsed)
    {
        ShowOutside(step);
        const double Megabyte = 1024 * 1024;
        const double Gigabyte = 1024 * Megabyte;
        if (step.Status.Checking)
        {
            var headline = string.Create(CultureInfo.InvariantCulture, $"Checking {step.Index + 1} of {step.Count}: {step.Item.DetectedTitle}");
            var reader = InstallingTo is null ? "Loadout Bay reads it back" : "Reading it back from the drive";
            // A Loadout Bay older than 0.11.0 doesn't say how far its check is; only its own screen shows it.
            if (step.Status.CheckedBytes is not { } checkedBytes)
            {
                var unmeasured = PageStatus.Busy(headline, "Loadout Bay reads it back; the PS2 shows how far.");
                Status = WholeQueue(step) is { } queued ? unmeasured with { Overall = queued.Text, OverallPercent = queued.Percent } : unmeasured;
                return;
            }

            var size = Math.Max((double)step.Status.TotalBytes, 1);
            var pace = InstallBatchMeter.SettledMegabytesPerSecond(checkedBytes, elapsed);
            var left = pace > 0
                ? string.Create(CultureInfo.InvariantCulture, $" · {pace:0.0} MB/s · ") + Remaining(TimeSpan.FromSeconds((size - checkedBytes) / Megabyte / pace.Value)) + " left"
                : "";
            var checking = PageStatus.Busy(
                headline,
                string.Create(CultureInfo.InvariantCulture, $"{reader}: {checkedBytes / Gigabyte:0.00} of {size / Gigabyte:0.00} GB{left}"),
                checkedBytes * 100 / size);

            // The whole queue's line stays while a game is checked, so the panel keeps its height.
            Status = WholeQueue(step) is { } all ? checking with { Overall = all.Text, OverallPercent = all.Percent } : checking;
            return;
        }

        var written = (double)step.Status.WrittenBytes;
        var total = Math.Max((double)step.Status.TotalBytes, 1);
        var rate = InstallBatchMeter.SettledMegabytesPerSecond(written, elapsed);
        var speed = rate > 0
            ? string.Create(CultureInfo.InvariantCulture, $" · {rate:0.0} MB/s · ") + Remaining(TimeSpan.FromSeconds((total - written) / Megabyte / rate.Value)) + " left"
            : "";
        var busy = PageStatus.Busy(
            string.Create(CultureInfo.InvariantCulture, $"{(InstallingTo is null ? "Installing" : "Writing")} {step.Index + 1} of {step.Count}: {step.Item.DetectedTitle}"),
            string.Create(CultureInfo.InvariantCulture, $"{written / Gigabyte:0.00} of {total / Gigabyte:0.00} GB{speed}"),
            written * 100 / total);
        Status = WholeQueue(step) is { } whole ? busy with { Overall = whole.Text, OverallPercent = whole.Percent } : busy;
    }

    // A batch of two or more games, to the PS2 or a drive: "All 3: 3.24 of 9.71 GB", counting what has been written (a
    // game being checked has been written whole).
    private (string Text, double Percent)? WholeQueue(BayQueueProgress step)
    {
        if (_batchBytes.Length < 2 || step.Index >= _batchBytes.Length)
        {
            return null;
        }

        const double Gigabyte = 1024d * 1024 * 1024;
        var total = (double)Math.Max(_batchBytes.Sum(), 1);
        var current = step.Status.Checking ? (ulong)_batchBytes[step.Index] : Math.Min(step.Status.WrittenBytes, (ulong)_batchBytes[step.Index]);
        var done = _batchBytes.Take(step.Index).Sum() + (double)current;
        return (string.Create(CultureInfo.InvariantCulture, $"All {_batchBytes.Length}: {done / Gigabyte:0.00} of {total / Gigabyte:0.00} GB"), done * 100 / total);
    }

    // The taskbar button follows the whole queue (with the check, writing a game is its first half); the rail's line says
    // which game and how far it is.
    private void ShowOutside(BayQueueProgress step)
    {
        var size = Math.Max((double)step.Status.TotalBytes, 1);
        var written = Math.Min(step.Status.WrittenBytes / size, 1);
        var checkedPart = step.Status.CheckedBytes is { } done ? Math.Min(done / size, 1) : 0;
        var game = step.Status.Checking
            ? 0.5 + (0.5 * checkedPart)
            : written * (_checkingAfter ? 0.5 : 1);
        TaskbarProgress = (step.Index + game) / Math.Max(step.Count, 1);
        TaskbarState = System.Windows.Shell.TaskbarItemProgressState.Normal;

        // Cut off, as the page's own figure and the TV's: never one more beside them, nor 100 % before all of it is done.
        var percent = Math.Floor(Math.Min((step.Status.Checking ? step.Status.CheckedBytes ?? 0 : step.Status.WrittenBytes) * 100.0 / size, 100));
        Activity = string.Create(
            CultureInfo.InvariantCulture,
            $"{(step.Status.Checking ? "Checking" : "Installing")} {step.Index + 1} of {step.Count} · {percent:0}%");
    }

    private static string Remaining(TimeSpan time) =>
        time.TotalMinutes >= 1
            ? ((int)Math.Ceiling(time.TotalMinutes)).ToString(CultureInfo.InvariantCulture) + " min"
            : ((int)Math.Ceiling(time.TotalSeconds)).ToString(CultureInfo.InvariantCulture) + " s";

    /// <summary>The way to a bigger OPL partition on the PS2 installed on, for something of that many bytes that had no room in it; null where Loadout can't make it bigger.</summary>
    public Func<long, OplWay?> Bigger { get; init; } = _ => null;

    // Ok when every game was installed, with how to play for the line's end; otherwise Warn with what became of the others: by name when it
    // is one. way is that of what found no room in OPL's partition, null for none.
    private static (PageStatus Status, string Play) Finished(IReadOnlyList<BayQueueResult> results, InstallTarget target, OplWay? way)
    {
        var where = target.Where;
        var installed = results.Count(result => result.Outcome == BayInstallOutcome.Installed);
        var others = results.Where(result => result.Outcome != BayInstallOutcome.Installed).ToList();
        if (others.Count == 0)
        {
            var said = InstallQueueSummary.Installed(results, target, bigger: way is not null);
            var status = said.Warns ? PageStatus.Warn(said.Headline, said.Detail) : PageStatus.Ok(said.Headline, said.Detail);
            return ((status with { Link = said.OpensCards ? Loadout.Cards.CardTexts.OpenMemoryCards : string.Empty }).WithWay(way), said.Play);
        }

        var headline = string.Create(CultureInfo.InvariantCulture, $"Installed {installed} of {Games(results.Count)}");
        var detail = others.Count == 1 ? others[0].Item.DetectedTitle + " " + Outcome(others[0].Outcome, where) + "." : NotInstalled(others, where);
        var (cards, opens) = InstallQueueSummary.CardsLeftOut(results);
        return ((PageStatus.Warn(headline, cards is null ? detail : detail + " " + cards) with { Link = opens ? Loadout.Cards.CardTexts.OpenMemoryCards : string.Empty }).WithWay(way), string.Empty);
    }

    private static string Games(int count) => count == 1 ? "1 game" : count.ToString(CultureInfo.InvariantCulture) + " games";

    private static string Outcome(BayInstallOutcome outcome, string where) => outcome switch
    {
        BayInstallOutcome.AlreadyOnPs2 => "is already on " + where,
        BayInstallOutcome.TooLargeForFileSystem => "is too large for FAT32",
        BayInstallOutcome.DoesNotFit => "is too large for the free space",
        BayInstallOutcome.NotReady => "is not ready",
        BayInstallOutcome.CheckFailed => "failed the check",
        BayInstallOutcome.Cancelled => "was cancelled",
        BayInstallOutcome.NotRun => "was not started",
        _ => "failed",
    };

    private static string NotInstalled(IReadOnlyList<BayQueueResult> results, string where)
    {
        string Part(BayInstallOutcome outcome, string label)
        {
            var count = results.Count(result => result.Outcome == outcome);
            return count == 0 ? "" : count.ToString(CultureInfo.InvariantCulture) + " " + label;
        }

        var parts = new[]
        {
            Part(BayInstallOutcome.AlreadyOnPs2, "already on " + where),
            Part(BayInstallOutcome.TooLargeForFileSystem, "too large for FAT32"),
            Part(BayInstallOutcome.DoesNotFit, "too large for the free space"),
            Part(BayInstallOutcome.NotReady, "not ready"),
            Part(BayInstallOutcome.CheckFailed, "failed the check"),
            Part(BayInstallOutcome.Failed, "failed"),
            Part(BayInstallOutcome.Cancelled, "cancelled"),
            Part(BayInstallOutcome.NotRun, "not started"),
        }.Where(part => part.Length > 0);
        return string.Join(", ", parts) + ". Logs has each game's result.";
    }

    // A cancel only gets here before the first game: once games run, the installer reports it as their result.
    private void OnInstallFailed(Exception exception)
    {
        Status = exception is OperationCanceledException
            ? PageStatus.Warn("Install cancelled", "No game was copied.")

            // Nothing is wrong and nothing was changed: amber, as on Apps, Installed Games and PS2 Setup.
            : exception is OtherPs2Exception other ? _otherPs2 = PageStatus.Warn(other.Headline, other.InstallDetail)
            : exception is Loadout.Cards.SaveBackupException busy ? PageStatus.Warn("Nothing was installed", busy.Message)
            : exception is LoadoutBayException bay ? PageStatus.Error("Install failed", PageStatus.BayReason(bay)) with { LogPath = bay.LogNote }
            : PageStatus.Error("Install failed", UserFacingText.Describe(exception.Message));
        _log.Add(Status.LogLine);
        if (exception is OperationCanceledException)
        {
            TaskbarState = System.Windows.Shell.TaskbarItemProgressState.None;
        }
        else
        {
            EndOutside(Status);
        }
    }

    // The taskbar button and a notification once a batch ends: nothing left on the button when all went well, yellow when
    // some games were not installed, red when the install failed.
    private void EndOutside(PageStatus last)
    {
        Activity = null;
        TaskbarProgress = 1;
        TaskbarState = last.Kind switch
        {
            StatusKind.Ok => System.Windows.Shell.TaskbarItemProgressState.None,
            StatusKind.Error => System.Windows.Shell.TaskbarItemProgressState.Error,
            _ => System.Windows.Shell.TaskbarItemProgressState.Paused,
        };
        Ended?.Invoke(this, last);
    }

    // On a drive for NHDDL alone a game's file is named by its title, so the second of two with one title would be copied and then refused.
    private string? TitleTaken(QueuePreviewItem game, string title)
    {
        return _targetDrive is not null && _targetSetup?.Loader == Loadout.Drives.DriveLoader.Nhddl
            && Items.Any(other => other.SourceFile != game.SourceFile
                && other.Status is QueueItemStatus.Ready or QueueItemStatus.Installed
                && string.Equals(FileOf(other, other.DetectedTitle), FileOf(game, title), StringComparison.OrdinalIgnoreCase))
            ? InstallTexts.TitleTaken
            : null;

        static string FileOf(QueuePreviewItem of, string title) =>
            Loadout.Drives.DriveGameNames.FolderOf(of.Media) + "\\" + Loadout.Drives.DriveGameNames.Safe(title, Loadout.Drives.DriveGameNames.TitleMax);
    }

    // In _scanned, which the rows are made from again on every Connect and change of the target.
    private void ChangeTitle()
    {
        if (!CanChangeTitle)
        {
            return;
        }

        var game = _selection[0];
        if (_namer.Retitle(game, _targetDrive?.Letter, title => TitleTaken(game, title)) is not { } titled)
        {
            return;
        }

        // Looked for again: more files may have been looked at behind the question.
        var at = _scanned.FindIndex(item => item.SourceFile == titled.SourceFile);
        if (at < 0)
        {
            return;
        }

        _scanned[at] = _scanned[at] with { DetectedTitle = titled.DetectedTitle, NeedsName = false, TitleIsGiven = true };
        _log.Add($"{titled.DiscId} is named {titled.DetectedTitle}, as given.");
        Publish();
        if (Items.FirstOrDefault(item => item.SourceFile == titled.SourceFile) is { } row)
        {
            SetSelection([row]);
            TitleChanged?.Invoke(this, row);
        }
    }

    private void RemoveSelected()
    {
        if (_selection.Length == 0)
        {
            return;
        }

        var kept = InstallQueueEditor.Remove(_scanned, _selection);
        var removed = _scanned.Count - kept.Count;
        _scanned.Clear();
        _scanned.AddRange(kept);
        SetSelection([]);
        AddNote = string.Empty;
        Publish();
        Status = QueueStatus("Removed " + Games(removed) + " from the queue. Nothing was deleted on " + Target.Where + ".");
        _log.Add(Status.Detail);
    }

    private const string Cancelling = "Cancelling";

    private void Cancel()
    {
        if (_place.Held is { } hold)
        {
            // First, as an install that waits on the cancel may end at once.
            Status = PageStatus.Busy(Cancelling, hold.Prepares ? "Prepare for PS2 ends first."
                : InstallingTo is null ? "Loadout Bay removes the part of the game it has copied."
                : "What was written of the game is deleted.");
            _cancelled = (hold, Status);
            hold.Cancel();
            return;
        }

        // What waits to be looked at isn't any more; what is added from here on is.
        _toScan.Clear();
        _scan?.Cancel();
        ShowScanning(Cancelling, "The games found so far stay in the queue.");
    }

    private void OnScanFailed(Exception exception)
    {
        Status = PageStatus.Error("Scan failed", UserFacingText.Describe(exception.Message));
        _log.Add(Status.LogLine);
    }
}
