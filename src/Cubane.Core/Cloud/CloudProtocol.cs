using System.Net.WebSockets;
using System.Text.Json;
using Cubane.Core.Agents;

namespace Cubane.Core.Cloud;

/// <summary>Trame échangée entre CubaneCloud et un PC, en JSON sur WebSocket (ADR 0036).</summary>
/// <param name="Id">Relie une réponse à sa demande.</param>
public sealed record CloudFrame(string Kind, string? Id = null, string? Op = null, JsonElement? Body = null)
{
    // Serveur vers PC : demande. PC vers serveur : réponse ou échec (Body : motif).
    public const string Request = "request", Response = "response", Failure = "failure";
    // PC vers serveur : copie facultative des conversations.
    public const string CopyOn = "copy-on", CopyOff = "copy-off", CopyTree = "copy-tree", CopyPage = "copy-page", CopyDrop = "copy-drop";
    // Serveur vers PC, après CopyOn : révisions déjà copiées.
    public const string CopyKnown = "copy-known";
    // PC vers serveur : relevé complet de sa consommation. Serveur vers PC : limite et consommation des autres PC.
    public const string Usage = "usage", Quota = "quota";

    public static JsonElement ToBody<T>(T value) => JsonSerializer.SerializeToElement(value);
    public T Read<T>() => (Body is { } body ? body.Deserialize<T>() : default) ?? throw new JsonException("Trame incomplète.");
}

public static class CloudOps
{
    public const string Tree = "tree", Page = "page", State = "state", Submit = "submit";
}

public sealed record CloudPageRequest(string Conversation, int Before, int Limit);
public sealed record CloudPage(string Revision, ConversationPage Page);
public sealed record CloudCopy(string Conversation, string Revision, ConversationPage Page);
public sealed record CloudStateRequest(string? Conversation);
/// <param name="State">Null si Cubane ne publie pas son état.</param>
public sealed record CloudState(RemoteState? State, string? Revision);
public sealed record CloudSubmit(string Conversation, string Text, bool Confirmed);

/// <summary>Lecture et écriture de trames ; les envois simultanés sont mis en file.</summary>
public sealed class CloudSocket(WebSocket socket) : IDisposable
{
    public const int MaxFrame = 32 * 1024 * 1024;
    private readonly SemaphoreSlim _sending = new(1, 1);

    /// <param name="ct">Durée de vie de la connexion : annuler un envoi commencé la ferme.</param>
    public async Task SendAsync(CloudFrame frame, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(frame);
        if (bytes.Length > MaxFrame) throw new InvalidDataException("Contenu trop volumineux pour être transmis.");
        await _sending.WaitAsync(ct).ConfigureAwait(false);
        try { await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
        finally { _sending.Release(); }
    }

    /// <returns>Null quand l'autre côté ferme la connexion.</returns>
    public async Task<CloudFrame?> ReceiveAsync(CancellationToken ct)
    {
        using var content = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (part.MessageType == WebSocketMessageType.Close) return null;
            if (content.Length + part.Count > MaxFrame) throw new InvalidDataException("Trame trop volumineuse.");
            content.Write(buffer, 0, part.Count);
            if (part.EndOfMessage) break;
        }
        return JsonSerializer.Deserialize<CloudFrame>(content.GetBuffer().AsSpan(0, (int)content.Length)) is { Kind: not null } frame
            ? frame : throw new JsonException("Trame invalide.");
    }

    public void Dispose()
    {
        socket.Abort();
        socket.Dispose();
    }
}
