using Newtonsoft.Json;
using XAU.Util.Logging;

namespace XAU.WinUI.Services;

/// <summary>Last window bounds (physical pixels, "restored" size even when maximized).</summary>
public sealed record WindowPlacement(int X, int Y, int Width, int Height, bool IsMaximized);

/// <summary>
/// Remembers the main window's size/position between runs. Kept in its own file under
/// %LocalAppData%\XAU, not in Documents\XAU\settings.json, which the WPF app shares.
/// </summary>
public static class WindowPlacementStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XAU", "winui-window.json");

    public static WindowPlacement? Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return null;
            var p = JsonConvert.DeserializeObject<WindowPlacement>(File.ReadAllText(FilePath));
            return p is { Width: > 0, Height: > 0 } ? p : null;
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] failed to read {FilePath}: {ex.GetType().Name}: {ex.Message}; using default window size.");
            return null;
        }
    }

    public static void Save(WindowPlacement placement)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonConvert.SerializeObject(placement, Formatting.Indented));
        }
        catch (Exception ex)
        {
            DiagLog.Write($"[WINUI] failed to save window placement: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
