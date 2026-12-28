using Loadout.Bay;
using Loadout.Cards;
using Loadout.Fakes;
using Loadout.Setup;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>Where "Make OPL's partition bigger…" may stand, its words, and the way back.</summary>
public sealed class OplWaysTests
{
    [Fact]
    public void TheLinkIsOneTextAndTheWayBackNamesWhereItStood()
    {
        Assert.Equal(("Make OPL's partition bigger…", "Make OPL's partition _bigger…"), (FilesTexts.MakeOplBigger, FilesTexts.MakeOplBiggerButton));
        Assert.Equal(("Back to Apps", "Back to Installed Games", "Back to Memory cards"), (FilesTexts.BackTo("Apps"), FilesTexts.BackTo("Installed Games"), FilesTexts.BackTo("Memory cards")));
    }

    [Theory]
    [InlineData(48L << 20, false, "Each size here has room for the 48 MB that didn't fit.")]
    [InlineData(48L << 20, true, "It has room for the 48 MB that didn't fit.")]
    [InlineData(832_000L, false, "Each size here has room for the 813 KB that didn't fit.")]
    [InlineData(0L, false, "")]
    [InlineData(0L, true, "")]
    public void TheQuestionSaysThatWhatDidntFitFits(long wanted, bool one, string said) => Assert.Equal(said, FilesTexts.RoomForWhatDidnt(wanted, one));

    // A message about the partition OPL used before the last change: what it is now. Nothing where it is the same, or where one of the two isn't known.
    [Fact]
    public void AMessageFromBeforeAChangeIsToldHowItIsNow()
    {
        var info = BayConsoleInfo.Parse("opl_partition=+OPL2\nopl_free=2040109466\nopl_move=ended|move|+OPL|+OPL2|2048||done|0|0|0|ab\n");
        var disk = new BayPartitions(465L << 30, 100L << 30, 0, false, 8192, [], 0, [new BayPartition("+OPL", true, 128, 1, true, false, string.Empty), new BayPartition("+OPL2", true, 2048, 1, true, false, string.Empty)]);
        Assert.Equal(new CardNews(CardNewsKind.Info, "OPL's partition is 2 GB now", "1.9 GB is free."), OplWays.ChangedSince("+OPL", info, disk));
        Assert.Equal(new CardNews(CardNewsKind.Info, "OPL uses +OPL2 now", "1.9 GB is free."), OplWays.ChangedSince("+OPL", info, null));
        Assert.Null(OplWays.ChangedSince("+OPL2", info, disk));
        Assert.Null(OplWays.ChangedSince(null, info, disk));
        Assert.Null(OplWays.ChangedSince("+OPL3", info with { OplSetting = OplSetting.Lost, OplPartition = "+OPL" }, disk));
        Assert.Null(OplWays.ChangedSince("+OPL", info with { OplPartition = string.Empty }, disk));
    }

    private const string Info = "romver=0160EC20020319\nopl_partition=+OPL\nopl_free=2700000\napa_jail=0\nconsole_id=0123456789ABCDEF\n";

    // By each thing a Connect may read of OPL's partition: the link is there exactly where the Files tab's own control is on.
    [Theory]
    [InlineData("opl_move=none\n", "0.12.0", true)]
    [InlineData("opl_move=ended|move|+OPL9|+OPL|1024||done|0|0|0|ab\n", "0.12.0", true)]
    [InlineData("opl_move=stopped|move|+OPL|+OPL2|1024|copy|moving|0|0|0|ab\n", "0.12.0", false)]
    [InlineData("opl_move=switched|move|+OPL9|+OPL|1024|switch|moving|0|0|0|ab\n", "0.12.0", false)]
    [InlineData("", "0.12.0-dev.300", false)]
    [InlineData("opl_move=none\nopl_setting=lost\n", "0.12.0", false)]
    [InlineData("opl_move=none\nopl_setting=unread\n", "0.12.0", false)]
    [InlineData("opl_move=none\nopl_setting=something new\n", "0.12.0", false)]
    [InlineData("opl_move=something new\n", "0.12.0", false)]
    public void TheLinkStandsWhereTheFilesTabsOwnControlIsOn(string lines, string version, bool grows)
    {
        var info = BayConsoleInfo.Parse(Info + lines);
        Assert.Equal(grows, OplWays.CanGrow(version, info));
        Assert.Equal(grows, Off(info, version) is null);
    }

    [Fact]
    public void NoLinkOnASharedDiskNorForAFolderNorWithoutARead()
    {
        var info = BayConsoleInfo.Parse(Info + "opl_move=none\n");
        Assert.True(OplWays.CanGrow("0.12.0", info));
        foreach (var not in new[] { info with { ApaJail = true }, info with { OplPartition = "__common" }, info with { OplPartition = string.Empty } })
        {
            Assert.False(OplWays.CanGrow("0.12.0", not));
            Assert.NotNull(Off(not, "0.12.0"));
        }

        // As with a Loadout Bay 0.11, which tells nothing of itself.
        Assert.False(OplWays.CanGrow("0.11.2", null));
        Assert.False(OplWays.CanGrow(null, null));
    }

