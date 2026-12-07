namespace Cubane.Core.Agents.Configuration;

public enum AgentFileKind { Instructions, Json, Toml, Text }
public enum AgentFileScope { Project, User }

/// <summary>Emplacements documentés ; aucune détection de CLI ni écriture à la consultation.</summary>
public sealed record AgentConfigurationFile(string ProviderId, string ProviderName, string RelativePath,
    AgentFileScope Scope, AgentFileKind Kind, string Purpose, string DocumentationUrl)
{
    public string Label => $"{(Scope == AgentFileScope.User ? "Utilisateur · tous les projets" : "Projet")} · {RelativePath}";
    public string Template => Kind switch
    {
        AgentFileKind.Json => "{\n}\n",
        AgentFileKind.Toml => "# Paramètres Codex : ajoutez ici les clés documentées dont vous avez besoin.\n# Les options de la ligne de commande peuvent être prioritaires.\n",
        AgentFileKind.Text => string.Empty,
        _ => "# Instructions pour l’agent\n\n## Contexte\n<!-- Objectif du projet et informations utiles. -->\n\n## Conventions\n<!-- Règles concrètes à respecter. -->\n\n## Compilation et tests\n<!-- Commandes vérifiées et prérequis. -->\n\n## Contraintes\n<!-- Fichiers à préserver et actions nécessitant votre accord. -->\n",
    };

    public string ResolvePath(string? projectDirectory, string userHome, Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        string root;
        if (Scope == AgentFileScope.Project)
        {
            if (string.IsNullOrWhiteSpace(projectDirectory)) throw new InvalidOperationException("Choisissez un dossier de projet.");
            root = projectDirectory;
        }
        else
        {
            var configured = environment(ProviderId switch
            {
                "claude-code" => "CLAUDE_CONFIG_DIR", "codex" => "CODEX_HOME", _ => "GEMINI_CLI_HOME",
            });
            root = ProviderId switch
            {
                "claude-code" => string.IsNullOrWhiteSpace(configured) ? Path.Combine(userHome, ".claude") : configured,
                "codex" => string.IsNullOrWhiteSpace(configured) ? Path.Combine(userHome, ".codex") : configured,
                _ => Path.Combine(string.IsNullOrWhiteSpace(configured) ? userHome : configured, ".gemini"),
            };
            if (!Path.IsPathFullyQualified(root))
                throw new InvalidOperationException("Le dossier de configuration utilisateur indiqué par l’environnement doit être absolu.");
        }
        return Path.GetFullPath(Path.Combine(root, RelativePath.Replace('/', Path.DirectorySeparatorChar)));
    }
}

public static class AgentConfigurationCatalog
{
    public const string ClaudeMemory = "https://code.claude.com/docs/en/memory";
    public const string ClaudeSettings = "https://code.claude.com/docs/en/settings";
    public const string CodexMemory = "https://developers.openai.com/codex/guides/agents-md";
    public const string CodexSettings = "https://developers.openai.com/codex/config-basic";
    public const string GeminiMemory = "https://geminicli.com/docs/cli/gemini-md/";
    public const string GeminiSettings = "https://geminicli.com/docs/reference/configuration/";
    public static DateOnly DocumentationCheckedOn => new(2026, 12, 4);

