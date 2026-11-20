using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using XAU.WinUI.ViewModels;

namespace XAU.WinUI.Pages;

public sealed partial class StatsPage : Page
{
    public StatsViewModel ViewModel => StatsViewModel.Instance;

    public StatsPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.EnsureLoadedAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private void Notice_CloseButtonClick(InfoBar sender, object args) => ViewModel.Notice = string.Empty;
}
