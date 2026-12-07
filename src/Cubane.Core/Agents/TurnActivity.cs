using System.Globalization;

namespace Cubane.Core.Agents;

/// <summary>État du suivi d'activité d'un tour.</summary>
public enum TurnActivityState
{
    Running,
    Completed,
    Interrupted,
    Failed,
}

/// <summary>
/// Règles du volet d'activité d'un tour (cahier des charges §3.3.1) : quels événements y sont rangés plutôt que dans
/// le fil, et libellés de l'en-tête (« En réflexion… », « Temps d'activité : … »). Il s'agit de l'activité observable
/// exposée par la CLI (outils, résultats, informations de session, texte de réflexion quand la CLI le transmet) ;
/// Cubane ne reconstitue jamais un raisonnement que la CLI ne fournit pas.
/// </summary>
public static class TurnActivity
{
    /// <summary>
    /// Vrai si l'événement appartient au détail d'activité (replié par défaut) ; les réponses, erreurs, avis de Cubane,
    /// récapitulatifs et relevés de fichiers restent visibles dans le fil.
    /// </summary>
    public static bool BelongsToActivity(AgentEvent e) => e is ToolCallEvent or ToolResultEvent or SessionStartedEvent or ThinkingEvent;

    /// <summary>Première phrase d'une réflexion, montrée sous « En réflexion… » pendant le tour (comme l'aperçu de Claude).</summary>
    public static string ThinkingPreview(string text, int max = 140)
    {
        var line = text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? string.Empty;
        // Titre Markdown éventuel (« **Vérification des tests** ») : sans ses marques.
        line = line.Trim('*', '#', ' ', '_');
        return line.Length <= max ? line : line[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>
    /// Complément de l'en-tête du plan (qui montre déjà « 2/5 ») : « Étape 2/5 · Écriture des tests » pendant le tour,
    /// « Terminé » quand toutes les étapes le sont, rien sinon. Après le tour, une étape restée « en cours » n'est plus
    /// présentée comme active.
    /// </summary>
    public static string? PlanStep(IReadOnlyList<AgentWorkItem> plan, bool turnRunning)
    {
        if (plan.Count == 0)
            return null;
        if (plan.All(t => t.State == AgentWorkState.Completed))
            return "Terminé";
        var current = plan.Select((t, i) => (t, i)).FirstOrDefault(p => p.t.State == AgentWorkState.Running);
        return turnRunning && current.t is not null ? $"Étape {current.i + 1}/{plan.Count} · {current.t.Title}" : null;
    }

    /// <summary>Texte d'une réflexion pour l'affichage en texte simple : sans marques Markdown de gras ni de titre.</summary>
    public static string ThinkingText(string text) =>
        System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(text.Trim(), @"\*\*(.+?)\*\*|__(.+?)__", m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value),
            @"(?m)^#{1,6}\s+", string.Empty);

    /// <summary>État final d'après l'événement qui clôt le tour (null si l'événement ne clôt pas le tour).</summary>
    public static TurnActivityState? FinalState(AgentEvent e) => e switch
    {
        TurnCompletedEvent { IsError: true } => TurnActivityState.Failed,
        TurnCompletedEvent => TurnActivityState.Completed,
        AgentErrorEvent => TurnActivityState.Failed,
        AgentNoticeEvent n when n.Message.StartsWith("Tour interrompu", StringComparison.Ordinal) => TurnActivityState.Interrupted,
        _ => null,
    };

    public static string FormatDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
            duration = TimeSpan.Zero;
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        if (duration.TotalSeconds < 10)
            return duration.TotalSeconds.ToString("0.0", fr) + " s";
        if (duration.TotalMinutes < 1)
            return ((int)duration.TotalSeconds).ToString(fr) + " s";
        if (duration.TotalHours < 1)
            return $"{(int)duration.TotalMinutes} min {duration.Seconds:00} s";
        return $"{(int)duration.TotalHours} h {duration.Minutes:00} min";
    }

    /// <summary>Durée affichée pendant le tour : arrondie à la seconde pour ne pas clignoter.</summary>
    public static string FormatRunning(TimeSpan elapsed) =>
        elapsed.TotalMinutes < 1 ? $"{Math.Max(0, (int)elapsed.TotalSeconds)} s" : FormatDuration(elapsed);

    public static string Header(TurnActivityState state, TimeSpan elapsed) => state switch
    {
        TurnActivityState.Running => "En réflexion… " + FormatRunning(elapsed),
        TurnActivityState.Completed => "Temps d'activité : " + FormatDuration(elapsed),
        TurnActivityState.Interrupted => "Interrompu après " + FormatDuration(elapsed),
        _ => "Échec après " + FormatDuration(elapsed),
    };

    public static string CountText(int actions) => actions switch
    {
        0 => string.Empty,
        1 => "1 action",
        var n => $"{n} actions",
    };

    public const string NoDetails = "Détails d'activité non disponibles pour ce fournisseur.";

    /// <summary>Volet vide pendant le tour : la CLI n'a encore rien transmis (pas même l'ouverture de session).</summary>
    public const string WaitingForCli = "En attente de la première réponse de la CLI…";

    /// <summary>Texte du volet d'activité déplié sans aucun événement.</summary>
    public static string EmptyText(bool running) => running ? WaitingForCli : NoDetails;

    /// <summary>Délai après lequel une CLI restée muette depuis l'envoi est signalée.</summary>
    public static readonly TimeSpan SilenceWarningDelay = TimeSpan.FromSeconds(60);

    /// <summary>Avis affiché quand la CLI n'a rien renvoyé depuis <paramref name="delay"/>.</summary>
    public static string SilenceNotice(string providerName, TimeSpan delay) =>
        $"{providerName} n'a encore rien renvoyé après {FormatDuration(delay)}. La CLI est peut-être bloquée au démarrage " +
        "(connexion à renouveler, autre instance en cours, serveur MCP qui ne répond pas). Si rien ne change, cliquez sur " +
        "Arrêter : ce que la CLI a écrit sur sa sortie d'erreur sera affiché.";

    /// <summary>
    /// Avis d'interruption à la demande de l'utilisateur, suivi des dernières lignes de la sortie d'erreur de la CLI
    /// s'il y en a (utile quand elle était bloquée sans rien transmettre). Commence toujours par « Tour interrompu ».
    /// </summary>
    public static string InterruptedNotice(string? standardError, int maxLines = 15)
    {
        const string notice = "Tour interrompu à votre demande.";
        if (string.IsNullOrWhiteSpace(standardError))
            return notice;
        var lines = standardError.ReplaceLineEndings("\n").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
        var tail = string.Join("\n", lines.Skip(Math.Max(0, lines.Count - maxLines)));
        return $"{notice}\nDernières lignes de la sortie d'erreur de la CLI :\n{tail}";
    }
}
