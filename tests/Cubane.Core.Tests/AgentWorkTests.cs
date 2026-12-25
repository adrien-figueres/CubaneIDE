using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Tests;

public class AgentWorkTests
{
    private static ToolCallEvent Call(string id, string name, object input, string? parent = null) =>
        new(id, name, string.Empty, JsonSerializer.Serialize(input)) { ParentToolUseId = parent };

    private static ToolResultEvent Result(string id, string content = "ok", bool error = false, string? parent = null) =>
        new(id, content, error) { ParentToolUseId = parent };

    [Fact]
    public void ChildThread_OnlyIncludesSelectedAgentInLastTurn()
    {
        var thread = new SubAgentThread("a", "Étude");
        var followUp = ClaudeCodeStreamParser.Parse("""{"type":"user","parent_tool_use_id":"a","message":{"content":[{"type":"text","text":"Suite"}]}}""").Single();
        var messages = thread.Replay([
            new SubAgentTextEvent("a", "Ancien tour"), new UserPromptEvent("Début"),
            new SubAgentTextEvent("a", "Étude", IsRequest: true), followUp,
            new SubAgentTextEvent("b", "Autre agent"), new AssistantTextEvent("Parent"),
            new SubAgentTextEvent("a", "Réponse"), Result("a", "Réponse\nagentId: xyz")
        ]).ToArray();
        Assert.Equal(2, messages.Length);
        Assert.Equal("Suite", Assert.IsType<UserPromptEvent>(messages[0]).Text);
        Assert.Equal("Réponse", Assert.IsType<AssistantTextEvent>(messages[1]).Text);
        Assert.Null(thread.Project(new SubAgentDeltaEvent("b", "autre")));
        Assert.Equal("texte", Assert.IsType<AssistantTextDeltaEvent>(thread.Project(new SubAgentDeltaEvent("a", "texte"))).Text);
    }

