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
    private NavPage _selected;
    private bool _renaming;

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
        SetupCopyStore setupCopies)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(savedList);
        ArgumentNullException.ThrowIfNull(artworkCache);
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _confirm = confirm ?? throw new ArgumentNullException(nameof(confirm));
        _later = later ?? throw new ArgumentNullException(nameof(later));
        _setupCopies = setupCopies ?? throw new ArgumentNullException(nameof(setupCopies));
        var stored = settingsStore.Load();
        Settings = new SettingsViewModel(settingsStore, stored, log);
        var namer = new GameNamer(askText);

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
            redump.LoadCached);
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
            () => Settings.CheckForUpdates);
        Artwork = new ArtworkViewModel(artworkCache, artworkDownloader, () => Settings.Host, () => Installed.Games, log, () => Target?.Drive, () => (IReadOnlyList<Loadout.Drives.DriveGame>?)DriveGames?.Games ?? []);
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
            CutShortFound);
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
            ShowAppsPage);
        // When Installed Games' Connect ends connected, the saves of PS2 Setup cut short are looked for first; then, as after
        // any end of Installed Games' work with Loadout Bay, Apps or PS2 Setup, opened right after Connect, reads.
        Installed.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(InstalledGamesViewModel.CanConnect) or nameof(InstalledGamesViewModel.IsConnectRunning))
                || !Installed.CanConnect || Installed.IsConnectRunning || _checkingCutShort)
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

        // Eject: the picker's link and the Done lines' links, off while Loadout writes to the drive.
        Target.Eject = new DriveEjectViewModel(Target, ejector, WritesTo, EjectBlockers.Since, log);
        Target.Eject.Ejected += (_, _) => KeepEjectOffers(null);
        Install.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(InstallViewModel.IsInstalling), nameof(InstallViewModel.IsWorking));
        Artwork.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(ArtworkViewModel.IsBusy));
        Backup.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(BackupViewModel.IsWorking));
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
        ApplyTarget();

        // One taskbar button for backups and installs: a backup's state when it shows one, else the installs'.
        Backup.PropertyChanged += (_, e) => TaskbarChanged(e.PropertyName);
        Install.PropertyChanged += (_, e) => TaskbarChanged(e.PropertyName);

        ShowInstalledCommand = new RelayCommand(() => SelectedPage = Pages[0]);
        ShowInstallCommand = new RelayCommand(() => SelectedPage = Pages[1]);
        ShowBackupCommand = new RelayCommand(() => SelectedPage = Pages[2]);
        ShowSetupCommand = new RelayCommand(() => SelectedPage = Pages[5]);
        LoadSavedList(savedList);
    }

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
    // made only when a note of that address waits. PS2 Setup hears of them all (or that there are none), and the first
    // takes Installed Games' status, with the link to PS2 Setup. Then the page shown reads, as after any Connect: one
    // connection after the other. A failure is only logged.
    private async Task AfterConnectAsync()
    {
        var host = Settings.Host.Trim();
        if (host.Length > 0)
        {
            _checkingCutShort = true;
            try
            {
                var whole = new List<string>();
                var finds = await Loadout.Setup.CutShort.CheckAsync(host, _setupCopies, CancellationToken.None, whole: whole);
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
            catch (Exception ex) when (ex is LoadoutBayException or Microsoft.Data.Sqlite.SqliteException)
            {
                _log.Add("Loadout couldn't check whether a save of PS2 Setup was cut short: " + ex.Message);
            }
            finally
            {
                _checkingCutShort = false;
            }
        }

        OpenShownPage();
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
    // picked drive, NHDDL's copy, Prepare for PS2, a rename for its loader, a backup into a folder on it.
    private bool WritesTo(Loadout.Drives.DriveTarget drive) =>
        Install.InstallingTo == drive.Name + " (" + drive.Letter + ")"
        || (Artwork.IsBusy && Target.Drive?.Root == drive.Root)
        || Target.Nhddl?.IsBusy == true
        || Target.Prepare?.IsBusy == true
        || _renaming
        || DriveGames.IsWorking
        || Target.Eject?.IsEjecting == true
        || (Backup.IsWorking && Settings.BackupFolder.StartsWith(drive.Root, StringComparison.OrdinalIgnoreCase));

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

    // Something started or stopped writing to a drive: Eject and the drive's list ask again whether they may act.
    private void BusyChanged()
    {
        Target.Eject?.Notify();
        DriveGames.Notify();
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
    /// What closing Loadout would stop: a backup, an install on the PS2, a save or a restore of PS2 Setup, said for the
    /// question the window asks before it closes; null when nothing runs.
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
        var parts = new[] { Backup.RunningBackup, install, setup }.Where(part => part is not null).ToList();
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    /// <summary>Disposes the page view models. The window calls this when it closes.</summary>
    public void Dispose()
    {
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
