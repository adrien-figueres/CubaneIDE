namespace Cubane.Core.Agents;

/// <summary>
/// Mise en forme d'un contenu transmis explicitement d'une session à une autre : un en-tête indique l'origine,
/// le contenu est cité. Le texte obtenu est proposé à l'utilisateur, jamais envoyé automatiquement.
/// </summary>
public static class ContextTransfer
{
    public const int MaxContentLength = 20_000;

    public static string Compose(string sourceTitle, string sourceProject, string sourceProvider, DateTimeOffset time, string content)
    {
        content = (content ?? string.Empty).ReplaceLineEndings("\n").Trim();
        var truncated = content.Length > MaxContentLength;
        if (truncated)
            content = content[..MaxContentLength];

        var lines = new List<string>
        {
            $"[Contexte transmis par l'utilisateur depuis la session « {sourceTitle} » (projet {sourceProject}, {sourceProvider}), message du {time.ToLocalTime():dd/MM/yyyy HH:mm}]",
        };
        lines.AddRange(content.Split('\n').Select(l => l.Length == 0 ? ">" : "> " + l));
        if (truncated)
            lines.Add($"> […] (tronqué à {MaxContentLength} caractères)");
        lines.Add("[Fin du contexte transmis]");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Ajoute le contexte transmis avant le brouillon existant de la session cible.</summary>
    public static string PrependToDraft(string composed, string? draft) =>
        string.IsNullOrWhiteSpace(draft)
            ? composed + Environment.NewLine + Environment.NewLine
            : composed + Environment.NewLine + Environment.NewLine + draft.TrimStart();
}
