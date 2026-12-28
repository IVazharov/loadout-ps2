using System.Windows;
using System.Windows.Controls;

namespace Loadout.App.Controls;

/// <summary>
/// One of a few choices in a menu, one of which is always ticked. WPF has no such item: a click on the ticked one unticks it, and then none is.
/// Here it stays ticked, and what it is bound to hears the same choice again, which changes nothing.
/// </summary>
public sealed class ChoiceMenuItem : MenuItem
{
    public ChoiceMenuItem()
    {
        IsCheckable = true;

        // A menu item's look; WPF looks for one by the very type.
        SetResourceReference(StyleProperty, typeof(MenuItem));
    }

    protected override void OnClick()
    {
        // The click turns it on again.
        SetCurrentValue(IsCheckedProperty, false);
        base.OnClick();
    }
}
