namespace Cubane.Core.Settings;

/// <summary>
/// Préférences utilisateur persistées en JSON. Le champ <see cref="SchemaVersion"/> permet de migrer le format.
/// </summary>
public sealed class AppSettings
{
    public Dictionary<string, List<Cubane.Core.Debugging.DebugBreakpoint>> DebugBreakpoints { get; set; } = new();
    public const int CurrentSchemaVersion = 2;
    public const int MaxRecentFolders = 10;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    // Interface
    public string Theme { get; set; } = "Dark";
    /// <summary>Année du mois de décembre pour lequel un thème manuel a été choisi.</summary>
    public int? SkippedHolidaySeason { get; set; }
    /// <summary>Ancien réglage lu uniquement lors de la migration.</summary>
    public bool? AutomaticHolidayTheme2026 { get; set; }
    public string Language { get; set; } = "fr";
    /// <summary>Mode incognito : noms de projets, sections et conversations masqués à l'affichage (Ctrl+Maj+I).</summary>
    public bool IncognitoMode { get; set; }
    /// <summary>La connexion à CubaneCloud a été proposée au premier lancement ; elle reste accessible par le menu.</summary>
    public bool CloudPromptShown { get; set; }
    public bool ConversationBackgroundAnimationEnabled { get; set; } = true;
    /// <summary>Chercher une nouvelle version de Cubane au lancement, puis régulièrement tant que l'application est ouverte.</summary>
    public bool UpdateCheckEnabled { get; set; } = true;
    /// <summary>Dernière version présentée au lancement : elle n'est plus proposée qu'avec la pastille.</summary>
    public string? AnnouncedUpdate { get; set; }

    // Éditeur
    public double EditorFontSize { get; set; } = 14;
    public string EditorFontFamily { get; set; } = "Cascadia Code, Consolas, DejaVu Sans Mono, Menlo, monospace";
    public bool WordWrap { get; set; }
    public bool ShowLineNumbers { get; set; } = true;

    // Terminal ; vide = shell par défaut de la plateforme.
    public string? TerminalShell { get; set; }
    public string? TerminalArguments { get; set; }
    public bool TerminalVisible { get; set; } = true;

    // Session de travail restaurée au démarrage
    public string? LastFolder { get; set; }
    public List<string> RecentFolders { get; set; } = [];
    /// <summary>Noms donnés aux projets dans Cubane (clé : dossier du projet) ; le dossier lui-même n'est pas renommé.</summary>
    public Dictionary<string, string> ProjectNames { get; set; } = [];
    /// <summary>Icônes choisies pour les projets (clé : dossier du projet ; valeur : voir <see cref="Appearance.ItemIcons"/>).</summary>
    public Dictionary<string, string> ProjectIcons { get; set; } = [];
    /// <summary>Dossiers associés à un projet (clé : dossier du projet), transmis à toutes ses conversations en plus des leurs.</summary>
    public Dictionary<string, List<string>> ProjectFolders { get; set; } = [];
    public List<string> OpenFiles { get; set; } = [];
    public string? ActiveFile { get; set; }

    // Barre latérale : vue affichée (explorer, agents) et visibilité du panneau
    public string SideView { get; set; } = "agents";
    public bool SidePanelVisible { get; set; } = true;

