using Loadout.Cards;
using Loadout.Files;

namespace Loadout.App;

/// <summary>
/// A question of the Files tab (<see cref="FileQuestion"/>, Core's) as the QuestionDialog asks it, every field mapped, and its answer:
/// its items above its list to choose from, its picker, its line of text with what a name there gets, and what each answer shows. An empty
/// Confirm makes a message, whose OK is no answer.
/// </summary>
public static class FileQuestions
{
    // A picker's option longer than this doesn't fit beside its label in a dialog of the usual width.
    private const int LongOption = 36;

    /// <summary>The <see cref="Question"/> the dialog shows for <paramref name="question"/>.</summary>
    public static Question ToQuestion(FileQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);
        var asked = new QuestionView(question.Items, question.Note, question.NoteWarns, CanConfirm: true);
        var show = question.Show;
        var options = Math.Max(Math.Max(question.Picker?.Options.Count ?? 0, question.Choices.Count), 1);
        return new Question(
            question.Title,
            question.Body,
            question.Confirm,
            question.Cancel,
            CardQuestions.KindOf(question.Kind),
            question.Destructive,
            Items: question.Items.Count > 0 ? question.Items : null,
            Picker: question.Picker is { } picker ? new QuestionPicker(picker.Label, picker.Options, picker.Selected, _ => asked) { Enabled = picker.Enabled, Stretch = true } : null,
            Text: question.Text is { } text ? ToText(text, question) : null,
            CancelIsDefault: question.CancelIsDefault)
        {
            Choices = question.Choices.Count > 0 ? question.Choices : null,
            ShowAnswer = show is null ? null : answer => CardQuestions.ToView(show(ToAnswer(answer))),
            KindVaries = show is not null && Enumerable.Range(0, options).Any(at => show(new FileAnswer(at, at, string.Empty)).Kind != question.Kind),
            IsWide = question.Picker?.Options.Any(option => option.Length > LongOption) == true || question.Choices.Count > 0,
            Note = question.Note,
            NoteIsWarning = question.NoteWarns,
            Alternate = question.Alternate,
        };
    }

    /// <summary>The dialog's answer as Core takes it.</summary>
    public static FileAnswer ToAnswer(QuestionAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return new FileAnswer(Math.Max(answer.Option, 0), answer.Item ?? 0, answer.Text) { Alternate = answer.Alternate };
    }

    // A character the box doesn't take is left out as it is typed or pasted, and why shows until the next one.
    private static QuestionText ToText(FileQuestionText text, FileQuestion question) => new(text.Label, text.Initial, text.MaxLength)
    {
        Selected = text.Selected,
        AsTyped = true,
        Check = typed =>
        {
            var taken = string.Concat(typed.Where(text.Takes));
            var (note, warns, ok) = text.Check(taken);
            return taken.Length < typed.Length ? new QuestionTextView(text.NotTaken, true, ok, null) { Replace = taken }
                : note.Length > 0 ? new QuestionTextView(note, warns, ok, null)
                : new QuestionTextView(question.Note, question.NoteWarns, ok, null);
        },
    };
}
