using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Input;
using Loadout.Apps;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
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
    /// work ends, never this status, which would stay (round 3b's Minor 3, J5).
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
    private readonly Action<FoundBay> _useBay;
    private readonly Func<Task> _updateBay;
    private readonly Func<bool> _installing;
    private readonly Func<bool> _reading;
    private readonly Func<VersionChoiceSetup, VersionPick?> _chooseVersion;
    private readonly Func<Question, QuestionAnswer?> _answer;
    private readonly FollowedAppStore _followed;
    private readonly SetupCopyStore _copies;
    private readonly Action<string, IReadOnlyList<CutShortFind>> _cutShortFound;
    private readonly Action<string, BayConsoleInfo> _connected;
    private readonly BayTurn _turn;
    private readonly Dictionary<string, AppReleaseList> _lists = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _checking = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _couldnt = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<FollowedApp> _followedApps = [];
    private ElfHashCache _elfHashes = new();
    private string _elfHashesHost = string.Empty;
    private CancellationTokenSource? _work;

    // The wait for Loadout Bay's turn, while the page waits, which Cancel stops.
    private CancellationTokenSource? _turnWait;
    private PageStatus _before = PageStatus.Idle(string.Empty);
    private Snapshot? _read;
    private Mode _mode = Mode.NotConnected;
    private string _theirVersion = string.Empty;
    private string _emptyNote = string.Empty;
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
        Func<Task> updateBay,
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
        _useBay = useBay ?? throw new ArgumentNullException(nameof(useBay));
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
            else
            {
                _work?.Cancel();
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

    /// <summary>The empty state's Find Bay, as on Installed Games.</summary>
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
        private set => SetField(ref _status, value);
    }

    /// <summary>The page header's summary, such as "3 APPS · 3.8 MB FREE IN OPL'S PARTITION".</summary>
    public string Summary
    {
        get => _summary;
        private set => SetField(ref _summary, value);
    }

    /// <summary>"Connect", or "Connect again" once Loadout reached Loadout Bay, too old as it may be.</summary>
    public string ConnectLabel => _read is null && _mode != Mode.NeedsNewerBay ? "_Connect" : "_Connect again";

    /// <summary>False while the too-old card's Update Loadout Bay is the thing to do: Connect is then a plain button.</summary>
    public bool ConnectIsPrimary => _mode != Mode.NeedsNewerBay;

    public bool ConnectIsPlain => !ConnectIsPrimary;

    /// <summary>True once the apps were read: the page shows the list instead of its empty state.</summary>
    public bool ShowsList => _mode == Mode.Connected;

    public bool ShowsEmpty => _mode != Mode.Connected;

    /// <summary>True while the Loadout Bay that answers is too old to list apps: the empty state offers to update it.</summary>
    public bool NeedsNewerBay => _mode == Mode.NeedsNewerBay;

    public bool HasAvailable => Available.Count > 0;

    public string EmptyHeadline => NeedsNewerBay ? "Update Loadout Bay to manage apps" : "Connect to see the PS2's apps";

    public string EmptyDetail =>
        NeedsNewerBay ? "Loadout sends Loadout Bay " + ProductInfo.Version + " to the PS2, then reads its apps."
        : _emptyNote.Length > 0 ? _emptyNote
        : _hostFor().Trim().Length == 0 ? "Set the PS2's address in Settings, or Find Bay."
        : "Start Loadout Bay on the PS2, then Connect.";

    public bool IsBusy => _work is not null;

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

    /// <inheritdoc cref="PutRights"/>
    public Action<Loadout.Cards.CardNews?> PutRightDone { get; set; } = _ => { };

    /// <summary>
    /// True while Cancel can stop what runs: not while the apps are read again after a change, nor while Loadout Bay's
    /// entry is added to the launchers' settings, which isn't stopped halfway; always while the page waits for Loadout Bay.
    /// </summary>
    public bool CanCancel => _work is not null && (!_noCancel || _turnWait is not null);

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
    public string? AddTip => ShowsList ? CantInstall : NeedsNewerBay ? "Update Loadout Bay first." : "Connect to the PS2 first.";

    // Why nothing can be installed on the PS2 read (AppsPage.CantInstall); null when it can, or before a read.
    private string? CantInstall => _read is { } read ? AppsPage.CantInstall(new AppsScene(read.Apps, read.Info, read.Entry, read.BayVersion)) : null;

    public bool IsFinding => _finding;

    public string FindLabel => _finding ? "Searching…" : "_Find Bay";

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
    /// afterwards Connect again and F5 read them again.
    /// </summary>
    public void Opened(bool connected)
    {
        OnPropertyChanged(nameof(EmptyDetail));
        // While Installed Games still reads (covers after Connect), the read waits for its end, when this is called again.
        if (connected && _read is null && _mode != Mode.NeedsNewerBay && IsIdle && !_reading() && !_installing())
        {
            RefreshCommand.Execute(null);
        }
    }

    private PageStatus NotConnected() =>
        PageStatus.Idle(
            "Not connected",
            _hostFor().Trim().Length == 0 ? "Set the PS2's address in Settings, or Find Bay." : "Start Loadout Bay on the PS2, then Connect.");

    // --- Reading ---

    private async Task RefreshAsync()
    {
        if (!IsIdle)
        {
            return;
        }

        var host = _hostFor().Trim();
        if (host.Length == 0)
        {
            Status = PageStatus.NoAddress;
            return;
        }

        if (BayIsBusy())
        {
            return;
        }

        // The put-right runs here unless Installed Games' Connect, which this read follows, has just run it (F6).
        IReadOnlyList<Loadout.Cards.CardFinding> found = [];
        var putRight = PutRights?.ShouldFind(host) == true;
        using var work = Begin();
        Status = PageStatus.Busy("Reading the PS2's apps", "Loadout Bay at " + host + ".");
        try
        {
            using var turn = await TakeTurnAsync(work.Token);
            using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: work.Token);
            Snapshot read;
            try
            {
                read = await ReadAsync(bay, host, work.Token);
            }
            catch (LoadoutBayException ex) when (ex.NeedsNewerBay)
            {
                ShowNeedsNewerBay(bay.Hello.Version);
                return;
            }

            Show(read);
            Status = ReadStatus(read);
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
            ShowNeedsNewerBay(theirs.Version);
        }
        catch (LoadoutBayException ex)
        {
            Status = PageStatus.Error(
                ex.Unreachable ? "Couldn't reach Loadout Bay at " + host : "Couldn't read the PS2's apps",
                _read is null ? ex.Message : ex.Message + " The list is from before.");
        }
        catch (OperationCanceledException)
        {
            Status = PageStatus.Warn("Reading cancelled", "Connect again reads the apps.");
        }
        finally
        {
            End();
            _log.Add(Status.LogLine);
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
            using (Begin())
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
    private async Task<Snapshot> ReadAsync(LoadoutBayClient bay, string host, CancellationToken cancellationToken)
    {
        if (!string.Equals(host, _elfHashesHost, StringComparison.OrdinalIgnoreCase))
        {
            _elfHashes = new ElfHashCache();
            _elfHashesHost = host;
        }

        var info = await bay.GetConsoleInfoAsync(cancellationToken);
        var apps = await PsApps.ReadAsync(bay, info, _hashes, cancellationToken, _elfHashes, _followedApps);
        var entry = await LauncherConfigs.PlanAsync(bay, info, cancellationToken);
        Learn(apps);
        return new Snapshot(host, bay.Hello.Version, info, apps, entry);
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
            _log.Add("Loadout couldn't check whether a save of PS2 Setup was cut short: " + ex.Message);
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
            _log.Add("The apps weren't read again after the change: " + ex.Message);
        }
        finally
        {
            SetCanCancel(true);
            Status = read ? news : news with { Detail = AppsPage.ListNotReadAgain(news.Detail) };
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
        _read = read;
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

        SelectedApp = Apps.FirstOrDefault(row => string.Equals(row.Key, key, StringComparison.OrdinalIgnoreCase));
        Summary = AppsPage.Summary(scene);
        OnPropertyChanged(nameof(HasAvailable));
    }

    private AppsScene Scene(Snapshot read) =>
        new(read.Apps, read.Info, read.Entry, read.BayVersion)
        {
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
        var (headline, detail, ok) = AppsPage.ReadStatus(Scene(read), read.Host);
        return ok ? PageStatus.Ok(headline, detail) : PageStatus.Idle(headline, detail);
    }

    private void ShowNeedsNewerBay(string version)
    {
        _theirVersion = version;
        _mode = Mode.NeedsNewerBay;
        _read = null;
        Apps.Clear();
        Available.Clear();
        SelectedApp = null;
        Summary = string.Empty;
        Status = PageStatus.Warn("Loadout Bay " + version + " can't list apps", "This Loadout manages apps with Loadout Bay " + ProductInfo.Version + ".");
        OnModeChanged();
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
        OnPropertyChanged(nameof(ConnectIsPlain));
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
        var run = new Run(new AppChanges(name), name + " wasn't installed");
        using var work = Begin();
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
        var run = new Run(new AppChanges(name), name + " wasn't updated") { Update = true };
        using var work = Begin();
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
        using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: cancellationToken);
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

        // A file GitHub gives no SHA-256 for: the owner's note in the question (the version dialog said it already).
        var noChecksum = AppsPage.NoChecksum(app, release);
        var question = launched
            ? AppsPage.UpdateLauncherApp(scene, app, target, putOnDisk, replace: fromDialog, backTo: older ? AppsPage.ReleaseText(release, known) : null, noChecksum: noChecksum && !fromDialog)
            : fromDialog ? null
            : AppsPage.UpdateApp(app, read.Apps, known, release.Version, target, AppsPage.RenamedTitle(app, release, read.Apps), older, noChecksum);

        // The question stands for itself: what the page showed before stays behind it.
        Status = _before;
        if (question is not null && !_confirm(Ask(question, destructive: false)))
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
            using (var noted = await LoadoutBayClient.ConnectAsync(host, cancellationToken: cancellationToken))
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
                var (headline, detail) = AppsPage.DoesntFitWithBay(name, together, fresh.Info.OplFreeBytes);
                Status = PageStatus.Error(headline, detail + " Nothing on the PS2 changed.");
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
        using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: cancellationToken);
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
                var result = await AddEntryAsync(bay, current.Info);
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

        if (!await SendAsync(bay, plan, deleteFirst, current.Apps, payload, title, name, target, confirmed: launched, run.Changes, cancellationToken, FollowRecord(release, mode, payload)))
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
        using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: cancellationToken);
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
        var question = AppsPage.Restore(Scene(read), app);
        if (!_confirm(Ask(question, destructive: false)))
        {
            return;
        }

        var changes = new AppChanges(name);
        using var work = Begin();
        var touched = false;
        try
        {
            Status = PageStatus.Busy("Putting back the previous " + name + "…");
            using var turn = await TakeTurnAsync(work.Token);
            using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: work.Token);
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

    private async Task RemoveAsync()
    {
        var host = _hostFor().Trim();
        if (!IsIdle || _read is not { } read || _selected?.App is not { CanRemove: true } app || host.Length == 0 || BayIsBusy())
        {
            return;
        }

        var name = AppsPage.AppName(app, read.Apps);
        if (!_confirm(Ask(AppsPage.Remove(app, read.Apps), destructive: true)))
        {
            return;
        }

        var changes = new AppChanges(name);
        using var work = Begin();
        var touched = false;
        var sent = false;
        try
        {
            Status = PageStatus.Busy("Removing " + name + "…");
            using var turn = await TakeTurnAsync(work.Token);
            using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: work.Token);
            touched = true;
            sent = true;
            await AppInstaller.RemoveAsync(bay, app, confirmed: false, work.Token);
            Status = PageStatus.Ok(name + " is no longer on the PS2", app.Known is not null ? "You can install it again from MORE APPS." : "It was deleted for good.");
        }
        catch (Exception ex) when (Reported(ex))
        {
            // Loadout Bay's guard refuses before it deletes anything; any other failure may come halfway.
            if (sent && ex is not (BayGuardException or AppRefusedException))
            {
                changes.MayHaveRemoved();
            }

            Status = Failure(ex, name + " wasn't removed", changes);
        }
        finally
        {
            try
            {
                LogResult();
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
    }

    private async Task AddBayEntryAsync()
    {
        var host = _hostFor().Trim();
        if (!IsIdle || _read is not { } read || read.Entry.State != BayEntryState.CanAdd || host.Length == 0 || BayIsBusy())
        {
            return;
        }

        var missing = read.Entry.Missing;
        if (!_confirm(Ask(AppsPage.AddEntry(Scene(read)), destructive: false)))
        {
            return;
        }

        var changes = new AppChanges("Loadout Bay");
        var headline = "Loadout Bay wasn't added";
        using var work = Begin();
        var touched = false;
        try
        {
            Status = PageStatus.Busy(AppsPage.Adding(missing));
            using var turn = await TakeTurnAsync(work.Token);
            using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: work.Token);
            touched = true;
            var info = await bay.GetConsoleInfoAsync(work.Token);
            var result = await AddEntryAsync(bay, info);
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
    /// PS2 Setup's "Put Loadout Bay on the hard disk…": this page's question and flow, the PS2 read first when this page
    /// hasn't read it. <paramref name="busy"/> hears each busy line meanwhile, as this page isn't the one on screen. Gives
    /// how it ended, and whether it went as far as sending Loadout Bay (else nothing on the PS2 changed: the page was busy,
    /// couldn't read the PS2, or stopped before it sent), or null when it stopped at its question.
    /// </summary>
    public async Task<PutBayOutcome?> PutBayOnDiskFromSetupAsync(Action<PageStatus> busy)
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
            if (_read is null)
            {
                await RefreshAsync();
                if (_read is null)
                {
                    return new PutBayOutcome(Status, Touched: false);
                }
            }

            var before = Status;
            var touched = await PutBayOnDiskAsync();
            return ReferenceEquals(Status, before) ? null : new PutBayOutcome(Status, touched);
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

        if (!_confirm(Ask(AppsPage.PutOnHardDisk(scene, ProductInfo.Version), destructive: false)))
        {
            return false;
        }

        // The copy goes over any copy there, so that copy's room counts as free.
        var needed = elf.Length + (2 * AppInstaller.FileOverheadBytes);
        var free = read.Info.OplFreeBytes + (scene.Bay?.Size ?? 0);
        if (free < needed)
        {
            Status = PageStatus.Error(
                "Loadout Bay doesn't fit",
                "It needs " + AppsPage.Sizes(needed, free).First + "; OPL's partition has " + AppsPage.Sizes(needed, free).Second + " free. Remove an app you don't use, then try again. Nothing on the PS2 changed.");
            return false;
        }

        var changes = new AppChanges("Loadout Bay");
        using var work = Begin();
        var touched = false;
        try
        {
            Status = PageStatus.Busy("Putting Loadout Bay on the hard disk…");
            await PutBayAsync(host, elf, changes, () => touched = true, work.Token);
            Status = PageStatus.Ok("Loadout Bay " + ProductInfo.Version + " is on the hard disk", "Start it from OPL's Apps tab from now on.");
        }
        catch (Exception ex) when (Reported(ex))
        {
            Status = Failure(ex, "Loadout Bay wasn't put on the hard disk", changes);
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
    // it replaces, so its Restore previous menu… can bring it back.
    private async Task<BayEntryResult> AddEntryAsync(LoadoutBayClient bay, BayConsoleInfo info)
    {
        SetCanCancel(false);
        try
        {
            return await LauncherConfigs.AddAsync(bay, info, CancellationToken.None, _copies, SetupCopies.DefaultRoot);
        }
        finally
        {
            SetCanCancel(true);
        }
    }

    // Puts this Loadout's Loadout Bay into OPL's Apps tab, in Loadout Bay's turn, noting it; a failure after the connection
    // was made may leave its copy unfinished. touched hears that the PS2 may change from now on: once the turn is taken, so
    // a Cancel while it waits for Loadout Bay reads nothing again.
    private async Task PutBayAsync(string host, byte[] elf, AppChanges changes, Action touched, CancellationToken cancellationToken)
    {
        using var turn = await TakeTurnAsync(cancellationToken);
        touched();
        try
        {
            await BayUpgrade.PutOnHardDiskAsync(host, elf, cancellationToken: cancellationToken);
            changes.BayPutOnHardDisk(done: true);
        }
        catch (Exception ex) when (ex is OperationCanceledException or LoadoutBayException { Unreachable: false })
        {
            changes.BayPutOnHardDisk(done: false);
            throw;
        }
    }

    // Reads the PS2 for a plan on a connection of its own, closed again before any question is asked: Loadout Bay
    // closes a connection that has waited 30 seconds.
    private async Task<Snapshot> ReadForPlanAsync(string host, CancellationToken cancellationToken)
    {
        using var turn = await TakeTurnAsync(cancellationToken);
        using var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: cancellationToken);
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

        if (plan.BackupsThatWouldFit.Count == 0)
        {
            var (headline, detail) = AppsPage.DoesntFit(appName, plan);
            Status = PageStatus.Error(headline, detail + " " + changes.Describe());
            return false;
        }

        Status = PageStatus.Warn(appName + " doesn't fit yet", "Deleting previous versions would make room.");
        if (!_confirm(Ask(AppsPage.MakeRoom(appName, plan, read.Apps), destructive: true)))
        {
            Status = PageStatus.Idle(appName + " wasn't put on the PS2", "Nothing on the PS2 changed.");
            return false;
        }

        return true;
    }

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
        AppFollowRecord? follow = null)
    {
        var (roomy, deleted) = await AppInstaller.MakeRoomAsync(bay, plan, deleteFirst, apps, changes, cancellationToken);
        foreach (var path in deleted)
        {
            _log.Add("Deleted " + path + " from the PS2 to make room for " + appName + ".");
        }

        if (!roomy.Fits)
        {
            var (headline, detail) = AppsPage.DoesntFit(appName, roomy);
            Status = PageStatus.Error(headline, detail + " " + changes.Describe());
            return false;
        }

        var sending = "Sending " + AppsPage.Appositive(target) + " to the PS2…";
        Status = PageStatus.Busy(sending, string.Empty, 0);
        var progress = new Progress<long>(sent => Status = PageStatus.Busy(
            sending,
            AppsPage.Size(sent) + " of " + AppsPage.Size(payload.Bytes),
            payload.Bytes == 0 ? 100 : sent * 100.0 / payload.Bytes));
        await AppInstaller.InstallAsync(bay, roomy, payload.Elf, title, confirmed, progress, cancellationToken, payload.Extras, changes, follow);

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
    private static PageStatus Failure(Exception ex, string headline, AppChanges changes, bool update = false)
    {
        if (ex is OperationCanceledException)
        {
            return PageStatus.Warn(changes.Any ? headline : "Cancelled", changes.Cancelled(update));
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
        return Stopped(headline, reason, changes, update);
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
            CancelIsDefault: question.Warn);

    /// <summary>
    /// What keeps Loadout Bay busy changed (a game's install, Installed Games' read or PS2 Setup's card job began or ended;
    /// MainViewModel tells it): the busy line <see cref="BayIsBusy"/> left in the status, still shown, gives way to the line of
    /// what keeps Loadout Bay busy now, or, once nothing does, to what the status said before it, so "Loadout Bay is
    /// installing a game" never outlasts the install (round 3b's Minor 3, J5; Core's rule, <see cref="SetupBusy.After"/>, as
    /// PS2 Setup's since H5). Any other status stays.
    /// </summary>
    public void BayBusyChanged()
    {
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
                Status = _beforeBusy ?? (_read is { } read ? ReadStatus(read) : Status);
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

    // What keeps Loadout Bay busy for this page now.
    private BayBusy BusyNow() => SetupBusy.OfApps(_installing(), _reading(), CardJobRuns());

    // --- The empty state ---

    private async Task FindBayAsync()
    {
        if (!IsIdle)
        {
            return;
        }

        SetFinding(true);
        SetEmptyNote(BaySearch.Asking);
        BaySearchResult result;
        try
        {
            result = await BaySearch.RunAsync(SetEmptyNote, CancellationToken.None);
        }
        finally
        {
            SetFinding(false);
        }

        var chosen = result.Found.Count switch
        {
            0 => null,
            1 => result.Found[0],
            _ => _choose(new Question(
                    string.Create(CultureInfo.CurrentCulture, $"Found {result.Found.Count} Loadout Bays"),
                    "Choose the one Loadout connects to:",
                    "_Use this one",
                    "_Cancel",
                    Items: result.Found.Select(BaySearch.Line).ToList(),
                    ChooseItem: true)) is { } index ? result.Found[index] : null,
        };
        if (chosen is not null)
        {
            _useBay(chosen);
        }

        SetEmptyNote(
            result.Off ? NetworkSearch.OffLine
            : result.NoNetwork ? BaySearch.NoNetwork
            : chosen is not null ? "Found Loadout Bay " + chosen.Version + " at " + chosen.Address + ". Connect reads its apps."
            : result.Found.Count > 0 ? "Start Loadout Bay on the PS2, then Connect."
            : "No Loadout Bay answered. Check that it runs on the PS2, that the PS2 and this PC are on the same network, and that Windows Firewall lets Loadout through.");
        _log.Add("Find Bay: " + EmptyDetail);
    }

    // Installed Games' Connect offers the update (or sends it, with the update check on); then the apps are read.
    private async Task UpdateBayAsync()
    {
        if (!IsIdle)
        {
            return;
        }

        // Installed Games' Connect runs the update and says how it went there; the page waits, with nothing to cancel.
        _updatingBay = true;
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanAdd));
        Status = PageStatus.Busy("Updating Loadout Bay", "Loadout sends Loadout Bay " + ProductInfo.Version + " to the PS2, then reads its apps.");
        try
        {
            await _updateBay();
        }
        finally
        {
            _updatingBay = false;
            OnPropertyChanged(nameof(IsIdle));
            OnPropertyChanged(nameof(CanAdd));
        }

        _mode = Mode.NotConnected;
        OnModeChanged();
        await RefreshAsync();
    }

    private void SetEmptyNote(string note)
    {
        _emptyNote = note;
        OnPropertyChanged(nameof(EmptyDetail));
    }

    private void SetFinding(bool value)
    {
        _finding = value;
        OnPropertyChanged(nameof(IsFinding));
        OnPropertyChanged(nameof(IsIdle));
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(FindLabel));
    }

    private CancellationTokenSource Begin()
    {
        _before = Status;
        _work = new CancellationTokenSource();
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsIdle));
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
        _noCancel = false;
        // Releases read meanwhile show once the page is idle again.
        if (_mode == Mode.Connected)
        {
            Rebuild();
        }

        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsIdle));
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
    private sealed record Snapshot(string Host, string BayVersion, BayConsoleInfo Info, IReadOnlyList<PsApp> Apps, BayEntryPlan Entry);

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
