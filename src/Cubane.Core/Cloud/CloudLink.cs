using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Cubane.Core.Agents;

namespace Cubane.Core.Cloud;

public enum CloudLinkState
{
    Connecting, Connected, Unreachable,
    /// <summary>Appareil révoqué ou compte suspendu : il faut se reconnecter.</summary>
    Rejected,
    /// <summary>Une autre fenêtre de Cubane tient déjà la connexion pour ce profil.</summary>
    OtherWindow
}

/// <summary>
/// Côté PC : tient une connexion sortante vers CubaneCloud et répond à ses demandes depuis le profil local. Les messages
/// reçus passent par <see cref="RemoteClient"/> : c'est l'IDE qui les accepte et lance les agents (ADR 0034 et 0036).
/// </summary>
public sealed class CloudLink(string profile, CloudAccount account, CloudQuotaBook? quota = null) : IAsyncDisposable
{
    private static readonly TimeSpan CopyInterval = TimeSpan.FromSeconds(5);
    private readonly ConversationReader _reader = new(profile);
    private readonly RemoteClient _client = new(profile);
    private readonly CancellationTokenSource _stop = new();
    private Task? _running;

    public CloudLinkState State { get; private set; } = CloudLinkState.Connecting;
    /// <summary>Déclenché hors du fil d'interface.</summary>
    public event Action<CloudLinkState>? StateChanged;

