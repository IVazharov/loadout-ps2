using Loadout.Core;
using Loadout.Library;
using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// The words of Delete this card… and of Put it back, and where the
/// card's side offers it: the right-click menu of every OPL game card on the PS2's hard disk, and a link of the heading's only on
/// one no game uses.
/// </summary>
public sealed class CardDeleteTextsTests
{
    private const string Bionicle = "OPL's card for Bionicle";

    private const string OplKh2 = "OPL's card for Kingdom Hearts II";

    private const string Frees = " That frees 8 MB for other games' cards. Leave the PS2 on until it's done.";

    private const string DeletingFrees = " Deleting it frees 8 MB for other games' cards. Leave the PS2 on until it's done.";

    private static readonly CardUser Kh2 = new(Id("SLUS-21005"), "Kingdom Hearts II", 0);

    private static readonly CardUser Jak3 = new(Id("SCUS-97330"), "Jak 3", 0);

    private static readonly CardUser Ratchet = new(Id("SCUS-97199"), "Ratchet & Clank", 0);

    private static readonly CardUser Ffx = new(Id("SLUS-20312"), "Final Fantasy X", 0);

    private static readonly DateTime Listed = new(2026, 11, 26, 12, 34, 56, DateTimeKind.Utc);

    // The news after a delete never promises room Give memory cards… then says isn't there: the one figure for it.
    [Fact]
    public void TheRoomAfterADeleteIsTheOneFigure()
    {
        Assert.EndsWith(" 7.9 MB is free for game cards.", CardTexts.CardDeleted("OPL's card for Narnia", [], (8L << 20) + 30_000, backedUp: true).Detail, StringComparison.Ordinal);
        Assert.Equal(
            "It needs 8 MB, and 7.9 MB is free. Its backup stays under WHOLE-CARD BACKUPS. Delete a card no game uses, then try again.",
            CardTexts.CardBackNoRoom("OPL's card for Narnia", 8, (8L << 20) + 30_000).Body);
    }

    // The figure in the delete's news is dropped once something else changed OPL's partition; the rest of the news,
    // and its Put it back, stay. Nothing changes where the news has no such figure, or isn't the delete's.
    [Fact]
    public void P4TheRoomFigureGoesOnceAnotherPageChangedThePartition()
    {
        var news = CardTexts.CardDeleted("OPL's card for Narnia", [new CardUser(Id("SLUS-21005"), "Narnia", 0)], 10_800_000, backedUp: true);
        var link = new CardNewsLink(CardNewsLinkKind.PutCardBack, CardTexts.PutItBackLink);
        Assert.Equal(
            "Narnia now saves to the memory card in slot 1. Its old card's backup is under WHOLE-CARD BACKUPS.",
            PutBackOffers.WithoutRoom(link, news.Detail));
        Assert.Null(PutBackOffers.WithoutRoom(link, "Narnia now saves to the memory card in slot 1. Its old card's backup is under WHOLE-CARD BACKUPS."));
        Assert.Null(PutBackOffers.WithoutRoom(link with { Kind = CardNewsLinkKind.PutBack }, news.Detail));
        Assert.Null(PutBackOffers.WithoutRoom(null, news.Detail));
    }

    [Fact]
    public void ACardNoGameUsesSaysSoFirst()
    {
        var question = CardTexts.DeleteCardQuestion(Ask(Bionicle, []));

        Assert.Equal(
            ("Delete OPL's card for Bionicle?", "No game on the PS2 uses it. Loadout backs up the whole card to this PC first, then deletes it." + Frees, "_Back up and delete", "Cancel"),
            (question.Title, question.Body, question.Confirm, question.Cancel));
        Assert.Equal((CardQuestionKind.Warn, true, true), (question.Kind, question.Destructive, question.CancelIsDefault));
        Assert.Equal(["KINGDOM HEARTS II · 184 KB"], question.Items);

        // Empty: nothing to back up.
        question = CardTexts.DeleteCardQuestion(Ask(Bionicle, []) with { Empty = true, HoldsSaves = false, Items = [] });
        Assert.Equal(("It's empty, and no game on the PS2 uses it." + DeletingFrees, "_Delete"), (question.Body, question.Confirm));

        // Its game is there, not set to it; a card of another size frees its own.
        Assert.Equal(
            "Bionicle is on the PS2, but OPL isn't set to use this card. Loadout backs up the whole card to this PC first, then deletes it. That frees 16 MB for other games' cards. Leave the PS2 on until it's done.",
            CardTexts.DeleteCardQuestion(Ask(Bionicle, []) with { Installed = "Bionicle", SizeMb = 16 }).Body);
        Assert.Equal(
            "It's empty. Bionicle is on the PS2, but OPL isn't set to use this card." + DeletingFrees,
            CardTexts.DeleteCardQuestion(Ask(Bionicle, []) with { Installed = "Bionicle", Empty = true, HoldsSaves = false }).Body);
    }

