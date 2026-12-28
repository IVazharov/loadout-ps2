using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Input;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Files;
using Loadout.Persistence;
using Loadout.Setup;
using Loadout.Updates;

namespace Loadout.App;

/// <summary>
/// Where the apps come from, as the window wires it: each project's list of releases on GitHub, a known app's ELF
/// with its path in the release's file, for one of NHDDL's releases, its Neutrino too, which
/// <see cref="NhddlSource"/> downloads, and for a GitHub project Loadout follows, the PS2 programs in a release's files
/// (<see cref="ReleasePrograms.FindAsync"/>, given the file and the program a copy was made from).
/// </summary>
public sealed record AppSource(
    Func<KnownApp, CancellationToken, Task<AppReleaseList>> Releases,
    Func<AppRelease, CancellationToken, Task<(byte[] Elf, string Program)>> DownloadElf,
    Func<ListedRelease, CancellationToken, Task<NhddlRelease>> Nhddl,
    Func<ListedRelease, string?, string?, CancellationToken, Task<ReleaseProgramsFound>> Programs);

/// <summary>
/// How the Apps page's Put Loadout Bay on the hard disk… ended for PS2 Setup: its status, and whether it went as far as
/// sending Loadout Bay, so that the PS2 may have changed and PS2 Setup reads it again.
/// </summary>
public sealed record PutBayOutcome(PageStatus Status, bool Touched)
{
    /// <summary>
    /// True when the Apps page was busy and did nothing: PS2 Setup then shows its own busy line, which goes once the page's
    /// work ends, never this status, which would stay.
    /// </summary>
    public bool AppsBusy { get; init; }
}

/// <summary>
/// The Apps page: the apps on the PS2 (in OPL's Apps tab or started by a launcher's menu), read through Loadout Bay, with Loadout Bay's own row first;
/// MORE APPS, the known apps and the GitHub projects this PC follows that aren't there, each with Install; Add an app
/// (its three ways in are in AppsViewModel.Add.cs); and for the selected row, its
/// details and what can be done with it: Update…, Restore previous version…, Remove…, and for Loadout Bay, adding it
/// to a launcher's menu or putting it on the hard disk. <see cref="AppsPage"/> holds the rules and the words.
/// Loadout Bay closes a connection that waits 30 seconds, so a change reads the PS2 on one connection, closes it before
/// any question, and plans and makes the change on another; <see cref="AppChanges"/> notes each write, so a failure
/// says what changed.
/// </summary>
public sealed partial class AppsViewModel : ObservableObject, IDisposable
{
    private readonly Func<string> _hostFor;
    private readonly Func<Question, bool> _confirm;
    private readonly Func<Question, int?> _choose;
    private readonly Func<Question, string?> _askText;
    private readonly OperationLog _log;
    private readonly Func<bool> _online;
    private readonly AppSource _source;
    private readonly NhddlSource _nhddl;
    private readonly LoaderFileStore _hashes;
    private readonly Func<byte[]?> _bundledBay;
    private readonly BayFinder _finder;
    private readonly Func<Task<PageStatus?>> _updateBay;

    // What the last Update Loadout Bay came to where it wasn't updated or not saved, for the read after it; null for nothing.
    private PageStatus? _updateNews;
    private readonly Func<bool> _installing;
    private readonly Func<bool> _reading;
    private readonly Func<VersionChoiceSetup, VersionPick?> _chooseVersion;
    private readonly Func<Question, QuestionAnswer?> _answer;
    private readonly FollowedAppStore _followed;
    private readonly SetupCopyStore _copies;
    private readonly Action<string, IReadOnlyList<CutShortFind>> _cutShortFound;
    private readonly Action<string, BayConsoleInfo> _connected;
    private readonly BayTurn _turn;
    private Loadout.Files.FilesPutRights? _filesPutRights;
    private Loadout.Files.OplMoveLook? _oplLook;
    private readonly Loadout.Files.FindsLine<PageStatus> _findsLine = new();
    private bool _outdated;

    // That this page's last read got no answer: while it stands, going back to the page asks nothing by itself.
    private NoAnswerAt? _noAnswer;

    // The last read failed: the apps shown are from the one before.
    private bool _fromBefore;
    private readonly Dictionary<string, AppReleaseList> _lists = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _checking = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _couldnt = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<FollowedApp> _followedApps = [];
    private ElfHashCache _elfHashes = new();

    // The PS2 the hashes are of: another at the same address has files of its own under the same paths.
    private ListedPs2? _elfHashesPs2;
    private CancellationTokenSource? _work;

    // The wait for Loadout Bay's turn, while the page waits, which Cancel stops.
    private CancellationTokenSource? _turnWait;
    private PageStatus _before = PageStatus.Idle(string.Empty);
    private Snapshot? _read;

    /// <summary>The Files tab's copies and records on this PC, by which the menu's item leaves a file on the USB stick that a rename cut short holds.</summary>
    public Loadout.Files.PcCopies? PcCopies { get; init; }

    /// <summary>Where the copies of a launcher's settings go on this PC, in Settings' files backups folder (<see cref="SetupCopies.RootIn"/>), asked for at each change.</summary>
    public required Func<string> CopiesRoot { get; init; }

    /// <summary>The folder on this PC an app is copied to before it is removed, the Files tab's.</summary>
    public required Func<string> FilesFolder { get; init; }

    /// <summary>What removes an app, on the connections it is given: the Files tab's own delete (<see cref="AppRemoval"/>).</summary>
    public required Func<Func<CancellationToken, Task<LoadoutBayClient>>, FilesRunner> Deletes { get; init; }

    /// <summary>Why nothing may be written into a folder now, as its drive "is being prepared for the PS2"; null when it may.</summary>
    public Func<string, string?>? FolderHeld { get; set; }

    private Mode _mode = Mode.NotConnected;
    private string _theirVersion = string.Empty;
    private bool _finding;
    private bool _updatingBay;
    private bool _noCancel;
    private AppRow? _selected;
    private PageStatus _status;
    private string _summary = string.Empty;

    // The busy line BayIsBusy left in the status (its token: the very instance), what it stands for, and what the status said
    // before it, which comes back once nothing keeps Loadout Bay busy (J5).
    private PageStatus? _busyLine;
    private BayBusy _busyShown;
    private PageStatus? _beforeBusy;

    public AppsViewModel(
        Func<string> hostFor,
        Func<Question, bool> confirm,
        Func<Question, int?> choose,
        Func<Question, string?> askText,
        OperationLog log,
        Func<bool> online,
        AppSource source,
        NhddlSource nhddl,
        LoaderFileStore hashes,
        Func<byte[]?> bundledBay,
        Action<FoundBay> useBay,
        Func<Task<PageStatus?>> updateBay,
        Func<bool> installing,
        Func<bool> reading,
        Func<VersionChoiceSetup, VersionPick?> chooseVersion,
        Func<Question, QuestionAnswer?> answer,
        FollowedAppStore followed,
        SetupCopyStore copies,
        Action<string, IReadOnlyList<CutShortFind>> cutShortFound,
        Action<string, BayConsoleInfo> connected,
        BayTurn turn)
    {
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _connected = connected ?? throw new ArgumentNullException(nameof(connected));
        _hostFor = hostFor ?? throw new ArgumentNullException(nameof(hostFor));
        _answer = answer ?? throw new ArgumentNullException(nameof(answer));
        _followed = followed ?? throw new ArgumentNullException(nameof(followed));
        _copies = copies ?? throw new ArgumentNullException(nameof(copies));
        _cutShortFound = cutShortFound ?? throw new ArgumentNullException(nameof(cutShortFound));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _choose = choose ?? throw new ArgumentNullException(nameof(choose));
        _askText = askText ?? throw new ArgumentNullException(nameof(askText));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _online = online ?? throw new ArgumentNullException(nameof(online));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _nhddl = nhddl ?? throw new ArgumentNullException(nameof(nhddl));
        _hashes = hashes ?? throw new ArgumentNullException(nameof(hashes));
        _bundledBay = bundledBay ?? throw new ArgumentNullException(nameof(bundledBay));
        ArgumentNullException.ThrowIfNull(useBay);
        _finder = new BayFinder(hostFor, confirm, choose, useBay, log);
        _updateBay = updateBay ?? throw new ArgumentNullException(nameof(updateBay));
        _installing = installing ?? throw new ArgumentNullException(nameof(installing));
        _reading = reading ?? throw new ArgumentNullException(nameof(reading));
        _chooseVersion = chooseVersion ?? throw new ArgumentNullException(nameof(chooseVersion));
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        CancelCommand = new RelayCommand(() =>
        {
            if (_turnWait is { } wait)
            {
                wait.Cancel();
            }
            else if (_work is { } work)
            {
                work.Cancel();
            }
            else
            {
                _filesPutRights?.Cancel();
            }
        });
        AddFromGitHubCommand = new AsyncRelayCommand(AddFromGitHubAsync);
        AddFromFileCommand = new AsyncRelayCommand(AddFromFileAsync);
        AddFromFolderCommand = new AsyncRelayCommand(AddFromFolderAsync);
        UpdateCommand = new AsyncRelayCommand(UpdateAsync);
        VersionsCommand = new AsyncRelayCommand(VersionsAsync);
        RestoreCommand = new AsyncRelayCommand(RestoreAsync);
        RemoveCommand = new AsyncRelayCommand(RemoveAsync);
        AddBayEntryCommand = new AsyncRelayCommand(AddBayEntryAsync);
        PutBayOnDiskCommand = new AsyncRelayCommand(PutBayOnDiskAsync);
        FindBayCommand = new AsyncRelayCommand(FindBayAsync);
        UpdateBayCommand = new AsyncRelayCommand(UpdateBayAsync);
        _status = NotConnected();
        _followedApps = ListFollowed();
    }

    private const string NotConnectedHeadline = "Not connected";

    private enum Mode
    {
        NotConnected,
        NeedsNewerBay,
        Connected,
    }

    /// <summary>The apps on the PS2, Loadout Bay's row first.</summary>
    public ObservableCollection<AppRow> Apps { get; } = new();

    /// <summary>MORE APPS: the known apps that aren't on the PS2, each with Install.</summary>
    public ObservableCollection<AvailableApp> Available { get; } = new();

    /// <summary>Connect, Connect again and F5: reads the apps from Loadout Bay at the address in Settings.</summary>
    public ICommand RefreshCommand { get; }

    /// <summary>Stops a download or a send that is running, or the page's wait for Loadout Bay.</summary>
    public ICommand CancelCommand { get; }

    public ICommand UpdateCommand { get; }

    /// <summary>The panel's Versions…: the version dialog for the selected copy.</summary>
    public ICommand VersionsCommand { get; }

    public ICommand RestoreCommand { get; }

    public ICommand RemoveCommand { get; }

    /// <summary>Loadout Bay's row: adds it to a launcher's menu, or lets PS2BBL start it.</summary>
    public ICommand AddBayEntryCommand { get; }

    /// <summary>Loadout Bay's row: puts this Loadout's Loadout Bay into OPL's Apps tab on the hard disk.</summary>
    public ICommand PutBayOnDiskCommand { get; }

    /// <summary>The empty state's Find the PS2, as on Installed Games.</summary>
    public ICommand FindBayCommand { get; }

    /// <summary>The card for a Loadout Bay too old to list apps: Connect on Installed Games, which offers to update it.</summary>
    public ICommand UpdateBayCommand { get; }

    public AppRow? SelectedApp
    {
        get => _selected;
        set
        {
            if (SetField(ref _selected, value))
            {
                OnPropertyChanged(nameof(HasSelection));
            }
        }
    }

    public bool HasSelection => _selected is not null;

    public PageStatus Status
    {
        get => _status;
        private set
        {
            var was = _status;
            SetField(ref _status, value);
            _findsLine.Now(value, value.Kind == StatusKind.Busy);
            OnPropertyChanged(nameof(ShownStatus));
            OnPropertyChanged(nameof(ShowsStatus));
            if ((was?.OplRuns, was?.LinkIsNext) != (value.OplRuns, value.LinkIsNext))
            {
                foreach (var name in new[] { nameof(EmptyHeadline), nameof(EmptyDetail), nameof(ConnectIsPrimary), nameof(ShowsConnectButtons), nameof(ShowsUpdateButton), nameof(UpdateIsPrimary) })
                {
                    OnPropertyChanged(name);
                }
            }
        }
    }

    /// <summary>The page header's summary, such as "3 APPS · 3.8 MB FREE IN OPL'S PARTITION".</summary>
    public string Summary
    {
        get => _summary;
        private set => SetField(ref _summary, value);
    }

    /// <summary>"Connect", or "Connect again" once Loadout reached Loadout Bay, too old as it may be.</summary>
    public string ConnectLabel => _read is null && _mode != Mode.NeedsNewerBay ? "_Connect" : "_Connect again";

    /// <summary>
    /// Amber until the PS2's apps are read, and while those shown are from before; a plain button after it, and while the too-old card's Update
    /// Loadout Bay is the thing to do, or the PS2 changes OPL's partition, or Loadout is on its way to another PS2. Plain too beside the empty state's
    /// amber Connect: one of them is.
    /// </summary>
    public bool ConnectIsPrimary => _mode != Mode.NeedsNewerBay && (_read is null || _fromBefore) && !Status.OplRuns && Going() is null && !(ShowsEmpty && ShowsConnectButtons);

