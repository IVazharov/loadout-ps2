using Loadout.Artwork;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Drives;
using Loadout.Images;

namespace Loadout.App;

/// <summary>
/// Change picture… on the Artwork page, and a picture dropped on a game: the one picture goes to the PS2 or the drive whose games are listed and
/// nowhere else, whatever happens it is kept on this PC, and the news says which. And the question before a send replaces what is there.
/// </summary>
public sealed class OwnPicturePageTests
{
    private const string Cover = "SLUS_200.01_COV.png", Background = "SLUS_200.01_BG.png";

    private const string Driver = "The PS2's hard disk driver reported an error.";
    private static readonly byte[] Downloaded = TinyImages.Png((1, 2, 3), (4, 5, 6));
    private static readonly byte[] Handmade = [.. TinyImages.Png((7, 7, 7), (4, 5, 6)), 0, 0, 0, 0, 0];
    private static readonly byte[] Theirs = TinyImages.Png((70, 60, 50), (40, 30, 20), (10, 110, 120));

    [Fact]
    public Task TheButtonIsForExactlyOneGame() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app);
        Assert.Equal((false, "Select one game to give it a picture of your own."), (page.CanChangePicture, page.ChangePictureTip));
        var told = Told(page);
        page.SetPicked([Row(page, 1)]);
        Assert.Equal((true, "Use a picture of your own for this game's cover, disc, background or screenshots."), (page.CanChangePicture, page.ChangePictureTip));
        Assert.Superset(new HashSet<string> { nameof(page.CanChangePicture), nameof(page.ChangePictureTip) }, told);
        page.SetPicked([.. page.Games]);
        Assert.False(page.CanChangePicture);

        // Find a game hides the one selected: it is no longer the one the button is for.
        page.SetPicked([Row(page, 1)]);
        page.Find.Text = "Two";
        Assert.False(page.CanChangePicture);
    });

    [Fact]
    public Task UseItSendsThatPictureAndNothingElse() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, Cover)] = Handmade;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var cache = Cached(app);
        var page = await Open(app, 1);
        Assert.Equal("2 pictures", Row(page, 1).Has);
        var (row, told) = (Row(page, 1), Told(Row(page, 1)));

        page.ShowPicture = Uses(app, OplArtKind.Cover);
        page.ChangePictureCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Ok);
        Assert.Equal(("Cover sent for One", "Open the game list in OPL to see it."), (page.Status.Headline, page.Status.Detail));

        var mine = cache.Own.Read(One, OplArtKind.Cover, out _)!;
        Assert.Equal(mine.Content, ps2.Files[(BayFolder.Art, Cover)]);
        Assert.Equal([Cover], ps2.Files.Keys.Where(file => file.Folder == BayFolder.Art).Select(file => file.Name));

        // Shown as the person's own, here and on Installed Games, with the downloaded one still beneath.
        Assert.Same(row, Row(page, 1));
        Assert.Equal(("2 pictures, 1 yours", mine.FullPath), (row.Has, row.ArtPath));
        Assert.Contains(nameof(ArtworkRow.ArtPath), told);
        Assert.Equal(mine.FullPath, app.Main.Installed.Games.Single(game => game.DiscId == One.Canonical).ArtPath);
        Assert.Equal(Downloaded, cache.Downloaded(One, OplArtKind.Cover)!.Content);
        Assert.EndsWith(" What the PS2 has already is kept, but where you chose a picture of your own.", page.SendTip, StringComparison.Ordinal);
        Assert.Contains(app.Log.Recent, line => line.Contains("Cover sent for ", StringComparison.Ordinal));
        Assert.Empty(Asked(app));
    });

    // The same name again: the list reads the file again, which WPF does only when told of the path anew.
    [Fact]
    public Task ASecondPictureShowsAtOnce() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        var (first, told) = (Row(page, 1).ArtPath, Told(Row(page, 1)));
        page.ShowPicture = Uses(app, OplArtKind.Cover, first: 1);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(first, Row(page, 1).ArtPath);
        Assert.Contains(nameof(ArtworkRow.ArtPath), told);
        Assert.Equal(new ArtworkCache(app.Made("Artwork")).TryGet(One, OplArtKind.Cover)!.Content, ps2.Files[(BayFolder.Art, Cover)]);
    });

    // Send is amber until every game's artwork is there: one picture sent doesn't change that, one that couldn't be does.
    [Fact]
    public Task SendIsTheNextStepOnlyWhereSomethingIsLeft() => Ui.Run(async () =>
    {
        var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host)) { Artwork = (_, kind) => kind == OplArtKind.Cover ? Downloaded : null };
        var page = await Open(app);
        page.DownloadCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Ok);
        Assert.True(page.SendIsPrimary);
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.True(page.SendIsPrimary);
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline.StartsWith("Sent", StringComparison.Ordinal));
        Assert.False(page.SendIsPrimary);
        page.ShowPicture = Uses(app, OplArtKind.Background);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Ok, false), (page.Status.Kind, page.SendIsPrimary));
        ps2.Dispose();
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Warn, true), (page.Status.Kind, page.SendIsPrimary));
    });

    [Fact]
    public Task ClosedWithoutUseItNothingHappens() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        var before = page.Status;
        page.ShowPicture = window =>
        {
            _ = window.ReadAsync(Picture(app));
            Ui.BehindAQuestion(() => window.CanUse);
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((before, true), (page.Status, page.IsIdle));
        Assert.DoesNotContain(ps2.Commands, command => command is BayWire.CommandFileWrite or BayWire.CommandFileCommit or BayWire.CommandFileDelete);
        Assert.False(new ArtworkCache(app.Made("Artwork")).Own.Has(One, OplArtKind.Cover));
    });

    // The window went the moment after Use it, while the picture was being written: it is sent all the same.
    [Fact]
    public Task AWindowClosedAtOnceLosesNothing() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        page.ShowPicture = window =>
        {
            _ = window.ReadAsync(Picture(app));
            Ui.BehindAQuestion(() => window.CanUse);
            window.UseCommand.Execute(null);
            Assert.Null(window.Done);
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Ok, "1 picture, yours"), (page.Status.Kind, Row(page, 1).Has));
        Assert.True(ps2.Files.ContainsKey((BayFolder.Art, Cover)));
    });

    [Fact]
    public Task ThePs2IsOff() => Ui.Run(async () =>
    {
        var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        ps2.Dispose();
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Warn, "Your cover isn't on the PS2 yet", "The PS2 didn't answer. It's kept on this PC. Send to PS2 tries again."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.True(new ArtworkCache(app.Made("Artwork")).Own.Has(One, OplArtKind.Cover));

        page.ShowPicture = TakesAway();
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(("Your cover is gone from this PC", "The PS2 didn't answer. Send to PS2 takes it away there once it's on."), (page.Status.Headline, page.Status.Detail));
    });

    [Fact]
    public Task ThePs2IsOnButDoesntAnswer() => Ui.Run(async () =>
    {
        using var held = new ManualResetEventSlim();
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        ps2.BeforeCommand = _ => held.Wait(TimeSpan.FromSeconds(20));
        LoadoutBayClient.GreetingWait.Value = TimeSpan.FromMilliseconds(300);
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Warn, "Your cover isn't on the PS2 yet", BaySearch.OnButSilent + " It's kept on this PC. Send to PS2 tries again."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        held.Set();
    });

    // The window can stand open for a while. The PS2 it was opened for is asked for by its own ID, also when the list is another's by then.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NothingGoesToAnotherPs2(bool connectedMeanwhile) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, Cover)] = Handmade;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        var uses = Uses(app, OplArtKind.Cover);
        page.ShowPicture = window =>
        {
            Swap(app, ps2, connectedMeanwhile);
            uses(window);
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Warn, "Your cover isn't on the PS2 yet", $"Another PS2 answers at {host} now, so it wasn't sent. It's kept on this PC. Connect again on Installed Games."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.Equal(Handmade, ps2.Files[(BayFolder.Art, Cover)]);
        Assert.DoesNotContain(BayWire.CommandFileWrite, ps2.Commands);
    });

    // Taking it away asks which PS2 answers too: another one may have a file of the very same name and size.
    [Fact]
    public Task NothingIsTakenAwayOnAnotherPs2() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        var there = ps2.Files[(BayFolder.Art, Cover)];
        var takes = TakesAway();
        page.ShowPicture = window =>
        {
            Swap(app, ps2, connected: false);
            takes(window);
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Warn, "Your cover is gone from this PC", $"Another PS2 answers at {host} now, so nothing on it was changed. Connect again on Installed Games."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.Equal(there, ps2.Files.GetValueOrDefault((BayFolder.Art, Cover)));
    });

    // Another program has the picture kept open, just as it is to be sent: nothing went, and that is what the news says.
    [Fact]
    public Task HeldAsItIsSentItIsntCalledSent() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, Cover)] = Handmade;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var cache = new ArtworkCache(app.Made("Artwork"));
        var page = await Open(app, 1);
        FileStream? held = null;
        var uses = Uses(app, OplArtKind.Cover);
        page.ShowPicture = window =>
        {
            uses(window);
            held = new FileStream(cache.Own.Read(One, OplArtKind.Cover, out _)!.FullPath, FileMode.Open, FileAccess.Read, FileShare.None);
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        held!.Dispose();
        Assert.Equal((StatusKind.Warn, "Your cover isn't on the PS2 yet", "Another program had it open. It's kept on this PC. Send to PS2 tries again."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.Equal(Handmade, ps2.Files[(BayFolder.Art, Cover)]);
    });

    // OPL's partition is full: a bigger one is one press away, or on a disk shared with a PC's partitions where the room can be won.
    [Theory]
    [InlineData(false, "Make OPL's partition bigger…")]
    [InlineData(true, "Open Memory cards")]
    public Task ThereIsNoRoom(bool shared, string link) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.ConsoleInfo = shared ? ps2.ConsoleInfo.Replace("apa_jail=0", "apa_jail=1", StringComparison.Ordinal) : ps2.ConsoleInfo;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        ps2.FileWriteStatus = BayWire.StatusNoSpace;
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Warn, "Your cover isn't on the PS2 yet", link, !shared), (page.Status.Kind, page.Status.Headline, page.Status.Link, page.Status.Opl?.Wanted > 0));
        Assert.Matches("^OPL's partition has no room for it \\([0-9]+ KB\\)\\. It's kept on this PC\\.$", page.Status.Detail);
    });

    [Fact]
    public Task OplNeverMadeItsPartition() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var cache = Cached(app);
        var page = await Open(app, 1);
        ps2.HasOplPartition = false;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind is StatusKind.Error or StatusKind.Warn);
        var why = page.Status.Detail;
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Warn, "Your cover isn't on the PS2 yet", why + " It's kept on this PC. Send to PS2 tries again."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.NotEmpty(why);
        Assert.True(cache.Own.Has(One, OplArtKind.Cover));
    });

    // Another page uses Loadout Bay: it waits its turn, and says so; Cancel leaves it for Send.
    [Fact]
    public Task ItWaitsItsTurn() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        var turn = await app.Main.BayTurn.TakeAsync(BayUse.Setup, CancellationToken.None);
        var change = page.ChangePictureAsync(Row(page, 1), null);
        await Ui.Until(() => page.Status.Headline == BayTurn.Waiting);
        Assert.Equal((true, "the PS2"), (page.IsBusy, page.SendingTo));
        page.CancelCommand.Execute(null);
        await change;
        Assert.Equal((StatusKind.Warn, "Your cover isn't on the PS2 yet", "You cancelled it. It's kept on this PC. Send to PS2 tries again."), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.DoesNotContain(BayWire.CommandFileWrite, ps2.Commands);

        change = page.ChangePictureAsync(Row(page, 1), null);
        await Ui.Until(() => page.Status.Headline == BayTurn.Waiting);
        turn.Dispose();
        await change;
        Assert.Equal(StatusKind.Ok, page.Status.Kind);
        Assert.True(ps2.Files.ContainsKey((BayFolder.Art, Cover)));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task TakenAwayItGoesOnThePs2Too(bool downloaded) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, Background)] = Handmade;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        if (downloaded)
        {
            Cached(app);
        }

        var page = await Open(app, 1);
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.True(ps2.Files.ContainsKey((BayFolder.Art, Cover)));
        page.ShowPicture = TakesAway();
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Ok, "Your cover is gone"), (page.Status.Kind, page.Status.Headline));
        Assert.EndsWith(downloaded ? " has the one Loadout had before." : " has no cover now. Download artwork looks for one.", page.Status.Detail, StringComparison.Ordinal);
        Assert.Equal(downloaded ? Downloaded : null, ps2.Files.GetValueOrDefault((BayFolder.Art, Cover)));
        Assert.Equal(Handmade, ps2.Files[(BayFolder.Art, Background)]);
        Assert.Equal(downloaded, Row(page, 1).ArtPath is not null);
        Assert.Equal(downloaded, app.Main.Installed.Games.Single(game => game.DiscId == One.Canonical).ArtPath is not null);
        Assert.Empty(Asked(app));

        // One put on the PS2 by hand since isn't theirs from here: it stays.
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        ps2.Files[(BayFolder.Art, Cover)] = Handmade;
        page.ShowPicture = TakesAway();
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Ok, Handmade), (page.Status.Kind, ps2.Files[(BayFolder.Art, Cover)]));
    });

    // The cover beneath is one a Connect read from the PS2 as a JPG. It has a name of its own there, so the person's is deleted, not written over.
    [Fact]
    public Task TakenAwayItGoesAlsoWhereAJpgIsBeneath() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        var jpg = Path.ChangeExtension(Cover, ".jpg");
        ps2.Files[(BayFolder.Art, jpg)] = TinyImages.Jpeg;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var cache = new ArtworkCache(app.Made("Artwork"));
        var page = await Open(app, 1);
        await Ui.Until(() => cache.Downloaded(One, OplArtKind.Cover) is { Format: ArtworkFormat.Jpeg });
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal([jpg, Cover], ArtThere());
        page.ShowPicture = TakesAway();
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Ok, "Your cover is gone"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal([jpg], ArtThere());

        IEnumerable<string> ArtThere() => ps2.Files.Keys.Where(file => file.Folder == BayFolder.Art).Select(file => file.Name).Order(StringComparer.Ordinal);
    });

    [Fact]
    public Task ADriveGetsItWhereItsGamesAreListed() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        TestApp.GameOn(x, "SLUS_200.01", "One");
        using var app = new TestApp(x);
        await app.Pick(x);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        var there = Path.Combine(x.Root, "ART", Cover);
        Assert.Equal((StatusKind.Ok, "Cover copied for One"), (page.Status.Kind, page.Status.Headline));
        Assert.StartsWith("It's on STICK (", page.Status.Detail, StringComparison.Ordinal);
        Assert.Equal(x.Key, page.Status.Eject?.Key);
        InstallNewsTests.EjectIsAButton(app, page, x);
        Assert.Equal(new ArtworkCache(app.Made("Artwork")).TryGet(One, OplArtKind.Cover)!.Content, File.ReadAllBytes(there));
        Assert.Equal(there, app.Main.DriveGames.Games.Single().ArtPath);
        Assert.EndsWith(" What the drive has already is kept, but where you chose a picture of your own.", page.SendTip, StringComparison.Ordinal);

        page.ShowPicture = TakesAway();
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal("Your cover is gone", page.Status.Headline);
        Assert.False(File.Exists(there));
        Assert.Null(app.Main.DriveGames.Games.Single().ArtPath);
    });

    // The stick was pulled out while the window was open, and another one has its letter: that one gets nothing, and the PS2 neither.
    [Fact]
    public Task AStickPulledOutMeanwhileGetsNothing() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        var x = TestApp.Drive("STICK", 0x1111);
        TestApp.GameOn(x, "SLUS_200.01", "One");
        using var app = new TestApp(before => Ps2Tests.At(before, host), x);
        await Ps2Tests.Connect(app);
        await app.Pick(x);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        var uses = Uses(app, OplArtKind.Cover);
        page.ShowPicture = window =>
        {
            app.Drives.Now(x with { Label = "OTHER", VolumeSerial = 0x2222 });
            _ = app.Main.Target.RefreshAsync();
            Ui.BehindAQuestion(() => app.Main.Target.Drives.All(drive => drive.Key != x.Key));
            uses(window);
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Warn, "Your cover isn't on " + Loadout.Drives.InstallTarget.NameOf(x) + " yet"), (page.Status.Kind, page.Status.Headline));
        Assert.Matches("^STICK \\(.*\\) isn't there any more\\. It's kept on this PC\\. Copy to .* tries again once the drive is back\\.$", page.Status.Detail);
        Assert.False(Directory.Exists(Path.Combine(x.Root, "ART")));
        Assert.DoesNotContain(BayWire.CommandFileWrite, ps2.Commands);
    });

    // The drive is being ejected or erased, or its games renamed, by the time the window closes: nothing is written to it, nor taken away there.
    [Theory]
    [InlineData("it is being ejected", " is being ejected.", "It is being ejected.")]
    [InlineData("its games are being renamed for their new loader", "'s games are being renamed for their new loader.", "Its games are being renamed for their new loader.")]
    public Task ADriveThatIsBusyGetsNothing(string held, string says, string saysOfOneTakenAway) => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        TestApp.GameOn(x, "SLUS_200.01", "One");
        using var app = new TestApp(x);
        await app.Pick(x);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        var uses = Uses(app, OplArtKind.Cover);
        page.ShowPicture = window =>
        {
            uses(window);
            page.DriveHeld = drive => drive.Key == x.Key ? held : null;
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        var name = Loadout.Drives.InstallTarget.NameOf(x);
        Assert.Equal((StatusKind.Warn, "Your cover isn't on " + name + " yet"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal(name + says + " It's kept on this PC. Copy to " + x.Letter + " tries again.", page.Status.Detail);
        Assert.False(Directory.Exists(Path.Combine(x.Root, "ART")));
        page.ShowPicture = TakesAway();
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(("Your cover is gone from this PC", name + " has it still. " + saysOfOneTakenAway), (page.Status.Headline, page.Status.Detail));
    });

    // The tick replaces what the person may have put there by hand: how many go is asked first, and Loadout Bay is free meanwhile.
    [Fact]
    public Task WhatTheTickReplacesIsAskedFirst() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        var two = (BayFolder.Art, "SLUS_200.02_COV.png");
        ps2.Files[(BayFolder.Art, Cover)] = Handmade;
        ps2.Files[two] = Handmade;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var cache = Cached(app);
        var page = await Open(app);
        var before = page.Status;
        var free = false;
        app.Confirm = question =>
        {
            free = Replaces(question) && app.Main.BayTurn.Holder is null;
            return false;
        };
        page.ReplaceExisting = true;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && Asked(app).Count == 1);
        var question = Asked(app)[0];
        Assert.Equal(
            ("Replace 2 pictures on the PS2?", "They're replaced by the ones on this PC. Pictures put there by hand, as on the Files tab, are lost. Your own pictures from here stay.", "_Replace them", "Cancel", true),
            (question.Title, question.Body, question.ConfirmLabel, question.CancelLabel, question.Destructive));
        Assert.Equal((true, before), (free, page.Status));
        Assert.DoesNotContain(BayWire.CommandFileWrite, ps2.Commands);

        // One of the two is the person's own from here: only the other one is asked for, and both go.
        cache.Own.Keep(One, OplArtKind.Cover, TinyImages.Png((90, 9, 9), (9, 90, 9), (9, 9, 90)));
        app.Confirm = _ => true;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline.StartsWith("Sent", StringComparison.Ordinal));
        Assert.Equal(("Replace 1 picture on the PS2?", 2), (Asked(app)[^1].Title, Asked(app).Count));
        Assert.Equal((cache.TryGet(One, OplArtKind.Cover)!.Content, Downloaded), (ps2.Files[(BayFolder.Art, Cover)], ps2.Files[two]), Bytes);
    });

    // Nothing is asked where nothing goes: without the tick, or with it where nothing of the games' is there.
    [Fact]
    public Task WhereNothingIsReplacedNothingIsAsked() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, "SLUS_999.99_COV.png")] = Handmade;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        Cached(app);
        var page = await Open(app);
        page.ReplaceExisting = true;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline.StartsWith("Sent", StringComparison.Ordinal));
        Assert.Equal("Sent 4 of 4 pictures", page.Status.Headline);
        page.ReplaceExisting = false;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Kind == StatusKind.Ok && !page.Status.Headline.StartsWith("Sent 4", StringComparison.Ordinal));
        Assert.Empty(Asked(app));
    });

    // The answer is for the PS2 whose pictures were counted: another one by then keeps its own.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheAnswerIsForThePs2ThatWasCounted(bool connectedMeanwhile) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, Cover)] = Handmade;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        Cached(app);
        var page = await Open(app);
        app.Confirm = question =>
        {
            if (Replaces(question))
            {
                Swap(app, ps2, connectedMeanwhile);
            }

            return true;
        };
        page.ReplaceExisting = true;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && Asked(app).Count == 1);
        Assert.Equal(
            (StatusKind.Warn, $"Another PS2 answers at {host} now", "Nothing was sent to it. Connect again on Installed Games, then send."),
            (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.Equal(Handmade, ps2.Files[(BayFolder.Art, Cover)]);
        Assert.DoesNotContain(BayWire.CommandFileWrite, ps2.Commands);
    });

    [Fact]
    public Task OnADriveItIsAskedToo() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        TestApp.GameOn(x, "SLUS_200.01", "One");
        var there = Path.Combine(Directory.CreateDirectory(Path.Combine(x.Root, "ART")).FullName, Cover);
        File.WriteAllBytes(there, Handmade);
        using var app = new TestApp(x);
        Cached(app);
        await app.Pick(x);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        var before = page.Status;
        page.ReplaceExisting = true;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && Asked(app).Count == 1);
        Assert.Matches("^Replace 1 picture on STICK \\(", Asked(app)[0].Title);
        Assert.Equal("It's replaced by the one on this PC. Pictures put there by hand are lost. Your own pictures from here stay.", Asked(app)[0].Body);
        Assert.Equal((before, true), (page.Status, File.ReadAllBytes(there).SequenceEqual(Handmade)));
        app.Confirm = _ => true;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline.StartsWith("Copied", StringComparison.Ordinal));
        Assert.Equal(Downloaded, File.ReadAllBytes(there));

        // The stick is another one by the answer: nothing goes there.
        File.WriteAllBytes(there, Handmade);
        app.Confirm = _ =>
        {
            app.Drives.Now(x with { Label = "OTHER", VolumeSerial = 0x2222 });
            var refresh = app.Main.Target.RefreshAsync();
            Ui.BehindAQuestion(() => refresh.IsCompleted && app.Main.Target.Drives.All(drive => drive.Key != x.Key));
            return true;
        };
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && Asked(app).Count == 3);
        Assert.Equal((StatusKind.Warn, "It isn't there any more."), (page.Status.Kind, page.Status.Detail));
        Assert.Equal(Handmade, File.ReadAllBytes(there));
    });

    // Dropped on a game: the window for it, with the picture in it. Anything else is told what to do.
    [Fact]
    public Task WhatIsDroppedOnThePage() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app);
        var (mine, row) = (Picture(app), Row(page, 2));
        var opened = new List<(string Title, string File)>();
        page.ShowPicture = window =>
        {
            Ui.BehindAQuestion(() => window.CanUse);
            opened.Add((window.Title, window.NewText));
        };
        await page.DropAsync([mine], row);
        Assert.Equal([("Picture for Two", Path.GetFileName(mine))], opened);

        foreach (var (paths, on, headline, detail) in new (string[]?, ArtworkRow?, string, string)[]
        {
            ([mine, mine], row, "Drop one picture at a time.", string.Empty),
            ([app.Game("SLUS_200.03", "Three").SourceFile], row, "That isn't a picture", "Games go to the Install page."),
            ([mine, "D:\\game.CHD"], row, "That isn't a picture", "Games go to the Install page."),
            ([app.Made("Images")], row, "That isn't a picture", "Games go to the Install page."),
            ([mine], null, "Drop the picture on a game.", string.Empty),
            (null, row, "The picture isn't in a folder on this PC", "Save it in one first, then drop it on its game."),
        })
        {
            await page.DropAsync(paths, on);
            Assert.Equal((StatusKind.Warn, headline, detail), (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        }

        Assert.Single(opened);
    });

    // The first cover of a game is a person's own: the lists show it as any other, and the wrong game's goes back.
    [Fact]
    public Task WithoutOneThePageIsAsItWas() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        Cached(app);
        var page = await Open(app);
        Assert.Equal(["2 pictures", "2 pictures"], page.Games.Select(game => game.Has));
        Assert.Equal(["Cover, icon", "Cover, icon"], page.Games.Select(game => game.Tip?.Split('.')[0]));
        var asked = ps2.Commands.Count;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline.StartsWith("Sent", StringComparison.Ordinal));
        Assert.Equal("Sent 4 of 4 pictures", page.Status.Headline);
        Assert.Single(ps2.Commands.Skip(asked), command => command == BayWire.CommandFileList);
        Assert.False(Directory.Exists(new ArtworkCache(app.Made("Artwork")).Own.Root));
    });

    // The first screenshot lies on the PS2 under two names, and is one picture to a person: in the list, in the question and in the news.
    [Fact]
    public Task TheFirstScreenshotIsCountedOnce() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var cache = new ArtworkCache(app.Made("Artwork"));
        cache.Store(One, OplArtKind.Screenshot1, Downloaded);
        var page = await Open(app, 1);
        Assert.Equal("1 picture", Row(page, 1).Has);
        Assert.Equal("Sent 1 of 1 picture", await Send());
        Assert.Equal(2, ps2.Files.Keys.Count(file => file.Folder == BayFolder.Art));
        cache.Store(One, OplArtKind.Cover, Downloaded);
        Assert.Equal("Sent 1 of 1 picture", await Send());
        Assert.Contains(" 1 was there already.", page.Status.Detail, StringComparison.Ordinal);

        // The same ones there lose nothing: nothing is asked. Others do, and count once too.
        app.Confirm = _ => true;
        page.ReplaceExisting = true;
        Assert.Equal("Sent 2 of 2 pictures", await Send());
        Assert.Empty(Asked(app));
        foreach (var file in ps2.Files.Keys.Where(file => file.Folder == BayFolder.Art).ToList())
        {
            ps2.Files[file] = Handmade;
        }

        Assert.Equal("Sent 2 of 2 pictures", await Send());
        Assert.Equal("Replace 2 pictures on the PS2?", Asked(app).Single().Title);
        page.ReplaceExisting = false;

        // Taken away here while the PS2 was off: one, too.
        cache.Own.Keep(One, OplArtKind.Screenshot1, TinyImages.Png((90, 9, 9), (9, 90, 9), (9, 9, 90)));
        Assert.Equal("Sent 1 of 1 picture", await Send());
        cache.Own.TakeAway(One, OplArtKind.Screenshot1);
        File.Delete(cache.Downloaded(One, OplArtKind.Screenshot1)!.FullPath);
        Assert.Equal("Took 1 picture away from the PS2", await Send());
        Assert.Equal([Cover], ps2.Files.Keys.Where(file => file.Folder == BayFolder.Art).Select(file => file.Name));

        async Task<string> Send()
        {
            page.SendCommand.Execute(null);
            Assert.False(page.IsIdle);
            await Ui.Until(() => page.IsIdle);
            return page.Status.Headline;
        }
    });

    // A background somebody put on the PS2 with another program, which no Connect reads: the window shows it, and after Use it and Take my picture
    // away the PS2 has it again.
    [Fact]
    public Task WhatThePs2HasIsShownAndComesBack() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, Background)] = Theirs;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        Assert.Equal("Not looked for yet", Row(page, 1).Has);
        var seen = new List<string>();
        page.ShowPicture = window =>
        {
            window.Kind = window.Kinds.Single(item => item.Kind == OplArtKind.Background);
            seen.Add(window.NowText);
            Ui.BehindAQuestion(() => window.NowPicture is not null);
            seen.AddRange([window.NowText, window.NowSpoken]);
            window.Kind = window.Kinds[0];
            seen.Add(window.NowText);
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(["Looking on the PS2…", "On the PS2", "Now: the PS2's background", "None yet"], seen);

        // Closed without Use it: this PC has it now, the PS2 is as it was.
        Assert.Equal(("1 picture", Theirs), (Row(page, 1).Has, ps2.Files[(BayFolder.Art, Background)]));
        page.ShowPicture = Uses(app, OplArtKind.Background);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(new ArtworkCache(app.Made("Artwork")).Own.Read(One, OplArtKind.Background, out _)!.Content, ps2.Files[(BayFolder.Art, Background)]);
        page.ShowPicture = TakesAway(OplArtKind.Background);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(("Your background is gone", "One has the one Loadout had before."), (page.Status.Headline, page.Status.Detail));
        Assert.Equal(Theirs, ps2.Files.GetValueOrDefault((BayFolder.Art, Background)));
    });

    // The PS2 is off, another page uses it, or another PS2 answers: it can't be told what the game has there, and nobody waits for it.
    [Theory]
    [InlineData("off")]
    [InlineData("busy")]
    [InlineData("another")]
    [InlineData("unread")]
    public Task WhereThePs2CantBeAskedTheWindowSaysSo(string why) => Ui.Run(async () =>
    {
        var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, Background)] = Theirs;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        using var on = why == "off" ? null : ps2;
        var turn = why == "busy" ? await app.Main.BayTurn.TakeAsync(BayUse.Setup, CancellationToken.None) : null;
        ps2.FileReadStatus = why == "unread" ? BayWire.StatusIo : 0;
        if (why == "off")
        {
            ps2.Dispose();
        }
        else if (why == "another")
        {
            Swap(app, ps2, connected: false);
        }

        var before = page.Status;
        page.ShowPicture = window =>
        {
            window.Kind = window.Kinds.Single(item => item.Kind == OplArtKind.Background);
            Ui.BehindAQuestion(() => window.NowText != "Looking on the PS2…");
            Assert.Equal(("Couldn't look on the PS2", "Now: couldn't look for the background on the PS2", null), (window.NowText, window.NowSpoken, window.NowPicture));
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        turn?.Dispose();
        Assert.Equal((before, "Not looked for yet"), (page.Status, Row(page, 1).Has));
    });

    // The window goes while it still looks: that ends, and the picture chosen is sent as ever.
    [Fact]
    public Task AWindowClosedWhileItLooksIsNotWaitedFor() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, Background)] = Theirs;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        var cache = new ArtworkCache(app.Made("Artwork")).For(ps2.Listed.ConsoleKey);
        using var goesOn = new ManualResetEventSlim();
        ps2.BeforeCommand = command =>
        {
            if (command == BayWire.CommandFileList)
            {
                goesOn.Wait(TimeSpan.FromSeconds(20));
            }
        };
        page.ShowPicture = window => Assert.Equal("Looking on the PS2…", window.NowText);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((false, true, null), (goesOn.IsSet, page.IsIdle, cache.Downloaded(One, OplArtKind.Background)));
        goesOn.Set();
        page.ShowPicture = Uses(app, OplArtKind.Background);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Ok, "Background sent for One"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal((cache.Own.Read(One, OplArtKind.Background, out _)!.Content, Theirs), (ps2.Files[(BayFolder.Art, Background)], cache.Downloaded(One, OplArtKind.Background)!.Content), Bytes);
    });

    // Two PS2s have a background of their own for the same game: the window shows the one of the PS2 whose games are listed, and that one comes back to it.
    [Fact]
    public Task EachPs2HasItsOwnInTheWindow() => Ui.Run(async () =>
    {
        using var two = new TwoPs2s();
        two.Bedroom.Games = [("PP.SLUS-20001.HDL.One", BayGameTests.Synthetic("Bedroom one", "SLUS_200.01"))];
        var bedrooms = TinyImages.Png((9, 8, 7), (60, 50, 40), (3, 2, 1), (99, 98, 97));
        (two.Living.Files[(BayFolder.Art, Background)], two.Bedroom.Files[(BayFolder.Art, Background)]) = (Theirs, bedrooms);
        var page = await Open(two.App, 1);
        Assert.Equal(Theirs, await NowAsync());
        page.ShowPicture = Uses(two.App, OplArtKind.Background);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Ok, "Background sent for Living one"), (page.Status.Kind, page.Status.Headline));

        await two.Main.PickPs2Async(TwoPs2s.BedroomKey);
        await two.Quiet();
        var cache = new ArtworkCache(two.App.Made("Artwork"));
        var mine = cache.Own.Read(One, OplArtKind.Background, out _)!.Content;
        cache.Own.TakeAway(One, OplArtKind.Background);
        Assert.Equal(bedrooms, await NowAsync());
        cache.Own.Keep(One, OplArtKind.Background, mine);
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline == "Sent 1 of 1 picture");
        Assert.Equal((mine, mine), (two.Living.Files[(BayFolder.Art, Background)], two.Bedroom.Files[(BayFolder.Art, Background)]), Bytes);

        // Taken away in the window on Bedroom, then sent on Living room.
        page.ShowPicture = TakesAway(OplArtKind.Background);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((bedrooms, mine), (two.Bedroom.Files[(BayFolder.Art, Background)], two.Living.Files[(BayFolder.Art, Background)]), Bytes);
        await two.Main.PickPs2Async(TwoPs2s.LivingKey);
        await two.Quiet();
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline.StartsWith("Sent", StringComparison.Ordinal));
        Assert.Equal((bedrooms, Theirs), (two.Bedroom.Files[(BayFolder.Art, Background)], two.Living.Files[(BayFolder.Art, Background)]), Bytes);

        // What the window shows the game has now, once it has looked on the PS2.
        async Task<byte[]?> NowAsync()
        {
            byte[]? now = null;
            page.ShowPicture = window =>
            {
                window.Kind = window.Kinds.Single(item => item.Kind == OplArtKind.Background);
                Ui.BehindAQuestion(() => !window.NowText.StartsWith("Looking", StringComparison.Ordinal));
                now = ((CachedArtwork?)Private.Get(window, "_now"))?.Content;
            };
            await page.ChangePictureAsync(Row(page, 1), null);
            return now;
        }
    });

    // The person's own of this PC, which this PS2 never got: taken away, the game has the PS2's still, and the news says so.
    [Fact]
    public Task OneNeverSentHereLeavesThePs2s() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, Background)] = Theirs;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        var cache = new ArtworkCache(app.Made("Artwork")).For(ps2.Listed.ConsoleKey);
        cache.Own.Keep(One, OplArtKind.Background, Downloaded);
        page.ShowPicture = window =>
        {
            window.Kind = window.Kinds.Single(item => item.Kind == OplArtKind.Background);
            Ui.BehindAQuestion(() => cache.Downloaded(One, OplArtKind.Background) is not null);
            Assert.Equal("Yours", window.NowText);
            window.TakeAwayCommand.Execute(null);
            Ui.BehindAQuestion(() => window.Done is not null);
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(("Your background is gone", "One has the one Loadout had before."), (page.Status.Headline, page.Status.Detail));
        Assert.Equal(Theirs, ps2.Files[(BayFolder.Art, Background)]);
    });

    // The same where the window couldn't look, so that this PC has none: Download artwork isn't what is left to do.
    [Theory]
    [InlineData(false, Background)]
    [InlineData(false, "SLUS_200.01_BG.jpg")]
    [InlineData(true, Background)]
    public Task OneThatIsThereStillIsntCalledNone(bool onDrive, string name) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        var theirs = name == Background ? Theirs : TinyImages.Jpeg;
        ps2.Files[(BayFolder.Art, name)] = theirs;
        var x = TestApp.Drive("STICK", 0x1111);
        TestApp.GameOn(x, "SLUS_200.01", "One");
        var file = Path.Combine(Directory.CreateDirectory(Path.Combine(x.Root, "ART")).FullName, name);
        File.WriteAllBytes(file, theirs);
        using var app = new TestApp(before => Ps2Tests.At(before, host), x);
        var page = await Open(app);
        if (onDrive)
        {
            await app.Pick(x);
            await Ui.Until(() => app.Main.DriveGames.HasGames);
        }

        page.SetPicked([Row(page, 1)]);
        var cache = new ArtworkCache(app.Made("Artwork")).For(ps2.Listed.ConsoleKey);
        cache.Own.Keep(One, OplArtKind.Background, Downloaded);
        ps2.FileReadStatus = BayWire.StatusIo;
        page.DriveHeld = _ => "it is being ejected";
        page.ShowPicture = window =>
        {
            window.Kind = window.Kinds.Single(item => item.Kind == OplArtKind.Background);
            Ui.BehindAQuestion(() => window.NowText == "Yours" && app.Log.Recent.Any(line => line.Contains(Driver, StringComparison.Ordinal)) != onDrive && app.Main.BayTurn.Holder is null);
            page.DriveHeld = null;
            TakesAway(OplArtKind.Background)(window);
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Null(cache.Downloaded(One, OplArtKind.Background));
        Assert.Equal(
            (StatusKind.Ok, "Your background is gone", (onDrive ? Loadout.Drives.InstallTarget.NameOf(x) : "The PS2") + " has its own background still."),
            (page.Status.Kind, page.Status.Headline, page.Status.Detail));
        Assert.Equal(theirs, onDrive ? File.ReadAllBytes(file) : ps2.Files[(BayFolder.Art, name)]);
    });

    // While another program has the person's own open, the one on the PS2, sent from here, isn't told from somebody's by its size: it isn't kept as that.
    [Fact]
    public Task OnesOwnThatIsHeldIsntKeptAsThePs2s() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        page.ShowPicture = Uses(app, OplArtKind.Background);
        await page.ChangePictureAsync(Row(page, 1), null);
        var cache = new ArtworkCache(app.Made("Artwork")).For(ps2.Listed.ConsoleKey);
        using (new FileStream(cache.Own.Read(One, OplArtKind.Background, out _)!.FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            page.ShowPicture = window => Ui.BehindAQuestion(() => app.Main.BayTurn.Holder is null && !window.NowText.StartsWith("Looking", StringComparison.Ordinal));
            await page.ChangePictureAsync(Row(page, 1), null);
        }

        Assert.True(ps2.Files.ContainsKey((BayFolder.Art, Background)));
        Assert.Null(cache.Downloaded(One, OplArtKind.Background));
    });

    // Nothing is read for the window from a drive that is being ejected or erased, or whose games are being renamed.
    [Fact]
    public Task TheWindowLooksOnNoBusyDrive() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        TestApp.GameOn(x, "SLUS_200.01", "One");
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(x.Root, "ART")).FullName, Background), Theirs);
        using var app = new TestApp(x);
        await app.Pick(x);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        page.DriveHeld = _ => "it is being ejected";
        var now = string.Empty;
        page.ShowPicture = window =>
        {
            window.Kind = window.Kinds.Single(item => item.Kind == OplArtKind.Background);
            Ui.BehindAQuestion(() => !window.NowText.StartsWith("Looking", StringComparison.Ordinal));
            now = window.NowText;
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal("Couldn't look on " + Loadout.Drives.InstallTarget.NameOf(x), now);
        Assert.Null(new ArtworkCache(app.Made("Artwork")).Downloaded(One, OplArtKind.Background));
    });

    // The one there can't be read: the person's own waits on this PC, and the news says why.
    [Fact]
    public Task WhatCantBeKeptFirstStaysOnThePs2() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        ps2.Files[(BayFolder.Art, Background)] = Theirs;
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        ps2.FileReadStatus = BayWire.StatusIo;
        page.ShowPicture = Uses(app, OplArtKind.Background);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Warn, "Your background isn't on the PS2 yet"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal("The picture the PS2 has couldn't be copied to this PC first, so it stays. Yours is kept on this PC. Send to PS2 tries again.", page.Status.Detail);
        Assert.Contains(app.Log.Recent, line => line.Contains(Driver, StringComparison.Ordinal));
        Assert.Equal(Theirs, ps2.Files[(BayFolder.Art, Background)]);
        ps2.FileReadStatus = 0;
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline == "Sent 1 of 1 picture");
        Assert.Equal(Theirs, new ArtworkCache(app.Made("Artwork")).For(ps2.Listed.ConsoleKey).Downloaded(One, OplArtKind.Background)!.Content);
    });

    // A drive's covers aren't read by anything before: the same, with the stick's name.
    [Fact]
    public Task WhatADriveHasIsShownAndComesBack() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        TestApp.GameOn(x, "SLUS_200.01", "One");
        var there = Path.Combine(Directory.CreateDirectory(Path.Combine(x.Root, "ART")).FullName, Cover);
        File.WriteAllBytes(there, Theirs);
        using var app = new TestApp(x);
        await app.Pick(x);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        var uses = Uses(app, OplArtKind.Cover);
        var now = string.Empty;
        page.ShowPicture = window =>
        {
            Ui.BehindAQuestion(() => window.NowPicture is not null);
            now = window.NowText;
            uses(window);
        };
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal("On " + Loadout.Drives.InstallTarget.NameOf(x), now);
        Assert.Equal(new ArtworkCache(app.Made("Artwork")).TryGet(One, OplArtKind.Cover)!.Content, File.ReadAllBytes(there));
        page.ShowPicture = TakesAway();
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Ok, "One has the one Loadout had before."), (page.Status.Kind, page.Status.Detail));
        Assert.Equal(Theirs, File.ReadAllBytes(there));
        Assert.Equal(there, app.Main.DriveGames.Games.Single().ArtPath);
    });

    // News is of the place whose games are listed: another one picked under GAMES ON has none of it.
    [Fact]
    public Task ThePs2sNewsGoesAsADriveIsPicked() => Ui.Run(async () =>
    {
        var ps2 = Ps2Tests.Ps2(out var host);
        var x = TestApp.Drive("STICK", 0x1111);
        TestApp.GameOn(x, "SLUS_200.01", "One");
        using var app = new TestApp(before => Ps2Tests.At(before, host), x);
        var page = await Open(app, 1);
        ps2.Dispose();
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal((StatusKind.Warn, "Your cover isn't on the PS2 yet"), (page.Status.Kind, page.Status.Headline));
        page.Refresh();
        Assert.Equal(StatusKind.Warn, page.Status.Kind);
        await app.Pick(x);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        Assert.Equal((StatusKind.Idle, "Some pictures weren't looked for yet"), (page.Status.Kind, page.Status.Headline));

        // The stick is pulled out with news of what went wrong there: that stays, as nobody picked anything else.
        page.SetPicked([Row(page, 1)]);
        Directory.Delete(Directory.CreateDirectory(Path.Combine(x.Root, "ART")).FullName);
        File.WriteAllText(Path.Combine(x.Root, "ART"), "A file where the folder should be.");
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(StatusKind.Warn, page.Status.Kind);
        var news = page.Status.Headline;
        app.Drives.Now();
        await app.Main.Target.RefreshAsync();
        await Ui.Until(() => app.Main.Target.Drive is null);
        await Ui.Idle();
        Assert.Equal((StatusKind.Warn, news), (page.Status.Kind, page.Status.Headline));
    });

    // OPL shows no artwork while its Cover Art is off, as it is at first: said where PS2 Setup read that of this PS2, once for each read.
    [Theory]
    [InlineData("enable_coverart=0", true)]
    [InlineData("enable_coverart=1", false)]
    [InlineData(null, false)]
    public Task WithCoverArtOffTheNewsSaysSo(string? settings, bool off) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        if (settings is not null)
        {
            ps2.PathFiles["hdd0:+OPL/conf_opl.cfg"] = System.Text.Encoding.ASCII.GetBytes(settings + "\r\n");
        }

        using var app = new TestApp(before => Ps2Tests.At(before, host));
        Cached(app);
        const string Off = "OPL shows no artwork yet: turn on Cover Art in its Display Settings.", List = "Open the game list in OPL to see ";
        await Ps2Tests.OpenSetup(app);
        var page = await Open(app);
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline == "Sent 4 of 4 pictures");
        Assert.StartsWith(off ? Off : List + "them.", page.Status.Detail, StringComparison.Ordinal);
        page.SetPicked([Row(page, 1)]);
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(List + "it.", page.Status.Detail);

        // Read again, it is said again, also of the one picture; nothing is read for it.
        app.Main.Setup.ConnectCommand.Execute(null);
        await Ui.Until(() => app.Main.Setup.IsIdle && app.Main.BayTurn.Holder is null);
        var reads = ps2.Commands.Count(command => command == BayWire.CommandPathRead);
        page.ShowPicture = Uses(app, OplArtKind.Cover, first: 1);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(off ? Off : List + "it.", page.Status.Detail);
        Assert.Equal(reads, ps2.Commands.Count(command => command == BayWire.CommandPathRead));
    });

    [Fact]
    public Task OnlyScreenshotsAndBackgroundsAreOnTheInfoPage() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var cache = new ArtworkCache(app.Made("Artwork"));
        cache.Store(One, OplArtKind.Background, Downloaded);
        var page = await Open(app);
        page.SendCommand.Execute(null);
        await Ui.Until(() => page.IsIdle && page.Status.Headline == "Sent 1 of 1 picture");
        Assert.StartsWith("See it on the game's info page (Square) in OPL.", page.Status.Detail, StringComparison.Ordinal);
    });

    // What the PS2's driver or Windows says of a file goes to Logs: the news says what became of the picture, and what to press.
    [Theory]
    [InlineData("write")]
    [InlineData("list")]
    [InlineData("delete")]
    public Task ADriversWordsGoToLogsAlone(string at) => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = await Open(app, 1);
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        if (at == "delete")
        {
            await page.ChangePictureAsync(Row(page, 1), null);
            Assert.Equal(StatusKind.Ok, page.Status.Kind);
            page.ShowPicture = TakesAway();
        }

        ps2.FileWriteStatus = at == "write" ? BayWire.StatusIo : 0;
        ps2.FileListStatus = at == "list" ? BayWire.StatusIo : 0;
        ps2.FileDeleteStatus = at == "delete" ? BayWire.StatusIo : 0;
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(
            at == "delete" ? ("Your cover is gone from this PC", "The PS2 has it still. Send to PS2 takes it away there.")
                : ("Your cover isn't on the PS2 yet", "It couldn't be written there. It's kept on this PC. Send to PS2 tries again."),
            (page.Status.Headline, page.Status.Detail));
        Assert.Contains(app.Log.Recent, line => line.Contains(Driver, StringComparison.Ordinal));
    });

    [Fact]
    public Task WindowsWordsOfADriveGoToLogsAlone() => Ui.Run(async () =>
    {
        var x = TestApp.Drive("STICK", 0x1111);
        TestApp.GameOn(x, "SLUS_200.01", "One");
        using var app = new TestApp(x);
        await app.Pick(x);
        await Ui.Until(() => app.Main.DriveGames.HasGames);
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        File.WriteAllText(Path.Combine(x.Root, "ART"), "A file where the folder should be.");
        page.ShowPicture = Uses(app, OplArtKind.Cover);
        await page.ChangePictureAsync(Row(page, 1), null);
        Assert.Equal(
            ("Your cover isn't on " + Loadout.Drives.InstallTarget.NameOf(x) + " yet", "It couldn't be written there. It's kept on this PC. Copy to " + x.Letter + " tries again."),
            (page.Status.Headline, page.Status.Detail));
        Assert.Contains(app.Log.Recent, line => line.Contains("Your cover wasn't copied", StringComparison.Ordinal) && line.Contains("ART", StringComparison.Ordinal));
    });

    // Nothing was read yet: the PS2 may be full of games. The card says so once, without the panel over it, which comes for news.
    [Fact]
    public Task TheEmptyPageAsksToConnect() => Ui.Run(async () =>
    {
        using var ps2 = Ps2Tests.Ps2(out var host);
        var games = ps2.Games;
        ps2.Games = [];
        using var app = new TestApp(before => Ps2Tests.At(before, host));
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        Assert.Equal(("Connect to see your games", "Artwork is for the games on the PS2. Connect on Installed Games first."), (page.EmptyHeadline, page.EmptyDetail));
        Assert.Equal((false, true, false), (page.HasGames, page.NeedsConnect, page.ShowsStatus));
        Assert.Equal((false, false), (page.CanWork, page.CanChangePicture));
        var told = new List<string?>();
        page.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        await page.DropAsync([Picture(app)], null);
        Assert.Equal((StatusKind.Warn, true), (page.Status.Kind, page.ShowsStatus));
        Assert.Contains(nameof(page.ShowsStatus), told);

        // Read, and it has none.
        await Ps2Tests.Connect(app);
        page.Refresh();
        Assert.Equal(("No installed games yet", "Artwork is for the games on the PS2. Install one first."), (page.EmptyHeadline, page.EmptyDetail));
        Assert.Equal((false, false, false), (page.HasGames, page.NeedsConnect, page.ShowsStatus));
        Assert.False(page.CanWork);
        ps2.Games = games;
        told.Clear();
        await Ps2Tests.Connect(app);
        page.Refresh();
        Assert.Equal((true, true, true), (page.HasGames, page.ShowsStatus, page.CanWork));
        Assert.Contains(nameof(page.CanWork), told);

        // Its games are gone, the one selected with them: the buttons are off again, and count nothing.
        page.SetPicked([Row(page, 1)]);
        Assert.Equal(("_Download artwork (1)", "_Send to PS2 (1)", true), (page.DownloadLabel, page.SendLabel, page.CanChangePicture));
        ps2.Games = [];
        await Ps2Tests.Connect(app);
        page.Refresh();
        Assert.Equal(("_Download artwork", "_Send to PS2", false, false), (page.DownloadLabel, page.SendLabel, page.CanWork, page.CanChangePicture));
    });

    // The panel and the card's two buttons go by that, in the window's own XAML.
    [Fact]
    public void TheEmptyPagesPanelGoes()
    {
        var window = ArtworkBarTests.View("MainWindow.xaml");
        var from = window.IndexOf("DataType=\"{x:Type local:ArtworkViewModel}\"", StringComparison.Ordinal);
        var page = window[from..window.IndexOf("</DataTemplate>", window.IndexOf("Go to Install\"", from, StringComparison.Ordinal), StringComparison.Ordinal)];
        Assert.Matches("Visibility=\"\\{Binding ShowsStatus, Converter=\\{StaticResource VisibleWhenTrue\\}\\}\">\\s*<c:StatusPanel ", page);
        Assert.Matches("Content=\"Go to Installed Games\"\\s*Visibility=\"\\{Binding NeedsConnect, Converter=\\{StaticResource VisibleWhenTrue\\}\\}\"", page);
        Assert.Matches("Content=\"Go to Install\"\\s*Visibility=\"\\{Binding NeedsConnect, Converter=\\{StaticResource CollapsedWhenTrue\\}\\}\"", page);
    }

    // What the page asked before a send; a Connect has questions of its own.
    private static List<Question> Asked(TestApp app) => [.. app.Questions.Where(Replaces)];

    private static bool Replaces(Question question) => question.Title.StartsWith("Replace ", StringComparison.Ordinal);

    private static DiscId One => DiscId.TryParse("SLUS-20001", out var id) ? id : default;

    private static async Task<ArtworkViewModel> Open(TestApp app, int? pick = null)
    {
        await Ps2Tests.Connect(app);
        var page = app.Main.Artwork;
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        await Ui.Until(() => app.Main.BayTurn.Holder is null);
        page.SetPicked(pick is { } n ? [Row(page, n)] : []);
        return page;
    }

    internal static ArtworkRow Row(ArtworkViewModel page, int n) => page.Games.Single(row => row.DiscId == "SLUS-2000" + n);

    // A cover and an icon downloaded for both games.
    internal static ArtworkCache Cached(TestApp app)
    {
        var cache = new ArtworkCache(app.Made("Artwork"));
        foreach (var id in new[] { "SLUS-20001", "SLUS-20002" })
        {
            Assert.True(DiscId.TryParse(id, out var disc));
            Assert.All([OplArtKind.Cover, OplArtKind.Icon], kind => Assert.Equal(ArtworkInspectionStatus.Valid, cache.Store(disc, kind, Downloaded).Status));
        }

        return cache;
    }

    private static string Picture(TestApp app, int first = 0) => OwnPictureWindowTests.Stripes(Path.Combine(app.Made("Pictures"), $"mine {first}.png"), 300, 300, first);

    // What a person does in the window: a picture, Use it.
    internal static Action<OwnPictureViewModel> Uses(TestApp app, OplArtKind kind, int first = 0) => window =>
    {
        window.Kind = window.Kinds.Single(item => item.Kind == kind);
        _ = window.ReadAsync(Picture(app, first));
        Ui.BehindAQuestion(() => window.CanUse);
        window.UseCommand.Execute(null);
        Ui.BehindAQuestion(() => window.Done is not null);
    };

    internal static Action<OwnPictureViewModel> TakesAway(OplArtKind kind = OplArtKind.Cover) => window =>
    {
        window.Kind = window.Kinds.Single(item => item.Kind == kind);
        window.TakeAwayCommand.Execute(null);
        Ui.BehindAQuestion(() => window.Done is not null);
    };

    // Another PS2 is on at the address, and with connected a Connect met it meanwhile, which goes to no other PS2 behind a window.
    private static void Swap(TestApp app, FakeLoadoutBay ps2, bool connected)
    {
        ps2.ConsoleInfo = ps2.ConsoleInfo.Replace("console_id=0123456789ABCDEF", "console_id=FEDCBA9876543210", StringComparison.Ordinal);
        if (connected)
        {
            var games = app.Main.Installed;
            var was = games.Listed;
            games.ConnectCommand.Execute(null);
            Ui.BehindAQuestion(() => !games.IsConnected && !games.IsConnectRunning && games.CanConnect && app.Main.BayTurn.Holder is null);
            Assert.Equal(was, games.Listed);
        }
    }

    private static HashSet<string> Told(System.ComponentModel.INotifyPropertyChanged who)
    {
        var told = new HashSet<string>();
        who.PropertyChanged += (_, e) => told.Add(e.PropertyName ?? string.Empty);
        return told;
    }

    private static bool Bytes((byte[] A, byte[] B) one, (byte[] A, byte[] B) other) => one.A.SequenceEqual(other.A) && one.B.SequenceEqual(other.B);
}