    [Fact]
    public void ACardAGameUsesNamesItInTheTitleAndSaysWhatItLoses()
    {
        const string BacksUp = " Loadout backs up the whole card to this PC first, then deletes it.";
        var question = CardTexts.DeleteCardQuestion(Ask(OplKh2, [Kh2]));
        Assert.Equal(
            ("Delete the card Kingdom Hearts II uses?", "The game stays on the PS2, but it won't find these saves any more." + BacksUp + Frees),
            (question.Title, question.Body));

        var empty = Ask(OplKh2, [Kh2]) with { Empty = true, HoldsSaves = false };
        Assert.Equal("It's empty. The game stays on the PS2, and saves to the memory card in slot 1 instead." + DeletingFrees, CardTexts.DeleteCardQuestion(empty).Body);
        question = CardTexts.DeleteCardQuestion(empty with { Users = [Kh2 with { Slot = 1 }] });
        Assert.Equal(
            ("Delete the card Kingdom Hearts II uses in slot 2?", "It's empty. The game stays on the PS2, and saves to the memory card in slot 2 instead." + DeletingFrees),
            (question.Title, question.Body));

        // Only locked parts or a file on it: no saves the game would miss.
        Assert.StartsWith("The game stays on the PS2, and saves to the memory card in slot 1 instead. Loadout backs up", CardTexts.DeleteCardQuestion(Ask(OplKh2, [Kh2]) with { HoldsSaves = false }).Body, StringComparison.Ordinal);

        question = CardTexts.DeleteCardQuestion(Ask(OplKh2, [Jak3, Kh2, Ratchet]));
        Assert.Equal(
            ("Delete the card 3 games use?", "Jak 3, Kingdom Hearts II and Ratchet & Clank use it. The games stay on the PS2, but they won't find these saves any more." + BacksUp + Frees),
            (question.Title, question.Body));
        CardUser[] six = [Jak3, Kh2, Ratchet, Ffx, new(Id("SLUS-20001"), "X", 0), new(Id("SLUS-20002"), "Y", 0)];
        Assert.StartsWith("Jak 3, Kingdom Hearts II and 4 more games use it. ", CardTexts.DeleteCardQuestion(Ask(OplKh2, six)).Body, StringComparison.Ordinal);
        Assert.Equal(
            "It's empty. Jak 3 and Kingdom Hearts II use it. The games stay on the PS2, and save to the PS2's memory cards instead." + DeletingFrees,
            CardTexts.DeleteCardQuestion(empty with { Users = [Jak3, Kh2 with { Slot = 1 }] }).Body);
    }

    [Fact]
    public void ACardThatCantBeReadAndAGameThatIsntKnownAreSaid()
    {
        // The whole card can go back from its backup, though none of its saves alone.
        const string CantRead = "Loadout can't read this card, so it can't list its saves, or copy any out of the backup later, only put the whole card back. Loadout backs up the whole card to this PC first, then deletes it.";
        var unread = Ask(Bionicle, []) with { CantRead = true, HoldsSaves = false, Items = [] };
        Assert.Equal(("No game on the PS2 uses it. " + CantRead + Frees, "_Back up and delete"), (CardTexts.DeleteCardQuestion(unread).Body, CardTexts.DeleteCardQuestion(unread).Confirm));
        Assert.Equal("The game stays on the PS2. " + CantRead + Frees, CardTexts.DeleteCardQuestion(unread with { Users = [Kh2] }).Body);

        // One whose check fails and that lists no save: the same, as what is on it can't be told either.
        const string CantList = "Its files don't add up, so Loadout can't list its saves, or copy any out of the backup later, only put the whole card back. Loadout backs up the whole card to this PC first, then deletes it.";
        var unlisted = Ask(Bionicle, []) with { Unlisted = true, HoldsSaves = false, Items = [] };
        Assert.Equal(("No game on the PS2 uses it. " + CantList + Frees, "_Back up and delete"), (CardTexts.DeleteCardQuestion(unlisted).Body, CardTexts.DeleteCardQuestion(unlisted).Confirm));
        Assert.Equal("The game stays on the PS2. " + CantList + Frees, CardTexts.DeleteCardQuestion(unlisted with { Users = [Kh2] }).Body);

        // Nor the whole card, where Loadout Bay can't make a card of its file's name.
        Assert.All(
            [unread with { CanGoBack = false }, unlisted with { CanGoBack = false }],
            ask => Assert.Contains(" can't list its saves, or copy any out of the backup later. Loadout backs up ", CardTexts.DeleteCardQuestion(ask).Body, StringComparison.Ordinal));

        const string Jak = "Loadout couldn't read Jak 3's OPL settings, so it can't tell whether that game uses this card.";
        Assert.Equal(
            Jak + " Loadout backs up the whole card to this PC first, then deletes it." + Frees,
            CardTexts.DeleteCardQuestion(Ask(Bionicle, []) with { Unread = ["Jak 3"] }).Body);
        Assert.Equal("It's empty. " + Jak + DeletingFrees, CardTexts.DeleteCardQuestion(Ask(Bionicle, []) with { Unread = ["Jak 3"], Empty = true, HoldsSaves = false }).Body);

        // Beside the game that does use it, the other isn't left out.
        Assert.Contains(" any more. " + Jak + " Loadout backs up", CardTexts.DeleteCardQuestion(Ask(OplKh2, [Kh2]) with { Unread = ["Jak 3"] }).Body, StringComparison.Ordinal);
        Assert.Equal("Loadout couldn't read the OPL settings of Jak 3 and Bionicle, so it can't tell whether they use this card.", CardTexts.UsersUnread(["Jak 3", "Bionicle"]));
    }

