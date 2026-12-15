using Cubane.Core.Files;
using System.Security.Cryptography;

namespace Cubane.Core.Workspace;

public enum FileChangeKind
{
    Created,
    Modified,
    Deleted,
}

/// <summary>Fichier créé, modifié ou supprimé entre deux relevés (chemin relatif au dossier du projet).</summary>
public sealed record FileChange(string RelativePath, FileChangeKind Kind)
{
    public string? FullPath { get; init; }
    public string? BeforeText { get; init; }
    public string? AfterText { get; init; }
    public string? AfterHash { get; init; }
    public string? ComparisonNote { get; init; }
    public string? RestorePointId { get; init; }
    public string? RestorationNote { get; init; }
}

/// <summary>
/// Relevé de l'état des fichiers d'un projet, avec capture facultative et bornée du contenu.
/// Les dossiers lourds ou générés sont ignorés ; le relevé est plafonné.
/// </summary>
public sealed class ProjectSnapshot
{
    public const int DefaultMaxFiles = 50_000;

    private readonly Dictionary<string, (long Length, DateTime LastWriteUtc)> _files;
    private readonly Dictionary<string, CapturedFile> _contents = new();
    private sealed record CapturedFile(string? Text, string? Hash, string? Note, byte[]? Bytes = null);
    public const int MaxContentBytes = 512 * 1024;
    public const int MaxTotalContentBytes = 16 * 1024 * 1024;

    private ProjectSnapshot(string root, Dictionary<string, (long, DateTime)> files, bool truncated)
    {
        Root = root;
        _files = files;
        Truncated = truncated;
    }

