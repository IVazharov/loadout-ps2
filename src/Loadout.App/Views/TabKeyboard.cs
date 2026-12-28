using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Loadout.Cards;

namespace Loadout.App;

/// <summary>What <see cref="TabKeyboard"/> asks of a tab of a list at the left and what is selected in it at the right.</summary>
internal interface ITwoLists
{
    /// <summary>The list at the left: the cards, or the places.</summary>
    ListBox LeftList { get; }

    /// <summary>True for the list at the right itself, not one of its rows.</summary>
    bool IsRightListItself(object? element);

    /// <summary>True for a row of the list at the right, or something in one.</summary>
    bool IsInRightList(DependencyObject element);

    /// <summary>True while the list at the right shows rows.</summary>
    bool RightHasRows { get; }

    /// <summary>The keyboard goes to the row selected at the left.</summary>
    void ToLeftRow();

    /// <summary>The keyboard goes to a row at the right, or, where there is none, to the left's.</summary>
    void ToRightRow();

    /// <summary>After a job on the list at the right: the row Core's rule gives, selected with it.</summary>
    void TakeRightRow();
}

/// <summary>
/// The keyboard on PS2 Setup's Memory cards and Files tabs, by Core's one rule (<see cref="KeyboardAfterJob"/>, whose card list and save
/// list are the lists at the left and right of either tab): after a question closes it goes back where it was; a list itself never keeps it, where WPF
/// leaves it when a row is made again; and after a job, a Connect or a read it goes to a row from nowhere, and again each time it falls back so, until
/// the user's next key or click.
/// </summary>
internal sealed class TabKeyboard
{
    private readonly UserControl _panel;
    private readonly ITwoLists _lists;

    // Where the keyboard last was in the panel; and the rule of the last job's end, held until the user's next key or click (Core's
    // KeyboardAfterJob.Move): rows the reads after the job make again take the keyboard with them, and it goes back by the same rule.
    private IInputElement? _lastFocus;
    private KeyboardAfterJob? _afterJob;
    private Window? _window;

