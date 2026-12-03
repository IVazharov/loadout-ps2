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
}

/// <summary>
/// A line of text the dialog asks for, such as a game's name: its box starts with <paramref name="Initial"/>, all of it
/// selected, and Confirm is on only while the box holds a letter or a digit. <see cref="Check"/>, when given, looks at
/// the text each time it changes and says what the dialog shows: a note, whether Confirm is on, and its label.
/// </summary>
public sealed record QuestionText(string Label, string Initial, int MaxLength)
{
    public Func<string, QuestionTextView>? Check { get; init; }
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
}

/// <summary>
/// What a question with a picker was answered with: the option picked, the text typed (empty without a line of text),
/// and with ChooseItem the item chosen from the list.
/// </summary>
public sealed record QuestionAnswer(int Option, string Text)
{
    /// <summary>The index of the item chosen, for a question with a picker and ChooseItem; else null.</summary>
    public int? Item { get; init; }
}
