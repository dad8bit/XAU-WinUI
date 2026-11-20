using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using XAU.WinUI.Services;
using Xunit;

namespace XAU.WinUI.Tests;

public class EventsRequestBuilderTests
{
    private static readonly DateTime Now = new(2026, 11, 20, 10, 30, 15, DateTimeKind.Utc);

    private const string Template = """
        {
          "time": "REPLACETIME",
          "ext": { "utc": { "seq": REPLACESEQ } },
          "data": { "baseData": { "userId": "REPLACEXUID", "properties": { "AchievementID": REPLACEID, "Score": REPLACESCORE, "Mult": REPLACEMULT, "Date": REPLACEDATE, "Name": "REPLACENAME" } } }
        }
        """;

    private static JObject Rules(string json) => JObject.Parse(json);

    private static JObject Build(string rules, Random? random = null) =>
        JObject.Parse(EventsRequestBuilder.Build(Template, Rules(rules), "2533274800000000", Now, random ?? new Random(1)));

    private const string AllRules = """
        {
          "A": { "ReplacementType": "Replace", "Target": "REPLACEID", "Replacement": 4 },
          "B": { "ReplacementType": "RangeInt", "Target": "REPLACESCORE", "Min": 100, "Max": 200 },
          "C": { "ReplacementType": "RangeFloat", "Target": "REPLACEMULT", "Min": 1, "Max": 2 },
          "D": { "ReplacementType": "StupidFuckingLDAPTimestamp", "Target": "REPLACEDATE" },
          "E": { "ReplacementType": "Replace", "Target": "REPLACENAME", "Replacement": "Mission 1" }
        }
        """;

    [Fact]
    public void Build_AppliesEveryRuleAndTheRequiredPlaceholders()
    {
        var body = Build(AllRules);
        var props = body["data"]!["baseData"]!["properties"]!;

        Assert.Equal(4, props.Value<int>("AchievementID"));
        Assert.InRange(props.Value<int>("Score"), 100, 199); // Max is exclusive, as in WPF
        Assert.InRange(props.Value<double>("Mult"), 1, 2);
        Assert.Equal(Now.ToFileTimeUtc(), props.Value<long>("Date"));
        Assert.Equal("Mission 1", props.Value<string>("Name"));
        Assert.Equal("2533274800000000", body["data"]!["baseData"]!.Value<string>("userId"));
        Assert.Equal(new DateTimeOffset(Now).ToUnixTimeSeconds(), body["ext"]!["utc"]!.Value<long>("seq"));
    }

    [Fact]
    public void Build_KeepsTheTimestampExactlyAsFormatted()
    {
        string json = EventsRequestBuilder.Build(Template, Rules(AllRules), "1", Now, new Random(1));
        Assert.Contains("\"time\":\"2026-11-20T10:30:15.0000000Z\"", json);
    }

    [Fact]
    public void Build_OutputIsCompactJson()
    {
        string json = EventsRequestBuilder.Build(Template, Rules(AllRules), "1", Now, new Random(1));
        Assert.DoesNotContain("\n", json);
        Assert.DoesNotContain("REPLACE", json);
    }

    [Fact]
    public void Build_UsesInvariantNumbersOnACommaDecimalLocale()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("nl-NL");
            var rules = """{ "C": { "ReplacementType": "RangeFloat", "Target": "REPLACEMULT", "Min": 1.25, "Max": 1.75 } }""";
            string template = """{ "time": "REPLACETIME", "m": REPLACEMULT }""";
            string json = EventsRequestBuilder.Build(template, Rules(rules), "1", Now, new Random(3));
            var body = JObject.Parse(json);

            Assert.Equal(JTokenType.Float, body["m"]!.Type);
            Assert.InRange(body.Value<double>("m"), 1.25, 1.75);
            Assert.Contains("\"time\":\"2026-11-20T10:30:15.0000000Z\"", json);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Build_AppliesRulesInOrder_SoLaterRulesCanRewriteEarlierOutput()
    {
        var rules = """
            {
              "First": { "ReplacementType": "Replace", "Target": "REPLACEID", "Replacement": "REPLACEINNER" },
              "Second": { "ReplacementType": "Replace", "Target": "REPLACEINNER", "Replacement": 42 }
            }
            """;
        string template = """{ "id": REPLACEID }""";
        var body = JObject.Parse(EventsRequestBuilder.Build(template, Rules(rules), "1", Now, new Random(1)));
        Assert.Equal(42, body.Value<int>("id"));
    }

