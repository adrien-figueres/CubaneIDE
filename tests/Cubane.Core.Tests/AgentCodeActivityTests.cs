using System.Runtime.CompilerServices;
using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Agents.Codex;
using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class AgentCodeActivityTests
{
    [Theory]
    [InlineData("Read", "{\"file_path\":\"src/a.cs\",\"offset\":12}", CodeActionKind.Read, "src/a.cs", 12)]
    [InlineData("Write", "{\"file_path\":\"src/a.cs\"}", CodeActionKind.Write, "src/a.cs", 1)]
    [InlineData("Edit", "{\"file_path\":\"src/a.cs\"}", CodeActionKind.Write, "src/a.cs", 1)]
    [InlineData("Bash", "{\"command\":\"rm a.cs\"}", CodeActionKind.Command, null, 1)]
    [InlineData("Read", "{\"file_path\":\"a\",\"offset\":\"invalide\"}", CodeActionKind.Read, "a", 1)]
    public void NormalizesKnownFieldsWithoutGuessingShellEffects(string name, string input, CodeActionKind kind, string? path, int line)
    {
        var action = Assert.Single(AgentCodeActions.Describe(new("id", name, "résumé", input)));
        Assert.Equal(kind, action.Operation); Assert.Equal(path, action.Path); Assert.Equal(line, action.Line);
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("null")]
    [InlineData("[]")]
    public void UnknownOrMalformedInputsDoNotInventActions(string input) =>
        Assert.Empty(AgentCodeActions.Describe(new("id", "inconnu", "texte", input)));

    [Fact]
    public void CodexFinalTargetsCanDifferFromInitialTargets_AndFailureRemainsCliOnly()
    {
        var parser = new CodexStreamParser();
        var tracker = new AgentCodeActivity();
        foreach (var e in parser.Parse("""{"type":"item.started","item":{"id":"a","type":"file_change","changes":[]}}""")) tracker.Apply(e);
        foreach (var e in parser.Parse("""{"type":"item.completed","item":{"id":"a","type":"file_change","status":"failed","changes":[{"kind":"delete","path":"a.cs"},{"kind":"add","path":"b.cs"}]}}""")) tracker.Apply(e);
        Assert.Equal(2, tracker.Rows.Count);
        Assert.All(tracker.Rows, row => { Assert.Equal("CLI", row.Source); Assert.Equal(CodeActionState.Failed, row.State); });
        Assert.Contains(tracker.Rows, row => row.Action.Operation == CodeActionKind.Create);
        Assert.Contains(tracker.Rows, row => row.Action.Operation == CodeActionKind.Delete);
    }

    [Fact]
    public void CodexUpdatesTargetsWhileActionIsStillRunning()
    {
        var parser = new CodexStreamParser(); var tracker = new AgentCodeActivity();
        foreach (var e in parser.Parse("""{"type":"item.started","item":{"id":"a","type":"file_change","changes":[]}}""")) tracker.Apply(e);
        var update = """{"type":"item.updated","item":{"id":"a","type":"file_change","changes":[{"kind":"update","path":"a.cs"}]}}""";
        foreach (var e in parser.Parse(update)) tracker.Apply(e);
        Assert.Equal(CodeActionState.Running, Assert.Single(tracker.Rows).State);
        Assert.Empty(parser.Parse(update));
    }

    [Fact]
    public void FinalTargetsReplaceEarlierCliTargets_AndAnEmptyFinalDiskSummaryIsExplicit()
    {
        var tracker = new AgentCodeActivity();
        tracker.Apply(new CodeActionProgressEvent("x", [new(CodeActionKind.Write, "a", "a"), new(CodeActionKind.Write, "b", "b")]));
        tracker.Apply(new ToolResultEvent("x", "ok", false) { CodeActions = [new(CodeActionKind.Write, "a", "a")] });
        Assert.Equal("a", Assert.Single(tracker.Rows).Action.Path);
        tracker.Apply(new FilesChangedEvent([], false, []));
        Assert.Contains("0 fichier", tracker.FinalSummary);
    }

    [Fact]
    public void TracksPendingSuccessFailureAndSubagentWithoutDuplicateResults()
    {
        var tracker = new AgentCodeActivity();
        var call = new ToolCallEvent("read", "Read", "a.cs", """{"file_path":"a.cs"}""") { ParentToolUseId = "parent" };
        tracker.Apply(call); Assert.Equal(CodeActionState.Running, Assert.Single(tracker.Rows).State);
        tracker.Apply(new ToolResultEvent("read", "ok", false));
        tracker.Apply(new ToolResultEvent("read", "ok", false));
        Assert.Equal(CodeActionState.Completed, Assert.Single(tracker.Rows).State);
        Assert.Equal("parent", tracker.Rows[0].ParentId);
        tracker.Apply(call with { Id = "edit", Name = "Edit" });
        tracker.Finish();
        Assert.Equal(CodeActionState.Unconfirmed, tracker.Rows.Single(r => r.State != CodeActionState.Completed).State);
    }

    [Fact]
    public void DiskAndCliStayDistinct_BoundsAndConflictWarningSurviveFinalReconciliation()
    {
        var tracker = new AgentCodeActivity();
        tracker.Apply(new ToolCallEvent("a", "Write", "a", """{"file_path":"a"}"""));
        tracker.Apply(new WorkspaceObservedEvent("a", FileChangeKind.Created, ["autre"]));
        Assert.Equal(2, tracker.Rows.Count);
        tracker.Apply(new ConcurrentFileEvent("a", ["autre"]));
        tracker.Apply(new WorkspaceObservedEvent(null, null, [], "partiel"));
        tracker.Apply(new FilesChangedEvent(Enumerable.Range(0, 250).Select(i => new FileChange(i + ".cs", FileChangeKind.Modified)).ToList(), false, []));
        Assert.Equal(AgentCodeActivity.MaxRows, tracker.Rows.Count);
        Assert.True(tracker.Limited); Assert.Contains("autre", tracker.ConflictWarning); Assert.Equal("partiel", tracker.MonitorWarning);
    }

    [Fact]
    public void ConcurrentTargetsAreReportedToBothSessions_OnlyWhenThereIsAWriter()
    {
        using var dir = new TempDirectory();
        var activity = new WorkspaceActivity();
        using var a = activity.Begin("a", "Agent A", dir.Path);
        using var b = activity.Begin("b", "Agent B", dir.Path);
        var file = dir.File("a.cs");
        activity.TargetFile("a", file, false); activity.TargetFile("b", file, false);
        Assert.Empty(activity.FileConflicts("a"));
        activity.TargetFile("b", file, true);
        Assert.Equal(["Agent B"], Assert.Single(activity.FileConflicts("a")).Sessions);
        Assert.Equal(["Agent A"], Assert.Single(activity.FileConflicts("b")).Sessions);
        b.Complete();
        Assert.Single(activity.FileConflicts("a")); // signal historique du tour, pas un verrou actif
    }

    [Fact]
    public void NewEventsRoundTripThroughHistory_AndOldToolEventsStillWork()
    {
        AgentEvent[] events = [new WorkspaceObservedEvent("a.cs", FileChangeKind.Modified, ["Autre"]), new ConcurrentFileEvent("a.cs", ["Autre"])];
        foreach (var e in events)
        {
            var json = JsonSerializer.Serialize<AgentEvent>(e);
            Assert.Equal(e.GetType(), JsonSerializer.Deserialize<AgentEvent>(json)!.GetType());
        }
        var old = JsonSerializer.Deserialize<AgentEvent>("""{"kind":"tool_call","Id":"x","Name":"Read","Summary":"a","InputJson":"{\"file_path\":\"a\"}"}""")!;
        var tracker = new AgentCodeActivity(); tracker.Apply(old); Assert.Single(tracker.Rows);
    }

    private sealed class HoldingProvider(Task release, string path, TaskCompletionSource? written = null) : IAgentProvider
    {
        public string Id => "fake"; public string DisplayName => "Simulation"; public bool IsIntegrated => true;
        public AgentCapabilities Capabilities => AgentCapabilities.Streaming;
        public string InstallHint => ""; public string UsageNotice => "";
        public Task<ProviderDetection> DetectAsync(CancellationToken ct = default) => Task.FromResult(new ProviderDetection { Installed = true });
        public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) => null;
        public async IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request, [EnumeratorCancellation] CancellationToken ct = default)
        {
            yield return new ToolCallEvent("edit", "Edit", path, JsonSerializer.Serialize(new { file_path = path }));
            await File.WriteAllTextAsync(path, "après\n", ct);
            written?.TrySetResult();
            await release.WaitAsync(ct);
            yield return new ToolResultEvent("edit", "ok", false);
            yield return new TurnCompletedEvent(false, "ok", null, 1, 1, [], null);
        }
    }

    [Fact]
    public async Task OverlongWorkspaceCapture_StartsTheAgentWithoutFileTracking()
    {
        using var dir = new TempDirectory();
        var file = dir.File("a.cs"); File.WriteAllText(file, "avant");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        release.SetResult();
        var session = AgentSession.Create(new HoldingProvider(release.Task, file), dir.Path, null, new WorkspaceActivity(), true);
        session.CaptureBudget = TimeSpan.Zero; // relevé jugé trop long d'emblée
        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "modifier", null, null, []).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(session.Record.Events, e => e is AgentNoticeEvent n && n.Message.StartsWith("Suivi des fichiers désactivé", StringComparison.Ordinal));
        Assert.Contains(session.Record.Events, e => e is TurnCompletedEvent);
        Assert.DoesNotContain(session.Record.Events, e => e is FilesChangedEvent);
        Assert.False(session.IsBusy);
    }

    [Fact]
    public async Task CancelDuringWorkspaceCapture_EndsTheTurnWithoutStartingTheAgent()
    {
        using var dir = new TempDirectory();
        var file = dir.File("a.cs"); File.WriteAllText(file, "avant");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = AgentSession.Create(new HoldingProvider(release.Task, file), dir.Path, null, new WorkspaceActivity(), true);
        session.CaptureBudget = TimeSpan.FromMinutes(5);
        // Arrêt demandé dès que le tour est marqué occupé, donc avant ou pendant le relevé.
        session.BusyChanged += () => { if (session.IsBusy) session.Cancel(); };
        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "modifier", null, null, []).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains(session.Record.Events, e => e is AgentNoticeEvent { Message: "Tour interrompu à votre demande." });
        Assert.DoesNotContain(session.Record.Events, e => e is ToolCallEvent);
        Assert.Equal("avant", File.ReadAllText(file));
        Assert.False(session.IsBusy);
    }

    [Fact]
    public async Task SilentRunningProviderStillEmitsVerifiedDiskChangeBeforeTurnEnds()
    {
        using var dir = new TempDirectory();
        var file = dir.File("a.cs"); File.WriteAllText(file, "avant\n");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observed = new TaskCompletionSource<WorkspaceObservedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var activity = new WorkspaceActivity();
        var session = AgentSession.Create(new HoldingProvider(release.Task, file), dir.Path, null, activity, true);
        session.EventAdded += e => { if (e is WorkspaceObservedEvent { Path: not null } disk) observed.TrySetResult(disk); };
        var turn = session.RunTurnAsync(new ProviderDetection { Installed = true }, "modifier", null, null, []);
        try
        {
            var disk = await observed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(session.IsBusy); Assert.Equal(file, disk.Path); Assert.Equal(FileChangeKind.Modified, disk.Change);
            Assert.Empty(disk.ConcurrentSessions); Assert.DoesNotContain(session.Record.Events, e => e is FilesChangedEvent);
        }
        finally { release.TrySetResult(); await turn; }
        Assert.IsType<FilesChangedEvent>(session.Record.Events[^1]);
    }

    [Fact]
    public async Task CancellationDisposesPendingStreamAndWatcherCleanly()
    {
        using var dir = new TempDirectory(); var path = dir.File("a"); File.WriteAllText(path, "avant");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = AgentSession.Create(new HoldingProvider(release.Task, path), dir.Path, null, new WorkspaceActivity(), true);
        var turn = session.RunTurnAsync(new ProviderDetection { Installed = true }, "modifier", null, null, []);
        await Task.Delay(150); session.Cancel();
        await turn.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(session.IsBusy);
        Assert.DoesNotContain(session.Record.Events.OfType<AgentErrorEvent>(), e => e.Code == "unexpected");
        Assert.Contains(session.Record.Events.OfType<AgentNoticeEvent>(), e => e.Message.StartsWith("Tour interrompu"));
    }

    [Fact]
    public async Task TwoLiveSessionsReceiveSameFileAlertEvenWhileBothProvidersAreSilent()
    {
        using var dir = new TempDirectory(); var path = dir.File("a.cs"); File.WriteAllText(path, "avant");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstAlert = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondAlert = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstWritten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var activity = new WorkspaceActivity();
        var a = AgentSession.Create(new HoldingProvider(release.Task, path, firstWritten), dir.Path, null, activity);
        var b = AgentSession.Create(new HoldingProvider(release.Task, path), dir.Path, null, activity);
        a.EventAdded += e => { if (e is ConcurrentFileEvent) firstAlert.TrySetResult(); };
        b.EventAdded += e => { if (e is ConcurrentFileEvent) secondAlert.TrySetResult(); };
        var first = a.RunTurnAsync(new ProviderDetection { Installed = true }, "A", null, null, []);
        // Le contenu peut déjà être visible avant la fermeture du handle Windows : attendre la fin effective de l'écriture.
        await firstWritten.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = b.RunTurnAsync(new ProviderDetection { Installed = true }, "B", null, null, []);
        try { await Task.WhenAll(firstAlert.Task, secondAlert.Task).WaitAsync(TimeSpan.FromSeconds(10)); Assert.True(a.IsBusy && b.IsBusy); }
        finally { release.TrySetResult(); await Task.WhenAll(first, second); }
    }

    [Fact]
    public async Task MonitorIgnoresGeneratedFilesAndCoalescesRepeatedWrites()
    {
        using var dir = new TempDirectory();
        Directory.CreateDirectory(dir.File("node_modules"));
        File.WriteAllText(dir.File("a.cs"), "avant");
        var before = ProjectSnapshot.Capture(dir.Path, captureContent: true);
        using var monitor = new LiveFileMonitor([dir.Path], [before]);
        File.WriteAllText(dir.File("node_modules/lib.js"), "généré");
        File.WriteAllText(dir.File("a.cs"), "intermédiaire");
        File.WriteAllText(dir.File("a.cs"), "final");
        var seen = new List<WorkspaceObservedEvent>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(5) && seen.Count == 0)
        { await Task.Delay(50); seen.AddRange(await monitor.DrainAsync(null)); }
        monitor.Stop(); seen.AddRange(await monitor.DrainAsync(null));
        Assert.All(seen.Where(e => e.Path is not null), e => Assert.Equal(dir.File("a.cs"), e.Path));
        Assert.Single(seen, e => e.Path is not null);
    }
}
