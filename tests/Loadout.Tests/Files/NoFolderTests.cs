using Loadout.Bay;
using Loadout.Cards;
using Loadout.Setup;
using static Loadout.Files.PanesScene;
using static Loadout.Setup.SetupScenes;

namespace Loadout.Files;

/// <summary>The Files tab without a folder (<see cref="NoFolder"/>): its card, and why each button is off; and the list's sort (<see cref="FolderSort"/>).</summary>
public sealed class NoFolderTests
{
    private static readonly BayPartitionCheck Damaged = new(BayPartitionListState.Repairable, false, 57, 3, "x") { Kind = BayPartitionRepairKind.End };

    // Not "Connect": Loadout Bay runs, and there is nothing to do but wait.
    [Fact]
    public void WhileAGameInstallsTheCardSaysThat()
    {
        var card = NoFolder.Installing.Card!;
        Assert.Equal(("The PS2 is installing a game", "Its settings, memory cards and files can be shown once it's done.", 0), (card.Headline, card.Detail, card.Buttons.Count));
        Assert.Equal("The PS2 is installing a game.", NoFolder.Installing.Reason);
    }

    private static PlaceRow Row(PlacesRead? places, string key) => Assert.Single(PlacesPane.Rows(places, Context(), true), row => row.Key == key);

    private static PlacesRead With(BayCardKind second) => Places() with { Cards = Slots(BayCardKind.Ps2, second) };

    private static NoFolder State(string state) => state switch
    {
        "not connected" => NoFolder.NotConnected,
        "old" => NoFolder.TooOld("0.12.0"),
        "installing" => NoFolder.Installing,
        "places" => NoFolder.ReadingPlaces,
        "places lost" => NoFolder.PlacesNotRead(new LoadoutBayException("It failed.")),
        "places failed" => NoFolder.PlacesNotRead(new LoadoutBayException("It failed", BayWire.StatusIo)),
        "reading" => NoFolder.Reading(Opl, "APPS/CFG"),
        "opening" => NoFolder.Of(Row(Places(), "hdd0:+MEDIA")),
        "disk still read" => NoFolder.Of(Row(null, "disk")),
        "failed" => NoFolder.NotRead(Opl, "APPS/CFG", new LoadoutBayException("It failed", BayWire.StatusIo)),
        "lost" => NoFolder.NotRead(Opl, "APPS", new LoadoutBayException("Lost.")),
        "stick pulled" => NoFolder.NotRead(Place.Stick, "APPS", new LoadoutBayException("Gone", BayWire.StatusNoDevice)),
        "no stick" => NoFolder.Of(Row(Places() with { StickIn = false }, "mass0:/")),
        "no card" => NoFolder.Of(Row(Places(), "mc1:/")),
        "unformatted" => NoFolder.Of(Row(With(BayCardKind.Ps2Unformatted), "mc1:/")),
        "not opened" => NoFolder.Of(Row(Places(), "hdd0:+DATA")),
        "damaged" => NoFolder.Of(Row(Places(noDisk: true) with { DiskError = "x", BrokenList = Damaged }, "disk")),
        "list not read" => NoFolder.Of(Row(Places(noDisk: true) with { DiskError = "The disk didn't answer." }, "disk")),
        "no disk" => NoFolder.Of(Row(Places(noDisk: true), "disk")),
        _ => NoFolder.Gone(new Place(PlaceKind.Partition, "+OPL2")),
    };

