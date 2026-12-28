using Loadout.Core;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>Where a game saves, for "Show its saves" on Installed Games: which card is selected, which save on it, and what is said.</summary>
public sealed class GameSavesTests
{
    private const string Title = "Burnout 3";
    private const string Own = "SLUS_210.50_0";

    private static readonly DiscId Burnout = Disc("SLUS-21050");
    private static readonly DiscId Rez = Disc("SLUS-20387");

    private static readonly CardRead NoCard = new(CardState.NoCard, null, null, [], null, null, null);

    // OPL's card on the PS2's hard disk that the game's settings name, by its newest save, whichever slot they name it in.
    [Theory]
    [InlineData(Own, null)]
    [InlineData(null, Own)]
    [InlineData("SLUS_210.50_9", Own)] // slot 1's is gone
    public void ItsOwnCardAndItsNewestSaveThere(string? slot1, string? slot2)
    {
        var input = On(new CardGame(Burnout, Title, slot1) { NamedCard2 = slot2 }, Opl(Own, Save("BASLUS-21050OLD", 1), Save("BASLUS-21050NEW", 3), Save("BASLUS-20387REZ", 5), Save("BADATA-SYSTEM", 9)));

        Assert.Equal(new GameSavesShown(CardList.OplKey(Own), "BASLUS-21050NEW", null), Of(input));
    }

    [Fact]
    public void ACardInSlot2IsLookedAtOnlyWhereSlot1sHoldsNone()
    {
        var game = new CardGame(Burnout, Title, "one") { NamedCard2 = "two" };
        var with = Opl("two", Save("BASLUS-21050NEW", 3));
        Assert.Equal(CardList.OplKey("two"), Of(On(game, Opl("one"), with))!.CardKey);
        Assert.Equal((CardList.OplKey("one"), "BASLUS-21050A"), Where(On(game, Opl("one", Save("BASLUS-21050A", 1)), with)));
    }

    // Read first, once it is known which it is; nothing is said before.
    [Fact]
    public void ACardStillReadIsSelectedAndWaitedFor()
    {
        var game = new CardGame(Burnout, Title, Own);
        Assert.Equal(new GameSavesShown(CardList.OplKey(Own), null, null, IsKnown: false), Of(On(game, new OplCardShown(Own, 8 << 20, null))));
        Assert.Null(Of(On(game, Opl(Own)) with { GamesUnread = null }));
        Assert.Null(Of(On(game, Opl(Own)) with { Ps2 = Ps2Shown.NotConnected }));
        var reading = On(new CardGame(Burnout, Title, null)) with { Slots = [Slot(), null] };
        Assert.Equal(new GameSavesShown(null, null, null, IsKnown: false), Of(reading));

        // The card is there at once; what is said of it waits for this PC's backups, which it names.
        var none = GameSaves.Of(On(game, Opl(Own)), Burnout, Title, true, null);
        Assert.Equal(new GameSavesShown(CardList.OplKey(Own), null, null, IsKnown: false), none);
    }

    [Fact]
    public void ACardOfItsOwnWithoutASaveSaysSo()
    {
        var game = new CardGame(Burnout, Title, Own);
        var said = Of(On(game, Opl(Own)))!;
        Assert.Equal((CardList.OplKey(Own), null, CardNewsKind.Info, "No save of Burnout 3 on its memory card yet", string.Empty), (said.CardKey, said.Folder, said.News!.Kind, said.News.Headline, said.News.Detail));

        // A game may save under another ID than its disc's: on a card of its own alone those are its saves. On one it shares it can't be told.
        var other = Opl(Own, Save("BASLUS-20999X", 2));
        Assert.Equal(new GameSavesShown(CardList.OplKey(Own), "BASLUS-20999X", null), Of(On(game, other)));
        var shared = On(game, other) with { Games = [game, new CardGame(Rez, "Rez", Own)] };
        Assert.Equal((null, "No save of Burnout 3 on its memory card yet"), (Of(shared)!.Folder, Of(shared)!.News!.Headline));

        // One Loadout can't read says so in the list.
        var broken = new OplCardShown(Own, 8 << 20, new CardRead(CardState.CantRead, null, null, [], null, null, "Damaged."));
        Assert.Equal(new GameSavesShown(CardList.OplKey(Own), null, null), Of(On(game, broken)));
    }

    [Fact]
    public void AGameWithoutACardOfItsOwnSavesOnAMemoryCard()
    {
        var game = new CardGame(Burnout, Title, null);
        var with = Slot(Save("BASLUS-21050A", 1), Save("BASLUS-21050B", 2));
        Assert.Equal((CardList.SlotKey(1), "BASLUS-21050B"), Where(On(game) with { Slots = [Slot(Save("BASLUS-20387REZ", 5)), with] }));
        Assert.Equal((CardList.SlotKey(0), "BASLUS-21050B"), Where(On(game) with { Slots = [with, with] }));

        var none = Of(On(game) with { Slots = [Slot(), Slot()] })!;
        Assert.Equal((CardList.SlotKey(0), null, CardNewsKind.Info, "No save of Burnout 3 on the PS2's memory cards"), (none.CardKey, none.Folder, none.News!.Kind, none.News.Headline));
        Assert.Equal(CardList.SlotKey(1), Of(On(game) with { Slots = [NoCard, Slot()] })!.CardKey);

        // One that can't be read may hold it: nothing is said that may not be so.
        var unread = new CardRead(CardState.CantRead, null, null, [], null, null, "Damaged.");
        Assert.Equal(new GameSavesShown(CardList.SlotKey(1), null, null), Of(On(game) with { Slots = [Slot(), unread] }));

        // A game that isn't in the list by now goes the same way.
        Assert.Equal((CardList.SlotKey(0), "BASLUS-21050B"), Where(On(new CardGame(Rez, "Rez", null)) with { Slots = [with, NoCard] }));
    }

