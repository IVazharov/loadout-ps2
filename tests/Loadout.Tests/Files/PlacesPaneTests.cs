using Loadout.Bay;
using Loadout.Setup;
using static Loadout.Files.PanesScene;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>The Files tab's places (<see cref="PlacesPane"/>).</summary>
public sealed class PlacesPaneTests
{
    private const string Shared = "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout changes files only in OPL's partition.";

    private static IReadOnlyList<PlaceRow> Rows(PlacesRead? places, bool open = false, FilesContext? context = null) => PlacesPane.Rows(places, context ?? Context(), open);

    private static PlaceRow Row(PlacesRead places, string key, bool open = false, FilesContext? context = null) =>
        Assert.Single(Rows(places, open, context), row => row.Key == key);

    private static PlaceRow Only(params BayPartition[] partitions) => Assert.Single(Rows(Places(Disk(partitions))), row => row.Partition is not null);

    private static string[] Said(IEnumerable<PlaceRow> rows) => [.. rows.Select(row => row.Name + " | " + row.Detail)];

    private static FilesContext OplIn(string partition) =>
        Context(Snapshot(PlusOplInfo.Replace("opl_partition=+OPL", "opl_partition=" + partition, StringComparison.Ordinal)));

    // ---- The rows and their order ----

    [Fact]
    public void ThePlacesAreInTheirOrderEachSayingWhatItIs()
    {
        Assert.Equal(
            [
                "USB stick in the PS2 | 7.4 GB free",
                "Memory card 1 | 2.1 MB free",
                "Memory card 2 | No card",
                "+OPL | OPL's apps, artwork and settings \u00B7 3.8 MB free",
                "__common | Settings of OPL and other programs \u00B7 120 MB free",
                "+DATA | Can't be opened",
                "+MEDIA | 12 GB free of 16 GB",
                "PS2's own partitions \u00B7 3 | Read only",
                "57 games | On Installed Games",
            ],
            Said(Rows(Places())));
        Assert.Equal([false, false, false, true, true, true, true, true, true], Rows(Places()).Select(row => row.OnDisk));
    }

    [Fact]
    public void ARowsKeyIsItsPlaces()
    {
        var rows = Rows(Places(), open: true);

        Assert.Equal(rows.Count, rows.Select(row => row.Key).Distinct().Count());
        Assert.All(rows.Where(row => row.Place is not null), row => Assert.Equal((row.Place!.Root, PlaceRowKind.Place), (row.Key, row.Kind)));
        Assert.Equal([PlaceRowKind.OwnPartitions, PlaceRowKind.Games], rows.Where(row => row.Place is null).Select(row => row.Kind));
        Assert.All(rows.Where(row => row.Partition is not null), row => Assert.Equal(row.Place!.Name, row.Partition!.Name));
        Assert.Equal(7, rows.Count(row => row.Partition is not null));
    }

    [Fact]
    public void ThePs2sOwnPartitionsAreOneRowThatOpens()
    {
        var closed = Row(Places(), "own");
        Assert.Equal((false, true, true), (closed.IsOpen!.Value, closed.Locked, closed.OnDisk));
        Assert.Equal("Partitions the PS2's own system and other programs keep. Loadout only reads them.", closed.Tip);

        var rows = Rows(Places(), open: true).ToList();
        var at = rows.FindIndex(row => row.Key == "own");
        Assert.True(rows[at].IsOpen);
        Assert.Equal(["PP.FHDB.APPS | Read only", "__net | Read only", "__system | Read only"], Said(rows.Skip(at + 1).Take(3)));
        Assert.All(rows.Skip(at + 1).Take(3), row => Assert.Equal((true, true, null, null), (row.Indented, row.Locked, row.Card, row.IsOpen)));
        Assert.Equal(PlaceRowKind.Games, rows[at + 4].Kind);
        Assert.All(rows.Take(at + 1), row => Assert.False(row.Indented));
    }