    public TabKeyboard(UserControl panel, ITwoLists lists)
    {
        (_panel, _lists) = (panel, lists);
        panel.Loaded += (_, _) =>
        {
            QuestionDialog.StaticPropertyChanged += OnQuestionChanged;
            Follow(Window.GetWindow(panel));
        };
        panel.Unloaded += (_, _) =>
        {
            QuestionDialog.StaticPropertyChanged -= OnQuestionChanged;
            Follow(null);
        };

        // A list itself never keeps the keyboard (Core's KeyboardAfterJob): WPF gives it there when the row that had it is made
        // again, or a link inside it goes; and where the keyboard leaves the panel after a job, the job's rule holds again.
        panel.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (ReferenceEquals(e.NewFocus, lists.LeftList) || lists.IsRightListItself(e.NewFocus))
            {
                PlaceSoon();
            }
        }), handledEventsToo: true);
        panel.IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is false)
            {
                RowsChanged();
            }
        };
        panel.PreviewGotKeyboardFocus += (_, e) => _lastFocus = e.NewFocus;
    }

    /// <summary>
    /// A job, a Connect's read or a folder's ended with <paramref name="after"/>: once what it changed is shown, the keyboard goes to a row by that rule, and it
    /// holds until the user's next key or click.
    /// </summary>
    public void Hold(KeyboardAfterJob after)
    {
        _afterJob = after;
        PlaceSoon();
    }

    /// <summary>The list at the right has other rows, such as the saves OPL's card lists only after its whole read: a rule held places the keyboard again.</summary>
    public void RowsChanged()
    {
        if (_afterJob is not null)
        {
            PlaceSoon();
        }
    }

    private void PlaceSoon() => _panel.Dispatcher.BeginInvoke(DispatcherPriority.Input, Place);

    // A question closed: once the window is back, the keyboard goes where it was, the control that opened the question, or the
    // list at the right when that can't take it now, as a button a job turned off. Never over a place the question's
    // answer or WPF gave it meanwhile: only when nothing in the window has it, as after a click on the question's button.
    private void OnQuestionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(QuestionDialog.IsOpen) && !QuestionDialog.IsOpen && _panel.IsVisible)
        {
            _panel.Dispatcher.BeginInvoke(DispatcherPriority.Input, KeyboardBack);
        }
    }

    private void KeyboardBack()
    {
        if (!_panel.IsVisible || QuestionDialog.IsOpen || Window.GetWindow(_panel) is not { IsActive: true } window
            || (Keyboard.FocusedElement is DependencyObject now && !ReferenceEquals(now, window) && window.IsAncestorOf(now)))
        {
            return;
        }

        if (_lastFocus is UIElement { IsVisible: true, IsEnabled: true, Focusable: true } last && _panel.IsAncestorOf(last) && last.Focus())
        {
            return;
        }

        _lists.ToRightRow();
    }

    // Where the keyboard goes now, by the last job's rule while it holds, else by the lists' own (Core's KeyboardAfterJob). The rule
    // goes to a row that is selected with it (Core's SavesBeforeJob); where it gave the left's row as the right lists none yet, it
    // goes on to one as the right lists them.
    private void Place()
    {
        if (!_panel.IsVisible || QuestionDialog.IsOpen || Window.GetWindow(_panel) is not { IsActive: true } window)
        {
            return;
        }

        var at = AtNow(window);
        var rows = _lists.RightHasRows;
        var after = _afterJob;
        var to = after is { } rule ? rule.Move(at, rows) : KeyboardAfterJob.Settle(at, rows);
        _afterJob = after?.Holding(to, rows);
        switch (to)
        {
            case CardsTabPart.Saves when after is { To: CardsTabPart.Saves }:
                _lists.TakeRightRow();
                break;
            case CardsTabPart.Saves:
                _lists.ToRightRow();
                break;
            case CardsTabPart.Cards:
                _lists.ToLeftRow();
                break;
        }
    }

    // Where the keyboard is, as Core's rule names it.
    private KeyboardAt AtNow(Window window)
    {
        if (Keyboard.FocusedElement is not UIElement { IsVisible: true, IsEnabled: true } now || ReferenceEquals(now, window) || !window.IsAncestorOf(now))
        {
            return KeyboardAt.Nowhere;
        }

        return ReferenceEquals(now, _lists.LeftList) ? KeyboardAt.CardList
            : _lists.LeftList.IsAncestorOf(now) ? KeyboardAt.CardRow
            : _lists.IsRightListItself(now) ? KeyboardAt.SaveList
            : _lists.IsInRightList(now) ? KeyboardAt.SaveRow
            : _panel.IsAncestorOf(now) ? KeyboardAt.OnTab
            : KeyboardAt.Elsewhere;
    }

    // The window the panel is in: the user's own key or click there ends the last job's rule.
    private void Follow(Window? window)
    {
        if (_window is not null)
        {
            _window.PreviewKeyDown -= OnUserInput;
            _window.PreviewMouseDown -= OnUserInput;
            _window.Activated -= OnActivated;
        }

        _window = window;
        if (_window is not null)
        {
            _window.PreviewKeyDown += OnUserInput;
            _window.PreviewMouseDown += OnUserInput;
            _window.Activated += OnActivated;
        }
    }

    private void OnUserInput(object sender, InputEventArgs e) => _afterJob = null;

    // Back from one of Windows' own dialogs, or from another program, in which a job ended: the window had no keyboard to give a row then.
    private void OnActivated(object? sender, EventArgs e) => RowsChanged();

    /// <summary>The keyboard goes to the row of <paramref name="item"/> in <paramref name="list"/>, scrolled to, or to the list itself where it has none.</summary>
    public static void ToRow(ListBox list, object? item)
    {
        if (item is null)
        {
            list.Focus();
            return;
        }

        list.ScrollIntoView(item);
        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row)
        {
            row.Focus();
        }
        else
        {
            list.Focus();
        }
    }
}
