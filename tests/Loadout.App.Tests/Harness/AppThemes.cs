using System.Windows;

namespace Loadout.App;

/// <summary>The app's own styles for as long as a test measures real controls, which the tests' application doesn't have otherwise.</summary>
internal sealed class AppThemes : IDisposable
{
    public AppThemes(string colours = "Dark")
    {
        foreach (var theme in (colours + "|Type|Shapes|Controls").Split('|'))
        {
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/LoadoutPS2;component/Themes/" + theme + ".xaml") });
        }
    }

    public void Dispose() => Application.Current.Resources.MergedDictionaries.Clear();
}
