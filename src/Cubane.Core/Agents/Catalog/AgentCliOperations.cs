using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Cubane.Core.Versioning;
using Cubane.Core.Terminal;

namespace Cubane.Core.Agents.Catalog;

/// <summary>
/// Installation ou mise à jour prête à être présentée puis lancée à la demande explicite de l'utilisateur.
/// La commande est construite uniquement à partir du catalogue (arguments structurés, paquet validé), jamais à partir
/// d'une sortie d'agent ou d'un résultat de recherche.
/// </summary>
public sealed record CliOperationPlan
{
    public required string EntryId { get; init; }
    public required string EntryName { get; init; }
    public required bool IsUpdate { get; init; }
    public required InstallKind Kind { get; init; }
    public required string Package { get; init; }
    /// <summary>Version visée (« dernière version » si null).</summary>
    public string? TargetVersion { get; init; }
    /// <summary>Gestionnaire lancé (npm, uv, pipx), résolu dans le PATH.</summary>
    public required string Manager { get; init; }
    public required IReadOnlyList<string> Arguments { get; init; }
    public required string SourceUrl { get; init; }
    /// <summary>Registre d'où vient le paquet.</summary>
    public required string Registry { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = [];

    public string DisplayCommand => string.Join(' ', new[] { System.IO.Path.GetFileNameWithoutExtension(Manager) }.Concat(Arguments));

    /// <summary>Texte de la confirmation : source, version, commande, dépendances et droits.</summary>
    public string Describe()
    {
        var lines = new List<string>
        {
            $"{(IsUpdate ? "Mise à jour" : "Installation")} de {EntryName} avec {AgentCliCatalogFilter.OriginLabel(Kind)}.",
            "",
            $"Paquet : {Package} ({Registry})",
            $"Version visée : {TargetVersion ?? "dernière version publiée (canal stable)"}",
            $"Commande : {DisplayCommand}",
            $"Gestionnaire utilisé : {Manager}",
            $"Documentation officielle : {SourceUrl}",
        };
        lines.AddRange(Notes.Select(n => "• " + n));
        lines.Add("");
        lines.Add("La commande s'ouvre dans un terminal externe, où vous suivez son déroulement. Cubane vérifiera ensuite le résultat " +
                  "en recherchant à nouveau l'exécutable et sa version.");
        return string.Join('\n', lines);
    }
}

/// <summary>Résultat de la préparation : un plan, ou la raison du refus avec la marche à suivre.</summary>
public sealed record CliPlanResult(CliOperationPlan? Plan, string? Refusal)
{
    public static CliPlanResult Refuse(string reason) => new(null, reason);
}

public enum CliOperationOutcome
{
    /// <summary>L'exécutable est trouvé (installation) ou sa version a changé (mise à jour).</summary>
    Succeeded,
    /// <summary>Toujours introuvable après l'opération.</summary>
    NotFound,
    /// <summary>Mise à jour : la version détectée n'a pas changé.</summary>
    Unchanged,
}

public sealed record CliOperationResult(CliOperationOutcome Outcome, string Message);

/// <summary>Préparation des installations et mises à jour guidées (§3.3.2), et contrôle de leur résultat.</summary>
public static partial class AgentCliOperations
{
    [GeneratedRegex(@"^(@[a-z0-9][a-z0-9._-]*/)?[a-z0-9][a-z0-9._-]*$")]
    private static partial Regex NpmPackage();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*$")]
    private static partial Regex PyPackage();

    private static readonly InstallKind[] Supported = [InstallKind.Npm, InstallKind.Uv, InstallKind.Pipx];

    private static string ManagerName(InstallKind kind) => kind switch
    {
        InstallKind.Npm => "npm",
        InstallKind.Uv => "uv",
        _ => "pipx",
    };

    private static string RegistryName(InstallKind kind) => kind == InstallKind.Npm ? "registre npm (registry.npmjs.org)" : "PyPI (pypi.org)";

    /// <summary>Méthodes que Cubane peut lancer sur ce système.</summary>
    public static IReadOnlyList<InstallMethodInfo> InstallableMethods(AgentCliEntry entry, string os) =>
        entry.PlatformFor(os).Status == PlatformSupport.Unsupported ? []
            : entry.InstallMethods.Where(m => Supported.Contains(m.Kind) && m.IsAvailableOn(os)).ToList();

