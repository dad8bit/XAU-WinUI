using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using XAU.WinUI.ViewModels;

namespace XAU.WinUI.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel => SettingsViewModel.Instance;

    public SettingsPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.Reload();
    }
}
