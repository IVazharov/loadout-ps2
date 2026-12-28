using Loadout.Bay;
using Loadout.Files;

namespace Loadout.Cards;

/// <summary>
/// What Delete this card…'s question says: the card in a sentence and its size in MB, who uses it (each game's title as the
/// list names its card, so with its region where two read alike), the games whose settings couldn't be read, the installed game
/// whose card it is by its name though OPL isn't set to it, and what is on it: nothing at all, saves, or a file Loadout can't
/// read as a card; its items as Format… lists them.
/// </summary>
public sealed record CardDeleteAsk(
    string Card,
    int SizeMb,
    IReadOnlyList<CardUser> Users,
    IReadOnlyList<string> Unread,
    string? Installed,
    bool Empty,
    bool HoldsSaves,
    bool CantRead,
    IReadOnlyList<string> Items)
{
    /// <summary>True for a card that lists no save though its files don't add up, so what is on it can't be told (<see cref="CardRead.Unlisted"/>).</summary>
    public bool Unlisted { get; init; }

    /// <summary>False for a card whose file's name Loadout Bay makes no file of, so its backup can't put it back (<see cref="OplCardBack.CanBeMade"/>).</summary>
    public bool CanGoBack { get; init; } = true;
}

/// <summary>
/// The texts of Delete this card… on OPL's game cards on the PS2's hard disk, and of Put it back after it: the
/// menu item and the heading's link with their tooltip and the reasons they are off, the questions, the busy lines with their
/// Cancel and closing, the news, the failures, and what the next Connect says of one cut short.
/// </summary>
public static partial class CardTexts
{
    /// <summary>The right-click menu's Delete this card…, on every OPL game card on the PS2's hard disk.</summary>
    public const string DeleteCardItem = "_Delete this card…";

    /// <summary>The heading's Delete this card…, only on a card no game uses, its access key clear of the toolbar's Delete….</summary>
    public const string DeleteCardLink = "Delete th_is card…";

    /// <summary>The tooltip of both.</summary>
    public const string DeleteCardTip =
        "Deletes this card from the PS2's hard disk, after backing up the whole card to this PC. The game, and the memory cards in the PS2's slots, stay as they are.";

    /// <summary>Why it is off when the list of the installed games couldn't be read.</summary>
    public const string DeleteCardGamesUnread = "Connect again first: Loadout couldn't read the installed games, so it can't tell who uses this card.";

    /// <summary>Why it is off while a change to the card that didn't finish has its record open, with the way out where there is one (<paramref name="wayOut"/>).</summary>
    public static string DeleteCardChangeFirst(bool wayOut) =>
        (wayOut ? "Choose Use the card as it is… first" : "Connect again first") + ": a change to this card didn't finish.";

