using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class ProjectSnapshotTests
{
    [Fact]
    public void Diff_ListsCreatedModifiedAndDeletedFiles_AndIgnoresExcludedDirectories()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("garde.txt"), "a");
        File.WriteAllText(dir.File("modifie.txt"), "a");
        File.WriteAllText(dir.File("supprime.txt"), "a");
        Directory.CreateDirectory(dir.File("node_modules"));
        var before = ProjectSnapshot.Capture(dir.Path);

        File.WriteAllText(dir.File("modifie.txt"), "abc");
        File.Delete(dir.File("supprime.txt"));
        Directory.CreateDirectory(dir.File("src"));
        File.WriteAllText(Path.Combine(dir.Path, "src", "nouveau.cs"), "x");
        File.WriteAllText(Path.Combine(dir.Path, "node_modules", "lib.js"), "x");
        var after = ProjectSnapshot.Capture(dir.Path);

        var changes = ProjectSnapshot.Diff(before, after);

        Assert.Equal(
            [
                new FileChange("modifie.txt", FileChangeKind.Modified),
                new FileChange(Path.Combine("src", "nouveau.cs"), FileChangeKind.Created),
                new FileChange("supprime.txt", FileChangeKind.Deleted),
            ],
            changes);
    }

    [Fact]
    public void Capture_IsCapped_AndTruncatedSnapshotDoesNotReportDeletions()
    {
        using var dir = new TempDirectory();
        for (var i = 0; i < 10; i++)
            File.WriteAllText(dir.File($"f{i}.txt"), "a");

        var full = ProjectSnapshot.Capture(dir.Path);
        var capped = ProjectSnapshot.Capture(dir.Path, maxFiles: 3);

        Assert.False(full.Truncated);
        Assert.True(capped.Truncated);
        Assert.Equal(3, capped.Count);
        Assert.DoesNotContain(ProjectSnapshot.Diff(full, capped), c => c.Kind == FileChangeKind.Deleted);
    }
}

public class WorkspaceActivityTests
{
    [Fact]
    public void SameTree_MatchesSameParentAndChildFolders_NotSiblings()
    {
        var root = Path.Combine(Path.GetTempPath(), "proj");
        Assert.True(WorkspaceActivity.SameTree(root, root + Path.DirectorySeparatorChar));
        Assert.True(WorkspaceActivity.SameTree(root, Path.Combine(root, "src")));
        Assert.True(WorkspaceActivity.SameTree(Path.Combine(root, "src"), root));
        Assert.False(WorkspaceActivity.SameTree(root, root + "2"));
        Assert.False(WorkspaceActivity.SameTree(Path.Combine(root, "a"), Path.Combine(root, "b")));
    }

    [Fact]
    public void OverlappingTurns_AreReportedToBothSessions()
    {
        var activity = new WorkspaceActivity();
        var root = Path.Combine(Path.GetTempPath(), "proj");

        var a = activity.Begin("A", "Session A", root);
        Assert.Empty(activity.Overlapping(root, exceptSessionId: "A"));
        var b = activity.Begin("B", "Session B", Path.Combine(root, "src"));
        var elsewhere = activity.Begin("C", "Session C", Path.Combine(Path.GetTempPath(), "autre"));

        Assert.Single(activity.Overlapping(root, exceptSessionId: "A"));
        var overlapsA = a.Complete();
        var overlapsB = b.Complete();
        elsewhere.Dispose();

        Assert.Equal(["Session B"], overlapsA);
        Assert.Equal(["Session A"], overlapsB);
        Assert.Equal(0, activity.ActiveCount);
    }
}

public class ContextTransferTests
{
    [Fact]
    public void Compose_NamesOriginAndQuotesContent()
    {
        var text = ContextTransfer.Compose("Analyse", "demo", "Claude Code", new DateTimeOffset(2026, 11, 26, 10, 5, 0, TimeSpan.Zero),
            "Ligne 1\r\n\r\nLigne 3");

        var lines = text.Split(Environment.NewLine);
        Assert.Contains("« Analyse »", lines[0]);
        Assert.Contains("projet demo, Claude Code", lines[0]);
        Assert.Equal(["> Ligne 1", ">", "> Ligne 3"], lines[1..4]);
        Assert.Equal("[Fin du contexte transmis]", lines[^1]);
    }

