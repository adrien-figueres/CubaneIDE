using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cubane.App.ViewModels;

/// <summary>Projet et conversations, présentés en arbre sans changer le dossier de l'éditeur au dépliage.</summary>
public partial class ProjectItemViewModel : ObservableObject
{
    /// <param name="name">Nom affiché (nom choisi dans Cubane) ; par défaut, le nom du dossier.</param>
    public ProjectItemViewModel(string path, bool isCurrent, string? name = null) : this(path, name ?? NameOf(path), isCurrent, isStandalone: false) { }

    /// <summary>Groupe des conversations hors projet : il n'a pas de dossier à ouvrir dans l'éditeur.</summary>
    public static ProjectItemViewModel CreateStandaloneGroup() =>
        new(string.Empty, AgentPanelViewModel.StandaloneLabel, isCurrent: false, isStandalone: true);

    private ProjectItemViewModel(string path, string name, bool isCurrent, bool isStandalone)
    {
        Path = path;
        Name = name;
        IsStandalone = isStandalone;
        IsCurrent = isCurrent;
        _isExpanded = isCurrent;
        Sessions.CollectionChanged += (_, e) =>
        {
            if (e.OldItems is not null)
                foreach (ProjectSessionItemViewModel item in e.OldItems) item.PropertyChanged -= OnSessionChanged;
            if (e.NewItems is not null)
                foreach (ProjectSessionItemViewModel item in e.NewItems) item.PropertyChanged += OnSessionChanged;
            OnPropertyChanged(nameof(HasConversations));
            NotifyPresentation();
        };
    }

    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool? _conversationSelectionState = false;
    private string _query = string.Empty;
    private string _filter = "all";
    public string Path { get; }
    public bool IsCurrent { get; }
    /// <summary>Groupe « Hors projet » (conversations qui n'appartiennent à aucun projet).</summary>
    public bool IsStandalone { get; }
    public bool IsProject => !IsStandalone;
    public string HeaderToolTip => IsStandalone
        ? "Conversations qui n'appartiennent à aucun projet : chacune a son propre dossier de travail et peut recevoir des dossiers associés."
        : $"{Path}"
          + (ProjectFolders.Count > 0 ? $"\nDossiers associés au projet (toutes ses conversations) :\n{string.Join("\n", ProjectFolders)}" : string.Empty)
          + "\nDéplier ou replier · Clic droit : ouvrir dans l’éditeur et autres actions";
    /// <summary>Dossiers associés au projet, transmis à toutes ses conversations.</summary>
    public IReadOnlyList<string> ProjectFolders { get; init; } = [];
    /// <summary>Sous-menu « Dossiers du projet » : « Associer un dossier… », séparateur, un « Retirer » par dossier.</summary>
    public IReadOnlyList<FolderMenuEntry> FolderMenu { get; set; } = [];
    public string FolderMenuHeader => ProjectFolders.Count == 0 ? "Dossiers du projet" : $"Dossiers du projet ({ProjectFolders.Count})";
    public string NewConversationToolTip => IsStandalone ? "Nouvelle conversation hors projet" : "Nouvelle conversation principale dans ce projet";
    public string EmptyText => IsStandalone ? "Aucune conversation hors projet" : "Aucune conversation pour le moment";
    public string Name { get; }
    /// <summary>Noms à masquer en mode incognito dans les textes composés (nom, dossier, dossiers associés).</summary>
    public IReadOnlyList<string> IncognitoNames => IsStandalone ? [] :
        [Name, NameOf(Path), .. ProjectFolders.Select(NameOf)];
    /// <summary>Icône choisie (<see cref="Cubane.Core.Appearance.ItemIcons"/>) ; null : dossier (ou bulle pour « Hors projet »).</summary>
    public string? Icon { get; init; }
    public Avalonia.Media.Geometry? IconGlyph => ItemIconPresenter.Glyph(Icon, IsStandalone ? "IconChat" : "IconFolder");
    public bool UsesDefaultGlyph => Cubane.Core.Appearance.ItemIcons.FindGlyph(Icon) is null;
    public string? IconEmoji => Cubane.Core.Appearance.ItemIcons.EmojiOf(Icon);
    public bool HasIconGlyph => true;
    public bool HasIconEmoji => IconEmoji is not null;
    public bool IsEffectivelyExpanded => IsExpanded || IsFiltering;
    public bool HasRunning => Sessions.Any(s => s.IsRunning);
    public bool HasUnread => Sessions.Any(s => s.IsUnread);
    public ObservableCollection<ProjectSessionItemViewModel> Sessions { get; } = [];
    public bool HasConversations => Sessions.Count > 0;
    public string SessionCountText => Sessions.Count.ToString();
    public string NavigationCountText => HasRunning ? $"{Sessions.Count(s => s.IsRunning)} en cours"
        : HasUnread ? $"{Sessions.Count(s => s.IsUnread)} à lire" : SessionCountText;
    public string SessionCountLabel => IsStandalone ? $"{Sessions.Count} conversation(s) hors projet" : $"{Sessions.Count} conversation(s) dans {Name}";
    private bool ProjectMatches => _query.Length == 0 || Name.Contains(_query, StringComparison.CurrentCultureIgnoreCase)
        || Path.Length > 0 && Path.Contains(_query, StringComparison.CurrentCultureIgnoreCase);
    public bool MatchesSearch => _filter == "all"
        ? ProjectMatches || Sessions.Any(Matches) || Sections.Any(s => s.Name.Contains(_query, StringComparison.CurrentCultureIgnoreCase))
        : VisibleSessions.Count > 0;
    private bool IsFiltering => _query.Length > 0 || _filter != "all";
    public bool ShowSessions => DisplayedRows.Count > 0;
    public IReadOnlyList<object> DisplayedRows => IsEffectivelyExpanded ? VisibleRows : [];
    public bool ShowEmpty => !IsFiltering && IsExpanded && Sessions.Count == 0 && Sections.Count == 0;

