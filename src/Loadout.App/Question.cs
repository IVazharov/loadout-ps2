namespace Loadout.App;

public enum QuestionKind
{
    Question,
    Warn,
    Error,
}

/// <summary>
/// What a <see cref="QuestionDialog"/> asks. Confirm is the action, Cancel the safe choice.
/// A destructive question makes Cancel the default and shows no amber button. Labels may carry an access key ("_Keep them").
/// With <paramref name="ChooseItem"/> the items are a list to choose one from, and <c>QuestionDialog.Choose</c> returns its index.
/// With <paramref name="Picker"/> the dialog shows a choice above the items, and <c>QuestionDialog.Choose</c> returns the option picked;
/// with <paramref name="PickerFirst"/> it stands above the line of text too.
/// An empty <paramref name="ConfirmLabel"/> makes a message: only the Cancel label's button (such as OK) shows.
/// With <paramref name="Text"/> the dialog asks for a line of text, and <c>QuestionDialog.AskText</c> returns it.
/// <paramref name="CancelIsDefault"/> makes Cancel the default without the destructive style: a warning about a change
/// that keeps the old files, where red would say something is lost.
/// </summary>
public sealed record Question(
    string Title,
    string Body,
    string ConfirmLabel,
    string CancelLabel,
    QuestionKind Kind = QuestionKind.Question,
    bool Destructive = false,
    IReadOnlyList<string>? Items = null,
    bool ChooseItem = false,
    QuestionPicker? Picker = null,
    QuestionText? Text = null,
    bool CancelIsDefault = false,
    bool PickerFirst = false)
{
    /// <summary>
    /// With ChooseItem: what the dialog says for the item chosen, its note, Confirm's label and whether it is on, such as
    /// PS2BBL Add…'s "_Next…" for "Another program on the PS2…"; null for none.
    /// </summary>
    public Func<int, QuestionView>? ItemShow { get; init; }

    /// <summary>
    /// A word of the dialog's notes shown as a link, such as "Apps" in "A program on this PC goes onto the PS2 from Apps
    /// first.": it closes the dialog as Cancel does, then opens what it names; null for none.
    /// </summary>
    public QuestionLink? NoteLink { get; init; }

    /// <summary>
    /// With a Picker: a button left of Confirm for an option that can't work, such as Give memory cards…'s "Open Memory cards" without room
    /// for them, shown while the option's view says so (<see cref="QuestionView.OffersOpen"/>): it closes the dialog as Cancel does, then
    /// opens what it names; null for none.
    /// </summary>
    public QuestionLink? OpenButton { get; init; }

    /// <summary>
    /// With a Picker: a box under the items, such as Copy to…'s "Delete them here once copied (a backup stays on this PC)",
    /// off each time the dialog opens; <c>QuestionDialog.Answer</c> returns whether it was ticked
    /// (<see cref="QuestionAnswer.Checked"/>). Null for none; without a Picker it isn't shown.
    /// </summary>
    public QuestionCheck? Check { get; init; }

    /// <summary>
    /// With a Picker: what the dialog shows for the option picked and the box's state, in place of the picker's
    /// <see cref="QuestionPicker.Show"/>, called each time either changes; the option is -1 while the picker has none to
    /// pick. Null leaves it to the picker's.
    /// </summary>
    public Func<int, bool, QuestionView>? ShowFor { get; init; }

    /// <summary>
    /// With a Picker: a choice above it whose option changes what each of the Picker's shows, as Copy to…'s "Backup" for one
    /// save of Backups on this PC; <c>QuestionDialog.Answer</c> returns its option
    /// (<see cref="QuestionAnswer.First"/>). Null for none.
    /// </summary>
    public QuestionChoice? FirstPicker { get; init; }

    /// <summary>With <see cref="FirstPicker"/>: what the dialog shows for its option, the Picker's and the box's state, in place of <see cref="ShowFor"/>.</summary>
    public Func<int, int, bool, QuestionView>? ShowWith { get; init; }

    /// <summary>
    /// A third button, between Confirm and Cancel, as the for-good delete's "Back up the _whole card first":
    /// <c>QuestionDialog.Answer</c> returns <see cref="QuestionAnswer.Alternate"/> for it, and for Confirm an answer without it;
    /// null for none.
    /// </summary>
    public string? Alternate { get; init; }

    /// <summary>
    /// The PS2 the question is about, by its name, in a small label over the title: a question that changes something on the PS2, from two PS2s
    /// on; null for one PS2 alone, and for a question about this PC, a drive or PCSX2.
    /// </summary>
    public string? Over { get; init; }

    /// <summary>A note under the items of a question without a Picker, a line of text or ItemShow; empty for none.</summary>
    public string Note { get; init; } = string.Empty;

    /// <summary>True when <see cref="Note"/> is a warning (AppWarn); else it is muted.</summary>
    public bool NoteIsWarning { get; init; }

    /// <summary>
    /// A list to choose one from, the first chosen as it opens, under the plain items and above the note, such as whether a delete on the
    /// Files tab copies first: <see cref="QuestionAnswer.Item"/>; null for none. With ChooseItem the items are that list instead.
    /// </summary>
    public IReadOnlyList<string>? Choices { get; init; }

    /// <summary>
    /// What the dialog shows for the answer as it stands (the picker's option and the one of <see cref="Choices"/>), in place of the
    /// picker's own; null where nothing changes with it.
    /// </summary>
    public Func<QuestionAnswer, QuestionView>? ShowAnswer { get; init; }

    /// <summary>With <see cref="ShowAnswer"/>: true where an answer changes the kind, so that the icon keeps its room.</summary>
    public bool KindVaries { get; init; }

    /// <summary>True for a wider dialog, whose picker's or list's lines are long.</summary>
    public bool IsWide { get; init; }
}

