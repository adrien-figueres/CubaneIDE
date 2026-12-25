using System.IO.Compression;
using System.Text;
using Cubane.Core.Agents.Configuration;
using Cubane.Core.Files;

namespace Cubane.Core.Agents.ClaudeCode;

public sealed record ClaudeResource(string Name, string Source, string Location, bool Skill, bool Online = false, string Summary = "")
{
    public bool Matches(string? query) => (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(term => $"{Name} {Source} {Location} {Summary}".Contains(term, StringComparison.OrdinalIgnoreCase));
}

public sealed record ClaudeSearchResult(IReadOnlyList<ClaudeResource> Items, bool Incomplete);

/// <summary>Un catalogue en mémoire par fenêtre. Aucun contenu téléchargé n'est exécuté ou extrait à la consultation.</summary>
public sealed class ClaudeLibrary
{
    private const int MiB = 1024 * 1024;
    private const string Prefix = "skills-main/skills/";
    private static readonly HttpClient Client = new() { MaxResponseContentBufferSize = 48 * MiB, Timeout = TimeSpan.FromSeconds(45) };
    private byte[]? _archive;
    private static readonly HashSet<string> Formats = new(StringComparer.OrdinalIgnoreCase)
        { ".md", ".markdown", ".html", ".htm", ".svg", ".jsx", ".tsx", ".mmd", ".mermaid", ".txt", ".css", ".js", ".ts" };

    public static string ProfileSkills()
    {
        var user = AgentConfigurationCatalog.Files.First(f => f.ProviderId == ClaudeCodeProvider.ProviderId && f.Scope == AgentFileScope.User);
        return Path.Combine(Path.GetDirectoryName(user.ResolvePath(null, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))!, "skills");
    }

    public static string Destination(string project, bool skill) => skill
        ? Path.Combine(project, ".claude", "skills") : Path.Combine(project, ".cubane", "artifacts");

    public static ClaudeSearchResult Search(string root, bool skills, string source, CancellationToken ct = default)
    {
        AgentConfigurationEditor.EnsureNoLinks(root, true);
        var results = new List<ClaudeResource>();
        var pending = new Stack<string>();
        pending.Push(root);
        int visited = 0;
        bool incomplete = false;
        while (pending.TryPop(out var dir))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    ct.ThrowIfCancellationRequested();
                    if (++visited > 50000 || results.Count >= 1000) return new(results, true);
                    if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    if (entry is DirectoryInfo)
                    {
                        if (!FileSearch.DefaultExcludedDirectories.Contains(entry.Name)) pending.Push(entry.FullName);
                        continue;
                    }
                    if (skills ? entry.Name != "SKILL.md" :
                        !Formats.Contains(entry.Extension) || entry.Name == "SKILL.md" || entry.Name.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var name = skills ? new DirectoryInfo(dir).Name : entry.Name;
                    var summary = skills ? Description(() => File.OpenRead(entry.FullName)) : "";
                    results.Add(new(name, source + " · " + Path.GetRelativePath(root, entry.FullName), entry.FullName, skills, Summary: summary));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { incomplete = true; }
        }
        return new(results.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToArray(), incomplete);
    }

    // Extrait du frontmatter uniquement pour la recherche. Ne pas interpréter le YAML ni les instructions.
    private static string Description(Func<Stream> open)
    {
        using var stream = open();
        using var reader = new StreamReader(stream);
        Span<char> buffer = stackalloc char[2048];
        var lines = buffer[..reader.ReadBlock(buffer)].ToString().Split('\n');
        if (lines[0].Trim() != "---") return "";
        var text = new List<string>();
        foreach (var line in lines.Skip(1))
        {
            if (line.Trim() == "---") break;
            if (line.StartsWith("description:", StringComparison.Ordinal))
                text.Add(line[12..].Trim().Trim('"', '\'', '>', '|'));
            else if (text.Count != 0 && line.StartsWith(' ')) text.Add(line.Trim());
            else if (text.Count != 0) break;
        }
        return string.Join(" ", text).Trim();
    }

    public async Task<ClaudeSearchResult> BrowseAnthropicAsync(CancellationToken ct)
    {
        var bytes = await Client.GetByteArrayAsync("https://codeload.github.com/anthropics/skills/zip/refs/heads/main", ct).ConfigureAwait(false);
        return ReadCatalogue(bytes);
    }

    internal ClaudeSearchResult ReadCatalogue(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var entries = zip.Entries.Where(e => e.FullName.StartsWith(Prefix, StringComparison.Ordinal)
                && e.FullName.EndsWith("/SKILL.md", StringComparison.Ordinal) && e.FullName.Count(c => c == '/') == 3)
            .Select(e => new ClaudeResource(e.FullName.Split('/')[2], "GitHub · anthropics/skills", e.FullName, true, true, Description(e.Open)))
            .OrderBy(e => e.Name).ToArray();
        if (entries.Length == 0) throw new InvalidDataException("Aucune compétence reconnue dans le catalogue Anthropic.");
        _archive = bytes;
        return new(entries, false);
    }