    /// <summary>Clé du projet pour ses sections (<see cref="Cubane.Core.Agents.ConversationSectionStore"/>).</summary>
    public string SectionKey => Cubane.Core.Agents.ConversationSectionStore.KeyFor(Path, IsStandalone);

    /// <summary>Sections du projet, dans l'ordre d'affichage (les conversations de <see cref="Sessions"/> sont déjà groupées).</summary>
    public List<SectionItemViewModel> Sections { get; } = [];

    /// <summary>
    /// Lignes affichées : conversations sans section, puis chaque section (en-tête) suivie de ses conversations si elle
    /// est dépliée. Pendant une recherche, seules les sections qui contiennent un résultat apparaissent, dépliées.
    /// </summary>
    public IReadOnlyList<object> VisibleRows
    {
        get
        {
            var visible = VisibleSessions;
            var rows = new List<object>(visible.Count + Sections.Count);
            rows.AddRange(visible.Where(s => s.Section is null));
            // Pendant une recherche : sections qui contiennent un résultat (ou dont le nom correspond), avec leurs ancêtres.
            HashSet<SectionItemViewModel>? matching = null;
            if (IsFiltering)
            {
                matching = [];
                foreach (var section in Sections)
                    if (visible.Any(s => s.Section == section) || _filter == "all" && section.Name.Contains(_query, StringComparison.CurrentCultureIgnoreCase))
                        for (var s = section; s is not null && matching.Add(s); s = s.ParentSection) { }
            }
            foreach (var section in Sections) // ordre de l'arbre : chaque section suivie de ses sous-sections
            {
                if (matching is not null ? !matching.Contains(section) : section.IsHiddenByAncestor)
                    continue;
                rows.Add(section);
                if (!section.IsCollapsed || IsFiltering)
                    rows.AddRange(visible.Where(s => s.Section == section));
            }
            return rows;
        }
    }

