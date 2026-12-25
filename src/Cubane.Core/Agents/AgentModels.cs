using System.Text.Json.Serialization;

namespace Cubane.Core.Agents;

/// <summary>Capacités qu'un fournisseur expose réellement. Une capacité absente est signalée, jamais simulée.</summary>
[Flags]
public enum AgentCapabilities
{
    None = 0,
    /// <summary>Événements reçus au fil de l'eau (texte, outils, résultats).</summary>
    Streaming = 1 << 0,
    /// <summary>Reprise d'une conversation existante.</summary>
    Resume = 1 << 1,
    /// <summary>Interruption d'un tour en cours.</summary>
    Interrupt = 1 << 2,
    /// <summary>Choix d'un mode d'autorisation des actions.</summary>
    PermissionModes = 1 << 3,
    /// <summary>Liste d'outils explicitement autorisés.</summary>
    ToolAllowList = 1 << 4,
    /// <summary>Le fournisseur rapporte un coût ou une consommation.</summary>
    CostReport = 1 << 5,
    /// <summary>Choix du modèle.</summary>
    ModelSelection = 1 << 6,
    /// <summary>État de connexion consultable sans lancer de session.</summary>
    AuthStatus = 1 << 7,
}

/// <summary>Options détectées communes à plusieurs fournisseurs (<see cref="ProviderDetection.Features"/>).</summary>
public static class AgentFeatures
{
    /// <summary>La version installée accepte des dossiers supplémentaires (« --add-dir »).</summary>
    public const string AdditionalDirectories = "add-dir";

    /// <summary>La version installée accepte des images jointes au message (ADR 0017).</summary>
    public const string Images = "images";
}

public enum AuthState
{
    Unknown,
    LoggedIn,
    LoggedOut,
}

/// <summary>Mode d'autorisation proposé à l'utilisateur.</summary>
public sealed record PermissionModeInfo(string Id, string Label, string Description, bool IsDangerous = false);

