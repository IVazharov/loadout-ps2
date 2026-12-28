using System.Buffers.Binary;
using System.Text;
using Loadout.Bay;
using Loadout.Core;
using Loadout.Persistence;
using static Loadout.Cards.CardFixtureBuilder;
using static Loadout.Cards.OplHddCardTests;

namespace Loadout.Cards;

/// <summary>
/// Delete this card… on OPL's game card on the PS2's hard disk, run as the job the question chose, its cut at each step found at
/// the next Connect, and Put it back: never a card deleted without its backup read back but an empty one, never one
/// a game began to use after the question, and never a byte of a settings file changed but the card's own line.
/// </summary>
public sealed partial class OplCardDeleteTests : IDisposable
{
    private const string Kh2Cfg = "SLUS_210.05.cfg";

    private const string Jak3Cfg = "SCUS_973.30.cfg";

    // A game no longer installed, whose settings the user left on the PS2.
    private const string GoneCfg = "SLUS_208.18.cfg";

    private const string Name = "OPL's card for Kingdom Hearts II";

    private const string LeaveOn = "Leave the PS2 on until it's done.";

    private static readonly DateTimeOffset Morning = SaveBackupsTests.NextMorning;

    private static readonly CancellationToken None = CancellationToken.None;

    private readonly string _root = Directory.CreateTempSubdirectory("loadout-opl-delete-").FullName;

    private readonly List<CardNews> _busy = [];

    private readonly OperationLog _log = new();

    private string? _saves;

    private string Data => Path.Combine(_root, "data");

    private string SavesFolder => _saves ??= Path.Combine(_root, "PS2 Saves");

    // Settings as no Loadout wrote them: line feeds alone, a byte that isn't text, no line end at the end, and the card between.
    private static byte[] OddSettings => [.. "$Compatibility=3\n$VMC_0=SLUS_210.05_0\r\nTitle="u8, 0xE9, .. "\n$VMC_1=OTHER_1\n$DMA=4"u8];

    private static byte[] OddWithout => [.. "$Compatibility=3\nTitle="u8, 0xE9, .. "\n$VMC_1=OTHER_1\n$DMA=4"u8];

    private static byte[] Jak3Settings => "$VMC_0=SCUS_973.30_0\r\n$VMC_1=SCUS_973.30_1\r\n"u8.ToArray();

    public void Dispose() => TempDirectory.Delete(_root);

