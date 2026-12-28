using Loadout.Bay;
using Loadout.Setup;
using static Loadout.Files.PanesScene;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>The fold of the PS2's own partitions, a room that always shows, the heading's tooltip, and faults no test told.</summary>
public sealed class PlacesPaneMoreTests
{
    private static readonly Place Net = new(PlaceKind.Partition, "__net");

    private static IReadOnlyList<PlaceRow> Rows(PlacesRead? places, bool open = false, FilesContext? context = null) => PlacesPane.Rows(places, context ?? Context(), open);

    // ---- The folded row ----

    [Fact]
    public void ThePs2sOwnPartitionsOpenWhereOneOfThemIsShown()
    {
        bool Open(Place place, bool was, PlacesRead? places) => PlacesPane.OwnOpen(places, Context(), place, was);

        Assert.True(Open(Net, false, Places()));
        Assert.False(Open(Media, false, Places()));
        Assert.False(Open(Common, false, Places()));
        Assert.False(Open(Place.Stick, false, Places()));
        Assert.False(Open(new Place(PlaceKind.Partition, "__gone"), false, Places()));
        Assert.False(Open(Net, false, null));

        // One left open stays so.
        Assert.True(Open(Media, true, Places()));
        Assert.True(Open(Media, true, null));
        Assert.Equal(Net, PlacesPane.Opens(Places(), Context(), Net));
    }

    [Fact]
    public void ThePlaceShownHasItsRowOrTheOneItIsFoldedInto()
    {
        string? Key(Place shown, bool open) => PlacesPane.RowOf(Rows(Places(), open), shown)?.Key;

        Assert.Equal(("hdd0:__net", "own"), (Key(Net, true), Key(Net, false)));
        Assert.Equal(("hdd0:+MEDIA", "mass0:/"), (Key(Media, false), Key(Place.Stick, false)));
        Assert.Null(Key(new Place(PlaceKind.Partition, "+GONE"), false));
        Assert.Null(Key(new Place(PlaceKind.Partition, "__gone"), false));
    }

    [Fact]
    public void OnlyTheFoldAndTheGamesLeaveWhatIsShown() => Assert.Equal(["own", "games"], Rows(Places(), open: true).Where(row => !row.ShowsSomething).Select(row => row.Key));

    [Fact]
    public void ARowWithACardOrAListShowsSomething()
    {
        Assert.True(Rows(null)[^1].ShowsSomething);
        Assert.True(Rows(Places(noDisk: true))[^1].ShowsSomething);
    }

    // One whose name no path carries can't be opened, so it isn't among those that can.
    [Fact]
    public void ASystemPartitionWithANameNoPathCarriesIsARowOfItsOwn()
    {
        var rows = Rows(Places(Disk(Part("__a,b", false, false), Part("__net", false, false))));

        Assert.Equal("Can't be opened", Assert.Single(rows, row => row.Partition is not null).Detail);
        Assert.Contains(rows, row => row.Name == "PS2's own partitions \u00B7 1");
    }

    // ---- The room always shows ----

    [Fact]
    public void WhatAPlaceHoldsAndItsRoomAreApart()
    {
        var rows = Rows(Places());

        Assert.Equal(
            [("OPL's apps, artwork and settings", "3.8 MB free"), ("Settings of OPL and other programs", "120 MB free"), (string.Empty, "Can't be opened"), (string.Empty, "12 GB free of 16 GB")],
            rows.Where(row => row.Partition is not null).Select(row => (row.Holds, row.Room)));
        Assert.Equal((string.Empty, "7.4 GB free"), (rows[0].Holds, rows[0].Room));
        Assert.All(rows, row => Assert.Equal(row.Detail, row.Holds.Length == 0 ? row.Room : row.Holds + " \u00B7 " + row.Room));
        var jail = Rows(Places(Disk(Part("+OPL"), Part("__common", false, false)) with { ApaJail = true }));
        Assert.Equal("Read only", Assert.Single(jail, row => row.Name == "__common").Room);
    }

    // ---- The heading's tooltip ----

    [Fact]
    public void TheHeadingPromisesRoomOnlyWhereThereIsSome()
    {
        const string Files = "Files go into a partition, each with its own free room.";
        string Tip(PlacesRead? places) => PlacesPane.Heading(places).Tip;

        Assert.Equal("Free for games and new partitions. " + Files, Tip(Places()));
        Assert.Equal(Files, Tip(Places() with { DiskFree = null }));
        Assert.Equal(
            "Free for games. This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it.",
            Tip(Places(Usual with { ApaJail = true })));
        Assert.Equal("If this PS2 has a hard disk, start Loadout Bay on the PS2 again, then Connect again.", Tip(Places(noDisk: true)));
        Assert.Equal("The disk didn't answer.", Tip(Places(noDisk: true) with { DiskError = "The disk didn't answer." }));
        var damaged = Places(noDisk: true) with { DiskError = "x", BrokenList = new BayPartitionCheck(BayPartitionListState.Repairable, false, 57, 3, "x") { Kind = BayPartitionRepairKind.End } };
        Assert.Equal("The hard disk's list of games needs a repair.", Tip(damaged));
        Assert.Equal("Loadout is still reading the hard disk's partitions.", Tip(null));
        Assert.Equal("Loadout is still reading the hard disk's partitions.", Rows(null)[^1].Tip);
    }

    // The way to remove one isn't told where it is the last way to start Loadout Bay.
    [Fact]
    public void TheLastWayToStartLoadoutBayIsntSaidToBeRemovable()
    {
        const string Cnf = "hdd0:__sysconf/FMCB/FREEHDB.CNF";
        var context = Context(Snapshot(LaunchersInfo("1", "fmcb|" + Cnf), FileOf(Cnf, MenuText("Loadout Bay|hdd0:+DATA:pfs:/loadout-bay.elf"))));
        context = context with { Setup = context.Setup with { Info = context.Setup.Info with { BayPath = "hdd0:+DATA/loadout-bay.elf" } } };
        string Detail(string name, FilesContext with) => Assert.Single(Rows(Places(Disk(Part(name))), context: with), row => row.Partition is not null).Card!.Detail;

        Assert.DoesNotContain("You can remove it", Detail("+DATA", context), StringComparison.Ordinal);
        Assert.EndsWith("You can remove it with \u25BE beside HARD DISK.", Detail("+B,x", context), StringComparison.Ordinal);
        Assert.EndsWith("You can remove it with \u25BE beside HARD DISK.", Detail("+DATA", Context()), StringComparison.Ordinal);
    }
}
