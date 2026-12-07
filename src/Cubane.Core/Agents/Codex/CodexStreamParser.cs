using System.Text;
using System.Text.Json;

namespace Cubane.Core.Agents.Codex;

/// <summary>
/// Convertit les lignes de « codex exec --json » (JSONL) en événements Cubane. Une instance par tour : elle retient
/// les éléments déjà annoncés et la dernière réponse de l'agent. Les types inconnus sont ignorés ou résumés,
/// afin de tolérer les évolutions du format.
/// </summary>
/// <remarks>
/// Format observé (Codex CLI 0.172) : <c>thread.started</c> (thread_id), <c>turn.started</c>, <c>item.started</c>,
/// <c>item.updated</c>, <c>item.completed</c> (item : id, type, champs propres au type), <c>turn.completed</c> (usage),
/// <c>turn.failed</c> (error.message) et <c>error</c> (message).
/// </remarks>
public sealed class CodexStreamParser(string? model = null, string? permissionMode = null, string? cliVersion = null, Func<long>? elapsedMs = null)
{
    public const int MaxToolResultLength = 4000;

    private readonly HashSet<string> _announced = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _fileProgress = new(StringComparer.Ordinal);
    private string? _lastMessage;

    /// <summary>Vrai après <c>turn.completed</c> ou <c>turn.failed</c>.</summary>
    public bool SawTurnEnd { get; private set; }

    /// <summary>Vrai après <c>turn.failed</c> (l'erreur a déjà été rapportée).</summary>
    public bool SawTurnFailure { get; private set; }

