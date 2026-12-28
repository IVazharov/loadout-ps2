using System.Windows.Controls;

namespace Loadout.App.Controls;

/// <summary>
/// A box over several things, filled while they differ. A click ticks it (on in all of them), the next clears it, then these two in turn. WPF's own
/// box goes from filled to clear at the first click, or comes back to filled each third one.
/// </summary>
public sealed class TickAllBox : CheckBox
{
    public TickAllBox()
    {
        // A check box's look; WPF looks for one by the very type.
        SetResourceReference(StyleProperty, typeof(CheckBox));
    }

    protected override void OnToggle() => SetCurrentValue(IsCheckedProperty, IsChecked != true);
}
