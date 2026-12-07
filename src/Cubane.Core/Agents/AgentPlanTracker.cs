using System.Globalization;
using System.Text.Json;

namespace Cubane.Core.Agents;

/// <summary>
/// Suit, événement après événement, la liste d'étapes (plan) que l'agent principal tient pendant une session :
/// « TodoWrite », « TaskCreate »/« TaskUpdate » de Claude Code et liste de tâches de Codex. Les listes des
/// sous-agents sont ignorées. Incrémental pour que l'interface mette à jour le plan d'un tour sans tout relire ;
/// tolérant aux entrées inattendues (champ absent, JSON illisible).
/// </summary>
public sealed class AgentPlanTracker
{
    /// <summary>Nom de l'appel produit par le lecteur Codex pour sa liste de tâches.</summary>
    public const string CodexTodoTool = "Liste de tâches";

    private readonly List<AgentWorkItem> _todos = [];
    private readonly Dictionary<string, AgentWorkItem> _pendingCreates = new(StringComparer.Ordinal);
    private IReadOnlyList<AgentWorkItem>? _view;

    /// <summary>Étapes actuelles ; l'étape en cours porte sa forme active (« Mise à jour des tests ») si l'agent l'a fournie.</summary>
    public IReadOnlyList<AgentWorkItem> Todos => _view ??= _todos.Select(t => t.State == AgentWorkState.Running && t.Detail is { } active
        ? t with { Title = active, Detail = null }
        : t with { Detail = null }).ToList();

    public void Reset()
    {
        _todos.Clear();
        _pendingCreates.Clear();
        _view = null;
    }

    /// <summary>Prend en compte un événement ; vrai si la liste d'étapes a changé.</summary>
    public bool Apply(AgentEvent e)
    {
        var changed = e switch
        {
            ToolCallEvent { ParentToolUseId: null } call when call.Name == "TodoWrite" => ApplyTodoWrite(call),
            ToolCallEvent { ParentToolUseId: null } call when call.Name == CodexTodoTool => ApplyCodexList(call),
            ToolCallEvent { ParentToolUseId: null } call when call.Name == "TaskCreate" => RememberCreate(call),
            ToolResultEvent { ParentToolUseId: null } result when _pendingCreates.Remove(result.ToolCallId, out var created) =>
                ApplyCreated(result, created),
            ToolCallEvent { ParentToolUseId: null } call when call.Name == "TaskUpdate" => ApplyUpdate(call),
            _ => false,
        };
        if (changed)
            _view = null;
        return changed;
    }

    private bool ApplyTodoWrite(ToolCallEvent call)
    {
        using var input = AgentWork.TryParse(call.InputJson);
        if (input is null || !input.RootElement.TryGetProperty("todos", out var array) || array.ValueKind != JsonValueKind.Array)
            return false;
        _todos.Clear();
        _pendingCreates.Clear();
        var n = 0;
        foreach (var t in array.EnumerateArray())
        {
            n++;
            var content = AgentWork.Str(t, "content") ?? AgentWork.Str(t, "subject");
            if (content is null)
                continue;
            _todos.Add(new AgentWorkItem(AgentWork.Str(t, "id") ?? n.ToString(CultureInfo.InvariantCulture),
                AgentWorkKind.Todo, content, AgentWork.Str(t, "activeForm"), TodoState(AgentWork.Str(t, "status"))));
        }
        return true;
    }

    /// <summary>Codex : « items » de { text, completed }, sans état « en cours ».</summary>
    private bool ApplyCodexList(ToolCallEvent call)
    {
        using var input = AgentWork.TryParse(call.InputJson);
        if (input is null || !input.RootElement.TryGetProperty("items", out var array) || array.ValueKind != JsonValueKind.Array)
            return false;
        _todos.Clear();
        _pendingCreates.Clear();
        var n = 0;
        foreach (var t in array.EnumerateArray())
        {
            n++;
            if (AgentWork.Str(t, "text") is not { } text)
                continue;
            var done = t.ValueKind == JsonValueKind.Object && t.TryGetProperty("completed", out var c) && c.ValueKind == JsonValueKind.True;
            _todos.Add(new AgentWorkItem(n.ToString(CultureInfo.InvariantCulture), AgentWorkKind.Todo, text, null,
                done ? AgentWorkState.Completed : AgentWorkState.Pending));
        }
        return true;
    }

    private bool RememberCreate(ToolCallEvent call)
    {
        using var input = AgentWork.TryParse(call.InputJson);
        var root = input?.RootElement ?? default;
        if (AgentWork.Str(root, "subject") is { } subject)
            _pendingCreates[call.Id] = new AgentWorkItem(string.Empty, AgentWorkKind.Todo, subject, AgentWork.Str(root, "activeForm"), AgentWorkState.Pending);
        return false;
    }

    private bool ApplyCreated(ToolResultEvent result, AgentWorkItem created)
    {
        if (result.IsError)
            return false;
        var id = AgentWork.TaskNumber().Match(result.Content) is { Success: true } m
            ? m.Groups[1].Value
            : (_todos.Count + 1).ToString(CultureInfo.InvariantCulture);
        _todos.RemoveAll(t => t.Id == id);
        _todos.Add(created with { Id = id });
        return true;
    }

    private bool ApplyUpdate(ToolCallEvent call)
    {
        using var input = AgentWork.TryParse(call.InputJson);
        var root = input?.RootElement ?? default;
        if (AgentWork.Str(root, "taskId") is not { } taskId)
            return false;
        var index = _todos.FindIndex(t => t.Id == taskId);
        if (index < 0)
            return false;
        var status = AgentWork.Str(root, "status");
        if (status == "deleted")
        {
            _todos.RemoveAt(index);
            return true;
        }
        var item = _todos[index];
        _todos[index] = item with
        {
            Title = AgentWork.Str(root, "subject") ?? item.Title,
            Detail = AgentWork.Str(root, "activeForm") ?? item.Detail,
            State = status is null ? item.State : TodoState(status),
        };
        return true;
    }

    private static AgentWorkState TodoState(string? status) => status switch
    {
        "in_progress" => AgentWorkState.Running,
        "completed" => AgentWorkState.Completed,
        _ => AgentWorkState.Pending,
    };
}
