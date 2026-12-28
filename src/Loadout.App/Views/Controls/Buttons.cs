using System.Windows;
using System.Windows.Controls;

namespace Loadout.App.Controls;

/// <summary>
/// The amber of a button that is the page's next step only some of the time, such as Connect, plain once connected. It is one button in both
/// looks, so the keyboard stays on it when they change.
/// </summary>
public static class Buttons
{
    public static readonly DependencyProperty IsPrimaryProperty = DependencyProperty.RegisterAttached(
        "IsPrimary", typeof(bool), typeof(Buttons), new PropertyMetadata(false, OnIsPrimaryChanged));

    public static bool GetIsPrimary(DependencyObject target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return (bool)target.GetValue(IsPrimaryProperty);
    }

    public static void SetIsPrimary(DependencyObject target, bool value)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.SetValue(IsPrimaryProperty, value);
    }

    private static void OnIsPrimaryChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is Button button)
        {
            button.SetResourceReference(FrameworkElement.StyleProperty, e.NewValue is true ? "PrimaryButton" : typeof(Button));
        }
    }
}
