using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using XAU.WinUI.Services;

namespace XAU.WinUI.Controls;

/// <summary>Search box over the signed-in account's played games.</summary>
public sealed partial class GamePicker : UserControl
{
    public GamePicker()
    {
        InitializeComponent();
    }

    /// <summary>Raised when the user picks a game from the suggestions.</summary>
    public event EventHandler<GameChoice>? GameChosen;

    public string Header
    {
        get => Box.Header as string ?? string.Empty;
        set => Box.Header = value;
    }

    /// <summary>Shows a game's name in the box without raising <see cref="GameChosen"/>.</summary>
    public void ShowGame(string name) => Box.Text = name;

    private async void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        await GameLibrary.Current.EnsureLoadedAsync();
    }

    private async void Box_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            return;
        await GameLibrary.Current.EnsureLoadedAsync();
        sender.ItemsSource = GameLibrary.Current.Filter(sender.Text);
    }

    private void Box_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is GameChoice game)
            sender.Text = game.Name;
    }

    private void Box_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var game = args.ChosenSuggestion as GameChoice
                   ?? GameLibrary.Current.Filter(args.QueryText, 1).FirstOrDefault();
        if (game is null)
            return;
        sender.Text = game.Name;
        GameChosen?.Invoke(this, game);
    }
}