    /// <summary>True once the apps were read: the page shows the list instead of its empty state.</summary>
    public bool ShowsList => _mode == Mode.Connected;

    public bool ShowsEmpty => _mode != Mode.Connected;

    /// <summary>True while the Loadout Bay that answers is too old to list apps: the empty state offers to update it.</summary>
    public bool NeedsNewerBay => _mode == Mode.NeedsNewerBay;

    public bool HasAvailable => Available.Count > 0;

    /// <summary>True while a game installs on the PS2 and its apps aren't shown: the card says that, with nothing to press.</summary>
    public bool WaitsForInstall => _mode != Mode.Connected && _installing();

    // The same while the PS2 changes OPL's partition: to start Loadout Bay the PS2 would be switched off in the middle of it.
    private bool WaitsForOpl => _mode != Mode.Connected && !WaitsForInstall && Status.OplRuns;

    // Not on the way to another PS2: this one's stays as it is then.
    private bool OffersNewerBay => NeedsNewerBay && Going() is null;

    /// <summary>The card's Update Loadout Bay.</summary>
    public bool ShowsUpdateButton => OffersNewerBay && !WaitsForInstall && !WaitsForOpl;

    /// <summary>It is amber, but where the status has what comes first (<see cref="PageStatus.LinkIsNext"/>).</summary>
    public bool UpdateIsPrimary => !Status.LinkIsNext;

    /// <summary>The card's Connect and Find the PS2.</summary>
    public bool ShowsConnectButtons => !NeedsNewerBay && !WaitsForInstall && !WaitsForOpl && Going() is null;

    /// <summary>
    /// Whether the toolbar's Connect or Connect again is on: not while the page runs something, nor while a game installs on the PS2, nor on the way to
    /// another PS2, whose Connect is Installed Games'.
    /// </summary>
    public bool CanConnect => IsIdle && !_installing() && !LeavesPs2() && Going() is null;

    /// <summary>What Connect does, or while a game installs why it is off.</summary>
    public string ConnectTip => _installing()
        ? AppsPage.BayInstalling.Headline + ". " + AppsPage.BayInstalling.Detail
        : "Reads the PS2's apps from Loadout Bay at the address in Settings. Without one, it looks for the PS2 on your network.";

    public string EmptyHeadline => WaitsForInstall ? SetupTexts.PageWaits : WaitsForOpl ? Going()?.Headline ?? OplChanges.Headline : OffersNewerBay ? "Update Loadout Bay to manage apps" : NamedNotConnected()?.Headline ?? "Connect to see the PS2's apps";

    // Nothing reads the apps by itself once that is done, also where this Loadout follows it.
    private static SetupCard OplChanges { get; } = FilesTexts.OplChangesCard("its apps");

    public string EmptyDetail =>
        WaitsForInstall ? AppsPage.AppsLater
        : WaitsForOpl ? Going()?.Detail ?? OplChanges.Detail
        : OffersNewerBay ? "Loadout sends Loadout Bay " + ProductInfo.Version + " to the PS2, then reads its apps."
        : NamedNotConnected()?.Detail ?? BaySearch.Start(hasAddress: !BayFinder.ConnectLooks(_hostFor()));

    public bool IsBusy => _work is not null;

    /// <summary>What the page changes on the PS2 now, by name, from the press that began it: closing Loadout asks; null while it only reads.</summary>
    public string? Changing { get; private set; }

    /// <summary>True while that goes from the PS2.</summary>
    public bool IsRemoving { get; private set; }

    /// <summary>
    /// True while PS2 Setup's Memory cards tab runs a card job that uses Loadout Bay: the page doesn't start using it then
    /// (<see cref="BayIsBusy"/>). MainViewModel sets it.
    /// </summary>
    public Func<bool> CardJobRuns { get; set; } = () => false;

    /// <summary>
    /// The put-right at a Connect (C17-2), which the page's read runs on its connection, and where its news goes besides the
    /// page's status (PS2 Setup's Memory cards tab, whose cards are read again). MainViewModel sets them.
    /// </summary>
    public CardPutRights? PutRights { get; set; }

    /// <summary>The look for the Files tab's changes cut short after a Connect, which this page shows and cancels while it runs nothing itself; set by MainViewModel.</summary>
    public Loadout.Files.FilesPutRights? FilesPutRights
    {
        get => _filesPutRights;
        set
        {
            _filesPutRights = value;
            if (value is not null)
            {
                value.LineChanged += (_, _) => OnLookChanged();
                value.Looked += (_, _) => _findsLine.Came(Status, Status.Kind == StatusKind.Busy);
                value.Found += (_, _) => OnLookChanged();
            }
        }
    }

    /// <summary>The look at the last change of OPL's partition after a Connect, whose line and finding this page shows; set by MainViewModel.</summary>
    public Loadout.Files.OplMoveLook? OplLook
    {
        get => _oplLook;
        set
        {
            _oplLook = value;
            if (value is not null)
            {
                value.LineChanged += (_, _) => OnLookChanged();
                value.Looked += (_, _) => _findsLine.Came(Status, Status.Kind == StatusKind.Busy);
                value.Found += (_, _) => OnLookChanged();
            }
        }
    }

    /// <summary>
    /// What the status panel shows: <see cref="Status"/>, or a look's line over it (<see cref="PageStatus.Under"/>), or then what the Connect
    /// found of OPL's partition (<see cref="PageStatus.UnderOpl"/>), or that changes wait on the Files tab (<see cref="PageStatus.UnderFinds"/>),
    /// where Core's <see cref="Loadout.Files.FindsLine{T}"/> lets it. On the way to another PS2, not that this one's Loadout Bay is too old.
    /// </summary>
    public PageStatus ShownStatus => NeedsNewerBay && Status.Kind != StatusKind.Busy && Going() is { } going ? PageStatus.Idle(going.Headline, going.Detail)
        : Status.Under(_filesPutRights?.Line).Under(_oplLook?.Line)
        .UnderOpl(_findsLine.MayCover(Status) ? _oplLook?.FindingOf(_read?.Info.ConsoleKey) : null)
        .UnderFinds(_findsLine.MayCover(Status) ? _filesPutRights?.Finds : null);

    /// <summary>Whether the panel stands there: not while the page's card says the same of the PS2 picked, that it isn't connected and what to do.</summary>
    public bool ShowsStatus => ShowsList || OffersNewerBay || NamedNotConnected() is not { } named || ShownStatus != named;

    private void OnLookChanged()
    {
        OnPropertyChanged(nameof(ShownStatus));
        OnPropertyChanged(nameof(ShowsStatus));
        OnPropertyChanged(nameof(CanCancel));
    }

    /// <summary>The page changed something on the PS2: an app added, updated or removed, or Loadout Bay put on the hard disk.</summary>
    public event EventHandler? Ps2Changed;

    /// <summary>Loadout Bay was put into OPL's Apps tab on the hard disk, for whichever page asked: nothing offers it any more.</summary>
    public event EventHandler? BayPutOnDisk;

    /// <summary>The address and version of the Loadout Bay the page read last; null before a read.</summary>
    public (string Host, string Version)? Bay => _read is { } read ? (read.Host, read.BayVersion) : null;

    /// <inheritdoc cref="PutRights"/>
    public Action<Loadout.Cards.CardNews?> PutRightDone { get; set; } = _ => { };

    /// <summary>
    /// True while Cancel can stop what runs: not while the apps are read again after a change, nor while Loadout Bay's
    /// entry is added to the launchers' settings, which isn't stopped halfway; always while the page waits for Loadout Bay.
    /// </summary>
    public bool CanCancel => _work is not null ? !_noCancel || _turnWait is not null : _filesPutRights?.Line is not null;

    public bool IsIdle => _work is null && !_finding && !_updatingBay;

    /// <summary>
    /// Add an app ▾, and MORE APPS' Install, are on once the page has read the PS2, while nothing else runs, unless Loadout
    /// Bay sees no hard disk with OPL's partition (<see cref="AppsPage.CantInstall"/>), where apps go.
    /// </summary>
    public bool CanAdd => IsIdle && ShowsList && CantInstall is null;

    /// <summary>
    /// Add an app ▾'s tooltip while it is off: before the PS2 was read, or on a PS2 without OPL's partition; null, none,
    /// while it is on.
    /// </summary>
    public string? AddTip => ShowsList ? CantInstall : OffersNewerBay ? "Update Loadout Bay first." : "Connect to the PS2 first.";

    // Why nothing can be installed on the PS2 read (AppsPage.CantInstall); null when it can, or before a read.
    private string? CantInstall => _read is { } read ? AppsPage.CantInstall(new AppsScene(read.Apps, read.Info, read.Entry, read.BayVersion) { OplWaits = read.OplWaits }) : null;

    public bool IsFinding => _finding;

    public string FindLabel => _finding ? BaySearch.Searching : BaySearch.ButtonLabel;

