using System.Globalization;
using System.Text;
using Cubane.Core.Settings;

namespace Cubane.Core.Agents;

/// <summary>Valeurs disponibles pour les variables d'un modèle de préfixe, au moment du premier message.</summary>
/// <param name="ProjectName">Nom affiché du projet (null hors projet).</param>
/// <param name="SectionPath">Chemin de la section de la conversation (« Front › Bugs »), null sans section.</param>
public sealed record ConversationPrefixContext(string? ProjectName, string? SectionPath, string ProviderId, DateTimeOffset Date);

/// <summary>
/// Préfixe ajouté automatiquement au titre d'une conversation lorsqu'il est tiré de son premier message (ex. « [API] »,
/// « {projet} · », « JIRA-42 »). Un modèle général s'applique à toutes les conversations ; un projet peut le remplacer
/// par le sien ou le désactiver (modèle vide). Les conversations déjà nommées ne sont pas renommées.
/// </summary>
public static class ConversationTitlePrefix
{
    public const int MaxTemplateLength = 40;

    /// <summary>Longueur maximale du préfixe une fois les variables remplacées (un nom de projet peut être long).</summary>
    public const int MaxExpandedLength = 60;

    /// <summary>Variables reconnues et leur description, dans l'ordre de présentation.</summary>
    public static IReadOnlyList<(string Name, string Description)> Variables { get; } =
    [
        ("projet", "nom du projet (vide hors projet)"),
        ("section", "section de la conversation (vide sans section)"),
        ("agent", "agent utilisé (Claude Code, Codex…)"),
        ("date", "date du jour, 2026-12-01"),
        ("jour", "jour et mois, 01/12"),
        ("semaine", "semaine ISO, S49"),
        ("heure", "heure, 14h05"),
    ];

    /// <summary>Texte d'aide listant les variables, pour les fenêtres de saisie.</summary>
    public static string VariablesHelp =>
        string.Join(Environment.NewLine, Variables.Select(v => $"{{{v.Name}}} : {v.Description}"));

    /// <summary>Modèle sur une seule ligne, espaces de début retirés (ceux de fin sont sans effet : voir <see cref="Apply"/>).</summary>
    public static string Normalize(string? template) =>
        (template ?? string.Empty).ReplaceLineEndings(" ").Trim();

