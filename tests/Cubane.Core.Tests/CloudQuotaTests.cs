using System.Runtime.CompilerServices;
using Cubane.Core.Agents;
using Cubane.Core.Cloud;

namespace Cubane.Core.Tests;

public sealed class CloudQuotaTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class Provider : IAgentProvider
    {
        public int Runs;
        public string Id => "essai";
        public string DisplayName => "Essai";
        public bool IsIntegrated => true;
        public AgentCapabilities Capabilities => AgentCapabilities.Resume;
        public string InstallHint => "";
        public string UsageNotice => "";
        public Task<ProviderDetection> DetectAsync(CancellationToken ct = default) => Task.FromResult(new ProviderDetection { Installed = true });
        public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) => null;
        public async IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            Runs++;
            await Task.Yield();
            yield return Turn(100);
        }
    }

    private readonly string _root = Directory.CreateTempSubdirectory("cubane-quota-").FullName;
    private readonly Clock _clock = new();
    public void Dispose() => Directory.Delete(_root, true);

    private static TurnCompletedEvent Turn(long tokens) => new(false, "ok", 0.5, 1, 1, [], null) { Usage = new TokenUsage(tokens, 0) };
    private CloudQuotaBook Book() => new(_root, _clock);
    private static CloudQuota Quota(string period, string unit, long max, Dictionary<string, CloudUsageDay>? others = null) => new(new(period, unit, max), others ?? []);

    [Fact]
    public void Nothing_is_counted_or_limited_without_a_server()
    {
        var book = Book();
        book.SetQuota(Quota(CloudLimit.Day, CloudLimit.Messages, 1));
        Assert.Null(book.Started());
        Assert.Null(book.Refusal());
        Assert.Empty(book.Days);
    }

    [Fact]
    public void Warns_once_then_refuses_and_starts_again_the_next_day()
    {
        var book = Book();
        book.Attach("pc");
        book.SetQuota(Quota(CloudLimit.Day, CloudLimit.Messages, 5));
        for (var i = 0; i < 3; i++) Assert.Null(book.Started());
        Assert.Contains("4 / 5", book.Started());
        Assert.Null(book.Refusal());
        Assert.Null(book.Started());
        Assert.Contains("5 / 5", book.Refusal());

        // Hors ligne et après un redémarrage, la dernière limite connue s'applique toujours.
        Assert.NotNull(Book().Refusal());
        _clock.Now = _clock.Now.AddDays(1);
        Assert.Null(book.Refusal());
    }

    [Fact]
    public void Monthly_tokens_include_other_devices_and_ignore_the_previous_month()
    {
        var book = Book();
        book.Attach("pc");
        book.SetQuota(Quota(CloudLimit.Month, CloudLimit.Tokens, 1000, new() { ["2026-12-01"] = new(3, 600, 0), ["2026-11-30"] = new(9, 9000, 0) }));
        book.Completed(Turn(300));
        Assert.Equal(900, book.Status!.Used);
        Assert.Null(book.Refusal());
        book.Completed(Turn(100));
        Assert.NotNull(book.Refusal());
    }

    [Fact]
    public void A_new_pairing_starts_empty_and_two_windows_share_the_count()
    {
        var first = Book();
        first.Attach("pc");
        var second = Book();
        first.Started();
        second.Started();
        Assert.Equal(2, second.Days.Values.Single().Messages);
        second.Attach("autre");
        Assert.Empty(second.Days);
    }

    [Fact]
    public void Server_merges_reports_without_counting_twice_or_going_down()
    {
        var store = new CloudUsageStore(_root, _clock);
        store.Merge("lea", "a", new() { ["2026-12-24"] = new(5, 500, 1) });
        store.Merge("lea", "a", new() { ["2026-12-24"] = new(5, 500, 1) });
        store.Merge("lea", "a", new() { ["2026-12-24"] = new(1, 10, 0) });
        store.Merge("lea", "b", new() { ["2026-12-24"] = new(2, 50, 0), ["2030-01-01"] = new(9, 9, 9), ["n'importe quoi"] = new(9, 9, 9) });
        store.Merge("max", "c", new() { ["2026-12-24"] = new(100, 0, 0) });

        var reopened = new CloudUsageStore(_root, _clock);
        Assert.Equal(new(7, 550, 1), reopened.Of("lea", CloudLimit.Day));
        Assert.Equal(2, reopened.DaysOf("lea", exceptDevice: "a").Values.Single().Messages);
        reopened.Delete("lea");
        Assert.Equal(CloudUsageDay.Zero, reopened.Of("lea", CloudLimit.Month));
    }

    [Fact]
    public async Task A_session_at_its_limit_keeps_the_message_and_does_not_run_the_agent()
    {
        var book = Book();
        book.Attach("pc");
        book.SetQuota(Quota(CloudLimit.Day, CloudLimit.Messages, 1));
        var provider = new Provider();
        var session = new AgentSession(provider, new AgentSessionRecord { ProviderId = "essai", WorkingDirectory = _root }, null) { Quota = book };
        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "premier", null, null, []);
        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "second", null, null, []);
        Assert.Equal(1, provider.Runs);
        Assert.Equal(100, book.Days.Values.Single().Tokens);
        Assert.Contains(session.Record.Events, e => e is UserPromptEvent { Text: "second" });
        Assert.Equal("quota", Assert.IsType<AgentErrorEvent>(session.Record.Events[^1]).Code);
        Assert.False(session.IsBusy);
    }
}
