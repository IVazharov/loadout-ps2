using System.Globalization;
using System.Windows.Data;

namespace Loadout.App.Controls;

/// <summary>Binds a RadioButton, or one of a menu's choices, to one value of an enum, a text or a number, named by the converter parameter.</summary>
public sealed class EnumMatchConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter as string, StringComparison.Ordinal);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is not true || parameter is not string name ? Binding.DoNothing
            : targetType.IsEnum ? Enum.Parse(targetType, name)
            : System.Convert.ChangeType(name, targetType, CultureInfo.InvariantCulture);
}
