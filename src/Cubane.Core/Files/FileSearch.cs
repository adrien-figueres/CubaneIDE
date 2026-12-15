namespace Cubane.Core.Files;

/// <summary>Recherche de fichiers par nom dans un dossier de projet.</summary>
public static class FileSearch
{
    /// <summary>Dossiers lourds ou générés ignorés par défaut (liste provisoire, à rendre configurable).</summary>
    public static readonly IReadOnlySet<string> DefaultExcludedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".hg", ".svn", ".vs", ".idea", "node_modules", "bin", "obj", "build", ".gradle", "__pycache__", ".venv",
    };

    public static IEnumerable<string> FindByName(string root, string query, int maxResults = 200, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query) || !Directory.Exists(root))
            yield break;

        var terms = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var count = 0;
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0 && count < maxResults)
        {
            ct.ThrowIfCancellationRequested();
            var dir = pending.Pop();

            string[] files;
            try
            {
                files = Directory.GetFiles(dir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue; // dossier inaccessible : ignoré
            }

            var prefix = dir == root ? "" : Path.GetRelativePath(root, dir) + Path.DirectorySeparatorChar;
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                var relative = string.Concat(prefix, Path.GetFileName(file.AsSpan()));
                if (Matches(relative, terms))
                {
                    yield return file;
                    if (++count >= maxResults)
                        yield break;
                }
            }

            try
            {
                // Ne pas suivre les liens ou jonctions qui peuvent remonter vers un parent.
                var subdirs = new DirectoryInfo(dir).GetDirectories();
                Array.Sort(subdirs, static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
                for (int i = subdirs.Length - 1; i >= 0; i--)
                {
                    ct.ThrowIfCancellationRequested();
                    var sub = subdirs[i];
                    if (DefaultExcludedDirectories.Contains(sub.Name)) continue;
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0 && sub.LinkTarget is not null) continue;
                    pending.Push(Path.Combine(dir, sub.Name));
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { continue; }
        }
    }

    private static bool Matches(string path, string[] terms)
    {
        foreach (var term in terms)
            if (!path.Contains(term, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
