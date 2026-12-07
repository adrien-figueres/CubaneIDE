using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public class TurnActivityTests
{
    [Fact]
    public void ToolsAndSessionInfo_GoToActivity_ResponsesStayInThread()
    {
        Assert.True(TurnActivity.BelongsToActivity(new ToolCallEvent("1", "Read", "a.cs", "{}")));
        Assert.True(TurnActivity.BelongsToActivity(new ToolResultEvent("1", "ok", false)));
        Assert.True(TurnActivity.BelongsToActivity(new SessionStartedEvent("s", null, null, null, null)));
        Assert.False(TurnActivity.BelongsToActivity(new AssistantTextEvent("réponse")));
        Assert.False(TurnActivity.BelongsToActivity(new AgentErrorEvent("erreur")));
        Assert.False(TurnActivity.BelongsToActivity(new AgentNoticeEvent("info")));
    }

    [Fact]
    public void FinalState_FromClosingEvents()
    {
        Assert.Equal(TurnActivityState.Completed, TurnActivity.FinalState(new TurnCompletedEvent(false, null, null, 1000, 1, [], null)));
        Assert.Equal(TurnActivityState.Failed, TurnActivity.FinalState(new TurnCompletedEvent(true, null, null, 1000, 1, [], null)));
        Assert.Equal(TurnActivityState.Failed, TurnActivity.FinalState(new AgentErrorEvent("x")));
        Assert.Equal(TurnActivityState.Interrupted, TurnActivity.FinalState(new AgentNoticeEvent("Tour interrompu à votre demande.")));
        Assert.Null(TurnActivity.FinalState(new AssistantTextEvent("x")));
    }

    [Fact]
    public void Headers_AndDurations_AreFrench()
    {
        Assert.Equal("En réflexion… 12 s", TurnActivity.Header(TurnActivityState.Running, TimeSpan.FromSeconds(12.7)));
        Assert.Equal("Temps d'activité : 9,9 s", TurnActivity.Header(TurnActivityState.Completed, TimeSpan.FromMilliseconds(9900)));
        Assert.Equal("Interrompu après 1 min 05 s", TurnActivity.Header(TurnActivityState.Interrupted, TimeSpan.FromSeconds(65)));
        Assert.Equal("Échec après 42 s", TurnActivity.Header(TurnActivityState.Failed, TimeSpan.FromSeconds(42)));
        Assert.Equal("2 h 03 min", TurnActivity.FormatDuration(TimeSpan.FromMinutes(123)));
        Assert.Equal("", TurnActivity.CountText(0));
        Assert.Equal("3 actions", TurnActivity.CountText(3));
    }

    [Fact]
    public void EmptyActivity_WaitsForCliWhileRunning()
    {
        Assert.Equal(TurnActivity.WaitingForCli, TurnActivity.EmptyText(running: true));
        Assert.Equal(TurnActivity.NoDetails, TurnActivity.EmptyText(running: false));
    }

    [Fact]
    public void SilenceNotice_NamesProviderAndDelay()
    {
        var notice = TurnActivity.SilenceNotice("Claude Code", TimeSpan.FromSeconds(60));
        Assert.StartsWith("Claude Code n'a encore rien renvoyé après 1 min 00 s.", notice);
        Assert.Contains("Arrêter", notice);
    }

    [Fact]
    public void InterruptedNotice_AppendsStandardErrorTail_AndStaysInterrupted()
    {
        Assert.Equal("Tour interrompu à votre demande.", TurnActivity.InterruptedNotice(null));
        Assert.Equal("Tour interrompu à votre demande.", TurnActivity.InterruptedNotice("  \r\n "));

        var stderr = string.Join("\r\n", Enumerable.Range(1, 20).Select(i => $"ligne {i}")) + "\r\n\r\n";
        var notice = TurnActivity.InterruptedNotice(stderr, maxLines: 3);
        Assert.Equal("Tour interrompu à votre demande.\nDernières lignes de la sortie d'erreur de la CLI :\nligne 18\nligne 19\nligne 20", notice);
        Assert.Equal(TurnActivityState.Interrupted, TurnActivity.FinalState(new AgentNoticeEvent(notice)));
    }
}
