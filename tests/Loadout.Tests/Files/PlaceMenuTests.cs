using Loadout.Bay;
using Loadout.Cards;
using static Loadout.Files.PanesScene;

namespace Loadout.Files;

/// <summary>The menu beside HARD DISK and a partition's own (<see cref="PlaceMenu"/>).</summary>
public sealed class PlaceMenuTests
{
    private const string Shared = "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it.";
    private const string Select = "Select a partition on the hard disk to remove it.";

    private static PlaceRow Row(PlacesRead places, string key) => Assert.Single(PlacesPane.Rows(places, Context(), true), row => row.Key == key);

    private static (string? Make, string? Remove) Why(PlacesRead? places, string? key, bool busy = false)
    {
        var items = PlaceMenu.Items(places, Context(), key is null ? null : Row(places!, key), busy);
        Assert.Equal(
            [(FileCommand.MakePartition, "_Make partition\u2026"), (FileCommand.ChangeOplSize, "Change OPL's partition _size\u2026"), (FileCommand.RemovePartition, "Remove _partition\u2026")],
            items.Select(item => (item.Command, item.Label)));
        Assert.All(items, item => Assert.Equal(item.IsEnabled, item.Reason is null));
        return (items[0].Reason, items[2].Reason);
    }

    [Theory]
    [InlineData("hdd0:+MEDIA", null)]
    [InlineData("hdd0:+DATA", null)]
    [InlineData("hdd0:+OPL", "OPL keeps its apps here.")]
    [InlineData("hdd0:__common", "OPL and other programs keep settings in __common, so Loadout keeps it.")]
    [InlineData("hdd0:__net", "Loadout keeps this partition.")]
    [InlineData("mass0:/", Select)]
    [InlineData("mc0:/", Select)]
    [InlineData("own", Select)]
    [InlineData("games", Select)]
    [InlineData(null, Select)]
    public void APartitionSelectedCanBeRemovedOrSaysWhyNot(string? key, string? remove) => Assert.Equal((null, remove), Why(Places(), key));

    [Fact]
    public void AllIsOffWhileSomethingRunsOrThePlacesAreRead()
    {
        Assert.Equal((CardTexts.WaitForPage, CardTexts.WaitForPage), Why(Places(), "hdd0:+MEDIA", busy: true));
        Assert.Equal((CardTexts.WaitForPage, CardTexts.WaitForPage), Why(null, null));
        Assert.Equal(CardTexts.WaitForPage, Assert.Single(PlaceMenu.OfRow(Row(Places(), "hdd0:+MEDIA"), Places(), Context(), busy: true)).Reason);
    }

    [Fact]
    public void WithoutRoomNoneIsMadeAndOneCanStillGo() =>
        Assert.Equal(("The hard disk has no room for a new partition.", null), Why(Places(Usual with { FitsMegabytes = [] }), "hdd0:+MEDIA"));

    [Theory]
    [InlineData("hdd0:+MEDIA")]
    [InlineData(null)]
    public void OnADiskSharedWithAPcBothAreOff(string? key) => Assert.Equal((Shared, Shared), Why(Places(Usual with { ApaJail = true }), key));

    // One it couldn't remove again: __common can't be read, and nothing names another partition that may be OPL's. Else a switch off and on helps.
    [Fact]
    public void WhereLoadoutRemovesNoneItMakesNone()
    {
        const string Calm = "Loadout can't read __common, where OPL's setting would be, so it leaves the hard disk's partitions as they are. OPL works as before.";
        var setup = Setup.SetupScenes.Snapshot(Setup.SetupScenes.PlusOplInfo + "console_id=makes\nopl_move=unread\nopl_setting=unread\n") with { BayVersion = "0.12.0" };
        string? Make(BayPartitions disk) => PlaceMenu.Items(Places(disk), Context(setup), null, busy: false)[0].Reason;

        Assert.Equal(Calm, Make(Disk(Part("+OPL"), Part("__common"))));
        Assert.Null(Make(Disk(Part("+OPL"), Part("+OPL2"))));
        Assert.Equal(Shared, Make(Disk(Part("+OPL")) with { ApaJail = true }));
        Assert.Throws<InvalidOperationException>(() => PartitionMaking.Ask(Disk(Part("+OPL")), setup));
        Assert.Null(PlaceMenu.Items(Places(), Context(), null, busy: false)[0].Reason);
    }

    [Fact]
    public void ADamagedListIsRepairedFirst()
    {
        var places = Places(noDisk: true) with { DiskError = "The error." };
        const string First = "Repair the hard disk's list of games first.";
        const string Broken = "Loadout can't use the hard disk's list of games.";
        const string None = "Loadout found no hard disk in this PS2.";

        Assert.Equal((First, First), Why(places with { BrokenList = new BayPartitionCheck(BayPartitionListState.Repairable, false, 5, 3, "x") }, "disk"));
        Assert.Equal((Broken, Broken), Why(places with { BrokenList = new BayPartitionCheck(BayPartitionListState.Broken, false, 5, 3, "x") }, "disk"));
        Assert.Equal(("The error.", "The error."), Why(places, null));
        Assert.Equal((None, None), Why(Places(noDisk: true), null));
    }

    [Fact]
    public void APartitionsRowHasTheRemoveAndNoOtherRowAMenu()
    {
        var items = PlaceMenu.OfRow(Row(Places(), "hdd0:+OPL"), Places(), Context(), busy: false);
        Assert.Equal([FileCommand.ChangeOplSize, FileCommand.RemovePartition], items.Select(each => each.Command));
        Assert.Equal((false, "OPL keeps its apps here."), (items[1].IsEnabled, items[1].Reason));
        Assert.True(Assert.Single(PlaceMenu.OfRow(Row(Places(), "hdd0:+MEDIA"), Places(), Context(), busy: false)).IsEnabled);
        foreach (var key in new[] { "mass0:/", "mc0:/", "own", "games" })
        {
            Assert.Empty(PlaceMenu.OfRow(Row(Places(), key), Places(), Context(), busy: false));
        }
    }
}