    public IReadOnlyList<ProjectSessionItemViewModel> VisibleSessions
    {
        get
        {
            var byId = Sessions.ToDictionary(s => s.Id, StringComparer.Ordinal);
            var included = new HashSet<string>(StringComparer.Ordinal);
            foreach (var session in Sessions.Where(s => (_filter == "unread" ? s.IsUnread : _filter != "running" || s.IsRunning)
                && (ProjectMatches || Matches(s) || s.Section?.FullName.Contains(_query, StringComparison.CurrentCultureIgnoreCase) == true)))
            {
                included.Add(session.Id);
                var parentId = session.ParentId;
                while (parentId is not null && byId.TryGetValue(parentId, out var parent) && included.Add(parent.Id))
                {
                    parentId = parent.ParentId;
                }
            }
            var result = new List<ProjectSessionItemViewModel>();
            foreach (var session in Sessions.Where(s => included.Contains(s.Id)))
            {
                var visible = true;
                var parentId = session.ParentId;
                while (!IsFiltering && parentId is not null && byId.TryGetValue(parentId, out var parent))
                {
                    if (!parent.IsExpanded) { visible = false; break; }
                    parentId = parent.ParentId;
                }
                if (visible) result.Add(session);
            }
            return result;
        }
    }

    private bool Matches(ProjectSessionItemViewModel session) => session.Title.Contains(_query, StringComparison.CurrentCultureIgnoreCase);
    public void ApplySearch(string? query, string filter = "all")
    {
        _query = query?.Trim() ?? string.Empty;
        _filter = filter;
        NotifyPresentation();
    }
    private void OnSessionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectSessionItemViewModel.IsExpanded)) NotifyPresentation();
    }

    internal void ApplyAttention(IReadOnlySet<string> unread, IReadOnlySet<string> completed)
    {
        var changed = false;
        foreach (var session in Sessions)
        {
            bool value = !session.IsRunning && unread.Contains(session.Id);
            // La pastille ne signale qu'une réponse à lire : elle disparaît dès que la conversation est ouverte.
            session.IsCompleted = value && completed.Contains(session.Id);
            if (session.IsUnread == value) continue;
            session.IsUnread = value;
            changed = true;
        }
        if (!changed) return;
        if (_filter == "unread") NotifyPresentation();
        else
        {
            OnPropertyChanged(nameof(HasUnread));
            OnPropertyChanged(nameof(NavigationCountText));
        }
    }
    internal void NotifyPresentation()
    {
        OnPropertyChanged(nameof(VisibleSessions));
        OnPropertyChanged(nameof(VisibleRows));
        OnPropertyChanged(nameof(DisplayedRows));
        OnPropertyChanged(nameof(ShowSessions));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(MatchesSearch));
        OnPropertyChanged(nameof(HasRunning));
        OnPropertyChanged(nameof(HasUnread));
        OnPropertyChanged(nameof(SessionCountText));
        OnPropertyChanged(nameof(NavigationCountText));
        OnPropertyChanged(nameof(SessionCountLabel));
        OnPropertyChanged(nameof(IsEffectivelyExpanded));
        OnPropertyChanged(nameof(ToggleExpandedHeader));
    }
    /// <summary>Menu contextuel : un projet déjà ouvert dans l'éditeur n'a pas besoin d'y être rouvert.</summary>
    public bool CanOpenInEditor => IsProject && !IsCurrent;
    public string ToggleExpandedHeader => IsExpanded ? "Replier les conversations" : "Déplier les conversations";
    partial void OnIsExpandedChanged(bool value) => NotifyPresentation();
    [RelayCommand] private void ToggleExpanded() => IsExpanded = !IsExpanded;

    public static string NameOf(string path) =>
        System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } n ? n : path;
}