    [Fact]
    public void TheNewsSayWhereTheGamesSaveNowAndWhereTheBackupIs()
    {
        const long Free = 19_083_821;
        Assert.Equal(
            new CardNews(CardNewsKind.Ok, "OPL's card for Bionicle is deleted", "Its backup is under WHOLE-CARD BACKUPS. 18.1 MB is free for game cards."),
            CardTexts.CardDeleted(Bionicle, [], Free, backedUp: true));
        Assert.Equal("Its backup is under WHOLE-CARD BACKUPS.", CardTexts.CardDeleted(Bionicle, [], null, backedUp: true).Detail);
        Assert.Equal(
            "Its 3 games now save to the memory card in slot 1. Its backup is under WHOLE-CARD BACKUPS. 18.1 MB is free for game cards.",
            CardTexts.CardDeleted(OplKh2, [Jak3, Kh2, Ratchet], Free, backedUp: true).Detail);
        Assert.Equal(
            "Loadout couldn't change the OPL settings of Jak 3 and Kingdom Hearts II: The PS2's disk is full. OPL says their card is missing when the games start; Give memory cards… gives them a new one.",
            CardTexts.CardDeletedSettingsNot(OplKh2, ["Jak 3", "Kingdom Hearts II"], "The PS2's disk is full.", givesNew: true).Detail);

        // Give memory cards… looks at slot 1 alone.
        Assert.EndsWith(" OPL says its card is missing when the game starts.", CardTexts.CardDeletedSettingsNot(OplKh2, ["Jak 3"], "x", givesNew: false).Detail, StringComparison.Ordinal);
        Assert.Equal(
            "The card goes back to the PS2's hard disk with its 3 saves, as it was. Leave the PS2 on until it's done.",
            CardTexts.PutCardBackQuestion(Bionicle, 3, []).Body);
        Assert.Equal("The card goes back to the PS2's hard disk with its save, as it was. Leave the PS2 on until it's done.", CardTexts.PutCardBackQuestion(Bionicle, 1, []).Body);
        Assert.Equal(("Its save is on it again.", "It is as it was."), (CardTexts.CardIsBack(Bionicle, 1, []).Detail, CardTexts.CardIsBack(Bionicle, 0, []).Detail));
        Assert.Equal("Its 3 saves are on it again, and Kingdom Hearts II uses it.", CardTexts.CardIsBack(OplKh2, 3, [Kh2]).Detail);
        Assert.Equal("Its save is on it again, and its 2 games use it.", CardTexts.CardIsBack(OplKh2, 1, [Jak3, Kh2]).Detail);

        // It undoes, it doesn't threaten: no warning triangle. Cancel stays the default.
        Assert.Equal((CardQuestionKind.Question, false, true), CardTexts.PutCardBackQuestion(Bionicle, 1, []) is var asks ? (asks.Kind, asks.Destructive, asks.CancelIsDefault) : default);
        Assert.Equal("Its 2 games use it again.", CardTexts.CardIsBack(OplKh2, 0, [Jak3, Kh2]).Detail);
    }

