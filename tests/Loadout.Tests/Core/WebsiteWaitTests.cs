using System.Diagnostics;
using System.Text.RegularExpressions;
using Loadout.Artwork;
using Loadout.Discs;
using Loadout.Drives;
using Loadout.Fakes;
using Loadout.Metadata;
using Loadout.Persistence;
using Loadout.Updates;

namespace Loadout.Core;

/// <summary>
/// A website that takes the connection and says nothing, or stops in the middle of its answer: Loadout waits for it for a while and not for ever, and
/// each place that asked says what it says of a site that didn't answer in time. Redump.org did the first for an afternoon.
/// </summary>
public sealed class WebsiteWaitTests : IDisposable
{
    private const string NotInTime = "GitHub didn't answer in time. Check that this PC is online.";

    private static readonly Uri Page = new("https://example.invalid/file");
    private static readonly DiscId Game = Id("SLUS-20001");

    private readonly string _folder = Directory.CreateTempSubdirectory("loadout-tests-web-").FullName;

    public void Dispose() => TempDirectory.Delete(_folder);

    [Theory]
    [InlineData(WebsiteDoes.Nothing, HttpCompletionOption.ResponseHeadersRead)]
    [InlineData(WebsiteDoes.Nothing, HttpCompletionOption.ResponseContentRead)]
    [InlineData(WebsiteDoes.Half, HttpCompletionOption.ResponseHeadersRead)]
    [InlineData(WebsiteDoes.Half, HttpCompletionOption.ResponseContentRead)]
    public async Task ASiteThatSaysNothingMoreDidntAnswerInTime(WebsiteDoes does, HttpCompletionOption read)
    {
        using var site = new QuietWebsite(does);
        var ex = await Assert.ThrowsAnyAsync<TaskCanceledException>(() => Ends(ReadAsync(site.Client(forAnswer: 1, forMore: 0.4), read, CancellationToken.None)));
        Assert.IsType<TimeoutException>(ex.InnerException);
    }

    // Longer in all than either wait, by the PC's clock; each piece has twelve times the time it needs, for a PC that is slow or busy.
    [Fact]
    public async Task ASlowAnswerThatGoesOnMayTakeAsLongAsItNeeds()
    {
        var body = Enumerable.Range(0, 3000).Select(i => (byte)i).ToArray();
        using var site = new QuietWebsite(WebsiteDoes.Slowly, body);
        var took = Stopwatch.StartNew();
        HttpCompletionOption[] both = [HttpCompletionOption.ResponseHeadersRead, HttpCompletionOption.ResponseContentRead];
        var http = site.Client(forAnswer: 5, forMore: 5);
        Assert.All(await Ends(Task.WhenAll(both.Select(read => ReadAsync(http, read, CancellationToken.None)))), answer => Assert.Equal(body, answer));
        Assert.True(took.Elapsed.TotalSeconds > 5.2, "It took " + took.Elapsed + ".");
    }