    /// <summary>Délai avant un nouvel essai ; réduit dans les tests.</summary>
    internal Func<int, TimeSpan> RetryDelay { get; init; } = attempt => TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, Math.Min(attempt, 6))));

    public void Start() => _running ??= Task.Run(() => RunAsync(_stop.Token));

    private void Set(CloudLinkState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(state);
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var attempt = 0;
        try
        {
            using var lease = await AcquireAsync(ct).ConfigureAwait(false);
            while (true)
            {
                using var socket = new ClientWebSocket();
                try
                {
                    await ConnectAsync(socket, ct).ConfigureAwait(false);
                    attempt = 0;
                    Set(CloudLinkState.Connected);
                    await ServeAsync(socket, ct).ConfigureAwait(false);
                }
                catch (WebSocketException) when (socket.HttpStatusCode == HttpStatusCode.Unauthorized)
                {
                    Set(CloudLinkState.Rejected);
                    return;
                }
                catch (Exception ex) when (ex is WebSocketException or JsonException or IOException or InvalidDataException or UnauthorizedAccessException ||
                                           ex is OperationCanceledException && !ct.IsCancellationRequested) { }
                Set(CloudLinkState.Unreachable);
                await Task.Delay(RetryDelay(attempt++), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    /// <summary>Deux fenêtres sur le même profil se couperaient la connexion l'une à l'autre.</summary>
    private async Task<FileStream> AcquireAsync(CancellationToken ct)
    {
        while (true)
        {
            try
            {
                Directory.CreateDirectory(RemoteChannel.Root(profile));
                return new FileStream(Path.Combine(RemoteChannel.Root(profile), "cloud.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Set(CloudLinkState.OtherWindow); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        }
    }

    private async Task ConnectAsync(ClientWebSocket socket, CancellationToken ct)
    {
        socket.Options.SetRequestHeader("Authorization", "Bearer " + account.Token);
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(20);
        socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, errors) => CloudClient.Trusts(certificate, errors, account.Fingerprint);
        var server = CloudClient.ParseServer(account.Server);
        var address = new UriBuilder(server) { Scheme = server.Scheme == "https" ? "wss" : "ws", Path = "/api/link" }.Uri;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        await socket.ConnectAsync(address, limit.Token).ConfigureAwait(false);
    }

    private async Task ServeAsync(ClientWebSocket webSocket, CancellationToken ct)
    {
        using var life = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var socket = new CloudSocket(webSocket);
        // Sans copie, le serveur efface celles qu'il aurait gardées d'un réglage précédent.
        await socket.SendAsync(new(account.CopyConversations ? CloudFrame.CopyOn : CloudFrame.CopyOff), life.Token).ConfigureAwait(false);
        Task copying = Task.CompletedTask;
        using var recorded = new SemaphoreSlim(1, 1); // un premier relevé part dès la connexion
        void OnRecorded()
        {
            try { recorded.Release(); }
            catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException) { /* envoi déjà prévu, ou connexion fermée */ }
        }
        if (quota is not null) quota.Recorded += OnRecorded;
        var reporting = quota is null ? Task.CompletedTask : ReportAsync(socket, quota, recorded, life.Token);
        try
        {
            while (await socket.ReceiveAsync(life.Token).ConfigureAwait(false) is { } frame)
            {
                if (frame.Kind == CloudFrame.Request) await AnswerAsync(socket, frame, life.Token).ConfigureAwait(false);
                else if (frame.Kind == CloudFrame.Quota) quota?.SetQuota(frame.Read<CloudQuota>());
                else if (frame.Kind == CloudFrame.CopyKnown && account.CopyConversations && copying.IsCompleted)
                    copying = CopyAsync(socket, frame.Read<Dictionary<string, string>>(), life.Token);
            }
        }
        finally
        {
            if (quota is not null) quota.Recorded -= OnRecorded;
            life.Cancel();
            try { await Task.WhenAll(copying, reporting).ConfigureAwait(false); }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or ObjectDisposedException) { }
        }
    }

    private static async Task ReportAsync(CloudSocket socket, CloudQuotaBook quota, SemaphoreSlim recorded, CancellationToken ct)
    {
        while (true)
        {
            await recorded.WaitAsync(ct).ConfigureAwait(false);
            await socket.SendAsync(new(CloudFrame.Usage, Body: CloudFrame.ToBody(quota.Days)), ct).ConfigureAwait(false);
        }
    }

    private async Task AnswerAsync(CloudSocket socket, CloudFrame request, CancellationToken ct)
    {
        CloudFrame Fail(string reason) => new(CloudFrame.Failure, request.Id, Body: CloudFrame.ToBody(reason));
        CloudFrame answer;
        try
        {
            object? result;
            switch (request.Op)
            {
                case CloudOps.Tree: result = _reader.ReadTree(); break;
                case CloudOps.Page:
                    var wanted = request.Read<CloudPageRequest>();
                    // Lue avant le contenu : un enregistrement simultané provoquera au pire une relecture.
                    result = _reader.Revision(wanted.Conversation) is { } revision
                        && _reader.ReadConversation(wanted.Conversation, wanted.Before, wanted.Limit) is { } page ? new CloudPage(revision, page) : null;
                    break;
                case CloudOps.State:
                    var id = request.Read<CloudStateRequest>().Conversation;
                    result = new CloudState(_client.ReadState(), id is null ? null : _reader.Revision(id));
                    break;
                case CloudOps.Submit:
                    var message = request.Read<CloudSubmit>();
                    if (_reader.Revision(message.Conversation) is null) throw new CloudException("Conversation introuvable.");
                    if (_client.ReadState() is null) throw new CloudException("Cubane est fermé sur ce PC.");
                    result = await _client.SubmitAsync(message.Conversation, message.Text, message.Confirmed).ConfigureAwait(false);
                    break;
                default: throw new CloudException("Cubane doit être mis à jour sur ce PC.");
            }
            answer = new(CloudFrame.Response, request.Id, Body: CloudFrame.ToBody(result));
        }
        catch (Exception ex) when (ex is CloudException or ArgumentException) { answer = Fail(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { answer = Fail("Le profil Cubane n'a pas pu être lu sur ce PC."); }
        try { await socket.SendAsync(answer, ct).ConfigureAwait(false); }
        catch (InvalidDataException ex) { await socket.SendAsync(Fail(ex.Message), ct).ConfigureAwait(false); }
    }

    /// <summary>Envoie l'arborescence et les conversations modifiées, puis surveille les suivantes.</summary>
    private async Task CopyAsync(CloudSocket socket, Dictionary<string, string> known, CancellationToken ct)
    {
        string? sentTree = null;
        while (true)
        {
            try
            {
                var tree = _reader.ReadTree();
                var ids = tree.Where(n => n.ConversationId is not null).Select(n => n.ConversationId!).ToHashSet();
                foreach (var id in ids)
                {
                    if (_reader.Revision(id) is not { } revision || known.GetValueOrDefault(id) == revision) continue;
                    if (_reader.ReadConversation(id) is { } page)
                        try { await socket.SendAsync(new(CloudFrame.CopyPage, Body: CloudFrame.ToBody(new CloudCopy(id, revision, page))), ct).ConfigureAwait(false); }
                        catch (InvalidDataException) { /* trop volumineuse : consultable seulement quand le PC est connecté */ }
                    known[id] = revision;
                }
                foreach (var id in known.Keys.Where(id => !ids.Contains(id)).ToArray())
                {
                    await socket.SendAsync(new(CloudFrame.CopyDrop, Body: CloudFrame.ToBody(id)), ct).ConfigureAwait(false);
                    known.Remove(id);
                }
                // En dernier : l'arborescence copiée ne cite que des conversations déjà envoyées.
                var body = CloudFrame.ToBody(tree);
                if (body.GetRawText() is var text && text != sentTree)
                {
                    await socket.SendAsync(new(CloudFrame.CopyTree, Body: body), ct).ConfigureAwait(false);
                    sentTree = text;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* fichier en cours d'écriture : prochain passage */ }
            await Task.Delay(CopyInterval, ct).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        if (_running is not null) await _running.ConfigureAwait(false);
        _stop.Dispose();
    }
}