    [Fact]
    public async Task TheCardIsDeletedOnceItsBackupReadsBackThenItsLinesGo()
    {
        using var bay = Bay(Old);
        bay.Files[(BayFolder.Cfg, GoneCfg)] = "$VMC_1=SLUS_210.05_0\r\n"u8.ToArray();
        var plan = await PlanAsync(bay);
        var settingsAtDelete = Array.Empty<byte>();
        bay.BeforePathRequest = (command, path) =>
        {
            if (command != BayWire.CommandPathDelete)
            {
                return;
            }

            // Nothing is deleted before the whole card is on this PC, read back, and the job's record says what it does.
            Assert.Equal(CardFile, path);
            var whole = Assert.Single(Backups().WholeCards());
            Assert.Equal((WholeCardReason.BeforeDelete, 3), (whole.Reason, whole.Saves));
            Assert.Equal(McImage.WithEcc(Old), File.ReadAllBytes(whole.File));
            var job = Assert.Single(Jobs().OpenForConsole(Key(bay)));
            Assert.Equal((CardJobKind.DeleteOplHdd, Sha256(Old), whole.File), (job.Kind, job.OldHash, job.BackupFile));
            Assert.Equal([(Kh2Cfg, 0, "Kingdom Hearts II"), (GoneCfg, 1, null)], job.NamedBy.Select(file => (file.File, Assert.Single(file.Slots), file.Title)).OrderByDescending(file => file.Item3));
            settingsAtDelete = bay.Files[(BayFolder.Cfg, Kh2Cfg)];
        };

        var news = await RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Ok, Name + " is deleted", "Kingdom Hearts II now saves to the memory card in slot 1. Its old card's backup is under WHOLE-CARD BACKUPS. 18.1 MB is free for game cards."),
            (news.Kind, news.Headline, news.Detail));
        Assert.Equal((CardNewsLinkKind.PutCardBack, "Put it back"), (news.Link?.Kind, news.Link?.Label));
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        Assert.Equal(OddSettings, settingsAtDelete);

        // The card's line goes, in the slot that named it, and not another byte; a file left with nothing goes, as OPL reads none
        // the same way; another game's settings aren't touched.
        Assert.Equal(OddWithout, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.False(bay.Files.ContainsKey((BayFolder.Cfg, GoneCfg)));
        Assert.Equal(Jak3Settings, bay.Files[(BayFolder.Cfg, Jak3Cfg)]);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));

        // The busy lines: the backup with Cancel, then the delete with none, closing waiting in its words.
        Assert.Equal(
            [
                ("Backing up " + Name, "Loadout deletes it once it's backed up. Cancel leaves the card as it is.", "Backing up a card", null),
                ("Deleting " + Name, LeaveOn, "Deleting a card", "Loadout is deleting " + Name + ". Wait until it's done: it takes a few seconds."),
            ],
            _busy.Select(line => (line.Headline, line.Detail, line.RailLine, line.NoStop)));

        // The list drops the card, and Installed Games' row says that its game has none, at once.
        var card = news.OplCard!;
        Assert.Equal((CardName, null, 0), (card.Card, card.Bytes, card.Users.Count));
    }

    [Fact]
    public async Task ACardInSlotTwoLosesItsOwnLineAlone()
    {
        // Jak 3 has a card in each slot; the one in slot 2 goes.
        using var bay = Bay(Old, cardName: "SCUS_973.30_1");
        bay.Files[(BayFolder.Vmc, "SCUS_973.30_0.bin")] = [1];
        var plan = await PlanAsync(bay, cardName: "SCUS_973.30_1", title: "Jak 3 (slot 2)");
        Assert.Equal("Delete the card Jak 3 uses in slot 2?", plan.Question.Title);

        var news = await RunAsync(plan);

        Assert.Equal("Jak 3 now saves to the memory card in slot 2. Its old card's backup is under WHOLE-CARD BACKUPS. 18.1 MB is free for game cards.", news.Detail);
        Assert.Equal("$VMC_0=SCUS_973.30_0\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, Jak3Cfg)]);
    }

    [Fact]
    public async Task AnEmptyCardNoGameUsesGoesWithoutABackup()
    {
        var empty = WithoutEcc(Empty);
        using var bay = Bay(empty, cardName: "SLUS_202.97_0");
        var plan = await PlanAsync(bay, cardName: "SLUS_202.97_0", title: "Bionicle");
        Assert.True(plan.Choice(0, false).Empty);

        var news = await RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Ok, "OPL's card for Bionicle is deleted", "18.1 MB is free for game cards.", null),
            (news.Kind, news.Headline, news.Detail, news.Link));
        Assert.DoesNotContain(bay.PathFiles.Keys, path => path.StartsWith(VmcFolder, StringComparison.Ordinal));
        Assert.Empty(Backups().WholeCards());
        Assert.Equal("Reading OPL's card for Bionicle", _busy[0].Headline);
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
    }

    // A card whose check fails may list nothing though its saves are there: the block its top folder is in rewritten as the PS2
    // went off, its contents waiting in MCMAN's first backup block, or a top folder that counts only itself. Neither is ever called
    // empty: it is backed up whole first, as any card, and Put it back is offered.
    [Theory]
    [InlineData(true, "A write to the card was cut short.")]
    [InlineData(false, "A folder's entries and its clusters don't agree.")]
    public async Task ADamagedCardThatListsNothingIsBackedUpFirst(bool cutWrite, string problem)
    {
        var damaged = cutWrite ? TopFolderBlockErased(McChange.Apply(WithoutEcc(Empty), AddKh2).Image) : TopFolderCountsItselfAlone(Old);
        using var bay = Bay(damaged, cardName: "SLUS_202.97_0");
        var plan = await PlanAsync(bay, cardName: "SLUS_202.97_0", title: "Bionicle");
        var read = plan.Choice(0, false).Card.Read;
        Assert.Equal((CardState.Ready, 0, problem, false), (read.State, read.Saves.Count, read.Problem, read.IsEmpty));
        Assert.Equal(
            ("No game on the PS2 uses it. Its files don't add up, so Loadout can't list its saves, or copy any out of the backup later, only put the whole card back. Loadout backs up the whole card to this PC first, then deletes it. That frees 8 MB for other games' cards. " + LeaveOn, "_Back up and delete"),
            (plan.Question.Body, plan.Question.Confirm));

        var news = await RunAsync(plan);

        Assert.Equal((CardNewsKind.Ok, "OPL's card for Bionicle is deleted", CardNewsLinkKind.PutCardBack), (news.Kind, news.Headline, news.Link?.Kind));
        var backup = Assert.Single(Backups().WholeCards());
        Assert.Equal(McImage.WithEcc(damaged), File.ReadAllBytes(backup.File));
        Assert.Equal((0, true, (int?)null), (backup.Saves, backup.Unlisted, backup.SavesShown));
        Assert.Equal(CardNewsKind.Ok, (await RunChoiceAsync((await PlanBackAsync(bay, news)).Choice(0, false)!)).Kind);
        Assert.Equal(damaged, bay.PathFiles[VmcFolder + "/SLUS_202.97_0.bin"]);
    }

    // The job's own look, whatever the question said: a card that fails its check is never deleted without a backup.
    [Fact]
    public async Task AnEmptyCardDamagedSinceIsLeft()
    {
        using var bay = Bay(WithoutEcc(Empty));
        var plan = await PlanAsync(bay);
        Assert.True(plan.Choice(0, false).Empty);
        bay.PathFiles[CardFile] = TopFolderBlockErased(WithoutEcc(Empty));

        Assert.Equal((CardNewsKind.Warn, Name + " changed since Loadout read it"), await RunAsync(plan) is var news ? (news.Kind, news.Headline) : default);

        Assert.DoesNotContain(BayWire.CommandPathDelete, bay.Commands);
    }

    // A leftover as it was found, and a file that isn't a card: neither's file name nor its state turns the delete off, and the
    // second is kept as it is. A name Loadout Bay makes no file of can't come back, so the news opens the backup instead.
    [Theory]
    [InlineData("SLUS_207.45;_0", true)]
    [InlineData("SLUS_202.97_0", false)]
    public async Task ACardLoadoutOnlyReadsOrCantReadIsDeletedToo(string cardName, bool isCard)
    {
        byte[] file = isCard ? Old : [.. Enumerable.Range(0, 8 << 20).Select(at => (byte)(at * 31))];
        using var bay = Bay(null);
        bay.PathFiles[VmcFolder + "/" + BayWire.EscapeName(cardName) + ".bin"] = file;
        var plan = await PlanAsync(bay, cardName, "Bionicle");
        Assert.Equal(isCard, plan.Question.Items.Count == 3);

        var news = await RunAsync(plan);

        Assert.Equal((CardNewsKind.Ok, "OPL's card for Bionicle is deleted"), (news.Kind, news.Headline));
        Assert.DoesNotContain(bay.PathFiles.Keys, path => path.StartsWith(VmcFolder, StringComparison.Ordinal));
        var whole = Assert.Single(Backups().WholeCards());
        Assert.Equal((isCard ? ".ps2" : ".bin", WholeCardReason.BeforeDelete), (Path.GetExtension(whole.File), whole.Reason));
        Assert.Equal(isCard ? McImage.WithEcc(file) : file, File.ReadAllBytes(whole.File));
        Assert.Equal(isCard ? CardNewsLinkKind.OpenBackup : CardNewsLinkKind.PutCardBack, news.Link?.Kind);
        Assert.Equal(isCard ? whole.File : null, news.Link?.File);
    }

    // Everything that isn't as the question said stops the job, nothing changed.
    [Theory]
    [InlineData("a game uses it now")]
    [InlineData("a game that isn't known any more")]
    [InlineData("its game doesn't use it any more")]
    [InlineData("another size")]
    [InlineData("another time")]
    [InlineData("another save")]
    [InlineData("gone")]
    public async Task AnythingElseThanTheQuestionSaidStopsIt(string what)
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        var expected = (CardNewsKind.Warn, Name + " changed since Loadout read it", "Loadout read it again and changed nothing. Check the saves and try again.");
        switch (what)
        {
            case "a game uses it now":
                bay.Files[(BayFolder.Cfg, Jak3Cfg)] = "$VMC_1=SLUS_210.05_0\r\n"u8.ToArray();
                expected = (CardNewsKind.Warn, Name + " wasn't deleted", "Jak 3 uses it now. Loadout read the cards again and changed nothing.");
                break;
            case "a game that isn't known any more":
                bay.FailReads("Cfg/" + Jak3Cfg, 5);
                expected = (CardNewsKind.Warn, Name + " wasn't deleted", "Loadout couldn't read Jak 3's OPL settings, so it can't tell whether that game uses this card. Loadout read the cards again and changed nothing.");
                break;
            case "its game doesn't use it any more":
                bay.Files[(BayFolder.Cfg, Kh2Cfg)] = OddWithout;
                break;
            case "another size":
                bay.PathFiles[CardFile] = Saves;
                break;
            case "another time":
                bay.PathClock = bay.PathClock.AddMinutes(2);
                break;
            case "another save":
                bay.PathFiles[CardFile] = New;
                break;
            default:
                bay.PathFiles.Remove(CardFile);
                expected = (CardNewsKind.Warn, Name + " isn't there any more", "Loadout read the cards again.");
                break;
        }

        var card = bay.PathFiles.GetValueOrDefault(CardFile);
        var settings = bay.Files[(BayFolder.Cfg, Kh2Cfg)];

        var news = await RunAsync(plan);

        Assert.Equal(expected, (news.Kind, news.Headline, news.Detail));
        Assert.Equal(card, bay.PathFiles.GetValueOrDefault(CardFile));
        Assert.Equal(settings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.DoesNotContain(BayWire.CommandPathDelete, bay.Commands);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Empty(Backups().WholeCards());
        Assert.Equal(what == "gone", news.OplCard is { Bytes: null });

        // Who uses it now is told to Installed Games' rows, so the next question is of that, not the same refusal again.
        switch (what)
        {
            case "a game uses it now":
                Assert.Equal((Old.Length, "Jak 3|Kingdom Hearts II"), (news.OplCard!.Bytes, string.Join('|', news.OplCard.Users.Select(user => user.Title))));
                break;
            case "a game that isn't known any more":
                Assert.Equal(["Jak 3"], news.OplCard!.Unread);
                break;
            case "its game doesn't use it any more":
                Assert.Empty(news.OplCard!.Users);
                break;
        }
    }

    // An empty card that has a save on it by then isn't deleted without a backup.
    [Fact]
    public async Task ACardThatIsntEmptyAnyMoreIsLeft()
    {
        using var bay = Bay(WithoutEcc(Empty));
        var plan = await PlanAsync(bay);
        bay.PathFiles[CardFile] = McChange.Apply(WithoutEcc(Empty), AddKh2).Image;

        Assert.Equal(CardNewsKind.Warn, (await RunAsync(plan)).Kind);

        Assert.True(bay.PathFiles.ContainsKey(CardFile));
        Assert.DoesNotContain(BayWire.CommandPathDelete, bay.Commands);
    }

    // One damaged settings file never blocks every card: the question says so, and the job goes on while it is the same one.
    [Fact]
    public async Task AGameThatWasntKnownForTheQuestionDoesntStopIt()
    {
        using var bay = Bay(Old);
        bay.FailReads("Cfg/" + Jak3Cfg, 5);
        var plan = await PlanAsync(bay);
        Assert.Contains("Loadout couldn't read Jak 3's OPL settings, so it can't tell whether that game uses this card.", plan.Question.Body, StringComparison.Ordinal);

        Assert.Equal(CardNewsKind.Ok, (await RunAsync(plan)).Kind);

        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        Assert.Equal(Jak3Settings, bay.Files[(BayFolder.Cfg, Jak3Cfg)]);
    }

    [Fact]
    public async Task ABackupThatFailsStopsIt()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        _saves = "not a full path";

        var news = await RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, Name + " wasn't deleted"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout couldn't back it up to this PC first: ", news.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". Check the saves backups folder in Settings.", news.Detail, StringComparison.Ordinal);
        AssertNothingChanged(bay);
    }

    [Fact]
    public async Task ACardThatDoesntReadWholeIsNotDeleted()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.FailReads(CardFile, 100_000);

        var news = await RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, Name + " wasn't deleted"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout couldn't read it to back it up first: ", news.Detail, StringComparison.Ordinal);
        AssertNothingChanged(bay);
        Assert.Empty(Backups().WholeCards());
    }

    [Fact]
    public async Task CancelStopsItBeforeAnythingIsDeleted()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        using var stop = new CancellationTokenSource();
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathRead)
            {
                stop.Cancel();
            }
        };

        var news = await RunAsync(plan, stop.Token);

        Assert.Equal((CardNewsKind.Warn, "Deleting stopped", Name + " is still on the PS2, as it was."), (news.Kind, news.Headline, news.Detail));
        AssertNothingChanged(bay);
    }

    // A delete Loadout Bay refuses or fails, or says it made though the card is still there: nothing has changed, the record
    // closes, and the backup no longer says that it is the only copy.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeleteThatFailsWhileConnectedChangesNothing(bool refused)
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        if (refused)
        {
            bay.Guard = (path, _) => path == CardFile ? (BayWire.StatusAccessDenied, "Loadout Bay never changes this file.") : (0, string.Empty);
        }
        else
        {
            bay.BeforePathRequest = (_, _) =>
            {
                if (bay.PathDeletes.Count > 0)
                {
                    bay.PathFiles[CardFile] = Old;
                }
            };
        }

        var news = await RunAsync(plan);

        Assert.Equal((CardNewsKind.Error, Name + " wasn't deleted"), (news.Kind, news.Headline));
        Assert.EndsWith(". The card is as it was, and Kingdom Hearts II still uses it.", news.Detail, StringComparison.Ordinal);
        Assert.Equal(!refused, news.Detail.StartsWith("The card is still there after Loadout deleted it. ", StringComparison.Ordinal));
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(WholeCardReason.Asked, Assert.Single(Backups().WholeCards()).Reason);
        Assert.Null(news.OplCard);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SettingsThatCantBeChangedAreToldWithTheCardDeleted(bool unread)
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.BeforePathRequest = (command, _) =>
        {
            if (command == BayWire.CommandPathDelete && unread)
            {
                bay.FailReads("Cfg/" + Kh2Cfg, 5);
            }
            else if (command == BayWire.CommandPathDelete)
            {
                bay.FileWriteStatus = BayWire.StatusNoSpace;
            }
        };

        var news = await RunAsync(plan);

        Assert.Equal((CardNewsKind.Warn, Name + " is deleted"), (news.Kind, news.Headline));
        Assert.StartsWith("Loadout couldn't change Kingdom Hearts II's OPL settings: ", news.Detail, StringComparison.Ordinal);
        Assert.EndsWith(". OPL says its card is missing when the game starts; Give memory cards… gives it a new one.", news.Detail, StringComparison.Ordinal);
        Assert.Equal(CardNewsLinkKind.PutCardBack, news.Link?.Kind);
        Assert.False(bay.PathFiles.ContainsKey(CardFile));

        // A file read short is never written back.
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Equal(["Kingdom Hearts II"], news.OplCard!.Users.Select(user => user.Title));
    }

    // The connection cut at each step after the record: the next Connect finishes a delete that was made, its lines taken out, and
    // says of one that wasn't that nothing had changed.
    [Theory]
    [InlineData("before the delete", false)]
    [InlineData("after the delete", true)]
    [InlineData("at the settings", true)]
    [InlineData("after the settings", true)]
    public async Task ADeleteCutShortIsFinishedAtTheNextConnect(string at, bool deleted)
    {
        using var bay = Bay(Old);
        bay.Files[(BayFolder.Cfg, GoneCfg)] = "$DMA=2\r\n$VMC_0=SLUS_210.05_0\r\n"u8.ToArray();
        var plan = await PlanAsync(bay);
        (bay.HangUpOn, bay.HangUpAfterDoing) = at switch
        {
            "before the delete" => ((BayWire.CommandPathDelete, 1), false),
            "after the delete" => ((BayWire.CommandPathDelete, 1), true),
            "at the settings" => ((BayWire.CommandFileCommit, 1), false),
            _ => ((BayWire.CommandFileCommit, 2), true),
        };

        var news = await RunAsync(plan);

        Assert.Equal(
            (CardNewsKind.Error, Name + " may not be deleted", "The connection was lost while Loadout was deleting it. Its backup is under WHOLE-CARD BACKUPS. Choose Connect again: Loadout checks the card."),
            (news.Kind, news.Headline, news.Detail));
        Assert.Single(Jobs().OpenForConsole(Key(bay)));
        Heal(bay);

        var found = Assert.Single(await FindAsync(bay));

        Assert.Null(found.Question);
        Assert.Equal(
            deleted
                ? (CardNewsKind.Ok, Name + " is deleted", "The connection was lost just after Loadout deleted it. Its backup is under WHOLE-CARD BACKUPS.")
                : (CardNewsKind.Warn, Name + " wasn't deleted", "The PS2 went off or the connection was lost first. The card is as it was; choose Delete this card… to try again. Kingdom Hearts II still uses it."),
            (found.News!.Kind, found.News.Headline, found.News.Detail));
        Assert.Equal(!deleted, bay.PathFiles.ContainsKey(CardFile));
        Assert.Equal(deleted ? OddWithout : OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Equal(deleted ? "$DMA=2\r\n" : "$DMA=2\r\n$VMC_0=SLUS_210.05_0\r\n", Encoding.UTF8.GetString(bay.Files[(BayFolder.Cfg, GoneCfg)]));
        Assert.Equal(Jak3Settings, bay.Files[(BayFolder.Cfg, Jak3Cfg)]);
        Assert.Equal(deleted ? WholeCardReason.BeforeDelete : WholeCardReason.Asked, Assert.Single(Backups().WholeCards()).Reason);

        // Told once.
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
        Assert.Empty(await FindAsync(bay));
    }

    // Its game was given another card before the next Connect: that line isn't the deleted card's, and stays.
    [Fact]
    public async Task AGameGivenAnotherCardSinceKeepsItAtTheNextConnect()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.HangUpOn = (BayWire.CommandPathDelete, 1);
        bay.HangUpAfterDoing = true;
        await RunAsync(plan);
        Heal(bay);
        var given = "$VMC_0=MINE_0\r\n$VMC_1=OTHER_1\r\n"u8.ToArray();
        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = given;

        Assert.Equal((CardNewsKind.Ok, Name + " is deleted"), Assert.Single(await FindAsync(bay)).News is { } news ? (news.Kind, news.Headline) : default);

        Assert.Equal(given, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    // Give memory cards… or OPL made a card of that name since: it is theirs, with the games' settings as they are.
    [Fact]
    public async Task ANewCardOfTheSameNameIsLeftAloneAtTheNextConnect()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.HangUpOn = (BayWire.CommandPathDelete, 1);
        bay.HangUpAfterDoing = true;
        await RunAsync(plan);
        Heal(bay);
        var other = WithoutEcc(Empty);
        bay.PathFiles[CardFile] = other;

        var news = Assert.Single(await FindAsync(bay)).News!;

        Assert.Equal((CardNewsKind.Warn, Name + " is on the PS2"), (news.Kind, news.Headline));
        Assert.Equal(
            "The PS2 went off or the connection was lost while Loadout was deleting it, and the card there now holds something else, so Loadout left it as it is. The one before is under WHOLE-CARD BACKUPS.",
            news.Detail);
        Assert.Equal(other, bay.PathFiles[CardFile]);
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    [Fact]
    public async Task ACardThatCantBeCheckedAtTheNextConnectKeepsItsRecord()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.HangUpOn = (BayWire.CommandPathDelete, 1);
        await RunAsync(plan);
        Heal(bay);
        bay.FailReads(CardFile, 1_000);

        var news = Assert.Single(await FindAsync(bay)).News!;

        Assert.Equal((CardNewsKind.Error, "Loadout couldn't check " + Name), (news.Kind, news.Headline));
        Assert.EndsWith(" Connect again to try once more.", news.Detail, StringComparison.Ordinal);
        Assert.Single(Jobs().OpenForConsole(Key(bay)));

        // Meanwhile the card is only read, and not deleted again.
        Assert.Equal((CardNewsKind.Warn, "Connect again first: a change to this card didn't finish."), await RunAsync(plan) is var again ? (again.Kind, again.Detail) : default);
    }

    // The record waits for its Connect, but nothing is put back from the backup it names, so that one may go.
    [Fact]
    public async Task ADeletesRecordDoesntHoldItsBackup()
    {
        using var bay = Bay(Old);
        var plan = await PlanAsync(bay);
        bay.HangUpOn = (BayWire.CommandPathDelete, 1);
        bay.HangUpAfterDoing = true;
        await RunAsync(plan);
        Heal(bay);

        Backups().Delete(Assert.Single(Backups().WholeCards()));

        Assert.Equal("The connection was lost just after Loadout deleted it.", Assert.Single(await FindAsync(bay)).News!.Detail);
    }

    // ---- Put it back ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PutItBackGivesTheCardAndTheSettingsAsTheyWere(bool ecc)
    {
        var card = ecc ? Saves : Old;
        using var bay = Bay(card);
        bay.Files[(BayFolder.Cfg, GoneCfg)] = "$VMC_0=SLUS_210.05_0\r\n"u8.ToArray();
        var deleted = await RunAsync(await PlanAsync(bay));
        _busy.Clear();

        var plan = await PlanBackAsync(bay, deleted);
        Assert.Equal(
            ("Put " + Name + " back?", "The card goes back to the PS2's hard disk with its 3 saves, and Kingdom Hearts II uses it again. " + LeaveOn, "_Put it back", "Cancel", true),
            (plan.Question.Title, plan.Question.Body, plan.Question.Confirm, plan.Question.Cancel, plan.Question.CancelIsDefault));
        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal((CardNewsKind.Ok, Name + " is back", "Its 3 saves are on it again, and Kingdom Hearts II uses it."), (news.Kind, news.Headline, news.Detail));
        Assert.Equal(card, bay.PathFiles[CardFile]);
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Equal("$VMC_0=SLUS_210.05_0\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, GoneCfg)]);
        Assert.Equal(("Putting " + Name + " back", "Putting a card back"), (Assert.Single(_busy).Headline, _busy[0].RailLine));
        Assert.NotNull(_busy[0].NoStop);

        // Its backup stays, and no longer says that it is the only copy.
        Assert.Equal(WholeCardReason.Asked, Assert.Single(Backups().WholeCards()).Reason);
        Assert.Equal((CardName, (long?)card.Length, "Kingdom Hearts II"), (news.OplCard!.Card, news.OplCard.Bytes, Assert.Single(news.OplCard.Users).Title));
    }

    // The game's settings were changed meanwhile, as on Installed Games: only the card's line comes back.
    [Fact]
    public async Task PutItBackKeepsWhatElseChangedInTheSettings()
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = "$Compatibility=1\r\n"u8.ToArray();

        Assert.Equal(CardNewsKind.Ok, (await RunChoiceAsync((await PlanBackAsync(bay, deleted)).Choice(0, false)!)).Kind);

        Assert.Equal("$Compatibility=1\r\n$VMC_0=SLUS_210.05_0\r\n"u8.ToArray(), bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
    }

    [Theory]
    [InlineData("a card of its name")]
    [InlineData("another card in the settings")]
    [InlineData("no room")]
    [InlineData("its backup changed")]
    public async Task PutItBackIsRefusedAndChangesNothing(string why)
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        var asked = await PlanBackAsync(bay, deleted);
        var expected = ("Kingdom Hearts II has a new card now", "Open the backup under WHOLE-CARD BACKUPS, and Copy to… puts its saves on the new card.");
        switch (why)
        {
            case "a card of its name":
                bay.PathFiles[CardFile] = WithoutEcc(Empty);
                break;
            case "another card in the settings":
                bay.Files[(BayFolder.Cfg, Kh2Cfg)] = "$VMC_0=MINE_0\r\n"u8.ToArray();
                break;
            case "no room":
                bay.OplFreeBytes = 2_306_867;
                expected = ("There isn't room for " + Name, "It needs 8 MB, and 2.1 MB is free. Its backup stays under WHOLE-CARD BACKUPS. Delete a card no game uses, then try again.");
                break;
            default:
                SaveBackupsTests.Flip(deleted.Link!.CardBack!.File);
                expected = (Name + " can't go back", "Its backup on this PC was changed or deleted.");
                break;
        }

        var card = bay.PathFiles.GetValueOrDefault(CardFile);
        var settings = bay.Files[(BayFolder.Cfg, Kh2Cfg)];

        // Found before the question, a message with OK only; after it, the job's news.
        var plan = await PlanBackAsync(bay, deleted);
        Assert.Equal((expected, string.Empty, "OK", (CardChoice?)null), ((plan.Question.Title, plan.Question.Body), plan.Question.Confirm, plan.Question.Cancel, plan.Choice(0, false)));

        // The tab selects a card no game uses after the message of no room, as Open Memory cards does; for that alone.
        Assert.Equal(why == "no room", plan.NoRoom);
        var news = await RunChoiceAsync(asked.Choice(0, false)!);
        Assert.Equal((CardNewsKind.Warn, expected), (news.Kind, (news.Headline, news.Detail)));

        // Either way that news takes the place of the delete's, with the link only where it can still work.
        Assert.Equal((CardNewsKind.Warn, expected), (plan.Refused!.Kind, (plan.Refused.Headline, plan.Refused.Detail)));
        Assert.Equal((why == "no room" ? deleted.Link : null, why == "no room" ? deleted.Link : null), (plan.Refused.Link, news.Link));

        // The backup's own Put it back… goes with the link.
        var taken = why == "no room" ? null : new PutBackRefusal(deleted.Link!.CardBack!.File, ForGood: why == "its backup changed");
        Assert.Equal((taken, taken), (plan.Refused.NoPutBack, news.NoPutBack));

        Assert.Equal(card, bay.PathFiles.GetValueOrDefault(CardFile));
        Assert.Equal(settings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Single(Backups().WholeCards());
    }

    // A card that lands in too many pieces, which OPL refuses, or doesn't read back: taken away again, the settings untouched.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACardThatCantGoBackWholeIsTakenAwayAgain(bool inPieces)
    {
        using var bay = Bay(Old);
        var deleted = await RunAsync(await PlanAsync(bay));
        var plan = await PlanBackAsync(bay, deleted);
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
        Assert.EndsWith("Its backup stays under WHOLE-CARD BACKUPS.", news.Detail, StringComparison.Ordinal);
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        Assert.Equal(OddWithout, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.Equal(WholeCardReason.BeforeDelete, Assert.Single(Backups().WholeCards()).Reason);
    }

    // The backup has the command for as long as the card isn't there, so the news names it, whoever used the card.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConnectionLostWhilePuttingItBackSaysSoAndKeepsNoRecord(bool used)
    {
        using var bay = Bay(Old);
        if (!used)
        {
            bay.Files[(BayFolder.Cfg, Kh2Cfg)] = "$DMA=4\r\n"u8.ToArray();
        }

        var deleted = await RunAsync(await PlanAsync(bay));
        var plan = await PlanBackAsync(bay, deleted);
        bay.HangUpOn = (BayWire.CommandPathWrite, 2);

        var news = await RunChoiceAsync(plan.Choice(0, false)!);

        Assert.Equal(
            (
                CardNewsKind.Error,
                Name + " may not be back",
                "The connection was lost while Loadout was putting it back. Choose Connect again. If the card isn't in the list then, Put it back… on its backup, under WHOLE-CARD BACKUPS, puts it back."),
            (news.Kind, news.Headline, news.Detail));
        Assert.False(bay.PathFiles.ContainsKey(CardFile));
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    // ---- The lines in the settings ----

    [Fact]
    public void ALineGoesAndComesWithEveryOtherByteAsItWas()
    {
        Assert.Equal(OddWithout, OplCardSettings.Without(OddSettings, 0));
        Assert.Equal("$VMC_0=A\r\n"u8.ToArray(), OplCardSettings.Without("$VMC_0=A\r\n$VMC_1=A\r\n"u8.ToArray(), 1));
        Assert.Equal("$VMC_00=B"u8.ToArray(), OplCardSettings.Without(" \t$VMC_0=A\n$VMC_00=B"u8.ToArray(), 0));
        Assert.Equal([.. Bom, .. "$DMA=4\r\n"u8], OplCardSettings.Without([.. Bom, .. "$VMC_0=A\r\n$DMA=4\r\n"u8], 0));
        Assert.Empty(OplCardSettings.Without("$VMC_0=A"u8.ToArray(), 0));
        Assert.Equal("$DMA=4\r\n$VMC_1=A\r\n"u8.ToArray(), OplCardSettings.With("$DMA=4"u8.ToArray(), 1, "A"));
        Assert.Equal("$VMC_0=A\r\n"u8.ToArray(), OplCardSettings.With([], 0, "A"));
    }

    // A pack of settings for every game has thousands of files: those of games not installed are read only when the card is theirs.
    [Fact]
    public async Task AFolderFullOfOtherGamesSettingsIsntReadThrough()
    {
        using var bay = Bay(Old);
        for (var at = 0; at <= OplCardSettings.MostRead; at++)
        {
            bay.Files[(BayFolder.Cfg, "SLES_" + (500 + (at / 100)) + "." + (at % 100).ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".cfg")] = "$DMA=4\r\n"u8.ToArray();
        }

        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var naming = await OplCardSettings.ReadAsync(client, VmcFolder, CardName, None);

        Assert.Equal([Kh2Cfg], naming.Files.Select(file => file.File));
        Assert.Equal(2, bay.Commands.Count(command => command == BayWire.CommandFileRead));
    }

    // Two installed games, each with settings of its own, and OPL's card of the first, or of another name.
    private static FakeLoadoutBay Bay(byte[]? card, string cardName = CardName, string startup = "SLUS_210.05")
    {
        var bay = new FakeLoadoutBay(
            version: Ps2CardReader.MinBayVersion,
            disk: new BayFreeSpace(1_000_000, 500_000),
            games: [("PP.SLUS-21005.HDL.KH2", BayGameTests.Synthetic("Kingdom Hearts II", startup)), ("PP.SCUS-97330.HDL.JAK3", BayGameTests.Synthetic("Jak 3", "SCUS_973.30"))])
        {
            OplFreeBytes = 19_083_821,
        };
        bay.PathFolders.UnionWith(["hdd0:+OPL", VmcFolder]);
        if (card is not null)
        {
            bay.PathFiles[VmcFolder + "/" + cardName + ".bin"] = card;
        }

        bay.Files[(BayFolder.Cfg, Kh2Cfg)] = OddSettings;
        bay.Files[(BayFolder.Cfg, Jak3Cfg)] = Jak3Settings;
        return bay;
    }

    // The block the top folder is in erased, its contents in MCMAN's first backup block and its number in the second: the PS2 went
    // off as the card's driver rewrote it.
    private static byte[] TopFolderBlockErased(byte[] card)
    {
        const int BlockBytes = 16 * 512;
        var cut = (byte[])card.Clone();
        int At(int offset) => BinaryPrimitives.ReadInt32LittleEndian(card.AsSpan(offset));
        var block = (At(52) + At(60)) / 8;
        card.AsSpan(block * BlockBytes, BlockBytes).CopyTo(cut.AsSpan(At(64) * BlockBytes));
        cut.AsSpan(At(68) * BlockBytes, BlockBytes).Fill(0xFF);
        BinaryPrimitives.WriteUInt32LittleEndian(cut.AsSpan(At(68) * BlockBytes), 0x80000000 | (uint)block);
        cut.AsSpan(block * BlockBytes, BlockBytes).Fill(0xFF);
        return cut;
    }

    // The top folder's "." entry says that it holds "." and ".." alone.
    private static byte[] TopFolderCountsItselfAlone(byte[] card)
    {
        var editor = new CardEditor(card);
        editor.Write(editor.AllocOffset, 4, [2, 0, 0, 0]);
        return editor.Image;
    }

    private static string Key(FakeLoadoutBay bay) => BayConsoleInfo.Parse(bay.ConsoleInfo).ConsoleKey!;

    private void AssertNothingChanged(FakeLoadoutBay bay)
    {
        Assert.Equal(Old, bay.PathFiles[CardFile]);
        Assert.Equal(OddSettings, bay.Files[(BayFolder.Cfg, Kh2Cfg)]);
        Assert.DoesNotContain(BayWire.CommandPathDelete, bay.Commands);
        Assert.Empty(Jobs().OpenForConsole(Key(bay)));
    }

    private SaveBackupStore Store() => new(TestDatabase.At(Path.Combine(Data, "loadout.sqlite")));

    private CardJobs Jobs() => new(Store(), Data);

    private SaveBackups Backups()
    {
        var store = Store();
        return new SaveBackups(store, new CardJobs(store, Data), () => SavesFolder, _ => null, new StillClock(Morning));
    }

    private OplHddCard Card(FakeLoadoutBay bay, string cardName, string title) => new(
        ct => LoadoutBayClient.ConnectAsync(Host, bay.Port, ct), VmcFolder, cardName, BayMemoryCards.SourceOf(Key(bay), cardName, title), Jobs(), Backups()) { Clock = new StillClock(Morning) };

    // The question as the tab asks it: by the card as listed and read, and the installed games' settings.
    private async Task<DeleteCardPlan> PlanAsync(FakeLoadoutBay bay, string cardName = CardName, string title = "Kingdom Hearts II")
    {
        var card = Card(bay, cardName, title);
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        var info = await client.GetConsoleInfoAsync();
        var listed = (await Ps2CardReader.ReadAsync(client, info, null, None)).OplCards.Single(each => each.Name == cardName);
        var games = (await OplCardSettings.ReadAsync(client, VmcFolder, cardName, None)).Use;
        client.Dispose();
        var plan = CardActions.PlanDeleteCard(CardActions.Target(card, await card.ReadAsync(None), []), games, listed.Size, listed.Modified, _ => null);
        bay.Commands.Clear();
        return plan;
    }

    private Task<PutCardBackPlan> PlanBackAsync(FakeLoadoutBay bay, CardNews deleted)
    {
        var link = deleted.Link!;
        Assert.Equal(CardNewsLinkKind.PutCardBack, link.Kind);
        return CardActions.PlanPutCardBackAsync(Card(bay, link.CardBack!.CardName, link.Card!.Name), link.CardBack, None);
    }

    private Task<CardNews> RunAsync(DeleteCardPlan plan, CancellationToken ct = default) => RunChoiceAsync(plan.Choice(0, false), ct);

    private Task<CardNews> RunChoiceAsync(CardChoice choice, CancellationToken ct = default) =>
        new CardJobRunner(Backups(), Jobs(), _log, new StillClock(Morning)).RunAsync(choice, _ => Task.FromResult<int?>(null), new InlineProgress<CardNews>(_busy.Add), ct);

    private async Task<IReadOnlyList<CardFinding>> FindAsync(FakeLoadoutBay bay)
    {
        using var client = await LoadoutBayClient.ConnectAsync(Host, bay.Port);
        return await CardPutRight.FindAsync(client, await client.GetConsoleInfoAsync(), Jobs(), Backups(), None);
    }
}
