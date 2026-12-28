using Loadout.Bay;
using Loadout.Files;
using Loadout.Images;
using Loadout.Library;

namespace Loadout.App;

/// <summary>What is added to Install's queue, by its buttons or dropped on the page: nothing of it is lost, and the page says what became of it.</summary>
public sealed class InstallAddTests
{
    // Two adds, the second while the games of the first are still looked up.
    [Fact]
    public Task WhatIsAddedDuringALookLosesNothing() => Ui.Run(async () =>
    {
        var titles = new TaskCompletionSource();
        using var app = new TestApp { TitlesWait = titles.Task };
        var install = app.Main.Install;
        var first = (Task)Private.Call(install, "ScanAsync", Images(app, "SLUS_200.05", "SLUS_200.06"))!;
        await Ui.Until(() => install.Status.Headline == "Looking up titles");
        var second = (Task)Private.Call(install, "ScanAsync", Images(app, "SLUS_200.07"))!;
        titles.SetResult();
        await Task.WhenAll(first, second);
        await Ui.Until(() => !install.IsScanning);
        Assert.Equal(["SLUS-20005", "SLUS-20006", "SLUS-20007"], Discs(install));
    });

    // Three drops, the second and third while the first is looked at: one end, of all of them.
    [Fact]
    public Task DropsThatComeTogetherEndTogether() => Ui.Run(async () =>
    {
        var titles = new TaskCompletionSource();
        using var app = new TestApp { TitlesWait = titles.Task };
        var install = app.Main.Install;
        install.ReplaceInstalled([new InstalledGameRow("PP.SLUS-20006", "Six", "SLUS-20006", 0, 0x40, 4, 0x14, 0x200000)], null);
        install.Add([File(app, "SLUS_200.05")]);
        await Ui.Until(() => install.Status.Headline == "Looking up titles");
        install.Add([File(app, "SLUS_200.06"), File(app, "SLUS_200.07")]);
        install.Add([File(app, "SLUS_200.05")]);
        titles.SetResult();
        await Done(install);
        Assert.Equal(["SLUS-20005", "SLUS-20007"], Discs(install));
        Assert.Equal(("2 of 2 ready to install", "Added 2 games, left out 1 already on the PS2 and 1 already in the queue."), (install.Status.Headline, install.Status.Detail));
    });

    // Cancel stops all that wait, says what was added, and what comes after it is looked at.
    [Fact]
    public Task CancelStopsEveryLookAndSaysWhatWasAdded() => Ui.Run(async () =>
    {
        var titles = new TaskCompletionSource();
        using var app = new TestApp { TitlesWait = titles.Task };
        var install = app.Main.Install;
        install.Add([File(app, "SLUS_200.05")]);
        await Ui.Until(() => install.Status.Headline == "Looking up titles");
        install.Add([File(app, "SLUS_200.06")]);
        install.CancelCommand.Execute(null);
        Assert.Equal("Cancelling", install.Status.Headline);
        titles.SetResult();
        await Done(install);
        Assert.Equal(["SLUS-20005"], Discs(install));
        Assert.Equal((StatusKind.Warn, "Scan cancelled", "Added 1 game."), (install.Status.Kind, install.Status.Headline, install.Status.Detail));

        install.Add([File(app, "SLUS_200.06")]);
        await Done(install);
        Assert.Equal(["SLUS-20005", "SLUS-20006"], Discs(install));
        Assert.Equal("Added 1 game.", install.Status.Detail);
    });

    // Dropped after Cancel, while the look it stopped still ends: it is looked at, not lost without a word.
    [Fact]
    public Task WhatIsAddedRightAfterACancelIsLookedAt() => Ui.Run(async () =>
    {
        var titles = new TaskCompletionSource();
        using var app = new TestApp { TitlesWait = titles.Task };
        var install = app.Main.Install;
        install.Add([File(app, "SLUS_200.05")]);
        await Ui.Until(() => install.Status.Headline == "Looking up titles");
        install.CancelCommand.Execute(null);
        install.PropertyChanged += (_, e) =>
        {
            // As the stopped look says its end: what comes now came after its own round was over.
            if (e.PropertyName == nameof(install.Status) && install.Status.Headline == "Scan cancelled")
            {
                install.Add([File(app, "SLUS_200.06")]);
            }
        };
        titles.SetResult();
        await Ui.Until(() => install.Items.Any(item => item.DiscId == "SLUS-20006"));
        await Done(install);
        Assert.Contains("SLUS-20006", Discs(install));
    });

