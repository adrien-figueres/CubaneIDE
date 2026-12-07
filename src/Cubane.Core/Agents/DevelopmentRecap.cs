using System.Globalization;
using System.Text;
using Cubane.Core.Workspace;

namespace Cubane.Core.Agents;

public enum RecapPeriodKind
{
    Day,
    Week,
}

/// <summary>Période couverte par un récapitulatif : [<see cref="Start"/>, <see cref="End"/>[, en heure locale.</summary>
public sealed record RecapPeriod(RecapPeriodKind Kind, DateOnly FirstDay, DateOnly LastDay, DateTimeOffset Start, DateTimeOffset End)
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Journée entière (minuit à minuit, heure de <paramref name="zone"/>, locale par défaut).</summary>
    public static RecapPeriod Day(DateOnly day, TimeZoneInfo? zone = null) => Create(RecapPeriodKind.Day, day, day, zone);

    /// <summary>Semaine du lundi au dimanche contenant <paramref name="anyDay"/>.</summary>
    public static RecapPeriod Week(DateOnly anyDay, TimeZoneInfo? zone = null)
    {
        var monday = anyDay.AddDays(-(((int)anyDay.DayOfWeek + 6) % 7));
        return Create(RecapPeriodKind.Week, monday, monday.AddDays(6), zone);
    }

    public static DateOnly Today(DateTimeOffset now, TimeZoneInfo? zone = null) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone ?? TimeZoneInfo.Local).DateTime);

    private static RecapPeriod Create(RecapPeriodKind kind, DateOnly first, DateOnly last, TimeZoneInfo? zone)
    {
        zone ??= TimeZoneInfo.Local;
        return new(kind, first, last, StartOf(first, zone), StartOf(last.AddDays(1), zone));
    }

    private static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // Minuit inexistant (changement d'heure) : première heure valide de la journée.
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(30);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    public bool Contains(DateTimeOffset time) => time >= Start && time < End;

    /// <summary>« lundi 1 décembre 2026 » ou « semaine 49, du lundi 30 novembre au dimanche 6 décembre 2026 ».</summary>
    public string Label => Kind == RecapPeriodKind.Day
        ? FirstDay.ToString("dddd d MMMM yyyy", Fr)
        : $"semaine {ISOWeek.GetWeekOfYear(FirstDay.ToDateTime(TimeOnly.MinValue))}, du {FirstDay.ToString(FirstDay.Year == LastDay.Year ? "dddd d MMMM" : "dddd d MMMM yyyy", Fr)} " +
          $"au {LastDay.ToString("dddd d MMMM yyyy", Fr)}";

    /// <summary>Partie de nom de fichier : « 2026-12-01 » ou « 2026-S49 ».</summary>
    public string FileStem => Kind == RecapPeriodKind.Day
        ? FirstDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        : $"{ISOWeek.GetYear(FirstDay.ToDateTime(TimeOnly.MinValue))}-S{ISOWeek.GetWeekOfYear(FirstDay.ToDateTime(TimeOnly.MinValue)):00}";
}

/// <summary>Demande envoyée à un agent pendant la période, et ce qui en est résulté.</summary>
/// <param name="Outcome">Terminée, en échec ou sans fin enregistrée (interrompue, ou encore en cours).</param>
/// <param name="Answer">Début de la dernière réponse de l'agent pour ce tour (une ligne), si elle existe.</param>
public sealed record RecapTurn(
    DateTimeOffset Time,
    string Prompt,
    RecapTurnOutcome Outcome,
    string? Answer,
    TimeSpan Duration,
    long Tokens,
    double? CostUsd,
    IReadOnlyList<FileChange> Changes,
    int ToolErrors,
    int Denials);

public enum RecapTurnOutcome
{
    Completed,
    Failed,
    Unfinished,
}

public sealed record RecapConversation(
    string Id,
    string Title,
    string ProviderId,
    string? ParentTitle,
    string? SectionPath,
    IReadOnlyList<RecapTurn> Turns)
{
    /// <summary>Dernier état de chaque fichier touché pendant la période, trié par chemin.</summary>
    public IReadOnlyList<FileChange> Files => DevelopmentRecap.MergeChanges(Turns.SelectMany(t => t.Changes));
}

