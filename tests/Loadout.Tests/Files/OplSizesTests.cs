using Loadout.Bay;

namespace Loadout.Files;

public sealed class OplSizesTests
{
    private const long Mb = 1L << 20;

    private static BayPartitions Disk(int now, params int[] fits) =>
        new(465L << 30, 100L << 30, 0, false, 8192, fits, 3, [new BayPartition("__common", true, 512, 1, true, false, string.Empty), new BayPartition("+OPL", true, now, 1, true, false, string.Empty)]);

    private static BayPlaceSpace Space(long totalMb, long usedMb, int unit = 8192) => new(totalMb * Mb, (totalMb - usedMb) * Mb, unit, true, 0);

    private static BayTreeCount Tree(long files, long bytes, long folders = 5) => new(files, folders, bytes, 0, 0, null, BayPathClass.Never, string.Empty, true);

    private static IReadOnlyList<int> Offered(BayPartitions disk, BayPlaceSpace now, BayTreeCount inside, long update = 0, long wanted = 0, bool onlyBigger = false) =>
        OplSizes.Offered(disk, "+OPL", now, inside, update, wanted, onlyBigger);

    [Theory]
    [InlineData(512, 502)]
    [InlineData(1024, 1012)]
    [InlineData(2048, 2032)]
    [InlineData(4096, 4072)]
    [InlineData(8192, 8152)]
    public void AFreshPartitionHasALittleLessThanItsSize(int megabytes, long free) => Assert.Equal(free * Mb, OplSizes.FreshFree(megabytes));

    [Fact]
    public void OnlyTheFiveSizesThatFitInOnePieceAreOffered()
    {
        Assert.Equal([512, 1024, 2048, 4096, 8192], Offered(Disk(128, 128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768), Space(128, 118), Tree(253, 100 * Mb)));
        Assert.Equal([512, 1024], Offered(Disk(128, 128, 256, 512, 1024), Space(128, 118), Tree(253, 100 * Mb)));
        Assert.Equal([512], Offered(Disk(128, 512), Space(128, 118), Tree(253, 100 * Mb)));
        Assert.Empty(Offered(Disk(128, 128, 256), Space(128, 118), Tree(253, 100 * Mb)));

        // Nor one over the largest piece, should a Loadout Bay's list have it.
        Assert.Equal([512, 1024], Offered(Disk(128, 512, 1024, 2048) with { MaxPieceMegabytes = 1024 }, Space(128, 118), Tree(253, 100 * Mb)));
    }

    [Fact]
    public void TheSizeItHasNowIsNotOfferedAndAMessageOffersOnlyBiggerOnes()
    {
        int[] all = [512, 1024, 2048, 4096, 8192];

        Assert.Equal([512, 1024, 4096, 8192], Offered(Disk(2048, all), Space(2048, 118), Tree(253, 100 * Mb)));
        Assert.Equal([4096, 8192], Offered(Disk(2048, all), Space(2048, 118), Tree(253, 100 * Mb), onlyBigger: true));

        // One of odd size, made of pieces: 512 MB is smaller than its 640.
        Assert.Equal([1024, 2048, 4096, 8192], Offered(Disk(640, all), Space(640, 118), Tree(253, 100 * Mb), onlyBigger: true));
    }

