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

    /// <summary>Share of players who own this achievement (0–100); NaN when Xbox didn't report it.</summary>
    public double RarityPercent { get; init; } = double.NaN;

    public bool HasRarity => !double.IsNaN(RarityPercent);

    /// <summary>Xbox's rarity bucket, e.g. "Rare"; empty when not reported.</summary>
    public string RarityCategory { get; init; } = string.Empty;

    public string RarityPercentText => HasRarity ? $"{RarityPercent:0.#}%" : "—";

    public Uri Icon { get; init; } = Placeholder;
    public bool IsSecret { get; init; }

    /// <summary>Title-based achievements can be unlocked with a plain API call.</summary>
    public bool IsTitleBased { get; init; }

    /// <summary>Event-based achievement that XAU's Events data knows how to unlock.</summary>
    public bool IsEventUnlockable { get; init; }

    /// <summary>Why a locked event-based achievement can't be unlocked; empty otherwise.</summary>
    public string Note { get; init; } = string.Empty;

    public bool HasNote => Note.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUnlock))]
    [NotifyPropertyChangedFor(nameof(IsLocked))]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(UnlockedDateText))]
    public partial bool IsUnlocked { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(UnlockedDateText))]
    public partial DateTime? UnlockedAt { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUnlock))]
    public partial bool IsWorking { get; set; }

    public bool CanUnlock => !IsUnlocked && (IsTitleBased || IsEventUnlockable) && !IsWorking;

    public bool IsLocked => !IsUnlocked;

    public string GamerscoreText => $"{Gamerscore} G";

    /// <summary>Unlock date for the table's Unlock column; empty while locked.</summary>
    public string UnlockedDateText => IsUnlocked
        ? UnlockedAt is { } at ? at.ToLocalTime().ToString("d") + " " + at.ToLocalTime().ToString("HH:mm") : "Unlocked"
        : string.Empty;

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

/// <summary>What the InfoBar's action button does, if anything.</summary>
public enum NoticeAction
{
    None,
    DownloadEventsData,
    OpenSettings,
}

/// <summary>
/// Port of the WPF achievements page: load a title's achievements, filter them, unlock one, or
/// unlock all of them (title-based only, and only when "Unlock all" is enabled in the shared
/// settings, same as the WPF app). Event-based achievements are unlocked one at a time through
/// <see cref="EventsUnlocker"/> when XAU's Events data supports them. Xbox 360 titles are
/// read-only; XAU has never supported them.
/// </summary>
public sealed partial class AchievementsViewModel : ObservableObject
{
    public static AchievementsViewModel Instance { get; } = new();

    private readonly List<AchievementItem> _all = new();
    private string _serviceConfigId = string.Empty;
    private string _scidTitleId = string.Empty;
    private string _loadedXuid = string.Empty;
    private string? _pendingTitleId;

    // Event-based titles: what Data.json says about the loaded title.
    private EventsSupport _eventsSupport = EventsSupport.Unsupported;
    private EventsTitleRules? _eventRules;
    private string? _eventsProblem;

    // XboxRestAPI rewrites shared default headers per call, so never run two unlocks at once.
    private readonly SemaphoreSlim _unlockGate = new(1, 1);

    private AchievementsViewModel()
    {
    }

    private static Session Session => Session.Current;

    public ObservableCollection<AchievementItem> Visible { get; } = new();

