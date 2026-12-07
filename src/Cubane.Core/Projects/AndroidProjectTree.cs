namespace Cubane.Core.Projects;

public enum AndroidTreeKind { Project, Module, Manifests, Sources, Packages, Directory, File, Gradle }

/// <summary>Projection logique du disque ; les groupes ne sont jamais des cibles de mutation.</summary>
public sealed record AndroidTreeEntry(string Name, string Path, AndroidTreeKind Kind)
{
    public bool IsDirectory => Kind != AndroidTreeKind.File;
    public bool IsVirtual => Kind is not (AndroidTreeKind.File or AndroidTreeKind.Directory or AndroidTreeKind.Packages);
}

/// <summary>Vue Android conventionnelle, sans exécuter Gradle ni modifier le projet.</summary>
public static class AndroidProjectTree
{
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
        { "build", ".gradle", ".git", ".idea", "node_modules", "bin", "obj", "src" };

    public static AndroidTreeEntry Root(string path) => new(System.IO.Path.GetFileName(path), path, AndroidTreeKind.Project);

    public static IReadOnlyList<AndroidTreeEntry> Children(AndroidTreeEntry entry)
    {
        var path = entry.Path;
        switch (entry.Kind)
        {
            case AndroidTreeKind.Project:
                var modules = FindModules(path).ToList();
                return modules.Select(m => new AndroidTreeEntry(m == path ? System.IO.Path.GetFileName(m)
                        : System.IO.Path.GetRelativePath(path, m).Replace(System.IO.Path.DirectorySeparatorChar, ':'), m, AndroidTreeKind.Module))
                    .Append(new("Scripts Gradle", path, AndroidTreeKind.Gradle)).ToList();
            case AndroidTreeKind.Module:
                var groups = new List<AndroidTreeEntry>();
                var src = System.IO.Path.Combine(path, "src");
                if (!Directory.Exists(src)) return groups;
                var sets = Directories(src).OrderBy(p => System.IO.Path.GetFileName(p) == "main" ? 0 : 1).ToList();
                if (sets.Any(p => File.Exists(System.IO.Path.Combine(p, "AndroidManifest.xml"))))
                    groups.Add(new("manifests", path, AndroidTreeKind.Manifests));
                foreach (var set in sets)
                {
                    var name = System.IO.Path.GetFileName(set);
                    var suffix = name == "main" ? "" : $" ({name})";
                    if (new[] { "java", "kotlin" }.Any(n => Directory.Exists(System.IO.Path.Combine(set, n))))
                        groups.Add(new("kotlin + java" + suffix, set, AndroidTreeKind.Sources));
                    foreach (var dir in Directories(set).Where(d => System.IO.Path.GetFileName(d) is not ("java" or "kotlin")))
                        groups.Add(new(System.IO.Path.GetFileName(dir) + suffix, dir, AndroidTreeKind.Directory));
                }
                return groups;
            case AndroidTreeKind.Manifests:
                return Directories(System.IO.Path.Combine(path, "src"))
                    .Select(p => new AndroidTreeEntry($"AndroidManifest.xml ({System.IO.Path.GetFileName(p)})",
                        System.IO.Path.Combine(p, "AndroidManifest.xml"), AndroidTreeKind.File))
                    .Where(e => File.Exists(e.Path)).ToList();
            case AndroidTreeKind.Sources:
                var packages = new[] { "java", "kotlin" }.Select(n => System.IO.Path.Combine(path, n)).Where(Directory.Exists)
                    .SelectMany(p => PackageChildren(p).Select(e => (Entry: e, Language: System.IO.Path.GetFileName(p)))).ToList();
                return packages.Select(p => packages.Count(other => other.Entry.Name == p.Entry.Name) > 1
                        ? p.Entry with { Name = $"{p.Entry.Name} ({p.Language})" } : p.Entry)
                    .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
            case AndroidTreeKind.Packages:
                return PackageChildren(path);
            case AndroidTreeKind.Gradle:
                var roots = new[] { path }.Concat(FindModules(path)).Distinct().ToList();
                var files = roots.SelectMany(Files).Where(p => IsGradleFile(System.IO.Path.GetFileName(p)))
                    .Concat(Files(System.IO.Path.Combine(path, "gradle")).Where(p => p.EndsWith(".toml", StringComparison.OrdinalIgnoreCase)))
                    .Concat(Files(System.IO.Path.Combine(path, "gradle", "wrapper")).Where(p => p.EndsWith(".properties", StringComparison.OrdinalIgnoreCase)))
                    .Distinct().Order(StringComparer.OrdinalIgnoreCase);
                return files.Select(p => new AndroidTreeEntry(System.IO.Path.GetRelativePath(path, p), p, AndroidTreeKind.File)).ToList();
            case AndroidTreeKind.Directory:
                return Directories(path).Select(d => new AndroidTreeEntry(System.IO.Path.GetFileName(d), d, AndroidTreeKind.Directory))
                    .Concat(Files(path).Select(f => new AndroidTreeEntry(System.IO.Path.GetFileName(f), f, AndroidTreeKind.File))).ToList();
            default:
                return [];
        }
    }

    private static bool IsGradleFile(string name) => name.EndsWith(".gradle", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".gradle.kts", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".pro", StringComparison.OrdinalIgnoreCase)
        || name is "gradle.properties" or "local.properties" or "gradlew" or "gradlew.bat";

    private static IReadOnlyList<AndroidTreeEntry> PackageChildren(string path)
    {
        var result = new List<AndroidTreeEntry>();
        foreach (var directory in Directories(path))
        {
            var current = directory;
            var name = System.IO.Path.GetFileName(current);
            // Compacter les packages vides intermédiaires sans suivre les liens.
            for (var depth = 0; depth < 32 && Files(current).Length == 0; depth++)
            {
                var children = Directories(current);
                if (children.Length != 1) break;
                current = children[0];
                name += "." + System.IO.Path.GetFileName(current);
            }
            result.Add(new(name, current, AndroidTreeKind.Packages));
        }
        result.AddRange(Files(path).Select(f => new AndroidTreeEntry(System.IO.Path.GetFileName(f), f, AndroidTreeKind.File)));
        return result;
    }

    private static IEnumerable<string> FindModules(string root)
    {
        var pending = new Queue<(string Path, int Depth)>();
        pending.Enqueue((root, 0));
        var visited = 0;
        while (pending.Count > 0 && visited++ < 5000)
        {
            var (path, depth) = pending.Dequeue();
            if (Directory.Exists(System.IO.Path.Combine(path, "src"))
                && (File.Exists(System.IO.Path.Combine(path, "build.gradle"))
                    || File.Exists(System.IO.Path.Combine(path, "build.gradle.kts"))
                    || File.Exists(System.IO.Path.Combine(path, "src", "main", "AndroidManifest.xml"))))
            {
                yield return path;
                continue;
            }
            if (depth >= 4) continue;
            foreach (var child in Directories(path).Where(p => !Excluded.Contains(System.IO.Path.GetFileName(p))
                         && !System.IO.Path.GetFileName(p).StartsWith('.')))
                pending.Enqueue((child, depth + 1));
        }
    }

    private static string[] Directories(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.GetDirectories(path)
                .Where(p => (File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0)
                .Order(StringComparer.OrdinalIgnoreCase).ToArray() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static string[] Files(string path)
    {
        try { return Directory.Exists(path) ? Directory.GetFiles(path).Order(StringComparer.OrdinalIgnoreCase).ToArray() : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }
}
