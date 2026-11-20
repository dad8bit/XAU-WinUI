using System.Diagnostics;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XAU.Util.Diagnostics;
using XAU.Util.Logging;
using XAU.WinUI.Services;

namespace XAU.WinUI.ViewModels;

/// <summary>
/// Port of the WPF MiscViewModel's spoofer: fetches the title's info and stats, then keeps a
/// presence heartbeat alive every 5 minutes until stopped. Auth failures (401) trigger one
/// Xbox-app rescan; a 403 or three failures in a row stop the run with the reason shown.
/// </summary>
public sealed partial class SpooferViewModel : ObservableObject
{
    public static SpooferViewModel Instance { get; } = new();

    private static readonly Uri PlaceholderImage = new("ms-appx:///Assets/cirno.png");
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AuthRecoveryTimeout = TimeSpan.FromSeconds(60);

    // A run owns its fetches, UI updates and heartbeats from the first click onward, so a
    // pending title fetch is never mistaken for an idle spoofer.
    private CancellationTokenSource? _run;
    private bool _heartbeatStarted;
    private bool _stoppingHeartbeat;
    private string _runXuid = string.Empty;

    private SpooferViewModel()
    {
        ResetGameInfo();
    }

    private static Session Session => Session.Current;

    [ObservableProperty]
    private string _titleIdInput = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isRunning;

    [ObservableProperty]
    private string _statusText = "Spoofing not started";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    [ObservableProperty] private string _gameName = string.Empty;
    [ObservableProperty] private string _gameTitleId = string.Empty;
    [ObservableProperty] private string _gamePfn = string.Empty;
    [ObservableProperty] private string _gameType = string.Empty;
    [ObservableProperty] private string _gamePass = string.Empty;
    [ObservableProperty] private string _gameDevices = string.Empty;
    [ObservableProperty] private string _gameGamerscore = string.Empty;
    [ObservableProperty] private string _gameTimePlayed = string.Empty;
    [ObservableProperty] private Uri _gameImage = PlaceholderImage;

    public string ButtonText => IsRunning ? "Stop spoofing" : "Start spoofing";

