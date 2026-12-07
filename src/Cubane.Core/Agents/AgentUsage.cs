using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cubane.Core.Files;

namespace Cubane.Core.Agents;

/// <summary>Dernier état connu d'une limite d'usage d'un fournisseur (une ligne par fournisseur et type de limite).</summary>
public sealed record UsageLimitInfo(
    string ProviderId,
    string LimitType,
    string Status,
    double? Utilization,
    DateTimeOffset? ResetsAt,
    DateTimeOffset ObservedAt,
    bool IsUsingOverage = false)
{
    /// <summary>La fenêtre de la limite est terminée : l'état n'est plus d'actualité.</summary>
    public bool IsExpired(DateTimeOffset now) => ResetsAt is { } r && r <= now;

    public bool IsRejected => Status == "rejected";
    public bool IsWarning => Status == "allowed_warning";

    /// <summary>Part consommée connue : celle annoncée, ou 100 % pour une limite atteinte.</summary>
    public double? KnownFraction => Utilization ?? (IsRejected ? 1 : null);
}

/// <summary>Libellés et conventions des limites d'usage annoncées par les CLI.</summary>
public static class UsageLimits
{
    public const string FiveHour = "five_hour";

    /// <summary>
    /// Part consommée ramenée entre 0 et 1. La CLI la donne en fraction ; une valeur supérieure à 1,5 est lue comme un
    /// pourcentage. Une valeur négative ou non finie est ignorée.
    /// </summary>
    public static double? NormalizeUtilization(double? value)
    {
        if (value is not { } v || double.IsNaN(v) || double.IsInfinity(v) || v < 0)
            return null;
        if (v > 1.5)
            v /= 100;
        return Math.Min(v, 1.5);
    }

    public static string LimitLabel(string? type) => type switch
    {
        "five_hour" => "Limite sur 5 heures",
        "seven_day" => "Limite hebdomadaire",
        "seven_day_opus" => "Limite hebdomadaire (Opus)",
        "seven_day_sonnet" => "Limite hebdomadaire (Sonnet)",
        "seven_day_overage_included" => "Allocation hebdomadaire incluse",
        "overage" => "Usage supplémentaire",
        null or "" => "Limite d'usage",
        _ => $"Limite « {type} »",
    };

    public static string StatusLabel(string status) => status switch
    {
        "allowed" => "Disponible",
        "allowed_warning" => "Proche de la limite",
        "rejected" => "Limite atteinte",
        _ => status,
    };

    /// <summary>Durée de la fenêtre glissante d'une limite, si elle est connue.</summary>
    public static TimeSpan? WindowLength(string? type) => type switch
    {
        "five_hour" => TimeSpan.FromHours(5),
        { } t when t.StartsWith("seven_day", StringComparison.Ordinal) => TimeSpan.FromDays(7),
        _ => null,
    };

    /// <summary>
    /// Intègre un nouvel état. Un état sans part consommée garde la part connue de la même fenêtre (même date de
    /// réinitialisation) : la CLI ne la répète pas à chaque événement.
    /// </summary>
    public static List<UsageLimitInfo> Merge(IEnumerable<UsageLimitInfo> existing, UsageLimitInfo update)
    {
        var list = existing.ToList();
        var index = list.FindIndex(l => l.ProviderId == update.ProviderId && l.LimitType == update.LimitType);
        if (index >= 0)
        {
            var previous = list[index];
            if (update.Utilization is null && previous.Utilization is not null && previous.ResetsAt == update.ResetsAt && !update.IsRejected)
                update = update with { Utilization = previous.Utilization };
            list[index] = update;
        }
        else
        {
            list.Add(update);
        }
        return list;
    }

    public static UsageLimitInfo FromEvent(string providerId, UsageLimitEvent e) =>
        new(providerId, string.IsNullOrEmpty(e.LimitType) ? "unknown" : e.LimitType, e.Status, e.Utilization, e.ResetsAt, e.Time, e.IsUsingOverage);
}

