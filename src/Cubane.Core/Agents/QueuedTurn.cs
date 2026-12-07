namespace Cubane.Core.Agents;

/// <summary>
/// Message écrit pendant qu'un tour est en cours : il attend la fin du tour pour être envoyé, avec les réglages choisis
/// au moment de l'écriture.
/// </summary>
/// <param name="Text">Texte saisi par l'utilisateur (affiché dans la file, rendu à la saisie si le tour est arrêté).</param>
/// <param name="Prompt">Message transmis à la CLI (texte saisi, éventuellement précédé du contexte ajouté par Cubane).</param>
public sealed record QueuedTurn(
    string Text,
    string Prompt,
    ProviderDetection Detection,
    string? PermissionMode,
    string? Model,
    IReadOnlyList<string> AllowedTools,
    bool TaskListHint = true,
    IReadOnlyList<string>? ProjectFolders = null,
    IReadOnlyList<string>? Images = null,
    IReadOnlyList<AgentFileAttachment>? Files = null)
{
    /// <summary>Images jointes (jamais null).</summary>
    public IReadOnlyList<string> ImageList => Images ?? [];
    public IReadOnlyList<AgentFileAttachment> FileList => Files ?? [];

    /// <summary>Le message a quelque chose à transmettre : du texte ou au moins une pièce jointe.</summary>
    public bool HasContent => !string.IsNullOrWhiteSpace(Prompt) || ImageList.Count > 0 || FileList.Count > 0;

    /// <summary>Aperçu sur une ligne pour la file d'attente.</summary>
    public string Preview
    {
        get
        {
            var line = Text.ReplaceLineEndings(" ").Trim();
            if (ImageList.Count > 0)
                line = $"[{ImageList.Count} image{(ImageList.Count > 1 ? "s" : "")}] {line}".TrimEnd();
            if (FileList.Count > 0) line = $"[{FileList.Count} fichier{(FileList.Count > 1 ? "s" : "")}] {line}".TrimEnd();
            return line.Length <= 120 ? line : line[..117] + "…";
        }
    }

    /// <summary>
    /// Réunit plusieurs messages en un seul tour : textes joints dans l'ordre, réglages du dernier message.
    /// Null pour une liste vide.
    /// </summary>
    public static QueuedTurn? Merge(IReadOnlyList<QueuedTurn> turns)
    {
        if (turns.Count == 0)
            return null;
        if (turns.Count == 1)
            return turns[0];
        var last = turns[^1];
        return last with
        {
            Text = string.Join("\n\n", turns.Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t))),
            Prompt = string.Join("\n\n", turns.Select(t => t.Prompt).Where(t => !string.IsNullOrWhiteSpace(t))),
            Files = turns.SelectMany(t => t.FileList).ToList() is { Count: > 0 } files ? files : null,
            Images = turns.SelectMany(t => t.ImageList).ToList() is { Count: > 0 } images ? images : null,
        };
    }

    /// <summary>Fichiers à remettre dans la saisie quand la file n'est pas envoyée.</summary>
    public static IReadOnlyList<AgentFileAttachment> RestoreFiles(IReadOnlyList<QueuedTurn> turns, IEnumerable<AgentFileAttachment> pending) =>
        turns.SelectMany(t => t.FileList).Concat(pending).DistinctBy(f => f.Path).ToList();

    public static IReadOnlyList<string> RestoreImages(IReadOnlyList<QueuedTurn> turns, IEnumerable<string> pending) =>
        turns.SelectMany(t => t.ImageList).Concat(pending).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Textes à remettre dans la saisie, devant le brouillon en cours, quand la file n'est pas envoyée.</summary>
    public static string RestoreToDraft(IReadOnlyList<QueuedTurn> turns, string draft)
    {
        var parts = turns.Select(t => t.Text).Append(draft).Where(t => !string.IsNullOrWhiteSpace(t));
        return string.Join("\n\n", parts);
    }
}
