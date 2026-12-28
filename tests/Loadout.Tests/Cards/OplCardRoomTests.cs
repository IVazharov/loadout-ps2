using Loadout.Bay;
using Loadout.Library;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>
/// Where the need for Delete this card… shows: Give memory cards… and Install when OPL's
/// partition has no room for a card, and the question after a game is removed, whose card stays.
/// </summary>
public sealed class OplCardRoomTests
{
    private const string Needs = "Needs 8 MB, but OPL's partition has 2 MB free.";

    private static readonly CancellationToken None = CancellationToken.None;

    // 8 MB is the smallest card, so "choose a smaller card" is said only of a bigger one, and "fewer games" only where that helps.
    // That no game uses some, or that every card is used, only where it is known.
    [Theory]
    [InlineData(true, true, false, 3, false, " No game uses 3 of the cards there: PS2 Setup's Memory cards tab can delete them.")]
    [InlineData(true, false, true, 1, false, " No game uses 1 of the cards there: PS2 Setup's Memory cards tab can delete it.")]
    [InlineData(true, false, true, 0, true, " Choose fewer games.")]
    [InlineData(true, true, false, 0, true, " Every card there is used by a game.")]
    [InlineData(true, true, false, 0, false, "")]
    [InlineData(true, true, false, null, false, "")]
    [InlineData(true, false, true, null, false, " Choose fewer games.")]
    [InlineData(false, false, true, 3, false, " Choose a smaller card, or fewer games.")]
    [InlineData(false, true, true, 3, false, " Choose a smaller card.")]

    // Not even one 8 MB card fits: no smaller card and no fewer games help.
    [InlineData(true, false, false, 0, true, " Every card there is used by a game.")]
    [InlineData(true, false, false, null, false, "")]
    [InlineData(false, true, false, 3, false, " No game uses 3 of the cards there: PS2 Setup's Memory cards tab can delete them.")]
    [InlineData(false, false, false, 0, true, " Every card there is used by a game.")]
    [InlineData(false, true, false, null, false, "")]
    public void WithoutRoomGiveMemoryCardsSaysWhatHelps(bool smallest, bool one, bool oneFits, int? unused, bool allUsed, string then)
    {
        var use = unused is { } count ? new OplCardsInUse(count, allUsed) : null;

        Assert.Equal(Needs + then, CardTexts.GiveCardsNoRoom("8 MB", "2 MB", smallest, one, oneFits, use));

        // Its button opens the tab where deleting a card there is what helps.
        Assert.Equal(then.Contains("can delete", StringComparison.Ordinal) || then.Contains("is used", StringComparison.Ordinal), CardTexts.GiveCardsOpensCards(smallest, one, oneFits, use));
        Assert.Equal("Open Memory cards", CardTexts.OpenMemoryCards);
    }

    [Fact]
    public void OneCardFitsWithItsOverhead()
    {
        const long One = (8L << 20) + MemoryCardBatch.OverheadBytesPerCard;
        Assert.Equal((true, false), (MemoryCardBatch.OneFits(One), MemoryCardBatch.OneFits(One - 1)));
    }

    // On a USB stick's or SD card's cards only what fits there.
    [Theory]
    [InlineData(true, true, true, "")]
    [InlineData(true, false, true, " Choose fewer games.")]
    [InlineData(false, true, true, " Choose a smaller card.")]
    [InlineData(false, false, true, " Choose a smaller card, or fewer games.")]
    [InlineData(true, false, false, "")]
    [InlineData(false, true, false, "")]
    [InlineData(false, false, false, "")]
    public void ADrivesCardsAreToldWhatFitsAlone(bool smallest, bool one, bool oneFits, string then) => Assert.Equal(then, CardTexts.CardsNoRoomNext(smallest, one, oneFits));

    [Fact]
    public async Task TheCardsNoGameUsesAreCountedOnlyWhenEveryGameIsKnown()
    {
        using var bay = Bay();
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        // Four cards: Kingdom Hearts II's in slot 1 and Jak 3's in slot 2 are used, and two are not, the one only a path names among them.
        Assert.Equal(new OplCardsInUse(2, false), await BayMemoryCards.ReadUseAsync(client, [], None));

        // One of them is the card a game picked now gets: it isn't one to delete, nor is it used yet.
        Assert.Equal(new OplCardsInUse(1, false), await BayMemoryCards.ReadUseAsync(client, [new MemoryCardPlan("SLUS-20818", "SLUS_208.18_0", MemoryCardState.CardThere, null)], None));

        // Every card used, then one game's settings that don't read: nothing is known.
        bay.PathFiles.Remove(VmcFolder + "/SLUS_208.18_0.bin");
        bay.PathFiles.Remove(VmcFolder + "/SLUS_207.45%3B_0.bin");
        Assert.Equal(new OplCardsInUse(0, true), await BayMemoryCards.ReadUseAsync(client, [], None));
        bay.FailReads("Cfg/SCUS_973.30.cfg", 5);
        Assert.Null(await BayMemoryCards.ReadUseAsync(client, [], None));
    }

    [Fact]
    public async Task WithNoCardThereNoneIsSaidToBeUsed()
    {
        using var bay = Bay();
        bay.PathFiles.Clear();
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        Assert.Equal(new OplCardsInUse(0, false), await BayMemoryCards.ReadUseAsync(client, [], None));
    }

