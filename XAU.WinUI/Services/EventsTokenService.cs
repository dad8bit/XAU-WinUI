using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Dispatching;
using XAU.Util.Etw;
using XAU.Util.Logging;
using LegacyHome = XAU.ViewModels.Pages.HomeViewModel;

namespace XAU.WinUI.Services;

/// <summary>
/// The events token used to unlock event-based achievements. Port of the WPF app's
/// HomeViewModel "EventsToken" region: the token is cached in settings.json
/// (CachedEventsToken / EventsTokenObtainedAt / EventsUserHash, shared with the WPF app) and
/// refreshed by launching Solitaire and reading its telemetry ticket out of an ETW network
/// trace, which needs administrator rights.
///
/// Members are meant to be used from the UI thread; the capture itself runs on the thread pool.
/// The token is never shown or logged.
/// </summary>
public sealed partial class EventsTokenService : ObservableObject
{
    public static EventsTokenService Current { get; } = new();

    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromMinutes(2);

    private string? _token;
    private DateTime? _obtainedAtUtc;
    private string? _ownerXuid;
    private CancellationTokenSource? _refreshCts;
    private bool _userCancelled;

    // Auto-grab (WPF's "auto grab events token"): a UI-thread timer that keeps the token fresh
    // when the setting is on. The capture itself still runs off-thread inside RefreshTokenAsync.
    private readonly DispatcherQueue? _dispatcher = DispatcherQueue.GetForCurrentThread();
    private DispatcherQueueTimer? _autoGrabTimer;
    private DateTime _lastAutoAttemptUtc = DateTime.MinValue;
    private static readonly TimeSpan AutoGrabRetryInterval = TimeSpan.FromMinutes(10);

    private EventsTokenService()
    {
        IsElevated = CheckElevated();
        Session.Current.PropertyChanged += OnSessionChanged;
    }

    /// <summary>
    /// Starts the background auto-grab timer (call once at startup, on the UI thread). While the
    /// AutoGrabEventsToken setting is on and the process is elevated and signed in, it re-captures
    /// the events token whenever it's missing or expired, at most once every 10 minutes.
    /// </summary>
    public void StartAutoGrab()
    {
        if (_dispatcher is null || _autoGrabTimer is not null)
            return;
        _autoGrabTimer = _dispatcher.CreateTimer();
        _autoGrabTimer.Interval = TimeSpan.FromMinutes(1);
        _autoGrabTimer.IsRepeating = true;
        _autoGrabTimer.Tick += (_, _) => AutoGrabTick();
        _autoGrabTimer.Start();
        AutoGrabTick();
    }

    /// <summary>Re-checks the auto-grab conditions now (e.g. right after the setting is toggled on).</summary>
    public void CheckAutoGrabNow() => _dispatcher?.TryEnqueue(AutoGrabTick);

    private void AutoGrabTick()
    {
        if (!SettingsStore.Settings.AutoGrabEventsToken || !IsElevated || IsRefreshing
            || !Session.Current.IsSignedIn || State == EventsTokenState.Valid)
            return;
        if (DateTime.UtcNow - _lastAutoAttemptUtc < AutoGrabRetryInterval)
            return;
        _lastAutoAttemptUtc = DateTime.UtcNow;
        LegacyHome.EventsLog($"[WINUI] auto-grab: token is {State}, capturing...");
        _ = RefreshTokenAsync();
    }

    /// <summary>ETW tracing (netsh / logman) only works from an elevated process.</summary>
    public bool IsElevated { get; }

