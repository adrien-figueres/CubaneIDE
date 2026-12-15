using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Projects;
using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class VerificationTests
{
    [Theory]
    [InlineData("src/a.cs(12,4): error CS1000: Échec", "src/a.cs", 12, 4, "error")]
    [InlineData("src/a.ts(2,8): warning TS001: attention", "src/a.ts", 2, 8, "warning")]
    [InlineData("src/a.cpp:8:2: error: problème", "src/a.cpp", 8, 2, "error")]
    [InlineData("src/a.cpp:8: warning: problème", "src/a.cpp", 8, 1, "warning")]
    public void ParsesDiagnosticLocations(string text, string expectedPath, int line, int column, string severity)
    {
        using var dir = new TempDirectory();
        var result = VerificationDiagnostics.Parse(text, dir.Path)!;
        Assert.NotNull(result); Assert.Equal(Path.GetFullPath(expectedPath, dir.Path), result.Path);
        Assert.Equal(line, result.Line); Assert.Equal(column, result.Column); Assert.Equal(severity, result.Severity);
        Assert.Null(VerificationDiagnostics.Parse("0 erreurs", dir.Path));
    }

    [Theory]
    [InlineData("dotnet build", true)]
    [InlineData("dotnet test --no-build", true)]
    [InlineData("npm run lint", true)]
    [InlineData("cargo test", true)]
    [InlineData("python3 -m pytest", true)]
    [InlineData("dotnet test && echo OK", false)]
    [InlineData("echo tests réussis", false)]
    [InlineData("npm install", false)]
    [InlineData("/bin/bash -lc 'dotnet test'", false)]
    [InlineData("dotnet testing", false)]
    public void CliClassificationDoesNotTrustProseOrCompoundCommands(string command, bool expected) => Assert.Equal(expected, TurnVerification.IsVerification(command));

    [Fact]
    public async Task ResultsAttachToOriginalTurnEvenAfterAnotherTurn_AndSurviveHistory()
    {
        using var dir = new TempDirectory();
        var history = new AgentHistoryStore(dir.File("history"));
        var record = new AgentSessionRecord { WorkingDirectory = dir.Path };
        var first = new UserPromptEvent("première demande"); var second = new UserPromptEvent("seconde") { TurnId = "second" };
        record.Events.Add(first); record.Events.Add(new AssistantTextEvent("réponse")); record.Events.Add(second);
        var session = new AgentSession(DetectedOnlyProvider.Gemini(), record, history);
        var key = TurnVerification.Key(record, first);
        var started = Result(dir.Path) with { Status = VerificationStatus.Running };
        await session.RecordVerificationAsync(key, started);
        await session.RecordVerificationAsync(key, started with { Status = VerificationStatus.Succeeded, ExitCode = 0 });
        Assert.Equal(VerificationStatus.Succeeded, Assert.Single(TurnVerification.Results(record, key)).Status);
        Assert.Empty(TurnVerification.Results(record, "second"));
        var reloaded = history.Load(record.Id)!;
        Assert.Equal(key, TurnVerification.Key(reloaded, reloaded.Events.OfType<UserPromptEvent>().First()));
        Assert.Single(TurnVerification.Results(reloaded, key));
        Assert.Equal(TurnVerification.Results(reloaded, key), TurnVerification.ResultsByTurn(reloaded)[key]);
        await Assert.ThrowsAsync<ArgumentException>(() => session.RecordVerificationAsync("inexistant", started));
    }

    [Fact]
    public void CliWithoutExitCodeIsNotSuccessful_AndClaimsStaySeparate()
    {
        using var dir = new TempDirectory(); var record = new AgentSessionRecord { WorkingDirectory = dir.Path };
        var prompt = new UserPromptEvent("demande") { TurnId = "turn" }; record.Events.Add(prompt);
        record.Events.Add(new ToolCallEvent("test", "Bash", "dotnet test", """{"command":"dotnet test"}"""));
        record.Events.Add(new ToolResultEvent("test", "Tous les tests sont réussis", false));
        var first = Assert.Single(TurnVerification.Results(record, "turn"));
        Assert.Equal(VerificationSource.Cli, first.Source); Assert.Equal(VerificationStatus.Unconfirmed, first.Status);
        record.Events.Add(new ToolResultEvent("test", "ok", false) { ExitCode = 0 });
        Assert.Equal(VerificationStatus.Succeeded, Assert.Single(TurnVerification.Results(record, "turn")).Status);
        Assert.Empty(TurnVerification.Results(record, "autre"));
        record.Events.Add(new UserPromptEvent("nouveau tour") { TurnId = "autre" });
        record.Events.Add(new ToolResultEvent("test", "sans appel dans ce tour", true));
        var index = TurnVerification.ResultsByTurn(record);
        Assert.Equal(TurnVerification.Results(record, "turn"), index["turn"]);
        Assert.Empty(index["autre"]);
    }

    [Fact]
    public async Task DetectsChangedFilesAndWorkspaceFreshnessIncludingSameStampChanges()
    {
        using var dir = new TempDirectory(); var file = dir.File("a.cs"); File.WriteAllText(file, "avant");
        var before = ProjectSnapshot.Capture(dir.Path, captureContent: true);
        File.WriteAllText(file, "après");
        var changes = ProjectSnapshot.Diff(before, ProjectSnapshot.Capture(dir.Path, captureContent: true));
        Assert.Equal(TurnFileRelation.Matches, await VerificationRunner.RelationAsync(changes, dir.Path));
        var fingerprint = await VerificationRunner.FingerprintAsync(dir.Path);
        var time = File.GetLastWriteTimeUtc(file);
        File.WriteAllText(file, "autre!"); // même taille UTF-8 que « après »
        File.SetLastWriteTimeUtc(file, time);
        Assert.NotEqual(fingerprint.Digest, (await VerificationRunner.FingerprintAsync(dir.Path)).Digest);
        Assert.Equal(TurnFileRelation.Different, await VerificationRunner.RelationAsync(changes, dir.Path));
        Assert.Equal(TurnFileRelation.Unknown, await VerificationRunner.RelationAsync([], dir.Path));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task CapturesVeryShortProcessOutputAndExitReliably(int code)
    {
        using var dir = new TempDirectory();
        var line = OperatingSystem.IsWindows() ? $"echo src/a.cs(2,3): error CS001: exemple & echo derniere-ligne & exit /b {code}" :
            $"printf 'src/a.cs(2,3): error CS001: exemple\\nderniere-ligne\\n'; exit {code}";
        var command = Command(line);
        var result = await VerificationRunner.RunAsync(command, dir.Path, Result(dir.Path), CancellationToken.None);
        Assert.Equal(code, result.ExitCode);
        Assert.Equal(code == 0 ? VerificationStatus.Succeeded : VerificationStatus.Failed, result.Status);
        Assert.Contains("derniere-ligne", result.Output); Assert.Single(result.Diagnostics);
        Assert.NotNull(result.WorkspaceDigest); Assert.False(result.ChangedDuringRun);
    }

    [Fact]
    public async Task CancellationProducesCancelledResult_AndStartupErrorsAreNotSuccess()
    {
        using var dir = new TempDirectory(); using var cts = new CancellationTokenSource(300);
        var line = OperatingSystem.IsWindows() ? "ping -n 20 127.0.0.1 >nul" : "sleep 20";
        var result = await VerificationRunner.RunAsync(Command(line), dir.Path, Result(dir.Path), cts.Token).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(VerificationStatus.Cancelled, result.Status);
        var failed = await VerificationRunner.RunAsync(Command("echo x"), dir.File("absent"), Result(dir.Path), CancellationToken.None);
        Assert.Equal(VerificationStatus.Failed, failed.Status); Assert.Null(failed.ExitCode);
    }

    [Fact]
    public async Task MasksOutputAndDetectsWorkspaceChangesDuringCommand()
    {
        using var dir = new TempDirectory();
        var command = Command(OperatingSystem.IsWindows() ? "echo password=supersecret & echo changed>source.txt" : "printf 'password=supersecret\\n'; printf changed >source.txt");
        var result = await VerificationRunner.RunAsync(command, dir.Path, Result(dir.Path), CancellationToken.None);
        Assert.DoesNotContain("supersecret", result.Output); Assert.Contains("masqué", result.Output);
        Assert.True(result.ChangedDuringRun);
    }

    [Fact]
    public void VerificationEventHasPolymorphicRoundTrip()
    {
        using var dir = new TempDirectory(); AgentEvent e = new TurnVerificationEvent("turn", Result(dir.Path));
        var restored = JsonSerializer.Deserialize<AgentEvent>(JsonSerializer.Serialize(e));
        Assert.IsType<TurnVerificationEvent>(restored);
    }

    [Fact]
    public void SessionLeaseIsBalancedAndReleasedOnce()
    {
        var session = AgentSession.Create(DetectedOnlyProvider.Gemini(), Path.GetTempPath(), null);
        var releases = 0; session.RetentionReleased += () => releases++;
        var first = session.Retain(); var second = session.Retain();
        Assert.True(session.IsRetained); first.Dispose(); Assert.True(session.IsRetained);
        second.Dispose(); second.Dispose(); Assert.False(session.IsRetained); Assert.Equal(1, releases);
    }

    [Fact]
    public void StructuredCliExitCodesAreRetainedWithoutTrustingText()
    {
        var codex = new Cubane.Core.Agents.Codex.CodexStreamParser();
        var result = codex.Parse("""{"type":"item.completed","item":{"id":"x","type":"command_execution","command":"dotnet test","exit_code":3,"aggregated_output":"ok"}}""").OfType<ToolResultEvent>().Single();
        Assert.Equal(3, result.ExitCode); Assert.True(result.IsError);
        var claude = Cubane.Core.Agents.ClaudeCode.ClaudeCodeStreamParser.Parse("""{"type":"user","tool_use_result":{"exit_code":2},"message":{"content":[{"type":"tool_result","tool_use_id":"x","content":"ok"}]}}""").OfType<ToolResultEvent>().Single();
        Assert.Equal(2, claude.ExitCode); Assert.True(claude.IsError);
    }

    [Fact]
    public async Task BoundedLogRetainsTailAndDetectsDiagnosticsBeyondTheHead()
    {
        using var dir = new TempDirectory();
        var script = dir.File(OperatingSystem.IsWindows() ? "output.cmd" : "output.sh");
        if (OperatingSystem.IsWindows())
            File.WriteAllText(script, "@echo off\r\nfor /L %%i in (1,1,1600) do echo abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyz\r\necho last.cs(4,2): error CS001: dernier\r\n");
        else File.WriteAllText(script, "i=0\nwhile [ $i -lt 1600 ]; do echo abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyz; i=$((i+1)); done\necho 'last.cs(4,2): error CS001: dernier'\n");
        var line = OperatingSystem.IsWindows() ? "output.cmd" : "sh output.sh";
        var result = await VerificationRunner.RunAsync(Command(line), dir.Path, Result(dir.Path), CancellationToken.None);
        Assert.True(result.OutputTruncated); Assert.True(result.Output.Length < 129_000);
        Assert.Contains("dernier", result.Output); Assert.Single(result.Diagnostics);
    }

    private static ProjectCommand Command(string line) => new() { Name = "test", CommandLine = line, Group = CommandGroup.Test, Source = "simulation" };
    private static VerificationResult Result(string root) => new(Guid.NewGuid().ToString("N"), VerificationSource.Cubane, "test", root, "test", root, VerificationStatus.Running, DateTimeOffset.Now);
}