    /// <summary>
    /// The question (Kind Warn, Destructive, Cancel the default), its title naming who loses the card: "Delete OPL's card for
    /// Bionicle?" of one no game uses, "Delete the card Kingdom Hearts II uses?" ("… uses in slot 2?", so the one in slot 1 isn't
    /// meant), "Delete the card 3 games use?". Its body says first that no game uses it, that its game
    /// is there but not set to it, or that the game stays and won't find these saves; then, with a game whose settings couldn't
    /// be read, that Loadout can't tell; then the backup and the room it frees, and of a card that can't be read or listed, what that means
    /// for its saves, here and in its backup. An empty card isn't backed up.
    /// </summary>
    public static CardQuestion DeleteCardQuestion(CardDeleteAsk ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        var games = ask.Users.DistinctBy(user => user.Id).ToList();
        var title = games switch
        {
            [] => "Delete " + ask.Card + "?",
            [var one] => "Delete the card " + one.Title + " uses" + (ask.Users.All(user => user.Slot == 1) ? " in slot 2" : string.Empty) + "?",
            _ => "Delete the card " + Count(games.Count) + " games use?",
        };
        var unread = ask.Unread.Count == 0 ? null : UsersUnread(ask.Unread);
        var frees = " frees " + Count(ask.SizeMb) + " MB for other games' cards.";
        var said = new List<string?>();
        if (games.Count == 0)
        {
            var nobody = ask.Installed is { } game ? game + " is on the PS2, but OPL isn't set to use this card." : null;
            if (ask.Empty)
            {
                said.AddRange(nobody is null && unread is null ? ["It's empty, and no game on the PS2 uses it."] : ["It's empty.", nobody, unread]);
            }
            else
            {
                said.AddRange(nobody is null && unread is null ? ["No game on the PS2 uses it."] : [nobody, unread]);
            }
        }
        else
        {
            var one = games.Count == 1;
            said.Add(ask.Empty ? "It's empty." : null);
            said.Add(one ? null : GamesShort(games) + " use it.");

            // What the games lose: these saves, where the card shows some; else where they save next.
            said.Add(ask.CantRead || ask.Unlisted ? (one ? "The game stays on the PS2." : "The games stay on the PS2.")
                : ask.HoldsSaves ? (one ? "The game stays on the PS2, but it won't find these saves any more." : "The games stay on the PS2, but they won't find these saves any more.")
                : (one ? "The game stays on the PS2, and saves to " : "The games stay on the PS2, and save to ") + SlotsOf(ask.Users) + " instead.");
            said.Add(unread);
        }

        // No save of such a card can be copied out of its backup, but the whole card can be put back from it.
        const string BacksUp = "Loadout backs up the whole card to this PC first, then deletes it.";
        var later = ", or copy any out of the backup later" + (ask.CanGoBack ? ", only put the whole card back." : ".");
        said.AddRange(
            ask.Empty ? ["Deleting it" + frees]
            : ask.CantRead ? ["Loadout can't read this card, so it can't list its saves" + later, BacksUp, "That" + frees]
            : ask.Unlisted ? ["Its files don't add up, so Loadout can't list its saves" + later, BacksUp, "That" + frees]
            : [BacksUp, "That" + frees]);
        said.Add(LeavePs2On);
        return new CardQuestion(
            title,
            string.Join(" ", said.OfType<string>()),
            CardQuestionKind.Warn,
            Destructive: true,
            CancelIsDefault: true,
            ask.Empty ? "_Delete" : "_Back up and delete",
            Cancel)
        {
            Items = ask.Items,
        };
    }

    /// <summary>
    /// That a game's settings couldn't be read, so a card may be its own: "Loadout couldn't read Jak 3's OPL settings, so it can't
    /// tell whether that game uses this card."; of several, "Loadout couldn't read the OPL settings of Jak 3 and Kingdom Hearts
    /// II, so it can't tell whether they use this card.".
    /// </summary>
    public static string UsersUnread(IReadOnlyList<string> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        return games.Count == 1
            ? "Loadout couldn't read " + games[0] + "'s OPL settings, so it can't tell whether that game uses this card."
            : "Loadout couldn't read the OPL settings of " + ManyShort(games) + ", so it can't tell whether they use this card.";
    }

    /// <summary>The backup's busy line, which says what was asked for, not a path: "Backing up OPL's card for Bionicle" / "Loadout deletes it once it's backed up. …"; the rail's "Backing up a card".</summary>
    public static CardNews BackingUpToDelete(string card) =>
        new(CardNewsKind.Busy, "Backing up " + card, "Loadout deletes it once it's backed up. Cancel leaves the card as it is.") { RailLine = "Backing up a card" };

    /// <summary>The delete's busy line, with no Cancel: "Deleting OPL's card for Bionicle" / to leave the PS2 on; the rail's "Deleting a card".</summary>
    public static CardNews DeletingCard(string card) => new(CardNewsKind.Busy, "Deleting " + card, LeavePs2On)
    {
        RailLine = "Deleting a card",
        NoStop = "Loadout is deleting " + card + ". Wait until it's done: it takes a few seconds.",
    };

