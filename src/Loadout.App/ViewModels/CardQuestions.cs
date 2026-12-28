using Loadout.Cards;

namespace Loadout.App;

/// <summary>
/// A card job's question (<see cref="CardQuestion"/>, Core's) as the QuestionDialog asks it, every field mapped: its title,
/// body, kind, Destructive and CancelIsDefault, Confirm (empty makes a message, OK alone, of any kind) and Cancel; its items
/// and note; its picker, with which options can be picked; its box (<see cref="Question.Check"/>); what each option shows
/// with the box ticked or not (<see cref="Question.ShowFor"/>); and a choice above the picker with what each pair shows
/// (<see cref="Question.FirstPicker"/>, <see cref="Question.ShowWith"/>). A question with a picker is asked with
/// <c>QuestionDialog.Answer</c>, whose answer carries the option and the box's state.
/// </summary>
public static class CardQuestions
{
    /// <summary>The <see cref="Question"/> the dialog shows for <paramref name="question"/>.</summary>
    public static Question ToQuestion(CardQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);

        // The question's own items and note are what it shows as it opens: with a picker and no Show, every option's.
        var asked = new QuestionView(question.Items, question.Note, question.NoteWarns, CanConfirm: true);
        var show = question.Show;
        return new Question(
            question.Title,
            question.Body,
            question.Confirm,
            question.Cancel,
            KindOf(question.Kind),
            question.Destructive,
            Items: question.Items.Count > 0 ? question.Items : null,
            Picker: question.Picker is { } picker
                ? new QuestionPicker(picker.Label, picker.Options, picker.Selected, option => show is null ? asked : ToView(show(option, false))) { Enabled = picker.Enabled, Stretch = true, Placeholder = picker.Placeholder }
                : null,
            CancelIsDefault: question.CancelIsDefault)
        {
            Check = question.Check is { } check ? new QuestionCheck(check.Label, check.Enabled, check.Reason) : null,
            ShowFor = show is null ? null : (option, box) => ToView(show(option, box)),

            // The choice above the picker, as Copy to…'s "Backup" for one save of Backups on this PC.
            FirstPicker = question.FirstPicker is { } first ? new QuestionChoice(first.Label, first.Options, first.Enabled, first.Selected) : null,
            ShowWith = question.ShowWith is { } with ? (first, option, box) => ToView(with(first, option, box)) : null,

            // A third button, as the for-good delete's "Back up the whole card first".
            Alternate = question.Alternate,
            Note = question.Picker is null ? question.Note : string.Empty,
            NoteIsWarning = question.Picker is null && question.NoteWarns,
        };
    }

    /// <summary>
    /// What the dialog shows for a picker's option and the box's state (<see cref="CardView"/>), every field: a null title
    /// or body keeps the question's.
    /// </summary>
    public static QuestionView ToView(CardView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        return new QuestionView(view.Items, view.Note, view.NoteWarns, view.CanConfirm, view.Confirm)
        {
            Title = view.Title,
            Body = view.Body,
            Kind = KindOf(view.Kind),
            CancelIsDefault = view.CancelIsDefault,
            Destructive = view.Destructive ? true : null,
        };
    }

    /// <summary>A card question's kind as the dialog's: a question, a warning, or an error.</summary>
    public static QuestionKind KindOf(CardQuestionKind kind) => kind switch
    {
        CardQuestionKind.Warn => QuestionKind.Warn,
        CardQuestionKind.Error => QuestionKind.Error,
        _ => QuestionKind.Question,
    };
}
