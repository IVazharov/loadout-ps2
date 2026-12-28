using Loadout.Persistence;

namespace Loadout.Cards;

/// <summary>
/// Copy to…'s plan: its question (the picker "To" over <see cref="Targets"/>, the box when the source may be changed, and
/// what each option shows by <see cref="CardQuestion.Show"/>), and the choice an answer makes; or, refused
/// (<see cref="Refusal"/>), a message (OK only) saying why, with no targets and no choice.
/// </summary>
public sealed class CopyPlan
{
    private readonly Func<int, bool, CardChoice?> _choice;

    private readonly Func<int, int, bool, CardChoice?>? _choiceWith;

    internal CopyPlan(CardQuestion question, IReadOnlyList<CardTarget> targets, Func<int, bool, CardChoice?> choice, string? refusal = null, Func<int, int, bool, CardChoice?>? choiceWith = null)
    {
        Question = question;
        Targets = targets;
        _choice = choice;
        _choiceWith = choiceWith;
        Refusal = refusal;
    }

    public CardQuestion Question { get; }

    /// <summary>The cards of the picker, in its order.</summary>
    public IReadOnlyList<CardTarget> Targets { get; }

    /// <summary>Why Copy to… can't go on with this selection (a locked row in it), the message's body; null when it can.</summary>
    public string? Refusal { get; }

    /// <summary>
    /// The targets the plan's read found swapped or taken out, listed off (H8): the tab reads them again once the job ends,
    /// whatever its news, a cancel included, so the list never keeps the old card's saves.
    /// </summary>
    public IReadOnlyList<CardTarget> ReadAgain { get; init; } = [];

    /// <summary>The copy to the card picked, moved when the box is ticked and may be; null when Copy is off for it.</summary>
    public CardChoice? Choice(int option, bool box) => _choice(option, box);

    /// <summary>
    /// With the question's <see cref="CardQuestion.FirstPicker"/>: the copy of the backup picked
    /// there to the card picked; without one, <see cref="Choice"/>.
    /// </summary>
    public CardChoice? ChoiceWith(int first, int option, bool box) => _choiceWith is { } with ? with(first, option, box) : _choice(option, box);
}

/// <summary>
/// Add from a file…'s plan: its question, or a message (OK only) when the card can't take saves (<see cref="Refusal"/>), the
/// saves don't fit, none of the files reads, or nothing is left to add; and the choice Add makes.
/// </summary>
public sealed class AddPlan
{
    private readonly CardChoice? _choice;

    internal AddPlan(CardQuestion question, CardChoice? choice, string? refusal = null)
    {
        Question = question;
        _choice = choice;
        Refusal = refusal;
    }

    public CardQuestion Question { get; }

    /// <summary>Why the card can't take saves, the message's body; null when it can.</summary>
    public string? Refusal { get; }

    /// <summary>The saves to add; null for a message.</summary>
    public CardChoice? Choice(int option, bool box) => _choice;
}

/// <summary>
/// Delete…'s plan: the question for the saves Loadout backs up first, else the "for good" one; and the "for good" question
/// asked after those are deleted (<see cref="ForGood"/>, null when there is none or it is the first). Refused
/// (<see cref="Refusal"/>), a message (OK only) saying why, with no choice.
/// </summary>
public sealed class DeletePlan
{
    private readonly CardChoice? _choice;

    internal DeletePlan(CardQuestion question, CardQuestion? forGood, CardChoice? choice, string? refusal = null)
    {
        Question = question;
        ForGood = forGood;
        _choice = choice;
        Refusal = refusal;
    }

    public CardQuestion Question { get; }

    public CardQuestion? ForGood { get; }

    /// <summary>Why Delete… can't go on (the card can't be changed, a save can't be deleted, a locked row or a folder another tab owns); null when it can.</summary>
    public string? Refusal { get; }

    public CardChoice? Choice(int option, bool box) => _choice;
}

/// <summary>
/// Restore…'s plan: its question, with the picker "Backup" over <see cref="Backups"/>, and the choice of one; or, refused
/// (<see cref="Refusal"/>), a message (OK only) saying why: the rules never put the folder on the card, or no backup fits.
/// </summary>
public sealed class RestorePlan
{
    private readonly Func<int, CardChoice?> _choice;

    internal RestorePlan(CardQuestion question, IReadOnlyList<SaveBackupRecord> backups, Func<int, CardChoice?> choice, string? refusal = null)
    {
        Question = question;
        Backups = backups;
        _choice = choice;
        Refusal = refusal;
    }

