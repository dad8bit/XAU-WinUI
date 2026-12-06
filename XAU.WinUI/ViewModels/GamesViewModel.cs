using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using XAU.Util.Logging;
using XAU.WinUI.Services;

namespace XAU.WinUI.ViewModels;

/// <summary>One game tile in the Games grid.</summary>
public sealed class GameTile
{
    public required string TitleId { get; init; }
    public required string Name { get; init; }

    /// <summary>Box art URL, or null when the title has none (a glyph placeholder is shown instead).</summary>
    public Uri? Image { get; init; }

    public Microsoft.UI.Xaml.Visibility ImageVisibility =>
        Image is null ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;

    public Microsoft.UI.Xaml.Visibility PlaceholderVisibility =>
        Image is null ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    public string GamerscoreText { get; init; } = string.Empty;
    public string AchievementsText { get; init; } = string.Empty;
    public string ProgressText { get; init; } = string.Empty;
    public double Progress { get; init; }
    public bool IsComplete => Progress >= 100;

    /// <summary>Raw device strings from the title (XboxSeries, XboxOne, PC, Xbox360, Win32, ...).</summary>
    public IReadOnlySet<string> Devices { get; init; } = new HashSet<string>();

    public bool Matches(string query) =>
        string.IsNullOrWhiteSpace(query)
        || Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || TitleId.StartsWith(query, StringComparison.Ordinal);

    /// <summary>Whether this title falls under a filter bucket, matching the WPF device checks.</summary>
    public bool InCategory(GamesFilter filter) => filter switch
    {
        GamesFilter.All => true,
        GamesFilter.XboxOneSeries => Devices.Contains("XboxSeries") || Devices.Contains("XboxOne"),
        GamesFilter.Pc => Devices.Contains("PC"),
        GamesFilter.Xbox360 => Devices.Contains("Xbox360"),
        GamesFilter.Win32 => Devices.Contains("Win32"),
        GamesFilter.Incomplete => !IsComplete,
        _ => false,
    };
}

public enum GamesFilter
{
    All,
    XboxOneSeries,
    Pc,
    Xbox360,
    Win32,
    Incomplete,
}

/// <summary>
/// Port of the WPF Games page: the signed-in account's played titles as a grid, with search
/// and a platform/incomplete filter, opening a game in the Achievements page. The title list
/// is fetched once and shared with the game pickers through <see cref="GameLibrary"/>. Unlike
/// WPF this doesn't page the results by hand; the GridView virtualizes them.
/// </summary>
public sealed partial class GamesViewModel : ObservableObject
{
    public static GamesViewModel Instance { get; } = new();

    private readonly List<GameTile> _all = new();
    private readonly DispatcherQueue? _dispatcher = DispatcherQueue.GetForCurrentThread();
    private string _loadedForXuid = string.Empty;

    private GamesViewModel()
    {
        GameLibrary.Current.Changed += (_, _) => _dispatcher?.TryEnqueue(OnLibraryChanged);
    }

    private static Session Session => Session.Current;

    public ObservableCollection<GameTile> Visible { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int FilterIndex { get; set; }

    [ObservableProperty]
    public partial string CountText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; set; } = string.Empty;

    [ObservableProperty]
    public partial InfoBarSeverity NoticeSeverity { get; set; } = InfoBarSeverity.Informational;

    public bool IsIdle => !IsLoading;

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public bool HasGames => _all.Count > 0;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnFilterIndexChanged(int value) => ApplyFilter();

    /// <summary>Loads the games for the signed-in account, reusing a list already fetched.</summary>
    public async Task EnsureLoadedAsync()
    {
        if (!Session.IsSignedIn)
        {
            Reset("Sign in on the Home page to see your games.", InfoBarSeverity.Warning);
            return;
        }
        if (_loadedForXuid == Session.Xuid && _all.Count > 0)
            return;

        IsLoading = true;
        Notice = string.Empty;
        try
        {
            await GameLibrary.Current.EnsureLoadedAsync();
            Rebuild();
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] games page load failed: {ex.GetType().Name}: {ex.Message}");
            ShowNotice($"Couldn't load your games: {ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>Re-fetches the list from Xbox (the Refresh button).</summary>
    public async Task RefreshAsync()
    {
        if (!Session.IsSignedIn || IsLoading)
            return;
        IsLoading = true;
        Notice = string.Empty;
        try
        {
            await GameLibrary.Current.ReloadAsync();
            Rebuild();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void OnLibraryChanged()
    {
        // A load started elsewhere (e.g. a game picker) finished; pick it up if we're waiting.
        if (!IsLoading && _all.Count == 0 && Session.IsSignedIn)
            Rebuild();
    }

    private void Rebuild()
    {
        _all.Clear();
        foreach (var title in GameLibrary.Current.Titles)
        {
            var tile = ToTile(title);
            if (tile is not null)
                _all.Add(tile);
        }
        _loadedForXuid = Session.Xuid;
        OnPropertyChanged(nameof(HasGames));

        if (_all.Count == 0)
            ShowNotice("No games found for this account.", InfoBarSeverity.Informational);
        else
            Notice = string.Empty;

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var filter = (GamesFilter)Math.Clamp(FilterIndex, 0, 5);
        var wanted = _all.Where(t => t.Matches(SearchText) && t.InCategory(filter)).ToList();

        Visible.Clear();
        foreach (var tile in wanted)
            Visible.Add(tile);

        CountText = _all.Count == 0
            ? string.Empty
            : wanted.Count == _all.Count
                ? $"{_all.Count} games"
                : $"{wanted.Count} of {_all.Count} games";
    }

    private void Reset(string notice, InfoBarSeverity severity)
    {
        _all.Clear();
        Visible.Clear();
        _loadedForXuid = string.Empty;
        CountText = string.Empty;
        OnPropertyChanged(nameof(HasGames));
        ShowNotice(notice, severity);
    }

    private void ShowNotice(string message, InfoBarSeverity severity)
    {
        NoticeSeverity = severity;
        Notice = message;
    }

    private static GameTile? ToTile(Title title)
    {
        if (string.IsNullOrWhiteSpace(title.TitleId) || string.IsNullOrWhiteSpace(title.Name))
            return null;

        var a = title.Achievement;
        double progress = a?.ProgressPercentage ?? 0;
        return new GameTile
        {
            TitleId = title.TitleId!,
            Name = title.Name!,
            Image = ImageFor(title.DisplayImage),
            GamerscoreText = a is null ? string.Empty : $"{a.CurrentGamerscore}/{a.TotalGamerscore} G",
            AchievementsText = a is null ? string.Empty : $"{a.CurrentAchievements} achievements",
            ProgressText = $"{progress.ToString("0.#", CultureInfo.InvariantCulture)}%",
            Progress = progress,
            Devices = title.Devices.ToHashSet(StringComparer.Ordinal),
        };
    }

    private static Uri? ImageFor(string? displayImage)
    {
        if (string.IsNullOrWhiteSpace(displayImage) || !Uri.TryCreate(displayImage, UriKind.Absolute, out var uri))
            return null;
        // Ask the Microsoft CDN for a small square, as the WPF app does.
        return displayImage.Contains("store-images.s-microsoft.com", StringComparison.OrdinalIgnoreCase)
            ? new Uri(displayImage + "?w=256&h=256&format=jpg")
            : uri;
    }
}
