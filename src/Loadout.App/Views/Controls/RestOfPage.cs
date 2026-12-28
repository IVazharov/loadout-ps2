using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Loadout.App.Controls;

/// <summary>
/// What stands under a page's status, in <see cref="RestRows"/>: as high as the page has room, and scrolled where that is too little for it all,
/// which only the smallest window makes it, so nothing stands outside the window. The last of the rows, a list that scrolls itself, takes what
/// the others leave. The wheel at that list's end goes on to the page.
/// </summary>
public sealed class RestOfPage : ScrollViewer
{
    public RestOfPage()
    {
        Focusable = false;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Content is RestRows rows)
        {
            rows.Room = constraint.Height;
        }

        return base.MeasureOverride(constraint);
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPreviewMouseWheel(e);
        if (e.Handled || ScrollableHeight <= 0 || Under(e.OriginalSource as DependencyObject) is not { } list)
        {
            return;
        }

        var atEnd = e.Delta > 0 ? list.VerticalOffset <= 0 : list.VerticalOffset >= list.ScrollableHeight;
        if (atEnd)
        {
            e.Handled = true;
            if (e.Delta > 0)
            {
                ScrollInfo.MouseWheelUp();
            }
            else
            {
                ScrollInfo.MouseWheelDown();
            }
        }
    }

    // What scrolls by itself under the mouse; null where only the page does.
    private ScrollViewer? Under(DependencyObject? at)
    {
        while (at is not null && at != this)
        {
            if (at is ScrollViewer inner)
            {
                return inner;
            }

            at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        }

        return null;
    }
}

/// <summary>
/// The rows of a <see cref="RestOfPage"/>: each at its own height, the last with what they leave of <see cref="Room"/>, but never less than
/// <see cref="LeastLast"/> beside its margin.
/// </summary>
public sealed class RestRows : Panel
{
    private double _room = double.PositiveInfinity;

    public RestRows() => AddHandler(RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(OnRequestBringIntoView));

    /// <summary>The least height of the last row, such as a table's heading and two of its rows.</summary>
    public double LeastLast { get; set; } = 100;

    /// <summary>The height the page has for all of them.</summary>
    internal double Room
    {
        get => _room;
        set
        {
            if (_room != value)
            {
                _room = value;
                InvalidateMeasure();
            }
        }
    }

    /// <summary>Whether a mouse button is down, so what asks to be seen was clicked; the tests say it.</summary>
    internal Func<bool> MouseIsDown { get; set; } = () => Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed;

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0.0;
        var width = 0.0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            var last = i == InternalChildren.Count - 1;
            child.Measure(new Size(availableSize.Width, last ? Math.Max(Least(child), _room - height) : double.PositiveInfinity));
            height += last && double.IsFinite(_room) ? Math.Max(Least(child), _room - height) : child.DesiredSize.Height;
            width = Math.Max(width, child.DesiredSize.Width);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0.0;
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            var height = i == InternalChildren.Count - 1 ? Math.Max(0, finalSize.Height - top) : child.DesiredSize.Height;
            child.Arrange(new Rect(0, top, finalSize.Width, height));
            top += height;
        }

        return finalSize;
    }

    // A row half in sight that is clicked would scroll the page under the mouse; the keyboard's row does come into sight.
    private void OnRequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (MouseIsDown())
        {
            e.Handled = true;
        }
    }

    private double Least(UIElement last) => LeastLast + (last is FrameworkElement { Margin: var margin } ? margin.Top + margin.Bottom : 0);
}
