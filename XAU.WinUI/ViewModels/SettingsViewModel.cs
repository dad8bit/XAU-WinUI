using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XAU.Util.Logging;
using XAU.WinUI.Services;

namespace XAU.WinUI.ViewModels;

/// <summary>
/// The settings the WinUI build uses. Each toggle saves its own key to the shared
/// settings.json as soon as it changes.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    public static SettingsViewModel Instance { get; } = new();

    private bool _loading;

    private SettingsViewModel()
    {
        Reload();
    }

    private static XAUSettings S => SettingsStore.Settings;

    [ObservableProperty] private bool _unlockAllEnabled;
    [ObservableProperty] private bool _fakeSignatureEnabled;
    [ObservableProperty] private bool _autoSpooferEnabled;
    [ObservableProperty] private bool _oAuthLoginEnabled;
    [ObservableProperty] private bool _regionOverride;
    [ObservableProperty] private bool _privacyMode;
    [ObservableProperty] private bool _enableDiagnosticsLog;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _error = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(Error);

    public string SettingsPath => SettingsStore.FilePath;

    public string LogPath => DiagLog.LogPath;

    public string Version => typeof(SettingsViewModel).Assembly.GetName().Version?.ToString(3) ?? "?";

    public bool OAuthSavedInWpf => SettingsStore.SavedOAuthLogin;

    /// <summary>Events token state; the Settings page binds to it directly.</summary>
    public EventsTokenService EventsToken => EventsTokenService.Current;

    [RelayCommand]
    private void CancelEventsTokenRefresh() => EventsToken.CancelRefresh();

    [RelayCommand]
    private void OpenSolitaireInStore()
    {
        if (EventsTokenService.OpenSolitaireInStore() is { } problem)
            Error = problem;
    }

    [ObservableProperty] private bool _autoGrabEventsToken;

    partial void OnAutoGrabEventsTokenChanged(bool value) =>
        Apply(nameof(XAUSettings.AutoGrabEventsToken), () =>
        {
            S.AutoGrabEventsToken = value;
            if (value)
                EventsToken.CheckAutoGrabNow();
        });

    [ObservableProperty] private string _eventsDataStatus = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEventsDataMessage))]
    private string _eventsDataMessage = string.Empty;

    public bool HasEventsDataMessage => !string.IsNullOrEmpty(EventsDataMessage);

    public string EventsFolder => EventsUnlocker.Folder;

    private void RefreshEventsDataStatus()
    {
        var data = EventsUnlocker.Current;
        EventsDataStatus = !data.HasData
            ? "Not downloaded"
            : data.SupportedTitleCount is not { } count
                ? "Installed, but Data.json can't be read"
                : data.DataPublishedAt is { } at
                    ? $"{count} supported games · published {at.ToLocalTime():d}"
                    : $"{count} supported games";
    }

    [RelayCommand]
    private async Task UpdateEventsDataAsync()
    {
        EventsDataMessage = "Checking for new Events data...";
        try
        {
            bool updated = await EventsUnlocker.Current.UpdateDataAsync(force: false);
            EventsDataMessage = updated ? "Downloaded the latest Events data." : "The Events data is already up to date.";
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] events data update failed: {ex.GetType().Name}: {ex.Message}");
            EventsDataMessage = $"Couldn't update the Events data: {ex.Message}";
        }
        RefreshEventsDataStatus();
    }

    [RelayCommand]
    private void RestartAsAdmin()
    {
        string? problem = EventsTokenService.StartElevatedCopy();
        if (problem is null)
            Microsoft.UI.Xaml.Application.Current.Exit();
        else
            Error = problem;
    }

    public void Reload()
    {
        EventsToken.Refresh();
        AutoGrabEventsToken = S.AutoGrabEventsToken;
        RefreshEventsDataStatus();
        _loading = true;
        UnlockAllEnabled = S.UnlockAllEnabled;
        FakeSignatureEnabled = S.FakeSignatureEnabled;
        AutoSpooferEnabled = S.AutoSpooferEnabled;
        OAuthLoginEnabled = S.OAuthLogin;
        RegionOverride = S.RegionOverride;
        PrivacyMode = S.PrivacyMode;
        EnableDiagnosticsLog = S.EnableDiagnosticsLog;
        _loading = false;
    }

    partial void OnUnlockAllEnabledChanged(bool value) =>
        Apply(nameof(XAUSettings.UnlockAllEnabled), () => S.UnlockAllEnabled = value);

    partial void OnFakeSignatureEnabledChanged(bool value) =>
        Apply(nameof(XAUSettings.FakeSignatureEnabled), () => S.FakeSignatureEnabled = value);

    partial void OnAutoSpooferEnabledChanged(bool value) =>
        Apply(nameof(XAUSettings.AutoSpooferEnabled), () => S.AutoSpooferEnabled = value);

    partial void OnOAuthLoginEnabledChanged(bool value) =>
        Apply(nameof(XAUSettings.OAuthLogin), () => S.OAuthLogin = value);

    partial void OnRegionOverrideChanged(bool value) =>
        Apply(nameof(XAUSettings.RegionOverride), () =>
        {
            S.RegionOverride = value;
            Session.Current.ResetApi(); // the REST client picks its language when created
        });

    partial void OnPrivacyModeChanged(bool value) =>
        Apply(nameof(XAUSettings.PrivacyMode), () =>
        {
            S.PrivacyMode = value;
            Session.Current.RefreshPrivacy();
        });

    partial void OnEnableDiagnosticsLogChanged(bool value) =>
        Apply(nameof(XAUSettings.EnableDiagnosticsLog), () =>
        {
            S.EnableDiagnosticsLog = value;
            DiagLog.Enabled = value;
        });

    private void Apply(string key, Action change)
    {
        if (_loading)
            return;
        change();
        try
        {
            SettingsStore.Save(key);
            Error = string.Empty;
        }
        catch (Exception ex)
        {
            Error = $"Couldn't save settings: {ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenSettingsFolder() => OpenFolder(Path.GetDirectoryName(SettingsStore.FilePath));

    [RelayCommand]
    private void OpenLogFolder() => OpenFolder(Path.GetDirectoryName(DiagLog.LogPath));

    private void OpenFolder(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
            return;
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Error = $"Couldn't open {folder}: {ex.Message}";
        }
    }
}