    /// <summary>Stops a run that is still going. The window calls this when it closes.</summary>
    public void Dispose()
    {
        _work?.Cancel();
        foreach (var command in new[] { RefreshCommand, AddFromGitHubCommand, AddFromFileCommand, AddFromFolderCommand, UpdateCommand, VersionsCommand, RestoreCommand, RemoveCommand, AddBayEntryCommand, PutBayOnDiskCommand, FindBayCommand, UpdateBayCommand })
        {
            (command as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// The page opened: once Loadout has connected on Installed Games, the apps are read without a second Connect;
    /// afterwards Connect again and F5 read them again, and so does opening the page after PS2 Setup's Files tab changed what it lists.
    /// </summary>
    public void Opened(bool connected)
    {
        OnPropertyChanged(nameof(EmptyDetail));

        // A Loadout Bay too old for the page is asked again only once another one may run, as after the way to a bigger OPL partition.
        var again = _outdated && (_read is not null || _mode == Mode.NeedsNewerBay);

        // While Installed Games still reads (covers after Connect), the read waits for its end, when this is called again.
        // A first read beside a job of PS2 Setup's says that Loadout Bay is busy; one after a change waits for the job's end.
        if (_noAnswer?.Stands(_hostFor()) != true && ((again && SetupBusy.AppsWords(BusyNow()) is null) || (connected && _read is null && _mode != Mode.NeedsNewerBay)) && IsIdle && !_reading() && !_installing())
        {
            // Once: a read that fails says that the list is from before.
            _outdated = false;
            RefreshCommand.Execute(null);
        }
    }

    /// <summary>
    /// What this page's list goes by was changed: an app's folder, or a menu's or OPL's settings, on PS2 Setup's Files tab, or OPL's partition, as another
    /// page's Connect found. What an update of Loadout Bay came to is from before that too, where no read has told it yet.
    /// </summary>
    internal void IsOutdated() => (_outdated, _updateNews) = (true, null);

    /// <summary>Loadout Bay answered Installed Games' Connect, by its version: where the page had one too old for it and this is another, it reads as it is opened next.</summary>
    internal void BayAnswered(string? version) => _outdated |= NeedsNewerBay && version is not null && version != _theirVersion;

    /// <summary>What the PS2 said of its setup at this page's last read; null before one.</summary>
    internal BayConsoleInfo? ReadInfo => _read?.Info;

    /// <summary>The way to a bigger OPL partition for something of that many bytes that had no room in it; null where Loadout can't make it bigger.</summary>
    public Func<long, OplWay?> Bigger { get; init; } = _ => null;

    /// <summary>"Make OPL's partition bigger…" in a question, which it closes: goes there once the page has ended what asked.</summary>
    public Action<OplWay> ChangeOplSize { get; init; } = _ => { };

    private PageStatus NotConnected() => _installing()
        ? PageStatus.Idle(SetupTexts.Waiting.Headline, SetupTexts.Waiting.Detail)
        : NamedNotConnected() ?? PageStatus.Idle(NotConnectedHeadline, BaySearch.Start(hasAddress: !BayFinder.ConnectLooks(_hostFor())));

    // --- Reading ---

    private Task RefreshAsync() => RefreshAsync(looks: true);

    // Connect, which looks for the PS2 on the network first where Settings has no address (looks). With met, for a job of this page's that another
    // page asked for: a PS2 that isn't the one picked is told there, and nothing is asked about it.
    // What an update of Loadout Bay just came to stands in place of what the read after it says; not in place of why it couldn't read.
    private async Task RefreshAsync(bool looks, Action<ListedPs2>? met = null)
    {
        if (!IsIdle)
        {
            return;
        }

        var host = _hostFor().Trim();
        if (host.Length == 0)
        {
            if (looks && BayFinder.ConnectLooks(host))
            {
                await FindAndConnectAsync();
                return;
            }

            (Status, _updateNews) = (PageStatus.NoAddress, null);
            return;
        }

        if (BayIsBusy())
        {
            return;
        }

        var news = _updateNews;
        _updateNews = null;

        // The put-right runs here unless Installed Games' Connect, which this read follows, has just run it (F6).
        IReadOnlyList<Loadout.Cards.CardFinding> found = [];
        var putRight = PutRights?.ShouldFind(host) == true;
        using var work = Begin(PageWork.Reads);
        Status = PageStatus.Busy("Reading the PS2's apps", "Loadout Bay at " + host + ".");
        var another = false;
        try
        {
            using var turn = await TakeTurnAsync(work.Token);
            using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: work.Token);
            Snapshot read;
            try
            {
                read = await ReadAsync(bay, host, work.Token, own: true);
            }
            catch (LoadoutBayException ex) when (ex.NeedsNewerBay)
            {
                ShowNeedsNewerBay(bay.Hello.Version, news);
                return;
            }

            Show(read);
            _outdated = false;
            Status = news ?? ReadStatus(read);
            await CheckCutShortAsync(bay, host);

            // A Connect: the card changes cut short are put right first, on this connection, before anything else writes to
            // OPL's partition (C17-2); then the PS2 is noted, and its automatic backup asked or run in Loadout Bay's background
            // turn once this read lets go of it.
            if (putRight && PutRights is { } putRights)
            {
                // It isn't stopped halfway, as it may be putting OPL's card back (F8).
                SetCanCancel(false);
                found = await putRights.FindAsync(bay, read.Info);
            }

            _connected(host, read.Info);
        }
        catch (LoadoutBayException ex) when (ex.Status == BayWire.StatusProtocolMismatch && ex.Theirs is { } theirs)
        {
            ShowNeedsNewerBay(theirs.Version, news);
        }
        catch (LoadoutBayException ex)
        {
            var why = ex.Unreachable ? BaySearch.NoAnswerCheckAddress(host) : ex.Message;
            Status = PageStatus.NotRead(ex, PageStatus.Error(ex.Unreachable ? Ps2Texts.CantReach(Ps2Name()) : ex.OnButSilent ? BaySearch.DoesntAnswer : "Couldn't read the PS2's apps", _read is null ? why : why + " The list is from before.") with
            {
                Link = ex.Unreachable ? SetupTexts.SettingsLink : string.Empty,
                LogPath = ex.LogNote,
            });
            _noAnswer = NoAnswerAt.After(ex, host);
            IsFromBefore();
        }
        catch (AnotherPs2Answered ex)
        {
            another = met is null;
            met?.Invoke(ex.Ps2);
            Status = PageStatus.Idle(Ps2Texts.NotConnected, Ps2Texts.AnotherAtItsAddress(Ps2Name(), host, ex.Ps2.ConsoleKey));
        }
        catch (OperationCanceledException)
        {
            Status = PageStatus.Warn("Reading cancelled", "Connect again reads the apps.");
        }
        finally
        {
            End();
            if (!ReferenceEquals(Status, news))
            {
                _log.Add(Status.LogLine);
            }
        }

        if (another)
        {
            await ConnectForThis(status => Status = status);
            return;
        }

        // The questions about saves that may not be whole come once the read is on screen and the turn is released.
        if (found.Count > 0 && PutRights is { } answers)
        {
            await AnswerPutRightAsync(answers, host, found);
        }

        await FetchLatestAsync();
    }

    // The put-right's findings at this page's Connect (C17-2): its questions asked and answered, each answer in a turn of its
    // own, the page busy meanwhile with each answer's busy line; then its news in the page's status, and on PS2 Setup.
    private async Task AnswerPutRightAsync(CardPutRights putRights, string host, IReadOnlyList<Loadout.Cards.CardFinding> found)
    {
        Loadout.Cards.CardNews? news = null;
        try
        {
            using (Begin(PageWork.Reads))
            {
                SetCanCancel(false);
                try
                {
                    news = await putRights.AnswerAsync(host, found, busy => Status = PageStatus.Of(busy));
                }
                finally
                {
                    End();
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // An error nothing handled (F9) skips nothing that follows.
            ErrorLog.Write("Put right", ex);
            _log.Add("Unexpected error: " + ex.Message + " Details are in " + ErrorLog.FileName + ".");
        }

        if (news is not null)
        {
            Status = PageStatus.Of(news);
        }

        PutRightDone(news);
    }

    // The console, its apps (an ELF whose size and time didn't change isn't read again) and Loadout Bay's entry.
    // The page's own read (own) goes on only with the PS2 picked; a job's is on a connection to the PS2 the page shows.
    private async Task<Snapshot> ReadAsync(LoadoutBayClient bay, string host, CancellationToken cancellationToken, bool own = false)
    {
        var info = await bay.GetConsoleInfoAsync(cancellationToken);
        if (own && !GoesOn(host, info.ConsoleKey))
        {
            throw new AnotherPs2Answered(ListedPs2.Of(host, info), bay.Hello.Version);
        }

        var ps2 = ListedPs2.Of(host.ToUpperInvariant(), info);
        if (ps2 != _elfHashesPs2)
        {
            _elfHashes = new ElfHashCache();
            _elfHashesPs2 = ps2;
        }

        var apps = await PsApps.ReadAsync(bay, info, _hashes, cancellationToken, _elfHashes, _followedApps, savedBay: true);
        var entry = await LauncherConfigs.PlanAsync(bay, info, cancellationToken);
        Learn(apps);
        return new Snapshot(host, bay.Hello.Version, info, apps, entry, await bay.WhyOplWaitsAsync(cancellationToken: cancellationToken));
    }

    // After the page's read, on its connection, the saves of PS2 Setup cut short through this address (the next Connect
    // on any page looks for them): the first takes the status, with the link to PS2 Setup, which hears of them all, or
    // that there are none, and through which address. It isn't stopped halfway, as it clears the notes it settles; a failure is only logged.
    private async Task CheckCutShortAsync(LoadoutBayClient bay, string host)
    {
        SetCanCancel(false);
        try
        {
            var whole = new List<string>();
            var finds = await CutShort.CheckAsync(bay, host, _copies, CancellationToken.None, whole);
            if (finds.Count > 0)
            {
                var (headline, detail) = SetupTexts.CutShortElsewhere(finds[0]);
                Status = PageStatus.Warn(headline, detail) with { Link = SetupTexts.CutShortLink };
            }
            else if (SetupTexts.SavedWhole(whole) is { } saved)
            {
                // A save once cut short that reads back whole: said once, as the check the save promised.
                Status = PageStatus.Ok(saved.Headline, saved.Detail);
            }

            _cutShortFound(host, finds);
        }
        catch (Exception ex) when (ex is LoadoutBayException or Microsoft.Data.Sqlite.SqliteException)
        {
            _log.Add("Loadout couldn't check whether a save of PS2 Setup was cut short: " + LoadoutBayException.LogTextOf(ex));
        }
        finally
        {
            SetCanCancel(true);
        }
    }

    // A copy whose loadout.cfg names a GitHub project this PC neither follows nor stopped following teaches it, with no
    // question: a line in Logs says so.
    private void Learn(IReadOnlyList<PsApp> apps)
    {
        try
        {
            foreach (var learned in _followed.Learn(apps))
            {
                if (apps.FirstOrDefault(app => string.Equals(app.Follow?.Repository, learned.Repository, StringComparison.OrdinalIgnoreCase)) is { } copy)
                {
                    _log.Add(AddApp.Learned(learned, copy));
                }
            }
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _log.Add("The GitHub projects the PS2's apps come from could not be remembered: " + ex.Message);
        }

        _followedApps = ListFollowed();
    }

    // The GitHub projects this PC follows, in the order they were added; none when they can't be read.
    private IReadOnlyList<FollowedApp> ListFollowed()
    {
        try
        {
            return _followed.List();
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _log.Add("The GitHub projects Loadout follows could not be read: " + ex.Message);
            return [];
        }
    }

    // Reads the apps again after a change, saying so under the change's news, which stays; it can't be cancelled. When
    // that read fails, the news says the list is from before. Whatever goes wrong here is only logged, so the page never
    // stays busy.
    private async Task ReadAgainAsync(string? select)
    {
        Ps2Changed?.Invoke(this, EventArgs.Empty);
        var news = Status;
        var host = _hostFor().Trim();
        if (host.Length == 0)
        {
            return;
        }

        SetCanCancel(false);
        Status = PageStatus.Busy(news.Headline, "Reading the apps again…");
        var read = false;
        try
        {
            // Only its wait for Loadout Bay can be cancelled.
            using var turn = await TakeTurnAsync(CancellationToken.None);
            using var bay = await LoadoutBayClient.ConnectAsync(host);
            Show(await ReadAsync(bay, host, CancellationToken.None), select);
            read = true;
        }
        catch (OperationCanceledException)
        {
            _log.Add("The apps weren't read again after the change: " + BayTurn.Cancelled);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Add("The apps weren't read again after the change: " + LoadoutBayException.LogTextOf(ex));
        }
        finally
        {
            SetCanCancel(true);
            Status = read ? news : news with { Detail = AppsPage.ListNotReadAgain(news.Detail) };
            if (!read)
            {
                IsFromBefore();
            }
        }
    }

    // Cancel shows only while it can stop what runs.
    private void SetCanCancel(bool can)
    {
        _noCancel = !can;
        OnPropertyChanged(nameof(CanCancel));
    }

    // Loadout Bay's turn (BayTurn) for one connection or call of the page, to dispose right after it: at once while nothing
    // else uses Loadout Bay; else Cancel stops the wait (an OperationCanceledException, as the action's own Cancel), from its
    // first moment, and once it has lasted about a second (TurnWait) the status says "Waiting for Loadout Bay" and for what,
    // until the wait ends and what it said before comes back.
    private async Task<IDisposable> TakeTurnAsync(CancellationToken cancellationToken)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        PageStatus? shown = null;
        var waiting = new TurnWait(
            holder =>
            {
                _turnWait = holder is null ? null : wait;
                OnPropertyChanged(nameof(CanCancel));
            },
            holder =>
            {
                shown ??= Status;
                Status = holder is { } other ? PageStatus.WaitingFor(other, BayUse.Apps) : shown;
            });
        return await _turn.TakeAsync(BayUse.Apps, waiting, wait.Token);
    }

    private void Show(Snapshot read, string? select = null)
    {
        (_read, _fromBefore) = (read, false);
        _mode = Mode.Connected;
        Rebuild(select);
        OnModeChanged();
    }

    // The rows from the last read and the releases known now; the same row stays selected.
    private void Rebuild(string? select = null)
    {
        if (_read is not { } read)
        {
            return;
        }

        var key = select ?? _selected?.Key;
        var scene = Scene(read);
        Apps.Clear();
        foreach (var view in AppsPage.Rows(scene))
        {
            Apps.Add(new AppRow(view));
        }

        Available.Clear();
        var cantInstall = AppsPage.CantInstall(scene);
        foreach (var known in AppsPage.Available(scene))
        {
            Available.Add(new AvailableApp(
                known,
                AppsPage.Line(known, scene),
                new AsyncRelayCommand(() => InstallAsync(known)),
                new AsyncRelayCommand(() => ChooseVersionAsync(known)),
                AppVersions.HasChoice(known, scene.ReleasesOf(known)),
                known.IsFollowed ? new AsyncRelayCommand(() => StopFollowingAsync(known)) : null,
                cantInstall));
        }

        // The first row where none was selected, so the details below always say something. It doesn't take the keyboard.
        SelectedApp = Apps.FirstOrDefault(row => string.Equals(row.Key, key, StringComparison.OrdinalIgnoreCase)) ?? Apps.FirstOrDefault();
        Summary = AppsPage.Summary(scene);
        OnPropertyChanged(nameof(HasAvailable));
    }

    private AppsScene Scene(Snapshot read) =>
        new(read.Apps, read.Info, read.Entry, read.BayVersion)
        {
            OplWaits = read.OplWaits,
            CheckForUpdates = _online(),
            Releases = new Dictionary<string, AppReleaseList>(_lists, StringComparer.OrdinalIgnoreCase),
            Checking = new HashSet<string>(_checking, StringComparer.OrdinalIgnoreCase),
            CouldntCheck = new Dictionary<string, string>(_couldnt, StringComparer.OrdinalIgnoreCase),
            OwnBayVersion = ProductInfo.Version,
            ChangelogUrl = AboutViewModel.ChangelogUrl,
            Followed = [.. _followedApps.Select(app => app.Preset)],
        };

    // The status after a read: the apps counted, or, on a PS2 without OPL's partition, a plain note that apps need it.
    private PageStatus ReadStatus(Snapshot read)
    {
        var scene = Scene(read);
        var (headline, detail, ok) = AppsPage.ReadStatus(scene);

        // Said by itself only where it can be helped, and while the next thing to go there may not fit.
        var way = ok && AppsPage.IsGettingFull(scene) ? Bigger(0) : null;
        return (ok ? PageStatus.Ok(headline == Ps2Texts.Connected(null) ? Ps2Texts.Connected(Ps2Name()) : headline, way is null ? detail : AppsPage.AlmostFull(detail)) : PageStatus.Idle(headline, detail)).WithWay(way) with { LogPath = read.Host };
    }

    private void ShowNeedsNewerBay(string version, PageStatus? news)
    {
        _theirVersion = version;
        _mode = Mode.NeedsNewerBay;
        _read = null;
        Apps.Clear();
        Available.Clear();
        SelectedApp = null;
        Summary = string.Empty;
        Status = news ?? TooOldStatus();
        OnModeChanged();
    }

    private PageStatus TooOldStatus() => PageStatus.Warn("Loadout Bay " + _theirVersion + " can't list apps", "This Loadout manages apps with Loadout Bay " + ProductInfo.Version + ".");

    private void IsFromBefore()
    {
        _fromBefore = true;
        OnPropertyChanged(nameof(ConnectIsPrimary));
    }

    private void OnModeChanged()
    {
        OnPropertyChanged(nameof(ShowsList));
        OnPropertyChanged(nameof(ShowsEmpty));
        OnPropertyChanged(nameof(NeedsNewerBay));
        OnPropertyChanged(nameof(EmptyHeadline));
        OnPropertyChanged(nameof(EmptyDetail));
        OnPropertyChanged(nameof(ConnectLabel));
        OnPropertyChanged(nameof(ConnectIsPrimary));
        OnPropertyChanged(nameof(HasAvailable));
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(AddTip));
    }

    // With the update check on, after each read of the apps, the releases of each project with a copy on the PS2 that
    // this run hasn't read (AppsPage.ToCheck), so one first seen later is read too: one call each. Its rows say
    // "Checking…" while it is read, and "Couldn't check" when it can't be.
    private async Task FetchLatestAsync()
    {
        if (_mode != Mode.Connected || _read is not { } read)
        {
            return;
        }

        var presets = AppsPage.ToCheck(Scene(read));
        if (presets.Count == 0)
        {
            return;
        }

        _checking.UnionWith(presets.Select(app => app.Repository));
        if (IsIdle)
        {
            Rebuild();
        }

        foreach (var app in presets)
        {
            try
            {
                await ListAsync(app, fresh: true, CancellationToken.None);
            }
            catch (GitHubDownloadException ex)
            {
                _couldnt[app.Repository] = ex.Message;
                _log.Add(app.Name + "'s releases could not be read on GitHub: " + ex.Message);
            }
            finally
            {
                _checking.Remove(app.Repository);
            }
        }

        if (IsIdle)
        {
            Rebuild();
        }
    }

    // --- Releases ---

    // A project's releases, read once a run unless fresh; the rows show them for the rest of the run.
    private async Task<AppReleaseList> ListAsync(KnownApp app, bool fresh, CancellationToken cancellationToken)
    {
        if (!fresh && _lists.TryGetValue(app.Repository, out var known))
        {
            return known;
        }

        var list = await _source.Releases(app, cancellationToken);
        _lists[app.Repository] = list;
        _couldnt.Remove(app.Repository);
        return list;
    }

    // Reads a project's releases for an action: from this run's read when the check is on, else fresh, as the press
    // is what allows asking GitHub. False, with the status saying why, when GitHub couldn't be read.
    private async Task<AppReleaseList?> ListForAsync(KnownApp app, string name, CancellationToken cancellationToken)
    {
        Status = PageStatus.Busy("Reading " + name + "'s releases on GitHub…", "Nothing on the PS2 changes until Loadout sends it.");
        try
        {
            return await ListAsync(app, fresh: !_online() || !_lists.ContainsKey(app.Repository), cancellationToken);
        }
        catch (GitHubDownloadException ex)
        {
            _couldnt[app.Repository] = ex.Message;
            Status = PageStatus.Error("Couldn't read " + name + "'s releases on GitHub", ex.Message + " Nothing on the PS2 changed.");
            return null;
        }
    }

    // What a release puts on the PS2: a known app's ELF (NHDDL's with Neutrino), or for a GitHub project Loadout
    // follows, the program found in its files (for a copy, the one in the place of its own, else the one the user
    // picks) with the files beside it; null when none was found or the pick was cancelled, the status saying so.
    private async Task<Payload?> DownloadAsync(ListedRelease release, PsApp? copy, string name, Run run, CancellationToken cancellationToken)
    {
        var usable = release.Usable ?? throw new GitHubDownloadException(release.Tag + " has no file Loadout can use.");
        if (usable.App.IsFollowed)
        {
            return await ProgramAsync(release, copy, name, run, cancellationToken) is { } found
                ? new Payload(found.Program.Elf, found.Program.Files, found.Program.Path) { Found = found.Program, Picked = found.Picked }
                : null;
        }

        if (usable.App.Id == KnownApps.Nhddl.Id)
        {
            var nhddl = await _source.Nhddl(release, cancellationToken);
            var package = await _nhddl.Download(nhddl, cancellationToken);
            RememberNhddl(package);
            return new Payload(package.NhddlElf, AppInstaller.NeutrinoFiles(package), "nhddl.elf");
        }

        var (elf, program) = await _source.DownloadElf(usable, cancellationToken);
        return new Payload(elf, [], program);
    }

    // The copy's loadout.cfg: the release put on the PS2 and how the copy follows its project; for a followed project,
    // the release file the program came from and its place in it.
    private static AppFollowRecord FollowRecord(ListedRelease release, FollowMode mode, Payload payload) =>
        payload.Found is { } program
            ? AppFollow.For(release.Usable!, release.Tag, mode, program)
            : AppFollow.For(release.Usable!, release.Tag, mode, payload.Program, Convert.ToHexStringLower(SHA256.HashData(payload.Elf)));

    // NHDDL and Neutrino are known by their SHA-256s on the PS2 later, as when they go onto a drive.
    private void RememberNhddl(NhddlPackage package)
    {
        try
        {
            _hashes.Remember(Convert.ToHexStringLower(SHA256.HashData(package.NhddlElf)), KnownApps.Nhddl.Id, package.Release.Nhddl);
            if (package.Neutrino.FirstOrDefault(entry => !entry.IsDirectory && entry.Name.Equals("neutrino.elf", StringComparison.OrdinalIgnoreCase)) is { } neutrino)
            {
                _hashes.Remember(Convert.ToHexStringLower(SHA256.HashData(neutrino.Data)), "neutrino", package.Release.Neutrino);
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            _log.Add("Which NHDDL and Neutrino Loadout downloaded could not be remembered: " + ex.Message);
        }
    }

    // --- Actions ---

    // MORE APPS' Install: the preset's own way, under its own name, beside any copy there; the version dialog when that
    // name is taken.
    private Task InstallAsync(KnownApp known) => ChoiceAsync(known, null, ask: false);

    // MORE APPS' ▾ → Choose a version…, once its menu has closed.
    private async Task ChooseVersionAsync(KnownApp known)
    {
        await MenuClosedAsync();
        await ChoiceAsync(known, null, ask: true);
    }

    // A followed project's release as its own app's: a list read once for the project (by From GitHub…, or for another
    // copy) names whichever app it was read for, and the texts and the copy's name go by this one.
    private static ListedRelease For(KnownApp app, ListedRelease release) =>
        app.IsFollowed && release.Usable is { } usable && !ReferenceEquals(usable.App, app) ? release with { Usable = usable with { App = app } } : release;

    // The panel's Versions…: another release beside the copy, or in its place, or only another way of following it.
    private Task VersionsAsync() =>
        _selected is { CanChangeVersion: true, App: { Known: { } known, IsRemoved: false } app } ? ChoiceAsync(known, app, ask: true) : Task.CompletedTask;

    private async Task ChoiceAsync(KnownApp preset, PsApp? copy, bool ask)
    {
        var host = _hostFor().Trim();
        if (!IsIdle || _read is not { } read || host.Length == 0 || BayIsBusy())
        {
            return;
        }

        var name = copy is null ? preset.Title : AppsPage.AppName(copy, read.Apps);
        if (Waits(read, name + (copy is null ? " wasn't installed" : " wasn't changed")))
        {
            return;
        }

        var run = new Run(new AppChanges(name), name + " wasn't installed");
        using var work = Begin(PageWork.Changes(name));
        try
        {
            if (await ListForAsync(preset, copy is null ? preset.Name : name, work.Token) is not { } list)
            {
                return;
            }

            if (ask && !AppVersions.HasChoice(preset, list) && (copy is null || AppsPage.FollowOf(copy) is not { Way: FollowWay.Keep }))
            {
                // Its releases were read only now: a project with only rolling builds has nothing to choose. What gets
                // the newest: Update… while a copy is on the PS2, else Install.
                var onPs2 = copy is not null || read.Apps.Any(app => !app.IsRemoved && app.Known is { } its && AppsPage.SameProject(its, preset));
                var (headline, detail) = AddApp.NoChoice(name, onPs2);
                Status = PageStatus.Ok(headline, detail);
                return;
            }

            var setup = new VersionChoiceSetup(preset, list, read.Apps)
            {
                Copy = copy,
                WhyNotInPlace = copy is null ? string.Empty : AppsPage.WhyNotInPlace(Scene(read), copy),
            };

            // Install never replaces anything: it puts the preset's own release beside any copy, under a name that is
            // never taken, and asks only when that release can't be had.
            if (!ask && AppVersionChoice.OneClick(setup) is { } install)
            {
                var folder = string.Equals(install.Name, preset.Title, StringComparison.Ordinal) ? preset.Folder : AppInstaller.FolderFor(install.Name);
                await InstallCopyAsync(host, For(preset, install.Release), install.Mode, install.Name, folder, run, work.Token);
                return;
            }

            // The dialog stands for itself: what the page showed before stays behind it.
            Status = _before;
            if (_chooseVersion(setup) is not { } pick || AppVersionChoice.Target(setup, pick) is not { } target || AppVersionChoice.Mode(setup, pick) is not { } way)
            {
                return;
            }

            var chosen = For(preset, target);

            if (AppVersionChoice.IsSave(setup, pick))
            {
                // A followed copy whose release holds several programs may take another of them instead; Save says
                // what failed in its own words.
                run.Headline = name + " wasn't changed";
                if (!chosen.Usable!.App.IsFollowed || !await SwitchProgramAsync(host, read, copy!, chosen, way, list, run, work.Token))
                {
                    await SaveFollowAsync(host, copy!, chosen, way, run, work.Token);
                }
            }
            else if (pick.InPlace)
            {
                // The dialog's Replace was the yes: only the warning for an app a launcher starts, and room, ask more.
                await ReplaceAsync(host, read, copy!, chosen, way, list, run, work.Token, fromDialog: true);
            }
            else
            {
                var title = pick.Name.Trim();
                await InstallCopyAsync(host, chosen, way, title, AppInstaller.FolderFor(title), run, work.Token);
            }
        }
        catch (Exception ex) when (Reported(ex))
        {
            Status = Failure(ex, run.Headline, run.Changes, run.Update);
        }
        finally
        {
            await FinishAsync(run);
        }
    }

    // Update…: the newest release of the copy's way, in its place.
    private async Task UpdateAsync()
    {
        var host = _hostFor().Trim();
        if (!IsIdle || _read is not { } read || _selected?.App is not { Known: { } known } app || host.Length == 0 || BayIsBusy())
        {
            return;
        }

        var name = AppsPage.AppName(app, read.Apps);
        if (Waits(read, name + " wasn't updated"))
        {
            return;
        }

        var run = new Run(new AppChanges(name), name + " wasn't updated") { Update = true };
        using var work = Begin(PageWork.Changes(name));
        try
        {
            if (await ListForAsync(known, name, work.Token) is not { } list)
            {
                return;
            }

            // The newest of the copy's way; a kept copy only ever gets the release it keeps.
            var mode = AppsPage.FollowOf(app) ?? AppVersions.DefaultFollow(known);
            if (AppsPage.UpdateTarget(app, list) is not { } newest)
            {
                Status = PageStatus.Error(name + " wasn't updated", "GitHub has no release of " + name + " Loadout can use. Nothing on the PS2 changed.");
                return;
            }

            var release = For(known, newest);
            if (app.KnownBy == AppKnownBy.Hash && app.Version is { } version && AppsPage.Same(app, release))
            {
                // Known up to date for the rest of the run: its row offers no Update… now.
                Rebuild();
                Status = PageStatus.Ok(name + " is up to date", "GitHub has nothing newer than " + AppsPage.VersionPhrase(known, version) + " on the PS2. Nothing changed.");
                return;
            }

            await ReplaceAsync(host, read, app, release, mode, list, run, work.Token);
        }
        catch (Exception ex) when (Reported(ex))
        {
            Status = Failure(ex, run.Headline, run.Changes, run.Update);
        }
        finally
        {
            await FinishAsync(run);
        }
    }

    // An app's change while it isn't known which partition OPL uses: said at once, before anything is asked or downloaded.
    private bool Waits(Snapshot read, string headline)
    {
        if (AppsPage.NotNow(Scene(read), headline) is not { } waits)
        {
            return false;
        }

        Status = PageStatus.Of(waits);
        _log.Add(Status.LogLine);
        return true;
    }

    // After an action: the result logged, the apps read again when anything on the PS2 may have changed, and then the
    // releases of a project a copy of which is new on the page.
    private async Task FinishAsync(Run run)
    {
        try
        {
            LogResult();
            if (run.Touched)
            {
                await ReadAgainAsync(run.Select);
            }
        }
        finally
        {
            End();
        }

        await FetchLatestAsync();
    }

    // A new copy of a release, under its own name and folder, with its loadout.cfg.
    private async Task InstallCopyAsync(string host, ListedRelease release, FollowMode mode, string title, string folder, Run run, CancellationToken cancellationToken)
    {
        var preset = release.Usable!.App;
        var followed = preset.IsFollowed;
        if (followed)
        {
            // A GitHub project's app goes by the name this PC follows it as, or a new one's by the name it is given, its
            // version left out.
            var name = _followedApps.Any(app => string.Equals(app.Repository, preset.Repository, StringComparison.OrdinalIgnoreCase)) ? preset.Name : FollowedApps.NameFor(preset, title, release.Version);
            preset = FollowedApps.Preset(preset.Repository, name, mode, preset.AssetPattern, preset.Program);
        }

        run.Headline = title + " wasn't installed";
        var target = AppsPage.Target(preset, release.Version);
        Status = PageStatus.Busy("Downloading " + AppsPage.Appositive(target) + " from GitHub…", "Nothing on the PS2 changes until Loadout sends it.");
        if (await DownloadAsync(release, null, title, run, cancellationToken) is not { } payload)
        {
            return;
        }

        if (payload.Found is { Asset: { } file } program)
        {
            // Its program keeps its own name in the app's folder, and the release file it came from finds it again.
            preset = FollowedApps.Preset(preset.Repository, preset.Name, mode, file.Name, program.Path);
        }

        Status = PageStatus.Busy("Reading the PS2's apps…");
        var read = await ReadForPlanAsync(host, cancellationToken);
        AppInstallPlan Make(Snapshot now) => AppInstaller.Plan(now.Apps, now.Info, preset, title, payload.Bytes, Scene(now).BayHasEntry, payload.Extras.Count, folder);
        var plan = Make(read);
        if (plan.Kind != AppPlanKind.Install && read.Apps.Any(app => !app.IsRemoved && string.Equals(app.Folder, plan.Folder, StringComparison.OrdinalIgnoreCase)))
        {
            Status = PageStatus.Error(run.Headline, "Another app is where " + title + " goes. Choose another name, then try again. Nothing on the PS2 changed.");
            return;
        }

        if (payload.Found is { } found && AddApp.CantWrite(found, plan.ElfName) is { } cant)
        {
            // Checked before any room is made: a name Loadout Bay can't write would stop the send halfway.
            Status = PageStatus.Error(run.Headline, cant.Body + " Nothing on the PS2 changed.");
            return;
        }

        if (!RoomFor(plan, read, title, run.Changes))
        {
            return;
        }

        // The change is planned again on the connection that makes it.
        using var turn = await TakeTurnAsync(cancellationToken);
        using var bay = await ConnectToListedAsync(host, cancellationToken);
        var now = await ReadAsync(bay, host, cancellationToken);
        var final = Make(now);
        if (!SamePlace(plan, final))
        {
            Status = Changed(run.Headline);
            return;
        }

        run.Touched = true;
        if (await SendAsync(bay, final, plan.Fits ? [] : plan.BackupsThatWouldFit, now.Apps, payload, title, title, target, confirmed: false, run.Changes, cancellationToken, FollowRecord(release, mode, payload)))
        {
            var another = read.Apps.Any(other => !other.IsRemoved && other.Known is { } known && AppsPage.SameProject(known, preset));
            var (headline, detail) = followed && !another ? AddApp.Added(title, mode) : AppsPage.Installed(preset, read.Apps, title);
            Status = PageStatus.Ok(headline, AddApp.WithLeftOut(detail, payload.Found));
            run.Select = final.Folder;
            _log.Add(target + " was downloaded from GitHub, checked, and put on the PS2 in " + final.Path + ".");
            if (followed)
            {
                Remember(preset, mode, payload, add: true);
            }
        }
    }

    // A GitHub project Loadout follows from now on, once a copy of it is put on the PS2 (add: From GitHub…, or MORE
    // APPS), or, for one it follows already, with the program the user picked, which a newer release's is found by. An
    // update of a copy of a project this PC stopped following doesn't follow it again.
    private void Remember(KnownApp preset, FollowMode mode, Payload payload, bool add)
    {
        if (payload.Found is not { Asset: { } file } program)
        {
            return;
        }

        try
        {
            var known = _followedApps.FirstOrDefault(app => string.Equals(app.Repository, preset.Repository, StringComparison.OrdinalIgnoreCase));
            if (known is null && add)
            {
                _followed.Follow(new FollowedApp(preset.Repository, preset.Name, mode, file.Name, program.Path));
                _log.Add("Loadout follows " + preset.Repository + " now, as " + preset.Name + ".");
            }
            else if (known is not null && payload.Picked)
            {
                _followed.Follow(known with { File = file.Name, Program = program.Path });
            }
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            _log.Add("Loadout could not remember that it follows " + preset.Repository + ": " + ex.Message);
        }

        _followedApps = ListFollowed();
    }

    // A release in place of a copy (Update…, or Versions… → In place): the warning for the app a launcher starts, which
    // puts Loadout Bay on the hard disk and adds its item first where needed, else Update…'s plain question, and none
    // after the version dialog's Replace; the old one kept. An older release is put back, not updated, and a copy
    // Loadout named after its version takes the new version's name.
    private async Task ReplaceAsync(
        string host,
        Snapshot read,
        PsApp app,
        ListedRelease release,
        FollowMode mode,
        AppReleaseList list,
        Run run,
        CancellationToken cancellationToken,
        bool fromDialog = false,
        Payload? ready = null,
        string? switchedTo = null)
    {
        var known = release.Usable!.App;
        var name = AppsPage.AppName(app, read.Apps);
        var launched = app.StartedBy.Count > 0;
        var older = AppsPage.IsOlder(app, release, list);
        run.Headline = name + (fromDialog || older ? " wasn't replaced" : " wasn't updated");
        run.Update = true;
        run.Select = app.Folder;
        var scene = Scene(read);
        var target = AppsPage.Target(known, release.Version);
        var putOnDisk = launched && !scene.BayOnHardDisk;
        if (launched && scene.Entry.State == BayEntryState.CantAdd)
        {
            Status = PageStatus.Error(run.Headline, scene.Entry.Why + " Nothing on the PS2 changed.");
            return;
        }

        // A file GitHub gives no SHA-256 for: the note in the question (the version dialog said it already).
        var noChecksum = AppsPage.NoChecksum(app, release);
        var question = launched
            ? AppsPage.UpdateLauncherApp(scene, app, target, putOnDisk, replace: fromDialog, backTo: older ? AppsPage.ReleaseText(release, known) : null, noChecksum: noChecksum && !fromDialog)
            : fromDialog ? null
            : AppsPage.UpdateApp(app, read.Apps, known, release.Version, target, AppsPage.RenamedTitle(app, release, read.Apps), older, noChecksum);

        // The question stands for itself: what the page showed before stays behind it.
        Status = _before;
        if (question is not null && !_confirm(AskOnPs2(question, destructive: false)))
        {
            return;
        }

        var bayElf = putOnDisk ? _bundledBay() : null;
        if (putOnDisk && bayElf is null)
        {
            Status = NoBundledBay();
            return;
        }

        Status = PageStatus.Busy("Downloading " + AppsPage.Appositive(target) + " from GitHub…", "Nothing on the PS2 changes until Loadout sends it.");
        if ((ready ?? await DownloadAsync(release, app, name, run, cancellationToken)) is not { } payload)
        {
            return;
        }

        if (!fromDialog && payload.Found is { } same && string.Equals(same.Sha256, app.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            // A project's archive built again with no change: its program is the one on the PS2, so it isn't sent, and
            // only the copy's loadout.cfg names the new release, so its row doesn't offer it again.
            using (await TakeTurnAsync(cancellationToken))
            using (var noted = await ConnectToListedAsync(host, cancellationToken))
            {
                var there = await ReadAsync(noted, host, cancellationToken);
                if (there.Apps.FirstOrDefault(other => string.Equals(other.Folder, app.Folder, StringComparison.OrdinalIgnoreCase)) is not { Sha256: { } sha } copy
                    || !string.Equals(sha, same.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    Status = Changed(run.Headline);
                    return;
                }

                run.Touched = true;
                await AppInstaller.SaveFollowAsync(noted, copy, FollowRecord(release, mode, payload), cancellationToken, run.Changes);
            }

            var (headline, detail) = AddApp.SameProgram(name, release);
            Status = PageStatus.Ok(headline, detail);
            if (payload.Picked)
            {
                Remember(known, mode, payload, add: false);
            }

            return;
        }

        // What is on the PS2 now, and whether it all fits, before anything changes.
        Status = PageStatus.Busy("Reading the PS2's apps…");
        var fresh = await ReadForPlanAsync(host, cancellationToken);
        if (fresh.Apps.FirstOrDefault(other => string.Equals(other.Folder, app.Folder, StringComparison.OrdinalIgnoreCase)) is not { } now)
        {
            Status = PageStatus.Error(run.Headline, name + " isn't on the PS2 any more. Nothing on the PS2 changed.");
            return;
        }

        // A title Loadout gave after the version follows it into title.cfg, whose old one Loadout Bay keeps.
        var renamed = AppsPage.RenamedTitle(now, release, fresh.Apps);
        var title = renamed ?? (AppTitleConfig.IsTitle(now.Title) ? now.Title : known.Title);
        var room = AppInstaller.Plan(fresh.Apps, fresh.Info, known, title, payload.Bytes, bayHasLauncherEntry: true, payload.Extras.Count, now.Folder);
        if (room.Kind == AppPlanKind.Refused)
        {
            Status = PageStatus.Error(run.Headline, room.Reason + " Nothing on the PS2 changed.");
            return;
        }

        if (payload.Found is { } found && AddApp.Clash(found, room.ElfName, name) is { } clash)
        {
            // The program keeps the name of the one it replaces, and a file of that name comes with it.
            Status = PageStatus.Error(run.Headline, clash + " Versions… can put it beside " + name + " as a separate app. Nothing on the PS2 changed.");
            return;
        }

        if (payload.Found is { } program && AddApp.CantWrite(program, room.ElfName) is { } cant)
        {
            // Checked before any room is made: a name Loadout Bay can't write would stop the send halfway.
            Status = PageStatus.Error(run.Headline, cant.Body + " Nothing on the PS2 changed.");
            return;
        }

        if (bayElf is not null)
        {
            // Loadout Bay's copy on the hard disk, and the room its next update keeps, come first.
            var together = room.Needed + bayElf.Length + (2 * AppInstaller.FileOverheadBytes) + bayElf.Length + BayUpgrade.SaveOverheadBytes;
            if (fresh.Info.OplFreeBytes < together)
            {
                var way = Bigger(together);
                var (headline, detail) = AppsPage.DoesntFitWithBay(name, together, fresh.Info.OplFreeBytes, bigger: way is not null);
                Status = PageStatus.Error(headline, detail + " Nothing on the PS2 changed.").WithWay(way);
                return;
            }
        }
        else if (!RoomFor(room, fresh, name, run.Changes))
        {
            return;
        }

        var deleteFirst = room.Fits ? [] : room.BackupsThatWouldFit;
        if (bayElf is not null)
        {
            Status = PageStatus.Busy("Putting Loadout Bay on the hard disk…");
            await PutBayAsync(host, bayElf, run.Changes, () => run.Touched = true, cancellationToken);
            _log.Add("Loadout Bay " + ProductInfo.Version + " was put on the hard disk, in OPL's Apps tab.");
        }

        // The change is planned again on the connection that makes it.
        using var turn = await TakeTurnAsync(cancellationToken);
        using var bay = await ConnectToListedAsync(host, cancellationToken);
        run.Touched = true;
        var current = await ReadAsync(bay, host, cancellationToken);
        IReadOnlyList<BayEntrySpot> added = [];
        if (launched)
        {
            if (current.Entry.State == BayEntryState.CantAdd)
            {
                Status = Stopped(run.Headline, current.Entry.Why, run.Changes, update: true);
                return;
            }

            if (current.Entry.State == BayEntryState.CanAdd)
            {
                Status = PageStatus.Busy(AppsPage.Adding(current.Entry.Missing));
                // Not cancelled halfway: the settings files are small, and each written one must be told.
                var result = await AddEntryAsync(bay, host, current.Info);
                LogEntry(result);
                run.Changes.EntriesAdded(result.Files, result.Added || result.AlreadyThere, result.Perhaps);
                if (!result.Added && !result.AlreadyThere)
                {
                    Status = Stopped(run.Headline, result.Reason, run.Changes, update: true);
                    return;
                }

                added = current.Entry.Missing;
            }
        }

        var has = await LauncherConfigs.HasEntryAsync(bay, current.Info, cancellationToken);
        if (launched && !has)
        {
            Status = Stopped(run.Headline, "Loadout Bay isn't in a menu it could be started from.", run.Changes, update: true);
            return;
        }

        if (current.Apps.FirstOrDefault(other => string.Equals(other.Folder, app.Folder, StringComparison.OrdinalIgnoreCase)) is null)
        {
            Status = Stopped(run.Headline, name + " isn't on the PS2 any more.", run.Changes, update: true);
            return;
        }

        var plan = AppInstaller.Plan(current.Apps, current.Info, known, title, payload.Bytes, has, payload.Extras.Count, now.Folder);
        if (plan.Kind is AppPlanKind.NeedsBayEntry or AppPlanKind.Refused)
        {
            Status = Stopped(run.Headline, plan.Reason, run.Changes, update: true);
            return;
        }

        if (!await SendAsync(bay, plan, deleteFirst, current.Apps, payload, title, name, target, confirmed: launched, run.Changes, cancellationToken, FollowRecord(release, mode, payload), keepTitle: renamed is null))
        {
            return;
        }

        // Another program of the same release, picked in Versions…, is no update.
        var (done, said) = launched
            ? AppsPage.UpdatedLauncherApp(now, known, added, bayElf is not null)
            : switchedTo is not null ? AddApp.Switched(name, switchedTo, release)
            : AppsPage.Replaced(now, read.Apps, release, renamed, older);
        Status = PageStatus.Ok(done, AddApp.WithLeftOut(said, payload.Found));
        _log.Add(target + " was downloaded from GitHub, checked, and put on the PS2 in place of " + now.ElfPath + ", whose old file Loadout Bay kept.");
        if (known.IsFollowed && payload.Picked)
        {
            Remember(known, mode, payload, add: false);
        }
    }

    // Versions… → In place with the release the copy has: only its loadout.cfg changes.
    private async Task SaveFollowAsync(string host, PsApp app, ListedRelease release, FollowMode mode, Run run, CancellationToken cancellationToken)
    {
        var name = AppsPage.AppName(app, _read?.Apps ?? [app]);
        run.Headline = name + " wasn't changed";
        run.Select = app.Folder;
        using var turn = await TakeTurnAsync(cancellationToken);
        using var bay = await ConnectToListedAsync(host, cancellationToken);
        var now = await ReadAsync(bay, host, cancellationToken);
        if (now.Apps.FirstOrDefault(other => string.Equals(other.Folder, app.Folder, StringComparison.OrdinalIgnoreCase)) is not { Sha256: { } sha } current
            || !string.Equals(sha, app.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            Status = Changed(run.Headline);
            return;
        }

        var usable = release.Usable!;
        var program = app.Follow is { } old && string.Equals(old.File, usable.Asset.Name, StringComparison.Ordinal) ? old.Program
            : usable.AssetIsElf ? string.Empty : usable.App.ElfName;
        // A followed project's copy keeps the file and the place its program came from, which its record names.
        var record = usable.App.IsFollowed && app.Follow is { } own
            ? own with { Mode = mode, Release = release.Tag, Published = release.Published, Sha256 = sha, AppId = null }
            : AppFollow.For(usable, release.Tag, mode, program, sha);
        run.Touched = true;
        await AppInstaller.SaveFollowAsync(bay, current, record, cancellationToken, run.Changes);
        var (headline, detail) = AppsPage.Saved(name, mode, release);
        Status = PageStatus.Ok(headline, detail);
        _log.Add(headline + ": " + current.Path + "/" + AppFollow.FileName + " says so.");
    }

    private async Task RestoreAsync()
    {
        var host = _hostFor().Trim();
        if (!IsIdle || _read is not { } read || _selected?.App is not { HasBackup: true } app || host.Length == 0 || BayIsBusy())
        {
            return;
        }

        var name = AppsPage.AppName(app, read.Apps);
        if (Waits(read, name + " wasn't put back"))
        {
            return;
        }

        var question = AppsPage.Restore(Scene(read), app);
        if (!_confirm(AskOnPs2(question, destructive: false)))
        {
            return;
        }

        var changes = new AppChanges(name);
        using var work = Begin(PageWork.Changes(name));
        var touched = false;
        try
        {
            Status = PageStatus.Busy("Putting back the previous " + name + "…");
            using var turn = await TakeTurnAsync(work.Token);
            using var bay = await ConnectToListedAsync(host, work.Token);
            touched = true;
            await AppInstaller.RestoreAsync(bay, app, confirmed: app.StartedBy.Count > 0, work.Token, changes, _elfHashes);
            Status = app.IsRemoved
                ? PageStatus.Ok(name + " is back in OPL's Apps tab", "It's the version it had before it was removed.")
                : PageStatus.Ok(name + " is back to its previous version", "The version it replaced is kept, so Restore previous version switches back.");
        }
        catch (Exception ex) when (Reported(ex))
        {
            Status = Failure(ex, name + " wasn't put back", changes);
        }
        finally
        {
            try
            {
                LogResult();
                if (touched)
                {
                    await ReadAgainAsync(app.Folder);
                }
            }
            finally
            {
                End();
            }
        }
    }

    // Remove…: the app's folder goes as the Files tab deletes one (AppRemoval): counted, asked about, copied to this PC whole and checked, and only then
    // deleted, no connection open while the question stands. The page changes something from the press on, so the drive of the copies stays in.
    private async Task RemoveAsync()
    {
        var host = _hostFor().Trim();
        if (!IsIdle || _read is not { } read || _selected?.App is not { CanRemove: true } app || host.Length == 0 || BayIsBusy())
        {
            return;
        }

        var name = AppsPage.AppName(app, read.Apps);
        if (Waits(read, name + " wasn't removed"))
        {
            return;
        }

        if (FolderHeld?.Invoke(FilesFolder()) is { } held)
        {
            Status = PageStatus.Of(AppsPage.NotRemoved(name, FilesTexts.CopiesDriveBusy(held)));
            _log.Add(Status.LogLine);
            return;
        }

        using var work = Begin(PageWork.Removes(name));
        var (listed, runs, touched, logged) = (Listed, false, false, false);
        OtherPs2Exception? other = null;
        var lines = new Progress<CardNews>(line =>
        {
            // One told late says nothing over the end.
            if (runs)
            {
                Status = PageStatus.Of(line);
            }
        });
        var runner = Deletes(async token =>
        {
            try
            {
                return await listed.ConnectAsync(host, cancellationToken: token).ConfigureAwait(false);
            }
            catch (OtherPs2Exception ex)
            {
                other = ex;
                throw;
            }
        });
        PcAwake.Keep();
        try
        {
            // Files its copy couldn't read end it with nothing deleted, and the next question names them. A no to that one leaves the news of it.
            FilesResult? before = null;
            while (true)
            {
                Status = PageStatus.Busy("Looking at " + name + " on the PS2…");
                var plan = await RunAsync(() => AppRemoval.PlanAsync(runner, app, host, _hashes, _elfHashes, _followedApps, before?.AgainDelete, lines, work.Token));
                if (plan is null)
                {
                    (Status, touched) = (Changed(name + " wasn't removed"), true);
                    return;
                }

                if (plan.Question is null)
                {
                    Status = other is not null ? Failure(other, name + " wasn't removed", new AppChanges(name)) : Ended(AppsPage.NotRemoved(name, plan), null, inFiles: plan.Off is not null);
                    return;
                }

                PcAwake.LetGo();
                var answer = _answer(FileQuestions.ToQuestion(AppsPage.Remove(app, read.Apps, plan)) with { Over = Ps2Name() });
                PcAwake.Keep();
                if (answer is null)
                {
                    if (before is not null)
                    {
                        Status = Ended(AppsPage.NotRemoved(name, before.News), before, inFiles: true);
                    }

                    return;
                }

                Status = PageStatus.Busy("Removing " + name + "…");
                var given = FileQuestions.ToAnswer(answer);
                var result = await RunAsync(() => runner.DeleteAsync(plan, given, lines, work.Token));
                logged = true;
                if (other is not null && result.ShowOnPc is null)
                {
                    Status = Failure(other, name + " wasn't removed", new AppChanges(name));
                    return;
                }

                // Another PS2 that answers by now isn't read in place of the list's.
                touched |= result.ReadAgain && other is null;
                if (result.AgainDelete is null)
                {
                    Status = Ended(AppsPage.Removed(app, read.Apps, plan.Choice(given), result), result, result.CouldntCopy);
                    return;
                }

                before = result;
            }
        }
        catch (Exception ex) when (Reported(ex))
        {
            Status = Failure(ex, name + " wasn't removed", new AppChanges(name));
        }
        finally
        {
            PcAwake.LetGo();
            try
            {
                if (!logged)
                {
                    LogResult();
                }

                if (touched)
                {
                    await ReadAgainAsync(null);
                }
            }
            finally
            {
                End();
            }
        }

        // Off the window's thread, as what it copies is written and read back here.
        async Task<T> RunAsync<T>(Func<Task<T>> step)
        {
            runs = true;
            try
            {
                return await Task.Run(step);
            }
            finally
            {
                runs = false;
            }
        }

        // The news, with the way to its copies on this PC, or to the app on the Files tab where that tab's reason keeps it.
        PageStatus Ended(CardNews news, FilesResult? result, bool inFiles) => inFiles
            ? PageStatus.Of(news) with { Link = CardTexts.ShowInFiles, InFiles = (app.Path, listed) }
            : result is null ? PageStatus.Of(news) : PageStatus.Of(result with { News = news, Restore = null });
    }

    /// <summary>"Show on this PC" beside a removal's news.</summary>
    internal async void ShowCopies(FilesResult result)
    {
        try
        {
            if (result.ShowOnPc is { } path && !await ShellFolder.ShowAsync(path) && IsIdle)
            {
                Status = PageStatus.Of(FilesTexts.NotOnPcAnyMore(path));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write("Apps", ex);
            _log.Add("Unexpected error: " + ex.Message + " Details are in " + ErrorLog.FileName + ".");
        }
    }

    private async Task AddBayEntryAsync()
    {
        var host = _hostFor().Trim();
        if (!IsIdle || _read is not { } read || read.Entry.State != BayEntryState.CanAdd || host.Length == 0 || BayIsBusy())
        {
            return;
        }

        var missing = read.Entry.Missing;
        if (!_confirm(AskOnPs2(AppsPage.AddEntry(Scene(read)), destructive: false)))
        {
            return;
        }

        var changes = new AppChanges("Loadout Bay");
        var headline = "Loadout Bay wasn't added";
        using var work = Begin(PageWork.Changes("the start-up menu's Loadout Bay"));
        var touched = false;
        try
        {
            Status = PageStatus.Busy(AppsPage.Adding(missing));
            using var turn = await TakeTurnAsync(work.Token);
            using var bay = await ConnectToListedAsync(host, work.Token);
            touched = true;
            var info = await bay.GetConsoleInfoAsync(work.Token);
            var result = await AddEntryAsync(bay, host, info);
            LogEntry(result);
            changes.EntriesAdded(result.Files, result.Added || result.AlreadyThere, result.Perhaps);
            if (result.Added || result.AlreadyThere)
            {
                var (done, detail) = AppsPage.Added(missing);
                Status = PageStatus.Ok(done, detail);
            }
            else
            {
                Status = Stopped(headline, result.Reason, changes);
            }
        }
        catch (Exception ex) when (Reported(ex))
        {
            Status = Failure(ex, headline, changes);
        }
        finally
        {
            try
            {
                LogResult();
                if (touched)
                {
                    await ReadAgainAsync(AppRow.BayKey);
                }
            }
            finally
            {
                End();
            }
        }
    }

    /// <summary>
    /// PS2 Setup's and Installed Games' "Put Loadout Bay on the hard disk…": this page's question and flow, the PS2 read first when this page
    /// hasn't read it, or read another than <paramref name="shown"/>, the one that page shows. <paramref name="busy"/> hears each busy line meanwhile, as this page isn't the one on screen. Gives
    /// how it ended, and whether it went as far as sending Loadout Bay (else nothing on the PS2 changed: the page was busy,
    /// couldn't read the PS2, or stopped before it sent), or null when it stopped at its question.
    /// </summary>
    public async Task<PutBayOutcome?> PutBayOnDiskForAsync(Action<PageStatus> busy, ListedPs2? shown)
    {
        ArgumentNullException.ThrowIfNull(busy);
        if (!IsIdle)
        {
            return new PutBayOutcome(PageStatus.Warn(SetupTexts.AppsBusy.Headline, SetupTexts.AppsBusy.Detail), Touched: false) { AppsBusy = true };
        }

        void Relay(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Status) && Status.Kind == StatusKind.Busy)
            {
                busy(Status);
            }
        }

        PropertyChanged += Relay;
        try
        {
            if (_read is null || _outdated || (shown is not null && shown.Other(Listed) is not null))
            {
                var last = _read;
                ListedPs2? met = null;
                await RefreshAsync(looks: true, ps2 => met = ps2);
                if (met is not null && shown?.Other(met) is { } answers)
                {
                    return new PutBayOutcome(PageStatus.Warn(answers.Headline, answers.Detail), Touched: false);
                }

                if (_read is null || ReferenceEquals(_read, last))
                {
                    // It couldn't be read, or was cancelled, and the status says so.
                    return new PutBayOutcome(Status, Touched: false);
                }

                if (shown?.Other(Listed) is { } other)
                {
                    // The page that asked shows another PS2 than the one that answers.
                    return new PutBayOutcome(PageStatus.Warn(other.Headline, other.Detail), Touched: false);
                }
            }

            var before = Status;
            var touched = await PutBayOnDiskAsync();

            // Its busy line, of something that began while this page read, goes here once that ends; on the page that asked it would stay.
            return ReferenceEquals(Status, before) ? null : new PutBayOutcome(Status, touched) { AppsBusy = _busyLine is not null && ReferenceEquals(Status, _busyLine) };
        }
        finally
        {
            PropertyChanged -= Relay;
        }
    }

    // True once it went as far as sending Loadout Bay, so the PS2 may have changed.
    private async Task<bool> PutBayOnDiskAsync()
    {
        var host = _hostFor().Trim();
        if (!IsIdle || _read is not { } read || host.Length == 0 || BayIsBusy())
        {
            return false;
        }

        if (_bundledBay() is not { } elf)
        {
            Status = NoBundledBay();
            return false;
        }

        // No hard disk with OPL's partition: no question, and never advice about its free space.
        var scene = Scene(read);
        if (AppsPage.PutBayRefusal(scene) is { } refused)
        {
            Status = PageStatus.Error(refused.Headline, refused.Detail + " " + new AppChanges("Loadout Bay").Describe());
            return false;
        }

        if (!_confirm(AskOnPs2(AppsPage.PutOnHardDisk(scene, ProductInfo.Version), destructive: false)))
        {
            return false;
        }

        // A copy there keeps its room until the new one is written whole beside it.
        var needed = elf.Length + (2 * AppInstaller.FileOverheadBytes);
        var free = read.Info.OplFreeBytes;
        if (free < needed)
        {
            var way = Bigger(needed);
            var (headline, detail) = AppsPage.BayDoesntFit(needed, free, bigger: way is not null);
            Status = PageStatus.Error(headline, detail + " Nothing on the PS2 changed.").WithWay(way);
            return false;
        }

        var changes = new AppChanges("Loadout Bay");
        using var work = Begin(PageWork.Changes("Loadout Bay"));
        var touched = false;
        var saves = scene.BayIsUnsaved;
        try
        {
            Status = PageStatus.Busy(saves ? "Saving Loadout Bay on the PS2…" : "Putting Loadout Bay on the hard disk…");
            await PutBayAsync(host, elf, changes, () => touched = true, work.Token, overOne: saves);
            Status = saves
                ? PageStatus.Ok("Loadout Bay " + ProductInfo.Version + " is saved on the PS2", "The PS2 starts it from now on.")
                : PageStatus.Ok("Loadout Bay " + ProductInfo.Version + " is on the hard disk", "Start it from OPL's Apps tab from now on.");
            BayPutOnDisk?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (Reported(ex))
        {
            Status = Failure(ex, saves ? "Loadout Bay " + ProductInfo.Version + " wasn't saved on the PS2" : "Loadout Bay wasn't put on the hard disk", changes);
        }
        finally
        {
            try
            {
                LogResult();
                if (touched)
                {
                    await ReadAgainAsync(AppRow.BayKey);
                }
            }
            finally
            {
                End();
            }
        }

        return touched;
    }

    // Adds Loadout Bay's entry to the launchers' settings, not cancelled halfway: the files are small, and each one
    // written must be told. Cancel is hidden meanwhile. Each file is first copied to this PC as PS2 Setup copies the files
    // it replaces, so its Restore previous menu… can bring it back, and each write is noted as PS2 Setup's are, so the next
    // Connect finds one cut short.
    private async Task<BayEntryResult> AddEntryAsync(LoadoutBayClient bay, string host, BayConsoleInfo info)
    {
        SetCanCancel(false);
        try
        {
            return await LauncherConfigs.AddAsync(bay, info, CancellationToken.None, _copies, CopiesRoot(), host, PcCopies);
        }
        finally
        {
            SetCanCancel(true);
        }
    }

    // Puts this Loadout's Loadout Bay into OPL's Apps tab, in Loadout Bay's turn, noting it; a failure after the connection
    // was made may leave its copy unfinished, but not the one there it replaces (overOne). touched hears that the PS2 may have changed: never for a
    // Cancel while it waits for Loadout Bay, nor for another PS2 than the list's, which stays as it was.
    private async Task PutBayAsync(string host, byte[] elf, AppChanges changes, Action touched, CancellationToken cancellationToken, bool overOne = false)
    {
        using var turn = await TakeTurnAsync(cancellationToken);
        try
        {
            await BayUpgrade.PutOnHardDiskAsync(Listed, host, elf, cancellationToken: cancellationToken);
            touched();
            changes.BayPutOnHardDisk(done: true);
        }
        catch (Exception ex) when (ex is OperationCanceledException or (LoadoutBayException { Unreachable: false, BusyWith: not BayBusyWith.OplElsewhere } and not OtherPs2Exception))
        {
            touched();
            changes.BayPutOnHardDisk(done: false, overOne);
            throw;
        }
    }

    // A connection for a change, or for the plan of one, only to the PS2 the list on the page was read from (ListedPs2): the
    // address may be another PS2's by now, whose app of the same folder name is another. Only Connect and the read after a
    // change connect without it.
    private Task<LoadoutBayClient> ConnectToListedAsync(string host, CancellationToken cancellationToken) =>
        Listed.ConnectAsync(host, cancellationToken: cancellationToken);

    /// <summary>The PS2 the page is connected to, for a page its links lead to (<see cref="SetupViewModel.MustShow"/>); null before a read.</summary>
    internal ListedPs2? ListedOn => _read is null ? null : Listed;

    // The PS2 the list was read from. Nothing changes a PS2 before a read.
    private ListedPs2 Listed => _read is { } read ? ListedPs2.Of(read.Host, read.Info) : ListedPs2.None;

    // Reads the PS2 for a plan on a connection of its own, closed again before any question is asked: Loadout Bay
    // closes a connection that has waited 30 seconds.
    private async Task<Snapshot> ReadForPlanAsync(string host, CancellationToken cancellationToken)
    {
        using var turn = await TakeTurnAsync(cancellationToken);
        using var bay = await ConnectToListedAsync(host, cancellationToken);
        return await ReadAsync(bay, host, cancellationToken);
    }

    // True when the plan made on the connection that sends goes where the one the user said yes to went.
    private static bool SamePlace(AppInstallPlan asked, AppInstallPlan now) =>
        string.Equals(asked.Folder, now.Folder, StringComparison.OrdinalIgnoreCase)
        && string.Equals(asked.ElfName, now.ElfName, StringComparison.OrdinalIgnoreCase)
        && asked.Kind == now.Kind
        && asked.Class == now.Class;

    private static PageStatus Changed(string headline) =>
        PageStatus.Error(headline, "The apps on the PS2 changed meanwhile. Look at the list, then try again. Nothing on the PS2 changed.");

    // Whether the app fits, asked before anything changes: true when it does, or when deleting the previous versions
    // the plan names makes room and the user says yes; else false, with the status saying why.
    private bool RoomFor(AppInstallPlan plan, Snapshot read, string appName, AppChanges changes)
    {
        if (plan.Fits)
        {
            return true;
        }

        var way = Way(plan);
        if (plan.BackupsThatWouldFit.Count == 0)
        {
            var (headline, detail) = AppsPage.DoesntFit(appName, plan, bigger: way is not null);
            Status = PageStatus.Error(headline, detail + " " + changes.Describe()).WithWay(way);
            return false;
        }

        Status = PageStatus.Warn(appName + " doesn't fit yet", "Deleting previous versions would make room.");
        if (!_confirm(AskToMakeRoom(appName, plan, read.Apps, way)))
        {
            Status = PageStatus.Idle(appName + " wasn't put on the PS2", "Nothing on the PS2 changed.");
            return false;
        }

        return true;
    }

    /// <summary>The question whether previous versions go for good, with the link that makes OPL's partition bigger instead, where Loadout can.</summary>
    internal Question AskToMakeRoom(string appName, AppInstallPlan plan, IReadOnlyList<PsApp> apps, OplWay? way) =>
        AskOnPs2(AppsPage.MakeRoom(appName, plan, apps, bigger: way is not null), destructive: true) with
        {
            NoteLink = way is null ? null : new QuestionLink(FilesTexts.MakeOplBigger, () => ChangeOplSize(way)),
        };

    /// <summary>The way to a bigger partition for the app of that plan: every size Loadout offers keeps the room of Loadout Bay's next update by itself.</summary>
    internal OplWay? Way(AppInstallPlan plan) => Bigger(plan.Needed - plan.KeptForLoadoutBay);

    // Sends a planned app on an open connection, first deleting the previous versions the user agreed to delete (those
    // the plan still names) when it doesn't fit without. False, with the status saying what changed, when it wasn't sent.
    private async Task<bool> SendAsync(
        LoadoutBayClient bay,
        AppInstallPlan plan,
        IReadOnlyList<string> deleteFirst,
        IReadOnlyList<PsApp> apps,
        Payload payload,
        string title,
        string appName,
        string target,
        bool confirmed,
        AppChanges changes,
        CancellationToken cancellationToken,
        AppFollowRecord? follow = null,
        bool keepTitle = false)
    {
        var (roomy, deleted) = await AppInstaller.MakeRoomAsync(bay, plan, deleteFirst, apps, changes, cancellationToken);
        foreach (var path in deleted)
        {
            _log.Add("Deleted " + path + " from the PS2 to make room for " + appName + ".");
        }

        if (!roomy.Fits)
        {
            var way = Way(roomy);
            var (headline, detail) = AppsPage.DoesntFit(appName, roomy, bigger: way is not null);
            Status = PageStatus.Error(headline, detail + " " + changes.Describe()).WithWay(way);
            return false;
        }

        var sending = "Sending " + AppsPage.Appositive(target) + " to the PS2…";
        Status = PageStatus.Busy(sending, string.Empty, 0);
        var progress = new Progress<long>(sent => Status = PageStatus.Busy(
            sending,
            AppsPage.Size(sent) + " of " + AppsPage.Size(payload.Bytes),
            payload.Bytes == 0 ? 100 : sent * 100.0 / payload.Bytes));
        await AppInstaller.InstallAsync(bay, roomy, payload.Elf, title, confirmed, progress, cancellationToken, payload.Extras, changes, follow, keepTitle);

        // The apps are read again next: the ELF just sent isn't read back from the PS2 to know its SHA-256. Noting it
        // may unpack an OPL's ELF, so it is done off the UI thread, and the page's next read starts once it is noted.
        var cache = _elfHashes;
        await Task.Run(() => cache.Written(roomy.ElfPath, payload.Elf), CancellationToken.None);
        return true;
    }

    // The failures the page reports in its status; anything else is a bug, which the command's own handler keeps. An
    // ArgumentException is what Core throws for a file it won't write (AppInstaller.InstallAsync): checked before, it is
    // reported too rather than leaving the page on "Sending…".
    private static bool Reported(Exception ex) =>
        ex is OperationCanceledException or GitHubDownloadException or LoadoutBayException or InvalidDataException or InvalidOperationException or ArgumentException;

    // The status for what went wrong, with what changed on the PS2, or that nothing did.
    private PageStatus Failure(Exception ex, string headline, AppChanges changes, bool update = false)
    {
        if (ex is OperationCanceledException)
        {
            return PageStatus.Warn(changes.Any ? headline : "Cancelled", changes.Cancelled(update));
        }

        if (ex is OtherPs2Exception other && !changes.Any)
        {
            return PageStatus.Warn(other.Headline, other.Detail);
        }

        if (ex is GitHubFileCheckException check && !changes.Any)
        {
            // A download that isn't the file GitHub gives, before anything on the PS2 changed.
            var (failed, why) = AddApp.CheckFailed(check);
            return PageStatus.Error(failed, why);
        }

        var reason = ex switch
        {
            BayGuardException guard => (guard.Reason.Length > 0 ? guard.Reason : guard.Message) + " Loadout Bay keeps it as it is.",
            AppRefusedException refused => refused.Reason,
            LoadoutBayException bay => PageStatus.BayReason(bay),
            _ => ex.Message,
        };

        // An app and all that goes with it is in OPL's partition alone.
        return (Stopped(headline, reason, changes, update) with { LogPath = (ex as LoadoutBayException)?.LogNote })
            .WithWay(ex is LoadoutBayException { Status: BayWire.StatusNoSpace } ? Bigger(0) : null);
    }

    // An action that stopped: why, and what changed on the PS2 before it did.
    private static PageStatus Stopped(string headline, string reason, AppChanges changes, bool update = false) =>
        PageStatus.Error(headline, changes.Stopped(reason, update));

    private void LogEntry(BayEntryResult result)
    {
        foreach (var file in result.Files.Where(file => file.Added))
        {
            _log.Add(file.Launcher + " starts Loadout Bay now (" + file.Where + "): " + file.ConfigPath + ", the old file kept as " + file.ConfigPath + ".bak.");
        }

        if (result.Reason.Length > 0)
        {
            _log.Add(result.Reason);
        }
    }

    private static PageStatus NoBundledBay() =>
        PageStatus.Warn("This build doesn't include Loadout Bay", "Build ps2/ first and then this app, or use a release download.");

    // A question of the page's, as the dialog asks it: a warning keeps Cancel the default, and only what deletes for good
    // (destructive) is red.
    private static Question Ask(AppsQuestion question, bool destructive) =>
        new(question.Title,
            question.Body,
            "_" + question.Confirm,
            "_Cancel",
            question.Warn ? QuestionKind.Warn : QuestionKind.Question,
            Destructive: destructive,
            Items: question.Items.Count > 0 ? question.Items : null,
            CancelIsDefault: question.Warn) { Note = question.Note };

    /// <summary>
    /// What keeps Loadout Bay busy changed (a game's install, Installed Games' read or PS2 Setup's card job began or ended;
    /// MainViewModel tells it): the busy line <see cref="BayIsBusy"/> left in the status, still shown, gives way to the line of
    /// what keeps Loadout Bay busy now, or, once nothing does, to what the status said before it, so "Loadout Bay is
    /// installing a game" never outlasts the install (Core's rule, <see cref="SetupBusy.After"/>, as
    /// PS2 Setup's since H5). Any other status stays.
    /// </summary>
    public void BayBusyChanged()
    {
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(ConnectTip));
        if (_mode != Mode.Connected)
        {
            OnPropertyChanged(nameof(EmptyHeadline));
            OnPropertyChanged(nameof(EmptyDetail));
            OnPropertyChanged(nameof(ShowsUpdateButton));
            OnPropertyChanged(nameof(ShowsConnectButtons));
            OnPropertyChanged(nameof(ConnectIsPrimary));
            OnPropertyChanged(nameof(ShownStatus));
            OnPropertyChanged(nameof(ShowsStatus));
            OnPropertyChanged(nameof(AddTip));
            if (IsIdle && _status.Kind == StatusKind.Idle && (_status.Headline is NotConnectedHeadline or SetupTexts.WaitingHeadline || Ps2sViewModel.SaysNoneIsConnected(_status, Ps2Name())))
            {
                Status = NotConnected();
            }
        }

        if (_busyLine is null || !ReferenceEquals(_status, _busyLine))
        {
            _busyLine = null;
            return;
        }

        switch (SetupBusy.After(_busyShown, BusyNow()))
        {
            case BusyLine.Replace:
                BayIsBusy();
                break;
            case BusyLine.Clear:
                _busyLine = null;
                Status = _beforeBusy is { Headline: SetupTexts.WaitingHeadline } || (_read is null && _beforeBusy is { } before && Ps2sViewModel.SaysNoneIsConnected(before, Ps2Name())) ? NotConnected() : _beforeBusy ?? (_read is { } read ? ReadStatus(read) : Status);
                break;
        }
    }

    // Loadout Bay serves one connection at a time: while a game installs, Installed Games reads, or PS2 Setup's card job uses
    // it, the page waits, its status saying so; that line is the page's own token (J5), which BayBusyChanged clears once it
    // no longer holds.
    private bool BayIsBusy()
    {
        var busy = BusyNow();
        if (SetupBusy.AppsWords(busy) is not { } words)
        {
            return false;
        }

        if (_busyLine is null || !ReferenceEquals(_status, _busyLine))
        {
            _beforeBusy = Status;
        }

        Status = PageStatus.Warn(words.Headline, words.Detail);
        _busyLine = _status;
        _busyShown = busy;
        return true;
    }

    // What keeps Loadout Bay busy for this page now. What Installed Games reads on the way to another PS2 is its Connect there.
    private BayBusy BusyNow() => LeavesPs2() ? BayBusy.AnotherPs2
        : SetupBusy.OfApps(_installing(), _reading(), CardJobRuns()) is var busy && busy == BayBusy.InstalledGamesReads && Going() is not null ? BayBusy.AnotherPs2 : busy;

    // --- The empty state ---

    private Task FindBayAsync() => CanFind ? FindAndConnectAsync() : Task.CompletedTask;

    // Looks for the PS2 on the network, as Settings has no address or Find the PS2 was pressed, and reads the apps of the one found. The status
    // says how far the search is, and Cancel stops it.
    private async Task FindAndConnectAsync()
    {
        BaySearchResult? result;
        using (var work = Begin(PageWork.Reads))
        {
            SetFinding(true);
            try
            {
                result = await _finder.SearchAsync(status => Status = status, work.Token);
            }
            finally
            {
                SetFinding(false);
                End();
            }
        }

        if (result is { Found.Count: 0 })
        {
            Status = BayFinder.NoneFound(result);
            _log.Add(Status.LogLine);
        }

        if (result is null || await FoundForThis(result, status => Status = status))
        {
            return;
        }

        if (_finder.Use(result))
        {
            await RefreshAsync(looks: false);
        }
    }

    // Installed Games' Connect offers the update (or sends it, with the update check on); then the apps are read. Where Loadout Bay wasn't updated, or
    // not saved, this page says it as that one does, with the same link.
    private async Task UpdateBayAsync()
    {
        if (!IsIdle || (LeavesPs2() && BayIsBusy()))
        {
            return;
        }

        // Installed Games' Connect runs the update; the page waits, with nothing to cancel.
        _updatingBay = true;
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanFind));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanAdd));
        Status = PageStatus.Busy("Updating Loadout Bay", "Loadout sends Loadout Bay " + ProductInfo.Version + " to the PS2, then reads its apps.");
        try
        {
            _updateNews = await _updateBay();
        }
        finally
        {
            _updatingBay = false;
            OnPropertyChanged(nameof(IsIdle));
            OnPropertyChanged(nameof(CanFind));
            OnPropertyChanged(nameof(CanConnect));
            OnPropertyChanged(nameof(CanAdd));
        }

        _mode = Mode.NotConnected;
        OnModeChanged();
        await RefreshAsync(looks: false);
    }

    private void SetFinding(bool value)
    {
        _finding = value;
        OnPropertyChanged(nameof(IsFinding));
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanFind));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(FindLabel));
    }

    private CancellationTokenSource Begin(PageWork work)
    {
        (Changing, IsRemoving) = (work.Change, work.IsRemoval);
        _before = Status;
        _work = new CancellationTokenSource();
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanFind));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(CanCancel));
        return _work;
    }

    // What an action ended with goes to Logs; nothing when it stopped at a question, which leaves the page as it was.
    private void LogResult()
    {
        if (Status.Kind != StatusKind.Busy && !ReferenceEquals(Status, _before))
        {
            _log.Add(Status.LogLine);
        }
    }

    // A run that ends still showing its busy line stopped at a question answered with Cancel: what was shown before
    // comes back.
    private void End()
    {
        if (Status.Kind == StatusKind.Busy)
        {
            Status = _before;
        }

        _work = null;
        (Changing, IsRemoving) = (null, false);
        _noCancel = false;
        // Releases read meanwhile show once the page is idle again.
        if (_mode == Mode.Connected)
        {
            Rebuild();
        }

        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanFind));
        OnPropertyChanged(nameof(CanConnect));
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(CanCancel));
    }

    // One action's course: what changed on the PS2, its headline if it stops, whether it is an update, whether the apps
    // must be read again after it, and the row to select then.
    private sealed class Run(AppChanges changes, string headline)
    {
        public AppChanges Changes { get; } = changes;

        public string Headline { get; set; } = headline;

        public bool Update { get; set; }

        public bool Touched { get; set; }

        public string? Select { get; set; }

        /// <summary>True when the release had no PS2 program Loadout can use: From GitHub… opens the version dialog again.</summary>
        public bool NoProgram { get; set; }

        /// <summary>With <see cref="NoProgram"/>: its program came with a file whose name Loadout Bay can't write.</summary>
        public bool Unwritable { get; set; }
    }

    // What one read found: the PS2's apps, how it starts, and Loadout Bay's entry in a launcher.
    // OplWaits is why nothing in OPL's partition can be changed now, null where it can.
    private sealed record Snapshot(string Host, string BayVersion, BayConsoleInfo Info, IReadOnlyList<PsApp> Apps, BayEntryPlan Entry, string? OplWaits);

    // What goes into the app's folder: its ELF, and NHDDL's Neutrino files or the files beside a program; Program is the
    // ELF's path in the release's file, empty for a bare ELF or one from this PC. Found is a followed project's program,
    // and Picked says the user chose it in the picker, which the project then remembers.
    private sealed record Payload(byte[] Elf, IReadOnlyList<(string RelativePath, byte[] Content)> Extras, string Program = "")
    {
        public long Bytes => Elf.Length + Extras.Sum(file => (long)file.Content.Length);

        public AppProgram? Found { get; init; }

        public bool Picked { get; init; }
    }
}

