using Loadout.Core;

namespace Loadout.Cards;

public sealed class CardNamesTests
{
    private static readonly DiscId Kh2 = Id("SLUS-21005");
    private static readonly DiscId Kh2FinalMix = Id("SLPM-66675");
    private static readonly DiscId KhChain = Id("SLUS-21799");
    private static readonly DiscId Ratchet = Id("SCUS-97199");
    private static readonly DiscId GoingCommando = Id("SCUS-97268");
    private static readonly DiscId Deadlocked = Id("SCUS-97513");

    [Fact]
    public void TheGameWhoseSettingsNameItNamesIt()
    {
        // Its settings come first, whatever disc ID the card's own name holds.
        Assert.Equal(("Kingdom Hearts II", (string?)null), CardNames.OplCard("Mine", [Game(Kh2, "Kingdom Hearts II", "Mine")], Titles));

        // A name that isn't one OPL gives is shown as it is, an odd byte of it as its file's name reads.
        Assert.Equal(("SLUS_210.05;_0", (string?)null), CardNames.OplCard("SLUS_210.05;_0", [], Titles));
        Assert.Equal(("Pokémon;_0", (string?)null), CardNames.OplCard(System.Text.Encoding.Latin1.GetString(System.Text.Encoding.UTF8.GetBytes("Pokémon;_0")), [], Titles));
        Assert.Equal("Pokémon;_0.bin", CardTexts.OplCardTip(System.Text.Encoding.Latin1.GetString(System.Text.Encoding.UTF8.GetBytes("Pokémon;_0")), null));
        Assert.Equal(
            ("Kingdom Hearts II: Final Mix+", (string?)null),
            CardNames.OplCard("SLUS_210.05_0", [Game(Kh2FinalMix, "Kingdom Hearts II: Final Mix+", "SLUS_210.05_0")], Titles));
    }

    [Fact]
    public void SeveralGamesGiveTheFirstTitleAndHowMany()
    {
        IReadOnlyList<CardGame> games =
        [
            Game(KhChain, "Kingdom Hearts Re:Chain of Memories", "SLUS_210.05_0"),
            Game(Kh2FinalMix, "Kingdom Hearts II: Final Mix+", "SLUS_210.05_0"),
            Game(Kh2, "Kingdom Hearts II", "SLUS_210.05_0"),
            Game(Ratchet, "Ratchet & Clank", "XEBP_100.02_0"),
        ];

        Assert.Equal(
            ("Kingdom Hearts II (3 games)", "Kingdom Hearts II, Kingdom Hearts II: Final Mix+ and Kingdom Hearts Re:Chain of Memories use it."),
            CardNames.OplCard("SLUS_210.05_0", games, Titles));
        Assert.Equal(
            ("Kingdom Hearts II (2 games)", "Kingdom Hearts II and Kingdom Hearts II: Final Mix+ use it."),
            CardNames.OplCard("SLUS_210.05_0", games.Skip(1).ToList(), Titles));
        Assert.Equal(
            ("Kingdom Hearts II (4 games)", "Kingdom Hearts II, Kingdom Hearts II: Final Mix+ and 2 more games use it."),
            CardNames.OplCard("SLUS_210.05_0", [.. games.Take(3), Game(Ratchet, "Ratchet & Clank", "SLUS_210.05_0")], Titles));
    }

    [Fact]
    public void WithoutSettingsNamingItTheDiscIdInItsNameNamesIt()
    {
        Assert.Equal(("Kingdom Hearts II", (string?)null), CardNames.OplCard("SLUS_210.05_0", [Game(Kh2, "Kingdom Hearts II", "Mine")], Titles));
    }

    // A game installed again under another name names its old card, before the title it had when it was removed;
    // while it isn't installed, that title does.
    [Fact]
    public void AnInstalledGameWithTheCardsDiscIdComesBeforeTheTitleKept()
    {
        static string? Kept(DiscId disc) => "1";

        Assert.Equal(("Kingdom Hearts II", (string?)null), CardNames.OplCard("SLUS_210.05_0", [Game(Ratchet, "Ratchet & Clank", null), Game(Kh2, "Kingdom Hearts II", null)], Kept));
        Assert.Equal(("Kingdom Hearts II (slot 2)", (string?)null), CardNames.OplCard("SLUS_210.05_1", [Game(Kh2, "Kingdom Hearts II", "Mine")], Kept));
        Assert.Equal(("1", (string?)null), CardNames.OplCard("SLUS_210.05_0", [Game(Ratchet, "Ratchet & Clank", null)], Kept));
        Assert.Equal(("Ratchet & Clank", (string?)null), CardNames.OplCard("SLUS_210.05_0", [Game(Ratchet, "Ratchet & Clank", "SLUS_210.05_0"), Game(Kh2, "Kingdom Hearts II", null)], Kept));
    }

