namespace Loadout.Cards;

/// <summary>How a card job's news line shows: busy, done, a warning, or an error.</summary>
public enum CardNewsKind
{
    Busy,
    Ok,
    Warn,
    Error,

    /// <summary>News that only says something waits: no success mark.</summary>
    Info,
}

/// <summary>What a news link does.</summary>
public enum CardNewsLinkKind
{
    /// <summary>After a delete of one save: Restore… of its newest backup, with its usual question ("Put it back").</summary>
    PutBack,

    /// <summary>After a copy or a move: selects the card the saves went to ("Show memory card 2").</summary>
    ShowCard,

    /// <summary>After a format: selects the whole-card backup made first ("Open the backup").</summary>
    OpenBackup,

    /// <summary>After a whole-card backup or an export: File Explorer at its file or files ("Show in folder").</summary>
    ShowInFolder,

    /// <summary>
    /// After a delete of several saves backed up first: each put back from the backup that delete made, after one question.
    /// </summary>
    PutThemBack,

    /// <summary>After Delete this card…: the card put back on the PS2's hard disk from its backup, with the games' settings, after one question ("Put it back").</summary>
    PutCardBack,

    /// <summary>
    /// After a change of the Files tab that was cut short, found at a Connect: what its find offers, by its label ("Put it
    /// back", "Check it", "Stop asking…", "It's checked…", "Leave it"; <see cref="Loadout.Files.FilesFind"/>).
    /// </summary>
    RestoreFiles,
}

/// <summary>
/// A link at the right of a card job's news: its kind and label, and what it works on: the card (the one
/// a save was deleted from, or the saves went to), the save's folder, or the whole-card backup's file.
/// </summary>
public sealed record CardNewsLink(CardNewsLinkKind Kind, string Label)
{
    public CardSource? Card { get; init; }

    public string? Folder { get; init; }

    public string? File { get; init; }

    /// <summary>After an export, every file it wrote, <see cref="File"/> the first; empty for the others.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>
    /// For Put them back, each save the delete backed up: its folder and the <see cref="SaveContent.ContentHash"/> it backed up,
    /// in the order deleted; empty for the others.
    /// </summary>
    public IReadOnlyList<(string Folder, string ContentHash)> Saves { get; init; } = [];

    /// <summary>
    /// For Put them back, the other saves of that delete, which can't go back, by title: those deleted for good, with no backup
    /// (<c>ForGood</c>), and those whose backup may be incomplete; its question says so of each. Empty for the others.
    /// </summary>
    public IReadOnlyList<(string Title, bool ForGood)> Others { get; init; } = [];

    /// <summary>For Put it back after Delete this card…, what it needs of the deleted card; null for the others.</summary>
    public OplCardBack? CardBack { get; init; }
}

/// <summary>
/// What a card job tells in PS2 Setup's status: its headline and detail, and while it runs the rail's line
/// (<see cref="RailLine"/>: "Backing up 3 of 12", "Formatting a card", the design's short forms).
/// </summary>
public sealed record CardNews(CardNewsKind Kind, string Headline, string Detail)
{
    public string? RailLine { get; init; }

    /// <summary>For a busy line: how much of the job is done, 0 to 100, for the bar; null while that isn't known, and for no bar.</summary>
    public double? Percent { get; init; }

    /// <summary>For a busy line of a job on files: how many it is done with, and of how many; null while none is counted. Closing Loadout says it.</summary>
    public (long Done, long Of)? Files { get; init; }

    /// <summary>The link at the right of the news line, for a job that did its work; null for none.</summary>
    public CardNewsLink? Link { get; init; }

    /// <summary>
    /// For a busy line of a step no Cancel stops (a format, a card image's one write): the message closing Loadout shows then,
    /// OK only, as the window stays open (<see cref="CardTexts.WaitFormatting"/>, <see cref="CardTexts.WaitWriting"/>); null
    /// while the job can be stopped.
    /// </summary>
    public string? NoStop { get; init; }

