using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Loadout.App.Controls;
using Loadout.Artwork;
using Loadout.Core;
using Loadout.Images;
using Loadout.Metadata;
using Loadout.Persistence;
using Loadout.Updates;

namespace Loadout.App;

public partial class MainWindow : LoadoutWindow
{
    // One client for the app's lifetime and for all it reads on the web: the title lookups reuse its connections, and its rule is how long any website
    // is waited for.
    private static readonly HttpClient Http = WebsiteWait.Client();

    private const string BoundsKey = "window";

    // The target picker's pick: "ps2", or a drive's key.
    private const string TargetKey = "target";

    // Waits for Windows to settle after a drive comes or goes, then lists the drives again.
    private DispatcherTimer? _driveRefresh;

    private readonly UiStateStore _uiState;
    private readonly OperationLog _log = new();
    private readonly UpdateInstaller _updates;

    // Why Update now can't run here, or null: a build folder isn't the release's single file.
    private readonly string? _cannotUpdate;

    // Where the window was last time, when that place is on a monitor that is still plugged in.
    private readonly WindowBounds? _lastBounds;

    // Set when Windows ends the session or an update restarts Loadout: no question before closing then.
    private bool _closeWithoutAsking;

    // Set once closing said yes while a job on the PS2 still runs: the window closes by itself as that ends.
    private bool _closesOnceDone;

    private bool _closed;

    // The pages' lists, by their names: Ctrl+A and Esc pick in the one the page shows, wherever the keyboard is on it.
    private static readonly string[] PageLists = ["Installed games", "Install queue", "Backed-up discs", "Games and their artwork", "Apps on the PS2", "Files", "Log"];

