using System.Text.Json;
using Cubane.Core.Files;

namespace Cubane.Core.Agents;

/// <summary>Message déposé par Cubane Remote pour une conversation existante.</summary>
/// <param name="Confirmed">L'utilisateur a accepté l'avertissement renvoyé par un premier envoi.</param>
public sealed record RemoteMessage(string Id, string ConversationId, string Text, bool Confirmed, DateTimeOffset Created);

/// <summary>Suite donnée par Cubane à un message : <see cref="Sent"/>, <see cref="Queued"/>, <see cref="Confirm"/> ou <see cref="Refused"/>.</summary>
public sealed record RemoteReceipt(string Id, string State, string? Detail = null)
{
    public const string Sent = "sent", Queued = "queued", Confirm = "confirm", Refused = "refused";
}

public sealed record RemoteRunning(string Id, int Queued);
public sealed record RemoteState(int Version, DateTimeOffset Updated, IReadOnlyList<RemoteRunning> Running, IReadOnlyList<RemoteReceipt> Receipts);

/// <summary>
/// Échange par fichiers entre Cubane et Cubane Remote, dans le profil (<c>agents/remote</c>) : Cubane publie les tours en
/// cours et relève les messages déposés. Lui seul lance les agents et écrit l'historique (ADR 0034).
/// </summary>
public static class RemoteChannel
{
    public const int Version = 1;
    public const int MaxTextLength = 100_000;
    /// <summary>Sans nouvelle publication pendant ce délai, Cubane est considéré comme fermé.</summary>
    public static readonly TimeSpan StateLifetime = TimeSpan.FromSeconds(30);
    /// <summary>Un message non relevé dans ce délai n'est plus lancé, pour ne jamais partir au prochain démarrage.</summary>
    public static readonly TimeSpan MessageLifetime = TimeSpan.FromSeconds(30);

    internal static string Root(string profile) => Path.Combine(profile, "agents", "remote");
    internal static string StatePath(string profile) => Path.Combine(Root(profile), "state.json");
    internal static string Inbox(string profile) => Path.Combine(Root(profile), "inbox");
    public static bool IsId(string? id) => Guid.TryParseExact(id, "N", out _);
}

/// <summary>Côté serveur Web : lit l'état publié et dépose des messages.</summary>
public sealed class RemoteClient(string profile, TimeProvider? clock = null)
{
    private const int MaxPending = 50;
    private volatile RemoteState? _last;
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    /// <summary>État publié par Cubane, ou null s'il est fermé ou trop ancien pour publier son état.</summary>
    public RemoteState? ReadState()
    {
        try
        {
            using var stream = new FileStream(RemoteChannel.StatePath(profile), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            _last = JsonSerializer.Deserialize<RemoteState>(stream);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException) { _last = null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* remplacement en cours : dernier état connu */ }
        return _last is { Version: RemoteChannel.Version, Running: not null, Receipts: not null } state
            && (Now - state.Updated).Duration() < RemoteChannel.StateLifetime ? state : null;
    }

    /// <summary>Dépose un message et rend son identifiant, à retrouver dans <see cref="RemoteState.Receipts"/>.</summary>
    public async Task<string> SubmitAsync(string conversationId, string text, bool confirmed)
    {
        text = text.Trim();
        if (!RemoteChannel.IsId(conversationId) || text.Length is 0 or > RemoteChannel.MaxTextLength)
            throw new ArgumentException("Message ou conversation invalide.");
        var inbox = RemoteChannel.Inbox(profile);
        if (Directory.Exists(inbox) && Directory.EnumerateFiles(inbox, "*.json").Take(MaxPending).Count() == MaxPending)
            throw new IOException("Trop de messages en attente.");
        var message = new RemoteMessage(Guid.NewGuid().ToString("N"), conversationId, text, confirmed, Now);
        await AtomicFile.WriteAllBytesAsync(Path.Combine(inbox, message.Id + ".json"), JsonSerializer.SerializeToUtf8Bytes(message));
        return message.Id;
    }
}

/// <summary>Côté Cubane : une seule instance par profil relève les messages et publie l'état.</summary>
public sealed class RemoteHost(string profile, TimeProvider? clock = null) : IDisposable
{
    private const int MaxReceipts = 50;
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(10);
    private readonly List<RemoteReceipt> _receipts = [];
    private FileStream? _lease;
    private RemoteState? _published;
    private bool _changed;
    private bool _disposed;
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    private bool Acquire()
    {
        if (_disposed) return false;
        if (_lease is not null) return true;
        try
        {
            Directory.CreateDirectory(RemoteChannel.Root(profile));
            _lease = new FileStream(Path.Combine(RemoteChannel.Root(profile), "host.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Retire les messages déposés, du plus ancien au plus récent. Chacun n'est rendu qu'une fois, même après un arrêt brutal.</summary>
    public IReadOnlyList<RemoteMessage> Take()
    {
        var inbox = new DirectoryInfo(RemoteChannel.Inbox(profile));
        if (!Acquire() || !inbox.Exists) return [];
        var messages = new List<RemoteMessage>();
        foreach (var file in inbox.EnumerateFiles("*.json").Where(f => RemoteChannel.IsId(Path.GetFileNameWithoutExtension(f.Name))).ToList())
        {
            try
            {
                RemoteMessage? message = null;
                if ((file.Attributes & FileAttributes.ReparsePoint) == 0 && file.Length <= 1024 * 1024)
                    try { message = JsonSerializer.Deserialize<RemoteMessage>(File.ReadAllBytes(file.FullName)); }
                    catch (JsonException) { }
                file.Delete();
                if (message is null || message.Id + ".json" != file.Name || !RemoteChannel.IsId(message.ConversationId) ||
                    string.IsNullOrWhiteSpace(message.Text) || message.Text.Length > RemoteChannel.MaxTextLength) continue;
                if ((Now - message.Created).Duration() > RemoteChannel.MessageLifetime)
                    Acknowledge(new(message.Id, RemoteReceipt.Refused, "Message trop ancien, non envoyé."));
                else messages.Add(message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* retenté au prochain relevé */ }
        }
        return messages.OrderBy(m => m.Created).ToList();
    }

    public void Acknowledge(RemoteReceipt receipt)
    {
        _receipts.Add(receipt);
        if (_receipts.Count > MaxReceipts) _receipts.RemoveAt(0);
        _changed = true;
    }

    /// <summary>Publie les tours en cours s'ils ont changé, ou pour signaler que Cubane est toujours ouvert.</summary>
    public async Task PublishAsync(IReadOnlyList<RemoteRunning> running)
    {
        if (!Acquire() || !_changed && _published is { } last && Now - last.Updated < Heartbeat && last.Running.SequenceEqual(running)) return;
        var state = new RemoteState(RemoteChannel.Version, Now, running.ToArray(), _receipts.ToArray());
        await AtomicFile.WriteAllBytesAsync(RemoteChannel.StatePath(profile), JsonSerializer.SerializeToUtf8Bytes(state));
        _published = state;
        _changed = false;
    }

    public void Dispose()
    {
        _disposed = true;
        if (_lease is null) return;
        try { File.Delete(RemoteChannel.StatePath(profile)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* l'état expirera */ }
        _lease.Dispose();
        _lease = null;
    }
}