    /// <summary>
    /// For a busy line of a change of OPL's partition that the PS2 goes on with by itself: closing Loadout may leave it, also where
    /// <see cref="NoStop"/> says that no Cancel stops it (<see cref="Loadout.Files.FilesRunner.Leaves"/>).
    /// </summary>
    public bool MayLeave { get; init; }

    /// <summary>
    /// For Delete this card… and Put it back: OPL's card on the PS2's hard disk as the job left or found it, so the card list drops
    /// one that is gone at once, and Installed Games' rows follow, before the PS2 is read again; null for the others, and where
    /// that isn't known.
    /// </summary>
    public OplCardNow? OplCard { get; init; }

    /// <summary>For a Put it back refused as it can't work, now or ever: the backup whose Put it back… goes too (<see cref="PutBackOffers"/>); null for the others.</summary>
    public PutBackRefusal? NoPutBack { get; init; }
}

/// <summary>The kind of a card question: a question, a warning, or an error.</summary>
public enum CardQuestionKind
{
    Question,
    Warn,
    Error,
}

/// <summary>A question's picker: its label, its options and which of them may be chosen, and the one chosen first.</summary>
public sealed record CardPicker(string Label, IReadOnlyList<string> Options, IReadOnlyList<bool> Enabled, int Selected)
{
    /// <summary>What the closed picker says while nothing is chosen (<see cref="Selected"/> is -1), such as "Choose a card"; null for nothing.</summary>
    public string? Placeholder { get; init; }
}

/// <summary>A question's tick box (only with a <see cref="CardPicker"/>): its label, whether it may be ticked, and why not.</summary>
public sealed record CardCheck(string Label, bool Enabled, string? Reason);

/// <summary>
/// What a question shows for the option picked and the box's state: its items and note, whether Confirm is on and its
/// label, and a title, body, kind and default button that replace the question's when given.
/// </summary>
public sealed record CardView(
    IReadOnlyList<string> Items,
    string Note,
    bool NoteWarns,
    bool CanConfirm,
    string Confirm,
    string? Title,
    string? Body,
    CardQuestionKind Kind,
    bool CancelIsDefault)
{
    /// <summary>True when Confirm takes something away for good with this option, and is red.</summary>
    public bool Destructive { get; init; }
}

/// <summary>
/// A card job's question, as the QuestionDialog shows it. An empty <see cref="Confirm"/> makes a message with
/// <see cref="Cancel"/>'s button only (such as "OK"). <see cref="Show"/> gives what the dialog shows for the option picked
/// and the box's state.
/// </summary>
public sealed record CardQuestion(string Title, string Body, CardQuestionKind Kind, bool Destructive, bool CancelIsDefault, string Confirm, string Cancel)
{
    public IReadOnlyList<string> Items { get; init; } = [];

    public string Note { get; init; } = string.Empty;

    /// <summary>True when the note is a warning (AppWarn).</summary>
    public bool NoteWarns { get; init; }

    public CardPicker? Picker { get; init; }

    public CardCheck? Check { get; init; }

    public Func<int, bool, CardView>? Show { get; init; }

    /// <summary>
    /// A picker above <see cref="Picker"/>, whose option changes what each of Picker's shows, as Copy to…'s "Backup" for one
    /// save of Backups on this PC; null for none.
    /// </summary>
    public CardPicker? FirstPicker { get; init; }

    /// <summary>With <see cref="FirstPicker"/>: what the dialog shows for its option, Picker's option and the box's state, in place of <see cref="Show"/>.</summary>
    public Func<int, int, bool, CardView>? ShowWith { get; init; }

    /// <summary>
    /// A third button, as the for-good delete's "Back up the _whole card first": a job's question answered
    /// with it gives 1 (Confirm 0, Cancel none); null for none.
    /// </summary>
    public string? Alternate { get; init; }

    /// <summary>For the for-good delete's question: the KB its saves free, which it says again once the whole card is backed up.</summary>
    public int Kb { get; init; }

    /// <summary>For the for-good delete's question: how many saves it deletes.</summary>
    public int Count { get; init; }
}
