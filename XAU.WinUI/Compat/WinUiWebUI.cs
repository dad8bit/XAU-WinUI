using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using XAU.Util.Logging;
using XboxAuthNet.OAuth.CodeFlow;

namespace XAU.WinUI.Compat;

/// <summary>
/// WinUI implementation of XboxAuthNet's <see cref="IWebUI"/>, replacing the WPF/WinForms
/// WebView2 login window. Hosts a <see cref="WebView2"/> in a secondary window, navigates it to
/// the Microsoft sign-in URL, and watches each navigation: when the redirect carries the auth
/// code (via the URL checker), it cancels the navigation, keeps the result and closes the window.
/// Mirrors the WPF WinFormsPanelWithWebView2 flow. Needs the Evergreen WebView2 runtime, same as
/// the WPF app.
/// </summary>
internal sealed class WinUiWebUI : IWebUI
{
    private readonly DispatcherQueue _dispatcher;

    public WinUiWebUI(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public Task<CodeFlowAuthorizationResult> DisplayDialogAndInterceptUri(
        Uri uri, ICodeFlowUrlChecker uriChecker, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<CodeFlowAuthorizationResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        if (!_dispatcher.TryEnqueue(() => _ = ShowAsync(uri, uriChecker, tcs, cancellationToken)))
            tcs.TrySetException(new InvalidOperationException("The UI thread is not available for sign-in."));

        return tcs.Task;
    }

    public Task DisplayDialogAndNavigateUri(Uri uri, CancellationToken cancellationToken)
    {
        // Used for sign-out: just load the URL briefly, then close. Interception isn't needed.
        var tcs = new TaskCompletionSource<CodeFlowAuthorizationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_dispatcher.TryEnqueue(() => _ = ShowAsync(uri, uriChecker: null, tcs, cancellationToken, navigateOnly: true)))
            tcs.TrySetException(new InvalidOperationException("The UI thread is not available for sign-out."));
        return tcs.Task;
    }

    private async Task ShowAsync(Uri uri, ICodeFlowUrlChecker? uriChecker,
        TaskCompletionSource<CodeFlowAuthorizationResult> tcs, CancellationToken cancellationToken, bool navigateOnly = false)
    {
        Window? window = null;
        CancellationTokenRegistration registration = default;
        try
        {
            var web = new WebView2();
            window = new Window
            {
                Title = navigateOnly ? "Signing out…" : "Sign in to Xbox",
                Content = web,
            };
            window.AppWindow?.Resize(new global::Windows.Graphics.SizeInt32(560, 760));

            CodeFlowAuthorizationResult result = default;
            bool captured = false;

            web.NavigationStarting += (_, e) =>
            {
                if (uriChecker is null || string.IsNullOrEmpty(e.Uri))
                    return;
                try
                {
                    var check = uriChecker.GetAuthCodeResult(new Uri(e.Uri));
                    if (!check.IsEmpty)
                    {
                        result = check;
                        captured = true;
                        e.Cancel = true;
                        window?.Close();
                    }
                }
                catch (Exception ex)
                {
                    DiagLog.Write($"[WINUI] oauth url check failed: {ex.GetType().Name}: {ex.Message}");
                }
            };

            window.Closed += (_, _) =>
            {
                registration.Dispose();
                if (navigateOnly)
                    tcs.TrySetResult(default);
                else if (captured)
                    tcs.TrySetResult(result);
                else
                    tcs.TrySetException(new OperationCanceledException("The sign-in window was closed before completing."));
            };

            registration = cancellationToken.Register(() => _dispatcher.TryEnqueue(() => window?.Close()));

            await web.EnsureCoreWebView2Async();
            var settings = web.CoreWebView2.Settings;
            settings.AreDevToolsEnabled = false;
            settings.AreDefaultContextMenusEnabled = false;
            settings.IsZoomControlEnabled = false;
            web.Source = uri;
            window.Activate();
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] oauth web ui failed: {ex.GetType().Name}: {ex.Message}");
            registration.Dispose();
            window?.Close();
            tcs.TrySetException(ex);
        }
    }
}
