using Microsoft.UI.Xaml.Controls;
using XAU.WinUI.Services;
using XAU.WinUI.ViewModels;

namespace XAU.WinUI.Pages;

public sealed partial class SpooferPage : Page
{
    public SpooferViewModel ViewModel => SpooferViewModel.Instance;

    public Session Session => Session.Current;

    public SpooferPage()
    {
        InitializeComponent();
    }

    private void Picker_GameChosen(object? sender, GameChoice game)
    {
        ViewModel.TitleIdInput = game.TitleId;
    }

    private void ErrorBar_CloseButtonClick(InfoBar sender, object args)
    {
        ViewModel.ErrorMessage = string.Empty;
    }
}