/// <summary>
/// A question's box (<see cref="Question.Check"/>): its label, which may carry an access key ("D_elete them from…"); whether
/// it can be ticked; and, when it can't, why, a muted line under it (null for none).
/// </summary>
public sealed record QuestionCheck(string Label, bool Enabled, string? Reason);

/// <summary>
/// A choice above a question's Picker (<see cref="Question.FirstPicker"/>): its label, its options, which can be picked (null
/// for all), and the one picked first.
/// </summary>
public sealed record QuestionChoice(string Label, IReadOnlyList<string> Options, IReadOnlyList<bool>? Enabled, int Selected);

/// <summary>
/// A line of text the dialog asks for, such as a game's name: its box starts with <paramref name="Initial"/>, all of it
/// selected, and Confirm is on only while the box holds a letter or a digit. <see cref="Check"/>, when given, looks at
/// the text each time it changes and says what the dialog shows: a note, whether Confirm is on, and its label.
/// </summary>
public sealed record QuestionText(string Label, string Initial, int MaxLength)
{
    public Func<string, QuestionTextView>? Check { get; init; }

    /// <summary>How many characters of <see cref="Initial"/>, from its first, are selected as the dialog opens, such as a file's name without its extension; all when null.</summary>
    public int? Selected { get; init; }

    /// <summary>True where the text is taken as it stands in the box, a space at its start too, and <see cref="Check"/> alone says whether Confirm is on.</summary>
    public bool AsTyped { get; init; }
}

/// <summary>
/// What a question's line of text makes the dialog show: a note below it, whether Confirm is on, and Confirm's label
/// (null keeps the question's). <see cref="TextCantHelp"/> says the note is about something no text changes, as a file
/// of the app Loadout Bay can't write: a dialog that opens so starts on Cancel, not on the text.
/// </summary>
public sealed record QuestionTextView(string Note, bool NoteIsWarning, bool CanConfirm, string? ConfirmLabel)
{
    public bool TextCantHelp { get; init; }

    /// <summary>
    /// A text the dialog puts in the box in place of what was typed, such as a name fitted for the PS2's menu as it is
    /// typed or pasted; the caret stays at the end of the part typed. Null leaves the box as it is.
    /// </summary>
    public string? Replace { get; init; }
}

/// <summary>
/// A choice the dialog shows above its items, such as a card size. Each time it changes, <paramref name="Show"/>
/// gives what the dialog says for that option, so a choice that can't work turns Confirm off and says why.
/// </summary>
public sealed record QuestionPicker(string Label, IReadOnlyList<string> Options, int Selected, Func<int, QuestionView> Show)
{
    /// <summary>
    /// Which options can be picked, one per option; null for all. An option that isn't enabled is listed greyed and can't
    /// be picked, such as a version Restore can't bring back, its label saying why; the first enabled one is selected
    /// when <see cref="Selected"/> isn't.
    /// </summary>
    public IReadOnlyList<bool>? Enabled { get; init; }

    /// <summary>
    /// What the closed picker says while nothing is chosen (<see cref="Selected"/> is -1), such as "Choose a card"; the keyboard then starts on it,
    /// and Confirm stays off until something is. Null says nothing.
    /// </summary>
    public string? Placeholder { get; init; }

    /// <summary>
    /// With a line of text: the text for each option, which the dialog puts in the box when the option changes while the
    /// box still holds the text it put there (the user hasn't typed), such as the name of the app a menu item starts.
    /// </summary>
    public Func<int, string>? TextFor { get; init; }

    /// <summary>A line above the options' items that says what they are, such as "Restoring this version changes:"; null for none.</summary>
    public string? ItemsHeading { get; init; }

    /// <summary>
    /// The items' box as this many lines high whatever the option, scrolling past them, so the dialog keeps its size and
    /// its buttons stay where they are as the option changes; 0 sizes it to the items.
    /// </summary>
    public int ItemLines { get; init; }