    [ObservableProperty]
    public partial string TitleId { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string GameName { get; set; } = "No game loaded";

    [ObservableProperty]
    public partial string Summary { get; set; } = "Pick a game to see its achievements.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUnlockAll))]
    public partial bool IsTitleBased { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUnlockAll))]
    public partial bool IsUnlockingAll { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int FilterIndex { get; set; }

    /// <summary>Table column the list is sorted by; <see cref="AchievementSortColumn.None"/> = Xbox's order.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleSortGlyph), nameof(RaritySortGlyph), nameof(PointsSortGlyph), nameof(UnlockSortGlyph))]
    public partial AchievementSortColumn SortColumn { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TitleSortGlyph), nameof(RaritySortGlyph), nameof(PointsSortGlyph), nameof(UnlockSortGlyph))]
    public partial bool SortDescending { get; set; }

    // Header arrows: up = ascending, down = descending, empty = not sorted by this column.
    public string TitleSortGlyph => SortGlyph(AchievementSortColumn.Title);
    public string RaritySortGlyph => SortGlyph(AchievementSortColumn.Rarity);
    public string PointsSortGlyph => SortGlyph(AchievementSortColumn.Points);
    public string UnlockSortGlyph => SortGlyph(AchievementSortColumn.Unlock);

    private string SortGlyph(AchievementSortColumn column) =>
        SortColumn != column ? string.Empty : SortDescending ? "" : "";

    /// <summary>A table header was clicked: sort by it, flip it, or go back to Xbox's order.</summary>
    public void ToggleSort(AchievementSortColumn column)
    {
        var (next, descending) = AchievementSort.Toggle(SortColumn, SortDescending, column);
        SortDescending = descending;
        SortColumn = next;
        ApplyFilter();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    public partial string Notice { get; set; } = string.Empty;

    [ObservableProperty]
    public partial InfoBarSeverity NoticeSeverity { get; set; } = InfoBarSeverity.Informational;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoticeAction))]
    [NotifyPropertyChangedFor(nameof(NoticeActionText))]
    public partial NoticeAction NoticeAction { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRunNoticeAction))]
    public partial bool IsDownloadingEventsData { get; set; }

    public bool HasNoticeAction => NoticeAction != NoticeAction.None;

    public bool CanRunNoticeAction => !IsDownloadingEventsData;

    public string NoticeActionText => NoticeAction switch
    {
        NoticeAction.DownloadEventsData => "Download Events data",
        NoticeAction.OpenSettings => "Open Settings",
        _ => string.Empty,
    };

    public bool IsIdle => !IsLoading;

    public bool HasNotice => !string.IsNullOrEmpty(Notice);

    public bool HasGame => _all.Count > 0;

    /// <summary>Same gate as the WPF app: the "Unlock all" setting must be on.</summary>
    public bool UnlockAllAllowed => SettingsStore.Settings.UnlockAllEnabled;

    public bool CanUnlockAll => UnlockAllAllowed && IsTitleBased && !IsUnlockingAll && _all.Any(a => !a.IsUnlocked);

    public int LockedCount => _all.Count(a => !a.IsUnlocked);

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnFilterIndexChanged(int value) => ApplyFilter();

    /// <summary>Queues a title to load the next time the Achievements page is shown (from the Games page).</summary>
    public void RequestLoad(string titleId) => _pendingTitleId = titleId;

    /// <summary>Returns and clears a title queued by <see cref="RequestLoad"/>.</summary>
    public string? TakePendingLoad()
    {
        var titleId = _pendingTitleId;
        _pendingTitleId = null;
        return titleId;
    }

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
        NoticeAction = NoticeAction.None;
        TitleId = titleId;
        _all.Clear();
        Visible.Clear();
        IsTitleBased = false;
        _eventRules = null;
        _eventsSupport = EventsSupport.Unsupported;
        _eventsProblem = null;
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
                ShowEventsNotice();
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

            // With the auto-spoofer on, opening a game starts (or re-targets) a background spoof,
            // just like the WPF app. A manual spoof always keeps priority.
            if (HasGame && Session.IsSignedIn && SettingsStore.Settings.AutoSpooferEnabled)
                _ = SpooferViewModel.Instance.AutoSpoofAsync(TitleId);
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

        if (!IsTitleBased)
        {
            try
            {
                (_eventsSupport, _eventRules) = EventsUnlocker.Current.GetSupport(titleId);
            }
            catch (EventsDataException ex)
            {
                _eventsSupport = EventsSupport.Unsupported;
                _eventsProblem = ex.Message;
            }
        }

        foreach (var a in list)
        {
            var reward = a.rewards.FirstOrDefault(r => r.type == StringConstants.Gamerscore);
            bool unlocked = a.progressState == StringConstants.Achieved;
            bool titleBased = TitleBased(a);
            string? eventProblem = titleBased || unlocked || _eventRules is null ? null : _eventRules.WhyNotUnlockable(a.id);
            _all.Add(new AchievementItem
            {
                Id = a.id,
                Name = a.name,
                Description = (unlocked || !a.isSecret ? a.description : a.lockedDescription) ?? string.Empty,
                Gamerscore = int.TryParse(reward?.value, out int gs) ? gs : 0,
                Rarity = FormatRarity(a.rarity),
                RarityPercent = RarityPercentOf(a.rarity),
                RarityCategory = a.rarity?.currentCategory ?? string.Empty,
                Icon = Uri.TryCreate(a.mediaAssets.FirstOrDefault()?.url, UriKind.Absolute, out var icon) ? icon : new Uri("ms-appx:///Assets/cirno.png"),
                IsSecret = a.isSecret,
                IsTitleBased = titleBased,
                IsEventUnlockable = !titleBased && !unlocked && _eventRules is not null && eventProblem is null,
                Note = eventProblem ?? string.Empty,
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
                RarityPercent = RarityPercentOf(a.rarity),
                RarityCategory = a.rarity?.currentCategory ?? string.Empty,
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

        string? eventsToken = null;
        if (!item.IsTitleBased)
        {
            var tokens = EventsTokenService.Current;
            tokens.Refresh(); // expiry is time based
            eventsToken = tokens.UsableToken;
            if (eventsToken is null)
            {
                ShowNotice($"{tokens.Problem} Event-based achievements need one. Get a new token in Settings > Events, then try again.",
                    InfoBarSeverity.Warning, NoticeAction.OpenSettings);
                return;
            }
        }

        if (!await _unlockGate.WaitAsync(0))
        {
            ShowNotice("Another unlock is still running. Wait for it to finish.", InfoBarSeverity.Informational);
            return;
        }
        item.IsWorking = true;
        try
        {
            if (eventsToken is null)
            {
                await Session.Api.UnlockTitleBasedAchievementAsync(_serviceConfigId, _scidTitleId, Session.Xuid,
                    item.Id, SettingsStore.Settings.FakeSignatureEnabled);
                ShowNotice($"Unlocked \"{item.Name}\".", InfoBarSeverity.Success);
            }
            else
            {
                await EventsUnlocker.Current.SendUnlockAsync(TitleId, _eventRules!, item.Id, eventsToken, Session.Xuid);
                // The shared client doesn't report whether Xbox accepted the event (it only logs it).
                ShowNotice($"Sent the unlock event for \"{item.Name}\". Xbox can take a minute to process it; load the game again to confirm.",
                    InfoBarSeverity.Success);
            }
            item.IsUnlocked = true;
            item.UnlockedAt = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] unlock {item.Id} failed: {ex.GetType().Name}: {ex.Message}");
            ShowNotice($"\"{item.Name}\" was not unlocked: {ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            _unlockGate.Release();
            item.IsWorking = false;
            UpdateSummary();
            ApplyFilter();
            OnPropertyChanged(nameof(CanUnlockAll));
        }
    }

    public async Task UnlockAllAsync()
    {
        if (!CanUnlockAll || !await _unlockGate.WaitAsync(0))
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
            _unlockGate.Release();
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
        var matched = _all.Where(a => a.Matches(SearchText) && filter switch
        {
            AchievementFilter.Locked => !a.IsUnlocked,
            AchievementFilter.Unlocked => a.IsUnlocked,
            _ => true,
        });

        var wanted = AchievementSort.Order(matched,
            a => new AchievementSortKey(a.Name, a.RarityPercent, a.Gamerscore, a.IsUnlocked, a.UnlockedAt),
            SortColumn, SortDescending).ToList();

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

    public void ShowNotice(string message, InfoBarSeverity severity, NoticeAction action = NoticeAction.None)
    {
        NoticeSeverity = severity;
        NoticeAction = action;
        Notice = message;
    }

    /// <summary>Explains what XAU can do with the loaded event-based title.</summary>
    private void ShowEventsNotice()
    {
        int unlockable = _all.Count(a => a.IsEventUnlockable);
        int locked = _all.Count(a => !a.IsUnlocked);
        var token = EventsTokenService.Current;
        string tokenHint = token.UsableToken is null
            ? $" {token.Problem} You'll need one before unlocking (Settings > Events)."
            : string.Empty;

        switch (_eventsSupport)
        {
            case EventsSupport.DataMissing:
                ShowNotice("This is an event-based title, and the Events data isn't downloaded yet. XAU needs it to know how to unlock these achievements.",
                    InfoBarSeverity.Warning, NoticeAction.DownloadEventsData);
                break;
            case EventsSupport.Unsupported when _eventsProblem is not null:
                ShowNotice($"This is an event-based title, but its Events data can't be used: {_eventsProblem}",
                    InfoBarSeverity.Error, NoticeAction.DownloadEventsData);
                break;
            case EventsSupport.Unsupported:
                ShowNotice("This is an event-based title that XAU doesn't support yet, so the list is read-only.",
                    InfoBarSeverity.Warning);
                break;
            case EventsSupport.Partial:
                ShowNotice($"This event-based title is only partially supported: {unlockable} of {locked} locked achievement(s) can be unlocked.{tokenHint}",
                    InfoBarSeverity.Warning, token.UsableToken is null ? NoticeAction.OpenSettings : NoticeAction.None);
                break;
            default:
                ShowNotice($"Event-based title: unlocking sends a game event, one achievement at a time.{tokenHint}",
                    token.UsableToken is null ? InfoBarSeverity.Warning : InfoBarSeverity.Informational,
                    token.UsableToken is null ? NoticeAction.OpenSettings : NoticeAction.None);
                break;
        }
    }

    /// <summary>Downloads the Events data, then reloads the current game so its rows pick it up.</summary>
    public async Task DownloadEventsDataAsync()
    {
        if (IsDownloadingEventsData)
            return;
        IsDownloadingEventsData = true;
        ShowNotice("Downloading the Events data...", InfoBarSeverity.Informational);
        try
        {
            await EventsUnlocker.Current.UpdateDataAsync(force: _eventsProblem is not null);
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] events data download failed: {ex.GetType().Name}: {ex.Message}");
            ShowNotice($"Couldn't download the Events data: {ex.Message}", InfoBarSeverity.Error, NoticeAction.DownloadEventsData);
            return;
        }
        finally
        {
            IsDownloadingEventsData = false;
        }

        if (!string.IsNullOrEmpty(TitleId))
            await LoadAsync(TitleId);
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

    /// <summary>The rarity percentage as a number (0–100), or NaN when Xbox didn't report one.</summary>
    private static double RarityPercentOf(Rarity? rarity) =>
        rarity is not null
        && double.TryParse(rarity.currentPercentage, NumberStyles.Float, CultureInfo.InvariantCulture, out double p)
            ? p
            : double.NaN;

    /// <summary>Locked achievements carry a year-1 timestamp; treat that as "never".</summary>
    private static DateTime? ParseTime(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t)
        && t.Year > 1
            ? t
            : null;
}
