using Loadout.Bay;
using Loadout.Core;
using Loadout.Library;

namespace Loadout.Cards;

/// <summary>
/// Who uses one of OPL's game cards on the PS2's hard disk (<see cref="CardUse"/>), which "no game uses it" in the card list and
/// Delete this card… go by: a game's settings name a card in slot 1 or in slot 2, and a game whose settings
/// couldn't be read is known as such, never dropped.
/// </summary>
public sealed class CardUseTests
{
    private const string Host = "127.0.0.1";

    private static readonly DiscId Kh2 = Id("SLUS-21005");

    private static readonly DiscId Jak3 = Id("SCUS-97330");

    private static readonly DiscId Ratchet = Id("SCUS-97199");

    private static readonly BayFreeSpace Disk = new(1_000_000, 500_000);

    [Fact]
    public async Task AGamesSettingsNameItsCardsInBothSlots()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Cfg, "SLUS_210.05.cfg")] = "$VMC_1=SLUS_210.05_1\r\n$DMA=4\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, "SCUS_973.30.cfg")] = "$VMC_0=SCUS_973.30_0\r\n$VMC_1=SLUS_210.05_1\r\n"u8.ToArray();
        bay.Files[(BayFolder.Vmc, "SCUS_973.30_0.bin")] = new byte[64];
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        InstalledGameRow[] rows = [Row("Kingdom Hearts II", Kh2), Row("Jak 3", Jak3), Row("Ratchet & Clank", Ratchet)];

        var shown = await BayMemoryCards.ReadStatusAsync(client, rows);

        // Give memory cards… goes by slot 1 alone; the column shows a card in slot 2 when there is none in slot 1.
        Assert.Equal((MemoryCardKind.None, null, "SLUS_210.05_1"), (shown["SLUS-21005"].Cards.Kind, shown["SLUS-21005"].Cards.Card, shown["SLUS-21005"].Cards.Card2));
        Assert.Equal((MemoryCardKind.Present, "SCUS_973.30_0", "SLUS_210.05_1"), (shown["SCUS-97330"].Cards.Kind, shown["SCUS-97330"].Cards.Card, shown["SCUS-97330"].Cards.Card2));
        Assert.Equal(MemoryCardStatus.None, shown["SCUS-97199"].Cards);

        var games = CardGames.Of(rows.Select(row => row with { MemoryCard = shown.GetValueOrDefault(row.DiscId)?.Cards }));
        Assert.Empty(games.Unread);
        Assert.Equal(
            [("Jak 3", 1), ("Kingdom Hearts II", 1)],
            CardUse.Of("SLUS_210.05_1", games).Users.Select(user => (user.Title, user.Slot)));
        Assert.Equal([("Jak 3", 0)], CardUse.Of("SCUS_973.30_0", games).Users.Select(user => (user.Title, user.Slot)));
        Assert.True(CardUse.Of("SCUS_971.99_0", games).NoGame);
    }

    // One damaged settings file: its game may use any card, so none is called unused, and the game is told by its name.
    [Fact]
    public async Task AGameWhoseSettingsCantBeReadIsNeverDropped()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.Files[(BayFolder.Cfg, "SLUS_210.05.cfg")] = "$VMC_0=SLUS_210.05_0\r\n$DMA=4\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, "SCUS_973.30.cfg")] = "$VMC_0=SCUS_973.30_0\r\n$DMA=4\r\n"u8.ToArray();
        bay.FailReads("Cfg/SCUS_973.30.cfg", 10);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        InstalledGameRow[] rows = [Row("Kingdom Hearts II", Kh2), Row("Jak 3", Jak3), Row("Ratchet & Clank", Ratchet)];
        var shown = await BayMemoryCards.ReadStatusAsync(client, rows);

        var games = CardGames.Of(rows.Select(row => row with { MemoryCard = shown.GetValueOrDefault(row.DiscId)?.Cards }));

        Assert.Equal(["Jak 3"], games.Unread);
        var use = CardUse.Of("SCUS_973.30_0", games);
        Assert.Equal((true, false, 0), (use.Known, use.NoGame, use.Users.Count));
        Assert.Equal(["Jak 3"], use.Unread);
        Assert.Equal(["Kingdom Hearts II"], CardUse.Of("SLUS_210.05_0", games).Games.Select(user => user.Title));
    }

    // OPL names a game's settings file by the first 12 characters of its header's startup text: of one that keeps ";1", a name
    // Loadout Bay lists by its path alone; the file of the usual name isn't that game's.
    [Theory]
    [InlineData("SLUS_210.05;1", false)]
    [InlineData("SLUS_210.05;1", true)]
    [InlineData("slus_210.05", false)]
    public async Task AGamesSettingsAreTheFileOplOpensForIt(string startup, bool unreadable)
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/CFG"]);
        bay.Files[(BayFolder.Cfg, "SLUS_210.05.cfg")] = "$VMC_0=MINE_0\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, "slus_210.05.cfg")] = "$VMC_0=SLUS_210.05;_0\r\n"u8.ToArray();
        bay.PathFiles["hdd0:+OPL/CFG/SLUS_210.05%3B.cfg"] = "$VMC_0=SLUS_210.05;_0\r\n"u8.ToArray();
        if (unreadable)
        {
            bay.FailReads("hdd0:+OPL/CFG/SLUS_210.05%3B.cfg", 5);
        }

        var row = Installed("Kingdom Hearts II", startup);

        var games = await GamesAsync(bay, row);

        Assert.Equal(unreadable ? [] : ["Kingdom Hearts II"], CardUse.Of("SLUS_210.05;_0", games).Users.Select(user => user.Title));
        Assert.Equal(unreadable ? ["Kingdom Hearts II"] : [], games.Unread);
        Assert.Empty(CardUse.Of("MINE_0", games).Users);
    }

    // Its card's name is one FILE_LIST leaves out too: the card is there, found by its path, so Installed Games never says it is
    // missing and offers a new one in its place. Which of a slot 2's cards is there is known as well.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardOnlyItsPathNamesIsFoundThere(bool there)
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/CFG", "hdd0:+OPL/VMC"]);
        bay.PathFiles["hdd0:+OPL/CFG/SLUS_210.05%3B.cfg"] = "$VMC_0=SLUS_210.05;_0\r\n$VMC_1=SLUS_210.05;_1\r\n"u8.ToArray();
        bay.PathFiles["hdd0:+OPL/VMC/SLUS_210.05%3B_1.bin"] = new byte[8 << 20];
        if (there)
        {
            bay.PathFiles["hdd0:+OPL/VMC/SLUS_210.05%3B_0.bin"] = new byte[8 << 20];
        }

        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        var status = (await BayMemoryCards.ReadStatusAsync(client, [Installed("Kingdom Hearts II", "SLUS_210.05;1")]))["SLUS-21005"].Cards;

        Assert.Equal((there ? MemoryCardKind.Present : MemoryCardKind.Missing, there ? "8 MB" : "Missing", "SLUS_210.05;_1", true), (status.Kind, status.Label, status.Card2, status.Card2There));
        Assert.Equal(8 << 20, status.Card2Bytes);
    }

    // Without the folder's listing by path (an older Loadout Bay), such a game is known not to be known; the others still are.
    [Fact]
    public async Task AnOlderLoadoutBayLeavesSuchAGameUnknown()
    {
        using var bay = new FakeLoadoutBay(disk: Disk) { KnowsPaths = false };
        bay.Files[(BayFolder.Cfg, "SCUS_973.30.cfg")] = "$VMC_0=SCUS_973.30_0\r\n"u8.ToArray();

        var games = await GamesAsync(bay, Installed("Kingdom Hearts II", "SLUS_210.05;1"), Installed("Jak 3", "SCUS_973.30"));

        Assert.Equal(["Kingdom Hearts II"], games.Unread);
        Assert.Equal(["Jak 3"], CardUse.Of("SCUS_973.30_0", games).Users.Select(user => user.Title));
    }

    // One game installed twice, by two tools whose headers differ, has two settings files: which card it uses isn't known.
    [Fact]
    public async Task AGameInstalledTwiceWithTwoSettingsFilesIsntKnown()
    {
        using var bay = new FakeLoadoutBay(disk: Disk);
        bay.PathFolders.UnionWith(["hdd0:+OPL", "hdd0:+OPL/CFG"]);
        bay.PathFiles["hdd0:+OPL/CFG/SLUS_210.05%3B.cfg"] = "$VMC_0=SLUS_210.05;_0\r\n"u8.ToArray();
        var first = Installed("Kingdom Hearts II", "SLUS_210.05");

        Assert.Equal(["Kingdom Hearts II"], (await GamesAsync(bay, first, Installed("Kingdom Hearts II", "SLUS_210.05;1"))).Unread);
        Assert.Empty((await GamesAsync(bay, first, first with { PartitionName = "PP.SLUS-21005..AGAIN" })).Unread);
    }

    [Fact]
    public void NoCardIsCalledUnusedWhileAGameIsntKnown()
    {
        // Not read yet; a game whose disc ID isn't one, so whose settings file isn't known; an incomplete install uses none.
        Assert.False(CardUse.Of("SLUS_210.05_0", null).NoGame);
        var odd = CardGames.Of([Row("Kingdom Hearts II", Kh2) with { MemoryCard = MemoryCardStatus.None }, Row("Homebrew", Kh2) with { DiscId = "", MemoryCard = null }]);
        Assert.Equal((1, "Homebrew"), (odd.Games.Count, Assert.Single(odd.Unread)));
        Assert.False(CardUse.Of("SLUS_210.05_0", odd).NoGame);
        Assert.Equal("an installed game", Assert.Single(CardGames.Of([Row(BayGame.UnreadableTitle, Kh2) with { DiscId = "" }]).Unread));
        var half = CardGames.Of([Row("Kingdom Hearts II", Kh2) with { Incomplete = true }]);
        Assert.Equal((0, 0), (half.Games.Count, half.Unread.Count));
        Assert.True(CardUse.Of("SLUS_210.05_0", half).NoGame);
    }

    // What a card no game uses can come back to: its game installed but not set to it, which Give memory cards… gives back only
    // where it would set this very card; or a game installed again with a memory card, which finds it by its name.
    [Theory]
    [InlineData("SLUS_210.05_0", null, "Kingdom Hearts II", true, false)]
    [InlineData("SLUS_210.05_0", "Mine", "Kingdom Hearts II", false, false)]
    [InlineData("SLUS_210.05_1", null, "Kingdom Hearts II", false, false)]
    [InlineData("SLUS_203.12_0", null, "Final Fantasy X", false, false)]
    [InlineData("SLUS_208.18_0", null, null, false, true)]
    [InlineData("SLUS_208.18_1", null, null, false, false)]
    [InlineData("SLUS_207.45;_0", null, null, false, false)]
    [InlineData("Mine2", null, null, false, false)]
    public void ACardNoGameUsesKnowsItsGame(string card, string? named, string? installed, bool givenBack, bool found)
    {
        // OPL gives Final Fantasy X a card it shares with Final Fantasy X-2, so it is never given this one back.
        var use = CardUse.Of(card, new CardGames([new CardGame(Kh2, "Kingdom Hearts II", named), new CardGame(Id("SLUS-20312"), "Final Fantasy X", null)], []));

        Assert.Equal((true, installed, givenBack, found), (use.NoGame, use.Installed, use.CanBeGivenBack, use.FoundByAnInstall));
    }

    // A game whose header keeps its ";1" has cards named after that too, and Give memory cards… sets none OPL reads for it.
    [Theory]
    [InlineData("SLUS_210.05;_0")]
    [InlineData("SLUS_210.05_0")]
    public void ACardOfAGameWithSuchAHeaderIsntPromisedBack(string card)
    {
        var use = CardUse.Of(card, CardGames.Of([Installed("Kingdom Hearts II", "SLUS_210.05;1") with { MemoryCard = MemoryCardStatus.None }]));

        Assert.Equal((true, "Kingdom Hearts II", false), (use.NoGame, use.Installed, use.CanBeGivenBack));
    }

    private static InstalledGameRow Installed(string title, string startup) =>
        new BayGame("PP.TEST." + title, HdlGameHeader.TryRead(BayGameTests.Synthetic(title, startup))).ToInstalledGameRow();

    private static async Task<CardGames> GamesAsync(FakeLoadoutBay bay, params InstalledGameRow[] rows)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var shown = await BayMemoryCards.ReadStatusAsync(client, rows);
        return CardGames.Of(rows.Select(row => row with { MemoryCard = shown.GetValueOrDefault(row.DiscId)?.Cards }));
    }

    private static DiscId Id(string text) => DiscId.TryParse(text, out var id) ? id : throw new ArgumentException(text);

    private static InstalledGameRow Row(string title, DiscId id) => new("PP." + id.Canonical + "..TEST", title, id.Canonical, 0, 0x40, 4, 0x14, 0x200000);
}
