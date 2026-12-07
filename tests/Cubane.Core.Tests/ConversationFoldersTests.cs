using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;
using Cubane.Core.Agents.Codex;
using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class ConversationFoldersTests
{
    private sealed class RecordingProvider(Action<AgentTurnRequest> onTurn) : IAgentProvider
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

    private static readonly ProviderDetection WithAddDir = new()
    {
        Installed = true,
        ExecutablePath = "cli",
        Features = new HashSet<string> { AgentFeatures.AdditionalDirectories, CodexProvider.FeatureResume },
    };

    [Fact]
    public void Validate_RefusesMissingRelativeDuplicateAndPrimaryFolders()
    {
        using var dir = new TempDirectory();
        var main = Directory.CreateDirectory(dir.File("main")).FullName;
        var other = Directory.CreateDirectory(dir.File("other")).FullName;
        var record = new AgentSessionRecord { WorkingDirectory = main };

        Assert.NotNull(ConversationFolders.Validate(record, null));
        Assert.NotNull(ConversationFolders.Validate(record, "relatif"));
        Assert.NotNull(ConversationFolders.Validate(record, dir.File("absent")));
        Assert.NotNull(ConversationFolders.Validate(record, main + Path.DirectorySeparatorChar));
        Assert.Null(ConversationFolders.Validate(record, other));

        ConversationFolders.Add(record, other + Path.DirectorySeparatorChar);
        Assert.Equal([other], record.ExtraDirectories);
        Assert.NotNull(ConversationFolders.Validate(record, other));
        Assert.Throws<ArgumentException>(() => ConversationFolders.Add(record, other));
        Assert.Equal([main, other], record.AllDirectories);
    }

    [Fact]
    public void Remove_KeepsPrimaryFolderAndClearsEmptyList()
    {
        var record = new AgentSessionRecord { WorkingDirectory = "/main", AdditionalDirectories = ["/a"] };
        Assert.False(ConversationFolders.Remove(record, "/main"));
        Assert.True(ConversationFolders.Remove(record, "/a/"));
        Assert.Null(record.AdditionalDirectories);
        Assert.Equal(["/main"], record.AllDirectories);
    }

    [Fact]
    public void Validate_LimitsNumberOfFolders()
    {
        using var dir = new TempDirectory();
        var record = new AgentSessionRecord { WorkingDirectory = dir.Path };
        for (var i = 0; i < ConversationFolders.MaxAdditionalDirectories; i++)
            ConversationFolders.Add(record, Directory.CreateDirectory(dir.File($"d{i}")).FullName);
        Assert.NotNull(ConversationFolders.Validate(record, Directory.CreateDirectory(dir.File("trop")).FullName));
    }

    [Fact]
    public void CreateStandalone_UsesOwnWorkingDirectoryInConfiguration()
    {
        using var dir = new TempDirectory();
        var extra = Directory.CreateDirectory(dir.File("docs")).FullName;
        var record = ConversationFolders.CreateStandalone(dir.Path, "claude-code", [extra, dir.File("absent")]);

        Assert.True(record.IsStandalone);
        Assert.Equal(ConversationFolders.StandaloneDirectory(dir.Path, record.Id), record.WorkingDirectory);
        Assert.False(Directory.Exists(record.WorkingDirectory));
        Assert.True(ConversationFolders.IsStandaloneDirectory(dir.Path, record.WorkingDirectory));
        Assert.False(ConversationFolders.IsStandaloneDirectory(dir.Path, extra));
        Assert.Equal([extra], record.ExtraDirectories);
        Assert.Throws<ArgumentException>(() => ConversationFolders.StandaloneDirectory(dir.Path, "../x"));
    }

    [Fact]
    public async Task History_SeparatesStandaloneConversationsFromProjects_AndStaysCompatible()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.File("history"));
        var project = new AgentSessionRecord { ProviderId = "claude-code", WorkingDirectory = "/projet", AdditionalDirectories = ["/lib"] };
        var standalone = new AgentSessionRecord { ProviderId = "claude-code", WorkingDirectory = "/projet", IsStandalone = true };
        await store.SaveAsync(project);
        await store.SaveAsync(standalone);

        Assert.Equal([project.Id], store.List("/projet").Select(r => r.Id));
        Assert.Equal([standalone.Id], store.ListStandalone().Select(r => r.Id));
        Assert.Equal(["/lib"], store.Load(project.Id)!.ExtraDirectories);
        Assert.DoesNotContain("IsStandalone", File.ReadAllText(Path.Combine(store.Directory, project.Id + ".json")));

        // Ancien historique (sans les nouveaux champs) : conversation de projet sans dossier associé.
        var old = JsonSerializer.Deserialize<AgentSessionRecord>("""{"SchemaVersion":1,"Id":"old","WorkingDirectory":"/p","Events":[]}""")!;
        Assert.False(old.IsStandalone);
        Assert.Empty(old.ExtraDirectories);
    }

    [Fact]
    public void CreateChild_CopiesFoldersWithoutSharingTheList()
    {
        var parent = new AgentSessionRecord { WorkingDirectory = "/w", IsStandalone = true, AdditionalDirectories = ["/a"] };
        var child = AgentSessionHierarchy.CreateChild(parent);
        Assert.True(child.IsStandalone);
        Assert.Equal(["/a"], child.ExtraDirectories);
        child.AdditionalDirectories!.Add("/b");
        Assert.Equal(["/a"], parent.ExtraDirectories);
    }

    [Fact]
    public async Task Turn_PassesExistingFolders_ReportsMissingOnes_AndTracksChangesInEach()
    {
        using var dir = new TempDirectory();
        var main = Directory.CreateDirectory(dir.File("main")).FullName;
        var extra = Directory.CreateDirectory(dir.File("extra")).FullName;
        var missing = dir.File("disparu");
        AgentTurnRequest? seen = null;
        var provider = new RecordingProvider(r =>
        {
            seen = r;
            File.WriteAllText(Path.Combine(main, "a.txt"), "1");
            File.WriteAllText(Path.Combine(extra, "b.txt"), "2");
        });
        var record = new AgentSessionRecord { ProviderId = "fake", WorkingDirectory = main, AdditionalDirectories = [extra, missing] };
        var activity = new WorkspaceActivity();
        var session = new AgentSession(provider, record, history: null, activity, trackFileChanges: true);

        // Une autre session dans le dossier associé est signalée comme concurrente.
        using (activity.Begin("autre", "Autre", extra))
            await session.RunTurnAsync(WithAddDir, "go", null, null, []);

        Assert.Equal([extra], seen!.AdditionalDirectories);
        Assert.Contains(record.Events, e => e is AgentNoticeEvent n && n.Message.Contains(missing));
        var files = Assert.IsType<FilesChangedEvent>(record.Events[^1]);
        Assert.Contains(files.Changes, c => c.RelativePath == "a.txt" && c.Kind == FileChangeKind.Created && c.AfterText is not null);
        Assert.Contains(files.Changes, c => c.RelativePath == Path.Combine(extra, "b.txt") && c.Kind == FileChangeKind.Created && c.FullPath == Path.Combine(extra, "b.txt"));
        Assert.Equal(["Autre"], files.ConcurrentSessions);
    }

    [Fact]
    public async Task NewConversationInExistingProject_ReceivesTheProjectFolders()
    {
        // Projet existant auquel un dossier a été associé lors d'une session précédente (préférences rechargées).
        using var dir = new TempDirectory();
        var project = Directory.CreateDirectory(dir.File("projet")).FullName;
        var linked = Directory.CreateDirectory(dir.File("lie")).FullName;
        var settings = new Cubane.Core.Settings.AppSettings();
        Cubane.Core.Projects.ProjectEntries.AddFolder(settings, project, linked);
        var reloaded = JsonSerializer.Deserialize<Cubane.Core.Settings.AppSettings>(JsonSerializer.Serialize(settings))!;

        // Nouvelle conversation, telle que créée par le bouton « + » du projet : aucun dossier propre, aucun message.
        AgentTurnRequest? seen = null;
        var record = new AgentSessionRecord { ProviderId = "fake", WorkingDirectory = project + Path.DirectorySeparatorChar };
        var session = new AgentSession(new RecordingProvider(r => seen = r), record, history: null);
        var projectFolders = Cubane.Core.Projects.ProjectEntries.Folders(reloaded, record.WorkingDirectory);

        await session.RunTurnAsync(WithAddDir, "premier message", null, null, [], projectFolders: projectFolders);

        Assert.Equal(record.WorkingDirectory, seen!.WorkingDirectory);
        Assert.Equal([linked], seen.AdditionalDirectories);
        var args = ClaudeCodeProvider.BuildArguments(seen, WithAddDir);
        Assert.Equal(linked, args[args.IndexOf("--add-dir") + 1]);
        Assert.DoesNotContain(record.Events, e => e is AgentNoticeEvent);
    }

    [Fact]
    public async Task Turn_WarnsWhenCliCannotReceiveFolders_AndRecreatesStandaloneDirectory()
    {
        using var dir = new TempDirectory();
        var extra = Directory.CreateDirectory(dir.File("extra")).FullName;
        var record = ConversationFolders.CreateStandalone(dir.Path, "fake", [extra]);
        var session = new AgentSession(new RecordingProvider(_ => { }), record, history: null);

        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "go", null, null, []);

        Assert.True(Directory.Exists(record.WorkingDirectory));
        Assert.Contains(record.Events, e => e is AgentNoticeEvent n && n.Message.Contains("dossiers supplémentaires"));
    }

    [Fact]
    public void Activity_DetectsOverlapThroughAnyFolder()
    {
        using var dir = new TempDirectory();
        var a = dir.File("a");
        var b = dir.File("b");
        var activity = new WorkspaceActivity();
        using var turn = activity.Begin("s1", "S1", [a, b]);
        var overlap = Assert.Single(activity.Overlapping([dir.File("c"), Path.Combine(b, "src")]));
        Assert.Equal(b, overlap.SharedFolder([Path.Combine(b, "src")]));
        Assert.Empty(activity.Overlapping([dir.File("c")]));
    }

    [Fact]
    public void ClaudeCode_AddsOneOptionPerFolder_OnlyWhenSupported()
    {
        var request = new AgentTurnRequest { WorkingDirectory = "/w", Prompt = "x", AdditionalDirectories = ["/a", "/b c"] };
        var args = ClaudeCodeProvider.BuildArguments(request, WithAddDir);
        Assert.Equal(["--add-dir", "/a", "--add-dir", "/b c"], args.SkipWhile(a => a != "--add-dir").Take(4));
        Assert.DoesNotContain("--add-dir", ClaudeCodeProvider.BuildArguments(request, new ProviderDetection { Installed = true }));
    }

    [Fact]
    public void Codex_PutsFoldersBeforeResume()
    {
        var request = new AgentTurnRequest
        {
            WorkingDirectory = "/w", Prompt = "x", AdditionalDirectories = ["/a"],
            ResumeSessionId = "0199a213-81c0-7800-8aa1-bbab2a035a53",
        };
        var args = CodexProvider.BuildArguments(request, WithAddDir);
        var addDir = args.IndexOf("--add-dir");
        Assert.True(addDir > 0 && addDir < args.IndexOf("resume"));
        Assert.Equal("/a", args[addDir + 1]);
    }
}
