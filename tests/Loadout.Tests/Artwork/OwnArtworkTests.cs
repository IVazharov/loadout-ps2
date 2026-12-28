using Loadout.Core;
using Loadout.Fakes;
using Loadout.Persistence;

namespace Loadout.Artwork;

/// <summary>A picture a person chose themselves: where it is kept, who looks at it first, and that nothing but the person takes it away.</summary>
public sealed class OwnArtworkTests : IDisposable
{
    private static readonly DiscId Game = Id("SLUS-20297");
    private static readonly byte[] Mine = TinyImages.Png((200, 10, 10), (10, 200, 10), (10, 10, 200));
    private static readonly byte[] Theirs = TinyImages.Png((1, 2, 3), (4, 5, 6));

    private readonly string _folder = Directory.CreateTempSubdirectory("loadout-tests-own-").FullName;
    private readonly ArtworkCache _cache;

    public OwnArtworkTests() => _cache = new ArtworkCache(Path.Combine(_folder, "artwork-cache"), Path.Combine(_folder, "artwork-own"));

    public void Dispose() => TempDirectory.Delete(_folder);

    [Fact]
    public void EveryoneWhoLooksForAPictureFindsThePersonsOwnFirst()
    {
        _cache.Store(Game, OplArtKind.Cover, Theirs);
        _cache.Store(Game, OplArtKind.Icon, Theirs);
        Assert.False(Directory.Exists(_cache.Own.Root));
        var kept = _cache.Own.Keep(Game, OplArtKind.Cover, Mine);

        Is(Mine, own: true, OplArtKind.Cover);
        Assert.Equal(kept.FullPath, _cache.CoverOrIconPath("SLUS-20297"));
        Is(Theirs, own: false, OplArtKind.Icon);
        var has = _cache.Of(Game);
        Assert.Equal([OplArtKind.Cover, OplArtKind.Icon], has.Here);
        Assert.Equal([OplArtKind.Cover], has.Own);

        // Apart from the downloaded one, which is there as it was; also for the Loadout started next.
        Assert.Equal(Theirs, _cache.Downloaded(Game, OplArtKind.Cover)!.Content);
        Assert.StartsWith(_cache.Own.Root, kept.FullPath, StringComparison.Ordinal);
        Assert.True(new ArtworkCache(_cache.Root, _cache.Own.Root).TryGet(Game, OplArtKind.Cover)!.IsOwn);

        _cache.Own.TakeAway(Game, OplArtKind.Cover);
        Is(Theirs, own: false, OplArtKind.Cover);
        Assert.Empty(_cache.Of(Game).Own);
    }

    [Theory]
    [InlineData(OplArtKind.Cover)]
    [InlineData(OplArtKind.Icon)]
    [InlineData(OplArtKind.Background)]
    [InlineData(OplArtKind.Screenshot1)]
    [InlineData(OplArtKind.Screenshot2)]
    public void EachKindIsKeptByItself(OplArtKind kind)
    {
        _cache.Own.Keep(Game, kind, Mine);
        Assert.Equal([kind], _cache.Of(Game).Here);
        Assert.Equal([kind], _cache.Of(Game).Own);
        Assert.Null(_cache.TryGet(Id("SLUS-20043"), kind));
    }

    [Fact]
    public async Task DownloadNeitherAsksForItNorTouchesIt()
    {
        _cache.Own.Keep(Game, OplArtKind.Cover, Mine);
        var asked = new List<OplArtKind>();
        var downloader = new ArtworkDownloader(new Website(asked, Theirs), _cache);

        var look = await downloader.LookAsync(Game);

        Assert.Equal([OplArtKind.Icon, OplArtKind.Background, OplArtKind.Screenshot1, OplArtKind.Screenshot2], asked);
        Assert.Equal((4, true, 5), (look.New, look.IsWhole, look.Ready.Count));
        Assert.Equal(Mine, _cache.TryGet(Game, OplArtKind.Cover)!.Content);
        Assert.Equal(_cache.TryGet(Game, OplArtKind.Cover)!.FullPath, await downloader.CoverAsync(Game));

        // One that comes down after all, as from the PS2, goes beneath it.
        _cache.Store(Game, OplArtKind.Cover, Theirs);
        Assert.Equal(Mine, _cache.TryGet(Game, OplArtKind.Cover)!.Content);
        Assert.Equal(Theirs, _cache.Downloaded(Game, OplArtKind.Cover)!.Content);

        // What the website answers is no longer the person's own once that is away.
        _cache.Own.TakeAway(Game, OplArtKind.Cover);
        Assert.Equal(Theirs, _cache.TryGet(Game, OplArtKind.Cover)!.Content);
    }

    // A black cover is a choice; a black download is a website's placeholder.
    [Fact]
    public void OneColourIsAPersonsChoice()
    {
        var black = TinyImages.SolidPng(0, 0, 0);
        Assert.Null(_cache.Store(Game, OplArtKind.Cover, black).Artwork);
        _cache.Own.Keep(Game, OplArtKind.Cover, black);
        Assert.Equal(black, _cache.TryGet(Game, OplArtKind.Cover)!.Content);
        Assert.Throws<ArgumentException>(() => _cache.Own.Keep(Game, OplArtKind.Cover, TinyImages.Html));
        Assert.Throws<ArgumentException>(() => _cache.Own.Keep(Game, OplArtKind.Cover, TinyImages.Jpeg));
        Assert.Equal(black, _cache.TryGet(Game, OplArtKind.Cover)!.Content);
    }

