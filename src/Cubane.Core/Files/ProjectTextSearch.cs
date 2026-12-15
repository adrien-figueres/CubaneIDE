namespace Cubane.Core.Files;

public sealed record TextSearchHit(string Path, int Line, int Column, string Preview)
{
    public override string ToString() => $"{Path}:{Line}:{Column} · {Preview}";
}
public sealed record ProjectSearchResult(IReadOnlyList<TextSearchHit> Hits, bool Partial, int ScannedFiles);
public static class ProjectTextSearch
{
    public static Task<ProjectSearchResult> SearchAsync(string root, string query, bool matchCase = false, CancellationToken ct = default) => Task.Run(async () =>
    {
        var hits = new List<TextSearchHit>();
        var partial = false;
        var scanned = 0;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (string.IsNullOrEmpty(query)) return new ProjectSearchResult(hits, false, 0);
        if (query.Length > 1000 || query.Contains('\n') || query.Contains('\r')) throw new ArgumentException("Recherche sur une ligne, limitée à 1 000 caractères.");
        const int maxBytes = 512 * 1024;
        // Un octet de plus permet de détecter un fichier agrandi pendant la lecture.
        var buffer = new byte[maxBytes + 1];
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            FileSystemInfo[] entries;
            try { entries = new DirectoryInfo(pending.Pop()).GetFileSystemInfos(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { partial = true; continue; }
            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 && entry.LinkTarget is not null) continue;
                    if (entry is DirectoryInfo dir)
                    {
                        if (!FileSearch.DefaultExcludedDirectories.Contains(dir.Name)) pending.Push(dir.FullName);
                        continue;
                    }
                    if (scanned == 20_000) return new ProjectSearchResult(hits, true, scanned);
                    scanned++;
                    if (entry is FileInfo { Length: > maxBytes }) { partial = true; continue; }
                    using var stream = new FileStream(entry.FullName, FileMode.Open, FileAccess.Read,
                        FileShare.Read, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    int count = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken: ct);
                    if (count > maxBytes) { partial = true; continue; }
                    var decoded = TextFileService.Decode(buffer.AsSpan(0, count));
                    if (decoded is null || !decoded.Value.Text.Contains(query, comparison)) continue;
                    var text = TextFileService.NormalizeLineEndings(decoded.Value.Text);
                    if (CollectHits(entry.FullName, text, query, comparison, hits, ct))
                        return new ProjectSearchResult(hits, true, scanned);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { partial = true; }
            }
        }
        return new ProjectSearchResult(hits, partial, scanned);
    }, ct);

    private static bool CollectHits(string path, string text, string query, StringComparison comparison,
        List<TextSearchHit> hits, CancellationToken ct)
    {
        var content = text.AsSpan();
        int number = 0;
        foreach (var range in content.Split('\n'))
        {
            ct.ThrowIfCancellationRequested();
            number++;
            var line = content[range];
            for (int start = 0; start <= line.Length - query.Length;)
            {
                int offset = line[start..].IndexOf(query, comparison);
                if (offset < 0) break;
                int index = start + offset;
                int preview = Math.Max(0, index - 60);
                hits.Add(new(path, number, index + 1,
                    line.Slice(preview, Math.Min(240, line.Length - preview)).ToString()));
                if (hits.Count == 500) return true;
                start = index + query.Length;
            }
        }
        return false;
    }
}
