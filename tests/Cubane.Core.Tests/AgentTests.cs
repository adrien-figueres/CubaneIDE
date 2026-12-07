using System.Runtime.CompilerServices;
using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Tests;

public class ClaudeCodeStreamParserTests
{
    [Fact]
    public void Init_ProducesSessionStarted()
    {
        const string line = """{"type":"system","subtype":"init","cwd":"/p","session_id":"abc-123","model":"claude-opus-5-5","permissionMode":"plan","apiKeySource":"none","claude_code_version":"2.1.332","tools":["Read"]}""";

        var e = Assert.IsType<SessionStartedEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(line)));

        Assert.Equal("abc-123", e.SessionId);
        Assert.Equal("claude-opus-5-5", e.Model);
        Assert.Equal("plan", e.PermissionMode);
        Assert.Equal("none", e.CredentialSource);
        Assert.Equal("2.1.332", e.CliVersion);
    }

    [Fact]
    public void Assistant_TextAndToolUse()
    {
        const string line = """{"type":"assistant","message":{"content":[{"type":"text","text":"Je lis le fichier."},{"type":"tool_use","id":"tu_1","name":"Read","input":{"file_path":"src/a.cs"}}]}}""";

        var events = ClaudeCodeStreamParser.Parse(line).ToList();

        Assert.Equal("Je lis le fichier.", Assert.IsType<AssistantTextEvent>(events[0]).Text);
        var tool = Assert.IsType<ToolCallEvent>(events[1]);
        Assert.Equal("Read", tool.Name);
        Assert.Equal("src/a.cs", tool.Summary);
        Assert.Equal("tu_1", tool.Id);
    }

    [Fact]
    public void Assistant_WithErrorField_IsReportedAsError()
    {
        // Forme réelle observée avec Claude Code 2.1.332 lorsque l'utilisateur n'est pas connecté.
        const string line = """{"type":"assistant","message":{"model":"<synthetic>","content":[{"type":"text","text":"Not logged in · Please run /login"}]},"error":"authentication_failed"}""";

        var e = Assert.IsType<AgentErrorEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(line)));

        Assert.Equal("authentication_failed", e.Code);
        Assert.Contains("Not logged in", e.Message);
    }

    [Fact]
    public void User_ToolResult_FlattensContentAndError()
    {
        const string line = """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"tu_1","content":[{"type":"text","text":"ligne 1"},{"type":"text","text":"ligne 2"}],"is_error":true}]}}""";

        var e = Assert.IsType<ToolResultEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(line)));

        Assert.True(e.IsError);
        Assert.Equal("ligne 1" + Environment.NewLine + "ligne 2", e.Content);
    }

    [Fact]
    public void Result_WithDenialsAndCost()
    {
        // Le champ « type » n'est pas forcément en tête : l'ordre des propriétés ne doit pas compter.
        const string line = """{"duration_ms":1234,"total_cost_usd":0.0123,"num_turns":3,"permission_denials":[{"tool_name":"Bash","tool_use_id":"x","tool_input":{"command":"npm test"}}],"is_error":false,"subtype":"success","result":"Fini","type":"result"}""";

        var e = Assert.IsType<TurnCompletedEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(line)));

        Assert.False(e.IsError);
        Assert.Equal(0.0123, e.CostUsd);
        Assert.Equal(1234, e.DurationMs);
        Assert.Equal(3, e.Turns);
        Assert.Equal("Fini", e.ResultText);
        var denial = Assert.Single(e.Denials);
        Assert.Equal("Bash", denial.ToolName);
        Assert.Equal("npm test", denial.Input);
    }

    [Fact]
    public void Result_ErrorSubtype_IsError()
    {
        const string line = """{"type":"result","subtype":"error_max_turns","is_error":false,"num_turns":10}""";
        var e = Assert.IsType<TurnCompletedEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(line)));
        Assert.True(e.IsError);
        Assert.Equal("error_max_turns", e.Reason);
    }

    [Theory]
    [InlineData("""{"type":"stream_event","event":{}}""")]
    [InlineData("""{"type":"system","subtype":"hook_started"}""")]
    [InlineData("")]
    public void UnknownOrIrrelevantLines_AreIgnored(string line) =>
        Assert.Empty(ClaudeCodeStreamParser.Parse(line));

    [Fact]
    public void NonJsonLine_BecomesNotice() =>
        Assert.IsType<AgentNoticeEvent>(Assert.Single(ClaudeCodeStreamParser.Parse("Warning: something")));
}

