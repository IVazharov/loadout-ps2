using System.Collections.Specialized;
using Loadout.Artwork;
using Loadout.Core;
using Loadout.Discs;
using Loadout.Drives;
using Loadout.Metadata;
using Loadout.Persistence;

namespace Loadout.App;

/// <summary>
/// A website that takes the connection and says nothing, as redump.org did for an afternoon: Back up discs said "Insert a PS2 disc" for ten minutes
/// with the disc in the drive, and a job that asks for each game waited for each of them.
/// </summary>
public sealed class SilentWebsiteTests
{
    private const int Sectors = 1200;
    private const string Insert = "Insert a PS2 disc";
    private const string LooksUp = "Looking up the disc's title";

    private readonly DriveTarget _x = TestApp.Drive("STICK", 0x1111);

    [Theory]
    [InlineData(WebsiteDoes.Nothing)]
    [InlineData(WebsiteDoes.Half)]
    public Task ADiscRedumpGivesNoAnswerForIsShownWithoutItsList(WebsiteDoes does) => Ui.Run(async () =>
    {
        using var site = new QuietWebsite(does) { KeepsWaiting = true };
        using var app = Asking(site);
        var page = app.Main.Backup;
        var said = Said(page);
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        var looks = BackupTests.Look(app);
        await Ui.Until(() => site.Asked == 1);
        Assert.Equal((StatusKind.Busy, LooksUp), (page.Status.Kind, page.Status.Headline));
        Assert.Equal("In Redump's list of discs, by its size. That takes 20 seconds at most.", page.Status.Detail);
        Assert.False(page.CanBackUp);
        DiscNewsTests.Fits(app);

        // By its label, as without the internet.
        site.KeepsWaiting = false;
        await Shown(looks);
        Assert.Equal(("GAME", "Ready to back up"), (page.SelectedDisc?.Title, page.Status.Headline));
        Assert.DoesNotContain(Insert, said);

        // Its copy is made and kept, and says who didn't answer; nothing waits for that site again at once.
        page.BackUpCommand.Execute(null);
        await Ui.Until(() => !page.IsWorking && page.Backups.Count == 1);
        Assert.Equal((StatusKind.Warn, "Backed up GAME; not checked yet"), (page.Status.Kind, page.Status.Headline));
        Assert.Equal("redump.org didn't answer in time. The copy is checked when Loadout next gets the list.", page.Status.Detail);
        Assert.Equal("Not checked yet", Assert.Single(page.Backups).ResultLabel);
        Assert.Equal(1, site.Asked);
    });

    [Fact]
    public Task TheNextDiscIsntKeptWaitingForItAgain() => Ui.Run(async () =>
    {
        using var site = new QuietWebsite(WebsiteDoes.Nothing);
        using var app = Asking(site);
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        await Shown(BackupTests.Look(app));

        var said = Said(app.Main.Backup);
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.02", Sectors));
        await Shown(BackupTests.Look(app));
        Assert.Equal("SLUS-20002", app.Main.Backup.SelectedDisc?.Disc.Identity?.DiscId?.Canonical);
        Assert.DoesNotContain(LooksUp, said);
        Assert.Equal(1, site.Asked);
    });

    // A line so slow that the list is still coming: the disc isn't kept waiting for all of it, and the copy's check gets it.
    [Fact]
    public Task AListThatComesTooSlowlyIsThereForTheCopysCheck() => Ui.Run(async () =>
    {
        using var site = new QuietWebsite(WebsiteDoes.Held);
        using var app = Asking(site);
        app.RedumpLists(TestApp.Disc("SLUS_200.01", Sectors));
        site.Body = await (await app.Net.Answers!(null!)).Content.ReadAsByteArrayAsync();
        Web(app, site);
        Redump(app).Patience = TimeSpan.FromSeconds(0.3);
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        await Shown(BackupTests.Look(app));
        Assert.Equal("GAME", app.Main.Backup.SelectedDisc?.Title);

        site.LetGo();
        app.Main.Backup.BackUpCommand.Execute(null);
        await Ui.Until(() => !app.Main.Backup.IsWorking && app.Main.Backup.Backups.Count == 1);
        Assert.Equal("Matches Redump", Assert.Single(app.Main.Backup.Backups).ResultLabel);
        Assert.Equal(1, site.Asked);
    });

