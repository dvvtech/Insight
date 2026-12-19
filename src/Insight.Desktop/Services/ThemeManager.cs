using System.Windows;
using Insight.Desktop.Models;

namespace Insight.Desktop.Services;

public static class ThemeManager
{
    public static void Apply(AppTheme theme)
    {
        var app = Application.Current;
        if (app == null)
            return;

        var themeName = theme == AppTheme.Light ? "LightTheme.xaml" : "DarkTheme.xaml";
        var dictionary = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Insight.Desktop;component/Themes/{themeName}", UriKind.Absolute)
        };

        var merged = app.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d =>
            d.Source != null &&
            d.Source.OriginalString.Contains("Theme.xaml", StringComparison.OrdinalIgnoreCase));

        if (existing != null)
            merged[merged.IndexOf(existing)] = dictionary;
        else
            merged.Insert(0, dictionary);
    }
}
