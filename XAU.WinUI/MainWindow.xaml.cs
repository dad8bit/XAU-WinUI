using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using XAU.WinUI.Pages;
using XAU.WinUI.Services;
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
        if (!RestorePlacement())
            SizeAndCenter();
        AppWindow.Changed += AppWindow_Changed;

        Closed += (_, _) =>
        {
            SavePlacement();
            SpooferViewModel.Instance.StopOnExit();
        };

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

        var work = DisplayArea
            .GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest)
            .WorkArea;

        int width = (int)Math.Min(PreferredWidth * scale, work.Width * MaxScreenShare);
        int height = (int)Math.Min(PreferredHeight * scale, work.Height * MaxScreenShare);

        AppWindow.MoveAndResize(new global::Windows.Graphics.RectInt32(
            work.X + (work.Width - width) / 2,
            work.Y + (work.Height - height) / 2,
            width,
            height));
    }

    // Last bounds while the window was neither maximized nor minimized, so a maximized
    // window still remembers the size to restore to.
    private global::Windows.Graphics.RectInt32 _normalBounds;

    private OverlappedPresenter? Presenter => AppWindow.Presenter as OverlappedPresenter;

    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if ((args.DidPositionChange || args.DidSizeChange)
            && Presenter?.State == OverlappedPresenterState.Restored)
            _normalBounds = new(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height);
    }

    private void SavePlacement()
    {
        if (Presenter?.State == OverlappedPresenterState.Restored)
            _normalBounds = new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        if (_normalBounds.Width <= 0 || _normalBounds.Height <= 0)
            return;
        WindowPlacementStore.Save(new WindowPlacement(
            _normalBounds.X, _normalBounds.Y, _normalBounds.Width, _normalBounds.Height,
            Presenter?.State == OverlappedPresenterState.Maximized));
    }

    /// <summary>
    /// Puts the window back where it was last closed. Returns false (use the default size)
    /// when nothing is saved or the saved spot is no longer on any monitor, e.g. a
    /// disconnected second screen.
    /// </summary>
    private bool RestorePlacement()
    {
        if (WindowPlacementStore.Load() is not { } p)
            return false;

        var saved = new global::Windows.Graphics.RectInt32(p.X, p.Y, p.Width, p.Height);
        var work = DisplayArea.GetFromRect(saved, DisplayAreaFallback.None)?.WorkArea;
        if (work is not { } w)
            return false;

        // Keep the title bar reachable: at least 100x50 px of the window must be on screen,
        // and it can't be bigger than the monitor it lands on.
        int width = Math.Min(p.Width, w.Width);
        int height = Math.Min(p.Height, w.Height);
        int x = Math.Clamp(p.X, w.X - width + 100, w.X + w.Width - 100);
        int y = Math.Clamp(p.Y, w.Y, w.Y + w.Height - 50);

        _normalBounds = new(x, y, width, height);
        AppWindow.MoveAndResize(_normalBounds);
        if (p.IsMaximized)
            Presenter?.Maximize();
        return true;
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