    // A folder with folders in it, a zip, a file that went meanwhile and a folder without a game: each has its row with the reason, or its words.
    [Fact]
    public Task EverythingDroppedIsAddedOrSaid() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var install = app.Main.Install;
        var folder = app.Made("Games");
        var deep = Directory.CreateDirectory(Path.Combine(folder, "PS2", "Discs")).FullName;
        System.IO.File.Move(File(app, "SLUS_200.05"), Path.Combine(folder, "Five.iso"));
        System.IO.File.Move(File(app, "SLUS_200.06"), Path.Combine(deep, "Six.iso"));
        System.IO.File.WriteAllText(Path.Combine(deep, "read me.txt"), "x");
        var zip = Path.Combine(app.Made("Downloads"), "Seven.zip");
        System.IO.File.WriteAllText(zip, "PK");
        var gone = Path.Combine(app.Folder, "Gone.iso");

        install.Add([folder, zip, gone, app.Made("Empty")]);
        await Done(install);

        Assert.Equal(["SLUS-20005", "SLUS-20006"], Discs(install));
        Assert.Equal("Unpack it first, then add the ISO, BIN and CUE, or CHD in it.", install.Items.Single(item => item.SourceFile == zip).FriendlyDetail);
        Assert.Equal("This file isn't there any more.", install.Items.Single(item => item.SourceFile == gone).FriendlyDetail);
        Assert.Equal("Added 2 games. 2 files can't be installed: the Detail column says why. There is no ISO, BIN, CUE or CHD file in Empty.", install.Status.Detail);

        // Nothing at all: said in amber, with the queue as it was.
        install.Add([app.Made("Empty")]);
        await Done(install);
        Assert.Equal((StatusKind.Warn, "Nothing was added", "There is no ISO, BIN, CUE or CHD file in Empty."), (install.Status.Kind, install.Status.Headline, install.Status.Detail));
        Assert.Equal(4, install.Items.Count);