/// <summary>A row of the Apps page's list, with what its details panel shows and allows.</summary>
public sealed class AppRow(AppRowView view)
{
    /// <summary>The key of Loadout Bay's row, which has no folder when it isn't on the hard disk.</summary>
    public const string BayKey = PsApps.LoadoutBayFolder;

    public AppRowView View { get; } = view;

    public PsApp? App => View.App;

    /// <summary>The app's folder, by which the row stays selected when the list is read again.</summary>
    public string Key => View.IsLoadoutBay ? BayKey : View.App?.Folder ?? View.Title;

    public string Title => View.Title;

    public string Version => View.Version;

    public string Size => View.Size;

    public string Chip => View.Chip;

    public bool HasChip => View.Chip.Length > 0;

    public bool ChipMuted => View.ChipMuted;

    public bool UpdateChip => View.UpdateChip;

    public string Header => View.Header;

    public string Details => View.Details;

    public bool CanUpdate => View.CanUpdate;

    /// <summary>Update… as the panel's primary button: a newer version is known.</summary>
    public bool OffersUpdatePrimary => View.CanUpdate && View.UpdateIsPrimary;

    /// <summary>Update… as a plain button: the version isn't known, or GitHub wasn't asked yet.</summary>
    public bool OffersUpdatePlain => View.CanUpdate && !View.UpdateIsPrimary;

