using System.Net;
using System.Net.WebSockets;
using Cubane.Core.Agents;
using Cubane.Core.Cloud;

namespace Cubane.Core.Tests;

/// <summary>Vrai connecteur et vrai relais, reliés par un petit serveur WebSocket local.</summary>
public sealed class CloudLinkTests : IAsyncDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("cubane-link-").FullName;
    private readonly string _device = Guid.NewGuid().ToString("N");
    private readonly HttpListener _listener = new();
    private readonly CloudCopies _copies;
    private readonly CloudRelay _relay;
    private readonly AgentHistoryStore _history;
    private volatile bool _allowed = true;
    private string Profile => Path.Combine(_root, "profil");
    private string Server { get; }

    public CloudLinkTests()
    {
        _copies = new(Path.Combine(_root, "copies"));
        _relay = new(_copies, TimeSpan.FromSeconds(5));
        _history = new(AgentHistoryStore.DefaultDirectory(Profile));
        using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            Server = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}";
        }
        _listener.Prefixes.Add(Server + "/");
        _listener.Start();
        _ = AcceptAsync();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var context = await _listener.GetContextAsync();
                if (!_allowed || context.Request.Headers["Authorization"] != "Bearer jeton") { context.Response.StatusCode = 401; context.Response.Close(); continue; }
                var socket = await context.AcceptWebSocketAsync(null);
                _ = _relay.ServeAsync(_device, socket.WebSocket, () => _allowed, default);
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { }
    }

    public ValueTask DisposeAsync()
    {
        _listener.Close();
        Directory.Delete(_root, true);
        return ValueTask.CompletedTask;
    }

    private CloudLink Link(bool copy = false, string token = "jeton") =>
        new(Profile, new(Server, "lea", _device, token, null, copy)) { RetryDelay = _ => TimeSpan.FromMilliseconds(50) };

    private async Task<AgentSessionRecord> AddConversationAsync()
    {
        var record = new AgentSessionRecord
        {
            Title = "Essai", WorkingDirectory = _root, ProviderId = "claude-code",
            Events = [new UserPromptEvent("Bonjour"), new AssistantTextEvent("Salut")]
        };
        await _history.SaveAsync(record);
        return record;
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 200, "Délai dépassé");
            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task Relays_conversations_and_messages_without_keeping_a_copy()
    {
        var record = await AddConversationAsync();
        await Assert.ThrowsAsync<CloudOfflineException>(() => _relay.RequestAsync<ConversationNode[]>(_device, CloudOps.Tree, null, default));
        await using var link = Link();
        link.Start();
        await Until(() => _relay.IsOnline(_device));

        var tree = await _relay.RequestAsync<ConversationNode[]>(_device, CloudOps.Tree, null, default);
        Assert.Contains(tree!, n => n.ConversationId == record.Id);
        var page = await _relay.RequestAsync<CloudPage>(_device, CloudOps.Page, new CloudPageRequest(record.Id, 0, 1), default);
        Assert.Equal((2, "Salut"), (page!.Page.Count, Assert.Single(page.Page.Messages).Text));
        Assert.Null(await _relay.RequestAsync<CloudPage>(_device, CloudOps.Page, new CloudPageRequest("../settings", 0, 1), default));

        var submit = new CloudSubmit(record.Id, "Continue", false);
        await Assert.ThrowsAsync<CloudException>(() => _relay.RequestAsync<string>(_device, CloudOps.Submit, submit, default));
        using var ide = new RemoteHost(Profile);
        await ide.PublishAsync([]);
        var id = await _relay.RequestAsync<string>(_device, CloudOps.Submit, submit, default);
        Assert.Equal((id, "Continue"), Assert.Single(ide.Take()) is var m ? (m.Id, m.Text) : default);
        Assert.NotNull((await _relay.RequestAsync<CloudState>(_device, CloudOps.State, new CloudStateRequest(record.Id), default))!.State);
        Assert.False(_copies.Has(_device));
    }

    [Fact]
    public async Task Copies_only_when_asked_and_deletes_them_when_turned_off()
    {
        var record = await AddConversationAsync();
        await using (var link = Link(copy: true))
        {
            link.Start();
            await Until(() => _copies.Has(_device));
        }
        await Until(() => !_relay.IsOnline(_device));
        Assert.Contains(_copies.ReadTree(_device), n => n.ConversationId == record.Id);
        Assert.Equal("Salut", _copies.Read(_device, record.Id, 0, 1)!.Page.Messages.Single().Text);

        await using var off = Link();
        off.Start();
        await Until(() => !_copies.Has(_device));
    }

    [Fact]
    public async Task Reconnects_after_a_cut_and_stops_once_revoked()
    {
        await using var link = Link();
        link.Start();
        await Until(() => link.State == CloudLinkState.Connected && _relay.IsOnline(_device));
        _relay.Disconnect(_device);
        await Until(() => link.State == CloudLinkState.Connected && _relay.IsOnline(_device));
        _allowed = false;
        _relay.Disconnect(_device);
        await Until(() => link.State == CloudLinkState.Rejected);
        Assert.False(_relay.IsOnline(_device));
    }

    [Theory]
    [InlineData("cubane.exemple.fr", "https://cubane.exemple.fr/")]
    [InlineData(" 192.168.1.20:8765 ", "https://192.168.1.20:8765/")]
    [InlineData("localhost:8765", "http://localhost:8765/")]
    [InlineData("https://a.fr/page?x=1", "https://a.fr/")]
    public void Server_address_is_completed(string text, string expected) => Assert.Equal(expected, CloudClient.ParseServer(text).ToString());

    [Theory]
    [InlineData("http://cubane.exemple.fr")]
    [InlineData("ftp://a.fr")]
    [InlineData("https://nom:secret@a.fr")]
    [InlineData("")]
    public void Unsafe_server_address_is_refused(string text) => Assert.Throws<CloudException>(() => CloudClient.ParseServer(text));

    [Fact]
    public async Task Account_file_is_private()
    {
        var store = new CloudAccountStore(Profile);
        Assert.Null(store.Load());
        var account = new CloudAccount("https://a.fr", "lea", _device, "secret");
        await store.SaveAsync(account);
        Assert.Equal(account, store.Load());
        Assert.DoesNotContain("secret", account.ToString());
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(Profile, "cloud-account.json")));
        store.Delete();
        Assert.Null(store.Load());
    }
}
