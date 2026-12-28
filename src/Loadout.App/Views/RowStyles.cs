using System.Windows;
using System.Windows.Controls;

namespace Loadout.App;

/// <summary>The rows of a list with headings among them (<see cref="IRowHeading"/>): a heading takes the heading's look, a card or place the row's.</summary>
public sealed class RowStyles : StyleSelector
{
    /// <summary>The style of a heading's row.</summary>
    public Style? Heading { get; set; }

    /// <summary>The style of any other row.</summary>
    public Style? Row { get; set; }

    public override Style? SelectStyle(object item, DependencyObject container) => item is IRowHeading ? Heading : Row;
}
