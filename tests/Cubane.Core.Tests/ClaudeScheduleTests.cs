using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Tests;

public class ClaudeScheduleTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 7, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static ClaudeSchedule Sample(string folder) => new(Guid.NewGuid(), "Revue", folder, "Relis le code",
        "claude-opus-5-6", new(2026, 12, 21), new(8, 0), ClaudeFrequency.Daily, "UTC", true);

    [Theory]
    [InlineData(ClaudeFrequency.Once, null)]
    [InlineData(ClaudeFrequency.Daily, 26)]
    [InlineData(ClaudeFrequency.Weekdays, 28)]
    [InlineData(ClaudeFrequency.Weekly, 28)]
    public void NextIsStrictlyLaterAndRespectsWeekdays(ClaudeFrequency frequency, int? day)
    {
        var task = Sample(Path.GetTempPath()) with { Frequency = frequency };
        Assert.Equal(day, task.Next(new(2026, 12, 25, 8, 0, 0, TimeSpan.Zero))?.Day);
    }

    [Fact]
    public void SpringGapMovesToFirstValidMinuteAndAutumnRunsOnce()
    {
        var task = Sample(Path.GetTempPath()) with { Zone = "Europe/Paris", Start = new(2026, 3, 29), Time = new(2, 30) };
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 1, 0, 0, TimeSpan.Zero), task.Next(new(2026, 3, 28, 1, 0, 0, TimeSpan.Zero)));
        var first = task.Next(new(2026, 10, 25, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero), first);
        Assert.Equal(26, task.Next(first!.Value)!.Value.Day);
    }

    [Fact]
    public async Task PersistsBeforeStartingAndDoesNotReplayOnRestart()
    {
        using var root = new TempDirectory();
        var clock = new Clock();
        var count = 0;
        var task = Sample(root.Path) with { Frequency = ClaudeFrequency.Once };
        Task<string> Run(ClaudeSchedule _, CancellationToken token)
        {
            count++;
            return Task.FromResult("sk-ant-1234567890123456789012");
        }
        await using (var scheduler = new ClaudeScheduler(root.Path, Run, clock))
        {
            await scheduler.InitializeAsync();
            await scheduler.SaveAsync(task);
            clock.Now = clock.Now.AddHours(1);
            await scheduler.TickAsync();
            await scheduler.TickAsync();
            Assert.False(scheduler.Items.Single().Task.Enabled);
        }
        await using var reopened = new ClaudeScheduler(root.Path, Run, clock);
        await reopened.InitializeAsync();
        await reopened.TickAsync();
        Assert.Equal(1, count);
        Assert.Equal(SecretRedactor.Mask, reopened.Items.Single().History.Single().Output);
    }

    [Fact]
    public async Task SkipMissedRunsAndPreventOverlapWithoutLosingCancellation()
    {
        using var root = new TempDirectory();
        var clock = new Clock();
        var task = Sample(root.Path);
        await using var scheduler = new ClaudeScheduler(root.Path, async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return "impossible";
        }, clock);
        await scheduler.InitializeAsync();
        await scheduler.SaveAsync(task);
        clock.Now = clock.Now.AddDays(2).AddHours(2);
        await scheduler.TickAsync();
        Assert.Equal("Ignorée", scheduler.Items.Single().History.Single().State);
        await scheduler.TickAsync(task.Id);
        Assert.True(scheduler.Running(task.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => scheduler.TickAsync(task.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => scheduler.DeleteAsync(task.Id));
        scheduler.Stop(task.Id);
        await scheduler.DisposeAsync();
        Assert.Equal("Interrompue", scheduler.Items.Single().History[0].State);
    }

    [Fact]
    public async Task NeverOverwritesAnUnreadableJournal()
    {
        using var root = new TempDirectory();
        Directory.CreateDirectory(root.File("agents"));
        var file = root.File("agents/claude-tasks.json");
        File.WriteAllText(file, "{");
        await using var scheduler = new ClaudeScheduler(root.Path, (_, _) => Task.FromResult(""));
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(scheduler.InitializeAsync);
        await Assert.ThrowsAsync<InvalidOperationException>(() => scheduler.SaveAsync(Sample(root.Path)));
        Assert.Equal("{", File.ReadAllText(file));
    }

    [Fact]
    public async Task RequiresTrustBeforeDetectionAndForwardsOnlyPlanAndSelectedModel()
    {
        using var root = new TempDirectory();
        var task = Sample(root.Path);
        var provider = new TestClaude();
        await Assert.ThrowsAsync<InvalidOperationException>(() => ClaudeScheduledTurn.RunAsync(provider, task, _ => false, default));
        Assert.False(provider.Detected);
        Assert.Equal("Réponse", await ClaudeScheduledTurn.RunAsync(provider, task, _ => true, default));
        Assert.Equal("plan", provider.Request!.PermissionMode);
        Assert.Empty(provider.Request.AllowedTools);
        Assert.Equal(task.Model, provider.Request.Model);
        Assert.Equal(task.Prompt, provider.Request.Prompt);
        Assert.Null(provider.Request.ResumeSessionId);
    }

    private sealed class TestClaude : IAgentProvider
    {
        public bool Detected;
        public AgentTurnRequest? Request;
        public string Id => ClaudeCodeProvider.ProviderId;
        public string DisplayName => "Test";
        public bool IsIntegrated => true;
        public AgentCapabilities Capabilities => AgentCapabilities.PermissionModes;
        public string InstallHint => "";
        public string UsageNotice => "";
        public Task<ProviderDetection> DetectAsync(CancellationToken ct = default)
        {
            Detected = true;
            return Task.FromResult(new ProviderDetection { Installed = true, Auth = AuthState.LoggedIn, PermissionModes = [new("plan", "", "")] });
        }
        public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) => null;
        public async IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            Request = request;
            await Task.Yield();
            yield return new TurnCompletedEvent(false, "Réponse", null, 1, 1, [], null);
        }
    }
}
