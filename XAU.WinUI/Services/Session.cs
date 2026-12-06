using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using XAU.Services.Spoofer;
using XAU.Util.Logging;

namespace XAU.WinUI.Services;

/// <summary>
/// The signed-in Xbox session: finds the XBL3.0 token in the running Xbox app's memory, proves
/// it against the profile API, and exposes token, XUID and gamertag to the rest of the app.
/// Same approach as the headless XauSpoofCli and the WPF app's memory-scan login.
///
/// All members are meant to be used from the UI thread; the memory scan itself runs on the
/// thread pool.
/// </summary>
public sealed partial class Session : ObservableObject
{
    public static Session Current { get; } = new();

    private static readonly string[] XboxAppProcesses = { "XboxPcAppFT", "XboxPcApp" };

    private readonly PresenceSpoofClient _profileClient = new();
    private XboxRestAPI? _api;

    private Session()
    {
    }

    /// <summary>Shared REST client. It always reads the token from this session at call time.</summary>
    public XboxRestAPI Api => _api ??= new XboxRestAPI(string.Empty);

    /// <summary>Recreates the REST client on next use (e.g. after the language setting changed).</summary>
    public void ResetApi() => _api = null;

    [ObservableProperty]
    public partial string Xauth { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownXuid))]
    public partial string Xuid { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownGamertag))]
    public partial string Gamertag { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut))]
    public partial bool IsSignedIn { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Not signed in. Open the Xbox app, sign in there, then press Sign in.";

    public bool IsSignedOut => !IsSignedIn;

    private static bool Private => SettingsStore.Settings.PrivacyMode;

    /// <summary>Gamertag for display; hidden in privacy mode.</summary>
    public string ShownGamertag => Private && Gamertag.Length > 0 ? "Hidden (privacy mode)" : Gamertag;

    /// <summary>XUID for display; hidden in privacy mode.</summary>
    public string ShownXuid => Private ? string.Empty : Xuid;

    public void RefreshPrivacy()
    {
        OnPropertyChanged(nameof(ShownGamertag));
        OnPropertyChanged(nameof(ShownXuid));
        if (IsSignedIn)
            Status = $"Signed in as {ShownGamertag}.";
    }

    public bool IsIdle => !IsBusy;

    [RelayCommand]
    private async Task SignInAsync()
    {
        await TrySignInAsync(rejectedToken: null);
    }

    /// <summary>
    /// Signs in with a Microsoft account (OAuth) through a WebView2 login window, instead of the
    /// Xbox-app memory scan. Available when "Microsoft account sign-in" is enabled in Settings.
    /// </summary>
    [RelayCommand]
    private async Task SignInWithMicrosoftAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        Status = "Opening Microsoft sign-in...";
        try
        {
            var (xauth, xuid, gamertag) = await OAuthService.Current.SignInAsync();
            Xauth = xauth;
            Xuid = xuid;
            IsSignedIn = true;
            Gamertag = !string.IsNullOrWhiteSpace(gamertag) ? gamertag! : (await TryGetGamertagAsync() ?? xuid);
            Status = $"Signed in as {ShownGamertag}.";
            DiagLog.Write("[WINUI] signed in via Microsoft account");
        }
        catch (OperationCanceledException)
        {
            SignOut("Microsoft sign-in was cancelled.");
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] oauth sign-in failed: {ex.GetType().Name}: {ex.Message}");
            SignOut($"Microsoft sign-in failed: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Called after the Xbox services rejected <paramref name="rejectedToken"/> (HTTP 401):
    /// rescans the Xbox app and only accepts a different token that still authenticates.
    /// </summary>
    public Task<bool> RecoverAsync(string rejectedToken) => TrySignInAsync(rejectedToken);

    private async Task<bool> TrySignInAsync(string? rejectedToken)
    {
        if (IsBusy)
            return false;

        IsBusy = true;
        Status = "Looking for the Xbox app...";
        try
        {
            var (attached, candidates) = await Task.Run(() => ScanXboxAppAsync());
            if (!attached)
            {
                SignOut("The Xbox app is not running. Start it, sign in, then try again.");
                return false;
            }

            var ordered = candidates
                .OrderByDescending(c => c.plausible)
                .ThenByDescending(c => c.frequency)
                .Select(c => PresenceSpoofClient.SanitizeXauth(c.token))
                .Where(t => !string.IsNullOrEmpty(t) && t != rejectedToken)
                .Distinct()
                .ToList();

            if (ordered.Count == 0)
            {
                SignOut("No sign-in token found in the Xbox app. Make sure you're signed in there, open a page in it, then retry.");
                return false;
            }

            Status = $"Checking {ordered.Count} token candidate(s)...";
            foreach (var token in ordered)
            {
                string? xuid;
                try
                {
                    xuid = await _profileClient.ResolveXuidAsync(token);
                }
                catch (Exception ex)
                {
                    DiagLog.Write($"[WINUI] profile check failed: {ex.GetType().Name}: {ex.Message}");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(xuid))
                    continue;

                Xauth = token;
                Xuid = xuid;
                IsSignedIn = true;
                Gamertag = await TryGetGamertagAsync() ?? xuid;
                Status = $"Signed in as {ShownGamertag}.";
                DiagLog.Write($"[WINUI] signed in (token len={token.Length})");
                return true;
            }

            SignOut("Tokens were found, but the Xbox services rejected all of them. Restart the Xbox app and retry.");
            return false;
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] sign-in failed: {ex.GetType().Name}: {ex.Message}");
            SignOut($"Sign-in failed: {ex.Message}");
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static async Task<(bool attached, List<(string token, int frequency, bool plausible)> candidates)> ScanXboxAppAsync()
    {
        bool attached = false;
        var candidates = new List<(string token, int frequency, bool plausible)>();
        foreach (var process in XboxAppProcesses)
        {
            var scanner = new XauTokenScanner(process);
            if (!scanner.Attach())
                continue;
            attached = true;
            candidates.AddRange(await scanner.ScanAsync(keepRaw: true));
        }
        return (attached, candidates);
    }

    private async Task<string?> TryGetGamertagAsync()
    {
        try
        {
            var profile = await Api.GetBasicProfileAsync();
            return profile?.ProfileUsers.FirstOrDefault()?.Settings
                .FirstOrDefault(s => string.Equals(s.Id, "Gamertag", StringComparison.OrdinalIgnoreCase))?.Value;
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] gamertag lookup failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private void SignOut(string status)
    {
        Xauth = string.Empty;
        Xuid = string.Empty;
        Gamertag = string.Empty;
        IsSignedIn = false;
        Status = status;
    }
}
