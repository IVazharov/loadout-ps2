using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Loadout.Core;

namespace Loadout.App.Controls;

/// <summary>
/// The PS2 address as four boxes of 0 to 255 (5.6), the desktop version of Loadout Bay's editor. Only digits
/// go in, and each part is clamped as it is typed, so <see cref="Address"/> is always a dotted quad, or empty
/// while none is set. It changes when focus leaves the editor or 800 ms after the last keystroke, never per digit.
/// </summary>
/// <remarks>
/// With <see cref="KeepsEmptyParts"/>, for a form that is saved later (PS2 Setup's network settings), an empty part
/// stays empty when focus leaves, and <see cref="IsIncomplete"/> says so once somebody typed and left a part empty, which
/// keeps Save off, never because the editor has no address to show, as when its tab isn't shown;
/// <see cref="Address"/> takes each whole address as it is typed, so Save never misses the last digit. A digit that would
/// make a part more than 255 isn't taken (the part stays as it was, never 255 in its place), and a part moves on to the
/// next after its third digit, leading zeros counted (a selection typed over counts out), so "030" reads 30 in its part
/// and "192168000002" typed or pasted reads 192.168.0.2; a pasted text with a '.' or another character that isn't a
/// whole address is refused whole. Setting <see cref="IsIncomplete"/> to false from outside (Undo changes) shows
/// <see cref="Address"/> again.
/// </remarks>
public sealed class AddressEditor : StackPanel
{
    public static readonly DependencyProperty AddressProperty = DependencyProperty.Register(
        nameof(Address),
        typeof(string),
        typeof(AddressEditor),
        new FrameworkPropertyMetadata(
            string.Empty,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (editor, e) => ((AddressEditor)editor).Show((string?)e.NewValue)));

    /// <summary>Run with no parameter each time the user changes a part, before the value is committed.</summary>
    public static readonly DependencyProperty EditedCommandProperty = DependencyProperty.Register(
        nameof(EditedCommand),
        typeof(ICommand),
        typeof(AddressEditor));

    /// <summary>Empty parts stay empty (see the remarks); false, the default, fills them with 0 when focus leaves.</summary>
    public static readonly DependencyProperty KeepsEmptyPartsProperty = DependencyProperty.Register(
        nameof(KeepsEmptyParts),
        typeof(bool),
        typeof(AddressEditor),
        new PropertyMetadata(false));

    /// <summary>With <see cref="KeepsEmptyParts"/>, true while a part is empty after typing: the address shown isn't one yet.</summary>
    public static readonly DependencyProperty IsIncompleteProperty = DependencyProperty.Register(
        nameof(IsIncomplete),
        typeof(bool),
        typeof(AddressEditor),
        new FrameworkPropertyMetadata(
            false,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (editor, e) => ((AddressEditor)editor).OnIncompleteChanged((bool)e.NewValue)));

    /// <summary>What the parts are called to a screen reader: "PS2 address, part 1 of 4".</summary>
    public static readonly DependencyProperty PartsNameProperty = DependencyProperty.Register(
        nameof(PartsName),
        typeof(string),
        typeof(AddressEditor),
        new PropertyMetadata("PS2 address", (editor, _) => ((AddressEditor)editor).NameParts()));

    private readonly TextBox[] _parts = new TextBox[4];
    private readonly DispatcherTimer _pause;

    // With KeepsEmptyParts, the digits each part was typed since the keyboard came to it or one was taken out, leading
    // zeros included, which its text doesn't show.
    private readonly int[] _typed = new int[4];

    // Set by typing or pasting, cleared once the value is committed or shown again from Address.
    private bool _edited;
    private bool _showing;

    // True while the editor itself sets IsIncomplete, which then shows nothing again.
    private bool _reporting;

    // The part three digits just moved on to, where a "." typed next stays; -1 for none.
    private int _movedOnTo = -1;