    public string Root { get; }
    public int Count => _files.Count;
    public (string Digest, bool Partial) GetDigest()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using var writer = new System.Text.Json.Utf8JsonWriter(buffer);
        var partial = Truncated;
        foreach (var (path, file) in _files.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var contentHash = _contents.GetValueOrDefault(path)?.Hash;
            partial |= contentHash is null;
            // Conserver exactement la suite de tableaux JSON des empreintes existantes.
            buffer.ResetWrittenCount();
            writer.Reset(buffer);
            writer.WriteStartArray();
            writer.WriteStringValue(path);
            writer.WriteNumberValue(file.Length);
            writer.WriteNumberValue(file.LastWriteUtc.Ticks);
            writer.WriteStringValue(contentHash);
            writer.WriteEndArray();
            writer.Flush();
            hash.AppendData(buffer.WrittenSpan);
        }
        return (Convert.ToHexString(hash.GetHashAndReset()), partial);
    }
    internal (long Length, DateTime Write, string? Hash)? Fingerprint(string path) =>
        _files.TryGetValue(path, out var file) ? (file.Length, file.LastWriteUtc, _contents.GetValueOrDefault(path)?.Hash) : null;

    /// <summary>Le plafond de fichiers a été atteint : une partie du projet n'est pas suivie.</summary>
    public bool Truncated { get; private set; }

    public static ProjectSnapshot Capture(string root, int maxFiles = DefaultMaxFiles, IReadOnlySet<string>? excludedDirectories = null,
        CancellationToken ct = default, bool captureContent = false, int contentBudgetBytes = MaxTotalContentBytes)
    {
        var excluded = excludedDirectories ?? FileSearch.DefaultExcludedDirectories;
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = new Dictionary<string, (long, DateTime)>(comparer);
        var truncated = false;
        var snapshot = new ProjectSnapshot(root, files, false);
        long remaining = contentBudgetBytes;
        if (!Directory.Exists(root))
            return new ProjectSnapshot(root, files, true);

        var pending = new Stack<DirectoryInfo>();
        pending.Push(new DirectoryInfo(root));
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();
            FileSystemInfo[] entries;
            try
            {
                entries = dir.GetFileSystemInfos();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                truncated = true;
                continue; // dossier inaccessible : ignoré
            }

            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry is DirectoryInfo sub)
                {
                    // Les liens symboliques de dossiers ne sont pas suivis (boucles possibles).
                    if (!excluded.Contains(sub.Name) && sub.LinkTarget is null)
                        pending.Push(sub);
                }
                else if (entry is FileInfo file)
                {
                    if (files.Count >= maxFiles)
                    {
                        snapshot.Truncated = true;
                        return snapshot;
                    }
                    try
                    {
                        var relative = Path.GetRelativePath(root, file.FullName);
                        files[relative] = (file.Length, file.LastWriteTimeUtc);
                        if (captureContent)
                        {
                            var captured = CaptureFile(file, remaining);
                            snapshot._contents[relative] = captured;
                            if (captured.Text is not null)
                                remaining -= captured.Text.Length * 2L + (captured.Bytes?.Length ?? 0);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        truncated = true;
                        // fichier disparu entre l'énumération et la lecture : ignoré
                    }
                }
            }
        }
        snapshot.Truncated = truncated;
        return snapshot;
    }

    private static CapturedFile CaptureFile(FileInfo file, long remaining)
    {
        if (file.LinkTarget is not null)
            return new(null, null, "Lien symbolique : contenu non capturé.");
        if (file.Length > MaxContentBytes)
            return new(null, null, "Fichier supérieur à 512 Kio : comparaison du contenu indisponible (taille et date seulement).");
        try
        {
            // Lecture bornée même si le fichier grandit pendant la capture.
            using var stream = file.OpenRead();
            var bytes = new byte[(int)Math.Min(file.Length + 1, MaxContentBytes + 1)];
            var count = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            if (count == bytes.Length)
                return new(null, null, "Fichier agrandi pendant la capture : comparaison indisponible.");
            var data = bytes.AsSpan(0, count);
            var hash = Convert.ToHexString(SHA256.HashData(data));
            var decoded = TextFileService.Decode(data);
            if (decoded is null)
                return new(null, hash, "Fichier binaire : comparaison textuelle indisponible.");
            var text = decoded.Value.Text;
            if (text.Length * 2L + count > remaining)
                return new(null, hash, "Budget de capture du projet atteint (16 Mio par relevé).");
            return new(text, hash, null, data.ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(null, null, "Contenu illisible pendant la capture.");
        }
    }

    internal bool TryGetRestorableBytes(string path, out byte[]? bytes)
    {
        bytes = null;
        if (!_contents.TryGetValue(path, out var file) || file.Bytes is null || file.Text is null ||
            Cubane.Core.Agents.SecretRedactor.RedactCode(file.Text) != file.Text)
            return false;
        bytes = file.Bytes;
        return true;
    }

    /// <summary>Différences entre deux relevés du même dossier, triées par chemin.</summary>
    public static IReadOnlyList<FileChange> Diff(ProjectSnapshot before, ProjectSnapshot after)
    {
        var changes = new List<FileChange>();
        foreach (var (path, state) in after._files)
        {
            if (!before._files.TryGetValue(path, out var old))
            {
                if (!before.Truncated)
                    changes.Add(Change(path, FileChangeKind.Created));
            }
            else if (old != state || (before._contents.TryGetValue(path, out var b) &&
                     after._contents.TryGetValue(path, out var a) && b.Hash != a.Hash))
                changes.Add(Change(path, FileChangeKind.Modified));
        }
        foreach (var path in before._files.Keys)
        {
            // Un relevé tronqué ne permet pas de conclure à une suppression.
            if (!after._files.ContainsKey(path) && !after.Truncated)
                changes.Add(Change(path, FileChangeKind.Deleted));
        }
        changes.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.RelativePath, b.RelativePath));
        return changes;

        FileChange Change(string path, FileChangeKind kind)
        {
            if (before._contents.Count == 0 && after._contents.Count == 0)
                return new(path, kind);
            before._contents.TryGetValue(path, out var b);
            after._contents.TryGetValue(path, out var a);
            // Les mêmes règles de masquage s'appliquent à l'affichage et à l'historique.
            var oldText = b?.Text is { } bt ? Cubane.Core.Agents.SecretRedactor.RedactCode(bt) : null;
            var newText = a?.Text is { } at ? Cubane.Core.Agents.SecretRedactor.RedactCode(at) : null;
            var notes = new[] { b?.Note, a?.Note,
                oldText != b?.Text || newText != a?.Text ? "Secrets reconnus masqués dans cette comparaison." : null };
            return new(path, kind)
            {
                FullPath = Path.GetFullPath(Path.Combine(after.Root, path)),
                BeforeText = kind == FileChangeKind.Created ? "" : oldText,
                AfterText = kind == FileChangeKind.Deleted ? "" : newText,
                AfterHash = a?.Hash,
                ComparisonNote = string.Join(" ", notes.Where(n => n is not null).Distinct()),
            };
        }
    }
}