        // From a zip File Explorer shows, or a phone.
        install.NothingDropped();
        Assert.Equal((StatusKind.Warn, "Nothing was added", "These files aren't in a folder on this PC. Copy or extract them to one first."), (install.Status.Kind, install.Status.Headline, install.Status.Detail));
    });

    // Half a download was refused; once it is whole, dropping it again is no "already in the queue".
    [Fact]
    public Task AFileRefusedIsLookedAtAgain() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var install = app.Main.Install;
        var file = File(app, "SLUS_200.05");
        var whole = System.IO.File.ReadAllBytes(file);
        System.IO.File.WriteAllBytes(file, whole[..20_000]);
        install.Add([file]);
        await Done(install);
        Assert.Equal("Can't install", Assert.Single(install.Items).StatusLabel);

        System.IO.File.WriteAllBytes(file, whole);
        install.Add([file]);
        await Done(install);
        Assert.Equal(QueueItemStatus.Ready, Assert.Single(install.Items).Status);
    });

    [Fact]
    public Task ThreeHundredFilesAreAllThere() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var install = app.Main.Install;
        install.Add([.. Enumerable.Range(1, 300).Select(i => File(app, $"SLUS_3{i / 100:00}.{i % 100:00}"))]);
        await Done(install);
        Assert.Equal((300, "Added 300 games."), (install.Items.Count, install.Status.Detail));

        // Empty again, the panel says what was done; an empty queue as it opens says no more than that, as the card under it says what to do.
        install.SetSelection([.. install.Items]);
        install.RemoveCommand.Execute(null);
        Assert.StartsWith("Removed 300 games", install.Status.Detail, StringComparison.Ordinal);
        using var fresh = new TestApp();
        Assert.Equal(PageStatus.Idle("Nothing to install yet"), fresh.Main.Install.Status);
    });

    // While a game installs the panel is the install's: a line under it says what became of the files, and the queue keeps them for the next one.
    [Fact]
    public Task ADropWhileAGameInstallsWaitsForTheNextInstall() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var install = app.Main.Install;
        await Ps2Tests.Queue(app, "SLUS_200.05");
        Assert.False(install.HasAddNote);
        using (var hold = new Ps2Tests.BayHold(ps2))
        {
            install.InstallCommand.Execute(null);
            await Ui.Until(() => hold.IsHeld);
            await Ui.Idle();
            var shown = install.Status;

            // Two is on the PS2 already.
            install.Add([File(app, "SLUS_200.06"), File(app, "SLUS_200.02")]);
            await Ui.Until(() => !install.IsScanning);
            Assert.Same(shown, install.Status);
            Assert.Equal("Added 1 game, left out 1 already on the PS2. Press Install for it once this install is done.", install.AddNote);
            Assert.Equal(["SLUS-20005", "SLUS-20006"], Discs(install));
            install.NothingDropped();
            Assert.Equal("Nothing was added. These files aren't in a folder on this PC. Copy or extract them to one first.", install.AddNote);
            Has(ps2, "SLUS_200.05");
            install.Add([File(app, "SLUS_200.07")]);
            await Ui.Until(() => !install.IsScanning);
            Assert.Equal("Added 1 game. Press Install for it once this install is done.", install.AddNote);
        }

        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);
        Assert.Equal("Installed 1 game", install.Status.Headline);
        Assert.Equal([QueueItemStatus.Installed, QueueItemStatus.Ready, QueueItemStatus.Ready], install.Items.OrderBy(item => item.DiscId).Select(item => item.Status));

        // That install is done: the line says what holds now.
        Assert.Equal("Added 1 game. Press Install for it.", install.AddNote);

        // The next install takes them, and the line goes.
        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Kind != StatusKind.Busy);
        Assert.False(install.HasAddNote);
        Assert.Equal(("Installed 2 games", 3), (install.Status.Headline, ps2.InstallRequests.Count));
    });

    // An install that begins while files are looked at takes the panel; one whose question is answered with no gives nothing to it, and the look's end shows.
    [Fact]
    public Task AnInstallThatBeginsDuringALookLosesNoNews() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        var install = app.Main.Install;
        await Ps2Tests.Queue(app, "SLUS_200.05");
        var titles = new TaskCompletionSource();
        app.TitlesWait = titles.Task;
        install.Add([File(app, "SLUS_200.06")]);
        await Ui.Until(() => install.Status.Headline == "Looking up titles");
        install.InstallCommand.Execute(null);
        await Ui.Until(() => !install.IsInstalling && install.Status.Headline == "Installed 1 game");
        titles.SetResult();
        await Done(install);
        Assert.Equal("Installed 1 game", install.Status.Headline);
        Assert.Equal("Added 1 game. Press Install for it.", install.AddNote);
    });

    // A game dropped on PS2 Setup's Files tab, and "Add to Install": Install opens with it, and nothing goes to the PS2.
    [Fact]
    public Task AGameDroppedOnFilesGoesToInstall() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Answer = _ => new QuestionAnswer(-1, string.Empty) };
        var tab = await Ps2Tests.OpenFiles(app);
        var game = File(app, "SLUS_200.05");

        // The window puts the keyboard on the game's row then, so it is told once the row is there.
        var told = new List<(string Files, int Rows)>();
        app.Main.AddedToInstall += (_, games) => told.Add((string.Join('|', games), app.Main.Install.Items.Count));
        tab.Drop(tab.DropOn(null)!, [game]);
        await Ui.Until(() => app.Main.SelectedPage.Content == app.Main.Install && app.Main.Install.CanInstall && told.Count > 0);
        Assert.Equal([(game, 1)], told);

        // Why it wasn't copied, said where the person is now.
        Assert.Contains("It wasn't copied on the Files tab, as OPL lists only what Install puts on the PS2.", app.Main.Install.Status.Detail, StringComparison.Ordinal);
        app.Main.Install.Add([File(app, "SLUS_200.06")]);
        await Done(app.Main.Install);
        Assert.Single(told);
        app.Main.Install.SetSelection([app.Main.Install.Items[1]]);
        app.Main.Install.RemoveCommand.Execute(null);

        var asked = Assert.Single(app.Questions, question => question.Alternate is not null);
        Assert.Equal(("_Add to Install", "_Copy here anyway", "Cancel"), (asked.ConfirmLabel, asked.Alternate, asked.CancelLabel));
        Assert.Equal(["SLUS-20005"], Discs(app.Main.Install));
        Assert.Equal("Nothing was copied here", app.Main.Setup.Status.Headline);
        Assert.False(tab.JobRuns);
        Assert.DoesNotContain(ps2.PathFiles.Keys, path => path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase));
    });

    [Theory]
    [InlineData(PcDrag.Files, true)]
    [InlineData(PcDrag.Folders, true)]
    [InlineData(PcDrag.Files | PcDrag.Folders, true)]
    [InlineData(PcDrag.Drive, true)]
    [InlineData(PcDrag.Shortcuts, true)]
    [InlineData(PcDrag.Elsewhere, false)]
    [InlineData(PcDrag.Other, false)]
    public void ThePageTakesWhatHasFilesOnThisPc(PcDrag dragged, bool takes) => Assert.Equal(takes, InstallViewModel.TakesDrop(dragged));

    // The PS2 lists the game from now on, as after its install.
    private static void Has(FakeLoadoutBay ps2, string id) =>
        ps2.Games = [.. ps2.Games, ("PP." + id.Replace("_", "-", StringComparison.Ordinal).Replace(".", string.Empty, StringComparison.Ordinal) + ".HDL.New", BayGameTests.Synthetic("New", id))];

    private static Task Done(InstallViewModel install) => Ui.Until(() => !install.IsScanning);

    private static string[] Discs(InstallViewModel install) => [.. install.Items.Where(item => item.DiscId is not null).Select(item => item.DiscId!).Order()];

    private static string File(TestApp app, string id) => app.Game(id, "Game " + id).SourceFile;

    private static IReadOnlyList<ScanInput> Images(TestApp app, params string[] ids) => [.. ids.Select(id => new ScanInput(File(app, id), ScanDepth.File))];
}
