using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using XAU.Util.Logging;
using XAU.WinUI.Services;

namespace XAU.WinUI.ViewModels;

/// <summary>One headline number on the Stats page.</summary>
public sealed class StatCard
{
    public required string Label { get; init; }
    public required string Value { get; init; }
    public string Caption { get; init; } = string.Empty;
    public bool HasCaption => Caption.Length > 0;
}

/// <summary>
/// Overview for the signed-in account. The WPF app never implemented its Stats page (it's a
/// blank grid), so this is new: a profile header from the PeopleHub profile plus totals
/// computed from the shared title history (<see cref="GameLibrary"/>). No new scraping — one
/// profile call, and the games list is the same one the Games page and pickers already load.
/// </summary>
public sealed partial class StatsViewModel : ObservableObject
{
    public static StatsViewModel Instance { get; } = new();

    private static readonly Uri Placeholder = new("ms-appx:///Assets/cirno.png");

    private string _loadedForXuid = string.Empty;

    private StatsViewModel()
    {
    }

    private static Session Session => Session.Current;

    private static bool Private => SettingsStore.Settings.PrivacyMode;

    public ObservableCollection<StatCard> Cards { get; } = new();
    public ObservableCollection<StatCard> PlatformCards { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; set; } = string.Empty;

    [ObservableProperty]
    public partial InfoBarSeverity NoticeSeverity { get; set; } = InfoBarSeverity.Informational;

    [ObservableProperty]
    public partial Uri Gamerpic { get; set; } = Placeholder;