/// <summary>Conversation, avec son parent, son niveau et un dépliage indépendant.</summary>
public partial class ProjectSessionItemViewModel(ProjectItemViewModel project, string id, string title, DateTimeOffset updated, bool isActive,
    bool isRunning = false, string? parentId = null, int depth = 0, bool hasChildren = false, string providerId = "",
    string? providerSessionId = null, IReadOnlyList<string>? associatedFolders = null) : ObservableObject
{
    [ObservableProperty] private bool _isExpanded = true;
    [ObservableProperty] private bool _isSelectedForDeletion;
    [ObservableProperty] private AgentWorkViewModel? _work;
    /// <summary>Section de la conversation principale (les enfants suivent leur conversation principale) ; null sans section.</summary>
    public SectionItemViewModel? Section { get; set; }
    /// <summary>Seules les conversations principales se rangent dans une section ; leurs enfants les suivent.</summary>
    public bool IsRoot => ParentId is null;
    /// <summary>Sous-menu « Ranger dans une section » : sections du projet, « Sans section », séparateur, « Nouvelle section… ».</summary>
    public IReadOnlyList<SectionMenuEntry> SectionMenu { get; set; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Metadata))]
    [NotifyPropertyChangedFor(nameof(StatusLine))]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    [NotifyPropertyChangedFor(nameof(CompletionLabel))]
    [NotifyPropertyChangedFor(nameof(HasStatusText))]
    private bool _isUnread;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    [NotifyPropertyChangedFor(nameof(ShowCompletionFrame))]
    private bool _isCompleted;
    /// <summary>Encadré discret d'une réponse terminée à lire, distinct de celui de la conversation ouverte.</summary>
    public bool ShowCompletionFrame => IsCompleted && !IsActive;
    public string CompletionLabel => "Réponse terminée, à lire";
    public bool IsRunning { get; } = isRunning;
    public ProjectItemViewModel Project { get; } = project;
    public string Id { get; } = id;
    public string Title { get; } = title;
    public bool IsActive { get; } = isActive;
    public string? ParentId { get; } = parentId;
    public int Depth { get; } = depth;
    private const double ChildStep = 16;
    private int VisualDepth => Math.Min(Depth, 6);
    private double RootIndent => Section is null ? 0 : Section.Indent + SectionItemViewModel.IndentStep;
    /// <summary>Retrait : niveau dans la conversation principale, plus un niveau sous l'en-tête de sa section.</summary>
    public double Indent => RootIndent + VisualDepth * ChildStep;
    /// <summary>Traits verticaux : un par section englobante, puis un par conversation parente, sous leur chevron.</summary>
    public IReadOnlyList<double> GuideOffsets =>
        [.. Section?.ContentGuideOffsets ?? [], .. Enumerable.Range(0, VisualDepth).Select(d => RootIndent + d * ChildStep + 10)];
    public Avalonia.Thickness RowMargin => new(Indent, 1, 2, 1);
    public bool HasChildren { get; } = hasChildren;
    /// <summary>Identifiant de reprise côté CLI (claude --resume, codex exec resume) ; null avant le premier tour.</summary>
    public string? ProviderSessionId { get; } = providerSessionId;
    public bool HasProviderSessionId => !string.IsNullOrEmpty(ProviderSessionId);
    public string CopyProviderSessionIdHeader => $"Copier l'identifiant de reprise {(string.IsNullOrEmpty(ProviderLabel) ? "CLI" : ProviderLabel)}";
    public DateTimeOffset Updated { get; } = updated;
    public string Age { get; } = isRunning ? "En cours" : FormatAge(updated);
    public string ProviderLabel { get; } = providerId switch { "claude-code" => "Claude Code", "codex" => "Codex", "gemini" => "Gemini", _ => providerId };
    public string Metadata => IsRunning ? "En cours" : IsUnread ? $"À lire · {Age}" : string.IsNullOrEmpty(ProviderLabel) ? Age : $"{ProviderLabel} · {Age}";
    /// <summary>État affiché après les pastilles de l'agent et de l'ancienneté.</summary>
    public string StatusLine => IsRunning ? "En cours" : IsUnread ? "À lire" : string.Empty;
    public bool HasStatusText => IsRunning || IsUnread;
    /// <summary>Pastille d'ancienneté (« à l'instant », « 8 j ») : absente pendant le travail, « En cours » la remplace.</summary>
    public bool ShowAgeChip => !IsRunning;
    public bool HasProviderLabel => !string.IsNullOrEmpty(ProviderLabel);
    /// <summary>Couleur de la pastille de l'agent (Paramètres des agents) et couleur de texte lisible dessus.</summary>
    public string ProviderColor
    {
        get => _providerColor;
        init
        {
            _providerColor = Cubane.Core.Settings.AgentSettingsRules.NormalizeLabelColor(value) ?? Cubane.Core.Settings.AgentSettingsRules.DefaultLabelColor(null);
            ProviderBrush = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.Parse(_providerColor));
            ProviderTextBrush = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.Parse(Cubane.Core.Settings.AgentSettingsRules.LabelTextColor(_providerColor)));
        }
    }
    private readonly string _providerColor = Cubane.Core.Settings.AgentSettingsRules.DefaultLabelColor(null);
    public Avalonia.Media.IBrush ProviderBrush { get; private init; } = Avalonia.Media.Brushes.Gray;
    public Avalonia.Media.IBrush ProviderTextBrush { get; private init; } = Avalonia.Media.Brushes.White;
    /// <summary>Couleur de la pastille d'ancienneté (Paramètres des agents › Général).</summary>
    public string AgeColor
    {
        init
        {
            var color = Cubane.Core.Settings.AgentSettingsRules.NormalizeLabelColor(value) ?? Cubane.Core.Settings.AgentSettingsRules.DefaultAgeColor;
            AgeBrush = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.Parse(color));
            AgeTextBrush = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Avalonia.Media.Color.Parse(Cubane.Core.Settings.AgentSettingsRules.LabelTextColor(color)));
        }
    }
    public Avalonia.Media.IBrush AgeBrush { get; private init; } = Avalonia.Media.Brushes.SlateGray;
    public Avalonia.Media.IBrush AgeTextBrush { get; private init; } = Avalonia.Media.Brushes.White;
    public bool HasStatus => IsRunning || IsUnread;
    public string ToolTip => $"{Title}\n{(ParentId is null ? "Conversation principale" : "Conversation enfant")} · Dernière activité : {Updated.ToLocalTime():dd/MM/yyyy HH:mm}"
        + (AssociatedFolders.Count > 0 ? $"\nDossiers associés :\n{string.Join("\n", AssociatedFolders)}" : string.Empty)
        + (ProjectOnlyFolders is { Count: > 0 } shared ? $"\nDossiers du projet (toutes ses conversations) :\n{string.Join("\n", shared)}" : string.Empty);
    /// <summary>Dossiers du projet que la conversation n'a pas déjà parmi ses propres dossiers associés.</summary>
    private List<string> ProjectOnlyFolders => Project.ProjectFolders
        .Where(f => !AssociatedFolders.Any(a => Cubane.Core.Agents.ConversationFolders.PathEquals(a, f))).ToList();
    public IReadOnlyList<string> AssociatedFolders { get; } = associatedFolders ?? [];
    /// <summary>Noms à masquer en mode incognito dans l'info-bulle (titre, projet, dossiers).</summary>
    public IReadOnlyList<string> IncognitoNames => [Title, .. Project.IncognitoNames, .. AssociatedFolders.Select(ProjectItemViewModel.NameOf)];
    public int AssociatedFolderCount => AssociatedFolders.Count;
    /// <summary>Sous-menu « Dossiers associés » : « Associer un dossier… », séparateur, un « Retirer » par dossier.</summary>
    public IReadOnlyList<FolderMenuEntry> FolderMenu { get; set; } = [];
    public string FolderMenuHeader => AssociatedFolderCount == 0 ? "Dossiers associés" : $"Dossiers associés ({AssociatedFolderCount})";
    public string AccessibleName => $"{Title}, {(ParentId is null ? "conversation principale" : "conversation enfant")}, {(IsActive ? "ouverte, " : "")}{(IsCompleted ? CompletionLabel + ", " + Age : Metadata)}";
    [RelayCommand] private void ToggleExpanded() { if (HasChildren) IsExpanded = !IsExpanded; }

    private static string FormatAge(DateTimeOffset updated)
    {
        var elapsed = DateTimeOffset.Now - updated;
        return elapsed.TotalMinutes < 1 ? "À l'instant"
            : elapsed.TotalHours < 1 ? $"{(int)elapsed.TotalMinutes} min"
            : elapsed.TotalDays < 1 ? $"{(int)elapsed.TotalHours} h"
            : elapsed.TotalDays < 30 ? $"{(int)elapsed.TotalDays} j"
            : updated.ToLocalTime().ToString("dd/MM/yy");
    }
}

