namespace Cubane.Core.Agents;

/// <summary>
/// Dossiers d'une conversation : un dossier principal (dossier courant de la CLI) et des dossiers associés,
/// transmis à la CLI avec « --add-dir ». Une conversation hors projet a pour dossier principal un dossier de
/// travail propre, créé par Cubane dans sa configuration ; elle peut, elle aussi, recevoir des dossiers associés.
/// </summary>
public static class ConversationFolders
{
    /// <summary>Nombre maximal de dossiers associés à une conversation (en plus du dossier principal).</summary>
    public const int MaxAdditionalDirectories = 20;

    /// <summary>Dossier qui contient les dossiers de travail des conversations hors projet.</summary>
    public static string StandaloneRoot(string configDirectory) => Path.Combine(configDirectory, "agents", "conversations");

    /// <summary>Dossier de travail propre d'une conversation hors projet (non créé par cet appel).</summary>
    public static string StandaloneDirectory(string configDirectory, string conversationId)
    {
        if (string.IsNullOrWhiteSpace(conversationId) || conversationId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || conversationId.Contains(".."))
            throw new ArgumentException("Identifiant de conversation invalide.", nameof(conversationId));
        return Path.Combine(StandaloneRoot(configDirectory), conversationId);
    }

    /// <summary>Nouvelle conversation hors projet, avec son dossier de travail propre (créé au premier tour par <see cref="AgentSession"/>).</summary>
    public static AgentSessionRecord CreateStandalone(string configDirectory, string providerId, IEnumerable<string>? folders = null)
    {
        var record = new AgentSessionRecord { ProviderId = providerId, IsStandalone = true };
        // Créé au premier tour seulement : une conversation abandonnée avant tout message ne laisse rien sur le disque.
        record.WorkingDirectory = StandaloneDirectory(configDirectory, record.Id);
        foreach (var folder in folders ?? [])
            if (Validate(record, folder) is null)
                Add(record, folder);
        return record;
    }

    /// <summary>Vrai si le dossier est le dossier de travail propre d'une conversation hors projet.</summary>
    public static bool IsStandaloneDirectory(string configDirectory, string folder) =>
        IsInside(StandaloneRoot(configDirectory), folder);

    /// <summary>Raison pour laquelle le dossier ne peut pas être associé, ou null s'il peut l'être.</summary>
    public static string? Validate(AgentSessionRecord record, string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return "Aucun dossier indiqué.";
        if (!Path.IsPathFullyQualified(folder))
            return "Le chemin du dossier doit être absolu.";
        if (!Directory.Exists(folder))
            return $"Ce dossier n'existe pas :\n{folder}";
        if (record.AllDirectories.Any(d => PathEquals(d, folder)))
            return "Ce dossier est déjà associé à la conversation.";
        if (record.ExtraDirectories.Count >= MaxAdditionalDirectories)
            return $"Une conversation peut recevoir au plus {MaxAdditionalDirectories} dossiers associés.";
        return null;
    }

    /// <summary>Associe un dossier (normalisé) ; lève une exception si <see cref="Validate"/> le refuse.</summary>
    public static void Add(AgentSessionRecord record, string folder)
    {
        if (Validate(record, folder) is { } error)
            throw new ArgumentException(error, nameof(folder));
        (record.AdditionalDirectories ??= []).Add(Normalize(folder));
    }

    /// <summary>Retire un dossier associé ; le dossier principal ne peut pas l'être. Renvoie vrai s'il a été retiré.</summary>
    public static bool Remove(AgentSessionRecord record, string folder)
    {
        if (record.AdditionalDirectories is not { } list)
            return false;
        var removed = list.RemoveAll(d => PathEquals(d, folder)) > 0;
        if (list.Count == 0)
            record.AdditionalDirectories = null;
        return removed;
    }

    /// <summary>
    /// Dossiers associés transmis à la CLI : ceux de la conversation puis ceux de son projet (ignorés hors projet),
    /// dossiers existants, sans doublon ni dossier principal. Les dossiers disparus sont renvoyés à part pour être signalés.
    /// </summary>
    public static (IReadOnlyList<string> Existing, IReadOnlyList<string> Missing) ForTurn(AgentSessionRecord record,
        IReadOnlyList<string>? projectFolders = null)
    {
        var existing = new List<string>();
        var missing = new List<string>();
        IEnumerable<string> all = record.IsStandalone ? record.ExtraDirectories : [.. record.ExtraDirectories, .. projectFolders ?? []];
        foreach (var folder in all)
        {
            if (PathEquals(folder, record.WorkingDirectory) || existing.Any(e => PathEquals(e, folder)) || missing.Any(m => PathEquals(m, folder)))
                continue;
            (Directory.Exists(folder) ? existing : missing).Add(folder);
        }
        return (existing, missing);
    }

    public static bool PathEquals(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string Normalize(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Path.TrimEndingDirectorySeparator(path);
        }
    }

    private static bool IsInside(string root, string folder)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var r = Normalize(root);
        var f = Normalize(folder);
        return f.StartsWith(r + Path.DirectorySeparatorChar, comparison);
    }
}