    [ObservableProperty]
    public partial string Gamertag { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Gamerscore { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountLine))]
    public partial string AccountLine { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBio))]
    public partial string Bio { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProfile))]
    public partial bool ProfileLoaded { get; set; }

    public bool IsIdle => !IsLoading;
    public bool HasNotice => !string.IsNullOrEmpty(Notice);
    public bool HasProfile => ProfileLoaded;
    public bool HasAccountLine => AccountLine.Length > 0;
    public bool HasBio => Bio.Length > 0;

    /// <summary>Loads the profile and library stats; reuses them while the account is unchanged.</summary>
    public async Task EnsureLoadedAsync()
    {
        if (!Session.IsSignedIn)
        {
            Reset("Sign in on the Home page to see your stats.", InfoBarSeverity.Warning);
            return;
        }
        if (_loadedForXuid == Session.Xuid && ProfileLoaded)
        {
            ApplyPrivacy(); // privacy toggle may have changed
            return;
        }

        IsLoading = true;
        Notice = string.Empty;
        string xuid = Session.Xuid;
        try
        {
            // Library totals come from the shared title history.
            await GameLibrary.Current.EnsureLoadedAsync();
            BuildLibraryCards();

            // Profile header from PeopleHub (gamerscore, tier, followers, gamerpic).
            PersonResponse? person = null;
            try
            {
                var profile = await Session.Api.GetProfileAsync(xuid);
                person = profile?.People?.FirstOrDefault();
            }
            catch (Exception ex)
            {
                DiagLog.Write($"[WINUI] profile fetch failed: {ex.GetType().Name}: {ex.Message}");
            }

            if (xuid != Session.Xuid)
                return; // account changed mid-load
            ApplyProfile(person);
            _loadedForXuid = xuid;
            ProfileLoaded = true;
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] stats load failed: {ex.GetType().Name}: {ex.Message}");
            ShowNotice($"Couldn't load your stats: {ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task RefreshAsync()
    {
        if (!Session.IsSignedIn || IsLoading)
            return;
        await GameLibrary.Current.ReloadAsync();
        _loadedForXuid = string.Empty;
        ProfileLoaded = false;
        await EnsureLoadedAsync();
    }

    private void ApplyProfile(PersonResponse? person)
    {
        _person = person;
        ApplyPrivacy();

        Gamerscore = FormatInt(person?.GamerScore) is { } gs ? $"{gs} G" : "—";

        var parts = new List<string>();
        string? tier = person?.Detail?.AccountTier;
        if (!string.IsNullOrWhiteSpace(tier))
            parts.Add(tier == "Gold" ? "Xbox Gold / Game Pass" : tier);
        if (person?.Detail?.HasGamePass == true && tier != "Gold")
            parts.Add("Game Pass");
        if (person?.Detail is { } d && (d.FollowerCount > 0 || d.FollowingCount > 0))
            parts.Add($"{d.FollowerCount:N0} followers · {d.FollowingCount:N0} following");
        if (!string.IsNullOrWhiteSpace(person?.Detail?.Location))
            parts.Add(person!.Detail!.Location!);
        AccountLine = string.Join("   ·   ", parts);

        Bio = Private ? string.Empty : person?.Detail?.Bio?.Trim() ?? string.Empty;
    }

    private PersonResponse? _person;

    private void ApplyPrivacy()
    {
        Gamertag = Private
            ? "Hidden (privacy mode)"
            : _person?.Gamertag ?? _person?.DisplayName ?? Session.Xuid;
        Gamerpic = !Private && Uri.TryCreate(_person?.DisplayPicRaw, UriKind.Absolute, out var pic)
            ? pic
            : Placeholder;
        Bio = Private ? string.Empty : _person?.Detail?.Bio?.Trim() ?? string.Empty;
    }

    private void BuildLibraryCards()
    {
        var titles = GameLibrary.Current.Titles;
        Cards.Clear();
        PlatformCards.Clear();

        int games = titles.Count;
        int withAch = titles.Count(t => t.Achievement is { CurrentAchievements: > 0 });
        int achievements = titles.Sum(t => t.Achievement?.CurrentAchievements ?? 0);
        int complete = titles.Count(t => t.Achievement is { ProgressPercentage: >= 100 });
        long libraryGs = titles.Sum(t => (long)(t.Achievement?.CurrentGamerscore ?? 0));

        var played = titles.Where(t => t.Achievement is { CurrentAchievements: > 0 }).ToList();
        double avgCompletion = played.Count == 0
            ? 0
            : played.Average(t => t.Achievement!.ProgressPercentage);

        Cards.Add(new StatCard { Label = "Games", Value = games.ToString("N0"), Caption = $"{withAch:N0} with achievements" });
        Cards.Add(new StatCard { Label = "Achievements won", Value = achievements.ToString("N0") });
        Cards.Add(new StatCard { Label = "Gamerscore from games", Value = $"{libraryGs:N0} G" });
        Cards.Add(new StatCard { Label = "Completed 100%", Value = complete.ToString("N0"), Caption = games > 0 ? $"{(double)complete / games * 100:0.#}% of your library" : string.Empty });
        Cards.Add(new StatCard { Label = "Average completion", Value = $"{avgCompletion.ToString("0.#", CultureInfo.InvariantCulture)}%", Caption = "across games you've started" });

        foreach (var (label, filter) in new[]
                 {
                     ("Xbox One / Series", GamesFilter.XboxOneSeries),
                     ("PC", GamesFilter.Pc),
                     ("Xbox 360", GamesFilter.Xbox360),
                     ("Win32", GamesFilter.Win32),
                 })
        {
            int count = titles.Count(t => InCategory(t, filter));
            if (count > 0)
                PlatformCards.Add(new StatCard { Label = label, Value = count.ToString("N0") });
        }
    }

    private static bool InCategory(Title t, GamesFilter filter) => filter switch
    {
        GamesFilter.XboxOneSeries => t.Devices.Contains("XboxSeries") || t.Devices.Contains("XboxOne"),
        GamesFilter.Pc => t.Devices.Contains("PC"),
        GamesFilter.Xbox360 => t.Devices.Contains("Xbox360"),
        GamesFilter.Win32 => t.Devices.Contains("Win32"),
        _ => false,
    };

    private void Reset(string notice, InfoBarSeverity severity)
    {
        Cards.Clear();
        PlatformCards.Clear();
        ProfileLoaded = false;
        _loadedForXuid = string.Empty;
        ShowNotice(notice, severity);
    }

    private void ShowNotice(string message, InfoBarSeverity severity)
    {
        NoticeSeverity = severity;
        Notice = message;
    }

    private static string? FormatInt(string? raw) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value.ToString("N0", CultureInfo.CurrentCulture)
            : null;
}
