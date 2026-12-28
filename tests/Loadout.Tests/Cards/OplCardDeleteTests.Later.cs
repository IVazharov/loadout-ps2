using Loadout.Bay;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>Put it back: which PS2 answers, a backup away for a moment, a saves folder moved.</summary>
public sealed partial class OplCardDeleteTests
{
    private const string ConnectAgain = "Connect again first: the PS2, or OPL's partition on it, isn't the one Loadout read. Its backup stays under WHOLE-CARD BACKUPS.";

    // Minor 1: another PS2 at the same address, or OPL's partition named otherwise since the read, is refused before anything is written,
    // by the look of the question and by the run's own; the button stays, as a Connect makes it work or takes it away.
    [Theory]
    [InlineData("another PS2", false)]
    [InlineData("another PS2", true)]
    [InlineData("another partition", false)]
    [InlineData("another partition", true)]
    public async Task PutItBackGoesOnlyToThePs2AndPartitionItWasReadFrom(string changed, bool afterTheQuestion)
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        var asked = afterTheQuestion ? await PlanBackFromAsync(bay, deleted) : null;
        bay.ConsoleInfo = changed == "another PS2"
            ? bay.ConsoleInfo.Replace("console_id=0123456789ABCDEF", "console_id=FEDCBA9876543210", StringComparison.Ordinal)
            : bay.ConsoleInfo.Replace("opl_partition=+OPL", "opl_partition=PP.OPL", StringComparison.Ordinal);
        bay.PathFolders.Add("hdd0:PP.OPL");
        bay.Commands.Clear();

        var news = asked is not null ? await RunChoiceAsync(asked.Choice(0, false)!) : (await PlanBackFromAsync(bay, deleted)).Refused!;

        Assert.Equal((Name + " can't go back now", ConnectAgain), (news.Headline, news.Detail));
        Assert.Equal((CardNewsLinkKind.PutCardBack, null), (news.Link?.Kind, news.NoPutBack));
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        Assert.DoesNotContain(bay.Commands, command => command is BayWire.CommandPathWrite or BayWire.CommandPathMkdir or BayWire.CommandFileWrite);
    }

    // Minor 2: a backup whose folder is away, as on a drive taken out, can go back once the folder is there again: the button stays.
    [Fact]
    public async Task ABackupAwayForAMomentCanGoBackOnceItIsThere()
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        var away = SavesFolder + " away";
        Directory.Move(SavesFolder, away);

        var refused = (await PlanBackAsync(bay, deleted)).Refused!;

        Assert.Equal(Name + " can't go back now", refused.Headline);
        Assert.StartsWith("Loadout can't read its backup on this PC: ", refused.Detail, StringComparison.Ordinal);
        Assert.Equal((CardNewsLinkKind.PutCardBack, null), (refused.Link?.Kind, refused.NoPutBack));
        Directory.Move(away, SavesFolder);
        var plan = await PlanBackAsync(bay, deleted);
        Assert.Null(plan.Refused);
        Assert.Equal(CardNewsKind.Ok, (await RunChoiceAsync(plan.Choice(0, false)!)).Kind);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
    }

    // A backup changed for good is refused by where it is now, so after a move of the saves folder its own
    // Put it back… stays away too.
    [Fact]
    public async Task ARefusalFollowsItsBackupWhereTheSavesFolderWent()
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        var moved = Path.Combine(_root, "Moved saves");
        await Backups().MoveAsync(moved, null, None);
        _saves = moved;
        var now = Assert.Single(Backups().WholeCards());
        Assert.StartsWith(moved, now.File, StringComparison.OrdinalIgnoreCase);
        File.WriteAllBytes(now.File, File.ReadAllBytes(now.File)[..^1024]);

        var refused = (await PlanBackAsync(bay, deleted)).Refused!;

        var offers = new PutBackOffers();
        offers.Told(refused);
        Assert.Equal(new PutBackRefusal(now.File, ForGood: true), refused.NoPutBack);
        Assert.True(offers.Refused(now));
    }

    // As the tab plans it: the card by the source the news' link names, whatever PS2 answers now.
    private Task<PutCardBackPlan> PlanBackFromAsync(FakeLoadoutBay bay, CardNews deleted)
    {
        var link = deleted.Link!;
        var card = new OplHddCard(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), VmcFolder, link.CardBack!.CardName, link.Card!, Jobs(), Backups()) { Clock = new StillClock(Morning) };
        return CardActions.PlanPutCardBackAsync(card, link.CardBack, None);
    }
}
