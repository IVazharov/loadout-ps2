using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Threading;
using Loadout.App.Controls;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Discs;
using Loadout.Images;
using Loadout.Metadata;

namespace Loadout.App;

/// <summary>
/// A disc in a drive, as the page offers it. With <paramref name="NeedsName"/> its title is only its disc ID (nothing gave a
/// name), and the user is asked for one before it is backed up.
/// </summary>
public sealed record DriveDisc(DiscInDrive Disc, string Title, bool NeedsName = false)
{
    /// <summary>The title and the disc ID, such as "Shrek 2 (SLUS-20745)"; the ID alone when that is the title.</summary>
    public string TitleAndId => Disc.Identity?.DiscId?.Canonical is { } id && !string.Equals(id, Title, StringComparison.Ordinal)
        ? $"{Title} ({id})"
        : Title;

    public string Label => $"{TitleAndId} in {Disc.Drive}";

    // What a screen reader says for the item in the disc chooser, which shows the label too.
    public override string ToString() => Label;
}

/// <summary>One item of the disc map's legend. Its amount changes in place, so the legend doesn't move as it counts.</summary>
public sealed class DiscMapLegendItem(DiscMapShade shade, System.Windows.Media.Brush brush, string label) : ObservableObject
{
    private string _amount = string.Empty;

    public DiscMapShade Shade { get; } = shade;

    public System.Windows.Media.Brush Brush { get; } = brush;

    public string Label { get; } = label;

    public string Amount
    {
        get => _amount;
        set => SetField(ref _amount, value);
    }
}

/// <summary>What a notice from Back up discs is about.</summary>
public enum BackupNoticeKind
{
    /// <summary>A disc is backed up, with its result.</summary>
    BackedUp,

    /// <summary>Little has been read for a while: cleaning the disc is likely to help.</summary>
    NeedsCleaning,

    /// <summary>The copy stopped by itself, on an error.</summary>
    Stopped,
}

/// <summary>News from Back up discs for the user who may be in another window: a Windows notification, or a sound.</summary>
public sealed record BackupNotice(BackupNoticeKind Kind, string Title, string Text);

/// <summary>One backed-up disc in the page's list.</summary>
public sealed class BackupRow(DiscBackup backup, bool onPs2) : ObservableObject
{
    private string? _activity;
    private DiscBackup _backup = backup;

    public DiscBackup Backup => _backup;

    /// <summary>The copy as it is after a conversion, or a check that may have renamed it: the row says so, and stays where it is, picked or not.</summary>
    public void Update(DiscBackup backup)
    {
        _backup = backup ?? throw new ArgumentNullException(nameof(backup));
        OnPropertyChanged(nameof(Backup));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(SizeLabel));
        OnPropertyChanged(nameof(FormatLabel));
        OnPropertyChanged(nameof(DateLabel));
        OnPropertyChanged(nameof(Result));
        OnPropertyChanged(nameof(ResultLabel));
    }

    public bool OnPs2 { get; } = onPs2;

    public string Name => Backup.Files.Name;

    /// <summary>What the copy takes on its drive.</summary>
    public string SizeLabel => BackupViewModel.Size(Backup.BytesOnDisk > 0 ? Backup.BytesOnDisk : Backup.Bytes);

    /// <summary>How the copy is kept: CHD, ISO or bin/cue.</summary>
    public string FormatLabel => Backup.Format switch
    {
        DiscBackupFormat.Chd => CopyFormats.Chd,
        DiscBackupFormat.BinCue => CopyFormats.BinCue,
        _ => CopyFormats.Iso,
    };

    public string DateLabel => Backup.ModifiedUtc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    public DiscBackupResult Result => Backup.Result;

    /// <summary>The copy being compressed, or waiting to be: said in place of its result until that is done.</summary>
    public string? Activity
    {
        get => _activity;
        set
        {
            if (SetField(ref _activity, value))
            {
                OnPropertyChanged(nameof(ResultLabel));
            }
        }
    }

    public string ResultLabel => _activity ?? Backup.Result switch
    {
        DiscBackupResult.MatchesRedump => "Matches Redump",
        DiscBackupResult.DoesNotMatchRedump => "Doesn't match",
        DiscBackupResult.NotInRedump => "Not in Redump",
        DiscBackupResult.NotCheckedYet => "Not checked yet",
        _ when Backup.ImageGone => "Not copied: file gone",
        _ => string.Create(CultureInfo.InvariantCulture, $"Incomplete, {Math.Floor(100.0 * Backup.ReadSectors / Math.Max(1, Backup.Sectors)):0}%"),
    };

    public string OnPs2Label => OnPs2 ? "Yes" : "";

    public override string ToString() => Name + ", " + FormatLabel + ", " + ResultLabel;
}

