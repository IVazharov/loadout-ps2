using System.ComponentModel;
using System.Media;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Loadout.Core;

namespace Loadout.App;

/// <summary>An item of the dialog's list: its line and its tooltip, null for none.</summary>
internal sealed class DialogItem(string text, string? tip, bool isHeading, IReadOnlyList<string> details) : ObservableObject
{
    private bool _shown;

    public string Text { get; } = text;

    public string? Tip { get; } = tip;

    /// <summary>A heading over the lines under it, such as "In conf_opl.cfg:".</summary>
    public bool IsHeading { get; } = isHeading;

    /// <summary>The muted lines its "Show them" adds, such as the settings the page doesn't show; empty for none.</summary>
    public IReadOnlyList<string> Details { get; } = details;

    public bool HasDetails => Details.Count > 0;

    /// <summary>Whether <see cref="Details"/> show, which "Show them" and "Hide them" turn.</summary>
    public bool Shown
    {
        get => _shown;
        set
        {
            if (_shown != value)
            {
                _shown = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ToggleText));
            }
        }
    }

    public string ToggleText => Shown ? "Hide them" : "Show them";

    public override string ToString() => Text;
}

// The themed MessageBox: an owned modal window. Closing it without a button is Cancel.
public partial class QuestionDialog : LoadoutWindow
{
    // One line of the items' list: Text.Cell's 20 px and the item's margin of 4 above and below.
    private const double ItemLineHeight = 28;

    private static int _openCount;

    private readonly Question _question;
    private readonly Action? _confirmAction;
    private QuestionView? _view;
    private bool _textCantHelp;

    // The body shown: the question's, or the picked option's (QuestionView.Body).
    private string _body;

    // The title and the kind shown: the question's, or the picked option's and box's (QuestionView.Title, Kind).
    private string _title;
    private QuestionKind _kind;

    // The button Enter presses (ShowKind), which the keyboard starts on unless something else takes it; null until the
    // constructor shows the question's kind.
    private DialogButton? _default;

    // True while the constructor sets the choice above the picker, before the picker has its option.
    private bool _settingFirst;

    // True once the question's third button (Question.Alternate) closed the dialog.
    private bool _alternateChosen;

    // The text the dialog last put in the box (QuestionText.Initial, QuestionPicker.TextFor's): while the box still holds
    // it, the user hasn't typed, and a new option puts its own text in.
    private string _putText = string.Empty;

    // True while the dialog puts a check's text in the box in place of what was typed (QuestionTextView.Replace).
    private bool _replacing;

    // True once the note's link closed the dialog (Question.NoteLink): what it names opens after.
    private bool _noteLinked;

