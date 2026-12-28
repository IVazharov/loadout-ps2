using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// the design's questions, dialogs and news of the card jobs: Back up, Back up the whole card, Copy to…, Add from a file…,
/// Delete…, Restore…, Format… and the backups on this PC, closing Loadout during a write, and the design's statuses of a job
/// (M13 to M19).
/// </summary>
public static partial class CardTexts
{
    /// <summary>Copy to…'s picker label.</summary>
    public const string ToPicker = "To";

    /// <summary>Copy to…'s picker while no card is chosen, as none here is the saves' games' own.</summary>
    public const string ChooseCard = "Choose a card";

    /// <summary>
    /// Why none is: the other games' cards are listed, and any of them can be chosen. For saves of several <paramref name="games"/> each may
    /// have its card here, and none is for them all.
    /// </summary>
    public static string ChooseCardNote(int games) =>
        (games == 1 ? "None of these cards is the game's own" : "No card here is for all of these games") + ", so none is chosen.";

    /// <summary>Copy to…'s Confirm.</summary>
    public const string CopyConfirm = "_Copy";

    /// <summary>Copy to…'s Confirm with its box ticked.</summary>
    public const string MoveConfirm = "_Move";

    /// <summary>
    /// Copy to…'s CheckBox, off each time the dialog opens: "D_elete them from memory card 1 once copied (a backup stays on
    /// this PC)", "it" for one save, the source card's sentence name. Its access key E
    /// is clear of the dialog's buttons, Copy's C, Move's M and the delete-only move's "_Delete from …" D, so Alt+D never
    /// lands on that button while the box is meant.
    /// </summary>
    public static string DeleteAfterBox(int count, string source) =>
        "D_elete " + (count == 1 ? "it" : "them") + " from " + source + " once copied (a backup stays on this PC)";

    /// <summary>Copy to…'s title with its box ticked: "Move 2 saves to another card" / "Move KINGDOM HEARTS II to another card".</summary>
    public static string MoveTitle(IReadOnlyList<string> titles) => "Move " + What(titles) + " to another card";

    /// <summary>
    /// Copy to…'s Confirm with its box ticked when the card picked has every save already, the same: "_Delete from memory card
    /// 1", as the copy exists there and only the delete is left, backed up first.
    /// </summary>
    public static string DeleteFromConfirm(string source) => "_Delete from " + source;

    /// <summary>
    /// Copy to…'s body with its box ticked when the card picked has every save already: "Memory card 2 has it already, the
    /// same, so Loadout only deletes it from memory card 1. A backup stays on this PC.", then the source's card to leave in the
    /// PS2.
    /// </summary>
    public static string MoveAllThereBody(int count, string source, CardKind sourceKind, string target) =>
        (count == 1
            ? Sentence(target) + " has it already, the same, so Loadout only deletes it from " + source + ". A backup stays on this PC."
            : Sentence(target) + " has them already, the same, so Loadout only deletes them from " + source + ". A backup of each stays on this PC.")
            + MoveStay(sourceKind, source, null, null);

    /// <summary>
    /// Copy to…'s note when the card picked is another game's OPL card, so the saves' game won't see
    /// them there: "Only Bionicle uses this card, so Micro Machines v4 won't see the save there.", with "Give memory cards… on
    /// Installed Games gives Micro Machines v4 a card of its own." when that one game is installed without a card of its own
    /// (<paramref name="giveCardTo"/>); "Only Bionicle and Lego Racers use this card, …" for two, "… and 2 other games …" for
    /// more. Of a game Loadout knows by its save's title alone (null), "… so the save's game won't see it there.".
    /// </summary>
    public static string OtherGamesCard(IReadOnlyList<string> cardGames, IReadOnlyList<string?> saveGames, int saves, string? giveCardTo)
    {
        ArgumentNullException.ThrowIfNull(cardGames);
        ArgumentNullException.ThrowIfNull(saveGames);
        if (cardGames.Count == 0)
        {
            throw new ArgumentException("Another game's card is told by the games that use it.", nameof(cardGames));
        }

        var users = cardGames.Count switch
        {
            1 => "Only " + cardGames[0] + " uses this card",
            2 => "Only " + cardGames[0] + " and " + cardGames[1] + " use this card",
            _ => "Only " + cardGames[0] + " and " + Count(cardGames.Count - 1) + " other games use this card",
        };
        var who = saveGames is [null] ? (saves == 1 ? "the save's game won't see it" : "the saves' game won't see them")
            : saveGames.Count == 1 ? saveGames[0] + " won't see " + (saves == 1 ? "the save" : "the saves") : "their games won't see the saves";
        return users + ", so " + who + " there." + (giveCardTo is null ? string.Empty : " Give memory cards… on Installed Games gives " + giveCardTo + " a card of its own.");
    }

    /// <summary>A game Loadout has no name for, in a sentence: "the game SLUS-21269".</summary>
    public static string TheGame(Loadout.Core.DiscId disc) => "the game " + disc.Canonical;

    /// <summary>A Copy to… option's place for OPL's game card on the PS2: "Kingdom Hearts II · OPL's card on the PS2 · …".</summary>
    public const string OplOnPs2 = "OPL's card on the PS2";

    /// <summary>The mark of a card Loadout only reads, in the card list.</summary>
    public const string OnlyReadWhy = "only read";

    /// <summary>
    /// Why a card Loadout only reads can't take saves, in Copy to…'s picker, where nothing else says it: "TEST_EMPTY_0 · only read, for its file's
    /// name". <paramref name="reason"/> is the card's own (<see cref="CardRead.ReadOnlyReason"/>), null for one of a PS2 Loadout can't tell from another.
    /// </summary>
    public static string OnlyReadFor(string? reason) => OnlyReadWhy + reason switch
    {
        null => ", as Loadout can't tell this PS2 from another",
        OplNameOnlyRead => ", for its file's name",
        FilesDontAddUp => ", as its files don't add up",
        DriveNotPutRight => ", as a change to it didn't finish",
        MultiInstall => ", as it starts several PS2 models",
        _ => ", until OPL's partition is put right on the Files tab",
    };

    /// <summary>Why PCSX2's cards can't take saves while it runs, in the picker and a card's detail: "Mcd001 · PCSX2 is running".</summary>
    public const string Pcsx2RunningWhy = "PCSX2 is running";

    /// <summary>The end of an item for a save the target holds already, the same: "SILENT HILL 2 · already there, the same".</summary>
    public const string AlreadyThere = " · already there, the same";

    /// <summary>The mark of a "left out" item, between its name and why (<see cref="LeftOutItem"/>, <see cref="CardRules.LeftOut"/>).</summary>
    public const string LeftOutMark = " · left out: ";

    /// <summary>Why Add leaves out a file that isn't a save Loadout reads: "X.max · left out: it isn't a PS2 save Loadout can read".</summary>
    public const string NotASave = "it isn't a PS2 save Loadout can read";

    /// <summary>Add from a file…'s file dialog filter, with .psv.</summary>
    public const string AddFilter = "PS2 saves (*.psu, *.max, *.cbs, *.sps, *.xps, *.psv)|*.psu;*.max;*.cbs;*.sps;*.xps;*.psv|All files (*.*)|*.*";

    /// <summary>Restore…'s picker label.</summary>
    public const string BackupPicker = "Backup";

    /// <summary>Restore…'s note when the backup picked is the same as the save on the card (Restore off).</summary>
    public const string SameAsOnCard = "This backup is the same as the save on the card.";

    /// <summary>Back up of several saves, none changed since its backup: Ok "Already backed up".</summary>
    public static CardNews AlreadyBackedUpSeveral() => new(CardNewsKind.Ok, "Already backed up", "They haven't changed since their last backups.");

    /// <summary>Back up's busy line: "Backing up 2 saves" / "From memory card 1 to Documents\PS2 Saves.", the rail's "Backing up 1 of 2".</summary>
    public static CardNews BackUpBusy(int count, string source, string folderShown, int done) =>
        new(CardNewsKind.Busy, "Backing up " + Saves(count), "From " + source + " to " + folderShown + ".") { RailLine = "Backing up " + Of(done, count) };

    /// <summary>Back up done: Ok "2 saves backed up" / "In Documents\PS2 Saves. Backups on this PC lists them.".</summary>
    public static CardNews BackedUp(int count, string folderShown) =>
        new(CardNewsKind.Ok, Saves(count) + " backed up", "In " + folderShown + ". Backups on this PC lists " + (count == 1 ? "it." : "them."));

    /// <summary>
    /// Back up of one save that hadn't changed: Ok "Already backed up" / "KINGDOM HEARTS II hasn't changed since its backup of
    /// 27 Nov 2026, 14:05.", by the backup's time (its save's, as its file is named).
    /// </summary>
    public static CardNews AlreadyBackedUp(string title, DateTime backupSaved) =>
        new(CardNewsKind.Ok, "Already backed up", title + " hasn't changed since its backup of " + When(backupSaved) + ".");

    /// <summary>
    /// Saves a Back up or an automatic backup couldn't copy: Warn "1 save couldn't be backed up" / "FINAL FANTASY X on memory
    /// card 1: &lt;message&gt;. The others are." (several, each in turn; "The others are." only when <paramref name="othersDone"/>).
    /// </summary>
    public static CardNews SavesNotBackedUp(IReadOnlyList<(string Title, string Card, string Message)> failed, bool othersDone)
    {
        ArgumentNullException.ThrowIfNull(failed);
        return NotBackedUp(failed, [], failed.Count, othersDone);
    }

    /// <summary>The Save As dialog's type for an exported save.</summary>
    public const string ExportFilter = "PS2 save (*.psu)|*.psu";

    /// <summary>The title of Export…'s Save As dialog, or of its folder dialog for several: "Export KINGDOM HEARTS II", "Export 3 saves to a folder".</summary>
    public static string ExportDialogTitle(IReadOnlyList<string> titles)
    {
        ArgumentNullException.ThrowIfNull(titles);
        return "Export " + What(titles) + (titles.Count == 1 ? string.Empty : " to a folder");
    }

    /// <summary>Export…'s busy line, Back up's in its own words: "Exporting 2 saves" / "From memory card 1 to My saves.", the rail's "Exporting 1 of 2".</summary>
    public static CardNews ExportBusy(int count, string source, string to, int done) =>
        new(CardNewsKind.Busy, "Exporting " + Saves(count), "From " + source + " to " + to + ".") { RailLine = "Exporting " + Of(done, count) };

    /// <summary>
    /// Export… done: Ok "Kingdom Hearts II exported to kh2.psu" (the file's name) / "3 saves exported to My saves" (the
    /// folder's), and when some are known to be incomplete, "1 of them may be incomplete." ("It may be incomplete." of one).
    /// </summary>
    public static CardNews Exported(IReadOnlyList<string> titles, string to, int incomplete)
    {
        ArgumentNullException.ThrowIfNull(titles);
        return new(CardNewsKind.Ok, What(titles) + " exported to " + to, MayBeIncompleteOf(titles.Count, incomplete));
    }

