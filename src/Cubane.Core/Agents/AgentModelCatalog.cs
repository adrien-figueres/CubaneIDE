namespace Cubane.Core.Agents;

/// <summary>
/// Entrée de la liste des modèles proposée à l'utilisateur. <see cref="Id"/> est la valeur transmise à la CLI
/// (<c>--model</c>) ; null signifie « modèle par défaut de la CLI » (option omise).
/// </summary>
public sealed record ModelChoice(string? Id, string Label, string Description)
{
    public bool IsDefault => Id is null && !IsCustom;

    /// <summary>Entrée « Autre… » : la valeur est saisie librement par l'utilisateur.</summary>
    public bool IsCustom { get; init; }
}

/// <summary>
/// Catalogue des modèles proposés par fournisseur, et règles de validation d'un identifiant saisi.
/// Deux sortes d'entrées : des <b>alias</b> (« opus »…) résolus par la CLI vers la dernière version de la famille,
/// et des <b>versions fixes</b> (identifiant complet, ex. <c>claude-opus-5-5</c>) pour choisir précisément.
/// La liste des versions est indicative et à tenir à jour ; « Autre… » permet d'indiquer tout autre identifiant.
/// </summary>
public static class AgentModelCatalog
{
    public const int MaxLength = 100;

    public static readonly ModelChoice Default =
        new(null, "Par défaut", "Modèle choisi par la CLI selon votre compte et sa configuration.");

    public static readonly ModelChoice Custom =
        new(null, "Autre…", "Identifiant ou alias saisi librement (ex. claude-sonnet-5-6).") { IsCustom = true };

    /// <summary>
    /// Alias documentés de Claude Code (<c>claude --model &lt;alias&gt;</c>), puis versions fixes
    /// (identifiants complets de l'API Claude, sans suffixe de date).
    /// </summary>
    public static IReadOnlyList<ModelChoice> ClaudeCode { get; } =
    [
        Default,
        new("opus", "Opus (dernière version)", "Alias résolu par la CLI : le plus capable de la gamme courante, pour les tâches complexes ; consomme plus vite les limites d'utilisation."),
        new("sonnet", "Sonnet (dernière version)", "Alias résolu par la CLI : équilibre entre qualité et rapidité, adapté au travail courant."),
        new("haiku", "Haiku (dernière version)", "Alias résolu par la CLI : le plus rapide et le plus économe, pour les tâches simples."),
        new("fable", "Fable (dernière version)", "Version choisie par Claude Code selon les droits du compte."),
        Version("claude-opus-5-6", "Opus 5.6", "Pour les tâches complexes. Claude Code 2.1.354 ou plus récent recommandé."),
        Version("claude-sonnet-5-6", "Sonnet 5.6", "Pour le travail courant. Claude Code 2.1.354 ou plus récent recommandé."),
        Version("claude-fable-5-2", "Fable 5.2", "Disponible selon votre abonnement."),
        Version("claude-haiku-5-5", "Haiku 5.5", "Version actuelle de Haiku."),
        Version("claude-opus-5-5", "Opus 5.5", "Version précédente d'Opus."),
        Version("claude-sonnet-5-5", "Sonnet 5.5", "Version précédente de Sonnet."),
        Version("claude-opus-5", "Opus 5", "Version précédente d'Opus."),
        Version("claude-sonnet-5", "Sonnet 5", "Version précédente de Sonnet."),
        Version("claude-haiku-4-5", "Haiku 4.5", "Version précédente de Haiku."),
        Custom,
    ];

    private static ModelChoice Version(string id, string label, string description) =>
        new(id, label, $"{description} Version fixe ({id}) : elle n'est pas remplacée automatiquement par la suivante.");

    /// <summary>
    /// Modèles proposés pour un fournisseur ; vide s'il ne permet pas de choisir le modèle. Pour un fournisseur
    /// qui liste lui-même ses modèles (Codex), la liste vient de la détection : « Par défaut », modèles annoncés, « Autre… ».
    /// </summary>
    public static IReadOnlyList<ModelChoice> For(IAgentProvider provider, ProviderDetection? detection = null)
    {
        if (!provider.Capabilities.HasFlag(AgentCapabilities.ModelSelection))
            return [];
        if (provider.Id == global::Cubane.Core.Agents.ClaudeCode.ClaudeCodeProvider.ProviderId)
            return ClaudeCode;
        return [Default, .. detection?.Models ?? [], Custom];
    }

    /// <summary>Forme enregistrée et transmise : espaces retirés, null si vide (= modèle par défaut).</summary>
    public static string? Normalize(string? model) => string.IsNullOrWhiteSpace(model) ? null : model.Trim();

    /// <summary>
    /// Message d'erreur si la valeur ne peut pas être transmise telle quelle à la CLI ; null si elle est valide ou vide.
    /// Seuls les caractères usuels des identifiants de modèles sont acceptés (lettres, chiffres, <c>- _ . : / @ [ ]</c>).
    /// </summary>
    public static string? Validate(string? model)
    {
        var value = Normalize(model);
        if (value is null)
            return null;
        if (value.Length > MaxLength)
            return $"Identifiant trop long ({MaxLength} caractères au plus).";
        if (value.StartsWith('-'))
            return "L'identifiant ne peut pas commencer par « - ».";
        foreach (var c in value)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':' or '/' or '@' or '[' or ']'))
                return $"Caractère non accepté : « {c} ». Utilisez l'identifiant ou l'alias indiqué par la documentation de la CLI.";
        }
        return null;
    }

    /// <summary>
    /// Entrée correspondant à une valeur enregistrée : alias connu (sans tenir compte de la casse),
    /// « Par défaut » si vide, sinon « Autre… ».
    /// </summary>
    public static ModelChoice Match(IReadOnlyList<ModelChoice> choices, string? model)
    {
        var value = Normalize(model);
        if (value is null)
            return choices.FirstOrDefault(c => c.IsDefault) ?? Default;
        return choices.FirstOrDefault(c => !c.IsCustom && string.Equals(c.Id, value, StringComparison.OrdinalIgnoreCase))
            ?? choices.FirstOrDefault(c => c.IsCustom) ?? Custom;
    }

    /// <summary>Libellé court pour la saisie : « Opus », « Par défaut » ou l'identifiant saisi.</summary>
    public static string Describe(IReadOnlyList<ModelChoice> choices, string? model)
    {
        var choice = Match(choices, model);
        return choice.IsCustom ? Normalize(model)! : choice.Label;
    }
}