    private QuestionDialog(Window? owner, Question question, Action? confirmAction)
    {
        InitializeComponent();
        _question = question;
        _confirmAction = confirmAction;
        if (owner is null)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            MaxHeight = SystemParameters.WorkArea.Height * 0.85;
        }
        else
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            MaxHeight = owner.ActualHeight * 0.85;
        }

        _title = question.Title;
        TitleText.Text = question.Title;
        // A path or a link in the body or a note isn't broken after a slash; what is copied stays as it is.
        _body = question.Body;
        BodyText.Text = UserFacingText.KeepPathsWhole(question.Body);
        AutomationProperties.SetName(this, question.Title);
        AutomationProperties.SetHelpText(this, question.Body);

        if (question.Items is { Count: > 0 } items && question.ChooseItem)
        {
            ChoiceList.ItemsSource = items;
            ChoiceList.SelectedIndex = 0;
            ChoiceList.Visibility = Visibility.Visible;
            if (question.ItemShow is not null)
            {
                ChoiceList.SelectionChanged += (_, _) => ShowItem();

                // The item's own note goes under the list, as Add item…'s goes under its picker.
                if (NoteText.Parent is Panel panel)
                {
                    panel.Children.Remove(NoteText);
                    panel.Children.Insert(panel.Children.IndexOf(ChoiceList) + 1, NoteText);
                }
            }
        }
        else if (question.Items is { Count: > 0 } shown)
        {
            ItemList.ItemsSource = Listed(shown, null);
            ItemBox.Visibility = Visibility.Visible;
        }

        if (question.Text is { } text)
        {
            AnswerLabel.Text = text.Label;
            AutomationProperties.SetName(AnswerBox, text.Label);
            AnswerBox.MaxLength = text.MaxLength;
            AnswerBox.Text = text.Initial;
            _putText = AnswerBox.Text;
            TextRow.Visibility = Visibility.Visible;
            ShowNote(string.Empty, warning: false);
        }

        if (question.Picker is { } picker)
        {
            PickerLabel.Text = picker.Label;
            AutomationProperties.SetName(PickerBox, picker.Label);
            // Options that can't be picked are items of their own, disabled: the list shows them greyed and passes them over.
            PickerBox.ItemsSource = picker.Enabled is { } enabled
                ? picker.Options.Select((option, i) => new ComboBoxItem { Content = option, IsEnabled = i >= enabled.Count || enabled[i] }).ToList()
                : picker.Options;
            PickerRow.Visibility = Visibility.Visible;

            // The options' items as a list of a fixed height under their heading (Restore's "Restoring this version
            // changes:"), so the dialog and its buttons stay put as the option changes.
            if (picker.ItemsHeading is { } heading)
            {
                ItemsHeading.Text = heading;
                ItemsHeading.Visibility = Visibility.Visible;
                ItemBox.Margin = new Thickness(0, 8, 0, 0);
            }

            if (picker.ItemLines > 0)
            {
                ItemScroller.Height = picker.ItemLines * ItemLineHeight + 8;
                ItemScroller.MaxHeight = double.PositiveInfinity;

                // Restore's versions name their date and place: wide enough to read the longest whole in the closed box
                // ("Just after the change of 28 Nov 2026 at 20:23 · on the PS2 and on this PC"), within a 1280×720 screen.
                Width = 680;
            }

            // A line about the option ("Where should OPL's settings go?"'s), read, never typed into: plain text, no box,
            // in the same fixed height.
            if (picker.PlainItems)
            {
                ItemBox.Background = Brushes.Transparent;
                ItemBox.BorderThickness = new Thickness(0);
                ItemBox.Margin = new Thickness(0, 12, 0, 0);
                ItemScroller.Focusable = false;
                ItemScroller.IsTabStop = false;
                ItemList.Padding = new Thickness(0);
                ItemList.ItemTemplate = (DataTemplate)FindResource("PlainItem");
            }

            // A line only some options show, its space kept for the others (Save's risk line on Restore).
            if (picker.RiskLine is { } risk)
            {
                RiskText.Text = risk;
                RiskText.Visibility = Visibility.Hidden;
            }

            // Beside a line of text, the choice is as wide as its box, lined up with it; a picker that asks for it takes the
            // whole width too (Copy to…'s, UX-026).
            if (question.Text is not null || picker.Stretch)
            {
                PickerBox.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            if (question.PickerFirst && PickerRow.Parent is Panel rows)
            {
                // The choice the name depends on comes first, with its own note right under it, then the line of text.
                rows.Children.Remove(PickerRow);
                rows.Children.Remove(ChoiceNoteText);
                rows.Children.Insert(rows.Children.IndexOf(TextRow), PickerRow);
                rows.Children.Insert(rows.Children.IndexOf(TextRow), ChoiceNoteText);
            }

            // The choice above the picker (Copy to…'s "Backup", the owner's call 1), its first enabled option picked when the one
            // given can't be; set before the picker's own option is, so the first view is the right one's.
            if (question.FirstPicker is { } firstPicker)
            {
                FirstLabel.Text = firstPicker.Label;
                AutomationProperties.SetName(FirstBox, firstPicker.Label);
                FirstBox.ItemsSource = firstPicker.Enabled is { } able
                    ? firstPicker.Options.Select((option, i) => new ComboBoxItem { Content = option, IsEnabled = i >= able.Count || able[i] }).ToList()
                    : firstPicker.Options;
                var at = firstPicker.Selected;
                if (firstPicker.Enabled is { } can && at >= 0 && at < can.Count && !can[at])
                {
                    at = Enumerable.Range(0, firstPicker.Options.Count).FirstOrDefault(i => i >= can.Count || can[i], at);
                }

                _settingFirst = true;
                FirstBox.SelectedIndex = at;
                _settingFirst = false;
                FirstRow.Visibility = Visibility.Visible;
            }

            // The box under the items (Copy to…'s "Delete them from … once copied"), off as the dialog opens; one that can't be
            // ticked says why under it, which a screen reader reads as its help.
            if (question.Check is { } check)
            {
                TickLabel.Text = check.Label;
                AutomationProperties.SetName(TickBox, check.Label.Replace("_", string.Empty, StringComparison.Ordinal));
                TickBox.IsEnabled = check.Enabled;
                TickBox.Visibility = Visibility.Visible;
                if (!check.Enabled && !string.IsNullOrWhiteSpace(check.Reason))
                {
                    TickReason.Text = check.Reason;
                    TickReason.Visibility = Visibility.Visible;
                    AutomationProperties.SetHelpText(TickBox, check.Reason);
                }
            }
        }

        if (ShowsOwnNote)
        {
            ShowNote(question.Note, question.NoteIsWarning);
        }

        ConfirmButton.Content = question.ConfirmLabel;
        CancelButton.Content = question.CancelLabel;
        if (question.Alternate is { } alternate)
        {
            AlternateLabel.Text = alternate;
            AutomationProperties.SetName(AlternateButton, alternate.Replace("_", string.Empty, StringComparison.Ordinal));
            AlternateButton.Visibility = Visibility.Visible;
        }

        // A message has nothing to confirm: its one button closes it.
        if (question.ConfirmLabel.Length == 0)
        {
            ConfirmButton.Visibility = Visibility.Collapsed;
        }

        ShowKind(question.Kind, question.CancelIsDefault);

        // After the buttons have their styles: the first view may turn Confirm off. An option that can't be picked gives way
        // to the first that can; with none, it stays, and its view says why Confirm is off. A picker with no option at all
        // still gets the view of none from ShowFor, which says why.
        if (question.Picker is { } first)
        {
            var selected = first.Selected;
            if (first.Enabled is { } enabled && selected >= 0 && selected < enabled.Count && !enabled[selected])
            {
                var able = Enumerable.Range(0, first.Options.Count).FirstOrDefault(i => i >= enabled.Count || enabled[i], -1);
                selected = able >= 0 ? able : selected;
            }

            PickerBox.SelectedIndex = selected;
            if (PickerBox.SelectedIndex < 0 && question.ShowFor is not null)
            {
                ShowOption();
            }
        }

        if (question.Text is not null)
        {
            ShowText();
        }

        ShowItem();

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => Clipboard.SetText(PlainText())));
        // A list to choose from takes the keyboard, so Up and Down move and Enter confirms.
        Loaded += (_, _) =>
        {
            if (TextRow.Visibility == Visibility.Visible && _textCantHelp)
            {
                // No name turns Confirm on: the keyboard starts on the way out, not on a name that can't help.
                CancelButton.Focus();
            }
            else if (TextRow.Visibility == Visibility.Visible)
            {
                AnswerBox.Focus();
                AnswerBox.SelectAll();
            }
            else if (ChoiceList.Visibility == Visibility.Visible
                && ChoiceList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first)
            {
                first.Focus();
            }
            else
            {
                ButtonOf(_default ?? DialogButton.Confirm).Focus();
            }
        };
    }

    // True while a question is open, so the owner shows its scrim.
    public static bool IsOpen => _openCount > 0;

    public static event EventHandler<PropertyChangedEventArgs>? StaticPropertyChanged;

    // True when the user chose Confirm.
    public static bool Ask(Window owner, Question question) => new QuestionDialog(owner, question, null).Run();

    // The index of the item chosen with Confirm, or null for Cancel. The question has ChooseItem and items,
    // or a Picker, whose option it returns.
    public static int? Choose(Window owner, Question question)
    {
        var dialog = new QuestionDialog(owner, question, null);
        var list = question.Picker is null ? (Selector)dialog.ChoiceList : dialog.PickerBox;
        return dialog.Run() && list.SelectedIndex >= 0 ? list.SelectedIndex : null;
    }

    // The text typed, trimmed, when the question has Text and Confirm was chosen; else null.
    public static string? AskText(Window owner, Question question)
    {
        var dialog = new QuestionDialog(owner, question, null);
        return dialog.Run() && question.Text is not null ? dialog.AnswerBox.Text.Trim() : null;
    }

    // The option picked and the text typed (trimmed), when the question has a Picker (and Text) and Confirm was chosen;
    // with ChooseItem, the item chosen from the list too; with a box, whether it was ticked. A new dialog each time, so
    // nothing is kept from one to the next.
    public static QuestionAnswer? Answer(Window owner, Question question) => Answer(owner, question, dialog => dialog.ShowDialog());

    // Answer with the dialog shown by show, ShowDialog in the app (the off-screen checks drive it without a window).
    internal static QuestionAnswer? Answer(Window? owner, Question question, Func<QuestionDialog, bool?> show)
    {
        var dialog = new QuestionDialog(owner, question, null);

        // A question with a third button and no picker (the owner's call 6): Confirm or that button, never Cancel.
        if (question is { Alternate: not null, Picker: null })
        {
            return dialog.Run(show) ? new QuestionAnswer(-1, string.Empty) { Alternate = dialog._alternateChosen } : null;
        }

        return dialog.Run(show) && dialog.PickerBox.SelectedIndex >= 0
            ? new QuestionAnswer(dialog.PickerBox.SelectedIndex, dialog.AnswerBox.Text.Trim())
            {
                Item = question.ChooseItem && dialog.ChoiceList.SelectedIndex >= 0 ? dialog.ChoiceList.SelectedIndex : null,
                Checked = dialog.Ticked,
                First = question.FirstPicker is not null && dialog.FirstBox.SelectedIndex >= 0 ? dialog.FirstBox.SelectedIndex : null,
            }
            : null;
    }

    // True while the question's box shows ticked; one that can't be ticked never is.
    private bool Ticked => TickBox.Visibility == Visibility.Visible && TickBox.IsEnabled && TickBox.IsChecked == true;

    // True when the question's own note shows (Question.Note): it has one, and no picker, line of text or item's view gives one.
    private bool ShowsOwnNote => _question is { Picker: null, Text: null, ItemShow: null, Note.Length: > 0 };

    private static bool HasText(string text) => text.Any(char.IsLetterOrDigit);

    // The items as the list shows them, each with its tooltip (none without one), headings and the lines Show them adds.
    private static List<DialogItem> Listed(IReadOnlyList<string> items, IReadOnlyList<string?>? tips, QuestionView? view = null) =>
        [.. items.Select((item, at) => new DialogItem(
            item,
            tips is not null && at < tips.Count ? tips[at] : null,
            view?.ItemHeadings?.Contains(at) == true,
            view?.ItemDetails is { } details && at < details.Count ? details[at] ?? [] : []))];

    // An option's link opens what it names; the dialog stays open.
    private void Link_OnClick(object sender, RoutedEventArgs e) => _view?.Link?.Open();

    // Confirm only while the box holds a letter or a digit: an empty name can't be confirmed.
    private void AnswerBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_question.Text is not null && !_replacing)
        {
            ShowText();
        }
    }

    // What the text makes the dialog show: with a check, its note, whether Confirm is on, and Confirm's label; the text
    // the check puts in place of what was typed goes in the box first.
    private void ShowText()
    {
        if (_question.Text?.Check is not { } check)
        {
            ConfirmButton.IsEnabled = HasText(AnswerBox.Text);
            return;
        }

        var view = check(AnswerBox.Text);
        if (view.Replace is { } replace && !string.Equals(replace, AnswerBox.Text, StringComparison.Ordinal))
        {
            PutInBox(replace);
        }

        _textCantHelp = view.TextCantHelp;
        ConfirmButton.IsEnabled = HasText(AnswerBox.Text) && view.CanConfirm;
        ConfirmButton.Content = view.ConfirmLabel ?? _question.ConfirmLabel;
        ShowNote(view.Note, view.NoteIsWarning);
    }

    // The note under the line of text or the picker, muted or in AppWarn. With a line of text that is checked as it is
    // typed (Rename…, Add item…), or a picker some of whose options have a note (QuestionPicker.KeepsNoteLine), an empty
    // note keeps its line, so the dialog keeps its height as a note comes and goes.
    private void ShowNote(string note, bool warning)
    {
        var keep = _question.Text?.Check is not null || _question.Picker?.KeepsNoteLine == true;
        PutNote(NoteText, note.Length > 0 ? UserFacingText.KeepPathsWhole(note) : keep ? " " : string.Empty);
        NoteText.Visibility = note.Length > 0 ? Visibility.Visible : keep ? Visibility.Hidden : Visibility.Collapsed;
        NoteText.SetResourceReference(TextBlock.ForegroundProperty, warning ? "AppWarn" : "AppMuted");
    }

    // A note's text, with the question's NoteLink word as a link (Add item…'s "Apps"), else plain.
    private void PutNote(TextBlock block, string text)
    {
        var word = _question.NoteLink?.Text;
        var at = word is null ? -1 : text.LastIndexOf(" " + word + " ", StringComparison.Ordinal);
        if (at < 0)
        {
            block.Text = text;
            return;
        }

        var link = new Button { Content = word, Style = (Style)FindResource("AccentLink") };
        AutomationProperties.SetName(link, word);
        link.Click += NoteLink_OnClick;
        block.Inlines.Clear();
        block.Inlines.Add(new Run(text[..(at + 1)]));
        block.Inlines.Add(new InlineUIContainer(link) { BaselineAlignment = BaselineAlignment.TextBottom });
        block.Inlines.Add(new Run(text[(at + 1 + word!.Length)..]));
    }

    // The note's link closes the dialog as Cancel does; what it names opens once the dialog is closed (Run).
    private void NoteLink_OnClick(object sender, RoutedEventArgs e)
    {
        _noteLinked = true;
        DialogResult = false;
    }

    // Puts text in the box in place of what was typed, with the caret at the end of the part typed: the text before the
    // caret and after it that the new text keeps stays on its side, so a character fitted or left out as it is typed or
    // pasted leaves the caret where the typing goes on.
    private void PutInBox(string text)
    {
        var old = AnswerBox.Text;
        var caret = AnswerBox.CaretIndex;
        var same = 0;
        while (same < old.Length && same < text.Length && old[same] == text[same])
        {
            same++;
        }

        var end = 0;
        while (end < old.Length - same && end < text.Length - same && old[old.Length - 1 - end] == text[text.Length - 1 - end])
        {
            end++;
        }

        var after = old.Length - caret;
        var at = caret <= same ? caret : after <= end ? text.Length - after : text.Length - end;
        _replacing = true;
        try
        {
            AnswerBox.Text = text;
            AnswerBox.CaretIndex = Math.Clamp(at, 0, text.Length);
        }
        finally
        {
            _replacing = false;
        }
    }

    private void PickerBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e) => ShowOption();

    // The choice above the picker changes what its option shows (Question.ShowWith), as Copy to…'s "Backup" does.
    private void FirstBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_settingFirst)
        {
            ShowOption();
        }
    }

    // Ticking the box or clearing it changes what the option shows (Question.ShowFor), as Copy to…'s moving does.
    private void TickBox_OnChanged(object sender, RoutedEventArgs e) => ShowOption();

    // The picker's option, with the box's state, decides the items, the note, and whether Confirm can be pressed, and may
    // change the title, the body, the kind and the default button (Question.ShowFor, else QuestionPicker.Show); while the
    // user hasn't typed, it puts its own text in the box (QuestionPicker.TextFor), which the text's check then judges.
    private void ShowOption()
    {
        if (_question.Picker is not { } picker)
        {
            return;
        }

        var index = PickerBox.SelectedIndex;
        QuestionView view;
        if (_question.ShowWith is { } showWith && _question.FirstPicker is not null)
        {
            view = showWith(Math.Max(0, FirstBox.SelectedIndex), index, Ticked);
        }
        else if (_question.ShowFor is { } showFor)
        {
            view = showFor(index, Ticked);
        }
        else if (index >= 0)
        {
            view = picker.Show(index);
        }
        else
        {
            return;
        }

        ItemList.ItemsSource = Listed(view.Items, view.ItemTips, view);
        if (picker.RiskLine is not null)
        {
            RiskText.Visibility = view.ShowsRiskLine ? Visibility.Visible : Visibility.Hidden;
        }

        ItemBox.Visibility = view.Items.Count > 0 || picker.ItemLines > 0 ? Visibility.Visible : Visibility.Collapsed;
        ItemScroller.ScrollToTop();
        LinkButton.Content = view.Link?.Text;
        LinkButton.Visibility = view.Link is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(LinkButton, view.Link?.Text ?? string.Empty);
        PutNote(ChoiceNoteText, view.ChoiceNote);
        ChoiceNoteText.Visibility = view.ChoiceNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowNote(view.Note, view.NoteIsWarning);
        ConfirmButton.IsEnabled = view.CanConfirm;
        if (view.ConfirmLabel is { } label)
        {
            ConfirmButton.Content = label;
        }

        // A body, title, kind or default of the view's own, else the question's (Copy to…'s Warn, Cancel the default, once its
        // box is ticked, and its Question again once it is cleared).
        _body = view.Body ?? _question.Body;
        BodyText.Text = UserFacingText.KeepPathsWhole(_body);
        AutomationProperties.SetHelpText(this, _body);
        _title = view.Title ?? _question.Title;
        TitleText.Text = _title;
        AutomationProperties.SetName(this, _title);
        ShowKind(view.Kind ?? _question.Kind, view.CancelIsDefault ?? _question.CancelIsDefault);

        _view = view;
        if (picker.TextFor is { } textFor && index >= 0 && _question.Text is not null && string.Equals(AnswerBox.Text, _putText, StringComparison.Ordinal))
        {
            AnswerBox.Text = textFor(index);
            AnswerBox.CaretIndex = AnswerBox.Text.Length;
            _putText = AnswerBox.Text;
        }

        ShowItem();
    }

    // The kind shown and its icon, which button Enter presses, and where the keyboard goes when that changes: the one place
    // for them, which the constructor calls with the question's and each view of a picker's option with its own. The
    // sound plays once, in Run, for the kind the dialog opens with; a view's later kind is silent. The default is
    // DialogDefault.Of's: amber never pulls towards data loss, so a destructive action is a secondary button in the error
    // colour and the safe choice is the default; a warning about a change that keeps the old files has Cancel as the
    // default too, but a plain Confirm, as red is for what is lost for good. A view that moves the default off the button
    // that has the keyboard moves the keyboard with it (DialogDefault.FocusAfter), as that button would take Enter itself:
    // Alt+D ticking Copy to…'s box leaves the keyboard on Confirm, and Enter then cancels.
    private void ShowKind(QuestionKind kind, bool cancelIsDefault)
    {
        _kind = kind;
        if (kind == QuestionKind.Question)
        {
            // A question whose option or box can make it a warning keeps the icon's room, so its text never moves as the icon
            // comes and goes (Copy to…'s box; the UX review's UX-036).
            KindIcon.Visibility = _question.ShowFor is not null || _question.Check is not null ? Visibility.Hidden : Visibility.Collapsed;
        }
        else
        {
            KindIcon.Data = (Geometry)FindResource(kind == QuestionKind.Warn ? "IconWarn" : "IconError");
            KindIcon.SetResourceReference(Shape.FillProperty, kind == QuestionKind.Warn ? "AppWarn" : "AppError");
            KindIcon.Visibility = Visibility.Visible;
        }

        var before = _default;
        var now = DialogDefault.Of(_question.Destructive, cancelIsDefault, notice: _confirmAction is not null, message: _question.ConfirmLabel.Length == 0);
        _default = now;
        ConfirmButton.IsDefault = now == DialogButton.Confirm;
        CancelButton.IsDefault = now == DialogButton.Cancel;
        if (_question.Destructive)
        {
            ConfirmButton.SetResourceReference(ForegroundProperty, "AppError");
        }
        else if (_confirmAction is null && !cancelIsDefault)
        {
            ConfirmButton.SetResourceReference(StyleProperty, "PrimaryButton");
        }
        else
        {
            ConfirmButton.ClearValue(StyleProperty);
        }

        if (before is { } was && DialogDefault.FocusAfter(was, now, ButtonOf(was).IsKeyboardFocusWithin) is { } next)
        {
            ButtonOf(next).Focus();
        }
    }

    private Button ButtonOf(DialogButton button) => button == DialogButton.Cancel ? CancelButton : ConfirmButton;

    // With ChooseItem and ItemShow, the item chosen decides the note, Confirm's label and whether it is on, after the
    // picker's view (PS2BBL Add…'s "_Next…" for "Another program on the PS2…").
    private void ShowItem()
    {
        if (_question.ItemShow is not { } show || ChoiceList.SelectedIndex < 0)
        {
            return;
        }

        var view = show(ChoiceList.SelectedIndex);
        ShowNote(view.Note, view.NoteIsWarning);
        ConfirmButton.IsEnabled = view.CanConfirm;
        ConfirmButton.Content = view.ConfirmLabel ?? _question.ConfirmLabel;
    }

    // A notice: Confirm runs the action and leaves the dialog open, Cancel closes it.
    public static void ShowNotice(Window? owner, Question question, Action confirm) => new QuestionDialog(owner, question, confirm).Run();

    private bool Run() => Run(dialog => dialog.ShowDialog());

    private bool Run(Func<QuestionDialog, bool?> show)
    {
        // The sounds MessageBox played, for the kind the dialog opens with.
        if (_kind == QuestionKind.Warn)
        {
            SystemSounds.Exclamation.Play();
        }
        else if (_kind == QuestionKind.Error)
        {
            SystemSounds.Hand.Play();
        }

        ChangeOpenCount(1);
        try
        {
            return show(this) == true;
        }
        finally
        {
            ChangeOpenCount(-1);
            if (_noteLinked)
            {
                _question.NoteLink?.Open();
            }
        }
    }

    // Other dialogs of Loadout's own count too, so the owner's scrim shows while any is open.
    internal static void ChangeOpenCount(int change)
    {
        _openCount += change;
        StaticPropertyChanged?.Invoke(null, new PropertyChangedEventArgs(nameof(IsOpen)));
    }

    // The third button (Question.Alternate) closes the dialog as Confirm does, saying it was chosen.
    private void Alternate_OnClick(object sender, RoutedEventArgs e)
    {
        _alternateChosen = true;
        DialogResult = true;
    }

    private void Confirm_OnClick(object sender, RoutedEventArgs e)
    {
        if (_confirmAction is null)
        {
            DialogResult = true;
        }
        else
        {
            _confirmAction();
        }
    }

    // An item's Show them / Hide them: its muted lines come and go in the list, which scrolls.
    private void Details_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DialogItem item })
        {
            item.Shown = !item.Shown;
        }
    }

    // What MessageBox copies, without its dashes: the title, the body (with the risk line while it shows) and the items,
    // under the picker's heading for them when it has one ("Restoring this version changes:"), which gives their arrows
    // their direction; then the notes.
    private string PlainText()
    {
        var parts = new List<string> { _title, _body };
        if (_view is { ShowsRiskLine: true } && _question.Picker?.RiskLine is { } risk)
        {
            parts.Add(risk);
        }

        if ((_view?.Items ?? _question.Items) is { Count: > 0 } items)
        {
            // Each item with the lines its Show them adds, shown or not, indented under it (U3).
            var lines = items.SelectMany((item, at) => _view?.ItemDetails is { } details && at < details.Count && details[at] is { } more ? more.Select(line => "    " + line).Prepend(item) : [item]);
            parts.Add(string.Join(Environment.NewLine, _question.Picker?.ItemsHeading is { } heading ? lines.Prepend(heading) : lines));
        }

        if (_view is { ChoiceNote.Length: > 0 } choice)
        {
            parts.Add(choice.ChoiceNote);
        }

        if (_view is { Note.Length: > 0 } view)
        {
            parts.Add(view.Note);
        }
        else if (ShowsOwnNote)
        {
            parts.Add(_question.Note);
        }

        return string.Join(Environment.NewLine + Environment.NewLine, parts);
    }
}