    /// <summary>
    /// Saves Export… couldn't read, in Back up's words: Warn "1 save couldn't be exported" / "FINAL FANTASY X on memory card 1:
    /// &lt;message&gt;. The others are.", of Backups on this PC "FINAL FANTASY X: &lt;message&gt;." (no card given), then those that
    /// may be incomplete of the others.
    /// </summary>
    public static CardNews SavesNotExported(IReadOnlyList<(string Title, string Card, string Message)> failed, int exported, int incomplete)
    {
        ArgumentNullException.ThrowIfNull(failed);
        var news = NotBackedUp(failed, [], failed.Count, othersDone: exported > 0);
        return news with
        {
            Headline = Saves(failed.Count) + " couldn't be exported",
            Detail = string.Join(" ", new[] { news.Detail, incomplete > 0 ? Count(incomplete) + " of those may be incomplete." : string.Empty }.Where(part => part.Length > 0)),
        };
    }

    /// <summary>
    /// Why an exported file couldn't be written: "Loadout couldn't write KINGDOM HEARTS II to kh2.psu: There is not enough
    /// space on the disk"; the name of the file beside it, which a message of Windows' may have, left out.
    /// </summary>
    public static string ExportNotWritten(string title, string to, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return "Loadout couldn't write " + title + " to " + to + ": " + Bare(message);
    }

    /// <summary>Why nothing is exported into the saves folder, where it would be listed as a backup.</summary>
    public const string ExportIntoBackups = "Loadout keeps its own backups in that folder. Choose another one.";

    /// <summary>Why one save isn't exported to the name chosen in Save As, when a file got that name after it was chosen.</summary>
    public const string ExportFileThere = "A file with that name was made there meanwhile.";

    // "1 of them may be incomplete.", "It may be incomplete." of the only one; nothing for none.
    private static string MayBeIncompleteOf(int count, int incomplete) =>
        incomplete <= 0 ? string.Empty : count == 1 ? "It may be incomplete." : Count(incomplete) + " of them may be incomplete.";

    // Saves not backed up, the headline counting saves: each save that failed, with its card (none for one of Backups on this
    // PC), then each card that couldn't be read, then "The others are." when others are.
    private static CardNews NotBackedUp(IReadOnlyList<(string Title, string Card, string Message)> failed, IReadOnlyList<string> cardsNotRead, int saves, bool othersDone) => new(
        CardNewsKind.Warn,
        Saves(saves) + " couldn't be backed up",
        string.Join(
            " ",
            failed.Select(save => save.Title + (save.Card.Length == 0 ? string.Empty : " on " + save.Card) + ": " + Bare(save.Message) + ".")
                .Concat(cardsNotRead)
                .Append(othersDone ? "The others are." : string.Empty)
                .Where(part => part.Length > 0)));

    /// <summary>
    /// Back up the whole card's busy line, also Format's first: "Backing up memory card 1 · 4 of 12" / "To Documents\PS2
    /// Saves\Whole cards.", the rail's "Backing up 4 of 12"; of a card without saves no count, and the rail's "Backing up a
    /// card".
    /// </summary>
    public static CardNews WholeCardBusy(string card, int done, int of, string folderShown) =>
        new(CardNewsKind.Busy, "Backing up " + card + (of > 0 ? " · " + Of(done, of) : string.Empty), "To " + Path.Combine(folderShown, SaveBackups.WholeCardsFolder) + ".")
        {
            RailLine = of > 0 ? "Backing up " + Of(done, of) : "Backing up a card",
        };

    /// <summary>
    /// Back up the whole card done: Ok "Memory card 1 is backed up" / "Its backup is under WHOLE-CARD BACKUPS: Memory card 1, 27 Nov
    /// 2026, 14:05.", by the list's name for it with its time (<paramref name="cardName"/>, the card's name as the list gives
    /// it), never its file's (PCSX2's use of it is Back up the whole card's tooltip).
    /// </summary>
    public static CardNews WholeCardBackedUp(string card, string cardName, DateTimeOffset made) => new(
        CardNewsKind.Ok,
        Sentence(card) + " is backed up",
        "Its backup is under WHOLE-CARD BACKUPS: " + WholeCardItemAt(cardName, made) + ".");

    /// <summary>Copy to…'s title: "Copy 2 saves to another card" / "Copy KINGDOM HEARTS II to another card".</summary>
    public static string CopyTitle(IReadOnlyList<string> titles) => "Copy " + What(titles) + " to another card";

    /// <summary>
    /// Copy to…'s body from a card: "They stay on memory card 1 as well."; with the box ticked, "Loadout copies them, checks the
    /// copies, then deletes them from memory card 1. A backup of each stays on this PC.", then once what both cards need: the
    /// target's (<paramref name="target"/>, null for the source's alone), as Copy to…'s note then leaves it out:
    /// "Leave both memory cards in the PS2, …", a memory card's, OPL's card on the PS2's to
    /// leave the PS2 on, PCSX2's to leave it closed, or while it runs (<paramref name="pcsx2Running"/>) to leave the card out
    /// of its slots, as the busy line says. Of those known to be
    /// <paramref name="incomplete"/>, by title, before that, that a game may not load the copy either.
    /// </summary>
    public static string CopyBody(int count, string source, CardKind sourceKind, bool deleteAfter, string? target = null, CardKind? targetKind = null, bool pcsx2Running = false, IReadOnlyList<string>? incomplete = null) =>
        !deleteAfter ? (count == 1 ? "It stays on " : "They stay on ") + source + " as well." + CopyMayBeIncomplete(count, incomplete)
        : (count == 1
            ? "Loadout copies it, checks the copy, then deletes it from " + source + ". A backup stays on this PC."
            : "Loadout copies them, checks the copies, then deletes them from " + source + ". A backup of each stays on this PC.")
            + CopyMayBeIncomplete(count, incomplete)
            + MoveStay(sourceKind, source, targetKind, target, pcsx2Running);

    /// <summary>Copy to…'s body from Backups on this PC: "Loadout copies the newest backup of each.".</summary>
    public static string CopyFromBackupsBody(int count) => count == 1 ? "Loadout copies its newest backup." : "Loadout copies the newest backup of each.";

    /// <summary>Copy to…'s body for one save of Backups on this PC, whose backup its "Backup" picker chooses.</summary>
    public const string CopyChosenBackupBody = "Loadout copies the backup you choose.";

    /// <summary>Copy to… as it opens: Kind Question, Copy the default; the picker, the box and what each option shows are the plan's.</summary>
    public static CardQuestion CopyQuestion(IReadOnlyList<string> titles, string body) =>
        new(CopyTitle(titles), body, CardQuestionKind.Question, Destructive: false, CancelIsDefault: false, CopyConfirm, Cancel);

    /// <summary>A Copy to… option: "Memory card 2 · 6,100 KB free", "Kingdom Hearts II · OPL's card on the PS2 · 7,910 KB free".</summary>
    public static string TargetOption(string name, string? place, int? freeKb) =>
        name + (place is null ? string.Empty : " · " + place) + (freeKb is { } kb ? " · " + Free(kb) : string.Empty);

    /// <summary>A Copy to… option that can't take the saves, with why: "Memory card 1 · only read", "Mcd001 · PCSX2 is running".</summary>
    public static string TargetOptionOff(string name, string why) => name + " · " + why;

    /// <summary>Why a Copy to… option can't take the saves yet: the background read hasn't read it.</summary>
    public const string ReadingWhy = "reading";

    /// <summary>Copy to…'s note for a card the background read hasn't read yet.</summary>
    public static string StillReading(string card) => "Loadout is still reading " + card + ". Try again once it's read.";

    /// <summary>
    /// Why a Copy to… option on the PS2 can't take the saves while Loadout Bay is busy (M21): "Memory card 1 ·
    /// Loadout Bay is busy".
    /// </summary>
    public const string BayBusyWhy = "Loadout Bay is busy";

    /// <summary>
    /// Copy to…'s note for a card on the PS2 while Loadout Bay is busy, after the page's own line for why (P8, P9): "Loadout
    /// Bay is installing a game, so memory card 1 has to wait. Try again when it's done.".
    /// </summary>
    public static string WaitsForBay(string busy, string card) => Bare(busy) + ", so " + card + " has to wait. Try again when it's done.";

    /// <summary>A Copy to… option's place for OPL's game card on a drive: "OPL's card on USBSTICK (X:)".</summary>
    public static string OplOnDrive(string drive) => "OPL's card on " + drive;

    /// <summary>Why a FreeMcBoot multi-install card can't be changed before the gate, naming it: "Loadout only reads memory card 1: …".</summary>
    public static string MultiInstallOn(string card) => "Loadout only reads " + card + MultiInstallWhy;

    /// <summary>An item of a save in Copy to…, where room counts: "KINGDOM HEARTS II · 184 KB".</summary>
    public static string SaveItem(string title, int kb) => title + " · " + Kb(kb);

    /// <summary>
    /// The item of a save that Delete…, Delete this card… or Format… takes away: with its day, which helps to decide, not its size:
    /// "KINGDOM HEARTS II · 27 Nov 2026"; its title alone when its time isn't known.
    /// </summary>
    public static string SaveItemDated(string title, DateTime? saved) => title + (saved is { } time ? " · " + Day(time) : string.Empty);

    /// <summary>
    /// The end of an item for a save that replaces the one there: " · replaces the one there, saved 12 Oct 2026, 19:02", and
    /// when the one there is <paramref name="newer"/>, " · replaces a newer one, saved …".
    /// </summary>
    public static string ReplacesThere(DateTime thereSaved, bool newer) => (newer ? " · replaces a newer one, saved " : " · replaces the one there, saved ") + When(thereSaved);

    /// <summary>Copy to…'s Confirm when what it replaces there is newer: "_Replace the newer one".</summary>
    public static string ReplaceNewerConfirm(int count) => count == 1 ? "_Replace the newer one" : "_Replace the newer ones";

    /// <summary>
    /// A "left out" item: "OPL · left out: &lt;why&gt;", marked once whether <paramref name="why"/> comes bare or with the mark
    /// already, as <see cref="CardRules.LeftOut"/> gives it.
    /// </summary>
    public static string LeftOutItem(string name, string why)
    {
        ArgumentNullException.ThrowIfNull(why);
        return name + (why.StartsWith(LeftOutMark, StringComparison.Ordinal) ? why : LeftOutMark + why);
    }