    [Fact]
    public void Build_RangeIntWithEqualBoundsReturnsThatValue()
    {
        var rules = """{ "B": { "ReplacementType": "RangeInt", "Target": "REPLACESCORE", "Min": 7, "Max": 7 } }""";
        var body = JObject.Parse(EventsRequestBuilder.Build("""{ "s": REPLACESCORE }""", Rules(rules), "1", Now, new Random(1)));
        Assert.Equal(7, body.Value<int>("s"));
    }

    [Theory]
    [InlineData("""{ "Loop": 10 }""")]
    [InlineData("""{ "R": { "ReplacementType": "Teleport", "Target": "X" } }""")]
    [InlineData("""{ "R": { "ReplacementType": "Replace", "Target": "X" } }""")]
    [InlineData("""{ "R": { "ReplacementType": "Replace", "Replacement": 1 } }""")]
    [InlineData("""{ "R": { "ReplacementType": "RangeInt", "Target": "X", "Min": 5, "Max": 1 } }""")]
    [InlineData("""{ "R": { "ReplacementType": "RangeInt", "Target": "X", "Min": 1.5, "Max": 3 } }""")]
    [InlineData("""{ "R": { "ReplacementType": "RangeFloat", "Target": "X", "Min": "a", "Max": 3 } }""")]
    public void UnknownOrBrokenRulesAreRejected(string rules)
    {
        Assert.NotNull(EventsRequestBuilder.FindUnsupportedRule(Rules(rules)));
        Assert.Throws<EventsDataException>(() =>
            EventsRequestBuilder.Build("{}", Rules(rules), "1", Now, new Random(1)));
    }

    [Fact]
    public void Build_RejectsATemplateThatIsNotValidJsonAfterFilling()
    {
        var rules = """{ "A": { "ReplacementType": "Replace", "Target": "REPLACEID", "Replacement": "not a number" } }""";
        Assert.Throws<EventsDataException>(() =>
            EventsRequestBuilder.Build("""{ "id": REPLACEID }""", Rules(rules), "1", Now, new Random(1)));
    }
}

public class EventsTitleRulesTests
{
    private const string Data = """
        {
          "SupportedTitleIDs": [ 1144039928, 217258585 ],
          "1144039928": {
            "FullySupported": true,
            "Achievements": {
              "900": { "R": { "ReplacementType": "Replace", "Target": "REPLACEMAPID", "Replacement": 179 } }
            }
          },
          "217258585": {
            "FullySupported": false,
            "Achievements": {
              "1": { "R": { "ReplacementType": "Replace", "Target": "REPLACEID", "Replacement": 1 } },
              "8": { "R": { "ReplacementType": "Replace", "Target": "REPLACEID", "Replacement": 8 }, "Loop": 10 }
            }
          },
          "999": { "FullySupported": true, "Achievements": {} }
        }
        """;

    private static readonly JObject Parsed = EventsRequestBuilder.ParseData(Data);

    [Fact]
    public void ForTitle_ReadsSupportAndAchievements()
    {
        var rules = EventsRequestBuilder.ForTitle(Parsed, "1144039928");
        Assert.NotNull(rules);
        Assert.True(rules!.FullySupported);
        Assert.Null(rules.WhyNotUnlockable("900"));
        Assert.NotNull(rules.WhyNotUnlockable("901"));
    }

    [Fact]
    public void ForTitle_PartialSupportAndUnsupportedRules()
    {
        var rules = EventsRequestBuilder.ForTitle(Parsed, "217258585")!;
        Assert.False(rules.FullySupported);
        Assert.Null(rules.WhyNotUnlockable("1"));
        Assert.Contains("Loop", rules.WhyNotUnlockable("8"));
    }

    [Fact]
    public void CheckAgainst_FlagsAchievementsWhoseFilledTemplateIsInvalid()
    {
        // Same shape as the real 766737132/77 entry: the metadata replacement ends in a stray comma.
        var data = EventsRequestBuilder.ParseData("""
            {
              "SupportedTitleIDs": [ 1 ],
              "1": { "FullySupported": false, "Achievements": {
                "good": { "M": { "ReplacementType": "Replace", "Target": "REPLACEMETADATA", "Replacement": "{\"policies\":1}" } },
                "bad":  { "M": { "ReplacementType": "Replace", "Target": "REPLACEMETADATA", "Replacement": "{\"policies\":0}," } }
              } }
            }
            """);
        var rules = EventsRequestBuilder.ForTitle(data, "1")!.CheckAgainst("""{ "metadata": REPLACEMETADATA, "time": "REPLACETIME" }""");

        Assert.Null(rules.WhyNotUnlockable("good"));
        Assert.Contains("broken", rules.WhyNotUnlockable("bad"));
    }