    // Once a game has a card again, the news that its card is deleted, and offers to put it back, is so no more.
    [Fact]
    public void OnceAGameHasANewCardTheDeletesNewsSaysThat()
    {
        OplCardBack Back(int saves, params CardUser[] users) => new("SLUS_210.05_0", @"C:\Saves\x.ps2", null, saves, users, []);
        var source = new CardSource(CardSourceKind.OplOnHdd, "c0ffee|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", OplKh2);
        CardNews? Now(OplCardBack back, IReadOnlyList<CardGame> games, params string[] cards) => PutBackOffers.InsteadOf(
            new CardNewsLink(CardNewsLinkKind.PutCardBack, CardTexts.PutItBackLink) { Card = source, CardBack = back }, games, [.. cards.Select(card => new OplCardShown(card, 8 << 20, null))]);
        var given = new CardNews(CardNewsKind.Ok, "Kingdom Hearts II has a new card now", "Its old card's backup is under WHOLE-CARD BACKUPS: Copy to… puts its saves on the new card.");

        // A card of the same name, as Give memory cards… makes; or another one its settings name in that slot, in any case.
        Assert.Equal(given, Now(Back(3, Kh2), [], "SCUS_973.30_0", "slus_210.05_0"));
        Assert.Equal(given, Now(Back(3, Jak3, Kh2), [new CardGame(Kh2.Id, "Kingdom Hearts II", "Mine")], "MINE"));
        Assert.Equal(given with { Detail = "Its old card's backup is under WHOLE-CARD BACKUPS." }, Now(Back(0, Kh2), [], "SLUS_210.05_0"));
        Assert.Equal("Kingdom Hearts II has a new card now", Now(Back(3), [], "SLUS_210.05_0")?.Headline);

        // None yet: no card, one its settings name that isn't there, one in the other slot, one of another game's.
        Assert.Null(Now(Back(3, Kh2), [new CardGame(Kh2.Id, "Kingdom Hearts II", null)], "SCUS_973.30_0"));
        Assert.Null(Now(Back(3, Kh2), [new CardGame(Kh2.Id, "Kingdom Hearts II", "Mine")], "SCUS_973.30_0"));
        Assert.Null(Now(Back(3, Kh2), [new CardGame(Kh2.Id, "Kingdom Hearts II", null) { NamedCard2 = "Mine" }], "Mine"));
        Assert.Null(Now(Back(3, Kh2), [new CardGame(Jak3.Id, "Jak 3", "Mine")], "Mine"));
        Assert.Null(PutBackOffers.InsteadOf(null, [], [new OplCardShown("SLUS_210.05_0", 8 << 20, null)]));
        Assert.Null(PutBackOffers.InsteadOf(new CardNewsLink(CardNewsLinkKind.ShowCard, "Show x") { Card = source }, [], [new OplCardShown("SLUS_210.05_0", 8 << 20, null)]));

        // A card only an open record lists isn't there.
        Assert.Null(PutBackOffers.InsteadOf(
            new CardNewsLink(CardNewsLinkKind.PutCardBack, "x") { Card = source, CardBack = Back(3, Kh2) }, [], [new OplCardShown("SLUS_210.05_0", 0, null, Missing: true)]));
    }

    // The delete's progress says what the user asked for, not a path.
    [Fact]
    public void TheBackupsProgressSaysThatTheDeleteFollows() => Assert.Equal(
        ("Backing up OPL's card for Bionicle", "Loadout deletes it once it's backed up. Cancel leaves the card as it is.", "Backing up a card"),
        CardTexts.BackingUpToDelete(Bionicle) is var busy ? (busy.Headline, busy.Detail, busy.RailLine) : default);

    [Fact]
    public void ItsBackupCancelAndClosingHaveTheirWords()
    {
        Assert.Equal("Stops the backup before the card is deleted; the card stays on the PS2 as it is.", CardTexts.CancelTipFor(CardCancelKind.DeleteCard));
        var stop = CardTexts.StopQuestion(Bionicle, CardCancelKind.DeleteCard)!;
        Assert.Equal(
            ("Stop deleting OPL's card for Bionicle?", "Loadout is backing it up before deleting it. If it stops now, the card stays on the PS2 as it is.", "_Stop and close", "Keep deleting"),
            (stop.Title, stop.Body, stop.Confirm, stop.Cancel));
        Assert.DoesNotContain("back", CardTexts.StopQuestion(Bionicle, CardCancelKind.DeleteEmptyCard)!.Body, StringComparison.Ordinal);

        var made = new DateTimeOffset(new DateTime(2026, 12, 17, 16, 5, 0, DateTimeKind.Local));
        Assert.Equal("A backup of the whole card, made 17 Dec 2026, 16:05 before deleting it · 3 saves", CardTexts.WholeCardLine(made, 3, WholeCardReason.BeforeDelete));
        Assert.EndsWith(
            " It is the only copy of what OPL's card for Bionicle held before it was deleted.",
            CardTexts.DeleteWholeCardQuestion("OPL SLUS_207.45_0 · 2026-12-17 16.05.ps2", Bionicle, WholeCardReason.BeforeDelete).Body,
            StringComparison.Ordinal);
    }

