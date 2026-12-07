namespace Cubane.Core.Agents.Catalog;

/// <summary>
/// Recherche périodique facultative des mises à jour (§3.3.2) : désactivée par défaut, intervalle configurable,
/// seulement pendant que Cubane est ouvert. Elle ne fait que rechercher : aucune installation n'est lancée.
/// </summary>
public static class AgentCliUpdateSchedule
{
    public const int MinIntervalHours = 24;
    public const int MaxIntervalHours = 720;

    /// <summary>Intervalles proposés : chaque jour, chaque semaine, toutes les deux semaines, chaque mois.</summary>
    public static IReadOnlyList<(int Hours, string Label)> Choices { get; } =
        [(24, "Chaque jour"), (168, "Chaque semaine"), (336, "Toutes les deux semaines"), (720, "Chaque mois")];

    public static int NormalizeInterval(int hours) => Math.Clamp(hours, MinIntervalHours, MaxIntervalHours);

    /// <summary>
    /// Vrai si une recherche est due. Une date future (horloge reculée) ne bloque pas indéfiniment : elle est traitée comme due.
    /// </summary>
    public static bool IsDue(bool enabled, int intervalHours, DateTimeOffset? lastRun, DateTimeOffset now)
    {
        if (!enabled)
            return false;
        if (lastRun is not { } last || last > now)
            return true;
        return now - last >= TimeSpan.FromHours(NormalizeInterval(intervalHours));
    }

    public static string LastRunText(DateTimeOffset? lastRun) =>
        lastRun is { } l ? $"Dernière recherche automatique : {l:dd/MM/yyyy à HH:mm}." : "Aucune recherche automatique effectuée.";
}