    // The fault planted here in dev.403, that any end of a wait is the site's: each place would say that the site didn't answer to somebody who
    // pressed Cancel.
    [Theory]
    [InlineData(WebsiteDoes.Nothing, HttpCompletionOption.ResponseHeadersRead)]
    [InlineData(WebsiteDoes.Half, HttpCompletionOption.ResponseHeadersRead)]
    [InlineData(WebsiteDoes.Half, HttpCompletionOption.ResponseContentRead)]
    public async Task ACancelStaysACancel(WebsiteDoes does, HttpCompletionOption read)
    {
        using var site = new QuietWebsite(does);
        using var stop = new CancellationTokenSource();
        var reading = ReadAsync(site.Client(forAnswer: 60, forMore: 60), read, stop.Token);
        await Asked(site);
        await Task.Delay(100);
        await stop.CancelAsync();
        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ends(reading));
        for (Exception? at = ex; at is not null; at = at.InnerException)
        {
            Assert.IsNotType<TimeoutException>(at);
        }
    }

    [Fact]
    public void TheWaitsAreTwentySecondsForAnAnswerAndThirtyForMoreOfIt()
    {
        Assert.Equal((20, 30), (WebsiteWait.ForAnswer.TotalSeconds, WebsiteWait.ForMore.TotalSeconds));

        // The client's own limit would end a download that goes on, and says nothing of one that stands still.
        using var http = WebsiteWait.Client();
        Assert.Equal(Timeout.InfiniteTimeSpan, http.Timeout);

        // A disc put in waits for Redump's list as long as for an answer.
        Assert.Equal(WebsiteWait.ForAnswer, new RedumpDatCache(http, _folder, "1.0.0").Patience);
    }

    [Fact]
    public void LoadoutHasNoOtherClient()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "Loadout.slnx")))
        {
            root = root.Parent;
        }

        var own = new Regex(@"new HttpClient\b|HttpClient \w+ = new\(|new (HttpClient|Sockets)\w*Handler\b");
        var makes = Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(@"\obj\", StringComparison.Ordinal) && !file.Contains(@"\bin\", StringComparison.Ordinal) && own.IsMatch(File.ReadAllText(file)))
            .Select(Path.GetFileName);
        Assert.Equal(["WebsiteWait.cs"], makes);
    }

    [Theory]
    [InlineData(WebsiteDoes.Nothing)]
    [InlineData(WebsiteDoes.Half)]
    public async Task GitHubsReleasesAndFilesSayIt(WebsiteDoes does)
    {
        using var site = new QuietWebsite(does);
        var list = await Assert.ThrowsAsync<GitHubDownloadException>(() => Ends(GitHubReleases.GetJsonAsync(site.Client(), "1.0.0", Page, "OPL's releases", CancellationToken.None)));
        Assert.Equal(NotInTime, list.Message);
        var file = await Assert.ThrowsAsync<GitHubDownloadException>(() => Ends(GitHubReleases.DownloadAsync(site.Client(), "1.0.0", Asset(site), CancellationToken.None)));
        Assert.Equal(NotInTime, file.Message);
    }

    [Theory]
    [InlineData(WebsiteDoes.Nothing)]
    [InlineData(WebsiteDoes.Half)]
    public async Task LoadoutsOwnReleasesAndUpdateSayIt(WebsiteDoes does)
    {
        using var site = new QuietWebsite(does, [.. "["u8, .. Enumerable.Repeat((byte)' ', 3000), .. "]"u8]);
        var list = await Assert.ThrowsAsync<UpdateCheckException>(() => Ends(new GitHubReleaseFeed(site.Client(), "1.0.0").ListAsync(CancellationToken.None)));
        Assert.Equal(NotInTime, list.Message);

        using var run = new UpdateRun(Installer(site.Client()), () => null);
        var result = await Ends(run.RunAsync(Offer(), _ => { }, null));
        Assert.Equal(new UpdateResult(UpdateEnd.Failed, "The download from GitHub stopped answering. Try again."), result);
    }

    [Theory]
    [InlineData(WebsiteDoes.Nothing)]
    [InlineData(WebsiteDoes.Half)]
    public async Task RedumpsListAndATitleSayIt(WebsiteDoes does)
    {
        using var site = new QuietWebsite(does);
        var list = await Ends(new RedumpDatCache(site.Client(), _folder, "1.0.0").GetAsync(refresh: false, CancellationToken.None));
        Assert.Equal((null, "redump.org didn't answer in time."), (list.Dat, list.Failure));
        Assert.Empty(Directory.GetFiles(_folder));

        var cache = new DiscTitleCache(Path.Combine(_folder, "titles.sqlite"));
        var title = await Ends(new OplCfgTitleCatalog(site.Client(), cache).LookupAsync(Game, CancellationToken.None));
        Assert.Equal((false, true), (title.Found, title.Failed));
        Assert.Null(cache.TryGet(Game.Canonical));
    }

    [Theory]
    [InlineData(WebsiteDoes.Nothing)]
    [InlineData(WebsiteDoes.Half)]
    public async Task ACancelIsNoAnswerNotInTimeAnywhere(WebsiteDoes does)
    {
        using var site = new QuietWebsite(does);
        foreach (var ask in new Func<HttpClient, CancellationToken, Task>[]
        {
            (http, stop) => GitHubReleases.GetJsonAsync(http, "1.0.0", Page, "OPL's releases", stop),
            (http, stop) => GitHubReleases.DownloadAsync(http, "1.0.0", Asset(site), stop),
            (http, stop) => new GitHubReleaseFeed(http, "1.0.0").ListAsync(stop),
            (http, stop) => Installer(http).DownloadAsync(Offer(), null, stop),
            (http, stop) => new OplCfgTitleCatalog(http, new DiscTitleCache(Path.Combine(_folder, "titles.sqlite"))).LookupAsync(Game, stop),
            (http, stop) => Artwork(http).LookAsync(Game, stop),
        })
        {
            using var stop = new CancellationTokenSource();
            var before = site.Asked;
            var asking = ask(site.Client(forAnswer: 60, forMore: 60), stop.Token);
            await Asked(site, before);
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ends(asking));
        }
    }

    // Its five pictures, for each of twenty games: with two asked for each, an install would stand still for a quarter of an hour.
    [Theory]
    [InlineData(WebsiteDoes.Nothing)]
    [InlineData(WebsiteDoes.Half)]
    public async Task ArtworkIsAskedForOnceAndThenNoMore(WebsiteDoes does)
    {
        using var site = new QuietWebsite(does);
        var artwork = Artwork(site.Client());
        var look = await Ends(artwork.LookAsync(Game));
        Assert.Equal((1, true, "No artwork: is this PC on the internet?"), (site.Asked, look.Stopped, ArtworkTexts.NotDownloaded(look)));
        Assert.True(look.NotInTime);

        // The next game of the same job: what this PC has of it, and why it has no more.
        var next = await Ends(artwork.LookAsync(Game, ask: false, CancellationToken.None));
        Assert.Equal((1, true, "No artwork: is this PC on the internet?"), (site.Asked, next.Stopped, ArtworkTexts.NotDownloaded(next)));

        // The next job asks again.
        (site.Does, site.Body) = (WebsiteDoes.All, TinyImages.Png((2, 3, 4), (5, 6, 7)));
        Assert.True((await Ends(artwork.LookAsync(Game))).IsWhole);
        Assert.Null(ArtworkTexts.NotDownloaded(await artwork.LookAsync(Game, ask: false, CancellationToken.None)));
        Assert.Equal(1 + 5, site.Asked);
    }

    [Fact]
    public async Task AfterRedumpDidntAnswerInTimeNobodyWaitsForItAgainForAWhile()
    {
        using var zip = RedumpDatTests.Zip(("Sony - PlayStation 2 - Datfile (4) (2026-01-02 03-04-05).dat", RedumpDatTests.Fixture));
        using var site = new QuietWebsite(WebsiteDoes.Nothing, zip.ToArray());
        var clock = new FakeClock();
        var cache = new RedumpDatCache(site.Client(), _folder, "1.0.0", clock);
        await Ends(cache.GetAsync(refresh: false, CancellationToken.None));

        clock.Advance(TimeSpan.FromMinutes(4.9));
        Assert.Equal("redump.org didn't answer in time.", (await Ends(cache.GetAsync(refresh: false, CancellationToken.None))).Failure);
        Assert.Equal("redump.org didn't answer in time.", (await Ends(cache.GetSoonAsync(CancellationToken.None))).Failure);
        Assert.Equal(1, site.Asked);

        clock.Advance(TimeSpan.FromMinutes(0.2));
        site.Does = WebsiteDoes.All;
        Assert.Equal(4, (await Ends(cache.GetSoonAsync(CancellationToken.None))).Dat?.Games.Count);
        Assert.Equal(2, site.Asked);
    }

    [Fact]
    public async Task AnOldListIsUsedWhereANewOneDoesntCome()
    {
        using var zip = RedumpDatTests.Zip(("Sony - PlayStation 2 - Datfile (4) (2026-01-02 03-04-05).dat", RedumpDatTests.Fixture));
        using var site = new QuietWebsite(WebsiteDoes.All, zip.ToArray());
        await Ends(new RedumpDatCache(site.Client(), _folder, "1.0.0").GetAsync(refresh: false, CancellationToken.None));
        File.SetLastWriteTimeUtc(Path.Combine(_folder, "redump-ps2.zip"), DateTime.UtcNow - RedumpDatCache.MaxAge - TimeSpan.FromDays(1));

        site.Does = WebsiteDoes.Half;
        var cache = new RedumpDatCache(site.Client(), _folder, "1.0.0");
        for (var disc = 0; disc < 2; disc++)
        {
            var soon = await Ends(cache.GetSoonAsync(CancellationToken.None));
            Assert.Equal((4, "redump.org didn't answer in time."), (soon.Dat?.Games.Count, soon.Failure));
        }

        Assert.Equal(2, site.Asked);
    }

    [Fact]
    public async Task AskedByHandRedumpIsAskedAllTheSame()
    {
        using var zip = RedumpDatTests.Zip(("Sony - PlayStation 2 - Datfile (4) (2026-01-02 03-04-05).dat", RedumpDatTests.Fixture));
        using var site = new QuietWebsite(WebsiteDoes.Nothing, zip.ToArray());
        var cache = new RedumpDatCache(site.Client(), _folder, "1.0.0", new FakeClock());
        await Ends(cache.GetAsync(refresh: false, CancellationToken.None));

        site.Does = WebsiteDoes.All;
        Assert.True((await Ends(cache.GetAsync(refresh: true, CancellationToken.None))).Downloaded);
    }

    // On a slow line: the disc is shown without the list, which goes on coming for whoever is next.
    [Fact]
    public async Task ADiscWaitsForRedumpNoLongerThanForAnAnswer()
    {
        using var zip = RedumpDatTests.Zip(("Sony - PlayStation 2 - Datfile (4) (2026-01-02 03-04-05).dat", RedumpDatTests.Fixture));
        using var site = new QuietWebsite(WebsiteDoes.Held, zip.ToArray());
        var cache = new RedumpDatCache(site.Client(), _folder, "1.0.0", new FakeClock()) { Patience = TimeSpan.FromSeconds(0.3) };
        var soon = await Ends(cache.GetSoonAsync(CancellationToken.None));
        Assert.Equal((null, "redump.org didn't answer in time."), (soon.Dat, soon.Failure));

        // Another disc meanwhile isn't kept waiting for it, nor does it ask a second time; the copy's check has the time.
        var another = cache.GetSoonAsync(CancellationToken.None);
        Assert.True(another.IsCompleted);
        Assert.Null((await another).Dat);
        site.LetGo();
        Assert.Equal(4, (await Ends(cache.GetAsync(refresh: false, CancellationToken.None))).Dat?.Games.Count);
        Assert.Equal(1, site.Asked);
        Assert.Equal(4, (await Ends(cache.GetSoonAsync(CancellationToken.None))).Dat?.Games.Count);
    }

    // A disc put in is shown even where the list can't be kept, as where a scanner holds what was downloaded.
    [Fact]
    public async Task AListThatCantBeKeptIsNoneToADisc()
    {
        using var site = new QuietWebsite(WebsiteDoes.All);
        var file = Path.Combine(_folder, "a file");
        await File.WriteAllTextAsync(file, "in the folder's place");
        var soon = await Ends(new RedumpDatCache(site.Client(), file, "1.0.0").GetSoonAsync(CancellationToken.None));
        Assert.Null(soon.Dat);
        Assert.StartsWith("Redump's list could not be downloaded", soon.Failure, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AfterTheTitleListDidntAnswerInTimeOnlyKnownTitlesComeUntilAPersonAsks()
    {
        using var site = new QuietWebsite(WebsiteDoes.Nothing, "Title=Gnome 2\n"u8.ToArray());
        var cache = new DiscTitleCache(Path.Combine(_folder, "titles.sqlite"));
        cache.Store(new DiscTitleEntry("SLUS-20002", "Known", true));
        var clock = new FakeClock();
        IDiscTitleCatalog titles = new OplCfgTitleCatalog(site.Client(), cache, clock);

        Assert.True((await Ends(titles.LookupAsync(Game, CancellationToken.None))).Failed);
        Assert.True((await Ends(titles.LookupAsync(Game, CancellationToken.None))).Failed);
        Assert.Equal("Known", (await Ends(titles.LookupAsync(Id("SLUS-20002"), CancellationToken.None))).Title);
        Assert.Equal(1, site.Asked);

        titles.AskAgain();
        Assert.True((await Ends(titles.LookupAsync(Game, CancellationToken.None))).Failed);
        Assert.Equal(2, site.Asked);

        clock.Advance(TimeSpan.FromMinutes(5.1));
        site.Does = WebsiteDoes.All;
        Assert.Equal("Gnome 2", (await Ends(titles.LookupAsync(Game, CancellationToken.None))).Title);
        Assert.Equal(3, site.Asked);
    }

    private static async Task<byte[]> ReadAsync(HttpClient http, HttpCompletionOption read, CancellationToken stop)
    {
        using var answer = await http.GetAsync(Page, read, stop);
        await using var body = await answer.Content.ReadAsStreamAsync(stop);
        using var all = new MemoryStream();
        await body.CopyToAsync(all, stop);
        return all.ToArray();
    }

    // What is tested here is that it ends, however slow this PC is: without the rule none of it would.
    private static async Task<T> Ends<T>(Task<T> asking) => await asking.WaitAsync(TimeSpan.FromSeconds(30));

    private static Task Ends(Task asking) => asking.WaitAsync(TimeSpan.FromSeconds(30));

    private static async Task Asked(QuietWebsite site, int before = 0)
    {
        for (var i = 0; site.Asked == before; i++)
        {
            Assert.True(i < 1500, "The site was never asked.");
            await Task.Delay(20);
        }
    }

    private static DiscId Id(string text) => DiscId.TryParse(text, out var id) ? id : throw new ArgumentException(text);

    private static LoaderAsset Asset(QuietWebsite site) => new("OPNPS2LD.ELF", Page, site.Body.Length, null);

    private ArtworkDownloader Artwork(HttpClient http) =>
        new(new Luden02ArtworkProvider(http, "https://example.invalid/art/"), new ArtworkCache(Path.Combine(_folder, "artwork")));

    private UpdateInstaller Installer(HttpClient http) => new(http, "0.10.0", Path.Combine(_folder, "app"), Path.Combine(_folder, "update"), new NoCheck());

    private static UpdateOffer Offer()
    {
        var download = new ReleaseAsset("Loadout.zip", Page, 0);
        var release = new PublishedRelease(AppVersion.Parse("0.10.1"), Page, "notes", [download]);
        return new UpdateOffer(release, download, [release]);
    }

    private sealed class NoCheck : IExecutableCheck
    {
        public string? Problem(string executable, AppVersion version) => null;
    }
}