    // The plan names the game as the list names its card, lists the first 8 saves, and keeps what the question said.
    [Fact]
    public void ThePlanAsksAsTheListNamesTheCard()
    {
        var source = new CardSource(CardSourceKind.OplOnHdd, "c0ffee|Mine", "Bionicle (Europe)", "OPL Mine", "OPL's card for Bionicle (Europe)");
        var user = new CardUser(Id("SLES-52318"), "Bionicle", 0);
        var rows = Enumerable.Range(0, 11).Select(at => new SaveRow("SAVE" + at, null, 10, null, [], null)).ToList();
        var read = new CardRead(CardState.Ready, 4_000, 8_000, rows, null, CardTexts.FilesDontAddUp, null);
        var card = CardActions.Target(new FakeCard(source), read, []);

        var plan = CardActions.PlanDeleteCard(card, new CardUse(true, [user], []), 8 << 20, Listed, _ => null);

        Assert.Equal("Delete the card Bionicle (Europe) uses?", plan.Question.Title);
        Assert.Equal(9, plan.Question.Items.Count);
        Assert.Equal("and 3 more", plan.Question.Items[^1]);

        // Each save with its day, which helps to decide, never its size.
        var dated = CardActions.PlanDeleteCard(
            CardActions.Target(new FakeCard(source), read with { Saves = [rows[0] with { Modified = new DateTime(2026, 10, 30, 12, 0, 0, DateTimeKind.Utc) }, rows[1]] }, []), new CardUse(true, [user], []), 8 << 20, Listed, _ => null);
        Assert.Equal(["SAVE0 · 30 Oct 2026", "SAVE1"], dated.Question.Items);

        // A damaged card can be put back from its backup, but not one whose file's name Loadout Bay can't make.
        string Damaged(string name) => CardActions.PlanDeleteCard(
            CardActions.Target(new FakeCard(source with { Key = "c0ffee|" + name }), read with { Saves = [], Problem = "x" }, []), new CardUse(true, [], []), 8 << 20, Listed, _ => null).Question.Body;
        Assert.Contains(", only put the whole card back.", Damaged("SLUS_207.45_0"), StringComparison.Ordinal);
        Assert.DoesNotContain("put the whole card back", Damaged("SLUS_207.45;_0"), StringComparison.Ordinal);
        var choice = plan.Choice(0, false);
        Assert.Equal((8 << 20, Listed, false, "Bionicle (Europe)"), (choice.Size, choice.Modified, choice.Empty, Assert.Single(choice.Use.Users).Title));

        // With ECC the card is no larger, and only an OPL card on the PS2's hard disk is deleted.
        Assert.Contains(" frees 8 MB ", CardActions.PlanDeleteCard(card, new CardUse(true, [], []), 8_650_752, null, _ => null).Question.Body, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => CardActions.PlanDeleteCard(CardActions.Target(new FakeCard(source, CardKind.OplOnDrive), read, []), new CardUse(true, [], []), 8 << 20, null, _ => null));
    }

    // ---- At the card ----

    [Fact]
    public void TheMenuHasItOnEveryOplCardOfTheHardDiskTheHeadingOnlyOnOneNoGameUses()
    {
        var on = new CardCommandState(
            CardCommand.DeleteCard,
            "_Delete this card…",
            "Deletes this card from the PS2's hard disk, after backing up the whole card to this PC. The game, and the memory cards in the PS2's slots, stay as they are.",
            true,
            null);
        var used = CardPane.Of(Pane(new CardUse(true, [Kh2], [])));
        Assert.Equal([CardCommand.BackUpWholeCard, CardCommand.Format, CardCommand.DeleteCard, CardCommand.ShowInFiles], used.Menu.Select(item => item.Command));

        // A thin line between the safe item and those that take saves away.
        Assert.Equal([false, true, false, true], used.Menu.Select(item => item.StartsGroup));
        Assert.Equal(on, used.Menu[2]);
        Assert.DoesNotContain(used.Links, link => link.Command == CardCommand.DeleteCard);

        var unused = CardPane.Of(Pane(new CardUse(true, [], [])));
        Assert.Equal([CardCommand.BackUpWholeCard, CardCommand.DeleteCard], unused.Links.Select(link => link.Command));
        Assert.Equal(on with { Label = "Delete th_is card…" }, unused.Links[1]);
        Assert.DoesNotContain(CardPane.Of(Pane(new CardUse(true, [], ["Jak 3"]))).Links, link => link.Command == CardCommand.DeleteCard);

        // After the card's other commands come its way out and the rest; a drive's card, PCSX2's and the memory cards have none.
        Assert.Equal(
            [CardCommand.BackUpWholeCard, CardCommand.Format, CardCommand.DeleteCard, CardCommand.ShowInFiles, CardCommand.WayOut],
            CardPane.Of(Pane(new CardUse(true, [Kh2], [])) with { WayOut = true }).Menu.Select(item => item.Command));
        foreach (var kind in new[] { CardItemKind.OplOnDrive, CardItemKind.Pcsx2, CardItemKind.MemoryCard })
        {
            Assert.DoesNotContain(CardPane.Of(Pane(new CardUse(true, [], [])) with { Kind = kind }).Menu, item => item.Command == CardCommand.DeleteCard);
        }
    }

