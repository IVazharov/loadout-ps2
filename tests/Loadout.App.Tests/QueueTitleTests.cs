using Loadout.Bay;
using Loadout.Discs;
using Loadout.Drives;
using Loadout.Images;

namespace Loadout.App;

/// <summary>Change title… on a game in Install's queue: the title it is installed by, on the PS2 and on a drive.</summary>
public sealed class QueueTitleTests
{
    [Fact]
    public Task AGameIsInstalledUnderTheTitleItGotInTheQueue() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        await Ps2Tests.Connect(app);
        await Ps2Tests.Queue(app, "SLUS_200.05");
        await Ps2Tests.Queue(app, "SLUS_200.06");
        var page = app.Main.Install;
        Assert.False(page.CanChangeTitle);
        page.SetSelection([.. page.Items]);
        Assert.False(page.CanChangeTitle);
        page.SetSelection([page.Items[0]]);
        Assert.True(page.CanChangeTitle);

        // Cancel, and the title it has.
        page.ChangeTitleCommand.Execute(null);
        app.AskText = question => " " + question.Text!.Initial + " ";
        page.ChangeTitleCommand.Execute(null);
        Assert.Equal(["Game SLUS-20005", "Game SLUS-20006"], page.Items.Select(item => item.DetectedTitle));
        var asked = app.Questions[^1];
        Assert.Equal(
            ("What is this game called?", "OPL lists it by this title. The file on this PC keeps its name.", "_Change title", "Game SLUS-20005", 80),
            (asked.Title, asked.Body, asked.ConfirmLabel, asked.Text!.Initial, asked.Text.MaxLength));
        Assert.Equal([false, false, false, true], "Game SLUS-20005| |?!|Burnout 3".Split('|').Select(typed => asked.Text.Check!(typed).CanConfirm));

        // Sorted by it, still selected, and kept over Connect again.
        QueuePreviewItem? shown = null;
        page.TitleChanged += (_, row) => shown = row;
        app.AskText = _ => "Zone of the Enders";
        page.ChangeTitleCommand.Execute(null);
        Assert.Equal(["Game SLUS-20006", "Zone of the Enders"], page.Items.Select(item => item.DetectedTitle));
        Assert.Same(page.Items[1], shown);
        Assert.True(page.CanChangeTitle);
        await Ps2Tests.Connect(app);
        Assert.Equal("Zone of the Enders", page.Items[1].DetectedTitle);
        Assert.Contains(app.Log.Recent, line => line.Contains("SLUS-20005 is named Zone of the Enders, as given.", StringComparison.Ordinal));

