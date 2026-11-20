using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using XAU.Util.Logging;
using XAU.WinUI.Services;

namespace XAU.WinUI.ViewModels;

/// <summary>One row in the achievements list.</summary>
public sealed partial class AchievementItem : ObservableObject
{
    private static readonly Uri Placeholder = new("ms-appx:///Assets/cirno.png");

    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = string.Empty;
    public int Gamerscore { get; init; }
    public string Rarity { get; init; } = string.Empty;
    public Uri Icon { get; init; } = Placeholder;
    public bool IsSecret { get; init; }

    /// <summary>Title-based achievements can be unlocked with a plain API call.</summary>
    public bool IsTitleBased { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUnlock))]
    [NotifyPropertyChangedFor(nameof(IsLocked))]
    [NotifyPropertyChangedFor(nameof(StateText))]
    private bool _isUnlocked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    private DateTime? _unlockedAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUnlock))]
    private bool _isWorking;

    public bool CanUnlock => !IsUnlocked && IsTitleBased && !IsWorking;

    public bool IsLocked => !IsUnlocked;

    public string GamerscoreText => $"{Gamerscore} G";

    public string StateText => IsUnlocked
        ? UnlockedAt is { } at ? $"Unlocked {at.ToLocalTime():g}" : "Unlocked"
        : "Locked";

    public bool Matches(string query) =>
        string.IsNullOrWhiteSpace(query)
        || Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
        || Description.Contains(query, StringComparison.CurrentCultureIgnoreCase);
}

public enum AchievementFilter
{
    All,
    Locked,
    Unlocked,
}

/// <summary>
/// Port of the WPF achievements page for title-based games: load a title's achievements,
/// filter them, unlock one, or unlock all of them (only when "Unlock all" is enabled in the
/// shared settings, same as the WPF app). Event-based titles are listed read-only for now,
/// and so are Xbox 360 titles, which XAU has never supported.
/// </summary>
public sealed partial class AchievementsViewModel : ObservableObject
{
    public static AchievementsViewModel Instance { get; } = new();

    private readonly List<AchievementItem> _all = new();
    private string _serviceConfigId = string.Empty;
    private string _scidTitleId = string.Empty;
    private string _loadedXuid = string.Empty;

    private AchievementsViewModel()
    {
    }

    private static Session Session => Session.Current;

    public ObservableCollection<AchievementItem> Visible { get; } = new();

    [ObservableProperty]
    private string _titleId = string.Empty;

    [ObservableProperty]
    private string _gameName = "No game loaded";