    public CardQuestion Question { get; }

    /// <summary>The save's backups, newest first and its first last, as the picker lists them.</summary>
    public IReadOnlyList<SaveBackupRecord> Backups { get; }

    /// <summary>Why no backup of the save may go back on the card, the message's body; null when one may be chosen.</summary>
    public string? Refusal { get; }

    /// <summary>The backup picked put back; null when it may not be (the same as the card's save, changed, doesn't fit, or the card not here).</summary>
    public CardChoice? Choice(int option, bool box) => _choice(option);
}

/// <summary>
/// Put them back's plan: its question, which lists every save going back and each left
/// out with why, and the choice of those going back; or, refused (<see cref="Refusal"/>), a message (OK only) saying why none
/// can go back.
/// </summary>
public sealed class PutBackPlan
{
    private readonly PutBackChoice? _choice;

    internal PutBackPlan(CardQuestion question, PutBackChoice? choice, string? refusal)
    {
        Question = question;
        _choice = choice;
        Refusal = refusal;
    }

    public CardQuestion Question { get; }

    /// <summary>Why no save can go back, the message's body; null when some can.</summary>
    public string? Refusal { get; }

    /// <summary>The saves going back; null when refused.</summary>
    public CardChoice? Choice(int option, bool box) => _choice;
}

/// <summary>Delete this card…'s plan: its one question, and the delete it is of.</summary>
public sealed class DeleteCardPlan
{
    private readonly DeleteCardChoice _choice;

    internal DeleteCardPlan(CardQuestion question, DeleteCardChoice choice)
    {
        Question = question;
        _choice = choice;
    }

    public CardQuestion Question { get; }

    public DeleteCardChoice Choice(int option, bool box) => _choice;
}

/// <summary>The plan of Put it back after Delete this card…: its question, or a message (OK only) saying why the card can't go back now, with no choice.</summary>
public sealed class PutCardBackPlan
{
    private readonly PutCardBackChoice? _choice;

    internal PutCardBackPlan(CardQuestion question, PutCardBackChoice? choice)
    {
        Question = question;
        _choice = choice;
    }

    public CardQuestion Question { get; }

    /// <summary>For a message: the news that takes the place of the delete's, which may no longer be so; null for a question.</summary>
    public CardNews? Refused { get; init; }

    /// <summary>True for the message that OPL's partition has no room for the card: the tab then selects a card no game uses, as Open Memory cards does.</summary>
    public bool NoRoom { get; init; }

    /// <summary>For want of room, the card's bytes, which a bigger OPL partition must have room for.</summary>
    public long Bytes { get; init; }

    /// <summary>The card put back; null for a message.</summary>
    public CardChoice? Choice(int option, bool box) => _choice;
}

/// <summary>
/// Keep a backup…'s plan: its question, with the picker "Backup" over <see cref="Backups"/>, and the
/// choice of one, kept for good or no more; or, refused (<see cref="Refusal"/>), a message (OK only) saying why.
/// </summary>
public sealed class KeepPlan
{
    private readonly Func<int, CardChoice?> _choice;

    internal KeepPlan(CardQuestion question, IReadOnlyList<SaveBackupRecord> backups, Func<int, CardChoice?> choice, string? refusal = null)
    {
        Question = question;
        Backups = backups;
        _choice = choice;
        Refusal = refusal;
    }

    public CardQuestion Question { get; }

    /// <summary>The save's backups, newest first and its first last, as the picker lists them.</summary>
    public IReadOnlyList<SaveBackupRecord> Backups { get; }

    /// <summary>Why none of them can be kept for good, the message's body; null when one can, or is.</summary>
    public string? Refusal { get; }

    /// <summary>The backup picked kept for good, or no more when it is now; null when it can't be (the oldest, or one that may be incomplete).</summary>
    public CardChoice? Choice(int option, bool box) => _choice(option);
}

/// <summary>
/// Format…'s plan: the refusal shown at the control (no question then), or the question and the choice of the format.
/// </summary>
public sealed class FormatPlan
{
    private readonly CardChoice? _choice;

    internal FormatPlan(string? refusal, CardQuestion? question, CardChoice? choice)
    {
        Refusal = refusal;
        Question = question;
        _choice = choice;
    }

    public string? Refusal { get; }

    public CardQuestion? Question { get; }

    public CardChoice? Choice(int option, bool box) => _choice;
}
