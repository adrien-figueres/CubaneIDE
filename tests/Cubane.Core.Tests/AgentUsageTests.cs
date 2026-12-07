using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Tests;

public class AgentUsageTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ClaudeResult_ReadsUsageAndContextWindow()
    {
        const string line = """{"type":"result","subtype":"success","is_error":false,"duration_ms":10,"num_turns":2,"result":"ok","total_cost_usd":0.5,"usage":{"input_tokens":12,"cache_creation_input_tokens":3000,"cache_read_input_tokens":45000,"output_tokens":800},"modelUsage":{"claude-haiku-5-5":{"contextWindow":200000},"claude-opus-5-5":{"inputTokens":12,"contextWindow":1000000}}}""";

        var done = Assert.IsType<TurnCompletedEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(line)));

        Assert.Equal(new TokenUsage(12, 800, CacheReadTokens: 45000, CacheCreationTokens: 3000), done.Usage);
        Assert.Equal(48812, done.Usage!.Total);
        Assert.Equal(1_000_000, done.ContextWindow);
    }

    [Fact]
    public void ClaudeResult_WithoutUsage_StaysCompatible()
    {
        const string line = """{"type":"result","subtype":"success","is_error":false,"duration_ms":10,"num_turns":1,"result":"ok"}""";

        var done = Assert.IsType<TurnCompletedEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(line)));

        Assert.Null(done.Usage);
        Assert.Null(done.ContextWindow);
    }

    [Fact]
    public void ClaudeAssistant_MainAgentReportsContextSize_SubAgentDoesNot()
    {
        const string main = """{"type":"assistant","message":{"content":[{"type":"text","text":"Bonjour"}],"usage":{"input_tokens":5,"cache_read_input_tokens":20000,"cache_creation_input_tokens":100,"output_tokens":7}},"parent_tool_use_id":null}""";
        const string sub = """{"type":"assistant","message":{"content":[{"type":"text","text":"Sous"}],"usage":{"input_tokens":5,"output_tokens":7}},"parent_tool_use_id":"toolu_1"}""";

        var events = ClaudeCodeStreamParser.Parse(main).ToList();
        Assert.Equal(20105, Assert.Single(events.OfType<ContextUsageEvent>()).ContextTokens);
        Assert.Single(events.OfType<AssistantTextEvent>());
        Assert.Empty(ClaudeCodeStreamParser.Parse(sub).OfType<ContextUsageEvent>());
    }

    [Fact]
    public void ClaudeRateLimitEvent_IsParsed()
    {
        const string line = """{"type":"rate_limit_event","rate_limit_info":{"status":"allowed_warning","resetsAt":1796050800,"rateLimitType":"five_hour","utilization":0.82,"isUsingOverage":false},"uuid":"u","session_id":"s"}""";

        var e = Assert.IsType<UsageLimitEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(line)));

        Assert.Equal("five_hour", e.LimitType);
        Assert.Equal("allowed_warning", e.Status);
        Assert.Equal(0.82, e.Utilization!.Value, 3);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1796050800), e.ResetsAt);
    }

    [Fact]
    public void ClaudeRateLimitEvent_MalformedIsIgnored()
    {
        Assert.Empty(ClaudeCodeStreamParser.Parse("""{"type":"rate_limit_event"}"""));
        Assert.Empty(ClaudeCodeStreamParser.Parse("""{"type":"rate_limit_event","rate_limit_info":{"resetsAt":"x"}}"""));
    }

    [Theory]
    [InlineData(0.42, 0.42)]
    [InlineData(42.0, 0.42)]
    [InlineData(-1.0, null)]
    [InlineData(double.NaN, null)]
    public void Utilization_IsNormalized(double input, double? expected)
    {
        var actual = UsageLimits.NormalizeUtilization(input);
        if (expected is null) Assert.Null(actual);
        else Assert.Equal(expected.Value, actual!.Value, 3);
    }

    [Fact]
    public void Merge_KeepsKnownUtilizationOfTheSameWindow()
    {
        var resets = Now.AddHours(2);
        var first = new UsageLimitInfo("claude-code", "five_hour", "allowed_warning", 0.8, resets, Now);
        var later = new UsageLimitInfo("claude-code", "five_hour", "allowed", null, resets, Now.AddMinutes(5));
        var nextWindow = later with { ResetsAt = resets.AddHours(5) };

        var merged = UsageLimits.Merge([first], later);
        Assert.Equal(0.8, Assert.Single(merged).Utilization);
        Assert.Null(Assert.Single(UsageLimits.Merge([first], nextWindow)).Utilization);
        Assert.Equal(2, UsageLimits.Merge([first], first with { LimitType = "seven_day" }).Count);
    }

    [Fact]
    public async Task LimitStore_RoundTripsAndToleratesCorruption()
    {
        using var temp = new TempDirectory();
        var store = new UsageLimitStore(temp.File("limits.json"));
        Assert.Empty(store.Load());
        await store.SaveAsync([new UsageLimitInfo("claude-code", "five_hour", "allowed", 0.3, Now, Now)]);
        Assert.Equal(0.3, Assert.Single(store.Load()).Utilization);

        await File.WriteAllTextAsync(store.Path, "{pas du json");
        Assert.Empty(store.Load());
    }

    private static SessionUsage Session(string id, string provider, string folder, params (double HoursAgo, long Tokens, double? Cost)[] turns) =>
        new(id, "Conv " + id, provider, folder, false, Now,
            turns.Select(t => new TurnUsagePoint(Now.AddHours(-t.HoursAgo), new TokenUsage(t.Tokens, 0), t.Cost, null, null)).ToList());

    [Fact]
    public void Report_AggregatesWindowsAndRanksSessions()
    {
        var a = Session("a", "claude-code", "/p1", (1, 1000, 0.1), (30, 5000, 0.2));
        var b = Session("b", "codex", "/p2", (2, 3000, null), (24 * 10, 99999, null));
        var c = Session("c", "claude-code", "/p1");

        var report = UsageStatistics.Build([a, b, c], Now);

        Assert.Equal(4000, report.LastFiveHours.Usage.Total);
        Assert.Equal(2, report.LastFiveHours.Sessions);
        Assert.Equal(9000, report.LastSevenDays.Usage.Total);
        Assert.Equal(108999, report.AllTime.Usage.Total);
        Assert.Equal(["a", "b"], report.TopSessions.Select(r => r.Key));
        Assert.Equal(0.3, report.LastSevenDays.CostUsd!.Value, 6);
        Assert.Equal(["/p1", "/p2"], report.ByProject.Select(r => r.Key));
        Assert.Equal(["claude-code", "codex"], report.ByProvider.Select(r => r.Key));
        Assert.Equal(7, report.Daily.Count);
        // 4 000 jetons sur les 2 heures couvertes.
        Assert.Equal(2000, report.TokensPerHour, 3);
    }

    [Fact]
    public void SessionUsage_ReadsTurnsFromHistory()
    {
        var record = new AgentSessionRecord { Id = "x", ProviderId = "claude-code", WorkingDirectory = "/p" };
        record.Events.Add(new UserPromptEvent("Bonjour"));
        record.Events.Add(new TurnCompletedEvent(false, "ok", 0.25, 100, 1, [], null)
            { Usage = new TokenUsage(10, 20), ContextTokens = 5000, ContextWindow = 200000 });
        record.Events.Add(new TurnCompletedEvent(false, "ok", null, 100, 1, [], null)); // historique ancien : sans jetons

        var usage = SessionUsage.From(record);

        Assert.Equal(2, usage.Turns.Count);
        Assert.Equal(30, usage.Total.Total);
        Assert.Equal(0.25, usage.CostUsd);
        Assert.Equal(5000, usage.LastContext!.ContextTokens);
    }

    [Fact]
    public void Project_ExtrapolatesReportedLimitAtCurrentRate()
    {
        // 40 % pour 4 000 jetons vus dans la fenêtre ; 2 000 jetons/h pendant les 2 h restantes → +40 %.
        var session = Session("a", "claude-code", "/p", (1, 4000, null));
        var limit = new UsageLimitInfo("claude-code", "five_hour", "allowed", 0.4, Now.AddHours(2), Now);

        var p = UsageStatistics.Project(limit, [session], Now, tokensPerHour: 2000)!;

        Assert.Equal(0.4, p.Fraction, 3);
        Assert.Equal(0.8, p.ProjectedFraction!.Value, 3);
        Assert.Null(p.TimeToFull);

        var fast = UsageStatistics.Project(limit, [session], Now, tokensPerHour: 6000)!;
        Assert.Equal(1.0, fast.TimeToFull!.Value.TotalHours, 3);
        Assert.Null(UsageStatistics.Project(limit with { ResetsAt = Now.AddMinutes(-1) }, [session], Now, 2000));
    }

    [Fact]
    public void Gauge_PrefersReportedLimit_ThenBudget_ThenContext()
    {
        var current = new SessionUsage("a", "t", "claude-code", "/p", false, Now,
            [new TurnUsagePoint(Now.AddMinutes(-10), new TokenUsage(500, 500), null, 50_000, 200_000)]);
        var limit = new UsageLimitInfo("claude-code", "five_hour", "allowed", 0.6, Now.AddHours(1), Now);

        var reported = UsageStatistics.Gauge([limit], [current], Now, "claude-code", budget: 10_000, current);
        Assert.Equal(UsageGaugeKind.ReportedLimit, reported.Kind);
        Assert.Equal(0.6, reported.Fraction!.Value, 3);

        // Limite d'un autre fournisseur ou expirée : ignorée.
        var budget = UsageStatistics.Gauge([limit with { ProviderId = "codex" }], [current], Now, "claude-code", 10_000, current);
        Assert.Equal(UsageGaugeKind.Budget, budget.Kind);
        Assert.Equal(0.1, budget.Fraction!.Value, 3);
        Assert.StartsWith("≈", budget.Caption);

        var context = UsageStatistics.Gauge([limit with { ResetsAt = Now.AddHours(-1) }], [current], Now, "claude-code", null, current);
        Assert.Equal(UsageGaugeKind.Context, context.Kind);
        Assert.Equal(0.25, context.Fraction!.Value, 3);

        var none = UsageStatistics.Gauge([], [], Now, null, null, null);
        Assert.Equal(UsageGaugeKind.None, none.Kind);
        Assert.Null(none.Fraction);
    }

    [Fact]
    public void RejectedLimitWithoutUtilization_CountsAsFull()
    {
        var limit = new UsageLimitInfo("claude-code", "five_hour", "rejected", null, Now.AddHours(1), Now);
        var gauge = UsageStatistics.Gauge([limit], [], Now, "claude-code", null, null);
        Assert.Equal(1.0, gauge.Fraction);
        Assert.True(gauge.IsWarning);
    }

    [Theory]
    [InlineData(950, "950")]
    [InlineData(12_400, "12,4 k")]
    [InlineData(250_000, "250 k")]
    [InlineData(3_200_000, "3,2 M")]
    public void FormatTokens_IsCompact(long tokens, string expected) =>
        Assert.Equal(expected, UsageStatistics.FormatTokens(tokens));

    [Fact]
    public void TurnSummary_MentionsTokensAndContext()
    {
        var text = ThreadText.DescribeTurn(new TurnCompletedEvent(false, "ok", null, 1000, 1, [], null)
            { Usage = new TokenUsage(1000, 2000, 10_000), ContextTokens = 50_000, ContextWindow = 200_000 });
        Assert.Contains("13 k jetons (2 k en sortie)", text);
        Assert.Contains("contexte 25 %", text);
    }

    [Fact]
    public void History_RoundTripsUsageFields()
    {
        var record = new AgentSessionRecord { Id = "r" };
        record.Events.Add(new TurnCompletedEvent(false, null, null, 1, 1, [], null) { Usage = new TokenUsage(1, 2, 3, 4), ContextTokens = 9, ContextWindow = 10 });
        var json = System.Text.Json.JsonSerializer.Serialize(record);
        var back = System.Text.Json.JsonSerializer.Deserialize<AgentSessionRecord>(json)!;
        var done = Assert.IsType<TurnCompletedEvent>(Assert.Single(back.Events));
        Assert.Equal(new TokenUsage(1, 2, 3, 4), done.Usage);
        Assert.Equal(9, done.ContextTokens);
        Assert.Equal(10, done.ContextWindow);
    }

    [Theory]
    [InlineData("2 000 000", 2_000_000)]
    [InlineData("500k", 500_000)]
    [InlineData("1,5 M", 1_500_000)]
    [InlineData("42", 42)]
    public void TokenCount_IsParsed(string text, long expected)
    {
        Assert.Null(UsageStatistics.TryParseTokenCount(text, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-5")]
    [InlineData("abc")]
    [InlineData("0")]
    public void TokenCount_RejectsInvalid(string text) =>
        Assert.NotNull(UsageStatistics.TryParseTokenCount(text, out _));

    [Fact]
    public async Task HistoryStore_RoundTripsTurnWithUsage()
    {
        using var temp = new TempDirectory();
        var store = new AgentHistoryStore(temp.Path);
        var record = new AgentSessionRecord { Id = "u1", ProviderId = "claude-code", WorkingDirectory = "/p" };
        record.Events.Add(new UserPromptEvent("Bonjour"));
        // Grandes valeurs : le masquage des secrets ne doit pas les prendre pour des jetons d'accès.
        var usage = new TokenUsage(1_234_567, 234_567, 34_567_890, 4_567_890);
        record.Events.Add(new TurnCompletedEvent(false, "ok", 0.5, 10, 1, [], null) { Usage = usage, ContextTokens = 150_000, ContextWindow = 1_000_000 });
        await store.SaveAsync(record);

        var back = store.Load("u1");
        Assert.NotNull(back);
        var done = back!.Events.OfType<TurnCompletedEvent>().Single();
        Assert.Equal(usage, done.Usage);
        Assert.Equal(150_000, done.ContextTokens);
        Assert.Equal(1_000_000, done.ContextWindow);
        Assert.Single(store.LoadAll());
    }

    [Fact]
    public void Project_WeeklyLimitUsesAverageRateOfTheWindow()
    {
        // Fenêtre de 7 jours commencée il y a 4 jours : 4 000 jetons → 1 000 jetons par jour en moyenne, quel que soit le rythme récent.
        var session = Session("a", "claude-code", "/p", (1, 4000, null));
        var limit = new UsageLimitInfo("claude-code", "seven_day", "allowed", 0.4, Now.AddDays(3), Now);

        var p = UsageStatistics.Project(limit, [session], Now, tokensPerHour: 1_000_000)!;

        Assert.Equal(0.4 + 0.4 / 4 * 3, p.ProjectedFraction!.Value, 3);
        Assert.Null(p.TimeToFull);
    }
}
