using Cubane.Core.Agents;
using Cubane.Core.Agents.Codex;

namespace Cubane.Core.Tests;

public class CodexProviderTests
{
    private static readonly ProviderDetection Detection = new()
    {
        Installed = true,
        ExecutablePath = "codex",
        PermissionModes =
        [
            new(CodexProvider.ModeReadOnly, "", ""),
            new(CodexProvider.ModeWorkspaceWrite, "", ""),
            new(CodexProvider.ModeApproveForMe, "", "", IsDangerous: true),
        ],
        Features = new HashSet<string> { CodexProvider.FeatureResume },
    };

    private static AgentTurnRequest Request(string? mode = null, string? model = null, string? resume = null) =>
        new() { WorkingDirectory = "/tmp", Prompt = "Bonjour", PermissionMode = mode, Model = model, ResumeSessionId = resume };

    [Fact]
    public void BuildArguments_NewSession_ReadsPromptFromStdinAndDefaultsToReadOnly()
    {
        var args = CodexProvider.BuildArguments(Request(), Detection);
        Assert.Equal(["exec", "--sandbox", "read-only", "--json", "--skip-git-repo-check", "-"], args);
        Assert.DoesNotContain("Bonjour", args);
    }

    [Fact]
    public void BuildArguments_Resume_PutsSandboxBeforeResumeAndIdBeforeStdin()
    {
        var args = CodexProvider.BuildArguments(Request("workspace-write", " gpt-6.1-sol ", "0199a213-81c0-7800-8aa1-bbab2a035a53"), Detection);
        Assert.Equal(["exec", "--sandbox", "workspace-write", "resume", "--json", "--skip-git-repo-check", "--model", "gpt-6.1-sol",
            "0199a213-81c0-7800-8aa1-bbab2a035a53", "-"], args);
    }

    [Fact]
    public void BuildArguments_ApproveForMe_ReplacesSandbox()
    {
        var args = CodexProvider.BuildArguments(Request("approve-for-me"), Detection);
        Assert.Contains("--approve-for-me", args);
        Assert.DoesNotContain("--sandbox", args);
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("danger-full-access")]
    [InlineData("bypassPermissions")]
    public void BuildArguments_UnknownOrDangerousMode_FallsBackToReadOnly(string mode)
    {
        var args = CodexProvider.BuildArguments(Request(mode), Detection);
        Assert.Equal("read-only", args[args.IndexOf("--sandbox") + 1]);
        Assert.DoesNotContain("--dangerously-bypass-approvals-and-sandbox", args);
    }

    [Fact]
    public void BuildArguments_WithoutResumeFeature_StartsNewConversation()
    {
        var old = Detection with { Features = new HashSet<string>() };
        Assert.DoesNotContain("resume", CodexProvider.BuildArguments(Request(resume: "abc"), old));
    }

    [Theory]
    [InlineData("0199a213-81c0-7800-8aa1-bbab2a035a53", true)]
    [InlineData("--last", false)]
    [InlineData("a b", false)]
    [InlineData("", false)]
    public void IsValidSessionId(string id, bool expected) => Assert.Equal(expected, CodexProvider.IsValidSessionId(id));

    [Fact]
    public async Task RunTurn_RefusesInvalidSessionIdWithoutStartingTheCli()
    {
        var events = new List<AgentEvent>();
        await foreach (var e in new CodexProvider().RunTurnAsync(Detection with { ExecutablePath = "cubane-cli-inexistante" }, Request(resume: "--last")))
            events.Add(e);
        Assert.Equal("invalid_session", Assert.IsType<AgentErrorEvent>(Assert.Single(events)).Code);
    }

    [Fact]
    public void ParseVersion_StripsPrefix() => Assert.Equal("0.172.0", CodexProvider.ParseVersion("codex-cli 0.172.0\n"));

    [Theory]
    [InlineData(0, "Logged in using ChatGPT", AuthState.LoggedIn, "ChatGPT")]
    [InlineData(0, "Logged in using an API key - sk-proj-***ABCD", AuthState.LoggedIn, "clé API")]
    [InlineData(1, "Not logged in", AuthState.LoggedOut, "Non connecté")]
    public void ParseLoginStatus_NeverRepeatsTheOutput(int exit, string output, AuthState state, string expected)
    {
        var (s, detail) = CodexProvider.ParseLoginStatus(exit, output);
        Assert.Equal(state, s);
        Assert.Contains(expected, detail);
        Assert.DoesNotContain("sk-", detail);
    }

    [Fact]
    public void ParseModels_KeepsListedModelsSortedByPriority()
    {
        const string json = """
            {"models":[
              {"slug":"gpt-6.2-astra","display_name":"GPT-6.2-Astra","description":"Most capable.","visibility":"list","priority":2},
              {"slug":"gpt-6.2-sol","display_name":"GPT-6.2-Sol","description":"Go-to model.","visibility":"list","priority":1},
              {"slug":"codex-auto-review","display_name":"Auto Review","visibility":"hide","priority":3},
              {"slug":"--bad","display_name":"Bad","visibility":"list","priority":4},
              {"slug":"gpt-6.2-sol","display_name":"Duplicate","visibility":"list","priority":5}
            ]}
            """;
        var models = CodexProvider.ParseModels(json);
        Assert.Equal(["gpt-6.2-sol", "gpt-6.2-astra"], models.Select(m => m.Id));
        Assert.Equal("GPT-6.2-Sol", models[0].Label);
        Assert.Contains("gpt-6.2-sol", models[0].Description);
    }

