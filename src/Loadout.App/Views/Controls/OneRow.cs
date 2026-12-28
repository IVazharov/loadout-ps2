using System.Windows;
using System.Windows.Controls;

namespace Loadout.App.Controls;

/// <summary>
/// The buttons of a toolbar in one row, whatever its width: where they don't fit with the gap each has after it (its right margin), all the
/// gaps get shorter alike, so none stands alone under the others. The gap after the last counts for nothing.
/// </summary>
public sealed class OneRow : Panel
{
    /// <summary>The gap after each child, its right margin, which may shrink to nothing.</summary>
    private const double Gap = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        }

        var height = InternalChildren.Cast<UIElement>().Select(child => child.DesiredSize.Height).DefaultIfEmpty().Max();
        return new Size(Math.Min(Whole, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shorter = InternalChildren.Count < 2 ? 0 : Math.Clamp((Whole - finalSize.Width) / (InternalChildren.Count - 1), 0, Gap);
        var at = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(new Rect(at, 0, child.DesiredSize.Width, finalSize.Height));
            at += child.DesiredSize.Width - shorter;
        }

        return finalSize;
    }

    // From the first child's left to the last one's right, its gap left out.
    private double Whole => Math.Max(0, InternalChildren.Cast<UIElement>().Sum(child => child.DesiredSize.Width) - Gap);
}
