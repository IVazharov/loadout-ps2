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

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly OperationLog _log;
    private readonly Func<Question, bool> _confirm;
    private readonly Func<Question, QuestionAnswer?> _answer;
    private readonly Loadout.Cards.CardJobs _cardJobs;
    private readonly Loadout.Files.FilesRecords _filesRecords;
    private readonly Action<Action> _later;
    private readonly SetupCopyStore _setupCopies;
    private readonly Loadout.Cards.AutoBackupSession _autoBackups;

    // The put-right at a Connect of the PS2's card changes cut short (C17-2), for the three pages that connect.
    private readonly CardPutRights _putRights;

    // The look after it for the Files tab's changes cut short, in Loadout Bay's background turn.
    private readonly Loadout.Files.FilesPutRights _filesPutRights;
    private readonly Loadout.Files.OplMoveLook _oplLook;
    private NavPage _selected;
    private bool _renaming;
    private Loadout.Drives.DriveTarget? _renamingOn;
    private string? _cardActivity;

    // The busy line of the Files tab's job, for the rail and the taskbar; null while none runs. And whether a game installs on the PS2, as heard last.
    private Loadout.Cards.CardNews? _filesActivity;
    private bool _installedOnPs2;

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
        FilesStore filesStore,
        Loadout.Cards.SaveBackups saveBackups,
        SaveBackupStore saveBackupStore,
        Loadout.Cards.CardJobs cardJobs,
        Func<DiscId, string?> savedTitle,
        Action<IEnumerable<(string DiscId, string Title)>> keepTitles,
        UiStateStore uiState,
        Loadout.Cards.IconCache cardIcons,
        DiskLook disks,
        IDiscDrives discs)
    {
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(savedList);
        ArgumentNullException.ThrowIfNull(artworkCache);
        _log = log ?? throw new ArgumentNullException(nameof(log));
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(choose);
        ArgumentNullException.ThrowIfNull(askText);
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(chooseVersion);
        (confirm, choose, askText, answer, chooseVersion) = (Asking(confirm), Asking(choose), Asking(askText), Asking(answer), Asking(chooseVersion));
        (_confirm, _answer) = (confirm, answer);
        _later = later ?? throw new ArgumentNullException(nameof(later));
        _setupCopies = setupCopies ?? throw new ArgumentNullException(nameof(setupCopies));
        var stored = settingsStore.Load();
        // Settings' "Saves" stops the automatic backup before the backups move, so none is written to the old folder.
        // The files backups folder, for all that keep copies there: the store's, as another Loadout may have changed it.
        string FilesFolderNow() => settingsStore.Load().FilesFolderOrDefault();
        string SettingsCopies() => Loadout.Setup.SetupCopies.RootIn(FilesFolderNow());
        Settings = new SettingsViewModel(settingsStore, stored, log, saveBackupStore, saveBackups, confirm, () => _autoBackups?.Cancel());
        Ps2s = new Ps2sViewModel(saveBackupStore, Settings, log, confirm, choose, askText, TimeProvider.System);
        _putRights = new CardPutRights(cardJobs, saveBackups, BayTurn, log, question => confirm(question with { Over = Ps2s.Name }));
        var pcCopies = new Loadout.Files.PcCopies(FilesFolderNow, filesStore, TimeProvider.System);
        var filesRecords = new Loadout.Files.FilesRecords(filesStore);
        (_cardJobs, _filesRecords) = (cardJobs, filesRecords);
        _filesPutRights = new Loadout.Files.FilesPutRights(BayTurn, (host, ct) => LoadoutBayClient.ConnectAsync(host, BayWire.Port, ct), filesRecords, pcCopies, log);
        _oplLook = new Loadout.Files.OplMoveLook(
            BayTurn, (host, ct) => LoadoutBayClient.ConnectAsync(host, BayWire.Port, ct), (bay, host, ct) => Setup!.ReadForLookAsync(bay, host, ct), uiState, log);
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
            BayTurn) { Bigger = BiggerForGames };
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
            BayTurn)
        {
            KeepTitles = keepTitles,
            OpenMemoryCards = OpenMemoryCards,
            ShowSavesOf = ShowSavesOf,
            Bigger = BiggerForGames,
            ChangeOplSize = ChangeOplSize,
            Ps2s = Ps2s,
            GoesOn = GoesOn,
            MoveTo = (host, key) => MoveToAsync(host, key, fromConnect: true),
            LeavesPs2 = () => LeavesPs2,
            Going = () => Going,
            WhyAddressStays = WhileItWorks,
        };
        Artwork = new ArtworkViewModel(artworkCache, artworkDownloader, () => Settings.Host, () => Installed.Games, log, BayTurn, () => Target?.Drive, () => (IReadOnlyList<Loadout.Drives.DriveGame>?)DriveGames?.Games ?? [], () => Installed.Listed) 
        {
            Confirm = confirm,
            Bigger = BiggerForGames,
            BiggerOn = (to, wanted) => Bigger(to.Ps2, to.BayVersion, to.Info, wanted),
            SavedList = () => Installed.SavedList,
            Ps2Name = () => Ps2s.Name,
            LeavesPs2 = () => LeavesPs2,
            Going = () => Going,
            IsThere = drive => Target?.Drives.Any(each => each.Key == drive.Key && string.Equals(each.Root, drive.Root, StringComparison.OrdinalIgnoreCase)) == true,
        };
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
            BayTurn)
        {
            PcCopies = pcCopies,
            CopiesRoot = SettingsCopies,
            FilesFolder = FilesFolderNow,
            // As the Files tab deletes, with its copies and records; Setup is there by the time an app can be removed.
            Deletes = connect => Setup!.Files.RunnerForApps(connect),
            GoesOn = GoesOn,
            LeavesPs2 = () => LeavesPs2,
            Going = () => Going,
            WhyAddressStays = WhileItWorks,
            ConnectForThis = ConnectForAsync,
            FoundForThis = FoundForAsync,
            Ps2Name = () => Ps2s.Name,
            Bigger = wanted => Bigger(Apps!.ListedOn, Apps.Bay?.Version, Apps.ReadInfo, wanted),

            // Once the page has ended what asked: PS2 Setup waits for it.
            ChangeOplSize = way => _later(() => ChangeOplSize(way)),
        };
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
            busy => Apps.PutBayOnDiskForAsync(
                busy, Setup?.Snapshot is { } shown ? ListedPs2.Of(shown.Host, shown.Info) : null),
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
                UserFolders.Documents,
                log,
                () => Loadout.Cards.CardTexts.FolderShown(Settings.SavesFolder, UserFolders.Documents),
                () => FollowLink(Loadout.Setup.SetupTexts.SettingsLink),
                artworkDownloader.CoverAsync,
                ShowCardActivity,
                BusyChanged,
                () => Settings.SavesFolder,
                _putRights,
                card => Installed.OplCardChanged(card),
                read => Installed.CardsRead(read),
                (there, ps2) => Installed.CardFilesRead(there, ps2)),
            FilesTab(pcCopies, filesRecords, settingsStore, uiState, SettingsCopies, savedTitle, log, bundledBay))
        {
            PcCopies = pcCopies,
            CopiesRoot = SettingsCopies,
            Bigger = wanted => Setup!.Snapshot is { } read ? Bigger(ListedPs2.Of(read.Host, read.Info), read.BayVersion, read.Info, wanted) : null,
            ChangeOplSize = ChangeOplSize,
            GoesOn = GoesOn,
            LeavesPs2 = () => LeavesPs2 && !_savesFirst,
            Going = () => Going,
            WhyAddressStays = WhileItWorks,
            AddressIsNew = () => Ps2s.PickedKey is null,
            ConnectForThis = ConnectForAsync,
            FoundForThis = FoundForAsync,
            Ps2Name = () => Ps2s.Name,
            SeveralPs2s = () => Ps2s.OnThisPc,
        };
        _putRights.OplCardChanged = card => Installed.OplCardChanged(card);

        Installed.PutBayOnDisk = busy => Apps.PutBayOnDiskForAsync(busy, Installed.Listed);
        Installed.PutBayWaits = () => Loadout.Setup.SetupBusy.PutBayWaits(InstallsOnPs2(), Apps.IsBusy && !Installed.IsPuttingBay, Setup.MemoryCards.JobUsesBay || Setup.Files.JobRuns);
        Installed.ReadsAfterOpl = () => Setup.ReadsAfterOpl;
        Apps.BayPutOnDisk += (_, _) => Installed.ShowPutBay(null);

        // When Installed Games' Connect ends connected, the saves of PS2 Setup cut short are looked for first; then, as after
        // any end of Installed Games' work with Loadout Bay, Apps or PS2 Setup, opened right after Connect, reads.
        Installed.PropertyChanged += (_, e) =>
        {
            // The Connect to the PS2 picked is over: the pages say what it came to.
            if (e.PropertyName == nameof(InstalledGamesViewModel.IsConnectRunning) && !Installed.IsConnectRunning)
            {
                _arrivesAt = null;
                GoingMayChange();
            }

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
            if (e.PropertyName == nameof(AppsViewModel.IsBusy) && !Apps.IsBusy && Apps.Bay is { } bay)
            {
                Setup.BayAnswered(bay.Host, bay.Version);
            }

            if (e.PropertyName == nameof(AppsViewModel.IsBusy) && !Apps.IsBusy && _selected?.Content is SetupViewModel)
            {
                OpenShownPage();
            }
        };
        // The automatic backups of the PS2's saves, asked once per PS2 and run at the three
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
            question => confirm(CardQuestions.ToQuestion(question) with { Over = Ps2s.Name }),
            () => MayAsk(),

            // Nor while the saves folder's drive is erased or ejected: what it copied would go too, and count as backed up.
            () => InstallsOnPs2() || FolderHeld(Settings.SavesFolder) is not null,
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
        Apps.CardJobRuns = () => Setup.MemoryCards.JobUsesBay || Setup.Files.JobRuns;
        Apps.PutRights = _putRights;
        Installed.FilesPutRights = _filesPutRights;
        Apps.FilesPutRights = _filesPutRights;
        Setup.FilesPutRights = _filesPutRights;
        Installed.OplLook = _oplLook;
        Apps.OplLook = _oplLook;
        Setup.OplLook = _oplLook;
        _oplLook.Settled += (_, ps2) =>
        {
            // The unfinished copy is gone, or OPL's change is over: what PS2 Setup, Installed Games and Install show of the disk is from before.
            Setup.OplChanged(ps2);
            DiskChanged(ps2);
        };
        Apps.Ps2Changed += (_, _) => Setup.CardsTouched();
        Setup.AppsChanged += (_, _) =>
        {
            // The Files tab changed what the Apps page lists: it reads again as it is shown next.
            Apps.IsOutdated();
            if (ReferenceEquals(_selected?.Content, Apps))
            {
                OpenShownPage();
            }
        };
        Setup.DiskChanged += (_, ps2) => DiskChanged(ps2);
        Artwork.SentToPs2 += (_, _) => Setup.CardsTouched();
        Loadout.Setup.SetupSnapshot? told = null;
        Artwork.CoverArtIsOff = ps2 =>
        {
            // By OPL's settings as PS2 Setup read them of that PS2, if it did: nothing is read for it.
            if (Setup.Snapshot is not { } read || ReferenceEquals(read, told) || ps2 is null || ps2.Other(ListedPs2.Of(read.Host, read.Info)) is not null
                || !Loadout.Setup.OplArtwork.IsOff(read))
            {
                return false;
            }

            told = read;
            return true;
        };
        Artwork.PictureChanged += (_, disc) =>
        {
            // The other lists with this game's cover.
            Installed.CoverChanged(disc);
            DriveGames?.CoverChanged(disc);
            Setup.MemoryCards.CoverChanged(disc, artworkCache.CoverOrIconPath(disc.Canonical) is not null);
        };
        Apps.PutRightDone = news =>
        {
            if (news is not null)
            {
                Setup.ShowCardNews(PageStatus.Of(news));
            }

            Setup.MemoryCards.PutRightDone();
        };
        Logs = new LogsViewModel(log, () => Installed.BayVersion ?? Apps.Bay?.Version ?? Setup.Snapshot?.BayVersion);
        About = new AboutViewModel(releases, log);
        Backup = new BackupViewModel(
            discs,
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
            new NavPage { Title = "Back up discs", Content = Backup, Number = 3, Has = "Copies PS2 discs to this PC. Saves, memory cards and the PS2's files are on PS2 Setup." },
            new NavPage { Title = "Artwork", Content = Artwork, Number = 4 },
            new NavPage { Title = "Apps", Content = Apps, Number = 5 },
            new NavPage { Title = "PS2 Setup", Content = Setup, Number = 6, Has = Loadout.Setup.SetupTexts.WhatFor },
            new NavPage { Title = "Settings", Content = Settings, Number = 7 },
            new NavPage { Title = "Logs", Content = Logs, Number = 8 },
            new NavPage { Title = "About", Content = About, Number = 9 },
        ];
        _selected = Pages[0];

        // The target picker on Installed Games and Install: the PS2, or a drive (never an internal disk). A drive's
        // first pick asks how the PS2 reads it; Settings' Drives section lists the answers.
        // The drive's list can remove its games, give them cards and change a title or OPL's modes, as for the PS2.
        DriveGames = new DriveGamesViewModel(log, confirm, choose, () => Target?.Selected.Setup, drive => WritesTo(drive)) { KeepTitles = keepTitles, DrivesNow = () => Target!.ReadNowAsync() };
        var setups = new DriveSetups(driveSetupStore, log);
        DriveSettings = new DriveSetupsViewModel(setups);
        Target = new TargetPicker(drives, () => Settings.Host.Trim(), savedTarget, saveTarget, log, setups, askDriveSetup, later);
        Target.Changed += (_, _) =>
        {
            ApplyTarget();
            RailNewsChanged();
        };

        // A drive set up for NHDDL: the offer to get NHDDL and Neutrino onto it, or newer ones.
        Target.Nhddl = new NhddlOfferViewModel(Target, setups, nhddl, loaderFiles, confirm, () => Settings.CheckForUpdates, log, later);

        // Prepare for PS2: the picker's link and Settings' Drives rows erase a drive and partition and format it.
        Target.Prepare = new DrivePrepareViewModel(Target, setups, answer, prepare, log, allowVirtualDrives, WritesTo, disks);
        DriveSettings.PrepareDrive = drive => _ = Target.Prepare.PrepareAsync(drive);
        Install.Choose = choose;
        Install.DriveHeld = drive => TakenAway(drive) ?? (_renaming && _renamingOn?.Root == drive.Root ? "its games are being renamed for their new loader" : null);

        // Whatever else writes to a drive asks too, NHDDL's copy but for the rename, as the same change of loader offers it.
        Target.Nhddl.DriveHeld = TakenAway;
        Artwork.DriveHeld = Install.DriveHeld;
        Backup.FolderHeld = FolderHeld;
        Backup.IsSent = files => Setup.Files.Sends(files);
        Settings.FolderHeld = FolderHeld;
        Setup.MemoryCards.FolderHeld = FolderHeld;
        Setup.Files.FolderHeld = FolderHeld;
        Apps.FolderHeld = FolderHeld;
        Install.SavesFolderHeld = () => FolderHeld(Settings.SavesFolder);
        Install.Ps2Shown = InstallsGoTo;
        Install.SeveralPs2s = () => Ps2s.Several;
        Install.Ps2Name = () => Ps2s.Name;
        Install.LeavesPs2 = () => LeavesPs2;
        Backup.LeavesPs2 = () => LeavesPs2;
        Settings.Ps2Name = () => Ps2s.Name;
        Settings.SeveralPs2s = () => Ps2s.Several;
        Settings.NamesOf = NamesOfAsync;
        Settings.WhyAddressStays = WhileItWorks;
        System.Windows.Interop.ComponentDispatcher.LeaveThreadModal += OnWindowClosed;
        Ps2Texts.NameFor = key => Ps2s.NameOf(key);
        Ps2s.PickOne = key => PickPs2Async(key);
        Ps2s.LeaveForgotten = LeaveForgottenAsync;
        Ps2s.HasOpenChange = HasOpenChange;
        Target.Ps2Choices = Ps2Choices;
        Target.PickPs2 = key => PickPs2Async(key, asTarget: true);

        // A drive picked while Loadout goes to another PS2 is the target, not that PS2.
        Target.Picks = () => _asTarget = false;
        Target.Ps2sChanged();
        Ps2s.WhyNot = WhyNoOtherPs2;

        // And whoever makes a backup of a save, a card or a settings file, for any page and at a Connect, right as it is made.
        saveBackups.FolderHeld = FolderHeld;
        setupCopies.FolderHeld = FolderHeld;
        Install.DrivesNow = Target.ReadNowAsync;
        Install.SetupOf = drive => setups.Get(drive.Key);
        Install.OthersWriteTo = OthersWriteTo;

        // Asked for by an install's own question, with its place still held: the installs that wait for the drive don't write to it before
        // Prepare has ended, and must not keep it from beginning.
        Install.PrepareDrive = drive => Target.Prepare.PrepareAsync(drive, OthersWriteTo);

        // Eject: the picker's link and the Done lines' links, and a drive's card's on PS2 Setup's Memory cards tab, off while
        // Loadout writes to the drive. A drive ejected from that tab, which wasn't the one picked, keeps the picked one's offers.
        Target.Eject = new DriveEjectViewModel(Target, ejector, WritesTo, EjectBlockers.Since, log, disks.NumberOf);
        Install.OnDevice = Target.Eject.OnSameDevice;
        Target.Eject.Ejected += (_, ejected) => KeepEjectOffers(Target.Drive is { } picked && picked.Key != ejected.Key ? picked : null);
        Setup.MemoryCards.UseEject(Target.Eject);

        // "Put Loadout Bay on a USB stick…", on Installed Games' card until a PS2 was connected, and in Settings.
        Stick = new BayStickOffer(bundledBay, Target, Target.Eject, WritesTo, BusyChanged, Installed, uiState, log);
        Install.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(InstallViewModel.IsInstalling), nameof(InstallViewModel.IsWorking));
        Artwork.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(ArtworkViewModel.IsBusy));
        Backup.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(BackupViewModel.IsWorking), nameof(BackupViewModel.Writes));
        Settings.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(SettingsViewModel.IsMovingSaves));
        var host = Settings.Host;
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.Host) && host != Settings.Host)
            {
                (var was, host) = (host, Settings.Host);
                AddressLeft(was);
            }
        };

        // Settings' "Files from the PS2" stays while a page that copies into it works, so no job's copies end up in two folders.
        Settings.FilesFolderIsUsed = () => Setup.IsBusy || Apps.IsBusy;
        Settings.FilesFolderChanged += (_, before) => Setup.Files.FilesFolderChanged(before);
        Setup.PropertyChanged += (_, e) => FilesFolderMayBeUsed(e.PropertyName, nameof(SetupViewModel.IsBusy));
        Apps.PropertyChanged += (_, e) => FilesFolderMayBeUsed(e.PropertyName, nameof(AppsViewModel.IsBusy));
        Installed.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(InstalledGamesViewModel.CanConnect));
        Setup.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(SetupViewModel.IsBusy));
        Apps.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(AppsViewModel.IsBusy));

        // PS2 Setup's line that Loadout Bay is busy (P8, P9) goes once what keeps it busy ends: a game's install, from Install
        // or Back up discs, Installed Games' read, or the Apps page's work; so does the Apps page's, which also
        // waits for PS2 Setup's card job (J5).
        Install.PropertyChanged += (_, e) => BayBusyMayChange(e.PropertyName, nameof(InstallViewModel.IsInstalling), nameof(InstallViewModel.InstallingTo));
        Backup.PropertyChanged += (_, e) => BayBusyMayChange(e.PropertyName, nameof(BackupViewModel.IsInstallingOnPs2));
        Install.PropertyChanged += (_, _) => InstallMayHaveEnded();
        Backup.PropertyChanged += (_, _) => InstallMayHaveEnded();
        Installed.PropertyChanged += (_, e) => BayBusyMayChange(e.PropertyName, nameof(InstalledGamesViewModel.CanConnect), nameof(InstalledGamesViewModel.IsConnectRunning));
        Apps.PropertyChanged += (_, e) => BayBusyMayChange(e.PropertyName, nameof(AppsViewModel.IsBusy));
        Setup.PropertyChanged += (_, e) =>
        {
            // Its tabs' jobs say that they run before the page can tell which one does; CancelTip follows once it can.
            if (e.PropertyName is null or nameof(SetupViewModel.IsBusy) or nameof(SetupViewModel.CancelTip))
            {
                Apps.BayBusyChanged();
                Installed.BayBusyChanged();
            }
        };
        Target.Nhddl.PropertyChanged += (_, e) => EjectMayChange(e.PropertyName, nameof(NhddlOfferViewModel.IsBusy));
        Target.Prepare.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or nameof(DrivePrepareViewModel.IsBusy))
            {
                Target.Eject?.Notify();
                Install.DriveMayBeFree();
                Backup.DriveMayBeFree();
                DriveGames.Notify();
                Install.TargetHeldChanged();
                Target.Nhddl.DriveHeldChanged();
            }
        };
        Target.Eject.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DriveEjectViewModel.IsEjecting))
            {
                // An eject holds every drive: an install that ended meanwhile, to another one, may say now that it can go.
                Install.DriveMayBeFree();
                Backup.DriveMayBeFree();
                DriveGames.Notify();
                Target.Prepare?.WritingChanged();
                Install.TargetHeldChanged();
                Target.Nhddl.DriveHeldChanged();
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
        Install.Ps2CardsChanged += (_, _) => Setup.MemoryCards.Ps2CardsChanged();
        Installed.Ps2CardsChanged += (_, _) => Setup.MemoryCards.Ps2CardsChanged();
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
        FromADiscCommand = new RelayCommand(() =>
        {
            SelectedPage = Pages[2];
            Backup.ToInstall();
            FromADisc?.Invoke(this, EventArgs.Empty);
        });
        ShowSetupCommand = new RelayCommand(() => SelectedPage = Pages[5]);
        // The page first, then its tab, so the tab's opening reads this PC's cards once.
        ShowCardsCommand = new RelayCommand(() =>
        {
            var tab = _filesActivity is null ? 2 : 3;
            SelectedPage = Pages[5];
            Setup.Tab = tab;
        });
        _named = (Ps2s.PickedKey, Ps2s.Name);
        if (Ps2s.Name is not null)
        {
            NameShows(null);
        }

        Ps2s.PropertyChanged += (_, _) =>
        {
            ShowName();
            Installed.ListedAtMayChange();
            RailNewsChanged();
            Target.Ps2sChanged();
            Settings.Ps2sChanged();
            Setup.Ps2sChanged();
        };
        LoadSavedList(savedList);
        NoteEverConnected(saveBackupStore);
    }

    // The Files tab: what it reads and shows, its jobs, the folder it copied to last, and the page of the games it only counts.
    private FilesTabServices FilesTab(
        Loadout.Files.PcCopies copies, Loadout.Files.FilesRecords records, AppSettingsStore settings, UiStateStore uiState,
        Func<string> settingsCopies, Func<DiscId, string?> savedTitle, OperationLog log, Func<byte[]?> bundledBay)
    {
        static Task<LoadoutBayClient> Connect(string host, CancellationToken cancellationToken) => LoadoutBayClient.ConnectAsync(host, BayWire.Port, cancellationToken);
        var files = new Loadout.Files.FilesBrowser(BayTurn, Connect, copies, _filesPutRights, log, ProductInfo.Version, Environment.IsPrivilegedProcess);
        return new FilesTabServices(
            files,
            (page, unexpected) => new Loadout.Files.FilesJobs(
                page, files, BayTurn, Connect, copies, records, _filesPutRights, BackupRecycler.Recycle, BackupRecycler.HasRecycleBin, log, unexpected)
                {
                    TitleOf = savedTitle,
                    OplChanged = _oplLook.Ran,

                    // Its read isn't judged yet: a yes to the question about the PS2's start counts by it first.
                    Opl = new Loadout.Files.OplRunParts(_setupCopies, settingsCopies, (bay, host, ct) => Setup.ReadForLookAsync(bay, host, ct), () => bundledBay() is { } elf ? new ReadOnlyMemory<byte>(elf) : null)
                    {
                        Look = _oplLook, BayVersion = ProductInfo.Version,
                    },
                },
            log,
            uiState,
            () => settings.Load().FilesFolderOrDefault(),
            ShowInstalledPage,
            ShowFilesActivity,
            AddToInstall)
            {
                OplLook = _oplLook,
                BringsBay = () => bundledBay() is not null,
            };
    }

    // Games a person was about to copy on the Files tab: Install opens with them, once the tab's job is over. They are added also where the person
    // stays on PS2 Setup for its unsaved changes.
    private void AddToInstall(IReadOnlyList<string> games) => _later(() =>
    {
        SelectedPage = Pages[1];
        Install.Add(games, () => AddedToInstall?.Invoke(this, games), insteadOfACopy: true);
    });

    /// <summary>The rail's line of a job on the PS2: the tab whose job it is, PS2 Setup's Files, or its Memory cards.</summary>
    public System.Windows.Input.ICommand ShowCardsCommand { get; }

    /// <summary>
    /// False while a question of Loadout's own can't open, as another window is open over the main window (the window sets
    /// it): the automatic backup's question waits until it is true.
    /// </summary>
    public Func<bool> MayAsk { get; set; } = () => true;

    /// <summary>
    /// The rail's line of a job of the Files tab, else of the automatic backup or a card job, while it runs ("Copying 3 of 12 · 42%",
    /// "Backing up 3 of 12"), under Install's, as a link to that tab of PS2 Setup's; null while none runs.
    /// </summary>
    public string? CardActivity
    {
        get => _filesActivity?.RailLine ?? _cardActivity;
        private set
        {
            if (SetField(ref _cardActivity, value, nameof(CardActivity)))
            {
                OnPropertyChanged(nameof(HasCardActivity));
            }
        }
    }

    public bool HasCardActivity => !string.IsNullOrEmpty(CardActivity);

    /// <summary>Where that line leads, for a screen reader.</summary>
    public string CardActivityHelp => _filesActivity is null ? "Opens PS2 Setup's Memory cards tab" : "Opens PS2 Setup's Files tab";

    // A busy line of the Files tab's job, or null once it ended or asks: the rail, the taskbar where it is known how far it is, and whether a drive
    // it writes to may be ejected.
    private void ShowFilesActivity(Loadout.Cards.CardNews? line)
    {
        var (began, percent) = ((_filesActivity is null) != (line is null), _filesActivity?.Percent);
        _filesActivity = line;
        OnPropertyChanged(nameof(CardActivity));
        if (began)
        {
            OnPropertyChanged(nameof(HasCardActivity));
            OnPropertyChanged(nameof(CardActivityHelp));
        }

        if (began || line is null)
        {
            // Also at the end of a job whose question had taken the line away: only then does it use no drive.
            BusyChanged();
        }

        if (percent != line?.Percent)
        {
            TaskbarChanged(nameof(BackupViewModel.TaskbarState));
        }
    }

    // An install on the PS2 ended: its artwork and settings went to OPL's partition, with or without a memory card.
    private void InstallMayHaveEnded()
    {
        var now = InstallsOnPs2();
        var ended = _installedOnPs2 && !now;
        _installedOnPs2 = now;
        WhyMayChange();
        if (ended)
        {
            Setup.CardsTouched();

            // PS2 Setup or Apps on screen, which had to wait for it, reads now, where Loadout is connected.
            _later(OpenShownPage);
        }
    }

    /// <summary>A card job's or the automatic backup's news on the rail: a busy line's rail line, while it runs; none after it.</summary>
    public void ShowCardActivity(Loadout.Cards.CardNews? news) =>
        CardActivity = news is { Kind: Loadout.Cards.CardNewsKind.Busy, RailLine: { Length: > 0 } line } ? line : null;

    // A Connect, of Installed Games, the Apps page or PS2 Setup: the PS2 is noted, then its saves' automatic backup asked or
    // run, in Loadout Bay's background turn once the page lets go of it. info is the console's setup the page read, or
    // null when the backup reads it itself. Each of the three puts right the card changes cut short first (C17-2). Before the
    // backup, in the same turn, the Files tab's changes cut short are looked for, by the key the page read, and then the last change of OPL's
    // partition, which is cleared up before anything else is written beside OPL's setting: BayTurn serves the three in this order.
    private void Connected(string host, BayConsoleInfo? info) => Connected(host, info, asks: true);

    // asks: false after a Connect nobody pressed (InstalledGamesViewModel.ConnectedByItself), whose questions wait for one that is.
    private void Connected(string host, BayConsoleInfo? info, bool asks)
    {
        Installed.EverConnected = true;
        if (LeavesPs2)
        {
            return;
        }

        Setup.Files.ConnectedTo(ListedPs2.Of(host, info ?? Installed.ReadInfo));
        _ = _filesPutRights.LookAsync(host, info is null ? Installed.ConsoleKey : info.ConsoleKey);
        if ((info ?? Installed.ReadInfo) is { } now)
        {
            var ps2 = ListedPs2.Of(host, now);
            ReadOplElsewhere(ps2, now);
            Setup.ConnectionIsBack(ps2);
            Apps.ConnectionIsBack(ps2);
            if (info is not null)
            {
                // Installed Games' own Connect, which gives none, says itself what it came to.
                Installed.ConnectionIsBack(ps2);
            }
        }

        _ = _oplLook.LookAsync(host, info ?? Installed.ReadInfo);
        _ = BackUpSavesAsync(host, info, asks);
    }

    // What this Connect read of OPL's partition, against what each page shows: where a move ended since, or something else than Loadout changed OPL's
    // setting, nothing is cleared up that would tell them (OplMoveLook.Settled). They read the PS2 again as they are shown next.
    private void ReadOplElsewhere(ListedPs2 ps2, BayConsoleInfo now)
    {
        bool IsOld(ListedPs2? shows, BayConsoleInfo? shown, bool move = true) => shows is not null && shown is not null && ps2.Other(shows) is null
            && ((shown.OplPartition, shown.OplSetting) != (now.OplPartition, now.OplSetting)
                || (move && (shown.OplMove?.Id, shown.OplMove?.Now) != (now.OplMove?.Id, now.OplMove?.Now)));

        if (Setup.Snapshot is { } setup && IsOld(ListedPs2.Of(setup.Host, setup.Info), setup.Info))
        {
            Setup.OplChanged(ps2);
        }

        if (IsOld(Installed.Reached, Installed.ReadInfo))
        {
            DiskChanged(ps2);
        }

        // The Apps page lists what is in OPL's partition, and nothing of its changes.
        if (Apps is { Bay: { } bay, ReadInfo: { } apps } && IsOld(ListedPs2.Of(bay.Host, apps), apps, move: false))
        {
            Apps.IsOutdated();
            if (ReferenceEquals(_selected?.Content, Apps))
            {
                OpenShownPage();
            }
        }
    }

    // The automatic backup's own failures are its news; anything else is an unexpected error, logged.
    private async Task BackUpSavesAsync(string host, BayConsoleInfo? info, bool asks)
    {
        try
        {
            await _autoBackups.ConnectedAsync(host, info, InstalledCardGames().Games, asks, Installed.ConsoleKey);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write("Automatic backup", ex);
            ReportUnexpected(ex);
        }
    }

    // The PS2's installed games, which name OPL's cards on the Memory cards tab and in the backups, and say which no game uses.
    private Loadout.Cards.CardGames InstalledCardGames() => Loadout.Cards.CardGames.Of(Installed.Games);

    /// <summary>The status panels' link beside a save of PS2 Setup cut short: opens PS2 Setup.</summary>
    public System.Windows.Input.ICommand ShowSetupCommand { get; }

    // A game installs on the PS2, from Install or Back up discs.
    private bool InstallsOnPs2() => (Install.IsInstalling && Install.InstallingTo is null) || Backup?.IsInstallingOnPs2 == true;

    // Installed Games reads from Loadout Bay, or the saves of PS2 Setup cut short are looked for after its Connect.
    private bool InstalledReads() => !_connectWaits && ((!Installed.IsFree && !Installed.IsPuttingBay) || Installed.IsConnectRunning || _checkingCutShort);

    // The saves of PS2 Setup cut short that the Apps page's read found through host, or that none was: PS2 Setup hears of them.
    private void CutShortFound(string host, IReadOnlyList<Loadout.Setup.CutShortFind> finds) => Setup.ShowCutShort(host, finds);

    // The Files tab's way to the games on the PS2's hard disk: Installed Games with the PS2 picked, not a drive, and connected if it wasn't yet, as
    // PS2 Setup is. Nothing where the person stays on PS2 Setup for its unsaved changes.
    private void ShowInstalledPage()
    {
        SelectedPage = Pages[0];
        if (!ReferenceEquals(SelectedPage, Pages[0]))
        {
            return;
        }

        if (Target.Drive is not null)
        {
            Target.Pick(TargetChoice.Ps2Key);
        }

        if (!Installed.IsConnected && Installed.CanConnect)
        {
            Installed.ConnectCommand.Execute(null);
        }
    }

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
        if (LeavesPs2)
        {
            return;
        }

        var asks = !Installed.ConnectedByItself;
        var host = Settings.Host.Trim();
        if (host.Length > 0)
        {
            _checkingCutShort = true;
            Setup.BayAnswered(host, Installed.BayVersion);
            Apps.BayAnswered(Installed.BayVersion);
            try
            {
                var whole = new List<string>();
                IReadOnlyList<Loadout.Setup.CutShortFind>? finds = [];
                if (_setupCopies.Pending(host, Installed.ConsoleKey).Count > 0)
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
                _log.Add("Loadout couldn't check whether a save of PS2 Setup was cut short: " + LoadoutBayException.LogTextOf(ex));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Else the pages would wait for this look for ever, and so would an update.
                ErrorLog.Write("Cut short", ex);
                ReportUnexpected(ex);
            }

            // Then the PS2's card changes cut short are put right, before anything else writes to OPL's partition (C17-2). An
            // error nothing handled skips neither the page's read nor the automatic backup (F9).
            try
            {
                await PutRightAsync(host, asks);
                await OfferPutBayAsync(host);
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
                WhyMayChange();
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
            Connected(host, null, asks);
        }
    }

    // After Installed Games' Connect to a Loadout Bay that wasn't started from its place on the hard disk: PS2 Setup's read, by whose rule
    // Installed Games offers to put it there. A failure is only logged: PS2 Setup and Apps offer it too.
    private async Task OfferPutBayAsync(string host)
    {
        if (Installed.BayRunsFrom is null or Loadout.Apps.BayPlace.HardDisk)
        {
            return;
        }

        try
        {
            using var turn = await Installed.TakeTurnAsync();
            if (turn is not null)
            {
                Installed.ShowPutBay(await Setup.ReadForPutBayAsync(host));
            }
        }
        catch (LoadoutBayException ex)
        {
            _log.Add("Loadout couldn't read whether Loadout Bay is on the hard disk: " + ex.LogText);
        }
    }

    // After Installed Games' Connect: only while a PS2's card has an open record, a connection of its own in the put-right's turn reads the console's setup and puts right its card changes cut short (C17-2); once that
    // turn is released, the questions about saves that may not be whole are asked, each answer in a turn of its own, with
    // Installed Games' status saying so; after a Connect nobody pressed it only says that one waits (asks). Its news is that page's and PS2 Setup's Memory cards tab's, whose cards are read
    // again. A failure to connect is only logged: the next Connect checks.
    private async Task PutRightAsync(string host, bool asks)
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
            _log.Add("Loadout couldn't check the PS2's cards for a change that didn't finish: " + ex.LogText + " The next Connect checks them.");
            return;
        }

        if (found.Count == 0)
        {
            return;
        }

        var before = Installed.Status;
        var news = await _putRights.AnswerAsync(host, found, busy => Installed.ShowCardNews(PageStatus.Of(busy)), asks);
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

    // Whether Installed Games' read of the hard disk, or its failed try to read it, is from before a change the Files tab made to it.
    private readonly Loadout.Bay.GamesReadAgain _gamesAgain = new();

    // Installed Games and Install show the disk's games and free room: they read it again as one of them is shown next. What the Artwork page sent may be in
    // a partition that OPL no longer uses.
    private void DiskChanged(ListedPs2 ps2)
    {
        Installed.DiskChanged(ps2);
        _gamesAgain.Changed(ps2, Installed.Reached);
        ReadDiskAgain();
        Artwork.DiskChanged(ps2);
    }

    // Once a page that shows it is, and nothing else runs there: by Installed Games' own Connect, which Install and Back up discs go by too.
    // opened as a page is shown; else it comes while one is, where Installed Games may have said a moment ago how a change of its games went.
    private void ReadDiskAgain(bool opened = false)
    {
        if (!Pages.Take(3).Contains(_selected) || !Installed.CanConnect)
        {
            return;
        }

        if (_gamesAgain.Reads(Installed.Reached, Setup.Snapshot is { } read ? ListedPs2.Of(read.Host, read.Info) : null, Settings.Host))
        {
            (opened || _selected != Pages[0] ? Installed.ReadAgainCommand : Installed.ReadUnderNewsCommand).Execute(null);
        }
    }

    // Apps and PS2 Setup read by themselves when opened once Loadout has connected, if they haven't read yet.
    private void OpenShownPage()
    {
        if (LeavesPs2)
        {
            // Loadout goes to another PS2: the pages are read once it is there.
            return;
        }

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

    /// <summary>Opens Back up discs, as a click on its notification does.</summary>
    public System.Windows.Input.ICommand ShowBackupCommand { get; }

    /// <summary>Install's From a disc…: Back up discs, where the disc is installed as it is copied (<see cref="BackupViewModel.ToInstall"/>).</summary>
    public System.Windows.Input.ICommand FromADiscCommand { get; }

    /// <summary>Back up discs was opened by <see cref="FromADiscCommand"/>: the window puts the keyboard on the drive, or on Back up.</summary>
    public event EventHandler? FromADisc;

    /// <summary>Games from the Files tab are looked at by Install, which opened for them: the window puts the keyboard on the first of them.</summary>
    public event EventHandler<IReadOnlyList<string>>? AddedToInstall;

    /// <summary>The page "Make OPL's partition bigger…" was pressed on is shown again.</summary>
    public event EventHandler? WentBack;

    public BackupViewModel Backup { get; }

    /// <summary>
    /// Loadout Bay's one owner: every call that connects to it, on any page, holds this turn for exactly that call or
    /// connection, never across a question; an update of Loadout waits while anything holds it.
    /// </summary>
    public BayTurn BayTurn { get; } = new();

    public InstalledGamesViewModel Installed { get; }

    /// <summary>The taskbar button's state: a backup's when it shows one, else the installs', else a job's of the Files tab once it is known how far it is.</summary>
    public System.Windows.Shell.TaskbarItemProgressState TaskbarState =>
        Backup.TaskbarState != System.Windows.Shell.TaskbarItemProgressState.None ? Backup.TaskbarState
        : Install.TaskbarState != System.Windows.Shell.TaskbarItemProgressState.None ? Install.TaskbarState
        : _filesActivity is { Percent: not null } ? System.Windows.Shell.TaskbarItemProgressState.Normal
        : System.Windows.Shell.TaskbarItemProgressState.None;

    /// <summary>The taskbar button's progress, 0 to 1, from the same source as <see cref="TaskbarState"/>.</summary>
    public double TaskbarProgress =>
        Backup.TaskbarState != System.Windows.Shell.TaskbarItemProgressState.None ? Backup.TaskbarProgress
        : Install.TaskbarState == System.Windows.Shell.TaskbarItemProgressState.None && _filesActivity is { Percent: { } percent } ? Math.Clamp(percent / 100, 0, 1)
        : Install.TaskbarProgress;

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

    /// <summary>"Put Loadout Bay on a USB stick…", on Installed Games' card and in Settings.</summary>
    public BayStickOffer Stick { get; }

    /// <summary>Settings' Drives section: how the PS2 reads each drive the user has picked.</summary>
    public DriveSetupsViewModel DriveSettings { get; }

    // Changing a plugged-in drive's loader renames its games, so the new loader lists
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
        if (RunningJobs.WritesTo(RunningJobs.All(Runs, but: JobKind.GetNhddl), drive.Root))
        {
            _log.Add("The games on " + where + " kept their names, as Loadout was installing or writing to the drive: choose its loader again afterwards to rename them for " + (nhddl ? "NHDDL." : "OPL."));
            return;
        }

        _renaming = true;
        _renamingOn = drive;
        BusyChanged();
        try
        {
            var games = await Task.Run(() => Loadout.Drives.DriveGameScanner.Scan(drive.Root));

            // OPL's names carry the title OPL's list gives the disc, as installs do.
            var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!nhddl)
            {
                titles.AskAgain();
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
            _log.Add(string.Create(CultureInfo.InvariantCulture, $"Renamed {result.Renamed} of {plan.Count} games on {where} for {(nhddl ? "NHDDL, which lists them by their Redump names" : "OPL, which lists them by disc ID and title")}. A title you gave a game is replaced too, where {(nhddl ? "Redump's" : "OPL's")} list has the game."));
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

    // Why nothing may be written to a drive now: it is being erased, or Windows takes its device away.
    private string? TakenAway(Loadout.Drives.DriveTarget drive) => Target.Prepare?.IsPreparing(drive) == true ? "it is being prepared for the PS2"
        : Target.Eject?.IsEjectingDrive(drive) == true ? "it is being ejected" : null;

    // The same of a folder, asked on any thread. The drive being erased may be in no list, as it has no volume for a while.
    private string? FolderHeld(string folder) =>
        Target.Prepare?.ErasingRoot is { } erased && RunningJobs.IsOn(folder, erased) ? "it is being prepared for the PS2"
        : Target.Drives.Where(drive => RunningJobs.IsOn(folder, drive.Root)).Select(TakenAway).FirstOrDefault(why => why is not null);

    // What keeps Loadout Bay busy may have changed: PS2 Setup's busy line is judged again (H5), and the Apps page's (J5).
    private void BayBusyMayChange(string? property, params string[] names)
    {
        if (property is null || names.Contains(property))
        {
            Setup.BayBusyChanged();
            Apps.BayBusyChanged();
            Installed.BayBusyChanged();
            WhyMayChange();
        }
    }

    private void FilesFolderMayBeUsed(string? property, string busy)
    {
        if (property is null || property == busy)
        {
            Settings.FilesFolderUseChanged();
        }
    }

    private void EjectMayChange(string? property, params string[] names)
    {
        if (property is null || names.Contains(property))
        {
            Target.Eject?.Notify();
            Target.Prepare?.WritingChanged();
            Install.DriveMayBeFree();
            if (property != nameof(DriveGamesViewModel.IsWorking))
            {
                DriveGames.Notify();
            }

            WhyMayChange();
        }
    }

    // Something started or stopped writing to a drive: Eject, Prepare for PS2 and the drive's list ask again whether they may act, and
    // Install whether its drive may go. The Memory cards tab may tell it while the window is still being made.
    private void BusyChanged()
    {
        Target?.Eject?.Notify();
        Target?.Prepare?.WritingChanged();
        Install?.TargetHeldChanged();
        Install?.DriveMayBeFree();
        DriveGames?.Notify();
        WhyMayChange();
    }

    // The Done lines' Eject is for the drive Loadout wrote to, while it stays picked and plugged in.
    private void KeepEjectOffers(Loadout.Drives.DriveTarget? picked)
    {
        Install.KeepEjectFor(picked);
        Artwork.KeepEjectFor(picked);
        Backup.KeepEjectFor(picked);
    }

    // The PS2 or drive that what is typed in Find a game was typed for.
    private string? _foundOn;

    // Installed Games shows the picked target's games; Install installs to the target, a drive as its setup says.
    private void ApplyTarget()
    {
        // Other games are looked for on another PS2 or drive; only its free room told again changes nothing.
        if (_foundOn != Target.Selected.Key)
        {
            _foundOn = Target.Selected.Key;
            foreach (var page in new IFindsGames[] { Installed, DriveGames, Install, Artwork })
            {
                page.Find.Clear();
            }
        }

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

    /// <summary>The PC's disc drives, or for testing a simulated one with a scratched disc (StartOptions: --simulate-disc &lt;image&gt;).</summary>
    public static IDiscDrives DiscDrives(OperationLog log)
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
        Installed.ShowRead(titled, titled.Host);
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
    /// default and Esc's answer); on Stay the page stays, and the rail is told so it shows PS2 Setup again.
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

            if (_selected.Content is SetupViewModel setup && setup.LeaveQuestion() is { } leave && !_confirm(leave))
            {
                // The rail took the click already: it goes back now, and again once its own selection change is done.
                OnPropertyChanged(nameof(RailPage));
                _later(() => OnPropertyChanged(nameof(RailPage)));
                return;
            }

            if (_selected.Content is BackupViewModel left)
            {
                left.Left();
            }
            else if (_selected.Content is LogsViewModel logs)
            {
                logs.Left();
            }

            _selected = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(RailPage));
            Ps2s.StayedWasRead();
            RailNewsChanged();

            // PS2 Setup's news that came by itself counts as seen only once shown on that page.
            Setup.IsPageShown = ReferenceEquals(value.Content, Setup);

            // The target picker's drives (and their free space) may have changed since these pages were last open.
            if (HasPicker(value))
            {
                Target.Refresh();
            }

            ReadDiskAgain(opened: true);

            // The installed list may have changed since the page was last open.
            if (value.Content is ArtworkViewModel artwork)
            {
                artwork.Refresh();
            }
            else if (value.Content is BackupViewModel backup)
            {
                backup.Opened();
                backup.RefreshList();
                backup.CheckWaiting();
            }
            else if (value.Content is AppsViewModel or SetupViewModel)
            {
                OpenShownPage();
            }
            else if (value.Content is InstalledGamesViewModel installed)
            {
                installed.Opened();
            }
            else if (value.Content is SettingsViewModel settings)
            {
                // The PS2 Loadout connected to last, for "Automatic backups"; and whether its address can be changed, whatever ended without a word.
                settings.ReadAutoBackup();
                WhyMayChange();
            }
        }
    }

    /// <summary>
    /// <see cref="SelectedPage"/> as the rail's list selects it. A question before the page is left is asked once the list's own change is over,
    /// the rail on the page still shown meanwhile: one opened in the middle of it has nothing in it for a screen reader but its title.
    /// </summary>
    public NavPage RailPage
    {
        get => _selected;
        set
        {
            if (value is not null && !ReferenceEquals(value, _selected) && _selected.Content is SetupViewModel setup && setup.LeaveQuestion() is not null)
            {
                OnPropertyChanged();
                _later(() => SelectedPage = value);
                return;
            }

            SelectedPage = value!;
        }
    }

    /// <summary>
    /// The question the window asks before it closes, and before an update restarts Loadout, while PS2 Setup has changes
    /// not saved, which closing drops ("Close Loadout?"); null without any, and while they are being saved.
    /// </summary>
    public Question? CloseQuestion() => Setup.CloseQuestion();

    /// <summary>A link of the status panel that shows <paramref name="status"/>, on any page; <paramref name="second"/> for the one left of the first.</summary>
    public void Follow(PageStatus status, bool second = false)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (status.CardLink is { } card)
        {
            // A card job's news link: the Memory cards tab follows it.
            Setup.FollowCardLink(card);
        }
        else if (status.Back is { GoBack: { } back } && second == status.SecondLink.Length > 0)
        {
            back();
        }
        else if (status.Opl is { } way && !second)
        {
            ChangeOplSize(way);
        }
        else if (status.Files is { } files)
        {
            FollowFiles(files, second);
        }
        else
        {
            FollowLink(status.Link, status.OpensAt);
        }
    }

    /// <summary>
    /// "Make OPL's partition bigger…" on the page shown: PS2 Setup's Files tab asks for the size, from where Cancel goes back, and the result has a link back, to that
    /// page as it was left, or to the tab of PS2 Setup's; none from the Files tab itself.
    /// </summary>
    public void ChangeOplSize(OplWay way)
    {
        ArgumentNullException.ThrowIfNull(way);
        var (page, tab) = (_selected, Setup.Tab);
        var inSetup = ReferenceEquals(page.Content, Setup);
        Action? back = inSetup && Setup.ShowsFilesTab ? null : () => _later(() =>
        {
            // Only from where it led: they may have gone elsewhere while the PS2 was asked.
            if (!ReferenceEquals(_selected.Content, Setup))
            {
                return;
            }

            if (inSetup)
            {
                Setup.Tab = tab;
            }
            else
            {
                SelectedPage = page;
            }

            if (ReferenceEquals(_selected, page))
            {
                WentBack?.Invoke(this, EventArgs.Empty);
            }
        });
        var trip = new OplTrip(way, inSetup ? SetupViewModel.TabLabel(tab) : page.Title, back);

        // The tab first, so the page opens on it and reads what it needs once.
        Setup.ShowsFilesTab = true;
        if (way.StartsBay)
        {
            // Before the page reads: the Loadout Bay there tells it nothing, and one starts now that does.
            Setup.Files.ChangeOplSize(trip);
            ShowSetupCommand.Execute(null);
            return;
        }

        ShowSetupCommand.Execute(null);
        if (SelectedPage?.Content == Setup)
        {
            Setup.Files.ChangeOplSize(trip);
        }
    }

    // The way to a bigger OPL partition on the PS2 a page has read, for something of that many bytes that had no room in it; null where Loadout can't make it bigger, or
    // what the Connect found of it waits for an answer.
    private OplWay? Bigger(ListedPs2? ps2, string? bayVersion, BayConsoleInfo? info, long wanted) =>
        ps2 is not null && Loadout.Files.OplWays.CanGrow(bayVersion, info) && _oplLook.FindingOf(info!.ConsoleKey) is not { ComesFirst: true } ? new OplWay(wanted, ps2) : null;

    // For Installed Games' list, which Install and Artwork send to.
    private OplWay? BiggerForGames(long wanted) => Bigger(Installed.IsConnected ? Installed.Listed : null, Installed.BayVersion, Installed.ReadInfo, wanted);

    /// <summary>
    /// A status panel's link: "Open PS2 Setup" opens PS2 Setup, which reads the PS2 again (without asking first, its
    /// edits kept over the new read); "Open Settings" opens Settings, where the PS2's address is; "Open Memory cards" beside an
    /// install that had no room for a game's memory card, <see cref="OpenMemoryCards"/>; "Open Files" beside changes to the PS2's files that wait
    /// for an answer, PS2 Setup's Files tab, at <paramref name="opensAt"/> (<see cref="PageStatus.OpensAt"/>); "Check it…" beside a hard disk's list that can't be read, that tab's look at it, and "Repair…" beside
    /// one that needs a repair, that tab's question about it; "Choose the partition…" beside whatever waits because OPL's setting is lost, that
    /// tab's question which one has OPL's files; "Show its progress" while the PS2 changes that partition, that tab, which shows it; "Show in Files" beside an app that wasn't removed, that tab at its folder; "Eject E:"
    /// beside a stick that Loadout Bay was just put on ejects it.
    /// </summary>
    public void FollowLink(string link, string? opensAt = null)
    {
        if (Installed.Status is { OffersEject: true } stick && link == stick.EjectLabel)
        {
            Stick.EjectCommand.Execute(null);
        }
        else if (link == Loadout.Setup.SetupTexts.CutShortLink)
        {
            ShowSetupCommand.Execute(null);
            Setup.ReadForCutShort();
        }
        else if (link == Loadout.Setup.SetupTexts.SettingsLink)
        {
            SelectedPage = Pages.First(page => page.Content == Settings);
        }
        else if (link == Loadout.Cards.CardTexts.OpenMemoryCards)
        {
            OpenMemoryCards();
        }
        else if (link == Loadout.Files.FilesTexts.CheckList)
        {
            Setup.CheckDiskList();
        }
        else if (link == Loadout.Files.FilesTexts.RepairLink)
        {
            Setup.RepairDiskList();
        }
        else if (link == Loadout.Files.FilesTexts.OplChooseLink)
        {
            // The tab first, so the page opens on it and reads what it needs once; the question comes once it has.
            var from = ShownPs2();
            Setup.ShowsFilesTab = true;
            ShowSetupCommand.Execute(null);
            if (SelectedPage?.Content == Setup)
            {
                Setup.ChooseOplPartition(from);
            }
        }
        else if (link == Loadout.Files.FilesTexts.OplWatchLink)
        {
            // Of the PS2 the page shown spoke to: what answers there tells nothing else, not even which one it is. Not ShownPs2: Apps keeps the list of the
            // one before where its Connect finds this one changing.
            var host = ReferenceEquals(_selected.Content, Setup) ? null : (ReferenceEquals(_selected.Content, Installed) && Installed.IsConnected ? Installed.Listed?.Host : null) ?? CurrentHost();
            Setup.ShowsFilesTab = true;
            ShowSetupCommand.Execute(null);
            if (SelectedPage?.Content == Setup)
            {
                Setup.WatchOpl(host);
            }
        }
        else if (link == Loadout.Cards.CardTexts.ShowInFiles && Apps.Status.InFiles is { } at)
        {
            // The tab first, so the page opens on it and reads what it needs once.
            Setup.ShowsFilesTab = true;
            ShowSetupCommand.Execute(null);
            if (SelectedPage?.Content == Setup)
            {
                Setup.ShowInFiles(at.Path, at.Ps2);
            }
        }
        else if (link == Loadout.Files.FilesTexts.OpenFiles)
        {
            // The tab first, so the page opens on it and reads what it needs once.
            var from = ShownPs2();
            if (from is not null && ReferenceEquals(_selected.Content, Installed) && Installed.Status is { Kind: StatusKind.Error } unread && link == unread.Link)
            {
                Setup.ListCantBeRead(from);
            }

            Setup.ShowsFilesTab = true;
            ShowSetupCommand.Execute(null);
            if (opensAt is null)
            {
                Setup.MustShow(from);
            }
            else if (SelectedPage?.Content == Setup)
            {
                Setup.ShowInFiles(opensAt, from);
            }
        }
    }

    // The PS2 the page shown is connected to, or whose list of games it couldn't read, which PS2 Setup must show where a link of that page leads there;
    // null for none.
    private Loadout.Bay.ListedPs2? ShownPs2() =>
        ReferenceEquals(_selected.Content, Installed) ? Installed.IsConnected ? Installed.Listed : Installed.Reached
        : ReferenceEquals(_selected.Content, Apps) ? Apps.ListedOn
        : null;

    /// <summary>The links beside what a delete or copy of the Files tab's engine ended with, on the page it shows on: the Apps page's Remove…, or that tab.</summary>
    public void FollowFiles(Loadout.Files.FilesResult files, bool second)
    {
        if (!second && files is { NextLabel: null, Restore: null }
            && PageStatus.Of(files).Link is Loadout.Files.FilesTexts.OplChooseLink or Loadout.Files.FilesTexts.OplWatchLink)
        {
            // A refusal's own way out, as beside any other page's: the choice of OPL's partition, or how far the PS2 is with a change of it.
            FollowLink(PageStatus.Of(files).Link);
        }
        else if (ReferenceEquals(_selected.Content, Apps))
        {
            Apps.ShowCopies(files);
        }
        else
        {
            Setup.Files.FollowNews(files, second);
        }
    }

    /// <summary>
    /// "Open Memory cards", on Install's result and Give memory cards… without room: PS2 Setup on its
    /// Memory cards tab, with the first card no game uses selected, once the PS2 is read.
    /// </summary>
    private void OpenMemoryCards()
    {
        // The tab first, so the page opens on it and reads what it needs once.
        Setup.ShowsCardsTab = true;
        ShowSetupCommand.Execute(null);
        if (SelectedPage?.Content == Setup)
        {
            Setup.MemoryCards.SelectFirstUnused();
        }
    }

    // "Show its saves" on Installed Games: PS2 Setup on its Memory cards tab, with the card the game saves on, for the PS2 the list is of.
    private void ShowSavesOf(Loadout.Library.InstalledGameRow game)
    {
        if (!Loadout.Core.DiscId.TryParse(game.DiscId, out var disc))
        {
            return;
        }

        var from = Installed.Listed;
        Setup.ShowsCardsTab = true;
        ShowSetupCommand.Execute(null);
        if (SelectedPage?.Content == Setup)
        {
            Setup.MustShow(from);
            Setup.MemoryCards.ShowSavesOf(disc, game.Title, from);
        }
    }

    /// <summary>Disposes the page view models. The window calls this when it closes.</summary>
    public void Dispose()
    {
        System.Windows.Interop.ComponentDispatcher.LeaveThreadModal -= OnWindowClosed;

        // The automatic backup stops without asking.
        _autoBackups.Dispose();
        _filesPutRights.Dispose();
        _oplLook.Dispose();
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
            savedList.Replace(library.Games, DateTimeOffset.Now, library.Ps2);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException)
        {
            _log.Add("The game list from the PS2 could not be saved for the next start.");
        }
    }

    // A PS2 whose game list wasn't kept, or was empty, may still be known from its saves' backups.
    private void NoteEverConnected(SaveBackupStore saves)
    {
        try
        {
            Installed.EverConnected |= saves.LastConnected() is not null;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException)
        {
            // Only the empty state's words go by it.
        }
    }

    private void LoadSavedList(InstalledGameListStore savedList)
    {
        try
        {
            var saved = savedList.Load();
            Installed.EverConnected = saved is not null;

            // A list of another PS2 than the one picked since isn't shown under that one's name, also where that is the only one left; nor, of several, one
            // that doesn't say whose it is, as an older Loadout saves it.
            if (saved is not null && saved.Games.Count > 0
                && (Ps2s.PickedKey is not { } picked || (saved.Ps2?.ConsoleKey is { Length: > 0 } of ? string.Equals(of, picked, StringComparison.OrdinalIgnoreCase) : !Ps2s.Several)))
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