/// <summary>Section (ou sous-section) d'un projet dans la liste des conversations : en-tête repliable avec ses conversations.</summary>
public partial class SectionItemViewModel(ProjectItemViewModel project, string id, string name, bool isCollapsed) : ObservableObject
{
    /// <summary>Icône par défaut d'une section (dossier simplifié).</summary>
    public const string DefaultIconData = "M3 6h7l2 2h9v10H3z";

    [ObservableProperty] private bool _isCollapsed = isCollapsed;
    public ProjectItemViewModel Project { get; } = project;
    public string Id { get; } = id;
    public string Name { get; } = name;
    /// <summary>Chemin depuis le premier niveau (« Front › Bugs »), pour les menus et l'export.</summary>
    public string FullName { get; init; } = name;
    /// <summary>Noms à masquer en mode incognito : la section et chacune de ses sections englobantes.</summary>
    public IReadOnlyList<string> IncognitoNames => [Name, .. FullName.Split(" › ")];
    /// <summary>Niveau : 0 pour une section, 1 pour une sous-section…</summary>
    public int Depth { get; init; }
    public SectionItemViewModel? ParentSection { get; init; }
    public bool IsSubsection => ParentSection is not null;
    /// <summary>Le contour du projet marque déjà l'appartenance : un cran par niveau, plus un sous la section pour ses conversations.</summary>
    public const double IndentStep = 18;
    public double Indent => Depth * IndentStep;
    /// <summary>Traits verticaux des sections englobantes, à prolonger devant cet en-tête.</summary>
    public IReadOnlyList<double> GuideOffsets => ParentSection?.ContentGuideOffsets ?? [];
    /// <summary>Traits verticaux devant le contenu de la section : ceux de ses parents et le sien, sous son chevron.</summary>
    public IReadOnlyList<double> ContentGuideOffsets => [.. GuideOffsets, Indent + 9];
    /// <summary>Plus d'air au-dessus d'une section que d'une sous-section : les blocs du premier niveau se détachent.</summary>
    public Avalonia.Thickness HeaderMargin => new(Indent, Depth == 0 ? 10 : 4, 2, 2);
    /// <summary>Vrai si une section englobante est repliée.</summary>
    public bool IsHiddenByAncestor
    {
        get
        {
            for (var s = ParentSection; s is not null; s = s.ParentSection)
                if (s.IsCollapsed) return true;
            return false;
        }
    }
    /// <summary>Icône choisie (<see cref="Cubane.Core.Appearance.ItemIcons"/>) ; null : icône de section par défaut.</summary>
    public string? Icon { get; init; }
    public Avalonia.Media.Geometry? IconGlyph => ItemIconPresenter.Glyph(Icon, null, DefaultIconData);
    public bool UsesDefaultGlyph => Cubane.Core.Appearance.ItemIcons.FindGlyph(Icon) is null;
    public string? IconEmoji => Cubane.Core.Appearance.ItemIcons.EmojiOf(Icon);
    public bool HasIconGlyph => true;
    public bool HasIconEmoji => IconEmoji is not null;
    /// <summary>Conversations rangées directement dans la section (enfants compris), renseigné à la construction de l'arbre.</summary>
    public int SessionCount { get; set; }
    /// <summary>Conversations de la section et de toutes ses sous-sections.</summary>
    public int TotalSessionCount { get; set; }
    public string CountText => TotalSessionCount.ToString();
    public bool CanMoveUp { get; init; }
    public bool CanMoveDown { get; init; }
    public bool CanAddSubsection { get; init; }
    public string NewSubsectionToolTip => CanAddSubsection
        ? "Créer une section dans celle-ci"
        : $"Les sections s'imbriquent sur {Cubane.Core.Agents.ConversationSectionStore.MaxDepth} niveaux au plus";
    private string Kind => IsSubsection ? "Sous-section" : "Section";
    public string ToggleHeader => IsCollapsed ? $"Déplier la {Kind.ToLowerInvariant()}" : $"Replier la {Kind.ToLowerInvariant()}";
    public string ToolTip => $"{Kind} « {FullName} » · {TotalSessionCount} conversation(s)\nClic droit : sous-section, icône, renommer, déplacer, exporter, supprimer";
    public string AccessibleName => $"{Kind} {Name}, {TotalSessionCount} conversation(s), {(IsCollapsed ? "repliée" : "dépliée")}";

