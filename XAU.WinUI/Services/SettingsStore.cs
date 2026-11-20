using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using XAU.Util.Logging;

namespace XAU.WinUI.Services;

/// <summary>
/// The WPF app's settings.json (Documents\XAU\settings.json), shared by both front ends.
///
/// Saving only rewrites the keys the WinUI build actually changed; every other key
/// (OAuth session, events token, API server, ...) is carried over untouched, so the WPF
/// app keeps working. Close the WPF app while changing settings here, or it may write its
/// own copy back over yours.
/// </summary>
public static class SettingsStore
{
    private static readonly object Gate = new();

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "XAU", "settings.json");

    public static XAUSettings Settings { get; private set; } = new();

    /// <summary>The value on disk; <see cref="Settings"/> forces it off for this build.</summary>
    public static bool SavedOAuthLogin { get; private set; }

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Settings = JsonConvert.DeserializeObject<XAUSettings>(File.ReadAllText(FilePath)) ?? new XAUSettings();
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] failed to read {FilePath}: {ex.GetType().Name}: {ex.Message}; using defaults.");
            Settings = new XAUSettings();
        }

        // Only Xbox-app sign-in exists in this build. The shared REST client branches on this
        // flag, so force it off in memory. Save() never writes this key.
        SavedOAuthLogin = Settings.OAuthLogin;
        Settings.OAuthLogin = false;
        DiagLog.Enabled = Settings.EnableDiagnosticsLog;
    }

    /// <summary>Writes the named <see cref="XAUSettings"/> properties to disk, keeping all other keys.</summary>
    public static void Save(params string[] propertyNames)
    {
        lock (Gate)
        {
            try
            {
                JObject root;
                try
                {
                    root = File.Exists(FilePath) ? JObject.Parse(File.ReadAllText(FilePath)) : new JObject();
                }
                catch (JsonException)
                {
                    root = new JObject(); // unreadable file: start clean rather than fail
                }

                var current = JObject.FromObject(Settings);
                foreach (var name in propertyNames)
                {
                    if (name == nameof(XAUSettings.OAuthLogin))
                        continue;
                    root[name] = current[name];
                }

                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                string temp = FilePath + ".tmp";
                File.WriteAllText(temp, root.ToString(Formatting.None));
                File.Move(temp, FilePath, overwrite: true);
            }
            catch (Exception ex)
            {
                DiagLog.Write($"[WINUI] failed to save settings: {ex.GetType().Name}: {ex.Message}");
                throw;
            }
        }
    }
}
