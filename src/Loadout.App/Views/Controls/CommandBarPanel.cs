using System.Windows;
using System.Windows.Controls;
using Loadout.Core;

namespace Loadout.App.Controls;

/// <summary>
/// A page's command bar that no button falls off, laid out by <see cref="CommandRows"/>: its children from the left, those with
/// DockPanel.Dock="Right" from the right end as in a DockPanel, and a second row of buttons where the window is too narrow for one. One child
/// may be its box (<see cref="IsBoxProperty"/>), such as Find a game, between its MinWidth and its MaxWidth: before what stands at the right
/// end, or at the right end of a row under it.
/// </summary>
public sealed class CommandBarPanel : Panel
{
    private const double RowHeight = 32;
    private const double RowGap = 8;
    private const double Gap = 16;

    // As between two buttons.
    private const double BesideRight = 8;

    public static readonly DependencyProperty IsBoxProperty = DependencyProperty.RegisterAttached("IsBox", typeof(bool), typeof(CommandBarPanel), new PropertyMetadata(false));

    private bool _boxIsBeside;

    public static bool GetIsBox(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(IsBoxProperty);
    }

    public static void SetIsBox(DependencyObject element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsBoxProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, RowHeight));
        }

        var width = double.IsInfinity(availableSize.Width) ? InternalChildren.Cast<UIElement>().Sum(child => child.DesiredSize.Width) + Gap : availableSize.Width;
        var laid = Lay(width);
        _boxIsBeside = laid.IsBeside;
        Box?.Measure(new Size(laid.BoxWidth, RowHeight));
        return new Size(width, (laid.Rows * RowHeight) + ((laid.Rows - 1) * RowGap));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (places, box, boxWidth, _, _) = Lay(finalSize.Width);
        var left = 0;
        var right = finalSize.Width;
        foreach (UIElement child in InternalChildren)
        {
            var width = child.DesiredSize.Width;
            if (GetIsBox(child))
            {
                child.Arrange(ReferenceEquals(child, Box) ? new Rect(box.X, box.Row * (RowHeight + RowGap), boxWidth, RowHeight) : default);
            }
            else if (AtRight(child))
            {
                right -= width;
                child.Arrange(new Rect(right, 0, width, RowHeight));
            }
            else
            {
                var place = places[left++];
                child.Arrange(new Rect(place.X, place.Row * (RowHeight + RowGap), width, RowHeight));
            }
        }

        return finalSize;
    }

    private static bool AtRight(UIElement child) => DockPanel.GetDock(child) == Dock.Right;

    // The box while it shows.
    private FrameworkElement? Box => InternalChildren.OfType<FrameworkElement>().FirstOrDefault(child => GetIsBox(child) && child.Visibility != Visibility.Collapsed);

    private (IReadOnlyList<CommandPlace> Places, CommandPlace Box, double BoxWidth, int Rows, bool IsBeside) Lay(double width)
    {
        var children = InternalChildren.Cast<UIElement>().Where(child => !GetIsBox(child)).ToList();
        CommandWidth[] left = [.. children.Where(child => !AtRight(child)).Select(child => new CommandWidth(child.DesiredSize.Width, child is FrameworkElement { Margin.Left: var lead } ? lead : 0))];
        var right = children.Where(AtRight).Sum(child => child.DesiredSize.Width);
        if (Box is { } box)
        {
            return CommandRows.WithBox(width, left, right, Gap, box.MinWidth, box.MaxWidth, BesideRight, _boxIsBeside);
        }

        var (places, rows) = CommandRows.Places(width, left, right, Gap);
        return (places, default, 0, rows, _boxIsBeside);
    }
}
