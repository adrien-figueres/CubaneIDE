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

            string[] files, subdirs;
            try
            {
                files = Directory.GetFiles(dir);
                subdirs = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue; // dossier inaccessible : ignoré
            }

            foreach (var file in files.Order(StringComparer.OrdinalIgnoreCase))
            {
                var relative = Path.GetRelativePath(root, file);
                if (terms.All(t => relative.Contains(t, StringComparison.OrdinalIgnoreCase)))
                {
                    yield return file;
                    if (++count >= maxResults)
                        yield break;
                }
            }

            foreach (var sub in subdirs.OrderDescending(StringComparer.OrdinalIgnoreCase))
            {
                if (!DefaultExcludedDirectories.Contains(Path.GetFileName(sub)))
                    pending.Push(sub);
            }
        }
    }
}
