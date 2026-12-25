using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Tests;

public class ClaudeSubAgentInboxTests
{
    [Fact]
    public async Task OnlyTheTargetReceivesTheMessageOnce()
    {
        using var delivered = new SemaphoreSlim(0);
        using var inbox = ClaudeSubAgentInbox.Start(() => delivered.Release());
        Assert.NotNull(inbox);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false });
        async Task<string> Hook(string? agent, string name, string? tool = null)
        {
            using var response = await client.PostAsync(inbox.Address, new StringContent(JsonSerializer.Serialize(
                new { agent_id = agent, hook_event_name = name, tool_use_id = tool }), System.Text.Encoding.UTF8, "application/json"));
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync();
        }
        ClaudeCodeStreamParser.Parse("""{"type":"system","subtype":"task_started","task_id":"a","tool_use_id":"first"}""", inbox);
        inbox.Observe(new ToolCallEvent("read", "Read", "", "{}") { ParentToolUseId = "second" });

        // Enchaîner les requêtes sur le même client, y compris juste après une remise.
        for (var i = 0; i < 16; i++)
        {
            var message = new SubAgentInputEvent("first", $"Consigne {i}.", Guid.NewGuid());
            Assert.True(inbox.Enqueue(message));
            Assert.Equal("{}", await Hook(null, "PostToolUse"));
            Assert.Equal("{}", await Hook("b", "PostToolUse", "read"));
            Assert.Contains(message.Text, await Hook("a", "SubagentStop"));
            Assert.Equal("{}", await Hook("a", "SubagentStop"));
            Assert.True(await delivered.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(message with { Sent = true }, Assert.Single(inbox.Drain()));
        }
        var second = new SubAgentInputEvent("second", "Corrige le fichier", Guid.NewGuid());
        Assert.True(inbox.Enqueue(second));
        Assert.Contains(second.Text, await Hook("b", "PostToolUseFailure", "read"));
        Assert.True(await delivered.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(second with { Sent = true }, Assert.Single(inbox.Drain()));

        var pending = new SubAgentInputEvent("first", "Relis le fichier", Guid.NewGuid());
        Assert.True(inbox.Enqueue(pending));
        inbox.Dispose();
        Assert.Equal(pending with { Sent = false }, Assert.Single(inbox.Drain()));
        Assert.False(inbox.Enqueue(pending));
    }
}