    /// <summary>Appelé quand l'utilisateur replie ou déplie la section (pour l'enregistrer).</summary>
    public Action<SectionItemViewModel>? CollapsedChanged { get; set; }

    partial void OnIsCollapsedChanged(bool value)
    {
        OnPropertyChanged(nameof(ToggleHeader));
        OnPropertyChanged(nameof(AccessibleName));
        Project.NotifyPresentation();
        CollapsedChanged?.Invoke(this);
    }

    [RelayCommand] private void Toggle() => IsCollapsed = !IsCollapsed;
}

/// <summary>Icônes des sous-menus dynamiques, lues dans les ressources de l'application (clé « IconXxx »).</summary>
public static class MenuIcons
{
    public static Avalonia.Media.Geometry? Find(string? key) =>
        key is not null && Avalonia.Application.Current is { } app && Avalonia.Controls.ResourceNodeExtensions.TryFindResource(app, key, out var value)
            ? value as Avalonia.Media.Geometry : null;
}

/// <summary>Géométries des icônes choisies (<see cref="Cubane.Core.Appearance.ItemIcons"/>), mises en cache.</summary>
public static class ItemIconPresenter
{
    private static readonly Dictionary<string, Avalonia.Media.Geometry> Cache = new(StringComparer.Ordinal);

