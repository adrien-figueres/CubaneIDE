using System.Text.RegularExpressions;

namespace Cubane.Core.Agents.Catalog;

/// <summary>
/// CLI ajoutée par l'utilisateur (§3.3.2) : nom, exécutable, arguments de version et documentation facultative.
/// Elle n'a jamais le statut de source officielle : détection et lancement manuel en terminal seulement, sans installation,
/// mise à jour ni conversation tant qu'aucune méthode ou adaptateur n'est validé.
/// </summary>
public sealed class CustomAgentCli
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string ExecutablePath { get; set; } = "";
    public List<string> VersionArguments { get; set; } = ["--version"];
    public string? DocsUrl { get; set; }
}

public static partial class CustomAgentCliRules
{
    public const string IdPrefix = "custom-";
    public const int MaxCount = 50;

    [GeneratedRegex(@"^-{1,2}[A-Za-z0-9][A-Za-z0-9-]*$")]
    private static partial Regex ArgumentPattern();

    /// <summary>Découpe « --version » ou « version --short » ; null si un argument n'a pas une forme sûre.</summary>
    public static IReadOnlyList<string>? ParseVersionArguments(string? text)
    {
        var parts = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 0 or > 4)
            return null;
        return parts.All(p => ArgumentPattern().IsMatch(p) || SubcommandPattern().IsMatch(p)) ? parts : null;
    }

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,31}$")]
    private static partial Regex SubcommandPattern();

    /// <summary>Erreurs de saisie, en français ; liste vide si la CLI est valide.</summary>
    public static IReadOnlyList<string> Validate(CustomAgentCli cli, IEnumerable<CustomAgentCli> others, Func<string, bool>? fileExists = null)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(cli.Name) || cli.Name.Length > 60)
            errors.Add("Le nom est obligatoire (60 caractères au plus).");
        if (others.Any(o => o.Id != cli.Id && string.Equals(o.Name.Trim(), cli.Name.Trim(), StringComparison.OrdinalIgnoreCase)))
            errors.Add("Une CLI personnalisée porte déjà ce nom.");
        if (string.IsNullOrWhiteSpace(cli.ExecutablePath) || !Path.IsPathRooted(cli.ExecutablePath))
            errors.Add("Indiquez le chemin complet de l'exécutable.");
        else if (!(fileExists ?? File.Exists)(cli.ExecutablePath))
            errors.Add("L'exécutable indiqué n'existe pas.");
        if (cli.VersionArguments.Count == 0 || ParseVersionArguments(string.Join(' ', cli.VersionArguments)) is null)
            errors.Add("Arguments de version invalides (ex. « --version » ; lettres, chiffres et tirets seulement).");
        if (!string.IsNullOrWhiteSpace(cli.DocsUrl) && !(Uri.TryCreate(cli.DocsUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
            errors.Add("La documentation doit être une adresse https.");
        return errors;
    }

    /// <summary>Identifiant stable dérivé du nom, distinct des fiches du catalogue et des autres CLI personnalisées.</summary>
    public static string NewId(string name, IEnumerable<string> existingIds)
    {
        var slug = new string(name.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-').ToArray()).Replace(' ', '-');
        slug = string.Join('-', slug.Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (slug.Length == 0)
            slug = "cli";
        var taken = existingIds.ToHashSet(StringComparer.Ordinal);
        var id = IdPrefix + slug;
        for (var i = 2; taken.Contains(id); i++)
            id = $"{IdPrefix}{slug}-{i}";
        return id;
    }

    /// <summary>Fiche affichée dans le catalogue : détection seulement, aucune méthode d'installation.</summary>
    public static AgentCliEntry ToEntry(CustomAgentCli cli) => new()
    {
        Id = cli.Id,
        Name = cli.Name,
        Publisher = "CLI personnalisée (source non vérifiée)",
        DocsUrl = cli.DocsUrl ?? "",
        Priority = "",
        Integration = AgentCliIntegration.Detection,
        Executables = [Path.GetFileNameWithoutExtension(cli.ExecutablePath)],
        VersionArguments = cli.VersionArguments,
        IsCustom = true,
        CustomExecutablePath = cli.ExecutablePath,
    };
}
