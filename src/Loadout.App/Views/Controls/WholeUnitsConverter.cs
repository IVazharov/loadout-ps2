using System.Globalization;
using System.Windows.Data;
using Loadout.Core;

namespace Loadout.App.Controls;

/// <summary>Shows a text with each number and its unit on one line (<see cref="UserFacingText.KeepUnitsWhole"/>), as a status' detail that wraps.</summary>
public sealed class WholeUnitsConverter : IValueConverter
{
    /// <summary>
    /// The longest last word, its full stop counted, that never stands alone on the last line (<see cref="UserFacingText.NoLoneLastWord"/>); 0 where it may.
    /// </summary>
    public int LongestLoneWord { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string text ? UserFacingText.NoLoneLastWord(UserFacingText.KeepUnitsWhole(text), LongestLoneWord) : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
