using Cubane.Core.Files;

namespace Cubane.Core.Projects;

public sealed record ProjectScript(string RelativePath, string FullPath);
public sealed record ProjectScriptSet(IReadOnlyList<ProjectScript> Scripts, string? Warning);

/// <summary>Catalogue de consultation des scripts, sans exécution ni attribution à un auteur.</summary>
public static class ProjectScripts
{
    public const int MaxEntries = 50_000;
    public const int MaxScripts = 500;
    public const int MaxDepth = 32;

    public static ProjectScriptSet Scan(string root)
    {
        var scripts = new List<ProjectScript>();
        var pending = new Queue<(string Path, int Depth)>();
        pending.Enqueue((Path.GetFullPath(root), 0));
        var visited = 0;
        string? warning = null;
        while (pending.TryDequeue(out var directory))
        {
            try
            {
                // Ne pas suivre non plus une racine ou un dossier devenu un lien depuis son relevé.
                if ((File.GetAttributes(directory.Path) & FileAttributes.ReparsePoint) != 0)
                    continue;
                foreach (var entry in Directory.EnumerateFileSystemEntries(directory.Path))
                {
                    if (++visited > MaxEntries || scripts.Count >= MaxScripts)
                        return Result("Liste des scripts partielle : limite de 50 000 entrées ou 500 scripts atteinte.");
                    var attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (FileSearch.DefaultExcludedDirectories.Contains(Path.GetFileName(entry)) ||
                            Path.GetFileName(entry).Equals("dist", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (directory.Depth < MaxDepth)
                            pending.Enqueue((entry, directory.Depth + 1));
                        else
                            warning = "Liste des scripts partielle : profondeur maximale de 32 dossiers atteinte.";
                    }
                    else if (Path.GetExtension(entry).ToLowerInvariant() is ".ps1" or ".bat" or ".sh")
                        scripts.Add(new ProjectScript(Path.GetRelativePath(root, entry), entry));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                warning = "Liste des scripts partielle : certains fichiers ou dossiers sont inaccessibles.";
            }
        }
        return Result(warning);

        ProjectScriptSet Result(string? message) => new(
            scripts.OrderBy(s => s.RelativePath, StringComparer.OrdinalIgnoreCase).ToArray(), message);
    }
}
