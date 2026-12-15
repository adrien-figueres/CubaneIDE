using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Cubane.Core.Files;

namespace Cubane.Core.Agents;

/// <summary>Session d'agent telle qu'enregistrée dans l'historique.</summary>
public sealed class AgentSessionRecord
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProviderId { get; set; } = string.Empty;
    public string Title { get; set; } = "Nouvelle session";
    /// <summary>
    /// Dossier principal (dossier courant de la CLI). Pour une conversation hors projet, dossier de travail propre
    /// créé par Cubane (<see cref="ConversationFolders.StandaloneDirectory"/>).
    /// </summary>
    public string WorkingDirectory { get; set; } = string.Empty;
    /// <summary>Conversation hors projet : elle n'apparaît dans aucun projet. Absent des anciens historiques (faux).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsStandalone { get; set; }
    /// <summary>Dossiers associés en plus du dossier principal, transmis à la CLI (« --add-dir »). Absent = aucun.</summary>
    public List<string>? AdditionalDirectories { get; set; }
    /// <summary>Conversation parente dans ce projet ; null pour les anciennes sessions et les conversations principales.</summary>
    public string? ParentSessionId { get; set; }
    /// <summary>Identifiant de conversation côté CLI, utilisé pour la reprise.</summary>
    public string? ProviderSessionId { get; set; }
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset Updated { get; set; } = DateTimeOffset.Now;
    public List<AgentEvent> Events { get; set; } = [];

    /// <summary>Dossiers associés en plus du dossier principal (jamais null).</summary>
    [JsonIgnore]
    public IReadOnlyList<string> ExtraDirectories => AdditionalDirectories ?? [];

    /// <summary>Dossier principal puis dossiers associés.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> AllDirectories => [WorkingDirectory, .. ExtraDirectories];
}

/// <summary>
/// Historique local des sessions (un fichier JSON par session). Les secrets reconnus sont masqués à l'écriture.
/// Le nombre de sessions conservées est limité ; l'historique peut être désactivé.
/// </summary>
public sealed class AgentHistoryStore(string directory)
{
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // Les listes n'ont besoin que des en-têtes : ne jamais matérialiser les événements.
    private static readonly JsonSerializerOptions HeaderOptions = CreateHeaderOptions();
    private readonly object _headerGate = new();
    private readonly Dictionary<string, (DateTime Stamp, long Length, AgentSessionRecord? Record)> _headers = new();

