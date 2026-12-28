using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Loadout.App.Controls;

/// <summary>A line in AppAccent round the row or list that a drop would go to, over it, so nothing moves as it comes and goes.</summary>
public sealed class DropOutline : Adorner
{
    private const double Thickness = 2;

    /// <summary>The line's brush, the theme's.</summary>
    public static readonly DependencyProperty LineProperty = DependencyProperty.Register(
        nameof(Line), typeof(Brush), typeof(DropOutline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private DropOutline(UIElement around)
        : base(around)
    {
        IsHitTestVisible = false;
        SetResourceReference(LineProperty, "AppAccent");
    }

    public Brush? Line
    {
        get => (Brush?)GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    /// <summary>Moves the line from <paramref name="shown"/>, null for none, to <paramref name="around"/>, null for none; gives the one shown now.</summary>
    public static DropOutline? Show(DropOutline? shown, UIElement? around)
    {
        if (ReferenceEquals(shown?.AdornedElement, around))
        {
            return shown;
        }

        if (shown is not null)
        {
            (VisualTreeHelper.GetParent(shown) as AdornerLayer)?.Remove(shown);
        }

        if (around is null || AdornerLayer.GetAdornerLayer(around) is not { } layer)
        {
            return null;
        }

        var line = new DropOutline(around);
        layer.Add(line);
        return line;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var size = AdornedElement.RenderSize;
        if (Line is { } line && size.Width > Thickness && size.Height > Thickness)
        {
            drawingContext.DrawRectangle(null, new Pen(line, Thickness), new Rect(Thickness / 2, Thickness / 2, size.Width - Thickness, size.Height - Thickness));
        }
    }
}
