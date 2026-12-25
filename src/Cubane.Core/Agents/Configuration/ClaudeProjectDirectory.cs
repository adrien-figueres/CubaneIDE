using Cubane.Core.Files;

namespace Cubane.Core.Agents.Configuration;

public sealed record ClaudeDirectoryEntry(string Path, string Name, bool IsDirectory, bool IsLink)
{
    public string Label => $"{(IsLink ? "Lien (non suivi)" : IsDirectory ? "Dossier" : "Fichier")} · {Name}";
}

public sealed record ClaudeDirectoryListing(bool Exists, IReadOnlyList<ClaudeDirectoryEntry> Entries, bool Truncated);

/// <summary>Consultation et créations explicitement demandées, limitées au .claude du projet.</summary>
public sealed class ClaudeProjectDirectory
{
    public const int MaxEntries = 1000;
    public const string DocumentationUrl = "https://code.claude.com/docs/en/claude-directory";
    public string ProjectDirectory { get; }
    public string Root { get; }

    public ClaudeProjectDirectory(string projectDirectory)
    {
        ProjectDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectDirectory));
        if (!Directory.Exists(ProjectDirectory)) throw new DirectoryNotFoundException("Le dossier du projet est introuvable.");
        Root = Path.Combine(ProjectDirectory, ".claude");
    }

    public void ValidatePath(string path, bool allowDirectory = true)
    {
        if (!FileSystemOperations.IsSameOrChild(path, Root))
            throw new InvalidOperationException("Le chemin doit rester dans le dossier .claude du projet.");
        AgentConfigurationEditor.EnsureNoLinks(path, allowDirectory);
    }

    public string ChildPath(string parent, string name)
    {
        ValidatePath(parent);
        CheckName(name);
        var path = Path.GetFullPath(Path.Combine(parent, name));
        ValidatePath(path);
        return path;
    }

    internal static void CheckName(string name)
    {
        if (FileSystemOperations.ValidateName(name) is { } error) throw new InvalidOperationException(error);
        // Ces noms sont également refusés sous Linux afin de rester portables vers Windows.
        var stem = name.Split('.')[0];
        if (name.Any(char.IsControl) || stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && stem[3] is >= '1' and <= '9'))
            throw new InvalidOperationException("Ce nom n’est pas compatible avec Windows et Linux.");
    }

    public ClaudeDirectoryListing List(string directory)
    {
        ValidatePath(directory);
        if (File.Exists(directory)) throw new InvalidOperationException("Un fichier existe à la place du dossier attendu.");
        if (!Directory.Exists(directory)) return new(false, [], false);
        // Un seul niveau, sans récursion ni lecture des fichiers ; pas de suivi des liens.
        var entries = new List<ClaudeDirectoryEntry>();
        var truncated = false;
        foreach (var path in Directory.EnumerateFileSystemEntries(directory))
        {
            if (entries.Count == MaxEntries) { truncated = true; break; }
            var attributes = File.GetAttributes(path);
            entries.Add(new(path, Path.GetFileName(path), (attributes & FileAttributes.Directory) != 0,
                (attributes & FileAttributes.ReparsePoint) != 0));
        }
        return new(true, entries.OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(), truncated);
    }

    public void CreateRoot()
    {
        ValidatePath(Root);
        if (File.Exists(Root)) throw new InvalidOperationException("Un fichier .claude existe à la place du dossier attendu.");
        Directory.CreateDirectory(Root);
    }

    public string CreateFolder(string parent, string name)
    {
        var path = ChildPath(parent, name);
        if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("Créez ou ouvrez le dossier parent avant de continuer.");
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException("Un élément de ce nom existe déjà.");
        Directory.CreateDirectory(path);
        return path;
    }

    public AgentConfigurationFile DefinitionFor(string path)
    {
        ValidatePath(path, allowDirectory: false);
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var relative = Path.GetRelativePath(ProjectDirectory, path).Replace(Path.DirectorySeparatorChar, '/');
        var kind = extension == ".md" ? AgentFileKind.Instructions : AgentFileKind.Text;
        // Les réglages natifs conservent leur documentation et leur rôle précis.
        return AgentConfigurationCatalog.Files.FirstOrDefault(f => f.ProviderId == "claude-code" && f.Scope == AgentFileScope.Project && f.RelativePath == relative)
            ?? new("claude-code", "Claude Code", relative, AgentFileScope.Project, kind,
                "Fichier du dossier .claude du projet. Sa prise en compte dépend de son emplacement, de son format et de la version de Claude Code.", DocumentationUrl);
    }
}