    [Fact]
    public void WhatIsInItMustFitWithTheUpdatesRoomWhatDidntFitAndEightMegabytes()
    {
        int[] all = [512, 1024, 2048, 4096, 8192];

        // 7.4 GB in use.
        Assert.Equal([8192], Offered(Disk(4096, all), Space(8192, 7578), Tree(100, 7000 * Mb)));
        Assert.Empty(Offered(Disk(8192, all), Space(8192, 7578), Tree(100, 7000 * Mb)));

        // At the byte: 502 MB free in a new one of 512, less 8.
        var inside = Tree(1, 0, 0);
        Assert.Equal(494 * Mb, OplSizes.FreshFree(512) - (OplSizes.Needed(Space(512, 0), inside, 0) - PlaceRoom.OfTree(inside, 8192)));
        Assert.Contains(512, Offered(Disk(128, all), Space(1000, 494), inside));
        Assert.DoesNotContain(512, Offered(Disk(128, all), Space(1000, 494), inside, update: 1));
        Assert.DoesNotContain(512, Offered(Disk(128, all), Space(1000, 494), inside, wanted: 1));
        Assert.Contains(512, Offered(Disk(128, all), Space(1000, 450), inside, update: 4 * Mb, wanted: 40 * Mb));
        Assert.DoesNotContain(512, Offered(Disk(128, all), Space(1000, 450), inside, update: 5 * Mb, wanted: 40 * Mb));
    }

    [Fact]
    public void SmallFilesCountAsTheZonesTheyTake()
    {
        // 10,000 files of 1 KB take two zones of 8 KB each, not 10 MB, and their names some more.
        var small = Tree(10_000, 10_000 * 1024L);
        Assert.InRange(PlaceRoom.OfTree(small, 8192), 160 * Mb, 180 * Mb);
        Assert.InRange(OplSizes.Needed(Space(128, 90), small, 0), 168 * Mb, 188 * Mb);

        // In a partition whose zones are smaller they take less room now than they will.
        Assert.DoesNotContain(512, Offered(Disk(256, 512, 1024), Space(256, 120, unit: 2048), Tree(40_000, 40_000 * 512L)));

        // With the same zones what is in use now is what they take; with others it is reckoned.
        Assert.Equal((1012 - 90) * Mb, OplSizes.FreeAfter(1024, Space(128, 90), small));
        Assert.InRange(OplSizes.FreeAfter(1024, Space(128, 90, unit: 2048), small), (1012 - 180) * Mb, (1012 - 160) * Mb);
    }

    [Theory]
    [InlineData(new[] { 512, 1024, 2048 }, 128, 1024)]
    [InlineData(new[] { 512, 1024, 2048 }, 4096, 1024)]
    [InlineData(new[] { 512, 2048, 4096 }, 1024, 2048)]
    [InlineData(new[] { 512 }, 128, 512)]
    [InlineData(new[] { 512, 2048 }, 4096, 2048)]
    public void TheQuestionStartsOnOneGigabyteElseTheNextOneUpElseTheLargest(int[] offered, int now, int first) =>
        Assert.Equal(first, OplSizes.First(offered, now));

    // By how many games have no memory card yet: 1 GB, or the smallest over it that holds one for each; where none does, 1 GB as ever. The size it has already is recommended to nobody.
    [Theory]
    [InlineData(new[] { 512, 1024, 2048, 4096 }, 128, 1024, 1024)]
    [InlineData(new[] { 512, 1024, 2048, 4096 }, 128, 2048, 2048)]
    [InlineData(new[] { 512, 1024, 2048, 4096 }, 128, 8192, 1024)]
    [InlineData(new[] { 512, 2048, 4096 }, 1024, 1024, null)]
    [InlineData(new[] { 512, 2048, 4096 }, 1024, 2048, 2048)]
    [InlineData(new[] { 512 }, 1024, 512, null)]
    public void TheSizeRecommendedHoldsACardForEachGame(int[] offered, int now, int holds, int? best) =>
        Assert.Equal(best, OplSizes.BestOf(offered, now, megabytes => megabytes >= holds));

    // A try again starts on the size asked for before; where that isn't there any more, on what a question starts on.
    [Theory]
    [InlineData(512, 1024, 512)]
    [InlineData(4096, 1024, 1024)]
    [InlineData(null, 2048, 2048)]
    public void ATryAgainStartsOnTheSizeAskedFor(int? asked, int? best, int first) => Assert.Equal(first, OplSizes.First([512, 1024, 2048], 128, best, asked));

    [Fact]
    public void WithoutASizeThereIsNoFirst() => Assert.Throws<ArgumentException>(() => OplSizes.First([], 128));
}
