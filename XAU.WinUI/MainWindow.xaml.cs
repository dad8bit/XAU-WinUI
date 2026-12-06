using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using XAU.WinUI.Pages;
using XAU.WinUI.ViewModels;

namespace XAU.WinUI;

public sealed partial class MainWindow : Window
{
    // Intentionally hides Window.Current (always null in WinUI 3 desktop apps).
    public static new MainWindow? Current { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        Current = this;

        // Give the OAuth WebView2 login window a UI thread to run on.
        XboxAuthNet.PlatformManager.UiDispatcher = DispatcherQueue;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icon))
            AppWindow.SetIcon(icon);
        SizeAndCenter();

        Closed += (_, _) => SpooferViewModel.Instance.StopOnExit();

        Nav.SelectedItem = Nav.MenuItems[0];
    }

    // Starting size in DIPs (scaled by the monitor's DPI), capped to a share of the work area.
    private const double PreferredWidth = 1500, PreferredHeight = 960, MaxScreenShare = 0.9;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>
    /// AppWindow sizes are physical pixels, so a fixed size looks tiny on high-DPI screens.
    /// Scale the preferred size by the window's DPI, keep it within 90% of the monitor's
    /// work area, and center it there.
    /// </summary>
    private void SizeAndCenter()
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        uint dpi = GetDpiForWindow(hwnd);
        double scale = dpi > 0 ? dpi / 96.0 : 1.0;

        var work = Microsoft.UI.Windowing.DisplayArea
            .GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest)
            .WorkArea;

        int width = (int)Math.Min(PreferredWidth * scale, work.Width * MaxScreenShare);
        int height = (int)Math.Min(PreferredHeight * scale, work.Height * MaxScreenShare);

        AppWindow.MoveAndResize(new global::Windows.Graphics.RectInt32(
            work.X + (work.Width - width) / 2,
            work.Y + (work.Height - height) / 2,
            width,
            height));
    }

    /// <summary>Switches to the Settings page, keeping the navigation selection in sync.</summary>
    public void ShowSettings() => Nav.SelectedItem = Nav.SettingsItem;

    /// <summary>Switches to the Achievements page, keeping the navigation selection in sync.</summary>
    public void ShowAchievements() => SelectNav("achievements");

    private void SelectNav(string tag)
    {
        foreach (var item in Nav.MenuItems.OfType<NavigationViewItem>())
        {
            if (item.Tag as string == tag)
            {
                Nav.SelectedItem = item;
                return;
            }
        }
    }

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var tag = args.IsSettingsSelected ? "settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string;
        Type page = tag switch
        {
            "games" => typeof(GamesPage),
            "achievements" => typeof(AchievementsPage),
            "spoofer" => typeof(SpooferPage),
            "stats" => typeof(StatsPage),
            "info" => typeof(InfoPage),
            "debug" => typeof(DebugPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(HomePage),
        };
        if (ContentFrame.CurrentSourcePageType != page)
            ContentFrame.Navigate(page);
    }
}
