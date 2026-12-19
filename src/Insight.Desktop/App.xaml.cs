using System.Windows;
using Insight.Desktop.Services;

namespace Insight.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        var settings = new SettingsService().Load();
        ThemeManager.Apply(settings.Theme);
        base.OnStartup(e);
    }
}
