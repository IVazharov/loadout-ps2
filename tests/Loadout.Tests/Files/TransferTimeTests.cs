namespace Loadout.Files;

public sealed class TransferTimeTests
{
    private const long Mb = 1L << 20;

    [Theory]
    [InlineData(TransferWay.ToStick, 8 * Mb, "less than a minute")]
    [InlineData(TransferWay.ToStick, 40 * Mb, "about 2 minutes")]
    [InlineData(TransferWay.ToStick, 1024 * Mb, "about 45 minutes")]
    [InlineData(TransferWay.ToStick, (4096 * Mb) - 1, "about 3 hours")]
    [InlineData(TransferWay.FromStick, 39 * Mb, "about a minute")]
    [InlineData(TransferWay.FromHardDisk, 60 * Mb, "less than a minute")]
    [InlineData(TransferWay.ToCard, 4 * Mb, "about 3 minutes")]
    public void AFilesTimeIsInWords(TransferWay way, long bytes, string words) =>
        Assert.Equal(words, TransferTime.Words(new TransferTime().Of(way, bytes, 1)));

    // 5 minutes were said, and it took 8.
    [Fact]
    public void ManySmallFilesToACardTakeWhatTheyTook() => Assert.Equal("about 8 minutes", TransferTime.Words(new TransferTime().Of(TransferWay.ToCard, 200 * 20, 200)));

    // 40 minutes were said, and at a multiple of the PS2's speed it took 80: each file waits for the look through a longer folder.
    [Theory]
    [InlineData(201, 484)]
    [InlineData(1000, 8400)]
    public void MoreFilesToACardTakeLongerEach(int files, double seconds) =>
        Assert.Equal(seconds, new TransferTime().Of(TransferWay.ToCard, 0, files).TotalSeconds, 0.1);

    // What is measured is the bytes' speed: that the files of a large folder take longer each is none of it.
    [Fact]
    public void ALargeFolderToACardDoesntSlowTheBytesSpeed()
    {
        var time = new TransferTime();
        time.Learn(TransferWay.ToCard, 2_200_000, 1000, TimeSpan.FromSeconds(8400 + 100));
        Assert.Equal(TimeSpan.FromSeconds(100), time.Of(TransferWay.ToCard, 2_200_000, 0));
    }

    [Theory]
    [InlineData(TransferWay.FromStick, 485_000, 0.25)]
    [InlineData(TransferWay.ToStick, 389_000, 0.25)]
    [InlineData(TransferWay.FromHardDisk, 2_850_000, 0.4)]
    [InlineData(TransferWay.ToHardDisk, 2_680_000, 0.4)]
    [InlineData(TransferWay.FromCard, 70_000, 1.5)]
    [InlineData(TransferWay.ToCard, 22_000, 2.4)]
    [InlineData(TransferWay.InsideHardDisk, 1_380_000, 0.05)]
    public void EachWayHasItsSpeedAndItsTimeAFile(TransferWay way, long bytesASecond, double secondsAFile)
    {
        var time = new TransferTime();
        Assert.Equal(TimeSpan.FromSeconds(100), time.Of(way, bytesASecond * 100, 0));
        Assert.Equal(TimeSpan.FromSeconds(secondsAFile * 200), time.Of(way, 0, 200));
        Assert.Equal(TimeSpan.FromSeconds(10 + (secondsAFile * 4)), time.Of(way, bytesASecond * 10, 4));
    }

