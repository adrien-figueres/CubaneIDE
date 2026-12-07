namespace Cubane.Core.Settings;

/// <summary>
/// Réglages propres à un fournisseur d'agent (clé : identifiant du fournisseur, ex. « claude-code »).
/// Une valeur nulle signifie « valeur par défaut / détection automatique ». Les réglages qu'un fournisseur
/// ne prend pas en charge sont conservés mais ignorés (et affichés comme indisponibles).
/// </summary>
public sealed class AgentProviderSettings
{
    /// <summary>Chemin imposé de l'exécutable ; null = détection automatique.</summary>
    public string? ExecutablePath { get; set; }

    /// <summary>Mode d'autorisation par défaut (identifiant annoncé par la CLI).</summary>
    public string? PermissionMode { get; set; }

    public string? Model { get; set; }

    /// <summary>Outils autorisés, séparés par des virgules.</summary>
    public string? AllowedTools { get; set; }

    public AgentProviderSettings Clone() => (AgentProviderSettings)MemberwiseClone();
}

/// <summary>
/// Règles de validation, de normalisation et de migration des réglages d'agents (sans dépendance d'interface).
/// </summary>
/// <remarks>
/// Transition : le panneau Agents lit encore les propriétés « à plat » d'<see cref="AppSettings"/>
/// (<c>AgentPermissionMode</c>, <c>AgentModel</c>, <c>AgentAllowedTools</c>, <c>AgentExecutables</c>).
/// Elles restent le miroir des réglages de Claude Code et des chemins d'exécutables, synchronisé dans les deux sens
/// par <see cref="SyncFromLegacy"/> et <see cref="SyncToLegacy"/>.
/// </remarks>
public static class AgentSettingsRules
{
    public const string ClaudeCodeId = "claude-code";

    /// <summary>Mode qui désactive toute vérification : jamais proposé ni enregistré par Cubane.</summary>
    public const string ForbiddenPermissionMode = "bypassPermissions";

    public const int MinHistorySessions = 0;
    public const int MaxHistorySessions = 10_000;

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Renvoie (en la créant au besoin) l'entrée d'un fournisseur.</summary>
    public static AgentProviderSettings GetOrCreate(AppSettings settings, string providerId)
    {
        settings.AgentProviders ??= new(StringComparer.Ordinal);
        if (!settings.AgentProviders.TryGetValue(providerId, out var entry))
            settings.AgentProviders[providerId] = entry = new AgentProviderSettings();
        return entry;
    }

    /// <summary>
    /// Migration vers le schéma 2 : copie les réglages « à plat » (schéma 1) dans <see cref="AppSettings.AgentProviders"/>,
    /// sans écraser une valeur déjà présente. Les propriétés à plat sont conservées.
    /// </summary>
    public static void MigrateFromSchema1(AppSettings settings)
    {
        settings.AgentProviders ??= new(StringComparer.Ordinal);
        foreach (var (id, path) in settings.AgentExecutables ?? [])
        {
            var entry = GetOrCreate(settings, id);
            entry.ExecutablePath ??= NormalizeExecutablePath(path);
        }
        var claude = GetOrCreate(settings, ClaudeCodeId);
        claude.PermissionMode ??= SanitizePermissionMode(settings.AgentPermissionMode);
        claude.Model ??= NullIfBlank(settings.AgentModel);
        claude.AllowedTools ??= NormalizeAllowedTools(settings.AgentAllowedTools);
    }

    /// <summary>
    /// Reprend dans le dictionnaire les valeurs à plat, modifiées entre-temps par le panneau Agents (elles font foi).
    /// </summary>
    public static void SyncFromLegacy(AppSettings settings)
    {
        settings.AgentExecutables ??= [];
        foreach (var entry in settings.AgentProviders ?? [])
            entry.Value.ExecutablePath = null;
        foreach (var (id, path) in settings.AgentExecutables)
            GetOrCreate(settings, id).ExecutablePath = NormalizeExecutablePath(path);
        var claude = GetOrCreate(settings, ClaudeCodeId);
        claude.PermissionMode = SanitizePermissionMode(settings.AgentPermissionMode);
        claude.Model = NullIfBlank(settings.AgentModel);
        claude.AllowedTools = NormalizeAllowedTools(settings.AgentAllowedTools);
    }

