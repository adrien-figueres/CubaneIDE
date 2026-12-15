using System.Text.Json;
using System.Text.RegularExpressions;
using Cubane.Core.Projects;
using Cubane.Core.Workspace;

namespace Cubane.Core.Agents;

public sealed record TurnVerificationEvent(string TurnId, VerificationResult Result) : AgentEvent;

public static partial class TurnVerification
{
    public static string Key(AgentSessionRecord record, UserPromptEvent prompt) => prompt.TurnId ??
        KeyAt(prompt, record.Events.FindIndex(e => ReferenceEquals(e, prompt)));

    public static string KeyAt(UserPromptEvent prompt, int index) =>
        prompt.TurnId ?? $"legacy:{index}:{prompt.Time.UtcTicks}";

    public static IReadOnlyList<AgentEvent> Events(AgentSessionRecord record, string turnId)
    {
        var result = new List<AgentEvent>(); var collecting = false;
        for (int i = 0; i < record.Events.Count; i++)
        {
            var e = record.Events[i];
            if (e is UserPromptEvent prompt) collecting = KeyAt(prompt, i) == turnId;
            if (collecting && e is not TurnVerificationEvent) result.Add(e);
        }
        return result;
    }

    public static IReadOnlyList<FileChange> Files(AgentSessionRecord record, string turnId) =>
        Events(record, turnId).OfType<FilesChangedEvent>().LastOrDefault()?.Changes ?? [];

    public static IReadOnlyList<VerificationResult> Results(AgentSessionRecord record, string turnId)
        => Collect(record, Events(record, turnId), record.Events.OfType<TurnVerificationEvent>().Where(e => e.TurnId == turnId));

    /// <summary>À la réouverture, répartit les événements une fois, y compris les vérifications tardives.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<VerificationResult>> ResultsByTurn(AgentSessionRecord record)
    {
        var groups = new Dictionary<string, List<AgentEvent>>();
        string? current = null;
        for (int i = 0; i < record.Events.Count; i++)
        {
            var e = record.Events[i];
            if (e is UserPromptEvent prompt) current = KeyAt(prompt, i);
            var key = e switch
            {
                TurnVerificationEvent verified => verified.TurnId,
                ToolCallEvent or ToolResultEvent => current,
                _ => null
            };
            if (key is null) continue;
            if (!groups.TryGetValue(key, out var events)) groups[key] = events = [];
            events.Add(e);
        }
        return groups.ToDictionary(g => g.Key, g => Collect(record, g.Value, g.Value.OfType<TurnVerificationEvent>()));
    }

    private static IReadOnlyList<VerificationResult> Collect(AgentSessionRecord record, IEnumerable<AgentEvent> events,
        IEnumerable<TurnVerificationEvent> verifications)
    {
        var results = verifications.GroupBy(e => e.Result.Id).Select(g => g.Last().Result).ToList();
        var calls = new Dictionary<string, ToolCallEvent>();
        foreach (var e in events)
        {
            if (e is ToolCallEvent call) { calls[call.Id] = call; continue; }
            if (e is not ToolResultEvent tool || !calls.TryGetValue(tool.ToolCallId, out var origin)) continue;
            var command = ReadCommand(origin);
            if (command is null || !IsVerification(command)) continue;
            var status = tool.IsError || tool.ExitCode is not null and not 0 ? VerificationStatus.Failed :
                tool.ExitCode == 0 ? VerificationStatus.Succeeded : VerificationStatus.Unconfirmed;
            results.Add(new("cli:" + tool.ToolCallId, VerificationSource.Cli, "Vérification annoncée par la CLI", record.WorkingDirectory,
                SecretRedactor.Redact(command), record.WorkingDirectory, status, origin.Time)
            { ExitCode = tool.ExitCode, Output = SecretRedactor.Redact(tool.Content), DurationMs = Math.Max(0, (long)(tool.Time - origin.Time).TotalMilliseconds), Partial = true });
        }
        return results.GroupBy(r => r.Id).Select(g => g.Last()).OrderByDescending(r => r.Started).ToList();
    }

    private static string? ReadCommand(ToolCallEvent call)
    {
        if (call.Name is not ("Bash" or "Commande")) return null;
        try
        {
            using var json = JsonDocument.Parse(call.InputJson);
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("command", out var command) &&
                command.ValueKind == JsonValueKind.String ? command.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    public static bool IsVerification(string command) => command.Length <= 8000 && command.IndexOfAny([';', '&', '|', '\n', '\r', '`', '$', '>', '<']) < 0 && VerificationCommand().IsMatch(command.Trim());
    [GeneratedRegex(@"^(?:dotnet\s+(?:build|test)|cargo\s+(?:build|check|test)|go\s+(?:build|test)|(?:npm|pnpm|bun)\s+(?:run\s+)?(?:build|test|lint|check)|yarn\s+(?:build|test|lint|check)|(?:\./)?gradlew(?:\.bat)?\s+(?:build|test|check)|gradle\s+(?:build|test|check)|pytest|python(?:3)?\s+-m\s+pytest|cmake\s+--build)(?:\s|$)", RegexOptions.IgnoreCase)]
    private static partial Regex VerificationCommand();
}