    [Fact]
    public void Compose_TruncatesVeryLongContent_AndPrependKeepsDraft()
    {
        var text = ContextTransfer.Compose("s", "p", "f", DateTimeOffset.Now, new string('x', ContextTransfer.MaxContentLength + 10));
        Assert.Contains("tronqué", text);

        var draft = ContextTransfer.PrependToDraft("CTX", "  ma question");
        Assert.Equal("CTX" + Environment.NewLine + Environment.NewLine + "ma question", draft);
    }
}

public class FileTrackingSessionTests
{
    private sealed class WritingProvider(Action<AgentTurnRequest> onTurn) : IAgentProvider
    {
        public string Id => "fake";
        public string DisplayName => "Fake";
        public bool IsIntegrated => true;
        public AgentCapabilities Capabilities => AgentCapabilities.Resume;
        public string InstallHint => string.Empty;
        public string UsageNotice => string.Empty;
        public Task<ProviderDetection> DetectAsync(CancellationToken ct = default) => Task.FromResult(new ProviderDetection { Installed = true });
        public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) => null;

        public async IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            onTurn(request);
            yield return new TurnCompletedEvent(false, "ok", null, 1, 1, [], null);
        }
    }

    [Fact]
    public async Task Turn_RecordsChangedFiles_AndConcurrentSessions_AndSavesHistoryEarly()
    {
        using var dir = new TempDirectory();
        var history = new AgentHistoryStore(dir.File("history"));
        var project = dir.File("projet");
        Directory.CreateDirectory(project);
        var activity = new WorkspaceActivity();
        AgentSession? session = null;
        var savedDuringTurn = false;

        var provider = new WritingProvider(r =>
        {
            savedDuringTurn = history.Load(session!.Record.Id) is not null;
            File.WriteAllText(Path.Combine(r.WorkingDirectory, "notes.txt"), "ok");
        });
        session = AgentSession.Create(provider, project, history, activity, trackFileChanges: true);

        using (activity.Begin("autre", "Autre session", project))
            await session.RunTurnAsync(new ProviderDetection { Installed = true }, "Écris notes.txt", null, null, []);

        Assert.True(savedDuringTurn);
        var files = Assert.IsType<FilesChangedEvent>(session.Record.Events[^1]);
        var change = Assert.Single(files.Changes);
        Assert.Equal("notes.txt", change.RelativePath);
        Assert.Equal(FileChangeKind.Created, change.Kind);
        Assert.Equal("", change.BeforeText);
        Assert.Equal("ok", change.AfterText);
        Assert.Equal(Path.Combine(project, "notes.txt"), change.FullPath);
        Assert.NotNull(change.RestorePointId);
        Assert.True(session.RestorePoints.IsPersistent);
        Assert.True((await new AgentHistoryStore(dir.File("history")).RestorePoints.PrepareAsync(change.RestorePointId)).DeletesFile);
        Assert.Equal(["Autre session"], files.ConcurrentSessions);

        // L'événement survit à l'aller-retour JSON de l'historique.
        var reloaded = history.Load(session.Record.Id)!;
        var json = JsonSerializer.Serialize<AgentEvent>(reloaded.Events[^1]);
        Assert.Contains("notes.txt", json);
        var restored = Assert.IsType<FilesChangedEvent>(reloaded.Events[^1]);
        Assert.Equal(change, Assert.Single(restored.Changes));
    }

    [Fact]
    public async Task Turn_WithoutChanges_AddsNoFileEvent()
    {
        using var dir = new TempDirectory();
        var session = AgentSession.Create(new WritingProvider(_ => { }), dir.Path, history: null, new WorkspaceActivity(), trackFileChanges: true);
        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "rien", null, null, []);
        Assert.DoesNotContain(session.Record.Events, e => e is FilesChangedEvent);
    }
}