    [Fact]
    public void AGroupsCardIsNamedByItsInstalledGames()
    {
        IReadOnlyList<CardGame> games =
        [
            Game(GoingCommando, "Ratchet & Clank: Going Commando", null),
            Game(Ratchet, "Ratchet & Clank", null),
            Game(Deadlocked, "Ratchet: Deadlocked", null),
            Game(Kh2, "Kingdom Hearts II", null),
        ];

        Assert.Equal(
            ("Ratchet & Clank (3 games)", "Ratchet & Clank, Ratchet & Clank: Going Commando and Ratchet: Deadlocked use it."),
            CardNames.OplCard("XEBP_100.02_0", games, Titles));
        Assert.Equal(("Ratchet & Clank", (string?)null), CardNames.OplCard("XEBP_100.02_0", [games[1]], Titles));

        // A game of the group whose settings name another card doesn't use this one.
        Assert.Equal(
            ("Ratchet & Clank (2 games)", "Ratchet & Clank and Ratchet: Deadlocked use it."),
            CardNames.OplCard("XEBP_100.02_0", [games[0] with { NamedCard = "Other" }, games[1], games[2]], Titles));
    }

    [Fact]
    public void OtherwiseItsOwnNameNamesIt()
    {
        Assert.Equal(("Mine", (string?)null), CardNames.OplCard("Mine", [Game(Kh2, "Kingdom Hearts II", "SLUS_210.05_0")], Titles));
        Assert.Equal(("SLUS_999.99_0", (string?)null), CardNames.OplCard("SLUS_999.99_0", [], Titles));
    }

    [Fact]
    public void ASlotTwoCardSaysSo()
    {
        Assert.Equal(("Kingdom Hearts II (slot 2)", (string?)null), CardNames.OplCard("SLUS_210.05_1", [], Titles));
        Assert.Equal(("Kingdom Hearts II (slot 2)", (string?)null), CardNames.OplCard("SLUS_210.05_1", [Game(Kh2, "Kingdom Hearts II", "SLUS_210.05_1")], Titles));
        Assert.Equal(("Ratchet & Clank (2 games) (slot 2)", "Ratchet & Clank and Ratchet: Deadlocked use it."), CardNames.OplCard("XEBP_100.02_1", [Game(Ratchet, "Ratchet & Clank", null), Game(Deadlocked, "Ratchet: Deadlocked", null)], Titles));
    }

    // A card its game's settings name in slot 2 is that game's, whatever its file is called.
    [Fact]
    public void ACardNamedInSlotTwoIsItsGames()
    {
        Assert.Equal(("Kingdom Hearts II", (string?)null), CardNames.OplCard("Mine", [Game(Kh2, "Kingdom Hearts II", "SLUS_210.05_0") with { NamedCard2 = "Mine" }], Titles));
    }

    // Two cards of one name, as of a game in two regions, would read alike in the list and in a question: each then adds its
    // region, the same one twice its ID, and only then.
    [Fact]
    public void CardsOfOneNameAddTheirRegion()
    {
        string[] Named(params string[] cards) => [.. CardNames.OplCards(cards, [], _ => "Bionicle").Select(each => each.Name)];

        Assert.Equal(["Bionicle"], Named("SLES_523.18_0"));
        Assert.Equal(["Bionicle (Europe)", "Bionicle (America)", "Bionicle (Japan)"], Named("SLES_523.18_0", "SLUS_207.45_0", "SLPM_655.01_0"));
        Assert.Equal(["Bionicle (Europe)", "Bionicle (SLUS-20745)", "Bionicle (SLUS-20818)"], Named("SLES_523.18_0", "SLUS_207.45_0", "SLUS_208.18_0"));

        // A slot-2 card reads otherwise already; two of them keep it last.
        Assert.Equal(["Bionicle", "Bionicle (slot 2)"], Named("SLES_523.18_0", "SLES_523.18_1"));
        Assert.Equal(["Bionicle (Europe) (slot 2)", "Bionicle (America) (slot 2)"], Named("SLES_523.18_1", "SLUS_207.45_1"));

        // A region none of the three has gives the ID; a card without an ID in its name, its game's; and two of one game, their own names.
        Assert.Equal(["Bionicle (SCAJ-20001)", "Bionicle (Europe)"], Named("SCAJ_200.01_0", "SLES_523.18_0"));
        CardGame[] both = [Game(Kh2, "Bionicle", "Mine"), Game(KhChain, "Bionicle", "SLES_523.18_0")];
        Assert.Equal(["Bionicle (America)", "Bionicle (Europe)"], CardNames.OplCards(["Mine", "SLES_523.18_0"], both, Titles).Select(each => each.Name));
        CardGame[] one = [Game(Kh2, "Kingdom Hearts II", "Mine") with { NamedCard2 = "Other" }];
        Assert.Equal(["Kingdom Hearts II (Mine)", "Kingdom Hearts II (Other)"], CardNames.OplCards(["Mine", "Other"], one, Titles).Select(each => each.Name));
    }

