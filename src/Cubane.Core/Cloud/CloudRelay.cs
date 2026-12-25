using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;

namespace Cubane.Core.Cloud;

/// <summary>Le PC n'est pas connecté, ou n'a pas répondu à temps.</summary>
public sealed class CloudOfflineException(string message) : Exception(message);

/// <summary>Côté serveur : connexions ouvertes par les PC et demandes qui leur sont transmises.</summary>
public sealed class CloudRelay(CloudCopies copies, TimeSpan? timeout = null)
{
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<string, Connection> _connections = new();

    /// <summary>Reçoit la consommation déclarée par un PC.</summary>
    public Func<string, Dictionary<string, CloudUsageDay>, Task>? UsageReceived { get; set; }

    /// <summary>Envoie une trame sans attendre de réponse ; sans effet si le PC est absent.</summary>
    public async Task NotifyAsync(string deviceId, CloudFrame frame)
    {
        if (!_connections.TryGetValue(deviceId, out var connection)) return;
        try { await connection.Socket.SendAsync(frame, connection.Life.Token).ConfigureAwait(false); }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException) { /* renvoyée à la reconnexion */ }
    }

    private sealed class Connection(CloudSocket socket, CancellationTokenSource life)
    {
        public CloudSocket Socket { get; } = socket;
        public CancellationTokenSource Life { get; } = life;
        public ConcurrentDictionary<string, TaskCompletionSource<CloudFrame>> Pending { get; } = new();
    }

    public bool IsOnline(string deviceId) => _connections.ContainsKey(deviceId);

    public void Disconnect(string deviceId)
    {
        if (_connections.TryRemove(deviceId, out var connection)) Close(connection);
    }

    private static void Close(Connection connection)
    {
        try { connection.Life.Cancel(); } catch (ObjectDisposedException) { /* déjà terminée */ }
    }

    /// <summary>Sert la connexion d'un PC jusqu'à sa fermeture. Une nouvelle connexion du même appareil remplace l'ancienne.</summary>
    /// <param name="stillAllowed">Relu une fois la connexion enregistrée : une révocation simultanée ne doit pas la laisser ouverte.</param>
    public async Task ServeAsync(string deviceId, WebSocket webSocket, Func<bool> stillAllowed, CancellationToken ct)
    {
        using var life = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var socket = new CloudSocket(webSocket);
        var connection = new Connection(socket, life);
        _connections.AddOrUpdate(deviceId, connection, (_, old) => { Close(old); return connection; });
        var copying = false;
        try
        {
            while (stillAllowed() && await socket.ReceiveAsync(life.Token).ConfigureAwait(false) is { } frame)
            {
                switch (frame.Kind)
                {
                    case CloudFrame.Response or CloudFrame.Failure:
                        if (frame.Id is not null && connection.Pending.TryRemove(frame.Id, out var pending)) pending.TrySetResult(frame);
                        break;
                    case CloudFrame.Usage when UsageReceived is { } received:
                        await received(deviceId, frame.Read<Dictionary<string, CloudUsageDay>>()).ConfigureAwait(false);
                        break;
                    case CloudFrame.CopyOn:
                        copying = true;
                        await socket.SendAsync(new(CloudFrame.CopyKnown, Body: CloudFrame.ToBody(copies.Known(deviceId))), life.Token).ConfigureAwait(false);
                        break;
                    case CloudFrame.CopyOff:
                        copying = false;
                        copies.Delete(deviceId);
                        break;
                    case CloudFrame.CopyTree when copying && frame.Body is { } tree:
                        await copies.SaveTreeAsync(deviceId, tree).ConfigureAwait(false);
                        break;
                    case CloudFrame.CopyPage when copying:
                        await copies.SaveAsync(deviceId, frame.Read<CloudCopy>()).ConfigureAwait(false);
                        break;
                    case CloudFrame.CopyDrop when copying:
                        copies.Drop(deviceId, frame.Read<string>());
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or JsonException or InvalidDataException or ObjectDisposedException)
        { /* le PC se reconnectera */ }
        finally
        {
            _connections.TryRemove(new(deviceId, connection));
            life.Cancel();
            foreach (var pending in connection.Pending.Values) pending.TrySetException(new CloudOfflineException("Le PC s'est déconnecté."));
        }
    }

    /// <exception cref="CloudOfflineException">PC absent ou muet.</exception>
    /// <exception cref="CloudException">Demande refusée par le PC.</exception>
    public async Task<T?> RequestAsync<T>(string deviceId, string op, object? body, CancellationToken ct)
    {
        if (!_connections.TryGetValue(deviceId, out var connection)) throw new CloudOfflineException("Cubane n'est pas connecté sur ce PC.");
        var id = Guid.NewGuid().ToString("N");
        var pending = new TaskCompletionSource<CloudFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.Pending[id] = pending;
        try
        {
            // Le jeton de la page ne sert pas à l'envoi : l'annuler en cours de route fermerait la connexion du PC.
            await connection.Socket.SendAsync(new(CloudFrame.Request, id, op, CloudFrame.ToBody(body)), connection.Life.Token).ConfigureAwait(false);
            var answer = await pending.Task.WaitAsync(_timeout, ct).ConfigureAwait(false);
            if (answer.Kind == CloudFrame.Failure) throw new CloudException(answer.Read<string>());
            return answer.Body is { } value ? value.Deserialize<T>() : default;
        }
        catch (Exception ex) when (ex is TimeoutException or WebSocketException or ObjectDisposedException or JsonException ||
                                   ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new CloudOfflineException("Cubane ne répond pas sur ce PC.");
        }
        finally { connection.Pending.TryRemove(id, out _); }
    }
}