        page.InstallCommand.Execute(null);
        await Ui.Until(() => !page.IsInstalling && page.Status.Kind != StatusKind.Busy && ps2.InstallRequests.Count == 2);
        Assert.Contains(ps2.InstallRequests, request => Has(request, "Zone of the Enders") && Has(request, "SLUS"));
        Assert.DoesNotContain(ps2.InstallRequests, request => Has(request, "Game SLUS-20005"));
    });

    [Fact]
    public Task OnADriveTheFileGetsTheTitleAndNoneChangesWhileGamesInstall() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var app = new TestApp(x);
        await app.Pick(x);
        await Ps2Tests.Queue(app, "SLUS_200.05");
        var page = app.Main.Install;
        page.SetSelection([page.Items[0]]);
        using (var other = await DrivesTests.Running(app, x))
        {
            Assert.False(page.CanChangeTitle);
            page.ChangeTitleCommand.Execute(null);
            Assert.Empty(app.Questions);
            other.LetGo();
            await Ui.Until(() => !page.IsInstalling);
        }

        page.SetSelection([page.Items.Single(item => item.DiscId == "SLUS-20005")]);
        app.AskText = _ => "Rez";
        page.ChangeTitleCommand.Execute(null);
        Assert.Equal("This becomes the game's title and its file's name on " + x.Letter + ". The file on this PC keeps its name.", app.Questions[^1].Body);
        page.InstallCommand.Execute(null);
        await Ui.Until(() => !page.IsInstalling && page.Items.Single(item => item.DiscId == "SLUS-20005").Status == QueueItemStatus.Installed);
        Assert.Contains(DrivesTests.Isos(x), file => Path.GetFileName(file) == "SLUS_200.05.Rez.iso");

        // Installed, it is Installed Games' to change.
        page.SetSelection([page.Items.Single(item => item.DiscId == "SLUS-20005")]);
        Assert.False(page.CanChangeTitle);
    });

    // A colon, a question mark: "This becomes the game's title and its file's name" was untrue for many real titles.
    [Fact]
    public Task ATitleWithSignsNoFileCanHaveSaysWhatItBecomes() => Ui.Run(async () =>
    {
        const string Typed = "My: \"Bionicle\"? <v1/2>";
        using var ps2 = Ps2Tests.Ps2(out var host);
        var x = TestApp.Drive("STICK", 0x1111);
        using var app = new TestApp(before => Ps2Tests.At(before, host), x) { AskText = _ => Typed };
        await app.Pick(x);
        await Ps2Tests.Queue(app, "SLUS_200.05");
        var page = app.Main.Install;
        page.SetSelection([page.Items[0]]);
        page.ChangeTitleCommand.Execute(null);
        var check = app.Questions[^1].Text!.Check!;
        Assert.Equal(new QuestionTextView("On " + x.Letter + " it becomes My Bionicle v1 2: a file's name can't hold : \" ? < / >", false, true, null), check(Typed));
        Assert.Equal(new QuestionTextView(string.Empty, false, true, null), check("My Bionicle v1 2 and more"));
        Assert.Equal((string.Empty, false), (check("?:").Note, check("?:").CanConfirm));

        // The queue shows it as the drive will have it; the same title again is no other one.
        Assert.Equal("My Bionicle v1 2", page.Items[0].DetectedTitle);
        Assert.False(check(Typed).CanConfirm && page.CanChangeTitle && Asked(Typed).CanConfirm);

        // On the PS2 the title is the title.
        app.Main.Target.Pick(TargetChoice.Ps2Key);
        await app.Settled();
        page.SetSelection([page.Items[0]]);
        page.ChangeTitleCommand.Execute(null);
        Assert.Equal(new QuestionTextView(string.Empty, false, true, null), app.Questions[^1].Text!.Check!("ICO: The End"));
        Assert.Equal(Typed, page.Items[0].DetectedTitle);

        QuestionTextView Asked(string typed)
        {
            page.ChangeTitleCommand.Execute(null);
            return app.Questions[^1].Text!.Check!(typed);
        }
    });

    // NHDDL lists games by their file's name: there the title a person gave is the name, and not the one Redump has for the disc, which a title
    // Loadout found still gives way to.
    [Fact]
    public Task OnADriveForNhddlAloneAGivenTitleWinsOverRedumps() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var app = new TestApp(x);
        app.RedumpLists(TestApp.Disc("SLUS_200.05"), TestApp.Disc("SLUS_200.06"));
        await new RedumpDatCache(new HttpClient(app.Net), app.Folder, "0.0.0").GetAsync(false, CancellationToken.None);
        await app.Pick(x, DriveLoader.Nhddl);
        await Ps2Tests.Queue(app, "SLUS_200.05");
        await Ps2Tests.Queue(app, "SLUS_200.06");
        var page = app.Main.Install;
        page.SetSelection([page.Items.Single(item => item.DiscId == "SLUS-20005")]);
        app.AskText = _ => "My own title";
        page.ChangeTitleCommand.Execute(null);
        page.InstallCommand.Execute(null);
        await Ui.Until(() => !page.IsInstalling && page.Items.All(item => item.Status == QueueItemStatus.Installed));
        Assert.Equal(["Game 1.iso", "My own title.iso"], DrivesTests.Isos(x).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        // So is a name asked for as nothing else gave one.
        Assert.True(new GameNamer(_ => "Given").ForInstall(app.Game("SLUS_200.07", "1"), "_Add", "Leave it out")!.TitleIsGiven);
    });

    // Another loader for the drive names its games its own way: a given title goes too where the list has the game, and the log says so.
    [Fact]
    public Task ANewLoadersNamesTakeTheGivenTitlesPlaceAndThatIsSaid() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        using var app = new TestApp(x);
        app.RedumpLists(TestApp.Disc("SLUS_200.05"));
        await new RedumpDatCache(new HttpClient(app.Net), app.Folder, "0.0.0").GetAsync(false, CancellationToken.None);
        await app.Pick(x);
        await Ps2Tests.Queue(app, "SLUS_200.05");
        var page = app.Main.Install;
        page.SetSelection([page.Items[0]]);
        app.AskText = _ => "My own title";
        page.ChangeTitleCommand.Execute(null);
        page.InstallCommand.Execute(null);
        await Ui.Until(() => !page.IsInstalling && page.Items[0].Status == QueueItemStatus.Installed);
        Assert.Equal("SLUS_200.05.My own title.iso", Path.GetFileName(Assert.Single(DrivesTests.Isos(x))));

        await Change(DriveLoader.Nhddl, "Game 0.iso", "for NHDDL, which lists them by their Redump names. A title you gave a game is replaced too, where Redump's list has the game.");
        await Change(DriveLoader.Opl, "SLUS_200.05.Game SLUS-20005.iso", "for OPL, which lists them by disc ID and title. A title you gave a game is replaced too, where OPL's list has the game.");

        async Task Change(DriveLoader loader, string file, string said)
        {
            app.AskSetup = (_, setup) => setup with { Loader = loader };
            app.Main.Target.ChangeSetupCommand.Execute(null);
            await Ui.Until(() => Path.GetFileName(Assert.Single(DrivesTests.Isos(x))) == file && app.Main.UpdateWaits() is null);
            Assert.Contains(app.Log.Recent, line => line.StartsWith("Renamed 1 of 1 games on STICK", StringComparison.Ordinal) && line.EndsWith(said, StringComparison.Ordinal));
        }
    });

    // There two games can't have one title, as the second's file would have the first's name: said before anything is copied.
    [Fact]
    public Task OnADriveForNhddlAloneATitleOfTheQueueIsNotGivenTwice() => Ui.Run(async () =>
    {
        const string Why = "Another game in the queue has this title. NHDDL lists games by their file's name, so each needs its own.";
        var (x, y) = (TestApp.Drive("STICK", 0x1111), TestApp.Drive("OPL", 0x2222));
        using var app = new TestApp(x, y);
        await app.Pick(x, DriveLoader.Nhddl);
        await Ps2Tests.Queue(app, "SLUS_200.05");
        await Ps2Tests.Queue(app, "SLUS_200.06");
        var page = app.Main.Install;
        QuestionTextView Typed(string title)
        {
            page.SetSelection([page.Items.Single(item => item.DiscId == "SLUS-20005")]);
            page.ChangeTitleCommand.Execute(null);
            return app.Questions[^1].Text!.Check!(title);
        }

        Assert.Equal(new QuestionTextView(Why, true, false, null), Typed("Game SLUS-20006"));

        // As the drive tells names apart: in any case, and without the signs a file's name can't have.
        Assert.Equal((Why, false), (Typed(" game slus-20006? ").Note, Typed(" game slus-20006? ").CanConfirm));
        Assert.Equal((string.Empty, true), (Typed("Game SLUS-20006 2").Note, Typed("Game SLUS-20006 2").CanConfirm));
        Assert.Equal((string.Empty, false), (Typed("Game SLUS-20005").Note, Typed("Game SLUS-20005").CanConfirm));

        // OPL's names have the game's ID in them, so there two may have one title.
        await app.Pick(y);
        Assert.Equal((string.Empty, true), (Typed("Game SLUS-20006").Note, Typed("Game SLUS-20006").CanConfirm));
    });

    private static bool Has(byte[] request, string text) => System.Text.Encoding.UTF8.GetString(request).Contains(text, StringComparison.Ordinal);
}
