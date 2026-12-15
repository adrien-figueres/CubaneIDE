using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cubane.Core.Agents;

/// <summary>Seules données d'historique nécessaires à la jauge et aux accusés de lecture.</summary>
public sealed record ConversationSummary(SessionUsage Usage, ConversationOutcome? Outcome)
{
    public static ConversationSummary From(AgentSessionRecord record) =>
        new(SessionUsage.From(record), ConversationAttention.LatestOutcome(record));

    // Le contrat réduit ignore les textes, les outils, les pièces jointes et les différences.
    private sealed class History
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "Nouvelle session";
        public string ProviderId { get; set; } = "";
        public string WorkingDirectory { get; set; } = "";
        public bool IsStandalone { get; set; }
        public DateTimeOffset Updated { get; set; }
        public List<Event>? Events { get; set; }
    }

    private readonly record struct Event(
        [property: JsonPropertyName("kind")] string? Kind, DateTimeOffset Time, bool IsError,
        TokenUsage? Usage, double? CostUsd, long? ContextSize, long? ContextWindow);

    internal static ConversationSummary? Read(Stream stream)
    {
        var history = JsonSerializer.Deserialize<History>(stream);
        if (history is null || string.IsNullOrEmpty(history.Id)) return null;
        var turns = new List<TurnUsagePoint>();
        var outcome = new ConversationAttention.OutcomeTracker();
        foreach (var e in history.Events ?? [])
        {
            switch (e.Kind)
            {
                case "user": outcome.Reset(); break;
                case "error": outcome.Error(e.Time); break;
                case "text": outcome.Response(e.Time); break;
                case "turn":
                    outcome.Complete(e.Time, e.IsError);
                    turns.Add(new(e.Time, e.Usage ?? TokenUsage.Zero, e.CostUsd, e.ContextSize, e.ContextWindow));
                    break;
            }
        }
        var usage = new SessionUsage(history.Id, history.Title, history.ProviderId, history.WorkingDirectory,
            history.IsStandalone, history.Updated, turns.AsReadOnly());
        return new(usage, outcome.Latest);
    }
}