    /// <summary>
    /// True when the items are a line about the option to read, such as when OPL reads a settings file in the place
    /// picked: plain text in <see cref="ItemLines"/>' fixed height, not the box of a list.
    /// </summary>
    public bool PlainItems { get; init; }

    /// <summary>
    /// True when some option has a note, such as a version of Restore that turns a start mode Off: an option without one
    /// keeps the note's line empty, so the dialog keeps its height and its buttons stay where they are.
    /// </summary>
    public bool KeepsNoteLine { get; init; }

    /// <summary>
    /// A line under the body that only some options show (<see cref="QuestionView.ShowsRiskLine"/>), such as Save's risk line
    /// for a version of Restore that turns a start mode Off; the others keep its space empty, so the buttons stay put.
    /// </summary>
    public string? RiskLine { get; init; }

    /// <summary>
    /// True when the closed picker takes the dialog's whole width, as Copy to…'s does, whose options name a card, its place and
    /// its room or why it can't take saves, so none is cut; false sizes it to its options.
    /// </summary>
    public bool Stretch { get; init; }
}

/// <summary>A link at the dialog's bottom left for one option, such as "Show this copy in its folder": its words and what it opens; it never closes the dialog.</summary>
public sealed record QuestionLink(string Text, Action Open);

/// <summary>
/// What a question with a picker shows for one option: its items, a note below them, whether Confirm is on, and
/// Confirm's label (null leaves it as it is).
/// </summary>
public sealed record QuestionView(IReadOnlyList<string> Items, string Note, bool NoteIsWarning, bool CanConfirm, string? ConfirmLabel = null)
{
    /// <summary>The question's body for this option, such as the files a version of Restore puts back; null keeps the question's.</summary>
    public string? Body { get; init; }

    /// <summary>A tooltip for each of <see cref="Items"/>, null for one without, such as the settings "And 3 settings this page doesn't show." counts; null for none.</summary>
    public IReadOnlyList<string?>? ItemTips { get; init; }

    /// <summary>The link at the dialog's bottom left for this option; null hides it.</summary>
    public QuestionLink? Link { get; init; }

    /// <summary>True while this option shows the question's <see cref="Question.OpenButton"/>.</summary>
    public bool OffersOpen { get; init; }

    /// <summary>The indexes of <see cref="Items"/> that head the lines under them, such as "In conf_opl.cfg:"; null for none.</summary>
    public IReadOnlySet<int>? ItemHeadings { get; init; }

    /// <summary>
    /// For each of <see cref="Items"/>, the lines its "Show them" adds in the muted colour, such as the settings "And 3 settings
    /// this page doesn't show." counts; null or empty for one without; null for none.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>?>? ItemDetails { get; init; }

    /// <summary>Whether this option shows the picker's <see cref="QuestionPicker.RiskLine"/>.</summary>
    public bool ShowsRiskLine { get; init; }

    /// <summary>
    /// A muted note right under the picker about the option picked, such as Add item…'s for "Another program on the PS2…",
    /// apart from the note under the line of text; empty for none.
    /// </summary>
    public string ChoiceNote { get; init; } = string.Empty;

    /// <summary>Whether Confirm takes something away for good with this answer, and is red; null keeps the question's.</summary>
    public bool? Destructive { get; init; }

    /// <summary>The dialog's title for this option and box; null keeps the question's.</summary>
    public string? Title { get; init; }

    /// <summary>
    /// The dialog's kind for this option and box, its icon and sound, such as Copy to…'s Warn once its box is ticked; null
    /// keeps the question's.
    /// </summary>
    public QuestionKind? Kind { get; init; }

    /// <summary>
    /// Whether Cancel is the default for this option and box, as for Copy to… once its box is ticked or a save there would be
    /// replaced; null keeps the question's.
    /// </summary>
    public bool? CancelIsDefault { get; init; }
}

/// <summary>
/// What a question was answered with: the option picked (-1 without a picker), the text typed (empty without a line of text),
/// with ChooseItem or Choices the one chosen from the list, and whether its box was ticked.
/// </summary>
public sealed record QuestionAnswer(int Option, string Text)
{
    /// <summary>The index of the one chosen, for a question with ChooseItem or <see cref="Question.Choices"/>; else null.</summary>
    public int? Item { get; init; }

    /// <summary>True when the question's box (<see cref="Question.Check"/>) was ticked; false without one.</summary>
    public bool Checked { get; init; }

    /// <summary>The option of the choice above the Picker (<see cref="Question.FirstPicker"/>); null without one.</summary>
    public int? First { get; init; }

    /// <summary>True when the question's third button (<see cref="Question.Alternate"/>) was chosen.</summary>
    public bool Alternate { get; init; }
}