    [Fact]
    public void ACardThatIsGoneIsSaidWithWhatMakesOne()
    {
        var game = new CardGame(Burnout, Title, Own);
        var gone = Of(On(game, new OplCardShown(Own, 8 << 20, null, Missing: true)))!;
        Assert.Equal((CardList.SlotKey(0), null), (gone.CardKey, gone.Folder));
        Assert.Equal((CardNewsKind.Warn, "The memory card for Burnout 3 isn't on the PS2", "Give memory cards… on Installed Games makes a new one."), (gone.News!.Kind, gone.News.Headline, gone.News.Detail));

        // Its save on a memory card in the PS2, where OPL lets it save meanwhile.
        gone = Of(On(game) with { Slots = [Slot(), Slot(Save("BASLUS-21050A", 1))] })!;
        Assert.Equal((CardList.SlotKey(1), "BASLUS-21050A", CardNewsKind.Warn), (gone.CardKey, gone.Folder, gone.News!.Kind));

        // Where OPL's cards couldn't be listed, none is said to be gone.
        Assert.Equal(CardNewsKind.Info, GameSaves.Of(On(game), Burnout, Title, false, [])!.News!.Kind);
    }

    // While it isn't known which partition OPL uses, its cards and what its settings name may be those of the one it left: only that is said, once the
    // cards are read.
    [Fact]
    public void WhileOplsPartitionIsntKnownOnlyThatIsSaid()
    {
        const string Waits = "OPL's setting is lost. First choose the partition that has OPL's files.";
        var game = new CardGame(Burnout, Title, Own);
        foreach (var (input, key, folder) in new (CardListInput, string, string?)[]
        {
            (On(game, Opl(Own, Save("BASLUS-21050A", 1))), CardList.OplKey(Own), "BASLUS-21050A"),
            (On(game, Opl(Own)), CardList.OplKey(Own), null),
            (On(game), CardList.SlotKey(0), null),
            (On(new CardGame(Burnout, Title, null)), CardList.SlotKey(0), null),
        })
        {
            var said = Of(input with { OplWaits = Waits })!;
            Assert.Equal((key, folder, CardNewsKind.Warn, "Loadout can't tell which memory card Burnout 3 uses", Waits), (said.CardKey, said.Folder, said.News?.Kind, said.News?.Headline, said.News?.Detail));
        }

        Assert.Equal(new GameSavesShown(CardList.OplKey(Own), null, null, IsKnown: false), Of(On(game, new OplCardShown(Own, 8 << 20, null)) with { OplWaits = Waits }));
    }

    [Fact]
    public void ItsBackupsOnThisPcAreNamed()
    {
        BackedUpSave[] backups = [Backup("BASLUS-20387REZ")];
        var own = On(new CardGame(Burnout, Title, Own), Opl(Own));
        Assert.Equal(string.Empty, GameSaves.Of(own, Burnout, Title, true, backups)!.News!.Detail);
        backups = [.. backups, Backup("BASLUS-21050A")];
        Assert.Equal("Some of its saves are in Backups on this PC.", GameSaves.Of(own, Burnout, Title, true, backups)!.News!.Detail);
        Assert.Equal(
            "Give memory cards… on Installed Games makes a new one. Some of its saves are in Backups on this PC.",
            GameSaves.Of(On(new CardGame(Burnout, Title, Own)), Burnout, Title, true, backups)!.News!.Detail);
    }

    private static GameSavesShown? Of(CardListInput input) => GameSaves.Of(input, Burnout, Title, oplListed: true, backups: []);

    private static (string?, string?) Where(CardListInput input) => Of(input) is { News: null } shown ? (shown.CardKey, shown.Folder) : ("news", null);

    private static CardListInput On(CardGame game, params OplCardShown[] cards) =>
        new() { Ps2 = Ps2Shown.Read, Slots = [Slot(), NoCard], OplCards = cards, Games = [game], GamesUnread = [] };

    private static OplCardShown Opl(string name, params SaveRow[] saves) => new(name, 8 << 20, Slot(saves));

    private static CardRead Slot(params SaveRow[] saves) => new(CardState.Ready, 7000, 8000, saves, null, null, null);

    private static SaveRow Save(string folder, int day) => new(folder, null, 20, new DateTime(2026, 12, day, 12, 0, 0, DateTimeKind.Utc), [], null);

    private static BackedUpSave Backup(string folder) => new(folder, folder, CardSource.OfSlot("key", 0), default(SaveBackupRecord)!, 1);

    private static DiscId Disc(string id) => DiscId.TryParse(id, out var disc) ? disc : throw new ArgumentException(id);
}
