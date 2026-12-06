using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using XAU.WinUI.Services;
using XAU.WinUI.ViewModels;

namespace XAU.WinUI.Pages;

public sealed partial class AchievementsPage : Page
{
    public AchievementsViewModel ViewModel => AchievementsViewModel.Instance;

    public AchievementsPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.OnNavigatedTo();

        // Opened from the Games page? Load that title.
        if (ViewModel.TakePendingLoad() is { } titleId)
        {
            TitleIdBox.Text = titleId;
            Picker.ShowGame(GameLibrary.Current.NameOf(titleId) ?? string.Empty);
            await ViewModel.LoadAsync(titleId);
        }
    }

    private async void Picker_GameChosen(object? sender, GameChoice game)
    {
        TitleIdBox.Text = game.TitleId;
        await ViewModel.LoadAsync(game.TitleId);
    }

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadAsync(TitleIdBox.Text);
        var name = GameLibrary.Current.NameOf(ViewModel.TitleId);
        if (name is not null)
            Picker.ShowGame(name);
    }

    private async void TitleIdBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == global::Windows.System.VirtualKey.Enter)
        {
            e.Handled = true;
            await ViewModel.LoadAsync(TitleIdBox.Text);
        }
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AchievementItem item)
            await ViewModel.UnlockAsync(item);
    }

    private async void UnlockAll_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Unlock all achievements?",
            Content = $"This unlocks {ViewModel.LockedCount} achievement(s) in {ViewModel.GameName} on your account. It can't be undone.",
            PrimaryButtonText = "Unlock all",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.UnlockAllAsync();
    }

    private async void Spoof_Click(object sender, RoutedEventArgs e)
    {
        var spoofer = SpooferViewModel.Instance;
        if (spoofer.IsRunning && !spoofer.IsAutoSpoofing)
        {
            ViewModel.ShowNotice("The spoofer is already running. Stop it on the Spoofer page first.", InfoBarSeverity.Warning);
            return;
        }
        // Fire and forget: the spoof loop runs until stopped; its status shows on the Spoofer page.
        _ = spoofer.StartForAsync(ViewModel.TitleId);
        await Task.Yield();
        ViewModel.ShowNotice($"Starting the spoofer for {ViewModel.GameName}. You can see or stop it on the Spoofer page.", InfoBarSeverity.Informational);
    }

    private void SortHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse(tag, out AchievementSortColumn column))
            ViewModel.ToggleSort(column);
    }

    private void Notice_CloseButtonClick(InfoBar sender, object args)
    {
        ViewModel.Notice = string.Empty;
    }

    private async void NoticeAction_Click(object sender, RoutedEventArgs e)
    {
        switch (ViewModel.NoticeAction)
        {
            case NoticeAction.DownloadEventsData:
                await ViewModel.DownloadEventsDataAsync();
                break;
            case NoticeAction.OpenSettings:
                MainWindow.Current?.ShowSettings();
                break;
        }
    }
}