/// <summary>Résultat de la détection d'une CLI.</summary>
public sealed record ProviderDetection
{
    public bool Installed { get; init; }
    public string? ExecutablePath { get; init; }
    public string? Version { get; init; }
    public AuthState Auth { get; init; } = AuthState.Unknown;
    /// <summary>Description de la connexion (méthode, type de compte), sans donnée personnelle.</summary>
    public string? AuthDetail { get; init; }
    /// <summary>Modes d'autorisation réellement acceptés par la version installée.</summary>
    public IReadOnlyList<PermissionModeInfo> PermissionModes { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    /// <summary>Options propres au fournisseur détectées dans la version installée.</summary>
    public IReadOnlySet<string> Features { get; init; } = new HashSet<string>();
    /// <summary>Modèles annoncés par la version installée (vide si la CLI ne les liste pas).</summary>
    public IReadOnlyList<ModelChoice> Models { get; init; } = [];
    /// <summary>Incompatibilité bloquante (version trop ancienne, format absent…).</summary>
    public string? Error { get; init; }
    /// <summary>L'exécutable a été trouvé mais « --version » a échoué : il est probablement inutilisable (dépendance absente…).</summary>
    public bool VersionFailed { get; init; }

    public bool IsUsable => Installed && Error is null;

    public static ProviderDetection NotInstalled { get; } = new() { Installed = false };
}

/// <summary>Demande d'exécution d'un tour (un message de l'utilisateur et la réponse de l'agent).</summary>
public sealed record AgentTurnRequest
{
    internal ClaudeCode.ClaudeSubAgentInbox? SubAgentInbox { get; init; }
    public required string WorkingDirectory { get; init; }
    /// <summary>Dossiers accessibles en plus du dossier de travail (« --add-dir »), existants et sans doublon.</summary>
    public IReadOnlyList<string> AdditionalDirectories { get; init; } = [];
    public required string Prompt { get; init; }
    /// <summary>Identifiant de conversation côté CLI, pour reprendre le contexte.</summary>
    public string? ResumeSessionId { get; init; }
    public string? PermissionMode { get; init; }
    public string? Model { get; init; }
    public IReadOnlyList<string> AllowedTools { get; init; } = [];
    /// <summary>Inviter l'agent à tenir une liste de tâches (plan) pour les demandes en plusieurs étapes, si le fournisseur le permet.</summary>
    public bool TaskListHint { get; init; } = true;
    /// <summary>Images jointes au message (copies rangées par Cubane), transmises si la version installée le permet.</summary>
    public IReadOnlyList<string> Images { get; init; } = [];
}

public sealed record PermissionDenial(string ToolName, string Input);

/// <summary>Événement d'une session d'agent, commun à tous les fournisseurs.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(UserPromptEvent), "user")]
[JsonDerivedType(typeof(SessionStartedEvent), "session")]
[JsonDerivedType(typeof(AssistantTextEvent), "text")]
[JsonDerivedType(typeof(SubAgentTextEvent), "subagent_text")]
[JsonDerivedType(typeof(SubAgentInputEvent), "subagent_input")]
[JsonDerivedType(typeof(SubAgentRunEvent), "subagent_run")]
[JsonDerivedType(typeof(ToolCallEvent), "tool_call")]
[JsonDerivedType(typeof(ToolResultEvent), "tool_result")]
[JsonDerivedType(typeof(TurnCompletedEvent), "turn")]
[JsonDerivedType(typeof(AgentErrorEvent), "error")]
[JsonDerivedType(typeof(AgentNoticeEvent), "notice")]
[JsonDerivedType(typeof(FilesChangedEvent), "files")]
[JsonDerivedType(typeof(ThinkingEvent), "thinking")]
[JsonDerivedType(typeof(WorkspaceObservedEvent), "workspace_observed")]
[JsonDerivedType(typeof(ConcurrentFileEvent), "concurrent_file")]
[JsonDerivedType(typeof(CodeActionProgressEvent), "code_progress")]
[JsonDerivedType(typeof(TurnVerificationEvent), "verification")]
public abstract record AgentEvent
{
    public DateTimeOffset Time { get; init; } = DateTimeOffset.Now;
}

public sealed record UserPromptEvent(string Text) : AgentEvent
{
    public string? TurnId { get; init; }
    /// <summary>Images jointes à la demande (copies rangées par Cubane) ; null sans image ou historique ancien.</summary>
    public IReadOnlyList<string>? Images { get; init; }
    public IReadOnlyList<AgentFileAttachment>? Files { get; init; }
}

public sealed record SessionStartedEvent(string SessionId, string? Model, string? PermissionMode, string? CredentialSource, string? CliVersion) : AgentEvent;

public sealed record AssistantTextEvent(string Text) : AgentEvent;

// Séparé de la réponse principale pour ne pas modifier les résumés et le suivi du tour.
public sealed record SubAgentTextEvent(string ParentToolUseId, string Text, bool IsThinking = false, string? Error = null, bool IsRequest = false) : AgentEvent;
public sealed record SubAgentDeltaEvent(string ParentToolUseId, string Text) : AgentEvent;
public sealed record SubAgentInputEvent(string ParentToolUseId, string Text, Guid MessageId, bool? Sent = null) : AgentEvent;
public sealed record SubAgentRunEvent(string CallId, AgentWorkState State, string? Report = null) : AgentEvent;

/// <summary>
/// Texte de réflexion que la CLI expose pour l'agent principal (bloc « thinking » de Claude Code, « reasoning » de
/// Codex). Selon le modèle, il s'agit souvent d'un résumé, et il peut être absent : Cubane affiche ce qui est fourni,
/// sans rien reconstituer.
/// </summary>
public sealed record ThinkingEvent(string Text) : AgentEvent;

/// <summary>
/// Morceau de texte de l'agent reçu pendant sa rédaction, pour un affichage progressif. Transitoire : il n'est
/// pas enregistré dans l'historique ; le texte complet suit sous forme de <see cref="AssistantTextEvent"/>.
/// </summary>
public sealed record AssistantTextDeltaEvent(string Text) : AgentEvent;

public sealed record ToolCallEvent(string Id, string Name, string Summary, string InputJson) : AgentEvent
{
    /// <summary>Appel du sous-agent qui a lancé cet outil (null pour l'agent principal ou un historique ancien).</summary>
    public string? ParentToolUseId { get; init; }
}

public sealed record ToolResultEvent(string ToolCallId, string Content, bool IsError) : AgentEvent
{
    [JsonIgnore]
    public bool IsSubAgentLaunch => !IsError && ParentToolUseId is null &&
        Content.StartsWith("Async agent launched successfully", StringComparison.Ordinal);
    public int? ExitCode { get; init; }
    public IReadOnlyList<AgentCodeAction>? CodeActions { get; init; }
    /// <summary>Appel du sous-agent auquel appartient ce résultat (null pour l'agent principal).</summary>
    public string? ParentToolUseId { get; init; }
}

/// <summary>Constat local, sans preuve de son auteur. Kind null = état initial incomplet/inconnu.</summary>
public sealed record WorkspaceObservedEvent(string? Path, Cubane.Core.Workspace.FileChangeKind? Change,
    IReadOnlyList<string> ConcurrentSessions, string? Warning = null) : AgentEvent;

/// <summary>Plusieurs sessions déclarent cibler le même fichier, dont au moins une en écriture.</summary>
public sealed record ConcurrentFileEvent(string Path, IReadOnlyList<string> Sessions) : AgentEvent;
public sealed record CodeActionProgressEvent(string ToolCallId, IReadOnlyList<AgentCodeAction> Actions) : AgentEvent;

public sealed record TurnCompletedEvent(
    bool IsError,
    string? ResultText,
    double? CostUsd,
    long DurationMs,
    int Turns,
    IReadOnlyList<PermissionDenial> Denials,
    string? Reason) : AgentEvent
{
    /// <summary>Jetons consommés pendant le tour, tels que rapportés par la CLI (null si elle ne les donne pas ou historique ancien).</summary>
    public TokenUsage? Usage { get; init; }

    /// <summary>Taille du contexte (jetons envoyés) lors du dernier appel au modèle de l'agent principal, si connue.</summary>
    /// <remarks>Nom JSON sans « token » : le masquage des secrets de l'historique prendrait la valeur pour un jeton.</remarks>
    [JsonPropertyName("ContextSize")]
    public long? ContextTokens { get; init; }

    /// <summary>Fenêtre de contexte du modèle annoncée par la CLI, si connue.</summary>
    public long? ContextWindow { get; init; }
}

/// <summary>
/// Jetons d'un tour ou d'un appel. <see cref="InputTokens"/> exclut les jetons lus en cache ou écrits en cache, comptés à part.
/// Les noms JSON évitent le mot « token » : le masquage des secrets de l'historique (<see cref="SecretRedactor"/>)
/// prendrait sinon une valeur comme « CacheReadTokens: 340000 » pour un jeton d'accès et corromprait le fichier.
/// </summary>
public sealed record TokenUsage(
    [property: JsonPropertyName("Input")] long InputTokens,
    [property: JsonPropertyName("Output")] long OutputTokens,
    [property: JsonPropertyName("CacheRead")] long CacheReadTokens = 0,
    [property: JsonPropertyName("CacheWrite")] long CacheCreationTokens = 0)
{
    public static TokenUsage Zero { get; } = new(0, 0);

    /// <summary>Total de tous les jetons traités (entrée, cache et sortie).</summary>
    [JsonIgnore]
    public long Total => InputTokens + OutputTokens + CacheReadTokens + CacheCreationTokens;

    /// <summary>Jetons de contexte envoyés au modèle (entrée et cache).</summary>
    [JsonIgnore]
    public long PromptTokens => InputTokens + CacheReadTokens + CacheCreationTokens;

    public static TokenUsage operator +(TokenUsage a, TokenUsage b) => new(
        a.InputTokens + b.InputTokens, a.OutputTokens + b.OutputTokens,
        a.CacheReadTokens + b.CacheReadTokens, a.CacheCreationTokens + b.CacheCreationTokens);
}

/// <summary>
/// Limite d'usage annoncée par la CLI (« rate_limit_event » de Claude Code) : fenêtre concernée, état, part consommée
/// (0 à 1, si fournie) et date de réinitialisation. Transitoire : non enregistré dans l'historique de la conversation,
/// conservé à part par <see cref="UsageLimitStore"/>.
/// </summary>
public sealed record UsageLimitEvent(string? LimitType, string Status, double? Utilization, DateTimeOffset? ResetsAt) : AgentEvent
{
    public bool IsUsingOverage { get; init; }
}

/// <summary>
/// Taille du contexte lors d'un appel au modèle de l'agent principal. Transitoire : <see cref="AgentSession"/> en garde
/// la dernière valeur et la reporte dans <see cref="TurnCompletedEvent.ContextTokens"/>.
/// </summary>
public sealed record ContextUsageEvent(long ContextTokens) : AgentEvent;

/// <summary>Erreur du fournisseur ou du processus (authentification, sortie d'erreur, code de sortie…).</summary>
public sealed record AgentErrorEvent(string Message, string? Code = null) : AgentEvent;

/// <summary>Information de Cubane dans le fil (interruption, contexte transmis…).</summary>
public sealed record AgentNoticeEvent(string Message) : AgentEvent;

/// <summary>
/// Fichiers du projet créés, modifiés ou supprimés pendant un tour (relevé de Cubane, indépendant du fournisseur).
/// <see cref="ConcurrentSessions"/> nomme les autres sessions actives dans le même dossier pendant le tour :
/// les changements ne sont alors pas forcément dus à cette session.
/// </summary>
public sealed record FilesChangedEvent(
    IReadOnlyList<Cubane.Core.Workspace.FileChange> Changes,
    bool Truncated,
    IReadOnlyList<string> ConcurrentSessions) : AgentEvent;