    // Every state has the six buttons, each off with why, its card or its line, and an answer to a drop.
    [Theory]
    [InlineData("not connected", "Connect to see the PS2's files.", "Connect to see the PS2's files", "Connect|Find the PS2", null)]
    [InlineData("old", "Update Loadout Bay to see the PS2's files.", "Update Loadout Bay to see the PS2's files", "Update Loadout Bay", null)]
    [InlineData("places", "Loadout is still reading the PS2's files.", null, null, null)]
    [InlineData("places lost", "The connection to Loadout Bay was lost.", "The connection to Loadout Bay was lost", "Connect again", null)]
    [InlineData("places failed", "Loadout Bay couldn't read what's on the PS2.", "Loadout Bay couldn't read what's on the PS2", "Connect again", null)]
    [InlineData("reading", "Loadout is still reading this folder.", null, null, null)]
    [InlineData("opening", "Loadout is still reading this folder.", null, null, null)]
    [InlineData("disk still read", "Loadout is still reading the PS2's files.", null, null, null)]
    [InlineData("failed", "Loadout Bay couldn't read what's in CFG.", "Loadout Bay couldn't read what's in CFG", "Connect again", null)]
    [InlineData("lost", "The connection to Loadout Bay was lost.", "The connection to Loadout Bay was lost", "Connect again", null)]
    [InlineData("stick pulled", "The USB stick isn't in the PS2 any more.", "The USB stick isn't in the PS2 any more", "Connect again", null)]
    [InlineData("no stick", "No USB stick is in the PS2.", "No USB stick is in the PS2", "Connect again", "no USB stick is in the PS2.")]
    [InlineData("no card", "No PS2 memory card in slot 2.", "No PS2 memory card in slot 2", "Connect again", "no formatted PS2 memory card is in slot 2.")]
    [InlineData("unformatted", "Memory card 2 isn't formatted.", "Memory card 2 isn't formatted", "Go to Memory cards", "no formatted PS2 memory card is in slot 2.")]
    [InlineData("not opened", "Loadout can't open +DATA.", "Loadout can't open +DATA", "", "It isn't set up for PS2 files.")]
    [InlineData("damaged", "The hard disk's list of games needs a repair.", "The hard disk's list of games needs a repair", "Repair\u2026", "drop files onto a partition, a memory card or the USB stick.")]
    [InlineData("list not read", "Loadout couldn't read the hard disk's list of games.", "Loadout couldn't read the hard disk's list of games", "Connect again", "drop files onto a partition, a memory card or the USB stick.")]
    [InlineData("no disk", "No hard disk was found.", "No hard disk was found", "Connect again", "drop files onto a partition, a memory card or the USB stick.")]
    [InlineData("gone", "+OPL2 isn't on the PS2 any more.", "+OPL2 isn't on the PS2 any more", "", null)]
    public void WithoutAFolderEachButtonSaysWhy(string state, string reason, string? headline, string? buttons, string? drop)
    {
        var none = State(state);
        var pane = FolderPane.Without(none, Places());
        var actions = pane.Select(["BOOT.ELF"], busy: false);

        Assert.Equal(
            [FileCommand.CopyToPc, FileCommand.Add, FileCommand.NewFolder, FileCommand.Rename, FileCommand.Restore, FileCommand.Delete], actions.Buttons.Select(button => button.Command));
        Assert.Equal(["Cop_y to this PC\u2026", "_Add from this PC", "Ne_w folder\u2026", "Re_name\u2026", "Re_store\u2026", "_Delete\u2026"], actions.Buttons.Select(button => button.Label));
        Assert.Equal(2, actions.AddMenu.Count);
        Assert.All(actions.Buttons.Concat(actions.AddMenu), button => Assert.Equal((false, reason), (button.IsEnabled, button.Reason)));
        Assert.Equal((headline, buttons), (pane.Card?.Headline, pane.Card is { } card ? string.Join('|', card.Buttons) : null));
        Assert.Equal(pane.Card is null, pane.Empty.Length > 0);
        Assert.Equal((0, 0, string.Empty, null, null), (actions.RowMenu.Count, actions.AreaMenu.Count, actions.Footer, actions.LooksFor, pane.Note));
        Assert.Empty(pane.Rows);
        Assert.Equal(new DropAnswer(false, "Can't copy here: " + (drop ?? reason)), pane.Drop(null, PcDrag.Files, busy: false));

        // While something runs, that is why.
        var busy = pane.Select([], busy: true);
        Assert.All(busy.Buttons.Concat(busy.AddMenu), button => Assert.Equal((false, CardTexts.WaitForPage), (button.IsEnabled, button.Reason)));
        Assert.Equal(new DropAnswer(false, CardTexts.WaitForPage), pane.Drop(null, PcDrag.Files, busy: true));
    }

    [Fact]
    public void TheCardsSayWhatToDo()
    {
        Assert.Equal("The USB stick in the PS2, its hard disk and both memory cards, as files and folders.", State("not connected").Card!.Detail);
        Assert.Equal("Loadout sends Loadout Bay 0.12.0 to the PS2, then reads its files.", State("old").Card!.Detail);
        Assert.Equal("It failed.", State("failed").Card!.Detail);
        Assert.Equal("It failed.", State("places failed").Card!.Detail);
        Assert.Equal("Put it back, then Connect again.", State("stick pulled").Card!.Detail);
        Assert.Equal("Select another place.", State("gone").Card!.Detail);
        Assert.Equal(("Reading the folder\u2026", "Reading the PS2's files\u2026"), (State("reading").Text, State("places").Text));
    }

    [Fact]
    public void ThePlacesNotReadHaveNewsOfTheirOwn()
    {
        Assert.Equal((CardNewsKind.Error, "Loadout Bay couldn't read what's on the PS2", "It failed."), Said(FilesTexts.PlacesNotRead(new LoadoutBayException("It failed", BayWire.StatusIo))));
        Assert.Equal((CardNewsKind.Error, "The connection to Loadout Bay was lost", "Connect again to see what's there."), Said(FilesTexts.PlacesNotRead(new LoadoutBayException("x"))));
        Assert.Equal((CardNewsKind.Warn, "Loadout Bay is installing a game", "The PS2's files can be shown when it's done."), Said(FilesTexts.PlacesNotRead(new LoadoutBayException("x", BayWire.StatusBusy))));

        static (CardNewsKind, string, string) Said(CardNews news) => (news.Kind, news.Headline, news.Detail);
    }

