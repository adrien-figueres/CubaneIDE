using System.Net.Http.Headers;
using System.Text.Json;
using Cubane.Core.Versioning;
using Cubane.Core.Files;

namespace Cubane.Core.Agents.Catalog;

/// <summary>États de version (§3.3.2). Une erreur réseau ne vaut jamais « À jour ».</summary>
public enum CliVersionState
{
    UpToDate,
    UpdateAvailable,
    LocalUnknown,
    CheckFailed,
    NotSupported,
}

/// <summary>Résultat d'une recherche de mise à jour pour une installation.</summary>
public sealed record CliUpdateCheck
{
    public required string EntryId { get; init; }
    public required string InstallationPath { get; init; }
    public required CliVersionState State { get; init; }
    public string? LocalVersion { get; init; }
    public string? LatestVersion { get; init; }
    /// <summary>Canal comparé (« latest » pour npm, « stable » pour PyPI).</summary>
    public string? Channel { get; init; }
    public string? SourceUrl { get; init; }
    public InstallKind Origin { get; init; }
    public DateTimeOffset CheckedAt { get; init; }
    public required string Message { get; init; }
    /// <summary>Dernier résultat réussi, conservé et marqué comme ancien quand la vérification échoue.</summary>
    public CliUpdateCheck? Previous { get; init; }

    public static string StateLabel(CliVersionState state) => state switch
    {
        CliVersionState.UpToDate => "À jour",
        CliVersionState.UpdateAvailable => "Mise à jour disponible",
        CliVersionState.LocalUnknown => "Version locale inconnue",
        CliVersionState.CheckFailed => "Vérification impossible",
        _ => "Non pris en charge",
    };
}

/// <summary>
/// Recherche des mises à jour (réseau, sur demande) : interroge les métadonnées officielles du canal correspondant à l'origine
/// de l'installation (registre npm, PyPI). Seul le nom du paquet est transmis, jamais le projet ni les conversations.
/// </summary>
public sealed class AgentCliUpdateChecker(HttpClient? http = null, TimeSpan? timeout = null)
{
    public const string NpmRegistry = "https://registry.npmjs.org/";
    public const string PyPiRegistry = "https://pypi.org/pypi/";

    private static readonly Lazy<HttpClient> SharedClient = new(() =>
    {
        var client = new HttpClient();
        // Identifiant générique : aucune information sur l'utilisateur ni sur la machine.
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Cubane", "0.1"));
        return client;
    });

    private readonly HttpClient _http = http ?? SharedClient.Value;
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(15);

    /// <summary>Adresse des métadonnées du paquet pour une origine, ou null si l'origine n'est pas interrogeable.</summary>
    public static string? MetadataUrl(InstallKind origin, string package) => origin switch
    {
        InstallKind.Npm => NpmRegistry + package.Replace("/", "%2F", StringComparison.Ordinal),
        InstallKind.Uv or InstallKind.Pipx => PyPiRegistry + Uri.EscapeDataString(package) + "/json",
        _ => null,
    };

    public async Task<CliUpdateCheck> CheckAsync(AgentCliEntry entry, CliInstallation installation, CancellationToken ct = default)
    {
        var now = DateTimeOffset.Now;
        CliUpdateCheck Result(CliVersionState state, string message, string? latest = null, string? channel = null, string? url = null) => new()
        {
            EntryId = entry.Id,
            InstallationPath = installation.Path,
            State = state,
            LocalVersion = installation.Version?.ToString() ?? installation.VersionText,
            LatestVersion = latest,
            Channel = channel,
            SourceUrl = url,
            Origin = installation.Origin,
            CheckedAt = now,
            Message = message,
        };

        var method = entry.InstallMethods.FirstOrDefault(m => m.Kind == installation.Origin && m.Package is not null);
        var url = method is null ? null : MetadataUrl(installation.Origin, method.Package!);
        if (url is null)
        {
            var why = installation.Origin switch
            {
                InstallKind.Unknown => "origine de l'installation inconnue : impossible de savoir quel canal interroger.",
                InstallKind.Native => "installation par l'installateur officiel, dont le canal n'est pas interrogé par Cubane (la CLI peut se mettre à jour elle-même).",
                _ => $"Cubane n'interroge pas encore le canal {AgentCliCatalogFilter.OriginLabel(installation.Origin)} pour cet outil.",
            };
            return Result(CliVersionState.NotSupported, "Non pris en charge : " + why + $" Voir {entry.DocsUrl}");
        }

        string latestText;
        string channel;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_timeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (installation.Origin == InstallKind.Npm)
                request.Headers.Accept.ParseAdd("application/vnd.npm.install-v1+json");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return Result(CliVersionState.CheckFailed, $"Vérification impossible : {url} a répondu {(int)response.StatusCode}.", url: url);
            await using var stream = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cts.Token).ConfigureAwait(false);
            (latestText, channel) = installation.Origin == InstallKind.Npm ? ReadNpm(doc.RootElement) : ReadPyPi(doc.RootElement);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Result(CliVersionState.CheckFailed, $"Vérification impossible : pas de réponse de {url} en {_timeout.TotalSeconds:0} s.", url: url);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or InvalidOperationException)
        {
            return Result(CliVersionState.CheckFailed, $"Vérification impossible : {ex.Message}", url: url);
        }

        return Compare(installation.Version, latestText) switch
        {
            (CliVersionState.LocalUnknown, _) => Result(CliVersionState.LocalUnknown,
                $"Version locale inconnue (« {installation.VersionText ?? "aucune sortie"} ») ; dernière version publiée : {latestText}.", latestText, channel, url),
            (CliVersionState.CheckFailed, _) => Result(CliVersionState.CheckFailed,
                $"Vérification impossible : version publiée non reconnue (« {latestText} »).", latestText, channel, url),
            (CliVersionState.UpdateAvailable, _) => Result(CliVersionState.UpdateAvailable,
                $"Mise à jour disponible : {installation.Version} → {latestText}.", latestText, channel, url),
            (_, var newer) => Result(CliVersionState.UpToDate,
                newer ? $"À jour : la version locale {installation.Version} est plus récente que la dernière version publiée ({latestText}) ; aucune rétrogradation proposée."
                      : $"À jour ({latestText}).", latestText, channel, url),
        };
    }

    /// <summary>
    /// Compare la version locale et la dernière version publiée du canal stable. Renvoie l'état et, pour « À jour »,
    /// si la version locale est plus récente (préversion ou version personnalisée) : ce n'est jamais une invitation à rétrograder.
    /// </summary>
    public static (CliVersionState State, bool LocalIsNewer) Compare(SemanticVersion? local, string? latest)
    {
        if (!SemanticVersion.TryParse(latest, out var remote))
            return (CliVersionState.CheckFailed, false);
        if (local is null)
            return (CliVersionState.LocalUnknown, false);
        var c = local.CompareTo(remote);
        return c < 0 ? (CliVersionState.UpdateAvailable, false) : (CliVersionState.UpToDate, c > 0);
    }

    private static (string, string) ReadNpm(JsonElement root)
    {
        if (root.TryGetProperty("dist-tags", out var tags) && tags.TryGetProperty("latest", out var latest) && latest.GetString() is { } v)
            return (v, "latest");
        throw new JsonException("étiquette « latest » absente des métadonnées npm.");
    }

    private static (string, string) ReadPyPi(JsonElement root)
    {
        if (root.TryGetProperty("info", out var info) && info.TryGetProperty("version", out var version) && version.GetString() is { } v)
            return (NormalizePep440(v), "stable");
        throw new JsonException("version absente des métadonnées PyPI.");
    }

    /// <summary>« 0.86 » devient « 0.86.0 » pour la comparaison ; les autres formes PEP 440 restent telles quelles (non comparées).</summary>
    internal static string NormalizePep440(string v)
    {
        var parts = v.Split('.');
        return parts.Length == 2 && parts.All(p => p.Length > 0 && p.All(char.IsAsciiDigit)) ? v + ".0" : v;
    }
}