    public static Avalonia.Media.Geometry? Parse(string pathData)
    {
        if (Cache.TryGetValue(pathData, out var cached))
            return cached;
        try
        {
            var geometry = Avalonia.Media.Geometry.Parse(pathData);
            Cache[pathData] = geometry;
            return geometry;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Icône au trait à afficher : celle du catalogue désignée par <paramref name="icon"/>, sinon l'icône par défaut
    /// (ressource <paramref name="defaultResourceKey"/> ou tracé <paramref name="defaultPathData"/>) ; null pour un émoji.
    /// </summary>
    public static Avalonia.Media.Geometry? Glyph(string? icon, string? defaultResourceKey, string? defaultPathData = null)
    {
        if (Cubane.Core.Appearance.ItemIcons.FindGlyph(icon) is { } glyph)
            return Parse(glyph.PathData);
        return MenuIcons.Find(defaultResourceKey) ?? (defaultPathData is null ? null : Parse(defaultPathData));
    }
}

/// <summary>Élément du sous-menu « Dossiers associés » (« - » : séparateur).</summary>
/// <param name="IconKey">Clé de l'icône (« IconFolderLink »…) ; null : aucune.</param>
public sealed record FolderMenuEntry(string Header, System.Windows.Input.ICommand? Command = null, string? ToolTip = null, string? IconKey = null)
{
    public bool IsRemoval => IconKey == "IconFolderRemove";
    public bool HasIcon => IconKey is not null;
}

/// <summary>Élément du sous-menu « Ranger dans une section » (« - » : séparateur).</summary>
public sealed record SectionMenuEntry(string Header, System.Windows.Input.ICommand? Command = null, bool IsChecked = false)
{
    /// <summary>Les choix de section portent leur coche ; seule « Nouvelle section… » a une icône.</summary>
    public bool HasIcon => Header == "Nouvelle section…";
    /// <summary>Choix exclusif (coche) pour les sections et « Sans section » ; simple commande pour « Nouvelle section… ».</summary>
    public Avalonia.Controls.MenuItemToggleType ToggleType =>
        Command is not null && Header != "Nouvelle section…" ? Avalonia.Controls.MenuItemToggleType.Radio : Avalonia.Controls.MenuItemToggleType.None;
}


