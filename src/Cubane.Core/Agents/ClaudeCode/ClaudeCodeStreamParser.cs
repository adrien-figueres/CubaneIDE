using System.Text;
using System.Text.Json;

namespace Cubane.Core.Agents.ClaudeCode;

/// <summary>
/// Convertit les lignes de « claude -p --output-format stream-json --verbose » en événements Cubane.
/// Les types inconnus sont ignorés afin de tolérer les évolutions du format.
/// </summary>
public static class ClaudeCodeStreamParser
{
    public const int MaxToolResultLength = 4000;

    public static IEnumerable<AgentEvent> Parse(string line) => Parse(line, null);

    internal static IEnumerable<AgentEvent> Parse(string line, ClaudeSubAgentInbox? inbox)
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
            if (inbox is not null)
            {
                if (GetString(root, "parent_tool_use_id") is { Length: > 0 } parent &&
                    GetString(root, "agent_id") is { Length: > 0 } agent)
                    inbox.Identify(parent, agent);
                if (GetString(root, "subtype") == "task_started" && GetString(root, "task_id") is { Length: > 0 } task &&
                    GetString(root, "tool_use_id") is { Length: > 0 } call)
                    inbox.Identify(call, task);
            }
            return GetString(root, "type") switch
            {
                "system" => ParseSystem(root),
                "assistant" => ParseAssistant(root),
                "user" => ParseUser(root),
                "result" => ParseResult(root),
                "stream_event" => ParseStreamEvent(root),
                "rate_limit_event" => ParseRateLimit(root),
                _ => [],
            };
        }
    }

    private static IEnumerable<AgentEvent> ParseSystem(JsonElement root)
    {
        if (GetString(root, "tool_use_id") is { Length: > 0 } call)
        {
            if (GetString(root, "subtype") == "task_started" && GetString(root, "task_type") == "local_agent" &&
                root.TryGetProperty("is_backgrounded", out var background) && background.ValueKind == JsonValueKind.True)
                return [new SubAgentRunEvent(call, AgentWorkState.Running)];
            if (GetString(root, "subtype") == "task_notification")
            {
                var state = GetString(root, "status") switch
                {
                    "completed" => AgentWorkState.Completed,
                    "failed" => AgentWorkState.Failed,
                    "stopped" => AgentWorkState.Stopped,
                    _ => (AgentWorkState?)null
                };
                if (state.HasValue)
                    return [new SubAgentRunEvent(call, state.Value, GetString(root, "summary"))];
            }
        }
        if (GetString(root, "subtype") != "init")
            return [];
        var sessionId = GetString(root, "session_id");
        if (sessionId is null)
            return [];
        return
        [
            new SessionStartedEvent(sessionId, GetString(root, "model"), GetString(root, "permissionMode"),
                GetString(root, "apiKeySource"), GetString(root, "claude_code_version")),
        ];
    }

    /// <summary>
    /// Morceaux de texte de « --include-partial-messages », séparés par appel de délégation.
    /// </summary>
    private static IEnumerable<AgentEvent> ParseStreamEvent(JsonElement root)
    {
        if (!root.TryGetProperty("event", out var ev) || GetString(ev, "type") != "content_block_delta"
            || !ev.TryGetProperty("delta", out var delta) || GetString(delta, "type") != "text_delta"
            || GetString(delta, "text") is not { Length: > 0 } text)
            return [];
        return [GetString(root, "parent_tool_use_id") is { } parent
            ? new SubAgentDeltaEvent(parent, text) : new AssistantTextDeltaEvent(text)];
    }

    private static List<AgentEvent> ParseAssistant(JsonElement root)
    {
        var events = new List<AgentEvent>();
        var error = GetString(root, "error");
        var parent = GetString(root, "parent_tool_use_id");
        if (!root.TryGetProperty("message", out var message))
            return events;
        // Contexte envoyé au modèle lors de cet appel (agent principal seulement) : sert à la jauge de contexte.
        if (parent is null && message.TryGetProperty("usage", out var callUsage) && ReadUsage(callUsage) is { PromptTokens: > 0 } call)
            events.Add(new ContextUsageEvent(call.PromptTokens));
        if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            return events;

        foreach (var block in content.EnumerateArray())
        {
            switch (GetString(block, "type"))
            {
                case "text" when GetString(block, "text") is { Length: > 0 } text:
                    events.Add(parent is not null ? new SubAgentTextEvent(parent, text, Error: error)
                        : error is null ? new AssistantTextEvent(text) : new AgentErrorEvent(text, error));
                    break;
                // Réflexion exposée par la CLI (souvent résumée, parfois vide ou masquée) ; celle des sous-agents reste à eux.
                case "thinking" when GetString(block, "thinking") is { } thinking && !string.IsNullOrWhiteSpace(thinking):
                    events.Add(parent is null ? new ThinkingEvent(thinking.Trim())
                        : new SubAgentTextEvent(parent, thinking.Trim(), IsThinking: true));
                    break;
                case "tool_use":
                    var input = block.TryGetProperty("input", out var i) ? i : default;
                    var name = GetString(block, "name") ?? "?";
                    events.Add(new ToolCallEvent(GetString(block, "id") ?? string.Empty, name, SummarizeToolInput(name, input),
                        input.ValueKind == JsonValueKind.Undefined ? "{}" : input.GetRawText()) { ParentToolUseId = parent });
                    break;
            }
        }
        return events;
    }

    private static List<AgentEvent> ParseUser(JsonElement root)
    {
        var events = new List<AgentEvent>();
        var parent = GetString(root, "parent_tool_use_id");
        if (!root.TryGetProperty("message", out var message) || !message.TryGetProperty("content", out var content))
            return events;
        if (parent is not null && content.ValueKind == JsonValueKind.String && content.GetString() is { Length: > 0 } request)
            events.Add(new SubAgentTextEvent(parent, request, IsRequest: true));
        if (content.ValueKind != JsonValueKind.Array) return events;

        foreach (var block in content.EnumerateArray())
        {
            if (parent is not null && GetString(block, "type") == "text" && GetString(block, "text") is { Length: > 0 } instruction)
                events.Add(new SubAgentTextEvent(parent, instruction, IsRequest: true));
            if (GetString(block, "type") != "tool_result")
                continue;
            var isError = block.TryGetProperty("is_error", out var e) && e.ValueKind == JsonValueKind.True;
            int? exitCode = content.GetArrayLength() == 1 && root.TryGetProperty("tool_use_result", out var toolResult) && toolResult.ValueKind == JsonValueKind.Object &&
                toolResult.TryGetProperty("exit_code", out var exit) && exit.ValueKind == JsonValueKind.Number && exit.TryGetInt32(out var code) ? code : null;
            isError |= exitCode is not null and not 0;
            var text = block.TryGetProperty("content", out var c) ? FlattenContent(c) : string.Empty;
            events.Add(new ToolResultEvent(GetString(block, "tool_use_id") ?? string.Empty, Truncate(text, MaxToolResultLength), isError)
            {
                ParentToolUseId = parent,
                ExitCode = exitCode,
            });
        }
        return events;
    }

    private static IEnumerable<AgentEvent> ParseResult(JsonElement root)
    {
        var denials = new List<PermissionDenial>();
        if (root.TryGetProperty("permission_denials", out var array) && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in array.EnumerateArray())
            {
                var name = GetString(d, "tool_name") ?? "?";
                var input = d.TryGetProperty("tool_input", out var ti) ? SummarizeToolInput(name, ti) : string.Empty;
                denials.Add(new PermissionDenial(name, input));
            }
        }

        var isError = root.TryGetProperty("is_error", out var ie) && ie.ValueKind == JsonValueKind.True;
        var subtype = GetString(root, "subtype");
        var reason = GetString(root, "terminal_reason") ?? (subtype is "success" ? null : subtype);
        return
        [
            new TurnCompletedEvent(
                IsError: isError || (subtype is not null && subtype != "success"),
                ResultText: GetString(root, "result"),
                CostUsd: root.TryGetProperty("total_cost_usd", out var cost) && cost.ValueKind == JsonValueKind.Number ? cost.GetDouble() : null,
                DurationMs: root.TryGetProperty("duration_ms", out var dur) && dur.TryGetInt64(out var ms) ? ms : 0,
                Turns: root.TryGetProperty("num_turns", out var turns) && turns.TryGetInt32(out var n) ? n : 0,
                Denials: denials,
                Reason: reason)
            {
                Usage = root.TryGetProperty("usage", out var usage) ? ReadUsage(usage) : null,
                ContextWindow = ReadContextWindow(root),
            },
        ];
    }

    /// <summary>
    /// Jetons d'un objet « usage » de l'API : input_tokens, output_tokens, cache_read_input_tokens,
    /// cache_creation_input_tokens. Null si aucun champ n'est présent.
    /// </summary>
    internal static TokenUsage? ReadUsage(JsonElement usage)
    {
        if (usage.ValueKind != JsonValueKind.Object)
            return null;
        long? Get(string name) => usage.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n >= 0 ? n : null;
        var input = Get("input_tokens");
        var output = Get("output_tokens");
        var cacheRead = Get("cache_read_input_tokens");
        var cacheCreation = Get("cache_creation_input_tokens");
        if (input is null && output is null && cacheRead is null && cacheCreation is null)
            return null;
        return new TokenUsage(input ?? 0, output ?? 0, cacheRead ?? 0, cacheCreation ?? 0);
    }

    /// <summary>Plus grande fenêtre de contexte annoncée dans « modelUsage » (modèle principal et modèles auxiliaires).</summary>
    private static long? ReadContextWindow(JsonElement root)
    {
        if (!root.TryGetProperty("modelUsage", out var models) || models.ValueKind != JsonValueKind.Object)
            return null;
        long? max = null;
        foreach (var model in models.EnumerateObject())
            if (model.Value.ValueKind == JsonValueKind.Object && model.Value.TryGetProperty("contextWindow", out var w)
                && w.ValueKind == JsonValueKind.Number && w.TryGetInt64(out var window) && window > 0)
                max = Math.Max(max ?? 0, window);
        return max;
    }

    /// <summary>
    /// « rate_limit_event » : état de la limite d'usage de l'abonnement (status allowed, allowed_warning ou rejected,
    /// rateLimitType five_hour, seven_day…, resetsAt en secondes Unix, utilization facultative).
    /// </summary>
    private static IEnumerable<AgentEvent> ParseRateLimit(JsonElement root)
    {
        if (!root.TryGetProperty("rate_limit_info", out var info) || info.ValueKind != JsonValueKind.Object
            || GetString(info, "status") is not { Length: > 0 } status)
            return [];
        DateTimeOffset? resets = null;
        if (info.TryGetProperty("resetsAt", out var r) && r.ValueKind == JsonValueKind.Number && r.TryGetInt64(out var seconds) && seconds > 0)
            resets = seconds > 100_000_000_000 ? DateTimeOffset.FromUnixTimeMilliseconds(seconds) : DateTimeOffset.FromUnixTimeSeconds(seconds);
        double? utilization = info.TryGetProperty("utilization", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : null;
        return
        [
            new UsageLimitEvent(GetString(info, "rateLimitType"), status, UsageLimits.NormalizeUtilization(utilization), resets)
            {
                IsUsingOverage = info.TryGetProperty("isUsingOverage", out var o) && o.ValueKind == JsonValueKind.True,
            },
        ];
    }

    /// <summary>Résumé lisible de l'entrée d'un outil (fichier, commande, motif…).</summary>
    public static string SummarizeToolInput(string toolName, JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object)
            return string.Empty;
        foreach (var key in new[] { "command", "file_path", "path", "pattern", "url", "query", "description", "prompt" })
        {
            if (GetString(input, key) is { Length: > 0 } value)
                return Truncate(value.ReplaceLineEndings(" "), 300);
        }
        return Truncate(input.GetRawText(), 300);
    }

    private static string FlattenContent(JsonElement content)
    {
        switch (content.ValueKind)
        {
            case JsonValueKind.String:
                return content.GetString() ?? string.Empty;
            case JsonValueKind.Array:
                var sb = new StringBuilder();
                foreach (var part in content.EnumerateArray())
                {
                    if (GetString(part, "type") == "text")
                        sb.AppendLine(GetString(part, "text"));
                    else if (GetString(part, "type") is { } type)
                        sb.AppendLine($"[{type}]");
                }
                return sb.ToString().TrimEnd();
            default:
                return content.GetRawText();
        }
    }

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max] + $"… ({text.Length - max} caractères non affichés)";
}