    /// <summary>
    /// Done: Ok "OPL's card for Bionicle is deleted" / where the games that used it save now, where its backup is when one was made, and
    /// last the room free for game cards (<paramref name="freeBytes"/>, null when it couldn't be read), which a narrow window may cut.
    /// </summary>
    public static CardNews CardDeleted(string card, IReadOnlyList<CardUser> users, long? freeBytes, bool backedUp)
    {
        ArgumentNullException.ThrowIfNull(users);
        var games = users.DistinctBy(user => user.Id).ToList();
        var now = games switch
        {
            [] => null,
            [var one] => one.Title + " now saves to " + SlotsOf(users) + ".",
            _ => "Its " + Count(games.Count) + " games now save to " + SlotsOf(users) + ".",
        };
        return new(
            CardNewsKind.Ok,
            Sentence(card) + " is deleted",
            string.Join(" ", new[] { now, !backedUp ? null : games.Count == 1 ? OldCardsBackup + "." : ItsBackup, freeBytes is { } free ? MemoryCardBatch.FreeForCards(free) + FreeForGameCards : null }.OfType<string>()));
    }

    /// <summary>
    /// The card deleted, but not its line in the OPL settings of some of the games that used it (<paramref name="games"/>, by
    /// title): Warn "OPL's card for Kingdom Hearts II is deleted" / "Loadout couldn't change Kingdom Hearts II's OPL settings:
    /// &lt;message&gt;. OPL says its card is missing when the game starts; Give memory cards… gives it a new one.", the last part
    /// only for a card in slot 1, which Give memory cards… looks at (<paramref name="givesNew"/>).
    /// </summary>
    public static CardNews CardDeletedSettingsNot(string card, IReadOnlyList<string> games, string message, bool givesNew)
    {
        ArgumentNullException.ThrowIfNull(games);
        var one = games.Count == 1;
        return new(
            CardNewsKind.Warn,
            Sentence(card) + " is deleted",
            SettingsNotChanged(games, message) + " OPL says " + (one ? "its card is missing when the game starts" : "their card is missing when the games start")
                + (givesNew ? "; Give memory cards… gives " + (one ? "it" : "them") + " a new one." : "."));
    }

    /// <summary>Cancelled before anything was deleted: Warn "Deleting stopped" / "OPL's card for Bionicle is still on the PS2, as it was.".</summary>
    public static CardNews DeletingCardStopped(string card) => new(CardNewsKind.Warn, "Deleting stopped", Sentence(card) + " is still on the PS2, as it was.");

    /// <summary>No backup could be made, so nothing was deleted: Error "OPL's card for Bionicle wasn't deleted" / "Loadout couldn't back it up to this PC first: &lt;message&gt;. Check the saves backups folder in Settings.".</summary>
    public static CardNews CardNotDeletedNoBackup(string card, string message) =>
        NotDeleted(CardNewsKind.Error, card, "Loadout couldn't back it up to this PC first: " + Bare(message) + ". Check the saves backups folder in Settings.");

    /// <summary>
    /// The job's record couldn't be kept, so nothing was deleted: the same Error / "Loadout couldn't note on this PC what it was
    /// about to do: &lt;message&gt;.", and where its backup is when one was made.
    /// </summary>
    public static CardNews CardNotDeletedNoRecord(string card, string message, bool backedUp) =>
        NotDeleted(CardNewsKind.Error, card, "Loadout couldn't note on this PC what it was about to do: " + Bare(message) + "." + (backedUp ? " " + ItsBackup : string.Empty));

    /// <summary>
    /// The card didn't read for its backup: the same Error / "Loadout couldn't read it to back it up first: &lt;message&gt;.", and with
    /// the connection lost (<paramref name="lost"/>) what to do, as after a later cut.
    /// </summary>
    public static CardNews CardNotDeletedNotRead(string card, string message, bool lost = false) =>
        NotDeleted(CardNewsKind.Error, card, "Loadout couldn't read it to back it up first: " + Bare(message) + "." + (lost ? ConnectAndTryAgain : string.Empty));

    /// <summary>Who uses it couldn't be read again right before: the same Error / "Loadout couldn't read who uses it: &lt;message&gt;.", with what to do as above.</summary>
    public static CardNews CardNotDeletedUsersNotRead(string card, string message, bool lost = false) =>
        NotDeleted(CardNewsKind.Error, card, "Loadout couldn't read who uses it: " + Bare(message) + "." + (lost ? ConnectAndTryAgain : string.Empty));

