using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cubane.Core.Agents;

/// <summary>Nature d'un travail lancé par un agent pendant une session.</summary>
public enum AgentWorkKind
{
    /// <summary>Sous-agent délégué (outil « Agent », anciennement « Task »).</summary>
    SubAgent,
    /// <summary>Commande lancée en arrière-plan (« Bash » avec run_in_background).</summary>
    BackgroundCommand,
    /// <summary>Élément de la liste de tâches de l'agent (« TodoWrite », « TaskCreate »/« TaskUpdate »).</summary>
    Todo,
}

public enum AgentWorkState
{
    Pending,
    Running,
    Completed,
    Failed,
    /// <summary>Arrêté explicitement, ou tour terminé avant la fin du travail.</summary>
    Stopped,
    /// <summary>Lancé en arrière-plan : la CLI n'en rapporte pas la fin dans le flux du tour.</summary>
    Detached,
}

/// <summary>Un travail observé dans le flux de la CLI. Rien n'est supposé au-delà de ce que la CLI rapporte.</summary>
public sealed record AgentWorkItem(
    string Id,
    AgentWorkKind Kind,
    string Title,
    string? Detail,
    AgentWorkState State,
    DateTimeOffset? Started = null,
    DateTimeOffset? Ended = null,
    int Actions = 0,
    string? LastAction = null)
{
    public bool IsActive => State is AgentWorkState.Running or AgentWorkState.Detached;

    /// <summary>Consigne confiée au sous-agent (champ « prompt » de l'appel), si la CLI la transmet.</summary>
    public string? Prompt { get; init; }
    public string? Result { get; init; }

    /// <summary>Dernières actions observées (les plus récentes en dernier), au plus <see cref="AgentWork.RecentActionLimit"/>.</summary>
    public IReadOnlyList<string> RecentActions { get; init; } = [];
}