/// <summary>
/// Back up discs: copies an original PS2 disc from a PC drive to an image checked against Redump, so the games are kept on
/// the PC. A copy goes on until it is complete or stopped, and can be resumed after cleaning the disc or in another drive.
/// </summary>
public sealed partial class BackupViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(2);

    // A drive that refuses even the disc's first sectors, as one does for a while after a failed read, is left idle this
    // long before it is tried again: reading it sooner keeps it from coming back.
    private static readonly TimeSpan LookAgainAfter = TimeSpan.FromSeconds(30);

    private readonly IDiscDrives _drives;
    private readonly OperationLog _log;
    private readonly SettingsViewModel _settings;
    private readonly IDiscTitleCatalog _titles;
    private readonly RedumpDatCache _redump;
    private readonly InstallViewModel _installer;
    private readonly List<Ps2Install> _ps2 = [];

    // Where Also install puts the disc being copied: what the target picker named as its copy began, or as the tick was set meanwhile.
    private Loadout.Drives.InstallTarget? _alsoTo;

    // The line that says so while the disc is only installed once it is copied; empty when none does.
    private string _alsoLine = string.Empty;

    // The folder the disc being backed up is copied into.
    private string _writingTo = string.Empty;

    // The name of the copy being made, or made last.
    private string _copyName = string.Empty;

    // What the page warned of and nobody has done anything about yet, the last one last; and the last backup's news, whatever it was, which its
    // compressing adds to.
    private readonly List<DiscNews> _warnings = [];
    private DiscNews? _backedUp;
    private readonly Func<Question, bool> _confirm;
    private readonly Func<Question, int?> _choose;
    private readonly GameNamer _namer;

    // The copies picked in the list: Delete takes them all, the other buttons need exactly one.
    private IReadOnlyList<BackupRow> _picked = [];

    // The earlier copy that Back up again replaces once the new one is complete; null to keep both.
    private DiscBackup? _replacing;
    private readonly Func<IReadOnlyCollection<string>> _installedDiscIds;
    private readonly DispatcherTimer _poll;
    private readonly DispatcherTimer _tick;
    private readonly Dictionary<string, string> _fingerprints = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _reportGate = new();
    private readonly List<string> _report = [];
    private bool _looking;

    // What the page says while a disc put in is read or looked up, where it would ask for one; null while none is.
    private PageStatus? _looksAt;
    private readonly Dictionary<string, DateTime> _lookAgain = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _run;
    private Task? _copyRun;
    private (DiscBackupFiles Files, DriveDisc Disc, DateTime Started)? _current;
    private bool _closed;
    private bool _cleanAfterStop;
    private bool _resumeCleaned;
    private IReadOnlyList<double> _resumeRings = [];

    // A backup folder was chosen on a drive being prepared or ejected: what waits there to be converted goes on once that is over.
    private bool _resumeWaits;
    private (DiscIdentity Identity, string Drive, string Title)? _cleaning;

    // The complete copy being read back and checked: its files are neither converted nor deleted until that is done.
    private (DiscBackupFiles Files, string Title)? _checking;
    private IReadOnlyList<double> _troubleRings = [];
    private AutoPlayBlocker? _autoPlay;
    private DriveDisc? _selected;
    private PageStatus _status = InsertDisc;
    private string _statusLine = string.Empty;
    private string _summary = string.Empty;
    private bool _working;
    private bool _keepGoing;
    private DiscMapView _map = DiscMapView.Empty;
    private DiscCopyStatus? _copy;
    private DateTime _restUntil;
    private DiscBackup? _sameDisc;
    private BackupRow? _selectedBackup;
    private IsoFileList? _files;
    private string? _filesFrom;
    private DateTime _filesTried;
    private bool _alsoInstall;

    // True while the tick at Also install is From a disc…'s and not the person's (ToInstall), and whether a copy has begun since.
    private bool _fromInstall;
    private bool _copiedSince;
    private bool _endsWithCopy;
    private string _installLine = string.Empty;
    private Loadout.Drives.DriveTarget? _installEject;
    private TaskbarItemProgressState _taskbarState;
    private double _taskbarProgress;
    private string? _detailsReport;
    private bool _stallTold;
    private Ps2Install? _following;

    // Copies in line to be converted (to a chd, or back to an iso or a CD's bin and cue), and the one being converted: one
    // at a time, beside any copy being made. Copies marked to be converted that wait for a press (the setting to go on at
    // start is off) say so too.
    private readonly List<Conversion> _conversions = [];
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private HashSet<string> _markedToChd = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _markedToImage = new(StringComparer.OrdinalIgnoreCase);
    private Conversion? _converting;

    // What the row of a copy says that is compressed or converted, while an install still reads what it was made from.
    private const string CompressedWaits = "Compressed; waits for the install";
    private const string ConvertedWaits = "Converted; waits for the install";

    // The copy at work is compressed or converted already: what it was made from is still read by an install, and goes after it.
    private bool IsConverted => _convertingText is CompressedWaits or ConvertedWaits;
    private string _convertingText = string.Empty;
    private CancellationTokenSource? _convertStop;
    private Task? _convertRun;
    private Task? _convertCore;

    public BackupViewModel(
        IDiscDrives drives,
        OperationLog log,
        SettingsViewModel settings,
        IDiscTitleCatalog titles,
        RedumpDatCache redump,
        InstallViewModel installer,
        Func<Question, bool> confirm,
        Func<Question, int?> choose,
        GameNamer namer,
        Func<IReadOnlyCollection<string>> installedDiscIds,
        InstallTicks ticks,
        CopyFormats formats)
    {
        Ticks = ticks ?? throw new ArgumentNullException(nameof(ticks));
        Formats = formats ?? throw new ArgumentNullException(nameof(formats));
        _drives = drives ?? throw new ArgumentNullException(nameof(drives));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _titles = titles ?? throw new ArgumentNullException(nameof(titles));
        _redump = redump ?? throw new ArgumentNullException(nameof(redump));
        _installer = installer ?? throw new ArgumentNullException(nameof(installer));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _choose = choose ?? throw new ArgumentNullException(nameof(choose));
        _namer = namer ?? throw new ArgumentNullException(nameof(namer));
        _installedDiscIds = installedDiscIds ?? throw new ArgumentNullException(nameof(installedDiscIds));
        BackUpCommand = new AsyncRelayCommand(BackUpAsync, Fail);
        BackUpAgainCommand = new AsyncRelayCommand(() => BackUpAsync(again: true), Fail);
        StopCommand = new RelayCommand(Stop);
        PauseToCleanCommand = new RelayCommand(PauseToClean);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        ShowInFolderCommand = new RelayCommand(OpenFolder);
        DeleteCommand = new RelayCommand(DeletePicked);
        ShowReportCommand = new RelayCommand(ShowReport);
        InstallBackupCommand = new RelayCommand(InstallSelected);
        ConvertToChdCommand = new RelayCommand(() => ConvertPicked(toChd: true));
        ConvertToImageCommand = new RelayCommand(() => ConvertPicked(toChd: false));
        DetailsCommand = new RelayCommand(ShowDetails);
        SaveReportCommand = new RelayCommand(SaveReport);
        CancelInstallCommand = new RelayCommand(CancelInstalls);
        SkipCheckCommand = new RelayCommand(() => _installer.SkipCheck());
        _installer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InstallViewModel.TargetName))
            {
                TargetChanged();
            }
        };
        Describe = DescribeSectors;
        _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = PollEvery };
        _poll.Tick += (_, _) => _ = PollAsync();
        _tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => UpdateStatusLine();
        _settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.BackupFolder))
            {
                RefreshList();
                ResumeConversions();
            }
        };

        // Keeping DVDs or CDs another way offers to convert the copies already kept the other way.
        Formats.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(CopyFormats.DvdFormat) or nameof(CopyFormats.CdFormat))
            {
                var cd = e.PropertyName == nameof(CopyFormats.CdFormat);
                OnPropertyChanged(nameof(KeptLine));
                OnPropertyChanged(nameof(ChangeKeptName));
                _dispatcher.InvokeAsync(() => OfferToConvert(cd), DispatcherPriority.Background);
            }
        };
        Ticks.PropertyChanged += (_, _) =>
        {
            foreach (var name in new[] { nameof(AddsLine), nameof(AddsNarrowLine), nameof(AddsNarrowTip), nameof(ChangeAddsName), nameof(CardChoice), nameof(CardsItem) })
            {
                OnPropertyChanged(name);
            }
        };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AlsoInstall) or nameof(CanInstallBackup) or nameof(IsInstalling))
            {
                OnPropertyChanged(nameof(ShowsAdds));
            }
        };
        RefreshList();
        ResumeConversions();
        _poll.Start();
        _ = PollAsync();
    }

    public ICommand BackUpCommand { get; }

    public ICommand BackUpAgainCommand { get; }

    public ICommand StopCommand { get; }

    /// <summary>Stops the copy, opens the tray and waits for the same disc, cleaned; the copy then goes on in big pieces.</summary>
    public ICommand PauseToCleanCommand { get; }

    /// <summary>While a copy reads: it can pause for cleaning.</summary>
    public bool CanPauseToClean => _copyRun is not null && _cleaning is null;

    /// <summary>During the cleaning pause: where the missing sectors are, in mm from the centre, circled on the disc picture.</summary>
    public IReadOnlyList<double> TroubleRings
    {
        get => _troubleRings;
        private set => SetField(ref _troubleRings, value);
    }

    public ICommand OpenFolderCommand { get; }

    /// <summary>Opens Explorer on the backup folder with the picked copies' files picked: a chd, an iso, or a CD's bin and cue.</summary>
    public ICommand ShowInFolderCommand { get; }

    /// <summary>A copy is picked in the list, so Show in folder has a file to show.</summary>
    public bool CanShowInFolder => _picked.Count > 0;

    public ICommand ShowReportCommand { get; }

    /// <summary>A disc backed up, one that needs cleaning, a copy stopped on an error: for a notification when Loadout isn't in front.</summary>
    public event EventHandler<BackupNotice>? Notice;

    /// <summary>
    /// The taskbar button: green progress while a copy reads, yellow when it needs the user (little read, or waiting for the
    /// cleaned disc), red when it stopped on an error, nothing otherwise.
    /// </summary>
    public TaskbarItemProgressState TaskbarState
    {
        get => _taskbarState;
        private set => SetField(ref _taskbarState, value);
    }

    /// <summary>How much of the disc is in the copy, 0 to 1, for the taskbar button.</summary>
    public double TaskbarProgress
    {
        get => _taskbarProgress;
        private set => SetField(ref _taskbarProgress, value);
    }

    /// <summary>Opens the report of the copy that just ended, from the Details link in the status.</summary>
    public ICommand DetailsCommand { get; }

    /// <summary>A copy has just ended (finished, stopped, or on an error) and its report can be opened; not beside the news of an install, which may be of another copy.</summary>
    public bool HasDetails => _detailsReport is not null && !SaysNotInstalled;

    // The status is that an install failed.
    private bool SaysNotInstalled => _warnings.Exists(news => news.Kind == DiscNewsKind.Install && news.Status == _status);

    /// <summary>Saves a copy of the picked backup's report where the user chooses, for a problem report.</summary>
    public ICommand SaveReportCommand { get; }

    /// <summary>A backup is picked in the list, so its report can be shown or saved.</summary>
    public bool CanSaveReport => Single is not null;

    /// <summary>Sends the copies picked in the list to the Recycle Bin, after one question.</summary>
    public ICommand DeleteCommand { get; }

    /// <summary>One copy or more is picked in the list, so Delete has something to take.</summary>
    public bool CanDelete => _picked.Count > 0;

    // The one copy picked in the list, or null when none or several are.
    private BackupRow? Single => _picked.Count == 1 ? _picked[0] : null;

    /// <summary>Installs the backups picked in the list on the PS2, one after another, with this page's ticks.</summary>
    public ICommand InstallBackupCommand { get; }

    /// <summary>This page's own install ticks (artwork, memory cards), for every install it starts.</summary>
    public InstallTicks Ticks { get; }

    /// <summary>How this page keeps its copies: a DVD as a chd or an iso, a CD as a bin and cue or a chd.</summary>
    public CopyFormats Formats { get; }

    /// <summary>How new copies are kept, in the line under the buttons (<see cref="BackupTexts.Kept"/>).</summary>
    public string KeptLine => BackupTexts.Kept(Formats.ChdFor(cd: false), Formats.ChdFor(cd: true));

    public string ChangeKeptName => BackupTexts.ChangeKept(Formats.ChdFor(cd: false), Formats.ChdFor(cd: true));

    /// <summary>
    /// True while something here installs or could: Also install is ticked, a finished copy is selected, or an install from this page runs or
    /// waits. What it adds then stands in that line, beside the copies, so its coming moves nothing.
    /// </summary>
    public bool ShowsAdds => AlsoInstall || HasWholeCopy || IsInstalling;

    /// <summary>What an install from this page adds to the game (<see cref="BackupTexts.Adds"/>).</summary>
    public string AddsLine => BackupTexts.Adds(Ticks.Options);

    /// <summary>The same where the window is too narrow for it; its tooltip has the whole.</summary>
    public string AddsNarrowLine => BackupTexts.Adds(Ticks.Options, narrow: true);

    public string AddsNarrowTip => AddsLine + ". " + AddsTip;

    public string ChangeAddsName => BackupTexts.ChangeAdds(Ticks.Options);

    public string AddsTip => BackupTexts.AddsTip(InstallLabel.Replace("_", "", StringComparison.Ordinal));

    /// <summary>The menu's memory card: the tick and its size as one choice, 0 for none.</summary>
    public int CardChoice
    {
        get => Ticks.CreateMemoryCards ? Ticks.MemoryCardSize : 0;
        set
        {
            if (value > 0)
            {
                Ticks.MemoryCardSize = value;
            }

            Ticks.CreateMemoryCards = value > 0;
        }
    }

    public string CardsItem => BackupTexts.CardsItem(Ticks.Options);

    /// <summary>What Install says of a memory card for each game, and of the check, where the target picker points.</summary>
    public string CardsTip => _installer.CardsTip;

    public string CheckTip => _installer.CheckTip;

    /// <summary>Compresses the copies picked in the list to chds; once each reads back the same, its iso or bin goes to the Recycle Bin.</summary>
    public ICommand ConvertToChdCommand { get; }

    /// <summary>
    /// Converts the copies picked in the list back to the isos, or a CD's bin and cue, they were made from; once each reads
    /// back the same, its chd goes to the Recycle Bin.
    /// </summary>
    public ICommand ConvertToImageCommand { get; }

    /// <summary>A complete copy kept as an iso or a bin and cue is picked, and it isn't being made or converted.</summary>
    public bool CanConvertToChd => CanConvert(toChd: true);

    /// <summary>A complete copy kept as a chd is picked, and it isn't being made or converted.</summary>
    public bool CanConvertToImage => CanConvert(toChd: false);

    /// <summary>More ▾ is on while anything in its menu is: a copy's report, or a conversion of those selected.</summary>
    public bool HasMore => CanSaveReport || CanConvertToChd || CanConvertToImage;

    /// <summary>Why it is off; null while it is on, as a tooltip would cover the menu.</summary>
    public string? MoreTip => HasMore ? null : _picked.Count == 0 ? "Select a copy in the list first." : "A report is of one copy, and none of these can be converted now.";

    private bool CanConvert(bool toChd) =>
        _picked.Count > 0 && DiscBackupConversionPlan.For(_picked.Select(r => r.Backup), toChd, Busy).Convert.Count > 0;

    /// <summary>Cancels the installs on the PS2 this page started; Loadout Bay removes what it had of them.</summary>
    public ICommand CancelInstallCommand { get; }

    /// <summary>A complete backup is picked in the list, so it can go to the PS2.</summary>
    public bool CanInstallBackup => HasWholeCopy && !LeavesPs2();

    private bool HasWholeCopy => _picked.Any(r => r.Result != DiscBackupResult.Incomplete);

    /// <summary>Where this page's installs go, as the target picker says: "on the PS2", or "on USBSTICK (X:)".</summary>
    private string OnTarget => "on " + _installer.TargetName;

    /// <summary>The Also install tick, which follows the target picker.</summary>
    public string AlsoInstallLabel => _installer.TargetDrive is { } drive ? "Also _install to " + drive.Letter : "Also _install on PS2";

    public string AlsoInstallTip => "Installs each disc " + OnTarget + " as it is copied, with what INSTALLS below says. If the disc has a weak area, the finished copy is installed instead.";

    /// <summary>The Install button and menu item, which follow the target picker.</summary>
    public string InstallLabel => _installer.TargetDrive is { } drive ? "I_nstall to " + drive.Letter : "I_nstall on PS2";

    public string InstallTip => "Installs the selected copies " + OnTarget + ", one after another, with what INSTALLS above says.";

    public string SkipCheckTip => "Stops reading the game back and keeps it on " + (_ps2.FirstOrDefault()?.Where ?? _installer.TargetName) + ", installed but not checked. Cancel install removes it instead.";

    /// <summary>The list's column of what is already on the target.</summary>
    public string OnTargetHeader => _installer.TargetDrive is { } drive ? "On " + drive.Letter : "On PS2";

    private void TargetChanged()
    {
        foreach (var name in new[] { nameof(AlsoInstallLabel), nameof(AlsoInstallTip), nameof(InstallLabel), nameof(InstallTip), nameof(SkipCheckTip), nameof(OnTargetHeader), nameof(AddsTip), nameof(AddsNarrowTip), nameof(CardsTip), nameof(CheckTip) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>An install that this page started is under way, or waits for its turn, on the PS2 or a drive.</summary>
    public bool IsInstalling => _ps2.Count > 0;

    /// <summary>One of them goes to the PS2.</summary>
    public bool IsInstallingOnPs2 => _ps2.Any(install => !install.ToDrive);

    /// <summary>
    /// The disc being copied, or whose cleaning the page waits for, is installed on the PS2 once it is copied: no other PS2 is picked until then.
    /// </summary>
    public bool InstallsNextOnPs2 => (_working || _cleaning is not null) && _alsoInstall && _alsoTo is { Drive: null };

    /// <summary>The folders this page writes to: the copy's, and those of the copies being compressed or converted and waiting for it.</summary>
    public IReadOnlyList<string> Writes =>
    [
        .. _working ? [_writingTo] : Array.Empty<string>(),
        .. _converting is { } job ? [job.Files.Folder, .. _conversions.Select(waiting => waiting.Files.Folder)] : Array.Empty<string>(),
    ];

    /// <summary>What this page does with copies, as "Loadout is …" goes on: backing one up or checking it, and compressing or converting others.</summary>
    public IReadOnlyList<string> RunningWork =>
    [
        .. _cleaning is not null ? ["waiting for a cleaned disc on Back up discs, where Stop ends it"]
            : _working ? ["backing up a disc"]
            : Array.Empty<string>(),
        .. _converting is { } job ? [(IsConverted ? "waiting for an install to be done with " : job.ToChd ? "compressing " : "converting ") + job.Files.Name] : Array.Empty<string>(),
    ];

    /// <summary>The backup that closing Loadout would stop, said for the question before it closes; null when none runs.</summary>
    public string? RunningBackup
    {
        get
        {
            var backup = _working && _current is { } current
                ? $"A backup of {current.Disc.Title} is running. Closing stops it, and Resume this disc goes on from there next time."
                : _cleaning is { } cleaning
                    ? $"The backup of {cleaning.Title} waits for the cleaned disc. Closing stops it, and Resume this disc goes on from there next time."
                    : _checking is { } check
                        ? $"The finished copy of {check.Title} is being checked. Closing stops the check: the copy stays, not checked against Redump."
                        : null;
            var waiting = _conversions.Count;
            var converting = _converting is not { } job ? null
                : IsConverted && waiting == 0
                    ? $"{job.Files.Name} is {BackupTexts.Still(job.ToChd, waits: true)}. "
                        + BackupTexts.ClosingKeeps(!job.ToChd ? "CHD" : job.Files.IsCd ? "BIN and CUE" : "ISO", _settings.ResumeConversions)
                : $"{job.Files.Name} is {(IsConverted ? BackupTexts.Still(job.ToChd, waits: true) : job.ToChd ? "being compressed" : "being converted")}"
                    + (waiting == 0 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $", and {waiting} more {(waiting == 1 ? "copy waits" : "copies wait")}"))
                    + (_settings.ResumeConversions
                        ? (waiting == 0 ? ". Closing stops that, and it starts again next time." : ". Closing stops them, and they go on next time.")
                        : (waiting == 0 ? ". Closing stops that; the copy stays as it is until you convert it." : ". Closing stops them; the copies stay as they are until you convert them."));
            return backup is null ? converting : converting is null ? backup : backup + " " + converting;
        }
    }

    /// <summary>
    /// When on, each disc is installed on the PS2 as it is copied, with this page's own ticks; when the copy meets a
    /// weak area, that install is cancelled and the finished copy is installed instead. Off at each start of Loadout, and
    /// kept from disc to disc.
    /// </summary>
    public bool AlsoInstall
    {
        get => _alsoInstall;
        set
        {
            _fromInstall = false;
            if (SetField(ref _alsoInstall, value))
            {
                LogAlsoInstall();
                SayBackedUp();
                if (value)
                {
                    TakeAlsoTo();
                }
                else
                {
                    UnsayAlsoTo();
                    foreach (var install in _ps2.Where(i => i.ByTick).ToList())
                    {
                        Cancel(install);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Install's From a disc…: Also install is on for this visit, so that a plain backup later doesn't install a game nobody asked for. It goes
    /// off again as the page is left without a copy started (<see cref="Left"/>), or is opened in another way (<see cref="Opened"/>), at once or
    /// with the end of the copy that runs, unless the person changed the tick: then it is theirs. While a copy runs already, that one's tick stays as it is.
    /// </summary>
    public void ToInstall()
    {
        if (!_working && _cleaning is null && !_alsoInstall)
        {
            AlsoInstall = true;
            _fromInstall = true;
        }

        _copiedSince = _working;
        _endsWithCopy = false;
    }

    /// <summary>The page is left for another.</summary>
    public void Left()
    {
        if (!_copiedSince)
        {
            EndFromInstall();
        }
    }

    /// <summary>The page is opened, for From a disc… too, which ticks it again (<see cref="ToInstall"/>).</summary>
    public void Opened()
    {
        EndFromInstall();
        _endsWithCopy = _fromInstall;
    }

    // A copy has ended, however it did, and what is installed of it has begun.
    private void CopyOver()
    {
        if (_endsWithCopy)
        {
            EndFromInstall();
        }
    }

    // From a disc…'s tick goes, but not while the page works: its copy runs, waits for the cleaned disc or is checked. Not by AlsoInstall, which
    // cancels the installs that came by it.
    private void EndFromInstall()
    {
        if (!_fromInstall || _working)
        {
            return;
        }

        _fromInstall = false;
        SetField(ref _alsoInstall, false, nameof(AlsoInstall));
        LogAlsoInstall();
        SayBackedUp();
        UnsayAlsoTo();
    }

    private void LogAlsoInstall() =>
        _log.Add(_alsoInstall ? "Back up discs also installs each disc " + OnTarget + "." : "Back up discs no longer installs the discs " + OnTarget + ".");

    // The panel about a disc that is backed up already goes by the tick too.
    private void SayBackedUp()
    {
        if (Status.Headline == BackedUpAlready)
        {
            ShowReady();
        }
    }

    /// <summary>A second line under the status line: how far the install on the PS2 has got, or how it ended.</summary>
    public string InstallLine
    {
        get => _installLine;
        private set
        {
            if (SetField(ref _installLine, value))
            {
                OnPropertyChanged(nameof(HasInstallLine));
                OnPropertyChanged(nameof(HasPanel));
                InstallEject = null;
            }
        }
    }

    public bool HasInstallLine => _installLine.Length > 0;

    /// <summary>The drive the install line's "Eject X:" is for, after a disc was installed there; else null.</summary>
    public Loadout.Drives.DriveTarget? InstallEject
    {
        get => _installEject;
        private set
        {
            if (SetField(ref _installEject, value))
            {
                OnPropertyChanged(nameof(OffersInstallEject));
                OnPropertyChanged(nameof(InstallEjectLabel));
            }
        }
    }

    public bool OffersInstallEject => _installEject is not null;

    public string InstallEjectLabel => _installEject is { } drive ? "Eject " + drive.Letter : string.Empty;

    /// <summary>Drops the install line's Eject when another target is picked or the drive is gone.</summary>
    public void KeepEjectFor(Loadout.Drives.DriveTarget? picked)
    {
        if (_installEject is { } drive && (picked is null || !string.Equals(drive.Root, picked.Root, StringComparison.OrdinalIgnoreCase)))
        {
            InstallEject = null;
        }
    }

    /// <summary>The panel under the status shows the disc map, the install line, or both.</summary>
    public bool HasPanel => HasMap || HasInstallLine;

    /// <summary>The PS2 discs in the PC's drives; the page offers a choice when there are several.</summary>
    public ObservableCollection<DriveDisc> Discs { get; } = [];

    public bool HasSeveralDiscs => Discs.Count > 1;

    public DriveDisc? SelectedDisc
    {
        get => _selected;
        set
        {
            if (SetField(ref _selected, value))
            {
                if (!_working)
                {
                    Map = DiscMapView.Empty;
                    Legend.Clear();
                    MapShown();
                }

                UpdateSameDisc();
                ShowReady();
                OnPropertyChanged(nameof(CanBackUp));
            }
        }
    }

    public ObservableCollection<BackupRow> Backups { get; } = [];

    public BackupRow? SelectedBackup
    {
        get => _selectedBackup;
        set
        {
            if (SetField(ref _selectedBackup, value))
            {
                OnPropertyChanged(nameof(CanInstallBackup));
                OnPropertyChanged(nameof(CanSaveReport));
                OnMoreChanged();
            }
        }
    }

    public bool HasBackups => Backups.Count > 0;

    public PageStatus Status
    {
        get => _status;
        private set
        {
            // What was seen goes with the next news, not at the click that saw it: the list would move away under the mouse.
            if (value.Kind != StatusKind.Busy)
            {
                _warnings.RemoveAll(news => news.IsSeen);
            }

            SetField(ref _status, value);
            OnPropertyChanged(nameof(HasDetails));
            SayEarlier();
        }
    }

    private static PageStatus InsertDisc { get; } = PageStatus.Idle("Insert a PS2 disc", "Into a disc drive on this PC. Back up this disc copies it to a file here.");

    // The status with nothing else to say: never a wish for a disc while one is looked at.
    private PageStatus NoDisc => _looksAt ?? InsertDisc;

    /// <summary>
    /// The line under the status: the warnings behind it, of discs before, or of the disc being copied whose install failed. "Earlier: Shrek 2 doesn't
    /// match Redump · Ico wasn't installed"; empty without any.
    /// </summary>
    public string Earlier
    {
        get;
        private set
        {
            if (SetField(ref field, value))
            {
                OnPropertyChanged(nameof(HasEarlier));
            }
        }
    } = string.Empty;

    public bool HasEarlier => Earlier.Length > 0;

    /// <summary>What each of them said, with what to do.</summary>
    public string EarlierTip { get; private set => SetField(ref field, value); } = string.Empty;

    private void SayEarlier()
    {
        SayFoundLater();

        // Of a disc put in again the status says itself that its copy is doubtful.
        var again = _status.Headline == BackedUpAlready ? _sameDisc?.Files.Name : null;
        var behind = _warnings.Where(news => news.Status != _status && !(news.Kind == DiscNewsKind.Copy && again is not null && Same(news.Copy, again))).ToList();
        EarlierTip = string.Join("\n\n", behind.Select(news => news.Status.Headline + "\n" + news.Which + news.Status.Detail).Distinct());
        Earlier = behind.Count == 0 ? string.Empty : "Earlier: " + string.Join(" · ", behind.Select(news => news.Short).Distinct());
    }

    // A warning about a disc, in the place of an older one like it: the page's news, or, while it works on a disc, the line under that.
    private void Warn(DiscNews news)
    {
        _warnings.RemoveAll(old => old.Kind == news.Kind && Same(old.Copy, news.Copy));
        _warnings.Add(news);
        if (!_working && _cleaning is null)
        {
            Status = news.Status;
        }
        else
        {
            SayEarlier();
        }
    }

    /// <summary>The person does something in the list, or with what is picked there: what the page warned of is seen.</summary>
    internal void Seen()
    {
        foreach (var news in _warnings)
        {
            news.IsSeen = true;
        }
    }

    /// <summary>One plain line under the disc map about what the copy does now.</summary>
    public string StatusLine
    {
        get => _statusLine;
        private set => SetField(ref _statusLine, value);
    }

    /// <summary>The collection's totals in the page header.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetField(ref _summary, value);
    }

    public bool IsWorking
    {
        get => _working;
        private set
        {
            if (SetField(ref _working, value))
            {
                _copiedSince |= value;
                if (!value)
                {
                    _autoPlay?.Dispose();
                    _autoPlay = null;
                }

                OnPropertyChanged(nameof(CanBackUp));
                OnPropertyChanged(nameof(CanBackUpAgain));
                OnPropertyChanged(nameof(CanChooseDisc));
            }
        }
    }

    /// <summary>The disc can be chosen while no copy runs.</summary>
    public bool CanChooseDisc => !_working;

    public bool CanBackUp => !_working && _selected is not null && _sameDisc is not { Result: not DiscBackupResult.Incomplete };

    /// <summary>The disc in the drive is backed up already: offered instead of Back up this disc.</summary>
    public bool CanBackUpAgain => !_working && _selected is not null && _sameDisc is { Result: not DiscBackupResult.Incomplete };

    public string BackUpLabel => _sameDisc is { Result: DiscBackupResult.Incomplete, ImageGone: false } ? "_Resume this disc" : "_Back up this disc";

    /// <summary>When on, a finished disc comes out of the drive and the next PS2 disc put in starts by itself.</summary>
    public bool KeepGoing
    {
        get => _keepGoing;
        set
        {
            if (SetField(ref _keepGoing, value))
            {
                _log.Add(value ? "Back up discs keeps going: each PS2 disc put in is backed up." : "Back up discs no longer starts by itself.");
            }
        }
    }

    public DiscMapView Map
    {
        get => _map;
        private set => SetField(ref _map, value);
    }

    public bool HasMap => _map.Sectors > 0;

    public ObservableCollection<DiscMapLegendItem> Legend { get; } = [];

    /// <summary>The disc map's hover text for a stretch of sectors.</summary>
    public Func<long, long, string> Describe { get; }

    // Sizes count as Windows, Installed Games and Loadout Bay do: a GB is 1024 MB of 1024 KB.
    private const double Megabyte = 1L << 20;
    private const long Gigabyte = 1L << 30;

    /// <summary>A legend amount in a steady form: whole MB under 1 GB, two decimals of GB above.</summary>
    private static string LegendSize(long bytes) => bytes >= Gigabyte
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)Gigabyte:0.00} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / Megabyte:0} MB");

    public static string Size(long bytes) => bytes >= Gigabyte
        ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)Gigabyte:0.00} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{bytes / Megabyte:0.#} MB");

    /// <summary>
    /// Stops a copy under way and waits a little for it to save its map, then adds the run to the copy's report, so
    /// closing Loadout loses nothing: the copy goes on from there next time.
    /// </summary>
    public void Dispose()
    {
        _closed = true;
        _poll.Stop();
        _tick.Stop();
        _autoPlay?.Dispose();
        _autoPlay = null;
        if (_run is { } run && _copyRun is { } copy && _current is { } current)
        {
            run.Cancel();
            try
            {
                copy.Wait(TimeSpan.FromSeconds(15));
            }
            catch (AggregateException)
            {
                // Whatever stopped it, the map was saved after its last change.
            }

            WriteReport(current.Files, current.Disc, current.Started, "Stopped: Loadout was closed.");
        }

        // What was half written is removed at the next start; a conversion starts again then, from its mark.
        _convertStop?.Cancel();
        try
        {
            _convertCore?.Wait(TimeSpan.FromSeconds(10));
        }
        catch (AggregateException)
        {
        }
    }

    /// <summary>Reads the backup folder again: after a copy, or when the folder changed.</summary>
    public void RefreshList()
    {
        var folder = _settings.BackupFolder;
        var backups = folder.Length == 0 ? [] : DiscBackupLibrary.List(folder);
        var installed = new HashSet<string>(_installedDiscIds(), StringComparer.OrdinalIgnoreCase);
        var selected = _selectedBackup?.Name;
        Backups.Clear();
        foreach (var backup in backups)
        {
            Backups.Add(new BackupRow(backup, backup.Identity?.DiscId is { } id && installed.Contains(id.Canonical)));
        }

        SelectedBackup = Backups.FirstOrDefault(b => b.Name == selected);
        _markedToChd = Marked(backups, b => b.Files.ChdPending);
        _markedToImage = Marked(backups, b => b.Files.ImagePending);
        UpdateSummary();
        OnPropertyChanged(nameof(HasBackups));
        UpdateSameDisc();
        SayBackedUp();
        ForgetGone(folder);
        ShowConverting();
    }

    // What was said of a copy goes with it, as when it was deleted in File Explorer: no row is left to do something about it. Not why a backup stopped,
    // which may have left no copy, nor anything while the folder isn't there, as its drive may only be out.
    private void ForgetGone(string folder)
    {
        var gone = _warnings.FindAll(news => news.Status.Kind != StatusKind.Error && !Backups.Any(row => Same(row.Name, news.Copy)) && !(_working && Same(news.Copy, _copyName)));
        if (gone.Count == 0 || !Directory.Exists(folder))
        {
            return;
        }

        var ours = gone.Exists(news => news.Status == _status);
        _warnings.RemoveAll(gone.Contains);
        SayFoundLater();
        if (ours && !_working && _cleaning is null)
        {
            Status = _warnings.LastOrDefault(news => !news.IsSeen)?.Status ?? NoDisc;
            ShowReady();
        }
        else
        {
            SayEarlier();
        }
    }

    private static HashSet<string> Marked(IEnumerable<DiscBackup> backups, Func<DiscBackup, string> mark) =>
        new(backups.Where(b => File.Exists(mark(b))).Select(b => b.Files.Name), StringComparer.OrdinalIgnoreCase);

    // The collection's totals, from the list as it is.
    private void UpdateSummary()
    {
        var backups = Backups.Select(r => r.Backup).ToList();
        var verified = backups.Count(b => b.Result == DiscBackupResult.MatchesRedump);
        var incomplete = backups.Count(b => b.Result == DiscBackupResult.Incomplete);
        Summary = backups.Count == 0
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $"{backups.Count} DISC{(backups.Count == 1 ? "" : "S")} · {Size(backups.Sum(b => b.BytesOnDisk > 0 || b.ImageGone ? b.BytesOnDisk : b.Bytes)).ToUpperInvariant()}{(verified > 0 ? $" · {verified} VERIFIED" : "")}{(incomplete > 0 ? $" · {incomplete} INCOMPLETE" : "")}");
    }

    // One copy read again in place, after it was converted: the list, and what is picked in it, stays as it is.
    private void RefreshRow(DiscBackupFiles files)
    {
        if (Backups.FirstOrDefault(r => Same(r.Name, files.Name)) is { } row
            && DiscBackupLibrary.Read(files with { IsCd = false }) is { } backup)
        {
            row.Update(backup);
            UpdateSummary();
            OnPropertyChanged(nameof(CanInstallBackup));
        }
    }

    // Back up again's Replace, once the new copy is complete: the earlier copy goes to the Recycle Bin and the new one
    // takes its name. An earlier copy that matches Redump stays when the new one doesn't. Returns a sentence for the status.
    private string Replace(ref DiscBackup backup)
    {
        if (_replacing is not { } old || string.Equals(old.Files.Name, backup.Files.Name, StringComparison.OrdinalIgnoreCase))
        {
            _replacing = null;
            return string.Empty;
        }

        _replacing = null;

        // A copy being converted still has its job's files to remove, also while that waits for an install: the new copy may not
        // take its name until then.
        if (_converting is { } job && Same(job.Files.Name, old.Files.Name))
        {
            _log.Add($"Kept {old.Files.Name}, which is {BackupTexts.Still(job.ToChd, IsConverted)}, beside the new copy {backup.Files.Name}.");
            return " " + BackupTexts.KeptBoth(old.Files.Name, job.ToChd, IsConverted);
        }

        _conversions.RemoveAll(c => Same(c.Files.Name, old.Files.Name));
        if (old.Result == DiscBackupResult.MatchesRedump && backup.Result != DiscBackupResult.MatchesRedump)
        {
            _log.Add($"Kept {old.Files.Name}, which matches Redump, beside the new copy {backup.Files.Name}, which doesn't.");
            return $" {old.Files.Name} matches Redump and this copy doesn't, so both are kept.";
        }

        try
        {
            BackupRecycler.Recycle(old.Files);
            backup = backup with { Files = backup.Files.RenameTo(old.Files.Name) };
            var bin = BackupRecycler.HasRecycleBin(old.Files.Folder);
            _log.Add($"Replaced the earlier copy {old.Files.Name}: {(bin ? "it is in the Recycle Bin" : "it is deleted for good, as its drive has no Recycle Bin")}.");
            return bin ? " It replaced the earlier copy, which is in the Recycle Bin." : " It replaced the earlier copy, which is deleted for good: this drive has no Recycle Bin.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            var failed = DiscBackupReplaced.ReplaceFailed(old.Files, backup.Files, BackupRecycler.HasRecycleBin(old.Files.Folder), UserFacingText.FirstLine(ex.Message));
            _log.Add(old.Files.Name + ": " + failed);
            return " " + failed;
        }
    }

    private static string ResultWords(DiscBackupResult result) => result switch
    {
        DiscBackupResult.MatchesRedump => "it matches Redump",
        DiscBackupResult.DoesNotMatchRedump => "it doesn't match Redump",
        DiscBackupResult.NotInRedump => "Redump doesn't list it",
        DiscBackupResult.Incomplete => "incomplete",
        _ => "not checked against Redump yet",
    };

    /// <summary>The copies picked in the list, as the list says each time its picking changes.</summary>
    public void SetPicked(IReadOnlyList<BackupRow> picked)
    {
        _picked = picked ?? [];
        OnPropertyChanged(nameof(CanSaveReport));
        OnPropertyChanged(nameof(CanInstallBackup));
        OnPropertyChanged(nameof(CanDelete));
        OnPropertyChanged(nameof(CanShowInFolder));
        OnPropertyChanged(nameof(CanConvertToChd));
        OnPropertyChanged(nameof(CanConvertToImage));
        OnMoreChanged();
    }

    private void OnMoreChanged()
    {
        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(MoreTip));
    }

    // Delete: one question for all the picked copies, then their files go to the Recycle Bin. The copy being made is left.
    private void DeletePicked()
    {
        var rows = _picked.ToList();
        if (rows.Count == 0)
        {
            return;
        }

        Seen();
        if (_checking is { } check && rows.FirstOrDefault(r => Same(r.Name, check.Files.Name)) is { } inCheck)
        {
            Status = PageStatus.Warn(inCheck.Name + " is being checked", "It can be deleted once that is done, in a few minutes.");
            return;
        }

        var busy = _working && _current is { } current
            ? rows.FirstOrDefault(r => string.Equals(r.Name, current.Files.Name, StringComparison.OrdinalIgnoreCase))
            : null;
        if (busy is not null)
        {
            Status = PageStatus.Warn(busy.Name + " is being backed up", "Stop the copy first to delete it.");
            return;
        }

        var converting = _converting is { } job ? rows.FirstOrDefault(r => Same(r.Name, job.Files.Name)) : null;
        if (converting is not null && IsConverted)
        {
            Status = PageStatus.Warn(converting.Name + " waits for an install", $"It is {(_converting!.ToChd ? "compressed" : "converted")} already, and can be deleted once that install is done.");
            return;
        }

        if (converting is not null)
        {
            Status = PageStatus.Warn(converting.Name + (_converting!.ToChd ? " is being compressed" : " is being converted"), "It can be deleted once that is done, in a few minutes.");
            return;
        }

        var size = Size(rows.Sum(r => r.Backup.Bytes));
        var one = rows.Count == 1;
        var bin = BackupRecycler.HasRecycleBin(rows[0].Backup.Files.Folder);
        if (!_confirm(new Question(
            one ? "Delete " + rows[0].Name + "?" : string.Create(CultureInfo.InvariantCulture, $"Delete {rows.Count} copies?"),
            (one ? $"This {size} copy and its report, hashes and map" : string.Create(CultureInfo.InvariantCulture, $"These {rows.Count} copies ({size}) and their reports, hashes and maps"))
                + (bin
                    ? " go to the Recycle Bin, where you can restore them. Games on the PS2 are not touched."
                    : " are deleted for good: the backup folder's drive has no Recycle Bin. Games on the PS2 are not touched."),
            "_Delete",
            "Cancel",
            QuestionKind.Warn,
            Destructive: true,
            Items: one ? null : [.. rows.Select(r => r.Name)])))
        {
            return;
        }

        _conversions.RemoveAll(c => rows.Any(r => Same(r.Name, c.Files.Name)));
        var failed = new List<string>();
        foreach (var row in rows)
        {
            try
            {
                BackupRecycler.Recycle(row.Backup.Files);
                _log.Add($"Deleted the backup {row.Name}: {(bin ? "it is in the Recycle Bin" : "it is deleted for good, as its drive has no Recycle Bin")}.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                failed.Add(row.Name + ": " + ex.Message);
                _log.Add($"The backup {row.Name} could not be deleted: {ex.Message}");
            }
        }

        RefreshList();
        Status = failed.Count == 0
            ? PageStatus.Ok(one ? "Deleted " + rows[0].Name : string.Create(CultureInfo.InvariantCulture, $"Deleted {rows.Count} copies"), bin ? "In the Recycle Bin, if you want them back." : "Deleted for good: this drive has no Recycle Bin.")
            : PageStatus.Error(failed.Count == rows.Count ? "Nothing was deleted" : "Some copies were not deleted", string.Join(" ", failed));
    }

    // The copy that just ended is picked in the list, so its buttons (Show report, Install on PS2) act on it.
    private void SelectCopy(DiscBackupFiles files) =>
        SelectedBackup = Backups.FirstOrDefault(b => string.Equals(b.Name, files.Name, StringComparison.OrdinalIgnoreCase))
            ?? SelectedBackup;

    private void Fail(Exception ex)
    {
        IsWorking = false;
        var why = StoppedBecause(ex);
        SayStopped(_selected?.Title ?? _copyName, why);
        _log.Add($"Back up discs: {why} ({UserFacingText.FirstLine(ex.Message)})");
        TaskbarState = TaskbarItemProgressState.Error;
        Notify(BackupNoticeKind.Stopped, "The backup stopped", why);
    }

    // An install that failed of it has nothing left to install; the copy that goes on is installed as its disc's tick says then.
    private void SayStopped(string title, string why)
    {
        _warnings.RemoveAll(news => news.Kind == DiscNewsKind.Install && Same(news.Copy, _copyName));
        Warn(new DiscNews(DiscNewsKind.Copy, _copyName, PageStatus.Error("The backup stopped", why), "the backup of " + title + " stopped"));
    }

    // Why a copy stopped, in plain words, for the page and the notification; the log and the report keep Windows' own
    // message too. What was read is kept, so each one ends with how to go on.
    private string StoppedBecause(Exception ex)
    {
        const int DiskFull = unchecked((int)0x80070070);
        const int HandleDiskFull = unchecked((int)0x80070027);
        const int SharingViolation = unchecked((int)0x80070020);
        const int LockViolation = unchecked((int)0x80070021);
        const int NotReady = unchecked((int)0x80070015);
        const int NotConnected = unchecked((int)0x8007048F);
        const int FileTooLarge = unchecked((int)0x800700DF);
        const string GoOn = " What was read is kept: Resume this disc goes on from there.";
        var folder = _settings.BackupFolder;
        return ex switch
        {
            // Windows says that a FAT32 drive is full as a file there passes 4 GB. Going on there would stop again, so that isn't offered.
            IOException { HResult: DiskFull or HandleDiskFull or FileTooLarge } when _current is { } current
                && FormatOf(folder, CopyBytes(current.Disc)) is { } fileSystem && Loadout.Drives.DriveGameNames.TooLargeFor(fileSystem, CopyBytes(current.Disc)) =>
                BackupTexts.TooLargeForFat32(current.Disc.Title, Size(CopyBytes(current.Disc)), folder),
            IOException { HResult: DiskFull or HandleDiskFull or FileTooLarge } when _current is { } current && FormatOf(folder, CopyBytes(current.Disc)) is null =>
                BackupTexts.FullOrFat32(folder),
            UnauthorizedAccessException => $"Loadout may not write in the backup folder, {folder}. Check the folder's permissions, or choose another one in Settings.{GoOn}",
            IOException { HResult: DiskFull or HandleDiskFull } => $"The drive of the backup folder, {folder}, is full. Make room on it, or choose another folder in Settings.{GoOn}",
            IOException { HResult: SharingViolation or LockViolation } => $"Another program has a file of this copy open. Close it.{GoOn}",
            IOException { HResult: NotReady or NotConnected } => $"The disc drive stopped answering: was it unplugged? Plug it in again.{GoOn}",
            _ => UserFacingText.Describe(ex.Message) + GoOn,
        };
    }

    private void Notify(BackupNoticeKind kind, string title, string text) => Notice?.Invoke(this, new BackupNotice(kind, title, text));

    // The report of the copy that just ended, for the Details link; null hides the link.
    private void SetDetails(string? report)
    {
        _detailsReport = report;
        OnPropertyChanged(nameof(HasDetails));
    }

    // Looks at each drive cheaply, and reads a disc only when what Windows sees in the drive changed.
    private async Task PollAsync()
    {
        if (_looking)
        {
            return;
        }

        _looking = true;
        try
        {
            var busyDrive = _copyRun is not null ? _selected?.Disc.Drive : null;
            var now = DateTime.UtcNow;
            var due = _lookAgain.Where(p => p.Value <= now).Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var changes = await Task.Run(() =>
            {
                var found = new List<(string Drive, string Print, DiscInDrive? Disc)>();
                foreach (var drive in _drives.List())
                {
                    if (string.Equals(drive, busyDrive, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var print = _drives.Fingerprint(drive);
                    if (_fingerprints.TryGetValue(drive, out var was) && was == print && !due.Contains(drive))
                    {
                        continue;
                    }

                    // The drive may take its time to spin the disc up. One it couldn't read a moment ago is said to be tried again.
                    if (print.Length > 0)
                    {
                        _dispatcher.InvokeAsync(() =>
                        {
                            if (_status == InsertDisc)
                            {
                                SayLooksAt(Reading(drive));
                            }
                        });
                    }

                    found.Add((drive, print, print.Length == 0 ? null : _drives.Look(drive)));
                }

                return found;
            }).ConfigureAwait(true);

            if (changes.Count == 0)
            {
                SayLooksAt(null);
            }

            foreach (var (drive, print, disc) in changes)
            {
                _looksAt = null;
                _fingerprints[drive] = print;
                if (disc is { Identity: null })
                {
                    _lookAgain[drive] = DateTime.UtcNow + LookAgainAfter;
                }
                else
                {
                    _lookAgain.Remove(drive);
                }

                await ShowDiscAsync(drive, disc).ConfigureAwait(true);
            }
        }
        finally
        {
            _looking = false;
        }
    }

    private async Task ShowDiscAsync(string drive, DiscInDrive? disc)
    {
        if (_cleaning is { } cleaning && string.Equals(drive, cleaning.Drive, StringComparison.OrdinalIgnoreCase))
        {
            await DiscBackAfterCleaningAsync(cleaning, disc).ConfigureAwait(true);
            return;
        }

        var old = Discs.FirstOrDefault(d => string.Equals(d.Disc.Drive, drive, StringComparison.OrdinalIgnoreCase));
        if (old is not null && !(_working && old == _selected))
        {
            Discs.Remove(old);
        }

        if (disc is { IsPs2Game: true, Identity.DiscId: { } id } && await NameInDriveAsync(drive, disc, id, old).ConfigureAwait(true) is { } entry)
        {
            Discs.Add(entry);
            if (!_working)
            {
                // Without Keep going somebody has just been there with the disc. What was wrong with a copy stays all the same: that is for later.
                if (!_keepGoing)
                {
                    _warnings.RemoveAll(news => news.Kind == DiscNewsKind.Install);
                }

                SelectedDisc = entry;
            }

            if (_keepGoing && !_working && CanBackUp)
            {
                _log.Add($"Keep going: {entry.Title} was put in, so its backup starts.");
                await BackUpAsync(CancellationToken.None).ConfigureAwait(true);
            }
        }
        else if (!_working && (_selected is null || old == _selected))
        {
            SelectedDisc = Discs.FirstOrDefault();
        }

        OnPropertyChanged(nameof(HasSeveralDiscs));
        if (!_working && _selected is null)
        {
            Status = disc switch
            {
                { Identity: null } => PageStatus.Idle(
                    "The drive can't read the disc yet",
                    $"The drive in {drive} may still be spinning the disc up, or resting after a failed read. Loadout tries the disc again in half a minute."),
                { IsPs2Game: false } => PageStatus.Idle("This is not a PS2 game disc", $"The disc in {drive} has no PS2 game on it."),

                // The disc went, by Keep going's Eject or by hand: what was said of it stays until somebody does something about it.
                _ => _warnings.LastOrDefault(news => !news.IsSeen)?.Status ?? NoDisc,
            };
        }
    }

    private static PageStatus Reading(string drive) => PageStatus.Busy("Reading the disc in drive " + drive.TrimEnd(':'), "The drive may need a moment to spin it up.");

    // What a disc is looked at for, or, with null, that none is any more.
    private void SayLooksAt(PageStatus? at)
    {
        var said = _looksAt;
        _looksAt = at;
        if (!_working && _cleaning is null && _selected is null && !_closed && (at is not null || _status == said))
        {
            Status = NoDisc;
        }
    }

    // The disc as the page offers it, once its name is known. That may take two websites their time: the page says so, or offers another drive's disc
    // meanwhile, never the one before it in this drive. The drive is looked at in the wait and once more at the end, so that a name that comes late is
    // never put on another disc. Null when this one isn't in the drive any more: the next look sees what is.
    private async Task<DriveDisc?> NameInDriveAsync(string drive, DiscInDrive disc, DiscId id, DriveDisc? old)
    {
        using var look = new CancellationTokenSource();
        var naming = NameAsync(disc, id, look.Token);
        if (!naming.IsCompleted)
        {
            if (!_working && (_selected is null || old == _selected))
            {
                SelectedDisc = Discs.FirstOrDefault();
            }

            SayLooksAt(_looksAt);
            var print = _fingerprints.GetValueOrDefault(drive);
            for (var named = false; !named;)
            {
                named = await Task.WhenAny(naming, Task.Delay(PollEvery)).ConfigureAwait(true) == naming;
                var now = await Task.Run(() => _drives.Fingerprint(drive)).ConfigureAwait(true);
                if (now != print || _closed)
                {
                    await look.CancelAsync().ConfigureAwait(true);
                    _fingerprints.Remove(drive);
                    _looksAt = now.Length > 0 ? Reading(drive) : null;
                    return null;
                }
            }
        }

        _looksAt = null;
        return await naming.ConfigureAwait(true);
    }

    private async Task<DriveDisc> NameAsync(DiscInDrive disc, DiscId id, CancellationToken cancellationToken)
    {
        var asking = _titles.LookupAsync(id, cancellationToken);
        if (!asking.IsCompleted)
        {
            SayLooksAt(PageStatus.Busy(LooksUp, "In OPL's list of game titles, by disc ID."));
        }

        var lookup = await asking.ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        return string.IsNullOrWhiteSpace(lookup.Title) ? await UnlistedDiscAsync(disc, id, cancellationToken).ConfigureAwait(true) : new DriveDisc(disc, lookup.Title!);
    }

    private const string LooksUp = "Looking up the disc's title";

    // The disc under the name the user gave it, in the page's list and picked.
    private DriveDisc Rename(DriveDisc disc, string name)
    {
        var named = disc with { Title = name, NeedsName = false };
        var index = Discs.IndexOf(disc);
        if (index >= 0)
        {
            Discs[index] = named;
        }

        SelectedDisc = named;
        _log.Add($"{disc.Title} is named {name}, as given.");
        return named;
    }

    // A disc the title database doesn't know: Redump's name for the disc of its size, else its label, when either is a
    // name; else only its disc ID, and the user names it before it is backed up. Redump's list is the one kept for the
    // copy's check (downloaded first when there is none yet, for as long as the disc waits for it).
    private async Task<DriveDisc> UnlistedDiscAsync(DiscInDrive disc, DiscId id, CancellationToken cancellationToken)
    {
        var asking = _redump.GetSoonAsync(cancellationToken);
        if (!asking.IsCompleted)
        {
            SayLooksAt(PageStatus.Busy(
                LooksUp, string.Create(CultureInfo.InvariantCulture, $"In Redump's list of discs, by its size. That takes {WebsiteWait.ForAnswer.TotalSeconds:0} seconds at most.")));
        }

        var list = await asking.ConfigureAwait(true);
        _ = CheckWaitingAsync(list.Dat);
        var bytes = disc.Sectors * (disc.Media == DiscMedia.Cd ? 2352 : DiscSectors.Size);
        var name = GameNames.FirstName(GameNames.FromRedump(list.Dat, bytes), disc.VolumeLabel);
        return name is null ? new DriveDisc(disc, id.Canonical, NeedsName: true) : new DriveDisc(disc, name);
    }

    private void UpdateSameDisc()
    {
        var identity = _selected?.Disc.Identity;
        _sameDisc = identity is null ? null : DiscBackupLibrary.FindSameDisc(Backups.Select(b => b.Backup), identity);
        OnPropertyChanged(nameof(CanBackUp));
        OnPropertyChanged(nameof(CanBackUpAgain));
        OnPropertyChanged(nameof(BackUpLabel));
    }

    private const string BackedUpAlready = "This disc is backed up";

    private void ShowReady()
    {
        if (_working || _selected is not { } disc)
        {
            return;
        }

        TaskbarState = TaskbarItemProgressState.None;
        var speeds = disc.Disc.Speeds?.Range(CultureInfo.InvariantCulture);
        var what = $"{disc.TitleAndId}, a {Size(disc.Disc.Bytes)} {(disc.Disc.Media == DiscMedia.Cd ? "CD" : disc.Disc.Layers > 1 ? "two-layer DVD" : "DVD")} in drive {disc.Disc.Drive.TrimEnd(':')}{(string.IsNullOrEmpty(speeds) ? "" : $", which reads it at {speeds}")}";
        Status = _sameDisc switch
        {
            { ImageGone: true } same => PageStatus.Idle(
                "This disc's copy is gone",
                $"{what}. {Path.GetFileName((same.Files with { IsCd = disc.Disc.Media == DiscMedia.Cd }).Image)} is not in the backup folder any more, or is cut short, so Back up this disc copies it from the beginning."),
            { Result: DiscBackupResult.Incomplete } same => PageStatus.Idle(
                "This disc's backup is not complete",
                $"{what}. {Percent(same)} of it is copied; Resume this disc goes on from there."),
            { } same => AlreadyThere(what, same),
            _ => PageStatus.Idle("Ready to back up", what + "."),
        };
        if (_sameDisc is { ImageGone: false } shown && (Map.Sectors == 0 || !_working))
        {
            ShowSavedMap(shown, disc.Disc);
        }
        else if (_sameDisc is null or { ImageGone: true })
        {
            // The disc's map, all of it not read yet, so the page keeps its layout when the copy starts.
            SetMap([new DiscMapRange(0, disc.Disc.Sectors, DiscSectorState.Untried)], disc.Disc.Sectors, disc.Disc.Media, disc.Disc.Layer0Sectors, -1);
        }
    }

    // Amber where its copy isn't known to be good: in green, a bad copy looked like a good one as soon as its disc was put in again.
    private PageStatus AlreadyThere(string what, DiscBackup copy)
    {
        var doubt = copy.Result switch
        {
            DiscBackupResult.DoesNotMatchRedump => "doesn't match Redump",
            DiscBackupResult.NotCheckedYet => "isn't checked against Redump yet",
            _ => string.Empty,
        };
        var next = !_alsoInstall ? "Back up again makes another copy, beside it or in its place."
            : Backups.Any(row => row.OnPs2 && Same(row.Name, copy.Files.Name)) ? "It's " + OnTarget + " too."
            : $"Select its copy below, then {InstallLabel.Replace("_", string.Empty, StringComparison.Ordinal)}.";

        // The disc is in the picker over it; what is wrong and what to do must be in the panel's two lines.
        return doubt.Length > 0 ? PageStatus.Warn(BackedUpAlready, $"The copy, {copy.Files.Name}, {doubt}. {next}") : PageStatus.Ok(BackedUpAlready, $"{what}, as {copy.Files.Name}. {next}");
    }

    private void ShowSavedMap(DiscBackup backup, DiscInDrive? disc)
    {
        try
        {
            var map = DiscCopyMap.Load(backup.Files.Map);
            SetMap(map.Ranges.ToList(), map.Sectors, disc?.Media ?? DiscMedia.Dvd, disc?.Layer0Sectors ?? 0, -1, [.. map.CleanedRingsMm]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Map = DiscMapView.Empty;
        }
    }

    private static string Percent(DiscBackup backup) => Percent(backup.ReadSectors, backup.Sectors);

    // Cut off, as in the copy's row: one that misses a sector isn't "100.0%".
    private static string Percent(long read, long sectors) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Floor(1000.0 * read / Math.Max(1, sectors)) / 10:0.0}%");

    private Task BackUpAsync(CancellationToken _) => BackUpAsync(again: false);

    /// <summary>Backs up the selected disc, or goes on with its incomplete copy, until it is complete or stopped.</summary>
    private async Task BackUpAsync(bool again)
    {
        // A disc that is installed as well goes to the PS2 just picked, so Loadout is there first. Also where Keep going starts it, which nobody presses again.
        while (_alsoInstall && LeavesPs2())
        {
            await Task.Delay(50).ConfigureAwait(true);
        }

        // Whether the disc comes back from cleaning is this backup's alone, whatever ends it.
        var (cleaned, rings) = (_resumeCleaned, _resumeRings);
        (_resumeCleaned, _resumeRings) = (false, []);
        _copyName = string.Empty;
        try
        {
            await BackUpAsync(again, cleaned, rings).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Also a failed last check or rename, and also where Keep going or a cleaned disc started it, which nobody waits for: else the
            // page would say for ever that it backs up, and no update would be let through.
            _replacing = null;
            _tick.Stop();
            _following?.Feed?.Break();
            _following = null;
            if (!_closed)
            {
                Fail(ex);
                RefreshList();
            }
        }
        finally
        {
            CopyOver();
        }
    }

    /// <summary>Why nothing may be written into a folder now, as its drive "is being prepared for the PS2"; null when it may.</summary>
    public Func<string, string?>? FolderHeld { get; set; }

    /// <summary>A drive's erasing or eject ended, or began.</summary>
    public void DriveMayBeFree()
    {
        if (_resumeWaits)
        {
            ResumeConversions();
        }
    }

    // Says why nothing is written into the backup folder, while its drive is prepared or ejected.
    private bool Held(string folder, string headline)
    {
        if (folder.Length == 0 || FolderHeld?.Invoke(folder) is not { } held)
        {
            return false;
        }

        Status = PageStatus.Warn(headline, "The backup folder's drive is busy: " + held + ".");
        _log.Add(Status.LogLine);
        return true;
    }

    private async Task BackUpAsync(bool again, bool cleaned, IReadOnlyList<double> rings)
    {
        if (_working || _selected is not { } chosen || chosen.Disc.Identity is not { } identity)
        {
            return;
        }

        var folder = _settings.BackupFolder;
        if (Held(folder, chosen.Title + " wasn't backed up"))
        {
            return;
        }

        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            folder = _settings.ChooseBackupFolder() ?? string.Empty;
            if (folder.Length == 0)
            {
                return;
            }

            RefreshList();
        }

        var resume = !again && _sameDisc is { Result: DiscBackupResult.Incomplete } incomplete ? incomplete : null;
        if (!again && resume is null && _sameDisc is not null)
        {
            return;
        }

        // Nothing gave the disc a name: the user names it, or it is not backed up.
        if (chosen.NeedsName)
        {
            if (_namer.ForBackup(chosen.Title, chosen.Disc.VolumeLabel) is not { } given)
            {
                return;
            }

            chosen = Rename(chosen, given);
        }

        _replacing = null;
        if (again && _sameDisc is { } first)
        {
            var choice = _choose(new Question(
                "Back up this disc again?",
                $"{chosen.Title} is backed up as {first.Files.Name} ({ResultWords(first.Result)}). The new copy can go beside it, or replace it. "
                    + (BackupRecycler.HasRecycleBin(first.Files.Folder)
                        ? "The earlier copy is only replaced once the new one is complete, and goes to the Recycle Bin."
                        : "The earlier copy is only replaced once the new one is complete, and is then deleted for good: this drive has no Recycle Bin."),
                "_Back up again",
                "Cancel",
                Items: ["Keep both copies", "Replace " + first.Files.Name],
                ChooseItem: true));
            if (choice is not { } picked)
            {
                return;
            }

            _replacing = picked == 1 ? first : null;
        }

        // The copy's file may have gone, also since the list was read: then it starts from the beginning under the same name, before
        // an install that follows it takes the map at its word.
        var cd = chosen.Disc.Media == DiscMedia.Cd;
        DiscBackupFiles? into = null;
        if (resume is not null)
        {
            (into, var next) = DiscCopyStart.For(resume, cd);
            if (next == DiscCopyNext.TellsFirst)
            {
                _log.Add($"{Path.GetFileName(into.Image)} is gone or cut short, so the copy of {chosen.Title} can't go on.");
                RefreshList();
                ShowReady();
                return;
            }

            if (next == DiscCopyNext.StartsAnew)
            {
                _log.Add($"{Path.GetFileName(into.Image)} is not whole, so {chosen.Title} is copied from the beginning.");
                resume = null;
            }
        }

        if (!RoomForCopy(chosen, folder, resume is not null, into is not null && File.Exists(into.Image) ? new FileInfo(into.Image).Length : 0))
        {
            _replacing = null;
            return;
        }

        // Asked again, as the folder may be one chosen just now, and its drive's erasing may have begun while a question was open.
        if (Held(folder, chosen.Title + " wasn't backed up"))
        {
            _replacing = null;
            return;
        }

        var files = into ?? DiscBackupFiles.Unused(folder, DiscBackupFiles.NameFor(chosen.Title, identity.DiscId), isCd: cd);

        // A copy that goes on after cleaning keeps where it was to be installed.
        _alsoTo = cleaned && _alsoTo is not null ? _alsoTo : _installer.Target;

        // Something is done now about what was said of this disc.
        _copyName = files.Name;
        _warnings.RemoveAll(news => Same(news.Copy, files.Name) || (_sameDisc is { } before && Same(news.Copy, before.Files.Name)));
        var follow = _alsoInstall ? StartFollowing(chosen, identity, files, resume) : null;
        _following = follow;
        _writingTo = files.Folder;

        // A Pause to clean whose copy ended otherwise isn't this one's: its Stop only stops.
        _cleanAfterStop = false;
        IsWorking = true;
        if (!_drives.IsSimulated)
        {
            _autoPlay ??= new AutoPlayBlocker(chosen.Disc.Drive);
        }
        var run = new CancellationTokenSource();
        _run = run;
        var progress = new Progress<DiscCopyStatus>(Show);
        lock (_reportGate)
        {
            _report.Clear();
        }

        _files = null;
        _filesFrom = files.Image;
        _stallTold = false;
        SetDetails(null);
        TaskbarProgress = resume is null ? 0 : (double)resume.ReadSectors / Math.Max(1, resume.Sectors);
        TaskbarState = TaskbarItemProgressState.Normal;
        Status = PageStatus.Busy(resume is null ? "Backing up " + chosen.Title : "Going on with " + chosen.Title, "Opening the disc…");
        StatusLine = string.Empty;
        _tick.Start();
        DiscCopyOutcome outcome;
        DiscCopyMap map;
        var started = DateTime.Now;
        _current = (files, chosen, started);
        SayAlsoTo();
        var ended = false;
        try
        {
            var copy = Task.Run(() => CopyAsync(chosen.Disc, identity, files, resume is not null, cleaned, rings, follow?.Feed, progress, run.Token));
            _copyRun = copy;
            OnPropertyChanged(nameof(CanPauseToClean));
            (outcome, map) = await copy.ConfigureAwait(true);
            ended = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            follow?.Feed?.Break();
            _tick.Stop();
            IsWorking = false;
            var why = StoppedBecause(ex);
            SayStopped(chosen.Title, why);
            _log.Add($"Backing up {chosen.Title} stopped: {why} ({UserFacingText.FirstLine(ex.Message)})");
            WriteReport(files, chosen, started, $"Stopped: {why} Windows said: {UserFacingText.FirstLine(ex.Message)}");
            _replacing = null;
            RefreshList();
            SelectCopy(files);
            SetDetails(files.Report);
            TaskbarState = TaskbarItemProgressState.Error;
            Notify(BackupNoticeKind.Stopped, $"Backing up {chosen.Title} stopped", why);
            return;
        }
        finally
        {
            _run = null;
            _copyRun = null;
            _current = null;
            UnsayAlsoTo();
            if (!ended)
            {
                // Whatever stopped the copy: an install that follows it would wait for the rest for ever.
                follow?.Feed?.Break();
            }

            _following = null;
            OnPropertyChanged(nameof(CanPauseToClean));
            if (!_closed)
            {
                run.Dispose();
            }
        }

        if (_closed)
        {
            return;
        }

        _tick.Stop();
        if (outcome == DiscCopyOutcome.Stopped && _cleanAfterStop)
        {
            _cleanAfterStop = false;
            WriteReport(files, chosen, started, "Paused to clean the disc.");
            WaitForCleaning(chosen, identity, map);
            return;
        }

        if (outcome == DiscCopyOutcome.Stopped)
        {
            IsWorking = false;
            _warnings.RemoveAll(news => news.Kind == DiscNewsKind.Install && Same(news.Copy, files.Name));
            var done = Percent(map.ReadSectors, map.Sectors);
            Status = PageStatus.Idle("Stopped", string.Create(CultureInfo.InvariantCulture, $"{done} of {chosen.Title} is copied. Resume this disc goes on from there, after cleaning it or in another drive too."));
            StatusLine = string.Empty;
            _log.Add(string.Create(CultureInfo.InvariantCulture, $"Stopped backing up {chosen.Title} at {done}."));
            WriteReport(files, chosen, started, string.Create(CultureInfo.InvariantCulture, $"Stopped at {done}."));
            _replacing = null;
            RefreshList();
            SelectCopy(files);
            SetDetails(files.Report);
            TaskbarState = TaskbarItemProgressState.None;
            return;
        }

        // An install still waiting for its turn hasn't opened the copy yet: as the copy is renamed now, the finished copy
        // is installed instead. One that has it open reads on from its open file.
        if (follow?.Feed is { } feed && feed.CloseUnopened())
        {
            follow.Superseded = true;
        }

        DiscBackup backup;
        RedumpDat? list;
        _checking = (files, chosen.Title);
        try
        {
            (backup, list) = await FinishAsync(chosen, files, started).ConfigureAwait(true);
        }
        finally
        {
            _checking = null;
        }

        if (_alsoInstall && (follow is null || (follow.Feed!.IsBroken && !follow.CancelledHere && !follow.CopyStopped)))
        {
            _ = InstallFinishedAsync(backup, follow?.Target ?? _alsoTo ?? _installer.Target, byTick: true);
        }

        if (Formats.ChdFor(backup.Files.IsCd))
        {
            Enqueue(backup, toChd: true, interim: true, byHand: false);
        }

        _ = CheckWaitingAsync(list);
    }

    // Before a copy that is to become a chd: its drive needs room for the image and, while it is compressed, for a chd up
    // to as big beside it. Asks when it may not have that; without the room the copy is kept as an iso or a bin and cue.
    // A copy reserves its whole file when it starts, so one that can't fit is not started: a message says why. One kept as a
    // chd then needs room for a chd up to as big beside it while it is compressed: asked about when the drive may lack it.
    // A copy started again in place of a cut short one has that one's room (has) already.
    private bool RoomForCopy(DriveDisc chosen, string folder, bool resume, long has)
    {
        var cd = chosen.Disc.Media == DiscMedia.Cd;
        var bytes = CopyBytes(chosen);

        // On a FAT32 drive no room helps a copy over 4 GB: said before anything is made there.
        if (TooLargeFor(folder, bytes))
        {
            var why = BackupTexts.TooLargeForFat32(chosen.Title, Size(bytes), folder);
            _confirm(new Question("This copy is too large for a FAT32 drive", why, string.Empty, "OK", QuestionKind.Warn));
            _log.Add($"Not backing up {chosen.Title}: {why}");
            return false;
        }

        if (FreeBytes(folder) is not { } free)
        {
            return true;
        }

        var copy = resume ? 0 : Math.Max(0, bytes - has);
        if (free < copy)
        {
            _confirm(new Question(
                "There isn't room for this copy",
                $"The copy of {chosen.Title} takes {Size(bytes)}, and the backup folder's drive has {Size(free)} free. Free some room, or choose another backup folder in Settings.",
                string.Empty,
                "OK",
                QuestionKind.Warn));
            _log.Add($"Not backing up {chosen.Title}: the copy takes {Size(bytes)}, and the backup folder's drive has {Size(free)} free.");
            return false;
        }

        if (!Formats.ChdFor(cd) || free >= copy + bytes)
        {
            return true;
        }

        return _confirm(new Question(
            "There may not be room to compress this copy",
            $"The copy of {chosen.Title} takes {Size(bytes)}, and while it is compressed its CHD is made beside it, which can take as much again. "
                + $"The drive of the backup folder has {Size(free)} free. Without the room, the copy is kept as {(cd ? "a BIN and CUE" : "an ISO")}, and Convert to CHD, under More ▾, compresses it later.",
            "_Back up anyway",
            "Cancel",
            QuestionKind.Warn));
    }

    // Puts a complete copy in line to be converted: to a chd, or back to an iso or a CD's bin and cue. Each is marked, so
    // converting it starts again after Loadout was closed. An interim one (kept as an iso or bin only until its chd is
    // made) is marked so, and its image is then deleted for good instead of going to the Recycle Bin.
    private void Enqueue(DiscBackup backup, bool toChd, bool interim, bool byHand)
    {
        var files = backup.Files;
        if (IsConverting(files.Name))
        {
            return;
        }

        try
        {
            if (toChd)
            {
                File.WriteAllText(files.ChdPending, interim ? string.Empty : DiscBackupLibrary.ConvertMark);
            }
            else if (!files.ChdWaitsToGo())
            {
                File.WriteAllText(files.ImagePending, string.Empty);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Add($"{files.Name} could not be marked to be converted: {ex.Message}");
        }

        _conversions.Add(new Conversion(files, backup.Identity, interim, toChd, DiscBackupConversionPlan.BytesFor(backup, toChd), byHand));
        ShowConverting();
        if (_convertRun is null || _convertRun.IsCompleted)
        {
            _convertRun = ConvertAllAsync();
        }
    }

    private bool IsConverting(string name) =>
        (_converting is { } now && Same(now.Files.Name, name)) || _conversions.Any(c => Same(c.Files.Name, name));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // Each copy's row is read again as its conversion ends, so the list, and what is picked in it, stays meanwhile.
    private async Task ConvertAllAsync()
    {
        while (!_closed && _conversions.Count > 0)
        {
            var job = _conversions[0];
            _conversions.RemoveAt(0);
            _convertingText = job.ToChd ? "Compressing…" : "Converting…";
            _converting = job;
            OnPropertyChanged(nameof(Writes));
            using var stop = new CancellationTokenSource();
            _convertStop = stop;
            ShowConverting();
            try
            {
                await (job.ToChd ? CompressOneAsync(job, stop.Token) : ExpandOneAsync(job, stop.Token)).ConfigureAwait(true);
            }
            finally
            {
                _convertStop = null;
                _converting = null;
                OnPropertyChanged(nameof(Writes));
            }

            if (!_closed)
            {
                _markedToChd.Remove(job.Files.Name);
                _markedToImage.Remove(job.Files.Name);
                RefreshRow(job.Files);
                ShowConverting();
            }
        }
    }

    // What a conversion came to. The one after a backup is said with that backup's own news, whose warning and advice it took away, and a bad copy
    // looked perfect: so also where that stands behind the next disc's. One pressed by hand is news itself, but takes no warning's place.
    private void SayConverted(Conversion job, string headline, string said, string? withBackup)
    {
        var name = job.Files.Name;
        var failed = withBackup is null;
        if (!job.ByHand && (_warnings.Find(news => news is { Kind: DiscNewsKind.Copy, FoundLater: false } && Same(news.Copy, name)) ?? _backedUp) is { } backup && Same(backup.Copy, name))
        {
            var shown = Status == backup.Status;
            if (shown || !failed || _warnings.Contains(backup))
            {
                backup.Add(withBackup ?? said);
                if (shown)
                {
                    Status = backup.Status;
                }
                else
                {
                    SayEarlier();
                }

                return;
            }
        }

        if (failed)
        {
            Warn(new DiscNews(DiscNewsKind.Conversion, name, PageStatus.Warn(headline, said), headline));
        }
        else if (job.ByHand && !_working && _cleaning is null && Status.Kind is not (StatusKind.Warn or StatusKind.Error))
        {
            Status = PageStatus.Ok(headline, said);
        }
    }

    private async Task CompressOneAsync(Conversion job, CancellationToken stop)
    {
        var files = job.Files;
        var kind = files.IsCd ? "BIN" : "ISO";
        var keptAs = files.IsCd ? "a BIN and CUE" : "an ISO";
        var started = DateTime.Now;
        string result;
        try
        {
            DiscBackupCompression? made = null;
            if (!File.Exists(files.Chd))
            {
                _log.Add($"Compressing {files.Name} to a CHD.");
                var progress = new Progress<double>(share =>
                {
                    var text = string.Create(CultureInfo.InvariantCulture, $"Compressing… {share * 100:0}%");
                    if (text != _convertingText && _converting is not null)
                    {
                        _convertingText = text;
                        ShowConverting();
                    }
                });
                var core = DiscBackupCompressor.CompressAsync(files, progress, stop);
                _convertCore = core;
                made = await core.ConfigureAwait(true);
            }

            var removed = await RemoveUncompressedAsync(job, stop).ConfigureAwait(true);
            result = made is null
                ? "The CHD was made already" + removed
                : string.Create(CultureInfo.InvariantCulture, $"The CHD is {Size(made.ChdBytes)}, {100.0 * made.ChdBytes / made.ImageBytes:0}% of the {kind}, and reads back the same{removed}");
            _log.Add($"Compressed {files.Name}: {result}");
            SayConverted(job, "Compressed " + files.Name, result, BackupTexts.KeptAsChd(made?.ChdBytes ?? 0, made?.ImageBytes ?? 0, removed));
        }
        catch (OperationCanceledException) when (_closed)
        {
            // Its mark stays: compressing it starts again when Loadout next starts.
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            const int DiskFull = unchecked((int)0x80070070);
            const int HandleDiskFull = unchecked((int)0x80070027);
            result = ex switch
            {
                IOException { HResult: DiskFull or HandleDiskFull } =>
                    $"There was not enough room on its drive to compress it, so it is kept as {keptAs}. Convert to CHD, under More ▾, compresses it once there is room.",
                OperationCanceledException => $"Compressing it stopped, so it is kept as {keptAs}.",
                InvalidDataException => $"Its CHD did not read back the same as the copy, so it is kept as {keptAs}.",
                FileNotFoundException => "Its file is not in the backup folder any more, so there is nothing to compress.",
                _ => $"It could not be compressed ({UserFacingText.FirstLine(ex.Message)}), so it is kept as {keptAs}.",
            };
            _log.Add($"{files.Name}: {result}");
            SayConverted(job, files.Name + " wasn't compressed", result, withBackup: null);
        }
        finally
        {
            _convertCore = null;
        }

        TryDelete(files.ChdPending);
        AppendReport(files, started, "Compressing to " + Path.GetFileName(files.Chd), result);
    }

    // The image the chd took the place of goes once nothing installs from it: deleted for good when it was only the copy
    // being made, sent to the Recycle Bin when it was kept as it was. Returns the end of the report's sentence.
    private async Task<string> RemoveUncompressedAsync(Conversion job, CancellationToken stop)
    {
        var files = job.Files;
        var replaced = new DiscBackupReplaced(files);
        var paths = replaced.Paths;
        if (paths.Count == 0)
        {
            return ".";
        }

        while (InUse(job, paths))
        {
            if (_convertingText != CompressedWaits)
            {
                _convertingText = CompressedWaits;
                ShowConverting();
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stop).ConfigureAwait(true);
        }

        var kind = files.IsCd ? "BIN and CUE" : "ISO";
        var are = files.IsCd ? "are" : "is";
        if (!replaced.MayGo())
        {
            return $", but the {kind} changed or the CHD went meanwhile, so nothing was deleted.";
        }

        _installer.ForgetFiles(paths);
        try
        {
            if (job.Interim)
            {
                foreach (var path in paths)
                {
                    File.Delete(path);
                }

                return $": the {kind} it was made from {are} deleted.";
            }

            BackupRecycler.Recycle(paths);
            return BackupRecycler.HasRecycleBin(files.Folder)
                ? $": the {kind} {are} in the Recycle Bin."
                : $": the {kind} {are} deleted for good, as this drive has no Recycle Bin.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return $", but the {kind} could not be removed ({UserFacingText.FirstLine(ex.Message)}), so both are kept.";
        }
    }

    // Converts a chd back to the iso, or the CD's bin and cue, it was made from, then sends the chd to the Recycle Bin once
    // nothing installs from it. An image made already (Loadout was closed while the chd waited) only needs the chd gone.
    private async Task ExpandOneAsync(Conversion job, CancellationToken stop)
    {
        const int DiskFull = unchecked((int)0x80070070);
        const int HandleDiskFull = unchecked((int)0x80070027);
        const int FileTooLarge = unchecked((int)0x800700DF);
        var files = job.Files;
        var kind = files.IsCd ? "BIN and CUE" : "ISO";
        var started = DateTime.Now;
        string result;
        try
        {
            DiscBackupExpansion? made = null;
            if (!files.ChdWaitsToGo())
            {
                _log.Add($"Converting {files.Name} back to {(files.IsCd ? "a BIN and CUE" : "an ISO")}.");
                var target = files.IsCd ? "BIN" : "ISO";
                var progress = new Progress<double>(share =>
                {
                    var text = string.Create(CultureInfo.InvariantCulture, $"Converting to {target}… {share * 100:0}%");
                    if (text != _convertingText && _converting is not null)
                    {
                        _convertingText = text;
                        ShowConverting();
                    }
                });

                // Asked again: one left from last time starts by itself, and it would be told so only after 4 GB.
                if (await Task.Run(() => TooLargeFor(files.Folder, job.Bytes), stop).ConfigureAwait(true))
                {
                    throw new IOException("A FAT32 drive holds no file of 4 GB or more.", FileTooLarge);
                }

                var core = DiscBackupExpander.ExpandAsync(files, progress, stop);
                _convertCore = core;
                made = await core.ConfigureAwait(true);
            }

            var removed = await RemoveChdAsync(job, stop).ConfigureAwait(true);
            result = made is null
                ? $"The {kind} {(files.IsCd ? "were" : "was")} made already{removed}"
                : files.IsCd
                    ? string.Create(CultureInfo.InvariantCulture, $"The BIN and CUE are {Size(made.ImageBytes)} and read back the same as the copy{removed}")
                    : string.Create(CultureInfo.InvariantCulture, $"The ISO is {Size(made.ImageBytes)} and reads back the same as the copy{removed}");
            _log.Add($"Converted {files.Name}: {result}");
            SayConverted(job, "Converted " + files.Name, result, result);
        }
        catch (OperationCanceledException) when (_closed)
        {
            // Its mark stays: converting it starts again when Loadout next starts.
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            result = ex switch
            {
                IOException { HResult: DiskFull or HandleDiskFull or FileTooLarge } =>
                    BackupTexts.NotConverted(job.Bytes, Size(job.Bytes), FormatOf(files.Folder, job.Bytes)),
                OperationCanceledException => "Converting it stopped, so it is kept as a CHD.",
                InvalidDataException => $"The {kind} made from its CHD did not read back the same as the copy, so it is kept as a CHD.",
                FileNotFoundException => "Its file is not in the backup folder any more, so there is nothing to convert.",
                _ => $"It could not be converted ({UserFacingText.FirstLine(ex.Message)}), so it is kept as a CHD.",
            };
            _log.Add($"{files.Name}: {result}");
            SayConverted(job, files.Name + " wasn't converted", result, withBackup: null);
        }
        finally
        {
            _convertCore = null;
        }

        // While the chd is still there beside the image made, the mark keeps saying the image is the copy.
        if (!files.ChdWaitsToGo())
        {
            TryDelete(files.ImagePending);
        }

        AppendReport(files, started, "Converting to " + Path.GetFileName(files.Image), result);
    }

    // The chd an image took the place of goes to the Recycle Bin once nothing installs from it. Returns the end of the
    // report's sentence.
    private async Task<string> RemoveChdAsync(Conversion job, CancellationToken stop)
    {
        var files = job.Files;
        if (!File.Exists(files.Chd))
        {
            return ".";
        }

        string[] paths = [files.Chd];
        while (InUse(job, paths))
        {
            if (_convertingText != ConvertedWaits)
            {
                _convertingText = ConvertedWaits;
                ShowConverting();
            }

            await Task.Delay(TimeSpan.FromSeconds(5), stop).ConfigureAwait(true);
        }

        // The wait may have been long: without the image, the chd is the only copy.
        if (!files.ChdWaitsToGo())
        {
            return $", but the {(files.IsCd ? "BIN" : "ISO")} isn't there any more, so the CHD is kept.";
        }

        _installer.ForgetFiles(paths);
        try
        {
            BackupRecycler.Recycle(paths);
            return BackupRecycler.HasRecycleBin(files.Folder)
                ? ": the CHD is in the Recycle Bin."
                : ": the CHD is deleted for good, as this drive has no Recycle Bin.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return $", but the CHD could not be removed ({UserFacingText.FirstLine(ex.Message)}), so both are kept.";
        }
    }

    // An install on the PS2 this page started is of the same disc, or a row of the Install page's queue reads the files.
    private bool InUse(Conversion job, IReadOnlyCollection<string> paths) =>
        _ps2.Any(install => install.Identity is { } of && job.Identity is { } identity && of.IsSameDisc(identity))
        || _installer.IsReading(paths);

    // The copy being converted says how far it is, in place of its result; one waiting says so, as does one marked to be
    // that waits for a press.
    private void ShowConverting()
    {
        foreach (var row in Backups)
        {
            var queued = _conversions.FirstOrDefault(c => Same(c.Files.Name, row.Name));
            row.Activity = _converting is { } now && Same(now.Files.Name, row.Name) ? _convertingText
                : queued is not null ? (queued.ToChd ? "Waiting to compress" : "Waiting to convert")
                : _markedToChd.Contains(row.Name) ? "Waiting to compress"
                : _markedToImage.Contains(row.Name) ? "Waiting to convert"
                : null;
        }

        OnPropertyChanged(nameof(CanConvertToChd));
        OnPropertyChanged(nameof(CanConvertToImage));
        OnMoreChanged();
    }

    // Being backed up, converted, or in line to be: a conversion leaves it out.
    private bool Busy(DiscBackup backup) =>
        IsConverting(backup.Files.Name) || (_checking is { } check && Same(check.Files.Name, backup.Files.Name)) || (_working && _current is { } current && Same(current.Files.Name, backup.Files.Name));

    private void ConvertPicked(bool toChd)
    {
        Seen();
        ConvertCopies([.. _picked.Select(r => r.Backup)], toChd, askAboutSkipped: true);
    }

    // Puts the copies that can be converted that way in line, in the order given. When some picked ones can't be, asks
    // first and names them; when the drive can't hold what all of them may need, with those already in line, none starts.
    private void ConvertCopies(IReadOnlyList<DiscBackup> copies, bool toChd, bool askAboutSkipped)
    {
        var plan = Plan(copies, toChd);
        if (plan.Convert.Count == 0 && plan.Skipped.Where(s => s.Why == ConversionSkip.TooLarge).Select(s => s.Backup).ToList() is [var large, ..] tooLarge)
        {
            var why = BackupTexts.IsoTooLargeForFat32(tooLarge.Count == 1 ? large.Files.Name : null, Size(large.Bytes), _settings.BackupFolder);
            _confirm(new Question($"The {(tooLarge.Count == 1 ? "ISO" : "ISOs")} would be too large for a FAT32 drive", why, string.Empty, "OK", QuestionKind.Warn));
            _log.Add($"Not converting {Copies(tooLarge.Count)} to ISO/BIN: {why}");
            return;
        }

        if (plan.Convert.Count == 0 || Held(_settings.BackupFolder, "Nothing was converted"))
        {
            return;
        }

        var target = toChd ? "CHD" : "ISO/BIN";
        var count = Copies(plan.Convert.Count);
        if (askAboutSkipped && plan.Skipped.Count > 0 && !_confirm(new Question(
            $"Convert {count} to {target}?",
            string.Create(CultureInfo.InvariantCulture, $"{plan.Skipped.Count} of the {copies.Count} picked copies {(plan.Skipped.Count == 1 ? "is" : "are")} skipped:"),
            "_Convert",
            "Cancel",
            Items: [.. plan.Skipped.Select(s => $"{s.Backup.Files.Name}: {SkipWords(s, toChd)}")])))
        {
            return;
        }

        var folder = _settings.BackupFolder;
        var waiting = _conversions.Sum(c => c.Bytes) + (_converting?.Bytes ?? 0);
        var needed = plan.BytesNeeded + waiting;
        if (FreeBytes(folder) is { } free && free < needed)
        {
            Status = PageStatus.Warn(
                "Not enough room to convert " + count,
                $"Converting {(plan.Convert.Count == 1 ? "it" : "them")} to {target} needs up to {Size(needed)} on the backup folder's drive"
                    + (waiting > 0 ? ", with the conversions already waiting" : string.Empty)
                    + $", and it has {Size(free)} free. Nothing was started: free some room, or pick fewer copies.");
            _log.Add($"Not converting {count} to {target}: up to {Size(needed)} needed, {Size(free)} free.");
            return;
        }

        // Asked again, as its drive's erasing may have begun while the question was open.
        if (Held(folder, "Nothing was converted"))
        {
            return;
        }

        // Said before the first one starts: one that fails at once, its file gone since the list was read, says so there and is not written over.
        _log.Add($"Converting {count} to {target}: {string.Join(", ", plan.Convert.Select(b => b.Files.Name))}.");
        if (!_working && _cleaning is null)
        {
            Status = PageStatus.Ok($"Converting {count} to {target}", "One at a time; each row says how far it is.");
        }

        foreach (var backup in plan.Convert)
        {
            Enqueue(backup, toChd, interim: toChd && IsInterimMark(backup.Files), byHand: true);
        }
    }

    private string SkipWords(SkippedCopy skipped, bool toChd) => skipped.Why switch
    {
        ConversionSkip.Incomplete => "incomplete",
        ConversionSkip.AlreadyThere when toChd => "already CHD",
        ConversionSkip.AlreadyThere => skipped.Backup.Files.IsCd ? "already BIN/CUE" : "already ISO",
        ConversionSkip.TooLarge => "4 GB or more as an ISO, which a FAT32 drive can't hold",
        _ when _working && _current is { } current && Same(current.Files.Name, skipped.Backup.Files.Name) => "being backed up",
        _ when _converting is { } now && Same(now.Files.Name, skipped.Backup.Files.Name) => IsConverted ? "waiting for an install" : "being converted",
        _ => "waiting to be converted",
    };

    private static string Copies(int count) =>
        count == 1 ? "1 copy" : string.Create(CultureInfo.InvariantCulture, $"{count} copies");

    // A copy that was only kept as an iso or bin until its chd is made: its image goes for good once the chd is made.
    private static bool IsInterimMark(DiscBackupFiles files)
    {
        try
        {
            return File.Exists(files.ChdPending) && File.ReadAllText(files.ChdPending).Trim().Length == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static long CopyBytes(DriveDisc disc) => disc.Disc.Sectors * (disc.Disc.Media == DiscMedia.Cd ? 2352L : DiscSectors.Size);

    // How the drive of a folder is formatted, such as "FAT32"; null when Windows doesn't say, or says it of a server's drive, which may not be so.
    internal Func<string, string?> FileSystemOf { get; set; } = Loadout.Drives.Volumes.FileSystemOf;

    // Whether that drive takes a file over 4 GB all the same, tried there; null where the try tells nothing. A drive for a cloud's files says FAT32 too.
    internal Func<string, bool?> TakesOver4Gb { get; set; } = Loadout.Drives.Volumes.TakesOver4Gb;

    // Whether the folder's drive can't hold a file of so many bytes. It is asked only of one over 4 GB, as a server that is off answers late.
    private bool TooLargeFor(string folder, long bytes) =>
        bytes > uint.MaxValue && FileSystemOf(folder) is { } fileSystem && Loadout.Drives.DriveGameNames.TooLargeFor(fileSystem, bytes) && TakesOver4Gb(folder) is not true;

    // How a drive that took no more of a file of so many bytes is formatted, as far as that tells why: empty where the file is no larger than FAT32
    // holds or the drive takes larger ones, null where nobody knows, as of one that says FAT32 and is full.
    private string? FormatOf(string folder, long bytes) =>
        bytes <= uint.MaxValue ? string.Empty
            : FileSystemOf(folder) is not { } fileSystem ? null
            : !Loadout.Drives.DriveGameNames.TooLargeFor(fileSystem, bytes) ? fileSystem
            : TakesOver4Gb(folder) switch { true => string.Empty, false => fileSystem, null => null };

    // What a conversion takes of these copies: without those whose ISO the folder's drive can't hold.
    private DiscBackupConversionPlan Plan(IEnumerable<DiscBackup> copies, bool toChd)
    {
        var folder = _settings.BackupFolder;
        bool? tooLarge = null;
        return DiscBackupConversionPlan.For(copies, toChd, Busy, bytes => bytes > uint.MaxValue && (tooLarge ??= TooLargeFor(folder, bytes)));
    }

    // The room left on the drive of the folder, or null when Windows doesn't say.
    private static long? FreeBytes(string folder)
    {
        try
        {
            return folder.Length == 0 ? null : new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // After how DVDs or CDs are kept changed: the complete copies kept the other way can be converted too.
    private void OfferToConvert(bool cd)
    {
        var toChd = Formats.ChdFor(cd);
        var others = Backups
            .Select(r => r.Backup)
            .Where(b => b.Files.IsCd == cd && (toChd ? b.Format != DiscBackupFormat.Chd : b.Format == DiscBackupFormat.Chd))
            .ToList();
        var plan = Plan(others, toChd);
        if (plan.Convert.Count == 0)
        {
            return;
        }

        var media = cd ? "CD" : "DVD";
        var from = toChd ? (cd ? "BIN/CUE" : "ISO") : "CHD";
        var to = toChd ? "CHD" : (cd ? "BIN/CUE" : "ISO");
        var count = plan.Convert.Count;
        var one = count == 1;
        var replaced = toChd ? (cd ? "BIN and CUE" : "ISO") : "CHD";
        var goes = BackupRecycler.HasRecycleBin(_settings.BackupFolder)
            ? $"{replaced} {(toChd && cd ? "go" : "goes")} to the Recycle Bin"
            : $"{replaced} {(toChd && cd ? "are" : "is")} deleted for good (this drive has no Recycle Bin)";
        if (_confirm(new Question(
            one
                ? $"Also convert the {media} copy kept as {from}?"
                : string.Create(CultureInfo.InvariantCulture, $"Also convert the {count} {media} copies kept as {from}?"),
            $"{media} copies backed up from now on are kept as {to}. "
                + (one
                    ? $"The one kept as {from} can be converted too; it is read back to be sure it is the same before its {goes}."
                    : string.Create(CultureInfo.InvariantCulture, $"The {count} kept as {from} can be converted too, one at a time; each is read back to be sure it is the same before its {goes}."))
                + " " + BackupTexts.ConvertLater(toChd, one),
            one ? "_Convert it" : "_Convert them",
            "Not now",
            Items: [.. plan.Convert.Select(b => b.Files.Name)])))
        {
            ConvertCopies(plan.Convert, toChd, askAboutSkipped: false);
        }
    }

    // Conversions that closing Loadout stopped, or left waiting, start again when the setting says so; any file half
    // written is removed first, as each starts from the beginning.
    private void ResumeConversions()
    {
        var folder = _settings.BackupFolder;
        _resumeWaits = folder.Length > 0 && FolderHeld?.Invoke(folder) is not null;
        if (_resumeWaits || folder.Length == 0 || !Directory.Exists(folder))
        {
            return;
        }

        try
        {
            foreach (var part in Directory.EnumerateFiles(folder, "*.part"))
            {
                var file = Path.GetFileName(part);
                var suffix = new[] { DiscBackupFiles.ChdExtension, DiscBackupFiles.ImageExtension, DiscBackupFiles.CdImageExtension }
                    .Select(extension => extension + ".part")
                    .FirstOrDefault(s => file.EndsWith(s, StringComparison.OrdinalIgnoreCase));
                if (suffix is not null && !IsConverting(file[..^suffix.Length]))
                {
                    TryDelete(part);
                }
            }

            if (!_settings.ResumeConversions)
            {
                return;
            }

            foreach (var pending in DiscBackupLibrary.PendingConversions(folder))
            {
                var backup = pending.Backup;
                var toChd = pending.To == DiscBackupFormat.Chd;
                if (backup.Result == DiscBackupResult.Incomplete)
                {
                    TryDelete(toChd ? backup.Files.ChdPending : backup.Files.ImagePending);
                    continue;
                }

                Enqueue(backup, toChd, pending.Interim, byHand: !pending.Interim);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Add("Copies left to convert could not be looked for: " + ex.Message);
        }
    }

    private void AppendReport(DiscBackupFiles files, DateTime started, string what, string result)
    {
        try
        {
            File.AppendAllText(files.Report, string.Create(CultureInfo.InvariantCulture, $"== {what}, started {started:yyyy-MM-dd HH:mm:ss}\n[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {result}\n\n"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Add($"The report of {files.Name} could not be written: {ex.Message}");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task<(DiscCopyOutcome, DiscCopyMap)> CopyAsync(DiscInDrive disc, DiscIdentity identity, DiscBackupFiles files, bool resume, bool cleaned, IReadOnlyList<double> rings, DiscCopyFeed? feed, IProgress<DiscCopyStatus> progress, CancellationToken cancellationToken)
    {
        using var drive = _drives.Open(disc.Drive);
        var now = DiscIdentity.Read(drive);
        if (now is null || !now.IsSameDisc(identity))
        {
            throw new IOException($"The disc in {disc.Drive} changed. Back up this disc reads it again.");
        }

        var map = DiscCopyStart.Map(files, now, drive.Sectors, resume, cleaned, rings);
        Note($"Backup of {files.Name} ({now.Format()}) from {disc.Drive}, {(resume ? cleaned ? $"going on after cleaning {map.Cleanings}" : "going on" : "new")}: {map.ReadSectors} of {map.Sectors} sectors copied.");
        await using var image = new FileStream(files.Image, resume ? FileMode.Open : FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, 1 << 20);
        var copier = new DiscCopier(drive, image, map, m => m.Save(files.Map), _drives.CopierSettings)
        {
            Note = note => Note(note.Message),
            Progress = progress,
            Feed = feed,
        };
        var outcome = await copier.RunAsync(cancellationToken).ConfigureAwait(false);
        Note(string.Create(CultureInfo.InvariantCulture, $"{copier.Failures} failed reads; the drive rested {copier.Rested.TotalMinutes:0.0} min."));
        return (outcome, map);
    }

    // The copy as it is now, and Redump's list, which others may wait for; null when it couldn't be had.
    private async Task<(DiscBackup Backup, RedumpDat? List)> FinishAsync(DriveDisc chosen, DiscBackupFiles files, DateTime started)
    {
        Status = PageStatus.Busy("Checking the copy", "Reading it back for its hashes, and getting Redump's list…", 0);
        StatusLine = string.Empty;
        var list = await _redump.GetAsync(refresh: false, CancellationToken.None).ConfigureAwait(true);
        var bytes = (double)chosen.Disc.Sectors * (files.IsCd ? 2352 : DiscSectors.Size);
        var hashing = new Progress<long>(read => Status = PageStatus.Busy("Checking the copy", "Reading it back for its hashes…", read / bytes * 100));
        var backup = await DiscBackupLibrary.FinishAsync(files, list.Dat, hashing, CancellationToken.None).ConfigureAwait(true);
        var replaced = Replace(ref backup);
        IsWorking = false;
        var name = backup.Files.Name;
        _copyName = name;
        CopyIsNamed(files.Name, name);
        (Status, var line) = backup.Result switch
        {
            DiscBackupResult.MatchesRedump => (
                PageStatus.Ok("Backed up " + name, "It matches Redump: the copy is exact. Saved in " + backup.Files.Folder + "." + replaced),
                "matches Redump"),
            DiscBackupResult.DoesNotMatchRedump => (
                PageStatus.Warn("Backed up " + chosen.Title + ", but it doesn't match Redump", BackupTexts.NoMatch + replaced),
                "doesn't match Redump"),
            DiscBackupResult.NotInRedump => (
                PageStatus.Ok("Backed up " + chosen.Title, "Redump doesn't list this disc, so the copy can't be checked against it." + replaced),
                "not in Redump's list"),
            _ => (
                PageStatus.Warn("Backed up " + chosen.Title + "; not checked yet", (list.Failure ?? "Redump's list could not be had.") + " The copy is checked when Loadout next gets the list." + replaced),
                "not checked against Redump yet"),
        };
        _log.Add($"Backed up {name}: {CopySummary(backup.Files)}{line}.");
        WriteReport(backup.Files, chosen, started, "Complete: " + line + ".");
        RefreshList();
        SelectCopy(backup.Files);
        SetDetails(backup.Files.Report);
        TaskbarState = TaskbarItemProgressState.None;
        if (_keepGoing)
        {
            Eject(chosen.Disc.Drive);
        }

        Notify(
            BackupNoticeKind.BackedUp,
            backup.Result == DiscBackupResult.MatchesRedump ? $"{chosen.Title} backed up, matches Redump" : Status.Headline,
            (backup.Result switch
            {
                DiscBackupResult.MatchesRedump => "The copy is exact: " + name + ".",
                DiscBackupResult.DoesNotMatchRedump => "Another printing, or a read error the drive didn't notice: Back up again reads it once more.",
                DiscBackupResult.NotInRedump => "Redump doesn't list this disc, so the copy can't be checked against it.",
                _ => "Redump's list could not be had; the copy is checked when Loadout next gets it.",
            }) + (_keepGoing ? DiscNews.InsertNext : string.Empty));
        SayCopyDone(name, backup.Result switch
        {
            DiscBackupResult.DoesNotMatchRedump => chosen.Title + " doesn't match Redump",
            _ => chosen.Title + " isn't checked yet",
        });
        return (backup, list.Dat);
    }

    // The copy may take Redump's name as it is checked: what was said of it, and what installs it still, go by that one.
    private void CopyIsNamed(string was, string name)
    {
        if (Same(_copyName, was))
        {
            _copyName = name;
        }

        foreach (var news in _warnings.Where(news => Same(news.Copy, was)))
        {
            news.Copy = name;
        }

        foreach (var install in _ps2.Where(install => Same(install.Copy, was)))
        {
            install.Copy = name;
        }
    }

    // The status is the news of a copy just made: a warning stays until somebody does something about it. Of one that is fine, an install of it
    // that failed meanwhile is the news, and says now what this PC has of it.
    private void SayCopyDone(string name, string shortly)
    {
        var failed = _warnings.Find(news => news.Kind == DiscNewsKind.Install && Same(news.Copy, name));
        if (failed?.Then is { } then)
        {
            failed.Status = failed.Status with { Detail = then(CopyOf(name, follows: false)) };
        }

        _backedUp = new DiscNews(DiscNewsKind.Copy, name, Status, shortly);
        if (Status.Kind == StatusKind.Warn)
        {
            Warn(_backedUp);
        }
        else if (failed is { IsSeen: false })
        {
            Status = failed.Status;
        }
    }

    // What this PC has of a copy whose install failed. The one an install follows is in the list once it is done.
    private Loadout.Discs.CopyOnPc CopyOf(string name, bool follows) => Backups.FirstOrDefault(row => Same(row.Name, name))?.Result switch
    {
        null or DiscBackupResult.Incomplete => follows ? CopyOnPc.BeingMade : CopyOnPc.Doubtful,
        DiscBackupResult.DoesNotMatchRedump or DiscBackupResult.NotCheckedYet => CopyOnPc.Doubtful,
        _ => CopyOnPc.Whole,
    };

    // How the copy went, for its line on the Logs page, such as "99.3% on the first pass, 2 weak areas, 2 cleanings, ".
    private static string CopySummary(DiscBackupFiles files)
    {
        try
        {
            var map = DiscCopyMap.Load(files.Map);
            return DiscCopySummary.Describe(map.Ranges, map.Sectors, map.Cleanings) + ", ";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return string.Empty;
        }
    }

    private void Eject(string drive)
    {
        if (_drives.TryEject(drive))
        {
            Status = Status with { Detail = Status.Detail + DiscNews.InsertNext };
        }
    }

    private void Stop()
    {
        if (_cleaning is not null)
        {
            _cleaning = null;
            TroubleRings = [];
            IsWorking = false;
            TaskbarState = TaskbarItemProgressState.None;
            Status = PageStatus.Idle("Stopped", "The copy is kept. Resume this disc goes on from there, after cleaning the disc or in another drive too.");
            StatusLine = string.Empty;
            OnPropertyChanged(nameof(CanPauseToClean));
            CopyOver();
            return;
        }

        if (_run is { } run)
        {
            Status = PageStatus.Busy("Stopping", "After the read under way, which can take a few seconds on a weak area.");
            _following?.CopyStopped = true;
            run.Cancel();
        }
    }

    private void PauseToClean()
    {
        if (_run is { } run && _cleaning is null)
        {
            _cleanAfterStop = true;
            _following?.CopyStopped = true;
            Status = PageStatus.Busy("Stopping to clean the disc", "After the read under way, which can take a few seconds on a weak area.");
            run.Cancel();
        }
    }

    // The copy is saved and stopped: open the tray, show where the trouble is, and wait for the disc to come back.
    private void WaitForCleaning(DriveDisc chosen, DiscIdentity identity, DiscCopyMap map)
    {
        var trouble = DiscTrouble.From(map.Ranges, chosen.Disc.Media, chosen.Disc.Layer0Sectors);
        _cleaning = (identity, chosen.Disc.Drive, chosen.Title);
        OnPropertyChanged(nameof(CanPauseToClean));
        RefreshList();
        TroubleRings = trouble.RingsMm;
        _resumeRings = trouble.RingsMm;
        var opened = _drives.TryEject(chosen.Disc.Drive);
        var where = trouble.Where(CultureInfo.InvariantCulture);
        var missing = trouble.MissingSectors > 0
            ? $"{Size(trouble.MissingSectors * DiscSectors.Size)} is missing in {trouble.Areas} small area{(trouble.Areas == 1 ? "" : "s")}{(where.Length > 0 ? ", " + where : "")}, circled on the disc. "
            : string.Empty;
        Status = PageStatus.Warn(
            opened ? "Clean the disc, then put it back" : "Take the disc out, clean it, and put it back",
            missing + "Wipe it with a soft lint-free cloth in straight lines from the centre outwards, never in circles, and use no cleaners. The copy goes on by itself.");
        StatusLine = "Waiting for " + chosen.Title + " to come back…";
        TaskbarState = TaskbarItemProgressState.Paused;
    }

    private async Task DiscBackAfterCleaningAsync((DiscIdentity Identity, string Drive, string Title) cleaning, DiscInDrive? disc)
    {
        if (disc is null)
        {
            return;
        }

        // The drive can't read it yet, as just after the tray closes: it is tried again shortly.
        if (disc.Identity is null)
        {
            StatusLine = "Reading " + cleaning.Title + " again; the drive needs a moment…";
            return;
        }

        if (disc.Identity is not { } identity || !identity.IsSameDisc(cleaning.Identity))
        {
            Status = PageStatus.Warn("This is another disc", $"Put {cleaning.Title} back in to go on with its copy, or Stop to keep the copy for later.");
            return;
        }

        _cleaning = null;
        TroubleRings = [];
        IsWorking = false;
        OnPropertyChanged(nameof(CanPauseToClean));
        var entry = Discs.FirstOrDefault(d => string.Equals(d.Disc.Drive, cleaning.Drive, StringComparison.OrdinalIgnoreCase)) is { } shown
            ? shown with { Disc = disc }
            : new DriveDisc(disc, cleaning.Title);
        Discs.Remove(Discs.FirstOrDefault(d => string.Equals(d.Disc.Drive, cleaning.Drive, StringComparison.OrdinalIgnoreCase))!);
        Discs.Add(entry);
        SelectedDisc = entry;
        _log.Add($"{cleaning.Title} is back after cleaning: its copy goes on.");
        _resumeCleaned = true;
        _resumeRings = TroubleRings.Count > 0 ? TroubleRings : _resumeRings;
        await BackUpAsync(again: false).ConfigureAwait(true);
    }

    private void Show(DiscCopyStatus status)
    {
        if (!_working)
        {
            return;
        }

        _copy = status;
        if (status.Phase == DiscCopyPhase.Resting)
        {
            _restUntil = DateTime.UtcNow + status.RestLeft;
        }

        SetMap(status.Ranges, status.TotalSectors, _selected?.Disc.Media ?? DiscMedia.Dvd, _selected?.Disc.Layer0Sectors ?? 0, status.Sector, status.CleanedRingsMm);
        var percent = 100.0 * status.ReadSectors / Math.Max(1, status.TotalSectors);
        var title = _selected?.Title ?? "the disc";
        TaskbarProgress = percent / 100;
        TaskbarState = status.Stalled ? TaskbarItemProgressState.Paused : TaskbarItemProgressState.Normal;
        if (status.Stalled && !_stallTold)
        {
            Notify(BackupNoticeKind.NeedsCleaning, title + " needs cleaning to go on", "Little has been read for a while. Pause to clean the disc, and the copy goes on where it was.");
        }

        _stallTold = status.Stalled;
        Status = status.Stalled
            ? PageStatus.Warn("Little is being read", "Cleaning the disc helps most here: Pause to clean the disc, and the copy goes on where it was.")
            : status.Phase is DiscCopyPhase.Sweep or DiscCopyPhase.Resting && status.Sweep > 0
                ? PageStatus.Busy("Backing up " + title, $"Weak areas can take minutes or hours. You can stop and resume any time. {Size(status.MissingSectors * DiscSectors.Size)} left.", percent)
                : PageStatus.Busy("Backing up " + title, status.Failures == 0 ? "Reading the disc." : "The first pass jumps past weak areas; later passes go back to them.", percent);
        UpdateStatusLine();
    }

    private void UpdateStatusLine()
    {
        if (_copy is not { } status || !_working)
        {
            return;
        }

        var at = Size(status.Sector * DiscSectors.Size);
        var speed = string.Create(CultureInfo.InvariantCulture, $"{status.BytesPerSecond / 1_000_000:0.0} MB/s");
        StatusLine = status.Phase switch
        {
            DiscCopyPhase.WaitingForDrive => "The drive refuses to read for now; waiting for it…",
            DiscCopyPhase.Resting => (_restUntil - DateTime.UtcNow).TotalSeconds is var left and > 0.5
                ? string.Create(CultureInfo.InvariantCulture, $"The drive needs a short rest after a failed read ({left:0} s)…")
                : "The drive needs a short rest after a failed read; trying it again…",
            DiscCopyPhase.FirstPass => status.BytesPerSecond > 0
                ? $"Reading normally{SpeedAsX(status.BytesPerSecond)} · {speed} · about {Left(status.UntriedSectors * (_selected?.Disc.Media == DiscMedia.Cd ? 2352 : DiscSectors.Size) / status.BytesPerSecond)} left"
                : "Reading normally",
            DiscCopyPhase.Sweep when status.PieceSectors < 128 => $"Weak area at {at}: reading it in small pieces",
            DiscCopyPhase.Sweep when status.Backwards => $"Pass {status.Sweep + 1}: going back over {Size(status.MissingSectors * DiscSectors.Size)} from the end",
            DiscCopyPhase.Sweep => $"Pass {status.Sweep + 1}: going over {Size(status.MissingSectors * DiscSectors.Size)} again",
            _ => string.Empty,
        };
    }

    // The speed Loadout measures, as the drive's x, and the drive's top speed for this disc, such as " · 3.8x of 8x". The
    // drive's own curve isn't used here: it can claim less than it reads (2.8x while reading 5.3 MB/s, a 3.8x).
    private string SpeedAsX(double bytesPerSecond)
    {
        if (_selected?.Disc is not { } disc || bytesPerSecond <= 0)
        {
            return string.Empty;
        }

        var oneX = 1000 * (disc.Speeds?.OneX ?? (disc.Media == DiscMedia.Cd ? 176.4 : 1385.0));
        var now = string.Create(CultureInfo.InvariantCulture, $" · {bytesPerSecond / oneX:0.0}x");
        if (disc.Speeds is not { } speeds)
        {
            return now;
        }

        var max = speeds.MaxKbPerSecond > 0 ? speeds.MaxKbPerSecond : speeds.Stretches.Select(s => Math.Max(s.StartKbPerSecond, s.EndKbPerSecond)).DefaultIfEmpty(0).Max();
        return max > 0 ? now + " of " + speeds.X(max, CultureInfo.InvariantCulture) : now;
    }

    private static string Left(double seconds) => seconds switch
    {
        < 55 => string.Create(CultureInfo.InvariantCulture, $"{Math.Max(5, Math.Ceiling(seconds / 5) * 5)} s"),
        < 90 => "1 min",
        < 3600 => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(seconds / 60)} min"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600:0.0} h"),
    };

    private void SetMap(IReadOnlyList<DiscMapRange> ranges, long sectors, DiscMedia media, long layer0, long current, IReadOnlyList<double>? cleanedRingsMm = null)
    {
        var (install, check, label) = MarkerSectors();
        Map = new DiscMapView(ranges, sectors, media, layer0, current) { CleanedRingsMm = cleanedRingsMm ?? [], InstallSector = install, CheckSector = check, InstallLabel = label };
        MapShown();
        var totals = DiscMapShades.Totals(ranges);
        var notRead = (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("AppTrack");

        // Every state is in the legend from the start, so it never grows a row during a copy; amounts change in place.
        if (Legend.Count == 0)
        {
            foreach (var shade in DiscMapBrushes.LegendOrder)
            {
                Legend.Add(new DiscMapLegendItem(shade, DiscMapBrushes.For(shade, notRead), DiscMapBrushes.Label(shade)));
            }
        }

        foreach (var item in Legend)
        {
            item.Amount = LegendSize(totals[item.Shade] * DiscSectors.Size);
        }
    }

    private string DescribeSectors(long from, long to)
    {
        var map = _map;
        var text = new StringBuilder();
        text.Append(Size(from * DiscSectors.Size))
            .Append(string.Create(CultureInfo.InvariantCulture, $" · {DiscGeometry.RadiusMm(from, map.Media, map.Layer0Sectors) / 10:0.0} cm from the centre"));
        if (DiscMapShades.Worst(map.Ranges, from, to) is { } shade)
        {
            text.Append('\n').Append(DiscMapBrushes.Label(shade));
        }

        var mm = DiscGeometry.RadiusMm(from, map.Media, map.Layer0Sectors);
        foreach (var ring in map.CleanedRingsMm.Where(r => Math.Abs(r - mm) <= 1.5).Take(1))
        {
            var back = DiscTrouble.CameBackNear(map.Ranges, ring, map.Media, map.Layer0Sectors);
            text.Append('\n').Append(back > 0 ? $"Cleaned here: {Size(back * DiscSectors.Size)} came back" : "Cleaned here: nothing has come back yet");
        }

        var files = FilesForHover();
        if (files is not null)
        {
            var (shares, _) = IsoFileTree.FilesIn(files, [(from, Math.Max(1, to - from))]);
            foreach (var share in shares.Take(2))
            {
                text.Append('\n').Append(share.File.Path);
            }
        }

        return text.ToString();
    }

    // The disc's files, read from the copy's sectors the map says it has, at most every 30 s while it is incomplete.
    private IsoFileList? FilesForHover()
    {
        if ((_files is { Complete: true }) || _filesFrom is null || DateTime.UtcNow - _filesTried < TimeSpan.FromSeconds(30))
        {
            return _files;
        }

        _filesTried = DateTime.UtcNow;
        var ranges = _map.Ranges;
        var sectors = _map.Sectors;
        var path = _filesFrom;
        var cd = path.EndsWith(DiscBackupFiles.CdImageExtension, StringComparison.OrdinalIgnoreCase);
        var raw = new byte[2352];
        try
        {
            using var image = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            _files = IsoFileTree.Read(
                (sector, destination) =>
                {
                    if (DiscMapShades.Worst(ranges, sector, sector + 1) is not { } shade || shade is DiscMapShade.NotRead or DiscMapShade.Failed)
                    {
                        return false;
                    }

                    if (!cd)
                    {
                        image.Position = sector * DiscSectors.Size;
                        image.ReadExactly(destination);
                        return true;
                    }

                    // A CD copy is raw: the data starts after the sync and header (mode 1) or the subheader too (mode 2).
                    image.Position = sector * 2352;
                    image.ReadExactly(raw);
                    raw.AsSpan(raw[15] == 1 ? 16 : 24, DiscSectors.Size).CopyTo(destination);
                    return true;
                },
                sectors);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The hover text goes without file names.
        }

        return _files;
    }

    private void Note(string line)
    {
        lock (_reportGate)
        {
            _report.Add(string.Create(CultureInfo.InvariantCulture, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}"));
        }
    }

    // Each run adds its lines to the copy's report, so a disc copied in several goes keeps one report.
    private void WriteReport(DiscBackupFiles files, DriveDisc disc, DateTime started, string result)
    {
        string[] lines;
        lock (_reportGate)
        {
            lines = [.. _report];
            _report.Clear();
        }

        try
        {
            var text = new StringBuilder();
            text.Append(CultureInfo.InvariantCulture, $"== {disc.TitleAndId}, from {disc.Disc.Drive}, started {started:yyyy-MM-dd HH:mm:ss}\n");
            foreach (var line in lines)
            {
                text.Append(line).Append('\n');
            }

            text.Append(CultureInfo.InvariantCulture, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {result}\n\n");
            File.AppendAllText(files.Report, text.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Add($"The report of {files.Name} could not be written: {ex.Message}");
        }
    }

    private void MapShown()
    {
        OnPropertyChanged(nameof(HasMap));
        OnPropertyChanged(nameof(HasPanel));
    }

    // Starts the install on the PS2 that follows the copy, when the copy has nothing missing so far: it reads the copy's
    // file as the copy fills it. Otherwise (a two-layer DVD, or a copy with gaps) the finished copy is installed instead.
    private Ps2Install? StartFollowing(DriveDisc chosen, DiscIdentity identity, DiscBackupFiles files, DiscBackup? resume)
    {
        if (identity.DiscId is not { } id
            || DiscBackupInstall.FollowingCopy(files, chosen.Title, id, chosen.Disc.Media, chosen.Disc.Sectors, chosen.Disc.Layers) is not { } item)
        {
            return null;
        }

        DiscCopyFeed feed;
        try
        {
            var known = resume is null ? null : DiscCopyMap.Load(resume.Files.Map);
            if (known is not null && (!DiscCopyFeed.CanFollow(known) || known.Sectors != chosen.Disc.Sectors))
            {
                return null;
            }

            feed = known is null ? new DiscCopyFeed(chosen.Disc.Sectors, 0) : DiscCopyFeed.For(known);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }

        var install = new Ps2Install(files.Name, _alsoTo ?? _installer.Target, identity, feed, byTick: true);
        var stride = files.IsCd ? 2352 : DiscSectors.Size;
        _log.Add($"Installing {chosen.Title} on {install.Where} as it is copied.");
        _ = RunPs2InstallAsync(install, item, _ => new DiscCopyFeedStream(feed, files.Image, stride));
        return install;
    }

    // A finished copy to the PS2: scanned and titled as the Install page does, then installed through its queue.
    private async Task InstallFinishedAsync(DiscBackup backup, Loadout.Drives.InstallTarget target, bool byTick)
    {
        try
        {
            // It counts among the installs that wait from now on, not once its game is looked at.
            Task running = Task.CompletedTask;
            using (Sending(backup, target))
            {
                if (await ScanForInstallAsync(backup, target).ConfigureAwait(true) is { } item)
                {
                    running = RunPs2InstallAsync(new Ps2Install(backup.Files.Name, target, backup.Identity, null, byTick), item, open: null);
                }
            }

            await running.ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SayNotInstalled(backup.Files.Name, backup.Files.Name, UserFacingText.Describe(ex.Message), outcome: null, target);
        }
    }

    // An install that failed is the page's news, not a line under other news: why, that the copy is there all the same, and what to press.
    private void SayNotInstalled(string title, string copy, string why, BayInstallOutcome? outcome, Loadout.Drives.InstallTarget target, bool follows = false)
    {
        string Detail(CopyOnPc there) => BackupTexts.NotInstalled(why, outcome, target, there);
        var there = CopyOf(copy, follows);
        var status = PageStatus.Warn(title + " wasn't installed", Detail(there));
        _log.Add("Back up discs: " + status.LogLine);
        InstallLine = _ps2.FirstOrDefault() is { } next ? "On " + next.Where + ": the next install starts…" : string.Empty;
        Warn(new DiscNews(DiscNewsKind.Install, copy, status, status.Headline) { Then = there == CopyOnPc.BeingMade ? Detail : null });
    }

    // The copy as the Install page's queue sees it, ready to install; null, said on the install line, when it can't be.
    private async Task<QueuePreviewItem?> ScanForInstallAsync(DiscBackup backup, Loadout.Drives.InstallTarget target)
    {
        var path = DiscBackupInstall.ScanPath(backup.Files);
        var scan = await Task.Run(() => DiscScanner.ScanAsync([new ScanInput(path, ScanDepth.File)], null, new DiscScanOptions())).ConfigureAwait(true);
        var items = await QueueTitleLookup.ApplyAsync(scan.Items, _titles, CancellationToken.None).ConfigureAwait(true);
        var found = items.Count > 0 ? items[0] : null;
        if (found is not { Status: QueueItemStatus.Ready } item)
        {
            if (!string.IsNullOrWhiteSpace(found?.Detail))
            {
                _log.Add(path + ": " + found.Detail);
            }

            SayNotInstalled(backup.Files.Name, backup.Files.Name, found?.FriendlyDetail is { Length: > 0 } why ? why : "It isn't a game image.", BayInstallOutcome.NotReady, target);
            return null;
        }

        // Nothing gave the game a name: the user names it, or it is not installed.
        if (!item.NeedsName)
        {
            return item;
        }

        if (_namer.ForInstall(item, "_Install", "Cancel") is not { } named)
        {
            InstallLine = $"{backup.Files.Name} was not installed on {target.Where}: {item.DiscId} was given no name.";
            _log.Add(InstallLine);
            return null;
        }

        _log.Add($"{item.DiscId} is named {named.DetectedTitle}, as given.");
        return named;
    }

    // Install on PS2 for the picked copies: the complete ones go into the Install page's line in the order picked, one
    // install at a time there. When some picked ones are incomplete, asks first and names them.
    private void InstallSelected()
    {
        var rows = _picked.ToList();
        var complete = rows.Where(r => r.Result != DiscBackupResult.Incomplete).ToList();
        if (complete.Count == 0)
        {
            return;
        }

        if (LeavesPs2())
        {
            return;
        }

        // Where they go is what the button says now: the question, the scans and the wait for their turn don't change it.
        Seen();
        var target = _installer.Target;
        var skipped = rows.Except(complete).ToList();
        if (skipped.Count > 0 && !_confirm(new Question(
            $"Install {Copies(complete.Count)} on {target.Where}?",
            string.Create(CultureInfo.InvariantCulture, $"{skipped.Count} of the {rows.Count} picked copies {(skipped.Count == 1 ? "is" : "are")} skipped:"),
            "_Install",
            "Cancel",
            Items: [.. skipped.Select(r => r.Name + ": incomplete")])))
        {
            return;
        }

        foreach (var row in complete)
        {
            _log.Add($"Installing {row.Name} on {target.Where} from its backup.");
        }

        // The install before that failed isn't the news while this one runs.
        if (SaysNotInstalled)
        {
            Status = NoDisc;
            ShowReady();
        }

        _ = InstallManyAsync([.. complete.Select(r => r.Backup)], target);
    }

    // Each copy is scanned in turn and put in line as soon as it is, so they install in the order picked.
    private async Task InstallManyAsync(IReadOnlyList<DiscBackup> backups, Loadout.Drives.InstallTarget target)
    {
        _titles.AskAgain();

        // All of them count among the installs that wait while each is looked at in turn.
        var coming = new Queue<IDisposable>(backups.Select(backup => Sending(backup, target)));
        try
        {
            foreach (var backup in backups)
            {
                try
                {
                    if (await ScanForInstallAsync(backup, target).ConfigureAwait(true) is { } item)
                    {
                        _ = RunInstallAsync(backup, item, target);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    SayNotInstalled(backup.Files.Name, backup.Files.Name, UserFacingText.Describe(ex.Message), outcome: null, target);
                }

                coming.Dequeue().Dispose();
            }
        }
        finally
        {
            foreach (var left in coming)
            {
                left.Dispose();
            }
        }
    }

    private async Task RunInstallAsync(DiscBackup backup, QueuePreviewItem item, Loadout.Drives.InstallTarget target)
    {
        try
        {
            await RunPs2InstallAsync(new Ps2Install(backup.Files.Name, target, backup.Identity, null, byTick: false), item, open: null).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            SayNotInstalled(item.DetectedTitle, backup.Files.Name, UserFacingText.Describe(ex.Message), outcome: null, target);
        }
    }

    // While a disc is copied that no install follows, the line under the status says where it goes afterwards, as the tick's label
    // follows the target picker and this disc doesn't.
    // Where the tick's installs go: what the target picker says as it is ticked, or, while Loadout goes to another PS2, once it is there.
    private void TakeAlsoTo()
    {
        _alsoTo = LeavesPs2() ? null : _installer.Target;
        SayAlsoTo();
    }

    /// <inheritdoc cref="InstalledGamesViewModel.LeavesPs2"/>
    internal Func<bool> LeavesPs2 { get; set; } = () => false;

    /// <inheritdoc cref="InstalledGamesViewModel.LeavesChanged"/>
    internal void LeavesChanged()
    {
        OnPropertyChanged(nameof(CanInstallBackup));
        if (_alsoInstall && _alsoTo is null)
        {
            TakeAlsoTo();
        }
    }

    private void SayAlsoTo()
    {
        if (_alsoInstall && _current is { } current && _following is null && _ps2.Count == 0 && _alsoTo is { } to)
        {
            InstallLine = _alsoLine = current.Disc.Title + " is installed on " + to.Where + " once it is copied.";
        }
    }

    private void UnsayAlsoTo()
    {
        if (_alsoLine.Length > 0 && InstallLine == _alsoLine)
        {
            InstallLine = string.Empty;
        }

        _alsoLine = string.Empty;
    }

    private void CancelInstalls()
    {
        foreach (var install in _ps2.ToList())
        {
            Cancel(install);
        }
    }

    private static void Cancel(Ps2Install install)
    {
        install.CancelledHere = true;
        install.Stop.Cancel();
    }

    // Through the Install page's queue, which runs one install at a time: this one waits for its turn there.
    private async Task RunPs2InstallAsync(Ps2Install install, QueuePreviewItem item, Func<QueuePreviewItem, Stream>? open)
    {
        _ps2.Add(install);
        OnPropertyChanged(nameof(IsInstalling));
        OnPropertyChanged(nameof(IsInstallingOnPs2));
        OnPropertyChanged(nameof(SkipCheckTip));
        if (_ps2.Count == 1)
        {
            InstallLine = "On " + install.Where + ": starting the install of " + item.DetectedTitle + "…";
        }

        BayQueueResult? result;
        string? notStarted;
        try
        {
            (result, notStarted) = await _installer.InstallNowAsync(install.Target, item, open, status => ShowInstall(install, status), Ticks.Options, install.Stop.Token).ConfigureAwait(true);
        }
        finally
        {
            _ps2.Remove(install);
            OnPropertyChanged(nameof(IsInstalling));
            OnPropertyChanged(nameof(IsInstallingOnPs2));
            OnPropertyChanged(nameof(SkipCheckTip));
            OnPropertyChanged(nameof(CanSkipCheck));
            install.Dispose();
            RefreshMarker();
        }

        // Cancelled before the install came to its game, it is cancelled all the same, and none that failed: "its copy goes on" stood over why that stopped.
        if (result is { Outcome: BayInstallOutcome.NotRun } && install.Stop.IsCancellationRequested)
        {
            result = result with { Outcome = BayInstallOutcome.Cancelled };
        }

        // A row that read the copy as it was made points at its provisional name: it goes once that install is over.
        if (install.Feed is not null && result?.Outcome != BayInstallOutcome.Installed)
        {
            _installer.Forget(item);
        }

        var title = item.DetectedTitle;
        var removed = install.ToDrive
            ? " What was written of it was deleted."
            : result is { PartialCopyLeft: true }
                ? " Loadout Bay could not remove what it had of it; the next install of it replaces that."
                : " Loadout Bay removed what it had of it.";
        var on = "on " + install.Where;
        var line = result?.Outcome switch
        {
            BayInstallOutcome.Installed => InstalledLine(install, result),
            BayInstallOutcome.AlreadyOnPs2 => $"{title} is already {on}.",
            BayInstallOutcome.Cancelled when install.Superseded => null,
            BayInstallOutcome.Cancelled when install.CopyStopped => $"The install of {title} {on} stopped with the copy.{removed}",
            BayInstallOutcome.Cancelled when install.Feed is { IsBroken: true } && !install.CancelledHere =>
                $"The install of {title} {on} stopped at the copy's first weak area.{removed} The finished copy is installed once it is complete.",
            BayInstallOutcome.Cancelled => $"The install of {title} {on} was cancelled.{removed}",
            _ => null,
        };
        if (notStarted is not null)
        {
            SayNotInstalled(title, install.Copy, notStarted, outcome: null, install.Target, install.Feed is not null);
        }
        else if (line is null && result is { Outcome: not BayInstallOutcome.Cancelled })
        {
            SayNotInstalled(title, install.Copy, BackupTexts.WhyNot(result), result.Outcome, install.Target, install.Feed is not null);
        }
        else if (line is not null)
        {
            InstallLine = line;

            // The name of its partition, or of its file, is nothing a person looks for: Logs has it.
            _log.Add("Back up discs: " + (result is { Outcome: BayInstallOutcome.Installed }
                ? $"{title} is installed {on}{(result.PartitionName is { } name ? " as " + name : string.Empty)}.{(result.CheckSkipped ? CheckSkipped : string.Empty)}"
                : line));

            // A disc now on the picked drive: the line offers to eject it.
            if (install.ToDrive && result?.Outcome is BayInstallOutcome.Installed or BayInstallOutcome.AlreadyOnPs2
                && _installer.TargetDrive is { } picked && install.Target.Is(picked))
            {
                InstallEject = picked;
            }
        }

        // The install read the PS2's list back, so the list's On PS2 column follows it.
        RefreshList();
    }

    private const string CheckSkipped = " It was not checked: its check was skipped.";

    // A game that is there now, with what Install's result says of one: what it was left without, and how to play it. That not while Loadout Bay, or
    // the drive, is needed for the next one.
    private string InstalledLine(Ps2Install install, BayQueueResult result)
    {
        var target = install.Target.AsItIsNow();
        var said = InstallQueueSummary.Installed([result], target);
        var more = _ps2.Count > 0 || (_working && _alsoInstall && !Same(_copyName, install.Copy));
        var detail = target.Drive is { } drive
            ? target.Finished(said.Detail, said.Play.Length > 0 ? target.HowToPlay(1, Loadout.Drives.InstallTarget.GetNhddlOnInstall) : string.Empty, _installer.StillWritten(drive))
            : target.Finished(said.Detail, more ? string.Empty : said.Play);
        return $"{result.Item.DetectedTitle} is on {install.Where}.{(result.CheckSkipped ? CheckSkipped : string.Empty)}{(detail.Length > 0 ? " " + detail : string.Empty)}";
    }

    // The line shows the first install this page started; one waiting behind it shows once that one is done.
    private void ShowInstall(Ps2Install install, BayInstallStatus? status)
    {
        if (_ps2.FirstOrDefault() != install)
        {
            return;
        }

        if (status is null)
        {
            InstallLine = "On " + install.Where + ": waiting for the install under way to end…";
            return;
        }

        // The last report after a check is not more sending; the result line follows it.
        if (!status.Checking && install.SawCheck)
        {
            return;
        }

        if (status.Checking)
        {
            install.SawCheck = true;
            install.Sector = (long)(status.TotalBytes / DiscSectors.Size);
            if (status.CheckedBytes is { } checkedBytes)
            {
                // Loadout Bay 0.11.0 and later say how far the check is: the CHECK marker walks the bar meanwhile.
                var now = DateTime.UtcNow;
                install.FirstChecked ??= (now, checkedBytes);
                var first = install.FirstChecked.Value;
                var seconds = (now - first.At).TotalSeconds;
                var pace = seconds >= 2 ? (checkedBytes - first.Bytes) / seconds : 0;
                InstallLine = $"On {install.Where}: checking {Size((long)checkedBytes)} of {Size((long)status.TotalBytes)}"
                    + (pace > 0 ? string.Create(CultureInfo.InvariantCulture, $" · {pace / 1_000_000:0.0} MB/s · about {Left((status.TotalBytes - checkedBytes) / pace)} left") : string.Empty);
                install.CheckSector = (long)(checkedBytes / DiscSectors.Size);
            }
            else
            {
                InstallLine = install.ToDrive
                    ? "On " + install.Where + ": all written; reading it back to check it…"
                    : "On the PS2: all sent; Loadout Bay reads it back to check it…";
            }
        }
        else
        {
            var now = DateTime.UtcNow;
            var written = status.WrittenBytes;
            if (written > 0 && install.FirstWritten is null)
            {
                install.FirstWritten = (now, written);
            }

            var rate = install.FirstWritten is { } first && (now - first.At).TotalSeconds >= 2
                ? (written - first.Bytes) / 1_000_000.0 / (now - first.At).TotalSeconds
                : 0;
            InstallLine = $"On {install.Where}: {Size((long)written)} of {Size((long)status.TotalBytes)}{(rate > 0 ? string.Create(CultureInfo.InvariantCulture, $" · {rate:0.0} MB/s") : string.Empty)}";
            install.Sector = (long)(written / DiscSectors.Size);
            install.CheckSector = -1;
        }

        OnPropertyChanged(nameof(CanSkipCheck));
        RefreshMarker();
    }

    /// <summary>The install this page started is being checked, and Loadout Bay says how far: the check can be skipped.</summary>
    public bool CanSkipCheck => _ps2.FirstOrDefault() is { CheckSector: >= 0 };

    /// <summary>Skips the rest of that check: the game stays on the PS2, not checked.</summary>
    public ICommand SkipCheckCommand { get; }

    // The bar's markers for the install that follows the disc on the map: how far it has got (PS2), or while it is
    // checked, how far its check has got (CHECK), which then takes the PS2 marker's place; -1 when none shows.
    private (long Install, long Check, string Label) MarkerSectors()
    {
        var shown = _selected?.Disc.Identity;
        var install = shown is null ? null : _ps2.FirstOrDefault(i => i.Feed is not null && i.Identity is { } id && id.IsSameDisc(shown));
        return install is null ? (-1, -1, "PS2")
            : install.CheckSector >= 0 ? (-1, install.CheckSector, install.Marker)
            : (install.Sector, -1, install.Marker);
    }

    private void RefreshMarker()
    {
        var (sector, check, label) = MarkerSectors();
        if (_map.Sectors > 0 && (_map.InstallSector != sector || _map.CheckSector != check || _map.InstallLabel != label))
        {
            Map = _map with { InstallSector = sector, CheckSector = check, InstallLabel = label };
        }
    }

    // The backup folder, with the picked copies' files picked in it when there are some; the files and the folder asked for,
    // and File Explorer opened, off the UI thread.
    private void OpenFolder() => _ = ShellFolder.ShowFilesOrFolderAsync([.. _picked.SelectMany(row => FilesOf(row.Backup))], _settings.BackupFolder);

    // The files a copy is kept as: its chd, or its iso, or a CD's bin and cue.
    private static IEnumerable<string> FilesOf(DiscBackup backup) =>
        backup.Format == DiscBackupFormat.Chd ? [backup.Files.Chd] : backup.Files.Uncompressed;

    private void ShowDetails()
    {
        if (_detailsReport is { } report && File.Exists(report))
        {
            Process.Start(new ProcessStartInfo(report) { UseShellExecute = true });
        }
    }

    /// <summary>Shows one of Windows' dialogs, true for its OK. The off-screen checks answer it themselves.</summary>
    internal Func<Microsoft.Win32.SaveFileDialog, bool> ShowDialog { get; set; } = dialog => dialog.ShowDialog() == true;

    private void SaveReport()
    {
        if (Single is not { } row)
        {
            return;
        }

        Seen();
        if (!File.Exists(row.Backup.Files.Report))
        {
            Status = PageStatus.Idle("No report for " + row.Name, "It was made before reports were kept, or its report was removed.");
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save the report of " + row.Name,
            FileName = Path.GetFileName(row.Backup.Files.Report),
            Filter = "Text files (*.txt)|*.txt",
            InitialDirectory = DialogFolder.Of(Loadout.Persistence.UserFolders.Documents),
        };
        if (!ShowDialog(dialog))
        {
            return;
        }

        try
        {
            File.Copy(row.Backup.Files.Report, dialog.FileName, overwrite: true);
            _log.Add($"Saved the report of {row.Name} as {dialog.FileName}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = PageStatus.Error("The report could not be saved", ex.Message);
        }
    }

    private void ShowReport()
    {
        Seen();
        if (Single is { } row && File.Exists(row.Backup.Files.Report))
        {
            Process.Start(new ProcessStartInfo(row.Backup.Files.Report) { UseShellExecute = true });
        }
        else if (Single is { } other)
        {
            Status = PageStatus.Idle("No report for " + other.Name, "It was made before reports were kept, or its report was removed.");
        }
    }

    // A copy in line to be converted: to a chd, or back to an iso or bin and cue. An interim one was only an iso or bin until
    // its chd is made, and that goes for good. Bytes is the room it may need on the drive. ByHand is one the person asked for, which is news itself.
    private sealed record Conversion(DiscBackupFiles Files, DiscIdentity? Identity, bool Interim, bool ToChd, long Bytes, bool ByHand);

    /// <summary>An install this page started: one following a copy (with a feed), or one of a finished copy.</summary>
    private sealed class Ps2Install(string copy, Loadout.Drives.InstallTarget target, DiscIdentity? identity, DiscCopyFeed? feed, bool byTick) : IDisposable
    {
        /// <summary>The name of the copy it is of, in the list; the one being made may get another as it is done.</summary>
        public string Copy { get; set; } = copy;

        /// <summary>Where it goes, as it was picked when it was started; it never goes anywhere else.</summary>
        public Loadout.Drives.InstallTarget Target { get; } = target;

        public DiscIdentity? Identity { get; } = identity;

        public DiscCopyFeed? Feed { get; } = feed;

        /// <summary>Started by Also install on PS2, so turning it off cancels it.</summary>
        public bool ByTick { get; } = byTick;

        /// <summary>Cancels the install: from the page, or when the copy it follows can't be followed any more.</summary>
        public CancellationTokenSource Stop { get; } = feed is null ? new CancellationTokenSource() : CancellationTokenSource.CreateLinkedTokenSource(feed.Broken);

        public bool CancelledHere { get; set; }

        /// <summary>The copy it follows was stopped, or paused for cleaning.</summary>
        public bool CopyStopped { get; set; }

        /// <summary>The copy finished before it opened it: the finished copy is installed instead.</summary>
        public bool Superseded { get; set; }

        public long Sector { get; set; } = -1;

        /// <summary>While Loadout Bay checks it and says how far: the sector its check has reached; -1 otherwise.</summary>
        public long CheckSector { get; set; } = -1;

        public (DateTime At, ulong Bytes)? FirstWritten { get; set; }

        public (DateTime At, ulong Bytes)? FirstChecked { get; set; }

        /// <summary>Everything was sent and Loadout Bay checks it, or did.</summary>
        public bool SawCheck { get; set; }

        /// <summary>Where it goes: "the PS2", or a drive's name and letter.</summary>
        public string Where => Target.Where;

        /// <summary>The map's marker for it: PS2, or the drive's letter.</summary>
        public string Marker => Target.Marker;

        public bool ToDrive => Target.Drive is not null;

        public void Dispose()
        {
            Stop.Dispose();
            Feed?.Dispose();
        }
    }
}