    /// <summary>
    /// The delete failed with the card there as it was: the same Error / "&lt;message&gt;. The card is as it was, and Kingdom
    /// Hearts II still uses it.".
    /// </summary>
    public static CardNews CardNotDeleted(string card, string message, IReadOnlyList<CardUser> users) =>
        NotDeleted(CardNewsKind.Error, card, Bare(message) + ". The card is as it was" + (StillUsed(users) is { } still ? ", and " + still : string.Empty) + ".");

    /// <summary>Why a delete Loadout Bay said it made failed, when its folder still lists the card.</summary>
    public const string StillThereAfterDelete = "The card is still there after Loadout deleted it";

    /// <summary>A change that didn't finish came since the list was read: Warn "… wasn't deleted" / its reason at the control.</summary>
    public static CardNews CardNotDeletedChangeFirst(string card) => NotDeleted(CardNewsKind.Warn, card, DeleteCardChangeFirst(wayOut: false));

    /// <summary>It isn't known which partition OPL uses (<see cref="LoadoutBayClient.WhyOplWaitsAsync"/>): Warn "… wasn't deleted" / that reason.</summary>
    public static CardNews CardNotDeletedYet(string card, string why) => NotDeleted(CardNewsKind.Warn, card, why);

    /// <summary>The same for Put it back… (OK only): "OPL's card for Kingdom Hearts II can't go back now" / that reason.</summary>
    public static CardQuestion CardBackNotYet(string card, string why) => Refused(Sentence(card) + " can't go back now", why + " " + BackupStays);

    /// <summary>A game uses it now that the question didn't name: Warn "OPL's card for Bionicle wasn't deleted" / "Bionicle uses it now. Loadout read the cards again and changed nothing.".</summary>
    public static CardNews CardUsedNow(string card, IReadOnlyList<CardUser> users)
    {
        ArgumentNullException.ThrowIfNull(users);
        var games = users.DistinctBy(user => user.Id).ToList();
        return NotDeleted(CardNewsKind.Warn, card, GamesShort(games) + (games.Count == 1 ? " uses it now. " : " use it now. ") + ReadAgainNothingChanged);
    }

    /// <summary>A game's settings can't be read now that could be for the question: the same Warn / that Loadout can't tell.</summary>
    public static CardNews CardUsersUnreadNow(string card, IReadOnlyList<string> games) => NotDeleted(CardNewsKind.Warn, card, UsersUnread(games) + " " + ReadAgainNothingChanged);

    /// <summary>Not there any more: Warn "OPL's card for Bionicle isn't there any more" / "Loadout read the cards again.".</summary>
    public static CardNews CardGone(string card) => new(CardNewsKind.Warn, Sentence(card) + " isn't there any more", "Loadout read the cards again.");

    /// <summary>The connection lost, or Loadout Bay's answers failing, once the delete began: Error "OPL's card for Bionicle may not be deleted" / what cut it, where its backup is, and that the next Connect checks it.</summary>
    public static CardNews CardMayNotBeDeleted(string card, bool backedUp, string? message = null) => new(
        CardNewsKind.Error,
        Sentence(card) + " may not be deleted",
        (message is null ? "The connection was lost while Loadout was deleting it." : Bare(message) + ".") + (backedUp ? " " + ItsBackup : string.Empty) + " Choose Connect again: Loadout checks the card.");

    /// <summary>At the next Connect, the card gone: Ok "OPL's card for Bionicle is deleted" / "The connection was lost just after Loadout deleted it. Its backup is under WHOLE-CARD BACKUPS.".</summary>
    public static CardNews CardDeletedAfterAll(string card, bool backedUp) => new(
        CardNewsKind.Ok,
        Sentence(card) + " is deleted",
        "The connection was lost just after Loadout deleted it." + (backedUp ? " " + ItsBackup : string.Empty));

