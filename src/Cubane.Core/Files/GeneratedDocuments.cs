using System.Net;

namespace Cubane.Core.Files;

public sealed record GeneratedDocument(string Path, string RelativePath, DateTime ModifiedUtc);
public sealed record DocumentScan(IReadOnlyList<GeneratedDocument> Documents, bool IsPartial);

/// <summary>Catalogue en lecture seule : les documents ne constituent pas une preuve d'auteur.</summary>
public static class GeneratedDocuments
{
    public const int MaxBytes = 512 * 1024;
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
        { ".git", "node_modules", "bin", "obj", ".vs", ".idea", "packages", ".venv", "venv" };

    public static bool Supports(string path) => Path.GetExtension(path).ToLowerInvariant() is
        ".md" or ".markdown" or ".html" or ".htm" or ".xhtml";

    public static DocumentScan Scan(IEnumerable<string> roots, int maxEntries = 50000, int maxDocuments = 500)
    {
        var found = new Dictionary<string, GeneratedDocument>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var partial = false;
        var visited = 0;
        foreach (var root in roots.Distinct())
        {
            if (!Directory.Exists(root)) continue;
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.TryPop(out var folder))
            {
                try
                {
                    if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
                    {
                        if (++visited > maxEntries) return Result(true);
                        var attributes = File.GetAttributes(entry);
                        if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if ((attributes & FileAttributes.Directory) != 0)
                        {
                            if (!Excluded.Contains(Path.GetFileName(entry))) pending.Push(entry);
                        }
                        else if (Supports(entry))
                        {
                            found[entry] = new(entry, Path.GetRelativePath(root, entry), File.GetLastWriteTimeUtc(entry));
                            if (found.Count >= maxDocuments) return Result(true);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { partial = true; }
            }
        }
        return Result(partial);

        DocumentScan Result(bool limited) => new(found.Values.OrderByDescending(d => d.ModifiedUtc)
            .ThenBy(d => d.RelativePath, StringComparer.Ordinal).ToArray(), limited);
    }

    public static async Task<string> ReadAsync(string path)
    {
        // Lecture bornée même si le producteur agrandit le fichier pendant sa lecture.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            4096, FileOptions.Asynchronous);
        var bytes = new byte[MaxBytes + 1];
        var count = 0;
        while (count < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(count)).ConfigureAwait(false);
            if (read == 0) break;
            count += read;
        }
        if (count > MaxBytes) throw new IOException("Document trop volumineux pour l’aperçu (512 Kio maximum).");
        return TextFileService.Decode(bytes.AsSpan(0, count))?.Text
            ?? throw new IOException("Ce document n’est pas un fichier texte lisible.");
    }

    /// <summary>HTML isolé sans scripts, formulaires, accès disque ni ressources réseau.</summary>
    public static string IsolatedHtml(string source) =>
        "<!doctype html><html><head><meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; " +
        "style-src 'unsafe-inline'; img-src data:; frame-src about:;\"></head>" +
        "<body style=\"margin:0\"><iframe title=\"Document\" sandbox=\"\" style=\"border:0;width:100%;height:100vh\" srcdoc=\"" +
        WebUtility.HtmlEncode(source) + "\"></iframe></body></html>";
}
