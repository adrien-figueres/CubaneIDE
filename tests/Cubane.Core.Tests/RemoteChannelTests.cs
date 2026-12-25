using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public sealed class RemoteChannelTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly string _profile = Directory.CreateTempSubdirectory("cubane-channel-").FullName;
    private readonly string _conversation = Guid.NewGuid().ToString("N");
    private readonly Clock _clock = new();
    public void Dispose() => Directory.Delete(_profile, recursive: true);

    [Fact]
    public async Task DeliversEachMessageOnceAndReportsWhatHappened()
    {
        using var host = new RemoteHost(_profile, _clock);
        var client = new RemoteClient(_profile, _clock);
        Assert.Null(client.ReadState());

        var id = await client.SubmitAsync(_conversation, "  Continue  ", confirmed: true);
        var message = Assert.Single(host.Take());
        Assert.Equal((id, _conversation, "Continue", true), (message.Id, message.ConversationId, message.Text, message.Confirmed));
        Assert.Empty(host.Take());

        await host.PublishAsync([]);
        Assert.Empty(client.ReadState()!.Running);
        host.Acknowledge(new(id, RemoteReceipt.Sent));
        await host.PublishAsync([new(_conversation, 1)]);
        var state = client.ReadState()!;
        Assert.Equal(new RemoteRunning(_conversation, 1), Assert.Single(state.Running));
        Assert.Equal(new RemoteReceipt(id, RemoteReceipt.Sent), Assert.Single(state.Receipts));
    }

    [Fact]
    public async Task StateDisappearsWhenCubaneClosesOrStopsPublishing()
    {
        var client = new RemoteClient(_profile, _clock);
        using (var host = new RemoteHost(_profile, _clock))
        {
            await host.PublishAsync([]);
            Assert.NotNull(client.ReadState());
            _clock.Now += RemoteChannel.StateLifetime;
            Assert.Null(client.ReadState());
            await host.PublishAsync([]);
            Assert.NotNull(client.ReadState());
        }
        Assert.Null(client.ReadState());
    }

    [Fact]
    public async Task ExpiredMessageIsRefusedInsteadOfStartingLater()
    {
        var client = new RemoteClient(_profile, _clock);
        var id = await client.SubmitAsync(_conversation, "Trop tard", confirmed: false);
        _clock.Now += RemoteChannel.MessageLifetime + TimeSpan.FromSeconds(1);
        using var host = new RemoteHost(_profile, _clock);
        Assert.Empty(host.Take());
        await host.PublishAsync([]);
        var receipt = Assert.Single(client.ReadState()!.Receipts);
        Assert.Equal((id, RemoteReceipt.Refused), (receipt.Id, receipt.State));
    }

    [Fact]
    public async Task OnlyOneInstanceServesAProfile()
    {
        var client = new RemoteClient(_profile, _clock);
        using var second = new RemoteHost(_profile, _clock);
        using (var first = new RemoteHost(_profile, _clock))
        {
            await first.PublishAsync([]);
            await client.SubmitAsync(_conversation, "Message", confirmed: false);
            Assert.Empty(second.Take());
            Assert.Single(first.Take());
        }
        await client.SubmitAsync(_conversation, "Suite", confirmed: false);
        Assert.Single(second.Take());
    }

    [Fact]
    public async Task RejectsInvalidMessagesAndIgnoresUnreadableFiles()
    {
        var client = new RemoteClient(_profile, _clock);
        await Assert.ThrowsAsync<ArgumentException>(() => client.SubmitAsync("../settings", "Texte", false));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SubmitAsync(_conversation, "  ", false));
        await Assert.ThrowsAsync<ArgumentException>(() => client.SubmitAsync(_conversation, new string('a', RemoteChannel.MaxTextLength + 1), false));
        var inbox = Directory.CreateDirectory(Path.Combine(_profile, "agents", "remote", "inbox")).FullName;
        await File.WriteAllTextAsync(Path.Combine(inbox, Guid.NewGuid().ToString("N") + ".json"), "{");
        using var host = new RemoteHost(_profile, _clock);
        Assert.Empty(host.Take());
        Assert.Empty(Directory.EnumerateFiles(inbox));
    }
}
