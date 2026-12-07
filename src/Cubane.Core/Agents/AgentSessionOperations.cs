namespace Cubane.Core.Agents;

/// <summary>Ce que supprimerait une demande de suppression, et ce qui l'empêche.</summary>
/// <param name="Target">Conversation demandée ; null si elle n'est plus dans l'historique.</param>
/// <param name="Descendants">Toutes ses conversations enfants (tous niveaux), dans l'ordre d'affichage.</param>
/// <param name="ToDelete">Identifiants à supprimer : la conversation, puis ses descendants si demandé.</param>
/// <param name="Running">Conversations à supprimer dont un tour est en cours : la suppression doit être refusée.</param>
public sealed record AgentSessionDeletionPlan(
    AgentSessionRecord? Target,
    IReadOnlyList<AgentSessionRecord> Descendants,
    IReadOnlyList<string> ToDelete,
    IReadOnlyList<AgentSessionRecord> Running)
{
    public bool CanDelete => Target is not null && Running.Count == 0;
}

/// <summary>Renommage et suppression de conversations de l'historique (menu contextuel de la liste des conversations).</summary>
public static class AgentSessionOperations
{
    public const int MaxTitleLength = 120;

    /// <summary>Titre sur une seule ligne, espaces superflus retirés.</summary>
    public static string NormalizeTitle(string? title) =>
        string.Join(' ', (title ?? string.Empty).ReplaceLineEndings(" ").Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Message d'erreur, ou null si le titre convient.</summary>
    public static string? ValidateTitle(string? title)
    {
        var normalized = NormalizeTitle(title);
        if (normalized.Length == 0)
            return "Le titre ne peut pas être vide.";
        if (normalized.Length > MaxTitleLength)
            return $"Le titre ne doit pas dépasser {MaxTitleLength} caractères.";
        return null;
    }

    /// <summary>
    /// Renomme une conversation sans changer sa date d'activité (l'ordre des listes est conservé).
    /// <paramref name="loaded"/> est l'enregistrement déjà en mémoire (session ouverte), pour ne pas le désynchroniser.
    /// Renvoie l'enregistrement renommé, ou null si la conversation n'existe plus.
    /// </summary>
    public static async Task<AgentSessionRecord?> RenameAsync(AgentHistoryStore store, string id, string title,
        AgentSessionRecord? loaded = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (ValidateTitle(title) is { } error)
            throw new ArgumentException(error, nameof(title));
        if (loaded is not null && loaded.Id != id)
            throw new ArgumentException("L'enregistrement fourni ne correspond pas à la conversation.", nameof(loaded));
        var record = loaded ?? store.Load(id);
        if (record is null)
            return null;
        record.Title = NormalizeTitle(title);
        await store.SaveAsync(record, ct, touch: false).ConfigureAwait(false);
        return record;
    }

    /// <summary>
    /// Prépare la suppression. Sans <paramref name="includeDescendants"/>, les enfants sont conservés et deviennent
    /// des conversations principales (ADR 0011) ; avec, toute la descendance est supprimée.
    /// </summary>
    public static AgentSessionDeletionPlan PlanDeletion(IReadOnlyCollection<AgentSessionRecord> projectSessions, string id,
        bool includeDescendants, Func<string, bool>? isRunning = null)
    {
        ArgumentNullException.ThrowIfNull(projectSessions);
        var target = projectSessions.FirstOrDefault(s => s.Id == id);
        if (target is null)
            return new(null, [], [], []);
        var descendants = AgentSessionHierarchy.Descendants(projectSessions, id);
        List<AgentSessionRecord> deleted = includeDescendants ? [target, .. descendants] : [target];
        List<AgentSessionRecord> running = isRunning is null ? [] : deleted.Where(s => isRunning(s.Id)).ToList();
        return new(target, descendants, deleted.Select(s => s.Id).ToList(), running);
    }

    /// <summary>Supprime les fichiers d'historique du plan ; renvoie les identifiants effectivement traités.</summary>
    public static IReadOnlyList<string> Delete(AgentHistoryStore store, AgentSessionDeletionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.CanDelete)
            throw new InvalidOperationException(plan.Target is null
                ? "La conversation n'existe plus dans l'historique."
                : "Une conversation concernée est en cours d'exécution.");
        var done = new List<string>();
        foreach (var id in plan.ToDelete)
        {
            store.Delete(id);
            done.Add(id);
        }
        return done;
    }

    /// <summary>
    /// Prépare la suppression de toutes les conversations d'un projet (dossier principal), enfants compris.
    /// Les conversations hors projet et celles d'autres projets ne sont jamais concernées.
    /// </summary>
    public static AgentProjectDeletionPlan PlanProjectDeletion(IEnumerable<AgentSessionRecord> sessions, string folder,
        Func<string, bool>? isRunning = null)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var inProject = sessions.Where(s => !s.IsStandalone && ConversationFolders.PathEquals(s.WorkingDirectory, folder))
            .DistinctBy(s => s.Id).ToList();
        var running = isRunning is null ? [] : inProject.Where(s => isRunning(s.Id)).ToList();
        return new(folder, inProject, running);
    }

    /// <summary>Supprime les fichiers d'historique des conversations du projet ; renvoie les identifiants traités.</summary>
    public static IReadOnlyList<string> DeleteProject(AgentHistoryStore store, AgentProjectDeletionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Running.Count > 0)
            throw new InvalidOperationException("Une conversation du projet est en cours d'exécution.");
        var done = new List<string>();
        foreach (var session in plan.Sessions)
        {
            store.Delete(session.Id);
            done.Add(session.Id);
        }
        return done;
    }
}

/// <summary>Conversations supprimées avec un projet, et celles dont un tour en cours empêche la suppression.</summary>
public sealed record AgentProjectDeletionPlan(
    string Folder,
    IReadOnlyList<AgentSessionRecord> Sessions,
    IReadOnlyList<AgentSessionRecord> Running)
{
    public bool CanDelete => Running.Count == 0;
}