    /// <summary>
    /// Copy to…'s note for the option picked, and whether it warns (AppWarn): first a newer save there, with both times
    /// (<paramref name="savedLater"/>: its title, when the one there was saved, when the one copied was), then what is
    /// replaced, then the card to leave in the PS2 (none with <paramref name="stay"/> false, a move's body saying it); their
    /// room only when they don't fit, as the picker and the list show both figures;
    /// or alone why the card can't take them (<paramref name="cantTake"/>: a read-only reason or
    /// <see cref="Pcsx2Running"/>), or that the card has them already; then, on another game's OPL card, that their game won't
    /// see them there (<paramref name="otherGame"/>, <see cref="OtherGamesCard"/>, which warns). The forms of PCSX2's folder card holding more than one game
    /// sees (<paramref name="perGame"/>) give a game's figures. Of the <paramref name="replaced"/> saves replaced, those known to be
    /// incomplete (<paramref name="apart"/>, by title) are told as Delete… tells them (<see cref="ReplacedKept"/>).
    /// </summary>
    public static (string Note, bool Warns) CopyNote(
        int count,
        int neededKb,
        string target,
        CardKind targetKind,
        int freeKb,
        bool replaces,
        IReadOnlyList<(string Title, DateTime There, DateTime Ours)> savedLater,
        string? cantTake,
        bool allThere,
        string? otherGame,
        bool perGame = false,
        bool stay = true,
        IReadOnlyList<string>? apart = null,
        int replaced = 0)
    {
        ArgumentNullException.ThrowIfNull(savedLater);
        var one = count == 1;
        var sentences = new List<string>();
        var warns = false;
        if (cantTake is not null)
        {
            sentences.Add(cantTake);
        }
        else if (allThere)
        {
            sentences.Add(Sentence(target) + (one ? " has this save already." : " has these saves already."));
        }
        else if (neededKb > freeKb)
        {
            sentences.Add((perGame ? NeedsForGame(one, neededKb, target, freeKb) : Needs(one, neededKb, target, freeKb)) + " Delete saves you don't need there, or choose another card.");
            warns = true;
        }
        else
        {
            sentences.AddRange(savedLater.Select(later => Sentence(target) + " has a newer " + later.Title + ", saved " + When(later.There) + " (this one: " + When(later.Ours) + ")."));
            if (replaces)
            {
                sentences.Add(apart is { Count: > 0 } ? ReplacedKept(one, apart, replaced)
                    : one ? "The save it replaces is backed up to this PC first, and Restore… brings it back."
                    : "The saves they replace are backed up to this PC first, and Restore… brings them back.");
                warns = true;
            }

            if (stay && Stay(targetKind, target) is { Length: > 0 } line)
            {
                sentences.Add(line.TrimStart());
            }

            warns |= savedLater.Count > 0;
        }

        if (otherGame is not null && cantTake is null)
        {
            sentences.Add(otherGame);
            warns = true;
        }

        return (string.Join(" ", sentences), warns);
    }

    /// <summary>
    /// Copy to…'s busy line: "Copying to memory card 2 · 2 of 5" ("Moving to …" with the box ticked) / "FINAL FANTASY X.", a
    /// memory card adding to leave it in the PS2; the rail's "Copying 2 of 5".
    /// </summary>
    public static CardNews CopyBusy(string target, CardKind targetKind, string title, int done, int of, bool moving, bool bothCards = false) =>
        new(
            CardNewsKind.Busy,
            (moving ? "Moving to " : "Copying to ") + target + " · " + Of(done, of),
            End(title) + (targetKind != CardKind.Ps2Slot ? string.Empty : " " + (bothCards ? LeaveBoth : LeaveInPs2(target))))
        {
            RailLine = (moving ? "Moving " : "Copying ") + Of(done, of),
        };

    /// <summary>
    /// A card image at its one write: "Writing OPL's card for Kingdom Hearts II" / "On the PS2's hard disk. Leave the PS2 on
    /// until it's done." (a drive's: "On USBSTICK (X:)."; PCSX2's: to leave PCSX2 closed,
    /// or while it runs (<paramref name="pcsx2Running"/>) to leave the card out of its slots, M4); the rail's "Writing a card",
    /// never the card's name, so never cut.
    /// </summary>
    public static CardNews WritingImage(string card, CardKind kind, string? drive, bool pcsx2Running = false) => new(
        CardNewsKind.Busy,
        "Writing " + card,
        kind switch
        {
            CardKind.OplOnHdd => "On the PS2's hard disk. " + LeavePs2On,
            CardKind.OplOnDrive => "On " + drive + ".",
            CardKind.Pcsx2File or CardKind.Pcsx2Folder => pcsx2Running ? LeaveOutOfPcsx2Slots : LeavePcsx2Closed,
            _ => string.Empty,
        })
    {
        RailLine = "Writing a card",
        NoStop = WaitWriting(card),
    };

    /// <summary>
    /// G10: OPL's card on the PS2's hard disk whose write failed, while it is put back as it was, a whole write and read
    /// again: "Putting OPL's card for Kingdom Hearts II back as it was" / "Its change didn't go
    /// through. Leave the PS2 on until it's done.", the rail's "Putting a card back",
    /// closing's wait <see cref="WaitPuttingBack"/>.
    /// </summary>
    public static CardNews PuttingBack(string card) => new(CardNewsKind.Busy, "Putting " + card + " back as it was", "Its change didn't go through. " + LeavePs2On)
    {
        RailLine = "Putting a card back",
        NoStop = WaitPuttingBack(card),
    };

    /// <summary>
    /// The message (OK only) when Loadout is closed while a write that failed is put back, in the words a Connect's put-back
    /// asks with: "Loadout is putting OPL's card for Kingdom Hearts II back
    /// as it was, after a change that didn't finish. Wait until it's done: stopping now could leave the card unusable.".
    /// </summary>
    public static string WaitPuttingBack(string card) => PuttingBackNow(card) + " Wait until it's done: stopping now could leave the card unusable.";

    /// <summary>
    /// Copy to… done: Ok "2 saves copied to memory card 2" / "They're on memory card 1 as well." (from Backups on this PC,
    /// <paramref name="source"/> null, without it); moved, "They were deleted from memory card 1 once their copies were
    /// checked. A backup of each is on this PC."; <paramref name="same"/> skipped adds " 1 was there already, the same.". Of
    /// those known to be <paramref name="incomplete"/>, by title, that their copies are too: "It may be incomplete, as on memory
    /// card 2.", of one alone in place of where it is.
    /// </summary>
    public static CardNews Copied(int count, string target, string? source, bool moved, int same, IReadOnlyList<string>? incomplete = null)
    {
        var one = count == 1;
        var detail = source is null ? string.Empty
            : moved ? (one ? "It was deleted from " + source + " once its copy was checked. A backup of it is on this PC." : "They were deleted from " + source + " once their copies were checked. A backup of each is on this PC.")
            : one && incomplete is { Count: > 0 } ? string.Empty
            : (one ? "It's on " : "They're on ") + source + " as well.";
        var apart = incomplete is not { Count: > 0 } || source is null ? string.Empty
            : (one ? "It" : Join(incomplete)) + " may be incomplete, as " + (!moved ? string.Empty : incomplete.Count == 1 ? "it was " : "they were ") + "on " + source + ".";
        var skipped = same <= 0 ? string.Empty : WereThereAlready(same);
        return new(CardNewsKind.Ok, Saves(count) + (moved ? " moved to " : " copied to ") + target, string.Join(" ", new[] { detail, apart, skipped }.Where(part => part.Length > 0)));
    }

    /// <summary>
    /// A job cancelled: Warn "Copying stopped" / "2 of 5 saves were copied: KINGDOM HEARTS II and FINAL FANTASY X." ("Moving
    /// stopped", "Adding stopped", "Deleting stopped", and "Nothing was copied." when none was).
    /// </summary>
    public static CardNews Stopped(CardWork work, IReadOnlyList<string> done, int of)
    {
        ArgumentNullException.ThrowIfNull(done);
        return new(
            CardNewsKind.Warn,
            Sentence(Doing(work)) + " stopped",
            done.Count == 0 ? NothingWas(work) : SavesDone(work, done.Count, of) + ": " + Join(done) + ".");
    }

    /// <summary>Add from a file…'s file dialog title: "Add saves to memory card 1".</summary>
    public static string AddDialogTitle(string target) => "Add saves to " + target;

    /// <summary>An Add item: "SILENT HILL 2 · 1,203 KB · from Silent Hill 2.max", then <see cref="ReplacesThere"/> or <see cref="AlreadyThere"/>.</summary>
    public static string AddItem(string title, int kb, string fileName) => SaveItem(title, kb) + " · from " + fileName;

    /// <summary>
    /// Add's question: "Add 2 saves to memory card 1?" / the card to leave in the PS2, without a sentence on how saves go on a
    /// card; a replace makes it Kind Warn with Cancel the default and "_Add and replace".
    /// Of the <paramref name="replaced"/> saves replaced, those known to be incomplete
    /// (<paramref name="apart"/>) are told as Delete… tells them (<see cref="ReplacedKept"/>).
    /// </summary>
    public static CardQuestion AddQuestion(
        IReadOnlyList<string> titles, string target, CardKind targetKind, bool replaces, IReadOnlyList<string> items, IReadOnlyList<string>? apart = null, int replaced = 0)
    {
        ArgumentNullException.ThrowIfNull(titles);
        var one = titles.Count == 1;
        return new CardQuestion(
            "Add " + What(titles) + " to " + target + "?",
            (Stay(targetKind, target)
                + (!replaces ? string.Empty
                    : apart is { Count: > 0 } ? " " + ReplacedKept(one, apart, replaced)
                    : one ? " The save it replaces is backed up to this PC first." : " The saves they replace are backed up to this PC first.")).TrimStart(),
            replaces ? CardQuestionKind.Warn : CardQuestionKind.Question,
            Destructive: false,
            CancelIsDefault: replaces,
            replaces ? "_Add and replace" : "_Add",
            Cancel)
        {
            Items = items,
        };
    }

    /// <summary>
    /// Add's saves that don't fit, checked first (Kind Warn message, OK only): "There isn't room on memory card 1" / "These saves
    /// need 1,387 KB, and memory card 1 has 380 KB free. …" (one save's form, and the forms of PCSX2's folder
    /// card holding more than one game sees, <paramref name="perGame"/>, whose figures are a game's).
    /// </summary>
    public static CardQuestion AddNoRoom(int count, int neededKb, string target, int freeKb, bool perGame = false) => new(
        NoRoomOn(target),
        (perGame
            ? (count == 1 ? "This save needs " : "Those of one of these saves' games need ") + Room(neededKb, freeKb).Needed + ", and " + target + " has " + Room(neededKb, freeKb).Free
                + (count == 1 ? " free for its game" : " free for that game") + EachGame + "."
            : (count == 1 ? "This save needs " : "These saves need ") + Room(neededKb, freeKb).Needed + ", and " + target + " has " + Room(neededKb, freeKb).Free + " free.")
            + " Delete saves you don't need, or add " + (count == 1 ? "it" : "them") + " to another card.",
        CardQuestionKind.Warn,
        Destructive: false,
        CancelIsDefault: false,
        string.Empty,
        Ok);

