using System.ComponentModel;
using System.Text.RegularExpressions;
using Cubane.Core.Versioning;

namespace Cubane.Core.Agents.Catalog;

/// <summary>Installation trouvée sur la machine pour une fiche du catalogue.</summary>
public sealed record CliInstallation
{
    public required string Path { get; init; }
    /// <summary>Cible réelle si <see cref="Path"/> est un lien symbolique.</summary>
    public string? ResolvedPath { get; init; }
    /// <summary>Première ligne de la sortie de version, telle quelle.</summary>
    public string? VersionText { get; init; }
    /// <summary>Version extraite et comparable (SemVer), ou null si le format n'est pas reconnu.</summary>
    public SemanticVersion? Version { get; init; }
    public InstallKind Origin { get; init; }
    /// <summary>Chemin imposé par l'utilisateur dans les réglages.</summary>
    public bool IsForced { get; init; }
    /// <summary>Vrai si le fichier n'existe pas (chemin imposé introuvable).</summary>
    public bool Missing { get; init; }
    /// <summary>Faux si le nom est générique et que la sortie de version ne confirme pas l'identité de l'outil.</summary>
    public bool Identified { get; init; } = true;
    public string? Error { get; init; }
}

/// <summary>Résultat de la détection locale d'une fiche. La première installation est celle qu'utilise Cubane.</summary>
public sealed record AgentCliDetection(string EntryId, IReadOnlyList<CliInstallation> Installations, DateTimeOffset CheckedAt, string? Error = null)
{
    public bool Installed => Installations.Any(i => !i.Missing);
    public CliInstallation? Selected => Installations.Count > 0 ? Installations[0] : null;
    public bool HasMultiple => Installations.Count > 1;
}