    public string UpdateTip => View.UpdateTip;

    public bool CanRestore => View.CanRestore;

    public bool CanRemove => View.CanRemove;

    public bool OffersAddEntry => View.BayAction == AppBayAction.AddEntry;

    public bool OffersPutOnDisk => View.BayAction == AppBayAction.PutOnHardDisk;

    public string BayActionLabel => View.BayActionLabel;

    /// <summary>False while the Loadout Bay row's button can't be used, as without OPL's partition: it shows, off.</summary>
    public bool CanBayAction => View.BayActionWhyNot.Length == 0;

    /// <summary>The Loadout Bay row's button's tooltip: why it is off; null while it is on.</summary>
    public string? BayActionTip => CanBayAction ? null : View.BayActionWhyNot;

    public string Latest => View.Latest;

    public bool LatestMuted => View.LatestMuted;

    /// <summary>LATEST's tooltip; null hides it.</summary>
    public string? LatestTip => View.LatestTip.Length > 0 ? View.LatestTip : null;

    public Uri? LatestLink => View.LatestLink;

    public bool HasLatestLink => View.LatestLink is not null;

    /// <summary>What LATEST's width is measured by: its text, and its link's when it has one.</summary>
    public string LatestMeasure => View.LatestLink is null ? View.Latest : View.Latest + "  What's new";

