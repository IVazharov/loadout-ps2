using System.Windows;
using System.Windows.Controls;

namespace Loadout.App.Controls;

/// <summary>
/// A thin line above an item of a menu whose items are bound, where no <see cref="Separator"/> can stand between them: the menu item's
/// template shows it, with a separator's look.
/// </summary>
public static class MenuLine
{
    public static readonly DependencyProperty AboveProperty = DependencyProperty.RegisterAttached("Above", typeof(bool), typeof(MenuLine), new PropertyMetadata(false));

    public static bool GetAbove(DependencyObject item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return (bool)item.GetValue(AboveProperty);
    }

    public static void SetAbove(DependencyObject item, bool value)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.SetValue(AboveProperty, value);
    }
}