    [Fact]
    public void ItIsOffWithWhyAtTheCard()
    {
        var known = new CardUse(true, [Kh2], []);
        var unread = new CardUse(false, [], []);
        string? Why(CardPaneInput input)
        {
            var item = CardPane.Of(input).Menu.Single(each => each.Command == CardCommand.DeleteCard);
            Assert.Equal(item.Reason is null, item.IsEnabled);
            return item.Reason;
        }

        Assert.Equal(CardTexts.WaitForPage, Why(Pane(known) with { Busy = CardTexts.WaitForPage }));
        Assert.Equal("Connect again first: Loadout couldn't read the installed games, so it can't tell who uses this card.", Why(Pane(unread)));
        Assert.Equal("Reading…", Why(Pane(unread) with { GamesReading = true }));
        Assert.Equal("Reading…", Why(Pane(known) with { Read = null }));
        var cut = Pane(known) with { Read = Read() with { ReadOnlyReason = CardTexts.DriveNotPutRight } };
        Assert.Equal("Connect again first: a change to this card didn't finish.", Why(cut));
        Assert.Equal("Choose Use the card as it is… first: a change to this card didn't finish.", Why(cut with { WayOut = true }));
        Assert.Equal("Connect again first: a change to this card didn't finish.", Why(Pane(known) with { Missing = true, Read = null }));
        Assert.Equal(CardTexts.NoSavesFolder, Why(Pane(known) with { SavesFolderProblem = "It isn't there." }));
        Assert.StartsWith("Loadout only reads OPL's card for Kingdom Hearts II: it can't tell this PS2", Why(Pane(known) with { Card = new FakeCard(new CardSource(CardSourceKind.Unknown, "", "Kingdom Hearts II", "OPL x", OplKh2)) }), StringComparison.Ordinal);

        // Not a reason: an empty card needs no backup; a card only read for its file's name or its files that don't add up, one
        // that can't be read, and one game whose settings couldn't be.
        Assert.Null(Why(Pane(known) with { SavesFolderProblem = "It isn't there.", Read = Read() with { Saves = [] } }));
        Assert.Null(Why(Pane(known) with { Read = Read() with { ReadOnlyReason = CardTexts.OplNameOnlyRead } }));
        Assert.Null(Why(Pane(known) with { Read = Read() with { ReadOnlyReason = CardTexts.FilesDontAddUp } }));
        Assert.Null(Why(Pane(known) with { Read = new CardRead(CardState.CantRead, null, null, [], null, null, "It isn't one.") }));
        Assert.Null(Why(Pane(new CardUse(true, [], ["Jak 3"]))));
        Assert.Equal("Loadout only reads this card, because of its file's name. You can copy its saves to another card, or delete the card.", CardTexts.OplNameOnlyRead);
    }

    [Fact]
    public void ItsLinkHasAnAccessKeyOfItsOwnInTheView()
    {
        var pane = CardPane.Of(Pane(new CardUse(true, [], [])) with { WayOut = true });
        List<string> labels =
        [
            .. pane.Links.Select(link => link.Label), CardTexts.BackUpButton, CardTexts.CopyToButton, CardTexts.RestoreButton, CardTexts.DeleteButton, CardTexts.AddButton,
            CardTexts.ShowAllLink, CardTexts.ShowTheBackupsButton,
        ];
        var keys = labels.Select(QuestionKeys.Of).OfType<char>().ToList();
        Assert.True(keys.Count == keys.Distinct().Count(), string.Join(" | ", labels));
        var menu = pane.Menu.Select(item => QuestionKeys.Of(item.Label)).ToList();
        Assert.Equal(menu.Count, menu.Distinct().Count());
    }

    // The next card of the group takes the place of one that went, the one above when it was the last, and memory card 1 when the
    // group is gone, never a card of another place.
    [Fact]
    public void TheCardSelectedAfterADeleteIsTheNextOfItsGroup()
    {
        var input = new CardListInput
        {
            Ps2 = Ps2Shown.Read,
            OplCards = [new OplCardShown("A", 8 << 20, null), new OplCardShown("B", 8 << 20, null), new OplCardShown("C", 8 << 20, null)],
            Pcsx2 = [new Pcsx2Shown(new Pcsx2Card(@"C:\PCSX2\memcards\Mcd001.ps2", false, "Mcd001", "Slot 1"), null, false)],
        };
        var before = CardList.Build(input);
        string Picked(string gone, params string[] left) =>
            CardList.Pick(CardList.Build(input with { OplCards = [.. input.OplCards.Where(card => left.Contains(card.Name))] }), CardList.OplKey(gone), CardList.OplKey(gone), before);

        Assert.Equal(CardList.OplKey("C"), Picked("B", "A", "C"));
        Assert.Equal(CardList.OplKey("B"), Picked("C", "A", "B"));
        Assert.Equal(CardList.SlotKey(0), Picked("B"));
    }