    private static JsonSerializerOptions CreateHeaderOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type != typeof(AgentSessionRecord)) return;
            var events = info.Properties.FirstOrDefault(p => p.Name == nameof(AgentSessionRecord.Events));
            if (events is not null) info.Properties.Remove(events);
        });
        return new JsonSerializerOptions(JsonOptions) { TypeInfoResolver = resolver };
    }

    public string Directory { get; } = directory;
    public Cubane.Core.Workspace.ChangeRestoreStore RestorePoints { get; } =
        new(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(directory)) ?? directory, "restore-points"));

    /// <summary>
    /// Copies des images jointes (<see cref="AgentAttachmentStore"/>), voisin du dossier des sessions : supprimées avec
    /// la conversation qui les cite.
    /// </summary>
    public AgentAttachmentStore Attachments { get; } =
        new(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(directory)) ?? directory, "attachments"));

    public static string DefaultDirectory(string configDirectory) => Path.Combine(configDirectory, "agents", "sessions");

    /// <param name="touch">Faux pour une modification qui n'est pas une activité (renommage) : l'ordre des listes est conservé.</param>
    public async Task SaveAsync(AgentSessionRecord record, CancellationToken ct = default, bool touch = true)
    {
        // La sérialisation reste sur le contexte appelant (la liste d'événements est alimentée par l'interface).
        await _writeGate.WaitAsync(ct);
        try
        {
            if (touch) record.Updated = DateTimeOffset.Now;
            var json = SecretRedactor.Redact(JsonSerializer.Serialize(record, JsonOptions));
            await AtomicFile.WriteAllTextAsync(PathOf(record.Id), json, ct).ConfigureAwait(false);
            var path = Path.GetFullPath(PathOf(record.Id));
            lock (_headerGate) _headers.Remove(path);
            lock (_summaries) _summaries.Remove(path);
        }
        finally { _writeGate.Release(); }
    }

    /// <summary>
    /// Sessions d'un projet (dossier principal), de la plus récente à la plus ancienne (événements non chargés).
    /// Les conversations hors projet n'appartiennent à aucun projet : elles ne sont listées que sans filtre.
    /// </summary>
    public IReadOnlyList<AgentSessionRecord> List(string? workingDirectory = null) =>
        ListWhere(workingDirectory is null ? null : r => !r.IsStandalone && ConversationFolders.PathEquals(r.WorkingDirectory, workingDirectory));

    /// <summary>Conversations hors projet, de la plus récente à la plus ancienne.</summary>
    public IReadOnlyList<AgentSessionRecord> ListStandalone() => ListWhere(r => r.IsStandalone);

    private List<AgentSessionRecord> ListWhere(Func<AgentSessionRecord, bool>? filter)
    {
        if (!System.IO.Directory.Exists(Directory))
            return [];
        lock (_headerGate)
        {
            var result = new List<AgentSessionRecord>();
            var seen = new HashSet<string>();
            foreach (var file in new DirectoryInfo(Directory).EnumerateFiles("*.json"))
            {
                seen.Add(file.FullName);
                if (!_headers.TryGetValue(file.FullName, out var cached)
                    || cached.Stamp != file.LastWriteTimeUtc || cached.Length != file.Length)
                {
                    var record = TryLoad(file.FullName, HeaderOptions);
                    cached = (file.LastWriteTimeUtc, file.Length, record);
                    _headers[file.FullName] = cached;
                }
                if (cached.Record is not { } header || (filter is not null && !filter(header))) continue;
                // Les appelants peuvent modifier leurs résultats sans altérer le cache.
                result.Add(new AgentSessionRecord
                {
                    SchemaVersion = header.SchemaVersion, Id = header.Id, ProviderId = header.ProviderId,
                    Title = header.Title, WorkingDirectory = header.WorkingDirectory, IsStandalone = header.IsStandalone,
                    AdditionalDirectories = header.AdditionalDirectories?.ToList(), ParentSessionId = header.ParentSessionId,
                    ProviderSessionId = header.ProviderSessionId, Created = header.Created, Updated = header.Updated,
                });
            }
            foreach (var stale in _headers.Keys.Where(k => !seen.Contains(k)).ToList()) _headers.Remove(stale);
            return result.OrderByDescending(r => r.Updated).ToList();
        }
    }

    public AgentSessionRecord? Load(string id) => TryLoad(PathOf(id));

    private readonly Dictionary<string, (DateTime Stamp, long Length, ConversationSummary Summary)> _summaries = new();

    /// <summary>Cache commun aux non-lus et à la consommation, indépendant du chargement des titres.</summary>
    public IReadOnlyList<ConversationSummary> ListSummaries()
    {
        lock (_summaries)
        {
            var result = new List<ConversationSummary>();
            var seen = new HashSet<string>();
            if (!System.IO.Directory.Exists(Directory))
            {
                _summaries.Clear();
                return result;
            }
            foreach (var file in new DirectoryInfo(Directory).EnumerateFiles("*.json"))
            {
                try
                {
                    if (!_summaries.TryGetValue(file.FullName, out var cached)
                        || cached.Stamp != file.LastWriteTimeUtc || cached.Length != file.Length)
                    {
                        using var stream = file.OpenRead();
                        if (ConversationSummary.Read(stream) is not { } summary) continue;
                        cached = (file.LastWriteTimeUtc, file.Length, summary);
                        _summaries[file.FullName] = cached;
                    }
                    seen.Add(file.FullName);
                    result.Add(cached.Summary);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                {
                    // Un fichier indisponible sera retenté au prochain relevé.
                }
            }
            foreach (var stale in _summaries.Keys.Where(k => !seen.Contains(k)).ToArray()) _summaries.Remove(stale);
            return result.OrderByDescending(s => s.Usage.Updated).ToList();
        }
    }

    /// <summary>Toutes les sessions lisibles, avec leurs événements (statistiques d'usage, export).</summary>
    public IReadOnlyList<AgentSessionRecord> LoadAll()
    {
        if (!System.IO.Directory.Exists(Directory))
            return [];
        return System.IO.Directory.EnumerateFiles(Directory, "*.json").Select(path => TryLoad(path)).OfType<AgentSessionRecord>()
            .OrderByDescending(r => r.Updated).ToList();
    }

    public void Delete(string id)
    {
        var path = PathOf(id);
        if (!File.Exists(path))
            return;
        var images = TryLoad(path) is { } record ? AgentAttachmentStore.ImagesOf(record).ToList() : [];
        File.Delete(path);
        Attachments.Delete(images);
        RestorePoints.DeleteSession(id);
    }

    /// <summary>Supprime les sessions les plus anciennes au-delà de <paramref name="maxSessions"/>.</summary>
    public int Prune(int maxSessions)
    {
        if (!System.IO.Directory.Exists(Directory) || maxSessions < 0)
            return 0;
        var files = new DirectoryInfo(Directory).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Skip(maxSessions).ToList();
        foreach (var f in files)
        {
            var images = TryLoad(f.FullName) is { } record ? AgentAttachmentStore.ImagesOf(record).ToList() : [];
            try
            {
                f.Delete();
                Attachments.Delete(images);
                RestorePoints.DeleteSession(Path.GetFileNameWithoutExtension(f.Name));
            }
            catch (IOException) { }
        }
        return files.Count;
    }

    private string PathOf(string id)
    {
        if (id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || id.Contains(".."))
            throw new ArgumentException("Identifiant de session invalide.", nameof(id));
        return Path.Combine(Directory, id + ".json");
    }

    private static AgentSessionRecord? TryLoad(string path, JsonSerializerOptions? options = null)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize<AgentSessionRecord>(stream, options ?? JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null; // fichier illisible : ignoré, pas supprimé
        }
    }
}