    [Fact]
    public void AnOwnPartitionLoadoutMayChangeIsARowOfItsOwn()
    {
        var row = Only(Part("PP.APPS"));

        Assert.Equal(("PP.APPS", "Reading\u2026", false), (row.Name, row.Detail, row.Locked));
    }

    [Fact]
    public void WithoutOwnPartitionsThatRowGoes() =>
        Assert.DoesNotContain(Rows(Places(Disk(Part("+OPL"), Part("__mbr", false, false, files: false)))), row => row.Kind == PlaceRowKind.OwnPartitions);

    // __mbr, Linux's and one without a name have no row; another program's that Loadout may remove has.
    [Fact]
    public void WhatHoldsNoFilesIsListedOnlyWhereItCanBeRemoved()
    {
        var row = Only(
            Part("__mbr", false, false, files: false), Part("__linux.1", false, false, files: false), Part(string.Empty, false, false), Part("+RAW", true, true, files: false));

        Assert.Equal(("+RAW", "Can't be opened"), (row.Name, row.Detail));
        Assert.Equal("Loadout can't open +RAW", row.Card!.Headline);
    }

    [Theory]
    [InlineData("+B,x", "Its name has characters Loadout can't use.", "Its name has characters Loadout can't use. You can remove it with \u25BE beside HARD DISK.")]
    [InlineData(
        "+DATA", "It isn't set up for PS2 files.",
        "It isn't set up for PS2 files. Another program may use it, or making it didn't finish. You can remove it with \u25BE beside HARD DISK.")]
    public void APartitionThatCantBeOpenedSaysWhyInItsTipAndItsCard(string name, string why, string detail)
    {
        var row = Only(Part(name));

        Assert.Equal((name, "Can't be opened", name + ": " + why, false), (row.Name, row.Detail, row.Tip, row.Locked));
        Assert.Equal(("Loadout can't open " + name, detail, 0), (row.Card!.Headline, row.Card.Detail, row.Card.Buttons.Count));
        Assert.Equal(name, row.Place!.Name);
    }

    [Fact]
    public void TheWayToRemoveOneIsToldOnlyWhereItCanGo() => Assert.Equal(
        "It isn't set up for PS2 files. Another program may use it, or making it didn't finish.", Only(Part("+DATA", removes: false, reason: "Loadout keeps it.")).Card!.Detail);

    [Fact]
    public void ANameIsShownAsAPersonReadsIt()
    {
        var row = Only(Part("+Pok\u00C3\u00A9"));

        Assert.Equal(("+Pok\u00E9", "hdd0:+Pok%C3%A9"), (row.Name, row.Key));
    }

    [Theory]
    [InlineData(0, "No games")]
    [InlineData(1, "1 game")]
    [InlineData(1200, "1,200 games")]
    public void TheGamesAreCounted(int games, string name)
    {
        var row = Row(Places(Usual with { Games = games }), "games");

        Assert.Equal((name, "On Installed Games", "Games are installed and removed on Installed Games.", (SetupCard?)null), (row.Name, row.Detail, row.Tip, row.Card));
    }

    // ---- OPL's partition ----

    // Its name in any case; where it is __common it stays the settings' partition, first.
    [Theory]
    [InlineData("+opl", "+OPL", "OPL's apps, artwork and settings \u00B7 3.8 MB free")]
    [InlineData("__common", "__common", "Settings of OPL and other programs \u00B7 120 MB free")]
    [InlineData("+MEDIA", "+MEDIA", "OPL's apps, artwork and settings \u00B7 12 GB free")]
    public void OplsPartitionIsFirst(string opl, string name, string detail)
    {
        var rows = Rows(Places(), context: OplIn(opl));

        var first = rows.First(row => row.OnDisk);
        Assert.Equal((name, detail), (first.Name, first.Detail));
        Assert.Single(rows, row => row.Name == name);
    }

    [Fact]
    public void WithoutOplsPartitionTheOthersAreThere()
    {
        var rows = Rows(Places(), context: OplIn(string.Empty));

        Assert.Equal(["__common", "+DATA", "+MEDIA", "+OPL"], rows.Where(row => row.Partition is not null).Select(row => row.Name));
        Assert.Equal("3.8 MB free of 128 MB", rows.Single(row => row.Name == "+OPL").Detail);
    }

