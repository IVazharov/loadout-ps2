using System.Windows;
using System.Windows.Controls;
using Loadout.Cards;

namespace Loadout.App.Controls;

/// <summary>
/// A heading of the Memory cards tab (Core's <see cref="HeadingRows"/>): its first child is the name, cut when it is too long, its second
/// the links at the right end of the same row; where the links leave the name too little, they go to a row of their own under it, at the
/// right too, wrapping there when even that is too narrow: by the links' width, and by the name's where they would cut it.
/// </summary>
public sealed class HeadingPanel : Panel
{
    private const double RowGap = 2;

    private bool _beside = true;

    protected override Size MeasureOverride(Size availableSize)
    {
        var (name, links) = (Child(0), Child(1));
        links?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var wide = links?.DesiredSize.Width ?? 0;
        name?.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var whole = name?.DesiredSize.Width ?? 0;
        _beside = double.IsInfinity(availableSize.Width) || HeadingRows.Beside(availableSize.Width, wide, whole);
        if (!_beside)
        {
            links?.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        name?.Measure(new Size(_beside ? Math.Max(0, availableSize.Width - wide) : availableSize.Width, double.PositiveInfinity));
        var (first, second) = (name?.DesiredSize ?? default, links?.DesiredSize ?? default);
        var width = double.IsInfinity(availableSize.Width) ? first.Width + second.Width : availableSize.Width;
        return new Size(width, _beside ? Math.Max(first.Height, second.Height) : first.Height + RowGap + second.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (name, links) = (Child(0), Child(1));
        var (first, second) = (name?.DesiredSize ?? default, links?.DesiredSize ?? default);
        var right = Math.Min(second.Width, finalSize.Width);
        name?.Arrange(new Rect(0, 0, _beside ? Math.Max(0, finalSize.Width - right) : finalSize.Width, first.Height));
        links?.Arrange(new Rect(finalSize.Width - right, _beside ? 0 : first.Height + RowGap, right, second.Height));
        return finalSize;
    }

    private UIElement? Child(int at) => at < InternalChildren.Count ? InternalChildren[at] : null;
}
