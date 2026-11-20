using Microsoft.UI.Xaml;
using XAU.Util.Logging;
using XAU.WinUI.Services;

namespace XAU.WinUI;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            DiagLog.Write($"[WINUI] UNHANDLED: {e.Exception.GetType().FullName}: {e.Message}\n{e.Exception}");
            try
            {
                var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "XAU", "logs", "winui_crash.log");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.AppendAllText(path, $"[{DateTime.Now:HH:mm:ss}] {e.Exception}\n\n");
            }
            catch
            {
                // Last-ditch logging must never throw.
            }
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        SettingsStore.Load();
        EventsTokenService.Current.LoadFromSettings();
        _window = new MainWindow();
        _window.Activate();
    }
}