    /// <summary>At the next Connect, the card still there: Warn "OPL's card for Bionicle wasn't deleted" / "The PS2 went off or the connection was lost first. The card is as it was; choose Delete this card… to try again." and who still uses it.</summary>
    public static CardNews CardNotDeletedAfterAll(string card, IReadOnlyList<CardUser> users) => NotDeleted(
        CardNewsKind.Warn,
        card,
        "The PS2 went off or the connection was lost first. The card is as it was; choose Delete this card… to try again." + (StillUsed(users) is { } still ? " " + Sentence(still) + "." : string.Empty));

    /// <summary>
    /// At the next Connect, another card of its name there, made since or changed since: left as it is, with the games' settings:
    /// Warn "OPL's card for Bionicle is on the PS2" / "The PS2 went off or the connection was lost while
    /// Loadout was deleting it, and the card there now holds something else, so Loadout left it as it is. …".
    /// </summary>
    public static CardNews CardChangedSinceDelete(string card, bool backedUp) => new(
        CardNewsKind.Warn,
        Sentence(card) + " is on the PS2",
        "The PS2 went off or the connection was lost while Loadout was deleting it, and the card there now holds something else, so Loadout left it as it is."
            + (backedUp ? " The one before is under WHOLE-CARD BACKUPS." : string.Empty));

    /// <summary>At the next Connect, the card couldn't be checked, its record kept: Error "Loadout couldn't check OPL's card for Bionicle" / why.</summary>
    public static CardNews CardDeleteNotChecked(string card, string reason) => new(
        CardNewsKind.Error,
        "Loadout couldn't check " + card,
        "The PS2 went off or the connection was lost while Loadout was deleting it. " + Said(reason) + " Connect again to try once more.");

    /// <summary>
    /// Use the card as it is… for a card whose delete was cut short and that no Connect could check (Kind Warn, Cancel the default): the same title and buttons as after any change that didn't finish (<see cref="UseAsItIsQuestion"/>).
    /// </summary>
    public static CardQuestion UseAsItIsDeleteQuestion(string card) => UseAsItIsQuestion(card) with
    {
        Body = "Deleting this card didn't finish, and Loadout can't check what came of it. Using it as it is changes nothing on the card. Until you choose this, Loadout only reads it.",
    };

    /// <summary>Such a card used as it is: Ok "… is used as it is now" / that the delete isn't checked any more, and where its backup is.</summary>
    public static CardNews CardDeleteAbandoned(string card, bool backedUp) => new(
        CardNewsKind.Ok,
        Sentence(card) + " is used as it is now",
        "Loadout leaves it as it is and no longer checks the delete that didn't finish." + (backedUp ? " " + ItsBackup : string.Empty));

    /// <summary>
    /// The whole-card backup's Put it back…, a link of its heading and the first item of its right-click menu,
    /// its access key clear of the tab's others.
    /// </summary>
    public const string PutCardBackItem = "Put it _back…";

    /// <summary>The tooltip of both.</summary>
    public const string PutCardBackTip = "Puts this card back on the PS2's hard disk, as it was when it was backed up. The backup stays on this PC.";

    /// <summary>Why it is off without the PS2 the card was on, or with its cards not listed.</summary>
    public const string PutCardBackConnect = "Connect first to the PS2 this card is from.";

    /// <summary>Why it is off, or refused, for a card whose file's name Loadout Bay makes no file of, such as <c>SLUS_207.45;_0.bin</c>.</summary>
    public const string PutCardBackName = "Loadout Bay can't make a card with this file name, so it can't go back on the PS2.";

    /// <summary>
    /// Put it back's question (no warning, as it undoes; Cancel the default): "Put OPL's card for Kingdom Hearts II back?" / "The card goes back to the PS2's
    /// hard disk with its 3 saves, and Kingdom Hearts II uses it again. …"; one no game used, "… with its 3 saves, as it was."
    /// (<paramref name="saves"/> 0 for one whose saves can't be counted, without them).
    /// </summary>
    public static CardQuestion PutCardBackQuestion(string card, int saves, IReadOnlyList<CardUser> users) => new(
        "Put " + card + " back?",
        "The card goes back to the PS2's hard disk" + (saves > 0 ? " with its " + ItsSaves(saves) : string.Empty) + (UseAgain(users) is { } again ? ", and " + again + " again. " : ", as it was. ") + LeavePs2On,
        CardQuestionKind.Question,
        Destructive: false,
        CancelIsDefault: true,
        "_Put it back",
        Cancel);