    // What an older Loadout Bay, or a game no disc ID tells, leaves unknown is never guessed.
    [Fact]
    public async Task WhatIsntKnownIsNotCounted()
    {
        using var old = new FakeLoadoutBay(version: "0.11.0");
        using (var client = await LoadoutBayClient.ConnectAsync(Host, old.Port))
        {
            Assert.Null(await BayMemoryCards.ReadUseAsync(client, [], None));
        }

        // A PS2 Loadout can't tell: the tab's Delete this card… is off there, so it isn't sent to it.
        using var unknown = Bay();
        unknown.ConsoleInfo = "romver=0160EC20020319\nopl_partition=+OPL\n";
        using (var client = await LoadoutBayClient.ConnectAsync(Host, unknown.Port))
        {
            Assert.Null(await BayMemoryCards.ReadUseAsync(client, [], None));
        }

        using var bay = Bay();
        bay.Games = [.. bay.Games, ("PP.TEST.HOMEBREW", BayGameTests.Synthetic("Homebrew", "BOOT.ELF;1"))];
        using var other = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        Assert.Null(await BayMemoryCards.ReadUseAsync(other, [], None));
    }

    // The question after a game is removed: its card stays, unless a game still installed uses it too, in either slot, or may.
    [Fact]
    public void ARemovedGamesCardIsSaidToStay()
    {
        const string Tab = " PS2 Setup's Memory cards tab can delete ";
        var kh2 = Row("Kingdom Hearts II", "SLUS-21005", Present("SLUS_210.05_0"));
        var jak3 = Row("Jak 3", "SCUS-97330", Present("SCUS_973.30_0") with { Card2 = "SCUS_973.30_1", Card2There = true });
        var none = Row("Bionicle", "SLUS-20818", MemoryCardStatus.None);
        var missing = Row("Ratchet & Clank", "SCUS-97199", new MemoryCardStatus(MemoryCardKind.Missing, "SCUS_971.99_0") { Card2 = "SCUS_971.99_1" });

        Assert.Equal("Its memory card stays too, with any saves on it." + Tab + "it.", CardTexts.CardsStay([kh2], [jak3, none], canDelete: true));
        Assert.Equal("Its memory cards stay too, with any saves on them." + Tab + "them.", CardTexts.CardsStay([jak3], [kh2], canDelete: true));
        Assert.Equal("Their memory cards stay too, with any saves on them." + Tab + "them.", CardTexts.CardsStay([jak3, kh2], [], canDelete: true));
        Assert.Equal("Kingdom Hearts II's memory card stays too, with any saves on it." + Tab + "it.", CardTexts.CardsStay([none, kh2], [], canDelete: true));

        // Not on a PS2 whose cards the tab can't delete.
        Assert.Equal("Its memory card stays too, with any saves on it.", CardTexts.CardsStay([kh2], [jak3, none], canDelete: false));

        // No card there; one another game uses, in slot 1 or 2; a game left whose cards aren't known; an incomplete install uses none.
        Assert.Null(CardTexts.CardsStay([none, missing], [kh2], canDelete: true));
        Assert.Null(CardTexts.CardsStay([kh2], [none with { MemoryCard = Present("slus_210.05_0") }], canDelete: true));
        Assert.Null(CardTexts.CardsStay([kh2], [none with { MemoryCard = MemoryCardStatus.None with { Card2 = "SLUS_210.05_0" } }], canDelete: true));
        Assert.Null(CardTexts.CardsStay([kh2], [jak3 with { MemoryCard = null }], canDelete: true));
        Assert.NotNull(CardTexts.CardsStay([kh2], [jak3 with { MemoryCard = null, Incomplete = true }], canDelete: true));
        Assert.Null(CardTexts.CardsStay([kh2 with { MemoryCard = null }], [], canDelete: true));
    }

    private static MemoryCardStatus Present(string card) => new(MemoryCardKind.Present, card, 8 << 20);

    private static InstalledGameRow Row(string title, string id, MemoryCardStatus card) => new("PP." + id + "..TEST", title, id, 0, 0x40, 4, 0x14, 1, MemoryCard: card);

    // Kingdom Hearts II and Jak 3, and four of OPL's cards.
    private static FakeLoadoutBay Bay()
    {
        var bay = new FakeLoadoutBay(
            version: Ps2CardReader.MinBayVersion,
            disk: new BayFreeSpace(1_000_000, 500_000),
            games: [("PP.SLUS-21005.HDL.KH2", BayGameTests.Synthetic("Kingdom Hearts II", "SLUS_210.05")), ("PP.SCUS-97330.HDL.JAK3", BayGameTests.Synthetic("Jak 3", "SCUS_973.30"))]);
        bay.PathFolders.UnionWith(["hdd0:+OPL", VmcFolder]);
        foreach (var card in new[] { "SLUS_210.05_0", "SCUS_973.30_1", "SLUS_208.18_0", "SLUS_207.45%3B_0" })
        {
            bay.PathFiles[VmcFolder + "/" + card + ".bin"] = [1];
        }

        bay.Files[(BayFolder.Cfg, "SLUS_210.05.cfg")] = "$VMC_0=SLUS_210.05_0\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, "SCUS_973.30.cfg")] = "$VMC_1=SCUS_973.30_1\r\n"u8.ToArray();
        return bay;
    }
}
