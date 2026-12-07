using System.Globalization;

namespace Cubane.Core.Agents;

/// <summary>
/// Mise en forme des éléments du fil (cahier des charges §3.3.1) : une réponse d'agent se lit comme un texte continu
/// et la fin d'un tour comme une ligne d'état discrète, plutôt qu'une succession de panneaux techniques.
/// Ces règles ne touchent qu'à l'affichage : l'historique conserve les événements tels qu'ils ont été reçus.
/// </summary>
public static class ThreadText
{
    /// <summary>
    /// Ajoute un fragment de réponse à la suite du texte déjà affiché, séparé par un paragraphe. Les textes successifs
    /// d'un même tour (les outils appelés entre eux sont rangés dans le volet d'activité) forment ainsi une seule réponse.
    /// </summary>
    public static string JoinResponse(string existing, string addition)
    {
        if (string.IsNullOrWhiteSpace(addition))
            return existing;
        if (string.IsNullOrWhiteSpace(existing))
            return addition;
        // Un bloc de code resté ouvert avalerait la suite : on le referme avant de poursuivre.
        var separator = HasOpenFence(existing) ? "\n```\n\n" : "\n\n";
        return existing.TrimEnd() + separator + addition.TrimStart('\r', '\n');
    }

    internal static bool HasOpenFence(string text)
    {
        var open = false;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimStart(' ');
            if (raw.Length - line.Length <= 3 && line.StartsWith("```", StringComparison.Ordinal))
                open = !open;
        }
        return open;
    }

    /// <summary>
    /// Ligne d'état de fin de tour : durée, étapes et coût estimé sur une ligne ; motif d'échec et actions refusées
    /// en dessous, car ils demandent une décision de l'utilisateur.
    /// </summary>
    public static string DescribeTurn(TurnCompletedEvent r)
    {
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var stats = new List<string> { r.IsError ? "Tour terminé avec une erreur" : "Tour terminé" };
        stats.Add(TurnActivity.FormatDuration(TimeSpan.FromMilliseconds(r.DurationMs)));
        if (r.Turns > 0)
            stats.Add(r.Turns == 1 ? "1 étape" : $"{r.Turns} étapes");
        if (r.Usage is { Total: > 0 } usage)
            stats.Add($"{UsageStatistics.FormatTokens(usage.Total)} jetons ({UsageStatistics.FormatTokens(usage.OutputTokens)} en sortie)");
        if (r.ContextTokens is { } context && r.ContextWindow is { } window && window > 0)
            stats.Add($"contexte {UsageStatistics.Percent((double)context / window)}");
        if (r.CostUsd is { } cost)
            stats.Add("coût estimé " + cost.ToString("0.0000", fr) + " $");
        var lines = new List<string> { string.Join(" · ", stats) };

        if (r.IsError)
            lines.Add("Motif : " + (r.ResultText ?? r.Reason ?? "non précisé"));

        if (r.Denials.Count > 0)
        {
            lines.Add(r.Denials.Count == 1
                ? "1 action refusée par le mode d'autorisation :"
                : $"{r.Denials.Count} actions refusées par le mode d'autorisation :");
            lines.AddRange(r.Denials.Select(d => $"  • {d.ToolName} : {d.Input}"));
            lines.Add("Pour les permettre, choisissez un mode plus permissif ou ajoutez l'outil aux outils autorisés, puis relancez.");
        }
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Vrai si la fin de tour demande l'attention (échec ou actions refusées) et doit rester bien visible.</summary>
    public static bool NeedsAttention(TurnCompletedEvent r) => r.IsError || r.Denials.Count > 0;

    public const string CostExplanation =
        "Coût estimé en équivalent API. Avec un abonnement, l'usage est décompté de vos limites et non facturé à part.";
}