    /// <summary>
    /// Add's files of which none can be read (Kind Error, OK only): "Loadout can't read these files", each file's problem as
    /// <see cref="SaveFileReader"/> gives it, then what Loadout reads.
    /// </summary>
    public static CardQuestion AddCantRead(IReadOnlyList<string> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        return new(
            "Loadout can't read these files",
            string.Join(" ", problems.Select(End)) + " Loadout reads .psu, .max, .cbs, .sps, .xps and .psv saves.",
            CardQuestionKind.Error,
            Destructive: false,
            CancelIsDefault: false,
            string.Empty,
            Ok);
    }

    /// <summary>Add's busy line: "Adding to memory card 1 · 1 of 2" / the save; the rail's "Adding 1 of 2".</summary>
    public static CardNews AddBusy(string target, CardKind targetKind, string title, int done, int of) =>
        new(CardNewsKind.Busy, "Adding to " + target + " · " + Of(done, of), End(title) + (targetKind == CardKind.Ps2Slot ? " " + LeaveInPs2(target) : string.Empty))
        {
            RailLine = "Adding " + Of(done, of),
        };

    /// <summary>Add done: Ok "2 saves added to memory card 1" / "You'll see them in the PS2's memory card browser.".</summary>
    public static CardNews Added(int count, string target, CardKind targetKind)
    {
        var them = count == 1 ? "it" : "them";
        return new(
            CardNewsKind.Ok,
            Saves(count) + " added to " + target,
            targetKind is CardKind.OplOnHdd or CardKind.OplOnDrive ? "The game sees " + them + " when OPL starts it." : "You'll see " + them + " in the PS2's memory card browser.");
    }

    /// <summary>
    /// Delete…'s question (Kind Warn, Cancel the default): "Delete 2 saves from memory card 1?" / "Loadout backs them up to this
    /// PC first, then deletes them from the card. …", with the card to leave in the PS2.
    /// Those of them known to be incomplete (<paramref name="apart"/>), whose backups Restore… never offers, are told as Back up
    /// tells them (<see cref="KeptApart"/>), then with others "Backups on this PC and Restore… bring the others back.".
    /// </summary>
    public static CardQuestion DeleteQuestion(IReadOnlyList<string> titles, string card, CardKind kind, IReadOnlyList<string> items, IReadOnlyList<string>? apart = null)
    {
        ArgumentNullException.ThrowIfNull(titles);
        var one = titles.Count == 1;
        var others = titles.Count - (apart?.Count ?? 0);
        return new CardQuestion(
            "Delete " + What(titles) + " from " + card + "?",
            (one
                ? "Loadout backs it up to this PC first, then deletes it from the card. "
                : "Loadout backs them up to this PC first, then deletes them from the card. ")
                + (apart is not { Count: > 0 } ? "Backups on this PC and Restore… bring " + (one ? "it" : "them") + " back."
                    : KeptApart(apart, alone: one) + (others > 0 ? " Backups on this PC and Restore… bring the other" + (others == 1 ? string.Empty : "s") + " back." : string.Empty))
                + Stay(kind, card),
            CardQuestionKind.Warn,
            Destructive: false,
            CancelIsDefault: true,
            "_Delete",
            Cancel)
        {
            Items = items,
        };
    }

    /// <summary>
    /// Delete…'s question for saves Loadout can't back up (Kind Warn, Destructive): "Delete KINGDOM HEARTS II for good?" /
    /// "Loadout can't read it, so it can't keep a backup on this PC first. Deleting it frees 184 KB."; one with a folder inside
    /// says so, and several say it of them. On a card image, whose backup of
    /// the whole card keeps them (<paramref name="wholeCardKeeps"/>), a third button, "Back up the _whole card first", backs it
    /// up, and the question is asked again naming that backup (<see cref="ForGoodWithWholeBackup"/>), or,
    /// for a save Loadout can't find in it, claiming none (<see cref="ForGoodNotInWholeBackup"/>).
    /// </summary>
    public static CardQuestion DeleteForGoodQuestion(IReadOnlyList<string> titles, int kb, bool holdsFolder, IReadOnlyList<string> items, bool wholeCardKeeps = false)
    {
        ArgumentNullException.ThrowIfNull(titles);
        var body = titles.Count != 1 ? "Loadout can't keep a backup of them on this PC first. Deleting them frees " + Kb(kb) + "."
            : holdsFolder ? "It holds a folder Loadout can't back up on its own, so no backup of it stays on this PC. Back up the whole card first to keep one. Deleting it frees " + Kb(kb) + "."
            : "Loadout can't read it, so it can't keep a backup on this PC first. Deleting it frees " + Kb(kb) + ".";
        return new CardQuestion("Delete " + What(titles) + " for good?", body, CardQuestionKind.Warn, Destructive: true, CancelIsDefault: true, "_Delete for good", Cancel)
        {
            Items = items,
            Alternate = wholeCardKeeps ? BackUpWholeFirst : null,
            Kb = kb,
            Count = titles.Count,
        };
    }

    /// <summary>
    /// The for-good question asked again once its third button backed up the whole card: its title, items
    /// and buttons but the third, its body "Loadout can't keep a backup of it on its own, but the whole card, with it, is backed
    /// up under WHOLE-CARD BACKUPS: Memory card 1, 12 Dec 2026, 06:30. Deleting it frees 184 KB.".
    /// </summary>
    public static CardQuestion ForGoodWithWholeBackup(CardQuestion forGood, string cardName, DateTimeOffset made)
    {
        ArgumentNullException.ThrowIfNull(forGood);
        var one = forGood.Count == 1;
        return forGood with
        {
            Body = (one ? "Loadout can't keep a backup of it on its own, but the whole card, with it, is backed up under WHOLE-CARD BACKUPS: "
                    : "Loadout can't keep a backup of them on their own, but the whole card, with them, is backed up under WHOLE-CARD BACKUPS: ")
                + WholeCardItemAt(cardName, made) + ". Deleting " + (one ? "it" : "them") + " frees " + Kb(forGood.Kb) + ".",
            Alternate = null,
        };
    }

    /// <summary>
    /// The for-good question asked again once its third button backed up the whole card, when Loadout can't find every save in
    /// that backup as it is on the card: its title, items and buttons but the third, Cancel
    /// the default, and a body that claims no backup of those: "Loadout backed up the whole card under WHOLE-CARD BACKUPS: Memory card
    /// 1, 12 Dec 2026, 06:30, but can't find it in that backup as it is on the card, so no backup of it stays on this PC.
    /// Deleting it frees 184 KB."; of several, "… can't find them …", or, naming the ones it found (<paramref name="kept"/>)
    /// and those it didn't (<paramref name="notKept"/>), "…: Memory card 1, 12 Dec 2026, 06:30, with FINAL FANTASY X, but can't
    /// find DRAGON QUEST VIII in that backup as it is on the card, so no backup of it stays on this PC. Deleting them frees
    /// 508 KB.".
    /// </summary>
    public static CardQuestion ForGoodNotInWholeBackup(CardQuestion forGood, IReadOnlyList<string> kept, IReadOnlyList<string> notKept, string cardName, DateTimeOffset made)
    {
        ArgumentNullException.ThrowIfNull(forGood);
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(notKept);
        var oneLost = notKept.Count == 1;
        var lost = forGood.Count == 1 ? "it" : kept.Count == 0 ? "them" : Join(notKept);
        return forGood with
        {
            Body = "Loadout backed up the whole card under WHOLE-CARD BACKUPS: " + WholeCardItemAt(cardName, made) + (kept.Count > 0 ? ", with " + Join(kept) : string.Empty)
                + ", but can't find " + lost + " in that backup " + (oneLost ? "as it is" : "as they are") + " on the card, so no backup of " + (oneLost ? "it" : "them")
                + " stays on this PC. Deleting " + (forGood.Count == 1 ? "it" : "them") + " frees " + Kb(forGood.Kb) + ".",
            Alternate = null,
        };
    }

    /// <summary>
    /// Delete…'s busy line: "Deleting from memory card 1 · 1 of 2" / "Each is backed up to this PC first.", a memory card adding
    /// to leave it in the PS2; the rail's "Deleting 1 of 2". With saves deleted for
    /// good (<paramref name="backedUp"/> fewer than <paramref name="of"/>), "1 of the 2 is backed up to this PC first.", and
    /// nothing of a backup when none has one.
    /// </summary>
    public static CardNews DeleteBusy(string card, CardKind kind, int done, int of, int backedUp) =>
        new(CardNewsKind.Busy, "Deleting from " + card + " · " + Of(done, of), string.Join(" ", new[] { EachBackedUp(backedUp, of), kind == CardKind.Ps2Slot ? LeaveInPs2(card) : null }.OfType<string>()))
        {
            RailLine = "Deleting " + Of(done, of),
        };

    /// <summary>
    /// Delete… done: Ok "2 saves deleted from memory card 1" / "3,812 KB free now. Backups on this PC has them.", saying of how
    /// many when some were deleted for good (<paramref name="backedUp"/> fewer).
    /// </summary>
    public static CardNews Deleted(int count, string card, int? freeKb, int backedUp)
    {
        var has = backedUp <= 0 ? null
            : backedUp >= count ? "Backups on this PC has " + (count == 1 ? "it." : "them.")
            : "Backups on this PC has " + Count(backedUp) + " of them.";
        return new(
            CardNewsKind.Ok,
            Saves(count) + " deleted from " + card,
            string.Join(" ", new[] { freeKb is { } kb ? Kb(kb) + " free now." : null, has }.Where(part => part is not null)));
    }

    /// <summary>
    /// Restore…'s question (Kind Warn, Cancel the default): from a save on its card, "Restore an earlier KINGDOM HEARTS II?";
    /// from Backups on this PC for a save no longer on its card, "Restore KINGDOM HEARTS II?" / "It goes back to memory card 1,
    /// where Loadout backed it up from."; each ending with the card to leave in the PS2.
    /// </summary>
    public static CardQuestion RestoreQuestion(string title, string card, CardKind kind, bool onCard) => new(
        (onCard ? "Restore an earlier " : "Restore ") + title + "?",
        (onCard
            ? "The save on " + card + " is replaced with the backup you choose. The one there now is backed up to this PC first."
            : "It goes back to " + card + ", where Loadout backed it up from.") + Stay(kind, "the card"),
        onCard ? CardQuestionKind.Warn : CardQuestionKind.Question,
        Destructive: false,
        CancelIsDefault: true,
        "_Restore",
        Cancel);