    public ClaudePackage Prepare(ClaudeResource entry)
    {
        ClaudeProjectDirectory.CheckName(entry.Name);
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        void Include(string relative, long length, Func<Stream> open)
        {
            foreach (var part in relative.Split('/')) ClaudeProjectDirectory.CheckName(part);
            if (files.Count >= 500 || length < 0 || length > 24 * MiB - total)
                throw new InvalidDataException("Import limité à 500 fichiers et 24 Mio.");
            total += length;
            using var stream = open();
            var data = new byte[length];
            stream.ReadExactly(data);
            if (stream.ReadByte() != -1 || !files.TryAdd(relative, data))
                throw new InvalidDataException("Fichier modifié pendant la lecture ou nom en double.");
        }
        if (entry.Online)
        {
            using var zip = new ZipArchive(new MemoryStream(_archive ?? throw new InvalidOperationException("Rechargez le catalogue.")));
            var prefix = Prefix + entry.Name + "/";
            foreach (var file in zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal) && e.Name != ""))
            {
                if (((file.ExternalAttributes >> 16) & 0xf000) == 0xa000) throw new InvalidDataException("Lien dans l’archive.");
                Include(file.FullName[prefix.Length..], file.Length, file.Open);
            }
        }
        else
        {
            AgentConfigurationEditor.EnsureNoLinks(entry.Location);
            if (entry.Skill)
            {
                var root = Path.GetDirectoryName(entry.Location)!;
                var pending = new Stack<string>();
                pending.Push(root);
                int visited = 0;
                while (pending.TryPop(out var directory))
                {
                    foreach (var file in new DirectoryInfo(directory).EnumerateFileSystemInfos())
                    {
                        if (++visited > 1000) throw new InvalidDataException("Dossier de compétence trop volumineux.");
                        if (file.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new InvalidDataException("Lien dans la compétence.");
                        if (file is DirectoryInfo)
                        {
                            if (file.Name != ".git") pending.Push(file.FullName);
                        }
                        else if (file is FileInfo info)
                            Include(Path.GetRelativePath(root, file.FullName).Replace(Path.DirectorySeparatorChar, '/'), info.Length, info.OpenRead);
                    }
                }
            }
            else
            {
                var info = new FileInfo(entry.Location);
                if (!Formats.Contains(info.Extension) || info.Name != entry.Name) throw new InvalidDataException("Format non pris en charge.");
                Include(info.Name, info.Length, info.OpenRead);
            }
        }
        if (!files.TryGetValue(entry.Skill ? "SKILL.md" : entry.Name, out var main) || main.Length == 0 || main.Contains((byte)0))
            throw new InvalidDataException("Source vide, binaire ou SKILL.md absent.");
        var preview = new UTF8Encoding(false, true).GetString(main);
        return new ClaudePackage(entry, files, preview.Length <= 32000 ? preview : preview[..32000] + "\n… Aperçu tronqué");
    }
}

public sealed class ClaudePackage
{
    private readonly ClaudeResource entry;
    private readonly Dictionary<string, byte[]> files;
    private readonly string preview;

    internal ClaudePackage(ClaudeResource entry, Dictionary<string, byte[]> files, string preview)
        => (this.entry, this.files, this.preview) = (entry, files, preview);
    public ClaudeResource Entry => entry;
    public string Preview => preview;
    public IReadOnlyCollection<string> Paths => files.Keys;

    public string ReadSource(string relative)
    {
        var data = files[relative];
        if (data.Contains((byte)0)) return $"Fichier binaire · {data.Length:N0} octets";
        var text = new UTF8Encoding(false, true).GetString(data);
        return text.Length <= 64000 ? text : text[..64000] + "\n… Aperçu tronqué";
    }

    public string Target(string project)
    {
        if (!Directory.Exists(project)) throw new DirectoryNotFoundException("Choisissez un dossier de projet existant.");
        var path = Path.Combine(ClaudeLibrary.Destination(project, entry.Skill), entry.Name);
        AgentConfigurationEditor.EnsureNoLinks(path, true);
        return path;
    }

    public void Install(string project)
    {
        var target = Target(project);
        if (Directory.Exists(target) || File.Exists(target)) throw new IOException("Ce nom existe déjà dans le projet. Aucun remplacement.");
        var parent = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, $".cubane-{Guid.NewGuid():N}.tmp");
        if (!entry.Skill)
        {
            try
            {
                using (var stream = new FileStream(staging, FileMode.CreateNew)) stream.Write(files[entry.Name]);
                File.Move(staging, target, false);
            }
            finally { if (File.Exists(staging)) File.Delete(staging); }
            return;
        }

        Directory.CreateDirectory(staging);
        try
        {
            foreach (var (relative, bytes) in files)
            {
                var path = Path.Combine(staging, relative);
                AgentConfigurationEditor.EnsureNoLinks(path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var stream = new FileStream(path, FileMode.CreateNew);
                stream.Write(bytes);
            }
            Directory.Move(staging, target);
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
    }
}