public class ClaudeCodeProviderTests
{
    // Extrait de « claude --help » (version 2.1.332).
    private const string HelpExcerpt = """
          --permission-mode <mode>              Permission mode to use for the session
                                                (choices: "acceptEdits", "auto",
                                                "bypassPermissions", "manual",
                                                "dontAsk", "plan")
          --permission-prompts <target>         Who answers permission prompts
        """;

    [Fact]
    public void ParsePermissionModes_OffersKnownSafeModesOnly()
    {
        var ids = ClaudeCodeProvider.ParsePermissionModes(HelpExcerpt).Select(m => m.Id).ToList();

        Assert.Equal(["plan", "manual", "dontAsk", "acceptEdits", "auto"], ids);
        Assert.DoesNotContain("bypassPermissions", ids);
    }

    [Fact]
    public void ParsePermissionModes_OldVersionWithDefault()
    {
        var ids = ClaudeCodeProvider.ParsePermissionModes("""--permission-mode <mode> (choices: "acceptEdits", "bypassPermissions", "default", "plan")""")
            .Select(m => m.Id).ToList();
        Assert.Equal(["plan", "default", "acceptEdits"], ids);
    }

    [Fact]
    public void BuildArguments_IncludesResumeModelPermissionAndTools()
    {
        var detection = new ProviderDetection
        {
            Installed = true, ExecutablePath = "claude",
            Features = new HashSet<string> { ClaudeCodeProvider.FeaturePermissionPrompts },
        };
        var request = new AgentTurnRequest
        {
            WorkingDirectory = ".", Prompt = "x", ResumeSessionId = "sess", PermissionMode = "acceptEdits",
            Model = "sonnet", AllowedTools = ["Bash(npm test:*)", "Edit"],
        };

        var args = ClaudeCodeProvider.BuildArguments(request, detection);

        Assert.Equal(
            ["-p", "--output-format", "stream-json", "--verbose", "--permission-mode", "acceptEdits", "--permission-prompts", "none",
             "--model", "sonnet", "--resume", "sess", "--allowedTools", "Bash(npm test:*),Edit"],
            args);
        Assert.DoesNotContain("x", args); // le message passe par l'entrée standard, pas par la ligne de commande
    }

    [Fact]
    public async Task Detect_InstalledClaudeCode_ReportsVersionAndModes()
    {
        // Test d'intégration : n'a d'effet que si Claude Code est installé sur la machine.
        if (ClaudeCodeProvider.FindExecutable(null) is null)
            return;

        var detection = await new ClaudeCodeProvider().DetectAsync();

        Assert.True(detection.Installed);
        Assert.Null(detection.Error);
        Assert.False(string.IsNullOrWhiteSpace(detection.Version));
        Assert.Contains(detection.PermissionModes, m => m.Id == "plan");
        Assert.NotEqual(AuthState.Unknown, detection.Auth);
    }
}

