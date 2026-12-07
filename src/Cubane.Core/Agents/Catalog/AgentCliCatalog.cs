using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Cubane.Core.Agents.Catalog;

/// <summary>Niveau d'intégration d'une CLI dans Cubane. Une détection n'est jamais présentée comme une intégration.</summary>
public enum AgentCliIntegration
{
    /// <summary>Présence, chemin et version seulement ; la CLI reste utilisable dans un terminal.</summary>
    Detection,
    /// <summary>Sessions de conversation disponibles dans le panneau Agents.</summary>
    Conversation,
}

/// <summary>État d'une plateforme pour une fiche : vérifié par Cubane, annoncé par l'éditeur, non pris en charge, ou à vérifier.</summary>
public enum PlatformSupport
{
    Unverified,
    Documented,
    Verified,
    Unsupported,
}

/// <summary>Mécanisme d'installation. Sert aussi à décrire l'origine d'une installation détectée.</summary>
public enum InstallKind
{
    Unknown,
    Native,
    Npm,
    Pipx,
    Uv,
    Homebrew,
    Winget,
    Scoop,
    SystemPackage,
    Manual,
}

public sealed record PlatformInfo(string Os, PlatformSupport Status, string? Note);

/// <summary>
/// Méthode officielle : distinguer les plateformes documentées des parcours éprouvés par Cubane.
/// </summary>
public sealed record InstallMethodInfo(InstallKind Kind, string? Package, string? DocsUrl, string? Note, IReadOnlyList<string> ValidatedOn)
{
    public bool IsValidatedOn(string os) => ValidatedOn.Contains(os, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> DocumentedOn { get; init; } = [];
    public bool IsAvailableOn(string os) => IsValidatedOn(os) || DocumentedOn.Contains(os, StringComparer.OrdinalIgnoreCase);

    /// <summary>Version de Python imposée par la documentation officielle (uv, pipx), par exemple « 3.12 ».</summary>
    public string? PythonVersion { get; init; }
}

/// <summary>Fiche d'une CLI d'agent (§3.3.2 du cahier des charges).</summary>
public sealed record AgentCliEntry
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Publisher { get; init; }
    public required string DocsUrl { get; init; }
    public string Priority { get; init; } = "B";
    public AgentCliIntegration Integration { get; init; }
    public IReadOnlyList<string> Executables { get; init; } = [];
    public IReadOnlyList<string> VersionArguments { get; init; } = ["--version"];
    /// <summary>Texte attendu (insensible à la casse) dans la sortie de version pour confirmer l'identité de l'exécutable.</summary>
    public string? IdentifyPattern { get; init; }
    /// <summary>Nom d'exécutable générique : un homonyme sans rapport est possible.</summary>
    public bool AmbiguousName { get; init; }
    public IReadOnlyList<PlatformInfo> Platforms { get; init; } = [];
    /// <summary>Dossiers documentés à examiner en plus du PATH, par système (« windows », « linux »).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Locations { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
    /// <summary>Chemins (ou préfixes de dossier terminés par un séparateur) propres à l'installateur natif.</summary>
    public IReadOnlyList<string> NativeLocations { get; init; } = [];
    public IReadOnlyList<string> Prerequisites { get; init; } = [];
    public string? Authentication { get; init; }
    public IReadOnlyList<InstallMethodInfo> InstallMethods { get; init; } = [];

    public bool IsIntegrated => Integration == AgentCliIntegration.Conversation;

    /// <summary>CLI ajoutée par l'utilisateur (jamais une source officielle).</summary>
    public bool IsCustom { get; init; }

    /// <summary>Exécutable indiqué pour une CLI personnalisée (examiné comme un chemin imposé).</summary>
    public string? CustomExecutablePath { get; init; }

    public PlatformInfo PlatformFor(string os) =>
        Platforms.FirstOrDefault(p => string.Equals(p.Os, os, StringComparison.OrdinalIgnoreCase)) ?? new PlatformInfo(os, PlatformSupport.Unverified, null);

    public IReadOnlyList<string> LocationsFor(string os) =>
        Locations.TryGetValue(os, out var list) ? list : [];
}

/// <summary>Catalogue versionné des CLI d'agents, livré avec Cubane (aucun téléchargement).</summary>
public sealed record AgentCliCatalog(int SchemaVersion, string CatalogVersion, string SourcesCheckedOn, IReadOnlyList<AgentCliEntry> Entries)
{
    public const int SupportedSchemaVersion = 1;
    private const string ResourceName = "Cubane.Core.Agents.Catalog.agent-cli-catalog.json";

