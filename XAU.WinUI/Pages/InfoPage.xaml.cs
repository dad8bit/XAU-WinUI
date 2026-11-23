using Microsoft.UI.Xaml.Controls;

namespace XAU.WinUI.Pages;

public sealed partial class InfoPage : Page
{
    public string Version => typeof(InfoPage).Assembly.GetName().Version?.ToString(3) ?? "?";

    public InfoPage()
    {
        InitializeComponent();
    }
}
