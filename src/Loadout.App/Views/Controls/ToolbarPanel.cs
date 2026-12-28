using System.Windows;
using System.Windows.Controls;
using Loadout.Core;

namespace Loadout.App.Controls;

/// <summary>
/// The Memory cards tab's toolbar, laid out by <see cref="ToolbarRows.Places"/>: its first child is its buttons, the second the
/// button at its right, the third its filter box, the fourth its count, any of them collapsed. On one row when all fit, the
/// box from its MinWidth to its MaxWidth; else the box, then the right button too, go to the right end of a second row, so no
/// button is ever cut or covered. The count shows where it fits beside them, and is left out where it doesn't.
/// </summary>
public sealed class ToolbarPanel : Panel
{
    // The room between two parts of a row, and between two rows.
    private const double Gap = 12;
    private const double RowGap = 8;

    private ToolbarPlaces _places = ToolbarRows.Places(0, 0, 0, 0, 0, 0, Gap);
    private double[] _rowHeights = [0];

    protected override Size MeasureOverride(Size availableSize)
    {
        var endless = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(endless);
        }

        var box = Child(2) is FrameworkElement { Visibility: not Visibility.Collapsed } shown ? shown : null;
        var boxMost = box?.MaxWidth ?? 0;
        var available = double.IsInfinity(availableSize.Width) ? WidthOf(0) + WidthOf(1) + boxMost + WidthOf(3) + (3 * Gap) : availableSize.Width;
        _places = ToolbarRows.Places(available, WidthOf(0), WidthOf(1), box?.MinWidth ?? 0, boxMost, WidthOf(3), Gap);
        if (_places.ButtonsWidth < WidthOf(0))
        {
            Child(0)!.Measure(new Size(_places.ButtonsWidth, double.PositiveInfinity));
        }

        box?.Measure(new Size(_places.BoxWidth, double.PositiveInfinity));
        _rowHeights = new double[_places.Rows];
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            if (PlaceOf(i) is { } place && WidthOf(i) > 0)
            {
                _rowHeights[place.Row] = Math.Max(_rowHeights[place.Row], InternalChildren[i].DesiredSize.Height);
            }
        }

        return new Size(available, _rowHeights.Sum() + (RowGap * (_places.Rows - 1)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            if (PlaceOf(i) is not { } place || WidthOf(i) <= 0)
            {
                // A count left out, or a part that isn't there.
                child.Arrange(default);
                continue;
            }

            var top = _rowHeights.Take(place.Row).Sum() + (RowGap * place.Row);
            var width = i switch
            {
                0 => _places.ButtonsWidth,
                2 => _places.BoxWidth,
                _ => child.DesiredSize.Width,
            };
            child.Arrange(new Rect(place.Left, top, width, _rowHeights[place.Row]));
        }

        return finalSize;
    }

    private ToolbarPlace? PlaceOf(int child) => child switch
    {
        1 => _places.RightButton,
        2 => _places.Box,
        3 => _places.Count,
        _ => new ToolbarPlace(0, 0),
    };

    private UIElement? Child(int at) => at < InternalChildren.Count ? InternalChildren[at] : null;

    private double WidthOf(int child) => Child(child)?.DesiredSize.Width ?? 0;
}