/// <summary>
/// Derniers résultats de recherche de mises à jour (<c>agents/cli-update-checks.json</c>), pour afficher la date du contrôle
/// et conserver le dernier résultat réussi, marqué comme ancien, quand une vérification échoue.
/// </summary>
public sealed class CliUpdateCheckStore(string path)
{
    public const int SchemaVersion = 1;
    private readonly Dictionary<string, CliUpdateCheck> _checks = new(StringComparer.Ordinal);

    public static string DefaultPath(string configDirectory) => System.IO.Path.Combine(configDirectory, "agents", "cli-update-checks.json");

    public string Path { get; } = path;

    /// <summary>Erreur de lecture : le fichier n'est alors jamais écrasé.</summary>
    public string? LoadError { get; private set; }

    private static string Key(string entryId, string installationPath) => entryId + "|" + installationPath;

    public CliUpdateCheck? Get(string entryId, string installationPath) =>
        _checks.TryGetValue(Key(entryId, installationPath), out var c) ? c : null;

    /// <summary>Dernier résultat connu pour un outil, toutes installations confondues.</summary>
    public CliUpdateCheck? Latest(string entryId) =>
        _checks.Values.Where(c => c.EntryId == entryId).MaxBy(c => c.CheckedAt);

    public void Load()
    {
        _checks.Clear();
        LoadError = null;
        if (!File.Exists(Path))
            return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path));
            var version = doc.RootElement.GetProperty("schemaVersion").GetInt32();
            if (version > SchemaVersion)
            {
                LoadError = $"{Path} : version de schéma {version} plus récente que celle connue par Cubane.";
                return;
            }
            foreach (var c in doc.RootElement.GetProperty("checks").Deserialize<List<CliUpdateCheck>>(Json) ?? [])
                _checks[Key(c.EntryId, c.InstallationPath)] = c;
        }
        catch (Exception ex) when (ex is JsonException or IOException or KeyNotFoundException or InvalidOperationException or UnauthorizedAccessException)
        {
            LoadError = $"{Path} illisible : {ex.Message}";
        }
    }

    /// <summary>
    /// Enregistre un résultat. Un échec ne remplace pas le dernier résultat réussi : il est renvoyé avec ce résultat en
    /// <see cref="CliUpdateCheck.Previous"/>, que l'interface présente comme ancien.
    /// </summary>
    public async Task<CliUpdateCheck> RecordAsync(CliUpdateCheck check, CancellationToken ct = default)
    {
        var key = Key(check.EntryId, check.InstallationPath);
        _checks.TryGetValue(key, out var stored);
        var lastGood = stored is null ? null : stored.State == CliVersionState.CheckFailed ? stored.Previous : stored;
        var result = check.State == CliVersionState.CheckFailed ? check with { Previous = lastGood } : check with { Previous = null };
        _checks[key] = result;
        if (LoadError is null)
        {
            var json = JsonSerializer.Serialize(new { schemaVersion = SchemaVersion, checks = _checks.Values.OrderBy(c => c.EntryId) }, Json);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            await AtomicFile.WriteAllTextAsync(Path, json, ct).ConfigureAwait(false);
        }
        return result;
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        PropertyNameCaseInsensitive = true,
    };
}