    /// <summary>Recopie le dictionnaire dans les propriétés à plat lues par le panneau Agents.</summary>
    public static void SyncToLegacy(AppSettings settings)
    {
        settings.AgentProviders ??= new(StringComparer.Ordinal);
        settings.AgentExecutables = settings.AgentProviders
            .Where(p => !string.IsNullOrWhiteSpace(p.Value.ExecutablePath))
            .ToDictionary(p => p.Key, p => p.Value.ExecutablePath!, StringComparer.Ordinal);
        var claude = GetOrCreate(settings, ClaudeCodeId);
        settings.AgentPermissionMode = SanitizePermissionMode(claude.PermissionMode);
        settings.AgentModel = NullIfBlank(claude.Model);
        settings.AgentAllowedTools = NormalizeAllowedTools(claude.AllowedTools);
    }

    /// <summary>Retire un mode interdit (<c>bypassPermissions</c>) ou vide ; sinon renvoie le mode tel quel.</summary>
    public static string? SanitizePermissionMode(string? mode)
    {
        var trimmed = NullIfBlank(mode);
        return trimmed is null || string.Equals(trimmed, ForbiddenPermissionMode, StringComparison.OrdinalIgnoreCase) ? null : trimmed;
    }

    /// <summary>
    /// Normalise un chemin saisi : espaces et guillemets retirés, « ~ » remplacé par le dossier personnel, chemin absolu.
    /// Renvoie null pour une saisie vide (= détection automatique).
    /// </summary>
    public static string? NormalizeExecutablePath(string? input)
    {
        var text = NullIfBlank(input);
        if (text is null)
            return null;
        if (text.Length >= 2 && ((text[0] == '"' && text[^1] == '"') || (text[0] == '\'' && text[^1] == '\'')))
            text = text[1..^1].Trim();
        if (text.Length == 0)
            return null;
        if (text == "~" || text.StartsWith("~/", StringComparison.Ordinal) || text.StartsWith("~\\", StringComparison.Ordinal))
            text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), text.Length > 2 ? text[2..] : string.Empty);
        try
        {
            return Path.GetFullPath(text);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return text;
        }
    }

    /// <summary>Message d'erreur si le chemin imposé n'est pas un fichier existant ; null s'il est valide ou vide.</summary>
    public static string? ValidateExecutablePath(string? path)
    {
        var normalized = NormalizeExecutablePath(path);
        if (normalized is null)
            return null;
        if (Directory.Exists(normalized))
            return "Ce chemin désigne un dossier : indiquez le fichier exécutable.";
        if (!File.Exists(normalized))
            return "Fichier introuvable.";
        return null;
    }

    /// <summary>Découpe la liste d'outils (virgules ou retours à la ligne), retire les doublons et les vides.</summary>
    public static IReadOnlyList<string> ParseAllowedTools(string? text) =>
        (text ?? string.Empty)
            .Split([',', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>Forme canonique « Outil1, Outil2 » ou null si vide.</summary>
    public static string? NormalizeAllowedTools(string? text)
    {
        var tools = ParseAllowedTools(text);
        return tools.Count == 0 ? null : string.Join(", ", tools);
    }

    /// <summary>Analyse le nombre maximal de sessions conservées ; message d'erreur si invalide.</summary>
    public static string? ValidateHistoryMaxSessions(string? text, out int value)
    {
        value = 0;
        if (!int.TryParse(text?.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value))
            return "Indiquez un nombre entier.";
        if (value < MinHistorySessions || value > MaxHistorySessions)
            return $"Indiquez un nombre entre {MinHistorySessions} et {MaxHistorySessions}.";
        return null;
    }

    /// <summary>Retire un dossier autorisé (comparaison de chemins adaptée à la plateforme). Vrai si retiré.</summary>
    public static bool RemoveTrustedFolder(AppSettings settings, string folder)
    {
        var target = Path.TrimEndingDirectorySeparator(folder);
        return settings.TrustedAgentFolders.RemoveAll(f => string.Equals(Path.TrimEndingDirectorySeparator(f), target, PathComparison)) > 0;
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
