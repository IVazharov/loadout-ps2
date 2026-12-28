using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Loadout.Files;

namespace Loadout.App.Controls;

/// <summary>
/// A folder's path above the Files tab's list: a link for each part but the last, the folder shown, with "›" between them. Where they don't
/// all fit, the first ones give way to "… ›" (Core's <see cref="CrumbsShown"/>), and a last part too long alone is cut; the whole path is
/// its tooltip. One Tab stop, with Left and Right inside it. The names are plain text, whose underscores are no access key's mark.
/// </summary>
public sealed class CrumbBar : Panel
{
    public static readonly DependencyProperty CrumbsProperty = DependencyProperty.Register(
        nameof(Crumbs), typeof(IReadOnlyList<FolderCrumb>), typeof(CrumbBar), new FrameworkPropertyMetadata(null, (d, _) => ((CrumbBar)d).Make()));

    private const string Mark = "  ›  ";

    private int _from;

    public CrumbBar()
    {
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
    }

    /// <summary>A part of the path was clicked, or chosen by Enter or Space.</summary>
    public event EventHandler<FolderCrumb>? Chosen;

    public IReadOnlyList<FolderCrumb>? Crumbs
    {
        get => (IReadOnlyList<FolderCrumb>?)GetValue(CrumbsProperty);
        set => SetValue(CrumbsProperty, value);
    }

    // The parts, each a child, and the one before them all, "…". A part has its mark in it, but the last.
    private void Make()
    {
        InternalChildren.Clear();
        var crumbs = Crumbs ?? [];
        ToolTip = crumbs.Count < 2 ? null : string.Join(Mark, crumbs.Select(crumb => crumb.Label));
        InternalChildren.Add(Text("…" + Mark, "AppMuted"));
        foreach (var crumb in crumbs)
        {
            if (crumb.IsLast)
            {
                var last = Text(crumb.Label, "AppText");
                last.TextTrimming = TextTrimming.CharacterEllipsis;
                InternalChildren.Add(last);
                continue;
            }

            var link = new Button { Content = new TextBlock { Text = crumb.Label }, VerticalAlignment = VerticalAlignment.Center };
            link.SetResourceReference(StyleProperty, "HeadingLink");
            AutomationProperties.SetName(link, crumb.Label);
            link.Click += (_, _) => Chosen?.Invoke(this, crumb);
            var mark = Text(Mark, "AppMuted");
            InternalChildren.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { link, mark } });
        }
    }

    private static TextBlock Text(string text, string brush)
    {
        var block = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        block.SetResourceReference(StyleProperty, "Text.Cell");
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var endless = new Size(double.PositiveInfinity, double.PositiveInfinity);
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(endless);
        }

        if (InternalChildren.Count < 2)
        {
            return default;
        }

        var widths = Parts().Select(part => part.DesiredSize.Width).ToList();
        var ellipsis = InternalChildren[0].DesiredSize.Width;
        _from = CrumbsShown.From(widths, ellipsis, availableSize.Width);
        var before = (_from == 0 ? 0 : ellipsis) + widths.Skip(_from).SkipLast(1).Sum();
        InternalChildren[^1].Measure(new Size(Math.Max(0, availableSize.Width - before), double.PositiveInfinity));
        return new Size(before + InternalChildren[^1].DesiredSize.Width, InternalChildren.Cast<UIElement>().Max(child => child.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count < 2)
        {
            return finalSize;
        }

        var left = 0.0;
        Put(InternalChildren[0], _from > 0);
        var at = 0;
        foreach (var part in Parts())
        {
            var shown = at++ >= _from;
            if (part is StackPanel { Children: [Button link, ..] })
            {
                // One that gave way takes no keyboard either.
                link.Focusable = shown;
            }

            Put(part, shown);
        }

        return finalSize;

        void Put(UIElement child, bool shown)
        {
            var width = shown ? Math.Min(child.DesiredSize.Width, Math.Max(0, finalSize.Width - left)) : 0;
            child.Arrange(new Rect(left, 0, width, shown ? finalSize.Height : 0));
            left += width;
        }
    }

    private IEnumerable<UIElement> Parts() => InternalChildren.Cast<UIElement>().Skip(1);
}