    [Theory]
    [InlineData(0, "less than a minute")]
    [InlineData(59.9, "less than a minute")]
    [InlineData(60, "about a minute")]
    [InlineData(89, "about a minute")]
    [InlineData(90, "about 2 minutes")]
    [InlineData(180, "about 3 minutes")]
    [InlineData(9 * 60, "about 9 minutes")]
    [InlineData(9.6 * 60, "about 10 minutes")]
    [InlineData(12.4 * 60, "about 10 minutes")]
    [InlineData(12.5 * 60, "about 15 minutes")]
    [InlineData(52 * 60, "about 50 minutes")]
    [InlineData(57.9 * 60, "about 55 minutes")]
    [InlineData(58 * 60, "about an hour")]
    [InlineData(89 * 60, "about an hour")]
    [InlineData(90 * 60, "about 2 hours")]
    [InlineData(26 * 3600, "about 26 hours")]
    public void ATimeIsAsRoughAsItIsLong(double seconds, string words) => Assert.Equal(words, TransferTime.Words(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void AMeasuredSpeedTakesTheTablesPlaceForItsWayAlone()
    {
        var time = new TransferTime();
        time.Learn(TransferWay.ToStick, 10_000_000, 0, TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.FromSeconds(100.25), time.Of(TransferWay.ToStick, 100_000_000, 1));
        Assert.Equal(TimeSpan.FromSeconds(100), time.Of(TransferWay.FromStick, 48_500_000, 0));

        // The last one measured holds, and another session begins with the table.
        time.Learn(TransferWay.ToStick, 10_000_000, 0, TimeSpan.FromSeconds(20));
        Assert.Equal(TimeSpan.FromSeconds(20), time.Of(TransferWay.ToStick, 10_000_000, 0));
        Assert.Equal(TimeSpan.FromSeconds(10), new TransferTime().Of(TransferWay.ToStick, 3_890_000, 0));
    }

    [Theory]
    [InlineData(Mb - 1, 60, false)]
    [InlineData(60 * Mb, 4.99, false)]
    [InlineData(Mb, 5, true)]
    public void ASpeedCountsFrom1MbAnd5SecondsOn(long bytes, double seconds, bool counts)
    {
        var time = new TransferTime();
        var before = time.Of(TransferWay.ToStick, 100 * Mb, 0);
        time.Learn(TransferWay.ToStick, bytes, 0, TimeSpan.FromSeconds(seconds));
        Assert.Equal(counts, before != time.Of(TransferWay.ToStick, 100 * Mb, 0));
    }

    [Fact]
    public void TheTimeEachFileTakesIsNoSlowness()
    {
        // 2,000 files of 10 KB, just as the table has them, leave its speed.
        var time = new TransferTime();
        var took = time.Of(TransferWay.ToStick, 2000 * 10_240, 2000);
        Assert.Equal("about 9 minutes", TransferTime.Words(took));
        time.Learn(TransferWay.ToStick, 2000 * 10_240, 2000, took);
        Assert.Equal("about 45 minutes", TransferTime.Words(time.Of(TransferWay.ToStick, 1024 * Mb, 1)));
        Assert.Equal(took.TotalSeconds, time.Of(TransferWay.ToStick, 2000 * 10_240, 2000).TotalSeconds, 3);

        // Less than 5 seconds left for the bytes says nothing of their speed; 5 do.
        time = new TransferTime();
        var before = time.Of(TransferWay.ToStick, 100 * Mb, 0);
        time.Learn(TransferWay.ToStick, 5_000_000, 40, TimeSpan.FromSeconds(14.9));
        time.Learn(TransferWay.ToStick, 5_000_000, 400, TimeSpan.FromSeconds(50));
        Assert.Equal(before, time.Of(TransferWay.ToStick, 100 * Mb, 0));
        time.Learn(TransferWay.ToStick, 5_000_000, 40, TimeSpan.FromSeconds(15));
        Assert.Equal(TimeSpan.FromSeconds(100), time.Of(TransferWay.ToStick, 100_000_000, 0));
    }

    [Fact]
    public void AMeasuredSpeedIsAQuarterToFourTimesTheTables()
    {
        // 5 MB with a stall, 12 minutes in all: the way is slow, but not that slow.
        var time = new TransferTime();
        time.Learn(TransferWay.ToStick, 5 * Mb, 1, TimeSpan.FromMinutes(12));
        Assert.Equal(TimeSpan.FromSeconds(400), time.Of(TransferWay.ToStick, 38_900_000, 0));
        Assert.Equal("about 7 minutes", TransferTime.Words(time.Of(TransferWay.ToStick, 40 * Mb, 1)));

        time.Learn(TransferWay.ToStick, 1024 * Mb, 1, TimeSpan.FromSeconds(6));
        Assert.Equal(TimeSpan.FromSeconds(25), time.Of(TransferWay.ToStick, 38_900_000, 0));

        // Each way by its own line of the table.
        time.Learn(TransferWay.ToCard, 2 * Mb, 1, TimeSpan.FromHours(2));
        Assert.Equal(TimeSpan.FromSeconds(400), time.Of(TransferWay.ToCard, 2_200_000, 0));
    }

    [Fact]
    public void ATimeIsNeverBelowZero()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TransferTime().Learn(TransferWay.ToStick, 2 * Mb, -1, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TransferTime().Learn(TransferWay.ToStick, -1, 0, TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TransferTime().Of(TransferWay.ToStick, -1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TransferTime().Of(TransferWay.ToStick, 0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => TransferTime.Words(TimeSpan.FromSeconds(-1)));
    }

    // The deletes measured: 8 files a second on the stick, 150 on the hard disk; a card's aren't told.
    [Theory]
    [InlineData(PlaceKind.Stick, 960, 120)]
    [InlineData(PlaceKind.Partition, 18_000, 120)]
    [InlineData(PlaceKind.Card1, 18_000, 0)]
    public void ADeleteTakesItsOwnTime(PlaceKind place, long items, int seconds) => Assert.Equal(TimeSpan.FromSeconds(seconds), TransferTime.ToDelete(place, items));
}
