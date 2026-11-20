using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using XAU.WinUI.ViewModels;

namespace XAU.WinUI.Pages;

public sealed partial class GamesPage : Page
{
    public GamesViewModel ViewModel => GamesViewModel.Instance;

    public GamesPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.EnsureLoadedAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await ViewModel.RefreshAsync();

    private void Games_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is GameTile tile)
            OpenAchievements(tile);
    }

    private void OpenAchievements_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is GameTile tile)
            OpenAchievements(tile);
    }

    private static void OpenAchievements(GameTile tile)
    {
        AchievementsViewModel.Instance.RequestLoad(tile.TitleId);
        MainWindow.Current?.ShowAchievements();
    }

    private void CopyTitleId_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GameTile tile)
            return;
        var data = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
        data.SetText(tile.TitleId);
        global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
    }

    private void Notice_CloseButtonClick(InfoBar sender, object args) => ViewModel.Notice = string.Empty;
}