    public Uri? NotesUrl => View.NotesUrl;

    public bool HasNotes => View.NotesUrl is not null;

    public bool CanChangeVersion => View.CanChangeVersion;

    public bool OffersBayUpdate => View.OffersBayUpdate;

    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Title;
}

/// <summary>
/// An app MORE APPS offers, a known app or a GitHub project this PC follows: its name, its one line, Install, and ▾ →
/// Choose a version… where it has a choice, and Stop following… for a followed project. With
/// <paramref name="cantInstall"/>, why nothing can be installed (<see cref="AppsPage.CantInstall"/>), Install and Choose
/// a version… are off with it as their tooltip; Stop following… stays on.
/// </summary>
public sealed class AvailableApp(KnownApp app, string line, ICommand install, ICommand chooseVersion, bool hasChoice, ICommand? stopFollowing, string? cantInstall = null)
{
    /// <summary>Install's tooltip: what it does, or why it is off.</summary>
    public string InstallTip { get; } = cantInstall ?? "Downloads it from its release on GitHub, checks it, and puts it in OPL's Apps tab on the PS2.";

    /// <summary>False while nothing can be installed: Choose a version… is off then too.</summary>
    public bool CanInstall { get; } = cantInstall is null;

    /// <summary>Choose a version…'s tooltip: why it is off; null while it is on.</summary>
    public string? ChooseTip { get; } = cantInstall;

