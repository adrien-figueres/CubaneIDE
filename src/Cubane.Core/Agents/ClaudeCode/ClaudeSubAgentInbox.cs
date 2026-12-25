using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Cubane.Core.Agents.ClaudeCode;

/// <summary>Une adresse aléatoire sur la boucle locale, valable uniquement pour le processus du tour.</summary>
internal sealed class ClaudeSubAgentInbox : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _agents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _tools = new(StringComparer.Ordinal);
    private readonly List<SubAgentInputEvent> _waiting = [];
    private readonly Queue<SubAgentInputEvent> _finished = new();
    private readonly Action _changed;
    private bool _closed;
    internal string Settings { get; }
    internal string Address { get; }

    internal static ClaudeSubAgentInbox? Start(Action changed)
    {
        try { return HttpListener.IsSupported ? new(changed) : null; }
        catch (Exception e) when (e is HttpListenerException or SocketException or PlatformNotSupportedException) { return null; }
    }

    private ClaudeSubAgentInbox(Action changed)
    {
        _changed = changed;
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}/{Guid.NewGuid():N}/";
        probe.Stop();
        _listener.Prefixes.Add(Address);
        try { _listener.Start(); }
        catch { _listener.Close(); throw; }
        var handlers = new[] { new { hooks = new[] { new { type = "http", url = Address, timeout = 5 } } } };
        Settings = JsonSerializer.Serialize(new { hooks = new { PostToolUse = handlers, PostToolUseFailure = handlers, SubagentStop = handlers } });
        _ = ListenAsync();
    }

    internal void Identify(string callId, string agentId)
    {
        lock (_gate) _agents.TryAdd(agentId, callId);
    }

    internal void Observe(AgentEvent e)
    {
        lock (_gate)
        {
            if (e is ToolCallEvent { ParentToolUseId: { Length: > 0 } owner, Id.Length: > 0 } tool)
                _tools.TryAdd(tool.Id, owner);
            if (e is SubAgentRunEvent { State: not AgentWorkState.Running } run)
                FinishWaiting(run.CallId);
            if (e is ToolResultEvent { ParentToolUseId: null, IsSubAgentLaunch: false } result)
                FinishWaiting(result.ToolCallId);
        }
    }

    internal bool Enqueue(SubAgentInputEvent message)
    {
        lock (_gate)
        {
            if (_closed) return false;
            _waiting.Add(message);
            return true;
        }
    }

    internal SubAgentInputEvent[] Drain()
    {
        lock (_gate)
        {
            var events = _finished.ToArray();
            _finished.Clear();
            return events;
        }
    }

    private async Task ListenAsync()
    {
        try
        {
            while (_listener.IsListening)
                _ = RespondAsync(await _listener.GetContextAsync().ConfigureAwait(false));
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
    }

    private async Task RespondAsync(HttpListenerContext context)
    {
        var response = context.Response;
        SubAgentInputEvent[] batch = [];
        var sent = false;
        try
        {
            var request = context.Request;
            if (request.HttpMethod != "POST" || request.Url?.AbsoluteUri != Address ||
                request.ContentLength64 is < 1 or > 16_777_216)
            {
                response.StatusCode = 400;
                return;
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var doc = await JsonDocument.ParseAsync(request.InputStream, cancellationToken: timeout.Token).ConfigureAwait(false);
            var root = doc.RootElement;
            var name = AgentWork.Str(root, "hook_event_name");
            if (name is "PostToolUse" or "PostToolUseFailure" or "SubagentStop" &&
                AgentWork.Str(root, "agent_id") is { Length: > 0 } agent)
            {
                lock (_gate)
                {
                    if (name != "SubagentStop" && AgentWork.Str(root, "tool_use_id") is { } tool &&
                        _tools.TryGetValue(tool, out var owner))
                        _agents.TryAdd(agent, owner);
                    if (!_closed && _agents.TryGetValue(agent, out var id))
                    {
                        batch = _waiting.Where(m => m.ParentToolUseId == id).ToArray();
                        _waiting.RemoveAll(m => m.ParentToolUseId == id);
                    }
                }
            }
            var body = batch.Length == 0 ? "{}"u8.ToArray() : JsonSerializer.SerializeToUtf8Bytes(new
            {
                hookSpecificOutput = new
                {
                    hookEventName = name,
                    additionalContext = string.Join("\n\n", batch.Select(m => "Message de l’utilisateur dans Cubane :\n" + m.Text))
                }
            });
            response.ContentType = "application/json";
            response.ContentLength64 = body.Length;
            await response.OutputStream.WriteAsync(body, timeout.Token).ConfigureAwait(false);
            sent = true;
        }
        catch (Exception e) when (e is IOException or HttpListenerException or JsonException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            // Sous Linux, un Dispose après Close peut interrompre la requête suivante
            // sur la même connexion HTTP. Fermer une seule fois, même en cas d'erreur.
            try { response.Close(); }
            catch (Exception e) when (e is IOException or HttpListenerException or ObjectDisposedException) { sent = false; }

            if (batch.Length > 0)
            {
                lock (_gate)
                    foreach (var m in batch) _finished.Enqueue(m with { Sent = sent });
                _changed();
            }
        }
    }

    private void FinishWaiting(string? id)
    {
        foreach (var m in _waiting.Where(m => id is null || m.ParentToolUseId == id))
            _finished.Enqueue(m with { Sent = false });
        _waiting.RemoveAll(m => id is null || m.ParentToolUseId == id);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed) return;
            _closed = true;
            FinishWaiting(null);
        }
        _listener.Close();
    }
}