    /// <summary>The busy line from the click on Put it back until its question: "Looking for room for OPL's card for Kingdom Hearts II" / "Loadout asks once it has looked.".</summary>
    public static CardNews LookingForRoom(string card) => new(CardNewsKind.Busy, "Looking for room for " + card, "Loadout asks once it has looked.") { RailLine = "Putting a card back" };

    /// <summary>Put it back's busy line, with no Cancel: "Putting OPL's card for Kingdom Hearts II back" / to leave the PS2 on; the rail's "Putting a card back".</summary>
    public static CardNews PuttingCardBack(string card) => new(CardNewsKind.Busy, "Putting " + card + " back", LeavePs2On)
    {
        RailLine = "Putting a card back",
        NoStop = "Loadout is putting " + card + " back. Wait until it's done: it takes a few seconds.",
    };

    /// <summary>The card is back: Ok "OPL's card for Kingdom Hearts II is back" / "Its 3 saves are on it again, and Kingdom Hearts II uses it." (without saves to count, "Kingdom Hearts II uses it again." or "It is as it was.").</summary>
    public static CardNews CardIsBack(string card, int saves, IReadOnlyList<CardUser> users) => new(
        CardNewsKind.Ok,
        Sentence(card) + " is back",
        (saves > 0 ? "Its " + ItsSaves(saves) + (saves == 1 ? " is" : " are") + " on it again" : null, UseAgain(users)) switch
        {
            ({ } has, { } use) => has + ", and " + use + ".",
            ({ } has, null) => has + ".",
            (null, { } use) => Sentence(use) + " again.",
            _ => "It is as it was.",
        });

    /// <summary>The card is back, but its line isn't in the settings of some of its games: Warn, with Give memory cards… where it would set it.</summary>
    public static CardNews CardIsBackSettingsNot(string card, IReadOnlyList<string> games, string message, bool givesBack) => new(
        CardNewsKind.Warn,
        Sentence(card) + " is back",
        SettingsNotChanged(games, message) + (givesBack ? " Give memory cards… on Installed Games gives " + (games.Count == 1 ? "it" : "them") + " the card again." : string.Empty));

    /// <summary>The end of the news after Delete this card…, after the room free for game cards: " is free for game cards.".</summary>
    public const string FreeForGameCards = " is free for game cards.";

    /// <summary>What to do where OPL's partition has no room for a card: "Delete a card no game uses, then try again.".</summary>
    public const string DeleteUnusedThenAgain = "Delete a card no game uses, then try again.";

    /// <summary>
    /// No room for it any more (OK only): "There isn't room for OPL's card for Kingdom Hearts II" / "It needs 8 MB, and 2.2 MB is free.
    /// Its backup stays under WHOLE-CARD BACKUPS. Delete a card no game uses, then try again." (what to do, and the tab
    /// then selects the first such card, as Open Memory cards does). With <paramref name="bigger"/> it has a button that makes OPL's partition bigger.
    /// </summary>
    public static CardQuestion CardBackNoRoom(string card, int sizeMb, long freeBytes, bool bigger = false)
    {
        var asked = Refused("There isn't room for " + card, "It needs " + Count(sizeMb) + " MB, and " + MemoryCardBatch.FreeForCards(freeBytes) + " is free. " + BackupStays + " "
            + (bigger ? "Make OPL's partition bigger, or delete a card no game uses, then try again." : DeleteUnusedThenAgain));
        return bigger ? asked with { Confirm = FilesTexts.MakeOplBiggerButton } : asked;
    }