public sealed record RecapProject(string Name, string? Path, bool IsStandalone, IReadOnlyList<RecapConversation> Conversations)
{
    public IReadOnlyList<RecapTurn> Turns => Conversations.SelectMany(c => c.Turns).ToList();
    public IReadOnlyList<FileChange> Files => DevelopmentRecap.MergeChanges(Conversations.SelectMany(c => c.Turns).OrderBy(t => t.Time).SelectMany(t => t.Changes));
}

/// <summary>Chiffres d'une journée, pour le tableau d'un récapitulatif hebdomadaire.</summary>
public sealed record RecapDay(DateOnly Day, int Turns, int Conversations, int Files, TimeSpan Duration, long Tokens);

/// <summary>
/// Récapitulatif des développements faits avec les agents sur une journée ou une semaine, pour garder le fil quand on
/// mène plusieurs travaux en parallèle : par projet, les conversations actives, les demandes et leur résultat, les
/// fichiers touchés, le temps d'activité des agents et la consommation. Construit à partir de l'historique local
/// (l'activité hors de Cubane ou dans des conversations supprimées n'y figure pas).
/// </summary>
public sealed record DevelopmentRecap(RecapPeriod Period, IReadOnlyList<RecapProject> Projects, IReadOnlyList<RecapDay> Days)
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Demandes listées au plus par conversation ; les suivantes sont comptées.</summary>
    public const int MaxTurnsPerConversation = 25;

    /// <summary>Fichiers listés au plus par conversation ; les suivants sont comptés.</summary>
    public const int MaxFilesPerConversation = 20;

    public IReadOnlyList<RecapTurn> Turns => Projects.SelectMany(p => p.Turns).ToList();
    public bool IsEmpty => Projects.Count == 0;

    /// <param name="projectName">Nom affiché d'un projet à partir de son dossier.</param>
    /// <param name="sectionPath">Chemin de la section d'une conversation (null sans section).</param>
    /// <param name="projectFilter">Ne retenir que ce projet (dossier) ; null : tous les projets et « Hors projet ».</param>
    public static DevelopmentRecap Build(IEnumerable<AgentSessionRecord> records, RecapPeriod period,
        Func<string, string>? projectName = null, Func<AgentSessionRecord, string?>? sectionPath = null,
        string? projectFilter = null, TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(period);
        zone ??= TimeZoneInfo.Local;
        var all = records.ToList();
        var titles = all.ToDictionary(r => r.Id, r => r.Title, StringComparer.Ordinal);

        var conversations = new List<(AgentSessionRecord Record, RecapConversation Conversation)>();
        foreach (var record in all)
        {
            if (projectFilter is not null && (record.IsStandalone || !ConversationFolders.PathEquals(record.WorkingDirectory, projectFilter)))
                continue;
            var turns = TurnsOf(record).Where(t => period.Contains(t.Time)).ToList();
            if (turns.Count == 0)
                continue;
            conversations.Add((record, new RecapConversation(record.Id, record.Title, record.ProviderId,
                record.ParentSessionId is { } parent && titles.TryGetValue(parent, out var parentTitle) ? parentTitle : null,
                sectionPath?.Invoke(record), turns)));
        }

        var projects = conversations
            .GroupBy(c => c.Record.IsStandalone ? "\0standalone" : Path.TrimEndingDirectorySeparator(c.Record.WorkingDirectory),
                OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Select(g =>
            {
                var first = g.First().Record;
                var ordered = g.Select(c => c.Conversation).OrderBy(c => c.Turns[0].Time).ToList();
                return first.IsStandalone
                    ? new RecapProject("Hors projet", null, true, ordered)
                    : new RecapProject(projectName?.Invoke(first.WorkingDirectory) ?? Cubane.Core.Projects.ProjectEntries.FolderName(first.WorkingDirectory),
                        first.WorkingDirectory, false, ordered);
            })
            // Projet le plus actif d'abord ; « Hors projet » en dernier.
            .OrderBy(p => p.IsStandalone).ThenByDescending(p => p.Turns.Count).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var days = new List<RecapDay>();
        for (var day = period.FirstDay; day <= period.LastDay; day = day.AddDays(1))
        {
            var dayPeriod = RecapPeriod.Day(day, zone);
            var dayTurns = projects.SelectMany(p => p.Conversations.SelectMany(c => c.Turns.Where(t => dayPeriod.Contains(t.Time)).Select(t => (c.Id, Turn: t)))).ToList();
            days.Add(new RecapDay(day, dayTurns.Count, dayTurns.Select(t => t.Id).Distinct().Count(),
                MergeChanges(dayTurns.Select(t => t.Turn).SelectMany(t => t.Changes)).Count,
                TimeSpan.FromMilliseconds(dayTurns.Sum(t => t.Turn.Duration.TotalMilliseconds)), dayTurns.Sum(t => t.Turn.Tokens)));
        }
        return new DevelopmentRecap(period, projects, days);
    }

    /// <summary>Découpe une conversation en tours : chaque demande et les événements qui la suivent.</summary>
    public static IReadOnlyList<RecapTurn> TurnsOf(AgentSessionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var turns = new List<RecapTurn>();
        UserPromptEvent? prompt = null;
        var events = new List<AgentEvent>();
        foreach (var e in record.Events)
        {
            if (e is UserPromptEvent u)
            {
                if (prompt is not null)
                    turns.Add(MakeTurn(prompt, events));
                prompt = u;
                events = [];
            }
            else if (prompt is not null)
                events.Add(e);
        }
        if (prompt is not null)
            turns.Add(MakeTurn(prompt, events));
        return turns;
    }

    private static RecapTurn MakeTurn(UserPromptEvent prompt, List<AgentEvent> events)
    {
        var done = events.OfType<TurnCompletedEvent>().LastOrDefault();
        var outcome = done is null ? RecapTurnOutcome.Unfinished : done.IsError ? RecapTurnOutcome.Failed : RecapTurnOutcome.Completed;
        var answer = events.OfType<AssistantTextEvent>().LastOrDefault(a => !string.IsNullOrWhiteSpace(a.Text))?.Text;
        var text = string.IsNullOrWhiteSpace(prompt.Text)
            ? (prompt.Files is { Count: > 0 } ? "(fichiers joints)" : prompt.Images is { Count: > 1 } ? "(images)" : "(image)")
            : prompt.Text;
        return new RecapTurn(prompt.Time, FirstLine(text, 160), outcome, answer is null ? null : FirstLine(StripMarkdown(answer), 200),
            TimeSpan.FromMilliseconds(events.OfType<TurnCompletedEvent>().Sum(t => t.DurationMs)),
            events.OfType<TurnCompletedEvent>().Sum(t => t.Usage?.Total ?? 0),
            events.OfType<TurnCompletedEvent>().Any(t => t.CostUsd is not null) ? events.OfType<TurnCompletedEvent>().Sum(t => t.CostUsd ?? 0) : null,
            MergeChanges(events.OfType<FilesChangedEvent>().SelectMany(f => f.Changes)),
            events.OfType<ToolResultEvent>().Count(r => r.IsError),
            events.OfType<TurnCompletedEvent>().Sum(t => t.Denials.Count));
    }

    /// <summary>Dernier état de chaque fichier (créé puis modifié reste « créé »), trié par chemin, sans contenu capturé.</summary>
    public static IReadOnlyList<FileChange> MergeChanges(IEnumerable<FileChange> changes)
    {
        var last = new Dictionary<string, FileChangeKind>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var change in changes)
            last[change.RelativePath] = last.TryGetValue(change.RelativePath, out var before) && before == FileChangeKind.Created
                ? change.Kind == FileChangeKind.Deleted ? FileChangeKind.Deleted : FileChangeKind.Created
                : change.Kind;
        return last.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => new FileChange(p.Key, p.Value)).ToList();
    }

    // ───────────── Markdown ─────────────

    /// <summary>Récapitulatif lisible (Markdown), secrets reconnus masqués.</summary>
    public string ToMarkdown(string? scope = null, DateTimeOffset? now = null)
    {
        var sb = new StringBuilder();
        var title = Period.Kind == RecapPeriodKind.Day ? "Récapitulatif du jour" : "Récapitulatif de la semaine";
        sb.AppendLine($"# {title}{(scope is { Length: > 0 } ? " — " + OneLine(scope) : "")}").AppendLine();
        sb.AppendLine($"_{Capitalize(Period.Label)} · généré par Cubane le {(now ?? DateTimeOffset.Now).ToLocalTime().ToString("dd/MM/yyyy à HH:mm", Fr)}._").AppendLine();

        if (IsEmpty)
        {
            sb.AppendLine("Aucune demande envoyée aux agents sur cette période (d'après l'historique local de Cubane).");
            return SecretRedactor.Redact(sb.ToString().TrimEnd() + Environment.NewLine);
        }

        var turns = Turns;
        var files = MergeChanges(turns.OrderBy(t => t.Time).SelectMany(t => t.Changes));
        sb.AppendLine("## En bref").AppendLine();
        var conversationCount = Projects.Sum(p => p.Conversations.Count);
        sb.AppendLine($"- {Plural(Projects.Count(p => !p.IsStandalone), "projet")}{(Projects.Any(p => p.IsStandalone) ? " et des conversations hors projet" : "")}, " +
                      $"{Plural(conversationCount, "conversation")}, {Plural(turns.Count, "demande")}");
        var failed = turns.Count(t => t.Outcome == RecapTurnOutcome.Failed);
        var unfinished = turns.Count(t => t.Outcome == RecapTurnOutcome.Unfinished);
        if (failed + unfinished > 0)
            sb.AppendLine($"- À reprendre : {string.Join(", ", new[] { failed > 0 ? Plural(failed, "demande") + " en échec" : null, unfinished > 0 ? Plural(unfinished, "demande") + " sans fin enregistrée (interrompue ou en cours)" : null }.OfType<string>())}");
        var duration = TimeSpan.FromMilliseconds(turns.Sum(t => t.Duration.TotalMilliseconds));
        if (duration > TimeSpan.Zero)
            sb.AppendLine($"- Temps d'activité des agents : {UsageStatistics.FormatDuration(duration)}");
        if (files.Count > 0)
            sb.AppendLine($"- Fichiers touchés : {files.Count} ({CountKinds(files)})");
        var tokens = turns.Sum(t => t.Tokens);
        if (tokens > 0)
            sb.AppendLine($"- Jetons : {UsageStatistics.FormatTokens(tokens)}" +
                          (turns.Any(t => t.CostUsd is not null) ? $" · coût estimé (équivalent API) : {UsageStatistics.FormatCost(turns.Sum(t => t.CostUsd ?? 0))}" : ""));
        sb.AppendLine();

        if (Period.Kind == RecapPeriodKind.Week)
        {
            sb.AppendLine("## Jour par jour").AppendLine();
            sb.AppendLine("| Jour | Demandes | Conversations | Fichiers | Temps des agents |");
            sb.AppendLine("|---|---:|---:|---:|---:|");
            foreach (var d in Days)
                sb.AppendLine($"| {d.Day.ToString("ddd dd/MM", Fr)} | {d.Turns} | {d.Conversations} | {d.Files} | " +
                              $"{(d.Duration > TimeSpan.Zero ? UsageStatistics.FormatDuration(d.Duration) : "—")} |");
            sb.AppendLine();
        }

        foreach (var project in Projects)
        {
            var projectTurns = project.Turns;
            sb.AppendLine($"## {OneLine(project.Name)}").AppendLine();
            sb.AppendLine($"_{Plural(project.Conversations.Count, "conversation")} · {Plural(projectTurns.Count, "demande")}" +
                          (project.Files.Count > 0 ? $" · {Plural(project.Files.Count, "fichier")} touché{(project.Files.Count > 1 ? "s" : "")}" : "") + "_").AppendLine();
            foreach (var conversation in project.Conversations)
                AppendConversation(sb, conversation);
        }
        return SecretRedactor.Redact(sb.ToString().TrimEnd() + Environment.NewLine);
    }

    private void AppendConversation(StringBuilder sb, RecapConversation c)
    {
        sb.AppendLine($"### {OneLine(c.Title)}").AppendLine();
        var meta = new List<string> { ConversationExport.ProviderLabel(c.ProviderId) };
        if (c.SectionPath is { Length: > 0 } section)
            meta.Add($"section {OneLine(section)}");
        if (c.ParentTitle is { Length: > 0 } parent)
            meta.Add($"suite de « {OneLine(parent)} »");
        var duration = TimeSpan.FromMilliseconds(c.Turns.Sum(t => t.Duration.TotalMilliseconds));
        if (duration > TimeSpan.Zero)
            meta.Add(UsageStatistics.FormatDuration(duration) + " d'activité");
        sb.AppendLine("_" + string.Join(" · ", meta) + "_").AppendLine();

        foreach (var turn in c.Turns.Take(MaxTurnsPerConversation))
        {
            var local = turn.Time.ToLocalTime();
            var when = Period.Kind == RecapPeriodKind.Day ? local.ToString("HH:mm", Fr) : local.ToString("ddd dd/MM HH:mm", Fr);
            var mark = turn.Outcome switch
            {
                RecapTurnOutcome.Failed => " — ✗ échec",
                RecapTurnOutcome.Unfinished => " — ⏸ sans fin enregistrée",
                _ => string.Empty,
            };
            var extras = new List<string>();
            if (turn.Changes.Count > 0)
                extras.Add(Plural(turn.Changes.Count, "fichier"));
            if (turn.ToolErrors > 0)
                extras.Add(Plural(turn.ToolErrors, "action") + " en échec");
            if (turn.Denials > 0)
                extras.Add(Plural(turn.Denials, "action") + " refusée" + (turn.Denials > 1 ? "s" : ""));
            sb.AppendLine($"- **{when}** {Escape(turn.Prompt)}{mark}{(extras.Count > 0 ? $" _({string.Join(", ", extras)})_" : "")}");
            if (turn.Answer is { Length: > 0 } answer)
                sb.AppendLine($"  - → {Escape(answer)}");
        }
        if (c.Turns.Count > MaxTurnsPerConversation)
            sb.AppendLine($"- _… et {Plural(c.Turns.Count - MaxTurnsPerConversation, "autre demande")}_");

        var files = c.Files;
        if (files.Count > 0)
        {
            sb.AppendLine().AppendLine($"Fichiers ({CountKinds(files)}) :").AppendLine();
            foreach (var f in files.Take(MaxFilesPerConversation))
                sb.AppendLine($"- {ChangeLabel(f.Kind)} `{f.RelativePath.Replace('`', '\'')}`");
            if (files.Count > MaxFilesPerConversation)
                sb.AppendLine($"- _… et {Plural(files.Count - MaxFilesPerConversation, "autre fichier")}_");
        }
        sb.AppendLine();
    }

    private static string CountKinds(IReadOnlyList<FileChange> files)
    {
        var parts = new List<string>();
        var created = files.Count(f => f.Kind == FileChangeKind.Created);
        var modified = files.Count(f => f.Kind == FileChangeKind.Modified);
        var deleted = files.Count(f => f.Kind == FileChangeKind.Deleted);
        if (created > 0) parts.Add($"{created} créé{(created > 1 ? "s" : "")}");
        if (modified > 0) parts.Add($"{modified} modifié{(modified > 1 ? "s" : "")}");
        if (deleted > 0) parts.Add($"{deleted} supprimé{(deleted > 1 ? "s" : "")}");
        return string.Join(", ", parts);
    }

    private static string ChangeLabel(FileChangeKind kind) => kind switch
    {
        FileChangeKind.Created => "Créé",
        FileChangeKind.Deleted => "Supprimé",
        _ => "Modifié",
    };

    private static string Plural(int count, string noun)
    {
        if (count <= 1)
            return $"{count} {noun}";
        // « autre demande » → « autres demandes » : chaque mot prend la marque du pluriel.
        return $"{count} " + string.Join(' ', noun.Split(' ').Select(w => w.EndsWith('s') ? w : w + "s"));
    }

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Fr) + text[1..];

    private static string OneLine(string text) => text.ReplaceLineEndings(" ").Trim();

    private static string FirstLine(string text, int max)
    {
        var line = text.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? string.Empty;
        return line.Length <= max ? line : line[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>
    /// Ligne de résumé lisible d'une réponse : la première phrase plutôt qu'un titre (« ## Fait »), sans marque de
    /// titre, de citation ou de liste en tête ; les blocs de code sont ignorés.
    /// </summary>
    private static string StripMarkdown(string text)
    {
        var lines = new List<(string Text, bool Heading)>();
        var inFence = false;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var l = raw.Trim();
            if (l.StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }
            if (inFence || l.Length == 0)
                continue;
            var cleaned = l.TrimStart('#', '>', '-', '*', ' ');
            if (cleaned.Length > 0)
                lines.Add((cleaned, l.StartsWith('#')));
        }
        var chosen = lines.FirstOrDefault(l => !l.Heading).Text ?? lines.FirstOrDefault().Text ?? string.Empty;
        return chosen;
    }

    /// <summary>Texte repris d'une demande ou d'une réponse, déjà sur une ligne : repris tel quel.</summary>
    private static string Escape(string text) => text;
}
