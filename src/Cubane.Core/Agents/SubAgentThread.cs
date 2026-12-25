namespace Cubane.Core.Agents;

/// <summary>Projection du même flux pour la relecture et les événements reçus en direct.</summary>
public sealed class SubAgentThread(string id, string? prompt = null)
{
    private readonly HashSet<string> _tools = new(StringComparer.Ordinal);
    private string? _lastAnswer;
    private bool _initialPrompt = true;

    public IEnumerable<AgentEvent> Replay(IReadOnlyList<AgentEvent> events)
    {
        var start = events.Count;
        while (start > 0 && events[start - 1] is not UserPromptEvent) start--;
        for (var i = start; i < events.Count; i++)
            if (Project(events[i]) is { } message) yield return message;
    }

    public AgentEvent? Project(AgentEvent e)
    {
        switch (e)
        {
            case SubAgentInputEvent input when input.ParentToolUseId == id:
                return input;
            case SubAgentRunEvent run when run.CallId == id && run.State != AgentWorkState.Running &&
                    run.Report is { Length: > 0 } report && _lastAnswer is null:
                return run.State == AgentWorkState.Failed ? new AgentErrorEvent(report) { Time = e.Time }
                    : new AssistantTextEvent(report) { Time = e.Time };
            case SubAgentTextEvent t when t.ParentToolUseId == id && t.IsRequest:
                var repeated = _initialPrompt && t.Text.Trim() == prompt?.Trim();
                _initialPrompt = false;
                return repeated ? null : new UserPromptEvent(t.Text) { Time = e.Time };
            case SubAgentDeltaEvent d when d.ParentToolUseId == id:
                return new AssistantTextDeltaEvent(d.Text) { Time = e.Time };
            case SubAgentTextEvent t when t.ParentToolUseId == id:
                if (t.IsThinking) return new ThinkingEvent(t.Text) { Time = e.Time };
                if (t.Error is not null) return new AgentErrorEvent(t.Text, t.Error) { Time = e.Time };
                _lastAnswer = t.Text.Trim();
                return new AssistantTextEvent(t.Text) { Time = e.Time };
            case ToolCallEvent call when call.ParentToolUseId == id:
                _tools.Add(call.Id);
                return call with { ParentToolUseId = null };
            case ToolResultEvent result when result.ParentToolUseId == id ||
                    (result.ParentToolUseId is null && _tools.Contains(result.ToolCallId)):
                return result;
            case ToolResultEvent result when result.ParentToolUseId is null && result.ToolCallId == id:
                if (result.IsSubAgentLaunch) return null;
                if (result.IsError) return new AgentErrorEvent(result.Content) { Time = e.Time };
                // Certaines CLI renvoient la réponse une seconde fois avec des métadonnées.
                var text = result.Content.Trim();
                if (text.Length == 0 || text == _lastAnswer) return null;
                if (_lastAnswer is { Length: > 0 } && text.StartsWith(_lastAnswer, StringComparison.Ordinal)
                    && text[_lastAnswer.Length..].TrimStart().StartsWith("agentId:", StringComparison.Ordinal)) return null;
                return new AssistantTextEvent(result.Content) { Time = e.Time };
            default:
                return null;
        }
    }
}
