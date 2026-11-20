using Microsoft.UI.Xaml;
using XAU.WinUI.Services;

namespace XAU.WinUI;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        SettingsStore.Load();
        EventsTokenService.Current.LoadFromSettings();
        _window = new MainWindow();
        _window.Activate();
    }
}