    /// <summary>
    /// That question in the words of the news link that asks it, Put it back: "Put KINGDOM HEARTS II back?", "_Put it back". One of a save that is
    /// on its card again replaces it, and stays a Restore….
    /// </summary>
    public static CardQuestion AsPutBack(CardQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);
        const string Restore = "Restore ";
        return question.Title.StartsWith("Restore an earlier ", StringComparison.Ordinal) || !question.Title.StartsWith(Restore, StringComparison.Ordinal) ? question
            : question with
            {
                Title = "Put " + question.Title[Restore.Length..].TrimEnd('?') + " back?",
                Confirm = PutItBack,
                Show = question.Show is not { } show ? null : (option, box) => show(option, box) with { Confirm = PutItBack },
            };
    }

    private const string PutItBack = "_Put it back";

    /// <summary>
    /// A Restore… option, newest first: "Saved 27 Nov 2026, 14:05 · 184 KB · the same as on the card"; the save's first backup,
    /// last, "… · the oldest". With <paramref name="backedUp"/>,
    /// for a backup that would read as another of the picker, when it was backed up: "Saved 14 May 2004, 09:45 · backed up 15
    /// Dec 2026, 19:02 · 62 KB".
    /// </summary>
    public static string RestoreOption(DateTime saved, int kb, bool asOnCard, bool first, DateTimeOffset? backedUp = null) =>
        "Saved " + When(saved) + (backedUp is { } made ? " · backed up " + When(made) : string.Empty) + " · " + Kb(kb)
        + (asOnCard ? " · the same as on the card" : string.Empty) + (first ? " · the oldest" : string.Empty);

    /// <summary>Restore…'s note of where the backup came from: "Backed up from memory card 1.".</summary>
    public static string BackedUpFrom(string card) => "Backed up from " + card + ".";

    /// <summary>
    /// Restore…'s note when the card isn't here (Restore off): "Memory card 1 isn't here: connect to the PS2, or use Copy to… for
    /// another card."; a drive's card says to plug its drive in, PCSX2's only to use Copy to….
    /// </summary>
    public static string CardNotHere(string card, CardKind kind) =>
        Sentence(card) + " isn't here: " + kind switch
        {
            CardKind.Ps2Slot or CardKind.OplOnHdd => "connect to the PS2, or use Copy to… for another card.",
            CardKind.OplOnDrive => "plug its drive in, or use Copy to… for another card.",
            _ => "use Copy to… for another card.",
        };

    /// <summary>
    /// The same for OPL's card that the PS2 connected to doesn't have any more, as after Delete this card…: "OPL's card for Bionicle
    /// isn't on the PS2 any more: use Copy to… for another card.".
    /// </summary>
    public static string CardNotOnPs2(string card) => Sentence(card) + " isn't on the PS2 any more: use Copy to… for another card.";

    /// <summary>
    /// Restore… done: Ok "KINGDOM HEARTS II is restored as saved 20 Nov 2026, 21:30" / "On memory card 1. The one it replaced is
    /// in Backups on this PC." (without a save replaced, "On memory card 1.").
    /// </summary>
    public static CardNews Restored(string title, DateTime saved, string card, bool replaced) => new(
        CardNewsKind.Ok,
        title + " is restored as saved " + When(saved),
        "On " + card + "." + (replaced ? " The one it replaced is in Backups on this PC." : string.Empty));

    /// <summary>
    /// Restore…'s busy line: "Restoring KINGDOM HEARTS II" / "On memory card 1.", a memory card adding to leave it in the PS2;
    /// the rail's "Restoring a save", short enough never to be cut.
    /// </summary>
    public static CardNews RestoreBusy(string title, string card, CardKind kind) =>
        new(CardNewsKind.Busy, "Restoring " + title, "On " + card + "." + (kind == CardKind.Ps2Slot ? " " + LeaveInPs2(card) : string.Empty))
        {
            RailLine = "Restoring a save",
        };

    /// <summary>
    /// Put them back's question (Kind Warn, Cancel the default), in the link's words: "Put 3 saves back?" / "The saves you deleted
    /// go back to memory card 1, as they were."; with some of the <paramref name="of"/> deleted staying away, "Put 2 of the 3
    /// saves back?" / "They go back to memory card 1, as they were." (one, "The save you deleted goes back …" and "It goes back …"),
    /// so a save the same delete took for good isn't expected among them; each
    /// ending with the card to leave in the PS2, or the PS2 on for OPL's card on its hard disk; its items each save going back
    /// ("KINGDOM HEARTS II · 184 KB") and each that doesn't with why (<see cref="PutBackLeftOutItem"/>,
    /// <see cref="PutBackGoneItem"/>); "_Put them back".
    /// </summary>
    public static CardQuestion PutBackQuestion(int count, int of, string card, CardKind kind, IReadOnlyList<string> items) => new(
        "Put " + (count < of ? Count(count) + " of the " : string.Empty) + Saves(Math.Max(count, of)) + " back?",
        (count < of
            ? count == 1 ? "It goes back to " + card + ", as it was." : "They go back to " + card + ", as they were."
            : count == 1 ? "The save you deleted goes back to " + card + ", as it was." : "The saves you deleted go back to " + card + ", as they were.")
        + Stay(kind, "the card"),
        CardQuestionKind.Question,
        Destructive: false,
        CancelIsDefault: true,
        count == 1 ? PutItBack : "_Put them back",
        Cancel)
    {
        Items = items,
    };

    /// <summary>Put them back's item for a save it leaves out: "KINGDOM HEARTS II · left out: it's on memory card 1 again".</summary>
    public static string PutBackLeftOutItem(string title, string why) => title + LeftOutMark + Bare(why);

    /// <summary>Put them back's item for a save the same delete took for good, which has no backup: "DRAGON QUEST VIII · can't go back: it was deleted for good".</summary>
    public static string PutBackGoneItem(string title) => title + " · can't go back: it was deleted for good";

    /// <summary>
    /// Put them back's message when no save can go back (with <see cref="Refused"/>): a sentence for each, "KINGDOM HEARTS II can't
    /// go back: it's on memory card 1 again.".
    /// </summary>
    public static string CantGoBack(string title, string why) => title + " can't go back: " + Bare(why) + ".";

    /// <summary>Why Put them back leaves out a save on its card again, which it never replaces: "it's on memory card 1 again".</summary>
    public static string OnCardAgain(string card) => "it's on " + card + " again";

    /// <summary>Why Put them back leaves out a save whose backup from the delete no longer holds it, or is gone.</summary>
    public const string PutBackBackupChanged = "its backup on this PC was changed or deleted";

    /// <summary>Why Put them back leaves out a save whose backup may be incomplete, which never goes back on a card.</summary>
    public const string PutBackBackupIncomplete = "its backup may be incomplete";

    /// <summary>
    /// Why Put them back leaves out a save past the room the saves before it leave: "it needs 184 KB, and 100 KB is free"; on
    /// PCSX2's folder card holding more than one game sees, where the figures are those of its game's saves going back, it and
    /// those before it, "its game's saves need 900 KB, and 500 KB is free for them".
    /// </summary>
    public static string PutBackNoRoom(int neededKb, int freeKb, bool perGame) => perGame
        ? "its game's saves need " + Room(neededKb, freeKb).Needed + ", and " + Room(neededKb, freeKb).Free + " is free for them"
        : "it needs " + Room(neededKb, freeKb).Needed + ", and " + Room(neededKb, freeKb).Free + " is free";

    /// <summary>
    /// Put them back's busy line: "Restoring to memory card 1 · 1 of 3" / "Each goes back as it was when you deleted it.", with
    /// the card to leave in the PS2, or the PS2 on for OPL's card on its hard disk; the rail's "Restoring 1 of 3".
    /// </summary>
    public static CardNews PutBackBusy(string card, CardKind kind, int done, int of) =>
        new(CardNewsKind.Busy, "Restoring to " + card + " · " + Of(done, of), "Each goes back as it was when you deleted it." + Stay(kind, card))
        {
            RailLine = "Restoring " + Of(done, of),
        };

    /// <summary>
    /// Put them back done: Ok "3 saves restored to memory card 1" / "Each is as it was when you deleted it."; with some left
    /// out, "2 of 3 saves restored to memory card 1", the runner adding which and why.
    /// </summary>
    public static CardNews PutBack(int done, int of, string card) => new(
        CardNewsKind.Ok,
        (done >= of ? Saves(done) : Count(done) + " of " + Saves(of)) + " restored to " + card,
        done == 1 ? "It's as it was when you deleted it." : "Each is as it was when you deleted it.");

    /// <summary>The last item of Format…'s first saves: "and 3 more".</summary>
    public static string AndMore(int count) => "and " + Count(count) + " more";

    /// <summary>
    /// Format… of a memory card (Kind Warn, Destructive, Cancel the default): "Format memory card 2?" / "Formatting erases
    /// everything on memory card 2: 9 saves, 2,140 KB. Loadout backs up the whole card to this PC first, …" with "_Back up and
    /// format"; with no saves, "Memory card 2 has no saves. …" with "_Format".
    /// </summary>
    public static CardQuestion FormatQuestion(string card, int saves, int kb, IReadOnlyList<string> items) =>
        FormatAsked(
            card,
            saves == 0
                ? Sentence(card) + " has no saves. Formatting makes it a fresh, empty PS2 memory card." + Stay(CardKind.Ps2Slot, "the card")
                : "Formatting erases everything on " + card + ": " + Saves(saves) + ", " + Kb(kb)
                    + ". " + BacksUpFirst + Stay(CardKind.Ps2Slot, "the card"),
            saves == 0,
            items);

    /// <summary>
    /// Format… of a card that isn't formatted: "Memory card 2 isn't formatted, so there's nothing on it to read or back up. …"
    /// with "_Format"; PCSX2's folder card (<paramref name="kind"/>) without the memory card's last sentence, as it is on this
    /// PC.
    /// </summary>
    public static CardQuestion FormatUnformattedQuestion(string card, CardKind kind = CardKind.Ps2Slot) => FormatAsked(
        card,
        Sentence(card) + " isn't formatted, so there's nothing on it to read or back up. Formatting makes it an empty PS2 memory card." + Stay(kind, "the card"),
        plain: true,
        []);

    /// <summary>
    /// Format… of PCSX2's folder card that isn't formatted while its folder on this PC holds <paramref name="kb"/> of saves,
    /// which the format backs up first: "PCSX2 shows nothing on it, but its folder holds 4 KB. …" with "_Back up and format",
    /// the title naming the card.
    /// </summary>
    public static CardQuestion FormatUnformattedHoldingQuestion(string card, int kb) => FormatAsked(
        card,
        "PCSX2 shows nothing on it, but its folder holds " + Kb(kb) + ". Loadout backs that up to this PC first, then makes it an empty PS2 memory card.",
        plain: false,
        []);

    /// <summary>
    /// Format… of OPL's game card or a PCSX2 card: "Format OPL's card for Kingdom Hearts II?" / "Formatting erases everything on
    /// it: 3 saves, 412 KB. …", the title naming the card, never its file's ID.
    /// OPL's card says its own size (<paramref name="sizeMb"/>, null when it isn't known), as a format frees no
    /// room in OPL's partition: "The card keeps its name and its 8 MB, so OPL goes on using it.".
    /// </summary>
    public static CardQuestion FormatImageQuestion(string card, CardKind kind, int saves, int kb, IReadOnlyList<string> items, int? sizeMb = null)
    {
        var pcsx2 = kind is CardKind.Pcsx2File or CardKind.Pcsx2Folder;
        var keeps = " The card keeps its name and " + (!pcsx2 && sizeMb is { } mb ? "its " + Count(mb) + " MB" : "size") + ", so " + (pcsx2 ? "PCSX2" : "OPL") + " goes on using it.";
        return FormatAsked(
            card,
            saves == 0
                ? Sentence(card) + " has no saves. Formatting makes it a fresh, empty PS2 memory card." + keeps + Stay(kind, card)
                : "Formatting erases everything on it: " + Saves(saves) + ", " + Kb(kb) + ". " + BacksUpFirst + keeps + Stay(kind, card),
            saves == 0,
            items);
    }

    /// <summary>
    /// Format…'s second question, when some saves can't be read during the backup (Kind Warn, Destructive): "Some saves on
    /// memory card 2 can't be read" / "Loadout backed up 7 of 9 saves to this PC. These 2 can't be read, …",
    /// the saves as its items.
    /// </summary>
    public static CardQuestion FormatAnywayQuestion(string card, int backedUp, int of, IReadOnlyList<string> unread)
    {
        ArgumentNullException.ThrowIfNull(unread);
        return new CardQuestion(
            "Some saves on " + card + " can't be read",
            "Loadout backed up " + Count(backedUp) + " of " + Saves(of) + " to this PC. "
                + (unread.Count == 1 ? "This one can't be read, so formatting loses it." : "These " + Count(unread.Count) + " can't be read, so formatting loses them.")
                + " If the card is damaged, formatting may be the only way to use it again.",
            CardQuestionKind.Warn,
            Destructive: true,
            CancelIsDefault: true,
            "_Format anyway",
            Cancel)
        {
            Items = unread,
        };
    }

    /// <summary>
    /// Format…'s second question cancelled: Warn "Memory card 2 wasn't formatted" / "The 7 saves Loadout could read are in its
    /// backup under WHOLE-CARD BACKUPS.".
    /// </summary>
    public static CardNews FormatCancelled(string card, int backedUp) => new(
        CardNewsKind.Warn,
        Sentence(card) + " wasn't formatted",
        backedUp switch
        {
            <= 0 => "Loadout could read none of its saves; its backup under WHOLE-CARD BACKUPS holds the rest of the card.",
            1 => "The save Loadout could read is in its backup under WHOLE-CARD BACKUPS.",
            _ => "The " + Count(backedUp) + " saves Loadout could read are in its backup under WHOLE-CARD BACKUPS.",
        });

    /// <summary>
    /// Format…'s busy line, with no Cancel: "Formatting memory card 2" / "Leave the card in the PS2, and the PS2 on, until
    /// it's done." (OPL's card on the PS2: to leave the PS2 on; PCSX2's: to leave it closed, or while it runs
    /// (<paramref name="pcsx2Running"/>) to leave the card out of its slots, M4); the rail's "Formatting a card".
    /// </summary>
    public static CardNews Formatting(string card, CardKind kind, bool pcsx2Running = false) => new(
        CardNewsKind.Busy,
        "Formatting " + card,
        kind is CardKind.Pcsx2File or CardKind.Pcsx2Folder ? (pcsx2Running ? LeaveOutOfPcsx2Slots : LeavePcsx2Closed) : Stay(kind, "the card").TrimStart())
    {
        RailLine = "Formatting a card",
        NoStop = WaitFormatting(card),
    };

    /// <summary>
    /// Format… done: Ok "Memory card 2 is formatted" / "It's empty now. Its backup is under WHOLE-CARD BACKUPS.", its news link "Open
    /// the backup" saying the rest; a card with nothing to back up, "It's empty now.". A <paramref name="backupFile"/>
    /// that isn't a <c>.ps2</c> is a file that wasn't a card, kept as it was, which Loadout can't open as one:
    /// "It's empty now. Its contents are kept as a file under WHOLE-CARD BACKUPS.".
    /// </summary>
    /// <param name="card">The card's sentence name.</param>
    /// <param name="backupFile">The whole-card backup made before the format (<see cref="SaveBackups.BackUpWholeCard"/>); null for none.</param>
    public static CardNews Formatted(string card, string? backupFile) => new(
        CardNewsKind.Ok,
        Sentence(card) + " is formatted",
        "It's empty now."
            + (backupFile is null ? string.Empty
                : backupFile.EndsWith(".ps2", StringComparison.OrdinalIgnoreCase) ? " Its backup is under WHOLE-CARD BACKUPS."
                : " Its contents are kept as a file under WHOLE-CARD BACKUPS."));

    /// <summary>
    /// Delete backups… (Kind Warn, Destructive): "Delete the backups of 2 saves?" / "Their 7 backups on this PC are deleted for
    /// good.", then that the saves stay on their cards, or which of them (<paramref name="gone"/>, by title) are no longer on
    /// their cards, so these are their only copies: "this is its only copy." when the one gone save has one backup of its
    /// own (<paramref name="goneBackups"/>; without it, all <paramref name="backups"/> are that save's when it is the only one
    /// selected, else it is taken to have several). Backups the user keeps for good (<paramref name="kept"/>) go too, so it says
    /// them first: "1 of them is kept for good.".
    /// </summary>
    public static CardQuestion DeleteBackupsQuestion(IReadOnlyList<string> titles, int backups, IReadOnlyList<string> gone, int? goneBackups = null, int kept = 0)
    {
        ArgumentNullException.ThrowIfNull(titles);
        ArgumentNullException.ThrowIfNull(gone);
        var one = titles.Count == 1;
        var deleted = backups == 1
            ? (one ? "Its" : "Their") + " backup on this PC is deleted for good."
            : (one ? "Its " : "Their ") + Backups(backups) + " on this PC are deleted for good.";
        var only = (goneBackups ?? (one ? backups : 2)) == 1 ? "this is its only copy." : "these are its only copies.";
        var stays = gone.Count switch
        {
            0 => one ? " The save on its card stays as it is." : " The saves on their cards stay as they are.",
            1 => " " + gone[0] + " isn't on its card any more: " + only,
            _ => " " + Count(gone.Count) + " of them aren't on their cards any more: these are their only copies.",
        };
        var keeps = kept <= 0 ? string.Empty
            : backups == 1 ? "It is kept for good. "
            : Count(kept) + (kept == 1 ? " of them is kept for good. " : " of them are kept for good. ");
        return new("Delete the backups of " + What(titles) + "?", keeps + deleted + stays, CardQuestionKind.Warn, Destructive: true, CancelIsDefault: true, "_Delete for good", Cancel);
    }

    /// <summary>Keep a backup…'s Confirm for a backup that can be kept.</summary>
    public const string KeepConfirm = "_Keep it";

    /// <summary>Keep a backup…'s Confirm for a backup kept for good now.</summary>
    public const string StopKeepingConfirm = "_Stop keeping it";

    /// <summary>Keep a backup…'s note for a backup kept for good now.</summary>
    public const string StopKeepingNote = "Nothing is deleted now: it's one of the save's other backups again.";

    /// <summary>Why the oldest backup can't be picked to be kept, and Keep a backup… is off with it alone.</summary>
    public const string KeepOldest = "The oldest backup is always kept.";

    /// <summary>Why a backup of a save known to be incomplete can't be kept for good.</summary>
    public const string KeepIncomplete = "This backup may be incomplete.";

    /// <summary>Why Keep a backup… is off for backups from a card Loadout doesn't know, which it never deletes by itself.</summary>
    public const string KeepUnknownCard = "Loadout doesn't know which card this came from, so it never deletes its backups by itself.";

    /// <summary>Keep a backup…'s title: "Keep a backup of Kingdom Hearts II for good?".</summary>
    public static string KeepTitle(string title) => "Keep a backup of " + title + " for good?";

    /// <summary>Keep a backup…'s question as it opens (Kind Question); the picker, the note and what each option shows are the plan's.</summary>
    public static CardQuestion KeepQuestion(string title) => new(
        KeepTitle(title),
        "Loadout deletes the older backups of a save by itself and keeps the newest 5 and the oldest. One you keep stays until you delete it.",
        CardQuestionKind.Question,
        Destructive: false,
        CancelIsDefault: false,
        KeepConfirm,
        Cancel);

    /// <summary>
    /// A Keep a backup… option, as Restore…'s with its state: "Saved 27 Nov 2026, 14:05 · 184 KB · kept for good", " · the oldest,
    /// always kept", " · may be incomplete"; nothing after one that is none of them.
    /// </summary>
    public static string KeepOption(SaveBackupRecord backup, bool backedUp = false)
    {
        ArgumentNullException.ThrowIfNull(backup);
        return RestoreOption(backup.Saved, backup.Kb, asOnCard: false, first: false, backedUp ? backup.Made : null)
            + (backup.IsFirst ? " · the oldest, always kept" : backup.Kept ? " · kept for good" : string.Empty)
            + (backup.Incomplete ? MayBeIncompleteOption : string.Empty);
    }

    /// <summary>
    /// A backup kept for good, or no more: Ok "A backup of KINGDOM HEARTS II is kept for good" / "The one saved 27 Nov 2026, 14:05
    /// stays until you delete it.", and "A backup of KINGDOM HEARTS II isn't kept for good any more" / "The one saved 27 Nov 2026,
    /// 14:05 is one of its other backups again. Nothing was deleted.".
    /// </summary>
    public static CardNews BackupKept(string title, DateTime saved, bool keep) => keep
        ? new(CardNewsKind.Ok, "A backup of " + title + " is kept for good", "The one saved " + When(saved) + " stays until you delete it.")
        : new(CardNewsKind.Ok, "A backup of " + title + " isn't kept for good any more", "The one saved " + When(saved) + " is one of its other backups again. Nothing was deleted.");

    /// <summary>Keep a backup… that changed nothing, as the backup is gone or the mark couldn't be kept: Error "Nothing was changed" / why.</summary>
    public static CardNews BackupNotKept(string message) => new(CardNewsKind.Error, "Nothing was changed", End(Bare(message)));

    /// <summary>
    /// Delete this backup… (Kind Warn, Destructive): "Delete this backup of memory card 1?" / ""Memory card 1 · 2026-11-27
    /// 14.05.ps2" is deleted from this PC for good.", then by why it was made: "The card stays as it is.", the only copy of what
    /// the card held before it was formatted, or the copy from before a change that didn't finish.
    /// One made by Back up the whole card, or put back since, whose card is
    /// <paramref name="gone"/> from the PS2 says that instead, and that this backup can put it back where it can
    /// (<paramref name="canGoBack"/>).
    /// </summary>
    public static CardQuestion DeleteWholeCardQuestion(string fileName, string card, WholeCardReason reason, bool gone = false, bool canGoBack = false) => new(
        "Delete this backup of " + card + "?",
        "\"" + fileName + "\" is deleted from this PC for good. " + reason switch
        {
            WholeCardReason.BeforeFormat => "It is the only copy of what " + card + " held before it was formatted.",
            WholeCardReason.CutChange => "It is the copy of " + card + " from before a change that didn't finish.",
            WholeCardReason.BeforeGiveMemoryCards => "It is the only copy of what " + card + " held before Give memory cards… replaced it.",
            WholeCardReason.BeforeInstall => "It is the only copy of what " + card + " held before an install replaced it.",
            WholeCardReason.BeforeDelete => "It is the only copy of what " + card + " held before it was deleted.",
            _ when gone => Sentence(card) + " isn't on the PS2 any more" + (canGoBack ? ", and this backup can put it back." : "."),
            _ => "The card stays as it is.",
        },
        CardQuestionKind.Warn,
        Destructive: true,
        CancelIsDefault: true,
        "_Delete for good",
        Cancel);

    /// <summary>M13: Warn "Memory card 1 changed since Loadout read it" / "Loadout read it again and changed nothing. Check the saves and try again.".</summary>
    public static CardNews CardChanged(string card) =>
        new(CardNewsKind.Warn, Sentence(card) + " changed since Loadout read it", "Loadout read it again and changed nothing. Check the saves and try again.");

    /// <summary>
    /// M14, the memory card in <paramref name="slot"/> taken out during a job: Error "Memory card 2 isn't in the PS2" / "2 of 5
    /// saves were copied before it was taken out: … Loadout then checks the save it was copying." while a save was cut
    /// (<paramref name="cut"/>, by title), or "Nothing changed on it. …" when none was done or cut. The other ways round, and
    /// the other jobs' verbs are here too.
    /// </summary>
    public static CardNews TakenOut(int slot, CardWork work, IReadOnlyList<string> done, int of, string? cut)
    {
        ArgumentNullException.ThrowIfNull(done);
        const string PutBack = "Put it back and choose Connect again";
        var detail = done.Count > 0
            ? SavesDone(work, done.Count, of) + " before it was taken out: " + Join(done) + ". " + PutBack + (cut is null ? "." : "; Loadout then checks the save it was " + Doing(work) + ".")
            : cut is null ? "Nothing changed on it. " + PutBack + "."
            : "It was taken out while Loadout was " + Doing(work) + " " + cut + ". " + PutBack + "; Loadout then checks that save.";
        return new(CardNewsKind.Error, "Memory card " + Number(slot) + " isn't in the PS2", detail);
    }

    /// <summary>
    /// M15, no room mid-way: Error "There isn't room on memory card 2" / "SILENT HILL 2 needs 1,203 KB, and 380 KB is free. It
    /// wasn't copied; the 2 saves before it were.". On
    /// PCSX2's folder card holding more than one game sees (<paramref name="perGame"/>), the game's figures, as the plans say
    /// them: "… and 7 KB is free for its game, as PCSX2 gives each game up to 8 MB of a folder card. It wasn't added.".
    /// </summary>
    public static CardNews NoRoom(string target, CardWork work, string title, int neededKb, int freeKb, int before, bool perGame = false) => new(
        CardNewsKind.Error,
        NoRoomOn(target),
        title + " needs " + Room(neededKb, freeKb).Needed + ", and " + Room(neededKb, freeKb).Free + " is free" + (perGame ? " for its game" + EachGame : string.Empty) + ". It wasn't " + Done(work)
            + (before switch
            {
                <= 0 => ".",
                1 => "; the save before it was.",
                _ => "; the " + Count(before) + " saves before it were.",
            }));

    /// <summary>M16, the guard refused: Error "Loadout keeps this as it is" / "&lt;reason&gt;. Nothing changed.".</summary>
    public static CardNews GuardRefused(string reason) => new(CardNewsKind.Error, "Loadout keeps this as it is", Bare(reason) + ". Nothing changed.");

    /// <summary>
    /// M17, the connection lost during a write to a memory card: Error "Some saves may not be copied" / what is safe first, "The
    /// saves are still on memory card 1.", then "The connection was lost while Loadout was writing FINAL FANTASY X to memory
    /// card 2. Choose Connect again: Loadout checks what the card has." (moving, "… on memory card 1 or on this PC"; a delete,
    /// "Backups on this PC has every save it was deleting."). An add's, and a copy's from
    /// Backups on this PC (<paramref name="source"/> null) are here too.
    /// </summary>
    public static CardNews ConnectionLost(CardWork work, string title, string target, string? source, int backedUp, int of) => new(
        CardNewsKind.Error,
        MayNot(work),
        StillSafe(work, source, backedUp, of) + "The connection was lost while Loadout was "
            + (work == CardWork.Delete ? "deleting " + title + " from " : "writing " + title + " to ") + target + ". Choose Connect again: Loadout checks what the card has.");

    /// <summary>
    /// M17 for OPL's game card on the PS2: Error "Some saves may not be copied" / what is safe first, as
    /// <see cref="ConnectionLost"/> says it, then "The connection was lost while Loadout was writing OPL's card for Kingdom
    /// Hearts II. Choose Connect again: Loadout checks that card and puts it back as it was if needed.".
    /// </summary>
    public static CardNews ConnectionLostOpl(CardWork work, string card, string? source, int backedUp, int of) => new(
        CardNewsKind.Error,
        MayNot(work),
        StillSafe(work, source, backedUp, of) + "The connection was lost while Loadout was writing " + card + ". Choose Connect again: " + PutsItBack);

    /// <summary>
    /// M18, the backup on this PC before a change failed: Error "Nothing was deleted" ("Nothing was moved", "Nothing was
    /// replaced", "Memory card 2 wasn't formatted") / "Loadout couldn't back up KINGDOM HEARTS II to this PC first: &lt;message&gt;.
    /// Check the saves backups folder in Settings." (C13-2). <paramref name="name"/> is the save's title, or the card's for a
    /// format and a card Give memory cards… replaces.
    /// </summary>
    public static CardNews BackupFailed(BackupFirst before, string name, string message) => new(
        CardNewsKind.Error,
        before switch
        {
            BackupFirst.Delete => "Nothing was deleted",
            BackupFirst.Move => "Nothing was moved",
            BackupFirst.Replace => "Nothing was replaced",
            _ => Sentence(name) + " wasn't formatted",
        },
        "Loadout couldn't back up " + name + " to this PC first: " + Bare(message) + ". Check the saves backups folder in Settings.");

    /// <summary>
    /// M19, a drive taken out during a job: Error "USBSTICK (X:) was taken out" / "2 of 5 saves were copied before that. Plug it in
    /// again to see its cards.".
    /// </summary>
    public static CardNews DriveTakenOut(string drive, CardWork work, int done, int of) => new(
        CardNewsKind.Error,
        drive + " was taken out",
        (done <= 0 ? "Nothing was " + Done(work) : SavesDone(work, done, of)) + " before that. Plug it in again to see its cards.");

    /// <summary>
    /// J4: why Copy to… lists a drive's card off whose drive its plan found taken out, M19's words:
    /// "Kingdom Hearts II · USBSTICK (X:) was taken out".
    /// </summary>
    public static string DriveTakenOutWhy(string drive) => drive + " was taken out";

    /// <summary>J4: Copy to…'s note for that card: "USBSTICK (X:) was taken out. Plug it in again to see its cards.".</summary>
    public static string DriveTakenOutNote(string drive) => drive + " was taken out. Plug it in again to see its cards.";

    /// <summary>
    /// M19 during an in-place write: Error "USBSTICK (X:) was taken out" / "Loadout was writing OPL's card for Kingdom Hearts II.
    /// Plug the drive in again, and Loadout puts the card back as it was.".
    /// </summary>
    public static CardNews DriveTakenOutWriting(string drive, string card) => new(
        CardNewsKind.Error,
        drive + " was taken out",
        "Loadout was writing " + card + ". Plug the drive in again, and Loadout puts the card back as it was.");

    /// <summary>
    /// M19 for Format… of a drive's card whose drive was taken out before the format began (its backup's read, or the card's
    /// opening): Error "USBSTICK (X:) was taken out" / "OPL's card for Kingdom Hearts II on USBSTICK (X:) wasn't formatted. Plug
    /// the drive in again to see its cards.".
    /// </summary>
    public static CardNews DriveTakenOutBeforeFormat(string drive, string card) => new(
        CardNewsKind.Error,
        drive + " was taken out",
        Sentence(card) + " wasn't formatted. Plug the drive in again to see its cards.");

    /// <summary>
    /// M19 for the put-right of a drive's card whose drive was taken out again as Loadout put it right, its record kept for the
    /// next time: Error "USBSTICK (X:) was taken out" / "Loadout was checking OPL's card for Kingdom Hearts II on USBSTICK (X:)
    /// after a change that didn't finish. Plug the drive in again, and Loadout checks it again.".
    /// </summary>
    public static CardNews DriveTakenOutChecking(string drive, string card) => new(
        CardNewsKind.Error,
        drive + " was taken out",
        "Loadout was checking " + card + " after a change that didn't finish. Plug the drive in again, and Loadout checks it again.");

    /// <summary>
    /// Closing Loadout during a copy (Kind Warn, Cancel the default): "Stop writing memory card 2?" / "Loadout is copying saves to
    /// it. …", "_Stop and close" / "Keep copying".
    /// </summary>
    public static CardQuestion StopWritingQuestion(string card) => new(
        "Stop writing " + card + "?",
        "Loadout is copying saves to it. If it stops now, the save being copied is removed again; the ones before it stay.",
        CardQuestionKind.Warn,
        Destructive: false,
        CancelIsDefault: true,
        "_Stop and close",
        "Keep copying");

    /// <summary>The message (OK only) when Loadout is closed during a format: "Loadout is formatting memory card 2. Wait until it's done: …".</summary>
    public static string WaitFormatting(string card) => "Loadout is formatting " + card + ". Wait until it's done: stopping now could leave the card unusable.";

    /// <summary>
    /// The message (OK only) when Loadout is closed during a card image's one write: "Loadout is writing OPL's card for Kingdom
    /// Hearts II. …".
    /// </summary>
    public static string WaitWriting(string card) => "Loadout is writing " + card + ". Wait until it's done: it takes a few seconds.";

    /// <summary>
    /// Closing's question for a job of <paramref name="kind"/> that writes <paramref name="card"/> (the design's for a copy,
    /// <see cref="StopWritingQuestion"/>); null
    /// for a job that only reads a card or changes this PC, which closing stops without asking.
    /// </summary>
    public static CardQuestion? StopQuestion(string card, CardCancelKind kind) => kind switch
    {
        CardCancelKind.Copy => StopWritingQuestion(card),
        CardCancelKind.Add => Stopping("Stop writing " + card + "?", "Loadout is adding saves to it. If it stops now, the save being added is removed again; the ones before it stay.", "Keep adding"),
        CardCancelKind.Delete => Stopping("Stop writing " + card + "?", "Loadout is deleting saves from it. If it stops now, the saves it deleted stay deleted, and Backups on this PC has each of them.", "Keep deleting"),
        CardCancelKind.DeleteForGood => Stopping("Stop writing " + card + "?", "Loadout is deleting saves from it. If it stops now, the saves it deleted stay deleted.", "Keep deleting"),
        CardCancelKind.Restore => Stopping("Stop writing " + card + "?", "Loadout is restoring saves to it. If it stops now, the save being written is removed again; any restored before it stay, and Backups on this PC has any save that was replaced.", "Keep restoring"),
        CardCancelKind.PutBack => Stopping("Stop writing " + card + "?", "Loadout is restoring saves to it. If it stops now, the save being written is removed again; the ones before it stay. Backups on this PC has them all.", "Keep restoring"),
        CardCancelKind.Format => Stopping("Stop formatting " + card + "?", "Loadout is backing it up before formatting it. If it stops now, nothing on the card changes.", "Keep formatting"),
        CardCancelKind.DeleteCard => Stopping("Stop deleting " + card + "?", "Loadout is backing it up before deleting it. If it stops now, the card stays on the PS2 as it is.", "Keep deleting"),
        CardCancelKind.DeleteEmptyCard => Stopping("Stop deleting " + card + "?", "Loadout is reading it before deleting it. If it stops now, the card stays on the PS2 as it is.", "Keep deleting"),
        _ => null,
    };

    /// <summary>
    /// Cancel's tooltip while a job of <paramref name="kind"/> runs: the design's for a copy (<see cref="CancelTip"/>), and the
    /// others'.
    /// </summary>
    public static string CancelTipFor(CardCancelKind kind) => kind switch
    {
        CardCancelKind.Reading => "Stops reading the card; nothing changes.",
        CardCancelKind.Add => "Stops after removing the save being added; the saves before it are done.",
        CardCancelKind.Delete => "Stops after the save being deleted; the saves before it stay deleted, and Backups on this PC has them.",
        CardCancelKind.DeleteForGood => "Stops after the save being deleted; the saves before it stay deleted.",
        CardCancelKind.Restore => "Stops and removes the save being written again; any restored before it stay, and Backups on this PC has any save that was replaced.",
        CardCancelKind.PutBack => "Stops after removing the save being restored; the saves before it stay, and Backups on this PC has them all.",
        CardCancelKind.BackUp => "Stops after the save being backed up; the saves before it are on this PC.",
        CardCancelKind.BackUpWholeCard => "Stops backing up the card; nothing is kept on this PC.",
        CardCancelKind.Export => "Stops after the save being exported; the saves before it stay where you put them.",
        CardCancelKind.Format => "Stops the backup before the card is formatted; nothing on the card changes.",
        CardCancelKind.DeleteCard => "Stops the backup before the card is deleted; the card stays on the PS2 as it is.",
        CardCancelKind.DeleteEmptyCard => "Stops before the card is deleted; it stays on the PS2 as it is.",
        _ => CancelTip,
    };

    /// <summary>What closing Loadout stops while a put-right's answer changes a memory card.</summary>
    public const string ClosingWhilePuttingRight =
        "Loadout is checking a memory card after a change that didn't finish. Closing stops it, and the next Connect checks the card again.";

    /// <summary>
    /// What closing Loadout stops while a Connect's put-right writes OPL's card's backup back on the PS2's hard disk, a whole
    /// write and read again: the words a job's own put-back waits with (<see cref="WaitPuttingBack"/>),
    /// adding what OPL does until the next Connect.
    /// </summary>
    public static string ClosingWhilePuttingBack(string card) =>
        PuttingBackNow(card) + " Closing stops it, and the next Connect puts it back again. OPL may not load this card until then.";

    /// <summary>
    /// What closing Loadout stops while a drive's cards are put right as it is plugged in, a card's backup maybe written back.
    /// </summary>
    public static string ClosingWhilePuttingRightOn(string drive) =>
        "Loadout is checking the cards on " + drive + " after a change that didn't finish, and may be putting one back. Closing stops it, and Loadout checks them again when the drive is plugged in next. OPL may not load such a card until then.";

    /// <summary>
    /// A job that met an error nothing handled, ended: Error "The card job stopped" / "Loadout met
    /// an error it didn't expect. The Logs page has the details.".
    /// </summary>
    public static CardNews JobStopped { get; } =
        new(CardNewsKind.Error, "The card job stopped", "Loadout met an error it didn't expect. The Logs page has the details.");

    // A move's line for both its cards.
    private const string LeaveBoth = "Leave both memory cards in the PS2, and the PS2 on, until it's done.";

    // What Connect does for OPL's card on the PS2 whose change didn't finish.
    private const string PutsItBack = "Loadout checks that card and puts it back as it was if needed.";

    // Format…'s backup, and the way back from it.
    private const string BacksUpFirst = "Loadout backs up the whole card to this PC first, and you can copy saves back from it.";

    // Closing during a put-back: what Loadout is doing, the same for a job's and a Connect's.
    private static string PuttingBackNow(string card) => "Loadout is putting " + card + " back as it was, after a change that didn't finish.";

    // The saves a copy or an add replaces, some of them (apart, by title) known to be incomplete, whose backups Restore… never
    // offers, as Delete… tells them: "The save it replaces is backed up to this PC first. It may be incomplete, so Restore… and
    // Copy to… won't use its backup, but Export… can."; of several written, "The saves they replace are … first. Of those, KINGDOM
    // HEARTS II may be incomplete, so … Restore… brings the others back.".
    private static string ReplacedKept(bool one, IReadOnlyList<string> apart, int replaced)
    {
        var others = replaced - apart.Count;
        return (one ? "The save it replaces is backed up to this PC first. " : "The saves they replace are backed up to this PC first. Of those, ")
            + KeptApart(apart, alone: one)
            + (others > 0 ? " Restore… brings the other" + (others == 1 ? string.Empty : "s") + " back." : string.Empty);
    }

    // What Copy to… says of the saves it copies that are known to be incomplete (by title): the copies are no better.
    private static string CopyMayBeIncomplete(int count, IReadOnlyList<string>? incomplete) =>
        incomplete is not { Count: > 0 } ? string.Empty
        : count == 1 ? " It may be incomplete, so a game may not load the copy either."
        : " " + Join(incomplete) + " may be incomplete, so a game may not load " + (incomplete.Count == 1 ? "its copy" : "their copies") + " either.";

    // What is safe after a write cut short, said first: the files on this PC an add writes, the
    // backups a delete made (backedUp of its saves have one, H-I1; nothing when none has), the saves at a copy's source. With the
    // space before what follows.
    private static string StillSafe(CardWork work, string? source, int backedUp, int of) => work switch
    {
        CardWork.Add => "Their files are still on this PC. ",
        CardWork.Delete => backedUp <= 0 ? string.Empty
            : backedUp >= of ? "Backups on this PC has every save it was deleting. "
            : "Backups on this PC has " + Count(backedUp) + " of the " + Saves(of) + " it was deleting. ",
        CardWork.Move when source is not null => "The saves are still on " + source + " or on this PC. ",
        _ when source is not null => "The saves are still on " + source + ". ",
        _ => "The saves are still on this PC. ",
    };

    // How many of the saves a delete backs up first; null for none.
    private static string? EachBackedUp(int backedUp, int of) =>
        backedUp <= 0 ? null
        : backedUp >= of ? "Each is backed up to this PC first."
        : Count(backedUp) + " of the " + Count(of) + (backedUp == 1 ? " is" : " are") + " backed up to this PC first.";

    // What a move's question says once for both its cards: both memory cards in one line, else the source's and the
    // target's own (a memory card's covers the PS2 on, OPL's card on the PS2 says it, PCSX2's to leave it closed, or the card
    // out of its slots while it runs); the source's alone without a target.
    private static string MoveStay(CardKind sourceKind, string source, CardKind? targetKind, string? target, bool pcsx2Running = false)
    {
        if (sourceKind == CardKind.Ps2Slot && targetKind == CardKind.Ps2Slot)
        {
            return " " + LeaveBoth;
        }

        var kinds = targetKind is { } kind ? new[] { sourceKind, kind } : [sourceKind];
        var lines = new List<string>();
        if (sourceKind == CardKind.Ps2Slot)
        {
            lines.Add(LeaveInPs2(source));
        }
        else if (targetKind == CardKind.Ps2Slot)
        {
            lines.Add(LeaveInPs2(target!));
        }
        else if (kinds.Contains(CardKind.OplOnHdd))
        {
            lines.Add(LeavePs2On);
        }

        if (targetKind is not null && kinds.Any(each => each is CardKind.Pcsx2File or CardKind.Pcsx2Folder))
        {
            lines.Add(pcsx2Running ? LeaveOutOfPcsx2Slots : LeavePcsx2Closed);
        }

        return string.Concat(lines.Select(line => " " + line));
    }

    // Closing's question while a job writes a card: Kind Warn, Cancel (keep going) the default.
    private static CardQuestion Stopping(string title, string body, string keep) =>
        new(title, body, CardQuestionKind.Warn, Destructive: false, CancelIsDefault: true, "_Stop and close", keep);

    /// <summary>
    /// The message closing Loadout shows at a step no Cancel stops (Kind Warn, OK only), its body <paramref name="wait"/>
    /// (<see cref="WaitFormatting"/>, <see cref="WaitWriting"/>); the window stays open.
    /// </summary>
    public static CardQuestion WaitBeforeClosing(string wait) => Refused("Loadout can't close yet", wait);

    // "There isn't room on memory card 2".
    private static string NoRoomOn(string card) => "There isn't room on " + card;

    // Copy to…'s room: "They need 596 KB, and memory card 2 has 6,100 KB free."
    private static string Needs(bool one, int neededKb, string target, int freeKb) =>
        (one ? "It needs " : "They need ") + Room(neededKb, freeKb).Needed + ", and " + target + " has " + Room(neededKb, freeKb).Free + " free.";

    // The same on PCSX2's folder card holding more than one game sees, a game's figures: "It needs 20 KB, and PCSX2's Mcd002
    // has 7 KB free for its game, as PCSX2 gives each game up to 8 MB of a folder card.".
    private static string NeedsForGame(bool one, int neededKb, string target, int freeKb) =>
        (one ? "It needs " : "Those of one game need ") + Room(neededKb, freeKb).Needed + ", and " + target + " has " + Room(neededKb, freeKb).Free
        + (one ? " free for its game" : " free for that game") + EachGame + ".";

    // A job that did nothing: "Nothing was copied.", a format's "Nothing on the card changed.".
    private static string NothingWas(CardWork work) => work == CardWork.Format ? "Nothing on the card changed." : "Nothing was " + Done(work) + ".";

    // M17's headline: "Some saves may not be copied", a move's too.
    private static string MayNot(CardWork work) => "Some saves may not be " + (work == CardWork.Move ? "copied" : Done(work));

    // A format question: Kind Warn, Destructive, Cancel the default; "_Format" when nothing is backed up first.
    private static CardQuestion FormatAsked(string card, string body, bool plain, IReadOnlyList<string> items) =>
        new("Format " + card + "?", body, CardQuestionKind.Warn, Destructive: true, CancelIsDefault: true, plain ? "_Format" : "_Back up and format", Cancel)
        {
            Items = items,
        };
}
