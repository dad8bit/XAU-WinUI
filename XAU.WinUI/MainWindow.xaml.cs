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

        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "cirno.ico");
        if (File.Exists(icon))
            AppWindow.SetIcon(icon);
        AppWindow.Resize(new global::Windows.Graphics.SizeInt32(1200, 800));

        Closed += (_, _) => SpooferViewModel.Instance.StopOnExit();

        Nav.SelectedItem = Nav.MenuItems[0];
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