    // The fault planted here in dev.403, that the drive isn't looked at again before the answer is used: the first disc's name on the second one, and
    // with Keep going its backup began.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ALateAnswerIsNeverPutOnAnotherDisc(bool seenInTheWait) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var titles = new Held();
        Private.Set(app.Main.Backup, "_titles", titles);
        var page = app.Main.Backup;
        page.KeepGoing = true;
        var offered = Offered(page);
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        var looks = BackupTests.Look(app);
        await Ui.Until(() => page.Status.Headline == LooksUp);

        app.Discs.Put(TestApp.Disc("SLUS_200.02", Sectors));
        if (seenInTheWait)
        {
            await Shown(looks);
        }

        titles.Of("SLUS-20001").SetResult("The first");
        await Shown(looks);
        await Ui.Idle();
        Assert.Empty(offered);
        Assert.Equal((null, false), (page.SelectedDisc, page.CanBackUp));
        Assert.NotEqual(Insert, page.Status.Headline);

        // The next look, which the page's timer does, sees the other one.
        titles.Of("SLUS-20002").SetResult("The second");
        page.KeepGoing = false;
        await Rests(app);
        await Shown(BackupTests.Look(app));
        Assert.Equal(["The second"], offered);
        Assert.Equal(("The second", "Ready to back up"), (page.SelectedDisc?.Title, page.Status.Headline));
    });

    [Fact]
    public Task ADiscTakenOutInTheWaitDoesntComeBack() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var titles = new Held();
        Private.Set(app.Main.Backup, "_titles", titles);
        var page = app.Main.Backup;
        var offered = Offered(page);
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        var looks = BackupTests.Look(app);
        await Ui.Until(() => page.Status.Headline == LooksUp);

        app.Discs.Put(null);
        await Shown(looks);
        Assert.Equal(Insert, page.Status.Headline);
        titles.Of("SLUS-20001").SetResult("The first");
        await Ui.Idle();
        await Rests(app);
        await BackupTests.Look(app);
        Assert.Empty(offered);
        Assert.Equal((Insert, null), (page.Status.Headline, page.SelectedDisc));

        // The same disc put in again is looked up anew.
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        await Shown(BackupTests.Look(app));
        Assert.Equal("The first", page.SelectedDisc?.Title);
    });

    // F5 reads the backup folder again: the page goes on with the disc, and asks for none.
    [Fact]
    public Task RefreshInTheWaitChangesNothingOfIt() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        app.Backup("SLUS_200.05", "Shrek 2");
        var titles = new Held();
        Private.Set(app.Main.Backup, "_titles", titles);
        var page = app.Main.Backup;
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        var looks = BackupTests.Look(app);
        await Ui.Until(() => page.Status.Headline == LooksUp);
        Assert.Equal("In OPL's list of game titles, by disc ID.", page.Status.Detail);

        page.RefreshList();
        await Ui.Idle();
        Assert.Equal(LooksUp, page.Status.Headline);
        titles.Of("SLUS-20001").SetResult("The first");
        await Shown(looks);
        Assert.Equal(("The first", "Ready to back up"), (page.SelectedDisc?.Title, page.Status.Headline));
        Assert.Single(page.Discs);
    });

    // A disc changed so fast that the empty drive wasn't seen: the one before isn't offered while the new one is looked up.
    [Fact]
    public Task TheDiscBeforeIsntOfferedInTheWait() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        await BackupTests.PutIn(app);
        var titles = new Held();
        Private.Set(app.Main.Backup, "_titles", titles);
        var page = app.Main.Backup;
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.02", Sectors));
        var looks = BackupTests.Look(app);
        await Ui.Until(() => page.Status.Headline == LooksUp);
        Assert.Equal((null, false), (page.SelectedDisc, page.CanBackUp));
        titles.Of("SLUS-20002").SetResult("The second");
        await Shown(looks);
        Assert.Equal("The second", page.SelectedDisc?.Title);
    });

    // Two drives with a disc each, and the one shown is changed for a disc that takes long to look up: the other drive's is offered meanwhile. The page's own
    // picker takes the selection away as the disc goes from its list, which the page without its view doesn't.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheOtherDrivesDiscIsOfferedInTheWait(bool withView) => Ui.Run(async () =>
    {
        using var app = new TestApp();
        var second = new FakeDiscs();
        var page = app.Main.Backup;
        Private.Set(page, "_drives", new TwoDrives(app.Discs, second));
        var titles = new Held();
        titles.Of("SLUS-20001").SetResult("The first");
        titles.Of("SLUS-20002").SetResult("The second");
        Private.Set(page, "_titles", titles);
        app.Main.SelectedPage = app.Main.Pages.First(each => each.Content == page);
        using var view = withView ? new PageView(page, app.Main) : null;
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        second.Put(TestApp.Disc("SLUS_200.02", Sectors));
        await Shown(BackupTests.Look(app));
        view?.LayOut();
        page.SelectedDisc = page.Discs.First(disc => disc.Title == "The first");
        view?.LayOut();
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.03", Sectors));
        var looks = BackupTests.Look(app);
        await Ui.Until(() => titles.Asked.Contains("SLUS-20003"));
        await Ui.Idle();
        Assert.Equal(("The second", "Ready to back up"), (page.SelectedDisc?.Title, page.Status.Headline));
        Assert.True(page.CanBackUp);

        titles.Of("SLUS-20003").SetResult("The third");
        await Shown(looks);
        Assert.Equal(("The third", 2), (page.SelectedDisc?.Title, page.Discs.Count));
    });

    // A drive takes its time to spin a disc up and read which game it is.
    [Fact]
    public Task WhileTheDriveReadsTheDiscThePageSaysSo() => Ui.Run(async () =>
    {
        using var app = new TestApp();
        using var go = new ManualResetEventSlim();
        Private.Set(app.Main.Backup, "_drives", new SlowDrive(app.Discs, go));
        var page = app.Main.Backup;
        await Rests(app);
        app.Discs.Put(TestApp.Disc("SLUS_200.01", Sectors));
        var looks = BackupTests.Look(app);
        await Ui.Until(() => page.Status.Headline != Insert);
        Assert.Equal((StatusKind.Busy, "Reading the disc in drive S"), (page.Status.Kind, page.Status.Headline));
        DiscNewsTests.Fits(app);

        // The tray opened again before it could.
        app.Discs.Put(null);
        go.Set();
        await Shown(looks);
        Assert.Equal(Insert, page.Status.Headline);
    });

    // Twenty games and five pictures each: the artwork's site is waited for once for the whole install, not twice for each game.
    [Fact]
    public Task AnInstallWaitsForTheArtworksSiteOnce() => Ui.Run(async () =>
    {
        using var site = new QuietWebsite(WebsiteDoes.Nothing);
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with { InstallPage = new InstallOptions() }), _x);
        Private.Set(Private.Get(app.Main.Install, "_artworkDownloader")!, "_provider", new Luden02ArtworkProvider(site.Client(), "http://redump.org/art/"));
        await app.Pick(_x);
        string[] games = ["SLUS_200.01", "SLUS_200.02", "SLUS_200.03"];
        foreach (var id in games)
        {
            await Ps2Tests.Queue(app, id);
        }

        app.Main.Install.InstallCommand.Execute(null);
        await Ui.Until(() => !app.Main.Install.IsWorking && app.Main.Install.Status.Headline.StartsWith("Installed", StringComparison.Ordinal));
        await app.Settled();
        Assert.Equal(1, site.Asked);
        Assert.Equal(3, app.Main.Install.Items.Count);
        Assert.All(app.Main.Install.Items, item => Assert.Equal("No artwork: is this PC on the internet?", item.FriendlyDetail));
    });

    // Two pictures of the first game that fail at once, as on a line that breaks for a moment: only that game goes without its artwork.
    [Fact]
    public Task AnInstallAsksOnAfterPicturesThatFailAtOnce() => Ui.Run(async () =>
    {
        using var app = new TestApp(before => before.SettingsStore.Save(before.SettingsStore.Load() with { InstallPage = new InstallOptions() }), _x);
        var site = new Broken(pictures: 2);
        Private.Set(Private.Get(app.Main.Install, "_artworkDownloader")!, "_provider", site);
        await app.Pick(_x);
        string[] games = ["SLUS_200.01", "SLUS_200.02", "SLUS_200.03"];
        foreach (var id in games)
        {
            await Ps2Tests.Queue(app, id);
        }

        app.Main.Install.InstallCommand.Execute(null);
        await Ui.Until(() => !app.Main.Install.IsWorking && app.Main.Install.Status.Headline.StartsWith("Installed", StringComparison.Ordinal));
        await app.Settled();
        Assert.Equal(["SLUS-20001", "SLUS-20002", "SLUS-20003"], site.Games);
        Assert.Equal(
            ["No artwork: is this PC on the internet?", "No artwork found", "No artwork found"],
            app.Main.Install.Items.Select(item => item.FriendlyDetail));
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task TheArtworkPageSaysWhoStoppedIt(bool cancels) => Ui.Run(async () =>
    {
        TestApp.GameOn(_x, "SLUS_200.01", "One");
        TestApp.GameOn(_x, "SLUS_200.02", "Two");
        using var site = new QuietWebsite(WebsiteDoes.Half);
        using var app = new TestApp(_x);
        var art = app.Main.Artwork;
        Private.Set(Private.Get(art, "_downloader")!, "_provider", new Luden02ArtworkProvider(cancels ? site.Client(60, 60) : site.Client(), "http://redump.org/art/"));
        await app.Pick(_x);
        app.Main.SelectedPage = app.Main.Pages.First(page => page.Content == art);
        await Ui.Until(() => art.Games.Count == 2);
        art.DownloadCommand.Execute(null);
        await Ui.Until(() => site.Asked == 1);
        if (cancels)
        {
            art.CancelCommand.Execute(null);
        }

        await Ui.Until(() => art.IsIdle);
        Assert.Equal((StatusKind.Warn, cancels ? "Download cancelled" : "Couldn't look for artwork"), (art.Status.Kind, art.Status.Headline));
        Assert.Equal(1, site.Asked);
    });

    [Theory]
    [InlineData(WebsiteDoes.Nothing)]
    [InlineData(WebsiteDoes.Half)]
    public Task ACheckForUpdatesSaysWhoDidntAnswer(WebsiteDoes does) => Ui.Run(async () =>
    {
        using var site = new QuietWebsite(does);
        using var app = new TestApp();
        using var about = new AboutViewModel(new Loadout.Updates.GitHubReleaseFeed(site.Client(), "1.0.0"), app.Log);
        await Shown(about.CheckAsync(CancellationToken.None));
        Assert.Equal("Couldn't check. GitHub didn't answer in time. Check that this PC is online.", about.CheckResult);
        Assert.False(about.IsChecking);
    });

    // An app whose title list has none of these discs, and whose Redump is the site.
    private static TestApp Asking(QuietWebsite site)
    {
        var app = new TestApp();
        Private.Set(app.Main.Backup, "_titles", new Held(knowsNone: true));
        Web(app, site);

        // What ends the wait is the site's silence, not that a disc waits only so long for a list that goes on coming.
        Redump(app).Patience = TimeSpan.FromMinutes(5);
        return app;
    }

    private static void Web(TestApp app, QuietWebsite site)
    {
        var client = site.Client();
        app.Net.Answers = request => client.GetAsync(request.RequestUri, HttpCompletionOption.ResponseHeadersRead);
    }

    private static RedumpDatCache Redump(TestApp app) => (RedumpDatCache)Private.Get(app.Main.Backup, "_redump")!;

    // Its timer's own look at the drive is over: a second one meanwhile does nothing. The test puts the disc in and looks right after this, before the timer can.
    private static Task Rests(TestApp app) => Ui.Until(() => Private.Get(app.Main.Backup, "_looking") is false);

    // However slow this PC is; without the rule, never.
    private static Task Shown(Task looks) => looks.WaitAsync(TimeSpan.FromSeconds(30));

    private static List<string> Said(BackupViewModel page)
    {
        var said = new List<string>();
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(page.Status))
            {
                said.Add(page.Status.Headline);
            }
        };
        return said;
    }

    // Every disc the page ever offered.
    private static List<string> Offered(BackupViewModel page)
    {
        var offered = new List<string>();
        page.Discs.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
            {
                offered.AddRange(e.NewItems!.Cast<DriveDisc>().Select(disc => disc.Title));
            }
        };
        return offered;
    }

    // A title list that has none of them, or answers once the test does.
    private sealed class Held(bool knowsNone = false) : IDiscTitleCatalog
    {
        private readonly Dictionary<string, TaskCompletionSource<string>> _titles = [];

        public List<string> Asked { get; } = [];

        public TaskCompletionSource<string> Of(string disc) =>
            _titles.TryGetValue(disc, out var title) ? title : _titles[disc] = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<DiscTitleLookup> LookupAsync(DiscId discId, CancellationToken cancellationToken)
        {
            Asked.Add(discId.Canonical);
            return knowsNone ? new DiscTitleLookup(discId.Canonical, null, Found: false, FromCache: true)
                : new DiscTitleLookup(discId.Canonical, await Of(discId.Canonical).Task, Found: true, FromCache: false);
        }
    }

    // The artwork's website whose first answers fail at once, and which then has no picture of anything.
    private sealed class Broken(int pictures) : IArtworkProvider
    {
        private int _left = pictures;

        // The games it was asked for, each once.
        public List<string> Games { get; } = [];

        public Task<ArtworkDownload?> DownloadAsync(DiscId discId, OplArtKind kind, CancellationToken cancellationToken)
        {
            if (!Games.Contains(discId.Canonical))
            {
                Games.Add(discId.Canonical);
            }

            return _left-- > 0 ? throw new HttpRequestException("The connection was reset.") : Task.FromResult<ArtworkDownload?>(null);
        }
    }

    private sealed class TwoDrives(FakeDiscs s, FakeDiscs t) : IDiscDrives
    {
        public DiscCopierSettings? CopierSettings => s.CopierSettings;

        public bool IsSimulated => true;

        public IReadOnlyList<string> List() => ["S:", "T:"];

        public string Fingerprint(string drive) => Of(drive).Fingerprint(drive);

        public DiscInDrive? Look(string drive) => Of(drive).Look(drive) is { } disc ? disc with { Drive = drive } : null;

        public IDiscReader Open(string drive) => Of(drive).Open(drive);

        public bool TryEject(string drive) => Of(drive).TryEject(drive);

        private FakeDiscs Of(string drive) => drive == "T:" ? t : s;
    }

    // The tests' drive, whose disc takes until it is let go to be read.
    private sealed class SlowDrive(FakeDiscs discs, ManualResetEventSlim go) : IDiscDrives
    {
        public DiscCopierSettings? CopierSettings => discs.CopierSettings;

        public bool IsSimulated => true;

        public IReadOnlyList<string> List() => discs.List();

        public string Fingerprint(string drive) => discs.Fingerprint(drive);

        public DiscInDrive? Look(string drive)
        {
            Assert.True(go.Wait(TimeSpan.FromSeconds(50)), "Nobody let the drive go.");
            return discs.Look(drive);
        }

        public IDiscReader Open(string drive) => discs.Open(drive);

        public bool TryEject(string drive) => discs.TryEject(drive);
    }
}