    [ObservableProperty]
    private string _summary = "Pick a game to see its achievements.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUnlockAll))]
    private bool _isTitleBased;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUnlockAll))]
    private bool _isUnlockingAll;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private int _filterIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string _notice = string.Empty;

    [ObservableProperty]
    private InfoBarSeverity _noticeSeverity = InfoBarSeverity.Informational;

    public bool IsIdle => !IsLoading;

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public bool HasGame => _all.Count > 0;

    /// <summary>Same gate as the WPF app: the "Unlock all" setting must be on.</summary>
    public bool UnlockAllAllowed => SettingsStore.Settings.UnlockAllEnabled;

    public bool CanUnlockAll => UnlockAllAllowed && IsTitleBased && !IsUnlockingAll && _all.Any(a => !a.IsUnlocked);

    public int LockedCount => _all.Count(a => !a.IsUnlocked);

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnFilterIndexChanged(int value) => ApplyFilter();

    /// <summary>Refreshes settings-driven state and clears a game loaded for a different account.</summary>
    public void OnNavigatedTo()
    {
        // Settings may have changed on the Settings page.
        OnPropertyChanged(nameof(UnlockAllAllowed));
        OnPropertyChanged(nameof(CanUnlockAll));

        if (_all.Count > 0 && _loadedXuid != Session.Xuid)
        {
            _all.Clear();
            Visible.Clear();
            GameName = "No game loaded";
            Summary = "Pick a game to see its achievements.";
            IsTitleBased = false;
            OnPropertyChanged(nameof(HasGame));
        }
    }

    // ---------------------------------------------------------------- loading

    public async Task LoadAsync(string titleId)
    {
        titleId = titleId.Trim();
        if (IsLoading)
            return;
        if (!Session.IsSignedIn)
        {
            ShowNotice("Sign in on the Home page first.", InfoBarSeverity.Warning);
            return;
        }
        if (!ulong.TryParse(titleId, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            ShowNotice("Enter a numeric title ID, or pick a game from the search box.", InfoBarSeverity.Warning);
            return;
        }

        IsLoading = true;
        Notice = string.Empty;
        TitleId = titleId;
        _all.Clear();
        Visible.Clear();
        IsTitleBased = false;
        string xuid = Session.Xuid;

        try
        {
            var info = await Session.Api.GetGameTitleAsync(xuid, titleId);
            var title = info?.Titles?.FirstOrDefault();
            if (title is null)
            {
                GameName = "Unknown title";
                Summary = string.Empty;
                ShowNotice("No game found for that title ID.", InfoBarSeverity.Error);
                return;
            }
            GameName = title.Name;

            bool is360 = title.Devices.Contains("Xbox360") || title.Devices.Contains("Mobile");
            bool loaded = is360 && await Load360Async(xuid, titleId);
            if (!loaded)
            {
                // Some titles report Xbox 360 but serve modern achievements; fall back like WPF.
                is360 = false;
                await LoadModernAsync(xuid, titleId);
            }

            _loadedXuid = xuid;
            if (_all.Count == 0)
                ShowNotice("This title has no achievements.", InfoBarSeverity.Informational);
            else if (is360)
                ShowNotice("Xbox 360 titles are shown read-only; XAU can't unlock them.", InfoBarSeverity.Warning);
            else if (!IsTitleBased)
                ShowNotice("This is an event-based title. Unlocking those isn't ported to the WinUI build yet, so the list is read-only.", InfoBarSeverity.Warning);
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] achievements load failed: {ex.GetType().Name}: {ex.Message}");
            ShowNotice($"Couldn't load achievements: {ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            IsLoading = false;
            UpdateSummary();
            ApplyFilter();
            OnPropertyChanged(nameof(HasGame));
            OnPropertyChanged(nameof(CanUnlockAll));
        }
    }

    private async Task LoadModernAsync(string xuid, string titleId)
    {
        var response = await Session.Api.GetAchievementsForTitleAsync(xuid, titleId);
        var list = response?.achievements ?? new List<OneCoreAchievementResponse>();
        if (list.Count == 0)
            return;

        // Title-based achievements have no requirements, or a single all-zero requirement id.
        // Anything else is driven by game events and can't be unlocked with a plain call.
        static bool TitleBased(OneCoreAchievementResponse a)
        {
            var reqs = a.progression?.requirements;
            return reqs is null || reqs.Count == 0 || reqs[0].id == StringConstants.ZeroUid;
        }

        IsTitleBased = list.All(TitleBased);
        _serviceConfigId = list[0].serviceConfigId;
        _scidTitleId = list[0].titleAssociations.FirstOrDefault()?.id ?? titleId;

        foreach (var a in list)
        {
            var reward = a.rewards.FirstOrDefault(r => r.type == StringConstants.Gamerscore);
            bool unlocked = a.progressState == StringConstants.Achieved;
            _all.Add(new AchievementItem
            {
                Id = a.id,
                Name = a.name,
                Description = (unlocked || !a.isSecret ? a.description : a.lockedDescription) ?? string.Empty,
                Gamerscore = int.TryParse(reward?.value, out int gs) ? gs : 0,
                Rarity = FormatRarity(a.rarity),
                Icon = Uri.TryCreate(a.mediaAssets.FirstOrDefault()?.url, UriKind.Absolute, out var icon) ? icon : new Uri("ms-appx:///Assets/cirno.png"),
                IsSecret = a.isSecret,
                IsTitleBased = TitleBased(a),
                IsUnlocked = unlocked,
                UnlockedAt = unlocked ? ParseTime(a.progression?.timeUnlocked) : null,
            });
        }
    }

    private async Task<bool> Load360Async(string xuid, string titleId)
    {
        var response = await Session.Api.GetAchievementsFor360TitleAsync(xuid, titleId);
        var list = response?.achievements;
        if (list is null || list.Count == 0)
            return false;

        foreach (var a in list)
        {
            var unlockedAt = ParseTime(a.timeUnlocked);
            _all.Add(new AchievementItem
            {
                Id = a.id.ToString(CultureInfo.InvariantCulture),
                Name = a.name ?? string.Empty,
                Description = a.description ?? string.Empty,
                Gamerscore = a.gamerscore,
                Rarity = FormatRarity(a.rarity),
                IsSecret = a.isSecret,
                IsTitleBased = false,
                IsUnlocked = unlockedAt is not null,
                UnlockedAt = unlockedAt,
            });
        }
        return true;
    }

    // ---------------------------------------------------------------- unlocking

    public async Task UnlockAsync(AchievementItem item)
    {
        if (!item.CanUnlock)
            return;
        item.IsWorking = true;
        try
        {
            await Session.Api.UnlockTitleBasedAchievementAsync(_serviceConfigId, _scidTitleId, Session.Xuid,
                item.Id, SettingsStore.Settings.FakeSignatureEnabled);
            item.IsUnlocked = true;
            item.UnlockedAt = DateTime.UtcNow;
            ShowNotice($"Unlocked \"{item.Name}\".", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] unlock {item.Id} failed: {ex.GetType().Name}: {ex.Message}");
            ShowNotice($"\"{item.Name}\" was not unlocked: {ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            item.IsWorking = false;
            UpdateSummary();
            ApplyFilter();
            OnPropertyChanged(nameof(CanUnlockAll));
        }
    }

    public async Task UnlockAllAsync()
    {
        if (!CanUnlockAll)
            return;
        var locked = _all.Where(a => !a.IsUnlocked && a.IsTitleBased).ToList();
        IsUnlockingAll = true;
        locked.ForEach(a => a.IsWorking = true);
        try
        {
            await Session.Api.UnlockTitleBasedAchievementsAsync(_serviceConfigId, _scidTitleId, Session.Xuid,
                locked.Select(a => a.Id).ToList(), SettingsStore.Settings.FakeSignatureEnabled);
            var now = DateTime.UtcNow;
            foreach (var a in locked)
            {
                a.IsUnlocked = true;
                a.UnlockedAt = now;
            }
            ShowNotice($"Unlocked {locked.Count} achievement(s).", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] unlock all failed: {ex.GetType().Name}: {ex.Message}");
            ShowNotice($"Unlock all failed: {ex.Message}. Refresh to see what did unlock.", InfoBarSeverity.Error);
        }
        finally
        {
            locked.ForEach(a => a.IsWorking = false);
            IsUnlockingAll = false;
            UpdateSummary();
            ApplyFilter();
        }
    }

    // ---------------------------------------------------------------- helpers

    private void ApplyFilter()
    {
        var filter = (AchievementFilter)Math.Clamp(FilterIndex, 0, 2);
        var wanted = _all.Where(a => a.Matches(SearchText) && filter switch
        {
            AchievementFilter.Locked => !a.IsUnlocked,
            AchievementFilter.Unlocked => a.IsUnlocked,
            _ => true,
        }).ToList();

        if (wanted.SequenceEqual(Visible))
            return;
        Visible.Clear();
        foreach (var a in wanted)
            Visible.Add(a);
    }

    private void UpdateSummary()
    {
        if (_all.Count == 0)
        {
            Summary = string.Empty;
            return;
        }
        int unlocked = _all.Count(a => a.IsUnlocked);
        int gs = _all.Where(a => a.IsUnlocked).Sum(a => a.Gamerscore);
        int totalGs = _all.Sum(a => a.Gamerscore);
        Summary = $"{unlocked} of {_all.Count} unlocked · {gs} / {totalGs} G";
        OnPropertyChanged(nameof(LockedCount));
    }

    public void ShowNotice(string message, InfoBarSeverity severity)
    {
        NoticeSeverity = severity;
        Notice = message;
    }

    private static string FormatRarity(Rarity? rarity)
    {
        if (rarity is null)
            return string.Empty;
        string pct = double.TryParse(rarity.currentPercentage, NumberStyles.Float, CultureInfo.InvariantCulture, out double p)
            ? $"{p:0.#}%"
            : string.Empty;
        return string.Join(" · ", new[] { rarity.currentCategory, pct }.Where(s => !string.IsNullOrEmpty(s)));
    }

    /// <summary>Locked achievements carry a year-1 timestamp; treat that as "never".</summary>
    private static DateTime? ParseTime(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)
        && t.Year > 1
            ? t
            : null;
}