public class SecretRedactorTests
{
    [Theory]
    [InlineData("export ANTHROPIC_API_KEY=sk-ant-api03-abcdefghijklmnop")]
    [InlineData("token: ghp_abcdefghijklmnopqrstuvwxyz0123")]
    [InlineData("{\"password\": \"hunter2hunter2\"}")]
    [InlineData("Authorization: Bearer abcdefghijklmnopqrstuvwxyz")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIabc\n-----END RSA PRIVATE KEY-----")]
    public void Redact_MasksSecrets(string input)
    {
        var output = SecretRedactor.Redact(input);
        Assert.Contains(SecretRedactor.Mask, output);
        Assert.DoesNotContain("abcdefghijklmnop", output);
        Assert.DoesNotContain("hunter2", output);
        Assert.DoesNotContain("MIIabc", output);
    }

    [Theory]
    [InlineData("Le fichier src/token.cs contient la classe TokenParser.")]
    [InlineData("password: ok")]
    public void Redact_LeavesOrdinaryTextAlone(string input) =>
        Assert.Equal(input, SecretRedactor.Redact(input));
}

public class AgentHistoryStoreTests
{
    [Fact]
    public async Task SaveLoad_RoundTripsPolymorphicEventsAndRedacts()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var record = new AgentSessionRecord { ProviderId = "claude-code", WorkingDirectory = "/projet", ProviderSessionId = "s1" };
        record.Events.Add(new UserPromptEvent("Utilise la clé sk-ant-api03-abcdefghijklmnopqrst"));
        record.Events.Add(new ToolCallEvent("t1", "Bash", "ls", "{\"command\":\"ls\"}"));
        record.Events.Add(new TurnCompletedEvent(false, "ok", 0.01, 100, 1, [new PermissionDenial("Edit", "a.cs")], null));

        await store.SaveAsync(record);
        var loaded = store.Load(record.Id)!;

        Assert.Equal("s1", loaded.ProviderSessionId);
        Assert.IsType<UserPromptEvent>(loaded.Events[0]);
        Assert.IsType<ToolCallEvent>(loaded.Events[1]);
        Assert.Single(Assert.IsType<TurnCompletedEvent>(loaded.Events[2]).Denials);
        Assert.DoesNotContain("abcdefghijklmnopqrst", await File.ReadAllTextAsync(Path.Combine(dir.Path, record.Id + ".json")));
    }

    [Fact]
    public async Task List_FiltersByWorkingDirectory_AndPruneKeepsNewest()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        for (var i = 0; i < 3; i++)
        {
            await store.SaveAsync(new AgentSessionRecord { WorkingDirectory = i == 0 ? "/autre" : "/projet", Title = $"s{i}" });
            await Task.Delay(20);
        }

        Assert.Equal(2, store.List("/projet").Count);
        Assert.Equal(1, store.Prune(2));
        Assert.Equal(2, store.List().Count);
    }
}

public class AgentSessionTests
{
    private sealed class FakeProvider(Func<AgentTurnRequest, CancellationToken, IAsyncEnumerable<AgentEvent>> run) : IAgentProvider
    {
        public List<AgentTurnRequest> Requests { get; } = [];
        public string Id => "fake";
        public string DisplayName => "Fake";
        public bool IsIntegrated => true;
        public AgentCapabilities Capabilities => AgentCapabilities.Resume;
        public string InstallHint => string.Empty;
        public string UsageNotice => string.Empty;
        public Task<ProviderDetection> DetectAsync(CancellationToken ct = default) => Task.FromResult(new ProviderDetection { Installed = true });
        public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) => null;

