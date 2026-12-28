using System.Windows;
using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// What may happen to a drive while something writes to it: installs, Prepare for PS2 and Eject holding each other off, where an install goes,
/// and when a drive can be removed. Lost, any of these erases or cuts a drive that is being written to, or puts a game elsewhere.
/// </summary>
public sealed class DrivesTests
{
    private readonly DriveTarget _x = TestApp.Drive("STICK", 0x1111);
    private readonly DriveTarget _y = TestApp.Drive("CARD", 0x2222);

    [Fact]
    public Task CopiesGoToTheDriveTheButtonNamedWhateverIsPickedAsTheyWait() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        app.Backup("SLUS_200.02", "Second");
        app.Backup("SLUS_200.03", "Third");
        await app.Pick(_x);
        using var game = await Running(app, _x);
        app.Main.SelectedPage = app.Main.Pages[2];
        app.Main.Backup.RefreshList();
        app.Main.Backup.SetPicked([.. app.Main.Backup.Backups]);

        app.Main.Backup.InstallBackupCommand.Execute(null);
        await app.Pick(_y, meanwhile: true);
        game.LetGo();
        await Ui.Until(() => !app.Main.Install.IsInstalling && !app.Main.Backup.IsInstalling);

        Assert.Equal(3, Isos(_x).Length);
        Assert.Empty(Isos(_y));
    });

    [Fact]
    public Task ACopyThatWaitsKeepsItsDriveAlsoWhenThatDropsOut() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        app.Backup("SLUS_200.02", "Second");
        await app.Pick(_x);
        using var game = await Running(app, _y);
        app.Main.Backup.RefreshList();
        app.Main.Backup.SetPicked([.. app.Main.Backup.Backups]);
        app.Main.Backup.InstallBackupCommand.Execute(null);

        // The picker falls back to the PS2, the install doesn't.
        app.Drives.Now(_y);
        app.Main.Target.Refresh();
        Assert.Null(app.Main.Target.Drive);
        game.LetGo();
        await Ui.Until(() => !app.Main.Install.IsInstalling && !app.Main.Backup.IsInstalling);

        Assert.Contains("is no longer there. The copy stays on this PC: Install to ", app.Main.Backup.Status.Detail, StringComparison.Ordinal);
        Assert.Empty(Isos(_x));
        Assert.Single(Isos(_y));
    });

    [Fact]
    public Task CancelInstallStopsEveryCopyOfThePageAndNoOther() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        app.Backup("SLUS_200.02", "Second");
        await app.Pick(_x);
        using var game = await Running(app, _x);
        app.Main.Backup.RefreshList();
        app.Main.Backup.SetPicked([.. app.Main.Backup.Backups]);
        app.Main.Backup.InstallBackupCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.IsInstalling);
        await Task.Delay(100);

        app.Main.Backup.CancelInstallCommand.Execute(null);
        await Ui.Until(() => !app.Main.Backup.IsInstalling);

        Assert.True(app.Main.Install.IsInstalling);
        Assert.Contains("was cancelled", app.Main.Backup.InstallLine, StringComparison.Ordinal);
        game.LetGo();
        await Ui.Until(() => !app.Main.Install.IsInstalling);
        Assert.Single(Isos(_x));
    });

    [Fact]
    public Task ADriveIsFreeToRemoveOnlyOnceNoOtherInstallGoesThere() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        using var first = await Running(app, _x);
        using var second = new HeldGame(TestApp.Disc("SLUS_200.05"));
        var waits = Install(app, _x, "SLUS_200.05", second);

        first.LetGo();
        await second.Reading.Task;
        Assert.DoesNotContain(app.Log.Recent, line => line.Contains("Eject " + _x.Letter, StringComparison.Ordinal));
        Assert.Contains(app.Log.Recent, line => line.Contains("leave STICK", StringComparison.Ordinal));
        Assert.DoesNotContain(app.Log.Recent, line => line.Contains("To play", StringComparison.Ordinal));
        Assert.False(app.Main.Target.Eject!.CanEjectDrive(_x));

        second.LetGo();
        await waits;
        Assert.Equal("To play: press Eject " + _x.Letter + ", plug the stick into the PS2, then open OPL.", app.Main.Install.Status.Detail);
        Assert.Equal(_x.Key, app.Main.Install.Status.Eject?.Key);
        Assert.True(app.Main.Target.Eject.CanEjectDrive(_x));
    });

    [Fact]
    public Task PrepareIsRefusedWhileAnInstallWritesToTheDriveFromThePickerAndFromSettings() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        var prepared = 0;
        app.Prepare = (_, _) => Task.FromResult(new PrepareResult(++prepared == 0 ? "" : null, "no", true));
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        await app.Pick(_y);
        await app.Pick(_x);
        using var game = await Running(app, _x);

        Assert.False(app.Main.Target.Prepare!.CanPrepare);
        await app.Main.Target.Prepare.PrepareAsync(_x);
        app.Main.DriveSettings.PrepareDrive!(_x);
        await Ui.Idle();

        Assert.Equal(0, prepared);
        Assert.Empty(app.Questions);
        Assert.Equal(2, app.Log.Recent.Count(line => line.Contains("was not prepared: Loadout is writing to it", StringComparison.Ordinal)));

        // Another drive may be.
        await app.Main.Target.Prepare.PrepareAsync(_y);
        Assert.Equal(1, prepared);
        game.LetGo();
        await Ui.Until(() => !app.Main.Install.IsInstalling);
    });

    [Fact]
    public Task PrepareLooksAgainAfterTheYes() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        var prepared = 0;
        app.Prepare = (_, _) => Task.FromResult(new PrepareResult(++prepared == 0 ? "" : null, "no", true));
        await app.Pick(_x);
        using var game = new HeldGame(TestApp.Disc("SLUS_200.01"));
        Task? install = null;

        // An install whose turn came while the question was open.
        app.Answer = _ =>
        {
            install = Install(app, _x, "SLUS_200.01", game);
            return new QuestionAnswer(0, "PS2");
        };
        await app.Main.Target.Prepare!.PrepareAsync(_x);

        Assert.Equal(0, prepared);
        game.LetGo();
        await install!;
        Assert.Single(Isos(_x));
    });

    [Fact]
    public Task NoInstallNhddlOrArtworkGoesToADriveBeingErasedAndEachDoesOnceItIsOver() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        var over = new TaskCompletionSource<PrepareResult>();
        app.Prepare = (_, _) => over.Task;
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        var release = new NhddlRelease(LoaderVersion.Parse("1.0.0")!, Asset("nhddl.zip"), LoaderVersion.Parse("1.6.0")!, Asset("neutrino.7z"));
        TestApp.GameOn(_x, "SLUS_200.07", "Seven");
        Assert.True(DiscId.TryParse("SLUS_200.07", out var seven));
        Assert.Equal(ArtworkInspectionStatus.Valid, new ArtworkCache(app.Made("Artwork")).Store(seven, OplArtKind.Cover, TinyImages.Png((1, 2, 3), (4, 5, 6))).Status);
        await app.Pick(_x, DriveLoader.Nhddl);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        app.Nhddl = (_ => Task.FromResult(release), (_, _) => Task.FromResult(new NhddlPackage(release, [1, 2, 3], [new Loadout.Archives.SevenZipEntry("neutrino.elf", false, [4, 5])])));
        app.Main.SelectedPage = app.Main.Pages.Single(page => ReferenceEquals(page.Content, app.Main.Artwork));
        Assert.True(app.Main.Target.Nhddl!.CanAct);
        var there = Files(_x);
        var told = 0;
        app.Main.Install.PropertyChanged += (_, e) => told += e.PropertyName == nameof(InstallViewModel.CanInstall) && app.Main.Target.Prepare!.IsErasing ? 1 : 0;
        var prepare = app.Main.Target.Prepare!.PrepareAsync(_x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);

        // An install to it, NHDDL's copy and artwork, each as it is asked for. A disc backup and a conversion have tests of their own.
        var (_, why) = await app.Main.Install.InstallNowAsync(InstallTarget.On(_x, Setup(_x)), app.Game("SLUS_200.01", "One"), null, _ => { }, Quiet, CancellationToken.None);
        Assert.Equal("it is being prepared for the PS2", why);
        Assert.False(app.Main.Target.Nhddl!.CanAct);
        Assert.True(told > 0, "The Install button wasn't told.");
        app.Main.Target.Nhddl.GetCommand.Execute(null);
        await Ui.Until(() => app.Main.Target.Nhddl.HasNote);
        Assert.Contains("were not copied to STICK", app.Main.Target.Nhddl.Note, StringComparison.Ordinal);
        Assert.Contains("it is being prepared for the PS2", app.Main.Target.Nhddl.Note, StringComparison.Ordinal);
        app.Main.Artwork.SendCommand.Execute(null);
        await Ui.Until(() => app.Main.Artwork.Status.Kind is StatusKind.Warn or StatusKind.Ok);
        Assert.StartsWith("Artwork wasn't copied to STICK", app.Main.Artwork.Status.Headline, StringComparison.Ordinal);
        Assert.Equal(there, Files(_x));

        // Windows shows no volume there for a while: the picker stays on it, so that nothing asked for now goes to the PS2 in its place.
        app.Drives.Now(_y);
        app.Main.Target.Refresh();
        Assert.Equal(_x.Root, app.Main.Target.Drive?.Root);
        app.Drives.Now(_x, _y);
        Assert.False(app.Main.Target.Eject!.CanEjectDrive(_x));

        // Closing says that it goes on; an update waits.
        Assert.Contains("preparing a drive", app.Main.CloseWarning()?.Body, StringComparison.Ordinal);
        Assert.Contains("preparing a drive", app.Main.UpdateWaits(), StringComparison.Ordinal);

        // Another drive takes its install meanwhile.
        await app.Main.Install.InstallNowAsync(InstallTarget.On(_y, Setup(_y)), app.Game("SLUS_200.03", "Three"), null, _ => { }, Quiet, CancellationToken.None);
        Assert.Single(Isos(_y));

        over.SetResult(new PrepareResult(null, "Windows' permission wasn't given.", true));
        await prepare;
        Assert.Null(app.Main.CloseWarning());
        Assert.Null(app.Main.UpdateWaits());
        await app.Main.Install.InstallNowAsync(InstallTarget.On(_x, Setup(_x)), app.Game("SLUS_200.01", "One"), null, _ => { }, Quiet, CancellationToken.None);
        Assert.Equal(2, Isos(_x).Length);
        app.Main.Target.Nhddl.GetCommand.Execute(null);
        await Ui.Until(() => app.Main.Target.Nhddl.OffersEject);
        app.Main.Artwork.SendCommand.Execute(null);
        await Ui.Until(() => app.Main.Artwork.Status.Kind == StatusKind.Ok);
        Assert.Contains(Files(_x), file => file.EndsWith("neutrino.elf", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(Files(_x), file => file.StartsWith("ART", StringComparison.OrdinalIgnoreCase));
    });

    [Fact]
    public Task RemovingADrivesGamesAsksFirstAndTakesOnlyThePickedOnes() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        var one = TestApp.GameOn(_x, "SLUS_200.01", "One");
        var two = TestApp.GameOn(_x, "SLUS_200.02", "Two");
        await app.Pick(_x);
        var games = app.Main.DriveGames;
        await Ui.Until(() => games.Games.Count == 2);
        games.SetSelection([games.Games.Single(game => game.Title == "One")]);

        // No, or Esc.
        games.RemoveCommand.Execute(null);
        await Ui.Until(() => app.Questions.Count == 1 && !games.IsWorking);
        var question = app.Questions[0];
        Assert.StartsWith("Remove One from STICK", question.Title, StringComparison.Ordinal);
        Assert.Contains("deleted for good", question.Body, StringComparison.Ordinal);
        Assert.True(question.Destructive);
        Assert.True(File.Exists(one));

        app.Confirm = _ => true;
        games.RemoveCommand.Execute(null);
        await Ui.Until(() => !File.Exists(one) && !games.IsWorking);
        Assert.True(File.Exists(two));
    });

    [Fact]
    public Task WhilePrepareOnlyLooksClosingAsksNothing() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        using var look = new ManualResetEventSlim();
        app.Contents = _ =>
        {
            look.Wait(TimeSpan.FromSeconds(20));
            return null;
        };
        await app.Pick(_x);

        var prepare = app.Main.Target.Prepare!.PrepareAsync(_x);
        await Ui.Until(() => app.Main.Target.Prepare.IsBusy);
        Assert.Null(app.Main.CloseWarning());
        Assert.NotNull(app.Main.UpdateWaits());
        look.Set();
        await prepare;

        // What Windows can't tell is refused with a message in place of the question: only its OK.
        var question = Assert.Single(app.Questions);
        Assert.StartsWith("Loadout can't prepare", question.Title, StringComparison.Ordinal);
        Assert.Equal("", question.ConfirmLabel);
        Assert.Contains(app.Log.Recent, line => line.Contains("was not prepared", StringComparison.Ordinal));
    });

    [Fact]
    public Task PrepareFromAnInstallsQuestionComesBeforeTheInstallsThatWait() => Ui.Run(async () =>
    {
        var x = _x with { FileSystem = "FAT32" };
        using var app = new TestApp(x, _y);
        app.Choose = question => question.Items!.ToList().FindIndex(item => item.StartsWith("Prepare", StringComparison.Ordinal));
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        var other = x with { VolumeSerial = 0x3333, FileSystem = "exFAT" };
        app.Prepare = (request, _) =>
        {
            app.Drives.Now(other, _y);
            return Task.FromResult(new PrepareResult(x.Root, "", false));
        };

        // The person looks at another drive meanwhile: the picker stays there.
        await app.Pick(x);
        await app.Pick(_y);
        using var game = await Running(app, _y);
        var large = app.Main.Install.InstallNowAsync(InstallTarget.On(x, Setup(x)), app.Game("SLUS_200.01", "Big", bytes: 5L << 30), null, _ => { }, Quiet, CancellationToken.None);
        var waits = app.Main.Install.InstallNowAsync(InstallTarget.On(x, Setup(x)), app.Game("SLUS_200.02", "Small"), null, _ => { }, Quiet, CancellationToken.None);
        game.LetGo();

        await large;
        var (_, why) = await waits;
        Assert.Contains("aren't started then", app.Questions.First(question => question.ChooseItem).Body, StringComparison.Ordinal);
        Assert.Contains(app.Log.Recent, line => line.Contains("was erased and prepared", StringComparison.Ordinal));
        Assert.Contains("was prepared or changed since", why, StringComparison.Ordinal);
        Assert.Empty(Isos(x));
        Assert.Equal(_y.Key, app.Main.Target.Drive?.Key);
    });

    [Fact]
    public Task AnEjectHoldsEveryLetterOfItsDeviceAndNoOtherDrive() => Ui.Run(async () =>
    {
        var z = TestApp.Drive("REST", 0x4444);
        using var app = new TestApp(_x, _y, z);
        app.DiskNumbers[_x.Letter] = app.DiskNumbers[z.Letter] = 7;
        await app.Pick(_x);
        app.Main.Target.Refresh();
        using var done = new ManualResetEventSlim();
        app.Drives.Ejects = _ =>
        {
            done.Wait(TimeSpan.FromSeconds(20));
            return DriveEjectResult.Failed("Kept.");
        };

        var eject = app.Main.Target.Eject!.EjectAsync(_x);
        Assert.Equal("it is being ejected", app.Main.Install.DriveHeld!(_x));
        Assert.Equal("it is being ejected", app.Main.Install.DriveHeld(z));
        Assert.Null(app.Main.Install.DriveHeld(_y));
        Assert.False(app.Main.Target.Prepare!.CanPrepare);

        // An install to another drive that ends meanwhile can't tell yet; once the eject is over, it can.
        await app.Main.Install.InstallNowAsync(InstallTarget.On(_y, Setup(_y)), app.Game("SLUS_200.01", "One"), null, _ => { }, Quiet, CancellationToken.None);
        Assert.Contains("leave CARD", app.Main.Install.Status.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("press Eject", app.Main.Install.Status.Detail, StringComparison.Ordinal);
        done.Set();
        await eject;
        Assert.DoesNotContain("leave CARD", app.Main.Install.Status.Detail, StringComparison.Ordinal);
        Assert.Contains("To play: press Eject " + _y.Letter, app.Main.Install.Status.Detail, StringComparison.Ordinal);

        // And while something is written to one letter, the device stays.
        using var game = await Running(app, z);
        Assert.False(app.Main.Target.Eject.CanEjectDrive(_x));
        Assert.True(app.Main.Target.Eject.CanEjectDrive(_y));
        game.LetGo();
        await Ui.Until(() => !app.Main.Install.IsInstalling);
    });

    [Fact]
    public Task ArtworkHoldsTheDriveItGoesToWhateverIsPicked() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        TestApp.GameOn(_x, "SLUS_200.07", "Seven");
        Assert.True(DiscId.TryParse("SLUS_200.07", out var seven));
        Assert.Equal(ArtworkInspectionStatus.Valid, new ArtworkCache(app.Made("Artwork")).Store(seven, OplArtKind.Cover, TinyImages.Png((1, 2, 3), (4, 5, 6))).Status);
        await app.Pick(_x);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        app.Main.SelectedPage = app.Main.Pages.Single(page => ReferenceEquals(page.Content, app.Main.Artwork));

        // As the copy begins, by its button, the person goes back to the PS2.
        var copying = false;
        app.Main.Artwork.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ArtworkViewModel.IsBusy) && app.Main.Artwork.IsBusy && !copying)
            {
                copying = true;
                app.Main.Target.Pick(TargetChoice.Ps2Key);
                Assert.Null(app.Main.Target.Drive);
                Assert.False(app.Main.Target.Eject!.CanEjectDrive(_x));
                Assert.True(app.Main.Target.Eject.CanEjectDrive(_y));
                Assert.Contains("copying artwork to STICK", app.Main.CloseWarning()?.Body, StringComparison.Ordinal);
            }
        };
        app.Main.Artwork.SendCommand.Execute(null);
        await Ui.Until(() => copying && !app.Main.Artwork.IsBusy);

        Assert.Contains(Files(_x), file => file.StartsWith("ART", StringComparison.OrdinalIgnoreCase));
        Assert.True(app.Main.Target.Eject!.CanEjectDrive(_x));
    });

    [Fact]
    public Task ABackupIntoADriveBeingEjectedIsNotStarted() => Ui.Run(async () =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(_x.Root, "Backups")).FullName;
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with { BackupFolder = folder }), _x);
        await app.Pick(_x);
        app.Discs.Put(TestApp.Disc("SLUS_200.01"));
        await (Task)Private.Call(app.Main.Backup, "PollAsync")!;
        await Ui.Until(() => app.Main.Backup.CanBackUp);
        using var done = new ManualResetEventSlim();
        app.Drives.Ejects = _ =>
        {
            done.Wait(TimeSpan.FromSeconds(20));
            return DriveEjectResult.Failed("Kept.");
        };
        var eject = app.Main.Target.Eject!.EjectAsync(_x);

        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Idle();

        Assert.False(app.Main.Backup.IsWorking);
        Assert.Contains("wasn't backed up", app.Main.Backup.Status.Headline, StringComparison.Ordinal);
        Assert.Contains("it is being ejected", app.Main.Backup.Status.Detail, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(folder));
        done.Set();
        await eject;
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => !app.Main.Backup.IsWorking && Directory.GetFiles(folder, "*.iso").Length == 1);
    });

    [Fact]
    public Task PreparingADriveThatIsntPickedSaysWhereThePersonIsHowItEnded() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        await app.Pick(_y);
        await app.Pick(_x);
        var prepare = app.Main.Target.Prepare!;
        app.Main.DriveSettings.PrepareDrive!(_y);
        await Ui.Until(() => prepare.HasText && !prepare.IsBusy);
        Assert.StartsWith("CARD", prepare.Text, StringComparison.Ordinal);
        Assert.Contains("was not prepared", prepare.Text, StringComparison.Ordinal);
        Assert.True(prepare.TextWarns);

        // Another is picked: it goes, and doesn't come back.
        app.Main.Target.Pick(TargetChoice.Ps2Key);
        Assert.Equal("", prepare.Text);
        app.Main.Target.Pick(_x.Key);
        Assert.Equal("", prepare.Text);

        var after = _y with { VolumeSerial = 0x3333, Label = "PS2" };
        app.Prepare = (_, _) =>
        {
            app.Drives.Now(_x, after);
            return Task.FromResult(new PrepareResult(_y.Root, "", false));
        };
        app.Main.DriveSettings.PrepareDrive(_y);
        await Ui.Until(() => prepare.Text.Contains("is ready", StringComparison.Ordinal));
        Assert.StartsWith("PS2", prepare.Text, StringComparison.Ordinal);
        Assert.False(prepare.TextWarns);
        Assert.Equal(_x.Key, app.Main.Target.Drive?.Key);

        // Read again it stays, until the drive is taken out.
        app.Main.Target.Refresh();
        Assert.True(prepare.HasText);
        app.Drives.Now(_x);
        app.Main.Target.Refresh();
        Assert.False(prepare.HasText);
    });

    [Fact]
    public Task ASecondDriveIsNotPreparedMeanwhileAndIsToldWhy() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        var over = new TaskCompletionSource<PrepareResult>();
        var prepared = 0;
        app.Prepare = (_, _) => ++prepared == 1 ? over.Task : Task.FromResult(new PrepareResult(null, "no", true));
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        await app.Pick(_x);
        var first = app.Main.Target.Prepare!.PrepareAsync(_x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        app.Questions.Clear();

        // The same one again: its steps are shown already.
        await app.Main.Target.Prepare.PrepareAsync(_x);
        Assert.Empty(app.Questions);

        app.Main.DriveSettings.PrepareDrive!(_y);
        await Ui.Idle();
        var question = Assert.Single(app.Questions);
        Assert.StartsWith("Loadout can't prepare CARD", question.Title, StringComparison.Ordinal);
        Assert.Contains("another drive", question.Body, StringComparison.Ordinal);
        Assert.Equal("", question.ConfirmLabel);
        Assert.Contains(app.Log.Recent, line => line.Contains("CARD", StringComparison.Ordinal) && line.Contains("was not prepared", StringComparison.Ordinal));
        Assert.Contains("Preparing STICK", app.Main.Target.Prepare.Text, StringComparison.Ordinal);
        Assert.Equal(1, prepared);

        over.SetResult(new PrepareResult(null, "no", true));
        await first;
        await app.Main.Target.Prepare.PrepareAsync(_y);
        Assert.Equal(2, prepared);
    });

    [Fact]
    public Task PrepareHandsOverTheDriveAndWhatWasChosen() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        await app.Settled();
        var handed = new List<PrepareRequest>();
        app.Prepare = (request, _) =>
        {
            handed.Add(request);
            return Task.FromResult(new PrepareResult(null, "no", true));
        };
        app.DiskNumbers[_x.Letter] = 7;
        app.DiskNumbers[_y.Letter] = 8;

        // As the question lists them, exFAT first; FAT32 takes its label in upper case.
        app.Answer = question =>
        {
            Assert.Equal(["exFAT (recommended)", "FAT32"], question.Picker!.Options);
            return new QuestionAnswer(0, "My games");
        };
        await app.Main.Target.Prepare!.PrepareAsync(_x);
        app.Answer = _ => new QuestionAnswer(1, "My games");
        await app.Main.Target.Prepare.PrepareAsync(_y);

        Assert.Equal(2, handed.Count);
        Assert.Equal((_x.Letter, 7, _x.VolumeSerial, PreparedFileSystem.ExFat, "My games"), (handed[0].Letter, handed[0].DiskNumber, handed[0].VolumeSerial, handed[0].FileSystem, handed[0].Label));
        Assert.Equal((_y.Letter, 8, _y.VolumeSerial, PreparedFileSystem.Fat32, "MY GAMES"), (handed[1].Letter, handed[1].DiskNumber, handed[1].VolumeSerial, handed[1].FileSystem, handed[1].Label));

        // What the question said is on it, so a drive changed since is refused; and never a virtual disk's leave but where it was given.
        Assert.NotEqual("", handed[0].Contents);
        Assert.NotEqual(handed[0].Contents, handed[1].Contents);
    });

    // Nothing could be erased there, so neither the question nor Windows' permission comes first.
    [Fact]
    public Task AWriteProtectedDriveIsToldInPlaceOfTheQuestion() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x with { IsWriteProtected = true });
        await app.Settled();
        var prepared = 0;
        app.Prepare = (_, _) => Task.FromResult(new PrepareResult(++prepared == 0 ? "" : null, "no", true));
        app.Answer = _ => new QuestionAnswer(0, "PS2");

        await app.Main.Target.Prepare!.PrepareAsync(_x with { IsWriteProtected = true });

        var said = Assert.Single(app.Questions);
        var where = _x.Name + " (" + _x.Letter + ")";
        Assert.Equal(("Loadout can't prepare " + where, "", "OK", QuestionKind.Warn), (said.Title, said.ConfirmLabel, said.CancelLabel, said.Kind));
        Assert.Equal(where + " is write-protected. Slide the small switch on its side if it has one, or use another drive. Nothing was changed.", said.Body);
        Assert.Equal(0, prepared);
        Assert.Contains(app.Log.Recent, line => line.Contains(where + " was not prepared: it is write-protected.", StringComparison.Ordinal) && line.Contains("Nothing was changed.", StringComparison.Ordinal));
        Assert.False(app.Main.Target.Prepare.IsBusy);
    });

    // In the window itself, never shown: an emptied name turns the red button off, says why, and keeps it off whichever file system is chosen then.
    [Fact]
    public Task AnEmptyNameSaysWhyADriveCantBePreparedYet() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Settled();
        await app.Main.Target.Prepare!.PrepareAsync(_x);
        var question = Assert.Single(app.Questions);
        using var themes = new AppThemes();
        Application.Current.Resources[typeof(Window)] = new Style(typeof(Window));
        try
        {
            const string Needs = "Type a name for the drive, with at least one letter or number.";
            var seen = new List<(bool On, string Note)>();
            QuestionDialog.Answer(null, question, dialog =>
            {
                void See() => seen.Add((dialog.ConfirmButton.IsEnabled, dialog.NoteText.Text));
                See();
                dialog.AnswerBox.Text = " ";
                See();
                dialog.PickerBox.SelectedIndex = 1;
                See();
                dialog.AnswerBox.Text = "PS2";
                See();
                dialog.PickerBox.SelectedIndex = 0;
                See();
                dialog.Close();
                return false;
            });

            Assert.StartsWith("OPL 1.2 and NHDDL read exFAT", seen[0].Note, StringComparison.Ordinal);
            Assert.StartsWith("Every OPL reads FAT32", seen[3].Note, StringComparison.Ordinal);
            Assert.Equal([(true, seen[0].Note), (false, Needs), (false, Needs), (true, seen[3].Note), (true, seen[0].Note)], seen);
        }
        finally
        {
            Application.Current.Resources.Remove(typeof(Window));
        }
    });

    // The drive is ready while "Close Loadout?" still says that it is being prepared: the question goes, and Loadout stays open.
    [Fact]
    public Task TheQuestionAtCloseGoesOnceNothingRunsAnyMore() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        var over = new TaskCompletionSource<PrepareResult>();
        app.Prepare = (_, _) => over.Task;
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        await app.Pick(_x);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(_x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        using var themes = new AppThemes();
        Application.Current.Resources[typeof(Window)] = new Style(typeof(Window));
        try
        {
            var gone = false;
            var closes = QuestionDialog.Ask(null, MainViewModel.ToQuestion(app.Main.CloseWarning()!), () => app.Main.CloseWarning() is not null, dialog =>
            {
                dialog.Closed += (_, _) => gone = true;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Ui.BehindAQuestion(() => clock.Elapsed > TimeSpan.FromSeconds(1.5));
                Assert.False(gone, "It went while the drive was being prepared.");
                over.SetResult(new PrepareResult(null, "no", true));

                // Another dialog over it, as the one that asks how the PS2 reads the new drive, is answered first.
                QuestionDialog.ChangeOpenCount(1);
                clock.Restart();
                Ui.BehindAQuestion(() => clock.Elapsed > TimeSpan.FromSeconds(1.5));
                Assert.False(gone, "It went under another dialog.");
                QuestionDialog.ChangeOpenCount(-1);
                Ui.BehindAQuestion(() => gone);
                return dialog.DialogResult;
            });
            Assert.False(closes);
        }
        finally
        {
            Application.Current.Resources.Remove(typeof(Window));
        }

        await prepare;
    });

    // The question that erases a drive: which one, all that goes with it and how much that is, and never a yes by Enter.
    // The power went as this stick was prepared: Windows shows the small volume that stands there meanwhile, and "this 31.9 MB drive" was asked of it.
    [Fact]
    public Task AStickWhosePrepareWasCutShortKeepsItsOwnSize() => Ui.Run(async () =>
    {
        var cut = _y with { Label = string.Empty, FileSystem = "FAT", TotalBytes = DiskLayout.StandInBytes, FreeBytes = DiskLayout.StandInBytes };
        using var app = new TestApp(_x, cut);
        await app.Pick(_x);
        await Ps2Tests.Queue(app, "SLUS_200.05");
        Assert.EndsWith(" GB FREE", app.Main.Install.Summary, StringComparison.Ordinal);

        // Nowhere else is the small volume's size said: the PS2 can't read the drive, and no room there is any.
        app.Main.Target.Pick(cut.Key);
        await Ui.Until(() => app.Main.Target.Drive?.Key == cut.Key);
        await Ui.Idle();
        Assert.Equal("1 IN QUEUE · 1 READY · 0.0 GB", app.Main.Install.Summary);
        Assert.Equal("FAT: the PS2 can't read it. Prepare for PS2 erases it.", app.Main.Target.Selected.Detail);

        // Nor is it said that Install copies the game there, which is off.
        var install = app.Main.Install;
        app.Main.Target.Pick(TargetChoice.Ps2Key);
        await app.Settled();
        install.ReplaceInstalled([], null);
        app.Main.Target.Pick(cut.Key);
        await Ui.Until(() => app.Main.Target.Drive?.Key == cut.Key);
        await Ui.Idle();
        Assert.Equal((false, "1 of 1 ready to install", string.Empty), (install.CanInstall, install.Status.Headline, install.Status.Detail));

        app.Contents = _ => new DiskContents(64L << 30, 512, [], [new DiskVolume(1 << 20, 64L << 30, string.Empty, 7, true, [cut.Root])], []);
        await app.Main.Target.Prepare!.PrepareAsync(cut);
        Assert.StartsWith("Everything on this 64.00 GB drive is deleted for good. It holds no files now.", app.Questions[^1].Body, StringComparison.Ordinal);
    });

    [Fact]
    public Task PrepareAsksWithTheDrivesNameAndWhatIsOnIt() => Ui.Run(async () =>
    {
        TestApp.GameOn(_x, "SLUS_200.01", "One");
        TestApp.GameOn(_x, "SLUS_200.02", "Two");
        string[] others = ["holiday.jpg", "letter.txt", "notes.txt"];
        foreach (var name in others)
        {
            File.WriteAllText(Path.Combine(_x.Root, name), name);
        }

        using var app = new TestApp(_x, _y);
        await app.Settled();
        var size = "32.00 GB";
        await app.Main.Target.Prepare!.PrepareAsync(_x);
        var asked = Assert.Single(app.Questions);
        Assert.Equal("Erase " + _x.Name + " (" + _x.Letter + ") and prepare it for the PS2?", asked.Title);
        Assert.StartsWith("Everything on this " + size + " drive is deleted for good: 2 games and 3 other files.", asked.Body, StringComparison.Ordinal);
        Assert.Equal(("_Erase and prepare", "Cancel", QuestionKind.Warn, true), (asked.ConfirmLabel, asked.CancelLabel, asked.Kind, asked.Destructive));
        Assert.Equal("NAME", asked.Text?.Label);

        // With admin rights already, nothing asks after it.
        Assert.Equal(!Environment.IsPrivilegedProcess, asked.Body.EndsWith(" Windows may ask for permission first.", StringComparison.Ordinal));
        Assert.Equal(!Environment.IsPrivilegedProcess, asked.Body.Contains("ermission", StringComparison.Ordinal));

        // The saves of OPL's games are named, as nothing keeps them; what else is in that folder is one of the other files.
        var cards = Directory.CreateDirectory(Path.Combine(_x.Root, "VMC")).FullName;
        string[] there = ["SLUS_200.01_0.bin", "SLUS_200.02_0.bin", "generic_0.bin", "readme.txt"];
        foreach (var name in there)
        {
            File.WriteAllText(Path.Combine(cards, name), name);
        }

        await app.Main.Target.Prepare.PrepareAsync(_x);
        Assert.StartsWith(
            "Everything on this " + size + " drive is deleted for good: 2 games, 3 memory cards with their saves and 4 other files. Loadout makes no copy first.",
            app.Questions[^1].Body,
            StringComparison.Ordinal);

        // One Windows can't read has no size of its own: its disk's stands for it, and nothing is said to be on it or not.
        app.Contents = _ => new DiskContents(899L << 30, 512, [], [new DiskVolume(null, 0, string.Empty, 0, false, [_y.Root])], []);
        await app.Main.Target.Prepare.PrepareAsync(_y with { Label = string.Empty, FileSystem = string.Empty, TotalBytes = 0 });
        Assert.StartsWith(
            "Everything on this 899.00 GB drive is deleted for good. Windows can't read what is on it: it is new, damaged, or another system wrote it. The rest of the disk is erased too,",
            app.Questions[^1].Body,
            StringComparison.Ordinal);
    });

    [Fact]
    public Task APreparedDriveKeepsHowThePs2ReadsItAndIsNotAskedAboutAgain() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        app.AskSetup = (_, setup) => setup with { Device = DriveDevice.Mmce, Loader = DriveLoader.Nhddl };
        app.Main.Target.Pick(_x.Key);
        await Ui.Until(() => app.Main.Target.Drive?.Key == _x.Key);
        await app.Settled();
        var asked = 0;
        app.AskSetup = (_, _) =>
        {
            asked++;
            return null;
        };
        var after = _x with { VolumeSerial = 0x3333, Label = "PS2", TotalBytes = 31L << 30 };
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        app.Prepare = (_, _) =>
        {
            app.Drives.Now(after);
            return Task.FromResult(new PrepareResult(_x.Root, "", false));
        };

        await app.Main.Target.Prepare!.PrepareAsync(_x);
        await Ui.Idle();

        Assert.Equal(new DriveSetup(after.Key, "PS2", 31L << 30, DriveDevice.Mmce, DriveLoader.Nhddl), app.SetupStore.Get(after.Key));
        Assert.Null(app.SetupStore.Get(_x.Key));
        Assert.Equal(after.Key, app.Main.Target.Drive?.Key);
        Assert.Equal(DriveLoader.Nhddl, app.Main.Target.Selected.Setup?.Loader);
        Assert.Equal(0, asked);
        Assert.StartsWith("PS2", app.Main.Target.Prepare.Text, StringComparison.Ordinal);
        Assert.Contains("is ready: exFAT, empty", app.Main.Target.Prepare.Text, StringComparison.Ordinal);
    });

    [Fact]
    public Task ARenameForANewLoaderAndAnInstallNeverRunOnOneDrive() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        await app.Main.Install.InstallNowAsync(InstallTarget.On(_x, Setup(_x)), app.Game("SLUS_200.01", "One"), null, _ => { }, Quiet, CancellationToken.None);
        var before = Assert.Single(Isos(_x));

        // An install that is only looked at so far counts already.
        using (app.Main.Install.Coming(InstallTarget.On(_x, Setup(_x))))
        {
            app.AskSetup = (_, setup) => setup with { Loader = DriveLoader.Nhddl };
            app.Main.Target.ChangeSetupCommand.Execute(null);
            await Ui.Until(() => app.Log.Recent.Any(line => line.Contains("kept their names", StringComparison.Ordinal)));
        }

        Assert.Equal(before, Assert.Single(Isos(_x)));
    });

    [Fact]
    public Task ARenameForANewLoaderHoldsOffAnInstallToItsDriveUntilItIsDone() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        await app.Pick(_x, DriveLoader.Nhddl);
        await app.Main.Install.InstallNowAsync(InstallTarget.On(_x, Setup(_x, DriveLoader.Nhddl)), app.Game("SLUS_200.02", "Two"), null, _ => { }, Quiet, CancellationToken.None);
        var before = Assert.Single(Isos(_x));

        // The rename for OPL looks the game's title up, which takes its time.
        var titles = new TaskCompletionSource();
        app.TitlesWait = titles.Task;
        app.AskSetup = (_, setup) => setup with { Loader = DriveLoader.Opl };

        // The Install button hears of it at once, not only from whatever changes next: NHDDL's button is told right after it.
        var (told, late) = (false, 0);
        bool Held() => app.Main.Install.DriveHeld!(_x) is not null;
        app.Main.Install.PropertyChanged += (_, e) => told = e.PropertyName == nameof(InstallViewModel.CanInstall) ? Held() : told;
        app.Main.Target.Nhddl!.PropertyChanged += (_, e) => late += e.PropertyName != nameof(NhddlOfferViewModel.CanAct) || told == Held() ? 0 : 1;
        app.Main.Target.ChangeSetupCommand.Execute(null);
        await Ui.Until(() => app.Main.UpdateWaits()?.Contains("renaming the games on STICK", StringComparison.Ordinal) == true);
        Assert.True(told && late == 0, "The Install button wasn't told as the rename began.");

        var (_, why) = await app.Main.Install.InstallNowAsync(InstallTarget.On(_x, Setup(_x)), app.Game("SLUS_200.01", "One"), null, _ => { }, Quiet, CancellationToken.None);

        Assert.Equal("its games are being renamed for their new loader", why);
        Assert.Null(app.Main.Install.DriveHeld!(_y));
        Assert.Equal(before, Assert.Single(Isos(_x)));
        titles.SetResult();
        await Ui.Until(() => app.Main.UpdateWaits() is null);
        Assert.True(!told && late == 0, "The Install button wasn't told as the rename ended.");
        Assert.StartsWith("SLUS_200.02.", Path.GetFileName(Assert.Single(Isos(_x))), StringComparison.Ordinal);
        await app.Main.Install.InstallNowAsync(InstallTarget.On(_x, Setup(_x)), app.Game("SLUS_200.01", "One"), null, _ => { }, Quiet, CancellationToken.None);
        Assert.Equal(2, Isos(_x).Length);
    });

    [Fact]
    public Task WhileADrivesGamesAreRenamedNhddlIsCopiedThereAndArtworkWaits() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x, DriveLoader.Nhddl);
        await app.Main.Install.InstallNowAsync(InstallTarget.On(_x, Setup(_x, DriveLoader.Nhddl)), app.Game("SLUS_200.02", "Two"), null, _ => { }, Quiet, CancellationToken.None);
        Assert.True(DiscId.TryParse("SLUS_200.02", out var two));
        Assert.Equal(ArtworkInspectionStatus.Valid, new ArtworkCache(app.Made("Artwork")).Store(two, OplArtKind.Cover, TinyImages.Png((1, 2, 3), (4, 5, 6))).Status);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        var release = new NhddlRelease(LoaderVersion.Parse("1.0.0")!, Asset("nhddl.zip"), LoaderVersion.Parse("1.6.0")!, Asset("neutrino.7z"));
        app.Nhddl = (_ => Task.FromResult(release), (_, _) => Task.FromResult(new NhddlPackage(release, [1, 2, 3], [new Loadout.Archives.SevenZipEntry("neutrino.elf", false, [4, 5])])));
        app.Main.SelectedPage = app.Main.Pages.Single(page => ReferenceEquals(page.Content, app.Main.Artwork));
        var titles = new TaskCompletionSource();
        app.TitlesWait = titles.Task;

        // The change to OPL and NHDDL renames the games and offers NHDDL, both at once.
        app.AskSetup = (_, setup) => setup with { Loader = DriveLoader.Both };
        app.Main.Target.ChangeSetupCommand.Execute(null);
        bool Renames() => app.Main.UpdateWaits()?.Contains("renaming the games on STICK", StringComparison.Ordinal) == true;
        await Ui.Until(Renames);
        app.Main.Artwork.SendCommand.Execute(null);
        await Ui.Until(() => app.Main.Artwork.Status.Kind == StatusKind.Warn);
        Assert.StartsWith("Artwork wasn't copied to STICK", app.Main.Artwork.Status.Headline, StringComparison.Ordinal);
        Assert.Contains("being renamed for their new loader", app.Main.Artwork.Status.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Files(_x), file => file.StartsWith("ART", StringComparison.OrdinalIgnoreCase));

        Assert.True(app.Main.Target.Nhddl!.CanAct);
        app.Main.Target.Nhddl.GetCommand.Execute(null);
        await Ui.Until(() => Files(_x).Any(file => file.EndsWith("neutrino.elf", StringComparison.OrdinalIgnoreCase)));
        Assert.True(Renames());
        titles.SetResult();
        await Ui.Until(() => app.Main.UpdateWaits() is null);
        app.Main.Artwork.SendCommand.Execute(null);
        await Ui.Until(() => Files(_x).Any(file => file.StartsWith("ART", StringComparison.OrdinalIgnoreCase)));
    });

    [Fact]
    public Task ADriveIsNotSaidToBeFreeWhileAnInstallGoesToAnotherLetterOfItsDevice() => Ui.Run(async () =>
    {
        var z = TestApp.Drive("REST", 0x4444);
        using var app = new TestApp(before => before.DiskNumbers[_x.Letter] = before.DiskNumbers[z.Letter] = 7, _x, z);
        await app.Pick(_x);
        using var first = await Running(app, _x);
        using var second = new HeldGame(TestApp.Disc("SLUS_200.05"));
        var waits = Install(app, z, "SLUS_200.05", second);

        first.LetGo();
        await second.Reading.Task;
        Assert.DoesNotContain(app.Log.Recent, line => line.Contains("Eject " + _x.Letter, StringComparison.Ordinal));
        Assert.Contains(app.Log.Recent, line => line.Contains("leave STICK", StringComparison.Ordinal));
        second.LetGo();
        await waits;
        Assert.Contains("press Eject " + z.Letter, app.Main.Install.Status.Detail, StringComparison.Ordinal);
    });

    [Fact]
    public Task AnInstallThatWaitedNamesItsGameForTheLoaderOfNow() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x, _y);
        await app.Pick(_x);
        using var game = await Running(app, _y);
        var waits = app.Main.Install.InstallNowAsync(InstallTarget.On(_x, Setup(_x)), app.Game("SLUS_200.02", "Two"), null, _ => { }, Quiet, CancellationToken.None);

        app.AskSetup = (_, setup) => setup with { Loader = DriveLoader.Nhddl };
        app.Main.Target.ChangeSetupCommand.Execute(null);
        await Ui.Idle();
        game.LetGo();
        await waits;

        // OPL's names begin with the disc's ID, NHDDL's don't.
        Assert.DoesNotContain("SLUS_200.02", Path.GetFileName(Assert.Single(Isos(_x))), StringComparison.Ordinal);
    });

    [Fact]
    public Task ABackupIntoADriveBeingErasedIsNotStarted() => Ui.Run(async () =>
    {
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with { BackupFolder = Path.Combine(_x.Root, "Backups") }), _x);
        Directory.CreateDirectory(Path.Combine(_x.Root, "Backups"));
        var over = new TaskCompletionSource<PrepareResult>();
        app.Prepare = (_, _) => over.Task;
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        await app.Pick(_x);
        app.Discs.Put(TestApp.Disc("SLUS_200.01"));
        await (Task)Private.Call(app.Main.Backup, "PollAsync")!;
        await Ui.Until(() => app.Main.Backup.CanBackUp);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(_x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);

        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Idle();

        Assert.False(app.Main.Backup.IsWorking);
        Assert.Contains("wasn't backed up", app.Main.Backup.Status.Headline, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(Path.Combine(_x.Root, "Backups")));
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
    });

    [Fact]
    public Task AConversionOnADriveBeingErasedIsNotStarted() => Ui.Run(async () =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(_x.Root, "Backups")).FullName;
        using var app = new TestApp(before =>
        {
            before.SettingsStore.Save(before.SettingsStore.Load() with { BackupFolder = folder });
            before.Backup("SLUS_200.02", "Second", folder: folder);
        }, _x);
        var over = new TaskCompletionSource<PrepareResult>();
        app.Prepare = (_, _) => over.Task;
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        await app.Pick(_x);
        app.Main.Backup.RefreshList();
        app.Main.Backup.SetPicked([.. app.Main.Backup.Backups]);
        var there = Files(_x);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(_x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);

        app.Main.Backup.ConvertToChdCommand.Execute(null);
        Assert.Equal("Nothing was converted", app.Main.Backup.Status.Headline);
        Assert.Contains("it is being prepared for the PS2", app.Main.Backup.Status.Detail, StringComparison.Ordinal);
        await Ui.Idle();
        Assert.Empty(app.Main.Backup.Writes);
        Assert.Equal(there, Files(_x));

        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
        app.Main.Backup.ConvertToChdCommand.Execute(null);
        await Ui.Until(() => app.Main.Backup.Writes.Count == 0);
        Assert.Contains(Files(_x), file => file.EndsWith("Second.chd", StringComparison.Ordinal));
    });

    [Fact]
    public Task ADriveWhoseErasingBeganBehindAQuestionGetsNoCopyAndNoConversion() => Ui.Run(async () =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(_x.Root, "Backups")).FullName;
        using var app = new TestApp(before =>
        {
            before.SettingsStore.Save(before.SettingsStore.Load() with { BackupFolder = folder });
            before.Backup("SLUS_200.01", "First", folder: folder);
            before.Backup("SLUS_200.02", "Half", folder: folder, half: true);
        }, _x);
        var over = new TaskCompletionSource<PrepareResult>();
        app.Prepare = (_, _) => over.Task;
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        await app.Pick(_x);
        app.Discs.Put(TestApp.Disc("SLUS_200.01"));
        await (Task)Private.Call(app.Main.Backup, "PollAsync")!;
        await Ui.Until(() => app.Main.Backup.CanBackUpAgain);
        var there = Files(_x);
        Task? prepare = null;

        void Erasing()
        {
            prepare = app.Main.Target.Prepare!.PrepareAsync(_x);
            Ui.BehindAQuestion(() => app.Main.Target.Prepare.IsErasing);
        }

        app.Choose = _ =>
        {
            Erasing();
            return 0;
        };
        app.Main.Backup.BackUpAgainCommand.Execute(null);
        Assert.Contains("wasn't backed up", app.Main.Backup.Status.Headline, StringComparison.Ordinal);
        Assert.False(app.Main.Backup.IsWorking);
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare!;

        over = new TaskCompletionSource<PrepareResult>();
        app.Confirm = question =>
        {
            Assert.StartsWith("Convert 1 copy", question.Title, StringComparison.Ordinal);
            Erasing();
            return true;
        };
        app.Main.Backup.RefreshList();
        app.Main.Backup.SetPicked([.. app.Main.Backup.Backups]);
        app.Main.Backup.ConvertToChdCommand.Execute(null);
        Assert.Equal("Nothing was converted", app.Main.Backup.Status.Headline);
        await Ui.Idle();
        Assert.Equal(there, Files(_x));
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare!;
    });

    [Fact]
    public Task AFolderOnADriveBeingErasedIsHeldAlsoWhileWindowsShowsNoVolumeThere() => Ui.Run(async () =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(_x.Root, "Backups")).FullName;
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with { BackupFolder = folder }), _x, _y);
        var over = new TaskCompletionSource<PrepareResult>();
        app.Prepare = (_, _) => over.Task;
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        await app.Pick(_y);
        app.Discs.Put(TestApp.Disc("SLUS_200.01"));
        await (Task)Private.Call(app.Main.Backup, "PollAsync")!;
        await Ui.Until(() => app.Main.Backup.CanBackUp);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(_x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        app.Drives.Now(_y);
        app.Main.Target.Refresh();
        Assert.DoesNotContain(app.Main.Target.Drives, drive => drive.Root == _x.Root);

        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Idle();

        Assert.False(app.Main.Backup.IsWorking);
        Assert.Contains("it is being prepared for the PS2", app.Main.Backup.Status.Detail, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(folder));
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
    });

    [Fact]
    public Task ConversionsLeftOnADriveThatIsNotEjectedAfterAllGoOn() => Ui.Run(async () =>
    {
        var folder = Directory.CreateDirectory(Path.Combine(_x.Root, "Backups")).FullName;
        using var app = new TestApp(before =>
        {
            before.Backup("SLUS_200.02", "Second", folder: folder);
            File.WriteAllText(Path.Combine(folder, "Second.chd.pending"), "convert");
        }, _x);
        await app.Pick(_x);
        using var done = new ManualResetEventSlim();
        app.Drives.Ejects = _ =>
        {
            done.Wait(TimeSpan.FromSeconds(20));
            return DriveEjectResult.Failed("Kept.");
        };
        var eject = app.Main.Target.Eject!.EjectAsync(_x);

        Assert.True(app.Main.Settings.SetBackupFolder(folder));
        await Ui.Idle();
        Assert.Empty(app.Main.Backup.Writes);
        done.Set();
        await eject;
        await Ui.Until(() => File.Exists(Path.Combine(folder, "Second.chd")) && app.Main.Backup.Writes.Count == 0);
    });

    [Fact]
    public Task CopiesLeftToConvertStartOnNoOtherDrivesEraseOrEject() => Ui.Run(async () =>
    {
        // They were left behind while Loadout ran, after its folder was looked through: only the next start, or choosing the folder, goes by them.
        var folder = Directory.CreateDirectory(Path.Combine(_x.Root, "Backups")).FullName;
        using var app = new TestApp(before =>
        {
            before.SettingsStore.Save(before.SettingsStore.Load() with { BackupFolder = folder });
            before.Backup("SLUS_200.02", "Second", folder: folder);
        }, _x, _y);
        await app.Pick(_y);
        File.WriteAllText(Path.Combine(folder, "Second.chd.pending"), "convert");
        File.WriteAllText(Path.Combine(folder, "Second.iso.part"), "half");
        var there = Files(_x);
        app.Drives.Ejects = _ => DriveEjectResult.Failed("Kept.");

        await app.Main.Target.Eject!.EjectAsync(_y);
        app.Main.Backup.DriveMayBeFree();
        await Ui.Idle();

        Assert.Empty(app.Main.Backup.Writes);
        Assert.Equal(there, Files(_x));

        // Chosen in Settings, that folder is looked through.
        Assert.True(app.Main.Settings.SetBackupFolder(Directory.CreateDirectory(Path.Combine(app.Folder, "elsewhere")).FullName));
        Assert.True(app.Main.Settings.SetBackupFolder(folder));
        await Ui.Until(() => File.Exists(Path.Combine(folder, "Second.chd")) && app.Main.Backup.Writes.Count == 0);
    });

    [Fact]
    public Task ConversionsLeftOnADriveBeingErasedGoOnOnceThatIsOver() => Ui.Run(async () =>
    {
        // The folder is chosen in Settings, where copies were left to be converted.
        var folder = Directory.CreateDirectory(Path.Combine(_x.Root, "Backups")).FullName;
        using var app = new TestApp(before =>
        {
            before.Backup("SLUS_200.02", "Second", folder: folder);
            File.WriteAllText(Path.Combine(folder, "Second.chd.pending"), "convert");
        }, _x);
        var over = new TaskCompletionSource<PrepareResult>();
        app.Prepare = (_, _) => over.Task;
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        await app.Pick(_x);
        var there = Files(_x);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(_x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);

        Assert.True(app.Main.Settings.SetBackupFolder(folder));
        await Ui.Idle();
        Assert.Empty(app.Main.Backup.Writes);
        Assert.Equal(there, Files(_x));

        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
        await Ui.Until(() => File.Exists(Path.Combine(folder, "Second.chd")) && app.Main.Backup.Writes.Count == 0);
    });

    [Fact]
    public Task AppsArtworkInstalledGamesSettingsAndADrivesGamesTellEjectAndPrepare() => Ui.Run(async () =>
    {
        using var app = new TestApp(_x);
        await app.Pick(_x);
        var told = 0;
        var prepare = 0;
        app.Main.Target.Eject!.PropertyChanged += (_, e) => told += e.PropertyName == nameof(DriveEjectViewModel.CanEject) ? 1 : 0;
        app.Main.Target.Prepare!.PropertyChanged += (_, e) => prepare += e.PropertyName == nameof(DrivePrepareViewModel.CanPrepare) ? 1 : 0;

        void Tells(string what, Action does)
        {
            (told, prepare) = (0, 0);
            does();
            Assert.True(told > 0, what + " doesn't tell Eject.");
            Assert.True(prepare > 0, what + " doesn't tell Prepare for PS2.");
        }

        Tells("Apps' work", () => Private.Call(app.Main.Apps, "Begin", PageWork.Changes("wLaunchELF")));
        Tells("Apps' end", () => Private.Call(app.Main.Apps, "End"));
        Tells("Artwork's copy", () => Private.Call(app.Main.Artwork, "Begin", "STICK", _x.Root));
        Tells("Artwork's end", () => Private.Call(app.Main.Artwork, "End"));
        Tells("Installed Games' change", () => Private.Call(app.Main.Installed, "BeginWork", PageWork.Changes("removing games from the PS2")));
        Tells("Installed Games' end", () => Private.Call(app.Main.Installed, "SetConnecting", false));
        Tells("The saves backups' move", () => Private.Call(app.Main.Settings, "SetMovingSaves", true));
        Tells("The move's end", () => Private.Call(app.Main.Settings, "SetMovingSaves", false));
        Tells("The drive's games", () => Private.Call(app.Main.DriveGames, "Begin"));
        Tells("The drive's games' end", () => Private.Call(app.Main.DriveGames, "End"));
        Assert.True(app.Main.Target.Eject.CanEjectDrive(_x));
    });

    internal static InstallOptions Quiet { get; } = new(SendArtwork: false);

    internal static DriveSetup Setup(DriveTarget drive, DriveLoader loader = DriveLoader.Opl) => DriveSetupGuess.For(drive) with { Loader = loader };

    // Every file on a drive, by its path there.
    private static string[] Files(DriveTarget drive) =>
        [.. Directory.GetFiles(drive.Root, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(drive.Root, file)).Order(StringComparer.Ordinal)];

    private static LoaderAsset Asset(string name) => new(name, new Uri("https://example.invalid/" + name), 3, null);

    internal static string[] Isos(DriveTarget drive) => Directory.GetFiles(drive.Root, "*.iso", SearchOption.AllDirectories);

    /// <summary>An install that runs until its game is let go.</summary>
    internal static async Task<HeldGame> Running(TestApp app, DriveTarget drive, string id = "SLUS_200.09")
    {
        var game = new HeldGame(TestApp.Disc(id));
        _ = Install(app, drive, id, game);
        await game.Reading.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(app.Main.Install.IsInstalling);
        return game;
    }

    internal static Task Install(TestApp app, DriveTarget drive, string id, HeldGame game) => app.Main.Install.InstallNowAsync(
        InstallTarget.On(drive, Setup(drive)), app.Game(id, "Game " + id), _ => game, _ => { }, Quiet, CancellationToken.None);
}
