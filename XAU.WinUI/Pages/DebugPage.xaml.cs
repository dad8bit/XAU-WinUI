using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using XAU.WinUI.ViewModels;

namespace XAU.WinUI.Pages;

public sealed partial class DebugPage : Page
{
    public DebugViewModel ViewModel => DebugViewModel.Instance;

    public DebugPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel.Refresh();
    }
}