    // As on a full disk: what can't be written whole beside it never touches the one that is there.
    [Fact]
    public void AWriteThatFailsLeavesTheEarlierOne()
    {
        var kept = _cache.Own.Keep(Game, OplArtKind.Cover, Mine);
        Directory.CreateDirectory(kept.FullPath + ".part");
        var error = Record.Exception(() => _cache.Own.Keep(Game, OplArtKind.Cover, Theirs));
        Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        Assert.Equal(Mine, _cache.TryGet(Game, OplArtKind.Cover)!.Content);

        Directory.Delete(kept.FullPath + ".part");
        _cache.Own.Keep(Game, OplArtKind.Cover, Theirs);
        Assert.Equal(Theirs, _cache.TryGet(Game, OplArtKind.Cover)!.Content);
        Assert.DoesNotContain(Directory.EnumerateFiles(Path.GetDirectoryName(kept.FullPath)!), file => file.EndsWith(".part", StringComparison.Ordinal));
    }

    // A viewer, a virus scanner: while it can't be read, the downloaded one must not be taken for it and sent over it.
    [Fact]
    public async Task OneAnotherProgramHasOpenIsNeverTakenForNone()
    {
        _cache.Store(Game, OplArtKind.Cover, Theirs);
        var kept = _cache.Own.Keep(Game, OplArtKind.Cover, Mine);
        using (new FileStream(kept.FullPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(_cache.TryGet(Game, OplArtKind.Cover));
            Assert.ThrowsAny<IOException>(() => _cache.Own.TakeAway(Game, OplArtKind.Cover));
        }

        Assert.Equal(Mine, _cache.TryGet(Game, OplArtKind.Cover)!.Content);

        // Open for a moment, as File Explorer has it for its small picture: a new one takes its place all the same.
        var held = PutInPlaceTests.Hold(kept.FullPath);
        _cache.Own.Keep(Game, OplArtKind.Cover, Theirs);
        await held;
        Is(Theirs, own: true, OplArtKind.Cover);

        // A file that is no picture any more is none, and the downloaded one shows.
        File.WriteAllBytes(kept.FullPath, [1, 2, 3]);
        Assert.False(_cache.TryGet(Game, OplArtKind.Cover)!.IsOwn);
    }

    [Fact]
    public void WhatWasTakenAwayIsKnownByItsSize()
    {
        _cache.Own.Keep(Game, OplArtKind.Cover, Mine);
        Assert.False(_cache.Own.WasTakenAway(Game, OplArtKind.Cover, Mine.Length));

        // Another one in its place: a PS2 that was off has the first one still.
        _cache.Own.Keep(Game, OplArtKind.Cover, Theirs);
        _cache.Own.TakeAway(Game, OplArtKind.Cover);
        _cache.Own.TakeAway(Game, OplArtKind.Cover);
        Assert.NotEqual(Mine.Length, Theirs.Length);
        Assert.True(_cache.Own.WasTakenAway(Game, OplArtKind.Cover, Mine.Length));
        Assert.True(_cache.Own.WasTakenAway(Game, OplArtKind.Cover, Theirs.Length));
        Assert.False(_cache.Own.WasTakenAway(Game, OplArtKind.Cover, Theirs.Length + 1));
        Assert.False(_cache.Own.WasTakenAway(Game, OplArtKind.Icon, Mine.Length));
        Assert.False(_cache.Own.WasTakenAway(Id("SLUS-20043"), OplArtKind.Cover, Mine.Length));
    }

    [Theory]
    [InlineData(new[] { OplArtKind.Cover, OplArtKind.Icon, OplArtKind.Background, OplArtKind.Screenshot1, OplArtKind.Screenshot2 }, new[] { OplArtKind.Cover }, "5 pictures, 1 yours", "Cover (yours), icon, background, 2 screenshots.")]
    [InlineData(new[] { OplArtKind.Cover, OplArtKind.Screenshot1, OplArtKind.Screenshot2 }, new[] { OplArtKind.Cover, OplArtKind.Screenshot2 }, "3 pictures, 2 yours", "Cover (yours), 2 screenshots (1 yours). Not looked for yet: icon, background.")]
    [InlineData(new[] { OplArtKind.Screenshot1 }, new[] { OplArtKind.Screenshot1 }, "1 picture, yours", "1 screenshot (yours). Not looked for yet: cover, icon, background, 1 screenshot.")]
    [InlineData(new[] { OplArtKind.Cover, OplArtKind.Icon }, new OplArtKind[0], "2 pictures", "Cover, icon. Not looked for yet: background, 2 screenshots.")]
    public void TheListSaysWhichAreYours(OplArtKind[] here, OplArtKind[] own, string cell, string tip)
    {
        var has = new DiscArtwork(here, [], null) { Own = own };
        Assert.Equal((cell, tip), (ArtworkTexts.Cell(has), ArtworkTexts.Tip(has)));
    }

    private void Is(byte[] picture, bool own, OplArtKind kind)
    {
        Assert.Equal(picture, _cache.TryGet(Game, kind)?.Content);
        Assert.Equal(own, _cache.TryGet(Game, kind)?.IsOwn);
    }

    private static DiscId Id(string text) => DiscId.TryParse(text, out var id) ? id : throw new InvalidOperationException(text);

    private sealed class Website(List<OplArtKind> asked, byte[] picture) : IArtworkProvider
    {
        public Task<ArtworkDownload?> DownloadAsync(DiscId discId, OplArtKind kind, CancellationToken cancellationToken)
        {
            asked.Add(kind);
            return Task.FromResult<ArtworkDownload?>(new ArtworkDownload("test", picture));
        }
    }
}
