using System.Net.Http;
using XAU.Util.Logging;
using XboxAuthNet.OAuth;
using XboxAuthNet.OAuth.CodeFlow;
using XboxAuthNet.XboxLive;
using XboxAuthNet.XboxLive.Requests;

namespace XAU.WinUI.Services;

/// <summary>
/// Microsoft-account (OAuth) sign-in, mirroring the WPF HomeViewModel OAuth path: an interactive
/// code-flow login in a WebView2 window, then a device token + SISU exchange that yields the same
/// XBL3.0 XAUTH string the memory scan produces. Off by default; the Xbox-app memory scan is the
/// default sign-in because OAuth presence has limitations.
/// </summary>
public sealed class OAuthService
{
    public static OAuthService Current { get; } = new();

    private readonly HttpClient _http = new();
    private CodeFlowAuthenticator? _oauth;
    private XboxSignedClient? _signedClient;

    private OAuthService()
    {
    }

    private void EnsureInitialized()
    {
        if (_oauth is not null)
            return;
        var apiClient = new CodeFlowLiveApiClient(XboxGameTitles.XboxAppPC, XboxAuthConstants.XboxScope, _http);
        _signedClient = new XboxSignedClient(_http);
        // Build() captures SynchronizationContext.Current for the WebUI; the WinUI WebUI uses the
        // dispatcher set on PlatformManager instead, so building off the UI thread is fine.
        _oauth = new CodeFlowBuilder(apiClient)
            .WithUITitle("Sign in to Xbox")
            .Build();
    }

    /// <summary>
    /// Runs the interactive Microsoft sign-in and returns the resulting XBL3.0 token with its
    /// XUID and gamertag. Throws on cancellation or failure.
    /// </summary>
    public async Task<(string Xauth, string Xuid, string? Gamertag)> SignInAsync(CancellationToken cancellationToken = default)
    {
        EnsureInitialized();
        MicrosoftOAuthResponse response = await _oauth!.AuthenticateInteractively(cancellationToken);
        if (string.IsNullOrWhiteSpace(response.AccessToken))
            throw new InvalidOperationException("Microsoft sign-in returned no access token.");
        return await GenerateXboxTokenAsync(response);
    }

    private async Task<(string, string, string?)> GenerateXboxTokenAsync(MicrosoftOAuthResponse response)
    {
        var deviceToken = await _signedClient!.RequestDeviceToken(XboxDeviceTypes.Win32, "0.0.0");
        var sisu = await _signedClient.SisuAuth(new XboxSisuAuthRequest
        {
            AccessToken = response.AccessToken,
            ClientId = XboxGameTitles.XboxAppPC,
            DeviceToken = deviceToken.Token,
            RelyingParty = XboxAuthConstants.XboxLiveRelyingParty,
        });

        var claims = sisu?.AuthorizationToken?.XuiClaims;
        if (claims is null || string.IsNullOrWhiteSpace(claims.UserHash)
            || string.IsNullOrWhiteSpace(claims.XboxUserId) || string.IsNullOrWhiteSpace(sisu!.AuthorizationToken!.Token))
        {
            throw new InvalidOperationException("Xbox sign-in (SISU) returned incomplete authorization claims.");
        }

        string xauth = $"XBL3.0 x={claims.UserHash};{sisu.AuthorizationToken.Token}";
        DiagLog.Write($"[WINUI] oauth sign-in produced a token (xuid set, len={xauth.Length})");
        return (xauth, claims.XboxUserId, claims.Gamertag);
    }
}
