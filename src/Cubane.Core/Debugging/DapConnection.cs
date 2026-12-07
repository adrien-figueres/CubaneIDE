using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;

namespace Cubane.Core.Debugging;

/// <summary>Transport DAP sur flux, distinct de JSON-RPC malgré le même cadrage Content-Length.</summary>
public sealed class DapConnection(Stream input, Stream output) : IAsyncDisposable
{
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private Task? _reader; private int _seq;
    public bool IsClosed { get; private set; }
    public event Action<string, JsonNode?>? EventReceived;
    public event Action<Exception?>? Closed;
    public void Start() => _reader ??= ReadAsync();
    public async Task<JsonNode?> RequestAsync(string command, JsonObject? arguments = null, CancellationToken ct = default)
    {
        var seq = Interlocked.Increment(ref _seq);
        var completion = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (IsClosed) throw new IOException("L’adaptateur de débogage est arrêté.");
        _pending[seq] = completion;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(45));
        using var registration = timeout.Token.Register(() => { if (_pending.TryRemove(seq, out var item)) item.TrySetCanceled(timeout.Token); });
        try
        {
            await WriteAsync(new() { ["seq"] = seq, ["type"] = "request", ["command"] = command, ["arguments"] = arguments }, timeout.Token);
            return await completion.Task;
        }
        finally { _pending.TryRemove(seq, out _); }
    }
    private async Task WriteAsync(JsonObject message, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
        await _write.WaitAsync(ct);
        try { await output.WriteAsync(Encoding.ASCII.GetBytes($"Content-Length: {bytes.Length}\r\n\r\n"), ct); await output.WriteAsync(bytes, ct); await output.FlushAsync(ct); }
        finally { _write.Release(); }
    }
    private async Task ReadAsync()
    {
        Exception? error = null;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var header = new StringBuilder(); var one = new byte[1];
                while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
                {
                    if (await input.ReadAsync(one, _cts.Token) == 0) throw new EndOfStreamException();
                    header.Append((char)one[0]); if (header.Length > 8192) throw new IOException("En-tête DAP trop volumineux.");
                }
                var length = header.ToString().Split("\r\n").FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))?[15..].Trim();
                if (!int.TryParse(length, out var size) || size <= 0 || size > 8 * 1024 * 1024) throw new IOException("Taille de message DAP invalide.");
                var bytes = new byte[size]; await input.ReadExactlyAsync(bytes, _cts.Token);
                var message = JsonNode.Parse(bytes) as JsonObject ?? throw new IOException("Message DAP invalide.");
                switch (message["type"]?.GetValue<string>())
                {
                    case "response":
                        if (_pending.TryRemove(message["request_seq"]?.GetValue<int>() ?? -1, out var pending))
                        {
                            if (message["success"]?.GetValue<bool>() != true) pending.TrySetException(new IOException(message["message"]?.GetValue<string>() ?? "Requête DAP refusée."));
                            else pending.TrySetResult(message["body"]?.DeepClone());
                        }
                        break;
                    case "event": EventReceived?.Invoke(message["event"]?.GetValue<string>() ?? "", message["body"]?.DeepClone()); break;
                    case "request":
                        // Pas de lancement de terminal ni d'exécution de requête inverse implicite.
                        await WriteAsync(new() { ["seq"] = Interlocked.Increment(ref _seq), ["type"] = "response", ["request_seq"] = message["seq"]?.GetValue<int>(),
                            ["command"] = message["command"]?.DeepClone(), ["success"] = false, ["message"] = "Requête inverse non prise en charge par Cubane (utilisez une console interne)." }, _cts.Token);
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or System.Text.Json.JsonException or InvalidOperationException)
        { if (ex is not OperationCanceledException) error = ex; }
        finally
        {
            IsClosed = true;
            foreach (var (_, pending) in _pending) pending.TrySetException(new IOException("Connexion de débogage fermée.", error));
            _pending.Clear(); Closed?.Invoke(error);
        }
    }
    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        input.Dispose(); output.Dispose();
        if (_reader is not null) try { await _reader; } catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
        _cts.Dispose();
    }
}
