using Loadout.Cards;

namespace Loadout.Files;

/// <summary>
/// What a question of the Files tab was answered with: the option picked in <see cref="FileQuestion.Picker"/>, the one of
/// <see cref="FileQuestion.Choices"/>, and the text typed. One the question doesn't have is 0, or empty.
/// </summary>
public sealed record FileAnswer(int Option, int Choice, string Text)
{
    /// <summary>The answer to a question with nothing to choose, and what every question starts from.</summary>
    public static FileAnswer Yes { get; } = new(0, 0, string.Empty);

    /// <summary>True where the question's third button was pressed (<see cref="FileQuestion.Alternate"/>).</summary>
    public bool Alternate { get; init; }
}

/// <summary>
/// A question's text box: its label, what it starts with, the most characters it takes, and what a text typed gets: a note,
/// whether that warns, and whether Confirm is on with it.
/// </summary>
public sealed record FileQuestionText(string Label, string Initial, int MaxLength, Func<string, (string Note, bool Warns, bool Ok)> Check)
{
    /// <summary>How many characters of <see cref="Initial"/>, from its first, are selected as the question opens; all of them when null.</summary>
    public int? Selected { get; init; }

    /// <summary>Whether the box takes a character; one it doesn't is left out as it is typed, and <see cref="NotTaken"/> shows.</summary>
    public Func<char, bool> Takes { get; init; } = _ => true;

    /// <summary>The note for a character the box doesn't take.</summary>
    public string NotTaken { get; init; } = string.Empty;
}

/// <summary>
/// A question of the Files tab, as the QuestionDialog shows it. An empty <see cref="Confirm"/> makes a message with
/// <see cref="Cancel"/>'s button only.
/// </summary>
public sealed record FileQuestion(string Title, string Body, CardQuestionKind Kind, bool CancelIsDefault, string Confirm, string Cancel)
{
    /// <summary>A third button, left of Confirm, for the other way to go on, such as "Copy here anyway": <see cref="FileAnswer.Alternate"/>; null for none. Only without anything to choose or type.</summary>
    public string? Alternate { get; init; }

    /// <summary>What it is about, a line each; above <see cref="Choices"/> where it has both.</summary>
    public IReadOnlyList<string> Items { get; init; } = [];

    public string Note { get; init; } = string.Empty;

    /// <summary>True when the note is a warning (AppWarn).</summary>
    public bool NoteWarns { get; init; }

    /// <summary>True when its yes takes something away for good.</summary>
    public bool Destructive { get; init; }

    public CardPicker? Picker { get; init; }

    /// <summary>A list to choose one from, the first chosen as it opens; empty for none.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    public FileQuestionText? Text { get; init; }

    /// <summary>What the dialog shows for the answer as it stands, in place of the question's own; null where nothing changes with it.</summary>
    public Func<FileAnswer, CardView>? Show { get; init; }
}