    private static readonly Lazy<AgentCliCatalog> BuiltInLazy = new(() =>
    {
        using var stream = typeof(AgentCliCatalog).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Ressource introuvable : {ResourceName}.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    });

    /// <summary>Catalogue intégré à Cubane.</summary>
    public static AgentCliCatalog BuiltIn => BuiltInLazy.Value;

    public AgentCliEntry? Find(string id) => Entries.FirstOrDefault(e => e.Id == id);

    /// <summary>Système courant au sens du catalogue (« windows » ou « linux »).</summary>
    public static string CurrentOs => OperatingSystem.IsWindows() ? "windows" : "linux";

    private static readonly Regex IdPattern = new("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant);
    private static readonly Regex ExecutablePattern = new(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$", RegexOptions.CultureInvariant);
    private static readonly Regex PythonVersionPattern = new(@"^3\.[0-9]{1,2}$", RegexOptions.CultureInvariant);
    private static readonly Regex ArgumentPattern = new(@"^-{1,2}[A-Za-z0-9][A-Za-z0-9-]*$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Lit et valide un catalogue. Toute fiche incohérente rend le catalogue invalide (<see cref="FormatException"/>) :
    /// un catalogue ne doit jamais faire lancer une commande mal décrite.
    /// </summary>
    public static AgentCliCatalog Parse(string json)
    {
        Dto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<Dto>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Catalogue des CLI : JSON invalide ({ex.Message}).", ex);
        }
        if (dto is null)
            throw new FormatException("Catalogue des CLI vide.");
        if (dto.SchemaVersion < 1 || dto.SchemaVersion > SupportedSchemaVersion)
            throw new FormatException($"Catalogue des CLI : version de schéma {dto.SchemaVersion} non prise en charge (attendue : {SupportedSchemaVersion}).");

        var errors = new List<string>();
        var entries = new List<AgentCliEntry>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in dto.Entries ?? [])
        {
            var label = e.Id ?? "(sans identifiant)";
            if (e.Id is null || !IdPattern.IsMatch(e.Id))
                errors.Add($"{label} : identifiant invalide.");
            else if (!ids.Add(e.Id))
                errors.Add($"{label} : identifiant en double.");
            if (string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.Publisher))
                errors.Add($"{label} : nom ou éditeur manquant.");
            if (!IsHttps(e.DocsUrl))
                errors.Add($"{label} : documentation officielle manquante ou non https.");
            var executables = e.Executables ?? [];
            if (executables.Count == 0)
                errors.Add($"{label} : aucun exécutable.");
            foreach (var x in executables.Where(x => !ExecutablePattern.IsMatch(x)))
                errors.Add($"{label} : nom d'exécutable invalide « {x} ».");
            var versionArgs = e.VersionArguments ?? ["--version"];
            foreach (var a in versionArgs.Where(a => !ArgumentPattern.IsMatch(a)))
                errors.Add($"{label} : argument de version invalide « {a} ».");
            if (!TryEnum<AgentCliIntegration>(e.Integration ?? "detection", out var integration))
                errors.Add($"{label} : niveau d'intégration inconnu « {e.Integration} ».");

            var platforms = new List<PlatformInfo>();
            foreach (var p in e.Platforms ?? [])
            {
                if (p.Os is not ("windows" or "linux"))
                    errors.Add($"{label} : système inconnu « {p.Os} ».");
                if (!TryEnum<PlatformSupport>(p.Status ?? "unverified", out var status))
                    errors.Add($"{label} : état de plateforme inconnu « {p.Status} ».");
                platforms.Add(new PlatformInfo(p.Os ?? "", status, p.Note));
            }

            var methods = new List<InstallMethodInfo>();
            foreach (var m in e.InstallMethods ?? [])
            {
                if (!TryEnum<InstallKind>(m.Kind ?? "", out var kind) || kind is InstallKind.Unknown)
                    errors.Add($"{label} : méthode d'installation inconnue « {m.Kind} ».");
                if (m.DocsUrl is not null && !IsHttps(m.DocsUrl))
                    errors.Add($"{label} : lien de méthode non https.");
                if ((kind is InstallKind.Npm or InstallKind.Pipx or InstallKind.Uv) && string.IsNullOrWhiteSpace(m.Package))
                    errors.Add($"{label} : paquet manquant pour la méthode {m.Kind}.");
                var validatedOn = m.ValidatedOn ?? [];
                foreach (var os in validatedOn.Where(os => os is not ("windows" or "linux")))
                    errors.Add($"{label} : système de validation inconnu « {os} ».");
                var documentedOn = m.DocumentedOn ?? [];
                foreach (var os in documentedOn.Where(os => os is not ("windows" or "linux")))
                    errors.Add($"{label} : système documenté inconnu « {os} ».");
                if (documentedOn.Count > 0 && kind is not (InstallKind.Npm or InstallKind.Pipx or InstallKind.Uv))
                    errors.Add($"{label} : seules les méthodes npm, uv et pipx peuvent être proposées pour l'instant.");
                if (validatedOn.Count > 0 && kind is not (InstallKind.Npm or InstallKind.Pipx or InstallKind.Uv))
                    errors.Add($"{label} : seules les méthodes npm, uv et pipx peuvent être validées pour l'instant.");
                if (m.PythonVersion is not null && (kind is not (InstallKind.Uv or InstallKind.Pipx) || !PythonVersionPattern.IsMatch(m.PythonVersion)))
                    errors.Add($"{label} : version de Python invalide ou inutile pour la méthode {m.Kind}.");
                methods.Add(new InstallMethodInfo(kind, m.Package, m.DocsUrl, m.Note, validatedOn)
                    { PythonVersion = m.PythonVersion, DocumentedOn = documentedOn });
            }

            entries.Add(new AgentCliEntry
            {
                Id = e.Id ?? "",
                Name = e.Name ?? "",
                Publisher = e.Publisher ?? "",
                DocsUrl = e.DocsUrl ?? "",
                Priority = e.Priority ?? "B",
                Integration = integration,
                Executables = executables,
                VersionArguments = versionArgs,
                IdentifyPattern = string.IsNullOrWhiteSpace(e.IdentifyPattern) ? null : e.IdentifyPattern,
                AmbiguousName = e.AmbiguousName,
                Platforms = platforms,
                Locations = (e.Locations ?? []).ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value, StringComparer.OrdinalIgnoreCase),
                NativeLocations = e.NativeLocations ?? [],
                Prerequisites = e.Prerequisites ?? [],
                Authentication = e.Authentication,
                InstallMethods = methods,
            });
        }
        if (errors.Count > 0)
            throw new FormatException("Catalogue des CLI invalide :\n" + string.Join("\n", errors));
        return new AgentCliCatalog(dto.SchemaVersion, dto.CatalogVersion ?? "", dto.SourcesCheckedOn ?? "", entries);
    }

    private static bool IsHttps(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    private static bool TryEnum<T>(string text, out T value) where T : struct, Enum =>
        Enum.TryParse(text.Replace("-", "", StringComparison.Ordinal), ignoreCase: true, out value) && Enum.IsDefined(value);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private sealed class Dto
    {
        public int SchemaVersion { get; set; }
        public string? CatalogVersion { get; set; }
        public string? SourcesCheckedOn { get; set; }
        public List<EntryDto>? Entries { get; set; }
    }

    private sealed class EntryDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Publisher { get; set; }
        public string? Priority { get; set; }
        public string? Integration { get; set; }
        public string? DocsUrl { get; set; }
        public List<string>? Executables { get; set; }
        public List<string>? VersionArguments { get; set; }
        public string? IdentifyPattern { get; set; }
        public bool AmbiguousName { get; set; }
        public List<PlatformDto>? Platforms { get; set; }
        public Dictionary<string, List<string>>? Locations { get; set; }
        public List<string>? NativeLocations { get; set; }
        public List<string>? Prerequisites { get; set; }
        public string? Authentication { get; set; }
        public List<MethodDto>? InstallMethods { get; set; }
    }

    private sealed class PlatformDto
    {
        public string? Os { get; set; }
        public string? Status { get; set; }
        public string? Note { get; set; }
    }

    private sealed class MethodDto
    {
        public string? Kind { get; set; }
        public string? Package { get; set; }
        public string? DocsUrl { get; set; }
        public string? Note { get; set; }
        public List<string>? ValidatedOn { get; set; }
        public List<string>? DocumentedOn { get; set; }
        public string? PythonVersion { get; set; }
    }
}
