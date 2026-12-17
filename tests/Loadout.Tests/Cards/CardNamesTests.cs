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
            ("Kingdom Hearts II (3 games)", "Kingdom Hearts II, Kingdom Hearts II: Final Mix+ and 1 more game use it."),
            CardNames.OplCard("SLUS_210.05_0", games, Titles));
        Assert.Equal(
            ("Kingdom Hearts II (2 games)", "Kingdom Hearts II and Kingdom Hearts II: Final Mix+ use it."),
            CardNames.OplCard("SLUS_210.05_0", games.Skip(1).ToList(), Titles));
    }

    [Fact]
    public void WithoutSettingsNamingItTheDiscIdInItsNameNamesIt()
    {
        Assert.Equal(("Kingdom Hearts II", (string?)null), CardNames.OplCard("SLUS_210.05_0", [Game(Kh2, "Kingdom Hearts II", "Mine")], Titles));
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
            ("Ratchet & Clank (3 games)", "Ratchet & Clank, Ratchet & Clank: Going Commando and 1 more game use it."),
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
