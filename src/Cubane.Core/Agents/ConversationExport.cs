using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cubane.Core.Workspace;

namespace Cubane.Core.Agents;

/// <summary>Contenu d'un export de conversation.</summary>
public sealed record ConversationExportOptions
{
    /// <summary>Rapport complet : demandes, réponses, actions, fichiers modifiés et bilans de tour.</summary>
    public static ConversationExportOptions Full { get; } = new();

    /// <summary>Demandes et réponses de l'agent seulement, sans le détail des actions.</summary>
    public static ConversationExportOptions ResponsesOnly { get; } = new() { IncludeTools = false, IncludeTurnSummaries = false, IncludeNotices = false };

    public bool IncludePrompts { get; init; } = true;
    public bool IncludeTools { get; init; } = true;
    public bool IncludeThinking { get; init; }
    public bool IncludeFileChanges { get; init; } = true;
    public bool IncludeTurnSummaries { get; init; } = true;
    /// <summary>Informations de Cubane et erreurs.</summary>
    public bool IncludeNotices { get; init; } = true;
}

/// <summary>Format de fichier d'export, déduit de l'extension choisie.</summary>
public enum ConversationExportFormat
{
    Markdown,
    Json,
}

/// <summary>Conversation à exporter, avec son niveau dans l'arbre (0 pour une conversation principale).</summary>
public sealed record ExportedConversation(AgentSessionRecord Record, int Depth = 0, string? SectionName = null);

