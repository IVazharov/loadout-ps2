using Loadout.Bay;
using Loadout.Discs;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// Back up discs, with the real copier on its own thread and a disc drive of the tests': a copy goes on past what it can't read, an install that
/// follows it never waits for ever, and the page never stays at work once nothing runs.
/// </summary>
public sealed class BackupTests
{
    private const int Sectors = 1200;

    private readonly DriveTarget _x = TestApp.Drive("STICK", 0x1111);
    private readonly DriveTarget _y = TestApp.Drive("CARD", 0x2222);

    [Fact]
    public Task AWeakAreaWhileTheDiscsOwnInstallWaitsNeverStopsTheCopy() => Ui.Run(async () =>
    {
        // The cancel of the install that waits reached the pages on the copier's thread, and the copy ended with it.
        using var app = new TestApp(_x);
        await app.Pick(_x);
        using var game = await DrivesTests.Running(app, _x);
        app.Main.Backup.AlsoInstall = true;
        var weak = 0;
        app.Discs.Fails = (sector, count) => sector < 610 && sector + count > 600 && weak++ < 3;

        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => !app.Main.Backup.IsWorking && weak > 0);

        Assert.True(weak >= 3, app.Main.Backup.Status.Headline + " / " + app.Main.Backup.Status.Detail);
        Assert.StartsWith("Backed up", app.Main.Backup.Status.Headline, StringComparison.Ordinal);
        Assert.Empty(app.Unexpected);
        game.LetGo();

        // What follows the copy gave up; the finished copy goes in its place, to the same drive.
        await Ui.Until(() => !app.Main.Install.IsInstalling && !app.Main.Backup.IsInstalling);
        Assert.Equal(2, DrivesTests.Isos(_x).Length);
    });

    // The page reads the copy's map for its list whenever an install ends, F5 is pressed or the page is opened, and a scanner may read it any
    // time: the copy puts the next one in its place once that is done.
    [Fact]
    public Task ACopyGoesOnWhileItsMapIsBeingRead() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        FileStream? read = null;
        var weak = 0;
        app.Discs.Fails = (sector, count) =>
        {
            if (sector >= 610 || sector + count <= 600 || weak++ >= 3)
            {
                return false;
            }

            if (weak == 1)
            {
                // On the copier's thread, right before it saves its map after the failed read.
                read = new FileStream(Directory.EnumerateFiles(app.Folder, "*.map", SearchOption.AllDirectories).Single(), FileMode.Open, FileAccess.Read, FileShare.Read);
                _ = Task.Delay(200).ContinueWith(_ => read.Dispose(), TaskScheduler.Default);
            }

            return true;
        };

        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => !app.Main.Backup.IsWorking && weak > 0);

        Assert.NotNull(read);
        Assert.StartsWith("Backed up", app.Main.Backup.Status.Headline, StringComparison.Ordinal);
        Assert.Empty(app.Unexpected);
    });

    // Held for good, it is the other program the page speaks of, not the folder's permissions, which are as they should be.
    [Fact]
    public Task AStopThatCantSaveItsMapSaysThatAnotherProgramHasItOpen() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var hold = Hold(app);
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.CanPauseToClean && hold.IsHeld);
        using (new FileStream(Directory.EnumerateFiles(app.Folder, "*.map", SearchOption.AllDirectories).Single(), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            app.Main.Backup.StopCommand.Execute(null);
            hold.LetGo();
            await Ui.Until(() => !app.Main.Backup.IsWorking);
        }

        Assert.Equal(
            ("The backup stopped", "Another program has a file of this copy open. Close it. What was read is kept: Resume this disc goes on from there."),
            (app.Main.Backup.Status.Headline, app.Main.Backup.Status.Detail));
    });

    // Install's From a disc…: the page left while the copy runs, the disc is installed all the same. Its tick is for that way alone: the page
    // opened another way once nothing is copied, a plain backup installs nothing.
    [Fact]
    public Task ACopyBegunFromInstallIsInstalledThoughThePageIsLeft() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        app.Main.SelectedPage = app.Main.Pages[1];
        app.Main.FromADiscCommand.Execute(null);
        using var hold = Hold(app);
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld);
        app.Main.SelectedPage = app.Main.Pages[0];
        Assert.True(app.Main.Backup.AlsoInstall);
        hold.LetGo();
        await Ended(app);
        Assert.Single(DrivesTests.Isos(_x));

        app.Main.SelectedPage = app.Main.Pages[2];
        Assert.False(app.Main.Backup.AlsoInstall);
        await PutIn(app, "SLUS_200.02");
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ended(app);
        Assert.Equal(2, app.Main.Backup.Backups.Count);
        Assert.Single(DrivesTests.Isos(_x));

        // The person's own tick stays, for each disc.
        app.Main.Backup.AlsoInstall = true;
        app.Main.SelectedPage = app.Main.Pages[0];
        app.Main.SelectedPage = app.Main.Pages[2];
        await PutIn(app, "SLUS_200.03");
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ended(app);
        Assert.Equal(2, DrivesTests.Isos(_x).Length);
    });

    // Opened another way while the copy runs, to watch it: that disc is installed, and the tick goes with the end of its copy, so the next one isn't.
    [Fact]
    public Task TheTickEndsWithTheCopyWhereThePageWasOpenedAnotherWayMeanwhile() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        var page = app.Main.Backup;
        app.Main.FromADiscCommand.Execute(null);
        using (var hold = Hold(app))
        {
            await PutIn(app);
            page.BackUpCommand.Execute(null);
            await Ui.Until(() => hold.IsHeld);
            app.Main.SelectedPage = app.Main.Pages[0];
            app.Main.SelectedPage = app.Main.Pages[2];
            Assert.True(page.AlsoInstall);
            hold.LetGo();
            await Ended(app);
        }

        Assert.Equal((false, 1), (page.AlsoInstall, DrivesTests.Isos(_x).Length));
        await PutIn(app, "SLUS_200.02");
        page.BackUpCommand.Execute(null);
        await Ended(app);
        Assert.Equal((2, 1), (page.Backups.Count, DrivesTests.Isos(_x).Length));

        // Stopped, it ends too; From a disc… pressed again meanwhile keeps it for the next disc.
        await StoppedWith(again: false);
        await StoppedWith(again: true);

        async Task StoppedWith(bool again)
        {
            app.Main.FromADiscCommand.Execute(null);
            using var hold = Hold(app);
            await PutIn(app, "SLUS_200.03");
            page.BackUpCommand.Execute(null);
            await Ui.Until(() => page.CanPauseToClean && hold.IsHeld);
            app.Main.SelectedPage = app.Main.Pages[0];
            app.Main.SelectedPage = app.Main.Pages[2];
            if (again)
            {
                app.Main.SelectedPage = app.Main.Pages[1];
                app.Main.FromADiscCommand.Execute(null);
            }

            page.StopCommand.Execute(null);
            hold.LetGo();
            await Ended(app);
            Assert.Equal(("Stopped", again), (page.Status.Headline, page.AlsoInstall));
        }
    });

    // The disc out to be cleaned, and its copy checked: a look at another page takes the tick from neither, and the game is installed.
    [Fact]
    public Task TheTickStaysWhileTheDiscIsCleanedAndItsCopyChecked() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        var page = app.Main.Backup;
        var list = new TaskCompletionSource<HttpResponseMessage>();
        app.Net.Answers = _ => list.Task;
        app.Main.FromADiscCommand.Execute(null);
        using var hold = Hold(app);
        await PutIn(app);
        page.BackUpCommand.Execute(null);
        await Ui.Until(() => page.CanPauseToClean && hold.IsHeld);
        page.PauseToCleanCommand.Execute(null);
        hold.LetGo();
        await Ui.Until(() => app.Discs.Ejected == 1 && !app.Main.Install.IsInstalling && page.Status.Headline.StartsWith("Clean the disc", StringComparison.Ordinal));
        app.Main.SelectedPage = app.Main.Pages[0];
        app.Main.SelectedPage = app.Main.Pages[2];
        Assert.True(page.AlsoInstall);

        app.Discs.Put(null);
        await Look(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        var goesOn = Look(app);
        await Ui.Until(() => page.Status.Headline == "Checking the copy");
        app.Main.SelectedPage = app.Main.Pages[0];
        app.Main.SelectedPage = app.Main.Pages[2];
        Assert.True(page.AlsoInstall);
        list.SetResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
        await goesOn;
        await Ended(app);
        await Ui.Until(() => DrivesTests.Isos(_x).Length == 1);
        Assert.False(page.AlsoInstall);

        // Stopped while it waits for the disc: the tick goes then.
        app.Main.FromADiscCommand.Execute(null);
        using var second = Hold(app);
        await PutIn(app, "SLUS_200.02");
        page.BackUpCommand.Execute(null);
        await Ui.Until(() => page.CanPauseToClean && second.IsHeld);
        page.PauseToCleanCommand.Execute(null);
        second.LetGo();
        await Ui.Until(() => app.Discs.Ejected == 2 && page.Status.Kind != StatusKind.Busy);
        app.Main.SelectedPage = app.Main.Pages[0];
        app.Main.SelectedPage = app.Main.Pages[2];
        Assert.True(page.AlsoInstall);
        page.StopCommand.Execute(null);
        Assert.False(page.AlsoInstall);
    });

    // The page opened again while the copied disc still waits to be installed: the tick goes, that install doesn't.
    [Fact]
    public Task TheTicksEndStopsNoInstall() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        using var game = await DrivesTests.Running(app, _x);
        app.Main.FromADiscCommand.Execute(null);
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => !app.Main.Backup.IsWorking && app.Main.Backup.IsInstalling);
        app.Main.SelectedPage = app.Main.Pages[0];
        app.Main.SelectedPage = app.Main.Pages[2];
        Assert.False(app.Main.Backup.AlsoInstall);
        Assert.True(app.Main.Backup.IsInstalling);

        // What that install adds to the game stays in sight as long.
        Assert.False(app.Main.Backup.CanInstallBackup);
        Assert.True(app.Main.Backup.ShowsAdds);

        // Again From a disc…, and left without a copy: nor does that.
        app.Main.FromADiscCommand.Execute(null);
        Assert.True(app.Main.Backup.AlsoInstall);
        app.Main.SelectedPage = app.Main.Pages[0];
        Assert.False(app.Main.Backup.AlsoInstall);
        game.LetGo();
        await Ended(app);
        Assert.Equal(2, DrivesTests.Isos(_x).Length);
    });

    // Pressed while a plain backup runs: that disc isn't installed, as nobody asked for it.
    [Fact]
    public Task FromADiscDuringAPlainBackupLeavesItPlain() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        using var hold = Hold(app);
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld);
        app.Main.SelectedPage = app.Main.Pages[1];
        app.Main.FromADiscCommand.Execute(null);
        Assert.False(app.Main.Backup.AlsoInstall);
        hold.LetGo();
        await Ended(app);
        Assert.Empty(DrivesTests.Isos(_x));
    });

    // A disc that is backed up already needs no second copy to be installed.
    [Fact]
    public Task FromADiscWithADiscBackedUpAlreadyLeadsToItsCopy() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        app.Backup("SLUS_200.01", "Earlier", TestApp.Disc("SLUS_200.01", Sectors));
        var page = app.Main.Backup;
        page.RefreshList();
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        await Look(app);
        await Ui.Until(() => page.CanBackUpAgain);
        Assert.Equal("The copy, Earlier, isn't checked against Redump yet. Back up again makes another copy, beside it or in its place.", page.Status.Detail);
        app.Main.FromADiscCommand.Execute(null);
        Assert.Equal("The copy, Earlier, isn't checked against Redump yet. Select its copy below, then Install to " + _x.Letter + ".", page.Status.Detail);
        app.Main.SelectedPage = app.Main.Pages[0];
        app.Main.SelectedPage = app.Main.Pages[2];
        Assert.EndsWith("Back up again makes another copy, beside it or in its place.", page.Status.Detail, StringComparison.Ordinal);
    });

    [Fact]
    public Task StopStopsWhileTheDiscsOwnInstallWaits() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        using var game = await DrivesTests.Running(app, _x);
        app.Main.Backup.AlsoInstall = true;
        using var hold = Hold(app);

        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.CanPauseToClean && hold.IsHeld);
        app.Main.Backup.StopCommand.Execute(null);
        hold.LetGo();
        await Ui.Until(() => !app.Main.Backup.IsWorking);

        Assert.Equal("Stopped", app.Main.Backup.Status.Headline);
        Assert.Equal(0, app.Discs.Ejected);
        await Ui.Until(() => !app.Main.Backup.IsInstalling);
        Assert.True(app.Main.Install.IsInstalling);
        game.LetGo();
        await Ui.Until(() => !app.Main.Install.IsInstalling);
    });

    [Fact]
    public Task APauseToCleanWhoseCopyEndedOtherwiseIsNotTheNextStops() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using (var first = Hold(app, thenFails: true))
        {
            await PutIn(app);
            app.Main.Backup.BackUpCommand.Execute(null);
            await Ui.Until(() => app.Main.Backup.CanPauseToClean && first.IsHeld);
            app.Main.Backup.PauseToCleanCommand.Execute(null);
            first.LetGo();
            await Ui.Until(() => !app.Main.Backup.IsWorking);
            Assert.Equal("The backup stopped", app.Main.Backup.Status.Headline);
        }

        // The next copy is stopped for good: nothing waits for a cleaned disc, and its drive stays closed.
        using var hold = Hold(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.CanPauseToClean && hold.IsHeld);
        app.Main.Backup.StopCommand.Execute(null);
        hold.LetGo();
        await Ui.Until(() => app.Main.Backup.Status.Kind != StatusKind.Busy);

        Assert.Equal("Stopped", app.Main.Backup.Status.Headline);
        Assert.False(app.Main.Backup.IsWorking);
        Assert.Equal(0, app.Discs.Ejected);
    });

    [Fact]
    public Task APauseToCleanWaitsForTheSameDiscAndItsCopyGoesOnToTheEnd() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var hold = Hold(app);
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.CanPauseToClean && hold.IsHeld);
        app.Main.Backup.PauseToCleanCommand.Execute(null);
        hold.LetGo();
        await Ui.Until(() => app.Discs.Ejected == 1);
        Assert.Equal("Clean the disc, then put it back", app.Main.Backup.Status.Headline);
        Assert.True(app.Main.Backup.IsWorking);

        // The tray out, then another disc: the copy goes on with neither.
        app.Discs.Put(null);
        await Look(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.02", Sectors));
        await Look(app);
        await Ui.Until(() => app.Main.Backup.Status.Headline == "This is another disc");
        Assert.True(app.Main.Backup.IsWorking);

        // The same disc: what was read before the pause isn't read again.
        var again = new System.Collections.Concurrent.ConcurrentQueue<long>();
        app.Discs.Reading = again.Enqueue;
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        await Look(app);
        await Ui.Until(() => !app.Main.Backup.IsWorking);

        Assert.DoesNotContain(again, sector => sector is > 100 and < 400);
        Assert.Contains(again, sector => sector > 600);
        Assert.StartsWith("Backed up", app.Main.Backup.Status.Headline, StringComparison.Ordinal);
        Assert.Equal(TestApp.Disc("SLUS_200.01", Sectors), File.ReadAllBytes(Assert.Single(Directory.GetFiles(app.Made("Backups"), "*.iso"))));
    });

    [Fact]
    public Task StopWhileWaitingForTheCleanedDiscEndsTheBackup() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var hold = Hold(app);
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.CanPauseToClean && hold.IsHeld);
        app.Main.Backup.PauseToCleanCommand.Execute(null);
        hold.LetGo();
        await Ui.Until(() => app.Discs.Ejected == 1 && app.Main.Backup.Status.Kind != StatusKind.Busy);
        Assert.Contains("waiting for a cleaned disc", app.Main.UpdateWaits(), StringComparison.Ordinal);

        app.Main.Backup.StopCommand.Execute(null);
        Assert.Equal("Stopped", app.Main.Backup.Status.Headline);
        Assert.False(app.Main.Backup.IsWorking);
        Assert.Null(app.Main.UpdateWaits());
        Assert.Null(app.Main.CloseWarning());

        // The disc put back starts nothing by itself; its button goes on with the copy.
        app.Discs.Put(null);
        await Look(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        await Look(app);
        await Ui.Until(() => app.Main.Backup.CanBackUp);
        Assert.False(app.Main.Backup.IsWorking);
        Assert.Equal("_Resume this disc", app.Main.Backup.BackUpLabel);
    });

    [Fact]
    public Task ACopyThatGoesOnAfterCleaningIsInstalledWhereItWasToGo() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        await app.Pick(_x);
        app.Main.Backup.AlsoInstall = true;
        using var hold = Hold(app);
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.CanPauseToClean && hold.IsHeld);
        app.Main.Backup.PauseToCleanCommand.Execute(null);
        hold.LetGo();
        await Ui.Until(() => app.Discs.Ejected == 1 && !app.Main.Install.IsInstalling);
        await app.Pick(_y, meanwhile: true);

        app.Discs.Put(null);
        await Look(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        await Look(app);
        await Ui.Until(() => !app.Main.Backup.IsWorking && !app.Main.Backup.IsInstalling && !app.Main.Install.IsInstalling && DrivesTests.Isos(_x).Concat(DrivesTests.Isos(_y)).Any());

        Assert.Empty(DrivesTests.Isos(_y));
        Assert.Equal(TestApp.Disc("SLUS_200.01", Sectors), File.ReadAllBytes(Assert.Single(DrivesTests.Isos(_x))));
    });

    [Fact]
    public Task ACopyRenamedWhileItsOwnInstallWaitsIsInstalledAllTheSame() => Ui.Run(async () =>
    {
        // The copy is whole before its install's turn comes, and takes Redump's name meanwhile.
        using var app = new TestApp(_x);
        var disc = TestApp.Disc("SLUS_200.01", Sectors);
        app.RedumpLists(disc);
        await app.Pick(_x);
        using var game = await DrivesTests.Running(app, _x);
        app.Main.Backup.AlsoInstall = true;
        using var hold = Hold(app);
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld);
        var began = Assert.Single(Directory.GetFiles(app.Made("Backups"), "*.iso"));
        hold.LetGo();
        await Ui.Until(() => !app.Main.Backup.IsWorking);
        Assert.Equal(DiscBackupResult.MatchesRedump, Assert.Single(app.Main.Backup.Backups).Result);
        Assert.False(File.Exists(began), "The copy kept its name, so this test shows nothing.");

        game.LetGo();
        await Ui.Until(() => !app.Main.Install.IsInstalling && !app.Main.Backup.IsInstalling);
        Assert.Equal(2, DrivesTests.Isos(_x).Length);
        Assert.Contains(DrivesTests.Isos(_x), file => File.ReadAllBytes(file).AsSpan().SequenceEqual(disc));
        Assert.DoesNotContain("wasn't installed", app.Main.Backup.Status.Headline, StringComparison.Ordinal);
    });

    // More ▾ holds what is needed now and then: a copy's report, and the two conversions.
    [Fact]
    public Task MoreIsOffOnlyWhileNothingInItCanBeUsed() => Ui.Run(() =>
    {
        using var app = new TestApp();
        app.Backup("SLUS_200.01", "First");
        app.Backup("SLUS_200.02", "Second");
        app.Backup("SLUS_200.03", "Third", half: true);
        app.Backup("SLUS_200.04", "Fourth", half: true);
        var page = app.Main.Backup;
        page.RefreshList();
        var told = new List<string?>();
        page.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        (bool Report, bool Chd, bool Image, bool More, string? Tip) With(params string[] names)
        {
            told.Clear();
            page.SetPicked([.. page.Backups.Where(row => names.Contains(row.Name))]);
            Assert.Contains(nameof(page.HasMore), told);
            Assert.Contains(nameof(page.MoreTip), told);
            return (page.CanSaveReport, page.CanConvertToChd, page.CanConvertToImage, page.HasMore, page.MoreTip);
        }

        Assert.Equal((false, false, false, false, "Select a copy in the list first."), With());
        Assert.Equal((true, true, false, true, null), With("First"));
        Assert.Equal((true, false, false, true, null), With("Third"));
        Assert.Equal((false, true, false, true, null), With("First", "Second"));
        Assert.Equal((false, false, false, false, "A report is of one copy, and none of these can be converted now."), With("Third", "Fourth"));
    });

    [Fact]
    public Task AFolderDialogStartsOnlyInAFolderThatIsThereAndAsksNoServer() => Ui.Run(() =>
    {
        // WPF's dialogs don't open at all on a server's folder that can't be reached, and asking for it holds the window for half a minute.
        var documents = UserFolders.DocumentsForTests!;
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with { BackupFolder = "", SavesFolder = Path.Combine(before.Folder, "No saves yet") }));
        app.Backup("SLUS_200.02", "Second");
        File.WriteAllText(new DiscBackupFiles(app.Made("Backups"), "Second").Report, "Read whole.");
        var starts = new List<string>();
        app.Main.Settings.ShowDialog = dialog =>
        {
            starts.Add(dialog.InitialDirectory ?? "");
            return false;
        };
        app.Main.Backup.ShowDialog = dialog =>
        {
            starts.Add(dialog.InitialDirectory ?? "");
            return false;
        };

        // A folder with a file in its way is as one on a drive that isn't there: it can't be made either.
        var way = Path.Combine(app.Folder, "way");
        File.WriteAllText(way, "");
        void Ask(string named)
        {
            UserFolders.DocumentsForTests = named;
            starts.Clear();
            app.Main.Settings.ChangeBackupFolderCommand.Execute(null);
            app.Main.Backup.SaveReportCommand.Execute(null);
            app.Main.Settings.ChangeSavesFolderCommand.Execute(null);
        }

        try
        {
            Private.Call(app.Main.Settings, "ChooseBackupFolder");
            Assert.Equal([SettingsViewModel.SuggestedBackupFolder], starts);
            Assert.True(app.Main.Settings.SetBackupFolder(app.Made("Backups")));
            app.Main.Backup.RefreshList();
            app.Main.Backup.SetPicked([.. app.Main.Backup.Backups]);
            Assert.True(app.Main.Settings.CanChangeSavesFolder);
            Assert.False(Directory.Exists(app.Main.Settings.SavesFolder));
            Ask(documents);
            Assert.Equal([app.Made("Backups"), documents, documents], starts);
            Ask(Path.Combine(way, "Documents"));
            Assert.Equal([app.Made("Backups"), "", ""], starts);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Ask(@"\\127.0.0.1\loadout-no-such-share\Documents");
            Assert.Equal([app.Made("Backups"), "", ""], starts);
            Assert.Equal("", DialogFolder.Of(Path.Combine(way, "Gone"), UserFolders.Documents));

            // Windows then starts where the last dialog was, which is nearer to that server than any other folder.
            Assert.Equal("", DialogFolder.Of(UserFolders.Documents, app.Folder));
            Assert.Equal(app.Folder, DialogFolder.Of(Path.Combine(way, "Gone"), app.Folder));
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "A server was asked.");
        }
        finally
        {
            UserFolders.DocumentsForTests = documents;
        }
    });

    [Fact]
    public Task ClosingStopsADiscCopyAndTheNextLoadoutGoesOnFromThere() => Ui.Run(async () =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(Ui.Folder, "drives", "Backups")).FullName;
        void Into(TestApp before) => before.SettingsStore.Save(before.SettingsStore.Load() with { BackupFolder = folder });
        var closed = false;
        var after = 0;
        using (var app = new TestApp(Into))
        {
            using var go = new ManualResetEventSlim();
            var held = false;
            app.Discs.Reading = sector =>
            {
                after += closed ? 1 : 0;
                if (sector > 500)
                {
                    held = true;
                    go.Wait(TimeSpan.FromSeconds(20));
                }
            };
            await PutIn(app);
            app.Main.Backup.BackUpCommand.Execute(null);
            await Ui.Until(() => held);

            // The read under way ends a moment after the window began to close.
            _ = Task.Delay(300).ContinueWith(_ => go.Set(), TaskScheduler.Default);
            app.Main.Dispose();
            closed = true;
            Assert.True(go.IsSet, "The window was gone before the copy had saved how far it is.");
            await Task.Delay(500);
        }

        Assert.Equal(0, after);
        var map = DiscCopyMap.Load(Assert.Single(Directory.GetFiles(folder, "*.map")));
        Assert.InRange(map.ReadSectors, 400, Sectors);
        Assert.False(map.IsComplete);

        using var next = new TestApp(Into);
        var again = new System.Collections.Concurrent.ConcurrentQueue<long>();
        next.Discs.Reading = again.Enqueue;
        await PutIn(next);
        Assert.Equal("_Resume this disc", next.Main.Backup.BackUpLabel);
        next.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => !again.IsEmpty && !next.Main.Backup.IsWorking);
        Assert.DoesNotContain(again, sector => sector is > 100 and < 400);
        Assert.Equal(TestApp.Disc("SLUS_200.01", Sectors), File.ReadAllBytes(Assert.Single(Directory.GetFiles(folder, "*.iso"))));
    });

    [Fact]
    public Task ReplaceKeepsACopyThatMatchesRedumpBesideOneThatDoesnt() => Ui.Run(async () =>
    {
        using var app = new TestApp { Choose = _ => 1 };
        var good = TestApp.Disc("SLUS_200.01", Sectors);
        await BackUpAgain(app, good, read: Flawed(good), listed: good);

        Assert.Contains("both are kept", app.Main.Backup.Status.Detail, StringComparison.Ordinal);
        Assert.Empty(app.Recycled);
        Assert.Equal(good, File.ReadAllBytes(Path.Combine(app.Made("Backups"), "Earlier.iso")));
        Assert.Equal(2, Directory.GetFiles(app.Made("Backups"), "*.iso").Length);
    });

    [Fact]
    public Task ReplaceTakesTheEarlierCopyAwayOnlyOnceTheNewOneIsWhole() => Ui.Run(async () =>
    {
        // The earlier copy has the read error; the new one matches.
        using var app = new TestApp { Choose = _ => 1 };
        var good = TestApp.Disc("SLUS_200.01", Sectors);
        await BackUpAgain(app, Flawed(good), read: good, listed: good, meanwhile: () =>
        {
            Assert.Empty(app.Recycled);
            Assert.True(File.Exists(Path.Combine(app.Made("Backups"), "Earlier.iso")));
        });

        Assert.Contains("Earlier.iso", app.Recycled);
        Assert.Equal("Earlier.iso", Path.GetFileName(Assert.Single(Directory.GetFiles(app.Made("Backups"), "*.iso"))));
        Assert.Equal(good, File.ReadAllBytes(Path.Combine(app.Made("Backups"), "Earlier.iso")));
        Assert.Equal(DiscBackupResult.MatchesRedump, Assert.Single(app.Main.Backup.Backups).Result);
    });

    [Fact]
    public Task ACopyThatFailsEndsTheInstallThatFollowsItAndThePagesWork() => Ui.Run(async () =>
    {
        // An error of a kind the page has no words for, from the copier's own thread.
        using var app = new TestApp(_x);
        await app.Pick(_x);
        app.Main.Backup.AlsoInstall = true;
        app.Discs.Reading = sector =>
        {
            if (sector > 600)
            {
                throw new NotSupportedException("A drive like no other.");
            }
        };

        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.Status.Kind == StatusKind.Error);

        Assert.Equal("The backup stopped", app.Main.Backup.Status.Headline);
        Assert.False(app.Main.Backup.IsWorking);
        await Ui.Until(() => !app.Main.Backup.IsInstalling && !app.Main.Install.IsInstalling);
        Assert.Null(app.Main.UpdateWaits());
        Assert.Null(app.Main.CloseWarning());

        // That stays the news where there is no copy to list, as when it stopped before its map.
        Directory.GetFiles(app.Made("Backups")).ToList().ForEach(File.Delete);
        app.Main.Backup.RefreshList();
        Assert.Empty(app.Main.Backup.Backups);
        Assert.Equal("The backup stopped", app.Main.Backup.Status.Headline);
    });

    [Fact]
    public Task ACheckThatFailsLeavesNoPageAtWorkWhoeverStartedTheBackup() => Ui.Run(async () =>
    {
        // Keep going starts it from the look at the drive, which nobody waits for: an error there was lost, and no update went through again.
        using var app = new TestApp();
        app.Main.Backup.KeepGoing = true;
        var locked = new List<IDisposable>();
        app.Discs.Reading = sector =>
        {
            if (sector > 600 && locked.Count == 0)
            {
                // The hashes can't be written: their place is taken by a folder.
                foreach (var map in Directory.GetFiles(app.Made("Backups"), "*.map"))
                {
                    var files = new DiscBackupFiles(app.Made("Backups"), Path.GetFileNameWithoutExtension(map));
                    Directory.CreateDirectory(files.Hashes);
                    locked.Add(new MemoryStream());
                }
            }
        };

        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        await Look(app);
        await Ui.Until(() => app.Main.Backup.Status.Kind == StatusKind.Error);

        Assert.False(app.Main.Backup.IsWorking);
        Assert.Null(app.Main.UpdateWaits());
    });

    [Fact]
    public Task WhileACopyIsCheckedItIsNeitherDeletedNorForgotten() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Confirm = _ => true;
        var asked = new TaskCompletionSource<HttpResponseMessage>();

        // Redump's list is asked for as the check begins, and doesn't come yet.
        app.Net.Answers = _ => asked.Task;
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.Status.Headline == "Checking the copy");
        app.Main.Backup.RefreshList();
        app.Main.Backup.SetPicked([.. app.Main.Backup.Backups]);
        app.Main.Backup.DeleteCommand.Execute(null);

        Assert.Contains("is being checked", app.Main.Backup.Status.Headline, StringComparison.Ordinal);
        Assert.Contains("is being checked", app.Main.CloseWarning()?.Body, StringComparison.Ordinal);
        Assert.NotNull(app.Main.UpdateWaits());
        Assert.Single(Directory.GetFiles(app.Made("Backups"), "*.iso"));
        asked.SetException(new HttpRequestException("None."));
        await Ui.Until(() => !app.Main.Backup.IsWorking);
        Assert.Single(app.Main.Backup.Backups);
    });

    [Fact]
    public Task ADiscIsInstalledWhereThePickerPointedAsItsCopyBegan() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        await app.Pick(_x);
        app.Main.Backup.AlsoInstall = true;

        // A bad spot early, which reads later: the install that follows the copy gives up, and the finished copy is installed.
        var bad = 0;
        app.Discs.Fails = (sector, count) => sector <= 100 && sector + count > 100 && bad++ < 1;
        using var hold = Hold(app);
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld && !app.Main.Backup.IsInstalling);
        await app.Pick(_y, meanwhile: true);
        hold.LetGo();
        await Ui.Until(() => !app.Main.Backup.IsWorking && !app.Main.Backup.IsInstalling && !app.Main.Install.IsInstalling && DrivesTests.Isos(_x).Length > 0);

        Assert.Single(DrivesTests.Isos(_x));
        Assert.Empty(DrivesTests.Isos(_y));
    });

    [Fact]
    public Task ADriveStaysInWhileCopiesAreMadeOrCompressedOnIt() => Ui.Run(async () =>
    {
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with
        {
            BackupFolder = Path.Combine(_x.Root, "Backups"),
            BackupFormats = new BackupFormats(DvdAsChd: true),
        }), _x, _y);
        Directory.CreateDirectory(Path.Combine(_x.Root, "Backups"));
        await app.Settled();
        using var hold = Hold(app);
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld);
        Assert.False(app.Main.Target.Eject!.CanEjectDrive(_x));
        Assert.True(app.Main.Target.Eject.CanEjectDrive(_y));

        // The copy is done and checked, and its chd is made: something writes there still, until that is over.
        var compressing = false;
        app.Main.Backup.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BackupViewModel.Writes) && !app.Main.Backup.IsWorking && app.Main.Backup.Writes.Count > 0)
            {
                compressing = true;
                Assert.False(app.Main.Target.Eject.CanEjectDrive(_x));
                Assert.Contains("compressing", app.Main.UpdateWaits(), StringComparison.Ordinal);
            }
        };
        hold.LetGo();
        await Ui.Until(() => compressing && app.Main.Backup.Writes.Count == 0 && !app.Main.Backup.IsWorking);
        Assert.True(app.Main.Target.Eject.CanEjectDrive(_x));
    });

    // A copy is one file: no room on a FAT32 drive helps one over 4 GB, and "is full" was said of an empty drive. The try of the size tells nothing (null) where
    // the drive has too little room for it, and making room there wouldn't help either.
    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public Task ACopyOver4GbIsntStartedInAFolderOnAFat32Drive(bool? takes) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Main.Backup.FileSystemOf = _ => "FAT32";
        app.Main.Backup.TakesOver4Gb = _ => takes;
        app.Discs.SaysSectors = 4_509_715_660 / 2048;
        await PutIn(app);

        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Idle();

        var said = Assert.Single(app.Questions);
        Assert.Equal(("This copy is too large for a FAT32 drive", "", "OK"), (said.Title, said.ConfirmLabel, said.CancelLabel));
        Assert.Contains("is one file of 4.20 GB, and the backup folder, " + app.Made("Backups") + ", is on a FAT32 drive, which holds no file of 4 GB or more. Choose a folder on another drive in Settings", said.Body, StringComparison.Ordinal);
        Assert.False(app.Main.Backup.IsWorking);
        Assert.Empty(Directory.GetFiles(app.Made("Backups")));
        Assert.Contains(app.Log.Recent, line => line.Contains("FAT32", StringComparison.Ordinal));

        // One byte more than FAT32 holds is too much, and a sector less isn't.
        app.Questions.Clear();
        app.Discs.SaysSectors = 2_097_152;
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Idle();
        Assert.Single(app.Questions);
        app.Discs.SaysSectors = 2_097_151;
        app.Questions.Clear();
        await PutIn(app);
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.IsWorking || app.Main.Backup.Status.Kind == StatusKind.Error);
        await Ended(app);
        Assert.Empty(app.Questions);
    });

    // Where Windows didn't say how the drive is formatted before, it is said as the copy stops; a drive that is full is still said to be full.
    [Theory]
    [InlineData("FAT32", 0x70, true)]
    [InlineData("FAT32", 0xDF, true)]
    [InlineData("NTFS", 0x70, false)]
    public Task ACopyThatStopsOnAFat32DriveSaysThatItIsNotFull(string fileSystem, int error, bool tooLarge) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        string? now = null;
        app.Main.Backup.FileSystemOf = _ => now;
        app.Main.Backup.TakesOver4Gb = _ => false;
        app.Discs.SaysSectors = 4_509_715_660 / 2048;
        app.Discs.Reading = sector =>
        {
            now = fileSystem;
            throw new IOException("Said by Windows.", unchecked((int)0x80070000) | error);
        };
        await PutIn(app);

        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.Status.Kind == StatusKind.Error);

        var why = app.Main.Backup.Status.Detail;
        Assert.Equal(tooLarge, why.Contains("is on a FAT32 drive, which holds no file of 4 GB or more", StringComparison.Ordinal));
        Assert.Equal(!tooLarge, why.Contains("is full. Make room on it", StringComparison.Ordinal));
        Assert.Equal(!tooLarge, why.Contains("Resume this disc", StringComparison.Ordinal));
    });

    // A drive for a cloud's files, as Google Drive's, says that it is FAT32 and takes any size: the size is tried on an empty file there, by the app's own
    // way here, and the copy starts. One that stops for room then is told of the room; of both where the try told nothing, as with no room for it.
    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public Task ADriveThatOnlySaysItIsFat32TakesACopyOver4Gb(bool? then) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var folder = app.Made("Backups");
        app.Main.Backup.FileSystemOf = _ => "FAT32";
        app.Discs.SaysSectors = 4_509_715_660 / 2048;
        app.Discs.Reading = _ =>
        {
            app.Main.Backup.TakesOver4Gb = _ => then;
            throw new IOException("Said by Windows.", unchecked((int)0x80070070));
        };
        await PutIn(app);

        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Questions.Count > 0 || app.Main.Backup.Status.Kind == StatusKind.Error);

        Assert.Empty(app.Questions);
        Assert.StartsWith(
            "The drive of the backup folder, " + folder + (then is true ? ", is full. Make room on it" : ", is full, or it is FAT32, which holds no file of 4 GB or more."),
            app.Main.Backup.Status.Detail,
            StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    });

    // A server says NTFS of a FAT32 stick too, so nobody knows: a copy over 4 GB that gets no more room says both, and one FAT32 holds only the first.
    [Theory]
    [InlineData(4_509_715_660, true)]
    [InlineData(4_294_965_248, false)]
    public Task ACopyThatGetsNoMoreRoomOnADriveNobodyKnowsSaysBothCauses(long bytes, bool both) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Main.Backup.FileSystemOf = _ => null;
        app.Discs.SaysSectors = bytes / 2048;
        app.Discs.Reading = _ => throw new IOException("Said by Windows.", unchecked((int)0x80070070));
        await PutIn(app);

        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.Status.Kind == StatusKind.Error);

        var folder = "The drive of the backup folder, " + app.Made("Backups") + ", is full";
        Assert.Equal(
            both
                ? folder + ", or it is FAT32, which holds no file of 4 GB or more. If it has room, choose a folder on another drive in Settings: Change… beside Disc copies. If not, make room: Resume this disc goes on from there."
                : folder + ". Make room on it, or choose another folder in Settings. What was read is kept: Resume this disc goes on from there.",
            app.Main.Backup.Status.Detail);
    });

    [Fact]
    public Task HowTheBackupFoldersDriveIsFormattedIsAskedOfWindows() => Ui.Run(() =>
    {
        using var app = new TestApp();
        var folder = app.Made("Backups");
        Assert.Equal(new DriveInfo(Path.GetPathRoot(folder)!).DriveFormat, app.Main.Backup.FileSystemOf(folder));
        return Task.CompletedTask;
    });

    // An ISO made from a CHD is one file like a copy: it was begun, and "There was not enough room" said of an empty drive after 4 GB.
    [Fact]
    public Task ACopyOver4GbIsntConvertedToAnIsoOnAFat32Drive() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await KeptAsChds(app, "Large", "Small");
        SaysItHas(app, "Large", 4_509_715_660 / 2048);
        var page = app.Main.Backup;
        page.FileSystemOf = _ => "FAT32";
        page.TakesOver4Gb = _ => false;
        page.RefreshList();
        page.SetPicked([.. page.Backups.Where(row => row.Name == "Large")]);
        page.ConvertToImageCommand.Execute(null);
        await Ui.Idle();

        var said = Assert.Single(app.Questions);
        Assert.Equal(("The ISO would be too large for a FAT32 drive", "", "OK"), (said.Title, said.ConfirmLabel, said.CancelLabel));
        Assert.Equal(
            "The ISO of Large would be one file of 4.20 GB, and the backup folder, " + app.Made("Backups") + ", is on a FAT32 drive, which holds no file of 4 GB or more."
            + " To convert it, move its files to a folder on another drive, then choose that folder in Settings: Change… beside Disc copies.",
            said.Body);
        Assert.Empty(page.Writes);
        Assert.Null(page.Backups.Single(row => row.Name == "Large").Activity);

        // With others picked it is left out, by name.
        app.Questions.Clear();
        app.Confirm = _ => true;
        page.SetPicked([.. page.Backups]);
        page.ConvertToImageCommand.Execute(null);
        await Ui.Until(() => page.Writes.Count == 0 && page.Status.Headline == "Converted Small");
        var asked = Assert.Single(app.Questions);
        Assert.Equal("Convert 1 copy to ISO/BIN?", asked.Title);
        Assert.Equal(["Large: 4 GB or more as an ISO, which a FAT32 drive can't hold"], asked.Items);
        Assert.Equal(["Small.iso"], Directory.GetFiles(app.Made("Backups"), "*.iso").Select(Path.GetFileName));
    });

    // The same on a drive that only says it is FAT32: it is converted, and the drive was tried once for them all.
    [Fact]
    public Task ACopyOver4GbIsConvertedToAnIsoOnADriveThatOnlySaysItIsFat32() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await KeptAsChds(app, "Large", "Larger");
        SaysItHas(app, "Large", 4_509_715_660 / 2048);
        SaysItHas(app, "Larger", 4_609_715_660 / 2048);
        var page = app.Main.Backup;
        var tries = new List<string>();
        page.FileSystemOf = _ => "FAT32";
        page.TakesOver4Gb = folder =>
        {
            // Each conversion asks again as it begins, off the window's thread: on one of the pool's, which may have a dispatcher too, once a
            // picture was made on it.
            if (Ui.IsHere)
            {
                tries.Add(folder);
            }

            return true;
        };
        page.RefreshList();
        page.SetPicked([.. page.Backups]);
        page.ConvertToImageCommand.Execute(null);

        Assert.Equal([app.Made("Backups")], tries);
        Assert.Empty(app.Questions);
        Assert.Equal(2, page.Writes.Count);
        await Ui.Until(() => page.Writes.Count == 0);
    });

    // One left to convert when Loadout closed starts by itself: it says the same before 4 GB of it are written.
    [Fact]
    public Task AConversionOnAFat32DriveEndsBeforeItWrites() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await KeptAsChds(app, "Large");
        SaysItHas(app, "Large", 4_509_715_660 / 2048);
        var page = app.Main.Backup;
        page.FileSystemOf = _ => page.Writes.Count == 0 ? null : "FAT32";
        page.TakesOver4Gb = _ => false;
        page.RefreshList();
        page.SetPicked([.. page.Backups]);
        page.ConvertToImageCommand.Execute(null);
        await Ui.Until(() => page.Writes.Count == 0);

        Assert.Equal(
            ("Large wasn't converted", "Its ISO would be one file of 4.20 GB, and its drive is FAT32, which holds no file of 4 GB or more, so it is kept as a CHD."),
            (page.Status.Headline, page.Status.Detail));
        Assert.Empty(Directory.GetFiles(app.Made("Backups"), "*.iso*"));
    });

    // The row says "Compressed; waits for the install", and Delete… and "Close Loadout?" that it "is being compressed", for a few minutes.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task DeleteAndCloseSayThatACopyOnlyWaitsForItsInstall(bool goesOn) => Ui.Run(async () =>
    {
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with { ResumeConversions = goesOn }), _x);
        app.Backup("SLUS_200.01", "Earlier");
        app.Backup("SLUS_200.02", "Later");
        await app.Pick(_x);
        using var game = await DrivesTests.Running(app, _x);
        var page = app.Main.Backup;
        void Pick(string name) => page.SetPicked([page.Backups.Single(row => row.Name == name)]);
        page.RefreshList();
        Pick("Earlier");
        page.InstallBackupCommand.Execute(null);
        page.ConvertToChdCommand.Execute(null);
        await Ui.Until(() => page.Backups.Single(row => row.Name == "Earlier").Activity == "Compressed; waits for the install");

        Pick("Earlier");
        page.DeleteCommand.Execute(null);
        Assert.Equal(
            ("Earlier waits for an install", "It is compressed already, and can be deleted once that install is done."),
            (page.Status.Headline, page.Status.Detail));
        Assert.Contains(
            "Earlier is compressed and waits for an install to end. Closing keeps its ISO too until " + (goesOn ? "next time." : "you convert it again."),
            app.Main.CloseWarning()?.Body,
            StringComparison.Ordinal);
        Assert.Contains("waiting for an install to be done with Earlier", app.Main.UpdateWaits(), StringComparison.Ordinal);
        Assert.DoesNotContain("compressing", app.Main.UpdateWaits(), StringComparison.Ordinal);

        Pick("Later");
        page.ConvertToChdCommand.Execute(null);
        Assert.Contains(
            "Earlier is compressed and waits for an install to end, and 1 more copy waits. Closing stops them"
                + (goesOn ? ", and they go on next time." : "; the copies stay as they are until you convert them."),
            app.Main.CloseWarning()?.Body,
            StringComparison.Ordinal);
        Assert.Empty(app.Questions);
        game.LetGo();
        await Ended(app);
        await Ui.Until(() => page.Writes.Count == 0);
    });

    // Copies kept as CHD, each of a small disc.
    private static async Task KeptAsChds(TestApp app, params string[] names)
    {
        foreach (var (at, name) in names.Index())
        {
            app.Backup("SLUS_200.0" + (at + 1), name);
        }

        app.Main.Backup.RefreshList();
        app.Main.Backup.SetPicked([.. app.Main.Backup.Backups]);
        app.Main.Backup.ConvertToChdCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.Writes.Count == 0);
        await Ui.Idle();
        Assert.All(app.Main.Backup.Backups, row => Assert.Equal(DiscBackupFormat.Chd, row.Backup.Format));
    }

    // The map of a copy says that its disc has so many sectors, as a large one's does.
    private static void SaysItHas(TestApp app, string name, long sectors)
    {
        var files = new DiscBackupFiles(app.Made("Backups"), name);
        var map = DiscCopyMap.New(sectors, DiscCopyMap.Load(files.Map).Identity);
        map.Mark(0, sectors, DiscSectorState.ReadNormally);
        map.Save(files.Map);
    }

    // The disk test's R6: the earlier copy's row said "Compressed; waits for the install", and the news that it "is still being compressed".
    [Fact]
    public Task ReplaceSaysThatTheEarlierCopyOnlyWaitsForItsInstall() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x) { Choose = _ => 1 };
        var disc = TestApp.Disc("SLUS_200.01", Sectors);
        app.RedumpLists(disc);
        app.Backup("SLUS_200.01", "Earlier", disc);
        await app.Pick(_x);
        using var game = await DrivesTests.Running(app, _x);
        app.Main.Backup.RefreshList();
        app.Main.Backup.SetPicked([.. app.Main.Backup.Backups]);
        app.Main.Backup.InstallBackupCommand.Execute(null);
        app.Main.Backup.ConvertToChdCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.Backups.Single().Activity == "Compressed; waits for the install");

        app.Discs.Put(disc);
        await Look(app);
        await Ui.Until(() => app.Main.Backup.CanBackUpAgain);
        app.Main.Backup.BackUpAgainCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.IsWorking);
        await Ui.Until(() => !app.Main.Backup.IsWorking);

        Assert.Contains("Earlier is compressed and waits for an install to end, so it was not replaced and both are kept.", app.Main.Backup.Status.Detail, StringComparison.Ordinal);
        Assert.Contains(app.Log.Recent, line => line.Contains("Kept Earlier, which is compressed and waits for an install", StringComparison.Ordinal));
        game.LetGo();
        await Ended(app);
    });

    // The same disc, read with an error the drive didn't notice.
    private static byte[] Flawed(byte[] disc)
    {
        byte[] flawed = [.. disc];
        flawed[^100] ^= 0xFF;
        return flawed;
    }

    // Back up again, by its button, of a disc whose earlier copy is there.
    private static async Task BackUpAgain(TestApp app, byte[] earlier, byte[] read, byte[] listed, Action? meanwhile = null)
    {
        app.RedumpLists(listed);
        app.Backup("SLUS_200.01", "Earlier", earlier);
        app.Main.Backup.RefreshList();
        app.Discs.Put(read);
        await Look(app);
        await Ui.Until(() => app.Main.Backup.CanBackUpAgain);
        using var hold = Hold(app);
        app.Main.Backup.BackUpAgainCommand.Execute(null);
        await Ui.Until(() => hold.IsHeld);
        meanwhile?.Invoke();
        hold.LetGo();
        await Ui.Until(() => !app.Main.Backup.IsWorking);
    }

    // The copy is done, and the disc installed where that was asked for. Between the two, while the finished copy is looked at off the window's
    // thread, nothing copies or installs yet: on a busy PC the wait was over there, before the game was installed.
    internal static async Task Ended(TestApp app)
    {
        await Ui.Until(() => !app.Main.Backup.IsWorking);
        await Ui.Until(() => Private.Get(app.Main.Backup, "_sending") is List<string> { Count: 0 }
            && !app.Main.Backup.IsWorking && !app.Main.Backup.IsInstalling && !app.Main.Install.IsInstalling);
    }

    internal static async Task PutIn(TestApp app, string id = "SLUS_200.01")
    {
        app.Discs.Put(TestApp.Disc(id, Sectors));
        await Look(app);
        await Ui.Until(() => app.Main.Backup.CanBackUp);
    }

    // The page's look at the drive, which its timer does every few seconds.
    internal static Task Look(TestApp app) => (Task)Private.Call(app.Main.Backup, "PollAsync")!;

    internal static DiscHold Hold(TestApp app, bool thenFails = false) => new(app, thenFails);

    /// <summary>The copier waits in the disc's middle until it is let go.</summary>
    internal sealed class DiscHold : IDisposable
    {
        private readonly ManualResetEventSlim _go = new();
        private volatile bool _held;

        public DiscHold(TestApp app, bool thenFails) => app.Discs.Reading = sector =>
        {
            if (sector > 500)
            {
                _held = true;
                Assert.True(_go.Wait(TimeSpan.FromSeconds(50)), "Nobody let the disc go.");
                if (thenFails)
                {
                    throw new NotSupportedException("A drive like no other.");
                }
            }
        };

        public bool IsHeld => _held;

        public void LetGo() => _go.Set();

        public void Dispose() => _go.Set();
    }
}
