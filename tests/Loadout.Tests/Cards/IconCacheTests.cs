namespace Loadout.Cards;

public sealed class IconCacheTests : IDisposable
{
    private static readonly DateTime Saved = new(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-cardicons-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public void AStillComesBackForTheSameIconOnly()
    {
        var cache = new IconCache(Path.Combine(_root, "card-icons"));
        Assert.Null(cache.Get("slot1", "BASLUS-21005KH2S00", 24_576, Saved, 2));

        cache.Put("slot1", "BASLUS-21005KH2S00", 24_576, Saved, 2, Still(2, 1));

        Assert.Equal(Still(2, 1), cache.Get("slot1", "BASLUS-21005KH2S00", 24_576, Saved, 2));
        Assert.Equal(Still(2, 1), new IconCache(Path.Combine(_root, "card-icons")).Get("slot1", "BASLUS-21005KH2S00", 24_576, Saved, 2));
        Assert.Null(cache.Get("slot1", "BASLUS-21005KH2S00", 24_576, Saved.AddSeconds(1), 2));
        Assert.Null(cache.Get("slot1", "BASLUS-21005KH2S00", 24_576, null, 2));
        Assert.Null(cache.Get("slot1", "BASLUS-21005KH2S00", 24_577, Saved, 2));
        Assert.Null(cache.Get("slot2", "BASLUS-21005KH2S00", 24_576, Saved, 2));
        Assert.Null(cache.Get("slot1", "BASLUS-21005KH2S01", 24_576, Saved, 2));
        Assert.Null(cache.Get("slot1", "BASLUS-21005KH2S00", 24_576, Saved, 3));
    }

    [Fact]
    public void EachSizeIsKeptAndANewerIconReplacesTheOlder()
    {
        var cache = new IconCache(_root);
        cache.Put("slot1", "SAVE", 10, Saved, 2, Still(2, 1));
        cache.Put("slot1", "SAVE", 10, Saved, 3, Still(3, 2));
        cache.Put("slot1", "SAVE", 10, Saved.AddDays(1), 2, Still(2, 3));
        cache.Put("slot2", "SAVE", 10, null, 2, Still(2, 4));

        Assert.Null(cache.Get("slot1", "SAVE", 10, Saved, 2));
        Assert.Equal(Still(2, 3), cache.Get("slot1", "SAVE", 10, Saved.AddDays(1), 2));
        Assert.Equal(Still(3, 2), cache.Get("slot1", "SAVE", 10, Saved, 3));
        Assert.Equal(Still(2, 4), cache.Get("slot2", "SAVE", 10, null, 2));
        Assert.Equal(3, Directory.GetFiles(_root).Length);
    }

    [Fact]
    public void AStillThatIsntWholeIsDrawnAgain()
    {
        var cache = new IconCache(_root);
        cache.Put("slot1", "SAVE", 10, Saved, 2, Still(2, 1));
        var file = Assert.Single(Directory.GetFiles(_root));

        File.WriteAllBytes(file, File.ReadAllBytes(file)[..^1]);
        Assert.Null(cache.Get("slot1", "SAVE", 10, Saved, 2));

        File.WriteAllBytes(file, []);
        Assert.Null(cache.Get("slot1", "SAVE", 10, Saved, 2));
    }

    [Fact]
    public void AStillThatCantBeKeptIsOnlyDrawnAgain()
    {
        var file = Path.Combine(_root, "card-icons");
        File.WriteAllText(file, "a file where the cache's folder would be");
        var cache = new IconCache(file);

        cache.Put("slot1", "SAVE", 10, Saved, 2, Still(2, 1));

        Assert.Null(cache.Get("slot1", "SAVE", 10, Saved, 2));
    }

    [Fact]
    public void AStillOfAnotherSizeIsRefused()
        => Assert.Throws<ArgumentException>(() => new IconCache(_root).Put("slot1", "SAVE", 10, Saved, 3, Still(2, 1)));

    private static byte[] Still(int size, byte fill)
    {
        var still = new byte[size * size * 4];
        Array.Fill(still, fill);
        return still;
    }
}