    public IEnumerable<AgentEvent> Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return [];

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            // Ligne non JSON (avertissement imprimé par la CLI…) : on la rapporte telle quelle.
            return [new AgentNoticeEvent(line.Trim())];
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return [];
            return GetString(root, "type") switch
            {
                "thread.started" when GetString(root, "thread_id") is { Length: > 0 } id =>
                    [new SessionStartedEvent(id, model, permissionMode, null, cliVersion)],
                "item.started" or "item.updated" => ParseItem(root, completed: false),
                "item.completed" => ParseItem(root, completed: true),
                "turn.completed" => TurnEnd(isError: false, reason: null, usage: root.TryGetProperty("usage", out var u) ? u : default),
                "turn.failed" => TurnFailed(root),
                "error" when GetString(root, "message") is { Length: > 0 } message => [new AgentNoticeEvent($"Codex : {message}")],
                _ => [],
            };
        }
    }

    private List<AgentEvent> TurnFailed(JsonElement root)
    {
        SawTurnFailure = true;
        var message = root.TryGetProperty("error", out var error) ? GetString(error, "message") : null;
        var events = new List<AgentEvent> { new AgentErrorEvent($"Codex : {message ?? "le tour a échoué."}", "turn_failed") };
        events.AddRange(TurnEnd(isError: true, reason: message ?? "turn_failed", usage: default));
        return events;
    }

    private List<AgentEvent> TurnEnd(bool isError, string? reason, JsonElement usage)
    {
        SawTurnEnd = true;
        var events = new List<AgentEvent>();
        events.Add(new TurnCompletedEvent(isError, _lastMessage, CostUsd: null, elapsedMs?.Invoke() ?? 0, Turns: 1, Denials: [], reason)
        {
            Usage = ReadUsage(usage),
        });
        return events;
    }

    /// <summary>
    /// Jetons de « turn.completed » : input_tokens inclut les jetons en cache (cached_input_tokens), séparés ici
    /// pour suivre la même convention que Claude Code.
    /// </summary>
    internal static TokenUsage? ReadUsage(JsonElement usage)
    {
        if (usage.ValueKind != JsonValueKind.Object)
            return null;
        long? Get(string name) => usage.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) && n >= 0 ? n : null;
        var input = Get("input_tokens");
        var output = Get("output_tokens");
        if (input is null && output is null)
            return null;
        var cached = Math.Min(Get("cached_input_tokens") ?? 0, input ?? 0);
        return new TokenUsage((input ?? 0) - cached, output ?? 0, CacheReadTokens: cached);
    }

    private List<AgentEvent> ParseItem(JsonElement root, bool completed)
    {
        var events = new List<AgentEvent>();
        if (!root.TryGetProperty("item", out var item) || item.ValueKind != JsonValueKind.Object)
            return events;
        var id = GetString(item, "id") ?? Guid.NewGuid().ToString("N");
        var type = GetString(item, "type");

        switch (type)
        {
            case "agent_message":
                if (completed && GetString(item, "text") is { Length: > 0 } text)
                {
                    _lastMessage = text;
                    events.Add(new AssistantTextEvent(text));
                }
                return events;
            case "reasoning":
                // Résumé de réflexion exposé par Codex : rangé dans le volet d'activité du tour.
                if (completed && GetString(item, "text") is { } reasoning && !string.IsNullOrWhiteSpace(reasoning))
                    events.Add(new ThinkingEvent(reasoning.Trim()));
                return events;
            case "error":
                if (completed && GetString(item, "message") is { Length: > 0 } warning)
                    events.Add(new AgentNoticeEvent($"Codex : {warning}"));
                return events;
            case "todo_list":
                // Liste mise à jour plusieurs fois pendant le tour : seule sa version finale est rapportée.
                if (completed)
                    AddCall(events, id, "Liste de tâches", DescribeTodo(item), item);
                return events;
        }

        if (_announced.Add(id))
            AddCall(events, id, ToolName(type, item), Summarize(type, item), item);
        else if (!completed && type == "file_change")
        {
            var actions = AgentCodeActions.FileChanges(item);
            var signature = string.Join("\n", actions.Select(a => a.Operation + ":" + a.Path));
            if (actions.Count > 0 && _fileProgress.GetValueOrDefault(id) != signature)
            {
                _fileProgress[id] = signature;
                events.Add(new CodeActionProgressEvent(id, actions));
            }
        }
        if (completed)
            events.Add(Result(id, type, item));
        return events;
    }

    private void AddCall(List<AgentEvent> events, string id, string name, string summary, JsonElement item)
    {
        _announced.Add(id);
        events.Add(new ToolCallEvent(id, name, summary, item.GetRawText()));
    }

    private static string ToolName(string? type, JsonElement item) => type switch
    {
        "command_execution" => "Commande",
        "file_change" => "Modification de fichiers",
        "mcp_tool_call" => $"{GetString(item, "server") ?? "MCP"}.{GetString(item, "tool") ?? "?"}",
        "web_search" => "Recherche web",
        "collab_tool_call" => GetString(item, "tool") is { } tool ? $"Sous-agent ({tool})" : "Sous-agent",
        null => "Élément",
        _ => type,
    };

    private static string Summarize(string? type, JsonElement item)
    {
        switch (type)
        {
            case "command_execution":
                return Truncate((GetString(item, "command") ?? string.Empty).ReplaceLineEndings(" "), 300);
            case "file_change" when item.TryGetProperty("changes", out var changes) && changes.ValueKind == JsonValueKind.Array:
                return Truncate(string.Join(", ", changes.EnumerateArray().Select(c => $"{DescribeKind(GetString(c, "kind"))} {GetString(c, "path")}")), 300);
            case "web_search":
                return Truncate(GetString(item, "query") ?? string.Empty, 300);
            case "mcp_tool_call" when item.TryGetProperty("arguments", out var args):
                return Truncate(args.ValueKind == JsonValueKind.String ? args.GetString() ?? string.Empty : args.GetRawText(), 300);
            case "collab_tool_call":
                return Truncate(GetString(item, "prompt") ?? string.Empty, 300);
            default:
                return string.Empty;
        }
    }

    private static string DescribeKind(string? kind) => kind switch
    {
        "add" => "ajout",
        "delete" => "suppression",
        "update" => "modification",
        _ => kind ?? "?",
    };

    private static string DescribeTodo(JsonElement item)
    {
        if (!item.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return string.Empty;
        return Truncate(string.Join(" · ", items.EnumerateArray().Select(i =>
            (i.TryGetProperty("completed", out var c) && c.ValueKind == JsonValueKind.True ? "☑ " : "☐ ") + GetString(i, "text"))), 300);
    }

    private static ToolResultEvent Result(string id, string? type, JsonElement item)
    {
        var status = GetString(item, "status");
        var failed = status is "failed" or "declined";
        int? exitCode = null;
        string content;
        switch (type)
        {
            case "command_execution":
                var output = GetString(item, "aggregated_output") ?? string.Empty;
                var exit = item.TryGetProperty("exit_code", out var e) && e.TryGetInt32(out var code) ? code : (int?)null;
                exitCode = exit;
                failed |= exit is not null and not 0;
                content = exit is null ? output : $"{output.TrimEnd()}\n(code de sortie {exit})".TrimStart('\n');
                if (status == "declined")
                    content = "Commande refusée (sandbox ou autorisation). " + content;
                break;
            case "mcp_tool_call":
                content = item.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object && GetString(err, "message") is { } message
                    ? message
                    : item.TryGetProperty("result", out var result) && result.ValueKind != JsonValueKind.Null ? FlattenMcpResult(result) : string.Empty;
                failed |= item.TryGetProperty("error", out var er) && er.ValueKind == JsonValueKind.Object;
                break;
            case "file_change":
                content = failed ? "Les modifications n'ont pas pu être appliquées." : "Modifications appliquées.";
                break;
            default:
                content = status ?? string.Empty;
                break;
        }
        return new ToolResultEvent(id, Truncate(content, MaxToolResultLength), failed)
        { CodeActions = type == "file_change" ? AgentCodeActions.FileChanges(item) : null, ExitCode = exitCode };
    }

    private static string FlattenMcpResult(JsonElement result)
    {
        if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var part in content.EnumerateArray())
                sb.AppendLine(GetString(part, "type") == "text" ? GetString(part, "text") : $"[{GetString(part, "type") ?? "?"}]");
            return sb.ToString().TrimEnd();
        }
        return result.GetRawText();
    }

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + $"… ({text.Length - max} caractères non affichés)";
}
