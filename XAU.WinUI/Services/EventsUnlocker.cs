using System.IO.Compression;
using System.Net.Http;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using XAU.Util.Logging;
using LegacyHome = XAU.ViewModels.Pages.HomeViewModel;

namespace XAU.WinUI.Services;

/// <summary>What XAU knows about one event-based title.</summary>
public enum EventsSupport
{
    /// <summary>Documents\XAU\Events\Data.json isn't there; download the Events data first.</summary>
    DataMissing,
    Unsupported,
    Partial,
    Full,
}

/// <summary>
/// Unlocks event-based achievements the way the WPF app does: read Documents\XAU\Events\Data.json
/// (supported titles and per-achievement replacement rules) and the title's Events\{titleId}.json
/// request template, fill the template in, and post it to the telemetry endpoint with the events
/// token. Also downloads the Events data (the WPF app does that on startup; see
/// HomeViewModel.CheckForEventUpdates / UpdateEvents).
/// </summary>
public sealed class EventsUnlocker
{
    public static EventsUnlocker Current { get; } = new();

    /// <summary>The Events data format this build understands (WPF: HomeViewModel.EventsVersion).</summary>
    public const string SupportedDataVersion = "1.0";

    private static readonly string XauFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "XAU");

    public static string Folder { get; } = Path.Combine(XauFolder, "Events");

    private static string DataPath => Path.Combine(Folder, "Data.json");

    private static string MetaPath => Path.Combine(Folder, "meta.json");

    private EventsUnlocker()
    {
    }

    public bool HasData => File.Exists(DataPath);

    /// <summary>Result of <see cref="SelfTest"/>: how the installed Events data holds up.</summary>
    public readonly record struct SelfTestResult(int Titles, int Achievements, int Unlockable, int Broken, List<string> Problems);

    /// <summary>
    /// Runs every supported achievement through the request builder (like the WPF Debug page's
    /// "Test All Events Replacements") and reports how many are unlockable vs. broken. Throws
    /// <see cref="EventsDataException"/> if the data is missing or Data.json can't be read.
    /// </summary>
    public SelfTestResult SelfTest()
    {
        if (!HasData)
            throw new EventsDataException("The Events data isn't downloaded.");

        var data = ReadData();
        int titles = 0, achievements = 0, unlockable = 0, broken = 0;
        var problems = new List<string>();
        foreach (var titleId in EventsRequestBuilder.SupportedTitleIds(data))
        {
            var rules = EventsRequestBuilder.ForTitle(data, titleId);
            if (rules is null)
                continue;
            titles++;
            string template;
            try
            {
                template = ReadTemplate(titleId);
            }
            catch (EventsDataException ex)
            {
                problems.Add($"{titleId}: {ex.Message}");
                continue;
            }
            rules.CheckAgainst(template);
            foreach (var (id, _) in rules.Achievements)
            {
                achievements++;
                if (rules.WhyNotUnlockable(id) is { } why)
                {
                    broken++;
                    problems.Add($"{titleId}/{id}: {why}");
                }
                else
                {
                    unlockable++;
                }
            }
        }
        return new SelfTestResult(titles, achievements, unlockable, broken, problems);
    }

    /// <summary>When the installed Events data was published, from meta.json.</summary>
    public DateTimeOffset? DataPublishedAt
    {
        get
        {
            try
            {
                if (!File.Exists(MetaPath))
                    return null;
                var meta = JsonConvert.DeserializeObject<EventsUpdateResponse>(File.ReadAllText(MetaPath));
                return meta is { Timestamp: > 0 } ? DateTimeOffset.FromUnixTimeSeconds(meta.Timestamp) : null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>Number of titles in Data.json, or null if it's missing or unreadable.</summary>
    public int? SupportedTitleCount
    {
        get
        {
            try
            {
                return HasData ? EventsRequestBuilder.SupportedTitleIds(ReadData()).Count : null;
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>
    /// Looks the title up in Data.json. Throws <see cref="EventsDataException"/> when the file
    /// exists but can't be read.
    /// </summary>
    public (EventsSupport support, EventsTitleRules? rules) GetSupport(string titleId)
    {
        if (!HasData)
            return (EventsSupport.DataMissing, null);
        var rules = EventsRequestBuilder.ForTitle(ReadData(), titleId);
        if (rules is null)
            return (EventsSupport.Unsupported, null);
        rules.CheckAgainst(ReadTemplate(titleId));
        return (rules.FullySupported ? EventsSupport.Full : EventsSupport.Partial, rules);
    }

    /// <summary>
    /// Sends the unlock event. Note: the shared REST client only logs the HTTP status to
    /// events_debug.log and doesn't throw on a rejected event, so returning normally means the
    /// event was sent, not that Xbox accepted it.
    /// </summary>
    public async Task SendUnlockAsync(string titleId, EventsTitleRules rules, string achievementId,
        string eventsToken, string xuid)
    {
        if (!rules.Achievements.TryGetValue(achievementId, out var achievementRules))
            throw new EventsDataException("XAU has no event data for this achievement.");

        string template = ReadTemplate(titleId);
        string body = EventsRequestBuilder.Build(template, achievementRules, xuid, DateTime.UtcNow, Random.Shared);
        LegacyHome.EventsLog($"[WINUI] sending unlock event: title={titleId} achievement={achievementId}");
        using var content = new StringContent(body, Encoding.UTF8, "application/x-json-stream");
        await Session.Current.Api.UnlockEventBasedAchievement(eventsToken, content);
    }

    /// <summary>
    /// Downloads the latest Events data if it's newer than what's installed (or always, with
    /// <paramref name="force"/>). Returns false when the installed data is already current.
    /// The previous files are moved to Events\Backup first, as the WPF app does.
    /// </summary>
    public async Task<bool> UpdateDataAsync(bool force, CancellationToken cancel = default)
    {
        var remote = await new GithubRestApi().CheckForEventUpdatesAsync()
            ?? throw new EventsDataException("GitHub returned no Events metadata.");
        if (remote.DataVersion != SupportedDataVersion)
            throw new EventsDataException($"The published Events data is format {remote.DataVersion}, but this build reads {SupportedDataVersion}. Update XAU.");

        long installed = DataPublishedAt?.ToUnixTimeSeconds() ?? 0;
        if (!force && HasData && remote.Timestamp <= installed)
            return false;

        string staging = Path.Combine(Path.GetTempPath(), "XAU_Events_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            string zipPath = Path.Combine(staging, "Events.zip");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) })
            using (var response = await http.GetAsync(EventsUrls.Zip, HttpCompletionOption.ResponseHeadersRead, cancel))
            {
                response.EnsureSuccessStatusCode();
                await using var file = File.Create(zipPath);
                await response.Content.CopyToAsync(file, cancel);
            }

            // Extract somewhere disposable first, so a bad download never touches the real folder.
            // ExtractToDirectory rejects entries that would land outside the target folder.
            string extracted = Path.Combine(staging, "x");
            ZipFile.ExtractToDirectory(zipPath, extracted);
            string source = File.Exists(Path.Combine(extracted, "Events", "Data.json"))
                ? Path.Combine(extracted, "Events")
                : extracted;
            EventsRequestBuilder.ParseData(await File.ReadAllTextAsync(Path.Combine(source, "Data.json"), cancel));

            Install(source);
            await File.WriteAllTextAsync(MetaPath, JsonConvert.SerializeObject(remote, Formatting.Indented), cancel);
            LegacyHome.EventsLog($"[WINUI] installed Events data {remote.Timestamp}");
            return true;
        }
        catch (FileNotFoundException ex)
        {
            throw new EventsDataException("The downloaded Events data has no Data.json.", ex);
        }
        finally
        {
            try
            {
                Directory.Delete(staging, recursive: true);
            }
            catch (Exception ex)
            {
                DiagLog.Write($"[WINUI] couldn't remove {staging}: {ex.Message}");
            }
        }
    }

    /// <summary>Moves the current files to Events\Backup (replacing the old backup), then copies the new ones in.</summary>
    private static void Install(string source)
    {
        string backup = Path.Combine(Folder, "Backup");
        Directory.CreateDirectory(backup); // also creates Folder
        foreach (var old in Directory.GetFiles(backup))
            File.Delete(old);
        foreach (var current in Directory.GetFiles(Folder))
            File.Move(current, Path.Combine(backup, Path.GetFileName(current)), overwrite: true);

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(source, file);
            if (relative.StartsWith("Backup" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;
            string target = Path.Combine(Folder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static string ReadTemplate(string titleId)
    {
        try
        {
            return File.ReadAllText(Path.Combine(Folder, titleId + ".json"));
        }
        catch (FileNotFoundException ex)
        {
            throw new EventsDataException($"Events\\{titleId}.json is missing. Download the Events data again.", ex);
        }
        catch (IOException ex)
        {
            throw new EventsDataException($"Couldn't read Events\\{titleId}.json: {ex.Message}", ex);
        }
    }

    private static JObject ReadData()
    {
        try
        {
            return EventsRequestBuilder.ParseData(File.ReadAllText(DataPath));
        }
        catch (IOException ex)
        {
            throw new EventsDataException($"Couldn't read Events\\Data.json: {ex.Message}", ex);
        }
    }
}
