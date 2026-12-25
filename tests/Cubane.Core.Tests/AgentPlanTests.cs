using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Tests;

/// <summary>Plan de l'agent (liste d'étapes suivie au fil du tour) et réflexion exposée par la CLI.</summary>
public class AgentPlanTests
{
    private static ToolCallEvent Call(string id, string name, object input, string? parent = null) =>
        new(id, name, string.Empty, JsonSerializer.Serialize(input)) { ParentToolUseId = parent };

    [Fact]
    public void Tracker_ReportsOnlyRealChanges()
    {
        var tracker = new AgentPlanTracker();
        Assert.False(tracker.Apply(new UserPromptEvent("go")));
        Assert.False(tracker.Apply(Call("r", "Read", new { file_path = "a.cs" })));
        Assert.True(tracker.Apply(Call("t", "TodoWrite", new
        {
            todos = new[]
            {
                new { content = "Lire le code", status = "completed", activeForm = "Lecture du code" },
                new { content = "Écrire les tests", status = "in_progress", activeForm = "Écriture des tests" },
                new { content = "Documenter", status = "pending", activeForm = "Documentation" },
            },
        })));
        Assert.Equal(["Lire le code", "Écriture des tests", "Documenter"], tracker.Todos.Select(t => t.Title));
        // Liste d'un sous-agent : ignorée.
        Assert.False(tracker.Apply(Call("s", "TodoWrite", new { todos = new[] { new { content = "x", status = "pending" } } }, parent: "A")));
        // « TaskCreate » ne change la liste qu'à son résultat réussi.
        Assert.False(tracker.Apply(Call("c", "TaskCreate", new { subject = "Publier" })));
        Assert.True(tracker.Apply(new ToolResultEvent("c", "Task #4 created successfully: Publier", false)));
        Assert.True(tracker.Apply(Call("u", "TaskUpdate", new { taskId = "4", status = "in_progress" })));
        Assert.Equal(AgentWorkState.Running, tracker.Todos[^1].State);
        Assert.False(tracker.Apply(Call("u2", "TaskUpdate", new { taskId = "99", status = "completed" })));

        tracker.Reset();
        Assert.Empty(tracker.Todos);
    }

    [Fact]
    public void Tracker_ReadsCodexTodoList()
    {
        var tracker = new AgentPlanTracker();
        var item = """{"id":"i","type":"todo_list","items":[{"text":"Analyser","completed":true},{"text":"Corriger","completed":false}]}""";
        Assert.True(tracker.Apply(new ToolCallEvent("i", AgentPlanTracker.CodexTodoTool, "", item)));
        Assert.Equal(["Analyser", "Corriger"], tracker.Todos.Select(t => t.Title));
        Assert.Equal([AgentWorkState.Completed, AgentWorkState.Pending], tracker.Todos.Select(t => t.State));
    }

    [Fact]
    public void PlanStep_DescribesCurrentStep()
    {
        Assert.Null(TurnActivity.PlanStep([], true));
        AgentWorkItem Item(string title, AgentWorkState state) => new("1", AgentWorkKind.Todo, title, null, state);
        AgentWorkItem[] inProgress = [Item("Lire", AgentWorkState.Completed), Item("Tests", AgentWorkState.Running), Item("Doc", AgentWorkState.Pending)];
        Assert.Equal("Étape 2/3 · Tests", TurnActivity.PlanStep(inProgress, turnRunning: true));
        // Tour fini avec une étape restée « en cours » : plus présentée comme active.
        Assert.Null(TurnActivity.PlanStep(inProgress, turnRunning: false));
        Assert.Equal("Terminé", TurnActivity.PlanStep([Item("Lire", AgentWorkState.Completed), Item("Tests", AgentWorkState.Completed)], false));
        Assert.Null(TurnActivity.PlanStep([Item("Lire", AgentWorkState.Pending)], true));
    }

    [Fact]
    public void ThinkingText_RemovesBoldAndHeadingMarks()
    {
        Assert.Equal("Choisir le bouton\n\nLe __reste__ est dit simplement.".Replace("__reste__", "reste"),
            TurnActivity.ThinkingText("**Choisir le bouton**\n\nLe __reste__ est dit simplement."));
        Assert.Equal("Titre\na * b", TurnActivity.ThinkingText("## Titre\na * b"));
    }

    [Fact]
    public void ClaudeParser_SeparatesSubAgentThinking_AndIgnoresEmptyThinking()
    {
        var events = ClaudeCodeStreamParser.Parse(
            """{"type":"assistant","message":{"content":[{"type":"thinking","thinking":"  Je vérifie d'abord les tests.\nPuis le code. ","signature":"x"},{"type":"text","text":"Bonjour"}]}}""").ToList();
        Assert.Equal("Je vérifie d'abord les tests.\nPuis le code.", Assert.IsType<ThinkingEvent>(events[0]).Text);
        Assert.IsType<AssistantTextEvent>(events[1]);

        Assert.Empty(ClaudeCodeStreamParser.Parse(
            """{"type":"assistant","message":{"content":[{"type":"thinking","thinking":"","signature":"x"},{"type":"redacted_thinking","data":"…"}]}}"""));
        Assert.True(Assert.IsType<SubAgentTextEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(
            """{"type":"assistant","parent_tool_use_id":"A","message":{"content":[{"type":"thinking","thinking":"sous-agent"}]}}"""))).IsThinking);
    }

    [Fact]
    public void Thinking_BelongsToActivity_AndRoundTripsInHistory()
    {
        AgentEvent e = new ThinkingEvent("Réflexion");
        Assert.True(TurnActivity.BelongsToActivity(e));
        var json = JsonSerializer.Serialize(e);
        Assert.Contains("\"kind\":\"thinking\"", json);
        Assert.Equal("Réflexion", Assert.IsType<ThinkingEvent>(JsonSerializer.Deserialize<AgentEvent>(json)).Text);
    }

    [Theory]
    [InlineData("**Vérification des tests**\n\nJe regarde…", "Vérification des tests")]
    [InlineData("\n\n  Simple ligne  ", "Simple ligne")]
    [InlineData("", "")]
    public void ThinkingPreview_KeepsFirstLineWithoutMarkdown(string text, string expected) =>
        Assert.Equal(expected, TurnActivity.ThinkingPreview(text));

    [Fact]
    public void ThinkingPreview_TruncatesLongLines()
    {
        var preview = TurnActivity.ThinkingPreview(new string('a', 300), max: 20);
        Assert.Equal(20, preview.Length);
        Assert.EndsWith("…", preview);
    }
}
