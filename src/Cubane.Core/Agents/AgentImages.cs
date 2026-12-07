namespace Cubane.Core.Agents;

/// <summary>
/// Images jointes à un message (ADR 0017) : formats acceptés et limites communes aux fournisseurs.
/// Cubane transmet une copie de l'image, rangée dans <see cref="AgentAttachmentStore"/>, jamais le fichier d'origine.
/// </summary>
public static class AgentImages
{
    /// <summary>
    /// Taille maximale d'une image transmise. L'API d'Anthropic refuse les images de plus de 5 Mo une fois encodées en
    /// base64 (+33 %) : 3,75 Mo bruts restent en dessous.
    /// </summary>
    public const long MaxBytes = 3_750_000;

    /// <summary>Plus grand côté conseillé : au-delà, le modèle réduit l'image de lui-même (Cubane la réduit avant).</summary>
    public const int MaxDimension = 2000;

    /// <summary>Nombre maximal d'images dans un message.</summary>
    public const int MaxPerMessage = 10;

    private static readonly Dictionary<string, string> MediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
    };

    /// <summary>Extensions transmises telles quelles (les autres images sont converties en PNG par l'interface).</summary>
    public static IReadOnlyCollection<string> SupportedExtensions => MediaTypes.Keys;

    /// <summary>Type MIME d'après l'extension, null pour un format non accepté.</summary>
    public static string? MediaType(string path) => MediaTypes.GetValueOrDefault(Path.GetExtension(path));

    public static bool IsSupported(string path) => MediaType(path) is not null;

    /// <summary>Extensions d'image que l'interface sait lire et convertir (en plus de <see cref="SupportedExtensions"/>).</summary>
    public static bool LooksLikeImage(string path) =>
        IsSupported(path) || Path.GetExtension(path).ToLowerInvariant() is ".bmp" or ".ico" or ".tif" or ".tiff";

    /// <summary>
    /// Vérifie une image avant transmission : présente, d'un format accepté et pas trop lourde.
    /// Renvoie un message d'erreur en français, ou null si elle peut être envoyée.
    /// </summary>
    public static string? Validate(string path)
    {
        if (!IsSupported(path))
            return $"format non pris en charge ({Path.GetExtension(path)}) ; formats acceptés : PNG, JPEG, GIF, WebP";
        FileInfo info;
        try
        {
            info = new FileInfo(path);
            if (!info.Exists)
                return "fichier introuvable";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return ex.Message;
        }
        if (info.Length == 0)
            return "fichier vide";
        if (info.Length > MaxBytes)
            return $"image trop lourde ({FormatSize(info.Length)}, {FormatSize(MaxBytes)} au plus)";
        return null;
    }

    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} o",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} Ko",
        _ => $"{bytes / (1024.0 * 1024):0.##} Mo",
    };
}

/// <summary>
/// Dossier où Cubane range ses copies des images jointes (<c>&lt;config&gt;/agents/attachments</c>), pour les
/// transmettre à la CLI et les réafficher dans le fil. Seuls les fichiers de ce dossier sont supprimés par Cubane.
/// </summary>
public sealed class AgentAttachmentStore(string directory)
{
    public string Directory { get; } = Path.GetFullPath(directory);

    public static string DefaultDirectory(string configDirectory) => Path.Combine(configDirectory, "agents", "attachments");

    /// <summary>Chemin d'un nouveau fichier du dossier, avec l'extension donnée (« .png »…). Le dossier est créé.</summary>
    public string NewPath(string extension)
    {
        if (extension.StartsWith('.')) extension = extension[1..];
        if (extension.Length == 0 || !extension.All(char.IsAsciiLetterOrDigit))
            throw new ArgumentException("Extension de pièce jointe invalide.", nameof(extension));
        Configuration.AgentConfigurationEditor.EnsureNoLinks(Directory, allowDirectory: true);
        System.IO.Directory.CreateDirectory(Directory);
        return Path.Combine(Directory, Guid.NewGuid().ToString("N") + "." + extension.ToLowerInvariant());
    }

    /// <summary>Copie une image acceptée telle quelle dans le dossier et renvoie le chemin de la copie.</summary>
    public async Task<string> ImportAsync(string sourcePath, CancellationToken ct = default)
    {
        if (AgentImages.Validate(sourcePath) is { } error)
            throw new InvalidOperationException(error);
        var target = NewPath(Path.GetExtension(sourcePath));
        await using var source = File.OpenRead(sourcePath);
        await using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
        await source.CopyToAsync(destination, ct).ConfigureAwait(false);
        return target;
    }

    /// <summary>Écrit une image déjà encodée (presse-papiers, conversion) et renvoie son chemin.</summary>
    public async Task<string> SaveAsync(byte[] content, string extension, CancellationToken ct = default)
    {
        var target = NewPath(extension);
        await using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
        await destination.WriteAsync(content, ct).ConfigureAwait(false);
        return target;
    }

    /// <summary>Vrai si le chemin désigne un fichier de ce dossier (et non un fichier de l'utilisateur).</summary>
    public bool Owns(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            Configuration.AgentConfigurationEditor.EnsureNoLinks(full);
            return string.Equals(Path.GetDirectoryName(full), Directory,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                || (Path.GetDirectoryName(Path.GetDirectoryName(full)) is { } parent &&
                    string.Equals(parent, Directory, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) &&
                    Path.GetFileName(Path.GetDirectoryName(full)!).EndsWith(".files", StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Supprime des copies rangées par Cubane ; les chemins hors du dossier sont ignorés.</summary>
    public void Delete(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (!Owns(path))
                continue;
            try
            {
                File.Delete(path);
                var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
                if (folder != Directory && !System.IO.Directory.EnumerateFileSystemEntries(folder).Any())
                    System.IO.Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Copies jointes à une conversation (images et fichiers, toutes ses demandes).</summary>
    public static IEnumerable<string> ImagesOf(AgentSessionRecord record) =>
        record.Events.OfType<UserPromptEvent>().SelectMany(e => (e.Images ?? []).Concat((e.Files ?? []).Select(f => f.Path)));
}
