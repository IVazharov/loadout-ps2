using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Loadout.App.Controls;

/// <summary>Texts off the tree that take the room the ones shown take, to tell what fits before it is shown. Everything a text's width goes by is the
/// shown one's: its type and its figures, the way it is drawn (the window's, Display, puts each letter on whole pixels) and the scaling of the window it
/// is in. With one of them left out a line can be judged to fit that is a pixel too long and loses its end, most often at 100 %.</summary>
internal static class TextProbe
{
    private static readonly DependencyProperty[] Looks =
    [
        TextElement.FontFamilyProperty, TextElement.FontSizeProperty, TextElement.FontStretchProperty, TextElement.FontStyleProperty, TextElement.FontWeightProperty,
        Block.LineHeightProperty, Block.LineStackingStrategyProperty, Typography.NumeralAlignmentProperty, TextOptions.TextFormattingModeProperty,
    ];

    /// <summary>One that measures as <paramref name="shown"/> draws its text.</summary>
    public static TextBlock Like(FrameworkElement shown)
    {
        var probe = new TextBlock();
        foreach (var look in Looks)
        {
            probe.SetValue(look, shown.GetValue(look));
        }

        return At(probe, shown);
    }

    /// <summary>One that measures as a text of <paramref name="style"/> is drawn somewhere in <paramref name="place"/>, from which it has what the style leaves
    /// open.</summary>
    public static TextBlock In(FrameworkElement place, Style? style)
    {
        var probe = new TextBlock { Style = style };
        foreach (var look in Looks)
        {
            if (DependencyPropertyHelper.GetValueSource(probe, look).BaseValueSource == BaseValueSource.Default)
            {
                probe.SetValue(look, place.GetValue(look));
            }
        }

        return At(probe, place);
    }

    /// <summary>The width of <paramref name="text"/> on one line.</summary>
    public static double WidthOf(this TextBlock probe, string text)
    {
        (probe.Text, probe.TextWrapping) = (text, TextWrapping.NoWrap);
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return probe.DesiredSize.Width;
    }

    /// <summary>The lines <paramref name="text"/> takes in that width; the probe's type has a line height.</summary>
    public static int LinesOf(this TextBlock probe, string text, double width)
    {
        (probe.Text, probe.TextWrapping) = (text, TextWrapping.Wrap);
        probe.Measure(new Size(width, double.PositiveInfinity));
        return (int)Math.Round(probe.DesiredSize.Height / probe.LineHeight);
    }

    private static TextBlock At(TextBlock probe, Visual shown)
    {
        VisualTreeHelper.SetRootDpi(probe, VisualTreeHelper.GetDpi(shown));
        return probe;
    }
}
