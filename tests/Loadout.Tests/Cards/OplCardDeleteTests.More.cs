using System.Text;
using Loadout.Bay;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>The guards no test held, and what it found at the job's edges.</summary>
public sealed partial class OplCardDeleteTests
{
    // ---- The guards (Minor 1) ----

    // A file beside the saves isn't in the saves' comparison: the job's own look at the whole card is what finds it.
    [Fact]
    public async Task AnEmptyCardThatHoldsAFileByThenIsLeft()
    {
        using var bay = Bay(WithoutEcc(Empty));
        var plan = await PlanAsync(bay);
        Assert.True(plan.Choice(0, false).Empty);
        bay.PathFiles[CardFile] = WithoutEcc(McChange.BuildPs2(new CardContents([], [new SaveFile("NOTES.TXT", [1, 2, 3], 0x8497, Morning.UtcDateTime, Morning.UtcDateTime)]), Morning));

        Assert.Equal((CardNewsKind.Warn, Name + " changed since Loadout read it"), await RunAsync(plan) is var news ? (news.Kind, news.Headline) : default);

        Assert.DoesNotContain(BayWire.CommandPathDelete, bay.Commands);
    }

    // A game no longer installed whose settings name another card since: that line isn't the deleted card's to take.
    [Fact]
    public async Task PutItBackLeavesASlotThatNamesAnotherCardSince()
    {
        using var bay = Bay(Old);
        bay.Files[(BayFolder.Cfg, GoneCfg)] = "$VMC_0=SLUS_210.05_0\r\n$DMA=2\r\n"u8.ToArray();
        var deleted = await RunAsync(await PlanAsync(bay));
        bay.Files[(BayFolder.Cfg, GoneCfg)] = "$DMA=2\r\n$VMC_0=MINE_0\r\n"u8.ToArray();

        Assert.Equal(CardNewsKind.Ok, (await RunChoiceAsync((await PlanBackAsync(bay, deleted)).Choice(0, false)!)).Kind);

        Assert.Equal("$DMA=2\r\n$VMC_0=MINE_0\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, GoneCfg)]);
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
    }

    [Fact]
    public async Task AGameWithoutADiscIdIsNotKnownToTheJob()
    {
        using var bay = Bay(Old);
        bay.Games = [.. bay.Games, ("PP.TEST.HOMEBREW", BayGameTests.Synthetic("Homebrew", "BOOT.ELF;1"))];
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);

        var use = (await OplCardSettings.ReadAsync(client, VmcFolder, "SLUS_202.97_0", None)).Use;

        Assert.Equal((false, "Homebrew"), (use.NoGame, Assert.Single(use.Unread)));
    }

