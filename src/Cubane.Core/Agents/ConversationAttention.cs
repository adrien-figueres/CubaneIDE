using System.Text.Json;
using Cubane.Core.Files;

namespace Cubane.Core.Agents;

/// <summary>Local reading receipts; no conversation content is duplicated.</summary>
public sealed class ConversationAttention
{
    /// <summary>Only the latest request can determine the current outcome.</summary>
    public static ConversationOutcome? LatestOutcome(AgentSessionRecord record)
    {
        var tracker = new OutcomeTracker();
        for (int i = record.Events.FindLastIndex(e => e is UserPromptEvent) + 1; i < record.Events.Count; i++)
            switch (record.Events[i])
            {
                case TurnCompletedEvent done: tracker.Complete(done.Time, done.IsError); break;
                case AgentErrorEvent error: tracker.Error(error.Time); break;
                case AssistantTextEvent response: tracker.Response(response.Time); break;
            }
        return tracker.Latest;
    }

    internal struct OutcomeTracker
    {
        public ConversationOutcome? Latest { get; private set; }
        public void Reset() => Latest = null;
        public void Complete(DateTimeOffset time, bool error) => Latest = new(time, error, true);
        public void Error(DateTimeOffset time)
        {
            if (Latest?.IsConfirmed != true) Latest = new(time, true, false);
        }
        public void Response(DateTimeOffset time)
        {
            if (Latest is null or { IsConfirmed: false, IsError: false }) Latest = new(time, false, false);
        }
    }

    public Dictionary<string, DateTimeOffset> ReadThrough { get; set; } = [];
    public int ReminderMinutes { get; set; } = 60;
    public DateTimeOffset? LastReminder { get; set; }

    public bool IsUnread(string id, DateTimeOffset completed) =>
        !ReadThrough.TryGetValue(id, out var read) || completed > read;

    public void MarkRead(string id, DateTimeOffset completed)
    {
        if (!ReadThrough.TryGetValue(id, out var read) || completed > read)
            ReadThrough[id] = completed;
    }

    public bool ReminderDue(IEnumerable<DateTimeOffset> unread, DateTimeOffset now)
    {
        if (ReminderMinutes <= 0) return false;
        var dates = unread.ToArray();
        if (dates.Length == 0) return false;
        var since = dates.Min();
        if (LastReminder is { } last && last > since) since = last;
        return now - since >= TimeSpan.FromMinutes(Math.Clamp(ReminderMinutes, 1, 10080));
    }

    public static ConversationAttention Load(string path)
    {
        try
        {
            var state = JsonSerializer.Deserialize<ConversationAttention>(File.ReadAllText(path)) ?? new();
            state.ReadThrough ??= [];
            return state;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    private string? _lastSaved;
    public async Task SaveAsync(string path)
    {
        var json = JsonSerializer.Serialize(this);
        if (json == _lastSaved) return;
        await AtomicFile.WriteAllTextAsync(path, json);
        _lastSaved = json;
    }
}

public sealed record ConversationOutcome(DateTimeOffset Time, bool IsError, bool IsConfirmed)
{
    public bool IsSuccessful => IsConfirmed && !IsError;
}