    public MainWindow()
    {
        InitializeComponent();
        var layout = PortableData.Resolve(AppContext.BaseDirectory);
        var settingsStore = new AppSettingsStore(layout.DatabaseFile);
        var stored = settingsStore.Load();
        _uiState = new UiStateStore(layout.DatabaseFile);
        TableColumns.Store = _uiState;
        var artworkCache = new ArtworkCache(layout.ArtworkCache, layout.OwnArtwork);
        var drives = DriveAccess(_log);
        var loaderFiles = new LoaderFileStore(layout.DatabaseFile);
        var titleCache = new DiscTitleCache(layout.DatabaseFile);
        // Backups on this PC: one for the whole run, as two would race on a backup's file while one of them moves it. The
        // saves folder is read from Settings at each call, so a change there takes effect at once. The card jobs' records
        // and the PS2s' answers are in the same store. A disc's title as Loadout keeps it names a game's folder there; it is
        // read on the thread pool too (each read its own connection), and one that can't be read is none.
        var saveBackupStore = new SaveBackupStore(layout.DatabaseFile);
        var cardJobs = new Loadout.Cards.CardJobs(saveBackupStore, Path.GetDirectoryName(layout.DatabaseFile)!);
        string? SavedTitle(DiscId disc)
        {
            try
            {
                return titleCache.KnownTitle(disc.Canonical);
            }
            catch (Microsoft.Data.Sqlite.SqliteException)
            {
                return null;
            }
        }

        // The titles of games as they are removed, so the cards they leave keep their names; losing them costs no more than that.
        void KeepTitles(IEnumerable<(string DiscId, string Title)> games)
        {
            try
            {
                titleCache.KeepOfRemoved(games);
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex)
            {
                _log.Add("Loadout couldn't keep the titles of the games removed: " + ex.Message);
            }
        }

        var saveBackups = new Loadout.Cards.SaveBackups(
            saveBackupStore,
            cardJobs,
            () => settingsStore.Load().SavesFolderOrDefault(),
            SavedTitle,
            TimeProvider.System);
        var viewModel = new MainViewModel(
            settingsStore,
            new InstalledGameListStore(layout.DatabaseFile),
            artworkCache,
            new ArtworkDownloader(new Luden02ArtworkProvider(Http), artworkCache),
            _log,
            Confirm,
            question => QuestionDialog.Choose(this, question),
            question => QuestionDialog.AskText(this, question),
            new OplCfgTitleCatalog(Http, titleCache),
            BundledBay,
            new Loadout.Updates.GitHubReleaseFeed(Http, ProductInfo.Version),
            // Redump's list (about 1.3 MB) is kept in the data folder beside the database.
            new Loadout.Discs.RedumpDatCache(Http, Path.GetDirectoryName(layout.DatabaseFile)!, ProductInfo.Version),
            drives.Finder,
            ReadTarget(),
            key => _uiState.Set(TargetKey, key),
            new DriveSetupStore(layout.DatabaseFile),
            (drive, initial, first) => DriveSetupDialog.Ask(this, drive, initial, first),
            action => Dispatcher.BeginInvoke(action, DispatcherPriority.Background),
            new NhddlSource(
                cancellationToken => Loadout.Drives.NhddlPackage.LatestAsync(Http, ProductInfo.Version, cancellationToken),
                (release, cancellationToken) => Loadout.Drives.NhddlPackage.DownloadAsync(Http, ProductInfo.Version, release, cancellationToken)),
            loaderFiles,
            question => QuestionDialog.Answer(this, question),
            ElevatedPrepare.RunAsync,
            StartOptions.Current.TestDrives,
            drives.Ejector,
            // The Apps page's apps: each project's releases on GitHub, each file checked against its SHA-256.
            new AppSource(
                (app, cancellationToken) => Loadout.Apps.AppVersions.ListAsync(Http, ProductInfo.Version, app, cancellationToken),
                (release, cancellationToken) => Loadout.Apps.AppReleases.DownloadProgramAsync(Http, ProductInfo.Version, release, loaderFiles, cancellationToken),
                (release, cancellationToken) => Loadout.Apps.AppVersions.NhddlAsync(Http, ProductInfo.Version, release, cancellationToken),
                (release, file, program, cancellationToken) => Loadout.Apps.ReleasePrograms.FindAsync(Http, ProductInfo.Version, release, file, program, cancellationToken)),
            setup => VersionDialog.Ask(this, setup),
            // The GitHub projects this PC follows, beside the apps Loadout carries.
            new FollowedAppStore(layout.DatabaseFile),
            // PS2 Setup's records of the copies it keeps on this PC, and of the writes it notes, for a save cut short.
            new SetupCopyStore(layout.DatabaseFile),
            // The Files tab's records: the copies on this PC and the changes under way on the PS2.
            new FilesStore(layout.DatabaseFile),
            saveBackups,
            saveBackupStore,
            cardJobs,
            SavedTitle,
            KeepTitles,
            _uiState,
            // The saves' icons drawn for the Memory cards tab, kept in the data folder.
            new Loadout.Cards.IconCache(Path.Combine(Path.GetDirectoryName(layout.DatabaseFile)!, "card-icons")),
            DiskLook.Windows,
            MainViewModel.DiscDrives(_log));
        DataContext = viewModel;

        // A command's error that its page doesn't handle: in errors.log, with a line on the Logs page.
        AsyncRelayCommand.Unexpected = ex =>
        {
            ErrorLog.Write("Command", ex);
            viewModel.ReportUnexpected(ex);
        };
        // The automatic backup's question waits while a window is open over this one: a dialog of Loadout's (owned), or
        // Windows' own, such as a folder dialog, which keeps this one from input.
        viewModel.MayAsk = () => OwnedWindows.Count == 0 && IsWindowEnabled(new WindowInteropHelper(this).Handle);
        // Add item…'s "Another program on the PS2…": its paths dialog.
        viewModel.Setup.AskPaths = paths => MenuPathsDialog.Ask(this, paths);
        viewModel.Stick.ShowDialog = dialog =>
        {
            BayStickDialog.Show(this, dialog);

            // Once Loadout Bay is on a stick, the card's link has moved below its buttons and Connect comes next: the keyboard goes there, unless
            // it is on something else by now.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (Keyboard.FocusedElement is not UIElement { IsVisible: true } or Window && FindNamed<Button>(PageHost, "ConnectNext") is { IsVisible: true } connect)
                {
                    connect.Focus();
                }
            });
        };
        SetUpPictures(viewModel.Artwork);
        // A status panel's link, on any page: "Open PS2 Setup" beside a save cut short; "Open Settings" beside a Connect
        // that reached or found no PS2, with the keyboard in the PS2's address box; "Open Memory cards" beside an install without room for a card.
        AddHandler(StatusPanel.LinkClickedEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is StatusPanel { Status: { } status })
            {
                viewModel.Follow(status, second: e is StatusLinkEventArgs { Second: true });
                if (status is { CardLink: null, Files: null, Link: Loadout.Setup.SetupTexts.SettingsLink })
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FindNamed<AddressEditor>(PageHost, "AddressBox")?.FocusFirst());
                }
            }
        }));
        // Install's From a disc…: the keyboard on the drive to copy from where there are several, else on Back up, or on the page's first tick
        // while no disc can be backed up.
        viewModel.FromADisc += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => KeyboardTo("DiscBox", "BackUpButton", "BackUpAgainButton"));

        // Files' Add to Install: the keyboard on the first of those games in the queue, unless the person has gone on by then.
        viewModel.AddedToInstall += (_, games) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (viewModel.SelectedPage.Content != viewModel.Install || Keyboard.FocusedElement is UIElement { IsVisible: true } and not Window)
            {
                return;
            }

            if (PageList() is { } list && list.Items.OfType<QueuePreviewItem>().FirstOrDefault(row => games.Contains(row.SourceFile, StringComparer.OrdinalIgnoreCase)) is { } added)
            {
                list.SelectAlone(added);
                TabKeyboard.ToRow(list, added);
            }
            else
            {
                KeyboardTo("InstallButton", "AddFilesButton");
            }
        });

        // Back from "Make OPL's partition bigger…": the keyboard where that was pressed, else on the list's row, unless it is on something by then.
        viewModel.WentBack += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (Keyboard.FocusedElement is UIElement { IsVisible: true } and not Window)
            {
                return;
            }

            if (FindNamed<Button>(PageHost, "PART_Link") is { IsVisible: true } link)
            {
                link.Focus();
            }
            else if (PageList() is { Items.Count: > 0 } list)
            {
                TabKeyboard.ToRow(list, list.SelectedItem ?? list.Items[0]);
            }
        });
        // A game's title put right in Install's queue: its row, sorted anew, once its list has it.
        viewModel.Install.TitleChanged += (_, row) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (PageList() is { } list && list.Items.Contains(row))
            {
                list.SelectAlone(row);
                TabKeyboard.ToRow(list, row);
            }
        });
        // Back up discs' news while Loadout isn't in front: a Windows notification, and a flashing taskbar button.
        var notifier = new DesktopNotifier(this, () => viewModel.ShowBackupCommand.Execute(null));
        viewModel.Backup.Notice += (_, notice) => notifier.Show(notice.Title, notice.Text, needsUser: notice.Kind != BackupNoticeKind.BackedUp);
        // Installs (from Install or Back up discs) that end while Loadout isn't in front; the click opens Install.
        viewModel.Install.Ended += (_, status) => notifier.Show(
            status.Headline,
            status.Detail,
            needsUser: status.Kind != StatusKind.Ok,
            opened: () => viewModel.ShowInstallCommand.Execute(null));
        Closed += (_, _) =>
        {
            _closed = true;
            notifier.Dispose();
        };

        // Windows signing out or shutting down closes Loadout without the question.
        Application.Current.SessionEnding += (_, _) => _closeWithoutAsking = true;
        for (var i = 0; i < viewModel.Pages.Count; i++)
        {
            var page = viewModel.Pages[i];
            var show = new RelayCommand(() => viewModel.SelectedPage = page);
            InputBindings.Add(new KeyBinding(show, Key.D1 + i, ModifierKeys.Control));
            InputBindings.Add(new KeyBinding(show, Key.NumPad1 + i, ModifierKeys.Control));
        }

        _lastBounds = ReadBounds();
        if (_lastBounds is not null)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
        }

        AppTheme.Apply(stored.Theme);
        Title = ProductInfo.Name + " " + ProductInfo.Version;

        _updates = new UpdateInstaller(
            Http,
            ProductInfo.Version,
            AppContext.BaseDirectory,
            Path.Combine(Path.GetDirectoryName(layout.DatabaseFile)!, "update"),
            new SignedExecutableCheck());
        // The release is one file; a build folder has the program's DLL beside the exe, and an update would leave that DLL old.
        _cannotUpdate = File.Exists(Path.Combine(AppContext.BaseDirectory, "LoadoutPS2.dll"))
            ? "This Loadout runs from a build folder, not from a release, so it can't replace itself. Get the new version from its release page."
            : null;
        ContentRendered += OnFirstRender;
    }

    // After the window is up: tidy up after an update, connect again if the old Loadout was connected or Settings say so,
    // then the start check, which shows the update dialog when a newer version is out.
    private async void OnFirstRender(object? sender, EventArgs e)
    {
        ContentRendered -= OnFirstRender;
        if (DataContext is not MainViewModel model)
        {
            return;
        }

        var start = StartOptions.Current;
        if (start.UpdatedFrom is { } from)
        {
            model.About.ShowUpdated(from);
        }

        CleanUpAfterUpdate();
        model.Start(start.Reconnect);
        if (model.Settings.CheckForUpdates)
        {
            await model.About.CheckAsync(CancellationToken.None);

            // GitHub may answer after seconds: never over a question or a file dialog opened meanwhile, whose Enter would start the
            // update. It shows once that is closed, or not at all when Loadout closes first; About offers it all along.
            while (model.About.Offer is not null && !_closed && !model.MayAsk())
            {
                await Task.Delay(500);
            }

            if (model.About.Offer is { } offer && !_closed)
            {
                ShowUpdate(model, offer);
            }
        }
    }

    private void CleanUpAfterUpdate()
    {
        try
        {
            if (!_updates.CleanUp())
            {
                _log.Add("Some files the last update replaced are still in use; Loadout removes them next time.");
            }

            if (_updates.TakeLeftOut() is { Count: > 0 } leftOut)
            {
                _log.Add("The update left out what the download held besides Loadout and its readme: " + string.Join(", ", leftOut.Take(10)) + (leftOut.Count > 10 ? ", …" : string.Empty) + ".");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Add("The last update's leftover files could not be removed: " + ex.Message);
        }

        // A release folder only: 0.10.0's and older zips put licence files beside the program, which updates left behind.
        if (_cannotUpdate is null)
        {
            var removed = OldReleaseFiles.Remove(AppContext.BaseDirectory);
            if (removed.Count > 0)
            {
                _log.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Removed {removed.Count} licence files that Loadout 0.10.0 and older kept beside the program. Every licence text is on the About page."));
            }
        }
    }

    private void ShowUpdate(MainViewModel model, Loadout.Updates.UpdateOffer offer)
    {
        using var update = new UpdateViewModel(
            offer,
            model.Settings,
            _cannotUpdate is null ? _updates : null,
            _cannotUpdate,
            // The one list of what runs in the whole app, which closing asks about too.
            model.UpdateWaits,
            _log)
        {
            // The restart drops PS2 Setup's changes not saved, so it asks first, as closing does, over the update's window.
            MayRestart = () => model.CloseQuestion() is not { } unsaved
                || QuestionDialog.Ask(OwnedWindows.OfType<UpdateDialog>().FirstOrDefault() ?? (Window)this, unsaved),
        };
        UpdateDialog.Show(this, update, () => RestartAsNewVersion(model));
    }

    // About's Update now, after a check that found a newer version.
    private void UpdateNow_OnClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel { About.Offer: { } offer } model)
        {
            ShowUpdate(model, offer);
        }
    }

    // The new files are in place: start the new Loadout, which waits for this one to close, and close.
    private void RestartAsNewVersion(MainViewModel model)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(_updates.AppFolder, UpdateInstaller.ExecutableName))
        {
            UseShellExecute = false,
            WorkingDirectory = _updates.AppFolder,
        };
        foreach (var argument in StartOptions.AfterUpdate(ProductInfo.Version, model.Installed.IsConnected))
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            System.Diagnostics.Process.Start(start)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ErrorLog.Write("Restart after update", ex);
            QuestionDialog.Ask(this, new Question(
                "Start Loadout again",
                "Loadout is updated, but Windows didn't let it start the new version (" + ex.Message + "). Start Loadout again yourself.",
                "_Close",
                "_Close",
                QuestionKind.Warn));
        }

        _closeWithoutAsking = true;
        Application.Current.Shutdown();
    }

    // The Loadout Bay built with this Loadout, embedded gzipped when ps2/loadout-bay.elf was there at build time.
    private static byte[]? BundledBay()
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream("loadout-bay.elf.gz");
        if (stream is null)
        {
            return null;
        }

        using var elf = new System.IO.Compression.GZipStream(stream, System.IO.Compression.CompressionMode.Decompress);
        using var copy = new MemoryStream();
        elf.CopyTo(copy);
        return copy.ToArray();
    }

    private bool Confirm(Question question) => QuestionDialog.Ask(this, question);

    // Win32's: false while a modal dialog, Loadout's or Windows' own, keeps the window from input.
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(nint hwnd);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        source?.AddHook(AppTheme.OnWindowMessage);
        source?.AddHook(OnDeviceChange);
        // The first time, this is where WPF centred the window, which is off the top of a screen shorter than the window.
        var bounds = _lastBounds ?? WindowPlacement.Read(this);
        if (bounds is not null)
        {
            WindowPlacement.Restore(this, WindowPlacement.KeepOnScreen(bounds));
        }
    }

    // A drive plugged in or pulled out (WM_DEVICECHANGE: DBT_DEVICEARRIVAL, DBT_DEVICEREMOVECOMPLETE): the target picker
    // reads the drives again, once Windows has settled (it sends several messages for one drive).
    private IntPtr OnDeviceChange(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == 0x0219 && (wParam == 0x8000 || wParam == 0x8004))
        {
            _driveRefresh ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) =>
            {
                _driveRefresh?.Stop();
                (DataContext as MainViewModel)?.Target.Refresh();
            }, Dispatcher);
            _driveRefresh.Stop();
            _driveRefresh.Start();
        }

        return IntPtr.Zero;
    }

    // The drives the target picker lists, and how each is ejected; for testing, virtual disks (--test-drives) and
    // folders (--simulate-drive) too, a folder leaving the list when it is ejected.
    private static (Loadout.Drives.IDriveFinder Finder, Loadout.Drives.IDriveEjector Ejector) DriveAccess(OperationLog log)
    {
        var start = StartOptions.Current;
        var finders = new List<Loadout.Drives.IDriveFinder> { new Loadout.Drives.WindowsDriveFinder(start.TestDrives) };
        if (start.TestDrives)
        {
            log.Add("The target picker lists virtual disks too, for testing (--test-drives).");
        }

        var simulated = new List<Loadout.Drives.SimulatedDriveSpec>();
        foreach (var text in start.SimulatedDrives)
        {
            try
            {
                var spec = Loadout.Drives.SimulatedDriveSpec.Parse(text);
                simulated.Add(spec);
                log.Add("The target picker lists the folder " + spec.Folder + " as a " + spec.FileSystem + " drive, for testing.");
            }
            catch (FormatException ex)
            {
                log.Add(StartOptions.SimulateDriveSwitch + " " + text + ": " + ex.Message);
            }
        }

        var folders = simulated.Count > 0 ? new Loadout.Drives.SimulatedDriveFinder(simulated) : null;
        if (folders is not null)
        {
            finders.Add(folders);
        }

        var ejector = new Loadout.Drives.DriveEjector(new Loadout.Drives.WindowsDriveEjector(), folders);
        return (finders.Count == 1 ? finders[0] : new Loadout.Drives.CombinedDriveFinder(finders), ejector);
    }

    // A pick that can't be read is the PS2, as on a first start.
    private string? ReadTarget()
    {
        try
        {
            return _uiState.Get(TargetKey);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            return null;
        }
    }

    // Failures are ignored, as with the table layouts: the window then opens centred next time.
    private WindowBounds? ReadBounds()
    {
        try
        {
            var bounds = WindowBounds.Parse(_uiState.Get(BoundsKey));
            return bounds is not null && WindowPlacement.IsOnAMonitor(bounds) ? bounds : null;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            return null;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_closesOnceDone && !_closeWithoutAsking)
        {
            // The close pressed again while the job stops: that is said already. A second question, the job ending under it, would leave
            // a window that was to stay open and closes unasked at the next press, whatever runs by then.
            e.Cancel = true;
            base.OnClosing(e);
            return;
        }

        // PS2 Setup's card job first: at a format or a card image's one write,
        // a message to wait, and the window stays; while it writes a card, "Stop writing memory card 2?", Keep copying the
        // default. Then all else that runs (MainViewModel.Runs): at a step nothing stops the same message; else closing stops it,
        // so Loadout asks first, in the words of the one job that runs where there is one; then PS2 Setup's changes
        // not saved, which closing drops. None of them when Windows ends the session or an update restarts Loadout. A card
        // job is stopped only once every question said yes, and the window closes once it has ended (the save being copied
        // removed again).
        if (!_closeWithoutAsking && DataContext is MainViewModel model)
        {
            // A delete on the PS2 takes no new item while a question stands, no partition goes, and both go on once Loadout stays open.
            model.Setup.Files.Hold();
            var cardJob = model.Setup.MemoryCards.Closing();
            var closes = false;
            if (cardJob?.Wait is { } wait)
            {
                QuestionDialog.Ask(this, CardQuestions.ToQuestion(Loadout.Cards.CardTexts.WaitBeforeClosing(wait)));
                e.Cancel = true;
            }
            else if (model.CloseWaits() is { } done)
            {
                // A step of another job that nothing stops, as a rename on the PS2: a message, and the window stays.
                QuestionDialog.Ask(this, CardQuestions.ToQuestion(Loadout.Cards.CardTexts.WaitBeforeClosing(done)));
                e.Cancel = true;
            }
            else if (cardJob?.Ask is { } stop && !QuestionDialog.Ask(this, CardQuestions.ToQuestion(stop)))
            {
                e.Cancel = true;
            }
            else if (model.CloseWarning() is { } warning && !QuestionDialog.Ask(this, MainViewModel.ToQuestion(warning), () => model.CloseWarning() is not null))
            {
                // Also where the question went by itself, as all that ran is done: Loadout stays open, how it ended in view.
                e.Cancel = true;
            }
            else if (model.CloseQuestion() is { } unsaved && !QuestionDialog.Ask(this, unsaved))
            {
                e.Cancel = true;
            }
            else if (cardJob is not null || model.Setup.Files.JobRuns)
            {
                (e.Cancel, closes, _closesOnceDone) = (true, true, true);
                _ = CloseAfterJobAsync(model);
            }

            if (e.Cancel && !closes)
            {
                model.Setup.Files.GoOn();
            }
        }

        base.OnClosing(e);
        var bounds = e.Cancel ? null : WindowPlacement.Read(this);
        if (bounds is null)
        {
            return;
        }

        try
        {
            _uiState.Set(BoundsKey, bounds.ToJson());
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
        }
    }

    // Closing said yes while PS2 Setup's card job, or a job of its Files tab, runs: the job is stopped as its Cancel does, and the window closes once it
    // has ended, without asking again.
    private async Task CloseAfterJobAsync(MainViewModel model)
    {
        try
        {
            await model.Setup.MemoryCards.StopJobAsync();
            await model.Setup.Files.StopJobAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ErrorLog.Write("Closing", ex);
        }

        _closeWithoutAsking = true;
        Close();
    }

    // The rail's address opens Settings with the keyboard in the address box.
    private void AddressLink_OnClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel model)
        {
            return;
        }

        model.SelectedPage = model.Pages.First(page => page.Content == model.Settings);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FindNamed<AddressEditor>(PageHost, "AddressBox")?.FocusFirst());
    }

    // Find the PS2 disables itself while it searches and Search again hides, so the keyboard moves to Cancel,
    // where Esc still reaches the row; when Cancel hides, it goes back to Find the PS2.
    private void FindBay_OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
        {
            KeepKeyboardInRow((FrameworkElement)sender, "FindCancel");
        }
    }

    private void SearchAgain_OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
        {
            KeepKeyboardInRow((FrameworkElement)sender, "FindCancel");
        }
    }

    private void FindCancel_OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false)
        {
            KeepKeyboardInRow((FrameworkElement)sender, "FindBayButton");
        }
    }

    private void KeepKeyboardInRow(FrameworkElement leaving, string next)
    {
        if (leaving.IsKeyboardFocused && leaving.FindName(next) is UIElement target)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => target.Focus());
        }
    }

    // Find the PS2's picker: the keyboard goes to the first found Bay.
    private void BayPicker_OnOpened(object sender, EventArgs e)
    {
        if (((Popup)sender).Child is Border { Child: ListBox list } && list.Items.Count > 0)
        {
            list.SelectedIndex = 0;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => (list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus());
        }
    }

    // Closed with a choice, Esc or a click outside, the keyboard goes back to Find the PS2.
    private void BayPicker_OnClosed(object sender, EventArgs e) => (((Popup)sender).PlacementTarget as UIElement)?.Focus();

    // Enter chooses the selected Bay, Esc closes the picker without a change.
    private void BayPicker_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var list = (ListBox)sender;
        if (list.DataContext is not SettingsViewModel settings)
        {
            return;
        }

        if (e.Key == Key.Enter && list.SelectedItem is FoundBayRow row)
        {
            settings.Choose(row);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            settings.IsChoosing = false;
            e.Handled = true;
        }
    }

    private void BayPicker_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var list = (ListBox)sender;
        if (list.DataContext is SettingsViewModel settings
            && ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: FoundBayRow row })
        {
            settings.Choose(row);
        }
    }

    private void CopyAllLogs_OnClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel model && model.Logs.Lines.Count > 0)
        {
            Copy(model.Logs.CopyAll());
        }
    }

    // Ctrl+C in Logs copies the selected lines, oldest first, as Copy all has them.
    private void LogList_OnCopy(object sender, ExecutedRoutedEventArgs e)
    {
        if (sender is ListBox list && list.SelectedItems.Count > 0)
        {
            Copy(LogsViewModel.Copy(list.Items.Cast<LogEntry>().Where(list.SelectedItems.Contains)));
        }
    }

    // How a save of the log went, for a screen reader too: WPF tells it of a live region's change only when asked to.
    private void LogsNote_TargetUpdated(object? sender, DataTransferEventArgs e)
    {
        if (sender is TextBlock { DataContext: LogsViewModel { HasNote: true } } note)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
                {
                    UIElementAutomationPeer.CreatePeerForElement(note)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
                }
            });
        }
    }

    private static void Copy(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // Another program holds the clipboard; the next try usually works.
        }
    }

    private void OpenErrorLogFolder_OnClick(object sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(ErrorLog.PathOnDisk)!;
        try
        {
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            (DataContext as MainViewModel)?.ReportUnexpected(ex);
        }
    }

    // MORE APPS' ▾, and Add an app's and More's: its menu opens under it on a click, as a split button's does.
    private void MoreAppsMenu_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { ContextMenu: { } menu } button)
        {
            FocusToComeBackTo(button);
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.DataContext = button.DataContext;
            menu.IsOpen = true;
        }
    }

    /// <summary>
    /// The keyboard goes to the button whose menu opens: Esc gives it back to where it was, and by its Alt and a letter that was somewhere else, or on
    /// the window itself, where the next Tab begins at the rail.
    /// </summary>
    internal static void FocusToComeBackTo(FrameworkElement button)
    {
        if (!button.IsKeyboardFocusWithin)
        {
            button.Focus();
        }
    }

    // The About page's and the Apps page's links: the button's Tag is the https address, opened in the default browser.
    private void OpenLink_OnClick(object sender, RoutedEventArgs e)
    {
        var address = (sender as FrameworkElement)?.Tag switch
        {
            string text => text,
            Uri link => link.AbsoluteUri,
            _ => null,
        };
        if (address is null
            || !Uri.TryCreate(address, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            (DataContext as MainViewModel)?.ReportUnexpected(ex);
        }
    }

    // The keyboard on the first of the page's controls so named that takes it, else on the first of all that does: never on the window itself.
    private void KeyboardTo(params string[] names)
    {
        if (!names.Any(name => FindNamed<Control>(PageHost, name) is { IsVisible: true, IsEnabled: true } control && control.Focus()))
        {
            PageHost.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
    }

    private static T? FindNamed<T>(DependencyObject parent, string name)
        where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match && match.Name == name)
            {
                return match;
            }

            if (FindNamed<T>(child, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is MainViewModel model)
        {
            model.Dispose();
        }

        base.OnClosed(e);
    }

    private void QueueList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListView list || list.DataContext is not InstallViewModel install)
        {
            return;
        }

        var selected = new QueuePreviewItem[list.SelectedItems.Count];
        list.SelectedItems.CopyTo(selected, 0);
        install.SetSelection(selected);
    }

    // Ctrl+C in a list copies its picked rows as text, a line of column names first, the columns in their shown order.
    private void ListRows_OnCopy(object sender, ExecutedRoutedEventArgs e)
    {
        if (sender is ListView list)
        {
            TableColumns.CopyRows(list);
        }
    }

    private void ArtworkList_OnSelectionChanged(object sender, SelectionChangedEventArgs e) => PickArtwork(sender);

    private void DriveList_Loaded(object sender, RoutedEventArgs e)
    {
        GameList_Loaded(sender, e);
        if (sender is ListView list && list.DataContext is DriveGamesViewModel drive)
        {
            ListSelection.Shown(list, drive);
        }
    }

    // The list is made again each time its page shows, with nothing picked: the buttons then act on every game.
    private void ArtworkList_Loaded(object sender, RoutedEventArgs e)
    {
        GameList_Loaded(sender, e);
        PickArtwork(sender);
    }

    private static void PickArtwork(object sender)
    {
        if (sender is ListView list && list.DataContext is ArtworkViewModel artwork)
        {
            artwork.SetPicked([.. list.SelectedItems.OfType<ArtworkRow>()]);
        }
    }

    // Esc, Enter and other keys without a character come as text too, which a list's search by typing takes for the start of any row's name:
    // Esc in the Files tab's places went to the USB stick.
    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        e.Handled |= e.Text.Length > 0 && e.Text.All(char.IsControl) && e.OriginalSource is ListBoxItem or ListBox;
    }

    // Keys for the page shown that nothing on it took first. Ctrl+A picks every row of its list and Esc none (not while
    // typing); F5 reads the list again; Ctrl+O adds files on Install; on Installed Games, F2, or Enter in the list, goes to
    // the picked game's title, and Ctrl+S saves it; on PS2 Setup, Ctrl+Tab and Ctrl+Shift+Tab go round its four tabs, and
    // Ctrl+S is the shown tab's Save… while a read is shown (Memory cards has none). The Memory cards tab's save list is never
    // one of the page's lists, whose Ctrl+A takes every row: its Ctrl+A selects the saves only, never a locked row, and its
    // Esc none; Ctrl+F goes to its filter box, and on Installed Games, Install and Artwork to Find a game.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || DataContext is not MainViewModel model)
        {
            return;
        }

        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var ctrlShift = Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift);
        var plain = Keyboard.Modifiers == ModifierKeys.None;
        var typing = Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox or ComboBox;
        var page = model.SelectedPage.Content;
        var list = PageList();
        var saves = page is SetupViewModel { TabContent: CardsTabViewModel } ? Descendants<SaveListPanel>(PageHost).FirstOrDefault(panel => panel.IsVisible) : null;
        switch (e.Key)
        {
            case Key.A when ctrl && list is { SelectionMode: not SelectionMode.Single }:
                list.SelectAll();
                list.Focus();
                e.Handled = true;
                break;
            case Key.A when ctrl && !typing && saves is { CanSelectSaves: true }:
                saves.SelectAllSaves();
                e.Handled = true;
                break;
            case Key.F when ctrl && page is SetupViewModel { TabContent: CardsTabViewModel }:
                e.Handled = Descendants<MemoryCardsPanel>(PageHost).FirstOrDefault(panel => panel.IsVisible)?.FindSave() == true;
                break;
            case Key.F when ctrl && page is IFindsGames games:
                e.Handled = FindAGame(games);
                break;
            case Key.Escape when plain && !typing && list is { SelectedItems.Count: > 0 }:
                list.UnselectAll();
                e.Handled = true;
                break;
            case Key.Escape when plain && !typing && saves is { HasSelectedSaves: true }:
                saves.UnselectSaves();
                e.Handled = true;
                break;
            case Key.F5 when plain:
                e.Handled = ReadAgain(model, page);
                break;
            case Key.O when ctrl && page is InstallViewModel install:
                install.AddFilesCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F2 when plain && page is InstallViewModel { CanChangeTitle: true } queue:
                queue.ChangeTitleCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F2 when plain && page is InstalledGamesViewModel or DriveGamesViewModel:
            case Key.Enter when plain && page is InstalledGamesViewModel or DriveGamesViewModel && list is { IsKeyboardFocusWithin: true }:
                e.Handled = FocusTitle();
                break;
            case Key.S when ctrl && SaveOf(page) is { } save:
                save.Execute(null);
                e.Handled = true;
                break;
            case Key.Tab when (ctrl || ctrlShift) && page is SetupViewModel setup:
                setup.SwitchTab(back: ctrlShift);
                e.Handled = true;
                break;
            case Key.S when ctrl && page is SetupViewModel { HasRead: true, TabContent: OplTabViewModel opl }:
                opl.SaveCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.S when ctrl && page is SetupViewModel { HasRead: true, TabContent: MenuTabViewModel menu }:
                menu.SaveCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.S when ctrl && page is LogsViewModel { CanSave: true } logs:
                logs.SaveCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    /// <summary>Ctrl+S on Installed Games: its Save changes, of one game or of several; null while that is off.</summary>
    internal static ICommand? SaveOf(object? page) => page switch
    {
        InstalledGamesViewModel { CanSave: true } installed => installed.SaveEditCommand,
        InstalledGamesViewModel { Several.CanSave: true } installed => installed.Several.SaveCommand,
        DriveGamesViewModel { CanSave: true } drive => drive.SaveEditCommand,
        DriveGamesViewModel { Several.CanSave: true } drive => drive.Several.SaveCommand,
        _ => null,
    };

    // F5: Back up discs looks through its folder again; Installed Games and Artwork read the list from Loadout Bay again,
    // Apps the apps, and PS2 Setup the PS2's setup (asking first while a tab has changes not saved).
    private static bool ReadAgain(MainViewModel model, object? page)
    {
        switch (page)
        {
            case BackupViewModel backup:
                backup.RefreshList();
                return true;
            case ArtworkViewModel when model.Target.Drive is not null:
                model.DriveGames.ReadCommand.Execute(null);
                return true;
            case InstalledGamesViewModel or ArtworkViewModel when model.Installed.CanConnect:
                model.Installed.ConnectCommand.Execute(null);
                return true;
            case DriveGamesViewModel drive:
                drive.ReadCommand.Execute(null);
                return true;
            case AppsViewModel { IsIdle: true } apps:
                apps.RefreshCommand.Execute(null);
                return true;
            case SetupViewModel { IsIdle: true } setup:
                setup.ConnectCommand.Execute(null);
                return true;
            default:
                return false;
        }
    }

    private bool FocusTitle()
    {
        if (FindNamed<TextBox>(PageHost, "TitleBox") is not { IsVisible: true, IsEnabled: true } title)
        {
            return false;
        }

        title.Focus();
        title.SelectAll();
        return true;
    }

    private ListBox? PageList() =>
        Descendants<ListBox>(PageHost).FirstOrDefault(list => list.IsVisible && PageLists.Contains(AutomationProperties.GetName(list)));

    private static IEnumerable<T> Descendants<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var found in Descendants<T>(child))
            {
                yield return found;
            }
        }
    }

    // A list made again, as its page shows, may have its pick back from a binding before it could say so: it says so now.
    private void QueueList_Loaded(object sender, RoutedEventArgs e)
    {
        GameList_Loaded(sender, e);
        QueueList_OnSelectionChanged(sender, null!);
    }

    private void BackupList_Loaded(object sender, RoutedEventArgs e)
    {
        GameList_Loaded(sender, e);
        BackupList_OnSelectionChanged(sender, null!);
    }

    // The copies are gone about in, by the mouse or a key, so what the page warned of before is seen; Tab and Alt with a letter only pass by.
    private void BackupList_OnUsed(object sender, InputEventArgs e)
    {
        if (sender is ListView { DataContext: BackupViewModel backup }
            && e is not KeyEventArgs { Key: Key.Tab or Key.System or Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl })
        {
            backup.Seen();
        }
    }

    private void BackupList_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListView list && list.DataContext is BackupViewModel backup)
        {
            backup.SetPicked([.. list.SelectedItems.OfType<BackupRow>()]);
        }
    }

    private void GameList_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is ListView list)
        {
            GameColumnSort.Enable(list);

            // Once, however often the list is loaded; nothing keeps a list the page has let go of.
            list.PreviewMouseLeftButtonDown -= GameList_PreviewMouseLeftButtonDown;
            list.PreviewMouseLeftButtonDown += GameList_PreviewMouseLeftButtonDown;
        }
    }

    // A click on a list's empty space, under its rows, unselects everything, as in Explorer.
    private static void GameList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListView list)
        {
            return;
        }

        for (var at = e.OriginalSource as DependencyObject; at is not null && at != list;
             at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is ListViewItem or GridViewColumnHeader or ScrollBar)
            {
                return;
            }
        }

        list.UnselectAll();
    }
}
