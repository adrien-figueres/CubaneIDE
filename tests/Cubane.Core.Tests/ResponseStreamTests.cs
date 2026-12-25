using System.Runtime.CompilerServices;
using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Tests;

public class ResponseStreamTests
{
    [Fact]
    public void Deltas_AreJoined_ThenReplacedByFullText()
    {
        var stream = new ResponseStream();
        stream.Begin(string.Empty);
        Assert.True(stream.IsActive);
        Assert.Equal("Un cube est un sol", stream.Append("Un cube est un sol"));
        Assert.Equal("Un cube est un solide.", stream.Append("ide."));

        Assert.Equal("Un cube est un solide.", stream.Complete("Un cube est un solide."));
        Assert.False(stream.IsActive);
    }

    [Fact]
    public void NewText_IsAppendedAfterExistingReply()
    {
        var stream = new ResponseStream();
        stream.Begin("Je lis le fichier.");
        Assert.Equal("Je lis le fichier.\n\nC'est", stream.Append("C'est"));
        Assert.Equal("Je lis le fichier.\n\nC'est fait.", stream.Complete("C'est fait."));
    }

    [Fact]
    public void Parser_SeparatesTextDeltasByAgent()
    {
        const string delta = """{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Un cube est un sol"}},"session_id":"s","parent_tool_use_id":null}""";
        const string subAgent = """{"type":"stream_event","event":{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"x"}},"parent_tool_use_id":"tu_1"}""";
        const string toolInput = """{"type":"stream_event","event":{"type":"content_block_delta","index":1,"delta":{"type":"input_json_delta","partial_json":"{\"a"}},"parent_tool_use_id":null}""";
        const string start = """{"type":"stream_event","event":{"type":"message_start","message":{"content":[]}},"parent_tool_use_id":null}""";

        Assert.Equal("Un cube est un sol", Assert.IsType<AssistantTextDeltaEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(delta))).Text);
        Assert.Equal("tu_1", Assert.IsType<SubAgentDeltaEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(subAgent))).ParentToolUseId);
        Assert.Empty(ClaudeCodeStreamParser.Parse(toolInput));
        Assert.Empty(ClaudeCodeStreamParser.Parse(start));
    }

    [Fact]
    public void Arguments_RequestPartialMessages_OnlyWhenSupported()
    {
        var request = new AgentTurnRequest { WorkingDirectory = ".", Prompt = "p" };
        var with = new ProviderDetection { Installed = true, Features = new HashSet<string> { ClaudeCodeProvider.FeaturePartialMessages } };
        Assert.Contains("--include-partial-messages", ClaudeCodeProvider.BuildArguments(request, with));
        Assert.DoesNotContain("--include-partial-messages", ClaudeCodeProvider.BuildArguments(request, new ProviderDetection { Installed = true }));
    }

    private sealed class FakeProvider(Func<CancellationToken, IAsyncEnumerable<AgentEvent>> run) : IAgentProvider
    {
        public string Id => "fake";
        public string DisplayName => "Fake";
        public bool IsIntegrated => true;
        public AgentCapabilities Capabilities => AgentCapabilities.Streaming;
        public string InstallHint => string.Empty;
        public string UsageNotice => string.Empty;
        public Task<ProviderDetection> DetectAsync(CancellationToken ct = default) => Task.FromResult(new ProviderDetection { Installed = true });
        public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) => null;
        public IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request, CancellationToken ct = default) => run(ct);
    }

    [Fact]
    public async Task Session_SignalsDeltas_ButSavesOnlyFullText()
    {
        using var dir = new TempDirectory();
        var session = AgentSession.Create(new FakeProvider(Streamed), dir.Path, new AgentHistoryStore(dir.File("history")));
        var seen = new List<AgentEvent>();
        session.EventAdded += seen.Add;

        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "Bonjour", null, null, []);

        Assert.Equal(2, seen.Count(e => e is AssistantTextDeltaEvent));
        Assert.DoesNotContain(session.Record.Events, e => e is AssistantTextDeltaEvent);
        Assert.Equal("Salut !", Assert.Single(session.Record.Events.OfType<AssistantTextEvent>()).Text);
        Assert.NotNull(new AgentHistoryStore(dir.File("history")).Load(session.Record.Id));

        static async IAsyncEnumerable<AgentEvent> Streamed([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            yield return new AssistantTextDeltaEvent("Sal");
            yield return new AssistantTextDeltaEvent("ut !");
            yield return new AssistantTextEvent("Salut !");
            yield return new TurnCompletedEvent(false, "Salut !", null, 1, 1, [], null);
        }
    }

    [Fact]
    public async Task SubAgents_InterleavedStreams_ReplayWithoutDuplicates()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.File("history"));
        var session = AgentSession.Create(new FakeProvider(Streamed), dir.Path, store);
        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "Test", null, null, []);
        var events = store.Load(session.Record.Id)!.Events;
        Assert.Equal("Parent", Assert.Single(events.OfType<AssistantTextEvent>()).Text);
        Assert.Equal("B", Assert.Single(new SubAgentThread("b").Replay(events).OfType<AssistantTextEvent>()).Text);
        Assert.Collection(new SubAgentThread("a").Replay(events),
            e => Assert.IsType<ToolCallEvent>(e),
            e => Assert.IsType<ToolResultEvent>(e),
            e => Assert.Equal("Alpha", Assert.IsType<AssistantTextEvent>(e).Text));

        static async IAsyncEnumerable<AgentEvent> Streamed([EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            yield return new AssistantTextDeltaEvent("Par");
            yield return new SubAgentDeltaEvent("b", "B");
            yield return new ToolCallEvent("read", "Read", "x", "{}") { ParentToolUseId = "a" };
            yield return new ToolResultEvent("read", "ok", false) { ParentToolUseId = "a" };
            yield return new SubAgentDeltaEvent("a", "Al");
            yield return ClaudeCodeStreamParser.Parse("""{"type":"assistant","parent_tool_use_id":"a","message":{"content":[{"type":"text","text":"Alpha"}]}}""").Single();
            yield return new AssistantTextEvent("Parent");
            yield return new ToolResultEvent("a", "Alpha", false);
        }
    }

    [Fact]
    public async Task InterruptedWhileWriting_KeepsTextAlreadyShown()
    {
        var session = AgentSession.Create(new FakeProvider(Endless), ".", history: null);

        var turn = session.RunTurnAsync(new ProviderDetection { Installed = true }, "long", null, null, []);
        await Task.Delay(150);
        session.Cancel();
        await turn;

        var text = Assert.Single(session.Record.Events.OfType<AssistantTextEvent>()).Text;
        Assert.StartsWith("Début", text);
        Assert.IsType<AgentNoticeEvent>(session.Record.Events[^1]);

        static async IAsyncEnumerable<AgentEvent> Endless([EnumeratorCancellation] CancellationToken ct)
        {
            yield return new AssistantTextDeltaEvent("Début");
            while (true)
            {
                await Task.Delay(20, ct);
                yield return new AssistantTextDeltaEvent(" …");
            }
        }
    }
}
