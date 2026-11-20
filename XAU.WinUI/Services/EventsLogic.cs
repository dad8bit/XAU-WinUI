using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace XAU.WinUI.Services;

// Pure events logic: no WinUI, no I/O, no network. XAU.WinUI.Tests links this file directly.

/// <summary>Events data that can't be used (missing, unreadable, or a rule XAU doesn't know).</summary>
public sealed class EventsDataException : Exception
{
    public EventsDataException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>One title's entry in Events\Data.json.</summary>
public sealed class EventsTitleRules
{
    public EventsTitleRules(bool fullySupported, IReadOnlyDictionary<string, JObject> achievements)
    {
        FullySupported = fullySupported;
        Achievements = achievements;
    }

    public bool FullySupported { get; }

    /// <summary>Achievement ID to its ordered replacement rules.</summary>
    public IReadOnlyDictionary<string, JObject> Achievements { get; }

    private readonly Dictionary<string, string> _brokenWithTemplate = new(StringComparer.Ordinal);

    /// <summary>
    /// Null when the achievement can be unlocked; otherwise why not. An achievement is only
    /// unlockable when it is in the title's Achievements map, every rule is one XAU knows, and
    /// (after <see cref="CheckAgainst"/>) filling in the template produces valid JSON.
    /// </summary>
    public string? WhyNotUnlockable(string achievementId) =>
        !Achievements.TryGetValue(achievementId, out var rules)
            ? "XAU has no event data for this achievement."
            : EventsRequestBuilder.FindUnsupportedRule(rules)
              ?? _brokenWithTemplate.GetValueOrDefault(achievementId);

    /// <summary>
    /// Fills the template in for every achievement once (with placeholder values) and remembers
    /// which ones can't produce a valid event, so they're flagged on load instead of failing
    /// when clicked. Returns this for chaining.
    /// </summary>
    public EventsTitleRules CheckAgainst(string template)
    {
        _brokenWithTemplate.Clear();
        foreach (var (id, rules) in Achievements)
        {
            if (EventsRequestBuilder.FindUnsupportedRule(rules) is not null)
                continue;
            try
            {
                EventsRequestBuilder.Build(template, rules, "0", DateTime.UtcNow, new Random(0));
            }
            catch (EventsDataException)
            {
                _brokenWithTemplate[id] = "XAU's Events data for this achievement is broken (it doesn't produce a valid event).";
            }
        }
        return this;
    }
}

/// <summary>
/// Turns an Events\{titleId}.json template plus a Data.json rule set into the telemetry body
/// the WPF app sends (see XAU\ViewModels\Pages\AchievementsViewModel.UnlockAchievement and
/// Doc\Events.md). Differences from WPF: numbers and timestamps are always written with the
/// invariant culture (WPF used the Windows locale, which breaks the JSON on e.g. a Dutch or
/// German system), and unknown rules are rejected up front instead of throwing mid-unlock.
/// </summary>
public static class EventsRequestBuilder
{
    public const string Replace = "Replace";
    public const string RangeInt = "RangeInt";
    public const string RangeFloat = "RangeFloat";
    public const string LdapTimestamp = "StupidFuckingLDAPTimestamp";

    /// <summary>Reads Data.json. Throws <see cref="EventsDataException"/> if it isn't valid JSON.</summary>
    public static JObject ParseData(string json)
    {
        try
        {
            return JObject.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new EventsDataException("Events\\Data.json is not valid JSON. Download the Events data again.", ex);
        }
    }

    /// <summary>Title IDs listed in SupportedTitleIDs.</summary>
    public static IReadOnlySet<string> SupportedTitleIds(JObject data) =>
        (data["SupportedTitleIDs"] as JArray)?
            .Select(t => t.Type == JTokenType.String ? t.Value<string>() : t.ToString(Formatting.None))
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t!.Trim())
            .ToHashSet(StringComparer.Ordinal)
        ?? new HashSet<string>();

    /// <summary>The title's rules, or null when Data.json doesn't support it.</summary>
    public static EventsTitleRules? ForTitle(JObject data, string titleId)
    {
        if (!SupportedTitleIds(data).Contains(titleId) || data[titleId] is not JObject entry)
            return null;

        var achievements = new Dictionary<string, JObject>(StringComparer.Ordinal);
        if (entry["Achievements"] is JObject map)
        {
            foreach (var property in map.Properties())
            {
                if (property.Value is JObject rules)
                    achievements[property.Name] = rules;
            }
        }

        bool fully = entry["FullySupported"]?.Type == JTokenType.Boolean && entry.Value<bool>("FullySupported");
        return new EventsTitleRules(fully, achievements);
    }

    /// <summary>Null when every rule in the set is supported; otherwise a short reason.</summary>
    public static string? FindUnsupportedRule(JObject rules)
    {
        foreach (var property in rules.Properties())
        {
            if (property.Value is not JObject rule)
                return $"Uses a \"{property.Name}\" rule that XAU doesn't support yet.";

            string? type = rule.Value<string>("ReplacementType");
            string? target = rule.Value<string>("Target");
            if (string.IsNullOrEmpty(target))
                return $"Rule \"{property.Name}\" has no Target.";

            switch (type)
            {
                case Replace:
                    if (rule["Replacement"] is not JValue)
                        return $"Rule \"{property.Name}\" has no Replacement.";
                    break;
                case RangeInt:
                    if (!TryRange(rule, out long minI, out long maxI) || minI > maxI || minI < int.MinValue || maxI > int.MaxValue)
                        return $"Rule \"{property.Name}\" has an invalid Min/Max.";
                    break;
                case RangeFloat:
                    if (!TryRangeFloat(rule, out double minF, out double maxF) || minF > maxF)
                        return $"Rule \"{property.Name}\" has an invalid Min/Max.";
                    break;
                case LdapTimestamp:
                    break;
                default:
                    return $"Uses a \"{type ?? "(none)"}\" rule that XAU doesn't support yet.";
            }
        }
        return null;
    }

