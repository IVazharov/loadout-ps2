using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The Memory cards tab's card list: which groups show when, their headings and tooltips, the
/// items' texts in each state, the order inside OPL's groups, folding, and which card is selected.
/// </summary>
public sealed class CardListTests
{
    private static readonly DiscId Kh2 = DiscId.TryParse("SLUS-21005", out var kh2) ? kh2 : throw new InvalidOperationException();

    private static readonly DiscId Ffx = DiscId.TryParse("SLUS-20312", out var ffx) ? ffx : throw new InvalidOperationException();

    private static readonly DateTimeOffset Older = new(new DateTime(2026, 11, 2, 10, 11, 0, DateTimeKind.Local));

    private static readonly DateTimeOffset Newer = new(new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Local));

    private static readonly Pcsx2Card Mcd001 = new(@"C:\PCSX2\memcards\Mcd001.ps2", false, "Mcd001", "Slot 1");

    private static readonly Pcsx2Card Mcd002 = new(@"C:\PCSX2\memcards\Mcd002", true, "Mcd002", "Folder card · slot 2");

    [Fact]
    public void NotConnectedWithNothingOnThisPcListsThePs2AndOnThisPc()
    {
        var groups = CardList.Build(new CardListInput { BackedUpSaves = 0, OplCards = [new OplCardShown("SLUS_210.05_0", 8 << 20, null)] });

        Assert.Equal([CardList.Ps2Group, CardList.PcGroup], groups.Select(group => group.Key));
        Assert.Equal(["ON THE PS2", "ON THIS PC"], groups.Select(group => group.Heading));
        Assert.All(groups, group => Assert.False(group.Folds));
        Assert.Equal([(CardList.ThePs2Key, CardItemKind.ThePs2, "The PS2", "Not connected")], Items(groups[0]));
        Assert.Equal([(CardList.BackupsKey, CardItemKind.Backups, "Backups on this PC", "None yet")], Items(groups[1]));
    }

    [Theory]
    [InlineData(Ps2Shown.NotConnected, "Not connected")]
    [InlineData(Ps2Shown.Unreachable, "Couldn't be reached")]
    [InlineData(Ps2Shown.Silent, "Doesn't answer")]
    [InlineData(Ps2Shown.NeedsNewerBay, "Needs a newer Loadout Bay")]
    public void ThePs2WithNoReadShownSaysWhy(Ps2Shown ps2, string detail)
    {
        var item = Assert.Single(CardList.Build(new CardListInput { Ps2 = ps2, BackedUpSaves = 0 })[0].Items);

        Assert.Equal(("The PS2", detail), (item.Name, item.Detail));

        // While a game installs on it, whatever the page couldn't read before: never that it isn't connected.
        var installing = Assert.Single(CardList.Build(new CardListInput { Ps2 = ps2, Installing = true, BackedUpSaves = 0 })[0].Items);
        Assert.Equal(("The PS2", "Installing a game"), (installing.Name, installing.Detail));
        var changing = Assert.Single(CardList.Build(new CardListInput { Ps2 = ps2, ChangesOpl = true, BackedUpSaves = 0 })[0].Items);
        Assert.Equal(("The PS2", "Changing OPL's partition"), (changing.Name, changing.Detail));

        // Nor on the way to another PS2, which says so.
        var going = Assert.Single(CardList.Build(new CardListInput { Ps2 = ps2, Going = "Going to Bedroom…", BackedUpSaves = 0 })[0].Items);
        Assert.Equal(("The PS2", "Going to Bedroom…"), (going.Name, going.Detail));
    }

    [Fact]
    public void ConnectedListsBothSlotsEvenAnEmptyOne()
    {
        var groups = CardList.Build(new CardListInput { Ps2 = Ps2Shown.Read, Slots = [Ready(3_412), Card(CardState.NoCard)], BackedUpSaves = 34 });

        Assert.Equal(
            [(CardList.SlotKey(0), CardItemKind.MemoryCard, "Memory card 1", "3.3 MB free"), (CardList.SlotKey(1), CardItemKind.MemoryCard, "Memory card 2", "No card")],
            Items(groups[0]));
        Assert.Equal("34 saves", groups[^1].Items[0].Detail);
    }

    [Fact]
    public void TheCardAJobChangesSaysHowFarItIsInPlaceOfItsDetail()
    {
        // M22: the target's detail updates as the job goes, by its rail line; the other cards as they are.
        var input = new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            Slots = [Ready(3_412), Ready(6_100)],
            BackedUpSaves = 34,
            Job = (CardList.SlotKey(1), "Copying 2 of 5"),
        };
        var groups = CardList.Build(input);
        Assert.Equal(
            [("Memory card 1", "3.3 MB free", false), ("Memory card 2", "Copying 2 of 5", true)],
            groups[0].Items.Select(item => (item.Name, item.Detail, item.IsReading)));
        Assert.Equal("34 saves", groups[^1].Items[0].Detail);

        // Backups on this PC while a job backs up to it; once it is done, as read.
        Assert.Equal("Backing up 1 of 2", CardList.Build(input with { Job = (CardList.BackupsKey, "Backing up 1 of 2") })[^1].Items[0].Detail);
        Assert.Equal("6 MB free", CardList.Build(input with { Job = null })[0].Items[1].Detail);
    }

    [Fact]
    public void EachSlotStateHasItsWords()
    {
        Assert.Equal(("Not formatted", false, false), Slot(Card(CardState.NotFormatted)));
        Assert.Equal(("A PlayStation card", false, false), Slot(Card(CardState.PlayStation)));
        Assert.Equal(("Can't be read", false, false), Slot(Card(CardState.CantRead)));
        Assert.Equal(("Reading…", false, true), Slot(null));

        // Below 100 KB in AppWarn, "Full" at 0.
        Assert.Equal(("100 KB free", false, false), Slot(Ready(100)));
        Assert.Equal(("99 KB free", true, false), Slot(Ready(99)));
        Assert.Equal(("Full", true, false), Slot(Ready(0)));

        // A card only read (a multi-install while its gate is shut) says so; one whose room CARD_INFO didn't give counts its saves.
        Assert.Equal(("3.3 MB free · only read", false, false), Slot(Ready(3_412) with { ReadOnlyReason = CardTexts.MultiInstall }));
        Assert.Equal(("2 saves", false, false), Slot(Ready(null, saves: 2)));
    }

    [Fact]
    public void OplsCardsShowOnlyWithARead()
    {
        var cards = new[] { new OplCardShown("SLUS_210.05_0", 8 << 20, null) };

        Assert.DoesNotContain(CardList.Build(new CardListInput { Ps2 = Ps2Shown.NeedsNewerBay, OplCards = cards }), group => group.Key == CardList.OplGroup);
        Assert.DoesNotContain(CardList.Build(new CardListInput { Ps2 = Ps2Shown.Read, OplCards = [] }), group => group.Key == CardList.OplGroup);
        var group = CardList.Build(new CardListInput { Ps2 = Ps2Shown.Read, OplCards = cards })[1];
        Assert.Equal((CardList.OplGroup, "OPL'S GAME CARDS · 1", "The memory card OPL gives each game, on the PS2's hard disk.", true), (group.Key, group.Heading, group.Tip, group.Folds));
    }

    [Fact]
    public void OplsCardsAreNamedByTheInstalledGamesOrTheirDiscsAndSortedByName()
    {
        var input = new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            OplCards =
            [
                new OplCardShown("SLUS_210.05_0", 8 << 20, null),
                new OplCardShown("SLUS_203.12_0", 8 << 20, Ready(7_910)),
                new OplCardShown("SLUS_203.12_1", 16 << 20, Card(CardState.CantRead)),
                new OplCardShown("Mine", 8 << 20, null, Missing: true),
            ],
            Games = [new CardGame(Kh2, "Kingdom Hearts II", null)],
            TitleOf = id => id == Ffx ? "Final Fantasy X" : null,
        };

        var group = CardList.Build(input)[1];

        Assert.Equal(
            [
                (CardList.OplKey("SLUS_203.12_0"), CardItemKind.OplOnHdd, "Final Fantasy X", "7.7 MB free"),
                (CardList.OplKey("SLUS_203.12_1"), CardItemKind.OplOnHdd, "Final Fantasy X (slot 2)", "Can't be read"),
                (CardList.OplKey("SLUS_210.05_0"), CardItemKind.OplOnHdd, "Kingdom Hearts II", "8 MB"),
                (CardList.OplKey("Mine"), CardItemKind.OplOnHdd, "Mine", "A change didn't finish"),
            ],
            Items(group));
        Assert.Equal([false, false, false, true], group.Items.Select(item => item.IsWarn));
        Assert.Equal("OPL'S GAME CARDS · 4", group.Heading);

        // Before the installed games are read, the titles Loadout knows by the disc IDs name them, and the order follows.
        var titled = CardList.Build(input with { Games = [], TitleOf = id => id == Kh2 ? "A Kingdom" : null })[1];
        Assert.Equal(["A Kingdom", "Mine", "SLUS_203.12_0", "SLUS_203.12_1"], titled.Items.Select(item => item.Name));
    }

    [Fact]
    public void ASharedCardSaysWhichGamesUseIt()
    {
        var input = new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            OplCards = [new OplCardShown("SLUS_210.05_0", 8 << 20, Ready(50))],
            Games = [new CardGame(Kh2, "Kingdom Hearts II", "SLUS_210.05_0"), new CardGame(Ffx, "Final Fantasy X", "SLUS_210.05_0")],
        };

        var item = Assert.Single(CardList.Build(input)[1].Items);

        Assert.Equal(("Final Fantasy X (2 games)", "SLUS_210.05_0.bin\nFinal Fantasy X and Kingdom Hearts II use it.", true), (item.Name, item.Tip, item.IsWarn));
    }

    // The detail says what is on a card no game uses, not its room, so the cards that can go show at a glance;
    // muted, never amber; and the tooltip says what would make use of it again, so none is deleted in haste.
    [Fact]
    public void ACardNoGameUsesSaysSoWithWhatIsOnIt()
    {
        var empty = Ready(8_000);
        var holdsFile = empty with { Facts = new CardFacts(CardKind.OplOnHdd, null, new Dictionary<string, IReadOnlyList<string>>(), ["notes.txt"], [], [], [], false) };
        var input = new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            OplCards =
            [
                new OplCardShown("SLUS_210.05_0", 8 << 20, Ready(50, 3)),
                new OplCardShown("SLUS_203.12_0", 8 << 20, Ready(50, 3)),
                new OplCardShown("SLUS_203.12_1", 8 << 20, Ready(7_000, 1) with { ReadOnlyReason = CardTexts.FilesDontAddUp }),
                new OplCardShown("SLUS_200.01_0", 8 << 20, empty),
                new OplCardShown("SLUS_200.02_0", 8 << 20, holdsFile),
                new OplCardShown("SLUS_200.03_0", 16 << 20, null),
                new OplCardShown("SLUS_200.04_0", 8 << 20, Card(CardState.CantRead)),
                new OplCardShown("SLUS_200.05_0", 0, null, Missing: true),
                new OplCardShown("SLUS_200.06_0", 8 << 20, Ready(7_000, 2)),
            ],
            Games = [new CardGame(Kh2, "Kingdom Hearts II", "SLUS_210.05_0"), new CardGame(Ffx, "Final Fantasy X", null)],
            GamesUnread = [],
        };
        Dictionary<string, CardListItem> Built(CardListInput from) => CardList.Build(from)[1].Items.ToDictionary(item => item.Key["opl|".Length..]);

        var items = Built(input);

        Assert.Equal(
            ["50 KB free", "3 saves · no game uses it", "1 save · no game uses it", "Empty · no game uses it", "No saves · no game uses it", "16 MB · no game uses it", "Can't be read · no game uses it", "A change didn't finish", "2 saves · no game uses it"],
            input.OplCards.Select(card => items[card.Name].Detail));
        Assert.Equal([true, false, false, false, false, false, false, true, false], input.OplCards.Select(card => items[card.Name].IsWarn));
        Assert.Equal("SLUS_210.05_0.bin", items["SLUS_210.05_0"].Tip);
        Assert.Equal("SLUS_203.12_0.bin\nFinal Fantasy X is installed, but OPL isn't set to use this card.", items["SLUS_203.12_0"].Tip);
        Assert.Equal("SLUS_203.12_1.bin\nFinal Fantasy X is installed, but OPL isn't set to use this card.", items["SLUS_203.12_1"].Tip);
        Assert.Equal("SLUS_200.06_0.bin\nNo installed game uses this card. Install the game again with a memory card, and it finds these saves.", items["SLUS_200.06_0"].Tip);
        Assert.Equal("SLUS_200.01_0.bin\nNo installed game uses this card.", items["SLUS_200.01_0"].Tip);
        Assert.Equal("SLUS_200.05_0.bin", items["SLUS_200.05_0"].Tip);

        // Before the games are read, and while one game's settings couldn't be read, none is called unused.
        foreach (var unknown in new[] { input with { GamesUnread = null }, input with { GamesUnread = ["Jak 3"] } })
        {
            items = Built(unknown);
            Assert.Equal("50 KB free", items["SLUS_203.12_0"].Detail);
            Assert.True(items["SLUS_203.12_0"].IsWarn);
            Assert.All(items.Values, item => Assert.DoesNotContain("no game uses it", item.Detail + item.Tip, StringComparison.Ordinal));
        }

        // A card a game's settings name in slot 2 is used.
        items = Built(input with { Games = [new CardGame(Kh2, "Kingdom Hearts II", "SLUS_210.05_0") { NamedCard2 = "SLUS_203.12_1" }] });
        Assert.Equal(("6.8 MB free · only read", "SLUS_203.12_1.bin"), (items["SLUS_203.12_1"].Detail, items["SLUS_203.12_1"].Tip));
    }

    // A card whose check fails may hold saves that it doesn't list, so nothing is said of what is on it: its size, as before it is read.
    [Fact]
    public void ADamagedCardThatListsNothingIsNeverCalledEmpty()
    {
        var input = new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            OplCards =
            [
                new OplCardShown("SLUS_200.01_0", 8 << 20, Ready(8_000) with { Problem = "A write to the card was cut short.", ReadOnlyReason = "why" }),
                new OplCardShown("SLUS_200.02_0", 8 << 20, Ready(8_000, 2) with { Problem = "A write to the card was cut short.", ReadOnlyReason = "why" }),
            ],
            Games = [],
            GamesUnread = [],
        };

        Assert.Equal(["8 MB · no game uses it", "2 saves · no game uses it"], CardList.Build(input)[1].Items.OrderBy(item => item.Key).Select(item => item.Detail));

        // One a game uses gives no free figure either, as its heading doesn't.
        var used = CardList.Build(input with { Games = [new CardGame(Kh2, "Kingdom Hearts II", "SLUS_200.01_0")] })[1].Items.Single(item => item.Key == CardList.OplKey("SLUS_200.01_0"));
        Assert.Equal("8 MB · only read", used.Detail);
    }

    // "Open Memory cards" selects the first card of the list that no game uses, once that is known.
    [Fact]
    public void TheFirstCardNoGameUsesIsFoundOnceTheGamesAreKnown()
    {
        var input = new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            OplCards = [new OplCardShown("SLUS_200.02_0", 8 << 20, null), new OplCardShown("SLUS_200.01_0", 8 << 20, null, Missing: true), new OplCardShown("SLUS_200.03_0", 8 << 20, null), new OplCardShown("SLUS_210.05_0", 8 << 20, null)],
            Games = [new CardGame(Kh2, "Kingdom Hearts II", "SLUS_210.05_0")],
            GamesUnread = [],
            TitleOf = disc => disc.Canonical == "SLUS-20003" ? "A first one" : null,
        };
        (bool, string?) First(CardListInput from) => CardList.FirstUnused(from, CardList.Build(from));

        // In the list's order, not the PS2's; also while the group is folded; never one only a change that didn't finish lists.
        Assert.Equal((true, CardList.OplKey("SLUS_200.03_0")), First(input));
        Assert.Equal((true, CardList.OplKey("SLUS_200.03_0")), First(input with { Folded = new HashSet<string> { CardList.OplGroup } }));
        Assert.Equal((true, CardList.OplKey("SLUS_200.02_0")), First(input with { OplCards = [.. input.OplCards.Take(2)] }));

        // Every card used, or none there: the tab as it is. One game's settings not read: none can be called unused.
        Assert.Equal((true, null), First(input with { OplCards = [input.OplCards[3]] }));
        Assert.Equal((true, null), First(input with { OplCards = [] }));
        Assert.Equal((true, null), First(input with { GamesUnread = ["Jak 3"] }));

        // Not known before the PS2 and its games are read.
        Assert.Equal((false, null), First(input with { GamesUnread = null }));
        Assert.Equal((false, null), First(input with { Ps2 = Ps2Shown.NotConnected }));
    }

    [Fact]
    public void AWholeCardBackupNamesItsPs2WhereLoadoutKnowsSeveral()
    {
        WholeCardRecord Backup(string file, CardSource source, int saves = 12) => new(file, "Memory card 1", Newer, saves, WholeCardReason.Asked, source, null);
        var mine = Backup(@"C:\a.ps2", CardSource.OfSlot("c0ffee", 0));
        var input = new CardListInput
        {
            BackedUpSaves = 0,
            WholeCards = [mine, Backup(@"C:\b.ps2", CardSource.OfSlot("beef", 0), saves: 0) with { Unlisted = true }, Backup(@"C:\c.ps2", CardSource.Unknown)],
            Several = new SeveralPs2s(key => key == "c0ffee" ? "Living room" : "Bedroom"),
        };

        Assert.Equal(["Whole card · Living room · 12 saves", "Whole card · Bedroom", "Whole card · 12 saves"], CardList.Build(input)[^1].Items.OrderBy(item => item.Key).Select(item => item.Detail));

        var pane = new CardPaneInput { Kind = CardItemKind.WholeCard, Name = "Memory card 1, 27 Nov 2026", WholeCard = mine };
        Assert.StartsWith("A backup of the whole card from Living room, made ", CardPane.Of(pane with { Several = input.Several }).Line, StringComparison.Ordinal);
        Assert.StartsWith("A backup of the whole card, made ", CardPane.Of(pane).Line, StringComparison.Ordinal);
    }

    // Such a card's whole-card backup may be the only copy of its saves, so it is never said to hold none.
    [Fact]
    public void ABackupOfADamagedCardThatListsNothingHasNoCount()
    {
        WholeCardRecord Backup(string file, int saves, bool unlisted) => new(file, "Bionicle", Newer, saves, WholeCardReason.BeforeDelete, CardSource.Unknown, null) { Unlisted = unlisted };
        var input = new CardListInput { BackedUpSaves = 0, WholeCards = [Backup(@"C:\a.ps2", 0, true), Backup(@"C:\b.ps2", 0, false), Backup(@"C:\c.ps2", 2, false)] };

        Assert.Equal(["Whole card", "Whole card · 0 saves", "Whole card · 2 saves"], CardList.Build(input)[^1].Items.OrderBy(item => item.Key).Select(item => item.Detail));
    }

    // A group's card (OPL's shared cards) no game's settings name isn't said to be used by the group's games in the same breath.
    [Fact]
    public void AGroupsCardNoGameUsesNamesNoneThatDoes()
    {
        Assert.True(DiscId.TryParse("SCUS-97199", out var ratchet));
        Assert.True(DiscId.TryParse("SCUS-97268", out var commando));
        var input = new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            OplCards = [new OplCardShown("XEBP_100.02_0", 8 << 20, Ready(8_000, 2))],
            Games = [new CardGame(ratchet, "Ratchet & Clank", null), new CardGame(commando, "Ratchet & Clank: Going Commando", null)],
            GamesUnread = [],
        };

        var item = Assert.Single(CardList.Build(input)[1].Items);

        Assert.Equal("2 saves · no game uses it", item.Detail);
        Assert.Equal("XEBP_100.02_0.bin\nRatchet & Clank is installed, but OPL isn't set to use this card. Give memory cards… on Installed Games gives it back.", item.Tip);
    }

    [Fact]
    public void TwoCardsOfOneNameAddTheirRegionInTheList()
    {
        var input = new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            OplCards = [new OplCardShown("SLUS_207.45_0", 8 << 20, null), new OplCardShown("SLES_523.18_0", 8 << 20, null), new OplCardShown("SLUS_210.05_0", 8 << 20, null)],
            TitleOf = id => id == Kh2 ? "Kingdom Hearts II" : "Bionicle",
        };

        Assert.Equal(["Bionicle (America)", "Bionicle (Europe)", "Kingdom Hearts II"], CardList.Build(input)[1].Items.Select(item => item.Name));
    }

    [Fact]
    public void ADrivesGroupShowsOnlyWithCardsNamedByItsOwnGames()
    {
        var input = new CardListInput
        {
            BackedUpSaves = 0,
            Drives =
            [
                new DriveShown("volume:1", "X:", "USBSTICK", [new OplCardShown("SLUS_210.05_0", 8 << 20, Ready(8_000)), new OplCardShown("SLUS_203.12_0", 8 << 20, null)], [new CardGame(Kh2, "Kingdom Hearts II", null)]),
                new DriveShown("volume:2", "Y:", "SD card", [], []),
            ],
        };

        var groups = CardList.Build(input);

        Assert.Equal([CardList.Ps2Group, CardList.DriveGroup("volume:1"), CardList.PcGroup], groups.Select(group => group.Key));
        var drive = groups[1];
        Assert.Equal(("OPL'S GAME CARDS ON X: (USBSTICK)", "The memory cards OPL and NHDDL give the games on this drive, plugged into this PC.", true), (drive.Heading, drive.Tip, drive.Folds));
        Assert.Equal(
            [
                (CardList.DriveCardKey("volume:1", "SLUS_210.05_0"), CardItemKind.OplOnDrive, "Kingdom Hearts II", "7.8 MB free"),
                (CardList.DriveCardKey("volume:1", "SLUS_203.12_0"), CardItemKind.OplOnDrive, "SLUS_203.12_0", "8 MB"),
            ],
            Items(drive));

        // An OPL card's detail is its state alone, short, its file in its tooltip.
        Assert.Equal(["SLUS_210.05_0.bin", "SLUS_203.12_0.bin"], drive.Items.Select(item => item.Tip));
    }

    [Fact]
    public void ACardThatIsAFileOrFolderOnThisPcHasItsFullPathInItsTooltip()
    {
        // The path a line of its own under what the tooltip says already, for PCSX2's cards, OPL's cards on a
        // drive and the whole-card backups; never for a card on the PS2, nor a drive's card whose file isn't there.
        var whole = new WholeCardRecord(@"C:\Saves\Whole cards\Memory card 1 · 2026-11-02 10.11.ps2", "Memory card 1", Older, 1, WholeCardReason.Asked, CardSource.OfSlot("c0ffee", 0), null);
        CardGame[] shared = [new(Kh2, "Kingdom Hearts II", "SLUS_210.05_0"), new(Ffx, "Final Fantasy X", "SLUS_210.05_0")];
        var groups = CardList.Build(new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            Slots = [Ready(3_412), Card(CardState.NoCard)],
            OplCards = [new OplCardShown("SLUS_210.05_0", 8 << 20, Ready(8_000))],
            Games = shared,
            Drives =
            [
                new DriveShown("volume:1", "X:", "USBSTICK", [new OplCardShown("SLUS_210.05_0", 8 << 20, null), new OplCardShown("SLUS_999.99_0", 0, null, Missing: true)], shared) { Root = @"X:\" },
            ],
            Pcsx2 = [new Pcsx2Shown(Mcd001, Ready(7_422), false), new Pcsx2Shown(Mcd002, null, true)],
            WholeCards = [whole],
            BackedUpSaves = 1,
        });
        var items = groups.SelectMany(group => group.Items).ToDictionary(item => item.Key);

        const string OnDrive = @"X:\VMC\SLUS_210.05_0.bin";
        Assert.Equal((OnDrive, "SLUS_210.05_0.bin\nFinal Fantasy X and Kingdom Hearts II use it.\n" + OnDrive), PathAndTip(CardList.DriveCardKey("volume:1", "SLUS_210.05_0")));
        Assert.Equal((Mcd001.Path, Mcd001.Path), PathAndTip(CardList.Pcsx2Key(Mcd001.Path)));
        Assert.Equal((Mcd002.Path, Mcd002.Path), PathAndTip(CardList.Pcsx2Key(Mcd002.Path)));
        Assert.Equal((whole.File, whole.File), PathAndTip(CardList.WholeCardKey(whole.File)));

        Assert.Equal((null, "SLUS_999.99_0.bin"), PathAndTip(CardList.DriveCardKey("volume:1", "SLUS_999.99_0")));
        Assert.Equal((null, "SLUS_210.05_0.bin\nFinal Fantasy X and Kingdom Hearts II use it."), PathAndTip(CardList.OplKey("SLUS_210.05_0")));
        Assert.Equal((null, null), PathAndTip(CardList.SlotKey(0)));
        Assert.Equal((null, null), PathAndTip(CardList.BackupsKey));

        (string? Path, string? Tip) PathAndTip(string key) => (items[key].Path, items[key].Tip);
    }

    [Fact]
    public void PcsxsCardsShowBySlotAndSayWhilePcsx2Runs()
    {
        var input = new CardListInput
        {
            BackedUpSaves = 0,
            Pcsx2 = [new Pcsx2Shown(Mcd001, Ready(7_422), false), new Pcsx2Shown(Mcd002, null, false)],
        };

        var group = CardList.Build(input)[1];

        Assert.Equal((CardList.Pcsx2Group, "PCSX2'S CARDS", (string?)null, false), (group.Key, group.Heading, group.Tip, group.Folds));
        Assert.Equal(
            [
                (CardList.Pcsx2Key(Mcd001.Path), CardItemKind.Pcsx2, "Mcd001", "Slot 1 · 7.2 MB free"),
                (CardList.Pcsx2Key(Mcd002.Path), CardItemKind.Pcsx2, "Mcd002", "Folder · slot 2"),
            ],
            Items(group));

        // While PCSX2 runs, its group's label says so once, never each row.
        var running = CardList.Build(input with { Pcsx2Running = true, Pcsx2 = [new Pcsx2Shown(Mcd001, Ready(7_422) with { ReadOnlyReason = CardTexts.Pcsx2Running }, false), new Pcsx2Shown(Mcd002, null, true)] })[1];
        Assert.Equal("PCSX2'S CARDS · PCSX2 IS RUNNING", running.Heading);
        Assert.Equal(["Slot 1 · 7.2 MB free", "Reading…"], running.Items.Select(item => item.Detail));
        Assert.Equal([false, true], running.Items.Select(item => item.IsReading));
        var damaged = CardList.Build(input with { Pcsx2 = [new Pcsx2Shown(Mcd001, Ready(7_422) with { ReadOnlyReason = CardTexts.FilesDontAddUp }, false)] })[1];
        Assert.Equal("Slot 1 · 7.2 MB free · only read", damaged.Items[0].Detail);
        Assert.DoesNotContain(CardList.Build(input with { Pcsx2 = [] }), other => other.Key == CardList.Pcsx2Group);

        // A folder card is read as a card file is, and one PCSX2 hasn't formatted yet says so.
        var folder = CardList.Build(input with { Pcsx2 = [new Pcsx2Shown(Mcd002, Ready(7_977), false), new Pcsx2Shown(Mcd002 with { Path = @"C:\PCSX2\memcards\Mcd003" }, new CardRead(CardState.NotFormatted, null, null, [], null, null, null), false)] })[1];
        Assert.Equal(["Folder · slot 2 · 7.8 MB free", "Not formatted · slot 2"], folder.Items.Select(item => item.Detail));

        // The state first and short (Top 3): a card not in a slot says no place, a folder card holding more than one game
        // sees says what it uses, one that can't be read says so first.
        var notInSlot = Mcd001 with { Path = @"C:\PCSX2\memcards\Spare.ps2", SlotText = "Not in a slot" };
        var bigFolder = Mcd002 with { Path = @"C:\PCSX2\memcards\Big", SlotText = "Folder card · not in a slot" };
        var shortened = CardList.Build(input with
        {
            Pcsx2 =
            [
                new Pcsx2Shown(notInSlot, Ready(7_962), false),
                new Pcsx2Shown(bigFolder, Ready(7_000) with { OnThisPcKb = 10_836 }, false),
                new Pcsx2Shown(notInSlot with { Path = @"C:\PCSX2\memcards\New.ps2" }, new CardRead(CardState.NotFormatted, null, null, [], null, null, null), false),
                new Pcsx2Shown(Mcd001, new CardRead(CardState.CantRead, null, null, [], null, null, "It isn't a memory card."), false),
            ],
        })[1];
        Assert.Equal(["7.8 MB free", "Folder · 11 MB used", "Not formatted", "Can't be read · slot 1"], shortened.Items.Select(item => item.Detail));

        // G1: a read PCSX2 was writing as Loadout read it, and G15: a card file of erased bytes.
        var unread = new CardRead(CardState.CantRead, null, null, [], null, CardTexts.Pcsx2Running, CardTexts.Pcsx2WritingIt) { ForNow = true };
        var erased = new CardRead(CardState.NotFormatted, null, null, [], null, CardTexts.Pcsx2Running, null);
        var now = CardList.Build(input with { Pcsx2Running = true, Pcsx2 = [new Pcsx2Shown(Mcd001, unread, false), new Pcsx2Shown(Mcd001 with { Path = @"C:\PCSX2\memcards\Mcd003.ps2" }, erased, false)] })[1];
        Assert.Equal(["Slot 1 · PCSX2 is using it", "Not formatted · slot 1"], now.Items.Select(item => item.Detail));

        // A folder card in its slot that PCSX2 holds while it runs says so once.
        var held = new CardRead(CardState.CantRead, null, null, [], null, CardTexts.Pcsx2Running, CardTexts.Pcsx2UsingCard) { InUse = true };
        var using2 = CardList.Build(input with { Pcsx2Running = true, Pcsx2 = [new Pcsx2Shown(Mcd002, held, false)] })[1];
        Assert.Equal(("Slot 2 · PCSX2 is using it", false), (using2.Items[0].Detail, using2.Items[0].IsWarn));
    }

    [Fact]
    public void AnOplCardKeepsItsRegionInTheListWhileItsConnectLasts()
    {
        var input = new CardListInput { Ps2 = Ps2Shown.Read, OplCards = [new OplCardShown("SLES_523.18_0", 8 << 20, null)], TitleOf = _ => "Bionicle" };
        string Name(CardListInput from) => Assert.Single(CardList.Build(from)[1].Items).Name;

        Assert.Equal("Bionicle", Name(input));
        Assert.Equal("Bionicle (Europe)", Name(input with { Apart = new Dictionary<string, string> { ["SLES_523.18_0"] = "Europe" } }));
    }

    // Two backups of one day are told by their time, which was cut at the list's usual width: the year goes where
    // the neighbours allow it, and the day and time are the row's end, which is never cut.
    [Fact]
    public void AWholeCardBackupsTimeIsNeverCut()
    {
        static DateTimeOffset At(int year, int day, int hour, int second = 0) => new(new DateTime(year, 12, day, hour, 39, second, DateTimeKind.Local));
        static WholeCardRecord Backup(string name, DateTimeOffset made, string file) => new(@"C:\w\" + file + ".ps2", name, made, 1, WholeCardReason.Asked, CardSource.Unknown, null);
        (string Name, string Ending)[] Rows(params WholeCardRecord[] cards) =>
            [.. CardList.Build(new CardListInput { BackedUpSaves = 0, WholeCards = cards })[^1].Items.OrderBy(item => item.Key).Select(item => (item.Name, item.Ending))];

        Assert.Equal(
            [("Kingdom Hearts II, 17 Dec, 18:39", ", 17 Dec, 18:39"), ("Kingdom Hearts II, 17 Dec, 19:39", ", 17 Dec, 19:39"), ("Bully, 17 Dec 2026", ", 17 Dec 2026")],
            Rows(Backup("Kingdom Hearts II", At(2026, 17, 18), "a"), Backup("Kingdom Hearts II", At(2026, 17, 19), "b"), Backup("Bully", At(2026, 17, 19), "c")));

        // Another year's backup of the same card beside them: the year stays.
        Assert.Equal(
            ["Bully, 17 Dec 2026, 18:39", "Bully, 17 Dec 2026, 19:39", "Bully, 17 Dec 2025"],
            Rows(Backup("Bully", At(2026, 17, 18), "a"), Backup("Bully", At(2026, 17, 19), "b"), Backup("Bully", At(2025, 17, 19), "c")).Select(row => row.Name));
        Assert.Equal(
            [("Bully, 17 Dec, 18:39:00", ", 17 Dec, 18:39:00"), ("Bully, 17 Dec, 18:39:05", ", 17 Dec, 18:39:05"), ("Bully, 17 Dec, 18:39:05 (2)", ", 17 Dec, 18:39:05 (2)")],
            Rows(Backup("Bully", At(2026, 17, 18), "a"), Backup("Bully", At(2026, 17, 18, 5), "b"), Backup("Bully", At(2026, 17, 18, 5), "c")));
    }

    [Fact]
    public void TwoWholeCardBackupsNeverShareATitle()
    {
        // G11: by the day alone, then with the time, then to the second, then counted.
        var source = CardSource.OfSlot("c0ffee", 1);
        var day = new DateTimeOffset(2026, 12, 11, 15, 24, 7, TimeSpan.Zero);
        WholeCardRecord Backup(string name, DateTimeOffset made, string file) => new(@"C:\Saves\Whole cards\" + file + ".ps2", name, made, 7, WholeCardReason.Asked, source, null);
        var input = new CardListInput
        {
            BackedUpSaves = 0,
            WholeCards =
            [
                Backup("Memory card 2", day, "a"),
                Backup("Memory card 2", day.AddMinutes(39), "b"),
                Backup("Memory card 2", day.AddMinutes(40).AddSeconds(20), "c"),
                Backup("Memory card 2", day.AddMinutes(40).AddSeconds(20), "d"),
                Backup("Memory card 1", day, "e"),
                Backup("Memory card 2", day.AddDays(-1), "f"),
            ],
        };

        var titles = CardList.Build(input)[^1].Items.ToDictionary(item => item.Key, item => item.Name);

        string Local(DateTimeOffset time, string format) => time.ToLocalTime().ToString(format, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("Memory card 2, " + Local(day, "d MMM, HH:mm"), titles[CardList.WholeCardKey(input.WholeCards[0].File)]);
        Assert.Equal("Memory card 2, " + Local(day.AddMinutes(39), "d MMM, HH:mm"), titles[CardList.WholeCardKey(input.WholeCards[1].File)]);
        Assert.Equal("Memory card 2, " + Local(day.AddMinutes(40).AddSeconds(20), "d MMM, HH:mm:ss"), titles[CardList.WholeCardKey(input.WholeCards[2].File)]);
        Assert.Equal("Memory card 2, " + Local(day.AddMinutes(40).AddSeconds(20), "d MMM, HH:mm:ss") + " (2)", titles[CardList.WholeCardKey(input.WholeCards[3].File)]);
        Assert.Equal("Memory card 1, " + Local(day, "d MMM yyyy"), titles[CardList.WholeCardKey(input.WholeCards[4].File)]);
        Assert.Equal("Memory card 2, " + Local(day.AddDays(-1), "d MMM yyyy"), titles[CardList.WholeCardKey(input.WholeCards[5].File)]);
        Assert.Equal(titles.Count, titles.Values.Distinct().Count());
    }

    [Fact]
    public void OnThisPcListsTheBackupsThenItsWholeCardsGroupFoldedNewestFirst()
    {
        var source = CardSource.OfSlot("c0ffee", 0);
        var input = new CardListInput
        {
            BackedUpSaves = 1,
            WholeCards =
            [
                new WholeCardRecord(@"C:\Saves\Whole cards\Memory card 1 · 2026-11-02 10.11.ps2", "Memory card 1", Older, 1, WholeCardReason.Asked, source, null),
                new WholeCardRecord(@"C:\Saves\Whole cards\OPL SLUS_210.05_0 · 2026-11-27 14.05.ps2", "Kingdom Hearts II", Newer, 12, WholeCardReason.BeforeFormat, source, null),
            ],
        };

        var groups = CardList.Build(input);

        // ON THIS PC holds Backups on this PC, counting the whole cards too; the whole cards are a group of
        // their own after it, "WHOLE-CARD BACKUPS · 2", folding and folded until it is opened, newest first.
        Assert.Equal([(CardList.BackupsKey, CardItemKind.Backups, "Backups on this PC", "1 save · 2 whole cards")], Items(groups[^2]));
        var whole = groups[^1];
        Assert.Equal((CardList.WholeCardsGroup, "WHOLE-CARD BACKUPS · 2", true, true), (whole.Key, whole.Heading, whole.Folds, whole.IsFolded));
        Assert.Equal(
            [
                (CardList.WholeCardKey(input.WholeCards[1].File), CardItemKind.WholeCard, "Kingdom Hearts II, 27 Nov 2026", "Whole card · 12 saves"),
                (CardList.WholeCardKey(input.WholeCards[0].File), CardItemKind.WholeCard, "Memory card 1, 2 Nov 2026", "Whole card · 1 save"),
            ],
            Items(whole));

        // Opened, its key is kept; only whole cards, and none: no group.
        Assert.True(CardList.FoldsByDefault(CardList.WholeCardsGroup));
        Assert.False(CardList.FoldsByDefault(CardList.OplGroup));
        Assert.False(CardList.Build(input with { Folded = new HashSet<string>([CardList.WholeCardsGroup]) })[^1].IsFolded);
        Assert.Equal("1 whole card", CardList.Build(input with { BackedUpSaves = 0, WholeCards = [input.WholeCards[0]] })[^2].Items[0].Detail);
        Assert.Equal(CardList.PcGroup, CardList.Build(input with { WholeCards = [] })[^1].Key);

        // A raw file, whose saves can't be listed, gives no count.
        var raw = input.WholeCards[0] with { File = @"C:\Saves\Whole cards\raw.bin", Saves = 0 };
        Assert.Equal("Whole card", CardList.Build(input with { WholeCards = [raw] })[^1].Items[0].Detail);
        Assert.Equal("Whole card · 2 saves", CardList.Build(input with { WholeCards = [raw with { Saves = 2 }] })[^1].Items[0].Detail);

        // While it is read, and when the saves folder can't be opened (M20).
        var reading = CardList.Build(new CardListInput())[^1].Items[0];
        Assert.Equal(("Reading…", true), (reading.Detail, reading.IsReading));
        Assert.Equal("Can't be read", CardList.Build(new CardListInput { SavesFolderProblem = "Access is denied." })[^1].Items[0].Detail);
    }

    [Fact]
    public void OnlyOplsGroupsFoldAndAFoldedGroupKeepsItsItems()
    {
        var input = new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            BackedUpSaves = 0,
            OplCards = [new OplCardShown("SLUS_210.05_0", 8 << 20, null)],
            Drives = [new DriveShown("volume:1", "X:", "USBSTICK", [new OplCardShown("SLUS_210.05_0", 8 << 20, null)], [])],
            Folded = new HashSet<string>([CardList.OplGroup, CardList.DriveGroup("volume:1"), CardList.PcGroup, CardList.Ps2Group]),
        };

        var groups = CardList.Build(input);

        Assert.Equal([false, true, true, false], groups.Select(group => group.IsFolded));
        Assert.Equal([false, true, true, false], groups.Select(group => group.Folds));
        Assert.All(groups, group => Assert.NotEmpty(group.Items));
    }

    [Fact]
    public void TheFirstOpenPicksMemoryCard1ThenACardOnThisPcThenThePs2()
    {
        var connected = CardList.Build(new CardListInput { Ps2 = Ps2Shown.Read, BackedUpSaves = 0, Pcsx2 = [new Pcsx2Shown(Mcd001, null, true)] });
        var pcCard = CardList.Build(new CardListInput { BackedUpSaves = 3, Pcsx2 = [new Pcsx2Shown(Mcd001, null, true)] });
        var driveFirst = CardList.Build(new CardListInput
        {
            BackedUpSaves = 0,
            Drives = [new DriveShown("volume:1", "X:", "USBSTICK", [new OplCardShown("B", 8 << 20, null), new OplCardShown("A", 8 << 20, null)], [])],
            Pcsx2 = [new Pcsx2Shown(Mcd001, null, true)],
        });
        var nothing = CardList.Build(new CardListInput
        {
            BackedUpSaves = 3,
            WholeCards = [new WholeCardRecord(@"C:\w.ps2", "Memory card 1", Newer, 1, WholeCardReason.Asked, CardSource.Unknown, null)],
        });

        Assert.Equal(CardList.SlotKey(0), CardList.Pick(connected, null, []));
        Assert.Equal(CardList.Pcsx2Key(Mcd001.Path), CardList.Pick(pcCard, null, []));
        Assert.Equal(CardList.DriveCardKey("volume:1", "A"), CardList.Pick(driveFirst, null, []));
        Assert.Equal(CardList.ThePs2Key, CardList.Pick(nothing, null, []));
    }

    [Fact]
    public void TheSelectionIsKeptWhileItIsThereAndOtherwiseTheCardThatTookItsPlace()
    {
        var notConnected = CardList.Build(new CardListInput { BackedUpSaves = 0, Pcsx2 = [new Pcsx2Shown(Mcd001, null, true)] });
        var connected = CardList.Build(new CardListInput { Ps2 = Ps2Shown.Read, BackedUpSaves = 0, Pcsx2 = [new Pcsx2Shown(Mcd001, null, true)] });
        var twoDrives = CardList.Build(new CardListInput
        {
            BackedUpSaves = 0,
            Drives =
            [
                new DriveShown("volume:1", "X:", "USBSTICK", [new OplCardShown("A", 8 << 20, null), new OplCardShown("B", 8 << 20, null)], []),
                new DriveShown("volume:2", "Y:", "SD", [new OplCardShown("C", 8 << 20, null)], []),
            ],
        });
        var secondGone = CardList.Build(new CardListInput
        {
            BackedUpSaves = 0,
            Drives = [new DriveShown("volume:1", "X:", "USBSTICK", [new OplCardShown("A", 8 << 20, null)], []), new DriveShown("volume:2", "Y:", "SD", [new OplCardShown("C", 8 << 20, null)], [])],
        });
        var firstDriveGone = CardList.Build(new CardListInput { BackedUpSaves = 0, Drives = [new DriveShown("volume:2", "Y:", "SD", [new OplCardShown("C", 8 << 20, null)], [])] });

        // Kept for the session, through a read, while it is there.
        Assert.Equal(CardList.Pcsx2Key(Mcd001.Path), CardList.Pick(connected, CardList.Pcsx2Key(Mcd001.Path), notConnected));

        // "The PS2" gives way to memory card 1 once connected, and back.
        Assert.Equal(CardList.SlotKey(0), CardList.Pick(connected, CardList.ThePs2Key, notConnected));
        Assert.Equal(CardList.ThePs2Key, CardList.Pick(notConnected, CardList.SlotKey(1), connected));

        // A card gone from its group: the one now in its place there; a group gone (a drive taken out): the next card.
        Assert.Equal(CardList.DriveCardKey("volume:1", "A"), CardList.Pick(secondGone, CardList.DriveCardKey("volume:1", "B"), twoDrives));
        Assert.Equal(CardList.DriveCardKey("volume:2", "C"), CardList.Pick(firstDriveGone, CardList.DriveCardKey("volume:1", "A"), twoDrives));
        Assert.Equal(CardList.BackupsKey, CardList.Pick(CardList.Build(new CardListInput { BackedUpSaves = 0 }), CardList.DriveCardKey("volume:2", "C"), firstDriveGone));
    }

    [Fact]
    public void TheCardChosenComesBackOnceItIsListedAgain()
    {
        var connected = CardList.Build(new CardListInput { Ps2 = Ps2Shown.Read, BackedUpSaves = 0, Pcsx2 = [new Pcsx2Shown(Mcd001, null, false)] });
        var tooOld = CardList.Build(new CardListInput { Ps2 = Ps2Shown.NeedsNewerBay, BackedUpSaves = 0, Pcsx2 = [new Pcsx2Shown(Mcd001, null, false)] });
        var plugged = CardList.Build(new CardListInput
        {
            BackedUpSaves = 0,
            Drives = [new DriveShown("volume:1", "X:", "USBSTICK", [new OplCardShown("A", 8 << 20, null)], [])],
            Pcsx2 = [new Pcsx2Shown(Mcd001, null, false)],
        });
        var unplugged = CardList.Build(new CardListInput { BackedUpSaves = 0, Pcsx2 = [new Pcsx2Shown(Mcd001, null, false)] });
        var card = CardList.DriveCardKey("volume:1", "A");

        // Memory card 2 chosen; P7 shows "The PS2" in its place; the read after Update Loadout Bay brings memory card 2 back.
        var meanwhile = CardList.Pick(tooOld, CardList.SlotKey(1), CardList.SlotKey(1), connected);
        Assert.Equal(CardList.ThePs2Key, meanwhile);
        Assert.Equal(CardList.SlotKey(1), CardList.Pick(connected, CardList.SlotKey(1), meanwhile, tooOld));

        // A drive's card chosen; the drive taken out gives the next card; plugged in again, its card comes back.
        meanwhile = CardList.Pick(unplugged, card, card, plugged);
        Assert.Equal(CardList.Pcsx2Key(Mcd001.Path), meanwhile);
        Assert.Equal(card, CardList.Pick(plugged, card, meanwhile, unplugged));

        // Nothing chosen yet: the first open.
        Assert.Equal(CardList.SlotKey(0), CardList.Pick(connected, null, null, []));
    }

    [Fact]
    public void KeysTellTheCardsApart()
    {
        string[] keys =
        [
            CardList.ThePs2Key, CardList.BackupsKey, CardList.SlotKey(0), CardList.SlotKey(1), CardList.OplKey("A"), CardList.DriveCardKey("volume:1", "A"),
            CardList.DriveCardKey("volume:2", "A"), CardList.Pcsx2Key(@"C:\A"), CardList.WholeCardKey(@"C:\A"),
        ];
        string[] groups = [CardList.Ps2Group, CardList.OplGroup, CardList.DriveGroup("volume:1"), CardList.DriveGroup("volume:2"), CardList.Pcsx2Group, CardList.PcGroup];

        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(groups.Length, groups.Distinct(StringComparer.Ordinal).Count());
        Assert.Throws<ArgumentOutOfRangeException>(() => CardList.SlotKey(2));
    }

    [Fact]
    public void DrivesAndPcsx2sCardsAreToldAgainByTheirDriveAndPath()
    {
        var drive = new Drives.DriveTarget(@"X:\", "USBSTICK", "FAT32", 16L << 30, 8L << 30, 0x1A2B3C4D, Drives.DriveKind.Usb);

        Assert.Equal(
            new CardSource(CardSourceKind.OplOnDrive, drive.Key + "|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", "OPL's card for Kingdom Hearts II on USBSTICK (X:)"),
            CardSource.OfDrive(drive, "SLUS_210.05_0", "Kingdom Hearts II"));
        Assert.Equal(new CardSource(CardSourceKind.Pcsx2, Mcd001.Path, "Mcd001", "PCSX2 Mcd001", "PCSX2's Mcd001"), CardSource.OfPcsx2(Mcd001));
    }

    [Fact]
    public void AfterAReadOplsCardsKeepWhatTheyHoldWhileTheirFileIsAsBeforeAndAnOpenChangeListsACardTheFolderHasnt()
    {
        var saved = new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);
        var read = Ready(7_910);
        var cards = new Ps2CardsRead(null, [], [("SLUS_210.05_0", 8L << 20, saved), ("SLUS_203.12_0", 8L << 20, saved), ("Same", 8L << 20, saved)], "c0ffee");
        IReadOnlyList<OplCardShown> before =
        [
            new OplCardShown("SLUS_210.05_0", 8L << 20, read) { Modified = saved },
            new OplCardShown("SLUS_203.12_0", 8L << 20, read) { Modified = saved.AddMinutes(1) },
            new OplCardShown("Same", 16L << 20, read) { Modified = saved },
        ];
        IReadOnlyList<CardJobRecord> open =
        [
            Job("Mine", CardJobKind.WriteOplHdd),
            Job("Mine", CardJobKind.WriteOplHdd),
            Job("same", CardJobKind.WriteOplHdd),
            Job("Other", CardJobKind.WriteRealCard),
            Job("Theirs", CardJobKind.WriteOplHdd, console: "beef"),
        ];

        var shown = CardList.OplCardsOf(cards, open, before);

        // Only a file as before keeps its read; a card in OPL's folder is listed once, in any case, and only a write to OPL's
        // card on this PS2's hard disk names a missing one, not another PS2's.
        Assert.Equal(
            [("SLUS_210.05_0", true, false), ("SLUS_203.12_0", false, false), ("Same", false, false), ("Mine", false, true)],
            shown.Select(card => (card.Name, card.Read is not null, card.Missing)));
        Assert.Equal([saved, saved, saved, null], shown.Select(card => card.Modified));
    }

    [Fact]
    public void TheCardListsWidthIsRememberedWithinItsBounds()
    {
        // U1: the list column is dragged wider, its width kept with the window's layout: a width out of bounds, or none, or
        // one that isn't a number, gives way to the nearest bound or the default.
        Assert.Equal(248, CardListWidth.Default);
        Assert.Equal(CardListWidth.Default, CardListWidth.Parse(null));
        Assert.Equal(CardListWidth.Default, CardListWidth.Parse("wide"));
        Assert.Equal(320, CardListWidth.Parse(CardListWidth.Format(320)));
        Assert.Equal(CardListWidth.Min, CardListWidth.Parse("12"));
        Assert.Equal(CardListWidth.Max, CardListWidth.Parse("9000"));
        Assert.Equal("300.5", CardListWidth.Format(300.5));
        Assert.Equal(CardListWidth.Max, CardListWidth.Clamp(double.PositiveInfinity));

        // The card's side keeps 360 px, and the keyboard moves the splitter 16 px a press, so the bounds
        // take a whole number of presses from the default.
        Assert.Equal((360d, 16d), (CardListWidth.CardSideMin, CardListWidth.KeyStep));
        Assert.Equal("Drag, or press Left and Right, to make the card list wider or narrower.", CardTexts.CardListSplitterTip);
        Assert.Equal("Card list width", CardTexts.CardListSplitterName);
    }

    [Fact]
    public void AMissingCardsDetailSaysAChangeDidntFinish() => Assert.Equal("A change didn't finish", CardTexts.ChangeDidntFinish);

    [Fact]
    public void ADrivesCardOnlyAnOpenRecordNamesIsListedUnderItsDriveSoItsWayOutShows()
    {
        // A drive card whose file, or its VMC folder, is gone while the drive is there, and that an
        // open record of a write to it names, is listed under its drive as OPL's card on the hard disk is (C15-3): once, "not
        // whole", warned. A card the folder lists keeps its read; another drive's record or another kind's names none.
        const string Drive = "volume:1A2B3C4D";
        var saved = new DateTime(2026, 11, 27, 14, 5, 0, DateTimeKind.Utc);
        IReadOnlyList<(string Name, long Size, DateTime Modified)> files = [("SLUS_210.05_0", 8L << 20, saved)];
        var reads = new Dictionary<string, CardRead>(StringComparer.OrdinalIgnoreCase) { ["SLUS_210.05_0"] = Ready(7_910) };
        IReadOnlyList<CardJobRecord> open =
        [
            DriveJob(Drive, "Gone"),
            DriveJob(Drive, "Gone"),
            DriveJob(Drive, "slus_210.05_0"),
            DriveJob("volume:99999999", "Theirs"),
            Job("Hdd", CardJobKind.WriteOplHdd),
        ];

        var cards = CardList.DriveCardsOf(Drive, files, reads, open);

        Assert.Equal([("SLUS_210.05_0", true, false), ("Gone", false, true)], cards.Select(card => (card.Name, card.Read is not null, card.Missing)));

        // A drive whose VMC folder is gone lists it all the same, under the drive's group.
        var groups = CardList.Build(new CardListInput
        {
            Drives = [new DriveShown(Drive, "X:", "USBSTICK", CardList.DriveCardsOf(Drive, [], new Dictionary<string, CardRead>(), [open[0]]), [])],
        });
        var item = Assert.Single(groups.Single(group => group.Key == CardList.DriveGroup(Drive)).Items);
        Assert.Equal((CardList.DriveCardKey(Drive, "Gone"), CardItemKind.OplOnDrive, "A change didn't finish", true), (item.Key, item.Kind, item.Detail, item.IsWarn));
    }

    private static CardJobRecord Job(string card, CardJobKind kind, string console = "c0ffee") => new(
        0, kind, BayMemoryCards.SourceOf(console, card, card), card, string.Empty, string.Empty, false, null, null, null, [], [], Newer);

    // A write to a drive's card, as DriveCard records it.
    private static CardJobRecord DriveJob(string drive, string card) => new(
        0,
        CardJobKind.WriteDrive,
        new CardSource(CardSourceKind.OplOnDrive, drive + "|" + card, card, "OPL " + card, "OPL's card for " + card + " on USBSTICK (X:)"),
        card,
        string.Empty,
        string.Empty,
        false,
        null,
        null,
        null,
        [],
        [],
        Newer);

    private static (string Key, CardItemKind Kind, string Name, string Detail)[] Items(CardListGroup group) =>
        [.. group.Items.Select(item => (item.Key, item.Kind, item.Name, item.Detail))];

    private static (string Detail, bool Warn, bool Reading) Slot(CardRead? read)
    {
        var item = CardList.Build(new CardListInput { Ps2 = Ps2Shown.Read, Slots = [read, null] })[0].Items[0];
        return (item.Detail, item.IsWarn, item.IsReading);
    }

    private static CardRead Card(CardState state) => new(state, null, null, [], null, null, null);

    private static CardRead Ready(int? freeKb, int saves = 0) =>
        new(CardState.Ready, freeKb, null, [.. Enumerable.Range(0, saves).Select(at => new SaveRow("SAVE" + at, null, 1, null, [], null))], null, null, null);
}
