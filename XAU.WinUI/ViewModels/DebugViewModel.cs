using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Controls;
using XAU.Util.Logging;
using XAU.WinUI.Services;

namespace XAU.WinUI.ViewModels;

/// <summary>A labelled diagnostic value shown on the Debug page.</summary>
public sealed record DiagRow(string Label, string Value);

/// <summary>
/// Developer diagnostics for the WinUI build. Shows the live session, token, Events and catalog
/// state and the on-disk paths, and offers a few maintenance actions — including an Events-data
/// self-test, the WinUI equivalent of the WPF Debug page's "Test All Events Replacements".
/// Nothing here is secret: the auth token is reported only by length, never its value.
/// </summary>
public sealed partial class DebugViewModel : ObservableObject
{
    public static DebugViewModel Instance { get; } = new();

    private DebugViewModel()
    {
    }

    public ObservableCollection<DiagRow> Rows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReport))]
    public partial string Report { get; set; } = string.Empty;

    [ObservableProperty]
    public partial InfoBarSeverity ReportSeverity { get; set; } = InfoBarSeverity.Informational;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }

    public bool IsIdle => !IsBusy;

    public bool HasReport => !string.IsNullOrEmpty(Report);

    public void Refresh()
    {
        var s = Session.Current;
        var token = EventsTokenService.Current;
        var events = EventsUnlocker.Current;

        Rows.Clear();
        Add("Signed in", s.IsSignedIn ? "Yes" : "No");
        Add("XUID", SettingsStore.Settings.PrivacyMode ? "(hidden: privacy mode)" : (s.Xuid.Length > 0 ? s.Xuid : "-"));
        Add("Auth token", s.Xauth.Length > 0 ? $"present ({s.Xauth.Length} chars)" : "none");
        Add("Running as admin", token.IsElevated ? "Yes" : "No");
        Add("Events token", $"{token.StatusText}");
        Add("Events data", events.HasData ? $"{events.SupportedTitleCount?.ToString() ?? "?"} titles" : "not downloaded");
        Add("Games catalog", TitleDatabase.Current.IsAvailable ? "downloaded" : "not downloaded");
        Add("settings.json", SettingsStore.FilePath);
        Add("Diagnostics log", DiagLog.LogPath);
        Add("Events folder", EventsUnlocker.Folder);
    }

    private void Add(string label, string value) => Rows.Add(new DiagRow(label, value));

    [RelayCommand]
    private async Task RunEventsSelfTestAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        ShowReport("Running the Events self-test...", InfoBarSeverity.Informational);
        try
        {
            var result = await Task.Run(() => EventsUnlocker.Current.SelfTest());
            var severity = result.Broken == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning;
            string summary = $"{result.Titles} titles, {result.Achievements} achievements: {result.Unlockable} unlockable, {result.Broken} broken.";
            if (result.Problems.Count > 0)
                summary += "\n\n" + string.Join("\n", result.Problems.Take(30));
            ShowReport(summary, severity);
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] events self-test failed: {ex.GetType().Name}: {ex.Message}");
            ShowReport($"Self-test couldn't run: {ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    [RelayCommand]
    private async Task UpdateEventsDataAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        ShowReport("Checking for Events data updates...", InfoBarSeverity.Informational);
        try
        {
            bool updated = await EventsUnlocker.Current.UpdateDataAsync(force: false);
            ShowReport(updated ? "Downloaded the latest Events data." : "Events data is already up to date.", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowReport($"Couldn't update the Events data: {ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    [RelayCommand]
    private async Task UpdateCatalogAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        ShowReport("Checking for games-catalog updates...", InfoBarSeverity.Informational);
        try
        {
            bool ok = await TitleDatabase.Current.EnsureUpdatedAsync(force: true);
            ShowReport(ok ? "Games catalog is up to date." : "Couldn't download the games catalog.", ok ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (Exception ex)
        {
            ShowReport($"Couldn't update the games catalog: {ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    [RelayCommand]
    private void OpenLogFolder()
    {
        try
        {
            string folder = Path.GetDirectoryName(DiagLog.LogPath)!;
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowReport($"Couldn't open the log folder: {ex.Message}", InfoBarSeverity.Error);
        }
    }

    private void ShowReport(string message, InfoBarSeverity severity)
    {
        ReportSeverity = severity;
        Report = message;
    }
}