    /// <summary>
    /// Prépare une installation. <paramref name="findOnPath"/> sert à vérifier la présence du gestionnaire (prérequis).
    /// </summary>
    public static CliPlanResult PlanInstall(AgentCliEntry entry, InstallMethodInfo method, string os, Func<string, string?>? findOnPath = null,
        string? version = null)
    {
        if (CheckMethod(entry, method, os) is { } refusal)
            return CliPlanResult.Refuse(refusal);
        if (version is not null && !SemanticVersion.TryParse(version, out _))
            return CliPlanResult.Refuse($"Version demandée invalide : « {version} ».");
        if (FindManager(method.Kind, findOnPath) is not { } manager)
            return CliPlanResult.Refuse(MissingManager(method.Kind));

        var package = method.Package!;
        var spec = version is null ? package : method.Kind == InstallKind.Npm ? $"{package}@{version}" : $"{package}=={version}";
        var python = method.PythonVersion;
        IReadOnlyList<string> args = method.Kind switch
        {
            InstallKind.Npm => ["install", "--global", spec],
            InstallKind.Uv => python is null ? ["tool", "install", spec] : ["tool", "install", "--python", python, spec],
            _ => python is null ? ["install", spec] : ["install", "--python", python, "--fetch-missing-python", spec],
        };
        return new CliPlanResult(new CliOperationPlan
        {
            EntryId = entry.Id,
            EntryName = entry.Name,
            IsUpdate = false,
            Kind = method.Kind,
            Package = package,
            TargetVersion = version,
            Manager = manager,
            Arguments = args,
            SourceUrl = method.DocsUrl ?? entry.DocsUrl,
            Registry = RegistryName(method.Kind),
            Notes = MethodNotes(method, os, entry),
        }, null);
    }

    /// <summary>
    /// Prépare la mise à jour d'une installation détectée, avec le gestionnaire qui l'a installée. Une origine inconnue,
    /// native ou non validée est refusée avec la marche à suivre : jamais de changement implicite de gestionnaire.
    /// </summary>
    public static CliPlanResult PlanUpdate(AgentCliEntry entry, CliInstallation installation, string os, Func<string, string?>? findOnPath = null)
    {
        if (installation.Missing)
            return CliPlanResult.Refuse("Cette installation est introuvable : lancez d'abord une nouvelle détection.");
        switch (installation.Origin)
        {
            case InstallKind.Unknown:
                return CliPlanResult.Refuse("Origine de l'installation inconnue : Cubane ne suppose pas de commande. " +
                                            $"Suivez les instructions officielles : {entry.DocsUrl}");
            case InstallKind.Native:
                return CliPlanResult.Refuse("Installation par l'installateur officiel : suivez son parcours de mise à jour " +
                                            $"(certaines CLI se mettent à jour elles-mêmes) : {entry.DocsUrl}");
        }
        var method = entry.InstallMethods.FirstOrDefault(m => m.Kind == installation.Origin);
        if (method is null)
            return CliPlanResult.Refuse($"Installation par {AgentCliCatalogFilter.OriginLabel(installation.Origin)}, méthode que le catalogue " +
                                        $"ne décrit pas pour {entry.Name}. Suivez les instructions officielles : {entry.DocsUrl}");
        if (CheckMethod(entry, method, os) is { } refusal)
            return CliPlanResult.Refuse(refusal);
        if (FindManager(method.Kind, findOnPath) is not { } manager)
            return CliPlanResult.Refuse(MissingManager(method.Kind));

        var package = method.Package!;
        IReadOnlyList<string> args = method.Kind switch
        {
            InstallKind.Npm => ["install", "--global", package + "@latest"],
            // « uv tool upgrade » garde la contrainte de version de l'installation (« ==x.y.z ») : « @latest » vise la dernière version.
            InstallKind.Uv => method.PythonVersion is { } python ? ["tool", "install", "--python", python, package + "@latest"] : ["tool", "install", package + "@latest"],
            _ => ["upgrade", package],
        };
        return new CliPlanResult(new CliOperationPlan
        {
            EntryId = entry.Id,
            EntryName = entry.Name,
            IsUpdate = true,
            Kind = method.Kind,
            Package = package,
            Manager = manager,
            Arguments = args,
            SourceUrl = method.DocsUrl ?? entry.DocsUrl,
            Registry = RegistryName(method.Kind),
            Notes = [.. MethodNotes(method, os, entry), $"Installation concernée : {installation.Path}"],
        }, null);
    }

    private static string? CheckMethod(AgentCliEntry entry, InstallMethodInfo method, string os)
    {
        if (!Supported.Contains(method.Kind))
            return $"La méthode {AgentCliCatalogFilter.OriginLabel(method.Kind)} n'est pas lancée par Cubane : suivez la documentation officielle " +
                   $"({method.DocsUrl ?? entry.DocsUrl}).";
        if (!method.IsAvailableOn(os) || entry.PlatformFor(os).Status == PlatformSupport.Unsupported)
            return $"La méthode {AgentCliCatalogFilter.OriginLabel(method.Kind)} n'est pas encore validée sur ce système : " +
                   $"suivez la documentation officielle ({method.DocsUrl ?? entry.DocsUrl}).";
        var valid = method.Kind == InstallKind.Npm ? NpmPackage().IsMatch(method.Package ?? "") : PyPackage().IsMatch(method.Package ?? "");
        return valid ? null : $"Nom de paquet invalide dans le catalogue : « {method.Package} ».";
    }