    // The American card deleted, the European one isn't suddenly called as the two were; nor does a region once shown
    // change with a third card. Without what was told before, as after a new Connect, a card alone has its title alone.
    [Fact]
    public void ACardToldApartStaysSoWhenItsTwinGoes()
    {
        static string? Titles(DiscId disc) => disc.Canonical == "SLUS-20002" ? null : "Bionicle";
        IReadOnlyDictionary<string, string> Told(IReadOnlyDictionary<string, string> before, params string[] cards) => CardNames.ToldApart(cards, [], Titles, before);
        string[] Named(IReadOnlyDictionary<string, string>? apart, params string[] cards) => [.. CardNames.OplCards(cards, [], Titles, apart).Select(each => each.Name)];
        var none = new Dictionary<string, string>();

        Assert.Empty(Told(none, "SLES_523.18_0"));
        var told = Told(none, "SLES_523.18_0", "SLUS_207.45_0");
        Assert.Equal(["Bionicle (Europe)"], Named(Told(told, "SLES_523.18_0"), "SLES_523.18_0"));
        Assert.Equal(["Bionicle"], Named(null, "SLES_523.18_0"));
        Assert.Equal(["Bionicle"], Named(Told(none, "SLES_523.18_0"), "SLES_523.18_0"));

        // A second American one: the first keeps its region, and the new one has its ID.
        var three = Told(told, "SLES_523.18_0", "SLUS_207.45_0", "SLUS_208.18_0");
        Assert.Equal(["Bionicle (Europe)", "Bionicle (America)", "Bionicle (SLUS-20818)"], Named(three, "SLES_523.18_0", "SLUS_207.45_0", "SLUS_208.18_0"));

        // A card that has its file's name alone needs no more; the slot stays last.
        Assert.Equal(["SLUS_200.02_0"], Named(new Dictionary<string, string> { ["SLUS_200.02_0"] = "America" }, "SLUS_200.02_0"));
        Assert.Equal(["Bionicle (Europe) (slot 2)"], Named(new Dictionary<string, string> { ["SLES_523.18_1"] = "Europe" }, "SLES_523.18_1"));
    }

    [Fact]
    public void BeforeTheGamesAreReadTheDiscIdOrTheNameNamesIt()
    {
        Assert.Equal(("Kingdom Hearts II", (string?)null), CardNames.OplCard("SLUS_210.05_0", [], Titles));
        Assert.Equal(("XEBP_100.02_0", (string?)null), CardNames.OplCard("XEBP_100.02_0", [], Titles));
    }

    [Fact]
    public void TheSameGameTwiceIsOneGame()
    {
        IReadOnlyList<CardGame> games = [Game(Kh2, "Kingdom Hearts II", "SLUS_210.05_0"), Game(Kh2, "Kingdom Hearts II", "SLUS_210.05_0")];

        Assert.Equal(("Kingdom Hearts II", (string?)null), CardNames.OplCard("SLUS_210.05_0", games, Titles));
    }

    private static CardGame Game(DiscId id, string title, string? card) => new(id, title, card);

    private static string? Titles(DiscId id) => id.Canonical switch
    {
        "SLUS-21005" => "Kingdom Hearts II",
        "SCUS-97199" => "Ratchet & Clank",
        _ => null,
    };

    private static DiscId Id(string text) => DiscId.TryParse(text, out var id) ? id : throw new ArgumentException(text);
}