    public bool IsNotElevated => !IsElevated;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefresh))]
    public partial bool IsRefreshing { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRefreshMessage))]
    public partial string RefreshMessage { get; set; } = string.Empty;

    public bool HasRefreshMessage => !string.IsNullOrEmpty(RefreshMessage);

    public bool CanRefresh => IsElevated && !IsRefreshing && Session.Current.IsSignedIn;

    public EventsTokenState State =>
        EventsTokenPolicy.Evaluate(_token, _obtainedAtUtc, _ownerXuid, Session.Current.Xuid, DateTime.UtcNow);

    /// <summary>The token if it can be used right now for the signed-in account, else null.</summary>
    public string? UsableToken => State == EventsTokenState.Valid ? _token : null;

    public string StatusText => State switch
    {
        EventsTokenState.Valid => "Valid",
        EventsTokenState.Expired => "Expired",
        EventsTokenState.InvalidFormat => "Invalid format",
        EventsTokenState.OtherAccount => "Belongs to another account",
        _ => "No token",
    };

    /// <summary>Why the token can't be used, phrased for an error message. Empty when it can.</summary>
    public string Problem => State switch
    {
        EventsTokenState.Valid => string.Empty,
        EventsTokenState.Expired => "Your events token has expired.",
        EventsTokenState.InvalidFormat => "The saved events token isn't in the expected format.",
        EventsTokenState.OtherAccount => "The saved events token was captured for a different Xbox account.",
        _ => "You don't have an events token yet.",
    };

    public Microsoft.UI.Xaml.Controls.InfoBarSeverity StatusSeverity => State switch
    {
        EventsTokenState.Valid => Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success,
        EventsTokenState.None => Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational,
        _ => Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning,
    };

    public string CreatedText => _token is not null && _obtainedAtUtc is { } at ? at.ToLocalTime().ToString("g") : "N/A";

    public string ExpiresText => _token is not null && EventsTokenPolicy.ExpiresAt(_obtainedAtUtc) is { } at ? at.ToLocalTime().ToString("g") : "N/A";

    /// <summary>Picks up the token the WPF app (or an earlier run) cached in settings.json.</summary>
    public void LoadFromSettings()
    {
        var s = SettingsStore.Settings;
        _token = s.CachedEventsToken;
        _obtainedAtUtc = s.EventsTokenObtainedAt is { } at
            ? at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : DateTime.SpecifyKind(at, DateTimeKind.Utc)
            : null;
        _ownerXuid = s.EventsUserHash;
        LegacyHome.EventsLog($"[WINUI] cached events token: {State}");
        NotifyStateChanged();
    }

    /// <summary>Re-evaluates expiry (it's time based), e.g. when a page is shown.</summary>
    public void Refresh() => NotifyStateChanged();

    /// <summary>
    /// Launches Solitaire (if needed), captures its telemetry and extracts a fresh events token.
    /// Returns true when a token was captured and saved.
    /// </summary>
    public async Task<bool> RefreshTokenAsync()
    {
        if (!CanRefresh)
        {
            RefreshMessage = !IsElevated
                ? "Refreshing the events token needs administrator rights. Restart XAU as administrator first."
                : !Session.Current.IsSignedIn ? "Sign in on the Home page first." : string.Empty;
            return false;
        }

        string xuid = Session.Current.Xuid;
        IsRefreshing = true;
        RefreshMessage = "Launching Solitaire and watching its network traffic. Flipping a card speeds this up. This can take up to two minutes.";
        _userCancelled = false;
        IsSolitaireMissing = false;
        _refreshCts = new CancellationTokenSource(CaptureTimeout);
        var cancel = _refreshCts.Token;
        try
        {
            string? captured = await Task.Run(() => SolitaireCapture.Grab(cancel), cancel);

            if (Session.Current.Xuid != xuid)
            {
                RefreshMessage = "You signed in as someone else during the capture, so the token was discarded.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(captured))
            {
                RefreshMessage = _userCancelled
                    ? "Cancelled."
                    : cancel.IsCancellationRequested
                        ? "Timed out before a token was found. Open Solitaire, flip a card, then try again."
                        : "No events token found. Make sure you're signed in to Solitaire with this account, flip a card, then try again.";
                return false;
            }

            _token = captured;
            _obtainedAtUtc = DateTime.UtcNow;
            _ownerXuid = xuid;
            Persist();
            RefreshMessage = "Got a new events token.";
            return true;
        }
        catch (OperationCanceledException)
        {
            RefreshMessage = _userCancelled ? "Cancelled." : "Timed out before a token was found.";
            return false;
        }
        catch (SolitaireMissingException ex)
        {
            IsSolitaireMissing = true;
            RefreshMessage = ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            LegacyHome.EventsLog($"[WINUI] events token refresh failed: {ex.GetType().Name}");
            RefreshMessage = $"Couldn't refresh the events token: {ex.Message}";
            return false;
        }
        finally
        {
            _refreshCts?.Dispose();
            _refreshCts = null;
            IsRefreshing = false;
            NotifyStateChanged();
        }
    }

    public void CancelRefresh()
    {
        if (_refreshCts is null)
            return;
        _userCancelled = true;
        _refreshCts.Cancel();
    }

    /// <summary>
    /// Starts an elevated copy of XAU. Returns null on success (the caller should then exit),
    /// otherwise why it didn't start.
    /// </summary>
    public static string? StartElevatedCopy()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = Environment.ProcessPath!,
                WorkingDirectory = AppContext.BaseDirectory,
                UseShellExecute = true,
                Verb = "runas",
            });
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED: UAC prompt declined
        {
            return "The administrator prompt was cancelled.";
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] elevated restart failed: {ex.GetType().Name}: {ex.Message}");
            return $"Couldn't restart as administrator: {ex.Message}";
        }
    }

    private void Persist()
    {
        var s = SettingsStore.Settings;
        s.CachedEventsToken = _token;
        s.EventsTokenObtainedAt = _obtainedAtUtc;
        s.EventsUserHash = _ownerXuid;
        try
        {
            SettingsStore.Save(nameof(XAUSettings.CachedEventsToken), nameof(XAUSettings.EventsTokenObtainedAt),
                nameof(XAUSettings.EventsUserHash));
        }
        catch (Exception ex)
        {
            // The token still works for this session; it just won't survive a restart.
            RefreshMessage = $"Got a new events token, but couldn't save it to settings.json: {ex.Message}";
        }
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Session.Xuid) or nameof(Session.IsSignedIn))
            NotifyStateChanged();
    }

    private void NotifyStateChanged()
    {
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(UsableToken));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusSeverity));
        OnPropertyChanged(nameof(Problem));
        OnPropertyChanged(nameof(CreatedText));
        OnPropertyChanged(nameof(ExpiresText));
        OnPropertyChanged(nameof(CanRefresh));
    }

    private static bool CheckElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private const string SolitairePackageFamily = "Microsoft.MicrosoftSolitaireCollection_8wekyb3d8bbwe";

    /// <summary>Microsoft Store page for Microsoft Solitaire Collection.</summary>
    private const string SolitaireStoreUri = "ms-windows-store://pdp/?productid=9WZDNCRFHWD2";

    private sealed class SolitaireMissingException : Exception
    {
        public SolitaireMissingException() : base(SolitaireCapture.NotInstalledMessage)
        {
        }
    }

    [ObservableProperty]
    public partial bool IsSolitaireMissing { get; set; }

    /// <summary>Opens Solitaire's Microsoft Store page. Returns an error message, or null.</summary>
    public static string? OpenSolitaireInStore()
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = SolitaireStoreUri, UseShellExecute = true });
            return null;
        }
        catch (Exception ex)
        {
            return $"Couldn't open the Microsoft Store: {ex.Message}";
        }
    }

    /// <summary>Port of HomeViewModel.GrabEventsTokenFromSolitaire (WPF).</summary>
    private static class SolitaireCapture
    {
        // ETW sessions are process-wide; never run two captures at once.
        private static readonly SemaphoreSlim Gate = new(1, 1);

        public static string? Grab(CancellationToken cancel)
        {
            if (!Gate.Wait(0))
                return null;
            try
            {
                return GrabCore(cancel);
            }
            finally
            {
                Gate.Release();
            }
        }

        private static bool SolitaireRunning() => Process.GetProcessesByName(ProcessNames.Solitaire).Length > 0;

        public const string NotInstalledMessage =
            "Microsoft Solitaire Collection isn't installed. XAU reads the events token from its traffic, so install it from the Microsoft Store (it's free), open it once and sign in with this Xbox account, then try again.";

        /// <summary>
        /// True when Solitaire is installed for this user. If the check itself fails, assume it
        /// is and let the launch report the problem.
        /// </summary>
        public static bool SolitaireInstalled()
        {
            try
            {
                var packages = new global::Windows.Management.Deployment.PackageManager()
                    .FindPackagesForUser(string.Empty, SolitairePackageFamily);
                return packages.Any();
            }
            catch (Exception ex)
            {
                LegacyHome.EventsLog($"[WINUI] Solitaire install check failed: {ex.GetType().Name}");
                return true;
            }
        }

        private static string? GrabCore(CancellationToken cancel)
        {
            bool alreadyRunning = SolitaireRunning();
            bool launchedByUs = false;
            string? method = null;
            bool traceRunning = false;
            LegacyHome.EventsLog($"[WINUI] Solitaire already running: {alreadyRunning}");
            if (!alreadyRunning && !SolitaireInstalled())
                throw new SolitaireMissingException();
            try
            {
                cancel.ThrowIfCancellationRequested();
                // Start tracing before launching Solitaire so its first telemetry is captured.
                EtwTokenCapture.Cleanup();
                method = EtwTokenCapture.Start();
                if (method is null)
                    throw new InvalidOperationException("Windows refused to start a network trace. Is XAU running as administrator?");
                traceRunning = true;

                if (!alreadyRunning)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo { UseShellExecute = true, FileName = AppLaunchUris.Solitaire });
                    }
                    catch (Win32Exception ex) when (ex.NativeErrorCode == 2) // ERROR_FILE_NOT_FOUND
                    {
                        throw new SolitaireMissingException();
                    }
                    launchedByUs = true;
                    for (int i = 0; i < 15 && !SolitaireRunning(); i++)
                    {
                        if (cancel.WaitHandle.WaitOne(1000))
                            return null;
                    }
                    if (!SolitaireRunning())
                        throw new InvalidOperationException("Solitaire didn't start. Install Microsoft Solitaire Collection from the Store and try again.");
                }

                LegacyHome.EventsLog("[WINUI] waiting 25s for Xbox Live init and telemetry");
                if (cancel.WaitHandle.WaitOne(25000))
                    return null;
                EtwTokenCapture.Stop(method);
                traceRunning = false;
                if (cancel.WaitHandle.WaitOne(2000))
                    return null;
                string? captured = EtwTokenCapture.ExtractTokens();
                EtwTokenCapture.CleanupFiles();
                if (!string.IsNullOrWhiteSpace(captured))
                    return captured;

                int attempt = 0;
                while (!cancel.IsCancellationRequested && SolitaireRunning())
                {
                    attempt++;
                    LegacyHome.EventsLog($"[WINUI] capture attempt {attempt}");
                    captured = EtwTokenCapture.Capture(20);
                    if (!string.IsNullOrWhiteSpace(captured))
                        return captured;
                    if (cancel.WaitHandle.WaitOne(3000))
                        break;
                }
                return null;
            }
            finally
            {
                if (traceRunning && method is not null)
                    EtwTokenCapture.Stop(method);
                EtwTokenCapture.CleanupFiles();
                if (launchedByUs)
                {
                    foreach (var process in Process.GetProcessesByName(ProcessNames.Solitaire))
                    {
                        try
                        {
                            process.Kill();
                        }
                        catch
                        {
                            // Already gone.
                        }
                    }
                }
            }
        }
    }
}