    // ---- Room, and what isn't read yet ----

    [Theory]
    [InlineData("hdd0:+OPL", "OPL's apps, artwork and settings \u00B7 ")]
    [InlineData("hdd0:__common", "Settings of OPL and other programs \u00B7 ")]
    [InlineData("hdd0:+MEDIA", "")]
    [InlineData("mass0:/", "")]
    [InlineData("mc0:/", "")]
    public void ARoomStillReadOrNotReadSaysSo(string root, string holds)
    {
        var places = Places() with { Spaces = new Dictionary<string, BayPlaceSpace>() };
        var unread = places with { SpacesUnread = new HashSet<string> { root } };

        Assert.Equal((holds + "Reading\u2026", (SetupCard?)null), (Row(places, root).Detail, Row(places, root).Card));
        Assert.Equal((holds + "Not read", (SetupCard?)null), (Row(unread, root).Detail, Row(unread, root).Card));
    }

    [Fact]
    public void OnlyThePlaceNotReadSaysSo()
    {
        var places = Places() with { Spaces = new Dictionary<string, BayPlaceSpace>(), SpacesUnread = new HashSet<string> { "mc0:/" } };

        Assert.Equal(("Reading\u2026", "Not read"), (Row(places, "mass0:/").Detail, Row(places, "mc0:/").Detail));
    }

    [Fact]
    public void BeforeAnythingIsReadTheSetupsOwnLookTells()
    {
        var setup = Snapshot() with { Stick = true, Card1 = true };

        Assert.Equal(
            ["USB stick in the PS2 | Reading\u2026", "Memory card 1 | Reading\u2026", "Memory card 2 | No card", "Reading\u2026 | "], Said(Rows(null, context: Context(setup))));
        Assert.Equal((PlaceRowKind.DiskList, false, null), Rows(null)[^1] is var disk ? (disk.Kind, disk.Warns, disk.Card) : default);
        Assert.Equal("No stick", Rows(null)[0].Detail);
        Assert.Equal(("HARD DISK", "HARD DISK", false), PlacesPane.Heading(null) is var heading ? (heading.Text, heading.Narrow, heading.HasMenu) : default);
    }

    [Fact]
    public void ThePlacesTipsTellTheirRoom()
    {
        Assert.Equal(
            "The USB stick in the PS2: 7.4 GB free of 7.5 GB. The PS2's USB ports are an old, slow kind: 1 GB takes about 45 minutes to copy.", Row(Places(), "mass0:/").Tip);
        Assert.Equal("Memory card 1: 2.1 MB free.", Row(Places(), "mc0:/").Tip);
        Assert.Equal("+OPL: OPL keeps its apps, artwork, game settings and memory cards here. 3.8 MB free of 128 MB.", Row(Places(), "hdd0:+OPL").Tip);
        Assert.Equal("__common: OPL and other programs keep settings here. 120 MB free of 128 MB.", Row(Places(), "hdd0:__common").Tip);
        Assert.Equal("+MEDIA: 12 GB free of 16 GB.", Row(Places(), "hdd0:+MEDIA").Tip);
        var none = Places() with { Spaces = new Dictionary<string, BayPlaceSpace>() };
        Assert.StartsWith("The USB stick in the PS2. The PS2's USB ports", Row(none, "mass0:/").Tip, StringComparison.Ordinal);
        Assert.Equal(("Memory card 1.", "+MEDIA: Reading\u2026"), (Row(none, "mc0:/").Tip, Row(none, "hdd0:+MEDIA").Tip));
    }

    [Fact]
    public void TheSticksTimeIsWhatThisSessionMeasured()
    {
        var time = new TransferTime();
        time.Learn(TransferWay.ToStick, 100 * Mb, 1, TimeSpan.FromSeconds(100));

        Assert.EndsWith("1 GB takes about 15 minutes to copy.", PlacesPane.Rows(Places(), Context(), false, time)[0].Tip, StringComparison.Ordinal);
    }

