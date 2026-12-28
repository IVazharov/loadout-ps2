using System.Net;
using Loadout.Bay;
using Loadout.Cards;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Files;
using Loadout.Images;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// The pages against a PS2, the tests' fake Loadout Bay on a loopback address of its own: a change goes only to the PS2 its page shows, what was
/// typed and not saved comes back, and a job of the Files tab ends for every page.
/// </summary>
public sealed class Ps2Tests
{
    private const string AnotherId = "console_id=FEDCBA9876543210";

    private static int _last;

    [Fact]
    public Task RemoveGoesToNoOtherPs2ThanTheListsOwn() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host)) { Confirm = _ => true, AskText = TestApp.AddsIt };
        await Connect(app);
        app.Main.Installed.SetSelection([app.Main.Installed.Games[0]]);
        Assert.True(app.Main.Installed.CanRemove);

        Another(ps2);
        app.Main.Installed.RemoveCommand.Execute(null);
        await Ui.Until(() => app.Main.Installed.CanConnect && app.Main.Installed.Status.Kind != StatusKind.Busy);

        Assert.Equal(StatusKind.Warn, app.Main.Installed.Status.Kind);
        Assert.StartsWith("Another PS2 answers", app.Main.Installed.Status.Headline, StringComparison.Ordinal);
        Assert.Equal(2, ps2.Games.Count);

        // Connected again, it is that one's list.
        await Connect(app);
        app.Main.Installed.SetSelection([app.Main.Installed.Games[0]]);
        var asked = new List<string?>();
        app.Main.Installed.PropertyChanged += (_, _) =>
        {
            if (app.Main.Installed.Changing is not null)
            {
                asked.Add(app.Main.CloseWarning()?.Body);
            }
        };
        app.Main.Installed.RemoveCommand.Execute(null);
        await Ui.Until(() => ps2.Games.Count == 1 && app.Main.Installed.CanConnect);

        // Closing asked meanwhile, by what the page did.
        Assert.Contains(asked, said => said?.Contains("removing games from the PS2", StringComparison.Ordinal) == true);
    });

    [Fact]
    public Task ASavedListChangesItsOwnPs2AndOneWithoutAPs2SaysToConnect() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        SavedInstalledGames saved;
        using (var first = new TestApp(before => At(before, host)))
        {
            await Connect(first);
            saved = first.SavedList.Load()!;
            Assert.NotNull(saved.Ps2?.ConsoleKey);
        }

        using (var app = new TestApp(before =>
        {
            At(before, host);
            before.SavedList.Replace(saved.Games, saved.SavedAt, saved.Ps2);
        })
        { Confirm = _ => true })
        {
            app.Main.Installed.SetSelection([app.Main.Installed.Games[0]]);
            Assert.True(app.Main.Installed.CanRemove);
            Another(ps2);
            app.Main.Installed.RemoveCommand.Execute(null);
            await Ui.Until(() => app.Main.Installed.Status.Headline.StartsWith("Another PS2 answers", StringComparison.Ordinal));
            Assert.Equal(2, ps2.Games.Count);
        }

        using var old = new TestApp(before =>
        {
            At(before, host);
            before.SavedList.Replace(saved.Games, saved.SavedAt);
        });
        old.Main.Installed.SetSelection([old.Main.Installed.Games[0]]);
        Assert.False(old.Main.Installed.CanRemove);
        Assert.StartsWith("Connect first", old.Main.Installed.RemoveTip, StringComparison.Ordinal);
    });

    [Fact]
    public Task ATitleTypedAndNotSavedComesBackAfterTheListIsReadAgain() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host)) { AskText = TestApp.AddsIt };
        await Connect(app);
        // As the window's list does: a row that goes is no longer selected.
        app.Main.Installed.Games.CollectionChanged += (_, _) =>
        {
            if (app.Main.Installed.Games.Count == 0)
            {
                app.Main.Installed.SelectedGame = null;
            }
        };
        app.Main.Installed.SelectedGame = app.Main.Installed.Games[0];
        app.Main.Installed.EditorTitle = "A name of my own";
        var disc = app.Main.Installed.Games[0].DiscId;

        await Connect(app);

        app.Main.Installed.SelectedGame = app.Main.Installed.Games.Single(game => game.DiscId == disc);
        Assert.Equal("A name of my own", app.Main.Installed.EditorTitle);
        Assert.True(app.Main.Installed.IsDirty);

        // With another PS2's list they wait for their own.
        Another(ps2);
        await Connect(app);
        app.Main.Installed.SelectedGame = app.Main.Installed.Games.Single(game => game.DiscId == disc);
        Assert.NotEqual("A name of my own", app.Main.Installed.EditorTitle);
        ps2.ConsoleInfo = ps2.ConsoleInfo.Replace(AnotherId, "console_id=0123456789ABCDEF", StringComparison.Ordinal);
        app.Confirm = _ => true;
        await Connect(app);
        app.Main.Installed.SelectedGame = app.Main.Installed.Games.Single(game => game.DiscId == disc);
        Assert.Equal("A name of my own", app.Main.Installed.EditorTitle);
    });

    [Fact]
    public Task AnotherPs2AtTheAddressNeverComesUnderPs2SetupsChanges() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host));
        var shown = await OpenSetup(app);

        Assert.True(await (Task<bool>)Private.Call(app.Main.Setup, "ReadAgainAsync", host, "Saving", false, false)!);
        shown = app.Main.Setup.Snapshot!;
        Another(ps2);
        Assert.False(await (Task<bool>)Private.Call(app.Main.Setup, "ReadAgainAsync", host, "Saving", false, false)!);

        Assert.Same(shown, app.Main.Setup.Snapshot);
        Assert.Contains(app.Log.Recent, line => line.Contains("didn't read the PS2 again: Another PS2 answers", StringComparison.Ordinal));
    });

    [Fact]
    public Task AppsAndPs2SetupShareTheCopiesOnThisPc() => Ui.Run(() =>
    {
        // Without them a change of the Files tab cut short holds no Save of PS2 Setup and no menu written by Apps.
        using var app = new TestApp();

        Assert.NotNull(app.Main.Apps.PcCopies);
        Assert.Same(app.Main.Apps.PcCopies, app.Main.Setup.PcCopies);
    });

    [Fact]
    public Task AJobOfTheFilesTabEndsForEveryPage() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host))
        {
            Answer = _ => new QuestionAnswer(0, "My folder"),
        };
        await OpenSetup(app);
        app.Main.Setup.ShowsFilesTab = true;
        var tab = app.Main.Setup.Files;
        await Ui.Until(() => tab.ShowsFolder && app.Main.BayTurn.Holder is null);
        var closing = new List<string?>();
        app.Main.PropertyChanged += (_, _) =>
        {
            if (tab.JobRuns)
            {
                closing.Add(app.Main.CloseWarning()?.Body);
                Assert.NotNull(app.Main.UpdateWaits());
            }
        };

        Do(tab, FileCommand.NewFolder);
        await Ui.Until(() => !tab.JobRuns && ps2.PathFolders.Contains("mass0:/My folder"));
        await Ui.Until(() => tab.Files.Any(row => row.Name == "My folder") && app.Main.BayTurn.Holder is null);

        Assert.Contains(closing, said => said is not null);
        Assert.False(app.Main.HasCardActivity);
        Assert.Null(app.Main.CloseWarning());
        Assert.Null(app.Main.UpdateWaits());
        Assert.True(app.Main.Setup.IsIdle);
        Assert.NotEqual(StatusKind.Busy, app.Main.Setup.ShownStatus.Kind);
        Assert.Equal("My folder", Assert.Single(tab.Selected));

        // And the next one starts.
        app.Answer = _ => new QuestionAnswer(0, "Another");
        Do(tab, FileCommand.NewFolder);
        await Ui.Until(() => !tab.JobRuns && ps2.PathFolders.Contains("mass0:/Another"));
    });

    [Fact]
    public Task AJobOfTheFilesTabOnAnotherPs2ChangesNothingAndEnds() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host)) { Answer = _ => new QuestionAnswer(0, "My folder") };
        await OpenSetup(app);
        app.Main.Setup.ShowsFilesTab = true;
        var tab = app.Main.Setup.Files;
        await Ui.Until(() => tab.ShowsFolder && app.Main.BayTurn.Holder is null);

        Another(ps2);
        Do(tab, FileCommand.NewFolder);
        await Ui.Until(() => !tab.JobRuns && app.Main.Setup.IsIdle);

        Assert.DoesNotContain("mass0:/My folder", ps2.PathFolders);
        Assert.Null(app.Main.UpdateWaits());
    });

    [Fact]
    public Task AnInstallToThePs2EndsWithItsGameThereOrSaysWhyNot() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host));
        await Connect(app);
        var image = TestApp.Disc("SLUS_200.05");
        var install = app.Main.Install;
        await Queue(app, "SLUS_200.05");

        // Cancelled once its data is sent and Loadout Bay checks it: the game goes.
        ps2.CheckRunningReplies = 3;
        using (var hold = new BayHold(ps2))
        {
            install.InstallCommand.Execute(null);
            await Ui.Until(() => hold.IsHeld);
            Assert.True(install.IsInstalling);
            Assert.Contains("An install on the PS2", app.Main.CloseWarning()?.Body, StringComparison.Ordinal);
            install.CancelCommand.Execute(null);
        }

        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);
        Assert.Equal("Installed 0 of 1 game", install.Status.Headline);
        Assert.Contains("was cancelled", install.Status.Detail, StringComparison.Ordinal);
        Assert.Equal(StatusKind.Warn, install.Status.Kind);
        Assert.Single(ps2.CheckStops);
        await Ui.Until(() => install.CanInstall && app.Main.BayTurn.Holder is null);

        // The connection lost.
        ps2.HangUpOn = (BayWire.CommandInstallFinish, ps2.Commands.Count(command => command == BayWire.CommandInstallFinish) + 1);
        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);
        Assert.True(install.Status.Kind is StatusKind.Error or StatusKind.Warn, install.Status.Headline + " " + install.Status.Detail);
        ps2.HangUpOn = null;

        // Nothing goes on holding the PS2 or the page, and the same press installs it whole.
        await Ui.Until(() => install.CanInstall && app.Main.BayTurn.Holder is null);
        Assert.Null(app.Main.UpdateWaits());
        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);
        Assert.StartsWith("Installed 1 game", install.Status.Headline, StringComparison.Ordinal);
        Assert.Equal(image, ps2.Installed[..image.Length]);
    });

    [Fact]
    public Task SavesBackupsMoveToNoDriveBeingErased() => Ui.Run(async () =>
    {
        var y = TestApp.Drive("CARD", 0x2222);
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host), y) { Confirm = _ => true };
        await Connect(app);
        var folder = app.Main.Settings.SavesFolder;
        await Ui.Until(() => Directory.Exists(folder) && Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length > 0 && app.Main.UpdateWaits() is null);
        var there = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length;
        await app.Pick(y);
        var over = Erase(app);
        Task? prepare = null;
        app.Confirm = _ =>
        {
            if (prepare is null)
            {
                prepare = app.Main.Target.Prepare!.PrepareAsync(y);
                Ui.BehindAQuestion(() => app.Main.Target.Prepare.IsErasing);
            }

            return true;
        };

        // Its way there is Windows' folder dialog.
        var to = Path.Combine(y.Root, "Saves");
        await (Task)Private.Call(app.Main.Settings, "MoveSavesAsync", to)!;
        Assert.Equal("The saves backups can't move now", app.Questions[^1].Title);
        Assert.Equal(folder, app.Main.Settings.SavesFolder);
        Assert.Equal(there, Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length);
        Assert.False(Directory.Exists(to));

        over.SetResult(new PrepareResult(null, "no", true));
        await prepare!;
        await (Task)Private.Call(app.Main.Settings, "MoveSavesAsync", to)!;
        Assert.Equal(to, app.Main.Settings.SavesFolder);
        Assert.NotEmpty(Directory.GetFiles(to, "*", SearchOption.AllDirectories));
    });

    [Fact]
    public Task ASaveIsNotDeletedWhileTheDriveOfItsBackupIsErased() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host, settings => settings with { SavesFolder = Path.Combine(x.Root, "Saves") }), x);
        await OpenSetup(app);
        app.Main.Setup.ShowsCardsTab = true;
        var tab = app.Main.Setup.MemoryCards;
        CardItem? Card() => tab.Rows.OfType<CardItem>().FirstOrDefault(card => card.Card is not null && card.Read?.Saves.Count == 1);
        await Ui.Until(() => Card() is not null && app.Main.UpdateWaits() is null);
        tab.SelectedRow = Card();
        await Ui.Until(() => tab.Saves.Count == 1);
        tab.SelectSaves([tab.Saves[0]]);
        Assert.True(tab.DeleteItem.IsEnabled, tab.DeleteItem.Reason);
        var over = Erase(app);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        app.Confirm = _ => true;
        tab.DeleteItem.Run.Execute(null);
        await Ui.Until(() => !tab.JobRuns);
        Assert.Equal("Nothing was changed", app.Main.Setup.ShownStatus.Headline);
        Assert.Contains("it is being prepared for the PS2", app.Main.Setup.ShownStatus.Detail, StringComparison.Ordinal);
        Assert.True(HasSave(ps2));

        // Once that is over, the same press deletes it, its backup made first.
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
        await Ui.Until(() => app.Main.UpdateWaits() is null && tab.Saves.Count == 1);
        tab.SelectSaves([tab.Saves[0]]);
        app.Answer = _ => new QuestionAnswer(0, "");
        app.Confirm = _ => true;
        tab.DeleteItem.Run.Execute(null);
        await Ui.Until(() => !HasSave(ps2) && !tab.JobRuns);
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(x.Root, "Saves"), "*", SearchOption.AllDirectories));
    });

    [Fact]
    public Task AnInstallReplacesNoCardWhileTheDriveOfItsBackupIsErased() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        var card = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        ps2.Files[(BayFolder.Vmc, "SLUS_200.05_0.bin")] = card;
        var folder = Path.Combine(x.Root, "Saves");
        using var app = new TestApp(before => At(before, host, settings => settings with
        {
            SavesFolder = folder,
            InstallPage = new InstallOptions(SendArtwork: false, MemoryCards: true),
        }), x);
        await Connect(app);
        await Queue(app, "SLUS_200.05");
        await Ui.Until(() => app.Main.UpdateWaits() is null);
        var over = Erase(app);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        app.Confirm = _ => true;
        var install = app.Main.Install;

        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);

        // Both questions were answered with Replace: nothing was copied then, and the card is as it was.
        Assert.Contains(app.Questions, question => question.Title == "Replace the memory card with an empty one?");
        Assert.Equal("Nothing was installed", install.Status.Headline);
        Assert.Equal(StatusKind.Warn, install.Status.Kind);
        Assert.Contains("it is being prepared for the PS2", install.Status.Detail, StringComparison.Ordinal);
        Assert.Same(card, ps2.Files[(BayFolder.Vmc, "SLUS_200.05_0.bin")]);
        Assert.Empty(ps2.InstallRequests);
        Assert.False(Directory.Exists(folder));

        // Once that is over, the same press backs the card up and replaces it.
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
        await Ui.Until(() => install.CanInstall && app.Main.UpdateWaits() is null);
        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);
        Assert.StartsWith("Installed 1 game", install.Status.Headline, StringComparison.Ordinal);
        Assert.NotEqual(card, ps2.Files[(BayFolder.Vmc, "SLUS_200.05_0.bin")]);
        Assert.Contains(Directory.GetFiles(folder, "*", SearchOption.AllDirectories), file => new FileInfo(file).Length >= card.Length / 2);
    });

    [Fact]
    public Task AnInstallThatKeepsTheCardsGoesOnWhileTheSavesFoldersDriveIsErased() => Ui.Run(async () =>
    {
        // It makes no backup, so nothing of it is on that drive.
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        var card = CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves);
        ps2.Files[(BayFolder.Vmc, "SLUS_200.05_0.bin")] = card;
        using var app = new TestApp(before => At(before, host, settings => settings with
        {
            SavesFolder = Path.Combine(x.Root, "Saves"),
            InstallPage = new InstallOptions(SendArtwork: false, MemoryCards: true),
        }), x);
        await Connect(app);
        await Queue(app, "SLUS_200.05");
        await Ui.Until(() => app.Main.UpdateWaits() is null);
        var over = Erase(app);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        var install = app.Main.Install;

        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);

        Assert.StartsWith("Installed 1 game", install.Status.Headline, StringComparison.Ordinal);
        Assert.Same(card, ps2.Files[(BayFolder.Vmc, "SLUS_200.05_0.bin")]);
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
    });

    [Fact]
    public Task AnExportHoldsTheDriveItGoesToAndNoneBeingErasedGetsOne() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host), x);
        await OpenSetup(app);
        app.Main.Setup.ShowsCardsTab = true;
        var tab = app.Main.Setup.MemoryCards;
        CardItem? Card() => tab.Rows.OfType<CardItem>().FirstOrDefault(card => card.Card is not null && card.Read?.Saves.Count == 1);
        await Ui.Until(() => Card() is not null && app.Main.UpdateWaits() is null);
        tab.SelectedRow = Card();
        await Ui.Until(() => tab.Saves.Count == 1);
        tab.SelectSaves([tab.Saves[0]]);
        var to = Path.Combine(x.Root, "mine.psu");
        var over = Erase(app);
        Task? prepare = null;
        tab.ExportTo = _ =>
        {
            if (prepare is null)
            {
                prepare = app.Main.Target.Prepare!.PrepareAsync(x);
                Ui.BehindAQuestion(() => app.Main.Target.Prepare.IsErasing);
            }

            return new ExportPlace(to, false);
        };

        tab.ExportItem.Run.Execute(null);
        await Ui.Until(() => prepare is not null && !tab.JobRuns);
        Assert.Equal("Nothing was changed", app.Main.Setup.ShownStatus.Headline);
        Assert.False(File.Exists(to));

        over.SetResult(new PrepareResult(null, "no", true));
        await prepare!;
        await Ui.Until(() => app.Main.UpdateWaits() is null);
        var held = false;
        app.Main.Target.Eject!.PropertyChanged += (_, _) => held |= tab.JobRuns && !app.Main.Target.Eject.CanEjectDrive(x);
        tab.ExportItem.Run.Execute(null);
        await Ui.Until(() => !tab.JobRuns && File.Exists(to));
        Assert.True(held, "The drive could be ejected while the file was written there.");
        Assert.True(app.Main.Target.Eject.CanEjectDrive(x));
    });

    // Where Settings has no address and nothing may be searched for, each page's Connect says where to enter it, with the way there.
    [Fact]
    public Task WithoutAnAddressConnectSaysWhereToEnterIt() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var (games, apps, setup) = (app.Main.Installed, app.Main.Apps, app.Main.Setup);
        games.ConnectCommand.Execute(null);
        apps.RefreshCommand.Execute(null);
        setup.ConnectCommand.Execute(null);
        await Ui.Until(() => !games.IsConnectRunning && setup.IsIdle && !apps.IsBusy);
        await Ui.Idle();
        Assert.All(new[] { games.Status, apps.Status, setup.ShownStatus }, status =>
        {
            Assert.Equal(("No PS2 address", "In Settings, enter the address Loadout Bay shows on the TV."), (status.Headline, status.Detail));
            Assert.Equal(Loadout.Setup.SetupTexts.SettingsLink, status.Link);
        });
        Assert.Empty(app.Questions);
    });

    // A Loadout Bay started from the stick is offered its place on the hard disk once its games are read. The yes goes only to that PS2.
    [Fact]
    public Task ALoadoutBayStartedFromTheStickIsOfferedThePlaceOnTheHardDisk() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host)) { Confirm = _ => true };
        const string OnDisk = "bay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n";
        ps2.ConsoleInfo += OnDisk;
        await Connect(app);
        var games = app.Main.Installed;
        Assert.False(games.OffersPutBay);

        ps2.ConsoleInfo = ps2.ConsoleInfo.Replace(OnDisk, "bay=mass0:/loadout-bay.elf\n", StringComparison.Ordinal);
        await Connect(app);
        await Ui.Until(() => games.OffersPutBay && app.Main.BayTurn.Holder is null && app.Main.UpdateWaits() is null);
        Assert.NotEmpty(games.PutBayLine);

        var asked = ps2.Commands.Count(command => command is BayWire.CommandPathWrite or BayWire.CommandPathCommit);
        Another(ps2);
        games.PutBayCommand.Execute(null);
        await Ui.Until(() => !games.IsPuttingBay && app.Main.BayTurn.Holder is null);
        await Ui.Idle();
        Assert.StartsWith("Another PS2 answers", games.Status.Headline, StringComparison.Ordinal);
        Assert.Equal(asked, ps2.Commands.Count(command => command is BayWire.CommandPathWrite or BayWire.CommandPathCommit));
    });

    [Fact]
    public Task NothingIsDeletedFromThePs2WhileTheDriveOfItsCopyIsErased() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        var folder = Path.Combine(x.Root, "Files");
        using var app = new TestApp(before => At(before, host, settings => settings with { FilesFolder = folder }), x);
        var tab = await OpenFiles(app);
        tab.Select(["notes.txt"]);
        var over = Erase(app);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        var asked = app.Questions.Count;

        Do(tab, FileCommand.Delete);
        await Ui.Until(() => !tab.JobRuns);
        await Ui.Idle();

        Assert.Equal("Nothing was changed", app.Main.Setup.ShownStatus.Headline);
        Assert.Contains("it is being prepared for the PS2", app.Main.Setup.ShownStatus.Detail, StringComparison.Ordinal);
        Assert.Equal(asked, app.Questions.Count);
        Assert.Contains("mass0:/notes.txt", ps2.PathFiles.Keys);
        Assert.True(app.Main.Setup.IsIdle);
        Assert.False(Directory.Exists(folder));

        // Nor does a drop replace it, whose old version would be copied there too.
        var was = ps2.PathFiles["mass0:/notes.txt"];
        var dropped = Path.Combine(Directory.CreateDirectory(Path.Combine(app.Folder, "from")).FullName, "notes.txt");
        File.WriteAllText(dropped, "new");
        tab.Drop(new DropInto(Place.Stick, string.Empty), [dropped]);
        await Ui.Until(() => !tab.JobRuns);
        await Ui.Idle();
        Assert.Equal(("Nothing was changed", asked), (app.Main.Setup.ShownStatus.Headline, app.Questions.Count));
        Assert.Equal(was, ps2.PathFiles["mass0:/notes.txt"]);
        Assert.False(Directory.Exists(folder));

        // Once that is over, the same press deletes it, its copy made first.
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
        Do(tab, FileCommand.Delete);
        await Ui.Until(() => !tab.JobRuns && !ps2.PathFiles.ContainsKey("mass0:/notes.txt"));
        Assert.Contains(Directory.GetFiles(folder, "*", SearchOption.AllDirectories), file => file.EndsWith("notes.txt", StringComparison.Ordinal));
    });

    [Fact]
    public Task AnAppGoesFromThePs2WithACopyOnThisPcAndItsQuestionNamesTheSaves() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        var save = new byte[8192];
        new Random(5).NextBytes(save);
        PutApp(ps2, "SNES", "SNESticle", ("saves/Zelda.srm", save));
        PutApp(ps2, "SMS", "SMS");
        using var app = new TestApp(before => At(before, host, settings => settings with { FilesFolder = before.Made("PS2 Files") }));
        var page = await OpenApps(app, "SNESticle");
        var whole = ps2.PathFiles.Where(file => file.Key.Contains("/APPS/SNES/", StringComparison.Ordinal)).ToDictionary(file => Path.GetFileName(file.Key), file => file.Value);
        var closing = new List<string?>();
        page.PropertyChanged += (_, _) => closing.Add(page.IsBusy ? app.Main.CloseWarning()?.Body : null);
        app.Answer = _ => null;

        page.RemoveCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && app.Questions.Exists(IsRemove));

        // A no leaves all as it was.
        var asked = Assert.Single(app.Questions, each => IsRemove(each));
        Assert.Equal(("Remove SNESticle from the PS2?", "_Remove", false), (asked.Title, asked.ConfirmLabel, asked.Destructive));
        Assert.StartsWith("Loadout copies it to this PC first, then deletes it from APPS in +OPL.", asked.Body, StringComparison.Ordinal);
        Assert.Contains("saves/Zelda.srm may hold saves.", asked.Body, StringComparison.Ordinal);
        Assert.StartsWith("The copies go to ", asked.Note, StringComparison.Ordinal);
        Assert.Contains(@"PS2 Files\", asked.Note, StringComparison.Ordinal);
        Assert.Contains("hdd0:+OPL/APPS/SNES/saves/Zelda.srm", ps2.PathFiles.Keys);
        Assert.Empty(Directory.GetFiles(Path.Combine(app.Folder, "PS2 Files"), "*", SearchOption.AllDirectories));

        app.Answer = _ => new QuestionAnswer(0, "");
        page.RemoveCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Ok);

        Assert.DoesNotContain(ps2.PathFiles.Keys, path => path.Contains("/APPS/SNES/", StringComparison.Ordinal));
        Assert.Contains("hdd0:+OPL/APPS/SMS/BOOT.ELF", ps2.PathFiles.Keys);
        Assert.DoesNotContain(page.Apps, row => row.View.App?.Title == "SNESticle");
        var copies = Directory.GetFiles(Path.Combine(app.Folder, "PS2 Files"), "*", SearchOption.AllDirectories).ToDictionary(file => Path.GetFileName(file)!, File.ReadAllBytes);
        Assert.Equal(whole.OrderBy(file => file.Key, StringComparer.Ordinal), copies.OrderBy(file => file.Key, StringComparer.Ordinal));
        Assert.Equal(("SNESticle is no longer on the PS2", "Show on this PC"), (page.Status.Headline, page.Status.Link));
        Assert.StartsWith("Its copy is on this PC, in ", page.Status.Detail, StringComparison.Ordinal);
        Assert.True(Directory.Exists(page.Status.Files?.ShowOnPc), page.Status.Files?.ShowOnPc);

        // Closing asks meanwhile, by what the page does.
        Assert.Contains("Loadout is removing SNESticle from the PS2. Closing stops it: what is deleted by then stays deleted.", closing);

        // The copies gone from this PC, the link says so on this page.
        Directory.Delete(Path.Combine(app.Folder, "PS2 Files"), recursive: true);
        app.Main.FollowFiles(page.Status.Files!, second: false);
        await Ui.Until(() => page.Status.Headline == "The copy isn't there any more");

        static bool IsRemove(Question question) => question.Title.StartsWith("Remove ", StringComparison.Ordinal);
    });

    // Another PS2 that answers at the address by then, before the press or while the question stands, keeps its app of that name.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AnAppIsRemovedFromNoOtherPs2ThanTheListsOwn(bool behindTheQuestion) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        PutApp(ps2, "SNES", "SNESticle", ("Zelda.srm", new byte[100]));
        using var app = new TestApp(before => At(before, host, settings => settings with { FilesFolder = before.Made("PS2 Files") }));
        var page = await OpenApps(app, "SNESticle");
        var there = ps2.PathFiles.Keys.ToList();
        app.Answer = _ =>
        {
            Another(ps2);
            return new QuestionAnswer(0, "");
        };
        if (!behindTheQuestion)
        {
            Another(ps2);
        }

        page.RemoveCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind is StatusKind.Warn or StatusKind.Error);

        Assert.StartsWith("Another PS2 answers at ", page.Status.Headline, StringComparison.Ordinal);
        Assert.Equal(there, ps2.PathFiles.Keys);
        Assert.Equal(behindTheQuestion ? 1 : 0, app.Questions.Count(question => question.Title.StartsWith("Remove ", StringComparison.Ordinal)));
    });

    [Fact]
    public Task AnAppIsNotRemovedWhileTheDriveOfItsCopyIsErased() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        PutApp(ps2, "SNES", "SNESticle", ("Zelda.srm", new byte[100]));
        var folder = Path.Combine(x.Root, "Files");
        using var app = new TestApp(before => At(before, host, settings => settings with { FilesFolder = folder }), x);
        var page = await OpenApps(app, "SNESticle");
        var over = Erase(app);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        var asked = app.Questions.Count;

        page.RemoveCommand.Execute(null);
        await Ui.Until(() => page.IsIdle);
        await Ui.Idle();

        Assert.Equal(("SNESticle wasn't removed", asked), (page.Status.Headline, app.Questions.Count));
        Assert.Equal(
            "Loadout copies what it deletes or replaces to this PC first, and the drive of those copies is busy: it is being prepared for the PS2.", page.Status.Detail);
        Assert.Contains("hdd0:+OPL/APPS/SNES/Zelda.srm", ps2.PathFiles.Keys);
        Assert.False(Directory.Exists(folder));
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;

        // From the press on, its question included, that drive is neither erased nor ejected.
        var free = new List<bool>();
        app.Answer = _ =>
        {
            free.Add(app.Main.Target.Eject!.CanEjectDrive(x));
            return new QuestionAnswer(0, "");
        };
        page.RemoveCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Ok);
        Assert.Equal([false], free);
        Assert.True(app.Main.Target.Eject!.CanEjectDrive(x));
        Assert.DoesNotContain("hdd0:+OPL/APPS/SNES/Zelda.srm", ps2.PathFiles.Keys);
        Assert.Contains(Directory.GetFiles(folder, "*", SearchOption.AllDirectories), file => file.EndsWith("Zelda.srm", StringComparison.Ordinal));
    });

    [Fact]
    public Task AnAppWithASaveThatCantBeCopiedStaysAndTheFilesTabShowsIt() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        PutApp(ps2, "SNES", "SNESticle", ("Zelda.srm", new byte[100]));
        ps2.PathReadStatus = path => path.EndsWith("Zelda.srm", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        using var app = new TestApp(before => At(before, host, settings => settings with { FilesFolder = before.Made("PS2 Files") })) { Answer = _ => new QuestionAnswer(0, "") };
        var page = await OpenApps(app, "SNESticle");
        var there = ps2.PathFiles.Keys.ToList();

        page.RemoveCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Error);

        Assert.Equal(there, ps2.PathFiles.Keys);
        Assert.Contains(page.Apps, row => row.View.App?.Title == "SNESticle");
        Assert.Equal("Show in Files", page.Status.Link);
        app.Main.FollowLink(page.Status.Link);

        // PS2 Setup wasn't opened yet: it reads the PS2, then shows the app's folder.
        var files = app.Main.Setup.Files;
        Assert.Same(app.Main.Setup, app.Main.SelectedPage?.Content);
        await Ui.Until(() => app.Main.Setup.IsIdle && files.ShowsFolder && files.Selected is ["SNES"] && app.Main.BayTurn.Holder is null);
        Assert.True(app.Main.Setup.ShowsFilesTab);
    });

    // Apps alone is connected, as after a start on that page: what its link asks for is on PS2 Setup, which connects to that PS2 by itself, once. Also
    // where PS2 Setup still shows another PS2, which had the address before.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ShowInFilesOnAppsConnectsPs2SetupToThatPs2(bool showsAnother) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        PutApp(ps2, "SNES", "SNESticle", ("Zelda.srm", new byte[100]));
        ps2.PathReadStatus = path => path.EndsWith("Zelda.srm", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        using var app = new TestApp(before => At(before, host, settings => settings with { FilesFolder = before.Made("PS2 Files") })) { Answer = _ => new QuestionAnswer(0, ""), AskText = TestApp.AddsIt };
        if (showsAnother)
        {
            await OpenSetup(app);
            Another(ps2);
        }

        var page = await RemovalRefused(app);
        Assert.Equal(showsAnother, app.Main.Installed.IsConnected);

        app.Main.FollowLink(page.Status.Link!);

        var (setup, files) = (app.Main.Setup, app.Main.Setup.Files);
        Assert.Same(setup, app.Main.SelectedPage?.Content);
        await Ui.Until(() => setup.IsIdle && files.ShowsFolder && files.Selected is ["SNES"] && app.Main.BayTurn.Holder is null);
        Assert.Equal((true, page.ListedOn!.ConsoleKey), (setup.ShowsFilesTab, setup.Snapshot!.Info.ConsoleKey));
    });

    // The PS2 that answers then is another one: it is asked about, once, and the tab stands on nothing of it.
    [Fact]
    public Task ShowInFilesOnAppsSaysThatAnotherPs2Answers() => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        PutApp(ps2, "SNES", "SNESticle", ("Zelda.srm", new byte[100]));
        ps2.PathReadStatus = path => path.EndsWith("Zelda.srm", StringComparison.Ordinal) ? BayWire.StatusIo : 0;
        using var app = new TestApp(before => At(before, host, settings => settings with { FilesFolder = before.Made("PS2 Files") })) { Answer = _ => new QuestionAnswer(0, "") };
        var page = await RemovalRefused(app);
        Another(ps2);
        var setup = app.Main.Setup;
        var reads = 0;
        setup.SnapshotChanged += (_, _) => reads++;

        app.Main.FollowLink(page.Status.Link!);

        // Asked once whether it is added: not now, so nothing of it is shown.
        await Ui.Until(() => setup.IsIdle && setup.ShownStatus.Detail == "The PS2 at " + host + " wasn't added." && app.Main.BayTurn.Holder is null);
        Assert.Equal((StatusKind.Idle, "Not connected"), (setup.ShownStatus.Kind, setup.ShownStatus.Headline));
        Assert.Null(setup.Snapshot);
        Assert.False(setup.Files.Selected is ["SNES"]);
        await Task.Delay(300);
        await Ui.Idle();
        Assert.Equal((0, true), (reads, setup.IsIdle));
        Assert.Single(app.Questions, question => question.Title == Ps2Texts.AddTitle);
    });

    [Theory]
    [InlineData("connects")]
    [InlineData("another address")]
    [InlineData("installs")]
    [InlineData("reads")]
    public Task OpenFilesOnAppsConnectsPs2SetupToo(string how) => Ui.Run(async () =>
    {
        using var ps2 = Ps2(out var host);
        using var other = Ps2(out var there);
        using var app = new TestApp(before => At(before, host));
        var page = await ConnectApps(app);
        var setup = app.Main.Setup;
        using var goes = new ManualResetEventSlim();
        if (how == "another address")
        {
            app.Main.Settings.Host = there;
        }
        else if (how == "reads")
        {
            Holds(BayWire.CommandListGames);
            app.Main.Installed.ConnectCommand.Execute(null);
            await Ui.Until(() => app.Main.Installed.IsConnectRunning && app.Main.BayTurn.Holder is not null);
        }
        else if (how == "installs")
        {
            Holds(BayWire.CommandInstallBegin);
            await Queue(app, "SLUS_200.05");
            app.Main.Install.InstallCommand.Execute(null);
            await Ui.Until(() => app.Main.Install.IsInstalling);
            app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        }

        app.Main.FollowLink(Loadout.Files.FilesTexts.OpenFiles);
        Assert.Equal((true, setup), (setup.ShowsFilesTab, app.Main.SelectedPage?.Content));
        if (how == "connects")
        {
            await Ui.Until(() => setup.IsIdle && setup.Files.ShowsFolder && app.Main.BayTurn.Holder is null);
            Assert.Equal(page.ListedOn!.ConsoleKey, setup.Snapshot!.Info.ConsoleKey);
            return;
        }

        // An install has Loadout Bay, which the tab says; and the PS2 at another address typed since isn't the one the page is of.
        await Ui.Idle();
        await Task.Delay(200);
        await Ui.Idle();
        Assert.Null(setup.Snapshot);
        Assert.Empty(other.Commands);
        if (how == "installs")
        {
            Assert.Equal(Loadout.Files.FilesTexts.InstallingCard.Headline, setup.Files.CardTitle);
            Assert.NotEqual(StatusKind.Warn, setup.ShownStatus.Kind);
            goes.Set();
            await Ui.Until(() => !app.Main.Install.IsInstalling && app.Main.BayTurn.Holder is null);
        }
        else if (how == "reads")
        {
            // Installed Games reads the PS2: the tab says so, and reads it itself once that is over.
            Assert.Equal((StatusKind.Warn, Loadout.Setup.SetupTexts.Busy.Headline), (setup.ShownStatus.Kind, setup.ShownStatus.Headline));
            goes.Set();
            await Ui.Until(() => setup.IsIdle && setup.Files.ShowsFolder && app.Main.BayTurn.Holder is null);
        }

        void Holds(uint which) => ps2.BeforeCommand = command =>
        {
            if (command == which)
            {
                goes.Wait(TimeSpan.FromSeconds(30));
            }
        };
    });

    // SNESticle's removal, which a save that can't be read keeps from beginning, with the link to its folder.
    private static async Task<AppsViewModel> RemovalRefused(TestApp app)
    {
        var page = await ConnectApps(app);
        page.SelectedApp = page.Apps.Single(row => row.View.App?.Title == "SNESticle");
        page.RemoveCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Error);
        Assert.Equal("Show in Files", page.Status.Link);
        return page;
    }

    // Apps connected by itself.
    private static async Task<AppsViewModel> ConnectApps(TestApp app)
    {
        var page = app.Main.Apps;
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        await Ui.Idle();
        page.RefreshCommand.Execute(null);
        await Ui.Until(() => page.ShowsList && page.IsIdle && app.Main.BayTurn.Holder is null && app.Main.UpdateWaits() is null);
        return page;
    }

    [Fact]
    public Task FilesAreCopiedToAnotherDriveWhileThatOfTheFilesBackupsIsErased() => Ui.Run(async () =>
    {
        // Copy to this PC deletes and replaces nothing on the PS2, so it keeps nothing in the files backups.
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        var folder = Path.Combine(x.Root, "Files");
        using var app = new TestApp(before => At(before, host, settings => settings with { FilesFolder = folder }), x);
        var tab = await OpenFiles(app);
        tab.Select(["notes.txt"]);
        var over = Erase(app);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        var to = Directory.CreateDirectory(Path.Combine(app.Folder, "to")).FullName;
        var madeThere = true;
        tab.PickFolder = (_, _) =>
        {
            madeThere = Directory.Exists(folder);
            return to;
        };

        Do(tab, FileCommand.CopyToPc);
        await Ui.Until(() => !tab.JobRuns);
        await Ui.Idle();

        Assert.Equal(ps2.PathFiles["mass0:/notes.txt"], File.ReadAllBytes(Path.Combine(to, "notes.txt")));
        Assert.Equal("Copied notes.txt to this PC", app.Main.Setup.ShownStatus.Headline);

        // The dialog starts in the files backups the first time, and makes that folder for it: not on a drive that is erased.
        Assert.False(madeThere);
        Assert.False(Directory.Exists(folder));

        // Onto the drive that is erased it isn't copied.
        tab.PickFolder = (_, _) => x.Root;
        Do(tab, FileCommand.CopyToPc);
        await Ui.Until(() => !tab.JobRuns);
        Assert.Equal("Nothing was copied", app.Main.Setup.ShownStatus.Headline);
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
    });

    [Fact]
    public Task NothingIsCopiedToAFolderWhoseDriveBeganToBeErasedBehindTheDialog() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        var folder = Directory.CreateDirectory(Path.Combine(x.Root, "Here")).FullName;

        // The last copy went to a server that is off: no dialog starts there, and it isn't even asked for.
        using var app = new TestApp(before =>
        {
            At(before, host);
            new UiStateStore(before.Database).Set("files.copiedTo", @"\\127.0.0.1\loadout-no-such-share\Here");
        }, x);
        var tab = await OpenFiles(app);
        tab.Select(["notes.txt"]);
        var over = Erase(app);
        Task? prepare = null;
        var starts = new List<string>();
        tab.PickFolder = (_, start) =>
        {
            starts.Add(start);
            if (prepare is null)
            {
                prepare = app.Main.Target.Prepare!.PrepareAsync(x);
                Ui.BehindAQuestion(() => app.Main.Target.Prepare.IsErasing);
            }

            return folder;
        };

        Do(tab, FileCommand.CopyToPc);
        await Ui.Until(() => prepare is not null && !tab.JobRuns);
        await Ui.Idle();

        Assert.Equal("Nothing was copied", app.Main.Setup.ShownStatus.Headline);
        Assert.Contains("it is being prepared for the PS2", app.Main.Setup.ShownStatus.Detail, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(folder));

        over.SetResult(new PrepareResult(null, "no", true));
        await prepare!;

        // While it is copied there, the drive stays in, though the files backups' folder is on another.
        var free = new List<bool>();
        app.Main.Setup.PropertyChanged += (_, _) =>
        {
            if (starts.Count == 2 && tab.JobRuns)
            {
                free.Add(app.Main.Target.Eject!.CanEjectDrive(x));
            }
        };
        Do(tab, FileCommand.CopyToPc);
        await Ui.Until(() => !tab.JobRuns && File.Exists(Path.Combine(folder, "notes.txt")));
        await Ui.Until(() => app.Main.Setup.IsIdle);
        Assert.NotEmpty(free);
        Assert.DoesNotContain(true, free);
        Assert.True(app.Main.Target.Eject!.CanEjectDrive(x));
        Do(tab, FileCommand.CopyToPc);
        await Ui.Until(() => starts.Count == 3 && !tab.JobRuns);

        // The folder refused wasn't kept as the last one; the one copied to is.
        Assert.Equal(["", "", folder], starts);
    });

    [Fact]
    public Task ACardOnADriveBeingErasedIsNotChanged() => Ui.Run(async () =>
    {
        // The saves folder is on another drive: the job asks about the drive whose card it changes too.
        var x = TestApp.Drive("STICK", 0x1111);
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(x.Root, "VMC")).FullName, "Mine.bin");
        File.WriteAllBytes(file, CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves));
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host), x);
        await OpenSetup(app);
        app.Main.Setup.ShowsCardsTab = true;
        var tab = app.Main.Setup.MemoryCards;
        CardItem? Card() => tab.Rows.OfType<CardItem>().FirstOrDefault(card => card.Kind == CardItemKind.OplOnDrive && card.Read?.Saves.Count == 3);
        await Ui.Until(() => Card() is not null && app.Main.UpdateWaits() is null);
        tab.SelectedRow = Card();
        await Ui.Until(() => tab.Saves.Count == 3);
        tab.SelectSaves([tab.Saves[0]]);
        Assert.True(tab.DeleteItem.IsEnabled, tab.DeleteItem.Reason);
        var there = File.ReadAllBytes(file);
        var over = Erase(app);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        app.Confirm = _ => true;

        tab.DeleteItem.Run.Execute(null);
        await Ui.Until(() => !tab.JobRuns);

        Assert.Equal("Nothing was changed", app.Main.Setup.ShownStatus.Headline);
        Assert.Contains("it is being prepared for the PS2", app.Main.Setup.ShownStatus.Detail, StringComparison.Ordinal);
        Assert.Equal(there, File.ReadAllBytes(file));

        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
        await Ui.Until(() => app.Main.UpdateWaits() is null && tab.Saves.Count == 3);
        tab.SelectSaves([tab.Saves[0]]);
        var held = false;
        app.Main.Target.Eject!.PropertyChanged += (_, _) => held |= tab.JobRuns && !app.Main.Target.Eject.CanEjectDrive(x);
        Assert.True(tab.DeleteItem.IsEnabled, tab.DeleteItem.Reason);
        tab.DeleteItem.Run.Execute(null);
        Assert.True(tab.JobRuns, "The second delete didn't begin.");
        await Ui.Until(() => !tab.JobRuns);
        Assert.True(app.Main.Setup.ShownStatus.Kind == StatusKind.Ok, app.Main.Setup.ShownStatus.Headline + ": " + app.Main.Setup.ShownStatus.Detail);
        await Ui.Until(() => tab.Saves.Count == 2);
        Assert.NotEqual(there, File.ReadAllBytes(file));
        Assert.True(held, "The drive could be ejected while its card was written.");
    });

    // Pressed right after another job, while the tab still reads that card again, or its icons: the delete waits for that read, which has the file
    // open. It ended with "Mine changed since Loadout read it", which nobody had done; and the test above met it once in many runs.
    [Theory]
    [InlineData("_pcRead")]
    [InlineData("_driveLoop")]
    [InlineData("_iconRead")]
    [InlineData("_dragReads")]
    public Task ACardTheTabStillReadsIsChangedOnceItWasRead(string reads) => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(x.Root, "VMC")).FullName, "Mine.bin");
        File.WriteAllBytes(file, CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves));
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host), x) { Confirm = _ => true };
        await OpenSetup(app);
        app.Main.Setup.ShowsCardsTab = true;
        var tab = app.Main.Setup.MemoryCards;
        CardItem? Card() => tab.Rows.OfType<CardItem>().FirstOrDefault(card => card.Kind == CardItemKind.OplOnDrive && card.Read?.Saves.Count == 3);
        await Ui.Until(() => Card() is not null && app.Main.UpdateWaits() is null);
        tab.SelectedRow = Card();
        await Ui.Until(() => tab.Saves.Count == 3 && Reads().All(read => read.IsCompleted));

        // The read, held with the file open as each has it.
        var goes = new TaskCompletionSource();
        var held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        async Task ReadAsync()
        {
            await goes.Task;
            held.Dispose();
        }

        Private.Set(tab, reads, ReadAsync());
        tab.SelectSaves([tab.Saves[0]]);
        tab.DeleteItem.Run.Execute(null);
        Assert.True(tab.JobRuns);
        await Task.Delay(500);
        await Ui.Idle();

        // It waits, and Cancel is there for it.
        Assert.True(tab.JobRuns, app.Main.Setup.ShownStatus.Headline + ": " + app.Main.Setup.ShownStatus.Detail);
        Assert.True(app.Main.Setup.CanCancel);
        if (reads == "_dragReads")
        {
            // A read of the drives' cards that begins meanwhile, as with another drive plugged in, leaves this card to the job's end.
            var was = Card()!.Read;
            Private.Call(tab, "ReadDriveCards");
            await (Task)Private.Get(tab, "_driveLoop")!;
            await Ui.Idle();
            Assert.Same(was, Card()!.Read);
        }

        goes.SetResult();
        await Ui.Until(() => !tab.JobRuns);
        Assert.True(app.Main.Setup.ShownStatus.Kind == StatusKind.Ok, app.Main.Setup.ShownStatus.Headline + ": " + app.Main.Setup.ShownStatus.Detail);
        await Ui.Until(() => tab.Saves.Count == 2);

        IEnumerable<Task> Reads() => TheTabsReads.Select(field => (Task)Private.Get(tab, field)!);
    });

    // Delete… is on again as the job ends, and the card is read again only after, 0.8 s later on a stick: the save stayed in the list until then, was asked
    // about again, and ended in red with "There is no such folder on the card", though it was deleted.
    [Fact]
    public Task ASaveJustDeletedLeavesTheListAtOnce() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(x.Root, "VMC")).FullName, "Mine.bin");
        File.WriteAllBytes(file, CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves));
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host), x) { Confirm = _ => true };
        await OpenSetup(app);
        app.Main.Setup.ShowsCardsTab = true;
        var tab = app.Main.Setup.MemoryCards;
        CardItem Card() => tab.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.OplOnDrive);
        await Ui.Until(() => tab.Rows.OfType<CardItem>().Any(card => card.Kind == CardItemKind.OplOnDrive && card.Read?.Saves.Count == 3) && app.Main.UpdateWaits() is null);
        tab.SelectedRow = Card();
        await Ui.Until(() => tab.Saves.Count == 3 && TheTabsReads.All(field => ((Task)Private.Get(tab, field)!).IsCompleted));
        app.Answer = question => new(0, string.Empty) { First = question.FirstPicker is null ? null : 0 };
        var titles = tab.Saves.Select(save => save.Row.Name).ToList();
        var was = Card().Read;

        // A slow stick: nothing is read until it says so.
        Private.Set(tab, "_pcBusy", true);
        await DeleteFirst();
        Assert.Same(was, Card().Read);
        Assert.Equal(titles[1..], tab.Saves.Select(save => save.Row.Name));

        // Pressed at once, with nothing chosen, it is off; and the next one goes too.
        Assert.False(tab.DeleteItem.IsEnabled);
        await DeleteFirst();
        Assert.Contains(titles[1], app.Questions[^1].Title + app.Questions[^1].Body, StringComparison.Ordinal);
        Assert.Equal(titles[2..], tab.Saves.Select(save => save.Row.Name));

        // The last one put back before the read is there again.
        app.Main.Setup.FollowCardLink(app.Main.Setup.ShownStatus.CardLink!);
        await Ended();
        Assert.Equal(titles[1..], tab.Saves.Select(save => save.Row.Name));

        // Its backups on this PC go from their list as fast.
        Private.Set(tab, "_pcBusy", false);
        await (Task)Private.Call(tab, "ReadThisPcAsync")!;
        await Ui.Until(() => Card().Read is { Saves.Count: 2 } && tab.Saves.Count == 2);
        Assert.Equal(titles[1..], tab.Saves.Select(save => save.Row.Name));
        tab.SelectedRow = tab.Rows.OfType<CardItem>().Single(card => card.Kind == CardItemKind.Backups);
        await Ui.Until(() => tab.Saves.Count > 0);
        Private.Set(tab, "_pcBusy", true);
        var others = tab.Saves.Skip(1).Select(save => save.Key).ToList();
        tab.SelectSaves([tab.Saves[0]]);

        // Not where they are here still, as another program has them open: they stay listed too.
        var open = Directory.GetFiles(app.Main.Settings.SavesFolder, "*.psu", SearchOption.AllDirectories).Select(each => new FileStream(each, FileMode.Open, FileAccess.Read, FileShare.Read)).ToList();
        Assert.NotEmpty(open);
        tab.DeleteBackupsItem.Run.Execute(null);
        await Ended(StatusKind.Error);
        open.ForEach(each => each.Dispose());
        Assert.Equal(others, tab.Saves.Skip(1).Select(save => save.Key));
        Assert.Equal(others.Count + 1, tab.Saves.Count);
        tab.SelectSaves([tab.Saves[0]]);
        tab.DeleteBackupsItem.Run.Execute(null);
        await Ended();
        Assert.Equal(others, tab.Saves.Select(save => save.Key));
        Private.Set(tab, "_pcBusy", false);
        await (Task)Private.Call(tab, "ReadThisPcAsync")!;
        Assert.Equal(others, tab.Saves.Select(save => save.Key));

        async Task DeleteFirst()
        {
            tab.SelectSaves([tab.Saves[0]]);
            Assert.True(tab.DeleteItem.IsEnabled, tab.DeleteItem.Reason);
            tab.DeleteItem.Run.Execute(null);
            await Ended();
        }

        async Task Ended(StatusKind kind = StatusKind.Ok)
        {
            await Ui.Until(() => !tab.JobRuns && app.Main.Setup.ShownStatus.Kind != StatusKind.Busy);
            Assert.True(app.Main.Setup.ShownStatus.Kind == kind, app.Main.Setup.ShownStatus.Headline + ": " + app.Main.Setup.ShownStatus.Detail);
        }
    });

    private static readonly string[] TheTabsReads = ["_pcRead", "_driveLoop", "_iconRead", "_dragReads"];

    // Cancelled while it waits for the tab's read of this PC, a job is over: it stops no read that begins after that one, so the card has its saves again.
    [Fact]
    public Task AJobCancelledWhileItWaitsStopsNoLaterReadOfItsCard() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(x.Root, "VMC")).FullName, "Mine.bin");
        File.WriteAllBytes(file, CardFixtureBuilder.WithoutEcc(CardFixtureBuilder.Saves));
        var there = File.ReadAllBytes(file);
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host), x) { Confirm = _ => true };
        await OpenSetup(app);
        app.Main.Setup.ShowsCardsTab = true;
        var tab = app.Main.Setup.MemoryCards;
        CardItem? Card() => tab.Rows.OfType<CardItem>().FirstOrDefault(card => card.Kind == CardItemKind.OplOnDrive);
        await Ui.Until(() => Card()?.Read?.Saves.Count == 3 && app.Main.UpdateWaits() is null);
        tab.SelectedRow = Card();
        await Ui.Until(() => tab.Saves.Count == 3 && TheTabsReads.All(field => ((Task)Private.Get(tab, field)!).IsCompleted));

        var goes = new TaskCompletionSource();
        Private.Set(tab, "_pcRead", goes.Task);
        tab.SelectSaves([tab.Saves[0]]);
        tab.DeleteItem.Run.Execute(null);
        await Ui.Until(() => app.Main.Setup.CanCancel && Private.Get(tab, "_job") is { } job && Private.Call(job, "get_WritesCard") is not null);
        app.Main.Setup.CancelCommand.Execute(null);
        await Ui.Until(() => !tab.JobRuns);

        // The read it waited for ends, and the read of the drives' cards that it began is still at its start.
        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddMinutes(1));
        var begins = new TaskCompletionSource();
        Private.Set(tab, "_driveLoop", begins.Task);
        await (Task)Private.Call(tab, "ReadThisPcAsync")!;
        Assert.Null(Card()!.Read);
        goes.SetResult();
        await Ui.Idle();
        begins.SetResult();

        await Ui.Until(() => Card()?.Read?.Saves.Count == 3 && tab.Saves.Count == 3);
        Assert.Equal(there, File.ReadAllBytes(file));
    });

    [Fact]
    public Task SavesBackupsMoveFromNoDriveBeingErased() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        var folder = Path.Combine(x.Root, "Saves");
        using var app = new TestApp(before => At(before, host, settings => settings with { SavesFolder = folder }), x) { Confirm = _ => true };
        await Connect(app);
        await Ui.Until(() => Directory.Exists(folder) && Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length > 0 && app.Main.UpdateWaits() is null);
        var there = Directory.GetFiles(folder, "*", SearchOption.AllDirectories);
        var over = Erase(app);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        var to = Path.Combine(app.Folder, "Elsewhere");

        await (Task)Private.Call(app.Main.Settings, "MoveSavesAsync", to)!;
        Assert.Equal("The saves backups can't move now", app.Questions[^1].Title);
        Assert.Equal(folder, app.Main.Settings.SavesFolder);
        Assert.Equal(there, Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(to));

        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
        await (Task)Private.Call(app.Main.Settings, "MoveSavesAsync", to)!;
        Assert.Equal(to, app.Main.Settings.SavesFolder);
        Assert.Equal(there.Length, Directory.GetFiles(to, "*", SearchOption.AllDirectories).Length);
    });

    [Fact]
    public Task TheAutomaticBackupWaitsWhileTheDriveItWritesToIsErased() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        var folder = Path.Combine(x.Root, "Saves");
        using var app = new TestApp(before => At(before, host, settings => settings with { SavesFolder = folder }), x) { Confirm = _ => true };
        string[] There() => Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : [];
        await Connect(app);
        await Ui.Until(() => There().Length > 0 && app.Main.UpdateWaits() is null);
        var first = There();

        // Another card at the next Connect, while the drive is erased.
        ps2.Cards[0] = new FakeCard().WithFolder("BASLUS-20963OTHER").WithFile("BASLUS-20963OTHER/icon.sys", new byte[964]).WithFile("BASLUS-20963OTHER/BASLUS-20963OTHER", new byte[30_000]);
        var over = Erase(app);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);
        await Connect(app);
        await Task.Delay(1500);
        Assert.Equal(first, There());

        // It goes on by itself once that is over.
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
        await Ui.Until(() => There().Length > first.Length && app.Main.UpdateWaits() is null);
        Assert.Contains(There(), file => file.Contains("BASLUS-20963OTHER", StringComparison.Ordinal));
    });

    [Fact]
    public Task WhoeverKeepsACopyOfThePs2sIsToldOfADriveBeingErased() => Ui.Run(async () =>
    {
        // PS2 Setup's Save, the start-up menu of Apps and every backup of a save ask right as they make the copy: there it is tested, here that
        // they are given whom to ask.
        var x = TestApp.Drive("STICK", 0x1111);
        using var app = new TestApp(x);
        await app.Settled();
        var folder = Path.Combine(x.Root, "Copies");
        var backups = app.SaveBackups;
        Assert.Null(app.SetupCopies.FolderHeld!(folder));
        Assert.Null(backups.FolderHeld!(folder));
        var over = Erase(app);
        var prepare = app.Main.Target.Prepare!.PrepareAsync(x);
        await Ui.Until(() => app.Main.Target.Prepare.IsErasing);

        Assert.Equal("it is being prepared for the PS2", app.SetupCopies.FolderHeld(folder));
        Assert.Equal("it is being prepared for the PS2", await Task.Run(() => backups.FolderHeld(folder)));
        Assert.Null(app.SetupCopies.FolderHeld(app.Folder));
        over.SetResult(new PrepareResult(null, "no", true));
        await prepare;
        Assert.Null(app.SetupCopies.FolderHeld(folder));
    });

    [Fact]
    public Task AnInstallRefusedAsAnotherPs2AnswersIsAWarning() => Ui.Run(() =>
    {
        using var app = new TestApp();

        // In the page's own words: it has no list of a PS2's and no Connect.
        var install = app.Main.Install;
        Private.Call(install, "OnInstallFailed", new OtherPs2Exception("10.0.0.2", told: true));
        Assert.Equal((StatusKind.Warn, "Another PS2 answers at 10.0.0.2 now"), (install.Status.Kind, install.Status.Headline));
        Assert.Equal("Nothing was installed on it. Connect again on Installed Games, then install.", install.Status.Detail);

        Private.Call(install, "OnInstallFailed", new OtherPs2Exception("10.0.0.2", told: false));
        Assert.Equal((StatusKind.Warn, "This may be another PS2"), (install.Status.Kind, install.Status.Headline));
        Assert.Equal(
            "Loadout can't tell whether the PS2 at 10.0.0.2 is the one Installed Games shows, so nothing was installed on it. Connect again on Installed Games, then install.",
            install.Status.Detail);
    });

    [Fact]
    public Task TheAutomaticBackupHoldsTheDriveItWritesTo() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var ps2 = Ps2(out var host);
        using var app = new TestApp(before => At(before, host, settings => settings with { SavesFolder = Path.Combine(x.Root, "Saves") }), x)
        {
            Confirm = _ => true,
        };
        await app.Settled();
        var ran = false;
        app.Main.PropertyChanged += (_, _) =>
        {
            if (app.Main.CardActivity is not null)
            {
                ran = true;
                Assert.False(app.Main.Target.Eject!.CanEjectDrive(x));
                Assert.Contains("backing up the PS2's saves", app.Main.UpdateWaits(), StringComparison.Ordinal);

                // It stops unasked: each save is whole or not there.
                Assert.Null(app.Main.CloseWarning());
            }
        };

        await Connect(app);
        await Ui.Until(() => ran && app.Main.CardActivity is null && app.Main.BayTurn.Holder is null);

        Assert.True(app.Main.Target.Eject!.CanEjectDrive(x));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(x.Root, "Saves"), "*", SearchOption.AllDirectories));
    });

    internal static bool HasSave(FakeLoadoutBay ps2) => ps2.Cards[0]!.Names("").Contains("BASLUS-20675SAVE");

    // Prepare for PS2 asks and then erases until this is set.
    private static TaskCompletionSource<PrepareResult> Erase(TestApp app)
    {
        var over = new TaskCompletionSource<PrepareResult>();
        app.Prepare = (_, _) => over.Task;
        app.Answer = _ => new QuestionAnswer(0, "PS2");
        return over;
    }

    // A game in Install's list; the way there is Windows' file dialog.
    internal static async Task Queue(TestApp app, string id)
    {
        IReadOnlyList<ScanInput> images = [new ScanInput(app.Game(id, "Game " + id).SourceFile, ScanDepth.File)];
        await (Task)Private.Call(app.Main.Install, "ScanAsync", images)!;
        await Ui.Until(() => app.Main.Install.CanInstall);
    }

    /// <summary>Loadout Bay's answer on an install's end waits until this is let go.</summary>
    internal sealed class BayHold : IDisposable
    {
        private readonly ManualResetEventSlim _go = new();
        private readonly FakeLoadoutBay _ps2;
        private volatile bool _held;

        public BayHold(FakeLoadoutBay ps2)
        {
            _ps2 = ps2;
            ps2.BeforeCommand = command =>
            {
                if (command == BayWire.CommandInstallFinish)
                {
                    _held = true;
                    _go.Wait(TimeSpan.FromSeconds(20));
                }
            };
        }

        public bool IsHeld => _held;

        public void Dispose()
        {
            _ps2.BeforeCommand = null;
            _go.Set();
        }
    }

    internal static async Task Connect(TestApp app)
    {
        var games = app.Main.Installed;
        games.ConnectCommand.Execute(null);
        try
        {
            await Ui.Until(() => !games.IsConnectRunning && games.CanConnect && games.Status.Kind != StatusKind.Busy && app.Main.BayTurn.Holder is null);
        }
        catch (Xunit.Sdk.XunitException ex)
        {
            Assert.Fail(ex.Message + $" It connects: {games.IsConnectRunning}, can: {games.CanConnect}; {games.Status.Kind}, {games.Status.Headline}: {games.Status.Detail}; the turn: {app.Main.BayTurn.Holder}; "
                + string.Join(" | ", app.Log.Recent.TakeLast(6)));
        }

        Assert.True(games.IsConnected, games.Status.Headline + " " + games.Status.Detail);
        await Ui.Idle();
    }

    internal static async Task<Loadout.Setup.SetupSnapshot> OpenSetup(TestApp app)
    {
        await Connect(app);
        app.Main.SelectedPage = app.Main.Pages[5];
        await Ui.Until(() => app.Main.Setup.Snapshot is not null && app.Main.Setup.IsIdle && app.Main.BayTurn.Holder is null);
        return app.Main.Setup.Snapshot!;
    }

    // An app in OPL's Apps tab, with the files it has beside its program.
    internal static void PutApp(FakeLoadoutBay ps2, string folder, string title, params (string Name, byte[] Bytes)[] files)
    {
        var path = "hdd0:+OPL/APPS/" + folder;
        ps2.PathFolders.UnionWith(["hdd0:+OPL/APPS", path]);
        ps2.PathFiles[path + "/title.cfg"] = System.Text.Encoding.ASCII.GetBytes("title=" + title + "\nboot=BOOT.ELF\n");
        ps2.PathFiles[path + "/BOOT.ELF"] = Loadout.Apps.AppFixtures.Elf(3000, folder.Length);
        foreach (var (name, bytes) in files)
        {
            for (var slash = name.IndexOf('/', StringComparison.Ordinal); slash > 0; slash = name.IndexOf('/', slash + 1))
            {
                ps2.PathFolders.Add(path + "/" + name[..slash]);
            }

            ps2.PathFiles[path + "/" + name] = bytes;
        }
    }

    // The Apps page with that app selected.
    internal static async Task<AppsViewModel> OpenApps(TestApp app, string title)
    {
        await Connect(app);
        var page = app.Main.Apps;
        app.Main.SelectedPage = app.Main.Pages.Single(each => each.Content == page);
        await Ui.Until(() => page.ShowsList && page.IsIdle && app.Main.BayTurn.Holder is null && app.Main.UpdateWaits() is null);
        page.SelectedApp = page.Apps.Single(row => row.View.App?.Title == title);
        return page;
    }

    // The Files tab on the USB stick in the PS2.
    internal static async Task<FilesTabViewModel> OpenFiles(TestApp app)
    {
        await OpenSetup(app);
        app.Main.Setup.ShowsFilesTab = true;
        var tab = app.Main.Setup.Files;
        await Ui.Until(() => tab.ShowsFolder && app.Main.BayTurn.Holder is null && app.Main.UpdateWaits() is null);
        return tab;
    }

    internal static void Do(FilesTabViewModel tab, FileCommand command)
    {
        var item = tab.Toolbar.Concat(tab.Toolbar.Where(each => each.HasMenu).SelectMany(each => each.Menu!)).Single(each => each.Command == command);
        Assert.True(item.IsEnabled, command + " is off: " + item.Reason);
        item.Run.Execute(null);
    }

    internal static void At(TestApp before, string host, Func<AppSettings, AppSettings>? change = null)
    {
        var settings = before.SettingsStore.Load() with { Ps2Host = host };
        before.SettingsStore.Save(change?.Invoke(settings) ?? settings);
    }

    internal static void Another(FakeLoadoutBay ps2) => ps2.ConsoleInfo = ps2.ConsoleInfo.Replace("console_id=0123456789ABCDEF", AnotherId, StringComparison.Ordinal);

    // A PS2 with two games, a USB stick and a memory card with a save, on an address no other test uses, or on that of one that was turned off.
    internal static FakeLoadoutBay Ps2(out string host, string? again = null)
    {
        // Every one at an address of its own: one just used is held by its ended connections for minutes.
        var number = again is null ? Interlocked.Increment(ref _last) : 0;
        var address = again is not null ? IPAddress.Parse(again) : new IPAddress([127, (byte)(80 + (number / 250 % 100)), (byte)(Environment.ProcessId % 250 + 1), (byte)(number % 250 + 1)]);
        host = address.ToString();
        var ps2 = new FakeLoadoutBay(
            version: ProductInfo.Version,
            disk: new BayFreeSpace(976_773_168, 864_000_000),
            games: [("PP.SLUS-20001.HDL.One", BayGameTests.Synthetic("One", "SLUS_200.01")), ("PP.SLUS-20002.HDL.Two", BayGameTests.Synthetic("Two", "SLUS_200.02"))],
            at: address)
        {
            Partitions =
            [
                new("__mbr", 128, FakePartitionKind.Mbr), new("__net", 128), new("__system", 256), new("__sysconf", 512), new("+OPL", 1024), new("__common", 128),
                new("PP.SLUS-20001.HDL.One", 1024, FakePartitionKind.Game), new("PP.SLUS-20002.HDL.Two", 1024, FakePartitionKind.Game),
            ],
            StickMark = new BayStickMark((uint)(8_053_063_680L / 8192), 8192, 0x5A3C1E07),
        };
        ps2.PlaceSpaces["mass0:/"] = new(8_053_063_680, 7_945_689_498, 8192, true, 0x5A3C1E07);
        ps2.PlaceSpaces["hdd0:+OPL"] = new(128L << 20, 60L << 20, 8192, true, 0);
        ps2.PlaceSpaces["hdd0:__common"] = new(128L << 20, 120L << 20, 8192, true, 0);
        ps2.PathFolders.Add("mass0:");
        ps2.PathFolders.Add("hdd0:+OPL");
        ps2.PathFolders.Add("hdd0:__common");
        ps2.PathFiles["mass0:/notes.txt"] = new byte[40];
        ps2.Cards[0] = new FakeCard().WithFolder("BASLUS-20675SAVE").WithFile("BASLUS-20675SAVE/icon.sys", new byte[964]).WithFile("BASLUS-20675SAVE/BASLUS-20675SAVE", new byte[60_000]);
        return ps2;
    }
}
