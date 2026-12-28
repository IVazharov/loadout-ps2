using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Loadout.App.Controls;

/// <summary>
/// A group of segments (RadioButtons with the Segment style, the children of a panel): with <c>Segments.Arrows</c> set,
/// the arrow keys choose the next or previous one, as Windows' own radio groups do, with no wrap. A segment that can't be
/// chosen (disabled, as an Off that would leave no way to start Loadout Bay, or hidden) is passed over. Tab reaches the
/// group at its chosen segment, as a radio group: only that one is a tab stop (with none chosen that can be, the first
/// that can be), and the others stay reachable by the arrow keys and the mouse.
/// </summary>
public static class Segments
{
    public static readonly DependencyProperty ArrowsProperty = DependencyProperty.RegisterAttached(
        "Arrows",
        typeof(bool),
        typeof(Segments),
        new PropertyMetadata(false, OnArrowsChanged));

    public static bool GetArrows(Panel panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        return (bool)panel.GetValue(ArrowsProperty);
    }

    public static void SetArrows(Panel panel, bool value)
    {
        ArgumentNullException.ThrowIfNull(panel);
        panel.SetValue(ArrowsProperty, value);
    }

    private static void OnArrowsChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not Panel panel)
        {
            return;
        }

        panel.PreviewKeyDown -= OnPreviewKeyDown;
        panel.Loaded -= OnLoaded;
        if (e.NewValue is true)
        {
            panel.PreviewKeyDown += OnPreviewKeyDown;
            panel.Loaded += OnLoaded;
            Watch(panel);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => Watch((Panel)sender);

    // Each segment's choice, and whether it can be chosen, moves the tab stop.
    private static void Watch(Panel panel)
    {
        foreach (var segment in panel.Children.OfType<RadioButton>())
        {
            segment.Checked -= OnSegmentChanged;
            segment.Unchecked -= OnSegmentChanged;
            segment.IsEnabledChanged -= OnSegmentStateChanged;
            segment.IsVisibleChanged -= OnSegmentStateChanged;
            segment.Checked += OnSegmentChanged;
            segment.Unchecked += OnSegmentChanged;
            segment.IsEnabledChanged += OnSegmentStateChanged;
            segment.IsVisibleChanged += OnSegmentStateChanged;
        }

        TabStops(panel);
    }

    private static void OnSegmentChanged(object sender, RoutedEventArgs e) => TabStopsOf(sender);

    private static void OnSegmentStateChanged(object sender, DependencyPropertyChangedEventArgs e) => TabStopsOf(sender);

    private static void TabStopsOf(object segment)
    {
        if (segment is FrameworkElement { Parent: Panel panel } && GetArrows(panel))
        {
            TabStops(panel);
        }
    }

    // The chosen segment the one tab stop; with none chosen that can be, the first that can be; with none that can be,
    // all of them, as the group is off then.
    private static void TabStops(Panel panel)
    {
        var segments = panel.Children.OfType<RadioButton>().ToList();
        var stop = segments.Find(segment => segment.IsChecked == true && CanChoose(segment)) ?? segments.Find(CanChoose);
        foreach (var segment in segments)
        {
            segment.IsTabStop = stop is null || ReferenceEquals(segment, stop);
        }
    }

    private static bool CanChoose(RadioButton segment) => segment.IsEnabled && segment.Visibility == Visibility.Visible;

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var step = e.Key switch
        {
            Key.Left or Key.Up => -1,
            Key.Right or Key.Down => 1,
            _ => 0,
        };
        var segments = ((Panel)sender).Children.OfType<RadioButton>().ToList();
        var index = segments.FindIndex(segment => segment.IsKeyboardFocused);
        if (step == 0 || index < 0)
        {
            return;
        }

        e.Handled = true;
        for (var next = index + step; next >= 0 && next < segments.Count; next += step)
        {
            if (segments[next] is { IsEnabled: true, IsVisible: true } segment)
            {
                segment.IsChecked = true;
                segment.Focus();
                return;
            }
        }
    }
}
