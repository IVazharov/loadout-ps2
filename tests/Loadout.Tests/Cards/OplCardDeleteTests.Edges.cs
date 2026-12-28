using System.Text;
using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>The edges of the delete and of Put it back.</summary>
public sealed partial class OplCardDeleteTests
{
    private static readonly Loadout.Core.DiscId Kh2 = Loadout.Core.DiscId.TryParse("SLUS-21005", out var id) ? id : default;

    // ---- Minor 1 ----

    // The folder lists the card and its read answers that it isn't there: the card may be there, so it isn't told as deleted.
    [Fact]
    public async Task ACardItsFolderListsIsNeverToldAsDeleted()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.HangUpOn = (BayWire.CommandPathDelete, 1);
        await RunAsync(plan);
        Heal(bay);
        bay.PathReadStatus = path => path == CardFile ? BayWire.StatusNotFound : 0;

        Assert.Equal((CardNewsKind.Error, "Loadout couldn't check " + Name), Assert.Single(await FindAsync(bay)).News is { } news ? (news.Kind, news.Headline) : default);

        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
    }

    // ---- Minor 2 ----

    // A line with spaces or tabs before it belongs to the "name:" line above it, until a line with "=" at the left edge (OPL's
    // config.c): "$VMC_0" there isn't the game's slot 1, so such a line is neither its card's nor touched.
    [Theory]
    [InlineData("$VMC_0=SLUS_210.05_0\r\nother:\r\n\t$VMC_0=B\r\n", true, "other:\r\n\t$VMC_0=B\r\n")]
    [InlineData("other:\r\n\t$VMC_0=SLUS_210.05_0\r\n", false, "")]
    [InlineData("other:\r\n\t$DMA=4\r\n$GSM=1\r\n\t$VMC_0=SLUS_210.05_0\r\n", true, "other:\r\n\t$DMA=4\r\n$GSM=1\r\n")]
    [InlineData("other:\r\n$VMC_0=SLUS_210.05_0\r\n\tx=1\r\n", true, "other:\r\n\tx=1\r\n")]
    [InlineData(":not a name\r\n\t$VMC_0=SLUS_210.05_0\r\n", true, ":not a name\r\n")]

    // OPL skips a line that starts with "#", so it neither begins nor ends such a block.
    [InlineData("#see: notes\r\n\t$VMC_0=SLUS_210.05_0\r\n", true, "#see: notes\r\n")]
    [InlineData("other:\r\n#a=b\r\n\t$VMC_0=SLUS_210.05_0\r\n", false, "")]
    [InlineData("#$VMC_0=SLUS_210.05_0\r\n", false, "")]
    public async Task ALineUnderANameIsntTheCards(string settings, bool uses, string left)
    {
        using var bay = Bay(Old);
        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = Encoding.UTF8.GetBytes(settings);
        var plan = await PlanAsync(bay);
        Assert.Equal(uses, plan.Choice(0, false).Use.Users.Count == 1);

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan)).Kind);

        Assert.Equal(uses ? left : settings, Encoding.UTF8.GetString(bay.Files[(BayFolder.Cfg, Kh2Cfg)]));
    }

    // ---- Minor 3 ----

    // A card with letters outside ASCII, which only a PC makes: the settings' value reads as a PC writes it, and the card's name is
    // kept one character a byte. The game is seen using it, in the list, the column and the job, and its line goes and comes back.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardWithLettersOutsideAsciiIsItsGames(bool utf8)
    {
        byte[] name = utf8 ? Encoding.UTF8.GetBytes("\u00C9t\u00E9_0") : Encoding.Latin1.GetBytes("\u00C9t\u00E9_0");
        var card = Encoding.Latin1.GetString(name);
        var path = VmcFolder + "/" + BayWire.EscapeName(card) + ".bin";
        byte[] line = [.. "$VMC_0="u8, .. name, .. "\r\n"u8];
        using var bay = Bay(null);
        bay.PathFiles[path] = Old;
        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = [.. "$DMA=4\r\n"u8, .. line];
        bay.Files[(BayFolder.Cfg, Jak3Cfg)] = [.. "$VMC_0=MINE_0\r\n"u8, .. "$VMC_1="u8, .. name, .. "\r\n"u8];

        using (var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port))
        {
            var games = await BayMemoryCards.ReadGamesAsync(client, None);
            Assert.Equal(["Jak 3", "Kingdom Hearts II"], CardUse.Of(card, games).Users.Select(user => user.Title));
            Assert.Equal(("Jak 3 (2 games)", "Jak 3 and Kingdom Hearts II use it."), CardNames.OplCard(card, games.Games, _ => null));
            var rows = (await client.ListGamesAsync()).Select(game => game.ToInstalledGameRow()).ToList();
            var status = await BayMemoryCards.ReadStatusAsync(client, rows);
            Assert.Equal((Loadout.Library.MemoryCardKind.Present, "\u00C9t\u00E9_0"), (status["SLUS-21005"].Cards.Kind, status["SLUS-21005"].Cards.Card));
            Assert.True(status["SCUS-97330"].Cards.Card2There);

            // The rows as a job leaves them: the column shows the name as a person reads it, and without the card none.
            var kh2 = rows.Single(row => row.DiscId == "SLUS-21005") with { MemoryCard = status["SLUS-21005"].Cards };
            Assert.Equal(Loadout.Library.MemoryCardStatus.None, new OplCardNow(card, null, []).Of(kh2).MemoryCard);
            Assert.Equal("\u00C9t\u00E9_0", new OplCardNow(card, 8 << 20, [new CardUser(Kh2, "Kingdom Hearts II", 0)]).Of(kh2).MemoryCard!.Card);
        }

        var plan = await PlanAsync(bay, card, "Jak 3");
        var news = await RunAsync(plan);

        Assert.Equal(CardNewsKind.Ok, news.Kind);
        Assert.Equal("$DMA=4\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Equal("$VMC_0=MINE_0\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, Jak3Cfg)]);

        // Put back by the settings' own bytes, also where the file changed since.
        using var again = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var changes = new[] { new OplCardSettingsChange(Kh2Cfg, [0], "Kingdom Hearts II", [.. "$DMA=4\r\n"u8, .. line], "$DMA=3\r\n"u8.ToArray()) };
        Assert.Empty(await OplCardSettings.PutBackAsync(again, VmcFolder, card, changes, new HashSet<string> { Kh2Cfg }, None));
        Assert.Equal([.. "$DMA=4\r\n"u8, .. line], bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Null((await OplCardSettings.LookAsync(again, VmcFolder, card, [new CardUser(Kh2, "Kingdom Hearts II", 0)], changes, None)).OtherCard);
    }

    // ---- The delete's edges ----

    // The PS2 went off while Loadout read who uses the card, or the card itself: what to do is said, as after a later cut.
    [Theory]
    [InlineData(BayWire.CommandListGames, "Loadout couldn't read who uses it: The connection to Loadout Bay was lost. Choose Connect again, then try again.")]
    [InlineData(BayWire.CommandPathRead, "Loadout couldn't read it to back it up first: The connection to Loadout Bay was lost. Choose Connect again, then try again.")]
    public async Task AConnectionLostBeforeTheDeleteSaysWhatToDo(uint at, string told)
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.HangUpOn = (at, 1);

        var news = await RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, Name + " wasn't deleted", told), (news.Kind, news.Headline, news.Detail));
    }

    // A PS2 that didn't answer in time is told with what to do already, so that isn't said twice; nor is it of a failure Loadout
    // Bay answered with.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatToDoIsSaidOnce(bool readingUsers)
    {
        using var bay = Bay(Old);
        var card = Card(bay, CardName, "Kingdom Hearts II");
        string Said(LoadoutBayException ex) => card.NotReadNews(ex, readingUsers).Detail;

        Assert.EndsWith(": the PS2 didn't answer. Check that the PS2 is on and shows Loadout Bay, then choose Connect again.", Said(new LoadoutBayException("x") { TimedOut = true }), StringComparison.Ordinal);
        Assert.EndsWith(": x. Choose Connect again, then try again.", Said(new LoadoutBayException("x")), StringComparison.Ordinal);
        Assert.EndsWith(": x.", Said(new LoadoutBayException("x", BayWire.StatusIo)), StringComparison.Ordinal);
        await Task.CompletedTask;
    }

    // One Loadout Bay answered with a failure says no such thing: connecting again doesn't help.
    [Fact]
    public async Task AFailureOfTheListIsntTakenForALostConnection()
    {
        using var bay = Bay(Old);
        bay.PathFolders.Add(CfgFolder);
        var plan = await PlanAsync(bay);
        bay.PathListStatus = path => path.EndsWith("/CFG", StringComparison.Ordinal) ? BayWire.StatusIo : 0;

        var news = await RunAsync(plan);

        Assert.StartsWith("Loadout couldn't read who uses it: ", news.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("Connect again", news.Detail, StringComparison.Ordinal);
    }

    // ---- Settings read again ----

    // Cut after its question and before the first byte: what to do, and the link to do it with. What Loadout
    // Bay answered with a failure is told by it, with the link too.
    [Theory]
    [InlineData(true, "The PS2 didn't answer. Check that it's on and shows Loadout Bay, then choose Put it back again. Its backup stays under WHOLE-CARD BACKUPS.")]
    [InlineData(false, "The PS2's hard disk driver reported an error. Its backup stays under WHOLE-CARD BACKUPS.")]
    public async Task PutItBackCutBeforeItsFirstByteCanBeTriedAgain(bool lost, string told)
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        var plan = await PlanBackAsync(bay, deleted);
        if (lost)
        {
            bay.HangUpOn = (BayWire.CommandPathList, bay.Commands.Count(command => command == BayWire.CommandPathList) + 1);
        }
        else
        {
            bay.PathListStatus = _ => BayWire.StatusIo;
        }

        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal((CardNewsKind.Error, Name + " wasn't put back", told, deleted.Link), (news.Kind, news.Headline, news.Detail, news.Link));
        Assert.False(bay.PathFiles.ContainsKey(CardFile));

        // And that link works once the PS2 answers.
        (bay.HangUpOn, bay.PathListStatus) = (null, null);
        Assert.Equal((CardNewsKind.Ok, Name + " is back"), await RunChoiceAsync((await PlanBackAsync(bay, news)).Choice(0, false)!) is { } back ? (back.Kind, back.Headline) : default);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
    }

    // The question can't be asked as the PS2 doesn't answer: the link stays, to try again, and the failure's own words, with the
    // address, go to the log.
    [Fact]
    public async Task PutItBackThatCantConnectCanBeTriedAgain()
    {
        CardNews deleted;
        using (var bay = Bay(Old))
        {
            deleted = await RunAsync(await PlanAsync(bay));
        }

        var card = new OplHddCard(_ => throw new LoadoutBayException("Loadout Bay could not be reached."), VmcFolder, CardName, deleted.Link!.Card!, Jobs(), Backups());

        var noted = new List<Exception>();
        var plan = await CardActions.PlanPutCardBackAsync(card, deleted.Link.CardBack!, None, noted.Add);

        Assert.Equal((CardNewsKind.Error, Name + " wasn't put back", deleted.Link), (plan.Refused!.Kind, plan.Refused.Headline, plan.Refused.Link));
        Assert.Equal("The PS2 didn't answer. Check that it's on and shows Loadout Bay, then choose Put it back again. Its backup stays under WHOLE-CARD BACKUPS.", plan.Refused.Detail);
        Assert.Equal((plan.Refused.Headline, plan.Refused.Detail), (plan.Question.Title, plan.Question.Body));
        Assert.Equal("Loadout Bay could not be reached.", Assert.Single(noted).Message);
    }
}
