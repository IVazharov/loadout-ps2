namespace Loadout.Cards;

/// <summary>
/// The texts the card actions' plans (<see cref="CardActions"/>) need that the spec doesn't give, all wording for the UX
/// review: a card that can't take saves for a reason Appendix B doesn't name, a save left out because the one it would
/// replace can't be backed up first (C13-5), a save file with nothing in it (C13-8), a card of a PS2 Loadout can't tell
/// again (C13-12), a save Loadout can't delete (C13-14), a refused plan's message, and Restore…'s room.
/// </summary>
public static partial class CardTexts
{
    /// <summary>An item's end for a save that replaces one whose time isn't known: " · replaces the one there".</summary>
    public const string ReplacesThereUndated = " · replaces the one there";

    /// <summary>Why a save is left out when another one chosen goes to the same folder (wording for the UX review).</summary>
    public const string SameFolderTwice = "another one chosen has the same folder name";

    // Why a game's figures stand for the room of PCSX2's folder card holding more than one game sees (the UX review's UX-024).
    private const string EachGame = " (PCSX2 gives each game 8 MB)";

    /// <summary>C13-8: why Add leaves out a save file that holds a save with no files (wording for the UX review).</summary>
    public const string NoFilesInSave = "the save in it holds no files";

    /// <summary>Copy to…'s note when no card but the source is here (wording for the UX review).</summary>
    public const string NoTargets = "There's no other card here to copy to.";

    /// <summary>
    /// Restore…'s note for a backup whose file no longer holds the save its record names, which isn't offered (wording for
    /// the UX review); also what <see cref="SaveBackups.Read"/> throws for one.
    /// </summary>
    public const string BackupChanged = "This backup was changed or deleted since Loadout made it.";

    /// <summary>
    /// The owner's call 2: why Copy to… leaves out a save known to be incomplete, what a copy to a memory card left when it was
    /// cut short, from Backups on this PC or a whole-card backup: "it may be incomplete, as a copy to a memory card didn't
    /// finish" (wording for the UX review).
    /// </summary>
    public const string MayBeIncomplete = "it may be incomplete, as a copy to a memory card didn't finish";

    /// <summary>Restore…'s option for a backup of a save known to be incomplete: " · may be incomplete" (call 2; for the UX review).</summary>
    public const string MayBeIncompleteOption = " · may be incomplete";

    /// <summary>
    /// Restore…'s note for a backup of a save known to be incomplete, which never goes back: "This backup may be incomplete, as
    /// a copy to the card didn't finish, so it can't go back." (call 2; for the UX review).
    /// </summary>
    public const string BackupMayBeIncomplete = "This backup may be incomplete, as a copy to the card didn't finish, so it can't go back.";

    /// <summary>
    /// Why a card that isn't ready can't take saves, in Copy to…'s picker: "Memory card 2 · not formatted" (wording for the
    /// UX review).
    /// </summary>
    public static string NotReadyWhy(CardState state) => state switch
    {
        CardState.NoCard => "no card",
        CardState.NotFormatted => "not formatted",
        CardState.PlayStation => "a PlayStation card",
        _ => "can't be read",
    };

    /// <summary>
    /// Copy to…'s note for a card that isn't ready, from Appendix A's states (M5 to M8): "Memory card 2 isn't formatted. Format
    /// it to keep PS2 saves on it." (the forms for the other states are wording for the UX review).
    /// </summary>
    public static string NotReady(string card, CardState state, string? problem) => state switch
    {
        CardState.NoCard => Sentence(card) + " isn't in the PS2. Put one in and choose Connect again.",
        CardState.NotFormatted => Sentence(card) + " isn't formatted. Format it to keep PS2 saves on it.",
        CardState.PlayStation => Sentence(card) + " is a PlayStation card. Loadout reads PS2 memory cards only.",
        _ => "Loadout can't read " + card + (problem is null ? "." : ": " + Bare(problem) + "."),
    };

    /// <summary>
    /// C13-12: why OPL's card on the hard disk of a PS2 that gives no console key is only read, as a change cut short there
    /// couldn't be put right at the next Connect: "Loadout only reads OPL's card for Kingdom Hearts II: …" ("this card" in the
    /// toolbar; wording for the UX review).
    /// </summary>
    public static string UnknownPs2(string card) =>
        "Loadout only reads " + card + ": it can't tell this PS2 from another, so it couldn't undo a change cut short.";

    /// <summary>
    /// C13-5: why a save is left out, or Restore… is off, when the save it would replace can't be backed up to this PC first
    /// (a save with a folder inside, one that doesn't read, one a <c>.psu</c> can't hold): "the one there can't be backed up
    /// first", short enough for an item, the save's own row saying why (the UX review's UX-027).
    /// </summary>
    public const string ThereNotBackedUp = "the one there can't be backed up first";

    /// <summary>
    /// <see cref="ThereNotBackedUp"/> for a save the card's read gave: with why when the card itself couldn't be read
    /// (<see cref="SaveRead.CardFailed"/>), "another program has PCSX2's Mcd001 open, so the one there can't be backed up first"
    /// (task 18's fix round 10c, I1; for the UX review).
    /// </summary>
    public static string ThereNotBackedUpFor(SaveRead? read) =>
        read is { CardFailed: true, Problem: { Length: > 0 } why } ? InSentence(why.TrimEnd().TrimEnd('.')) + ", so " + ThereNotBackedUp : ThereNotBackedUp;