    // ---- The stick and the cards ----

    [Fact]
    public void WithoutAStickItsRowIsDimAndItsCardSaysWhatToDo()
    {
        var row = Row(Places() with { StickIn = false }, "mass0:/");

        Assert.Equal(("USB stick in the PS2", "No stick", true), (row.Name, row.Detail, row.Dim));
        Assert.Equal(("No USB stick is in the PS2", "Plug one into a USB port on the front of the PS2, then Connect again."), (row.Card!.Headline, row.Card.Detail));
        Assert.Equal(["Connect again"], row.Card.Buttons);
        Assert.Equal((false, null), Row(Places(), "mass0:/") is var there ? (there.Dim, there.Card) : default);
    }

    [Theory]
    [InlineData(BayCardKind.None, "No card", true, "No PS2 memory card in slot 2", "Loadout Bay finds no formatted PS2 memory card there. Put one in, then Connect again.", "Connect again")]
    [InlineData(BayCardKind.Ps2Unformatted, "Not formatted", false, "Memory card 2 isn't formatted", "Format it on Memory cards to keep files on it.", "Go to Memory cards")]
    [InlineData(BayCardKind.PlayStation, "PlayStation card", false, "A PlayStation memory card is in slot 2", "Loadout reads PS2 memory cards only.", null)]
    [InlineData(BayCardKind.Other, "Not a PS2 card", false, "The card in slot 2 isn't a PS2 memory card", "Loadout reads PS2 memory cards only.", null)]
    public void ASlotWithoutAFormattedCardSaysWhatIsInIt(BayCardKind kind, string detail, bool dim, string headline, string text, string? button)
    {
        var slots = Slots(BayCardKind.Ps2, kind);

        // By CARD_INFO, and by the page's own read while that isn't read.
        foreach (var row in new[]
        {
            Row(Places() with { Cards = slots }, "mc1:/"),
            Row(Places() with { Cards = null }, "mc1:/", context: Context(Snapshot() with { CardSlots = slots })),
        })
        {
            Assert.Equal((detail, dim, headline, text), (row.Detail, row.Dim, row.Card!.Headline, row.Card.Detail));
            Assert.Equal(button is null ? [] : [button], row.Card.Buttons);
        }
    }

    [Fact]
    public void ACardThePagesReadCouldUseIsOneWhileCardInfoIsntRead()
    {
        var places = Places() with { Cards = null };

        Assert.Equal("Reading\u2026", Row(places, "mc1:/", context: Context(Snapshot() with { Card2 = true })).Detail);
        Assert.Equal("No card", Row(places, "mc1:/").Detail);
    }

    // ---- The hard disk ----

    [Fact]
    public void TheHeadingsRoomIsWhatIsFreeForGames()
    {
        // FREE_SPACE's 412 GB, not PART_LIST's 400.
        Assert.Equal(
            new DiskHeading(
                "HARD DISK \u00B7 412 GB FREE FOR GAMES", "HARD DISK \u00B7 412 GB FREE",
                "Free for games and new partitions. Files go into a partition, each with its own free room.", true),
            PlacesPane.Heading(Places()));
        Assert.Equal(("HARD DISK", "HARD DISK", true), PlacesPane.Heading(Places() with { DiskFree = null }) is var unread ? (unread.Text, unread.Narrow, unread.HasMenu) : default);
    }

    [Fact]
    public void WithoutAHardDiskTheHeadingStaysWithNoneFound()
    {
        var row = Assert.Single(Rows(Places(noDisk: true)), row => row.OnDisk);

        Assert.Equal((PlaceRowKind.NoDisk, "None found", string.Empty, true), (row.Kind, row.Name, row.Detail, row.Dim));
        Assert.Equal("If this PS2 has a hard disk, start Loadout Bay on the PS2 again, then Connect again.", row.Tip);
        Assert.Equal(("No hard disk was found", row.Tip), (row.Card!.Headline, row.Card.Detail));
        Assert.Equal(("HARD DISK", false), PlacesPane.Heading(Places(noDisk: true)) is var heading ? (heading.Text, heading.HasMenu) : default);
    }

