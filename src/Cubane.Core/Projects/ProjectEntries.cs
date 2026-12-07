using Cubane.Core.Agents;
using Cubane.Core.Appearance;
using Cubane.Core.Settings;

namespace Cubane.Core.Projects;

/// <summary>
/// Projets de la liste des conversations : nom affiché (renommage) et retrait de la liste. Le dossier sur le disque
/// n'est jamais renommé ni supprimé : son chemin identifie le projet pour les conversations et pour la reprise des CLI.
/// </summary>
public static class ProjectEntries
{
    public const int MaxNameLength = 80;

    /// <summary>Nom du dossier (dernier segment du chemin), ou le chemin lui-même s'il n'en a pas.</summary>
    public static string FolderName(string path) =>
        Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } n ? n : path;

    /// <summary>Nom affiché du projet : le nom choisi par l'utilisateur, sinon le nom du dossier.</summary>
    public static string DisplayName(AppSettings settings, string path)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return FindKey(settings, path) is { } key && settings.ProjectNames[key] is { Length: > 0 } name ? name : FolderName(path);
    }

    /// <summary>Vrai si le projet porte un nom choisi par l'utilisateur.</summary>
    public static bool HasCustomName(AppSettings settings, string path) => FindKey(settings, path) is not null;

    /// <summary>Nom sur une seule ligne, espaces superflus retirés.</summary>
    public static string NormalizeName(string? name) => AgentSessionOperations.NormalizeTitle(name);

    /// <summary>Émojis proposés par la fenêtre de renommage (tout autre émoji peut être saisi ou collé).</summary>
    public static IReadOnlyList<string> SuggestedEmojis { get; } =
    [
        "🚀", "⭐", "🔥", "💡", "🎯", "✅", "🛠️", "⚙️", "🧪", "🐛",
        "📦", "📁", "📚", "📝", "📊", "🔒", "🌐", "📱", "💻", "🖥️",
        "🎨", "🎮", "🎵", "🤖", "🧠", "💬", "🏠", "💼", "🌱", "❤️",
    ];

    /// <summary>Nombre de caractères visibles : un émoji composé (drapeau, famille, variante) compte pour un.</summary>
    public static int VisibleLength(string text) => new System.Globalization.StringInfo(text).LengthInTextElements;

    /// <summary>Message d'erreur, ou null si le nom convient. Un nom vide rend au projet le nom de son dossier.</summary>
    public static string? ValidateName(string? name)
    {
        var normalized = NormalizeName(name);
        if (VisibleLength(normalized) > MaxNameLength)
            return $"Le nom ne doit pas dépasser {MaxNameLength} caractères.";
        return null;
    }

    /// <summary>
    /// Renomme le projet dans Cubane. Un nom vide ou égal au nom du dossier retire le nom choisi.
    /// Renvoie vrai si le nom affiché a changé.
    /// </summary>
    public static bool Rename(AppSettings settings, string path, string? name)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (ValidateName(name) is { } error)
            throw new ArgumentException(error, nameof(name));
        var before = DisplayName(settings, path);
        var normalized = NormalizeName(name);
        if (FindKey(settings, path) is { } key)
            settings.ProjectNames.Remove(key);
        if (normalized.Length > 0 && normalized != FolderName(path))
            settings.ProjectNames[Path.TrimEndingDirectorySeparator(path)] = normalized;
        return DisplayName(settings, path) != before;
    }

    /// <summary>
    /// Retire le projet de Cubane : dossiers récents, dernier dossier ouvert et nom choisi. Le dossier et ses fichiers
    /// ne sont pas touchés ; le rouvrir le fait réapparaître dans la liste.
    /// </summary>
    public static void Forget(AppSettings settings, string path)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.RecentFolders.RemoveAll(f => ConversationFolders.PathEquals(f, path));
        if (settings.LastFolder is { } last && ConversationFolders.PathEquals(last, path))
            settings.LastFolder = null;
        if (FindKey(settings, path) is { } key)
            settings.ProjectNames.Remove(key);
        if (FindKey(settings.ProjectFolders, path) is { } foldersKey)
            settings.ProjectFolders.Remove(foldersKey);
        if (settings.ProjectIcons is not null && FindKey(settings.ProjectIcons, path) is { } iconKey)
            settings.ProjectIcons.Remove(iconKey);
        if (settings.ProjectConversationPrefixes is not null && FindKey(settings.ProjectConversationPrefixes, path) is { } prefixKey)
            settings.ProjectConversationPrefixes.Remove(prefixKey);
    }

    // ───────────── Icône ─────────────

    /// <summary>Icône choisie pour le projet (<see cref="ItemIcons"/>), ou null pour l'icône par défaut.</summary>
    public static string? Icon(AppSettings settings, string path)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.ProjectIcons ??= [];
        return FindKey(settings.ProjectIcons, path) is { } key ? ItemIcons.Normalize(settings.ProjectIcons[key]) : null;
    }

    /// <summary>Change l'icône du projet (null ou vide : icône par défaut). Renvoie vrai si elle a changé.</summary>
    public static bool SetIcon(AppSettings settings, string path, string? icon)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (ItemIcons.Validate(icon) is { } error)
            throw new ArgumentException(error, nameof(icon));
        settings.ProjectIcons ??= [];
        var before = Icon(settings, path);
        var normalized = ItemIcons.Normalize(icon);
        if (FindKey(settings.ProjectIcons, path) is { } key)
            settings.ProjectIcons.Remove(key);
        if (normalized is not null)
            settings.ProjectIcons[Path.TrimEndingDirectorySeparator(path)] = normalized;
        return before != normalized;
    }

    // ───────────── Dossiers associés au projet ─────────────

    /// <summary>Dossiers associés au projet : transmis à toutes ses conversations, en plus de leurs propres dossiers.</summary>
    public static IReadOnlyList<string> Folders(AppSettings settings, string path)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return FindKey(settings.ProjectFolders, path) is { } key ? settings.ProjectFolders[key] : [];
    }

    /// <summary>Raison pour laquelle le dossier ne peut pas être associé au projet, ou null s'il peut l'être.</summary>
    public static string? ValidateFolder(AppSettings settings, string path, string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return "Aucun dossier indiqué.";
        if (!Path.IsPathFullyQualified(folder))
            return "Le chemin du dossier doit être absolu.";
        if (!Directory.Exists(folder))
            return $"Ce dossier n'existe pas :\n{folder}";
        if (ConversationFolders.PathEquals(folder, path))
            return "C'est le dossier du projet lui-même.";
        var folders = Folders(settings, path);
        if (folders.Any(f => ConversationFolders.PathEquals(f, folder)))
            return "Ce dossier est déjà associé au projet.";
        if (folders.Count >= ConversationFolders.MaxAdditionalDirectories)
            return $"Un projet peut recevoir au plus {ConversationFolders.MaxAdditionalDirectories} dossiers associés.";
        return null;
    }

    /// <summary>Associe un dossier au projet ; lève une exception si <see cref="ValidateFolder"/> le refuse.</summary>
    public static void AddFolder(AppSettings settings, string path, string folder)
    {
        if (ValidateFolder(settings, path, folder) is { } error)
            throw new ArgumentException(error, nameof(folder));
        var key = FindKey(settings.ProjectFolders, path) ?? Path.TrimEndingDirectorySeparator(path);
        if (!settings.ProjectFolders.TryGetValue(key, out var list))
            settings.ProjectFolders[key] = list = [];
        list.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
    }

    /// <summary>Retire un dossier associé au projet (aucun fichier n'est supprimé). Renvoie vrai s'il a été retiré.</summary>
    public static bool RemoveFolder(AppSettings settings, string path, string folder)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (FindKey(settings.ProjectFolders, path) is not { } key)
            return false;
        var list = settings.ProjectFolders[key];
        var removed = list.RemoveAll(f => ConversationFolders.PathEquals(f, folder)) > 0;
        if (list.Count == 0)
            settings.ProjectFolders.Remove(key);
        return removed;
    }

    private static string? FindKey(AppSettings settings, string path) => FindKey(settings.ProjectNames, path);

    private static string? FindKey<T>(Dictionary<string, T> map, string path) =>
        string.IsNullOrEmpty(path) ? null : map.Keys.FirstOrDefault(k => ConversationFolders.PathEquals(k, path));
}