    /// <summary>The game got a new card meanwhile (OK only): "Kingdom Hearts II has a new card now" / "Open the backup under WHOLE-CARD BACKUPS, and Copy to… puts its saves on the new card."; without <paramref name="saves"/> to count, only where the backup stays.</summary>
    public static CardQuestion CardBackNewCard(string game, bool saves = true) =>
        Refused(game + " has a new card now", saves ? "Open the backup under WHOLE-CARD BACKUPS, and Copy to… puts its saves on the new card." : BackupStays);

    /// <summary>A card of a name Loadout Bay makes no file of (OK only): "… can't go back" / <see cref="PutCardBackName"/>.</summary>
    public static CardQuestion CardBackNoName(string card) => Refused(Sentence(card) + " can't go back", PutCardBackName);

    /// <summary>A change to the card that didn't finish has its record open (OK only): "… can't go back now" / to Connect again first, and that its backup stays.</summary>
    public static CardQuestion CardBackChangeFirst(string card) => Refused(Sentence(card) + " can't go back now", DeleteCardChangeFirst(wayOut: false) + " " + BackupStays);

    /// <summary>
    /// Another PS2 answers at the address, or OPL's partition on it is named otherwise since the read (OK only): "… can't go back now" / "Connect again first: the PS2, or OPL's partition on it, isn't the one Loadout read. Its
    /// backup stays under WHOLE-CARD BACKUPS.".
    /// </summary>
    public static CardQuestion CardBackConnectAgain(string card) =>
        Refused(Sentence(card) + " can't go back now", "Connect again first: the PS2, or OPL's partition on it, isn't the one Loadout read. " + BackupStays);

    /// <summary>Its backup no longer holds the card (OK only): "OPL's card for Kingdom Hearts II can't go back" / "Its backup on this PC was changed or deleted.".</summary>
    public static CardQuestion CardBackNoBackup(string card) => Refused(Sentence(card) + " can't go back", "Its backup on this PC was changed or deleted.");

    /// <summary>
    /// Its backup is there, but Windows doesn't read it now (OK only): "OPL's card for Kingdom Hearts II can't go
    /// back now" / "Loadout can't read its backup on this PC: Another program has the backup open. Its backup stays …".
    /// </summary>
    public static CardQuestion CardBackBackupBusy(string card, string message) =>
        Refused(Sentence(card) + " can't go back now", "Loadout can't read its backup on this PC: " + Bare(message) + ". " + BackupStays);

    /// <summary>
    /// It couldn't be put back, and nothing of it is on the PS2: Error "OPL's card for Kingdom Hearts II wasn't put back" / why, and
    /// that its backup stays; what was written of it still there (<paramref name="stillThere"/>), that too. Where that is what to
    /// do about a silent Loadout Bay, which fills the panel's three lines, the backup's place gives way: Put it back is beside it.
    /// </summary>
    public static CardNews CardNotBack(string card, string message, bool stillThere = false) =>
        new(CardNewsKind.Error, Sentence(card) + " wasn't put back", Said(message) + (stillThere ? NotTakenAway : string.Empty) + " " + (Bay.BaySearch.SaysOnButSilent(message) ? "Its backup stays." : BackupStays));

    /// <summary>The PS2 gone before the first byte of it was written: the same Error / to look at the PS2 and choose Put it back again, which the news keeps.</summary>
    public static CardNews CardNotBackNoAnswer(string card) =>
        new(CardNewsKind.Error, Sentence(card) + " wasn't put back", TryLinkAgain(PutItBackLink) + " " + BackupStays);

    /// <summary>
    /// It landed in too many pieces for OPL, so it was taken away again: Error "OPL's card for Kingdom Hearts II couldn't be put
    /// back in one piece" / why, and that its backup stays; or it couldn't be
    /// (<paramref name="stillThere"/>), so the user can delete it.
    /// </summary>
    public static CardNews CardBackInPieces(string card, bool stillThere = false) => new(
        CardNewsKind.Error,
        Sentence(card) + " couldn't be put back in one piece",
        (stillThere ? "OPL won't use it in so many pieces: " : "OPL wouldn't use it in so many pieces, so Loadout took it away again: ") + NoStretch + "." + (stillThere ? NotTakenAway : string.Empty) + " " + BackupStays);

