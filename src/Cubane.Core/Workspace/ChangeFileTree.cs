namespace Cubane.Core.Workspace;

/// <summary>Projection des relevés en dossiers, sans accès au disque ni résolution des chemins.</summary>
public sealed class ChangeFileTree
{
    public string Name { get; }
    public string RelativePath { get; }
    public FileChange? File { get; }
    public bool IsDirectory => File is null;
    public int FileCount { get; private set; }
    public List<ChangeFileTree> Children { get; } = [];

    private ChangeFileTree(string name, string path, FileChange? file = null)
    { Name = name; RelativePath = path; File = file; FileCount = file is null ? 0 : 1; }

    public static IReadOnlyList<ChangeFileTree> Build(IEnumerable<FileChange> files, string? query = null, FileChangeKind? kind = null)
    {
        var root = new ChangeFileTree("", "");
        var folders = new Dictionary<string, ChangeFileTree>(StringComparer.Ordinal) { [""] = root };
        query = query?.Trim().Replace('\\', '/');
        foreach (var file in files.Where(f => (!kind.HasValue || f.Kind == kind) &&
                     (string.IsNullOrEmpty(query) || f.RelativePath.Replace('\\', '/').Contains(query, StringComparison.OrdinalIgnoreCase)))
                     .OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase))
        {
            var parts = file.RelativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            var parent = root;
            parent.FileCount++;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                var path = parent.RelativePath.Length == 0 ? parts[i] : parent.RelativePath + "/" + parts[i];
                if (!folders.TryGetValue(path, out var folder))
                {
                    folder = new ChangeFileTree(parts[i], path);
                    folders.Add(path, folder); parent.Children.Add(folder);
                }
                folder.FileCount++; parent = folder;
            }
            parent.Children.Add(new ChangeFileTree(parts[^1], file.RelativePath, file));
        }
        foreach (var folder in folders.Values)
            folder.Children.Sort((a, b) => a.IsDirectory != b.IsDirectory ? (a.IsDirectory ? -1 : 1) :
                StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        return root.Children;
    }
}
