using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Daemonic.App.Services;
using Daemonic.App.ViewModels;
using Daemonic.App.Views;

namespace Daemonic.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            AppLog.Initialize();
            SettingsStore settings = new();
            AccentPresets.Apply(settings.Settings);
            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel(new FavoritesStore(), settings),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