    // Agents IA
    public bool AgentPanelVisible { get; set; } = true; // ancien panneau Agents à droite (conservé pour compatibilité)
    /// <summary>Panneau de code central ; conversation à droite lorsqu’il est visible.</summary>
    public bool CodePanelVisible { get; set; } = true;
    public string AgentProviderId { get; set; } = "claude-code";
    public string? AgentPermissionMode { get; set; } = "plan";
    public string? AgentModel { get; set; }
    public string? AgentAllowedTools { get; set; }
    /// <summary>Chemins d'exécutables imposés par fournisseur (sinon détection automatique).</summary>
    public Dictionary<string, string> AgentExecutables { get; set; } = [];
    /// <summary>Dossiers dans lesquels l'utilisateur a autorisé l'exécution d'agents.</summary>
    public List<string> TrustedAgentFolders { get; set; } = [];
    public bool AgentHistoryEnabled { get; set; } = true;
    public int AgentHistoryMaxSessions { get; set; } = 100;
    /// <summary>
    /// Réglages par fournisseur (clé : identifiant, ex. « claude-code »), introduits au schéma 2.
    /// Les propriétés à plat ci-dessus en restent le miroir pour Claude Code (voir <c>AgentSettingsRules</c>).
    /// </summary>
    public Dictionary<string, AgentProviderSettings> AgentProviders { get; set; } = [];
    /// <summary>Relever les fichiers du projet avant et après chaque tour pour lister ce qui a changé (ADR 0003).</summary>
    public bool AgentTrackFileChanges { get; set; } = true;
    /// <summary>Demander à l'agent de tenir une liste de tâches pour les demandes en plusieurs étapes, affichée comme un plan (ADR 0002, 0012).</summary>
    public bool AgentTaskListHint { get; set; } = true;
    /// <summary>
    /// Modèle de préfixe ajouté au titre des nouvelles conversations (variables : voir <c>ConversationTitlePrefix</c>) ;
    /// null ou vide : aucun préfixe.
    /// </summary>
    public string? ConversationTitlePrefix { get; set; }
    /// <summary>Couleur de la pastille d'ancienneté (« à l'instant », « 8 j ») sous les conversations ; null = couleur par défaut.</summary>
    public string? ConversationAgeColor { get; set; }
    /// <summary>Préfixe propre à un projet (clé : dossier du projet) ; une valeur vide désactive le préfixe général pour ce projet.</summary>
    public Dictionary<string, string> ProjectConversationPrefixes { get; set; } = [];
    /// <summary>Recherche périodique des mises à jour des CLI d'agents (§3.3.2) : désactivée par défaut.</summary>
    public bool AgentCliUpdateCheckEnabled { get; set; }
    /// <summary>Intervalle de la recherche périodique, en heures (24 à 720).</summary>
    public int AgentCliUpdateCheckIntervalHours { get; set; } = 24;
    /// <summary>Dernière recherche périodique effectuée (affichée dans le catalogue).</summary>
    public DateTimeOffset? AgentCliUpdateCheckLastRun { get; set; }
    /// <summary>CLI ajoutées par l'utilisateur, absentes du catalogue : détection et lancement manuel en terminal seulement.</summary>
    public List<Cubane.Core.Agents.Catalog.CustomAgentCli> CustomAgentClis { get; set; } = [];

    /// <summary>
    /// Budget de jetons sur 5 heures choisi par l'utilisateur, pour une jauge estimée quand la CLI ne communique pas sa
    /// limite d'usage. Null : aucun budget (la jauge montre la limite annoncée ou le contexte de la conversation).
    /// </summary>
    public long? UsageTokenBudget { get; set; }

    public bool IsAgentFolderTrusted(string folder) =>
        TrustedAgentFolders.Any(f => string.Equals(Path.TrimEndingDirectorySeparator(f), Path.TrimEndingDirectorySeparator(folder),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

    // Développement (étape 4, ADR 0004)
    /// <summary>Serveurs de langage imposés par langage (ex. « csharp » → « csharp-ls ») ; chaîne vide = désactivé.</summary>
    public Dictionary<string, string> LanguageServers { get; set; } = [];
    public bool LanguageServersEnabled { get; set; } = true;
    /// <summary>Dossier du SDK Android (sinon ANDROID_HOME, ANDROID_SDK_ROOT, puis l'emplacement par défaut).</summary>
    public string? AndroidSdkPath { get; set; }
    /// <summary>Ne pas enregistrer l'état de l'émulateur à l'arrêt (démarrage à froid suivant plus propre).</summary>
    public bool AndroidNoSnapshotSave { get; set; }
    public string? PreviewLastUrl { get; set; }
    public double PreviewWidth { get; set; } = 480;

    // Fenêtre
    public WindowPlacement? Window { get; set; }

    /// <param name="moveToFront">
    /// Faux pour qu'un dossier déjà présent garde sa place (ouverture depuis une conversation : l'ordre de la liste
    /// des projets ne change pas) ; un dossier absent est toujours ajouté en tête.
    /// </param>
    public void AddRecentFolder(string folder, bool moveToFront = true)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!moveToFront && RecentFolders.Exists(f => string.Equals(f, folder, comparison)))
            return;
        RecentFolders.RemoveAll(f => string.Equals(f, folder, comparison));
        RecentFolders.Insert(0, folder);
        if (RecentFolders.Count > MaxRecentFolders)
            RecentFolders.RemoveRange(MaxRecentFolders, RecentFolders.Count - MaxRecentFolders);
    }
}

public sealed class WindowPlacement
{
    public double Width { get; set; } = 1280;
    public double Height { get; set; } = 800;
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool Maximized { get; set; }
    public double ExplorerWidth { get; set; } = 260;
    public double TerminalHeight { get; set; } = 220;
    public double AgentPanelWidth { get; set; } = 420;
    /// <summary>Ancienne largeur du code à droite, conservée pour compatibilité.</summary>
    public double CodePanelWidth { get; set; } = 640;
}