    /// <summary>
    /// The connection lost while it was put back: Error "OPL's card for Kingdom Hearts II may not be back" / to Connect again, and, as
    /// this news is gone then, what puts the card back if it isn't in the list: its backup's own Put it back….
    /// </summary>
    public static CardNews CardMayNotBeBack(string card) => new(
        CardNewsKind.Error,
        Sentence(card) + " may not be back",
        "The connection was lost while Loadout was putting it back. Choose Connect again. If the card isn't in the list then, Put it back… on its backup, under WHOLE-CARD BACKUPS, puts it back.");

    /// <summary>
    /// In place of the news that a game's card is deleted, or of one that offers to put it back, once the game has a card again: Ok
    /// "FIFA 2013 has a new card now" / "Its old card's backup is under WHOLE-CARD BACKUPS: Copy to… puts its saves on the new card.";
    /// without <paramref name="saves"/> to count, only where the backup is.
    /// </summary>
    public static CardNews GameHasNewCard(string game, bool saves) =>
        new(CardNewsKind.Ok, game + " has a new card now", OldCardsBackup + (saves ? ": Copy to… puts its saves on the new card." : "."));

    // Where a deleted card's backup is; and that of a game's card, after the game was named.
    private const string ItsBackup = "Its backup is under WHOLE-CARD BACKUPS.";

    private const string OldCardsBackup = "Its old card's backup is under WHOLE-CARD BACKUPS";

    // A card put back that didn't end whole, and that a delete then left there.
    private const string NotTakenAway = " Loadout couldn't take it away again: Delete this card… deletes it.";

    private const string ConnectAndTryAgain = " Choose Connect again, then try again.";

    // A card's saves after "its": "its 3 saves", of one "its save".
    private static string ItsSaves(int saves) => saves == 1 ? "save" : Saves(saves);

    private const string BackupStays = "Its backup stays under WHOLE-CARD BACKUPS.";

    private const string ReadAgainNothingChanged = "Loadout read the cards again and changed nothing.";

    private static CardNews NotDeleted(CardNewsKind kind, string card, string detail) => new(kind, Sentence(card) + " wasn't deleted", detail);

    // "Loadout couldn't change Kingdom Hearts II's OPL settings: <message>.", of several "… the OPL settings of A and B: …".
    private static string SettingsNotChanged(IReadOnlyList<string> games, string message) =>
        "Loadout couldn't change " + (games.Count == 1 ? games[0] + "'s OPL settings" : "the OPL settings of " + ManyShort(games)) + ": " + Bare(message) + ".";

    // The slot the card's games save to once it is gone: "the memory card in slot 1"; of games using it in both, "the PS2's memory cards".
    private static string SlotsOf(IReadOnlyList<CardUser> users) =>
        users.Select(user => user.Slot).Distinct().ToList() is [var slot] ? "the memory card in slot " + Number(slot) : "the PS2's memory cards";

    // "Kingdom Hearts II still uses it", "its 3 games still use it"; null for a card no game uses.
    private static string? StillUsed(IReadOnlyList<CardUser> users) => users.DistinctBy(user => user.Id).ToList() switch
    {
        [] => null,
        [var one] => one.Title + " still uses it",
        var games => "its " + Count(games.Count) + " games still use it",
    };

    // "Kingdom Hearts II uses it", "its 3 games use it"; null for a card no game used.
    private static string? UseAgain(IReadOnlyList<CardUser> users) => users.DistinctBy(user => user.Id).ToList() switch
    {
        [] => null,
        [var one] => one.Title + " uses it",
        var games => "its " + Count(games.Count) + " games use it",
    };

    // The games in a sentence: "Jak 3, Kingdom Hearts II and Ratchet & Clank", of more than three "Jak 3, Kingdom Hearts II and 4 more games".
    private static string GamesShort(IReadOnlyList<CardUser> games) => ManyShort([.. games.Select(game => game.Title)]);

    private static string ManyShort(IReadOnlyList<string> names) => names.Count <= 3 ? Join(names) : names[0] + ", " + names[1] + " and " + Count(names.Count - 2) + " more games";
}