        public IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request, CancellationToken ct = default)
        {
            Requests.Add(request);
            return run(request, ct);
        }
    }

    private static async IAsyncEnumerable<AgentEvent> Reply(string sessionId, string text)
    {
        await Task.Yield();
        yield return new SessionStartedEvent(sessionId, null, null, null, null);
        yield return new AssistantTextEvent(text);
        yield return new TurnCompletedEvent(false, text, null, 1, 1, [], null);
    }

    [Fact]
    public async Task SecondTurn_ResumesProviderSession_AndHistoryIsSaved()
    {
        using var dir = new TempDirectory();
        var provider = new FakeProvider((_, _) => Reply("conv-1", "ok"));
        var session = AgentSession.Create(provider, dir.Path, new AgentHistoryStore(dir.File("history")));

        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "Premier message", "plan", null, []);
        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "Deuxième", "plan", null, []);

        Assert.Null(provider.Requests[0].ResumeSessionId);
        Assert.Equal("conv-1", provider.Requests[1].ResumeSessionId);
        Assert.Equal("Premier message", session.Record.Title);
        Assert.Equal(8, session.Record.Events.Count);
        Assert.NotNull(new AgentHistoryStore(dir.File("history")).Load(session.Record.Id));
    }

    [Fact]
    public async Task Cancel_StopsTurnAndAddsNotice()
    {
        using var dir = new TempDirectory();
        var provider = new FakeProvider(Endless);
        var session = AgentSession.Create(provider, dir.Path, history: null);

        var turn = session.RunTurnAsync(new ProviderDetection { Installed = true }, "long", null, null, []);
        await Task.Delay(100);
        Assert.True(session.IsBusy);
        session.Cancel();
        await turn;

        Assert.False(session.IsBusy);
        Assert.IsType<AgentNoticeEvent>(session.Record.Events[^1]);

        static async IAsyncEnumerable<AgentEvent> Endless(AgentTurnRequest r, [EnumeratorCancellation] CancellationToken ct)
        {
            while (true)
            {
                await Task.Delay(20, ct);
                yield return new AssistantTextEvent(".");
            }
        }
    }

    [Fact]
    public async Task SilentCli_IsSignaledOnce_ThenTurnContinues()
    {
        var release = new TaskCompletionSource();
        var provider = new FakeProvider((_, ct) => SilentThenReply(release.Task, ct));
        var session = AgentSession.Create(provider, ".", history: null);
        session.SilenceWarningDelay = TimeSpan.FromMilliseconds(50);

        var turn = session.RunTurnAsync(new ProviderDetection { Installed = true }, "bonjour", null, null, []);
        await Task.Delay(300);
        release.SetResult();
        await turn;

        var notices = session.Record.Events.OfType<AgentNoticeEvent>().Where(n => n.Message.Contains("n'a encore rien renvoyé")).ToList();
        Assert.Single(notices);
        Assert.Contains("Fake", notices[0].Message);
        Assert.IsType<TurnCompletedEvent>(session.Record.Events[^1]);

        static async IAsyncEnumerable<AgentEvent> SilentThenReply(Task release, [EnumeratorCancellation] CancellationToken ct)
        {
            await release.WaitAsync(ct);
            yield return new SessionStartedEvent("s", null, null, null, null);
            // Long silence après le premier événement : normal (outil lent), pas de nouvel avis.
            await Task.Delay(150, ct);
            yield return new TurnCompletedEvent(false, "ok", null, 1, 1, [], null);
        }
    }

    [Fact]
    public async Task QuickCli_IsNotSignaled()
    {
        var provider = new FakeProvider((_, _) => Reply("s", "ok"));
        var session = AgentSession.Create(provider, ".", history: null);
        session.SilenceWarningDelay = TimeSpan.FromSeconds(5);

        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "bonjour", null, null, []);

        Assert.DoesNotContain(session.Record.Events, e => e is AgentNoticeEvent);
        Assert.IsType<TurnCompletedEvent>(session.Record.Events[^1]);
    }

    [Fact]
    public async Task CancelWhileSilent_StopsWithoutSilenceNotice()
    {
        var provider = new FakeProvider((_, ct) => Never(ct));
        var session = AgentSession.Create(provider, ".", history: null);
        session.SilenceWarningDelay = TimeSpan.FromSeconds(30);

        var turn = session.RunTurnAsync(new ProviderDetection { Installed = true }, "bonjour", null, null, []);
        await Task.Delay(50);
        session.Cancel();
        await turn;

        Assert.False(session.IsBusy);
        var last = Assert.IsType<AgentNoticeEvent>(session.Record.Events[^1]);
        Assert.StartsWith("Tour interrompu", last.Message);

        static async IAsyncEnumerable<AgentEvent> Never([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            yield break;
        }
    }

    [Fact]
    public async Task ChangedSessionIdOnResume_IsSignaled()
    {
        var ids = new Queue<string>(["a", "b"]);
        var provider = new FakeProvider((_, _) => Reply(ids.Dequeue(), "ok"));
        var session = AgentSession.Create(provider, ".", history: null);

        await session.RunTurnAsync(new ProviderDetection(), "1", null, null, []);
        await session.RunTurnAsync(new ProviderDetection(), "2", null, null, []);

        Assert.Contains(session.Record.Events, e => e is AgentNoticeEvent n && n.Message.Contains("nouvelle conversation"));
        Assert.Equal("b", session.Record.ProviderSessionId);
    }

    private static QueuedTurn Queued(string text, string? model = null) =>
        new(text, text, new ProviderDetection { Installed = true }, null, model, []);

    /// <summary>Tour qui attend qu'on le libère, pour écrire pendant qu'il « répond ».</summary>
    private static async IAsyncEnumerable<AgentEvent> WaitFor(Task release, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return new SessionStartedEvent("conv", null, null, null, null);
        await release.WaitAsync(ct);
        yield return new TurnCompletedEvent(false, "ok", null, 1, 1, [], null);
    }

    [Fact]
    public async Task MessagesWrittenDuringTurn_AreSentTogetherAfterIt()
    {
        var release = new TaskCompletionSource();
        var first = true;
        var provider = new FakeProvider((_, ct) =>
        {
            if (!first)
                return Reply("conv", "ok");
            first = false;
            return WaitFor(release.Task, ct);
        });
        var session = AgentSession.Create(provider, ".", history: null);

        session.Enqueue(Queued("1"));
        var running = session.RunQueueAsync();
        Assert.True(session.IsBusy);

        session.Enqueue(Queued("2"));
        session.Enqueue(Queued("3", model: "opus"));
        await session.RunQueueAsync(); // tour en cours : ne fait rien, la file attend
        Assert.Equal(2, session.Queue.Count);
        Assert.Single(provider.Requests);

        release.SetResult();
        await running;

        Assert.Empty(session.Queue);
        Assert.Equal(2, provider.Requests.Count);
        Assert.Equal("2\n\n3", provider.Requests[1].Prompt);
        Assert.Equal("opus", provider.Requests[1].Model);
        Assert.Equal("conv", provider.Requests[1].ResumeSessionId);
    }

    [Fact]
    public async Task Cancel_DropsQueue_WhichIsNotSent()
    {
        var release = new TaskCompletionSource();
        var provider = new FakeProvider((_, ct) => WaitFor(release.Task, ct));
        var session = AgentSession.Create(provider, ".", history: null);

        session.Enqueue(Queued("1"));
        var running = session.RunQueueAsync();
        session.Enqueue(Queued("2"));
        var taken = session.TakeQueue();
        session.Cancel();
        await running;

        Assert.Equal("2", Assert.Single(taken).Text);
        Assert.Single(provider.Requests);
        Assert.False(session.IsBusy);
        Assert.Equal("2\n\nbrouillon", QueuedTurn.RestoreToDraft(taken, "brouillon"));
    }

    [Fact]
    public void RemoveQueued_RemovesOnlyThatMessage()
    {
        var session = AgentSession.Create(new FakeProvider((_, _) => Reply("c", "ok")), ".", history: null);
        var a = Queued("a");
        var b = Queued("b");
        session.Enqueue(a);
        session.Enqueue(b);
        session.Enqueue(Queued("  "));

        Assert.True(session.RemoveQueued(a));
        Assert.False(session.RemoveQueued(a));
        Assert.Equal([b], session.Queue);
        Assert.Null(QueuedTurn.Merge([]));
    }
}
