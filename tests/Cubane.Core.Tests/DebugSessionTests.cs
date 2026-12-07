using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Cubane.Core.Debugging;

namespace Cubane.Core.Tests;

public class DebugSessionTests
{
    private sealed class Adapter : IAsyncDisposable
    {
        private readonly TcpClient _client, _server;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private int _seq, _launch;
        public readonly List<string> Commands = [];
        public bool ReverseRefused;
        public Stream Stream => _client.GetStream();
        private Adapter(TcpClient client, TcpClient server) { _client = client; _server = server; _loop = ReadAsync(); }
        public static async Task<Adapter> CreateAsync()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
            var client = new TcpClient(); var accept = listener.AcceptTcpClientAsync();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port); var server = await accept; listener.Stop();
            return new(client, server);
        }
        private async Task Send(JsonObject message)
        {
            message["seq"] = ++_seq; var bytes = Encoding.UTF8.GetBytes(message.ToJsonString()); var stream = _server.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {bytes.Length}\r\n\r\n")); await stream.WriteAsync(bytes); await stream.FlushAsync();
        }
        private Task Reply(int seq, string command, JsonObject? body = null) => Send(new() { ["type"] = "response", ["request_seq"] = seq, ["command"] = command, ["success"] = true, ["body"] = body });
        private Task Event(string name, JsonObject? body = null) => Send(new() { ["type"] = "event", ["event"] = name, ["body"] = body });
        private async Task ReadAsync()
        {
            try
            {
                var stream = _server.GetStream();
                while (!_cts.IsCancellationRequested)
                {
                    var header = new StringBuilder(); var one = new byte[1];
                    while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) { if (await stream.ReadAsync(one, _cts.Token) == 0) return; header.Append((char)one[0]); }
                    var length = int.Parse(header.ToString().Split("\r\n")[0][15..]); var bytes = new byte[length]; await stream.ReadExactlyAsync(bytes, _cts.Token);
                    var message = JsonNode.Parse(bytes)!;
                    if (message["type"]!.GetValue<string>() == "response") { ReverseRefused = message["success"]!.GetValue<bool>() == false; continue; }
                    var seq = message["seq"]!.GetValue<int>(); var command = message["command"]!.GetValue<string>(); Commands.Add(command);
                    switch (command)
                    {
                        case "initialize": await Reply(seq, command, new() { ["supportsConfigurationDoneRequest"] = true }); break;
                        case "launch": _launch = seq; await Send(new() { ["type"] = "request", ["command"] = "runInTerminal", ["arguments"] = new JsonObject() }); await Event("initialized"); break;
                        case "setBreakpoints": await Reply(seq, command, new() { ["breakpoints"] = new JsonArray(new JsonObject { ["verified"] = false, ["line"] = 3, ["message"] = "Source non chargée" }) }); break;
                        case "configurationDone": await Reply(seq, command); await Reply(_launch, "launch"); await Event("stopped", new() { ["reason"] = "breakpoint", ["threadId"] = 1 }); break;
                        case "threads": await Reply(seq, command, new() { ["threads"] = new JsonArray(new JsonObject { ["id"] = 1, ["name"] = "Principal" }) }); break;
                        case "stackTrace": await Reply(seq, command, new() { ["stackFrames"] = new JsonArray(new JsonObject { ["id"] = 7, ["name"] = "main", ["line"] = 3, ["column"] = 1, ["source"] = new JsonObject { ["path"] = "/tmp/a.py" } }) }); break;
                        case "scopes": await Reply(seq, command, new() { ["scopes"] = new JsonArray(new JsonObject { ["name"] = "Local", ["variablesReference"] = 10 }) }); break;
                        case "variables": await Reply(seq, command, new() { ["variables"] = new JsonArray(new JsonObject { ["name"] = "réponse", ["value"] = "42", ["type"] = "int", ["variablesReference"] = 0 }) }); break;
                        case "next": await Reply(seq, command); await Event("stopped", new() { ["reason"] = "step", ["threadId"] = 1 }); break;
                        case "continue": await Reply(seq, command); await Event("continued"); await Event("terminated"); break;
                        case "disconnect": await Reply(seq, command); return;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
        }
        public async ValueTask DisposeAsync() { _cts.Cancel(); _client.Dispose(); _server.Dispose(); await _loop; _cts.Dispose(); }
    }
    [Fact]
    public async Task DapHandshakeHonorsConfigurationOrderingAndKeepsFastStopEvents()
    {
        await using var adapter = await Adapter.CreateAsync(); await using var session = new DebugSession();
        var breakpoint = new TaskCompletionSource<DebugBreakpoint>(TaskCreationOptions.RunContinuationsAsynchronously); session.BreakpointChanged += b => breakpoint.TrySetResult(b);
        await session.ConnectAsync(adapter.Stream, adapter.Stream, new("Faux", "faux", [], "launch", new()), Path.GetTempPath(), [new("/tmp/a.py", 3)]);
        await WaitUntil(() => session.IsStopped);
        Assert.True(adapter.ReverseRefused); Assert.False((await breakpoint.Task).Verified);
        Assert.True(adapter.Commands.IndexOf("launch") < adapter.Commands.IndexOf("setBreakpoints"));
        Assert.True(adapter.Commands.IndexOf("setBreakpoints") < adapter.Commands.IndexOf("configurationDone"));
        Assert.Single(await session.ThreadsAsync()); var frame = Assert.Single(await session.StackAsync(1));
        var scope = Assert.Single(await session.ScopesAsync(frame.Id)); Assert.Equal("42", Assert.Single(await session.VariablesAsync(scope.Reference)).Value);
        await session.ExecuteAsync("next", 1); await WaitUntil(() => session.IsStopped);
        await session.ExecuteAsync("continue", 1); await WaitUntil(() => session.IsTerminated); Assert.False(session.IsStopped);
    }
    [Fact]
    public async Task PendingRequestCanBeCancelledWithoutHangingTheConnection()
    {
        await using var adapter = await Adapter.CreateAsync(); await using var connection = new DapConnection(adapter.Stream, adapter.Stream); connection.Start();
        using var cancel = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.RequestAsync("never", new(), cancel.Token));
        Assert.NotNull(await connection.RequestAsync("initialize", new()));
    }
    private static async Task WaitUntil(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)); while (!condition()) await Task.Delay(10, timeout.Token);
    }
}