    /// <summary>Message d'erreur, ou null si le modèle convient (un modèle vide est valide : aucun préfixe).</summary>
    public static string? Validate(string? template)
    {
        var t = Normalize(template);
        if (t.Length > MaxTemplateLength)
            return $"Le préfixe ne doit pas dépasser {MaxTemplateLength} caractères.";
        var i = 0;
        while (i < t.Length)
        {
            var open = t.IndexOf('{', i);
            var close = t.IndexOf('}', i);
            if (open < 0)
            {
                if (close >= 0)
                    return "Accolade fermante « } » sans accolade ouvrante.";
                break;
            }
            if (close >= 0 && close < open)
                return "Accolade fermante « } » sans accolade ouvrante.";
            var end = t.IndexOf('}', open + 1);
            if (end < 0)
                return "Accolade « { » non refermée.";
            var name = t[(open + 1)..end];
            if (!Variables.Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return $"Variable inconnue : {{{name}}}. Variables disponibles : " + string.Join(", ", Variables.Select(v => $"{{{v.Name}}}")) + ".";
            i = end + 1;
        }
        return null;
    }

    /// <summary>
    /// Modèle à appliquer à une conversation : celui du projet s'il en a un (vide = désactivé pour ce projet), sinon le
    /// modèle général. Null : aucun préfixe.
    /// </summary>
    public static string? TemplateFor(AppSettings settings, string? projectPath, bool standalone)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!standalone && ProjectKey(settings, projectPath) is { } key)
            return Normalize(settings.ProjectConversationPrefixes[key]) is { Length: > 0 } own ? own : null;
        return Normalize(settings.ConversationTitlePrefix) is { Length: > 0 } general ? general : null;
    }

    /// <summary>Vrai si le projet a son propre réglage (préfixe propre ou désactivation).</summary>
    public static bool HasProjectTemplate(AppSettings settings, string projectPath) => ProjectKey(settings, projectPath) is not null;

    /// <summary>Modèle propre au projet ; null s'il suit le modèle général, vide s'il est désactivé pour ce projet.</summary>
    public static string? ProjectTemplate(AppSettings settings, string projectPath) =>
        ProjectKey(settings, projectPath) is { } key ? Normalize(settings.ProjectConversationPrefixes[key]) : null;

    /// <summary>
    /// Règle le préfixe d'un projet : null pour suivre le modèle général, vide pour n'en mettre aucun, sinon un modèle.
    /// </summary>
    public static void SetProjectTemplate(AppSettings settings, string projectPath, string? template)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (template is not null && Validate(template) is { } error)
            throw new ArgumentException(error, nameof(template));
        settings.ProjectConversationPrefixes ??= [];
        if (ProjectKey(settings, projectPath) is { } key)
            settings.ProjectConversationPrefixes.Remove(key);
        if (template is not null)
            settings.ProjectConversationPrefixes[Path.TrimEndingDirectorySeparator(projectPath)] = Normalize(template);
    }

    /// <summary>Remplace les variables du modèle. Le résultat est sur une ligne et borné à <see cref="MaxExpandedLength"/>.</summary>
    public static string Expand(string? template, ConversationPrefixContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var t = Normalize(template);
        if (t.Length == 0)
            return string.Empty;
        var local = context.Date.ToLocalTime();
        var sb = new StringBuilder();
        var i = 0;
        while (i < t.Length)
        {
            var open = t.IndexOf('{', i);
            var end = open < 0 ? -1 : t.IndexOf('}', open + 1);
            if (open < 0 || end < 0)
            {
                sb.Append(t, i, t.Length - i);
                break;
            }
            sb.Append(t, i, open - i);
            var name = t[(open + 1)..end].ToLowerInvariant();
            sb.Append(name switch
            {
                "projet" => context.ProjectName ?? string.Empty,
                "section" => context.SectionPath ?? string.Empty,
                "agent" => ConversationExport.ProviderLabel(context.ProviderId),
                "date" => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                "jour" => local.ToString("dd/MM", CultureInfo.InvariantCulture),
                "semaine" => "S" + ISOWeek.GetWeekOfYear(local.DateTime).ToString("00", CultureInfo.InvariantCulture),
                "heure" => local.ToString("HH'h'mm", CultureInfo.InvariantCulture),
                _ => t[open..(end + 1)], // variable inconnue : laissée telle quelle
            });
            i = end + 1;
        }
        var expanded = CleanEmptyBrackets(AgentSessionOperations.NormalizeTitle(sb.ToString()));
        return expanded.Length <= MaxExpandedLength ? expanded : expanded[..(MaxExpandedLength - 1)].TrimEnd() + "…";
    }

    /// <summary>
    /// Titre préfixé. Un espace sépare le préfixe du titre, sauf si le préfixe se termine par « - », « _ » ou « / ».
    /// Le préfixe n'est pas ajouté deux fois ; le résultat respecte <see cref="AgentSessionOperations.MaxTitleLength"/>.
    /// </summary>
    public static string Apply(string? prefix, string title)
    {
        var p = AgentSessionOperations.NormalizeTitle(prefix);
        var t = AgentSessionOperations.NormalizeTitle(title);
        if (p.Length == 0 || t.StartsWith(p, StringComparison.Ordinal))
            return t;
        var separator = p[^1] is '-' or '_' or '/' ? string.Empty : " ";
        var result = p + separator + t;
        var max = AgentSessionOperations.MaxTitleLength;
        return result.Length <= max ? result : result[..(max - 1)].TrimEnd() + "…";
    }

    private static readonly char[] Separators = [' ', '·', '|', '—', '–', ':', ',', '-', '_', '/'];

    /// <summary>
    /// Retire ce qu'une variable vide laisse derrière elle : crochets ou parenthèses vides (« [] »), séparateurs en tête
    /// (« · Titre »). Un séparateur final voulu (« {projet} · ») est conservé ; un préfixe fait de seuls séparateurs est vide.
    /// </summary>
    private static string CleanEmptyBrackets(string text)
    {
        foreach (var empty in new[] { "[]", "()", "{}", "<>" })
            text = text.Replace(empty, string.Empty, StringComparison.Ordinal);
        text = AgentSessionOperations.NormalizeTitle(text).TrimStart(Separators);
        return text.Trim(Separators).Length == 0 ? string.Empty : text;
    }

    private static string? ProjectKey(AppSettings settings, string? projectPath)
    {
        if (string.IsNullOrEmpty(projectPath) || settings.ProjectConversationPrefixes is null)
            return null;
        return settings.ProjectConversationPrefixes.Keys.FirstOrDefault(k => ConversationFolders.PathEquals(k, projectPath));
    }
}