    // A card in slot 2 alone is the game's card too: the column shows it, its tooltip says where it is, and Give memory
    // cards… still offers one for slot 1. With a card in slot 1 that one shows.
    [Fact]
    public void TheColumnShowsACardInSlotTwoAlone()
    {
        var slot2 = MemoryCardStatus.None with { Card2 = "SLUS_212.69_1", Card2There = true, Card2Bytes = 16 << 20 };
        Assert.Equal(("16 MB, slot 2", "VMC/SLUS_212.69_1.bin, in slot 2. Give memory cards makes one for slot 1."), (slot2.Label, slot2.Detail));
        Assert.True(Row("Bully", "SLUS-21269", slot2).CanGetMemoryCard);

        var gone = slot2 with { Card2There = false, Card2Bytes = 0 };
        Assert.Equal(("Missing, slot 2", "The game's OPL settings name VMC/SLUS_212.69_1.bin in slot 2, which is not on the PS2. Give memory cards makes one for slot 1."), (gone.Label, gone.Detail));
        Assert.Equal(("–", "No memory card. Give memory cards makes one."), (MemoryCardStatus.None.Label, MemoryCardStatus.None.Detail));
        Assert.Equal("8 MB", (slot2 with { Kind = MemoryCardKind.Present, Card = "SLUS_212.69_0", Bytes = 8 << 20 }).Label);

        // As a job leaves the card, its size comes with it.
        var bully = new CardUser(Id("SLUS-21269"), "Bully", 1);
        Assert.Equal("8 MB, slot 2", new OplCardNow("SLUS_212.69_1", 8 << 20, [bully]).Of(Row("Bully", "SLUS-21269", MemoryCardStatus.None)).MemoryCard!.Label);
        Assert.Equal("–", new OplCardNow("SLUS_212.69_1", null, []).Of(Row("Bully", "SLUS-21269", slot2)).MemoryCard!.Label);
    }

    // A change of OPL's VMC folder on the Files tab: Installed Games' rows say which cards are there, by the settings' names, which stay.
    [Fact]
    public void AGamesRowFollowsTheVmcFolder()
    {
        var both = new MemoryCardStatus(MemoryCardKind.Present, "SLUS_210.05_0", 8 << 20, ["Jak 3"]) { Card2 = "OTHER_1" };
        IReadOnlyList<InstalledGameRow> rows =
        [
            Row("Kingdom Hearts II", "SLUS-21005", both),
            Row("Jak 3", "SCUS-97330", both with { SharedWith = ["Kingdom Hearts II"], Card2 = null }),
            Row("Bully", "SLUS-21269", MemoryCardStatus.None),
            Row("Bionicle", "SLUS-20819", null!),
        ];

        // Nothing changed: each row is the same object, as one replaced leaves the selection.
        Assert.All(CardGames.WithCards(rows, [("SLUS_210.05_0", 8 << 20, null)]).Zip(rows), pair => Assert.Same(pair.Second, pair.First));

        var gone = CardGames.WithCards(rows, [("OTHER_1", 16 << 20, null)]);
        var (kh2, jak3) = (gone[0].MemoryCard!, gone[1].MemoryCard!);
        Assert.Equal((MemoryCardKind.Missing, "SLUS_210.05_0", 0L, true, 16L << 20), (kh2.Kind, kh2.Card, kh2.Bytes, kh2.Card2There, kh2.Card2Bytes));
        Assert.Equal((MemoryCardKind.Missing, true), (jak3.Kind, gone[1].CanGetMemoryCard));
        Assert.Same(rows[2], gone[2]);
        Assert.Same(rows[3], gone[3]);

        // Put back, or another size: as it was, with the games that share it.
        var back = CardGames.WithCards(gone, [("slus_210.05_0", 32 << 20, null)]);
        (kh2, jak3) = (back[0].MemoryCard!, back[1].MemoryCard!);
        Assert.Equal((MemoryCardKind.Present, 32L << 20, "Jak 3", false), (kh2.Kind, kh2.Bytes, Assert.Single(kh2.SharedWith!), kh2.Card2There));
        Assert.Equal("Kingdom Hearts II", Assert.Single(jak3.SharedWith!));
    }