    public AddressEditor()
    {
        Orientation = Orientation.Horizontal;
        for (var i = 0; i < _parts.Length; i++)
        {
            if (i > 0)
            {
                var dot = new TextBlock { Text = "." };
                dot.SetResourceReference(StyleProperty, "AddressDot");
                Children.Add(dot);
            }

            var box = new TextBox { Tag = i, AllowDrop = false };
            box.SetResourceReference(StyleProperty, "OctetBox");
            InputMethod.SetIsInputMethodEnabled(box, false);
            box.PreviewTextInput += OnPreviewTextInput;
            box.PreviewKeyDown += OnPreviewKeyDown;
            box.TextChanged += OnTextChanged;
            box.GotKeyboardFocus += OnGotKeyboardFocus;
            DataObject.AddPastingHandler(box, OnPasting);
            _parts[i] = box;
            Children.Add(box);
        }

        NameParts();
        _pause = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(800) };
        _pause.Tick += (_, _) => Commit(focusLeft: false);
        IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is false)
            {
                Commit(focusLeft: true);
            }
        };
    }

    public string Address
    {
        get => (string)GetValue(AddressProperty);
        set => SetValue(AddressProperty, value);
    }

    public ICommand? EditedCommand
    {
        get => (ICommand?)GetValue(EditedCommandProperty);
        set => SetValue(EditedCommandProperty, value);
    }

    public bool KeepsEmptyParts
    {
        get => (bool)GetValue(KeepsEmptyPartsProperty);
        set => SetValue(KeepsEmptyPartsProperty, value);
    }

    public bool IsIncomplete
    {
        get => (bool)GetValue(IsIncompleteProperty);
        set => SetValue(IsIncompleteProperty, value);
    }

    public string PartsName
    {
        get => (string)GetValue(PartsNameProperty);
        set => SetValue(PartsNameProperty, value);
    }

    public void FocusFirst() => _parts[0].Focus();

    private static int IndexOf(object box) => (int)((TextBox)box).Tag;

    private void NameParts()
    {
        for (var i = 0; i < _parts.Length; i++)
        {
            AutomationProperties.SetName(_parts[i], $"{PartsName}, part {i + 1} of 4");
        }
    }

    // Undo changes, or a new read, says the address is whole again: the boxes show it.
    private void OnIncompleteChanged(bool incomplete)
    {
        if (!_reporting && !incomplete && KeepsEmptyParts)
        {
            Show(Address);
        }
    }

    private void Report(bool incomplete)
    {
        if (IsIncomplete == incomplete)
        {
            return;
        }

        _reporting = true;
        try
        {
            IsIncomplete = incomplete;
        }
        finally
        {
            _reporting = false;
        }
    }

    private void Show(string? address)
    {
        _pause.Stop();
        _showing = true;
        var octets = Ipv4Text.TryParse(address, out var parsed) ? parsed : null;
        for (var i = 0; i < _parts.Length; i++)
        {
            var text = octets is null ? string.Empty : octets[i].ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (_parts[i].Text != text)
            {
                _parts[i].Text = text;
            }
        }

        // Never that it is half empty: only typing makes it so. With no address there is nothing to show, as when the editor's tab goes and with it what it is bound to.
        _showing = false;
        _edited = false;
        if (KeepsEmptyParts)
        {
            Report(false);
        }
    }

    // After a pause only a whole address counts; when focus leaves, an empty part counts as 0. With every part
    // empty nothing changes, and the boxes show the address that is set. With KeepsEmptyParts, a whole address counts
    // at once, and empty parts stay as they are, said by IsIncomplete.
    private void Commit(bool focusLeft)
    {
        _pause.Stop();
        if (!_edited)
        {
            return;
        }

        if (KeepsEmptyParts)
        {
            var whole = _parts.All(part => part.Text.Length > 0);
            if (whole)
            {
                _edited = false;
                var typed = string.Join('.', _parts.Select(part => Ipv4Text.Octet(part.Text)));
                if (typed != Address)
                {
                    Address = typed;
                }
            }

            Report(!whole);
            return;
        }

        if (_parts.All(part => part.Text.Length == 0))
        {
            if (focusLeft)
            {
                Show(Address);
            }

            return;
        }

        if (_parts.Any(part => part.Text.Length == 0))
        {
            if (!focusLeft)
            {
                return;
            }

            _showing = true;
            foreach (var part in _parts.Where(part => part.Text.Length == 0))
            {
                part.Text = "0";
            }

            _showing = false;
        }

        _edited = false;
        var address = string.Join('.', _parts.Select(part => Ipv4Text.Octet(part.Text)));
        if (address != Address)
        {
            Address = address;

            // Where it isn't taken, as while a job works on the PS2, the boxes show the one that stays.
            if (Address != address)
            {
                Show(Address);
            }
        }
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_showing)
        {
            return;
        }

        _edited = true;
        _pause.Stop();
        _pause.Start();
        if (EditedCommand is { } edited && edited.CanExecute(null))
        {
            edited.Execute(null);
        }

        if (KeepsEmptyParts)
        {
            Commit(focusLeft: false);
        }
    }

    // Keyboard focus from Tab or a move selects the part, so typing replaces it; a click places the caret.
    private void OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _movedOnTo = -1;
        _typed[IndexOf(sender)] = 0;
        if (Mouse.LeftButton != MouseButtonState.Pressed)
        {
            ((TextBox)sender).SelectAll();
        }
    }

    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = true;
        var box = (TextBox)sender;
        var index = IndexOf(box);
        var movedOn = _movedOnTo == index;
        _movedOnTo = -1;
        if (e.Text is "." or ",")
        {
            // A "." typed right after three digits moved on stays in the part they moved to.
            if (!movedOn)
            {
                Move(index + 1, atEnd: false);
            }
        }
        else if (e.Text.All(char.IsAsciiDigit))
        {
            if (KeepsEmptyParts)
            {
                TypeDigits(index, e.Text);
            }
            else
            {
                Type(box, e.Text);
            }
        }
    }

    // KeepsEmptyParts: digits typed or pasted from part index on, each as one typed (TypeDigit), a part's third digit
    // moving on to the next; a digit not taken ends them.
    private void TypeDigits(int index, string digits)
    {
        var at = index;
        foreach (var digit in digits)
        {
            _movedOnTo = -1;
            if (!TypeDigit(_parts[at], digit, out var full))
            {
                return;
            }

            if (full && Move(at + 1, atEnd: false))
            {
                at++;
                _movedOnTo = at;
            }
        }
    }

    // KeepsEmptyParts: one digit in place of the selection, unless the part would then be more than 255 (false, and
    // nothing changes), without its leading zeros but "0"; full once it is the part's third digit typed, at its end. The
    // part's digits are those it keeps outside the selection (its leading zeros typed too) and the one typed, so typing
    // over "23" of "123" counts two.
    private bool TypeDigit(TextBox box, char digit, out bool full)
    {
        full = false;
        var index = IndexOf(box);
        var start = box.SelectionStart;
        var typed = box.Text.Remove(start, box.SelectionLength).Insert(start, digit.ToString());
        var value = typed.TrimStart('0');
        if (value.Length > 3 || (value.Length > 0 && int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) > Ipv4Text.Max))
        {
            return false;
        }

        _typed[index] = box.SelectionLength == box.Text.Length ? 1 : Math.Max(_typed[index], box.Text.Length) - box.SelectionLength + 1;
        var text = value.Length == 0 ? "0" : value;
        var after = typed.Length - (start + 1);
        box.Text = text;
        box.CaretIndex = Math.Clamp(text.Length - after, 0, text.Length);
        full = _typed[index] >= 3 && box.CaretIndex == box.Text.Length;
        return true;
    }

    // The typed digits replace the selection; the part then clamps, so 3, 0, 0 reads 255.
    private static void Type(TextBox box, string digits)
    {
        var start = box.SelectionStart;
        var typed = box.Text.Remove(start, box.SelectionLength).Insert(start, digits);
        var text = Ipv4Text.Octet(typed);
        box.Text = text;
        box.CaretIndex = Math.Min(start + digits.Length, text.Length);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var box = (TextBox)sender;
        var index = IndexOf(box);
        var caretAtStart = box.SelectionLength == 0 && box.CaretIndex == 0;
        var caretAtEnd = box.SelectionLength == 0 && box.CaretIndex == box.Text.Length;
        if (e.Key is not (Key.OemPeriod or Key.Decimal or Key.OemComma))
        {
            _movedOnTo = -1;
        }

        // A digit taken out, or the part stepped: its count starts again from what it shows.
        if (e.Key is Key.Back or Key.Delete or Key.Up or Key.Down or Key.PageUp or Key.PageDown)
        {
            _typed[index] = 0;
        }

        switch (e.Key)
        {
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown:
                box.Text = Ipv4Text.Step(box.Text, e.Key switch { Key.Up => 1, Key.Down => -1, Key.PageUp => 10, _ => -10 });
                box.CaretIndex = box.Text.Length;
                e.Handled = true;
                break;
            // TextBox takes Space before PreviewTextInput, so it is caught here.
            case Key.Space:
                Move(index + 1, atEnd: false);
                e.Handled = true;
                break;
            case Key.Right when caretAtEnd && index < _parts.Length - 1:
                e.Handled = Move(index + 1, atEnd: false);
                break;
            case Key.Left when caretAtStart && index > 0:
            case Key.Back when box.Text.Length == 0 && index > 0:
                e.Handled = Move(index - 1, atEnd: true);
                break;
        }
    }

    private bool Move(int index, bool atEnd)
    {
        if (index < 0 || index >= _parts.Length)
        {
            return false;
        }

        var box = _parts[index];
        box.Focus();
        if (atEnd)
        {
            box.CaretIndex = box.Text.Length;
        }
        else
        {
            box.SelectAll();
        }

        return true;
    }

    // A whole address pasted anywhere fills all four parts; anything else pastes only its digits. With KeepsEmptyParts,
    // only digits alone go in as typed: a text with a '.' or any other character that isn't a whole address, such as
    // "192.168.0.256", is refused whole and the parts stay as they were, never another address made of its digits.
    private void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        e.CancelCommand();
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText, true) is not string text)
        {
            return;
        }

        if (Ipv4Text.TryParse(text, out var octets))
        {
            for (var i = 0; i < _parts.Length; i++)
            {
                _parts[i].Text = octets[i].ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            Move(_parts.Length - 1, atEnd: true);
            return;
        }

        if (KeepsEmptyParts)
        {
            var pasted = text.Trim();
            if (pasted.Length > 0 && pasted.All(char.IsAsciiDigit))
            {
                TypeDigits(IndexOf(sender), pasted);
            }

            return;
        }

        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        if (digits.Length > 0)
        {
            Type((TextBox)sender, digits);
        }
    }
}