    // The path stays while a folder is read, and Up is the way out of one that couldn't be.
    [Fact]
    public void AFolderNotReadHasItsPathAndTheWayUp()
    {
        foreach (var state in new[] { "reading", "failed" })
        {
            var pane = FolderPane.Without(State(state), Places());
            Assert.Equal(["+OPL", "APPS", "CFG"], pane.Crumbs.Select(crumb => crumb.Label));
            Assert.Null(pane.Select([], busy: false).UpOff);
            Assert.Equal(CardTexts.WaitForPage, pane.Select([], busy: true).UpOff);
        }

        Assert.Equal("3.8 MB free of 128 MB", FolderPane.Without(State("reading"), Places()).Room);
        Assert.Equal(string.Empty, FolderPane.Without(State("reading")).Room);
        var stick = FolderPane.Without(State("no stick"), Places());
        Assert.Equal(("USB stick in the PS2", string.Empty, "This is the top folder of the USB stick."), (Assert.Single(stick.Crumbs).Label, stick.Room, stick.Select([], busy: false).UpOff));
        var none = FolderPane.Without(State("not connected"));
        Assert.Equal((0, "Connect to see the PS2's files."), (none.Crumbs.Count, none.Select([], busy: false).UpOff));
    }

    // ---- The sort ----

    [Fact]
    public void AColumnChosenAgainTurnsItsOrder()
    {
        var name = FolderSort.First;
        Assert.Equal(new FolderSort(FileColumn.Name, false), name);
        Assert.Equal(new FolderSort(FileColumn.Name, true), name.Choose(FileColumn.Name, Opl));
        Assert.Equal(name, name.Choose(FileColumn.Name, Opl).Choose(FileColumn.Name, Opl));
        Assert.Equal(new FolderSort(FileColumn.Size, false), name.Choose(FileColumn.Name, Opl).Choose(FileColumn.Size, Opl));
        Assert.Equal(new FolderSort(FileColumn.Changed, false), name.Choose(FileColumn.Changed, Place.Card(0)));
        Assert.Equal(new FolderSort(FileColumn.Changed, false), name.Choose(FileColumn.Changed, null));
    }

    // The stick tells no dates: by name there, and by Changed again in the next place.
    [Fact]
    public void ByChangedTheSticksFoldersAreByNameAndTheOthersStay()
    {
        var changed = new FolderSort(FileColumn.Changed, true);
        FolderRead In(Place place) => Folder(place, string.Empty, File("b", modified: Day.AddDays(1)), File("a", modified: Day));
        FolderPane Pane(Place place) => FolderPane.Of(In(place), Places(), Context(), new FolderKnown { Sort = changed });

        Assert.Equal((FolderSort.First, "a"), (Pane(Place.Stick).Sort, Pane(Place.Stick).Rows[0].Name));
        Assert.Equal((changed, "b"), (Pane(Opl).Sort, Pane(Opl).Rows[0].Name));
        Assert.Equal([true, false], Items(Pane(Place.Stick)).Select(item => item.Checked));
        Assert.Equal([false, false, true], Items(Pane(Opl)).Select(item => item.Checked));

        // Name is what the stick's folder is sorted by, so choosing it turns it; Changed does nothing there.
        Assert.Equal(new FolderSort(FileColumn.Name, true), changed.Choose(FileColumn.Name, Place.Stick));
        Assert.Equal(new FolderSort(FileColumn.Name, false), changed.Choose(FileColumn.Name, Opl));
        Assert.Equal(changed, changed.Choose(FileColumn.Changed, Place.Stick));
        Assert.Equal(new FolderSort(FileColumn.Size, true), new FolderSort(FileColumn.Size, true).In(Place.Stick));
    }

    private static IEnumerable<FileCommandState> Items(FolderPane pane) => pane.Select([], busy: false).AreaMenu.Skip(3);

    [Theory]
    [InlineData(FileColumn.Name, false, "Sort by _name \u00B7 A to Z", "Choose it again for Z to A.")]
    [InlineData(FileColumn.Name, true, "Sort by _name \u00B7 Z to A", "Choose it again for A to Z.")]
    [InlineData(FileColumn.Size, false, "Sort by _size \u00B7 Smallest first", "Choose it again for largest first.")]
    [InlineData(FileColumn.Size, true, "Sort by _size \u00B7 Largest first", "Choose it again for smallest first.")]
    [InlineData(FileColumn.Changed, false, "Sort by _changed \u00B7 Oldest first", "Choose it again for newest first.")]
    [InlineData(FileColumn.Changed, true, "Sort by _changed \u00B7 Newest first", "Choose it again for oldest first.")]
    public void TheSortsItemTellsItsOrderAndWhatChoosingItAgainDoes(FileColumn by, bool descending, string label, string tip)
    {
        var items = Items(FolderPane.Of(Folder(Opl, "X"), Places(), Context(), new FolderKnown { Sort = new(by, descending) })).ToList();

        Assert.Equal((label, tip), Assert.Single(items, item => item.Checked) is var item ? (item.Label, item.Tip) : default);
        Assert.All(items.Where(each => !each.Checked), each => Assert.Null(each.Tip));
        Assert.Equal(3, items.Count);
    }
}
