using System.Windows;
using System.Windows.Controls;

namespace Loadout.App.Controls;

/// <summary>
/// A vertical stack that stays within the height it is given: the children marked with <see cref="ShrinksProperty"/>, lists that scroll,
/// give way for the others, the first of them first, down to a few lines. A question's dialog is made of it, so that in the smallest window
/// its lists scroll and nothing under them is cut.
/// </summary>
public sealed class ShrinkingRows : Panel
{
    // A list's margin and box, with two lines and a part of a third, which shows that it scrolls.
    private const double Least = 92;

    public static readonly DependencyProperty ShrinksProperty = DependencyProperty.RegisterAttached(
        "Shrinks", typeof(bool), typeof(ShrinkingRows), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static bool GetShrinks(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (bool)element.GetValue(ShrinksProperty);
    }

    public static void SetShrinks(UIElement element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(ShrinksProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = InternalChildren.Cast<UIElement>().ToList();
        foreach (var child in children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        var over = children.Sum(child => child.DesiredSize.Height) - availableSize.Height;
        foreach (var child in children.Where(GetShrinks))
        {
            if (over > 0 && child.DesiredSize.Height > Least)
            {
                var was = child.DesiredSize.Height;
                child.Measure(new Size(availableSize.Width, Math.Max(Least, was - over)));
                over -= was - child.DesiredSize.Height;
            }
        }

        return new Size(children.Count == 0 ? 0 : children.Max(child => child.DesiredSize.Width), children.Sum(child => child.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var at = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(new Rect(0, at, finalSize.Width, child.DesiredSize.Height));
            at += child.DesiredSize.Height;
        }

        return finalSize;
    }
}