    // A sentence of Loadout's own after a colon: its first word in lower case when it is "Another" or "The", never a name.
    private static string InSentence(string said) =>
        said.StartsWith("Another ", StringComparison.Ordinal) || said.StartsWith("The ", StringComparison.Ordinal) ? char.ToLowerInvariant(said[0]) + said[1..] : said;

    /// <summary>A "left out" item whose reason is a problem as a reader gives it, its own full stop dropped: "X · left out: &lt;problem&gt;".</summary>
    public static string LeftOutBecause(string name, string problem) => LeftOutItem(name, Bare(problem));

    /// <summary>
    /// C13-8: a save file that holds a save with no files, among Add's files of which none can be read: "X.psu holds a save
    /// with no files in it." (wording for the UX review).
    /// </summary>
    public static string EmptySaveFile(string fileName) => fileName + " holds a save with no files in it.";

    /// <summary>
    /// Copy to…'s note, and Add's message, when none of the saves chosen goes on the card and not all are there already:
    /// "None of them go on memory card 2." (wording for the UX review).
    /// </summary>
    public static string NoneGo(string card, int count) => (count == 1 ? "It doesn't go on " : "None of them go on ") + card + ".";

    /// <summary>Copy to…'s body from a whole-card backup: "They stay in this backup as well." (wording for the UX review).</summary>
    public static string CopyFromWholeBody(int count) => count == 1 ? "It stays in this backup as well." : "They stay in this backup as well.";

    /// <summary>
    /// Add's message (OK only) when nothing of the files chosen is added: "Nothing to add to memory card 1" / "They're all on
    /// memory card 1 already, the same." (<paramref name="allThere"/>), else <see cref="NoneGo"/>, with the items saying why
    /// (wording for the UX review).
    /// </summary>
    public static CardQuestion AddNothing(int count, string card, bool allThere, IReadOnlyList<string> items) => new(
        "Nothing to add to " + card,
        allThere ? (count == 1 ? "It's on " : "They're all on ") + card + " already, the same." : NoneGo(card, count),
        CardQuestionKind.Question,
        Destructive: false,
        CancelIsDefault: false,
        string.Empty,
        Ok)
    {
        Items = items,
    };

    /// <summary>
    /// C13-14: why Delete… is off for a selected save Loadout can't delete (its name, or a name in it, is one Loadout Bay
    /// can't take): "Loadout can't delete KINGDOM HEARTS II: its name is one Loadout Bay can't read." (wording for the UX
    /// review).
    /// </summary>
    public static string CantDeleteSave(string title, string? problem) =>
        "Loadout can't delete " + title + (string.IsNullOrWhiteSpace(problem) ? "." : ": " + Bare(problem) + ".");

    /// <summary>
    /// A refused plan's message (Kind Warn, OK only): its action's title without a question mark, and why it can't go on, as
    /// the toolbar says it (wording for the UX review).
    /// </summary>
    public static CardQuestion Refused(string title, string reason) =>
        new(title, reason, CardQuestionKind.Warn, Destructive: false, CancelIsDefault: false, string.Empty, Ok);

    /// <summary>
    /// A "left out" reason as a sentence of its own, its mark dropped: " · left out: Loadout never puts files that start the
    /// PS2 on a card" as "Loadout never puts files that start the PS2 on a card." (Restore…'s refusal; wording for the UX review).
    /// </summary>
    public static string LeftOutReason(string why)
    {
        ArgumentNullException.ThrowIfNull(why);
        return End(Sentence(Bare(why.StartsWith(LeftOutMark, StringComparison.Ordinal) ? why[LeftOutMark.Length..] : why)));
    }

    /// <summary>
    /// Restore…'s note for a backup that doesn't fit: "It needs 413 KB, and 284 KB is free once the save it replaces is gone.",
    /// the free room counting what the save there frees, which it then says (<paramref name="replaces"/>; the UX review's
    /// UX-032); on PCSX2's folder card holding more than one game sees (<paramref name="perGame"/>), its game's: "… and 7 KB is
    /// free for its game (PCSX2 gives each game 8 MB)." (wording for the UX review).
    /// </summary>
    public static string BackupNoRoom(int neededKb, int freeKb, bool perGame = false, bool replaces = false) =>
        "It needs " + Kb(neededKb) + ", and " + Kb(freeKb) + " is free" + (perGame ? " for its game" : string.Empty)
        + (replaces ? " once the save it replaces is gone" : string.Empty) + (perGame ? EachGame : string.Empty) + ".";

    /// <summary>
    /// Restore…'s message (Kind Warn, OK only) when no backup fits, M15's words: "There isn't room on memory card 1" /
    /// "KINGDOM HEARTS II needs 201 KB, and 194 KB is free. Delete saves you don't need there, then try again." (the second
    /// sentence wording for the UX review; so is the game's form of PCSX2's folder card, <paramref name="perGame"/>).
    /// </summary>
    public static CardQuestion RestoreNoRoom(string card, string title, int neededKb, int freeKb, bool perGame = false) => Refused(
        NoRoomOn(card),
        title + " needs " + Kb(neededKb) + ", and " + Kb(freeKb) + " is free" + (perGame ? " for its game" + EachGame : string.Empty)
        + ". Delete saves you don't need there, then try again.");
}