    public KnownApp App { get; } = app;

    public string Title => App.Title;

    public string Line { get; } = line;

    public ICommand InstallCommand { get; } = install;

    public ICommand ChooseVersionCommand { get; } = chooseVersion;

    /// <summary>False for wLaunchELF, and a followed project with only rolling builds: no Choose a version….</summary>
    public bool HasChoice { get; } = hasChoice;

    public ICommand? StopFollowingCommand { get; } = stopFollowing;

    public bool IsFollowed => StopFollowingCommand is not null;

    /// <summary>The ▾ shows while it holds anything: Choose a version…, Stop following…, or both.</summary>
    public bool HasMenu => HasChoice || IsFollowed;

    /// <summary>
    /// The ▾ is on, with Install, only while its menu has an entry that can be used: Choose a version… while an install
    /// can go, or Stop following…; else it is off with its button, as on a PS2 without OPL's partition.
    /// </summary>
    public bool MenuUsable => (HasChoice && CanInstall) || IsFollowed;

    public string MenuName => IsFollowed ? "More for " + App.Title : "Choose a version of " + App.Title;

    public string MenuTip => (HasChoice, IsFollowed) switch
    {
        (true, true) => "Choose a version, or stop following it",
        (false, true) => "Stop following…",
        _ => "Choose a version…",
    };

    public string InstallName => "Install " + App.Title;

    public override string ToString() => Title;
}
