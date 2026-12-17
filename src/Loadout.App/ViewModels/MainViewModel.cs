using System.Globalization;
using System.IO;
using Loadout.Apps;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Discs;
using Loadout.Images;
using Loadout.Metadata;
using Loadout.Persistence;

namespace Loadout.App;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly OperationLog _log;
    private readonly Func<Question, bool> _confirm;
    private readonly Action<Action> _later;
    private readonly SetupCopyStore _setupCopies;
    private readonly Loadout.Cards.AutoBackupSession _autoBackups;

    // The put-right at a Connect of the PS2's card changes cut short (C17-2), for the three pages that connect.
    private readonly CardPutRights _putRights;
    private NavPage _selected;
    private bool _renaming;
    private string? _cardActivity;

    // True while the saves of PS2 Setup cut short are looked for after Installed Games' Connect: the Apps page and PS2
    // Setup wait for it as for Installed Games' read, as Loadout Bay serves one connection at a time.
    private bool _checkingCutShort;

    public MainViewModel(
        AppSettingsStore settingsStore,
        InstalledGameListStore savedList,
        ArtworkCache artworkCache,
        ArtworkDownloader artworkDownloader,
        OperationLog log,
        Func<Question, bool> confirm,
        Func<Question, int?> choose,
        Func<Question, string?> askText,
        IDiscTitleCatalog titles,
        Func<byte[]?> bundledBay,
        Loadout.Updates.GitHubReleaseFeed releases,
        Loadout.Discs.RedumpDatCache redump,
        Loadout.Drives.IDriveFinder drives,
        string? savedTarget,
        Action<string> saveTarget,
        DriveSetupStore driveSetupStore,
        Func<Loadout.Drives.DriveTarget, Loadout.Drives.DriveSetup, bool, Loadout.Drives.DriveSetup?> askDriveSetup,
        Action<Action> later,
        NhddlSource nhddl,
        LoaderFileStore loaderFiles,
        Func<Question, QuestionAnswer?> answer,
        Func<Loadout.Drives.PrepareRequest, IProgress<string>, Task<PrepareResult>> prepare,
        bool allowVirtualDrives,
        Loadout.Drives.IDriveEjector ejector,
        AppSource apps,
        Func<VersionChoiceSetup, VersionPick?> chooseVersion,
        FollowedAppStore followedApps,
        SetupCopyStore setupCopies,
        Loadout.Cards.SaveBackups saveBackups,
        SaveBackupStore saveBackupStore,
        Loadout.Cards.CardJobs cardJobs,
        Func<DiscId, string?> savedTitle,
        UiStateStore uiState,
        Loadout.Cards.IconCache cardIcons)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(savedList);
        ArgumentNullException.ThrowIfNull(artworkCache);
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _later = later ?? throw new ArgumentNullException(nameof(later));
        _setupCopies = setupCopies ?? throw new ArgumentNullException(nameof(setupCopies));
        var stored = settingsStore.Load();
        // Settings' "Saves backups" stops the automatic backup before the backups move, so none is written to the old folder.
        Settings = new SettingsViewModel(settingsStore, stored, log, saveBackupStore, saveBackups, confirm, () => _autoBackups?.Cancel());
        _putRights = new CardPutRights(cardJobs, saveBackups, BayTurn, log, confirm);
        var namer = new GameNamer(askText);

        // Loadout Bay serves one connection at a time: every page takes BayTurn for each call that connects to it, and a page
        // that has to wait says for what, with its own Cancel. The pages' refusals while a game installs, Installed Games
        // reads or the Apps page uses it are asked first, as before.
        // After an install, the list read from the PS2 goes to Installed Games and is saved, as after Connect.
        Install = new InstallViewModel(
            log,
            CurrentHost,
            library => AfterInstallAsync(savedList, library),
            titles,
            confirm,
            namer,
            artworkCache,
            artworkDownloader,
            new InstallTicks(stored.InstallPage, options => Settings.SaveInstallOptions(settings => settings with { InstallPage = options })),
            redump.LoadCached,
            saveBackups,
            BayTurn);
        Installed = new InstalledGamesViewModel(
            artworkCache,
            () => Settings.Host,
            library => KeepList(savedList, library),
            log,
            confirm,
            choose,
            bay => Settings.Use(bay),
            titles,
            bundledBay,
            () => Settings.CheckForUpdates,
            BayTurn);
        Artwork = new ArtworkViewModel(artworkCache, artworkDownloader, () => Settings.Host, () => Installed.Games, log, BayTurn, () => Target?.Drive, () => (IReadOnlyList<Loadout.Drives.DriveGame>?)DriveGames?.Games ?? []);
        // Loadout Bay serves one connection at a time: Apps waits while a game installs on the PS2 or Installed Games reads.
        // After its read it looks for the saves of PS2 Setup cut short, and PS2 Setup hears of them.
        Apps = new AppsViewModel(
            () => Settings.Host,
            confirm,
            choose,
            askText,
            log,
            () => Settings.CheckForUpdates,
            apps,
            nhddl,
            loaderFiles,
            bundledBay,
            bay => Settings.Use(bay),
            () => Installed.ConnectAndOfferUpdateAsync(),
            InstallsOnPs2,
            InstalledReads,
            chooseVersion,
            answer,
            followedApps,
            setupCopies,
            CutShortFound,
            Connected,
            BayTurn);
        // PS2 Setup waits as Apps does, and while the Apps page uses Loadout Bay; its Put Loadout Bay on the hard disk… is
        // the Apps page's. Opened while the Apps page was busy, it reads once that page is done.
        Setup = new SetupViewModel(
            () => Settings.Host,
            confirm,
            answer,
            askText,
            choose,
            log,
            loaderFiles,
            followedApps,
            setupCopies,
            InstallsOnPs2,
            InstalledReads,
            () => Apps.IsBusy,
            () => Installed.ConnectAndOfferUpdateAsync(),
            busy => Apps.PutBayOnDiskFromSetupAsync(busy),
            () => Installed.IsConnected ? Installed.Games.Count : null,
            bay => Settings.Use(bay),
            ShowAppsPage,
            Connected,
            BayTurn,
            // The Memory cards tab: Backups on this PC, the card jobs, the icons and fold state kept on this PC, the titles,
            // Installed Games' games once it has read them, the target picker's drives, PCSX2's Documents folder, the saves
            // folder as the tab names it, Settings for M20's button, the save list's covers, fetched as the Artwork page
            // fetches them, the rail's line of a card job, Eject asking again whether Loadout writes to a drive as a job or a
            // drive's put-right starts and ends, and the saves folder Open the folder opens.
            new CardsTabServices(
                saveBackups,
                cardJobs,
                BayTurn,
                cardIcons,
                uiState,
                savedTitle,
                () => Installed.IsConnected ? InstalledCardGames() : null,
                () => Target?.Drives ?? [],
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                log,
                () => Loadout.Cards.CardTexts.FolderShown(Settings.SavesFolder, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                () => FollowLink(Loadout.Setup.SetupTexts.SettingsLink),
                artworkDownloader.CoverAsync,
                ShowCardActivity,
                BusyChanged,
                () => Settings.SavesFolder,
                _putRights));
        // When Installed Games' Connect ends connected, the saves of PS2 Setup cut short are looked for first; then, as after
        // any end of Installed Games' work with Loadout Bay, Apps or PS2 Setup, opened right after Connect, reads.
        Installed.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(InstalledGamesViewModel.CanConnect) or nameof(InstalledGamesViewModel.IsConnectRunning))
                || !Installed.CanConnect || Installed.IsConnectRunning || _checkingCutShort)
            {
                return;
            }

            // A Connect whose wait for Loadout Bay the user cancelled read nothing: the Cancel stands, so no check and no
            // read of the page shown follow it.
            if (e.PropertyName == nameof(InstalledGamesViewModel.IsConnectRunning) && Installed.ConnectCancelled)
            {
                return;
            }

            if (e.PropertyName == nameof(InstalledGamesViewModel.IsConnectRunning) && Installed.IsConnected)
            {
                _ = AfterConnectAsync();
            }
            else
            {
                OpenShownPage();
            }
        };
        Apps.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AppsViewModel.IsBusy) && !Apps.IsBusy && _selected?.Content is SetupViewModel shown)
            {
                shown.Opened(Installed.IsConnected);
            }
        };
        // The automatic backups of the PS2's saves (the spec's "Automatic backups"), asked once per PS2 and run at the three
        // Connects in Loadout Bay's background turn, which gives way to every page. The question is the dialog's, never
        // while Loadout Bay installs; its news is the rail's card line and PS2 Setup's status, whose Cancel stops it; and
        // Settings' "Automatic backups" follows the PS2 it notes. titleOf is read on the thread pool too. The question waits
        // while another window is open (MayAsk, which the window sets).
        _autoBackups = new Loadout.Cards.AutoBackupSession(
            BayTurn,
            saveBackupStore,
            saveBackups,
            cardJobs,
            savedTitle,
            TimeProvider.System,
            question => confirm(CardQuestions.ToQuestion(question)),
            () => MayAsk(),
            InstallsOnPs2,
            () => Loadout.Cards.CardTexts.FolderShown(Settings.SavesFolder, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            log);
        // As it runs and ends, Eject asks again whether Loadout writes to a drive: the saves folder may be on one (C17-11).
        _autoBackups.News += (_, news) =>
        {
            ShowCardActivity(news);
            Setup.ShowAutoBackup(PageStatus.Of(news), _autoBackups.IsRunning);
            BusyChanged();
        };
        _autoBackups.EndedWithoutNews += (_, _) =>
        {
            ShowCardActivity(null);
            Setup.ShowAutoBackup(null, _autoBackups.IsRunning);
            BusyChanged();
        };
        _autoBackups.Noted += (_, _) => Settings.ReadAutoBackup();
        // G2: Backups on this PC lists what a run kept, as after a card job.
        _autoBackups.BackupsChanged += (_, _) => Setup.MemoryCards.BackupsChanged();
        Setup.StopAutoBackup = _autoBackups.Cancel;

        // The Apps page doesn't start using Loadout Bay while PS2 Setup's card job does; its read puts right the PS2's card
        // changes cut short, whose news PS2 Setup's Memory cards tab has too, its cards read again.
        Apps.CardJobRuns = () => Setup.MemoryCards.JobUsesBay;
        Apps.PutRights = _putRights;
        Apps.PutRightDone = news =>
        {
            if (news is not null)
            {
                Setup.ShowCardNews(PageStatus.Of(news));
            }

            Setup.MemoryCards.PutRightDone();
        };
        Logs = new LogsViewModel(log);
        About = new AboutViewModel(releases, log);
        Backup = new BackupViewModel(
            Drives(log),
            log,
            Settings,
            titles,
            redump,
            Install,
            confirm,
            choose,
            namer,
            // The list's On column: the games on the target the picker names, the PS2 or a drive.
            () => Target?.Drive is not null ? [.. DriveGames?.Games.Select(g => g.DiscId) ?? []] : [.. Installed.Games.Select(g => g.DiscId)],
            new InstallTicks(stored.BackupPage, options => Settings.SaveInstallOptions(settings => settings with { BackupPage = options })),
            new CopyFormats(stored.BackupFormats, formats => Settings.SaveInstallOptions(settings => settings with { BackupFormats = formats })));
        Pages =
        [
            new NavPage { Title = "Installed Games", Content = Installed, Number = 1 },
            new NavPage { Title = "Install", Content = Install, Number = 2 },
            new NavPage { Title = "Backup", Content = Backup, Number = 3 },
            new NavPage { Title = "Artwork", Content = Artwork, Number = 4 },
            new NavPage { Title = "Apps", Content = Apps, Number = 5 },
            new NavPage { Title = "PS2 Setup", Content = Setup, Number = 6 },
            new NavPage { Title = "Settings", Content = Settings, Number = 7 },
            new NavPage { Title = "Logs", Content = Logs, Number = 8 },
            new NavPage { Title = "About", Content = About, Number = 9 },
        ];
        _selected = Pages[0];

        // The target picker on Installed Games and Install: the PS2, or a drive (never an internal disk). A drive's
        // first pick asks how the PS2 reads it; Settings' Drives section lists the answers.
        // The drive's list can remove its games, give them cards and change a title or OPL's modes, as for the PS2.
        DriveGames = new DriveGamesViewModel(log, confirm, choose, () => Target?.Selected.Setup, drive => WritesTo(drive));
        var setups = new DriveSetups(driveSetupStore, log);
        DriveSettings = new DriveSetupsViewModel(setups);
        Target = new TargetPicker(drives, () => Settings.Host.Trim(), savedTarget, saveTarget, log, setups, askDriveSetup, later);
        Target.Changed += (_, _) => ApplyTarget();

        // A drive set up for NHDDL: the offer to get NHDDL and Neutrino onto it, or newer ones.
        Target.Nhddl = new NhddlOfferViewModel(Target, setups, nhddl, loaderFiles, confirm, () => Settings.CheckForUpdates, log, later);

        // Prepare for PS2: the picker's link and Settings' Drives rows erase a drive and partition and format it.
        Target.Prepare = new DrivePrepareViewModel(Target, setups, answer, prepare, log, allowVirtualDrives);
        DriveSettings.PrepareDrive = drive => _ = Target.Prepare.PrepareAsync(drive);
        Install.Choose = choose;
        Install.PrepareDrive = drive => _ = Target.Prepare.PrepareAsync(drive);

        // Eject: the picker's link and the Done lines' links, and a drive's card's on PS2 Setup's Memory cards tab, off while
        // Loadout writes to the drive. A drive ejected from that tab, which wasn't the one picked, keeps the picked one's offers.
        Target.Eject = new DriveEjectViewModel(Target, ejector, WritesTo, EjectBlockers.Since, log);
        Target.Eject.Ejected += (_, ejected) => KeepEjectOffers(Target.Drive is { } picked && picked.Key != ejected.Key ? picked : null);
        Setup.MemoryCards.UseEject(Target.Eject);
        Install.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(InstallViewModel.IsInstalling), nameof(InstallViewModel.IsWorking));
        Artwork.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(ArtworkViewModel.IsBusy));
        Backup.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(BackupViewModel.IsWorking));

        // PS2 Setup's line that Loadout Bay is busy (P8, P9) goes once what keeps it busy ends: a game's install, from Install
        // or Back up discs, Installed Games' read, or the Apps page's work (Tester H's H5); so does the Apps page's, which also
        // waits for PS2 Setup's card job (J5).
        Install.PropertyChanged += (_, e) => BayBusyMayChange(e.PropertyName, nameof(InstallViewModel.IsInstalling), nameof(InstallViewModel.InstallingTo));
        Backup.PropertyChanged += (_, e) => BayBusyMayChange(e.PropertyName, nameof(BackupViewModel.IsInstallingOnPs2));
        Installed.PropertyChanged += (_, e) => BayBusyMayChange(e.PropertyName, nameof(InstalledGamesViewModel.CanConnect), nameof(InstalledGamesViewModel.IsConnectRunning));
        Apps.PropertyChanged += (_, e) => BayBusyMayChange(e.PropertyName, nameof(AppsViewModel.IsBusy));
        Setup.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or nameof(SetupViewModel.IsBusy))
            {
                Apps.BayBusyChanged();
            }
        };
        Target.Nhddl.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(NhddlOfferViewModel.IsBusy));
        Target.Prepare.PropertyChanged += (_, _) => BusyChanged();
        Target.Eject.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DriveEjectViewModel.IsEjecting))
            {
                DriveGames.Notify();
            }
        };
        DriveGames.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(DriveGamesViewModel.IsWorking));
        DriveGames.Changed += (_, _) => Target.Refresh();

        // A drive whose loader changes between OPL's names and NHDDL's has its games renamed for the new one.
        setups.Saved += (_, saved) => later(() => _ = RenameForLoaderAsync(saved, titles, redump.LoadCached));

        // The drive's games, as read for Installed Games, mark the queue's rows that are already there.
        DriveGames.GamesRead += (_, _) =>
        {
            Install.ReplaceDriveGames(DriveGames.Games.Select(game => game.DiscId));
            if (_selected.Content is ArtworkViewModel artwork)
            {
                artwork.Refresh();
            }
            else if (_selected.Content is BackupViewModel backup)
            {
                backup.RefreshList();
            }
        };

        // After installs to a drive: its free space and its games again.
        Install.DriveInstalled += (_, _) =>
        {
            Target.Refresh();
            if (Target.Drive is { } drive)
            {
                _ = DriveGames.ShowAsync(drive);
            }
        };
        Target.DrivesRead += (_, _) => DriveSettings.ShowPlugged(Target.Drives);
        DriveSettings.ShowPlugged(Target.Drives);

        // The drive watch: a drive plugged in has its card changes cut short put right, whether or not the Memory cards tab
        // was opened, and that tab's groups follow the drives plugged in or out.
        Target.DrivesRead += (_, _) => Setup.MemoryCards.DrivesChanged(Target.Drives);
        Setup.MemoryCards.DrivesChanged(Target.Drives);
        ApplyTarget();

        // One taskbar button for backups and installs: a backup's state when it shows one, else the installs'.
        Backup.PropertyChanged += (_, e) => TaskbarChanged(e.PropertyName);
        Install.PropertyChanged += (_, e) => TaskbarChanged(e.PropertyName);

        ShowInstalledCommand = new RelayCommand(() => SelectedPage = Pages[0]);
        ShowInstallCommand = new RelayCommand(() => SelectedPage = Pages[1]);
        ShowBackupCommand = new RelayCommand(() => SelectedPage = Pages[2]);
        ShowSetupCommand = new RelayCommand(() => SelectedPage = Pages[5]);
        // The page first, then its tab, so the tab's opening reads this PC's cards once.
        ShowCardsCommand = new RelayCommand(() =>
        {
            SelectedPage = Pages[5];
            Setup.Tab = 2;
        });
        LoadSavedList(savedList);
    }

    /// <summary>The rail's card line: PS2 Setup's Memory cards tab.</summary>
    public System.Windows.Input.ICommand ShowCardsCommand { get; }

    /// <summary>
    /// False while a question of Loadout's own can't open, as another window is open over the main window (the window sets
    /// it): the automatic backup's question waits until it is true.
    /// </summary>
    public Func<bool> MayAsk { get; set; } = () => true;

    /// <summary>
    /// The rail's line of the automatic backup, or of a card job, while it runs ("Backing up saves · 3 of 12"), under
    /// Install's, as a link to PS2 Setup's Memory cards tab; null while none runs.
    /// </summary>
    public string? CardActivity
    {
        get => _cardActivity;
        private set
        {
            if (SetField(ref _cardActivity, value))
            {
                OnPropertyChanged(nameof(HasCardActivity));
            }
        }
    }

    public bool HasCardActivity => !string.IsNullOrEmpty(_cardActivity);

    /// <summary>A card job's or the automatic backup's news on the rail: a busy line's rail line, while it runs; none after it.</summary>
    public void ShowCardActivity(Loadout.Cards.CardNews? news) =>
        CardActivity = news is { Kind: Loadout.Cards.CardNewsKind.Busy, RailLine: { Length: > 0 } line } ? line : null;

    // A Connect, of Installed Games, the Apps page or PS2 Setup: the PS2 is noted, then its saves' automatic backup asked or
    // run, in Loadout Bay's background turn once the page lets go of it. info is the console's setup the page read, or
    // null when the backup reads it itself. Each of the three puts right the card changes cut short first (C17-2).
    private void Connected(string host, BayConsoleInfo? info) => _ = BackUpSavesAsync(host, info);

    // The automatic backup's own failures are its news; anything else is an unexpected error, logged.
    private async Task BackUpSavesAsync(string host, BayConsoleInfo? info)
    {
        try
        {
            await _autoBackups.ConnectedAsync(host, info, InstalledCardGames());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write("Automatic backup", ex);
            ReportUnexpected(ex);
        }
    }

    // The PS2's installed games, which name OPL's cards in the backups.
    private IReadOnlyList<Loadout.Cards.CardGame> InstalledCardGames() =>
    [
        .. Installed.Games
            .Select(game => DiscId.TryParse(game.DiscId, out var id) ? new Loadout.Cards.CardGame(id, game.Title, game.MemoryCard?.Card) : null)
            .OfType<Loadout.Cards.CardGame>(),
    ];

    /// <summary>The status panels' link beside a save of PS2 Setup cut short: opens PS2 Setup.</summary>
    public System.Windows.Input.ICommand ShowSetupCommand { get; }

    // A game installs on the PS2, from Install or Back up discs.
    private bool InstallsOnPs2() => (Install.IsInstalling && Install.InstallingTo is null) || Backup?.IsInstallingOnPs2 == true;

    // Installed Games reads from Loadout Bay, or the saves of PS2 Setup cut short are looked for after its Connect.
    private bool InstalledReads() => !Installed.CanConnect || Installed.IsConnectRunning || _checkingCutShort;

    // The saves of PS2 Setup cut short that the Apps page's read found through host, or that none was: PS2 Setup hears of them.
    private void CutShortFound(string host, IReadOnlyList<Loadout.Setup.CutShortFind> finds) => Setup.ShowCutShort(host, finds);

    // PS2 Setup's way to the Apps page (O5's Go to Apps).
    private void ShowAppsPage() => SelectedPage = Pages[4];

    // After Installed Games' Connect: the saves of PS2 Setup cut short through its address, on a connection of its own,
    // made only when a note of that address waits, in Loadout Bay's turn (Installed Games says so while it waits, with its
    // Cancel). PS2 Setup hears of them all (or that there are none), and the first takes Installed Games' status, with the
    // link to PS2 Setup. Then the page shown reads, as after any Connect: one connection after the other. Then the PS2 is
    // noted and its saves' automatic backup asked or run (Connected), in Loadout Bay's background turn, which waits for
    // that read. A failure, and a wait cancelled, are only logged.
    private async Task AfterConnectAsync()
    {
        var host = Settings.Host.Trim();
        if (host.Length > 0)
        {
            _checkingCutShort = true;
            try
            {
                var whole = new List<string>();
                IReadOnlyList<Loadout.Setup.CutShortFind>? finds = [];
                if (_setupCopies.Pending(host).Count > 0)
                {
                    // Only then does it connect, so only then does it wait for Loadout Bay's turn.
                    finds = null;
                    using var turn = await Installed.TakeTurnAsync();
                    if (turn is not null)
                    {
                        finds = await Loadout.Setup.CutShort.CheckAsync(host, _setupCopies, CancellationToken.None, whole: whole);
                    }
                }

                if (finds is null)
                {
                    _log.Add("Loadout didn't check whether a save of PS2 Setup was cut short: " + BayTurn.Cancelled + " The next Connect checks.");
                }
                else
                {
                    Setup.ShowCutShort(host, finds);
                    if (finds.Count > 0)
                    {
                        Installed.ShowCutShort(finds[0]);
                    }
                    else if (Loadout.Setup.SetupTexts.SavedWhole(whole) is { } saved)
                    {
                        // A save once cut short that reads back whole: the page that connected says so, once.
                        Installed.ShowSavedWhole(saved.Headline, saved.Detail);
                    }
                }
            }
            catch (Exception ex) when (ex is LoadoutBayException or Microsoft.Data.Sqlite.SqliteException)
            {
                _log.Add("Loadout couldn't check whether a save of PS2 Setup was cut short: " + ex.Message);
            }

            // Then the PS2's card changes cut short are put right, before anything else writes to OPL's partition (C17-2). An
            // error nothing handled skips neither the page's read nor the automatic backup (F9).
            try
            {
                await PutRightAsync(host);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                ErrorLog.Write("Put right", ex);
                ReportUnexpected(ex);
            }
            finally
            {
                _checkingCutShort = false;
                Setup.BayBusyChanged();
                Apps.BayBusyChanged();
            }
        }

        // The page's read asks for Loadout Bay first, so the backup's background turn waits for it. The installed games now
        // name OPL's cards on the Memory cards tab. That read doesn't put right again what this Connect just did (F6): it asks
        // as it begins, before its first wait.
        _putRights.RanAtConnect(host.Length > 0 ? host : null);
        try
        {
            OpenShownPage();
        }
        finally
        {
            _putRights.RanAtConnect(null);
        }

        Setup.MemoryCards.InstalledGamesRead();
        if (host.Length > 0)
        {
            Connected(host, null);
        }
    }

    // After Installed Games' Connect, which reads no console key: only while a PS2's card has an open record, a connection of
    // its own in the put-right's turn reads the console's setup and puts right its card changes cut short (C17-2); once that
    // turn is released, the questions about saves that may not be whole are asked, each answer in a turn of its own, with
    // Installed Games' status saying so. Its news is that page's and PS2 Setup's Memory cards tab's, whose cards are read
    // again. A failure to connect is only logged: the next Connect checks.
    private async Task PutRightAsync(string host)
    {
        if (!_putRights.AnyOpen())
        {
            return;
        }

        IReadOnlyList<Loadout.Cards.CardFinding> found;
        try
        {
            using (await BayTurn.TakeAsync(BayUse.PutRight, CancellationToken.None))
            using (var bay = await LoadoutBayClient.ConnectAsync(host, cancellationToken: CancellationToken.None))
            {
                BayConsoleInfo? info = null;
                try
                {
                    info = await bay.GetConsoleInfoAsync(CancellationToken.None);
                }
                catch (LoadoutBayException ex) when (ex.Status != 0)
                {
                    // A Loadout Bay too old to tell the console: nothing is put right unasked.
                }

                found = await _putRights.FindAsync(bay, info);
            }
        }
        catch (LoadoutBayException ex)
        {
            _log.Add("Loadout couldn't check the PS2's cards for a change that didn't finish: " + ex.Message + " The next Connect checks them.");
            return;
        }

        if (found.Count == 0)
        {
            return;
        }

        var before = Installed.Status;
        var news = await _putRights.AnswerAsync(host, found, busy => Installed.ShowCardNews(PageStatus.Of(busy)));
        if (news is not null)
        {
            Installed.ShowCardNews(PageStatus.Of(news));
            Setup.ShowCardNews(PageStatus.Of(news));
        }
        else if (Installed.Status.Kind == StatusKind.Busy)
        {
            Installed.ShowCardNews(before, log: false);
        }

        Setup.MemoryCards.PutRightDone();
    }

    // Apps and PS2 Setup read by themselves when opened once Loadout has connected, if they haven't read yet.
    private void OpenShownPage()
    {
        if (_selected?.Content is AppsViewModel apps)
        {
            apps.Opened(Installed.IsConnected);
        }
        else if (_selected?.Content is SetupViewModel setup)
        {
            setup.Opened(Installed.IsConnected);
        }
    }

    /// <summary>The empty states' way to the page that fills them.</summary>
    public System.Windows.Input.ICommand ShowInstalledCommand { get; }

    public System.Windows.Input.ICommand ShowInstallCommand { get; }

    /// <summary>Install's way to Back up discs.</summary>
    public System.Windows.Input.ICommand ShowBackupCommand { get; }

    public BackupViewModel Backup { get; }

    /// <summary>
    /// Loadout Bay's one owner: every call that connects to it, on any page, holds this turn for exactly that call or
    /// connection, never across a question; an update of Loadout waits while anything holds it.
    /// </summary>
    public BayTurn BayTurn { get; } = new();

    public InstalledGamesViewModel Installed { get; }

    /// <summary>The taskbar button's state: a backup's when it shows one, else the installs'.</summary>
    public System.Windows.Shell.TaskbarItemProgressState TaskbarState =>
        Backup.TaskbarState != System.Windows.Shell.TaskbarItemProgressState.None ? Backup.TaskbarState : Install.TaskbarState;

    /// <summary>The taskbar button's progress, 0 to 1, from the same source as <see cref="TaskbarState"/>.</summary>
    public double TaskbarProgress =>
        Backup.TaskbarState != System.Windows.Shell.TaskbarItemProgressState.None ? Backup.TaskbarProgress : Install.TaskbarProgress;

    private void TaskbarChanged(string? property)
    {
        if (property is nameof(BackupViewModel.TaskbarState) or nameof(BackupViewModel.TaskbarProgress))
        {
            OnPropertyChanged(nameof(TaskbarState));
            OnPropertyChanged(nameof(TaskbarProgress));
        }
    }

    /// <summary>Installed Games while the target picker names a drive.</summary>
    public DriveGamesViewModel DriveGames { get; }

    /// <summary>Where Installed Games reads from and Install installs to: the PS2 or a drive.</summary>
    public TargetPicker Target { get; }

    /// <summary>Settings' Drives section: how the PS2 reads each drive the user has picked.</summary>
    public DriveSetupsViewModel DriveSettings { get; }

    // The owner's answer of 2026-11-20: changing a plugged-in drive's loader renames its games, so the new loader lists
    // them by its names (OPL: disc ID and title; NHDDL: Redump's name). Not while games are being installed.
    private async Task RenameForLoaderAsync(DriveSetupSaved saved, IDiscTitleCatalog titles, Func<RedumpDat?> redump)
    {
        if (saved.Before is not { } before
            || (before.Loader == Loadout.Drives.DriveLoader.Nhddl) == (saved.After.Loader == Loadout.Drives.DriveLoader.Nhddl)
            || Target.Drives.FirstOrDefault(drive => drive.Key == saved.After.Key) is not { IsReadableByPs2: true } drive)
        {
            return;
        }

        var where = drive.Name + " (" + drive.Letter + ")";
        var nhddl = saved.After.Loader == Loadout.Drives.DriveLoader.Nhddl;
        // Not while games are written, changed or removed there (NHDDL's own copy, offered by the same change, may run).
        if (Install.IsWorking || DriveGames.IsWorking || (Artwork.IsBusy && Target.Drive?.Root == drive.Root)
            || Target.Prepare?.IsBusy == true || Target.Eject?.IsEjecting == true)
        {
            _log.Add("The games on " + where + " kept their names, as Loadout was installing or writing to the drive: choose its loader again afterwards to rename them for " + (nhddl ? "NHDDL." : "OPL."));
            return;
        }

        _renaming = true;
        BusyChanged();
        try
        {
            var games = await Task.Run(() => Loadout.Drives.DriveGameScanner.Scan(drive.Root));

            // OPL's names carry the title OPL's list gives the disc, as installs do.
            var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!nhddl)
            {
                foreach (var game in games.Where(game => !game.NamedWithId && !game.IsUsbExtreme))
                {
                    if (DiscId.TryParse(game.DiscId, out var id) && await titles.LookupAsync(id, CancellationToken.None) is { Found: true, Title: { Length: > 0 } title })
                    {
                        known[game.DiscId] = title;
                    }
                }
            }

            var list = redump();
            var plan = Loadout.Drives.DriveGameRenamer.Plan(
                drive.Root,
                saved.After.Loader,
                games,
                game => Loadout.Drives.DriveGameNames.RedumpNameBySize(list, game.Bytes, cd: game.Folder == "CD"),
                game => known.GetValueOrDefault(game.DiscId));
            if (plan.Count == 0)
            {
                return;
            }

            var result = await Task.Run(() => Loadout.Drives.DriveGameRenamer.Apply(drive.Root, plan));
            _log.Add(string.Create(CultureInfo.CurrentCulture, $"Renamed {result.Renamed} of {plan.Count} games on {where} for {(nhddl ? "NHDDL, which lists them by their Redump names" : "OPL, which lists them by disc ID and title")}."));
            foreach (var rename in result.Done)
            {
                _log.Add(rename.From + " is now " + rename.To + (rename.SettingsTo is { } settings ? ", and its NHDDL settings " + settings : string.Empty) + ".");
            }

            foreach (var problem in result.Problems)
            {
                _log.Add(problem);
            }

            if (Target.Drive?.Key == drive.Key)
            {
                await DriveGames.ShowAsync(drive);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Add("The games on " + where + " could not be renamed for " + (nhddl ? "NHDDL: " : "OPL: ") + ex.Message);
        }
        finally
        {
            _renaming = false;
            BusyChanged();
        }
    }

    // What writes to a drive keeps it from being ejected: installs to it (also Back up discs'), Artwork's copy to the
    // picked drive, NHDDL's copy, Prepare for PS2, a rename for its loader, a backup into a folder on it; the Memory cards
    // tab's card job on a card of it or its put-right as it was plugged in, and a card job's or the automatic backup's
    // backups into a saves folder on it (C17-11).
    private bool WritesTo(Loadout.Drives.DriveTarget drive) =>
        Install.InstallingTo == drive.Name + " (" + drive.Letter + ")"
        || (Artwork.IsBusy && Target.Drive?.Root == drive.Root)
        || Target.Nhddl?.IsBusy == true
        || Target.Prepare?.IsBusy == true
        || _renaming
        || DriveGames.IsWorking
        || Target.Eject?.IsEjecting == true
        || (Backup.IsWorking && Settings.BackupFolder.StartsWith(drive.Root, StringComparison.OrdinalIgnoreCase))
        || Setup.MemoryCards.WritesTo(drive)
        || ((Setup.MemoryCards.JobRuns || _autoBackups?.IsRunning == true) && Settings.SavesFolder.StartsWith(drive.Root, StringComparison.OrdinalIgnoreCase));

    // What keeps Loadout Bay busy may have changed: PS2 Setup's busy line is judged again (H5), and the Apps page's (J5).
    private void BayBusyMayChange(string? property, params string[] names)
    {
        if (property is null || names.Contains(property))
        {
            Setup.BayBusyChanged();
            Apps.BayBusyChanged();
        }
    }

    private void EjectMayChange(string? property, params string[] names)
    {
        if (property is null || names.Contains(property))
        {
            Target.Eject?.Notify();
            if (property != nameof(DriveGamesViewModel.IsWorking))
            {
                DriveGames.Notify();
            }
        }
    }

    // Something started or stopped writing to a drive: Eject and the drive's list ask again whether they may act. The Memory
    // cards tab may tell it while the window is still being made.
    private void BusyChanged()
    {
        Target?.Eject?.Notify();
        DriveGames?.Notify();
    }

    // The Done lines' Eject is for the drive Loadout wrote to, while it stays picked and plugged in.
    private void KeepEjectOffers(Loadout.Drives.DriveTarget? picked)
    {
        Install.KeepEjectFor(picked);
        Artwork.KeepEjectFor(picked);
        Backup.KeepEjectFor(picked);
    }

    // Installed Games shows the picked target's games; Install installs to the target, a drive as its setup says.
    private void ApplyTarget()
    {
        var installed = Pages[0];
        if (Target.Drive is { } drive)
        {
            installed.Content = DriveGames;
            _ = DriveGames.ShowAsync(drive);
        }
        else
        {
            installed.Content = Installed;
        }

        Install.TargetDrive = Target.Drive;
        Install.TargetSetup = Target.Selected.Setup;
        KeepEjectOffers(Target.Drive);

        // Artwork and Back up discs follow the same target: the PS2's games, or the drive's once they are read.
        Artwork.Refresh();
        if (_selected.Content is BackupViewModel backup)
        {
            backup.RefreshList();
        }
    }

    // Install calls these only after the constructor, once Settings and Installed exist.
    private string CurrentHost() => Settings.Host;

    // The PC's drives, or for testing a simulated one with a scratched disc (StartOptions: --simulate-disc <image>).
    private static IDiscDrives Drives(OperationLog log)
    {
        var options = StartOptions.Current;
        if (options.SimulatedDiscs.Count == 0)
        {
            return new WindowsDiscDrives();
        }

        try
        {
            // One simulated drive for each --simulate-disc, S: first; one naming several images holds them in turn.
            var drives = new List<IDiscDrives>();
            for (var i = 0; i < options.SimulatedDiscs.Count; i++)
            {
                var images = options.SimulatedDiscs[i].Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var sectors = new System.IO.FileInfo(images[0]).Length / DiscSectors.Size;
                var dirt = options.SimulatedDirt is { } text ? SimulatedDiscDrives.ParseDirt(text) : SimulatedDiscDrives.DefaultDirt(sectors);
                var name = (char)('S' + i) + ":";
                drives.Add(new SimulatedDiscDrives(images, dirt, name) { SpinUp = TimeSpan.FromSeconds(options.SimulatedSpinUpSeconds) });
                log.Add($"Back up discs uses a simulated drive {name} for testing: {string.Join(" then ", images)}, dirty at sectors {string.Join(", ", dirt.Select(d => $"{d.From}-{d.To}"))}.");
            }

            return drives.Count == 1 ? drives[0] : new CombinedDiscDrives(drives);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or FormatException)
        {
            log.Add($"The simulated drive could not start ({ex.Message}), so Back up discs uses the PC's drives.");
            return new WindowsDiscDrives();
        }
    }

    private async Task AfterInstallAsync(InstalledGameListStore savedList, BayLibrary library)
    {
        var titled = await Installed.TitleIncompleteAsync(library);
        Installed.ShowRead(titled, Settings.Host.Trim());
        KeepList(savedList, titled);
    }

    public InstallViewModel Install { get; }

    public SettingsViewModel Settings { get; }

    public ArtworkViewModel Artwork { get; }

    /// <summary>The apps on the PS2, Loadout Bay's own row first.</summary>
    public AppsViewModel Apps { get; }

    /// <summary>PS2 Setup: OPL's settings and the start-up menu, as the PS2 has them.</summary>
    public SetupViewModel Setup { get; }

    public LogsViewModel Logs { get; }

    public AboutViewModel About { get; }

    public IReadOnlyList<NavPage> Pages { get; }

    /// <summary>
    /// The page shown. Leaving PS2 Setup while a tab has changes not saved asks first ("Leave PS2 Setup?", Stay its
    /// confirm button); on Stay the page stays, and the rail is told so it shows PS2 Setup again.
    /// </summary>
    public NavPage SelectedPage
    {
        get => _selected;
        set
        {
            if (value is null || ReferenceEquals(value, _selected))
            {
                return;
            }

            if (_selected.Content is SetupViewModel setup && setup.LeaveQuestion() is { } leave && _confirm(leave))
            {
                // The rail took the click already: it goes back now, and again once its own selection change is done.
                OnPropertyChanged();
                _later(() => OnPropertyChanged(nameof(SelectedPage)));
                return;
            }

            _selected = value;
            OnPropertyChanged();

            // PS2 Setup's news that came by itself counts as seen only once shown on that page.
            Setup.IsPageShown = ReferenceEquals(value.Content, Setup);

            // The target picker's drives (and their free space) may have changed since these pages were last open.
            if (ReferenceEquals(value, Pages[0]) || ReferenceEquals(value, Pages[1]) || ReferenceEquals(value, Pages[3]))
            {
                Target.Refresh();
            }

            // The installed list may have changed since the page was last open.
            if (value.Content is ArtworkViewModel artwork)
            {
                artwork.Refresh();
            }
            else if (value.Content is BackupViewModel backup)
            {
                backup.RefreshList();
            }
            else if (value.Content is AppsViewModel apps)
            {
                apps.Opened(Installed.IsConnected);
            }
            else if (value.Content is SetupViewModel opened)
            {
                opened.Opened(Installed.IsConnected);
            }
            else if (value.Content is SettingsViewModel settings)
            {
                // The PS2 Loadout connected to last, for "Automatic backups".
                settings.ReadAutoBackup();
            }
        }
    }

    /// <summary>
    /// The question the window asks before it closes, and before an update restarts Loadout, while PS2 Setup has changes
    /// not saved, which closing drops ("Close Loadout?"); null without any, and while they are being saved.
    /// </summary>
    public Question? CloseQuestion() => Setup.CloseQuestion();

    /// <summary>
    /// A status panel's link: "Open PS2 Setup" opens PS2 Setup, which reads the PS2 again (without asking first, its
    /// edits kept over the new read); "Open Settings" opens Settings, where the PS2's address is.
    /// </summary>
    public void FollowLink(string link)
    {
        if (link == Loadout.Setup.SetupTexts.CutShortLink)
        {
            ShowSetupCommand.Execute(null);
            Setup.ReadForCutShort();
        }
        else if (link == Loadout.Setup.SetupTexts.SettingsLink)
        {
            SelectedPage = Pages.First(page => page.Content == Settings);
        }
    }

    /// <summary>
    /// True while the put-right's answers at a Connect are asked and made (F7), or it writes OPL's card's backup back (J2), or
    /// a drive's cards are put right as it is plugged in: an update's restart waits.
    /// </summary>
    public bool PutRightRuns => _putRights.Answering || _putRights.PuttingBack is not null || Setup.MemoryCards.PuttingRightOn is not null;

    /// <summary>
    /// What closing Loadout would stop: a backup, an install on the PS2, a save or a restore of PS2 Setup, the put-right's
    /// answers at a Connect or its put-back of OPL's card, a drive's cards put right as it is plugged in, said for the question
    /// the window asks before it closes; null when nothing runs.
    /// </summary>
    public string? CloseWarning()
    {
        var install = Install.InstallingTo is { } drive
            ? "An install on " + drive + " is running. Closing cancels it, and what was written of the game is deleted."
            : Install.IsInstalling || Backup.IsInstallingOnPs2
                ? "An install on the PS2 is running. Closing cancels it, and Loadout Bay removes what it has received of the game; a game it is already checking stays if the check passes."
                : null;
        // A save or a restore of PS2 Setup: its changes aren't asked about over this, as they are being saved.
        var setup = Setup.IsSaving ? Loadout.Setup.SetupTexts.ClosingWhileSaving : null;

        // The put-right's answers at a Connect, which may change a memory card (F7).
        var putRight = _putRights.Answering ? Loadout.Cards.CardTexts.ClosingWhilePuttingRight : null;

        // J2: a Connect's put-right writing OPL's card's backup back, a whole write and read again.
        var putBack = _putRights.PuttingBack is { } card ? Loadout.Cards.CardTexts.ClosingWhilePuttingBack(card) : null;

        // A drive's cards put right as it is plugged in, which may write a card's backup back (final review B's note on part A).
        var drivePutRight = Setup.MemoryCards.PuttingRightOn is { } plugged ? Loadout.Cards.CardTexts.ClosingWhilePuttingRightOn(plugged) : null;
        var parts = new[] { Backup.RunningBackup, install, setup, putRight, putBack, drivePutRight }.Where(part => part is not null).ToList();
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    /// <summary>Disposes the page view models. The window calls this when it closes.</summary>
    public void Dispose()
    {
        // The automatic backup stops without asking.
        _autoBackups.Dispose();
        Install.Dispose();
        DriveGames.Dispose();
        Backup.Dispose();
        Artwork.Dispose();
        Apps.Dispose();
        Setup.Dispose();
        About.Dispose();
    }

    /// <summary>One line in Logs for an exception nothing else handled.</summary>
    public void ReportUnexpected(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        _log.Add("Unexpected error: " + exception.Message + " Details are in " + ErrorLog.FileName + ".");
    }

    /// <summary>Saves the list Loadout Bay returned for the next start, and lets Install check new discs against it.</summary>
    private void KeepList(InstalledGameListStore savedList, BayLibrary library)
    {
        Install.ReplaceInstalled(library.Games, library.Space);
        if (_selected.Content is ArtworkViewModel artwork)
        {
            artwork.Refresh();
        }

        try
        {
            savedList.Replace(library.Games, DateTimeOffset.Now);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException)
        {
            _log.Add("The game list from the PS2 could not be saved for the next start.");
        }
    }

    private void LoadSavedList(InstalledGameListStore savedList)
    {
        try
        {
            var saved = savedList.Load();
            if (saved is not null && saved.Games.Count > 0)
            {
                Installed.ShowSavedList(saved);
                Install.ReplaceInstalled(saved.Games, null);
            }
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException)
        {
            _log.Add("The saved game list could not be read.");
        }
    }
}