    /// <summary>
    /// Applies <paramref name="rules"/> top to bottom (order matters, see Doc\Events.md), then the
    /// required REPLACETIME / REPLACESEQ / REPLACEXUID, and returns the body as compact JSON.
    /// </summary>
    public static string Build(string template, JObject rules, string xuid, DateTime utcNow, Random random)
    {
        if (FindUnsupportedRule(rules) is { } problem)
            throw new EventsDataException(problem);
        if (utcNow.Kind != DateTimeKind.Utc)
            utcNow = utcNow.ToUniversalTime();

        string body = template;
        foreach (var property in rules.Properties())
        {
            var rule = (JObject)property.Value;
            string target = rule.Value<string>("Target")!;
            string value = rule.Value<string>("ReplacementType") switch
            {
                Replace => Literal((JValue)rule["Replacement"]!),
                RangeInt => NextInt(rule, random),
                RangeFloat => NextFloat(rule, random),
                LdapTimestamp => utcNow.ToFileTimeUtc().ToString(CultureInfo.InvariantCulture),
                _ => throw new EventsDataException($"Unsupported rule \"{property.Name}\"."),
            };
            body = body.Replace(target, value, StringComparison.Ordinal);
        }

        body = body
            .Replace("REPLACETIME", utcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("REPLACESEQ", new DateTimeOffset(utcNow).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("REPLACEXUID", xuid, StringComparison.Ordinal);

        try
        {
            // DateParseHandling.None keeps "time" exactly as written instead of round-tripping it
            // through DateTime (which would trim trailing zeros from the fraction).
            using var reader = new JsonTextReader(new StringReader(body)) { DateParseHandling = DateParseHandling.None };
            return JToken.ReadFrom(reader).ToString(Formatting.None);
        }
        catch (JsonException ex)
        {
            throw new EventsDataException("The event template isn't valid JSON after filling it in. The Events data for this game may be broken.", ex);
        }
    }

    /// <summary>Strings go in as-is (they sit inside quotes in the template); others as JSON literals.</summary>
    private static string Literal(JValue value) =>
        value.Type == JTokenType.String
            ? (string)value.Value!
            : value.ToString(Formatting.None);

    private static string NextInt(JObject rule, Random random)
    {
        TryRange(rule, out long min, out long max);
        // Same as WPF: Random.Next(min, max) excludes max (and returns min when they're equal).
        return random.Next((int)min, (int)max).ToString(CultureInfo.InvariantCulture);
    }

    private static string NextFloat(JObject rule, Random random)
    {
        TryRangeFloat(rule, out double min, out double max);
        float value = (float)(random.NextDouble() * (max - min) + min);
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static bool TryRange(JObject rule, out long min, out long max)
    {
        min = max = 0;
        if (rule["Min"] is not JValue { Type: JTokenType.Integer } a
            || rule["Max"] is not JValue { Type: JTokenType.Integer } b)
            return false;
        min = a.Value<long>();
        max = b.Value<long>();
        return true;
    }

    private static bool TryRangeFloat(JObject rule, out double min, out double max)
    {
        min = max = 0;
        if (rule["Min"] is not JValue { Type: JTokenType.Integer or JTokenType.Float } a
            || rule["Max"] is not JValue { Type: JTokenType.Integer or JTokenType.Float } b)
            return false;
        min = a.Value<double>();
        max = b.Value<double>();
        return double.IsFinite(min) && double.IsFinite(max);
    }
}

public enum EventsTokenState
{
    None,
    Valid,
    Expired,
    InvalidFormat,
    OtherAccount,
}

/// <summary>The WPF app's events-token rules (HomeViewModel.IsEventsTokenValid / IsEventsTokenExpired).</summary>
public static class EventsTokenPolicy
{
    /// <summary>WPF treats a captured token as stale after 23 hours.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(23);

    public static bool IsWellFormed(string? token) =>
        !string.IsNullOrWhiteSpace(token)
        && token.StartsWith("x:XBL3.0 x=", StringComparison.Ordinal)
        && token.Length > 30;

    public static DateTime? ExpiresAt(DateTime? obtainedAtUtc) => obtainedAtUtc + MaxAge;

    /// <param name="ownerXuid">XUID the token was captured for (WPF's EventsUserHash), if known.</param>
    /// <param name="signedInXuid">XUID currently signed in, or empty.</param>
    public static EventsTokenState Evaluate(string? token, DateTime? obtainedAtUtc, string? ownerXuid,
        string? signedInXuid, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(token))
            return EventsTokenState.None;
        if (!IsWellFormed(token))
            return EventsTokenState.InvalidFormat;
        // A token is bound to the account that produced it; another account's ticket is useless.
        if (!string.IsNullOrEmpty(ownerXuid) && !string.IsNullOrEmpty(signedInXuid) && ownerXuid != signedInXuid)
            return EventsTokenState.OtherAccount;
        // WPF only restores a cached token when it knows its age, so no timestamp means unusable.
        if (obtainedAtUtc is null || nowUtc - obtainedAtUtc.Value > MaxAge)
            return EventsTokenState.Expired;
        return EventsTokenState.Valid;
    }
}
