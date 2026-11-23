using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using XAU.WinUI.Services;

namespace XAU.WinUI.Pages;

public sealed partial class HomePage : Page
{
    public Session ViewModel => Session.Current;

    public HomePage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // The Microsoft-account button appears only when OAuth sign-in is enabled in Settings.
        MicrosoftSignInButton.Visibility =
            SettingsStore.Settings.OAuthLogin ? Visibility.Visible : Visibility.Collapsed;
    }
}