/// <summary>Derniers états des limites d'usage, conservés entre deux lancements (<c>agents/usage-limits.json</c>).</summary>
public sealed class UsageLimitStore(string path)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string Path { get; } = path;

    public static string DefaultPath(string configDirectory) => System.IO.Path.Combine(configDirectory, "agents", "usage-limits.json");

    public IReadOnlyList<UsageLimitInfo> Load()
    {
        try
        {
            return File.Exists(Path) ? JsonSerializer.Deserialize<List<UsageLimitInfo>>(File.ReadAllText(Path), JsonOptions) ?? [] : [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return [];
        }
    }

    public Task SaveAsync(IReadOnlyList<UsageLimitInfo> limits, CancellationToken ct = default) =>
        AtomicFile.WriteAllTextAsync(Path, JsonSerializer.Serialize(limits, JsonOptions), ct);
}

/// <summary>Consommation d'un tour terminé.</summary>
public sealed record TurnUsagePoint(DateTimeOffset Time, TokenUsage Usage, double? CostUsd, long? ContextTokens, long? ContextWindow);

/// <summary>Consommation d'une conversation, tirée des fins de tour de son historique.</summary>
public sealed record SessionUsage(
    string SessionId,
    string Title,
    string ProviderId,
    string WorkingDirectory,
    bool IsStandalone,
    DateTimeOffset Updated,
    IReadOnlyList<TurnUsagePoint> Turns)
{
    public TokenUsage Total => Turns.Aggregate(TokenUsage.Zero, (sum, t) => sum + t.Usage);

    /// <summary>Somme des coûts estimés ; null si aucun tour n'en a rapporté.</summary>
    public double? CostUsd => Turns.Any(t => t.CostUsd is not null) ? Turns.Sum(t => t.CostUsd ?? 0) : null;

    /// <summary>Dernier tour qui indique la taille de son contexte.</summary>
    public TurnUsagePoint? LastContext => Turns.LastOrDefault(t => t.ContextTokens is not null);

    public IEnumerable<TurnUsagePoint> Since(DateTimeOffset from) => Turns.Where(t => t.Time >= from);

    public static SessionUsage From(AgentSessionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var turns = record.Events.OfType<TurnCompletedEvent>()
            .Select(t => new TurnUsagePoint(t.Time, t.Usage ?? TokenUsage.Zero, t.CostUsd, t.ContextTokens, t.ContextWindow))
            .ToList();
        return new(record.Id, record.Title, record.ProviderId, record.WorkingDirectory, record.IsStandalone, record.Updated, turns);
    }
}

/// <summary>Ligne d'une répartition (projet, fournisseur, conversation ou jour).</summary>
public sealed record UsageRow(string Key, TokenUsage Usage, double? CostUsd, int Turns, int Sessions);

/// <summary>Synthèse de consommation calculée sur l'historique local de Cubane.</summary>
public sealed record UsageReport(
    DateTimeOffset Now,
    UsageRow LastFiveHours,
    UsageRow Today,
    UsageRow LastSevenDays,
    UsageRow AllTime,
    double TokensPerHour,
    IReadOnlyList<UsageRow> TopSessions,
    IReadOnlyList<UsageRow> ByProject,
    IReadOnlyList<UsageRow> ByProvider,
    IReadOnlyList<UsageRow> Daily);

/// <summary>Projection d'une limite d'usage d'après le rythme récent : toujours une estimation.</summary>
/// <param name="Fraction">Part consommée actuelle (0 à 1).</param>
/// <param name="ProjectedFraction">Part estimée à la réinitialisation si le rythme se maintient ; null si inconnue.</param>
/// <param name="TimeToFull">Délai estimé avant d'atteindre la limite, s'il précède la réinitialisation.</param>
public sealed record UsageProjection(double Fraction, double? ProjectedFraction, TimeSpan? TimeToFull);