    [Theory]
    [InlineData("")]
    [InlineData("pas du json")]
    [InlineData("{\"autre\":1}")]
    public void ParseModels_ToleratesUnexpectedOutput(string text) => Assert.Empty(CodexProvider.ParseModels(text));

    [Fact]
    public void Parser_ConvertsATypicalTurn()
    {
        var parser = new CodexStreamParser("gpt-6.1-sol", "read-only", "0.172.0", () => 1234);
        string[] lines =
        [
            """{"type":"thread.started","thread_id":"0199a213-81c0-7800-8aa1-bbab2a035a53"}""",
            """{"type":"turn.started"}""",
            """{"type":"item.completed","item":{"id":"item_0","type":"reasoning","text":"**Réflexion**"}}""",
            """{"type":"item.started","item":{"id":"item_1","type":"command_execution","command":"bash -lc ls","aggregated_output":"","exit_code":null,"status":"in_progress"}}""",
            """{"type":"item.completed","item":{"id":"item_1","type":"command_execution","command":"bash -lc ls","aggregated_output":"README.md\n","exit_code":0,"status":"completed"}}""",
            """{"type":"item.completed","item":{"id":"item_2","type":"file_change","changes":[{"path":"src/a.cs","kind":"update"}],"status":"completed"}}""",
            """{"type":"item.completed","item":{"id":"item_3","type":"agent_message","text":"Terminé."}}""",
            """{"type":"turn.completed","usage":{"input_tokens":24763,"cached_input_tokens":24448,"output_tokens":122}}""",
        ];
        var events = lines.SelectMany(parser.Parse).ToList();

        var started = Assert.IsType<SessionStartedEvent>(events[0]);
        Assert.Equal("0199a213-81c0-7800-8aa1-bbab2a035a53", started.SessionId);
        Assert.Equal("gpt-6.1-sol", started.Model);

        var calls = events.OfType<ToolCallEvent>().ToList();
        Assert.Equal(["Commande", "Modification de fichiers"], calls.Select(c => c.Name));
        Assert.Equal("bash -lc ls", calls[0].Summary);
        Assert.Contains("src/a.cs", calls[1].Summary);

        var results = events.OfType<ToolResultEvent>().ToList();
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.False(r.IsError));
        Assert.Contains("README.md", results[0].Content);

        Assert.Equal("Terminé.", Assert.Single(events.OfType<AssistantTextEvent>()).Text);
        Assert.Equal("**Réflexion**", Assert.Single(events.OfType<ThinkingEvent>()).Text);
        var done = Assert.IsType<TurnCompletedEvent>(events[^1]);
        // input_tokens inclut le cache chez Codex : séparé pour suivre la convention commune.
        Assert.Equal(new TokenUsage(315, 122, CacheReadTokens: 24448), done.Usage);
        Assert.False(done.IsError);
        Assert.Equal("Terminé.", done.ResultText);
        Assert.Equal(1234, done.DurationMs);
        Assert.Null(done.CostUsd);
        Assert.True(parser.SawTurnEnd);
    }

    [Fact]
    public void Parser_FailedCommandAndFailedTurn()
    {
        var parser = new CodexStreamParser();
        var events = new[]
        {
            """{"type":"item.completed","item":{"id":"c","type":"command_execution","command":"npm test","aggregated_output":"boom","exit_code":1,"status":"failed"}}""",
            """{"type":"turn.failed","error":{"message":"usage limit reached"}}""",
        }.SelectMany(parser.Parse).ToList();

        Assert.True(Assert.Single(events.OfType<ToolResultEvent>()).IsError);
        Assert.Contains("usage limit reached", Assert.Single(events.OfType<AgentErrorEvent>()).Message);
        Assert.True(Assert.IsType<TurnCompletedEvent>(events[^1]).IsError);
        Assert.True(parser.SawTurnFailure);
    }

    [Fact]
    public void Parser_ToleratesNoiseAndUnknownTypes()
    {
        var parser = new CodexStreamParser();
        Assert.Empty(parser.Parse(""));
        Assert.Empty(parser.Parse("""{"type":"something.new"}"""));
        Assert.IsType<AgentNoticeEvent>(Assert.Single(parser.Parse("warning: texte brut")));
        Assert.IsType<AgentNoticeEvent>(Assert.Single(parser.Parse("""{"type":"error","message":"Reconnecting... 1/5"}""")));
        // Élément inconnu : annoncé une seule fois, puis son résultat.
        Assert.IsType<ToolCallEvent>(Assert.Single(parser.Parse("""{"type":"item.started","item":{"id":"x","type":"image_view"}}""")));
        Assert.IsType<ToolResultEvent>(Assert.Single(parser.Parse("""{"type":"item.completed","item":{"id":"x","type":"image_view","status":"completed"}}""")));
        Assert.False(parser.SawTurnEnd);
    }
}