    // Two games use the card, and the first one's settings can't be changed: the other's are all the same.
    [Fact]
    public async Task OneSettingsFileThatFailsDoesntStopTheOthers()
    {
        using var bay = Bay(Old);
        bay.Files[(BayFolder.Cfg, Jak3Cfg)] = "$DMA=4\r\n$VMC_1=SLUS_210.05_0\r\n"u8.ToArray();
        var plan = await PlanAsync(bay);
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                bay.FailReads("Cfg/" + Jak3Cfg, 5);
            }
        };

        var news = await RunAsync(plan);

        Assert.StartsWith("Loadout couldn't change Jak 3's OPL settings: ", news.Detail, StringComparison.Ordinal);
        Assert.Equal(OddWithout, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Equal(["Jak 3"], news.OplCard!.Users.Select(user => user.Title));
    }

    [Fact]
    public async Task AGameThatNamesTheCardInBothSlotsLosesBothLines()
    {
        using var bay = Bay(Old);
        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = "$VMC_0=SLUS_210.05_0\r\n$DMA=4\r\n$VMC_1=SLUS_210.05_0\r\n"u8.ToArray();

        var news = await RunAsync(await PlanAsync(bay));

        Assert.Equal("$DMA=4\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.StartsWith("Kingdom Hearts II now saves to the PS2's memory cards. ", news.Detail, StringComparison.Ordinal);
    }

    // The delete failed and the card can't be read to see whether it is as it was: nothing is said of it, and its record stays.
    [Fact]
    public async Task ACardThatCantBeLookedAtAfterAFailedDeleteKeepsItsRecord()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.PathDeleteStatus = _ => BayWire.StatusIo;
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete)
            {
                bay.FailReads(CardFile, 1_000);
            }
        };

        var news = await RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, Name + " may not be deleted"), (news.Kind, news.Headline));
        Assert.EndsWith(" Choose Connect again: Loadout checks the card.", news.Detail, StringComparison.Ordinal);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(WholeCardReason.BeforeDelete, Assert.Single(Backups().WholeCards()).Reason);
    }

    // ---- Minor 2 ----

    // The connection is there, so it wasn't lost: the settings couldn't be changed.
    [Fact]
    public async Task ASettingsFolderThatDoesntListAfterTheDeleteIsToldAsSettingsNotChanged()
    {
        using var bay = Bay(Old);
        bay.PathFolders.Add(CfgFolder);
        var plan = await PlanAsync(bay);
        bay.PathListStatus = path => path.EndsWith("/CFG", StringComparison.Ordinal) && bay.PathDeletes.Count > 0 ? BayWire.StatusIo : 0;

        var news = await RunAsync(plan);

        Assert.Equal((CardNewsKind.Warn, Name + " is deleted", CardNewsLinkKind.PutCardBack), (news.Kind, news.Headline, news.Link?.Kind));
        Assert.StartsWith("Loadout couldn't change Kingdom Hearts II's OPL settings: ", news.Detail, StringComparison.Ordinal);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    // ---- Minor 3 ----

    // OPL's partition made anew has no VMC folder: the card is gone with it.
    [Fact]
    public async Task ACardWhoseFolderIsGoneIsGoneAtTheNextConnect()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.HangUpOn = (BayWire.CommandPathDelete, 1);
        await RunAsync(plan);
        Heal(bay);
        bay.PathFiles.Remove(CardFile);
        bay.PathFolders.Remove(VmcFolder);

        Assert.Equal((CardNewsKind.Ok, Name + " is deleted"), Assert.Single(await FindAsync(bay)).News is { } news ? (news.Kind, news.Headline) : default);

        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(OddWithout, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
    }

    // A card that no longer reads to its end keeps the record at every Connect: using it as it is closes it, nothing changed.
    [Fact]
    public async Task ACardWhoseDeleteCantBeCheckedIsUsedAsItIs()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.HangUpOn = (BayWire.CommandPathDelete, 1);
        await RunAsync(plan);
        Heal(bay);
        bay.FailReads(CardFile, 1_000_000);
        Assert.Equal("Loadout couldn't check " + Name, Assert.Single(await FindAsync(bay)).News!.Headline);
        var card = Card(bay, CardName, "Kingdom Hearts II");
        var target = CardActions.Target(card, await card.ReadAsync(None), []);

        var way = Assert.IsType<AbandonChoice>(Assert.Single(await CardActions.WaysOutAsync(target, Jobs(), Jobs().OpenFor(card.Source), None)));

        Assert.Equal(
            ("Use " + Name + " as it is?", "Deleting this card didn't finish, and Loadout can't check what came of it. Using it as it is changes nothing on the card. Until you choose this, Loadout only reads it."),
            (CardActions.QuestionFor(way).Title, CardActions.QuestionFor(way).Body));
        var news = await RunChoiceAsync(way);
        Assert.Equal(
            (CardNewsKind.Ok, Name + " is used as it is now", "Loadout leaves it as it is and no longer checks the delete that didn't finish. Its backup is under WHOLE-CARD BACKUPS."),
            (news.Kind, news.Headline, news.Detail));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Single(Backups().WholeCards());
    }

    // ---- Minor 4 ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardThatCantBeTakenAwayAgainIsSaidToBeThere(bool inPieces)
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        var plan = await PlanBackAsync(bay, deleted);
        bay.PathDeleteStatus = _ => BayWire.StatusIo;
        if (inPieces)
        {
            bay.FileRuns[(BayFolder.Vmc, CardName + ".bin")] = BayWire.VmcMaxRuns;
        }
        else
        {
            bay.PathReadStatus = path => path == CardFile ? BayWire.StatusIo : 0;
        }

        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal((CardNewsKind.Error, Name + (inPieces ? " couldn't be put back in one piece" : " wasn't put back")), (news.Kind, news.Headline));
        Assert.EndsWith(
            " Loadout couldn't take it away again: Delete this card… deletes it. Its backup stays under WHOLE-CARD BACKUPS.",
            news.Detail,
            StringComparison.Ordinal);
        Assert.DoesNotContain("took it away", news.Detail, StringComparison.Ordinal);
        Assert.True(bay.PathFiles.ContainsKey(CardFile));
    }

    // ---- Minor 5 ----

    // The game was removed meanwhile, with its settings: no file of it is made again, and it isn't said to use the card.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PutItBackLeavesARemovedGamesSettingsGone(bool settingsStay)
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        bay.Games = [.. bay.Games.Where(game => game.Partition != "PP.SLUS-21005.HDL.KH2")];
        if (!settingsStay)
        {
            bay.Files.Remove((BayFolder.Cfg, Kh2Cfg));
        }

        var plan = await PlanBackAsync(bay, deleted);
        Assert.Equal("The card goes back to the PS2's hard disk with its 3 saves, as it was. " + LeaveOn, plan.Question.Body);
        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal((CardNewsKind.Ok, Name + " is back", "Its 3 saves are on it again."), (news.Kind, news.Headline, news.Detail));
        Assert.Empty(news.OplCard!.Users);
        Assert.Equal(settingsStay ? OddSettings : null, bay.Files.GetValueOrDefault((BayFolder.Cfg, Kh2Cfg)));
    }

    // A settings file Loadout Bay makes no file of was deleted with the card's line: it can't come back, so its game isn't said
    // to use the card again, and the news tells why.
    [Fact]
    public async Task PutItBackCantMakeASettingsFileOfAnotherNameAgain()
    {
        using var bay = OddBay("$VMC_0=SLUS_202.97_0\r\n"u8.ToArray());
        bay.PathFiles[VmcFolder + "/SLUS_202.97_0.bin"] = Old;
        var deleted = await RunAsync(await PlanAsync(bay, "SLUS_202.97_0"));
        Assert.False(bay.PathFiles.ContainsKey(OddPath));

        var plan = await PlanBackAsync(bay, deleted);
        Assert.Contains("with its 3 saves, as it was. ", plan.Question.Body, StringComparison.Ordinal);
        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal(
            (CardNewsKind.Warn, Name + " is back", "Loadout couldn't change Kingdom Hearts II's OPL settings: Loadout Bay can't write a file named SLUS_210.05;.cfg."),
            (news.Kind, news.Headline, news.Detail));
        Assert.Empty(news.OplCard!.Users);
    }

    // ---- Minor 6 ----

    [Fact]
    public async Task PutItBackFindsItsBackupAfterTheFolderMoved()
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        var moved = Path.Combine(_root, "Moved");
        await Backups().MoveAsync(moved, null, None);
        _saves = moved;

        var news = await RunChoiceAsync((await PlanBackAsync(bay, deleted)).Choice(0, false)!);

        Assert.Equal((CardNewsKind.Ok, Name + " is back"), (news.Kind, news.Headline));
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(WholeCardReason.Asked, Assert.Single(Backups().WholeCards()).Reason);
    }

    [Fact]
    public async Task ABackupAnotherProgramHoldsIsToldApart()
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        using var held = new FileStream(deleted.Link!.CardBack!.File, FileMode.Open, FileAccess.Read, FileShare.None);

        var plan = await PlanBackAsync(bay, deleted);
        var question = plan.Question;

        // The link stays: once that program lets it go, the card can go back.
        Assert.Equal(deleted.Link, plan.Refused!.Link);
        Assert.Equal(
            (Name + " can't go back now", "Loadout can't read its backup on this PC: Another program has the backup open. Its backup stays under WHOLE-CARD BACKUPS."),
            (question.Title, question.Body));
    }

    // ---- Minor 8 ----

    // OPL takes a file's last line of a key: the line before it, of another card, would set the game to a card it didn't use.
    [Fact]
    public async Task ASecondLineOfTheSlotGoesTooAndComesBack()
    {
        var settings = "$VMC_0=OTHER_0\r\n$DMA=4\r\n$VMC_0=SLUS_210.05_0\r\n"u8.ToArray();
        using var bay = Bay(Old);
        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = settings;

        var deleted = await RunAsync(await PlanAsync(bay));
        Assert.Equal("$DMA=4\r\n", Encoding.UTF8.GetString(bay.Files[(BayFolder.Cfg, Kh2Cfg)]));
        await RunChoiceAsync((await PlanBackAsync(bay, deleted)).Choice(0, false)!);

        Assert.Equal(settings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
    }

    // ---- Minor 9 ----

    [Fact]
    public async Task ARecordThatCantBeKeptIsntToldAsABackupThatFailed()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        using (var connection = SqliteFile.Open("Data Source=" + TestDatabase.At(Path.Combine(Data, "loadout.sqlite")) + ";Pooling=False"))
        {
            SqliteFile.Execute(connection, "CREATE TRIGGER refuse BEFORE INSERT ON card_jobs BEGIN SELECT RAISE(ABORT, 'no record'); END;");
        }

        var news = await RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, Name + " wasn't deleted"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout couldn't note on this PC what it was about to do: ", news.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". Its backup is under WHOLE-CARD BACKUPS.", news.Detail, StringComparison.Ordinal);
        AssertNothingChanged(bay);
        Assert.Equal(WholeCardReason.Asked, Assert.Single(Backups().WholeCards()).Reason);
    }
}