/// <summary>Ce qu'affiche la jauge ronde.</summary>
public enum UsageGaugeKind
{
    /// <summary>Aucune donnée : jauge vide.</summary>
    None,
    /// <summary>Part d'une limite annoncée par la CLI.</summary>
    ReportedLimit,
    /// <summary>Part d'un budget de jetons choisi par l'utilisateur (estimation locale).</summary>
    Budget,
    /// <summary>Remplissage de la fenêtre de contexte de la conversation affichée.</summary>
    Context,
}

public sealed record UsageGauge(UsageGaugeKind Kind, double? Fraction, string Caption, string Detail, bool IsWarning);

/// <summary>Calculs de consommation à partir de l'historique (sans interface, testables).</summary>
public static class UsageStatistics
{
    public static readonly TimeSpan FiveHours = TimeSpan.FromHours(5);
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <param name="projectKey">Clé de regroupement par projet (par défaut le dossier principal, ou « hors projet »).</param>
    public static UsageReport Build(IReadOnlyCollection<SessionUsage> sessions, DateTimeOffset now, int top = 5,
        Func<SessionUsage, string>? projectKey = null)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        projectKey ??= s => s.IsStandalone ? StandaloneKey : s.WorkingDirectory;
        var fiveHours = now - FiveHours;
        var today = new DateTimeOffset(now.Date, now.Offset);
        var week = now - TimeSpan.FromDays(7);

        UsageRow Row(string key, IEnumerable<SessionUsage> group, DateTimeOffset from)
        {
            TokenUsage usage = TokenUsage.Zero;
            double? cost = null;
            int turns = 0, count = 0;
            foreach (var s in group)
            {
                var any = false;
                foreach (var t in s.Since(from))
                {
                    usage += t.Usage;
                    if (t.CostUsd is { } c) cost = (cost ?? 0) + c;
                    turns++;
                    any = true;
                }
                if (any) count++;
            }
            return new UsageRow(key, usage, cost, turns, count);
        }

        var recent = Row("5h", sessions, fiveHours);
        var firstRecent = sessions.SelectMany(s => s.Since(fiveHours)).Select(t => t.Time).DefaultIfEmpty(now).Min();
        // Rythme : jetons des 5 dernières heures rapportés à la durée réellement couverte (au moins une heure).
        var hours = Math.Max(1, (now - firstRecent).TotalHours);
        var rate = recent.Usage.Total / hours;

        var daily = Enumerable.Range(0, 7).Select(i =>
        {
            var start = today.AddDays(-6 + i);
            var end = start.AddDays(1);
            var turns = sessions.SelectMany(s => s.Turns.Where(t => t.Time >= start && t.Time < end).Select(t => (s.SessionId, t))).ToList();
            return new UsageRow(start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                turns.Aggregate(TokenUsage.Zero, (sum, x) => sum + x.t.Usage),
                turns.Any(x => x.t.CostUsd is not null) ? turns.Sum(x => x.t.CostUsd ?? 0) : null,
                turns.Count, turns.Select(x => x.SessionId).Distinct().Count());
        }).ToList();

        static IReadOnlyList<UsageRow> Ranked(IEnumerable<UsageRow> rows) =>
            rows.Where(r => r.Turns > 0).OrderByDescending(r => r.Usage.Total).ThenByDescending(r => r.CostUsd ?? 0).ToList();

