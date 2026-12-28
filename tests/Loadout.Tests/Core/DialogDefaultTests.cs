namespace Loadout.Core;

public class DialogDefaultTests
{
    [Fact]
    public void CancelIsTheDefaultForWhatCouldLoseSomethingANoticeAndAMessage()
    {
        // A plain question: Confirm, amber.
        Assert.Equal(DialogButton.Confirm, DialogDefault.Of(destructive: false, cancelIsDefault: false, notice: false, message: false));

        // A destructive question, one that asks for Cancel (Copy to… with its box ticked), a notice whose Confirm is a side
        // trip, and a message whose one button is Cancel's.
        Assert.Equal(DialogButton.Cancel, DialogDefault.Of(destructive: true, cancelIsDefault: false, notice: false, message: false));
        Assert.Equal(DialogButton.Cancel, DialogDefault.Of(destructive: false, cancelIsDefault: true, notice: false, message: false));
        Assert.Equal(DialogButton.Cancel, DialogDefault.Of(destructive: false, cancelIsDefault: false, notice: true, message: false));
        Assert.Equal(DialogButton.Cancel, DialogDefault.Of(destructive: false, cancelIsDefault: false, notice: false, message: true));
    }

    [Fact]
    public void TheKeyboardFollowsTheDefaultOffTheButtonThatHadIt()
    {
        // Alt+D ticks Copy to…'s box with the keyboard on Confirm, which would take Enter itself: it goes to Cancel, the new
        // default, so Enter cancels; and back to Confirm when the box is cleared the same way.
        Assert.Equal(DialogButton.Cancel, DialogDefault.FocusAfter(DialogButton.Confirm, DialogButton.Cancel, beforeFocused: true));
        Assert.Equal(DialogButton.Confirm, DialogDefault.FocusAfter(DialogButton.Cancel, DialogButton.Confirm, beforeFocused: true));
    }

    [Fact]
    public void TheKeyboardStaysWhereItIsOtherwise()
    {
        // On the box (Space, a click) or the picker, from where Enter reaches the default.
        Assert.Null(DialogDefault.FocusAfter(DialogButton.Confirm, DialogButton.Cancel, beforeFocused: false));

        // The default didn't change: a button the user went to keeps the keyboard.
        Assert.Null(DialogDefault.FocusAfter(DialogButton.Cancel, DialogButton.Cancel, beforeFocused: true));
        Assert.Null(DialogDefault.FocusAfter(DialogButton.Confirm, DialogButton.Confirm, beforeFocused: true));
    }
}
