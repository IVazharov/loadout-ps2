using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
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
public sealed class InstallViewModel : ObservableObject, IDisposable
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
    private CancellationTokenSource? _install;
    private Loadout.Drives.DriveTarget? _targetDrive;
    private Loadout.Drives.DriveSetup? _targetSetup;
    private readonly Func<Loadout.Discs.RedumpDat?> _redump;

    // The drive a batch writes to, as its messages name it ("USBSTICK (X:)"); null while installing on the PS2.
    private string? _installingTo;

    // The sizes of a drive batch's games, in order, for its whole-queue line.
    private long[] _batchBytes = [];
    private QueuePreviewItem[] _batchItems = [];
    private System.Windows.Shell.TaskbarItemProgressState _taskbarState;
    private double _taskbarProgress;
    private string? _activity;
    private bool _checkingAfter;
    private BayCheckSkip? _checkSkip;
    private bool _canSkipCheck;
    private CancellationTokenSource? _scan;
    private int _scansRunning;
    private int _generation;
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
        AddFilesCommand = new AsyncRelayCommand(AddFilesAsync, OnScanFailed);
        AddFolderCommand = new AsyncRelayCommand(() => AddFolderAsync(recursive: false), OnScanFailed);
        AddFolderRecursiveCommand = new AsyncRelayCommand(() => AddFolderAsync(recursive: true), OnScanFailed);
        CancelCommand = new RelayCommand(Cancel, () => _install is not null || _scansRunning > 0);
        SkipCheckCommand = new RelayCommand(SkipCheck);
        RemoveCommand = new RelayCommand(RemoveSelected);
        ShowInFolderCommand = new RelayCommand(() => _ = ShellFolder.ShowFilesAsync([.. _selection.Select(item => item.SourceFile)]));
        InstallCommand = new AsyncRelayCommand(InstallAsync, OnInstallFailed);
        _status = QueueStatus();
    }

    public ObservableCollection<QueuePreviewItem> Items { get; }

    public AsyncRelayCommand AddFilesCommand { get; }

    public AsyncRelayCommand AddFolderCommand { get; }

    public AsyncRelayCommand AddFolderRecursiveCommand { get; }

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

    /// <summary>True while the queue is being installed on the PS2.</summary>
    public bool IsInstalling => _install is not null;

    /// <summary>
    /// True when nothing is being installed, the target can take games (the PS2, or a drive the PS2 reads that the user
    /// has set up), and the queue holds a game that is ready to install.
    /// </summary>
    public bool CanInstall => _install is null && TargetReady && Items.Any(item => item.Status == QueueItemStatus.Ready);

    private bool TargetReady => _targetDrive is null || (_targetDrive.IsReadableByPs2 && _targetSetup is not null);

    /// <summary>The drive the target picker names, or null for the PS2.</summary>
    public Loadout.Drives.DriveTarget? TargetDrive
    {
        get => _targetDrive;
        set
        {
            var other = _targetDrive?.Key != value?.Key;
            if (SetField(ref _targetDrive, value))
            {
                if (other)
                {
                    _onDrive.Clear();
                    _largeWays.Clear();
                    _tooLargeAsZso.Clear();
                }

                OnPropertyChanged(nameof(TargetName));
                OnPropertyChanged(nameof(TargetShort));
                TargetChanged();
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
        ? "Each game installed gets a virtual memory card in OPL's VMC folder, named as OPL names it, and set in slot 1 of its OPL settings. 8 MB is the size of Sony's cards and holds any game's saves; larger cards only help games that share one, and some games accept only 8 MB. A card that is already on the PS2 is kept with its saves unless you choose to replace it."
        : "Each game installed gets a virtual memory card in the drive's VMC folder, named as OPL names it, and set in slot 1 of its OPL settings (CFG folder) or its NHDDL settings (nhddl folder); with both loaders, both use the one card, so saves carry over. 8 MB is the size of Sony's cards and holds any game's saves. A card already on the drive is kept with its saves, and settings that already name a card keep it. A memory card device keeps a card for each game itself, so it gets none.";

    /// <summary>The install button: "Install on PS2", or "Install to X:" while a drive is picked.</summary>
    public string InstallLabel => _targetDrive is { } drive ? "_Install to " + drive.Letter : "_Install on PS2";

    /// <summary>Asks a choose-one question (games over 4 GB for a FAT32 drive); null when Loadout can't ask.</summary>
    public Func<Question, int?>? Choose { get; set; }

    /// <summary>Prepare for PS2 for the target drive, chosen in that question.</summary>
    public Action<Loadout.Drives.DriveTarget>? PrepareDrive { get; set; }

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
        ? drive.Name + " (" + drive.Letter + ") can't take games as it is. " + (drive.Problem ?? "Pick it again to say how the PS2 reads it.")
        : null;

    /// <summary>Raised after a batch of installs to a drive, so the drive's list and free space are read again.</summary>
    public event EventHandler? DriveInstalled;

    /// <summary>True while a scan or an install runs, when Cancel shows beside Install.</summary>
    public bool IsWorking => _install is not null || _scansRunning > 0;

    /// <summary>True while nothing is queued, when the page shows its empty state instead of the table.</summary>
    public bool IsEmpty => Items.Count == 0;

    /// <summary>The page header's summary, such as "5 IN QUEUE · 3 READY · 3.8 GB OF 17.9 GB FREE".</summary>
    public string Summary => _targetDrive is { } drive
        ? InstallQueueSummary.Describe(Items, new BayFreeSpace((ulong)drive.TotalBytes / 512, (ulong)Math.Max(drive.FreeBytes, 0) / 512), 0)
        : InstallQueueSummary.Describe(Items, _space, _sentSinceReading);

    public bool HasSelection => _selection.Length > 0;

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
        _scan?.Cancel();
        _scan?.Dispose();
        _scan = null;
        _install?.Cancel();
        AddFilesCommand.Dispose();
        AddFolderCommand.Dispose();
        AddFolderRecursiveCommand.Dispose();
        InstallCommand.Dispose();
    }

    public void SetSelection(IReadOnlyList<QueuePreviewItem> selected)
    {
        _selection = selected.Count == 0 ? [] : selected.ToArray();
        OnPropertyChanged(nameof(HasSelection));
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

    /// <summary>What the queue holds, for when nothing runs. The detail says what just happened, if anything.</summary>
    private PageStatus QueueStatus(string? detail = null)
    {
        var ready = Items.Count(item => item.Status == QueueItemStatus.Ready);
        if (Items.Count == 0)
        {
            return PageStatus.Idle("Nothing to install yet", detail ?? "Add disc images: iso, bin, cue or chd.");
        }

        if (Items.All(item => item.Status == QueueItemStatus.Installed))
        {
            return PageStatus.Idle(Items.Count == 1 ? "The game in the queue is installed" : "Every game in the queue is installed", detail ?? "Add disc images: iso, bin, cue or chd.");
        }

        if (ready == 0)
        {
            return PageStatus.Warn(
                Items.Count == 1 ? "The game in the queue isn't ready to install" : string.Create(CultureInfo.CurrentCulture, $"None of the {Items.Count} games is ready to install"),
                detail ?? "The Status and Detail columns say why.");
        }

        var host = _hostFor().Trim();
        return PageStatus.Idle(
            string.Create(CultureInfo.CurrentCulture, $"{ready} of {Items.Count} ready to install"),
            detail ?? (host.Length == 0 ? "Set the PS2's address in Settings first." : "Install sends them to Loadout Bay at " + host + "."));
    }

    private void SetWorking()
    {
        OnPropertyChanged(nameof(IsWorking));
        CancelCommand.RaiseCanExecuteChanged();
    }

    private async Task AddFilesAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select disc images",
            Filter = "Disc images (*.iso;*.bin;*.cue;*.chd)|*.iso;*.bin;*.cue;*.chd|All files|*.*",
            Multiselect = true,
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        await ScanAsync(dialog.FileNames.Select(path => new ScanInput(path, ScanDepth.File)).ToArray());
    }

    private async Task AddFolderAsync(bool recursive)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = recursive ? "Select a folder to scan recursively" : "Select a folder of disc images",
            Multiselect = false,
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var depth = recursive ? ScanDepth.DirectoryRecursive : ScanDepth.Directory;
        await ScanAsync([new ScanInput(dialog.FolderName, depth)]);
    }

    // Cancel is enabled while any scan runs: a new scan cancels the one before it, which still has to finish.
    private async Task ScanAsync(IReadOnlyList<ScanInput> inputs)
    {
        _scansRunning++;
        SetWorking();
        try
        {
            await ScanQueueAsync(inputs);
        }
        finally
        {
            _scansRunning--;
            SetWorking();
        }
    }

    private async Task ScanQueueAsync(IReadOnlyList<ScanInput> inputs)
    {
        var generation = ++_generation;
        _scan?.Cancel();
        _scan?.Dispose();
        _scan = new CancellationTokenSource();
        var token = _scan.Token;
        Status = PageStatus.Busy("Scanning", inputs.Count == 1 ? inputs[0].Path : inputs.Count.ToString(CultureInfo.CurrentCulture) + " files");
        var options = new DiscScanOptions
        {
            Queued = new HashSet<string>(_scanned.Select(item => item.SourceFile), StringComparer.OrdinalIgnoreCase),
        };
        // On a worker thread: walking folders and reading images would hold the window.
        // It gets no list of installed games, which a connect can change meanwhile; WithoutDuplicates and Publish
        // below compare against it here on the UI thread.
        var result = await Task.Run(() => DiscScanner.ScanAsync(inputs, null, options, cancellationToken: token));
        if (generation != _generation)
        {
            return;
        }

        if (token.IsCancellationRequested && result.Items.Count == 0)
        {
            Status = PageStatus.Warn("Scan cancelled", "Nothing was added to the queue.");
            return;
        }

        // The disc gives only its volume label, so each title comes from the OPL CFG database
        // when it knows the disc ID. That title is what an install writes to the PS2.
        var items = result.Items;
        if (!token.IsCancellationRequested)
        {
            Status = PageStatus.Busy("Looking up titles", "In OPL's list of game titles, by disc ID.");
            try
            {
                // Also on a worker thread: titles already cached never wait, so the whole list would hold the window.
                var scanned = items;
                items = await Task.Run(() => QueueTitleLookup.ApplyAsync(scanned, _titles, token));
            }
            catch (OperationCanceledException)
            {
                // Cancelled while looking up: the titles read from the discs stay.
            }

            if (generation != _generation)
            {
                return;
            }
        }

        // A disc already in the queue or on the target would only show as a duplicate that never installs.
        var (kept, leftOut) = DiscScanner.WithoutDuplicates(_scanned, items, OnTarget);
        var (named, unnamed) = Named(kept);
        _scanned.AddRange(named);
        Publish();
        var added = new List<string> { named.Count == 1 ? "Added 1 image" : "Added " + named.Count.ToString(CultureInfo.CurrentCulture) + " images" };
        var left = result.AlreadyQueued.Count + leftOut.Count;
        if (left > 0)
        {
            added.Add("left out " + left.ToString(CultureInfo.CurrentCulture) + " already in the queue or on " + (_targetDrive is { } drive ? drive.Letter : "the PS2"));
        }

        if (unnamed.Count > 0)
        {
            added.Add("left out " + unnamed.Count.ToString(CultureInfo.CurrentCulture) + " given no name");
        }

        var detail = string.Join(", ", added) + ".";
        Status = result.Cancelled ? PageStatus.Warn("Scan cancelled", detail) : QueueStatus(detail);
        _log.Add(Status.LogLine);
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

        foreach (var item in Items)
        {
            if (!string.IsNullOrWhiteSpace(item.Detail))
            {
                _log.Add(item.Detail);
            }
        }
    }

    // Asked once for every game over FAT32's 4 GB: split them for OPL (first), compress them as ZSO for OPL 1.2, prepare
    // the drive as exFAT, or leave them out. Returns the options with the answer, which the games' rows then show; null
    // for Cancel, or for Prepare the drive as exFAT, which opens Prepare for PS2.
    private InstallOptions? AskLarge(Loadout.Drives.DriveTarget drive, Loadout.Drives.DriveSetup setup, List<QueuePreviewItem> large, InstallOptions options)
    {
        if (Choose is not { } choose)
        {
            return options;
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
            (large.Count == 1 ? "A game is" : large.Count.ToString(CultureInfo.CurrentCulture) + " games are") + " over 4 GB",
            titles + (large.Count == 1 ? " is" : " are") + " larger than the 4 GB that " + drive.Name + " (" + drive.Letter + "), a FAT32 drive, holds in one file. "
                + (opl
                    ? "Every OPL plays a game split into 1 GB parts (USBExtreme); OPL 1.2 also plays one compressed as ZSO, when that brings it under 4 GB. NHDDL lists neither. "
                    : "NHDDL doesn't read split or compressed games. ")
                + "An exFAT drive holds them as they are, but preparing it erases the drive. The other games install either way.",
            "_Install",
            "Cancel",
            Items: choices,
            ChooseItem: true));
        if (pick is not { } chosen)
        {
            return null;
        }

        if (choices[chosen] == prepare)
        {
            PrepareDrive?.Invoke(drive);
            return null;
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
        return answered;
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
            DiscScanner.ApplyDuplicates(_scanned, OnTarget, _targetDrive is null ? _incomplete : _noneIncomplete).Select(LargeDetail),
            row => row.DetectedTitle);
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
        OnPropertyChanged(nameof(Summary));
    }

    private async Task InstallAsync()
    {
        if (_targetDrive is { } drive)
        {
            var ready = Items.Where(item => item.Status == QueueItemStatus.Ready).ToList();
            if (ready.Count > 0 && _install is null && TargetReady && _targetSetup is { } setup)
            {
                var options = Ticks.Options;
                var large = ready.Where(item => Loadout.Drives.DriveGameNames.TooLargeFor(drive.FileSystem, item.InstallBytes)).ToList();
                if (large.Count > 0 && Choose is not null)
                {
                    if (AskLarge(drive, setup, large, options) is not { } answered)
                    {
                        return;
                    }

                    // Games left out don't join the batch.
                    options = answered;
                    if (options.Large == LargeGames.LeaveOut)
                    {
                        ready = [.. ready.Except(large)];
                        if (ready.Count == 0)
                        {
                            Status = PageStatus.Warn("Nothing was installed", (large.Count == 1 ? "The game over 4 GB was" : "The games over 4 GB were") + " left out, as chosen.");
                            return;
                        }
                    }
                }

                await RunDriveInstallAsync(drive, setup, ready, options);
            }

            return;
        }

        var host = _hostFor().Trim();
        if (host.Length == 0)
        {
            Status = PageStatus.NoAddress;
            return;
        }

        var queue = Items.Where(item => item.Status == QueueItemStatus.Ready).ToList();
        if (queue.Count == 0 || _install is not null)
        {
            return;
        }

        await RunInstallAsync(host, queue, Ticks.Options, open: null, follow: null, CancellationToken.None);
    }

    /// <summary>
    /// Installs one game for Back up discs, with that page's own <paramref name="options"/> (artwork, memory cards, the
    /// install check), as a row of this queue. It waits for an install under way to end first, as Loadout Bay serves one
    /// connection at a time. <paramref name="open"/>, when given, gives the game's sectors instead of its file: a disc
    /// copy still being read. <paramref name="follow"/> gets its progress. Returns its result, or why it did not start.
    /// </summary>
    public async Task<(BayQueueResult? Result, string? NotStarted)> InstallNowAsync(
        QueuePreviewItem item,
        Func<QueuePreviewItem, Stream>? open,
        Action<BayInstallStatus?> follow,
        InstallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(follow);
        ArgumentNullException.ThrowIfNull(options);
        while (_install is not null)
        {
            // Null: waiting for the install under way.
            follow(null);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return (new BayQueueResult(item, BayInstallOutcome.Cancelled, item.DetectedTitle + " was cancelled before it started."), null);
            }
        }

        // With a drive picked, the game goes there, as the Install page's own games do.
        if (_targetDrive is { } drive)
        {
            return await InstallNowOnDriveAsync(drive, item, open, follow, options, cancellationToken);
        }

        var host = _hostFor().Trim();
        if (host.Length == 0)
        {
            return (null, "the PS2's address is not set in Settings");
        }

        // The disc's row replaces any other of it: the queue keeps one row per disc.
        _scanned.RemoveAll(row => !row.Installing && string.Equals(row.DiscId, item.DiscId, StringComparison.OrdinalIgnoreCase));
        _scanned.Add(item);
        Publish();
        try
        {
            var run = await RunInstallAsync(host, [item], options, open, follow, cancellationToken);
            return (run is { Results.Count: > 0 } ? run.Results[0] : null, run is null ? "it could not start" : null);
        }
        catch (Exception ex) when (ex is LoadoutBayException or IOException or OperationCanceledException or System.Net.Sockets.SocketException)
        {
            OnInstallFailed(ex);
            return ex is OperationCanceledException
                ? (new BayQueueResult(item, BayInstallOutcome.Cancelled, item.DetectedTitle + " was cancelled before it started."), null)
                : (null, ex is LoadoutBayException bay ? PageStatus.BayReason(bay) : UserFacingText.Describe(ex.Message));
        }
    }

    private async Task<(BayQueueResult? Result, string? NotStarted)> InstallNowOnDriveAsync(
        Loadout.Drives.DriveTarget drive,
        QueuePreviewItem item,
        Func<QueuePreviewItem, Stream>? open,
        Action<BayInstallStatus?> follow,
        InstallOptions options,
        CancellationToken cancellationToken)
    {
        var where = drive.Name + " (" + drive.Letter + ")";
        if (!TargetReady || _targetSetup is not { } setup)
        {
            return (null, drive.Problem is { } problem ? where + " can't be used: " + problem.TrimEnd('.') : "how the PS2 reads " + where + " isn't set: pick it on the Install page first");
        }

        _scanned.RemoveAll(row => !row.Installing && string.Equals(row.DiscId, item.DiscId, StringComparison.OrdinalIgnoreCase));
        _scanned.Add(item);
        Publish();
        if (Loadout.Drives.DriveGameNames.TooLargeFor(drive.FileSystem, item.InstallBytes) && Choose is not null)
        {
            if (AskLarge(drive, setup, [item], options) is not { } answered)
            {
                return (null, "it is over the 4 GB that " + where + " holds in one file, and was not split or compressed");
            }

            options = answered;
            if (options.Large == LargeGames.LeaveOut)
            {
                return (null, "it is over the 4 GB that " + where + " holds in one file, and was left out, as chosen");
            }
        }

        try
        {
            var results = await RunDriveInstallAsync(drive, setup, [item], options, open, follow, cancellationToken);
            return (results.Count > 0 ? results[0] : null, null);
        }
        catch (OperationCanceledException)
        {
            return (new BayQueueResult(item, BayInstallOutcome.Cancelled, item.DetectedTitle + " was cancelled before it started."), null);
        }
    }

    /// <summary>The drive an install under way writes to ("USBSTICK (X:)"), or null for none or the PS2.</summary>
    public string? InstallingTo => _installingTo;

    /// <summary>Where installs go now: the picked drive's name and letter, or "the PS2".</summary>
    public string TargetName => _targetDrive is { } drive ? drive.Name + " (" + drive.Letter + ")" : "the PS2";

    /// <summary>The short form for markers: the picked drive's letter, or "PS2".</summary>
    public string TargetShort => _targetDrive is { } drive ? drive.Letter : "PS2";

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

    private async Task<BayQueueRun?> RunInstallAsync(
        string host,
        List<QueuePreviewItem> queue,
        InstallOptions options,
        Func<QueuePreviewItem, Stream>? open,
        Action<BayInstallStatus?>? follow,
        CancellationToken cancellationToken)
    {
        if (_install is not null)
        {
            return null;
        }

        _install = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        BayQueueRun run;
        var reading = _spaceReading;
        OnPropertyChanged(nameof(IsInstalling));
        OnPropertyChanged(nameof(CanInstall));
        SetWorking();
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
            var cards = options.MemoryCards ? await PlanMemoryCardsAsync(host, queue, options.MemoryCardSize, _install.Token) : default;
            var artwork = options.SendArtwork ? _artworkCache : null;
            if (artwork is not null)
            {
                await DownloadArtworkAsync(queue, _install.Token);
            }

            // The install holds Loadout Bay's turn for its whole connection, games, checks and the list read back included.
            Status = PageStatus.Busy("Connecting to Loadout Bay", host);
            using (await TakeTurnAsync(_install.Token))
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
                    cancellationToken: _install.Token);
            }

            if (run.Library is not null)
            {
                await _onLibraryRead(run.Library);
            }

            Status = Finished(run.Results);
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

            _install.Dispose();
            _install = null;
            _batchBytes = [];
            _batchItems = [];
            _checkSkip?.Dispose();
            _checkSkip = null;
            CanSkipCheck = false;
            OnPropertyChanged(nameof(IsInstalling));
            OnPropertyChanged(nameof(CanInstall));
            SetWorking();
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
        Loadout.Drives.DriveTarget drive,
        Loadout.Drives.DriveSetup setup,
        List<QueuePreviewItem> queue,
        InstallOptions options,
        Func<QueuePreviewItem, Stream>? open = null,
        Action<BayInstallStatus?>? follow = null,
        CancellationToken cancellationToken = default)
    {
        _install = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        IReadOnlyList<BayQueueResult> results = [];
        var where = drive.Name + " (" + drive.Letter + ")";
        _installingTo = where;
        _batchItems = [.. queue];
        _batchBytes = [.. queue.Select(item => item.InstallBytes)];
        OnPropertyChanged(nameof(IsInstalling));
        OnPropertyChanged(nameof(CanInstall));
        SetWorking();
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
                await DownloadArtworkAsync(queue, _install.Token);
            }

            // Redump's list, when Loadout has it, names an NHDDL drive's games.
            var redump = await Task.Run(_redump, _install.Token);
            results = await Loadout.Drives.DriveInstaller.RunAsync(
                drive,
                setup,
                queue,
                options,
                artwork,
                redump,
                progress,
                new Progress<BayQueueResult>(result => ShowResult(result, reading: -1, onPs2: false)),
                open,
                checkSkip: _checkSkip,
                cancellationToken: _install.Token);

            // What Windows still holds of the folders' entries goes to the drive before it is called safe to remove.
            Status = PageStatus.Busy("Finishing on " + where, "Making sure everything is on the drive.");
            await Task.Run(() => Loadout.Drives.DriveFileWriter.Flush(drive.Root), CancellationToken.None);
            var finished = Finished(results, where);
            Status = finished with { Detail = "Done. You can remove " + where + ". " + finished.Detail, Eject = _targetDrive?.Key == drive.Key ? drive : null };
        }
        finally
        {
            foreach (var item in queue)
            {
                MarkInstalling(item, false);
            }

            _install.Dispose();
            _install = null;
            _installingTo = null;
            _batchBytes = [];
            _batchItems = [];
            _checkSkip?.Dispose();
            _checkSkip = null;
            CanSkipCheck = false;
            OnPropertyChanged(nameof(IsInstalling));
            OnPropertyChanged(nameof(CanInstall));
            SetWorking();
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
    /// <param name="onPs2">False for an install on a drive: the game is not then on the PS2.</param>
    private void ShowResult(BayQueueResult result, int reading, bool onPs2 = true)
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
            row = row with { InstalledFromQueue = true };
            (onPs2 ? _installed : _onDrive).TryAdd(row.DiscId, result.PartitionName);
        }
        else if (result.Outcome == BayInstallOutcome.TooLargeForFileSystem && _largeWays.TryGetValue(row.SourceFile, out var way) && way == LargeGames.Zso)
        {
            _tooLargeAsZso.Add(row.SourceFile);
        }
        else if (result.PartialCopyLeft && onPs2)
        {
            // Loadout Bay could not remove its partial copy, so the row says installing replaces it before the list is read again.
            _incomplete.TryAdd(row.DiscId, null);
        }

        _scanned[index] = row;
        Publish();
    }

    private async Task DownloadArtworkAsync(List<QueuePreviewItem> queue, CancellationToken cancellationToken)
    {
        for (var i = 0; i < queue.Count; i++)
        {
            if (DiscId.TryParse(queue[i].DiscId, out var discId))
            {
                Status = PageStatus.Busy(
                    "Downloading artwork",
                    string.Create(CultureInfo.CurrentCulture, $"{queue[i].DetectedTitle} ({i + 1} of {queue.Count})"),
                    i * 100.0 / queue.Count);
                await _artworkDownloader.CollectAsync(discId, cancellationToken);
            }
        }
    }

    // Reads which games already have a card before anything is copied, so the user decides about those
    // once. Keeping them is the answer unless the user chooses Replace and then confirms it; the cards replaced are then
    // backed up on this PC first (BackUp), by the PS2's console key, read over a connection of its own.
    private async Task<(MemoryCardRequest? Request, Func<string, byte[], CancellationToken, Task>? BackUp)> PlanMemoryCardsAsync(
        string host, IReadOnlyList<QueuePreviewItem> queue, int size, CancellationToken cancellationToken)
    {
        Status = PageStatus.Busy("Reading the memory cards on the PS2", "So that a card already there keeps its saves unless you choose otherwise.");
        IReadOnlyList<MemoryCardPlan> plans;
        using (await TakeTurnAsync(cancellationToken))
        {
            plans = await BayMemoryCards.PlanAsync(host, queue, cancellationToken: cancellationToken);
        }

        var there = plans.Where(plan => plan.State == MemoryCardState.CardThere).ToList();
        var replace = there.Count > 0
            && _confirm(KeepCardsQuestion(there, queue))
            && _confirm(ReplaceCardsQuestion(there, queue));
        if (there.Count > 0)
        {
            _log.Add(replace
                ? "The install replaces " + Cards(there.Count) + " already on the PS2 with empty ones."
                : "The install keeps " + Cards(there.Count) + " already on the PS2, with their saves.");
        }

        Func<string, byte[], CancellationToken, Task>? backUp = null;
        if (replace)
        {
            string? consoleKey;
            using (await TakeTurnAsync(cancellationToken))
            {
                consoleKey = await BayMemoryCards.ConsoleKeyAsync(host, cancellationToken: cancellationToken);
            }

            backUp = BackUpReplaced(consoleKey, plans, queue);
        }

        return (new MemoryCardRequest(size, plans, replace), backUp);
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
    private Func<string, byte[], CancellationToken, Task> BackUpReplaced(string? consoleKey, IReadOnlyList<MemoryCardPlan> plans, IReadOnlyList<QueuePreviewItem> queue)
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
            : new(there.Count.ToString(CultureInfo.CurrentCulture) + " games already have a memory card on the PS2",
                "The install can keep them, with the saves on them, for the games in the queue, or replace them with empty cards.",
                "_Replace with empty cards…",
                "_Keep cards and saves",
                Destructive: true,
                Items: CardList(there, queue));

    private static Question ReplaceCardsQuestion(List<MemoryCardPlan> there, IReadOnlyList<QueuePreviewItem> queue) =>
        new(there.Count == 1
                ? "Replace the memory card with an empty one?"
                : "Replace " + there.Count.ToString(CultureInfo.CurrentCulture) + " memory cards with empty ones?",
            Loadout.Cards.CardTexts.ReplaceWithEmptyBody(there.Count),
            there.Count == 1 ? "_Replace with an empty card" : "_Replace with empty cards",
            there.Count == 1 ? "_Keep it" : "_Keep them",
            QuestionKind.Warn,
            Destructive: true,
            Items: CardList(there, queue));

    private static List<string> CardList(IReadOnlyList<MemoryCardPlan> plans, IReadOnlyList<QueuePreviewItem> queue) =>
        plans.Select(plan => "VMC/" + plan.FileName + " (" + (queue.FirstOrDefault(item => item.DiscId == plan.DiscId)?.DetectedTitle ?? plan.DiscId) + ")").ToList();

    private static string Cards(int count) => count == 1 ? "1 memory card" : count.ToString(CultureInfo.CurrentCulture) + " memory cards";

    private void ShowProgress(BayQueueProgress step, TimeSpan elapsed)
    {
        ShowOutside(step);
        const double Megabyte = 1024 * 1024;
        const double Gigabyte = 1024 * Megabyte;
        if (step.Status.Checking)
        {
            var headline = string.Create(CultureInfo.CurrentCulture, $"Checking {step.Index + 1} of {step.Count}: {step.Item.DetectedTitle}");
            var reader = _installingTo is null ? "Loadout Bay reads it back" : "Reading it back from the drive";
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
                ? string.Create(CultureInfo.CurrentCulture, $" · {pace:0.0} MB/s · ") + Remaining(TimeSpan.FromSeconds((size - checkedBytes) / Megabyte / pace.Value)) + " left"
                : "";
            var checking = PageStatus.Busy(
                headline,
                string.Create(CultureInfo.CurrentCulture, $"{reader}: {checkedBytes / Gigabyte:0.00} of {size / Gigabyte:0.00} GB{left}"),
                checkedBytes * 100 / size);

            // The whole queue's line stays while a game is checked, so the panel keeps its height.
            Status = WholeQueue(step) is { } all ? checking with { Overall = all.Text, OverallPercent = all.Percent } : checking;
            return;
        }

        var written = (double)step.Status.WrittenBytes;
        var total = Math.Max((double)step.Status.TotalBytes, 1);
        var rate = InstallBatchMeter.SettledMegabytesPerSecond(written, elapsed);
        var speed = rate > 0
            ? string.Create(CultureInfo.CurrentCulture, $" · {rate:0.0} MB/s · ") + Remaining(TimeSpan.FromSeconds((total - written) / Megabyte / rate.Value)) + " left"
            : "";
        var busy = PageStatus.Busy(
            string.Create(CultureInfo.CurrentCulture, $"{(_installingTo is null ? "Installing" : "Writing")} {step.Index + 1} of {step.Count}: {step.Item.DetectedTitle}"),
            string.Create(CultureInfo.CurrentCulture, $"{written / Gigabyte:0.00} of {total / Gigabyte:0.00} GB{speed}"),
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
        return (string.Create(CultureInfo.CurrentCulture, $"All {_batchBytes.Length}: {done / Gigabyte:0.00} of {total / Gigabyte:0.00} GB"), done * 100 / total);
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
        var percent = step.Status.Checking ? checkedPart : written;
        Activity = string.Create(
            CultureInfo.CurrentCulture,
            $"{(step.Status.Checking ? "Checking" : "Installing")} {step.Index + 1} of {step.Count} · {percent * 100:0}%");
    }

    private static string Remaining(TimeSpan time) =>
        time.TotalMinutes >= 1
            ? ((int)Math.Ceiling(time.TotalMinutes)).ToString(CultureInfo.CurrentCulture) + " min"
            : ((int)Math.Ceiling(time.TotalSeconds)).ToString(CultureInfo.CurrentCulture) + " s";

    // Ok when every game was installed, otherwise Warn with what became of the others: by name when it is one.
    private static PageStatus Finished(IReadOnlyList<BayQueueResult> results, string where = "the PS2")
    {
        var installed = results.Count(result => result.Outcome == BayInstallOutcome.Installed);
        var others = results.Where(result => result.Outcome != BayInstallOutcome.Installed).ToList();
        if (others.Count == 0)
        {
            var missing = results.Count(result => result.ArtworkMissing);
            return PageStatus.Ok(
                "Installed " + Games(installed),
                missing == 0
                    ? "The Logs page has each game's result."
                    : (installed == 1 ? "It has" : string.Create(CultureInfo.CurrentCulture, $"{missing} of them have")) + " no artwork on " + where + ". The Logs page says why.");
        }

        var headline = string.Create(CultureInfo.CurrentCulture, $"Installed {installed} of {Games(results.Count)}");
        return PageStatus.Warn(headline, others.Count == 1 ? others[0].Item.DetectedTitle + " " + Outcome(others[0].Outcome, where) + "." : NotInstalled(others, where));
    }

    private static string Games(int count) => count == 1 ? "1 game" : count.ToString(CultureInfo.CurrentCulture) + " games";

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
            return count == 0 ? "" : count.ToString(CultureInfo.CurrentCulture) + " " + label;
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
            : PageStatus.Error("Install failed", exception is LoadoutBayException bay ? PageStatus.BayReason(bay) : UserFacingText.Describe(exception.Message));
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
        Publish();
        Status = QueueStatus("Removed " + Games(removed) + " from the queue. Nothing was deleted on the PS2.");
        _log.Add(Status.Detail);
    }

    private void Cancel()
    {
        if (_install is not null)
        {
            _install.Cancel();
            Status = PageStatus.Busy("Cancelling", _installingTo is null
                ? "Loadout Bay removes the part of the game it has copied."
                : "What was written of the game is deleted.");
            return;
        }

        _scan?.Cancel();
        Status = PageStatus.Busy("Cancelling", "The images scanned so far stay in the queue.");
    }

    private void OnScanFailed(Exception exception)
    {
        Status = PageStatus.Error("Scan failed", UserFacingText.Describe(exception.Message));
        _log.Add(Status.LogLine);
    }
}
