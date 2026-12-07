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
        var hits = new List<TextSearchHit>(); var partial = false; var scanned = 0;
        if (string.IsNullOrEmpty(query)) return new ProjectSearchResult(hits, false, 0);
        if (query.Length > 1000 || query.Contains('\n') || query.Contains('\r')) throw new ArgumentException("Recherche sur une ligne, limitée à 1 000 caractères.");
        var pending = new Stack<string>(); pending.Push(root);
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            FileSystemInfo[] entries;
            try { entries = new DirectoryInfo(pending.Pop()).GetFileSystemInfos(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { partial = true; continue; }
            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.LinkTarget is not null) continue;
                if (entry is DirectoryInfo dir) { if (!FileSearch.DefaultExcludedDirectories.Contains(dir.Name)) pending.Push(dir.FullName); continue; }
                if (++scanned > 20_000) return new ProjectSearchResult(hits, true, scanned - 1);
                try
                {
                    var loaded = await TextFileService.LoadAsync(entry.FullName, 512 * 1024, ct);
                    if (loaded is FileLoadResult.TooLarge) { partial = true; continue; }
                    if (loaded is not FileLoadResult.Text text) continue;
                    var lines = text.Content.Split('\n');
                    for (var line = 0; line < lines.Length; line++)
                    {
                        for (var start = 0; start <= lines[line].Length - query.Length;)
                        {
                            var index = lines[line].IndexOf(query, start, matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
                            if (index < 0) break;
                            hits.Add(new(entry.FullName, line + 1, index + 1, lines[line].Substring(Math.Max(0, index - 60), Math.Min(240, lines[line].Length - Math.Max(0, index - 60)))));
                            if (hits.Count == 500) return new ProjectSearchResult(hits, true, scanned);
                            start = index + query.Length;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { partial = true; }
            }
        }
        return new ProjectSearchResult(hits, partial, scanned);
    }, ct);
}
