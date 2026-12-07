using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Cubane.Core.Lsp;

/// <summary>Erreur renvoyée par le serveur à une requête.</summary>
public sealed class JsonRpcException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>
/// Connexion JSON-RPC 2.0 avec en-têtes <c>Content-Length</c> (transport du Language Server Protocol).
/// Les notifications et requêtes du serveur sont signalées sur le thread de lecture.
/// </summary>
public sealed class JsonRpcConnection : IAsyncDisposable
{
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonNode?>> _pending = new();
    private readonly CancellationTokenSource _cts = new();
    private long _nextId;
    private Task? _readLoop;

    public JsonRpcConnection(Stream input, Stream output)
    {
        _input = input;
        _output = output;
    }

    /// <summary>Notification reçue (méthode, paramètres).</summary>
    public event Action<string, JsonNode?>? NotificationReceived;

    /// <summary>Requête du serveur vers le client : renvoyer le résultat (null par défaut).</summary>
    public Func<string, JsonNode?, JsonNode?>? RequestHandler { get; set; }

    /// <summary>La connexion s'est terminée (fin du flux ou erreur de lecture).</summary>
    public event Action<Exception?>? Closed;

    public bool IsClosed { get; private set; }

    public void Start() => _readLoop ??= Task.Run(ReadLoopAsync);

    public async Task<JsonNode?> RequestAsync(string method, JsonNode? parameters, CancellationToken ct = default)
    {
        if (IsClosed)
            throw new InvalidOperationException("La connexion au serveur de langage est fermée.");
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
        if (parameters is not null)
            message["params"] = parameters;
        await WriteAsync(message).ConfigureAwait(false);

        await using var registration = ct.Register(() =>
        {
            if (_pending.TryRemove(id, out var p))
            {
                p.TrySetCanceled(ct);
                _ = NotifyAsync("$/cancelRequest", new JsonObject { ["id"] = id });
            }
        }).ConfigureAwait(false);
        return await tcs.Task.ConfigureAwait(false);
    }

    public Task NotifyAsync(string method, JsonNode? parameters)
    {
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (parameters is not null)
            message["params"] = parameters;
        return WriteAsync(message);
    }

    private async Task WriteAsync(JsonNode message)
    {
        var body = Encoding.UTF8.GetBytes(message.ToJsonString());
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await _output.WriteAsync(header).ConfigureAwait(false);
            await _output.WriteAsync(body).ConfigureAwait(false);
            await _output.FlushAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            Close(ex);
            throw new InvalidOperationException("La connexion au serveur de langage est fermée.", ex);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        Exception? error = null;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var length = await ReadHeadersAsync().ConfigureAwait(false);
                if (length < 0)
                    break; // fin du flux
                var buffer = new byte[length];
                await _input.ReadExactlyAsync(buffer, _cts.Token).ConfigureAwait(false);
                JsonNode? message;
                try
                {
                    message = JsonNode.Parse(buffer);
                }
                catch (JsonException)
                {
                    continue; // message illisible : ignoré
                }
                if (message is JsonObject obj)
                    Dispatch(obj);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException or InvalidOperationException or FormatException)
        {
            error = ex is OperationCanceledException ? null : ex;
        }
        Close(error);
    }

    /// <summary>Lit les en-têtes ; renvoie la longueur du corps, ou -1 en fin de flux.</summary>
    private async Task<int> ReadHeadersAsync()
    {
        var length = -1;
        var line = new StringBuilder();
        var one = new byte[1];
        var headerBytes = 0;
        while (true)
        {
            var read = await _input.ReadAsync(one, _cts.Token).ConfigureAwait(false);
            if (read == 0)
                return -1;
            if (++headerBytes > 8192)
                throw new IOException("En-têtes JSON-RPC trop volumineux.");
            var c = (char)one[0];
            if (c == '\n')
            {
                var text = line.ToString().TrimEnd('\r');
                line.Clear();
                if (text.Length == 0)
                {
                    if (length >= 0)
                        return length;
                    continue; // ligne vide parasite avant les en-têtes
                }
                var colon = text.IndexOf(':');
                if (colon > 0 && text[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    if (length >= 0 || !int.TryParse(text[(colon + 1)..].Trim(), out var n) || n <= 0 || n > 8 * 1024 * 1024)
                        throw new IOException("Taille de message JSON-RPC invalide (8 Mio au plus).");
                    length = n;
                }
            }
            else
            {
                line.Append(c);
                if (line.Length > 8192)
                    throw new IOException("En-tête JSON-RPC invalide.");
            }
        }
    }

    private void Dispatch(JsonObject message)
    {
        var hasId = message.TryGetPropertyValue("id", out var idNode) && idNode is not null;
        var method = message["method"]?.GetValue<string>();

        if (method is null && hasId)
        {
            // Réponse à l'une de nos requêtes.
            if (idNode is JsonValue v && v.TryGetValue<long>(out var id) && _pending.TryRemove(id, out var tcs))
            {
                try
                {
                    if (message["error"] is JsonObject err)
                        tcs.TrySetException(new JsonRpcException(err["code"]?.GetValue<int>() ?? 0, err["message"]?.GetValue<string>() ?? "erreur"));
                    else
                        tcs.TrySetResult(message["result"]?.DeepClone());
                }
                catch (Exception ex) when (ex is InvalidOperationException or FormatException)
                {
                    // La requête est déjà retirée : ne jamais laisser son attente bloquée sur une réponse mal typée.
                    tcs.TrySetException(new JsonRpcException(-32600, "Réponse JSON-RPC invalide."));
                }
            }
            return;
        }
        if (method is null)
            return;

        var parameters = message["params"]?.DeepClone();
        if (hasId)
        {
            JsonNode? result = null;
            try
            {
                result = RequestHandler?.Invoke(method, parameters);
            }
            catch (Exception)
            {
                result = null;
            }
            var reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = idNode!.DeepClone(), ["result"] = result };
            _ = WriteAsync(reply).ContinueWith(_ => { }, TaskScheduler.Default);
        }
        else
        {
            NotificationReceived?.Invoke(method, parameters);
        }
    }

    private void Close(Exception? error)
    {
        if (IsClosed)
            return;
        IsClosed = true;
        foreach (var (_, tcs) in _pending)
            tcs.TrySetException(new InvalidOperationException("Le serveur de langage s'est arrêté.", error));
        _pending.Clear();
        Closed?.Invoke(error);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        Close(null);
        if (_readLoop is not null)
        {
            try { await _readLoop.ConfigureAwait(false); } catch { /* fermeture */ }
        }
        _cts.Dispose();
    }
}
