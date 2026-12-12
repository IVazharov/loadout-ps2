namespace Loadout.Core;

/// <summary>A question dialog's two buttons, as Enter and the keyboard see them.</summary>
public enum DialogButton
{
    Confirm,
    Cancel,
}

/// <summary>
/// Which of a question dialog's buttons Enter presses, and where the keyboard goes when a view of the dialog changes it,
/// kept free of WPF so it can be tested.
/// </summary>
public static class DialogDefault
{
    /// <summary>
    /// The button Enter presses. Amber never pulls towards data loss, so Cancel is the default for a destructive question;
    /// for one that asks for it (<paramref name="cancelIsDefault"/>: a change that keeps the old files, Copy to… with its box
    /// ticked); for a notice, whose Confirm is a side trip; and for a message, whose one button is Cancel's. Else Confirm.
    /// </summary>
    public static DialogButton Of(bool destructive, bool cancelIsDefault, bool notice, bool message) =>
        destructive || cancelIsDefault || notice || message ? DialogButton.Cancel : DialogButton.Confirm;

    /// <summary>
    /// Where the keyboard goes when a view changes the default from <paramref name="before"/> to <paramref name="after"/>: to
    /// the new default when the old one had it (<paramref name="beforeFocused"/>), as a button with the keyboard takes Enter
    /// itself, whichever is the default (Alt+D ticks Copy to…'s box and leaves the keyboard on Confirm); else null, the
    /// keyboard staying where it is, on the box or the picker, from where Enter reaches the default.
    /// </summary>
    public static DialogButton? FocusAfter(DialogButton before, DialogButton after, bool beforeFocused) =>
        before != after && beforeFocused ? after : null;
}
