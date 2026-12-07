using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cubane.Core.Files.FileIcons;

/// <summary>
/// Choix de l'icône d'un fichier ou d'un dossier selon les correspondances du thème d'icônes « Material Icon Theme »
/// (MIT, material-extensions/vscode-material-icon-theme), reprises de sa version publiée et réduites par
/// <c>material-icons.json</c>. Renvoie le nom du fichier SVG (sans extension) ; les SVG sont dans Cubane.App.
/// Règles de VS Code : nom de fichier, puis extension la plus longue (« d.ts » avant « ts »), puis icône par défaut.
/// </summary>
public sealed class FileIconTheme
{
    private const string ResourceName = "Cubane.Core.Files.FileIcons.material-icons.json";
    private static readonly Lazy<FileIconTheme> LazyDefault = new(() => Load(typeof(FileIconTheme).Assembly.GetManifestResourceStream(ResourceName)
        ?? throw new InvalidOperationException($"Ressource introuvable : {ResourceName}")));

    /// <summary>Thème intégré à Cubane.</summary>
    public static FileIconTheme Default => LazyDefault.Value;

    private readonly Mapping _map;

    private FileIconTheme(Mapping map) => _map = map;

    /// <summary>Lit un fichier de correspondances au format de <c>material-icons.json</c>.</summary>
    public static FileIconTheme Load(Stream json)
    {
        var map = JsonSerializer.Deserialize<Mapping>(json) ?? throw new InvalidDataException("Correspondances d'icônes illisibles.");
        map.Normalize();
        return new FileIconTheme(map);
    }

    /// <summary>Source des icônes (nom, version, licence), pour l'affichage des mentions.</summary>
    public string Source => _map.Source ?? string.Empty;

    /// <summary>Icône d'un fichier.</summary>
    /// <param name="light">Thème clair : variante claire de l'icône si elle existe.</param>
    public string ForFile(string? path, bool light = false)
    {
        var name = Path.GetFileName(path ?? string.Empty).ToLowerInvariant();
        if (name.Length == 0)
            return _map.File;
        if (Lookup(m => m.FileNames, name, light) is { } byName)
            return byName;
        // « composant.spec.ts » : « composant.spec.ts », puis « spec.ts », puis « ts ».
        for (var dot = name.IndexOf('.'); dot >= 0; dot = name.IndexOf('.', dot + 1))
        {
            var extension = name[(dot + 1)..];
            if (extension.Length > 0 && Lookup(m => m.FileExtensions, extension, light) is { } byExtension)
                return byExtension;
        }
        return _map.File;
    }

    /// <summary>Icône d'un dossier, ouvert ou fermé ; <paramref name="isRoot"/> pour le dossier du projet.</summary>
    public string ForFolder(string? path, bool expanded, bool isRoot = false, bool light = false)
    {
        if (isRoot)
            return expanded ? _map.RootFolderExpanded : _map.RootFolder;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path ?? string.Empty)).ToLowerInvariant();
        if (name.Length > 0 && Lookup(m => expanded ? m.FolderNamesExpanded : m.FolderNames, name, light) is { } byName)
            return byName;
        return expanded ? _map.FolderExpanded : _map.Folder;
    }

    private string? Lookup(Func<Names, Dictionary<string, string>> table, string key, bool light)
    {
        if (light && _map.Light is { } lightNames && table(lightNames).TryGetValue(key, out var lightIcon))
            return lightIcon;
        return table(_map).TryGetValue(key, out var icon) ? icon : null;
    }

    private class Names
    {
        [JsonPropertyName("fileExtensions")] public Dictionary<string, string> FileExtensions { get; set; } = [];
        [JsonPropertyName("fileNames")] public Dictionary<string, string> FileNames { get; set; } = [];
        [JsonPropertyName("folderNames")] public Dictionary<string, string> FolderNames { get; set; } = [];
        [JsonPropertyName("folderNamesExpanded")] public Dictionary<string, string> FolderNamesExpanded { get; set; } = [];

        /// <summary>Clés en minuscules : la recherche ignore la casse, comme VS Code.</summary>
        public void Normalize()
        {
            FileExtensions = Lower(FileExtensions);
            FileNames = Lower(FileNames);
            FolderNames = Lower(FolderNames);
            FolderNamesExpanded = Lower(FolderNamesExpanded);
        }

        private static Dictionary<string, string> Lower(Dictionary<string, string> map)
        {
            var result = new Dictionary<string, string>(map.Count, StringComparer.Ordinal);
            foreach (var (key, value) in map)
                result.TryAdd(key.ToLowerInvariant(), value);
            return result;
        }
    }

    private sealed class Mapping : Names
    {
        [JsonPropertyName("source")] public string? Source { get; set; }
        [JsonPropertyName("file")] public string File { get; set; } = "file";
        [JsonPropertyName("folder")] public string Folder { get; set; } = "folder";
        [JsonPropertyName("folderExpanded")] public string FolderExpanded { get; set; } = "folder-open";
        [JsonPropertyName("rootFolder")] public string RootFolder { get; set; } = "folder-root";
        [JsonPropertyName("rootFolderExpanded")] public string RootFolderExpanded { get; set; } = "folder-root-open";
        [JsonPropertyName("light")] public Names? Light { get; set; }

        public new void Normalize()
        {
            base.Normalize();
            Light?.Normalize();
        }
    }
}
