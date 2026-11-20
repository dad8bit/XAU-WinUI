using Microsoft.UI.Xaml.Controls;
using XAU.WinUI.Services;

namespace XAU.WinUI.Pages;

public sealed partial class HomePage : Page
{
    public Session ViewModel => Session.Current;

    public HomePage()
    {
        InitializeComponent();
    }
}
