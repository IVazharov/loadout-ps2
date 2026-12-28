using Loadout.Bay;
using Loadout.Persistence;
using Microsoft.Data.Sqlite;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>
/// Put it back… on the whole-card backup itself, weeks after the card was deleted:
/// the same job as the news' Put it back, from what the backup's record keeps.
/// </summary>
public sealed partial class OplCardDeleteTests
{
    // The whole-card backup's own command gives what the news' link gives: the same question, the card's exact bytes as they were on
    // the PS2, with ECC, without, or of a file that isn't a card, and the same lines.
    [Theory]
    [InlineData("without ECC")]
    [InlineData("with ECC")]
    [InlineData("not a card")]
    public async Task TheBackupPutsTheCardBackAsTheNewsDoes(string kind)
    {
        var card = kind switch { "without ECC" => Old, "with ECC" => Saves, _ => NotACard };
        using var bay = Bay(card);
        bay.Files[(BayFolder.Cfg, GoneCfg)] = "$VMC_0=SLUS_210.05_0\r\n"u8.ToArray();
        var deleted = await RunAsync(await PlanAsync(bay));
        var whole = Assert.Single(Backups().WholeCards());
        Assert.Equal((kind == "not a card" ? ".bin" : ".ps2", Sha256(card)), (Path.GetExtension(whole.File), whole.ImageHash));
        Assert.Equal(["Kingdom Hearts II"], whole.UsedBy!.Users.Select(user => user.Title));

        var byNews = await PlanBackAsync(bay, deleted);
        var plan = await PlanFromBackupAsync(bay, whole);

        Assert.Equal((byNews.Question.Title, byNews.Question.Body, byNews.Question.Confirm), (plan.Question.Title, plan.Question.Body, plan.Question.Confirm));
        Assert.EndsWith((kind == "not a card" ? string.Empty : " with its 3 saves") + ", and Kingdom Hearts II uses it again. " + LeaveOn, plan.Question.Body, StringComparison.Ordinal);
        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal((CardNewsKind.Ok, Name + " is back"), (news.Kind, news.Headline));
        Assert.Equal(card, bay.PathFiles[CardFile]);
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Equal("$VMC_0=SLUS_210.05_0\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, GoneCfg)]);
        Assert.Equal(Jak3Settings, bay.Files[(BayFolder.Cfg, Jak3Cfg)]);

        // It stays a backup: the card gone once more, it puts it back again.
        var stays = Assert.Single(Backups().WholeCards());
        Assert.Equal((whole.File, WholeCardReason.Asked, whole.ImageHash), (stays.File, stays.Reason, stays.ImageHash));
        bay.PathFiles.Remove(CardFile);
        Assert.Equal(CardNewsKind.Ok, (await RunChoiceAsync((await PlanFromBackupAsync(bay, stays)).Choice(0, false)!)).Kind);
        Assert.Equal(card, bay.PathFiles[CardFile]);
    }

    // Back up the whole card, and the backups made before a format or an install, know no game: the card comes back, and none is named.
    [Theory]
    [InlineData(WholeCardReason.Asked)]
    [InlineData(WholeCardReason.BeforeFormat)]
    [InlineData(WholeCardReason.BeforeInstall)]
    public async Task ABackupMadeAnyOtherWayPutsTheCardBackAlone(WholeCardReason reason)
    {
        using var bay = Bay(null);
        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = OddWithout;
        var whole = Backups().BackUpWholeCard(Old, BayMemoryCards.SourceOf(Key(bay), CardName, "Kingdom Hearts II"), 3, reason);

        var plan = await PlanFromBackupAsync(bay, whole);
        Assert.Equal("The card goes back to the PS2's hard disk with its 3 saves, as it was. " + LeaveOn, plan.Question.Body);
        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal((CardNewsKind.Ok, "Its 3 saves are on it again."), (news.Kind, news.Detail));
        Assert.True(news.OplCard!.Back);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(OddWithout, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
    }

    // A backup recorded before its card's hash and games were kept: proved by its ECC, which is then left out, or by its size.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOlderRecordsCardComesBackToo(bool isCard)
    {
        var card = isCard ? Old : NotACard;
        using var bay = Bay(card);
        await RunAsync(await PlanAsync(bay));
        Older("UPDATE whole_cards SET image_hash = NULL, used_by = NULL;");
        var whole = Assert.Single(Backups().WholeCards());
        Assert.Equal((null, null), (whole.ImageHash, whole.UsedBy));

        var plan = await PlanFromBackupAsync(bay, whole);
        Assert.Contains(", as it was. ", plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal(CardNewsKind.Ok, (await RunChoiceAsync(plan.Choice(0, false)!)).Kind);

        Assert.Equal(card, bay.PathFiles[CardFile]);
        Assert.Equal(OddWithout, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);

        // Changed outside Loadout since, it isn't that card, as far as its ECC or its size tells.
        bay.PathFiles.Remove(CardFile);
        var file = File.ReadAllBytes(whole.File);
        file[2048] ^= 1;
        File.WriteAllBytes(whole.File, isCard ? file : file[..^1]);

        var refused = await PlanFromBackupAsync(bay, whole);
        Assert.Equal((Name + " can't go back", "Its backup on this PC was changed or deleted."), (refused.Question.Title, refused.Question.Body));
    }

    // Jak 3 has a card in each slot, and its settings were changed since: the card comes back in slot 2, where it was, and nothing
    // is put in slot 1, which names none now.
    [Fact]
    public async Task ALineComesBackInItsOwnSlotAlone()
    {
        using var bay = Bay(Old, cardName: "SCUS_973.30_1");
        bay.Files[(BayFolder.Vmc, "SCUS_973.30_0.bin")] = [1];
        await RunAsync(await PlanAsync(bay, cardName: "SCUS_973.30_1", title: "Jak 3 (slot 2)"));
        bay.Files[(BayFolder.Cfg, Jak3Cfg)] = "$DMA=4\r\n"u8.ToArray();

        var plan = await PlanFromBackupAsync(bay, Assert.Single(Backups().WholeCards()));
        Assert.Equal(CardNewsKind.Ok, (await RunChoiceAsync(plan.Choice(0, false)!)).Kind);

        Assert.Equal("$DMA=4\r\n$VMC_1=SCUS_973.30_1\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, Jak3Cfg)]);
    }

    // The delete's lines are with its backup before anything is deleted, so a delete cut short, finished at the next Connect, loses none.
    [Fact]
    public async Task ADeleteCutShortKeepsWhoUsedTheCardWithItsBackup()
    {
        using var bay = Bay(Old);
        var gone = "$DMA=2\r\n$VMC_0=SLUS_210.05_0\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, GoneCfg)] = gone;
        var plan = await PlanAsync(bay);
        (bay.HangUpOn, bay.HangUpAfterDoing) = ((BayWire.CommandFileCommit, 1), true);
        await RunAsync(plan);
        Heal(bay);
        Assert.Equal(CardNewsKind.Ok, Assert.Single(await FindAsync(bay)).News!.Kind);
        Assert.Equal(OddWithout, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Equal("$DMA=2\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, GoneCfg)]);

        var back = await PlanFromBackupAsync(bay, Assert.Single(Backups().WholeCards()));
        var news = await RunChoiceAsync(back.Choice(0, false)!);

        Assert.Equal((CardNewsKind.Ok, "Its 3 saves are on it again, and Kingdom Hearts II uses it."), (news.Kind, news.Detail));
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Equal(gone, bay.Files[(BayFolder.Cfg, GoneCfg)]);
    }

    // The game's settings were the card's line alone, so the delete took the file too: it comes back with its game, as OPL would find
    // no card otherwise, and never for a game removed since, by the news' way or the backup's.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ASettingsFileIsNeverMadeAnewForAGameRemovedSince(bool installed, bool byNews)
    {
        using var bay = Bay(Old);
        var line = "$VMC_0=SLUS_210.05_0\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = line;
        var deleted = await RunAsync(await PlanAsync(bay));
        Assert.False(bay.Files.ContainsKey((BayFolder.Cfg, Kh2Cfg)));
        if (!installed)
        {
            bay.Games = [.. bay.Games.Where(game => game.Partition != "PP.SLUS-21005.HDL.KH2")];
        }

        var plan = byNews ? await PlanBackAsync(bay, deleted) : await PlanFromBackupAsync(bay, Assert.Single(Backups().WholeCards()));
        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal((CardNewsKind.Ok, installed ? "Its 3 saves are on it again, and Kingdom Hearts II uses it." : "Its 3 saves are on it again."), (news.Kind, news.Detail));
        Assert.Equal(installed ? line : null, bay.Files.GetValueOrDefault((BayFolder.Cfg, Kh2Cfg)));
    }

    // One with other lines, which went since though its game is there, as when the user deleted its settings, stays gone too.
    [Fact]
    public async Task ASettingsFileDeletedSinceStaysGone()
    {
        using var bay = Bay(Old);
        await RunAsync(await PlanAsync(bay));
        bay.Files.Remove((BayFolder.Cfg, Kh2Cfg));

        var plan = await PlanFromBackupAsync(bay, Assert.Single(Backups().WholeCards()));
        Assert.Contains("with its 3 saves, as it was. ", plan.Question.Body, StringComparison.Ordinal);
        Assert.Equal("Its 3 saves are on it again.", (await RunChoiceAsync(plan.Choice(0, false)!)).Detail);

        Assert.False(bay.Files.ContainsKey((BayFolder.Cfg, Kh2Cfg)));
    }

    // A settings file the PS2 can't read doesn't keep the card away for good: it comes back, and the news says of that game why.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingsThatCantBeReadDontKeepTheCardAway(bool byNews)
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        bay.FailReads("Cfg/" + Kh2Cfg, 5);

        var plan = byNews ? await PlanBackAsync(bay, deleted) : await PlanFromBackupAsync(bay, Assert.Single(Backups().WholeCards()));
        Assert.EndsWith("with its 3 saves, as it was. " + LeaveOn, plan.Question.Body, StringComparison.Ordinal);
        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal((CardNewsKind.Warn, Name + " is back"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout couldn't change Kingdom Hearts II's OPL settings: ", news.Detail, StringComparison.Ordinal);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(OddWithout, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
    }

    // Cut in the middle: no record, nothing at the next Connect, and what the cut left of it is taken over by the next try.
    [Fact]
    public async Task APutItBackCutInTheMiddleIsTakenOverByTheNextTry()
    {
        using var bay = Bay(Old);
        await RunAsync(await PlanAsync(bay));
        var whole = Assert.Single(Backups().WholeCards());
        var plan = await PlanFromBackupAsync(bay, whole);
        bay.CutAfterSteps(2);

        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal(Name + " may not be back", news.Headline);
        Assert.Equal((null, null), (news.Link, news.NoPutBack));
        Assert.True(bay.PathFiles[CardFile + ".part"].Length > 0);
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        Heal(bay);
        Assert.Empty(await FindAsync(bay));
        Assert.Equal(WholeCardReason.BeforeDelete, Assert.Single(Backups().WholeCards()).Reason);

        Assert.Equal(CardNewsKind.Ok, (await RunChoiceAsync((await PlanFromBackupAsync(bay, whole)).Choice(0, false)!)).Kind);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.False(bay.PathFiles.ContainsKey(CardFile + ".part"));
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
    }

    // OPL's partition was made anew since, with no VMC folder yet.
    [Fact]
    public async Task ThePs2sCardFolderIsMadeWhereItIsGone()
    {
        using var bay = Bay(Old);
        await RunAsync(await PlanAsync(bay));
        bay.PathFolders.Remove(VmcFolder);

        var plan = await PlanFromBackupAsync(bay, Assert.Single(Backups().WholeCards()));
        Assert.Equal("_Put it back", plan.Question.Confirm);
        Assert.DoesNotContain(VmcFolder, bay.PathFolders);
        Assert.Equal(CardNewsKind.Ok, (await RunChoiceAsync(plan.Choice(0, false)!)).Kind);

        Assert.Contains(VmcFolder, bay.PathFolders);
        Assert.Equal(Old, bay.PathFiles[CardFile]);
    }

    // A change to the card that didn't finish is put right first, or left by the user: the link stays, as it works after that.
    [Fact]
    public async Task ACardWithAnOpenChangeWaitsForIt()
    {
        using var bay = Bay(Old);
        await RunAsync(await PlanAsync(bay));
        var whole = Assert.Single(Backups().WholeCards());
        var asked = await PlanFromBackupAsync(bay, whole);
        Jobs().Open(new CardJobRecord(0, CardJobKind.DeleteOplHdd, whole.Source, CardName, string.Empty, string.Empty, false, Sha256(Old), null, null, [], [], Morning), null, null);

        var plan = await PlanFromBackupAsync(bay, whole);
        var news = await RunChoiceAsync(asked.Choice(0, false)!);

        Assert.Equal((Name + " can't go back now", "Connect again first: a change to this card didn't finish. Its backup stays under WHOLE-CARD BACKUPS."), (plan.Question.Title, plan.Question.Body));
        Assert.Equal((plan.Question.Title, plan.Question.Body, CardNewsLinkKind.PutCardBack, null), (news.Headline, news.Detail, news.Link?.Kind, news.NoPutBack));
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
    }

    // A name Loadout Bay makes no file of: refused for good before anything is sent, should it ever be asked.
    [Fact]
    public async Task ACardOfANameLoadoutBayCantMakeIsRefused()
    {
        using var bay = Bay(null);
        var whole = Backups().BackUpWholeCard(Old, BayMemoryCards.SourceOf(Key(bay), "SLUS_207.45;_0", "Bionicle"), 3, WholeCardReason.Asked);

        var plan = await PlanFromBackupAsync(bay, whole);

        Assert.Equal(("OPL's card for Bionicle can't go back", CardTexts.PutCardBackName), (plan.Question.Title, plan.Question.Body));
        Assert.Equal(new PutBackRefusal(whole.File, ForGood: true), plan.Refused!.NoPutBack);
    }

    // A card whose saves can't be counted, whose game has a new card: nothing is said of saves Copy to… may not find in its backup.
    [Fact]
    public async Task ANewCardsMessageNamesNoSavesWhereNoneAreKnown()
    {
        using var bay = Bay(NotACard);
        await RunAsync(await PlanAsync(bay));
        bay.PathFiles[CardFile] = WithoutEcc(Empty);

        var plan = await PlanFromBackupAsync(bay, Assert.Single(Backups().WholeCards()));

        Assert.Equal(("Kingdom Hearts II has a new card now", "Its backup stays under WHOLE-CARD BACKUPS."), (plan.Question.Title, plan.Question.Body));
    }

    private static byte[] NotACard => [.. Enumerable.Range(0, 70_000).Select(at => (byte)(at * 31))];

    // The database as an older Loadout left it.
    private void Older(string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = TestDatabase.At(Path.Combine(Data, "loadout.sqlite")), Pooling = false }.ConnectionString);
        connection.Open();
        SqliteFile.Execute(connection, sql);
    }

    // As the tab runs the backup's own command: the card by the backup's record alone.
    private Task<PutCardBackPlan> PlanFromBackupAsync(FakeLoadoutBay bay, WholeCardRecord whole)
    {
        var back = OplCardBack.Of(whole)!;
        var card = new OplHddCard(ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), VmcFolder, back.CardName, whole.Source, Jobs(), Backups());
        return CardActions.PlanPutCardBackAsync(card, back, None);
    }
}