    // Installed Games' rows follow at once, so Give memory cards… is offered for a game left without a card.
    [Fact]
    public void AGamesRowFollowsItsCard()
    {
        var kh2 = Row("Kingdom Hearts II", "SLUS-21005", new MemoryCardStatus(MemoryCardKind.Present, "SLUS_210.05_0", 8 << 20, ["Jak 3"]) { Card2 = "OTHER_1" });
        var jak3 = Row("Jak 3", "SCUS-97330", new MemoryCardStatus(MemoryCardKind.Present, "SCUS_973.30_0", 8 << 20) { Card2 = "SLUS_210.05_0" });
        var gone = new OplCardNow("SLUS_210.05_0", null, []);

        Assert.Equal((MemoryCardKind.None, null, "OTHER_1", true), (gone.Of(kh2).MemoryCard!.Kind, gone.Of(kh2).MemoryCard!.Card, gone.Of(kh2).MemoryCard!.Card2, gone.Of(kh2).CanGetMemoryCard));
        Assert.Equal((MemoryCardKind.Present, "SCUS_973.30_0", null), (gone.Of(jak3).MemoryCard!.Kind, gone.Of(jak3).MemoryCard!.Card, gone.Of(jak3).MemoryCard!.Card2));

        // Its settings couldn't be changed: OPL finds no card there. Put back, it is as it was.
        Assert.Equal(MemoryCardKind.Missing, (gone with { Users = [Kh2] }).Of(kh2).MemoryCard!.Kind);
        var back = new OplCardNow("SLUS_210.05_0", 8 << 20, [Kh2, Jak3]).Of(gone.Of(kh2)).MemoryCard!;
        Assert.Equal((MemoryCardKind.Present, "SLUS_210.05_0", "OTHER_1", "Jak 3"), (back.Kind, back.Card, back.Card2, Assert.Single(back.SharedWith!)));

        // Put back by a backup that knows no game: one whose settings named the card all the time has it again.
        var named = new OplCardNow("SLUS_210.05_0", 8 << 20, []) { Back = true };
        var again = named.Of((gone with { Users = [Kh2] }).Of(kh2)).MemoryCard!;
        Assert.Equal((MemoryCardKind.Present, "SLUS_210.05_0", 8L << 20, "OTHER_1"), (again.Kind, again.Card, again.Bytes, again.Card2));
        var second = named.Of(jak3 with { MemoryCard = jak3.MemoryCard! with { Card2There = false } }).MemoryCard!;
        Assert.Equal(("SCUS_973.30_0", "SLUS_210.05_0", true, 8L << 20), (second.Card, second.Card2, second.Card2There, second.Card2Bytes));
        Assert.Equal(MemoryCardKind.None, named.Of(gone.Of(kh2)).MemoryCard!.Kind);

        // A game whose settings aren't known stays so, and one whose settings can't be read now is one.
        Assert.Null(gone.Of(kh2 with { MemoryCard = null }).MemoryCard);
        Assert.Null((gone with { Unread = ["Jak 3"] }).Of(jak3).MemoryCard);
    }

    private static CardDeleteAsk Ask(string card, IReadOnlyList<CardUser> users) =>
        new(card, 8, users, [], null, Empty: false, HoldsSaves: true, CantRead: false, ["KINGDOM HEARTS II · 184 KB"]);

    private static CardRead Read() => new(CardState.Ready, 7_000, 8_000, [new SaveRow("SAVE", null, 10, null, [], null)], null, null, null);

    private static CardPaneInput Pane(CardUse use) => new()
    {
        Kind = CardItemKind.OplOnHdd,
        Name = "Kingdom Hearts II",
        Card = new FakeCard(new CardSource(CardSourceKind.OplOnHdd, "c0ffee|SLUS_210.05_0", "Kingdom Hearts II", "OPL SLUS_210.05_0", OplKh2)),
        Read = Read(),
        CardName = "SLUS_210.05_0",
        Use = use,
    };

    private static InstalledGameRow Row(string title, string id, MemoryCardStatus card) => new("PP." + id + "..TEST", title, id, 0, 0x40, 4, 0x14, 0x200000, MemoryCard: card);

    private static DiscId Id(string text) => DiscId.TryParse(text, out var id) ? id : throw new ArgumentException(text);

    private sealed class FakeCard(CardSource source, CardKind kind = CardKind.OplOnHdd) : ICard
    {
        public CardSource Source => source;

        public CardKind Kind => kind;

        public Task<CardRead> ReadAsync(CancellationToken ct) => throw new NotSupportedException();

        public Task ReadSavesAsync(IReadOnlyList<string> folders, Func<SaveRead, Task> eachSave, CancellationToken ct) => throw new NotSupportedException();

        public Task<WholeRead> ReadWholeAsPs2Async(IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task ApplyAsync(IReadOnlyList<CardOp> ops, IProgress<CardStep>? progress, CancellationToken ct) => throw new NotSupportedException();

        public Task FormatAsync(string? backupFile, CancellationToken ct) => throw new NotSupportedException();
    }
}