    [Fact]
    public void Parser_KeepsSubAgentParent()
    {
        var call = Assert.IsType<ToolCallEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(
            """{"type":"assistant","parent_tool_use_id":"toolu_A","message":{"content":[{"type":"tool_use","id":"t2","name":"Read","input":{"file_path":"a.cs"}}]}}""")));
        Assert.Equal("toolu_A", call.ParentToolUseId);
        var result = Assert.IsType<ToolResultEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(
            """{"type":"user","parent_tool_use_id":"toolu_A","message":{"content":[{"type":"tool_result","tool_use_id":"t2","content":"x"}]}}""")));
        Assert.Equal("toolu_A", result.ParentToolUseId);
        var main = Assert.IsType<ToolCallEvent>(Assert.Single(ClaudeCodeStreamParser.Parse(
            """{"type":"assistant","parent_tool_use_id":null,"message":{"content":[{"type":"tool_use","id":"t1","name":"Read","input":{}}]}}""")));
        Assert.Null(main.ParentToolUseId);
    }

    [Fact]
    public void ParentToolUseId_RoundTripsInHistory_AndOldHistoryReadsAsMain()
    {
        AgentEvent e = Call("t", "Read", new { }, "toolu_A");
        var json = JsonSerializer.Serialize(e);
        Assert.Equal("toolu_A", Assert.IsType<ToolCallEvent>(JsonSerializer.Deserialize<AgentEvent>(json)).ParentToolUseId);
        var old = JsonSerializer.Deserialize<AgentEvent>("""{"kind":"tool_call","Id":"t","Name":"Read","Summary":"","InputJson":"{}"}""");
        Assert.Null(Assert.IsType<ToolCallEvent>(old).ParentToolUseId);
    }

    [Fact]
    public void SubAgents_RunningThenCompleted_WithChildActions()
    {
        var events = new List<AgentEvent>
        {
            new UserPromptEvent("go"),
            Call("A", "Agent", new { description = "Recherche des styles", subagent_type = "Explore", prompt = "..." }),
            Call("B", "Task", new { description = "Plan", subagent_type = "general-purpose" }),
            new ToolCallEvent("c1", "Read", "a.cs", "{}") { ParentToolUseId = "A" },
            new ToolCallEvent("c2", "Grep", "Style", "{}") { ParentToolUseId = "A" },
            Result("c1", parent: "A"),
            Result("B", "fini"),
        };
        var running = AgentWork.Build(events, turnRunning: true);
        Assert.Equal(2, running.SubAgents.Count);
        var a = running.SubAgents[0];
        Assert.Equal("Recherche des styles", a.Title);
        Assert.Equal("Explore", a.Detail);
        Assert.Equal(AgentWorkState.Running, a.State);
        Assert.Equal(2, a.Actions);
        Assert.Equal("Grep · Style", a.LastAction);
        Assert.Equal("...", a.Prompt);
        Assert.Null(a.Result);
        Assert.Equal("fini", running.SubAgents[1].Result);
        Assert.Equal(["Read · a.cs", "Grep · Style"], a.RecentActions);
        Assert.Equal(AgentWorkState.Completed, running.SubAgents[1].State);
        Assert.Equal("Usage général", running.SubAgents[1].Detail);
        Assert.Equal(1, running.RunningSubAgents);
        Assert.Equal("1 sous-agent en cours sur 2", running.Summary);

        // Tour fini sans résultat : le sous-agent n'est plus présenté comme en cours.
        var ended = AgentWork.Build(events, turnRunning: false);
        Assert.Equal(AgentWorkState.Stopped, ended.SubAgents[0].State);
        Assert.False(ended.HasActivity);
    }

    [Fact]
    public void SubAgents_OnlyFromLastTurn_ErrorsAndBackground()
    {
        var events = new List<AgentEvent>
        {
            new UserPromptEvent("1"),
            Call("old", "Agent", new { description = "Ancien" }),
            Result("old"),
            new UserPromptEvent("2"),
            Call("err", "Agent", new { prompt = "Analyse le module\nensuite le reste" }),
            Result("err", "boom", error: true),
            Call("bg", "Agent", new { description = "Fond", run_in_background = true }),
            Result("bg", "Async agent launched"),
        };
        var work = AgentWork.Build(events, turnRunning: false);
        Assert.Equal(["Analyse le module", "Fond"], work.SubAgents.Select(s => s.Title));
        Assert.Equal(AgentWorkState.Failed, work.SubAgents[0].State);
        Assert.Equal(AgentWorkState.Detached, work.SubAgents[1].State);
        Assert.Contains("non suivie", AgentWork.StateLabel(work.SubAgents[1]));
    }

    [Fact]
    public void BackgroundCommands_DetachedThenStopped()
    {
        var events = new List<AgentEvent>
        {
            new UserPromptEvent("go"),
            Call("b1", "Bash", new { command = "npm run dev", description = "Serveur", run_in_background = true }),
            Result("b1", "Command running in background with ID: bash_1"),
            Call("b2", "Bash", new { command = "dotnet watch", run_in_background = true }),
            Result("b2", "Command running in background with ID: bash_2"),
            Call("plain", "Bash", new { command = "ls" }),
            Call("k", "KillShell", new { shell_id = "bash_2" }),
        };
        var work = AgentWork.Build(events, turnRunning: true);
        Assert.Equal(2, work.BackgroundCommands.Count);
        Assert.Equal("Serveur", work.BackgroundCommands[0].Title);
        Assert.Equal("bash_1", work.BackgroundCommands[0].Id);
        Assert.Equal(AgentWorkState.Detached, work.BackgroundCommands[0].State);
        Assert.Equal("dotnet watch", work.BackgroundCommands[1].Title);
        Assert.Equal(AgentWorkState.Stopped, work.BackgroundCommands[1].State);
        Assert.Equal(1, work.RunningCommands);
    }

    [Fact]
    public void TodoWrite_LastListWins_AcrossTurns()
    {
        var events = new List<AgentEvent>
        {
            new UserPromptEvent("1"),
            Call("t1", "TodoWrite", new { todos = new[] { new { content = "Vieux", status = "pending", activeForm = "x" } } }),
            new UserPromptEvent("2"),
            Call("t2", "TodoWrite", new
            {
                todos = new[]
                {
                    new { content = "Lire", status = "completed", activeForm = "Lecture" },
                    new { content = "Tester", status = "in_progress", activeForm = "Écriture des tests" },
                    new { content = "Documenter", status = "pending", activeForm = "Documentation" },
                },
            }),
            new TurnCompletedEvent(false, null, null, 1, 1, [], null),
        };
        var work = AgentWork.Build(events, turnRunning: false);
        Assert.Equal(["Lire", "Écriture des tests", "Documenter"], work.Todos.Select(t => t.Title));
        Assert.Equal([AgentWorkState.Completed, AgentWorkState.Running, AgentWorkState.Pending], work.Todos.Select(t => t.State));
        Assert.Equal("1/3 tâches", work.Summary);
        // Tour fini : la tâche laissée « en cours » n'est plus présentée comme active.
        Assert.Null(work.CurrentTodo);
        Assert.False(work.HasActivity);
        var live = AgentWork.Build(events, turnRunning: true);
        Assert.Equal("Écriture des tests", live.CurrentTodo?.Title);
        Assert.True(live.HasActivity);
    }

    [Fact]
    public void TaskCreateAndUpdate_BuildTheList()
    {
        var events = new List<AgentEvent>
        {
            new UserPromptEvent("go"),
            Call("c1", "TaskCreate", new { subject = "Lire", activeForm = "Lecture" }),
            Result("c1", "Task #1 created successfully: Lire"),
            Call("c2", "TaskCreate", new { subject = "Tester", activeForm = "Tests en cours" }),
            Result("c2", "Task #2 created successfully: Tester"),
            Call("c3", "TaskCreate", new { subject = "Refusée" }),
            Result("c3", "erreur", error: true),
            Call("u1", "TaskUpdate", new { taskId = "1", status = "completed" }),
            Call("u2", "TaskUpdate", new { taskId = "2", status = "in_progress" }),
            // Une tâche d'un sous-agent ne se mêle pas à la liste principale.
            Call("s1", "TodoWrite", new { todos = new[] { new { content = "Sous", status = "pending" } } }, parent: "X"),
        };
        var work = AgentWork.Build(events, turnRunning: true);
        Assert.Equal(["Lire", "Tests en cours"], work.Todos.Select(t => t.Title));
        Assert.Equal([AgentWorkState.Completed, AgentWorkState.Running], work.Todos.Select(t => t.State));

        events.Add(Call("u3", "TaskUpdate", new { taskId = "1", status = "deleted" }));
        Assert.Equal(["Tests en cours"], AgentWork.Build(events, true).Todos.Select(t => t.Title));
    }

    [Fact]
    public void MalformedInput_IsIgnored_AndEmptySessionIsEmpty()
    {
        Assert.True(AgentWork.Build([], false).IsEmpty);
        var events = new List<AgentEvent>
        {
            new UserPromptEvent("go"),
            new ToolCallEvent("a", "Agent", "", "pas du json"),
            new ToolCallEvent("t", "TodoWrite", "", "[1,2]"),
            new ToolCallEvent("u", "TaskUpdate", "", "{\"taskId\":\"9\",\"status\":\"completed\"}"),
        };
        var work = AgentWork.Build(events, true);
        Assert.Equal("Sous-agent", Assert.Single(work.SubAgents).Title);
        Assert.Empty(work.Todos);
        Assert.Equal(string.Empty, AgentWorkSnapshot.Empty.Summary);
    }

    [Fact]
    public void CurrentTurn_ReturnsLastPromptAndMainAgentActionsOnly()
    {
        Assert.Null(AgentWork.CurrentTurn([]).Prompt);
        Assert.Empty(AgentWork.CurrentTurn([]).Actions);
        var events = new List<AgentEvent>
        {
            new UserPromptEvent("ancienne"),
            new ToolCallEvent("o", "Read", "vieux.cs", "{}"),
            new UserPromptEvent("Corrige le build"),
            new ToolCallEvent("m1", "Read", "a.cs", "{}"),
            new ToolCallEvent("s1", "Grep", "x", "{}") { ParentToolUseId = "A" },
            new ToolCallEvent("m2", "Bash", "dotnet build", "{}"),
        };
        var (prompt, actions) = AgentWork.CurrentTurn(events);
        Assert.Equal("Corrige le build", prompt);
        Assert.Equal(["Read · a.cs", "Bash · dotnet build"], actions);
        Assert.Equal(["Bash · dotnet build"], AgentWork.CurrentTurn(events, max: 1).Actions);
    }
}
