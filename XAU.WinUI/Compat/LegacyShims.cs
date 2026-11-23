// Compatibility shims so the shared core (linked from ..\XAU) compiles without the WPF app.
//
// A handful of core files reach into the WPF app's view models for global state:
//   - Networking\XboxRestApi.cs  -> HomeViewModel.XAUTH / .Settings / .EventsLog
//   - Util\Etw\EtwTokenCapture.cs -> HomeViewModel.EventsLog
//   - XboxRestApi.cs also has `using XAU.ViewModels.Windows;`
// and XboxAuthNet's CodeFlowBuilder asks PlatformManager for a WinForms login window.
//
// Rather than editing those upstream files (which would make every upstream merge conflict),
// this project provides types with the same names that forward to the WinUI app's own state.
// If upstream ever moves that state out of HomeViewModel, delete the matching shim.

using XAU.WinUI.Services;

namespace XAU.ViewModels.Pages
{
    /// <summary>Not a view model: forwards the WPF app's static session state to <see cref="Session"/>.</summary>
    public static class HomeViewModel
    {
        public static string XAUTH
        {
            get => Session.Current.Xauth;
            set => Session.Current.Xauth = value;
        }

        public static string XUIDOnly
        {
            get => Session.Current.Xuid;
            set => Session.Current.Xuid = value;
        }

        public static XAUSettings Settings => SettingsStore.Settings;

        private static readonly string EventsLogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "XAU", "events_debug.log");

        public static void EventsLog(string msg)
        {
            var line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(EventsLogPath)!);
                File.AppendAllText(EventsLogPath, line + Environment.NewLine);
            }
            catch
            {
                // Logging must never throw into the caller.
            }
        }
    }
}

namespace XAU.ViewModels.Windows
{
    // XboxRestApi.cs imports this namespace but uses nothing from it; it only has to exist.
    internal static class NamespaceAnchor
    {
    }
}

namespace XboxAuthNet
{
    using XboxAuthNet.OAuth.CodeFlow;

    /// <summary>
    /// Replaces the WinForms/WebView2 PlatformManager with a WinUI WebView2 login window.
    /// The dispatcher for that window is supplied at startup via <see cref="UiDispatcher"/>.
    /// </summary>
    public class PlatformManager
    {
        private static PlatformManager? _currentPlatformInstance;

        public static PlatformManager CurrentPlatform =>
            _currentPlatformInstance ??= new PlatformManager();

        /// <summary>The UI thread's dispatcher, set once the main window exists.</summary>
        public static Microsoft.UI.Dispatching.DispatcherQueue? UiDispatcher { get; set; }

        public IWebUI CreateWebUI(WebUIOptions uiOptions)
        {
            var dispatcher = UiDispatcher
                ?? throw new InvalidOperationException("Sign-in UI is not ready yet. Try again once the app has finished loading.");
            return new XAU.WinUI.Compat.WinUiWebUI(dispatcher);
        }
    }
}
