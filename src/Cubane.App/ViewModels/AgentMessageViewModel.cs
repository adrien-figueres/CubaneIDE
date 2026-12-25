using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Cubane.Core.Agents;

namespace Cubane.App.ViewModels;

public enum AgentMessageKind
{
    User,
    Assistant,
    Tool,
    Summary,
    Error,
    Notice,
    Changes,
    Activity,
    /// <summary>Réflexion exposée par la CLI, rangée dans le volet d'activité.</summary>
    Thinking,
}

/// <summary>Élément affiché dans le fil d'une session d'agent.</summary>
public partial class AgentMessageViewModel : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(AssistantMarkdown))]
    private string _body = string.Empty;
    public string? AssistantMarkdown => IsAssistant ? Body : null;
    /// <summary>
    /// Texte de l'agent écrit pendant le travail (suivi d'outils ou de réflexion dans le même tour) :
    /// affiché comme une note discrète, la réponse finale restant seule mise en avant.
    /// </summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsFinalAnswer)), NotifyPropertyChangedFor(nameof(AccessibleName))]
    private bool _isInterim;
    public bool IsFinalAnswer => IsAssistant && !IsInterim;
    [ObservableProperty] private string? _detail;
    [ObservableProperty] private bool _detailIsError;

    public AgentMessageViewModel(AgentMessageKind kind, string header, string body, DateTimeOffset time)
    {
        Kind = kind;
        Header = header;
        _body = body;
        Time = time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);
    }

    public AgentMessageKind Kind { get; }
    public string Header { get; }
    public string Time { get; }
    public string? ToolCallId { get; init; }
    public FilesChangedEvent? FileChanges { get; init; }
    public string? TurnId { get; set; }
    public bool CanVerify => IsActivity && !IsRunning && TurnId is not null;
    [ObservableProperty] private string _verificationSummary = "Aucune vérification associée à ce tour.";
    public void SetVerifications(IReadOnlyList<Cubane.Core.Projects.VerificationResult> results)
    {
        VerificationSummary = results.Count == 0 ? "Aucune vérification associée à ce tour." :
            $"{results.Count(r => r.Source == Cubane.Core.Projects.VerificationSource.Cubane)} résultat(s) Cubane · " +
            $"{results.Count(r => r.Source == Cubane.Core.Projects.VerificationSource.Cli)} annonce(s) CLI · " +
            $"{results.Count(r => r.Source == Cubane.Core.Projects.VerificationSource.LanguageServer)} instantané(s) LSP. Résultats datés à consulter.";
    }

    /// <summary>Images jointes à une demande de l'utilisateur.</summary>
    public IReadOnlyList<AttachedImageViewModel> Images { get; init; } = [];
    public bool HasImages => Images.Count > 0;
    public IReadOnlyList<AgentFileAttachment> Files { get; init; } = [];
    public bool HasFiles => Files.Count > 0;
    /// <summary>Bulle de texte affichée (une demande faite d'images seules n'en a pas).</summary>
    public bool HasBody => !string.IsNullOrEmpty(Body);

    public bool IsUser => Kind == AgentMessageKind.User;
    public bool IsAssistant => Kind == AgentMessageKind.Assistant;
    public bool IsTool => Kind == AgentMessageKind.Tool;
    public bool IsSummary => Kind == AgentMessageKind.Summary;
    public bool IsError => Kind == AgentMessageKind.Error;
    public bool IsNotice => Kind == AgentMessageKind.Notice;
    public bool IsChanges => Kind == AgentMessageKind.Changes;
    public bool IsActivity => Kind == AgentMessageKind.Activity;
    public bool IsThinking => Kind == AgentMessageKind.Thinking;
    /// <summary>Texte ordinaire (tout sauf les réponses d'agent rendues en Markdown et le volet d'activité).</summary>
    public bool IsPlain => Kind is not (AgentMessageKind.Assistant or AgentMessageKind.Activity);
    public bool CanCopy => Kind is AgentMessageKind.Assistant or AgentMessageKind.User or AgentMessageKind.Error;

    /// <summary>Fin de tour qui demande l'attention (échec, actions refusées) : encadrée plutôt que discrète.</summary>
    public bool NeedsAttention { get; init; }

    /// <summary>Fin de tour ordinaire : simple ligne d'état grisée, sous la réponse.</summary>
    public bool IsQuietSummary => IsSummary && !NeedsAttention;

    /// <summary>
    /// Messages présentés comme un texte composé (demande, réponse) : auteur et heure passent dans une ligne discrète
    /// sous le texte, avec les commandes ; les autres éléments gardent leur libellé au-dessus.
    /// </summary>
    public bool IsConversation => Kind is AgentMessageKind.User or AgentMessageKind.Assistant;
    public bool ShowHeader => !IsConversation && !IsQuietSummary && !IsActivity;
    public Guid? SubAgentMessageId { get; init; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Footer))]
    private string? _delivery;
    public string Footer => Delivery is null ? $"{Header} · {Time}" : $"{Header} · {Time} · {Delivery}";
    public string? Hint { get; init; }
    public string AccessibleName => IsInterim ? $"Note de travail de {Header}, {Time}" : IsConversation ? $"{Header}, {Time}" : Header;

    // ───────────── Volet d'activité d'un tour ─────────────

    private DateTimeOffset _activityStart;
    private TimeSpan _activityElapsed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBody))]
    [NotifyPropertyChangedFor(nameof(ShowChangesDetails))]
    [NotifyPropertyChangedFor(nameof(ExpandedActivity))]
    private bool _isExpanded;
    public AgentMessageViewModel? ExpandedActivity => IsActivity && IsExpanded ? this : null;
    public bool ShowBody => !IsChanges || IsExpanded;
    public bool ShowChangesDetails => IsChanges && IsExpanded;
    [ObservableProperty] private TurnActivityState _activityState;

    /// <summary>Actions d'outils et informations de session du tour, repliées par défaut.</summary>
    public System.Collections.ObjectModel.ObservableCollection<AgentMessageViewModel> Children { get; } = [];

    public static AgentMessageViewModel StartActivity(DateTimeOffset start, string? root = null, IReadOnlyList<string>? folders = null)
    {
        var activity = new AgentMessageViewModel(AgentMessageKind.Activity, string.Empty, string.Empty, start)
        {
            _activityStart = start,
            ActivityState = TurnActivityState.Running,
            _codeRoot = root,
            _codeFolders = folders ?? (root is null ? [] : [root]),
        };
        activity.Children.CollectionChanged += (_, _) => activity.OnActivityChanged();
        return activity;
    }

    public bool IsRunning => ActivityState == TurnActivityState.Running;
    public bool IsActivityFailed => ActivityState is TurnActivityState.Failed or TurnActivityState.Interrupted;
    public string ActivityHeader => TurnActivity.Header(ActivityState, _activityElapsed);
    public string ActivityCount => TurnActivity.CountText(Children.Count(c => c.IsTool));
    public bool HasActivityDetails => Children.Count > 0;
    public bool ShowNoDetails => IsExpanded && Children.Count == 0;
    public string NoDetailsText => TurnActivity.EmptyText(IsRunning);
    public string ExpandGlyph => IsExpanded ? "⌄" : "›";
    public string ExpandToolTip => IsExpanded ? "Replier le détail de l'activité" : "Déplier le détail de l'activité (réflexion, outils appelés et résultats)";

    /// <summary>Met à jour la durée affichée pendant le tour.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (!IsRunning)
            return;
        _activityElapsed = now - _activityStart;
        OnPropertyChanged(nameof(ActivityHeader));
    }

    public void FinishActivity(TurnActivityState state, DateTimeOffset end, TimeSpan? reported = null)
    {
        if (!IsRunning)
            return;
        _activityElapsed = reported ?? end - _activityStart;
        ActivityState = state;
        _code.Finish();
        RefreshCodeRows();
    }

    private readonly AgentCodeActivity _code = new();
    private string? _codeRoot;
    private IReadOnlyList<string> _codeFolders = [];
    public System.Collections.ObjectModel.ObservableCollection<CodeActivityRowViewModel> CodeRows { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<CodeActivityRowViewModel> RecentCodeRows { get; } = [];
    public string CodeHeader => $"Activité du code · {_code.Rows.Count} élément(s)";
    public string CodeNotice => "CLI : actions annoncées. Disque / Bilan : constats sans auteur certain." +
        (_code.FinalSummary is null ? "" : " " + _code.FinalSummary) +
        (_code.Limited ? " Affichage limité aux 200 éléments les plus récents." : "") +
        (_code.MonitorWarning is null ? "" : " " + _code.MonitorWarning) +
        (_code.ConflictWarning is null ? "" : " " + SecretRedactor.Redact(_codeRoot is null ? _code.ConflictWarning :
            _code.ConflictWarning.Replace(Path.TrimEndingDirectorySeparator(_codeRoot) + Path.DirectorySeparatorChar, "", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)));
    public bool HasMoreCodeRows => CodeRows.Count > 6;
    public bool HasNoCodeRows => CodeRows.Count == 0;
    public string EmptyCodeText => IsRunning ? "En attente des premières actions détaillées de la CLI ou de constats disque…" : "Aucune action de code détaillée disponible pour ce tour.";

    public void ApplyCodeActivity(AgentEvent e, bool deferRows = false)
    {
        if (!_code.Apply(e)) return;
        if (!IsRunning) _code.Finish();
        _rowsPending = true;
        if (!deferRows) RefreshCodeRows();
    }

    private bool _rowsPending;
    internal void FlushCodeRows()
    {
        if (_rowsPending) RefreshCodeRows();
    }

    private void RefreshCodeRows()
    {
        _rowsPending = false;
        CodeRows.Clear(); RecentCodeRows.Clear();
        foreach (var row in _code.Rows.Reverse()) CodeRows.Add(new(row, _codeRoot, _codeFolders));
        foreach (var row in CodeRows.Take(6)) RecentCodeRows.Add(row);
        OnPropertyChanged(nameof(CodeHeader)); OnPropertyChanged(nameof(CodeNotice)); OnPropertyChanged(nameof(HasMoreCodeRows));
        OnPropertyChanged(nameof(HasNoCodeRows)); OnPropertyChanged(nameof(EmptyCodeText));
    }

    // ───────────── Plan et réflexion du tour, visibles sans déplier (comme dans Claude) ─────────────

    /// <summary>Étapes que l'agent s'est fixées pendant ce tour (liste de tâches), mises à jour en place.</summary>
    public System.Collections.ObjectModel.ObservableCollection<AgentWorkItemViewModel> Plan { get; } = [];

    private IReadOnlyList<AgentWorkItem> _planItems = [];

    public bool HasPlan => Plan.Count > 0;

    /// <summary>« Étape 2/5 · Écriture des tests » pendant le tour, « Terminé » quand tout l'est.</summary>
    public string? PlanStep => TurnActivity.PlanStep(_planItems, IsRunning);
    public string PlanHeader => $"Plan de l'agent · {_planItems.Count(t => t.State == AgentWorkState.Completed)}/{_planItems.Count}";

    public void SetPlan(IReadOnlyList<AgentWorkItem> items)
    {
        _planItems = items;
        AgentWorkViewModel.Sync(Plan, items);
        foreach (var step in Plan)
            step.IsLive = IsRunning;
        OnPropertyChanged(nameof(HasPlan));
        OnPropertyChanged(nameof(PlanStep));
        OnPropertyChanged(nameof(PlanHeader));
    }

    /// <summary>Début de la dernière réflexion transmise par la CLI, montré pendant le tour.</summary>
    [ObservableProperty] private string? _latestThought;

    public bool ShowLatestThought => IsRunning && !string.IsNullOrEmpty(LatestThought);

    partial void OnLatestThoughtChanged(string? value) => OnPropertyChanged(nameof(ShowLatestThought));

    partial void OnActivityStateChanged(TurnActivityState value) => OnActivityChanged();
    partial void OnIsExpandedChanged(bool value) => OnActivityChanged();

    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;

    private void OnActivityChanged()
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(CanVerify));
        OnPropertyChanged(nameof(IsActivityFailed));
        OnPropertyChanged(nameof(ShowLatestThought));
        OnPropertyChanged(nameof(PlanStep));
        foreach (var step in Plan)
            step.IsLive = IsRunning;
        OnPropertyChanged(nameof(ActivityHeader));
        OnPropertyChanged(nameof(ActivityCount));
        OnPropertyChanged(nameof(HasActivityDetails));
        OnPropertyChanged(nameof(ShowNoDetails));
        OnPropertyChanged(nameof(NoDetailsText));
        OnPropertyChanged(nameof(ExpandGlyph));
        OnPropertyChanged(nameof(ExpandToolTip));
    }

    /// <summary>Peut être transmis à une autre session (réponses de l'agent, listes de fichiers modifiés).</summary>
    public bool CanTransfer => Kind is AgentMessageKind.Assistant or AgentMessageKind.Changes;

    /// <summary>Texte transmis à une autre session.</summary>
    public string TransferText => Kind == AgentMessageKind.Changes ? Header + Environment.NewLine + Body : Body;
    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    partial void OnDetailChanged(string? value) => OnPropertyChanged(nameof(HasDetail));

    /// <summary>Convertit un événement en élément de fil (null pour les événements fusionnés ailleurs, comme les résultats d'outil).</summary>
    public static AgentMessageViewModel? From(AgentEvent e, string providerName) => e switch
    {
        UserPromptEvent u => new(AgentMessageKind.User, "Vous", u.Text, e.Time)
        {
            Files = u.Files ?? [],
            Images = u.Images is { Count: > 0 } images ? images.Select(p => new AttachedImageViewModel(p)).ToList() : [],
        },
        AssistantTextEvent a => new(AgentMessageKind.Assistant, providerName, a.Text, e.Time),
        ThinkingEvent th => new(AgentMessageKind.Thinking, "Réflexion", TurnActivity.ThinkingText(th.Text), e.Time),
        // Outil lancé par un sous-agent : signalé pour ne pas le confondre avec l'agent principal.
        ToolCallEvent t => new(AgentMessageKind.Tool, t.ParentToolUseId is null ? $"Outil · {t.Name}" : $"↳ Sous-agent · {t.Name}", t.Summary, e.Time) { ToolCallId = t.Id },
        SessionStartedEvent s => new(AgentMessageKind.Notice, "Session", DescribeSession(s, providerName), e.Time),
        TurnCompletedEvent r => new(AgentMessageKind.Summary, r.IsError ? "Tour terminé avec une erreur" : "Tour terminé", ThreadText.DescribeTurn(r), e.Time)
        {
            NeedsAttention = ThreadText.NeedsAttention(r),
            Hint = r.CostUsd is null ? null : ThreadText.CostExplanation,
        },
        AgentErrorEvent err => new(AgentMessageKind.Error, "Erreur", DescribeError(err), e.Time),
        AgentNoticeEvent n => new(AgentMessageKind.Notice, "Cubane", n.Message, e.Time),
        FilesChangedEvent f => new(AgentMessageKind.Changes, DescribeChangesHeader(f), DescribeChanges(f), e.Time) { FileChanges = f },
        _ => null,
    };

    private static string DescribeSession(SessionStartedEvent s, string providerName)
    {
        var parts = new List<string> { providerName + (s.CliVersion is null ? string.Empty : " " + s.CliVersion) };
        if (s.Model is not null)
            parts.Add($"modèle {s.Model}");
        if (s.PermissionMode is not null)
            parts.Add($"mode {s.PermissionMode}");
        parts.Add(s.CredentialSource switch
        {
            null => "identifiants : non précisés",
            "none" => "sans clé API (compte connecté dans Claude Code)",
            var source => $"identifiants : clé API ({source}) — facturation à l'usage",
        });
        return string.Join(" · ", parts);
    }

    public const int MaxListedChanges = 40;

    private static string DescribeChangesHeader(FilesChangedEvent f) => f.Changes.Count switch
    {
        0 => "Aucun changement constaté dans les fichiers suivis",
        1 => "1 fichier modifié pendant le tour",
        var n => $"{n} fichiers modifiés pendant le tour",
    };

    private static string DescribeChanges(FilesChangedEvent f)
    {
        var lines = new List<string>();
        foreach (var c in f.Changes.Take(MaxListedChanges))
        {
            lines.Add(c.Kind switch
            {
                Cubane.Core.Workspace.FileChangeKind.Created => $"+ {c.RelativePath} (créé)",
                Cubane.Core.Workspace.FileChangeKind.Deleted => $"− {c.RelativePath} (supprimé)",
                _ => $"~ {c.RelativePath}",
            });
        }
        if (f.Changes.Count > MaxListedChanges)
            lines.Add($"… et {f.Changes.Count - MaxListedChanges} autre(s)");
        if (f.Truncated)
            lines.Add("Relevé partiel : limite atteinte ou éléments inaccessibles ; certains changements peuvent ne pas être visibles.");
        if (f.ConcurrentSessions.Count > 0)
        {
            var names = string.Join(", ", f.ConcurrentSessions.Select(t => $"« {t} »"));
            lines.Add(f.ConcurrentSessions.Count == 1
                ? $"⚠ Attribution incertaine : la session {names} travaillait aussi dans ce dossier pendant ce tour ; " +
                  "certains changements peuvent venir d'elle. Vérifiez les fichiers modifiés des deux côtés."
                : $"⚠ Attribution incertaine : les sessions {names} travaillaient aussi dans ce dossier pendant ce tour ; " +
                  "certains changements peuvent venir d'elles. Vérifiez les fichiers modifiés de chaque côté.");
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static string DescribeError(AgentErrorEvent e) => e.Code switch
    {
        "authentication_failed" => e.Message + Environment.NewLine + "Connectez-vous avec le bouton « Se connecter » (parcours officiel de la CLI), puis renvoyez votre message.",
        _ => e.Message,
    };
}