    [Theory]
    [InlineData(BayPartitionListState.Repairable, "Its list needs a repair", "The hard disk's list of games needs a repair", "Repair\u2026")]
    [InlineData(BayPartitionListState.Broken, "Its list is damaged", "Loadout can't use the hard disk's list of games", null)]
    public void ADamagedListIsOneAmberRowAndTheStickAndTheCardsStay(BayPartitionListState state, string detail, string headline, string? button)
    {
        var places = Places(noDisk: true) with { DiskError = "The disk's error.", BrokenList = new BayPartitionCheck(state, false, 57, 3, "x") { Kind = BayPartitionRepairKind.End } };
        var rows = Rows(places);
        var row = Assert.Single(rows, row => row.OnDisk);

        Assert.Equal((PlaceRowKind.DiskList, "Can't be listed", detail, true, false), (row.Kind, row.Name, row.Detail, row.Warns, row.Dim));
        Assert.Equal((headline, FilesTexts.ListDamaged(places.BrokenList!).Detail, headline + "."), (row.Card!.Headline, row.Card.Detail, row.Tip));
        Assert.Equal(button is null ? [] : [button], row.Card.Buttons);
        Assert.Equal(["7.4 GB free", "2.1 MB free", "No card"], rows.Take(3).Select(each => each.Detail));
        Assert.Equal(("HARD DISK", true), PlacesPane.Heading(places) is var heading ? (heading.Text, heading.HasMenu) : default);
    }

    // Only the look a person asks for tells more.
    [Fact]
    public void AListTheDiskFailedToReadOffersTheLook()
    {
        var row = Assert.Single(Rows(Places(noDisk: true) with { DiskError = "The disk's error.", ListUnread = true }), row => row.OnDisk);

        Assert.Equal(("Can't be listed", "Not read", "The disk's error.", true), (row.Name, row.Detail, row.Tip, row.Warns));
        Assert.Equal(
            ("Loadout can't read the hard disk's list of games", "Loadout Bay can check what's wrong with it. That changes nothing. On a big hard disk this can take a few minutes."),
            (row.Card!.Headline, row.Card.Detail));
        Assert.Equal(["Check it\u2026"], row.Card.Buttons);
    }

    // After a Cancel or a failure nothing reads, and no row says that something does.
    [Fact]
    public void PlacesNobodyReadsSayNotRead()
    {
        var setup = Snapshot() with { Stick = true, Card1 = true };
        Assert.Equal(
            ["USB stick in the PS2 | Not read", "Memory card 1 | Not read", "Memory card 2 | No card", "Not read | "],
            Said(PlacesPane.Rows(null, Context(setup), ownOpen: false, reading: false)));
        Assert.Equal("Loadout hasn't read the hard disk's partitions.", PlacesPane.Heading(null, reading: false).Tip);
        Assert.Equal(Said(Rows(Places())), Said(PlacesPane.Rows(Places(), Context(), ownOpen: false, reading: false)));
    }

    [Fact]
    public void AListThatCouldntBeReadForAnotherReasonSaysTheError()
    {
        var row = Assert.Single(Rows(Places(noDisk: true) with { DiskError = "The disk didn't answer." }), row => row.OnDisk);

        Assert.Equal(("Can't be listed", "Not read", "The disk didn't answer.", true), (row.Name, row.Detail, row.Tip, row.Warns));
        Assert.Equal(("Loadout couldn't read the hard disk's list of games", "The disk didn't answer. Connect again to try once more."), (row.Card!.Headline, row.Card.Detail));
        Assert.Equal(["Connect again"], row.Card.Buttons);
    }

