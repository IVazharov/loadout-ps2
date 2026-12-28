using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Loadout.App.Controls;

/// <summary>
/// The box that finds in the list under it as it is typed in, Find a save and Find a game: a cross that empties it while it holds text; Esc,
/// which empties it too, and once it is empty goes to the list; and Down or Enter, which goes to the first row the list shows.
/// </summary>
public sealed class FindBox : TextBox
{
    /// <summary>Esc in the empty box: the keyboard goes to the list, where it was.</summary>
    public event EventHandler? ToList;

    /// <summary>Down or Enter: the first row shown is selected, with the keyboard on it.</summary>
    public event EventHandler? ToFirst;

    public FindBox()
    {
        // A text box takes every drag for its own: files dragged over it on Install are the page's, as over the rest of it.
        foreach (var dragged in new[] { DragEnterEvent, DragOverEvent, DragLeaveEvent, DropEvent })
        {
            AddHandler(dragged, new DragEventHandler((_, e) => e.Handled = e.Handled && e.Data.GetDataPresent(DataFormats.UnicodeText)), handledEventsToo: true);
        }
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Clear") is ButtonBase clear)
        {
            clear.Click += (_, _) =>
            {
                Empty();
                Focus();
            };
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewKeyDown(e);
        e.Handled = e.Handled || Press(e.Key, Keyboard.Modifiers);
    }

    /// <summary>A key pressed in it; false for one that is the text's own.</summary>
    internal bool Press(Key key, ModifierKeys modifiers)
    {
        if (modifiers != ModifierKeys.None || key is not (Key.Escape or Key.Down or Key.Enter))
        {
            return false;
        }

        if (key != Key.Escape)
        {
            ToFirst?.Invoke(this, EventArgs.Empty);
        }
        else if (Text.Length > 0)
        {
            Empty();
        }
        else
        {
            ToList?.Invoke(this, EventArgs.Empty);
        }

        return true;
    }

    // Its binding stays, and hears of it.
    private void Empty() => SetCurrentValue(TextProperty, string.Empty);
}
