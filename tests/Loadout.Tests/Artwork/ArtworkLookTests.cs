using System.Net;
using Loadout.Core;
using Loadout.Fakes;

namespace Loadout.Artwork;

/// <summary>What Loadout looked for and what came of it: a website that gives no answer is never one that has none.</summary>
public sealed class ArtworkLookTests : IDisposable
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);
    private static readonly DiscId Game = Id("SLES_538.86");
    private readonly string _folder = Directory.CreateTempSubdirectory("loadout-tests-art-").FullName;
    private readonly Website _web = new();
    private readonly ArtworkCache _cache;
    private readonly ArtworkDownloader _downloader;

    public ArtworkLookTests()
    {
        _cache = new ArtworkCache(Path.Combine(_folder, "artwork"));
        _downloader = new ArtworkDownloader(_web, _cache);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task WhatIsntOnlineIsKeptWithItsDay()
    {
        Assert.Equal((false, false), (_cache.Of(Game).IsLookedFor, _cache.Of(Game).HasNone));
        _web.Has(OplArtKind.Cover);
        var look = await _downloader.LookAsync(Game);
        Assert.Equal((1, true, false, false), (look.New, look.IsWhole, look.Stopped, look.NotKept));

        // Also for the Loadout started next.
        var has = new ArtworkCache(_cache.Root).Of(Game);
        Assert.Equal([OplArtKind.Cover], has.Here);
        Assert.Equal([OplArtKind.Icon, OplArtKind.Background, OplArtKind.Screenshot1, OplArtKind.Screenshot2], has.NotOnline);
        Assert.Equal((true, false, Today), (has.IsLookedFor, has.HasNone, has.Day));

        // The next look asks for those again, and one that came online meanwhile is no more among them.
        _web.Has(OplArtKind.Icon);
        look = await _downloader.LookAsync(Game);
        Assert.Equal((1, 2), (look.New, look.Ready.Count));
        Assert.DoesNotContain(OplArtKind.Icon, _cache.Of(Game).NotOnline);
        Assert.Equal((5 + 4, true), (_web.Asked, _cache.Of(Game).IsLookedFor));
    }

    [Fact]
    public async Task WithoutTheInternetNothingIsSaidToBeMissing()
    {
        _web.Answers = _ => false;
        var look = await _downloader.LookAsync(Game);
        Assert.Equal((0, false, true), (look.New, look.IsWhole, look.Stopped));

        // It failed at once: the next game's may be asked for without a wait.
        Assert.False(look.NotInTime);

        // Two in a row are enough to know.
        Assert.Equal(2, _web.Asked);
        Assert.Equal((false, false), (_cache.Of(Game).IsLookedFor, _cache.Of(Game).HasNone));
    }

    [Fact]
    public async Task OnePictureWithoutAnAnswerIsLeftForTheNextLook()
    {
        _web.Answers = kind => kind != OplArtKind.Icon;
        var look = await _downloader.LookAsync(Game);
        Assert.Equal((false, false, 5), (look.IsWhole, look.Stopped, _web.Asked));
        Assert.Equal((false, 4), (_cache.Of(Game).IsLookedFor, _cache.Of(Game).NotOnline.Count));

        // A look the website stops answering keeps what an earlier one got to know.
        _web.Answers = _ => false;
        await _downloader.LookAsync(Game);
        Assert.Equal(4, _cache.Of(Game).NotOnline.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, true)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    [InlineData(HttpStatusCode.TooManyRequests, false)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    public async Task OnlyNotFoundMeansThatThereIsNone(HttpStatusCode code, bool none)
    {
        using var http = new HttpClient(new Always(code));
        var downloader = new ArtworkDownloader(new Luden02ArtworkProvider(http, "http://art.test/db/"), _cache);
        Assert.Equal(none, (await downloader.LookAsync(Game)).IsWhole);
        Assert.Equal(none, _cache.Of(Game).HasNone);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("2026-13-45 Cover")]
    public void ANoteThatSaysNothingIsNoAnswer(string note)
    {
        Directory.CreateDirectory(Path.Combine(_cache.Root, "SLES_538.86"));
        File.WriteAllText(Path.Combine(_cache.Root, "SLES_538.86", "not-online.txt"), note);
        Assert.Empty(_cache.Of(Game).NotOnline);
    }

    [Fact]
    public void TheListSaysWhatThereIsInWords()
    {
        IReadOnlyList<OplArtKind> none = [], all = OplArtCatalog.Kinds;
        var day = new DateOnly(2026, 12, 25);
        Assert.Equal(("Not looked for yet", null), Said(new(none, none, null)));
        Assert.Equal(("None online", "Not found on 25 Dec 2026: cover, icon, background, 2 screenshots."), Said(new(none, all, day)));
        Assert.Equal(("1 picture", "Cover. Not looked for yet: icon, background, 2 screenshots."), Said(new([OplArtKind.Cover], none, null)));
        Assert.Equal(
            ("3 pictures", "Cover, icon, 1 screenshot. Not found on 25 Dec 2026: background, 1 screenshot."),
            Said(new([OplArtKind.Cover, OplArtKind.Icon, OplArtKind.Screenshot1], [OplArtKind.Background, OplArtKind.Screenshot2], day)));
        Assert.Equal(("5 pictures", "Cover, icon, background, 2 screenshots."), Said(new(all, none, null)));
        Assert.Equal(("Not looked for yet", "Not found on 25 Dec 2026: icon. Not looked for yet: cover, background, 2 screenshots."), Said(new(none, [OplArtKind.Icon], day)));

        static (string, string?) Said(DiscArtwork artwork) => (ArtworkTexts.Cell(artwork), ArtworkTexts.Tip(artwork));
    }

    [Fact]
    public void ThePageSaysWhatALookGave()
    {
        const string Send = "Send to PS2 puts it on the PS2.";
        Assert.Equal(("Found artwork for 3 games", "2 have none online. " + Send, true), Looked(new() { Games = 15, LookedFor = 15, WithNew = 3, WithNone = 2 }));
        Assert.Equal(("Found artwork for 1 game", Send, true), Looked(new() { Games = 1, LookedFor = 1, WithNew = 1 }));
        Assert.Equal(("No new artwork found", "2 games have none online.", true), Looked(new() { Games = 15, LookedFor = 15, WithNone = 2 }));
        Assert.Equal(("No new artwork found", "What there is online is on this PC already.", true), Looked(new() { Games = 15, LookedFor = 15 }));
        Assert.Equal(("Couldn't look for artwork", "Is this PC on the internet? What was downloaded before stays.", false), Looked(new() { Games = 15, Stopped = true }));
        Assert.Equal(("Looked for 6 of 15 games", "Then the website stopped answering. Download artwork goes on.", false), Looked(new() { Games = 15, LookedFor = 6, WithNew = 2, Stopped = true }));
        Assert.Equal(("Found artwork for 2 games", "The website gave no answer about a picture of 1 game. Download artwork asks again.", false), Looked(new() { Games = 15, LookedFor = 14, WithNew = 2 }));
        Assert.Equal(("Artwork couldn't be kept on this PC", "Is its disk full? What was downloaded before stays.", false), Looked(new() { Games = 15, LookedFor = 3, NotKept = true }));

        static (string, string, bool) Looked(ArtworkSearch search) => ArtworkTexts.Looked(search, Send);
    }

    [Fact]
    public void AtRestItSaysWhatToDoNext()
    {
        const string Send = "Send to PS2 puts it on the PS2.";
        DiscArtwork all = new(OplArtCatalog.Kinds, [], null), some = new([OplArtKind.Cover], [], null), unlooked = new([], [], null), none = new([], OplArtCatalog.Kinds, null);
        Assert.Equal(("1 game wasn't looked for yet", "Download artwork looks for it."), ArtworkTexts.AtRest([all, unlooked], Send));
        Assert.Equal(("Some pictures weren't looked for yet", "Download artwork looks for them."), ArtworkTexts.AtRest([all, some], Send));
        Assert.Equal(("1 game has no artwork online", Send), ArtworkTexts.AtRest([all, none], Send));
        Assert.Equal(("No artwork found online", "There is none for this game."), ArtworkTexts.AtRest([none], Send));
        Assert.Equal("15 GAMES · 13 WITH ARTWORK", ArtworkTexts.Summary(15, 13));
        Assert.Equal("1 GAME · 0 WITH ARTWORK", ArtworkTexts.Summary(1, 0));
    }

    [Fact]
    public void ASendSaysWhatWentAndWhatDidnt()
    {
        const string See = "Open the game list in OPL to see them.";
        Assert.Equal(("Sent 24 of 24 pictures", See, true), Sent(24, 24, 0, 0, 0, 0));
        Assert.Equal(("The PS2 has all of it already", "2 games have none online.", true), Sent(0, 0, 9, 0, 2, 0));
        Assert.Equal(("There is no artwork to send yet", "3 games have none on this PC yet: Download artwork first.", true), Sent(0, 0, 0, 3, 0, 0));
        Assert.Equal(("Sent 3 of 4 pictures", See + " 1 was there already. 1 picture couldn't be written: Logs has the reasons.", false), Sent(3, 4, 1, 0, 0, 1));
        Assert.Equal(
            "2 pictures couldn't be written. The disk is write-protected.",
            ArtworkTexts.Sent("STICK (E:)", "Copied", 0, 2, 0, 0, 0, 2, See, why: Loadout.Library.GamesTexts.Why(["the disk is write-protected", "The disk is write-protected."])).Detail);
        Assert.Equal("Copied 1 of 1 picture to STICK (E:)", ArtworkTexts.Sent("STICK (E:)", "Copied", 1, 1, 0, 0, 0, 0, See).Headline);

        static (string, string, bool) Sent(int sent, int of, int kept, int unlooked, int none, int failed) => ArtworkTexts.Sent("the PS2", "Sent", sent, of, kept, unlooked, none, failed, See);
    }

    private static DiscId Id(string text) => DiscId.TryParse(text, out var id) ? id : throw new ArgumentException(text);

    private sealed class Website : IArtworkProvider
    {
        private readonly HashSet<OplArtKind> _has = [];

        public int Asked { get; private set; }

        public Func<OplArtKind, bool> Answers { get; set; } = _ => true;

        public void Has(OplArtKind kind) => _has.Add(kind);

        public Task<ArtworkDownload?> DownloadAsync(DiscId discId, OplArtKind kind, CancellationToken cancellationToken)
        {
            Asked++;
            return !Answers(kind) ? throw new HttpRequestException("No such host is known.")
                : Task.FromResult(_has.Contains(kind) ? new ArtworkDownload("test", TinyImages.Png((2, 3, 4), (5, 6, 7))) : null);
        }
    }

    private sealed class Always(HttpStatusCode code) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(code));
    }
}
