using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cubane.Core.Files;

namespace Cubane.Core.Agents.Configuration;

public sealed record AgentConfigurationSnapshot(AgentConfigurationFile Definition, string Path, string Content,
    TextFileFormat Format, string? DiskHash)
{
    public bool Exists => DiskHash is not null;
}

/// <summary>Édition explicite, sans exécuter de CLI, d’import, de hook ni de contenu.</summary>
public static class AgentConfigurationEditor
{
    public const int MaxBytes = 1024 * 1024;

    public static string BuildInstructions(IEnumerable<(string Title, string? Text)> sections) =>
        string.Join("\n", sections.Where(s => !string.IsNullOrWhiteSpace(s.Text))
            .Select(s => $"## {s.Title}\n\n{s.Text!.Trim()}\n"));

    public static string? Validate(AgentConfigurationFile definition, string content)
    {
        if (Encoding.UTF8.GetByteCount(content) > MaxBytes) return "Le fichier dépasse la limite d’édition de 1 Mio.";
        if (definition.Kind != AgentFileKind.Json) return null;
        try
        {
            using var json = JsonDocument.Parse(content, new()
            {
                CommentHandling = definition.ProviderId == "gemini" ? JsonCommentHandling.Skip : JsonCommentHandling.Disallow,
                AllowTrailingCommas = false,
            });
            return json.RootElement.ValueKind == JsonValueKind.Object ? null : "La configuration JSON doit être un objet { … }.";
        }
        catch (JsonException ex) { return $"JSON invalide : {ex.Message}"; }
    }

    public static async Task<AgentConfigurationSnapshot> LoadAsync(AgentConfigurationFile definition, string path)
    {
        path = Path.GetFullPath(path);
        EnsureNoLinks(path);
        var bytes = await ReadBytesAsync(path);
        if (bytes is null) return new(definition, path, string.Empty, TextFileFormat.Default, null);
        if (TextFileService.Decode(bytes) is not { } decoded)
            throw new InvalidOperationException("Ce fichier semble binaire ou son encodage est illisible. Il n’est pas modifié.");
        var (ending, mixed) = TextFileService.DetectLineEnding(decoded.Text);
        return new(definition, path, TextFileService.NormalizeLineEndings(decoded.Text),
            new(decoded.Encoding, ending, mixed), Hash(bytes));
    }

    /// <summary>L'appelant recueille la confirmation sur le chemin et le texte final avant cet appel.</summary>
    public static async Task<AgentConfigurationSnapshot> SaveAsync(AgentConfigurationSnapshot snapshot, string content,
        bool overwriteConfirmed = false)
    {
        if (snapshot.Exists && !overwriteConfirmed) throw new InvalidOperationException("Confirmez le remplacement du fichier existant.");
        if (Validate(snapshot.Definition, content) is { } error) throw new InvalidOperationException(error);
        EnsureNoLinks(snapshot.Path);
        var normalized = TextFileService.NormalizeLineEndings(content);
        var formatted = snapshot.Format.LineEnding == LineEnding.Lf ? normalized : normalized.Replace("\n", snapshot.Format.LineEndingText);
        var encoding = snapshot.Format.CreateEncoding();
        var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(formatted)).ToArray();
        if (bytes.Length > MaxBytes) throw new InvalidOperationException("Le fichier encodé dépasse 1 Mio.");
        var directory = Path.GetDirectoryName(snapshot.Path)!;
        Directory.CreateDirectory(directory);
        var temp = Path.Combine(directory, $".{Path.GetFileName(snapshot.Path)}.{Guid.NewGuid():N}.cubane-tmp");
        try
        {
            await File.WriteAllBytesAsync(temp, bytes);
            EnsureNoLinks(snapshot.Path);
            var current = await ReadBytesAsync(snapshot.Path);
            if ((current is null ? null : Hash(current)) != snapshot.DiskHash)
                throw new InvalidOperationException("Le fichier a changé sur disque depuis son chargement. Votre brouillon est conservé ; rechargez le fichier avant de réessayer.");
            // Une création ne doit jamais remplacer un fichier apparu entre la vérification et le déplacement.
            if (!snapshot.Exists) File.Move(temp, snapshot.Path, overwrite: false);
            else
            {
                try { File.Replace(temp, snapshot.Path, destinationBackupFileName: null, ignoreMetadataErrors: true); }
                catch (PlatformNotSupportedException) { File.Move(temp, snapshot.Path, overwrite: true); }
            }
            return snapshot with { Content = normalized, DiskHash = Hash(bytes), Format = snapshot.Format with { HasMixedLineEndings = false } };
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static async Task<byte[]?> ReadBytesAsync(string path)
    {
        FileStream stream;
        try { stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        await using (stream)
        {
            if (stream.Length > MaxBytes) throw new InvalidOperationException("Ce fichier dépasse la limite d’édition de 1 Mio.");
            var buffer = new byte[MaxBytes + 1];
            var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false);
            if (length > MaxBytes) throw new InvalidOperationException("Ce fichier dépasse la limite d’édition de 1 Mio.");
            return buffer[..length];
        }
    }

    internal static void EnsureNoLinks(string path, bool allowDirectory = false)
    {
        for (string? cursor = Path.GetFullPath(path); cursor is not null; cursor = Path.GetDirectoryName(cursor))
        {
            try
            {
                if ((File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Ce chemin contient un lien symbolique ou une jonction. Utilisez l’éditeur de code pour l’examiner.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        if (!allowDirectory && Directory.Exists(path)) throw new InvalidOperationException("Un dossier existe à la place du fichier attendu.");
    }
}
