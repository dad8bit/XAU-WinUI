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
        // Fetch the full catalog in the background so it's ready when the user types.
        _ = TitleDatabase.Current.EnsureUpdatedAsync();
    }

    private async void Box_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
            return;
        await GameLibrary.Current.EnsureLoadedAsync();
        string query = sender.Text;
        sender.ItemsSource = await SuggestionsAsync(query);
    }

    /// <summary>Your played games first, then full-catalog matches you haven't played.</summary>
    private static async Task<List<GameChoice>> SuggestionsAsync(string query)
    {
        var played = GameLibrary.Current.Filter(query);
        var catalog = await Task.Run(() => TitleDatabase.Current.Search(query));
        var seen = played.Select(g => g.TitleId).ToHashSet(StringComparer.Ordinal);
        var merged = new List<GameChoice>(played);
        foreach (var game in catalog)
        {
            if (seen.Add(game.TitleId))
                merged.Add(new GameChoice(game.Title, game.TitleId, FromCatalog: true));
            if (merged.Count >= 20)
                break;
        }
        return merged;
    }

    private void Box_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is GameChoice game)
            sender.Text = game.Name;
    }

    private void Box_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var game = args.ChosenSuggestion as GameChoice
                   ?? GameLibrary.Current.Filter(args.QueryText, 1).FirstOrDefault()
                   ?? TitleDatabase.Current.Search(args.QueryText, 1)
                       .Select(c => new GameChoice(c.Title, c.TitleId, FromCatalog: true))
                       .FirstOrDefault();
        if (game is null)
            return;
        sender.Text = game.Name;
        GameChosen?.Invoke(this, game);
    }
}