/// <summary>Travaux d'une session : sous-agents et commandes du dernier tour, liste de tâches la plus récente.</summary>
public sealed record AgentWorkSnapshot(
    IReadOnlyList<AgentWorkItem> SubAgents,
    IReadOnlyList<AgentWorkItem> BackgroundCommands,
    IReadOnlyList<AgentWorkItem> Todos)
{
    public static AgentWorkSnapshot Empty { get; } = new([], [], []);

    /// <summary>
    /// Un tour est en cours. Sinon, une tâche que l'agent a laissée « en cours » n'est plus présentée comme active : la
    /// CLI ne la fera plus avancer avant le prochain tour.
    /// </summary>
    public bool TurnRunning { get; init; }

    public bool IsEmpty => SubAgents.Count == 0 && BackgroundCommands.Count == 0 && Todos.Count == 0;
    public int RunningSubAgents => SubAgents.Count(s => s.State == AgentWorkState.Running);
    public int RunningCommands => BackgroundCommands.Count(c => c.IsActive);
    public int CompletedTodos => Todos.Count(t => t.State == AgentWorkState.Completed);
    public AgentWorkItem? CurrentTodo => TurnRunning ? Todos.FirstOrDefault(t => t.State == AgentWorkState.Running) : null;
    public bool HasActivity => RunningSubAgents > 0 || RunningCommands > 0 || CurrentTodo is not null;

    /// <summary>Résumé d'une ligne : « 2 sous-agents en cours · 3/5 tâches · 1 commande en arrière-plan ».</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (SubAgents.Count > 0)
            {
                var running = RunningSubAgents;
                parts.Add(running > 0
                    ? $"{running} sous-agent{(running > 1 ? "s" : "")} en cours sur {SubAgents.Count}"
                    : $"{SubAgents.Count} sous-agent{(SubAgents.Count > 1 ? "s" : "")}");
            }
            if (Todos.Count > 0)
                parts.Add($"{CompletedTodos}/{Todos.Count} tâche{(Todos.Count > 1 ? "s" : "")}");
            if (BackgroundCommands.Count > 0)
                parts.Add($"{BackgroundCommands.Count} commande{(BackgroundCommands.Count > 1 ? "s" : "")} en arrière-plan");
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>
/// Reconstitue, à partir des événements d'une session, ce que l'agent a lancé : sous-agents, liste de tâches et
/// commandes en arrière-plan (cahier des charges §3.4 : suivi de la progression des tâches déléguées).
/// Indépendant de l'interface ; tolérant aux entrées inattendues (champ absent, JSON illisible).
/// </summary>
public static partial class AgentWork
{
    private static readonly HashSet<string> SubAgentTools = new(StringComparer.Ordinal) { "Agent", "Task" };
    private static readonly HashSet<string> StopTools = new(StringComparer.Ordinal) { "KillShell", "KillBash", "TaskStop" };

    /// <summary>Nombre d'actions récentes conservées pour montrer sur quoi travaille un agent.</summary>
    public const int RecentActionLimit = 12;

    /// <summary>
    /// Ce que fait l'agent principal dans le dernier tour : sa demande et ses dernières actions (hors sous-agents),
    /// les plus récentes en dernier. Demande nulle si la session n'a encore reçu aucun message.
    /// </summary>
    public static (string? Prompt, IReadOnlyList<string> Actions) CurrentTurn(IReadOnlyList<AgentEvent> events, int max = RecentActionLimit)
    {
        var start = -1;
        for (var i = events.Count - 1; i >= 0; i--)
            if (events[i] is UserPromptEvent) { start = i; break; }
        if (start < 0) return (null, []);
        var actions = events.Skip(start + 1).OfType<ToolCallEvent>().Where(c => c.ParentToolUseId is null).Select(Describe).ToList();
        return (((UserPromptEvent)events[start]).Text, actions.Skip(Math.Max(0, actions.Count - max)).ToList());
    }

    /// <param name="events">Événements de la session, dans l'ordre.</param>
    /// <param name="turnRunning">Vrai si un tour est en cours : un travail sans résultat est alors « en cours », sinon arrêté.</param>
    public static AgentWorkSnapshot Build(IReadOnlyList<AgentEvent> events, bool turnRunning)
    {
        // Sous-agents et commandes : seulement ceux du dernier tour, pour ne pas accumuler tout l'historique.
        var turnStart = 0;
        for (var i = events.Count - 1; i >= 0; i--)
        {
            if (events[i] is UserPromptEvent)
            {
                turnStart = i;
                break;
            }
        }

        var todos = BuildTodos(events);
        var subAgents = new List<AgentWorkItem>();
        var commands = new List<AgentWorkItem>();
        var results = new Dictionary<string, ToolResultEvent>(StringComparer.Ordinal);
        var runs = new Dictionary<string, SubAgentRunEvent>(StringComparer.Ordinal);
        var childCalls = new Dictionary<string, List<ToolCallEvent>>(StringComparer.Ordinal);
        var stopped = new HashSet<string>(StringComparer.Ordinal);

        for (var i = turnStart; i < events.Count; i++)
        {
            switch (events[i])
            {
                case SubAgentRunEvent run:
                    runs[run.CallId] = run;
                    break;
                case ToolResultEvent r when r.ToolCallId.Length > 0:
                    results[r.ToolCallId] = r;
                    break;
                case ToolCallEvent c when c.ParentToolUseId is { Length: > 0 } parent:
                    if (!childCalls.TryGetValue(parent, out var list))
                        childCalls[parent] = list = [];
                    list.Add(c);
                    break;
                case ToolCallEvent c when StopTools.Contains(c.Name):
                    using (var input = TryParse(c.InputJson))
                    {
                        if (input is not null && (Str(input.RootElement, "shell_id") ?? Str(input.RootElement, "task_id") ?? Str(input.RootElement, "bash_id")) is { } target)
                            stopped.Add(target);
                    }
                    break;
            }
        }

        for (var i = turnStart; i < events.Count; i++)
        {
            if (events[i] is not ToolCallEvent call || call.ParentToolUseId is not null)
                continue;
            using var input = TryParse(call.InputJson);
            var root = input?.RootElement ?? default;
            results.TryGetValue(call.Id, out var result);

            if (SubAgentTools.Contains(call.Name))
            {
                var background = Bool(root, "run_in_background") || result?.IsSubAgentLaunch == true;
                var children = childCalls.TryGetValue(call.Id, out var c) ? c : [];
                var state = result is null
                    ? (turnRunning ? AgentWorkState.Running : AgentWorkState.Stopped)
                    : result.IsError ? AgentWorkState.Failed
                    : background ? AgentWorkState.Detached
                    : AgentWorkState.Completed;
                var ended = background ? null : result?.Time;
                if (runs.TryGetValue(call.Id, out var run) && result?.IsError != true)
                {
                    state = run.State == AgentWorkState.Running && !turnRunning ? AgentWorkState.Stopped : run.State;
                    ended = run.State == AgentWorkState.Running ? null : run.Time;
                }
                var type = Str(root, "subagent_type");
                var title = Str(root, "description") ?? FirstLine(Str(root, "prompt")) ?? "Sous-agent";
                var last = children.LastOrDefault();
                subAgents.Add(new AgentWorkItem(call.Id, AgentWorkKind.SubAgent, title,
                    type is null ? null : type == "general-purpose" ? "Usage général" : type,
                    state, call.Time, ended, children.Count,
                    last is null ? null : Describe(last))
                {
                    Prompt = Str(root, "prompt"),
                    Result = run?.Report ?? (background ? null : result?.Content),
                    RecentActions = children.Skip(Math.Max(0, children.Count - RecentActionLimit)).Select(Describe).ToList(),
                });
            }
            else if (call.Name == "Bash" && Bool(root, "run_in_background"))
            {
                var command = Str(root, "command") ?? call.Summary;
                var id = result is null ? null : BackgroundId(result.Content);
                var state = result is null
                    ? (turnRunning ? AgentWorkState.Running : AgentWorkState.Stopped)
                    : result.IsError ? AgentWorkState.Failed
                    : id is not null && stopped.Contains(id) ? AgentWorkState.Stopped
                    : AgentWorkState.Detached;
                commands.Add(new AgentWorkItem(id ?? call.Id, AgentWorkKind.BackgroundCommand,
                    Str(root, "description") ?? FirstLine(command) ?? "Commande", command, state, call.Time));
            }
        }

        return new AgentWorkSnapshot(subAgents, commands, todos) { TurnRunning = turnRunning };
    }

    /// <summary>Liste de tâches de l'agent principal, sur toute la session (voir <see cref="AgentPlanTracker"/>).</summary>
    private static IReadOnlyList<AgentWorkItem> BuildTodos(IReadOnlyList<AgentEvent> events)
    {
        var tracker = new AgentPlanTracker();
        foreach (var e in events)
            tracker.Apply(e);
        return tracker.Todos;
    }

    /// <summary>Libellé court d'un appel d'outil : « Read · src/a.cs ».</summary>
    public static string Describe(ToolCallEvent call) =>
        string.IsNullOrWhiteSpace(call.Summary) ? call.Name : $"{call.Name} · {call.Summary}";

    /// <summary>Identifiant annoncé par la CLI pour une commande en arrière-plan (« … with ID: abc123 »).</summary>
    public static string? BackgroundId(string content) =>
        BackgroundIdPattern().Match(content) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"\bID:\s*([A-Za-z0-9_\-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex BackgroundIdPattern();

    [GeneratedRegex(@"#(\d+)")]
    internal static partial Regex TaskNumber();

    internal static JsonDocument? TryParse(string json)
    {
        try
        {
            var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                return doc;
            doc.Dispose();
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            && v.GetString() is { Length: > 0 } s ? s.Trim() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string? FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var line = text.Trim().Split('\n')[0].Trim();
        return line.Length <= 80 ? line : line[..77] + "…";
    }

    /// <summary>Libellé de l'état, en français.</summary>
    public static string StateLabel(AgentWorkItem item) => (item.Kind, item.State) switch
    {
        (_, AgentWorkState.Pending) => "À faire",
        (AgentWorkKind.Todo, AgentWorkState.Running) => "En cours",
        (_, AgentWorkState.Running) => "En cours",
        (AgentWorkKind.Todo, AgentWorkState.Completed) => "Terminée",
        (_, AgentWorkState.Completed) => "Terminé",
        (_, AgentWorkState.Failed) => "Échec",
        (AgentWorkKind.BackgroundCommand, AgentWorkState.Stopped) => "Arrêtée",
        (_, AgentWorkState.Stopped) => "Interrompu",
        (AgentWorkKind.BackgroundCommand, AgentWorkState.Detached) => "Lancée en arrière-plan · fin non suivie",
        (_, AgentWorkState.Detached) => "Lancé en arrière-plan · fin non suivie",
        _ => string.Empty,
    };

    /// <summary>Symbole de l'état, doublé d'un libellé pour ne pas dépendre de la couleur.</summary>
    public static string StateGlyph(AgentWorkState state) => state switch
    {
        AgentWorkState.Pending => "○",
        AgentWorkState.Running => "◐",
        AgentWorkState.Completed => "✓",
        AgentWorkState.Failed => "✕",
        AgentWorkState.Stopped => "■",
        _ => "↗",
    };
}