/// <summary>
/// Export lisible des conversations avec les agents, pour garder une trace de ce qui a été demandé et fait.
/// Le texte reçu est repris tel quel (déjà expurgé des secrets reconnus à l'enregistrement de l'historique) ; seuls les
/// titres et la structure sont produits par Cubane.
/// </summary>
public static class ConversationExport
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static ConversationExportFormat FormatFor(string path) =>
        Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) ? ConversationExportFormat.Json : ConversationExportFormat.Markdown;

    /// <summary>Nom de fichier proposé : titre nettoyé et date, sans caractère interdit sous Windows ou Linux.</summary>
    public static string SuggestFileName(string title, DateTimeOffset date, string extension = ".md")
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '/', '\\', '|', '?', '*']).ToHashSet();
        var clean = new string(title.Select(c => invalid.Contains(c) || char.IsControl(c) ? ' ' : c).ToArray());
        clean = string.Join(' ', clean.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (clean.Length > 60)
            clean = clean[..60].TrimEnd('.', ' ');
        if (clean.Length == 0)
            clean = "conversation";
        return $"{clean} - {date.ToLocalTime():yyyy-MM-dd}{extension}";
    }

    public static string Export(ConversationExportFormat format, string title, IReadOnlyList<ExportedConversation> conversations,
        ConversationExportOptions options, Func<AgentSessionRecord, string>? projectName = null, DateTimeOffset? now = null) =>
        // Les conversations ouvertes ne sont expurgées qu'à l'écriture de l'historique : l'export l'est aussi.
        SecretRedactor.Redact(format == ConversationExportFormat.Json
            ? ToJson(title, conversations, options, projectName, now)
            : ToMarkdown(title, conversations, options, projectName, now));

    public static string ToMarkdown(string title, IReadOnlyList<ExportedConversation> conversations, ConversationExportOptions options,
        Func<AgentSessionRecord, string>? projectName = null, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(options);
        var sb = new StringBuilder();
        var exportedAt = (now ?? DateTimeOffset.Now).ToLocalTime();
        sb.AppendLine($"# {OneLine(title)}").AppendLine();
        sb.AppendLine($"_Exporté depuis Cubane le {exportedAt.ToString("dd/MM/yyyy à HH:mm", Fr)}._").AppendLine();

        var usages = conversations.Select(c => SessionUsage.From(c.Record)).ToList();
        var total = usages.Aggregate(TokenUsage.Zero, (sum, u) => sum + u.Total);
        var cost = usages.Any(u => u.CostUsd is not null) ? usages.Sum(u => u.CostUsd ?? 0) : (double?)null;
        var turnCount = usages.Sum(u => u.Turns.Count);

        // Synthèse : ce qui a été fait, en un coup d'œil.
        sb.AppendLine("## Synthèse").AppendLine();
        sb.AppendLine($"- Conversations : {conversations.Count}");
        sb.AppendLine($"- Tours : {turnCount}");
        if (total.Total > 0)
            sb.AppendLine($"- Jetons : {UsageStatistics.FormatTokens(total.Total)} (entrée {UsageStatistics.FormatTokens(total.InputTokens)}, " +
                          $"cache {UsageStatistics.FormatTokens(total.CacheReadTokens + total.CacheCreationTokens)}, sortie {UsageStatistics.FormatTokens(total.OutputTokens)})");
        if (cost is { } c)
            sb.AppendLine($"- Coût estimé (équivalent API) : {c.ToString("0.00", Fr)} $");
        var changes = AllChanges(conversations.Select(c => c.Record));
        if (options.IncludeFileChanges && changes.Count > 0)
        {
            sb.AppendLine($"- Fichiers touchés : {changes.Count}").AppendLine();
            foreach (var (path, kind) in changes)
                sb.AppendLine($"  - {ChangeLabel(kind)} `{path}`");
        }
        sb.AppendLine();

        foreach (var conversation in conversations)
            AppendConversation(sb, conversation, options, projectName);
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    private static void AppendConversation(StringBuilder sb, ExportedConversation conversation, ConversationExportOptions options,
        Func<AgentSessionRecord, string>? projectName)
    {
        var r = conversation.Record;
        var heading = new string('#', Math.Min(2 + conversation.Depth, 4));
        sb.AppendLine($"{heading} {(conversation.Depth > 0 ? "↳ " : "")}{OneLine(r.Title)}").AppendLine();
        var meta = new List<string>
        {
            $"Projet : {(r.IsStandalone ? "hors projet" : projectName?.Invoke(r) ?? r.WorkingDirectory)}",
            $"Agent : {ProviderLabel(r.ProviderId)}",
            $"Créée le {r.Created.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}",
            $"dernière activité le {r.Updated.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}",
        };
        if (conversation.SectionName is { Length: > 0 } section)
            meta.Insert(1, $"Section : {section}");
        sb.AppendLine("_" + string.Join(" · ", meta) + "_").AppendLine();

        var turn = 0;
        var toolNames = new Dictionary<string, ToolCallEvent>(StringComparer.Ordinal);
        foreach (var e in r.Events)
        {
            switch (e)
            {
                case UserPromptEvent u:
                    turn++;
                    sb.AppendLine($"{heading}# Tour {turn} — {u.Time.ToLocalTime().ToString("dd/MM/yyyy HH:mm", Fr)}").AppendLine();
                    if (options.IncludePrompts)
                    {
                        sb.AppendLine("**Demande**").AppendLine();
                        if (!string.IsNullOrWhiteSpace(u.Text))
                            AppendQuote(sb, u.Text);
                        if (u.Files is { Count: > 0 } files)
                            foreach (var file in files) sb.AppendLine($"Fichier joint : {file.Label}");
                        if (u.Images is { Count: > 0 } images)
                            sb.AppendLine($"_Image{(images.Count > 1 ? "s" : "")} jointe{(images.Count > 1 ? "s" : "")} : " +
                                          string.Join(", ", images.Select(Path.GetFileName)) + "_").AppendLine();
                    }
                    break;
                case AssistantTextEvent a:
                    sb.AppendLine($"**Réponse de {ProviderLabel(r.ProviderId)}**").AppendLine();
                    sb.AppendLine(Fence(a.Text.Trim())).AppendLine();
                    break;
                case ThinkingEvent th when options.IncludeThinking:
                    sb.AppendLine("<details><summary>Réflexion transmise par la CLI</summary>").AppendLine();
                    AppendQuote(sb, th.Text);
                    sb.AppendLine("</details>").AppendLine();
                    break;
                case ToolCallEvent t:
                    toolNames[t.Id] = t;
                    if (options.IncludeTools)
                        sb.AppendLine($"- {(t.ParentToolUseId is null ? "" : "↳ sous-agent · ")}**{OneLine(t.Name)}** {InlineCode(t.Summary)}");
                    break;
                case ToolResultEvent res when options.IncludeTools && res.IsError:
                    var name = toolNames.TryGetValue(res.ToolCallId, out var call) ? call.Name : "outil";
                    sb.AppendLine($"  - ✗ échec de {OneLine(name)} : {OneLine(Shorten(res.Content, 200))}");
                    break;
                case FilesChangedEvent f when options.IncludeFileChanges && f.Changes.Count > 0:
                    sb.AppendLine().AppendLine($"**Fichiers modifiés ({f.Changes.Count}{(f.Truncated ? ", relevé partiel" : "")})**").AppendLine();
                    foreach (var change in f.Changes)
                        sb.AppendLine($"- {ChangeLabel(change.Kind)} `{change.RelativePath}`");
                    if (f.ConcurrentSessions.Count > 0)
                        sb.AppendLine($"- _Autres conversations actives pendant le tour : {string.Join(", ", f.ConcurrentSessions.Select(OneLine))}_");
                    sb.AppendLine();
                    break;
                case WorkspaceObservedEvent observed when options.IncludeFileChanges:
                    sb.AppendLine($"- Disque (auteur non déterminé) : {InlineCode(observed.Path ?? observed.Warning ?? "Relevé partiel")}");
                    break;
                case CodeActionProgressEvent progress when options.IncludeTools:
                    foreach (var action in progress.Actions)
                        sb.AppendLine($"- CLI (mise à jour de l’action) : {InlineCode(action.Path ?? action.Summary)}");
                    break;
                case TurnVerificationEvent verified when options.IncludeTurnSummaries:
                    sb.AppendLine($"- Vérification liée au tour {InlineCode(verified.TurnId)} : {OneLine(verified.Result.Name)} · {verified.Result.Source} · {verified.Result.Status} · code {verified.Result.ExitCode?.ToString() ?? "non fourni"}");
                    break;
                case ConcurrentFileEvent concurrent when options.IncludeFileChanges:
                    sb.AppendLine($"- Ciblage simultané : {InlineCode(concurrent.Path)} · {OneLine(string.Join(", ", concurrent.Sessions))}");
                    break;
                case TurnCompletedEvent done when options.IncludeTurnSummaries:
                    sb.AppendLine().AppendLine("> " + ThreadText.DescribeTurn(done).ReplaceLineEndings(Environment.NewLine + "> ")).AppendLine();
                    break;
                case AgentErrorEvent err when options.IncludeNotices:
                    sb.AppendLine($"> **Erreur** : {OneLine(err.Message)}").AppendLine();
                    break;
                case AgentNoticeEvent n when options.IncludeNotices:
                    sb.AppendLine($"> _Cubane : {OneLine(n.Message)}_").AppendLine();
                    break;
            }
        }
        if (turn == 0)
            sb.AppendLine("_Aucun échange dans cette conversation._").AppendLine();
        sb.AppendLine("---").AppendLine();
    }

    /// <summary>Version structurée, pour un traitement automatique : métadonnées et échanges retenus par les options.</summary>
    public static string ToJson(string title, IReadOnlyList<ExportedConversation> conversations, ConversationExportOptions options,
        Func<AgentSessionRecord, string>? projectName = null, DateTimeOffset? now = null)
    {
        var payload = new
        {
            schemaVersion = 1,
            title,
            exportedAt = now ?? DateTimeOffset.Now,
            conversations = conversations.Select(c => new
            {
                id = c.Record.Id,
                parentId = c.Record.ParentSessionId,
                title = c.Record.Title,
                section = c.SectionName,
                project = c.Record.IsStandalone ? null : projectName?.Invoke(c.Record) ?? c.Record.WorkingDirectory,
                workingDirectory = c.Record.WorkingDirectory,
                isStandalone = c.Record.IsStandalone,
                provider = c.Record.ProviderId,
                created = c.Record.Created,
                updated = c.Record.Updated,
                usage = SessionUsage.From(c.Record) is var u ? new { total = u.Total.Total, detail = u.Total, costUsd = u.CostUsd, turns = u.Turns.Count } : null,
                events = c.Record.Events.Where(e => Keep(e, options)).ToList(),
            }),
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    private static bool Keep(AgentEvent e, ConversationExportOptions o) => e switch
    {
        UserPromptEvent => o.IncludePrompts,
        AssistantTextEvent => true,
        ThinkingEvent => o.IncludeThinking,
        ToolCallEvent or ToolResultEvent => o.IncludeTools,
        CodeActionProgressEvent => o.IncludeTools,
        FilesChangedEvent => o.IncludeFileChanges,
        WorkspaceObservedEvent or ConcurrentFileEvent => o.IncludeFileChanges,
        TurnCompletedEvent => o.IncludeTurnSummaries,
        TurnVerificationEvent => o.IncludeTurnSummaries,
        AgentErrorEvent or AgentNoticeEvent or SessionStartedEvent => o.IncludeNotices,
        _ => false,
    };

    /// <summary>Dernier état de chaque fichier touché dans les conversations, trié par chemin.</summary>
    private static List<(string Path, FileChangeKind Kind)> AllChanges(IEnumerable<AgentSessionRecord> records)
    {
        var last = new Dictionary<string, FileChangeKind>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var f in records.SelectMany(r => r.Events.OfType<FilesChangedEvent>()))
            foreach (var change in f.Changes)
                last[change.RelativePath] = last.TryGetValue(change.RelativePath, out var before) && before == FileChangeKind.Created && change.Kind == FileChangeKind.Modified
                    ? FileChangeKind.Created
                    : change.Kind;
        return last.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p => (p.Key, p.Value)).ToList();
    }

    private static string ChangeLabel(FileChangeKind kind) => kind switch
    {
        FileChangeKind.Created => "Créé",
        FileChangeKind.Deleted => "Supprimé",
        _ => "Modifié",
    };

    public static string ProviderLabel(string providerId) => providerId switch
    {
        "claude-code" => "Claude Code",
        "codex" => "Codex",
        "gemini" => "Gemini",
        "" => "agent",
        _ => providerId,
    };

    private static void AppendQuote(StringBuilder sb, string text)
    {
        foreach (var line in text.Trim().ReplaceLineEndings("\n").Split('\n'))
            sb.AppendLine(line.Length == 0 ? ">" : "> " + line);
        sb.AppendLine();
    }

    /// <summary>Le texte de l'agent est déjà du Markdown : repris tel quel, avec ses blocs de code refermés.</summary>
    private static string Fence(string markdown) => ThreadText.HasOpenFence(markdown) ? markdown + Environment.NewLine + "```" : markdown;

    private static string InlineCode(string text)
    {
        var line = OneLine(Shorten(text, 300));
        if (line.Length == 0)
            return string.Empty;
        return line.Contains('`') ? $"`` {line} ``" : $"`{line}`";
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ").Trim();

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