/// <summary>Accès au système utilisé par la détection, remplaçable dans les tests.</summary>
public sealed record DetectorEnvironment(
    bool IsWindows,
    Func<string, string?> GetVariable,
    Func<string, bool> FileExists,
    Func<string, string?> ResolveLink,
    string HomeDirectory)
{
    public static DetectorEnvironment Current { get; } = new(
        OperatingSystem.IsWindows(),
        Environment.GetEnvironmentVariable,
        File.Exists,
        path =>
        {
            try
            {
                return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        },
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    public string Os => IsWindows ? "windows" : "linux";
    public StringComparer PathComparer => IsWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}

/// <summary>
/// Détection locale des CLI du catalogue (§3.3.2) : PATH et emplacements documentés, chemin imposé, version et origine.
/// Ne lance ni installation, ni connexion, ni session ; chaque commande de version est bornée dans le temps
/// et ses erreurs restent propres à l'installation concernée.
/// </summary>
public sealed partial class AgentCliDetector(
    DetectorEnvironment? environment = null,
    Func<string, IReadOnlyList<string>, TimeSpan, CancellationToken, Task<CliProcess.Result>>? runVersion = null,
    TimeSpan? timeout = null)
{
    private readonly DetectorEnvironment _env = environment ?? DetectorEnvironment.Current;
    private readonly Func<string, IReadOnlyList<string>, TimeSpan, CancellationToken, Task<CliProcess.Result>> _run =
        runVersion ?? ((exe, args, t, ct) => CliProcess.RunAsync(exe, args, t, ct));
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(10);

    /// <summary>Nombre maximal d'installations examinées par fiche.</summary>
    public const int MaxCandidates = 8;

    /// <summary>
    /// Chemins candidats, sans doublon : chemin imposé d'abord, puis chaque correspondance du PATH, puis les emplacements documentés.
    /// </summary>
    public IReadOnlyList<string> FindCandidates(AgentCliEntry entry, string? forcedPath = null)
    {
        var seen = new HashSet<string>(_env.PathComparer);
        var result = new List<string>();
        void Add(string path)
        {
            if (result.Count < MaxCandidates && seen.Add(path))
                result.Add(path);
        }

        var pathValue = _env.GetVariable("PATH") ?? string.Empty;
        var directories = pathValue.Split(_env.IsWindows ? ';' : ':', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Trim().Trim('"'))
            .Concat(DocumentedDirectories(entry))
            .Where(d => d.Length > 0)
            .ToList();
        foreach (var name in entry.Executables)
        {
            foreach (var dir in directories)
            {
                foreach (var ext in Extensions(name))
                {
                    var candidate = Join(dir, name + ext);
                    if (candidate.IndexOfAny(['\0', '"', '<', '>', '|']) < 0 && _env.FileExists(candidate))
                        Add(candidate);
                }
            }
        }
        if (!string.IsNullOrWhiteSpace(forcedPath))
        {
            result.RemoveAll(p => _env.PathComparer.Equals(p, forcedPath));
            result.Insert(0, forcedPath);
        }
        return result;
    }

    private IEnumerable<string> Extensions(string name)
    {
        if (!_env.IsWindows || System.IO.Path.HasExtension(name))
            return [string.Empty];
        var pathext = _env.GetVariable("PATHEXT");
        return (string.IsNullOrWhiteSpace(pathext) ? ".COM;.EXE;.BAT;.CMD" : pathext)
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            // Les scripts PowerShell npm (.ps1) ne sont pas lançables directement : on garde .cmd et .exe.
            .Where(e => !e.Equals(".PS1", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Dossiers documentés : ceux de la fiche, puis les dossiers par défaut des gestionnaires qu'elle cite.</summary>
    public IEnumerable<string> DocumentedDirectories(AgentCliEntry entry)
    {
        foreach (var location in entry.LocationsFor(_env.Os))
            yield return Expand(location);
        var kinds = entry.InstallMethods.Select(m => m.Kind).ToHashSet();
        if (_env.IsWindows && kinds.Contains(InstallKind.Npm) && _env.GetVariable("APPDATA") is { Length: > 0 } appData)
            yield return Join(appData, "npm");
        if (kinds.Contains(InstallKind.Pipx) || kinds.Contains(InstallKind.Uv))
            yield return Expand(_env.IsWindows ? "%USERPROFILE%\\.local\\bin" : "~/.local/bin");
    }

    /// <summary>Concatène selon le séparateur du système décrit par l'environnement (et non celui de la machine de test).</summary>
    private string Join(string directory, string name)
    {
        var separator = _env.IsWindows ? '\\' : '/';
        return directory.TrimEnd('\\', '/') + separator + name;
    }

    /// <summary>Développe « ~ » et les variables %NOM% ; le séparateur est adapté au système.</summary>
    public string Expand(string path)
    {
        var expanded = VariablePattern().Replace(path, m => _env.GetVariable(m.Groups[1].Value) ?? m.Value);
        if (expanded == "~" || expanded.StartsWith("~/", StringComparison.Ordinal) || expanded.StartsWith("~\\", StringComparison.Ordinal))
            expanded = _env.HomeDirectory + expanded[1..];
        var separator = _env.IsWindows ? '\\' : '/';
        return expanded.Replace(_env.IsWindows ? '/' : '\\', separator);
    }

    [GeneratedRegex(@"%([A-Za-z_][A-Za-z0-9_]*)%")]
    private static partial Regex VariablePattern();

    public async Task<AgentCliDetection> DetectAsync(AgentCliEntry entry, string? forcedPath = null, CancellationToken ct = default)
    {
        var installations = new List<CliInstallation>();
        foreach (var path in FindCandidates(entry, forcedPath))
        {
            ct.ThrowIfCancellationRequested();
            var isForced = !string.IsNullOrWhiteSpace(forcedPath) && _env.PathComparer.Equals(path, forcedPath);
            installations.Add(await InspectAsync(entry, path, isForced, ct).ConfigureAwait(false));
        }
        // Le chemin imposé reste en tête ; ensuite les installations utilisables avant celles en erreur, ordre du PATH conservé.
        var ordered = installations.Where(i => i.IsForced)
            .Concat(installations.Where(i => !i.IsForced && i.Error is null))
            .Concat(installations.Where(i => !i.IsForced && i.Error is not null))
            .ToList();
        return new AgentCliDetection(entry.Id, ordered, DateTimeOffset.Now);
    }

    private async Task<CliInstallation> InspectAsync(AgentCliEntry entry, string path, bool isForced, CancellationToken ct)
    {
        if (!_env.FileExists(path))
            return new CliInstallation { Path = path, IsForced = true, Missing = true, Error = "Le chemin imposé dans les réglages n'existe pas." };

        var resolved = _env.ResolveLink(path);
        var origin = GuessOrigin(entry, resolved ?? path);
        if (origin == InstallKind.Unknown && resolved is not null)
            origin = GuessOrigin(entry, path);

        CliProcess.Result result;
        try
        {
            result = await _run(path, entry.VersionArguments, _timeout, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return new CliInstallation { Path = path, ResolvedPath = resolved, Origin = origin, IsForced = isForced, Error = $"Impossible de lancer l'exécutable : {ex.Message}" };
        }
        if (result.TimedOut)
            return new CliInstallation { Path = path, ResolvedPath = resolved, Origin = origin, IsForced = isForced,
                Error = $"« {string.Join(' ', entry.VersionArguments)} » n'a pas répondu en {_timeout.TotalSeconds:0} s." };

        var output = (result.StandardOutput + "\n" + result.StandardError).Trim();
        var firstLine = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (result.ExitCode != 0)
        {
            // La sortie d'une commande en échec est un message d'erreur, jamais une version.
            return new CliInstallation { Path = path, ResolvedPath = resolved, Origin = origin, IsForced = isForced,
                Error = $"La commande de version a échoué (code {result.ExitCode})" + (firstLine is null ? "." : $" : {Truncate(firstLine, 200)}") };
        }

        var identified = entry.IdentifyPattern is { } pattern
            ? output.Contains(pattern, StringComparison.OrdinalIgnoreCase)
            : !entry.AmbiguousName;
        return new CliInstallation
        {
            Path = path,
            ResolvedPath = resolved,
            Origin = origin,
            IsForced = isForced,
            VersionText = firstLine is null ? null : Truncate(firstLine, 200),
            Version = ExtractVersion(output),
            Identified = identified,
        };
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    /// <summary>
    /// Première version de forme MAJEUR.MINEUR.CORRECTIF (préversion facultative) dans un texte comme « 2.1.332 (Claude Code) »
    /// ou « codex-cli 0.63.0 ». Un « v » initial est accepté. Null si aucune version comparable n'apparaît.
    /// </summary>
    public static SemanticVersion? ExtractVersion(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        foreach (Match m in VersionPattern().Matches(text))
        {
            if (SemanticVersion.TryParse(m.Groups[1].Value, out var v))
                return v;
        }
        return null;
    }

    [GeneratedRegex(@"(?<![\w.])v?(\d+\.\d+\.\d+(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?)(?![\w.]*\d)")]
    private static partial Regex VersionPattern();

    /// <summary>
    /// Origine probable d'après le chemin (ou sa cible réelle). Une origine inconnue n'est jamais devinée :
    /// Cubane proposera alors les instructions officielles plutôt qu'une commande supposée.
    /// </summary>
    public InstallKind GuessOrigin(AgentCliEntry entry, string path)
    {
        var p = path.Replace('\\', '/');
        var cmp = _env.IsWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        foreach (var native in entry.NativeLocations)
        {
            var expanded = Expand(native).Replace('\\', '/');
            var matches = expanded.EndsWith('/')
                ? p.StartsWith(expanded, cmp)
                : string.Equals(System.IO.Path.ChangeExtension(p, null), System.IO.Path.ChangeExtension(expanded, null), cmp);
            if (matches)
                return InstallKind.Native;
        }
        var lower = p.ToLowerInvariant();
        if (lower.Contains("/pipx/"))
            return InstallKind.Pipx;
        if (lower.Contains("/uv/tools/"))
            return InstallKind.Uv;
        if (lower.Contains("/node_modules/") || lower.Contains("/appdata/roaming/npm/") || lower.Contains("/.npm-global/")
            || lower.Contains("/nvm/") || lower.Contains("/.nvm/") || lower.Contains("/fnm") || lower.Contains("/volta/"))
            return InstallKind.Npm;
        if (lower.Contains("/homebrew/") || lower.Contains("/linuxbrew/") || lower.Contains("/cellar/"))
            return InstallKind.Homebrew;
        if (lower.Contains("/winget/"))
            return InstallKind.Winget;
        if (lower.Contains("/scoop/"))
            return InstallKind.Scoop;
        if (!_env.IsWindows && (lower.StartsWith("/usr/bin/") || lower.StartsWith("/usr/sbin/") || lower.StartsWith("/bin/")
            || lower.StartsWith("/snap/bin/")))
            return InstallKind.SystemPackage;
        return InstallKind.Unknown;
    }
}