        return new UsageReport(
            now,
            recent,
            Row("today", sessions, today),
            Row("7d", sessions, week),
            Row("all", sessions, DateTimeOffset.MinValue),
            rate,
            Ranked(sessions.Select(s => Row(s.SessionId, [s], week))).Take(top).ToList(),
            Ranked(sessions.GroupBy(projectKey, StringComparer.OrdinalIgnoreCase).Select(g => Row(g.Key, g, week))),
            Ranked(sessions.GroupBy(s => s.ProviderId, StringComparer.Ordinal).Select(g => Row(g.Key, g, week))),
            daily);
    }

    /// <summary>Clé de regroupement des conversations hors projet.</summary>
    public const string StandaloneKey = "\0standalone";

    /// <summary>Jetons consommés depuis une date, pour un fournisseur (tous si null).</summary>
    public static TokenUsage TokensSince(IEnumerable<SessionUsage> sessions, DateTimeOffset from, string? providerId = null) =>
        sessions.Where(s => providerId is null || s.ProviderId == providerId)
            .SelectMany(s => s.Since(from)).Aggregate(TokenUsage.Zero, (sum, t) => sum + t.Usage);

    /// <summary>
    /// Projection d'une limite annoncée : la part consommée est rapportée aux jetons que Cubane a vus passer dans la même
    /// fenêtre, puis prolongée au rythme récent jusqu'à la réinitialisation. L'usage fait hors de Cubane n'est pas vu :
    /// c'est une estimation. Null sans part consommée connue.
    /// </summary>
    public static UsageProjection? Project(UsageLimitInfo limit, IReadOnlyCollection<SessionUsage> sessions, DateTimeOffset now, double tokensPerHour)
    {
        ArgumentNullException.ThrowIfNull(limit);
        if (limit.KnownFraction is not { } fraction || limit.IsExpired(now))
            return null;
        if (limit.ResetsAt is not { } resets || UsageLimits.WindowLength(limit.LimitType) is not { } window)
            return new UsageProjection(fraction, null, null);
        var windowStart = resets - window;
        var windowTokens = TokensSince(sessions, windowStart, limit.ProviderId).Total;
        var hoursLeft = (resets - now).TotalHours;
        // Fenêtre plus longue que 5 h (hebdomadaire) : le rythme d'une séance ne vaut pas pour des jours ; on prend le
        // rythme moyen depuis le début de la fenêtre.
        if (window > FiveHours)
            tokensPerHour = windowTokens / Math.Max(1, (now - windowStart).TotalHours);
        if (windowTokens <= 0 || tokensPerHour <= 0 || hoursLeft <= 0 || fraction <= 0)
            return new UsageProjection(fraction, null, null);
        var fractionPerHour = fraction / windowTokens * tokensPerHour;
        var projected = fraction + fractionPerHour * hoursLeft;
        TimeSpan? toFull = fraction < 1 && projected >= 1 ? TimeSpan.FromHours((1 - fraction) / fractionPerHour) : null;
        return new UsageProjection(fraction, projected, toFull);
    }

    /// <summary>Projection d'un budget de jetons choisi par l'utilisateur sur une fenêtre glissante de 5 heures.</summary>
    public static UsageProjection ProjectBudget(long budget, long windowTokens, double tokensPerHour)
    {
        if (budget <= 0)
            throw new ArgumentOutOfRangeException(nameof(budget));
        var fraction = (double)windowTokens / budget;
        TimeSpan? toFull = fraction < 1 && tokensPerHour > 0 ? TimeSpan.FromHours((budget - windowTokens) / tokensPerHour) : null;
        return new UsageProjection(fraction, null, toFull is { } t && t <= FiveHours ? t : null);
    }

    /// <summary>
    /// Choix de la jauge : limite annoncée par la CLI du fournisseur (la plus consommée, non expirée), sinon budget de
    /// l'utilisateur (estimation), sinon remplissage du contexte de la conversation affichée.
    /// </summary>
    public static UsageGauge Gauge(IReadOnlyList<UsageLimitInfo> limits, IReadOnlyCollection<SessionUsage> sessions, DateTimeOffset now,
        string? providerId, long? budget, SessionUsage? current)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var reported = limits.Where(l => !l.IsExpired(now) && l.KnownFraction is not null && (providerId is null || l.ProviderId == providerId))
            .OrderByDescending(l => l.KnownFraction).FirstOrDefault();
        if (reported is not null)
        {
            var fraction = reported.KnownFraction!.Value;
            var detail = $"{UsageLimits.LimitLabel(reported.LimitType)} : {Percent(fraction)} utilisé"
                         + (reported.ResetsAt is { } r ? $", réinitialisation {FormatReset(r, now)}" : string.Empty) + ".";
            return new UsageGauge(UsageGaugeKind.ReportedLimit, fraction, Percent(fraction), detail, reported.IsWarning || reported.IsRejected || fraction >= 0.8);
        }

        if (budget is { } b && b > 0)
        {
            var used = TokensSince(sessions, now - FiveHours).Total;
            var fraction = (double)used / b;
            return new UsageGauge(UsageGaugeKind.Budget, fraction, "≈" + Percent(fraction),
                $"Estimation : {FormatTokens(used)} jetons sur 5 h pour un budget de {FormatTokens(b)}.", fraction >= 0.8);
        }

        if (current?.LastContext is { ContextTokens: { } tokens, ContextWindow: { } contextWindow } && contextWindow > 0)
        {
            var fraction = (double)tokens / contextWindow;
            return new UsageGauge(UsageGaugeKind.Context, fraction, Percent(fraction),
                $"Contexte de la conversation : {FormatTokens(tokens)} / {FormatTokens(contextWindow)} jetons.", fraction >= 0.8);
        }

        var recent = TokensSince(sessions, now - FiveHours).Total;
        return new UsageGauge(UsageGaugeKind.None, null, recent > 0 ? FormatTokens(recent) : "—",
            recent > 0 ? $"{FormatTokens(recent)} jetons sur les 5 dernières heures. Limite non communiquée par la CLI."
                : "Aucune consommation récente enregistrée.", false);
    }

    /// <summary>Message d'erreur, ou null si le budget convient (entier positif, espaces et « k »/« M » acceptés).</summary>
    public static string? TryParseTokenCount(string? text, out long budget)
    {
        budget = 0;
        var t = (text ?? string.Empty).Replace(" ", "").Replace(" ", "").Replace(" ", "").Trim();
        if (t.Length == 0)
            return "Indiquez un nombre de jetons, par exemple 2 M ou 500 k.";
        double factor = 1;
        if (t.EndsWith('k') || t.EndsWith('K')) { factor = 1_000; t = t[..^1]; }
        else if (t.EndsWith('M') || t.EndsWith('m')) { factor = 1_000_000; t = t[..^1]; }
        if (!double.TryParse(t.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value <= 0 || value * factor > 1e13)
            return "Nombre de jetons invalide.";
        budget = (long)Math.Round(value * factor);
        return budget > 0 ? null : "Nombre de jetons invalide.";
    }

    public static string Percent(double fraction) =>
        (Math.Round(fraction * 100)).ToString("0", Fr) + " %";

    /// <summary>Nombre de jetons abrégé : 950, 12,4 k, 3,2 M.</summary>
    public static string FormatTokens(long tokens) => tokens switch
    {
        < 1_000 => tokens.ToString(Fr),
        < 1_000_000 => (tokens / 1_000d).ToString(tokens < 100_000 ? "0.#" : "0", Fr) + " k",
        < 1_000_000_000 => (tokens / 1_000_000d).ToString(tokens < 100_000_000 ? "0.#" : "0", Fr) + " M",
        _ => (tokens / 1_000_000_000d).ToString("0.#", Fr) + " Md",
    };

    public static string FormatCost(double? cost) => cost is { } c ? c.ToString("0.00", Fr) + " $" : "—";

    /// <summary>« dans 2 h 15 » ou « à 18:30 » / « le 02/12 à 18:30 ».</summary>
    public static string FormatReset(DateTimeOffset resets, DateTimeOffset now)
    {
        var left = resets - now;
        if (left <= TimeSpan.Zero)
            return "passée";
        if (left < TimeSpan.FromHours(1))
            return $"dans {Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} min";
        if (left < TimeSpan.FromHours(12))
            return $"dans {(int)left.TotalHours} h {left.Minutes:00}";
        var local = resets.ToLocalTime();
        return local.Date == now.ToLocalTime().Date ? $"à {local:HH:mm}" : $"le {local:dd/MM} à {local:HH:mm}";
    }

    public static string FormatDuration(TimeSpan span) => span.TotalHours >= 1
        ? $"{(int)span.TotalHours} h {span.Minutes:00}"
        : $"{Math.Max(1, (int)Math.Ceiling(span.TotalMinutes))} min";
}
