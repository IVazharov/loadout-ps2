using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Loadout.Core;

namespace Loadout.App.Controls;

/// <summary>
/// Lays its children out top to bottom by <see cref="ListThenRest.Heights"/>: the first, a list, at the height of its
/// rows, <see cref="ListMinHeight"/> at least while the second still fits under it, and at most what the others leave
/// free, where it scrolls; the second right under it at its own height; the others with what is left, each none when
/// that is less than its <see cref="GetLeastHeight">least height</see>, so no sliver of it shows, and Tab doesn't go
/// into it. What stays free is left at the bottom, so what follows the list sits right under its last row and doesn't
/// move when something below it grows or shrinks.
/// <para>
/// Each child is measured at the height it is laid out at, never more, so a list's scroll viewer sees what is visible
/// and each of its rows can be scrolled to. That is why the floor is the panel's and not the list's MinHeight: WPF lays
/// an element out at its MinHeight even in less room, clipped, and its scroll viewer would then think more is visible
/// than is.
/// </para>
/// </summary>
public sealed class ListThenRestPanel : Panel
{
    public static readonly DependencyProperty ListMinHeightProperty = DependencyProperty.Register(
        nameof(ListMinHeight), typeof(double), typeof(ListThenRestPanel), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty LeastHeightProperty = DependencyProperty.RegisterAttached(
        "LeastHeight", typeof(double), typeof(ListThenRestPanel), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    // What the last measure found: the list's height up to the most it could get, and each other child's height.
    private double _list;
    private ListPart[] _parts = [];

    /// <summary>The first child's height while the second fits under it, however few rows it has.</summary>
    public double ListMinHeight
    {
        get => (double)GetValue(ListMinHeightProperty);
        set => SetValue(ListMinHeightProperty, value);
    }

    /// <summary>The least height worth showing of a child after the second (its label and one row); given less, it gets none.</summary>
    public static double GetLeastHeight(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (double)element.GetValue(LeastHeightProperty);
    }

    public static void SetLeastHeight(UIElement element, double value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(LeastHeightProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = InternalChildren;
        if (children.Count == 0)
        {
            _parts = [];
            return default;
        }

        var width = 0.0;
        _parts = new ListPart[children.Count - 1];
        for (var i = 1; i < children.Count; i++)
        {
            var child = children[i];
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            _parts[i - 1] = new ListPart(child.DesiredSize.Height, GetLeastHeight(child));
            width = Math.Max(width, child.DesiredSize.Width);
        }

        // The list is measured in the most it could get, so it asks for the height of its rows up to that.
        var first = children[0];
        first.Measure(new Size(availableSize.Width, ListThenRest.Heights(availableSize.Height, double.PositiveInfinity, ListMinHeight, _parts)[0]));
        _list = first.DesiredSize.Height;
        width = Math.Max(width, first.DesiredSize.Width);

        // Then every child in the height it gets, so none is laid out taller than that.
        var heights = ListThenRest.Heights(availableSize.Height, _list, ListMinHeight, _parts);
        for (var i = 0; i < children.Count; i++)
        {
            children[i].Measure(new Size(availableSize.Width, heights[i]));
        }

        return new Size(width, heights.Sum());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren;
        if (children.Count == 0)
        {
            return finalSize;
        }

        var heights = ListThenRest.Heights(finalSize.Height, _list, ListMinHeight, _parts);
        var top = 0.0;
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (i > 0)
            {
                // A child given no room isn't seen, so Tab doesn't go into it either.
                var mode = _parts[i - 1].Height > 0 && heights[i] <= 0 ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue;
                if (!Equals(child.GetValue(KeyboardNavigation.TabNavigationProperty), mode))
                {
                    child.SetCurrentValue(KeyboardNavigation.TabNavigationProperty, mode);
                }
            }

            child.Arrange(new Rect(0, top, finalSize.Width, heights[i]));
            top += heights[i];
        }

        return finalSize;
    }
}