    [Theory]
    [InlineData("12345")] // not listed at all
    [InlineData("999")]   // has an entry but isn't in SupportedTitleIDs
    public void ForTitle_ReturnsNullWhenNotSupported(string titleId)
    {
        Assert.Null(EventsRequestBuilder.ForTitle(Parsed, titleId));
    }

    [Fact]
    public void ParseData_ThrowsEventsDataExceptionOnBadJson()
    {
        Assert.Throws<EventsDataException>(() => EventsRequestBuilder.ParseData("{ not json"));
    }

    /// <summary>
    /// Runs every supported achievement in this machine's real Events data (if downloaded)
    /// through the builder, so a format change upstream shows up here first.
    /// </summary>
    [Fact]
    public void InstalledEventsData_EverySupportedAchievementBuilds()
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "XAU", "Events");
        string dataPath = Path.Combine(folder, "Data.json");
        if (!File.Exists(dataPath))
            return; // nothing installed on this machine

        var data = EventsRequestBuilder.ParseData(File.ReadAllText(dataPath));
        int built = 0;
        var failures = new List<string>();
        foreach (var titleId in EventsRequestBuilder.SupportedTitleIds(data))
        {
            var rules = EventsRequestBuilder.ForTitle(data, titleId);
            Assert.NotNull(rules);
            string template = File.ReadAllText(Path.Combine(folder, titleId + ".json"));
            rules!.CheckAgainst(template); // flags data that can't build (e.g. 766737132/77 has a stray comma)
            foreach (var (id, achievementRules) in rules.Achievements)
            {
                if (rules.WhyNotUnlockable(id) is not null)
                    continue;
                try
                {
                    string body = EventsRequestBuilder.Build(template, achievementRules, "2533274800000000", DateTime.UtcNow, new Random(1));
                    Assert.DoesNotContain("REPLACEXUID", body);
                    Assert.DoesNotContain("REPLACETIME", body);
                    built++;
                }
                catch (EventsDataException ex)
                {
                    failures.Add($"{titleId}/{id}: {ex.InnerException?.Message ?? ex.Message}");
                }
            }
        }
        Assert.True(built > 0);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}

public class EventsTokenPolicyTests
{
    private const string Token = "x:XBL3.0 x=1234567890;eyJhbGciOiJSU0EtT0FFUCJ9.payload";
    private static readonly DateTime Now = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(null, EventsTokenState.None)]
    [InlineData("", EventsTokenState.None)]
    [InlineData("XBL3.0 x=1234567890;eyJhbGciOiJSU0EtT0FFUCJ9.payload", EventsTokenState.InvalidFormat)]
    [InlineData("x:XBL3.0 x=1;a", EventsTokenState.InvalidFormat)]
    public void Format(string? token, EventsTokenState expected)
    {
        Assert.Equal(expected, EventsTokenPolicy.Evaluate(token, Now.AddHours(-1), null, "1", Now));
    }

    [Fact]
    public void FreshTokenForTheSignedInAccountIsValid()
    {
        Assert.Equal(EventsTokenState.Valid, EventsTokenPolicy.Evaluate(Token, Now.AddHours(-22), "42", "42", Now));
    }

    [Fact]
    public void TokenOlderThan23HoursIsExpired()
    {
        Assert.Equal(EventsTokenState.Expired, EventsTokenPolicy.Evaluate(Token, Now.AddHours(-23).AddMinutes(-1), "42", "42", Now));
    }

    [Fact]
    public void TokenWithoutATimestampIsTreatedAsExpired()
    {
        Assert.Equal(EventsTokenState.Expired, EventsTokenPolicy.Evaluate(Token, null, null, "42", Now));
    }

    [Fact]
    public void TokenFromAnotherAccountIsRejected()
    {
        Assert.Equal(EventsTokenState.OtherAccount, EventsTokenPolicy.Evaluate(Token, Now.AddHours(-1), "41", "42", Now));
    }

    [Theory]
    [InlineData(null, "42")] // owner unknown (e.g. pasted into the WPF app)
    [InlineData("41", "")]   // nobody signed in yet
    public void AccountCheckOnlyAppliesWhenBothSidesAreKnown(string? owner, string signedIn)
    {
        Assert.Equal(EventsTokenState.Valid, EventsTokenPolicy.Evaluate(Token, Now.AddHours(-1), owner, signedIn, Now));
    }

    [Fact]
    public void ExpiresAtIs23HoursAfterObtained()
    {
        Assert.Equal(Now.AddHours(23), EventsTokenPolicy.ExpiresAt(Now));
        Assert.Null(EventsTokenPolicy.ExpiresAt(null));
    }
}
