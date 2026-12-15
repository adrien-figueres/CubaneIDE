using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public class ConversationAttentionTests
{
    [Fact]
    public void OnlyConfirmedSuccessMarksAConversationComplete()
    {
        var time = DateTimeOffset.UtcNow;
        Assert.True(new ConversationOutcome(time, false, true).IsSuccessful);
        Assert.False(new ConversationOutcome(time, true, true).IsSuccessful);
        Assert.False(new ConversationOutcome(time, false, false).IsSuccessful);
        Assert.False(new ConversationOutcome(time, true, false).IsSuccessful);
    }

    [Fact]
    public void ANewUnfinishedRequestDoesNotInheritThePreviousSuccess()
    {
        var record = new AgentSessionRecord { Events = [new UserPromptEvent("a"), new TurnCompletedEvent(false, "ok", null, 1, 1, [], null)] };
        Assert.True(ConversationAttention.LatestOutcome(record)!.IsConfirmed);
        record.Events.Add(new UserPromptEvent("b"));
        Assert.Null(ConversationAttention.LatestOutcome(record));
        record.Events.Add(new AgentErrorEvent("Processus interrompu", "unexpected"));
        var outcome = ConversationAttention.LatestOutcome(record)!;
        Assert.True(outcome.IsError);
        Assert.False(outcome.IsConfirmed);
    }

    [Fact]
    public void ReadingOnlyAcknowledgesTheResponseSeen()
    {
        var state = new ConversationAttention();
        var time = DateTimeOffset.UtcNow;
        Assert.True(state.IsUnread("a", time));
        state.MarkRead("a", time);
        state.MarkRead("a", time.AddMinutes(-1));
        Assert.False(state.IsUnread("a", time));
        Assert.True(state.IsUnread("a", time.AddSeconds(1)));
        Assert.True(state.IsUnread("b", time));
    }

    [Fact]
    public void RemindersWaitForIntervalAndDoNotRepeatOnEveryTick()
    {
        var time = DateTimeOffset.UtcNow;
        var state = new ConversationAttention { ReminderMinutes = 90 };
        Assert.False(state.ReminderDue([time], time.AddMinutes(89)));
        Assert.True(state.ReminderDue([time], time.AddMinutes(90)));
        state.LastReminder = time.AddMinutes(90);
        Assert.False(state.ReminderDue([time], time.AddMinutes(91)));
        Assert.True(state.ReminderDue([time], time.AddMinutes(180)));
        Assert.False(state.ReminderDue([], time.AddDays(1)));
        state.ReminderMinutes = 0;
        Assert.False(state.ReminderDue([time], time.AddDays(1)));
    }
}