    // Beside "Loadout Bay wasn't updated", by what the older one told: one that tells nothing is asked again once the new one runs.
    [Fact]
    public void OnceThisLoadoutsOwnRunsItCanUnlessTheOldOneToldWhyNot()
    {
        Assert.True(OplWays.CanGrowOnceUpdated(null));
        var before = BayConsoleInfo.Parse(Info);
        Assert.Null(before.OplMove);
        Assert.Equal((false, true), (OplWays.CanGrow("0.12.0-dev.100", before), OplWays.CanGrowOnceUpdated(before)));
        Assert.False(OplWays.CanGrowOnceUpdated(before with { ApaJail = true }));
        Assert.False(OplWays.CanGrowOnceUpdated(before with { OplPartition = "__common" }));

        var knows = BayConsoleInfo.Parse(Info + "opl_move=none\n");
        Assert.True(OplWays.CanGrowOnceUpdated(knows));
        Assert.False(OplWays.CanGrowOnceUpdated(knows with { ApaJail = true }));
        Assert.False(OplWays.CanGrowOnceUpdated(BayConsoleInfo.Parse(Info + "opl_move=something new\n")));
    }

    // The control of the Files tab, on a hard disk whose list was read.
    private static string? Off(BayConsoleInfo info, string version) => OplMovePlans.Off(
        new BayPartitions(465L << 30, 100L << 30, 0, info.ApaJail, 8192, [512, 1024], 0, [new BayPartition("+OPL", true, 128, 1, true, false, string.Empty), new BayPartition("__common", true, 1024, 1, true, false, string.Empty)]),
        Snapshot(string.Empty) with { Info = info, BayVersion = version }, installing: false, busy: false, unsaved: false);

    // A disk with OPL at 128 MB with 10 free: what didn't fit fits in each size, and the question says so.
    [Theory]
    [InlineData(0L, true, new[] { 512, 1024, 2048, 4096, 8192 }, "1 GB less is free for games until you remove the old partition. ")]
    [InlineData(48L << 20, true, new[] { 512, 1024, 2048, 4096, 8192 }, "Each size here has room for the 48 MB that didn't fit. 1 GB less is free for games until you remove the old partition. ")]
    [InlineData(600L << 20, true, new[] { 1024, 2048, 4096, 8192 }, "Each size here has room for the 600 MB that didn't fit. 1 GB less is free for games until you remove the old partition. ")]
    [InlineData(7L << 30, true, new[] { 8192 }, "It has room for the 7 GB that didn't fit. 8 GB less is free for games until you remove the old partition. ")]
    public async Task TheSizesBeginWhereWhatDidntFitFitsAndTheQuestionSaysSo(long wanted, bool fromMessage, int[] sizes, string note)
    {
        using var bay = new FakeLoadoutBay(version: "0.12.0", disk: new BayFreeSpace(625142448, 0));
        bay.Partitions = [new("__common", 1024), new("+OPL", 128), FakePartition.Gap(512), FakePartition.Gap(1024), new("PP.SLUS-20312..GAME", (176 * 1024) - 4096, FakePartitionKind.Game)];
        bay.PlaceSpaces["hdd0:+OPL"] = new(128L << 20, 10L << 20, 8192, true, 0);
        bay.PathFolders.Add("hdd0:+OPL");
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port, CancellationToken.None);
        var read = Snapshot(string.Empty) with { Info = await client.GetConsoleInfoAsync(CancellationToken.None) };

        var plan = await OplMovePlans.PlanAsync(client, new FilesContext(read, null, null), wanted, fromMessage, (_, _, _, _, _) => Task.FromResult(OplMenuPlan.None), null, CancellationToken.None);

        Assert.True(plan.Refusal is null, plan.Refusal?.News.ToString());
        Assert.Equal(sizes, plan.Sizes);
        Assert.StartsWith(note, plan.Question!.Note, StringComparison.Ordinal);

        // Under every size picked.
        Assert.All(Enumerable.Range(0, sizes.Length).Where(_ => plan.Question.Show is not null), size =>
            Assert.StartsWith(note.Split("fit. ") is [var first, _] ? first + "fit. " : string.Empty, plan.Question.Show!(new FileAnswer(size, 0, string.Empty)).Note, StringComparison.Ordinal));
    }

    // Another PS2 at the address: nothing leads back to a list of the one before.
    [Fact]
    public async Task AnotherPs2IsTold()
    {
        using var bay = new FakeLoadoutBay(version: "0.12.0", disk: new BayFreeSpace(625142448, 0));
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port, CancellationToken.None);
        var read = Snapshot(string.Empty) with { Info = (await client.GetConsoleInfoAsync(CancellationToken.None)) with { ConsoleKey = "another" } };

        var plan = await OplMovePlans.PlanAsync(client, new FilesContext(read, null, null), 0, true, (_, _, _, _, _) => Task.FromResult(OplMenuPlan.None), null, CancellationToken.None);
        Assert.True(plan.Refusal!.OtherPs2);
    }
}
