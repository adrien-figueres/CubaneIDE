using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Cubane.Core.Versioning;

namespace Cubane.Core.Updates;

/// <summary>Échec de mise à jour dont le message est destiné à l'utilisateur.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <param name="Checksum">Empreinte SHA-256.</param>
public sealed record ReleaseAsset(string Name, Uri Url, long Size, byte[] Checksum);

/// <param name="FileVersion">Version telle qu'écrite dans le tag, donc dans le nom des fichiers.</param>
public sealed record Release(ReleaseVersion Version, string FileVersion, string Notes, Uri Page, IReadOnlyList<ReleaseAsset> Assets)
{
    public ReleaseAsset? Find(string name) => Assets.FirstOrDefault(a => a.Name == name);
}

/// <summary>
/// Dernière version publiée sur GitHub, commune à Cubane et à CubaneCloud. La demande est anonyme : elle ne transmet
/// ni compte, ni projet, ni version installée. Elle lit un fichier de la release et non l'API de GitHub, limitée à soixante
/// demandes par heure pour toutes les machines d'une même connexion.
/// </summary>
public sealed class ReleaseFeed(HttpClient? http = null)
{
    public const string Repository = "adrien-figueres/CubaneIDE";
    /// <summary>Description de la version, écrite par .github/workflows/release.yml.</summary>
    public const string ManifestName = "version.json";
    private const string Site = "https://github.com/" + Repository + "/";
    private const long MaxFile = 1L << 30;

    private static readonly Lazy<HttpClient> Shared = new(() =>
    {
        // Pas de délai global : un installeur peut mettre plusieurs minutes à arriver.
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Cubane");
        return client;
    });
    private readonly HttpClient _http = http ?? Shared.Value;

    /// <returns>La dernière version publiée, ou null s'il n'y en a pas de lisible publiquement.</returns>
    public async Task<Release?> GetLatestAsync(CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var response = await _http.GetAsync($"{Site}releases/latest/download/{ManifestName}", limit.Token).ConfigureAwait(false);
            // Aucune version, ou une version antérieure à ce fichier : rien à proposer. Les préversions ne sont jamais « latest ».
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            return Parse(await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new UpdateException("GitHub ne répond pas. Vérifiez la connexion Internet.", ex);
        }
    }

    /// <returns>La version publiée si elle est plus récente que <paramref name="current"/>, sinon null.</returns>
    public async Task<Release?> FindUpdateAsync(ReleaseVersion? current, CancellationToken ct = default) =>
        current is { } installed && await GetLatestAsync(ct).ConfigureAwait(false) is { } latest && latest.Version > installed ? latest : null;

    internal static Release? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var tag = root.GetProperty("tag").GetString() ?? "";
            if (!ReleaseVersion.TryParse(tag, out var version)) return null;
            var assets = new List<ReleaseAsset>();
            foreach (var file in root.GetProperty("files").EnumerateArray())
            {
                // Un simple nom : l'adresse est toujours construite ici, dans cette release.
                var name = file.GetProperty("name").GetString() ?? "";
                var checksum = Convert.FromHexString(file.GetProperty("sha256").GetString() ?? "");
                if (name.Length > 0 && checksum.Length == 32 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') && name[0] != '.')
                    assets.Add(new(name, new Uri($"{Site}releases/download/{tag}/{name}"), file.GetProperty("size").GetInt64(), checksum));
            }
            return new(version, tag.TrimStart('v'), root.GetProperty("notes").GetString() ?? "", new Uri($"{Site}releases/tag/{tag}"), assets);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new UpdateException("La réponse de GitHub est illisible.", ex);
        }
    }

    /// <summary>
    /// Télécharge un fichier de la release et contrôle son empreinte. Un fichier incomplet ou différent n'est jamais laissé sur le disque.
    /// </summary>
    /// <param name="progress">Avancement, de 0 à 1.</param>
    public async Task<string> DownloadAsync(Release release, string name, string directory, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var asset = release.Find(name) ?? throw new UpdateException($"La version {release.Version} ne contient pas {name}.");
        if (asset.Size is <= 0 or > MaxFile) throw new UpdateException($"La taille annoncée de {name} est anormale.");
        var target = Path.Combine(directory, name);
        var partial = target + ".part";
        try
        {
            Directory.CreateDirectory(directory);
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                using var response = await _http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[1 << 17];
                long done = 0;
                while (true)
                {
                    // Une connexion muette ne doit pas bloquer la mise à jour indéfiniment.
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    idle.CancelAfter(TimeSpan.FromSeconds(60));
                    var read = await source.ReadAsync(buffer, idle.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    if ((done += read) > asset.Size) throw new UpdateException($"{name} est plus gros qu'annoncé.");
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    progress?.Report((double)done / asset.Size);
                }
                if (!CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), asset.Checksum))
                    throw new UpdateException($"{name} ne correspond pas à l'empreinte publiée. Rien n'est installé.");
            }
            File.Move(partial, target, overwrite: true);
            return target;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException
                                   || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new UpdateException("Le téléchargement a échoué : " + (ex is OperationCanceledException ? "la connexion ne répond plus." : ex.Message), ex);
        }
        finally
        {
            try { File.Delete(partial); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