    // An APA-Jail disk: every partition but OPL's opens read only, with why.
    [Fact]
    public void OnADiskSharedWithAPcOnlyOplsPartitionChanges()
    {
        var disk = Disk(Part("+OPL", removes: false), Part("+MEDIA", false, false), Part("__common", false, false), Part("__net", false, false)) with { ApaJail = true };
        var rows = Rows(Places(disk));

        Assert.False(rows.Single(row => row.Name == "+OPL").Locked);
        var media = rows.Single(row => row.Name == "+MEDIA");
        Assert.Equal(("Read only", true, "+MEDIA: Read only. " + Shared, (SetupCard?)null), (media.Detail, media.Locked, media.Tip, media.Card));
        Assert.Equal("Settings of OPL and other programs \u00B7 Read only", rows.Single(row => row.Name == "__common").Detail);
        Assert.Contains(rows, row => row.Name == "PS2's own partitions \u00B7 1");
    }

    // Where the setup couldn't be read, Loadout Bay opens none to a change.
    [Fact]
    public void APartitionLoadoutMayNotChangeIsReadOnlyWithWhatIsKnownOfWhy()
    {
        var row = Only(Part("+MEDIA", false, false, reason: "Loadout couldn't read which partitions the PS2 needs."));
        Assert.Equal(("Read only", true, "+MEDIA: Read only. Loadout couldn't read which partitions the PS2 needs."), (row.Detail, row.Locked, row.Tip));

        Assert.Equal("+MEDIA: Read only.", Only(Part("+MEDIA", false, true)).Tip);
    }

    // ---- The place it opens on ----

    [Fact]
    public void ItOpensThePlaceUsedLastElseTheStickThenOplsPartitionThenACard()
    {
        var context = Context();
        var noStick = Places() with { StickIn = false };
        var noOpl = noStick with { Disk = Disk(Part("+MEDIA")) };
        var net = new Place(PlaceKind.Partition, "__net");

        Assert.Equal(Media, PlacesPane.Opens(Places(), context, Media));
        Assert.Equal(net, PlacesPane.Opens(Places(), context, net));
        Assert.Equal(Place.Stick, PlacesPane.Opens(Places(), context, null));
        Assert.Equal(Opl, PlacesPane.Opens(noStick, context, null));
        Assert.Equal(Place.Card(0), PlacesPane.Opens(noOpl, context, null));
        Assert.Equal(Place.Card(1), PlacesPane.Opens(noOpl with { Cards = Slots(BayCardKind.None, BayCardKind.Ps2) }, context, null));
        Assert.Equal(Place.Stick, PlacesPane.Opens(noOpl with { Cards = Slots(BayCardKind.None, BayCardKind.None) }, context, null));

        // Not one that is gone, or has nothing in it now.
        Assert.Equal(Place.Stick, PlacesPane.Opens(Places(), context, new Place(PlaceKind.Partition, "+GONE")));
        Assert.Equal(Place.Stick, PlacesPane.Opens(Places(), context, Place.Card(1)));
        Assert.Equal(Opl, PlacesPane.Opens(noStick, context, Place.Stick));
        Assert.Equal(Place.Stick, PlacesPane.Opens(Places(), context, new Place(PlaceKind.Partition, "+DATA")));
        Assert.Equal(Place.Card(0), PlacesPane.Opens(noStick with { Spaces = new Dictionary<string, BayPlaceSpace> { ["hdd0:+OPL"] = Room(0, Mb, opens: false) } }, context, null));
    }

    // ---- The other cards ----

    [Fact]
    public void ThePagesOwnCardsSayWhatToDo()
    {
        var card = FilesTexts.NotConnectedCard();
        Assert.Equal(("Connect to see the PS2's files", "The USB stick in the PS2, its hard disk and both memory cards, as files and folders."), (card.Headline, card.Detail));
        Assert.Equal(["Connect", "Find the PS2"], card.Buttons);
        var old = FilesTexts.TooOldCard("0.12.0");
        Assert.Equal(("Update Loadout Bay to see the PS2's files", "Loadout sends Loadout Bay 0.12.0 to the PS2, then reads its files."), (old.Headline, old.Detail));
        Assert.Equal(["Update Loadout Bay"], old.Buttons);
    }
}