    public bool IsIdle => !IsRunning;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);

    // ---------------------------------------------------------------- start / stop

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleAsync()
    {
        if (_stoppingHeartbeat)
            return;

        if (_run is not null)
        {
            await StopAsync();
            return;
        }

        await StartAsync();
    }

    /// <summary>Starts spoofing <paramref name="titleId"/> unless something is already running.</summary>
    public async Task StartForAsync(string titleId)
    {
        if (_run is not null || _stoppingHeartbeat)
            return;
        TitleIdInput = titleId;
        await StartAsync();
    }

    private async Task StopAsync()
    {
        var run = _run!;
        bool hadStarted = _heartbeatStarted;
        run.Cancel();
        _run = null;
        _heartbeatStarted = false;
        IsRunning = false;
        StatusText = "Spoofing not started";
        ResetGameInfo();

        // No presence exists yet if the info fetch hadn't finished.
        if (!hadStarted)
            return;

        _stoppingHeartbeat = true;
        try
        {
            await Session.Api.StopHeartbeatAsync(_runXuid);
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[SPOOF] stop heartbeat failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _stoppingHeartbeat = false;
        }
    }

    private async Task StartAsync()
    {
        ErrorMessage = string.Empty;
        string titleId = TitleIdInput.Trim();
        if (!Session.IsSignedIn)
        {
            ErrorMessage = "Sign in on the Home page first.";
            return;
        }
        if (!ulong.TryParse(titleId, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            ErrorMessage = "Enter a numeric title ID, or pick a game from the search box.";
            return;
        }

        var run = new CancellationTokenSource();
        _run = run; // reserve the run before either fetch can yield
        _runXuid = Session.Xuid;
        IsRunning = true;
        StatusText = "Fetching game info...";

        try
        {
            // These API methods take no cancellation token; a stale completion is ignored.
            var info = await Session.Api.GetGameTitleAsync(_runXuid, titleId);
            if (!IsCurrent(run))
                return;
            var stats = await Session.Api.GetGameStatsAsync(_runXuid, titleId);
            if (!IsCurrent(run))
                return;

            var title = info?.Titles?.FirstOrDefault();
            if (title is null || stats is null)
            {
                Abort(run, "Spoofing not started", "Couldn't get info or stats for that title ID.");
                return;
            }

            ShowGameInfo(title, stats);
            _heartbeatStarted = true;
            StatusText = $"Spoofing {title.Name}";
            DiagLog.Write($"[SPOOF] starting spoof loop: titleId={titleId} name={title.Name}");
            await RunHeartbeatLoopAsync(run, titleId, title.Name);
        }
        catch (Exception ex)
        {
            if (IsCurrent(run))
            {
                DiagLog.Write($"[SPOOF] game fetch failed: {ex.GetType().Name}: {ex.Message}");
                Abort(run, "Spoofing not started", $"The request failed: {ex.Message}");
            }
        }
    }

    private async Task RunHeartbeatLoopAsync(CancellationTokenSource run, string titleId, string titleName)
    {
        var watch = Stopwatch.StartNew();
        string xuid = _runXuid;
        int failures = 0;
        bool attemptedAuthRecovery = false;
        TimeSpan nextHeartbeat = TimeSpan.Zero;

        try
        {
            while (IsCurrent(run))
            {
                if (Session.Xuid != xuid)
                {
                    Abort(run, "Spoofing stopped: the signed-in account changed.");
                    break;
                }

                if (watch.Elapsed >= nextHeartbeat)
                {
                    try
                    {
                        await Session.Api.SendHeartbeatAsync(xuid, titleId, run.Token).WaitAsync(run.Token);
                        if (!IsCurrent(run))
                            break;
                        failures = 0;
                        nextHeartbeat = watch.Elapsed + HeartbeatInterval;
                    }
                    catch (OperationCanceledException) when (run.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        if (!IsCurrent(run))
                            break;

                        var status = (ex as HttpRequestException)?.StatusCode;
                        if (status == HttpStatusCode.Unauthorized)
                        {
                            if (attemptedAuthRecovery)
                            {
                                Abort(run, "Spoofing stopped: the refreshed token was also rejected (401).");
                                break;
                            }
                            attemptedAuthRecovery = true;
                            string rejected = Session.Xauth;
                            StatusText = "Spoofing paused: refreshing sign-in...";
                            bool refreshed = false;
                            try
                            {
                                refreshed = await SpoofAuthRecovery.WaitForFreshTokenAsync(
                                    () => Session.RecoverAsync(rejected),
                                    () => Session.IsSignedIn && Session.Xauth != rejected && Session.Xuid == xuid,
                                    AuthRecoveryTimeout, run.Token);
                            }
                            catch (OperationCanceledException) when (run.IsCancellationRequested)
                            {
                                break;
                            }
                            catch (Exception recoveryError)
                            {
                                DiagLog.Write($"[SPOOF] auth recovery failed: {recoveryError.GetType().Name}");
                            }
                            if (!IsCurrent(run))
                                break;
                            if (!refreshed)
                            {
                                Abort(run, "Spoofing stopped: sign-in could not be refreshed. Sign in again and restart.");
                                break;
                            }
                            failures = 0;
                            nextHeartbeat = watch.Elapsed;
                            continue;
                        }

                        failures++;
                        DiagLog.Write($"[SPOOF] heartbeat failed ({failures} consecutive): {ex.GetType().Name}: {ex.Message}");
                        if (status == HttpStatusCode.Forbidden || failures >= 3)
                        {
                            Abort(run, status == HttpStatusCode.Forbidden
                                ? "Spoofing stopped: heartbeat rejected (403 Forbidden)."
                                : "Spoofing stopped: heartbeats keep failing. Check your connection and try again.");
                            break;
                        }
                        nextHeartbeat = watch.Elapsed + TimeSpan.FromSeconds(1);
                    }
                }

                if (!IsCurrent(run))
                    break;
                StatusText = $"Spoofing {titleName} for {watch.Elapsed:hh\\:mm\\:ss}";
                await Task.Delay(TimeSpan.FromSeconds(1), run.Token);
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested)
        {
            // Stopped or aborted.
        }
        finally
        {
            DiagLog.Write($"[SPOOF] spoof loop for '{titleName}' (titleId={titleId}) ended.");
        }
    }

    /// <summary>Best-effort presence cleanup when the window closes. Safe to block on.</summary>
    public void StopOnExit()
    {
        if (_run is null || !_heartbeatStarted)
            return;
        _run.Cancel();
        _run = null;
        string xuid = _runXuid;
        try
        {
            // Run off the UI thread so the API's awaits can't deadlock on the blocked dispatcher.
            Task.Run(() => Session.Api.StopHeartbeatAsync(xuid)).Wait(TimeSpan.FromSeconds(3));
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[SPOOF] stop on exit failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- helpers

    private bool IsCurrent(CancellationTokenSource run) =>
        ReferenceEquals(_run, run) && !run.IsCancellationRequested;

    private void Abort(CancellationTokenSource run, string status, string? error = null)
    {
        if (!IsCurrent(run))
            return;
        run.Cancel();
        _run = null;
        _heartbeatStarted = false;
        IsRunning = false;
        StatusText = status;
        if (error is not null)
        {
            ErrorMessage = error;
            ResetGameInfo();
        }
        DiagLog.Write($"[SPOOF] aborted: {status}");
    }

    private void ShowGameInfo(XboxTitle title, GameStatsResponse stats)
    {
        GameName = title.Name;
        GameTitleId = title.TitleId ?? string.Empty;
        GamePfn = title.Pfn ?? string.Empty;
        GameType = title.Type ?? string.Empty;
        GamePass = title.GamePass?.IsGamePass == true ? "Yes" : "No";
        GameDevices = string.Join(", ", title.Devices);
        GameGamerscore = title.Achievement is { } a ? $"{a.CurrentGamerscore} / {a.TotalGamerscore}" : "?";
        GameImage = Uri.TryCreate(title.DisplayImage, UriKind.Absolute, out var image) ? image : PlaceholderImage;

        double minutes = MinutesPlayed(stats);
        if (minutes >= 0)
        {
            var played = TimeSpan.FromMinutes(minutes);
            GameTimePlayed = $"{played.Days} days, {played.Hours} hours, {played.Minutes} minutes";
        }
        else
        {
            bool empty = stats.StatListsCollection is null || stats.StatListsCollection.Count == 0;
            GameTimePlayed = empty ? "Unavailable (stats empty)" : "Unknown";
        }
    }

    private void ResetGameInfo()
    {
        GameName = "No game selected";
        GameTitleId = GamePfn = GameType = GamePass = GameDevices = GameGamerscore = GameTimePlayed = "-";
        GameImage = PlaceholderImage;
    }

    /// <summary>
    /// Same rule as the WPF app: the stats batch can carry several MinutesPlayed buckets
    /// (all-time plus slices); pick by statistic name and keep the largest.
    /// </summary>
    private static double MinutesPlayed(GameStatsResponse response)
    {
        double best = -1;
        foreach (var list in response.StatListsCollection ?? Enumerable.Empty<StatListCollection>())
        {
            foreach (var stat in list?.Stats ?? Enumerable.Empty<Stat>())
            {
                if (stat is null || !string.Equals(stat.Name?.Trim(), "MinutesPlayed", StringComparison.OrdinalIgnoreCase))
                    continue;
                if ((TryParse(stat.Value, out double value)
                        || TryParseAny(stat.Properties, out value)
                        || TryParseAny(stat.GroupProperties, out value))
                    && value > best)
                {
                    best = value;
                }
            }
        }
        return best;
    }

    private static bool TryParse(string? s, out double value)
    {
        value = 0;
        return !string.IsNullOrWhiteSpace(s) && double.TryParse(s.Trim(),
            NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryParseAny(Dictionary<string, object>? props, out double value)
    {
        value = 0;
        if (props is null)
            return false;
        foreach (var kv in props)
        {
            if (TryParse(kv.Value?.ToString(), out value))
                return true;
        }
        return false;
    }
}