    private static string? FindManager(InstallKind kind, Func<string, string?>? findOnPath) =>
        (findOnPath ?? ShellResolver.FindOnPath)(ManagerName(kind));

    private static IReadOnlyList<string> MethodNotes(InstallMethodInfo method, string os, AgentCliEntry entry) =>
        method.IsValidatedOn(os) ? Notes(method.Kind, os, entry)
            : ["Méthode documentée par l'éditeur sur ce système ; le parcours complet n'a pas encore été testé par Cubane.",
                .. Notes(method.Kind, os, entry)];

    private static string MissingManager(InstallKind kind) => kind switch
    {
        InstallKind.Npm => "npm est introuvable : installez Node.js (https://nodejs.org), puis relancez la vérification.",
        InstallKind.Uv => "uv est introuvable : installez-le selon https://docs.astral.sh/uv/getting-started/installation/, puis relancez la vérification.",
        _ => "pipx est introuvable : installez-le selon https://pipx.pypa.io/stable/installation/, puis relancez la vérification.",
    };

    private static IReadOnlyList<string> Notes(InstallKind kind, string os, AgentCliEntry entry)
    {
        var notes = new List<string>();
        if (entry.Prerequisites.Count > 0)
            notes.Add("Prérequis : " + string.Join(" ; ", entry.Prerequisites));
        notes.Add(kind switch
        {
            InstallKind.Npm when os == "linux" =>
                "Droits : aucun si Node.js est installé pour votre utilisateur (nvm, fnm, archive officielle). Avec le Node.js du système, " +
                "« npm install --global » peut demander les droits administrateur : préférez alors une installation utilisateur.",
            InstallKind.Npm => "Droits : installation pour votre utilisateur (%APPDATA%\\npm), sans droits administrateur.",
            InstallKind.Uv => "Droits : installation pour votre utilisateur (environnement isolé géré par uv), sans droits administrateur.",
            _ => "Droits : installation pour votre utilisateur (environnement isolé géré par pipx), sans droits administrateur.",
        });
        notes.Add("Si l'exécutable n'est pas trouvé ensuite, le dossier des programmes du gestionnaire n'est peut-être pas dans le PATH " +
                  "de Cubane : redémarrez Cubane (ou votre session) après avoir ajouté ce dossier au PATH.");
        return notes;
    }

    /// <summary>Compare les détections avant et après l'opération (« installateur lancé » n'est pas « installation réussie »).</summary>
    public static CliOperationResult Evaluate(CliOperationPlan plan, AgentCliDetection? before, AgentCliDetection after)
    {
        if (!after.Installed)
            return new(CliOperationOutcome.NotFound,
                $"{plan.EntryName} reste introuvable. Si la commande a réussi dans le terminal, le PATH de Cubane n'est peut-être pas à jour : " +
                "redémarrez Cubane. Sinon, consultez le message du terminal et réessayez, ou suivez la documentation officielle.");
        var now = after.Selected!;
        var label = now.VersionText ?? "version inconnue";
        if (!plan.IsUpdate)
            return new(CliOperationOutcome.Succeeded, $"Installation réussie : {now.Path} ({label}).");

        var previous = before?.Installations.FirstOrDefault(i => SameInstallation(i, now)) ?? before?.Selected;
        if (previous?.Version is { } old && now.Version is { } current && current.CompareTo(old) == 0)
            return new(CliOperationOutcome.Unchanged, $"Version inchangée ({label}) : la commande a pu échouer, ou aucune version plus récente n'était disponible.");
        if (previous?.Version is null || now.Version is null)
            return new(CliOperationOutcome.Succeeded, $"Nouvelle détection : {now.Path} ({label}). Comparaison impossible : version non reconnue.");
        return new(CliOperationOutcome.Succeeded, $"Mise à jour réussie : {previous.VersionText} → {label}.");
    }

    private static bool SameInstallation(CliInstallation a, CliInstallation b) =>
        string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, byte> Running = new(StringComparer.Ordinal);

    /// <summary>
    /// Réserve un outil le temps d'une installation ou d'une mise à jour (pas deux opérations concurrentes sur le même outil).
    /// Renvoie null si une opération est déjà en cours.
    /// </summary>
    public static IDisposable? TryBegin(string entryId) =>
        Running.TryAdd(entryId, 0) ? new Release(entryId) : null;

    public static bool IsBusy(string entryId) => Running.ContainsKey(entryId);

    private sealed class Release(string id) : IDisposable
    {
        private int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
                Running.TryRemove(id, out _);
        }
    }
}
