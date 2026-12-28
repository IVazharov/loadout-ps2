using System.Windows;
using System.Windows.Controls;

namespace Loadout.App.Controls;

/// <summary>Shows the first of its children that fits the width it has, and the last where none does: a text and the shorter form it has.</summary>
public sealed class FirstThatFits : Panel
{
    private int _shown;

    protected override Size MeasureOverride(Size availableSize)
    {
        _shown = Math.Max(0, InternalChildren.Count - 1);
        for (var i = InternalChildren.Count - 1; i >= 0; i--)
        {
            InternalChildren[i].Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (InternalChildren[i].DesiredSize.Width <= availableSize.Width)
            {
                _shown = i;
            }
        }

        if (InternalChildren.Count == 0)
        {
            return default;
        }

        InternalChildren[_shown].Measure(availableSize);
        return InternalChildren[_shown].DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < InternalChildren.Count; i++)
        {
            InternalChildren[i].Arrange(i == _shown ? new Rect(finalSize) : default);
        }

        return finalSize;
    }
}
