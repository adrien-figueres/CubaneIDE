namespace Cubane.Core.Agents.Catalog;

/// <summary>Filtres du catalogue (§3.3.2).</summary>
public enum AgentCliFilter
{
    All,
    Installed,
    NotInstalled,
    /// <summary>La dernière recherche de mises à jour de l'installation utilisée a trouvé une version plus récente.</summary>
    UpdateAvailable,
    Integrated,
    DetectionOnly,
}

public static class AgentCliCatalogFilter
{
    /// <summary>
    /// Fiches correspondant à la recherche (nom, éditeur, identifiant ou exécutable, sans tenir compte de la casse ni des accents)
    /// et au filtre. Une fiche jamais détectée n'est ni « Installée » ni « Non installée ».
    /// </summary>
    public static IReadOnlyList<AgentCliEntry> Apply(
        IEnumerable<AgentCliEntry> entries,
        string? query,
        AgentCliFilter filter,
        IReadOnlyDictionary<string, AgentCliDetection> detections,
        IReadOnlySet<string>? updatesAvailable = null)
    {
        var q = Normalize(query);
        return entries.Where(e =>
        {
            if (q.Length > 0 && !new[] { e.Name, e.Publisher, e.Id }.Concat(e.Executables).Any(t => Normalize(t).Contains(q, StringComparison.Ordinal)))
                return false;
            detections.TryGetValue(e.Id, out var d);
            return filter switch
            {
                AgentCliFilter.Installed => d is { Installed: true },
                AgentCliFilter.NotInstalled => d is { Installed: false },
                AgentCliFilter.UpdateAvailable => d is { Installed: true } && updatesAvailable?.Contains(e.Id) == true,
                AgentCliFilter.Integrated => e.IsIntegrated,
                AgentCliFilter.DetectionOnly => !e.IsIntegrated,
                _ => true,
            };
        }).ToList();
    }

    private static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;
        var decomposed = text.Trim().Normalize(System.Text.NormalizationForm.FormD);
        var chars = decomposed.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark);
        return new string(chars.ToArray()).ToLowerInvariant();
    }

    /// <summary>Libellé de l'origine d'une installation.</summary>
    public static string OriginLabel(InstallKind kind) => kind switch
    {
        InstallKind.Native => "installateur natif",
        InstallKind.Npm => "npm",
        InstallKind.Pipx => "pipx",
        InstallKind.Uv => "uv",
        InstallKind.Homebrew => "Homebrew",
        InstallKind.Winget => "winget",
        InstallKind.Scoop => "Scoop",
        InstallKind.SystemPackage => "gestionnaire du système",
        InstallKind.Manual => "installation manuelle",
        _ => "origine inconnue",
    };

    public static string IntegrationLabel(AgentCliIntegration integration) => integration switch
    {
        AgentCliIntegration.Conversation => "Intégré : sessions dans le panneau Agents",
        _ => "Détection seulement : la CLI reste utilisable dans un terminal",
    };

    public static string PlatformLabel(PlatformSupport support) => support switch
    {
        PlatformSupport.Verified => "vérifié dans Cubane",
        PlatformSupport.Documented => "annoncé par l'éditeur, non vérifié dans Cubane",
        PlatformSupport.Unsupported => "non pris en charge",
        _ => "à vérifier",
    };
}