    public static IReadOnlyList<AgentConfigurationFile> Files { get; } =
    [
        new("claude-code", "Claude Code", "CLAUDE.md", AgentFileScope.Project, AgentFileKind.Instructions, "Instructions partagées du projet.", ClaudeMemory),
        new("claude-code", "Claude Code", ".claude/CLAUDE.md", AgentFileScope.Project, AgentFileKind.Instructions, "Autre emplacement documenté des instructions du projet ; vérifiez les fichiers déjà présents avant d’en créer un autre.", ClaudeMemory),
        new("claude-code", "Claude Code", "CLAUDE.local.md", AgentFileScope.Project, AgentFileKind.Instructions, "Instructions personnelles du projet. Vérifiez leur exclusion du contrôle de version.", ClaudeMemory),
        new("claude-code", "Claude Code", ".claude/settings.json", AgentFileScope.Project, AgentFileKind.Json, "Réglages partagés du projet.", ClaudeSettings),
        new("claude-code", "Claude Code", ".claude/settings.local.json", AgentFileScope.Project, AgentFileKind.Json, "Réglages personnels du projet. Cubane ne modifie pas .gitignore : vérifiez leur exclusion avant de partager le projet.", ClaudeSettings),
        new("claude-code", "Claude Code", "CLAUDE.md", AgentFileScope.User, AgentFileKind.Instructions, "Instructions personnelles pour tous les projets.", ClaudeMemory),
        new("claude-code", "Claude Code", "settings.json", AgentFileScope.User, AgentFileKind.Json, "Réglages personnels de Claude Code.", ClaudeSettings),
        new("codex", "Codex", "AGENTS.md", AgentFileScope.Project, AgentFileKind.Instructions, "Instructions du projet ou du sous-dossier choisi.", CodexMemory),
        new("codex", "Codex", "AGENTS.override.md", AgentFileScope.Project, AgentFileKind.Instructions, "Remplace AGENTS.md dans ce dossier pour Codex lorsqu’il est non vide.", CodexMemory),
        new("codex", "Codex", ".codex/config.toml", AgentFileScope.Project, AgentFileKind.Toml, "Réglages du projet ; leur chargement nécessite un projet approuvé par Codex.", CodexSettings),
        new("codex", "Codex", "AGENTS.md", AgentFileScope.User, AgentFileKind.Instructions, "Instructions personnelles pour tous les projets.", CodexMemory),
        new("codex", "Codex", "AGENTS.override.md", AgentFileScope.User, AgentFileKind.Instructions, "Remplace les instructions utilisateur AGENTS.md lorsqu’il est non vide.", CodexMemory),
        new("codex", "Codex", "config.toml", AgentFileScope.User, AgentFileKind.Toml, "Réglages personnels de Codex.", CodexSettings),
        new("gemini", "Gemini CLI", "GEMINI.md", AgentFileScope.Project, AgentFileKind.Instructions, "Instructions du projet ; un nom différent peut être défini dans context.fileName.", GeminiMemory),
        new("gemini", "Gemini CLI", ".gemini/settings.json", AgentFileScope.Project, AgentFileKind.Json, "Réglages du projet.", GeminiSettings),
        new("gemini", "Gemini CLI", "GEMINI.md", AgentFileScope.User, AgentFileKind.Instructions, "Instructions personnelles pour tous les projets.", GeminiMemory),
        new("gemini", "Gemini CLI", "settings.json", AgentFileScope.User, AgentFileKind.Json, "Réglages personnels de Gemini CLI.", GeminiSettings),
    ];

    public static string Guidance(string providerId) => providerId switch
    {
        "claude-code" => "CLAUDE.md fournit le contexte et les conventions ; settings.json règle le comportement de la CLI. Les instructions utilisateur et du projet peuvent se cumuler. Les règles administrées, les réglages locaux et les options CLI peuvent modifier le résultat. Certaines versions lisent aussi AGENTS.md : vérifiez la documentation avant d’ajouter un CLAUDE.md à un projet qui en possède un.",
        "codex" => "Codex lit d’abord les instructions utilisateur, puis celles du projet jusqu’au dossier de travail. Dans un même dossier, AGENTS.override.md non vide est prioritaire sur AGENTS.md. config.toml contient les réglages ; les options CLI sont prioritaires. La taille des instructions chargées et la confiance du projet peuvent limiter leur prise en compte.",
        _ => "Gemini CLI utilise GEMINI.md pour les instructions et settings.json pour les réglages. Les instructions utilisateur et celles des dossiers du projet se combinent ; context.fileName peut changer leur nom. Les règles système et les options CLI peuvent prévaloir. Gemini est configurable ici, mais ses conversations ne sont pas encore intégrées dans Cubane.",
    };
}
