using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.App.Services;
using Cubane.Core.Agents;
using Cubane.Core.Appearance;
using Cubane.Core.Files;
using Cubane.Core.Settings;
using Cubane.Core.Terminal;

namespace Cubane.App.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public LoadingViewModel Loading { get; } = new();
    private readonly SettingsStore _store;
    public string ConfigurationDirectory => _store.Directory;
    private readonly IDialogService _dialogs;
    private readonly HashSet<string> _pendingRefresh = new(StringComparer.Ordinal);
    private FileSystemWatcher? _watcher;
    private DispatcherTimer? _refreshTimer;
    private CancellationTokenSource? _searchCts;

    [ObservableProperty] private string? _rootFolder;
    [ObservableProperty] private DocumentViewModel? _activeDocument;
    [ObservableProperty] private FileNodeViewModel? _selectedNode;
    [ObservableProperty] private string _statusMessage = "Prêt";
    [ObservableProperty] private bool _isTerminalVisible;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _isSearchActive;
    [ObservableProperty] private string? _selectedSearchResult;
    [ObservableProperty] private string _theme;
    [ObservableProperty] private string _holidayThemeName;
    [ObservableProperty] private bool _isConversationBackgroundAnimated;
    [RelayCommand] private void ToggleConversationBackground() => IsConversationBackgroundAnimated = !IsConversationBackgroundAnimated;
    partial void OnIsConversationBackgroundAnimatedChanged(bool value)
    {
        Settings.ConversationBackgroundAnimationEnabled = value;
        SaveSettingsSoon();
    }

    public MainWindowViewModel(SettingsStore store, AppSettings settings, IDialogService dialogs)
    {
        _store = store;
        Settings = settings;
        _dialogs = dialogs;
        var today = DateOnly.FromDateTime(DateTime.Today);
        _theme = HolidayTheme.Resolve(settings, today);
        _holidayThemeName = HolidayTheme.DisplayName(today);
        _isConversationBackgroundAnimated = settings.ConversationBackgroundAnimationEnabled;
        _isTerminalVisible = settings.TerminalVisible;

        EditorOptions.FontSize = Math.Clamp(settings.EditorFontSize, EditorOptions.MinFontSize, EditorOptions.MaxFontSize);
        EditorOptions.WordWrap = settings.WordWrap;
        EditorOptions.ShowLineNumbers = settings.ShowLineNumbers;
        settings.EditorFontFamily = EditorOptions.FontFamily.Name;
        EditorOptions.PropertyChanged += (_, _) => SaveSettingsSoon();
        _isCodePanelVisible = false;
        _sideView = AgentsView;
        _isSidePanelVisible = true;
        Services.IncognitoMode.Current.IsEnabled = settings.IncognitoMode;
        Services.IncognitoMode.Current.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsIncognito));
            OnPropertyChanged(nameof(WindowTitle));
        };

        Agents = new AgentPanelViewModel(settings, store.Directory, dialogs, SaveSettingsSoon)
        {
            Loading = Loading,
            ActiveFileProvider = () => ActiveDocument is { FilePath: { } path } doc ? (path, doc.CaretLine) : null,
            ProjectFoldersProvider = ProjectFolders,
        };
        Agents.SessionsChanged += () =>
        {
            if (IsAgentsView || IsOfficeView)
                RefreshProjects();
        };
        Agents.SessionRequested += FocusAgentPrompt;
        Agents.SubAgentOpened += () =>
        {
            SideView = AgentsView;
            IsCodePanelVisible = false;
            IsCodeExpanded = false;
        };
        // Les actions évoluent ensuite en place, sans reconstruire la navigation.
        Agents.WorkSessions.CollectionChanged += (_, change) =>
        {
            if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Move) return;
            foreach (var row in Projects.SelectMany(p => p.Sessions))
                row.Work = Agents.WorkSessions.FirstOrDefault(s => s.SessionId == row.Id)?.Work;
        };
        // Le sélecteur de projet de la saisie suit le projet de la session affichée.
        Agents.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(AgentPanelViewModel.WorkingDirectory))
            {
                SyncComposerProject();
                _ = UpdateAndroidProjectAsync();
            }
        };
        // Un agent a pu modifier des fichiers ouverts : on applique le mécanisme de modifications externes.
        Agents.TurnFinished += session => { _ = CheckDocumentsOnDiskAsync(); };

        // Jauge de consommation (jetons, limites d'usage) et sections des projets.
        Usage = new UsageViewModel(settings, store.Directory, Agents, SaveSettingsSoon);
        Usage.SessionOpenRequested += id =>
        {
            IsCodeExpanded = false;
            Agents.OpenSession(id);
        };
        SectionStore = new ConversationSectionStore(ConversationSectionStore.DefaultPath(store.Directory));
        Agents.ExportRequested += id => _ = ExportCurrentConversationAsync(id);
        Agents.SectionPathOf = SectionPathOf;
        Agents.OpenFileInEditor = path => OpenFileAsync(path);

        // Recherche périodique facultative des mises à jour des CLI d'agents (désactivée par défaut, ADR 0010).
        CliUpdates = new Cubane.App.Services.AgentCliUpdateService(settings, store.Directory, SaveSettingsSoon, message => StatusMessage = message);
        CliUpdates.Start();

        // Étape 4 : commandes de projet, aperçu web, appareils Android, services de langage (ADR 0004).
        Commands = new ProjectCommandsViewModel(dialogs);
        Commands.OutputRequested += () => ShowBottomTab(OutputTab);
        Commands.OpenFileRequested += path => _ = OpenFileAsync(path);
        Commands.PreviewRequested += OpenPreview;
        Commands.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProjectCommandsViewModel.DetectedUrl) && Commands.DetectedUrl is { } url)
                StatusMessage = $"Serveur local détecté : {url}";
        };
        Preview = new PreviewViewModel { Address = settings.PreviewLastUrl ?? string.Empty };
        Toolbox.CreateRequested += source =>
        {
            var doc = DocumentViewModel.CreateUntitled(EditorOptions);
            if (Cubane.Core.Design.UiDesignCode.TryParse(source, out var design))
                doc.SuggestedFileName = "CubaneComponent" + Cubane.Core.Design.UiDesignCode.Extension(design!.Technology);
            doc.Document.Text = source;
            Documents.Add(doc);
            ActiveDocument = doc;
            DocumentsChanged();
            IsCodePanelVisible = true;
        };
        Preview.NavigateRequested += uri =>
        {
            Settings.PreviewLastUrl = uri.IsFile ? uri.LocalPath : uri.ToString();
            SaveSettingsSoon();
        };
        Languages = new LanguageService(settings, () => RootFolder);
        Languages.StateChanged += UpdateLanguageStatus;
        Languages.NavigateRequested += (path, line, column) => _ = GoToAsync(path, line, column);
        Languages.StatusMessageRequested += message => StatusMessage = message;
        Languages.Problems.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(ProblemsTabTitle));
            OnPropertyChanged(nameof(HasNoProblems));
        };
        Documents.CollectionChanged += (_, e) =>
        {
            // Clear() lève Reset sans OldItems : on détache ce qui n'est plus dans la liste.
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                Languages.DetachAllExcept(Documents);
            if (e.OldItems is not null)
                foreach (DocumentViewModel doc in e.OldItems)
                    Languages.Detach(doc);
            if (e.NewItems is not null)
                foreach (DocumentViewModel doc in e.NewItems)
                    Languages.Attach(doc);
        };
    }

    // ───────────── Projet Android ─────────────

    private int _androidCheck;

    /// <summary>Le dossier ouvert ou le projet sélectionné (saisie, session d'agent) est un projet Android.</summary>
    [ObservableProperty] private bool _isAndroidProject;

    /// <summary>Réévalue <see cref="IsAndroidProject"/> ; la détection lit le disque hors du fil de l'interface.</summary>
    private async Task UpdateAndroidProjectAsync()
    {
        var check = ++_androidCheck;
        var folders = new[] { RootFolder, QuickPromptProject?.Path, Agents.WorkingDirectory }
            .Where(f => f is not null).Select(f => f!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool isAndroid;
        try
        {
            isAndroid = await Task.Run(() => folders.Any(Cubane.Core.Projects.ProjectCommands.IsAndroid));
        }
        catch (Exception)
        {
            isAndroid = false;
        }
        if (check != _androidCheck)
            return;
        IsAndroidProject = isAndroid;
    }

    partial void OnIsAndroidProjectChanged(bool value)
    {
        NotifySideView();
    }

    public ProjectCommandsViewModel Commands { get; }
    public PreviewViewModel Preview { get; }
    public ToolboxViewModel Toolbox { get; } = new();
    [ObservableProperty] private bool _isToolboxVisible;
    public bool IsVisualPaneVisible => IsToolboxVisible || IsPreviewVisible;

    [RelayCommand]
    private void ToggleToolbox() => IsToolboxVisible = !IsToolboxVisible;

    partial void OnIsToolboxVisibleChanged(bool value)
    {
        if (value)
        {
            IsPreviewVisible = false;
            IsCodePanelVisible = true;
            Toolbox.Attach(ActiveDocument);
        }
        OnPropertyChanged(nameof(IsVisualPaneVisible));
    }
    public LanguageService Languages { get; }

    // ───────────── Panneau du bas : Terminal | Sortie | Problèmes ─────────────

    public const string TerminalTab = "terminal";
    public const string OutputTab = "output";
    public const string ProblemsTab = "problems";

    [ObservableProperty] private string _bottomTab = TerminalTab;

    public bool IsTerminalTab => BottomTab == TerminalTab;
    public bool IsOutputTab => BottomTab == OutputTab;
    public bool IsProblemsTab => BottomTab == ProblemsTab;
    public bool HasNoProblems => Languages.Problems.Count == 0;
    public string ProblemsTabTitle => Languages.Problems.Count == 0
        ? "Problèmes"
        : $"Problèmes ({Languages.ErrorCount} ⛔, {Languages.WarningCount} ⚠)";

    partial void OnBottomTabChanged(string value)
    {
        StartDeferredTerminal();
        OnPropertyChanged(nameof(IsTerminalTab));
        OnPropertyChanged(nameof(IsOutputTab));
        OnPropertyChanged(nameof(IsProblemsTab));
    }

    /// <summary>Affiche un onglet du panneau du bas (et le panneau s'il est masqué).</summary>
    [RelayCommand]
    private void ShowBottomTab(string tab)
    {
        BottomTab = tab;
        IsTerminalVisible = true;
    }

    /// <summary>Ouvre le fichier d'un problème à sa position.</summary>
    [RelayCommand]
    private Task OpenProblem(ProblemItemViewModel? problem) =>
        problem is null ? Task.CompletedTask : GoToAsync(problem.Path, problem.Line, problem.Column);

    /// <summary>Ouvre un fichier et place le curseur (lignes et colonnes à partir de 1).</summary>
    public async Task GoToAsync(string path, int line, int column)
    {
        await OpenFileAsync(path);
        var doc = Documents.FirstOrDefault(d => string.Equals(d.FilePath, path, PathComparison));
        if (doc is null)
            return;
        ActiveDocument = doc;
        // L'éditeur de l'onglet peut n'être attaché qu'après ce changement d'onglet.
        Dispatcher.UIThread.Post(() => doc.Reveal(line, column), DispatcherPriority.Loaded);
    }

    // ───────────── Services de langage ─────────────

    [ObservableProperty] private string? _languageStatus;
    [ObservableProperty] private string? _languageStatusToolTip;

    private void UpdateLanguageStatus()
    {
        var status = Languages.StatusFor(ActiveDocument);
        LanguageStatus = status?.Text;
        LanguageStatusToolTip = status?.ToolTip;
    }


    [RelayCommand]
    private async Task RestartLanguageServers()
    {
        StatusMessage = "Redémarrage des serveurs de langage…";
        await Languages.RestartAsync(Documents.ToList());
        StatusMessage = "Serveurs de langage redémarrés";
    }

    // ───────────── Aperçu web ─────────────

    [ObservableProperty] private bool _isPreviewVisible;

    /// <summary>Demande à la vue de placer le curseur dans la barre d'adresse de l'aperçu.</summary>
    public event Action? PreviewFocusRequested;

    [RelayCommand]
    private void TogglePreview()
    {
        IsPreviewVisible = !IsPreviewVisible;
        if (IsPreviewVisible)
            PreviewFocusRequested?.Invoke();
    }

    public void OpenPreview(string address)
    {
        IsPreviewVisible = true;
        Preview.Open(address);
    }

    /// <summary>
    /// Aperçu d'un fichier HTML : nœud de l'explorateur, sinon document actif. Un autre type de fichier n'est pas
    /// chargé dans l'aperçu : celui-ci s'ouvre sur la barre d'adresse.
    /// </summary>
    [RelayCommand]
    private void PreviewFile(FileNodeViewModel? node)
    {
        var candidate = node is null ? ActiveDocument?.FilePath : node.IsDirectory ? null : node.Path;
        var path = Cubane.Core.Projects.PreviewAddress.IsHtmlFile(candidate) ? candidate : null;
        if (path is null)
        {
            IsPreviewVisible = true;
            PreviewFocusRequested?.Invoke();
            return;
        }
        OpenPreview(path);
    }

    public AgentPanelViewModel Agents { get; }

    /// <summary>Jauge ronde de consommation et son panneau de détails.</summary>
    public UsageViewModel Usage { get; }

    /// <summary>Sections des projets dans la liste des conversations.</summary>
    public ConversationSectionStore SectionStore { get; }

    // ───────────── Barre latérale ─────────────

    public const string ExplorerView = "explorer";
    public const string AgentsView = "agents";

    [ObservableProperty] private string _sideView = AgentsView;
    [ObservableProperty] private bool _isSidePanelVisible = true;

    public ObservableCollection<ProjectItemViewModel> Projects { get; } = [];
    [ObservableProperty] private string _conversationSearchQuery = string.Empty;
    [ObservableProperty] private string _conversationFilter = "all";
    public bool AllConversationsSelected => ConversationFilter == "all";
    public bool UnreadConversationsSelected => ConversationFilter == "unread";
    public bool RunningConversationsSelected => ConversationFilter == "running";
    partial void OnConversationFilterChanged(string value)
    {
        OnPropertyChanged(nameof(AllConversationsSelected));
        OnPropertyChanged(nameof(UnreadConversationsSelected));
        OnPropertyChanged(nameof(RunningConversationsSelected));
        OnConversationSearchQueryChanged(ConversationSearchQuery);
    }
    [RelayCommand] private void SetConversationFilter(string filter) => ConversationFilter = filter;
    [RelayCommand] private void CollapseConversationProjects()
    {
        ConversationFilter = "all";
        ConversationSearchQuery = string.Empty;
        foreach (var project in Projects) project.IsExpanded = false;
    }
    [RelayCommand] private void ExpandConversationProjects()
    {
        foreach (var project in Projects) project.IsExpanded = true;
    }
    public bool HasNoMatchingConversations => Projects.Count > 0 && Projects.All(p => !p.MatchesSearch);
    partial void OnConversationSearchQueryChanged(string value)
    {
        foreach (var project in Projects) project.ApplySearch(value, ConversationFilter);
        OnPropertyChanged(nameof(HasNoMatchingConversations));
    }

    public const string CommandsView = "commands";
    public const string OfficeView = "office";

    /// <summary>Bureau des agents en 3D.</summary>
    public OfficeViewModel Office => field ??= new(this);

    // Sans projet Android, une vue « appareils » mémorisée s'affiche comme l'explorateur, sans perdre la préférence.
    public bool IsExplorerView => SideView == ExplorerView;
    public bool IsAgentsView => SideView == AgentsView;
    public bool IsCommandsView => SideView == CommandsView;
    public bool IsOfficeView => SideView == OfficeView;
    /// <summary>Vue d'outil au centre, avec retour à la conversation (explorateur, commandes).</summary>
    public bool IsAuxiliaryView => !IsAgentsView && !IsOfficeView;
    public bool IsExplorerSelected => IsSidePanelVisible && IsExplorerView;
    public bool IsAgentsSelected => IsSidePanelVisible && IsAgentsView;
    public bool IsCommandsSelected => IsSidePanelVisible && IsCommandsView;
    public bool HasNoProjects => Projects.All(p => p.IsStandalone);

    public event Action? AgentActivityRequested;

    [RelayCommand]
    private void ShowAgentActivity() => AgentActivityRequested?.Invoke();
    /// <summary>Affiche une vue de la barre latérale ; un second clic sur la vue affichée replie le panneau.</summary>
    [RelayCommand]
    private void ShowSideView(string view)
    {
        if (view == AgentsView)
            IsCodeExpanded = false;
        if (view is not (AgentsView or ExplorerView or CommandsView or OfficeView)) return;
        var current = SideView;
        SideView = view == current && view != AgentsView ? AgentsView : view;
        IsSidePanelVisible = true;
        if (view is AgentsView or OfficeView)
            RefreshProjects();
        if (view == CommandsView)
            Commands.Refresh();
    }

    [RelayCommand]
    private void ToggleSidePanel() => ShowSideView(AgentsView);

    partial void OnSideViewChanged(string value)
    {
        Settings.SideView = value;
        NotifySideView();
        SaveSettingsSoon();
    }

    partial void OnIsSidePanelVisibleChanged(bool value)
    {
        if (!value) { IsSidePanelVisible = true; return; }
        Settings.SidePanelVisible = true;
        NotifySideView();
        SaveSettingsSoon();
    }

    private void NotifySideView()
    {
        OnPropertyChanged(nameof(IsExplorerView));
        OnPropertyChanged(nameof(IsAgentsView));
        OnPropertyChanged(nameof(IsExplorerSelected));
        OnPropertyChanged(nameof(IsAgentsSelected));
        OnPropertyChanged(nameof(IsCommandsView));
        OnPropertyChanged(nameof(IsCommandsSelected));
        OnPropertyChanged(nameof(IsOfficeView));
        OnPropertyChanged(nameof(IsAuxiliaryView));


    }

    /// <summary>
    /// Dossiers récents existants, dans leur ordre (le dossier ouvert y figure déjà, sinon il passe en tête) :
    /// les projets proposés aux agents. Ouvrir une conversation d'un autre projet ne réordonne donc pas la liste.
    /// </summary>
    private IReadOnlyList<string> ProjectFolders() => ExistingFolders(RootFolder, Settings.RecentFolders);

    private static IReadOnlyList<string> ExistingFolders(string? root, IReadOnlyList<string> recent)
    {
        var folders = new List<string>();
        if (root is not null && !recent.Contains(root, StringComparer.OrdinalIgnoreCase))
            folders.Add(root);
        foreach (var f in recent)
            if (!folders.Contains(f, StringComparer.OrdinalIgnoreCase)
                && (string.Equals(f, root, StringComparison.OrdinalIgnoreCase) || Directory.Exists(f)))
                folders.Add(f);
        return folders;
    }

    /// <summary>Reconstruit la liste des projets (dossiers récents), de leurs sessions d'agent et du groupe « Hors projet ».</summary>
    public event Action? ProjectsRebuilding;
    public event Action? ProjectsRebuilt;
    private bool _refreshingProjects;
    private bool _projectsRefreshPending;

    public async void RefreshProjects()
    {
        if (_refreshingProjects) { _projectsRefreshPending = true; return; }
        _refreshingProjects = true;
        using var operation = Loading.Begin("Chargement des conversations…");
        try
        {
            do
            {
                _projectsRefreshPending = false;
                var root = RootFolder;
                var recent = Settings.RecentFolders.ToArray();
                var folders = Task.Run(() => ExistingFolders(root, recent));
                var records = await Agents.ListSessionHeadersAsync();
                var existing = await folders;
                if (root != RootFolder) _projectsRefreshPending = true;
                if (!_projectsRefreshPending) RebuildProjects(records, existing);
            } while (_projectsRefreshPending);
        }
        finally { _refreshingProjects = false; }
    }

    private void RebuildProjects(IReadOnlyList<AgentSessionRecord> records, IReadOnlyList<string> folders)
    {
        ProjectsRebuilding?.Invoke();
        var expanded = Projects.ToDictionary(p => p.IsStandalone ? StandaloneKey : p.Path, p => p.IsExpanded, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var sessionExpanded = Projects.SelectMany(p => p.Sessions).ToDictionary(s => s.Id, s => s.IsExpanded, StringComparer.Ordinal);
        var quickStandalone = Agents.CurrentSession is not null ? Agents.IsStandalone : QuickPromptProject?.IsStandalone == true;
        var quickPath = Agents.IsStandalone ? null : Agents.WorkingDirectory ?? QuickPromptProject?.Path;
        var activeId = Agents.CurrentSessionId;
        var sessionFolder = Agents.IsStandalone ? null : Agents.WorkingDirectory;
        Projects.Clear();

        var sectionsChanged = false;
        void Fill(ProjectItemViewModel project, IReadOnlyList<AgentSessionRecord> sessions)
        {
            project.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ProjectItemViewModel.MatchesSearch))
                    OnPropertyChanged(nameof(HasNoMatchingConversations));
            };
            var hierarchy = AgentSessionHierarchy.ForNavigation(sessions);
            var parents = hierarchy.Where(s => s.ParentId is not null).Select(s => s.ParentId!).ToHashSet(StringComparer.Ordinal);
            var key = project.SectionKey;
            // Rangement des conversations supprimées : oublié (la conversation affichée, pas encore enregistrée, est conservée).
            if (sessions.Count > 0 && SectionStore.Prune(key, [.. sessions.Select(r => r.Id), .. Agents.CurrentSession is { } shown ? new[] { shown.Record.Id } : []]))
                sectionsChanged = true;
            var byId = new Dictionary<string, SectionItemViewModel>(StringComparer.Ordinal);
            foreach (var node in SectionStore.Tree(key)) // un parent précède toujours ses sous-sections
            {
                var id = node.Section.Id;
                var section = new SectionItemViewModel(project, id, node.Section.Name, node.Section.Collapsed)
                {
                    Depth = node.Depth,
                    ParentSection = node.ParentId is null ? null : byId.GetValueOrDefault(node.ParentId),
                    FullName = SectionStore.PathOf(key, id),
                    Icon = node.Section.Icon,
                    CanMoveUp = SectionStore.CanMove(key, id, -1),
                    CanMoveDown = SectionStore.CanMove(key, id, +1),
                    CanAddSubsection = SectionStore.CanHaveSubsections(key, id),
                    CollapsedChanged = OnSectionCollapsedChanged,
                };
                byId[id] = section;
                project.Sections.Add(section);
            }
            foreach (var group in SectionStore.Group(key, hierarchy))
            {
                var section = group.Section is null ? null : byId[group.Section.Id];
                if (section is not null)
                    section.SessionCount = section.TotalSessionCount = group.Entries.Count;
                foreach (var entry in group.Entries)
                {
                    var r = entry.Session;
                    var ageColor = AgentSettingsRules.AgeColorOf(Settings);
                    var item = new ProjectSessionItemViewModel(project, r.Id, r.Title, r.Updated, r.Id == activeId,
                        Agents.IsSessionRunning(r.Id), entry.ParentId, entry.Depth, parents.Contains(r.Id), r.ProviderId, r.ProviderSessionId,
                        Agents.AssociatedFoldersOf(r)) { Section = section, ProviderColor = AgentSettingsRules.LabelColorOf(Settings, r.ProviderId), AgeColor = ageColor };
                    item.Work = Agents.WorkSessions.FirstOrDefault(s => s.SessionId == r.Id)?.Work;
                    if (entry.ParentId is null)
                        item.SectionMenu = BuildSectionMenu(item, project);
                    item.FolderMenu = BuildFolderMenu(item);
                    if (sessionExpanded.TryGetValue(r.Id, out var wasExpanded)) item.IsExpanded = wasExpanded;
                    project.Sessions.Add(item);
                }
            }
            // Totaux : une section compte aussi les conversations de ses sous-sections (ordre inverse de l'arbre).
            for (var i = project.Sections.Count - 1; i >= 0; i--)
                if (project.Sections[i].ParentSection is { } parentSection)
                    parentSection.TotalSessionCount += project.Sections[i].TotalSessionCount;
        }

        foreach (var folder in folders)
        {
            var isCurrent = string.Equals(folder, RootFolder, PathComparison);
            var project = new ProjectItemViewModel(folder, isCurrent, Agents.ProjectDisplayName(folder))
            {
                ProjectFolders = [.. Cubane.Core.Projects.ProjectEntries.Folders(Settings, folder)],
                Icon = Cubane.Core.Projects.ProjectEntries.Icon(Settings, folder),
            };
            project.FolderMenu = BuildProjectFolderMenu(project);
            Fill(project, records.Where(r => !r.IsStandalone && ConversationFolders.PathEquals(r.WorkingDirectory, folder)).ToList());
            project.IsExpanded = expanded.TryGetValue(folder, out var previousExpanded) ? previousExpanded
                : isCurrent || project.Sessions.Any(s => s.IsActive) || Projects.Count == 0 && RootFolder is null;
            project.ApplySearch(ConversationSearchQuery, ConversationFilter);
            Projects.Add(project);
        }

        // Toujours présent : il permet de lancer une conversation sans projet, depuis la liste ou la puce « Projet ».
        var standalone = ProjectItemViewModel.CreateStandaloneGroup();
        Fill(standalone, records.Where(r => r.IsStandalone).ToList());
        standalone.IsExpanded = expanded.TryGetValue(StandaloneKey, out var standaloneExpanded) ? standaloneExpanded
            : standalone.HasRunning || Agents.IsStandalone || folders.Count == 0;
        standalone.ApplySearch(ConversationSearchQuery, ConversationFilter);
        Projects.Add(standalone);

        if (_selectedConversationIds.Count > 0)
        {
            _selectedConversationIds.IntersectWith(Projects.SelectMany(p => p.Sessions).Select(s => s.Id));
            UpdateConversationSelection();
        }
        RevealCurrent(activeId);

        _syncingProject = true;
        try
        {
            QuickPromptProject = quickStandalone ? standalone
                : Projects.FirstOrDefault(p => !p.IsStandalone && string.Equals(p.Path, quickPath, PathComparison))
                  ?? (Agents.WorkingDirectory is null ? Projects.FirstOrDefault(p => !p.IsStandalone) : null);
        }
        finally
        {
            _syncingProject = false;
        }
        OnPropertyChanged(nameof(HasNoProjects));
        OnPropertyChanged(nameof(HasNoMatchingConversations));
        if (sectionsChanged)
            _ = SaveSectionsAsync();
        ProjectsRebuilt?.Invoke();
    }

    private string? _revealedSessionId;
    private string? _revealedRootFolder;

    /// <summary>
    /// Déplie le groupe du projet ouvert et celui de la conversation affichée, une seule fois à chaque changement :
    /// un repli mémorisé avant (au démarrage, par exemple) ne les cache plus, et un repli fait ensuite par
    /// l'utilisateur reste respecté lors des actualisations suivantes.
    /// </summary>
    private void RevealCurrent(string? activeId)
    {
        if (RootFolder is { } root && !string.Equals(root, _revealedRootFolder, PathComparison)
            && Projects.FirstOrDefault(p => p.IsCurrent) is { } current)
        {
            current.IsExpanded = true;
            _revealedRootFolder = root;
        }
        else if (RootFolder is null)
            _revealedRootFolder = null;

        if (activeId is null || activeId == _revealedSessionId)
            return;
        foreach (var project in Projects)
        {
            var bySession = project.Sessions.ToDictionary(s => s.Id, StringComparer.Ordinal);
            if (!bySession.TryGetValue(activeId, out var item))
                continue;
            project.IsExpanded = true;
            for (var parentId = item.ParentId; parentId is not null && bySession.TryGetValue(parentId, out var parent); parentId = parent.ParentId)
            {
                parent.IsExpanded = true;
                item = parent;
            }
            // Section de la conversation principale qui la contient.
            if (item.Section is { IsCollapsed: true } section)
                section.IsCollapsed = false;
            _revealedSessionId = activeId;
            return;
        }
    }

    /// <summary>Clé du groupe « Hors projet » pour mémoriser son repli (aucun chemin réel ne peut valoir cette chaîne).</summary>
    private const string StandaloneKey = "\0standalone";

    // ───────────── Projet de la saisie centrale ─────────────

    private bool _syncingProject;

    /// <summary>Projet choisi dans la saisie centrale (puce « Projet ») ; en changer démarre une nouvelle session dans ce projet.</summary>
    [ObservableProperty] private ProjectItemViewModel? _quickPromptProject;

    partial void OnQuickPromptProjectChanged(ProjectItemViewModel? value)
    {
        _ = UpdateAndroidProjectAsync();
        if (_syncingProject || value is null)
            return;
        if (value.IsStandalone)
        {
            if (Agents.IsStandalone)
                return;
            Agents.BeginStandaloneSession();
        }
        else
        {
            if (!Agents.IsStandalone && string.Equals(value.Path, Agents.WorkingDirectory, PathComparison))
                return;
            Agents.BeginNewSession(value.Path);
        }
        AgentSessionRequested?.Invoke();
    }

    private void SyncComposerProject()
    {
        var folder = Agents.WorkingDirectory;
        if (folder is null)
            return;
        var standalone = Agents.IsStandalone;
        bool Matches(ProjectItemViewModel p) => standalone ? p.IsStandalone : !p.IsStandalone && string.Equals(p.Path, folder, PathComparison);
        if (QuickPromptProject is { } current && Matches(current))
            return;
        if (Projects.FirstOrDefault(Matches) is not { } target)
        {
            RefreshProjects();
            return;
        }
        _syncingProject = true;
        try
        {
            QuickPromptProject = target;
        }
        finally
        {
            _syncingProject = false;
        }
    }

    /// <summary>Nouvelle session dans le projet choisi (ou hors projet), curseur dans la saisie centrale.</summary>
    [RelayCommand]
    private void ShowQuickPrompt()
    {
        if (QuickPromptProject?.IsStandalone == true || (QuickPromptProject is null && Agents.IsStandalone))
            Agents.BeginStandaloneSession();
        else if ((QuickPromptProject?.Path ?? Agents.WorkingDirectory ?? RootFolder) is { } folder)
            Agents.BeginNewSession(folder);
        else
            Agents.BeginStandaloneSession(); // aucun projet ouvert : la conversation n'a pas besoin d'en avoir un
        AgentSessionRequested?.Invoke();
    }

    [RelayCommand]
    private void FocusAgentPrompt()
    {
        IsCodeExpanded = false;
        AgentSessionRequested?.Invoke();
    }

    /// <summary>Clic sur un projet : ouvre son dossier, ou replie/déplie ses sessions s'il est déjà ouvert.</summary>
    [RelayCommand]
    private async Task OpenProject(ProjectItemViewModel? project)
    {
        if (project is null)
            return;
        if (project.IsCurrent || project.IsStandalone)
        {
            project.IsExpanded = !project.IsExpanded;
            return;
        }
        await OpenFolderAsync(project.Path, restoreFiles: false);
    }

    /// <summary>Renomme un projet dans Cubane ; le dossier sur le disque garde son nom.</summary>
    [RelayCommand]
    private async Task RenameProject(ProjectItemViewModel? project)
    {
        if (project is null || project.IsStandalone)
            return;
        var folderName = Cubane.Core.Projects.ProjectEntries.FolderName(project.Path);
        var name = await _dialogs.PromptAsync("Renommer le projet",
            $"Nouveau nom du projet dans Cubane (laisser vide pour reprendre « {folderName} »).\n" +
            $"Le dossier n'est pas renommé sur le disque :\n{project.Path}",
            project.Name, Cubane.Core.Projects.ProjectEntries.ValidateName, Cubane.Core.Projects.ProjectEntries.SuggestedEmojis);
        if (name is null || !Cubane.Core.Projects.ProjectEntries.Rename(Settings, project.Path, name))
            return;
        Agents.NotifyProjectNamesChanged();
        RefreshProjects();
        StatusMessage = $"Projet renommé : {Agents.ProjectDisplayName(project.Path)}";
        SaveSettingsSoon();
    }

    /// <summary>
    /// Supprime un projet de Cubane avec ses conversations, après confirmation. Le dossier et ses fichiers sont conservés ;
    /// s'il est ouvert dans l'éditeur, il est d'abord fermé (les documents modifiés sont proposés à l'enregistrement).
    /// </summary>
    [RelayCommand]
    private async Task DeleteProject(ProjectItemViewModel? project)
    {
        if (project is null || project.IsStandalone)
            return;
        var folder = project.Path;
        var name = project.Name;
        async Task<bool> CloseIfOpen()
        {
            if (!string.Equals(RootFolder, folder, PathComparison))
                return true;
            await CloseFolder();
            return RootFolder is null;
        }
        if (!await Agents.DeleteProjectAsync(folder, CloseIfOpen))
            return;
        Cubane.Core.Projects.ProjectEntries.Forget(Settings, folder);
        if (SectionStore.ForgetProject(ConversationSectionStore.KeyFor(folder, standalone: false)))
            await SaveSectionsAsync();
        RecentFoldersChanged?.Invoke();
        RefreshProjects();
        StatusMessage = $"Projet supprimé de Cubane : {name} (dossier conservé)";
        SaveSettingsSoon();
    }

    /// <summary>
    /// Clic sur une session : l'affiche dans le panneau Agents. Si elle appartient à un autre projet que celui de
    /// l'éditeur, ce projet est d'abord ouvert dans l'éditeur (explorateur, terminal, commandes) ; les documents
    /// modifiés sont proposés à l'enregistrement et une annulation laisse tout en l'état. Une conversation hors projet
    /// ne change pas le dossier de l'éditeur. Un tour en cours dans la session précédente continue (ADR 0003).
    /// </summary>
    [RelayCommand]
    private async Task OpenProjectSession(ProjectSessionItemViewModel? item)
    {
        if (item is null)
            return;
        var id = item.Id;
        if (!IsConversationSelectionMode)
            _conversationSelectionAnchor = id;
        if (!item.Project.IsStandalone && !string.Equals(item.Project.Path, RootFolder, PathComparison)
            && Directory.Exists(item.Project.Path))
        {
            await OpenFolderAsync(item.Project.Path, restoreFiles: false, keepProjectOrder: true);
            if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(item.Project.Path)), RootFolder, PathComparison))
                return; // changement de dossier annulé (documents non enregistrés)
        }
        SideView = AgentsView;
        IsCodePanelVisible = false;
        IsCodeExpanded = false;
        Agents.OpenSession(id);
    }

    /// <summary>Nouvelle session dans le projet indiqué (bouton + d'un projet), sans l'ouvrir dans l'éditeur.</summary>
    [RelayCommand]
    private void NewSessionInProject(ProjectItemViewModel? project)
    {
        if (project is null)
            return;
        project.IsExpanded = true;
        ConversationSearchQuery = string.Empty;
        if (project.IsStandalone)
            Agents.BeginStandaloneSession();
        else
            Agents.BeginNewSession(project.Path);
        AgentSessionRequested?.Invoke();
    }

    [RelayCommand]
    private async Task NewChildSession(ProjectSessionItemViewModel? parent)
    {
        if (parent is null) return;
        parent.IsExpanded = true;
        parent.Project.IsExpanded = true;
        var ancestorId = parent.ParentId;
        while (ancestorId is not null && parent.Project.Sessions.FirstOrDefault(s => s.Id == ancestorId) is { } ancestor)
        {
            ancestor.IsExpanded = true;
            ancestorId = ancestor.ParentId;
        }
        ConversationSearchQuery = string.Empty;
        await Agents.BeginChildSessionAsync(parent.Id);
    }

    // ───────────── Menu contextuel d'une conversation ─────────────

    /// <summary>Copie un texte dans le presse-papiers (fourni par la fenêtre).</summary>
    public Func<string, Task>? CopyToClipboard { get; set; }

    /// <summary>Ouvre un dossier dans le gestionnaire de fichiers du système (fourni par la fenêtre).</summary>
    public Func<string, Task<bool>>? OpenFolderInSystem { get; set; }

    /// <summary>Sous-menu « Dossiers associés » d'une conversation : associer un dossier, séparateur, un « Retirer » par dossier.</summary>
    private List<FolderMenuEntry> BuildFolderMenu(ProjectSessionItemViewModel item)
    {
        var id = item.Id;
        var entries = new List<FolderMenuEntry>
        {
            new("Associer un dossier…", new AsyncRelayCommand(() => Agents.AddFolderToSessionAsync(id)),
                "L'agent pourra accéder à ce dossier en plus de son dossier de travail, à partir du prochain message.", "IconFolderLink"),
        };
        if (item.AssociatedFolders.Count > 0)
            entries.Add(new FolderMenuEntry("-"));
        foreach (var folder in item.AssociatedFolders)
        {
            var path = folder;
            // « _ » marque la touche d'accès d'un menu : doublé pour s'afficher tel quel (mon_dossier).
            entries.Add(new FolderMenuEntry($"Retirer {path.Replace("_", "__")}",new AsyncRelayCommand(() => Agents.RemoveFolderFromSessionAsync(id, path)),
                "Retire ce dossier de la conversation au prochain message. Aucun fichier n'est supprimé.", "IconFolderRemove"));
        }
        return entries;
    }

    /// <summary>Sous-menu « Dossiers du projet » : dossiers transmis à toutes les conversations du projet.</summary>
    private List<FolderMenuEntry> BuildProjectFolderMenu(ProjectItemViewModel project)
    {
        var path = project.Path;
        var entries = new List<FolderMenuEntry>
        {
            new("Associer un dossier…", new AsyncRelayCommand(() => Agents.AddProjectFolderAsync(path)),
                "Toutes les conversations de ce projet, actuelles et futures, pourront accéder à ce dossier, à partir de leur prochain message.", "IconFolderLink"),
        };
        if (project.ProjectFolders.Count > 0)
            entries.Add(new FolderMenuEntry("-"));
        foreach (var folder in project.ProjectFolders)
        {
            var f = folder;
            entries.Add(new FolderMenuEntry($"Retirer {f.Replace("_", "__")}", new AsyncRelayCommand(() => Agents.RemoveProjectFolderAsync(path, f)),
                "Retire ce dossier de toutes les conversations du projet, à partir de leur prochain message. Aucun fichier n'est supprimé.", "IconFolderRemove"));
        }
        return entries;
    }

    [RelayCommand]
    private async Task RenameProjectSession(ProjectSessionItemViewModel? item)
    {
        if (item is not null)
            await Agents.RenameSessionAsync(item.Id);
    }

    [RelayCommand]
    private async Task DeleteProjectSession(ProjectSessionItemViewModel? item)
    {
        if (item is not null)
            await Agents.DeleteSessionAsync(item.Id);
    }

    [RelayCommand]
    private async Task CopySessionId(ProjectSessionItemViewModel? item)
    {
        if (item is null || CopyToClipboard is null)
            return;
        await CopyToClipboard(item.Id);
        StatusMessage = "Identifiant de la conversation copié.";
    }

    [RelayCommand]
    private async Task CopyProviderSessionId(ProjectSessionItemViewModel? item)
    {
        if (item?.ProviderSessionId is not { Length: > 0 } id || CopyToClipboard is null)
            return;
        await CopyToClipboard(id);
        StatusMessage = $"Identifiant de reprise {item.ProviderLabel} copié.";
    }

    [RelayCommand]
    private async Task CopyProjectPath(ProjectItemViewModel? project)
    {
        if (project is null || project.IsStandalone || CopyToClipboard is null)
            return;
        await CopyToClipboard(project.Path);
        StatusMessage = "Chemin du projet copié.";
    }

    [RelayCommand]
    private async Task RevealProjectFolder(ProjectItemViewModel? project)
    {
        if (project is null || project.IsStandalone)
            return;
        if (!Directory.Exists(project.Path))
        {
            await _dialogs.ShowMessageAsync("Dossier du projet", $"Ce dossier n'existe plus :\n\n{project.Path}");
            return;
        }
        if (OpenFolderInSystem is null || !await OpenFolderInSystem(project.Path))
            await _dialogs.ShowMessageAsync("Dossier du projet", $"Impossible d'ouvrir le dossier automatiquement.\n\n{project.Path}");
    }

    [RelayCommand]
    private void NewAgentSession()
    {
        // Dans le projet ouvert ; sans projet, une conversation hors projet (aucun dossier n'est exigé).
        if (RootFolder is { } folder)
            Agents.BeginNewSession(folder);
        else if (Agents.IsStandalone || Agents.WorkingDirectory is null)
            Agents.BeginStandaloneSession();
        else
            Agents.BeginNewSession(Agents.WorkingDirectory);
        AgentSessionRequested?.Invoke();
    }

    /// <summary>Nouvelle conversation qui n'appartient à aucun projet.</summary>
    [RelayCommand]
    private void NewStandaloneConversation()
    {
        ConversationSearchQuery = string.Empty;
        Agents.BeginStandaloneSession();
        AgentSessionRequested?.Invoke();
    }

    /// <summary>Demande à la vue de placer le curseur dans la saisie du panneau Agents.</summary>
    public event Action? AgentSessionRequested;

    /// <summary>Panneau central : fichiers ouverts, aperçu web et panneau du bas.</summary>
    [ObservableProperty] private bool _isCodePanelVisible;

    /// <summary>Affichage > Code en plein espace remplace temporairement la conversation par le code.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCodeSplitVisible))]
    private bool _isCodeExpanded;

    public bool IsCodeSplitVisible => IsCodePanelVisible && !IsCodeExpanded;

    [RelayCommand]
    private void ToggleExpandedCode()
    {
        if (IsCodeExpanded)
            IsCodePanelVisible = false;
        else
        {
            IsCodePanelVisible = true;
            IsCodeExpanded = true;
        }
    }

    [RelayCommand]
    private void ToggleCodePanel()
    {
        if (IsCodeExpanded)
            IsCodeExpanded = false;
        else
            IsCodePanelVisible = !IsCodePanelVisible;
    }

    partial void OnIsCodePanelVisibleChanged(bool value)
    {
        StartDeferredTerminal();
        if (!value)
            IsCodeExpanded = false;
        OnPropertyChanged(nameof(IsCodeSplitVisible));
        Settings.CodePanelVisible = value;
        SaveSettingsSoon();
    }

    partial void OnIsPreviewVisibleChanged(bool value)
    {
        if (value)
        {
            IsToolboxVisible = false;
            IsCodePanelVisible = true;
        }
        OnPropertyChanged(nameof(IsVisualPaneVisible));
    }

    public AppSettings Settings { get; }
    public EditorOptions EditorOptions { get; } = new();
    public TerminalViewModel Terminal { get; } = new();
    public ObservableCollection<FileNodeViewModel> RootNodes { get; } = [];
    [ObservableProperty] private bool _hasAndroidExplorer;
    [ObservableProperty] private int _explorerModeIndex;
    public IReadOnlyList<string> ExplorerModes { get; } = ["Android", "Projet"];
    public bool IsAndroidExplorer => HasAndroidExplorer && ExplorerModeIndex == 0;

    partial void OnExplorerModeIndexChanged(int value) => RebuildExplorer();

    private void RebuildExplorer()
    {
        SelectedNode = null;
        RootNodes.Clear();
        if (RootFolder is null) return;
        var root = IsAndroidExplorer
            ? new FileNodeViewModel(Cubane.Core.Projects.AndroidProjectTree.Root(RootFolder), null, Loading)
            : new FileNodeViewModel(RootFolder, true, null, Loading);
        RootNodes.Add(root);
        root.IsExpanded = true;
    }
    public ObservableCollection<DocumentViewModel> Documents { get; } = [];
    private readonly DeferredObservableCollection<string> _searchResults = [];
    public ObservableCollection<string> SearchResults => _searchResults;

    public string WindowTitle => RootFolder is null ? "Cubane"
        : $"{Services.IncognitoMode.Current.Display(Path.GetFileName(Path.TrimEndingDirectorySeparator(RootFolder)))} — Cubane";

    /// <summary>Mode incognito : noms de projets, sections, conversations et dossiers remplacés par des lettres aléatoires.</summary>
    public bool IsIncognito => Services.IncognitoMode.Current.IsEnabled;

    [RelayCommand]
    private void ToggleIncognito()
    {
        Services.IncognitoMode.Current.IsEnabled = !Services.IncognitoMode.Current.IsEnabled;
        Settings.IncognitoMode = Services.IncognitoMode.Current.IsEnabled;
        SaveSettingsSoon();
    }
    public bool HasFolder => RootFolder is not null;
    public bool HasNoFolder => RootFolder is null;
    public bool HasDocuments => Documents.Count > 0;
    public bool HasNoDocuments => Documents.Count == 0;

    /// <summary>Notifie la vue qu'il faut reconstruire le menu des dossiers récents.</summary>
    public event Action? RecentFoldersChanged;

    // ───────────── Session ─────────────

    /// <summary>Restaure le dossier et les fichiers de la session précédente, ou ouvre l'argument de ligne de commande.</summary>
    public async Task RestoreSessionAsync(string[] args)
    {
        _ = Agents.InitializeAsync();
        RefreshProjects();
        var arg = args.FirstOrDefault(a => !a.StartsWith('-'));
        if (arg is not null)
        {
            var full = Path.GetFullPath(arg);
            if (Directory.Exists(full))
            {
                await OpenFolderAsync(full, restoreFiles: false);
                return;
            }
            if (File.Exists(full))
            {
                await OpenFolderAsync(Path.GetDirectoryName(full)!, restoreFiles: false);
                await OpenFileAsync(full);
                return;
            }
            StatusMessage = $"Chemin introuvable : {arg}";
        }

        if (Settings.LastFolder is { } last && Directory.Exists(last))
        {
            await OpenFolderAsync(last, restoreFiles: true);
        }
        else
        {
            await StartTerminalAsync();
        }
        // Sans fichier ni terminal à montrer, la conversation occupe toute la largeur au démarrage.
        if (Documents.Count == 0 && !IsTerminalVisible)
            IsCodePanelVisible = false;
    }

    /// <param name="keepProjectOrder">Vrai à l'ouverture depuis une conversation : le projet garde sa place dans la liste.</param>
    private async Task OpenFolderAsync(string folder, bool restoreFiles, bool keepProjectOrder = true)
    {
        using var operation = Loading.Begin("Ouverture du dossier…");
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!Directory.Exists(folder))
        {
            await _dialogs.ShowMessageAsync("Dossier introuvable", $"Le dossier « {folder} » n'existe pas ou n'est plus accessible.");
            return;
        }

        var filesToRestore = restoreFiles ? Settings.OpenFiles.ToList() : [];
        var activeToRestore = restoreFiles ? Settings.ActiveFile : null;

        if (!await CloseAllDocumentsAsync())
            return;
        // Plus aucun document ouvert : les serveurs de langage du dossier précédent sont arrêtés.
        await Languages.RestartAsync([]);

        RootFolder = folder;
        // La détection Android parcourt plusieurs niveaux du dossier : l'explorateur s'affiche d'abord en vue Projet
        // et bascule en vue Android à son issue, sans retarder l'ouverture (d'une conversation notamment).
        HasAndroidExplorer = false;
        ExplorerModeIndex = 0;
        RebuildExplorer();
        _ = DetectAndroidExplorerAsync(folder);
        var root = RootNodes[0];
        await root.LoadAsync();
        StartWatching(folder);

        Settings.LastFolder = folder;
        Settings.AddRecentFolder(folder, moveToFront: !keepProjectOrder);
        RecentFoldersChanged?.Invoke();

        foreach (var file in filesToRestore.Where(File.Exists))
            await OpenFileAsync(file, activate: false);
        ActiveDocument = Documents.FirstOrDefault(d => string.Equals(d.FilePath, activeToRestore, PathComparison))
                         ?? Documents.FirstOrDefault();

        if (root.LoadError is not null)
            StatusMessage = $"Lecture du dossier impossible : {root.LoadError}";
        else
            StatusMessage = $"Dossier ouvert : {folder}";

        Agents.SetWorkingDirectory(folder);
        RefreshProjects();
        // Analyse des scripts et commandes reportée tant que la vue Commandes n'est pas affichée (dossiers lourds).
        Commands.SetRoot(folder, load: IsCommandsView);
        await StartTerminalAsync();
        SaveSettingsSoon();
    }

    private async Task DetectAndroidExplorerAsync(string folder)
    {
        bool android;
        try
        {
            android = await Task.Run(() => Cubane.Core.Projects.ProjectCommands.IsAndroid(folder)
                && Cubane.Core.Projects.AndroidProjectTree.Children(Cubane.Core.Projects.AndroidProjectTree.Root(folder))
                    .Any(e => e.Kind == Cubane.Core.Projects.AndroidTreeKind.Module));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            android = false;
        }
        if (!android || HasAndroidExplorer || !string.Equals(RootFolder, folder, PathComparison))
            return;
        HasAndroidExplorer = true;
        if (ExplorerModeIndex == 0)
        {
            RebuildExplorer();
            if (RootNodes.Count > 0)
                await RootNodes[0].LoadAsync();
        }
    }

    private bool _terminalDeferred;
    private bool _terminalStarted;

    private void StartDeferredTerminal()
    {
        if (_terminalDeferred && IsCodePanelVisible && IsTerminalVisible && IsTerminalTab)
            _ = StartTerminalAsync();
    }

    private Task StartTerminalAsync()
    {
        // Une fois lancé, le shell continue de suivre les changements de projet même masqué.
        if (!_terminalStarted && (!IsCodePanelVisible || !IsTerminalVisible || !IsTerminalTab))
        {
            _terminalDeferred = true;
            return Task.CompletedTask;
        }
        _terminalDeferred = false;
        _terminalStarted = true;
        var shell = ShellResolver.Resolve(Settings.TerminalShell, Settings.TerminalArguments);
        return Terminal.StartAsync(shell, RootFolder ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    [RelayCommand]
    private async Task OpenFolder()
    {
        var folder = await _dialogs.PickFolderAsync("Ouvrir un dossier");
        if (folder is not null)
            await OpenFolderAsync(folder, restoreFiles: false);
    }

    [RelayCommand]
    private async Task OpenRecentFolder(string folder)
    {
        if (!Directory.Exists(folder))
        {
            Settings.RecentFolders.Remove(folder);
            RecentFoldersChanged?.Invoke();
            RefreshProjects();
            await _dialogs.ShowMessageAsync("Dossier introuvable", $"« {folder} » n'existe plus ; il a été retiré des dossiers récents.");
            SaveSettingsSoon();
            return;
        }
        await OpenFolderAsync(folder, restoreFiles: false);
    }

    [RelayCommand]
    private async Task CloseFolder()
    {
        if (!await CloseAllDocumentsAsync())
            return;
        // Plus aucun document ouvert : les serveurs de langage du dossier précédent sont arrêtés.
        await Languages.RestartAsync([]);
        StopWatching();
        RootFolder = null;
        HasAndroidExplorer = false;
        SelectedNode = null;
        RootNodes.Clear();
        Settings.LastFolder = null;
        ClearSearch();
        StatusMessage = "Dossier fermé";
        Agents.SetWorkingDirectory(null);
        RefreshProjects();
        Commands.SetRoot(null);
        await StartTerminalAsync();
        SaveSettingsSoon();
    }

    partial void OnRootFolderChanged(string? value)
    {
        ClearSearch();
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(HasFolder));
        OnPropertyChanged(nameof(HasNoFolder));
        _ = UpdateAndroidProjectAsync();
    }

    // ───────────── Documents ─────────────

    [RelayCommand]
    private async Task OpenFiles()
    {
        foreach (var file in await _dialogs.PickFilesAsync("Ouvrir des fichiers"))
            await OpenFileAsync(file);
    }

    public async Task OpenFileAsync(string path, bool activate = true)
    {
        var existing = Documents.FirstOrDefault(d => string.Equals(d.FilePath, path, PathComparison));
        if (existing is not null)
        {
            if (activate)
            {
                ActiveDocument = existing;
                IsCodePanelVisible = true;
            }
            return;
        }

        try
        {
            var doc = await DocumentViewModel.OpenAsync(path, EditorOptions);
            Documents.Add(doc);
            DocumentsChanged();
            if (activate)
            {
                ActiveDocument = doc;
                IsCodePanelVisible = true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Ouverture impossible", $"Impossible d'ouvrir « {path} » :\n{ex.Message}");
        }
    }

    [RelayCommand]
    private void NewUntitled()
    {
        var doc = DocumentViewModel.CreateUntitled(EditorOptions);
        Documents.Add(doc);
        DocumentsChanged();
        ActiveDocument = doc;
        IsCodePanelVisible = true;
    }

    [RelayCommand]
    private Task Save() => ActiveDocument is null ? Task.CompletedTask : SaveDocumentAsync(ActiveDocument, saveAs: false);

    [RelayCommand]
    private Task SaveAs() => ActiveDocument is null ? Task.CompletedTask : SaveDocumentAsync(ActiveDocument, saveAs: true);

    [RelayCommand]
    private async Task SaveAll()
    {
        foreach (var doc in Documents.Where(d => d.IsDirty).ToList())
        {
            if (!await SaveDocumentAsync(doc, saveAs: false))
                return;
        }
    }

    /// <summary>Enregistre un document ; renvoie false si l'utilisateur annule ou en cas d'erreur.</summary>
    public async Task<bool> SaveDocumentAsync(DocumentViewModel doc, bool saveAs)
    {
        if (!doc.IsEditable)
            return true;

        string? target = doc.FilePath;
        if (saveAs || target is null)
        {
            var folder = doc.FilePath is not null ? Path.GetDirectoryName(doc.FilePath) : RootFolder;
            target = await _dialogs.PickSaveFileAsync("Enregistrer sous", doc.FilePath is null ? doc.SuggestedFileName ?? doc.Name : doc.Name, folder);
            if (target is null)
                return false;
        }
        else if (doc.HasChangedOnDisk())
        {
            var choice = await _dialogs.ChooseAsync("Conflit de modification",
                $"« {doc.Name} » a été modifié sur le disque depuis son ouverture.\nVoulez-vous écraser la version du disque avec la vôtre ?",
                "Écraser", "Recharger la version du disque", "Annuler");
            if (choice == 1)
            {
                await doc.ReloadAsync();
                return false;
            }
            if (choice != 0)
                return false;
        }

        try
        {
            await doc.SaveAsync(target);
            StatusMessage = $"Enregistré : {target}";
            RefreshParentOf(target);
            SaveSettingsSoon();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.EncoderFallbackException)
        {
            var hint = ex is System.Text.EncoderFallbackException
                ? "\nCertains caractères ne peuvent pas être représentés dans l'encodage choisi ; changez d'encodage (menu Édition)."
                : string.Empty;
            await _dialogs.ShowMessageAsync("Enregistrement impossible", $"Impossible d'enregistrer « {target} » :\n{ex.Message}{hint}");
            return false;
        }
    }

    [RelayCommand]
    private async Task CloseDocument(DocumentViewModel? doc)
    {
        doc ??= ActiveDocument;
        if (doc is null || !await ConfirmCloseAsync(doc))
            return;
        RemoveDocument(doc);
    }

    [RelayCommand]
    private void CloseActiveDocumentShortcut() => CloseDocumentCommand.Execute(ActiveDocument);

    private void RemoveDocument(DocumentViewModel doc)
    {
        var index = Documents.IndexOf(doc);
        Documents.Remove(doc);
        if (ActiveDocument == doc || ActiveDocument is null)
            ActiveDocument = Documents.Count == 0 ? null : Documents[Math.Clamp(index, 0, Documents.Count - 1)];
        DocumentsChanged();
        // Dernier onglet fermé : la partie code se referme, sauf si le terminal, l'aperçu ou la boîte à outils y restent affichés.
        if (Documents.Count == 0 && !IsTerminalVisible && !IsPreviewVisible && !IsToolboxVisible)
        {
            IsCodeExpanded = false;
            IsCodePanelVisible = false;
        }
    }

    private async Task<bool> ConfirmCloseAsync(DocumentViewModel doc)
    {
        if (!doc.IsDirty)
            return true;
        ActiveDocument = doc;
        var choice = await _dialogs.ChooseAsync("Modifications non enregistrées",
            $"Enregistrer les modifications de « {doc.Name} » ?", "Enregistrer", "Ne pas enregistrer", "Annuler");
        return choice switch
        {
            0 => await SaveDocumentAsync(doc, saveAs: false),
            1 => true,
            _ => false,
        };
    }

    /// <summary>Ferme tous les documents après confirmation ; false si l'utilisateur annule.</summary>
    public async Task<bool> CloseAllDocumentsAsync()
    {
        var dirty = Documents.Where(d => d.IsDirty).ToList();
        if (dirty.Count > 0)
        {
            var names = string.Join("\n", dirty.Select(d => "• " + d.Name));
            var choice = await _dialogs.ChooseAsync("Modifications non enregistrées",
                $"Ces fichiers ont des modifications non enregistrées :\n{names}",
                "Tout enregistrer", "Ne pas enregistrer", "Annuler");
            if (choice == 0)
            {
                foreach (var doc in dirty)
                {
                    if (!await SaveDocumentAsync(doc, saveAs: false))
                        return false;
                }
            }
            else if (choice != 1)
            {
                return false;
            }
        }

        Documents.Clear();
        ActiveDocument = null;
        DocumentsChanged();
        return true;
    }

    private void DocumentsChanged()
    {
        OnPropertyChanged(nameof(HasDocuments));
        OnPropertyChanged(nameof(HasNoDocuments));
        SaveSettingsSoon();
    }

    partial void OnActiveDocumentChanged(DocumentViewModel? value)
    {
        Toolbox.Attach(value);
        SaveSettingsSoon();
        UpdateLanguageStatus();
    }

    [RelayCommand]
    private async Task ReloadFromDisk(DocumentViewModel? doc)
    {
        if (doc is not null)
            await doc.ReloadAsync();
    }

    [RelayCommand]
    private void KeepLocalVersion(DocumentViewModel? doc) => doc?.KeepLocalVersion();

    /// <summary>Vérifie tous les documents (appelé quand la fenêtre reprend le focus).</summary>
    public async Task CheckDocumentsOnDiskAsync()
    {
        foreach (var doc in Documents.ToList())
            await doc.CheckDiskAsync();
    }

    [RelayCommand]
    private void SetLineEnding(string value)
    {
        if (ActiveDocument is null || !Enum.TryParse<LineEnding>(value, out var lineEnding))
            return;
        ActiveDocument.SetLineEnding(lineEnding);
        StatusMessage = $"Fins de ligne : {ActiveDocument.Format.LineEndingDisplayName} (appliquées à l'enregistrement)";
    }

    [RelayCommand]
    private void SetEncoding(string value)
    {
        if (ActiveDocument is null || !Enum.TryParse<TextEncodingKind>(value, out var encoding))
            return;
        ActiveDocument.SetEncoding(encoding);
        StatusMessage = $"Encodage : {ActiveDocument.Format.EncodingDisplayName} (appliqué à l'enregistrement)";
    }

    // ───────────── Explorateur ─────────────

    [RelayCommand]
    private async Task OpenNode(FileNodeViewModel? node)
    {
        if (node is null || node.IsPlaceholder)
            return;
        if (node.IsDirectory)
            node.IsExpanded = !node.IsExpanded;
        else
            await OpenFileAsync(node.Path);
    }

    private string? TargetDirectory(FileNodeViewModel? node)
    {
        node ??= SelectedNode;
        if (node is null || node.IsPlaceholder)
            return RootFolder;
        return node.IsDirectory ? node.Path : Path.GetDirectoryName(node.Path);
    }

    [RelayCommand]
    private async Task NewFile(FileNodeViewModel? node)
    {
        if ((node ?? SelectedNode)?.IsVirtual == true)
        {
            await _dialogs.ShowMessageAsync("Groupe Android", "Sélectionnez un dossier réel ou passez à la vue Projet pour créer un élément.");
            return;
        }
        var directory = TargetDirectory(node);
        if (directory is null)
        {
            NewUntitled();
            return;
        }

        var name = await _dialogs.PromptAsync("Nouveau fichier", $"Nom du fichier dans « {Path.GetFileName(directory)} » :",
            string.Empty, n => FileSystemOperations.ValidateName(n));
        if (name is null)
            return;
        try
        {
            var path = FileSystemOperations.CreateFile(directory, name.Trim());
            RefreshDirectory(directory, expand: true);
            await OpenFileAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await _dialogs.ShowMessageAsync("Création impossible", ex.Message);
        }
    }

    [RelayCommand]
    private async Task NewFolder(FileNodeViewModel? node)
    {
        if ((node ?? SelectedNode)?.IsVirtual == true)
        {
            await _dialogs.ShowMessageAsync("Groupe Android", "Sélectionnez un dossier réel ou passez à la vue Projet pour créer un élément.");
            return;
        }
        var directory = TargetDirectory(node);
        if (directory is null)
            return;
        var name = await _dialogs.PromptAsync("Nouveau dossier", $"Nom du dossier dans « {Path.GetFileName(directory)} » :",
            string.Empty, n => FileSystemOperations.ValidateName(n));
        if (name is null)
            return;
        try
        {
            FileSystemOperations.CreateDirectory(directory, name.Trim());
            RefreshDirectory(directory, expand: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await _dialogs.ShowMessageAsync("Création impossible", ex.Message);
        }
    }

    [RelayCommand]
    private async Task Rename(FileNodeViewModel? node)
    {
        node ??= SelectedNode;
        if (node is null || node.IsPlaceholder || node.Parent is null || !node.CanMutate)
            return;
        var originalName = Path.GetFileName(node.Path);
        var newName = await _dialogs.PromptAsync("Renommer", $"Nouveau nom pour « {node.Name} » :", originalName,
            n => FileSystemOperations.ValidateName(n));
        if (newName is null || newName == originalName)
            return;
        try
        {
            var oldPath = node.Path;
            var newPath = FileSystemOperations.Rename(oldPath, newName.Trim());
            UpdateOpenDocumentPaths(oldPath, newPath);
            RefreshDirectory(node.Parent.Path, expand: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            await _dialogs.ShowMessageAsync("Renommage impossible", ex.Message);
        }
    }

    /// <summary>Déplace un élément vers un autre dossier du projet, saisi relativement à la racine.</summary>
    [RelayCommand]
    private async Task Move(FileNodeViewModel? source)
    {
        source ??= SelectedNode;
        if (source is null || source.IsPlaceholder || source.Parent is null || !source.CanMutate || RootFolder is null)
            return;

        var sourceDirectory = Path.GetDirectoryName(source.Path)!;
        var currentRelative = Path.GetRelativePath(RootFolder, sourceDirectory);
        var input = await _dialogs.PromptAsync("Déplacer",
            $"Dossier de destination pour « {source.Name} », relatif à la racine du projet (« . » pour la racine) :",
            currentRelative == "." ? "." : currentRelative,
            value =>
            {
                var target = Path.GetFullPath(Path.Combine(RootFolder, value.Trim()));
                if (!FileSystemOperations.IsSameOrChild(target, RootFolder))
                    return "La destination doit se trouver dans le dossier du projet.";
                if (!Directory.Exists(target))
                    return "Ce dossier n'existe pas.";
                if (source.IsDirectory && FileSystemOperations.IsSameOrChild(target, source.Path))
                    return "Impossible de déplacer un dossier dans lui-même.";
                return null;
            });
        if (input is null)
            return;

        var targetDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(RootFolder, input.Trim())));
        if (string.Equals(targetDirectory, sourceDirectory, PathComparison))
            return;
        try
        {
            var oldParent = sourceDirectory;
            var destination = Path.Combine(targetDirectory, Path.GetFileName(source.Path));
            FileSystemOperations.Move(source.Path, destination);
            UpdateOpenDocumentPaths(source.Path, destination);
            RefreshDirectory(oldParent, expand: false);
            RefreshDirectory(targetDirectory, expand: true);
            StatusMessage = $"Déplacé vers : {destination}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Déplacement impossible", ex.Message);
        }
    }

    [RelayCommand]
    private async Task Delete(FileNodeViewModel? node)
    {
        node ??= SelectedNode;
        if (node is null || node.IsPlaceholder || node.Parent is null || !node.CanMutate)
            return;

        var what = node.IsDirectory ? $"le dossier « {node.Name} » et tout son contenu" : $"le fichier « {node.Name} »";
        var affected = Documents.Where(d => d.FilePath is not null && FileSystemOperations.IsSameOrChild(d.FilePath, node.Path)).ToList();
        var extra = affected.Any(d => d.IsDirty) ? "\n\nDes fichiers ouverts avec des modifications non enregistrées seront fermés." : string.Empty;
        if (!await _dialogs.ConfirmAsync("Supprimer définitivement",
                $"Supprimer définitivement {what} ?\nCette action est irréversible : les éléments ne passent pas par la corbeille.{extra}",
                "Supprimer", destructive: true))
            return;

        try
        {
            FileSystemOperations.Delete(node.Path);
            foreach (var doc in affected)
                RemoveDocument(doc);
            RefreshDirectory(node.Parent.Path, expand: false);
            StatusMessage = $"Supprimé : {node.Path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Suppression impossible", ex.Message);
        }
    }

    [RelayCommand]
    private void RefreshExplorer()
    {
        foreach (var root in RootNodes)
            root.Refresh();
    }

    private void UpdateOpenDocumentPaths(string oldPath, string newPath)
    {
        foreach (var doc in Documents)
        {
            if (doc.FilePath is null || !FileSystemOperations.IsSameOrChild(doc.FilePath, oldPath))
                continue;
            doc.FilePath = newPath + doc.FilePath[oldPath.Length..];
            doc.KeepLocalVersion();
        }
        SaveSettingsSoon();
    }

    private void RefreshParentOf(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (dir is not null)
            RefreshDirectory(dir, expand: false);
    }

    private void RefreshDirectory(string directory, bool expand)
    {
        if (IsAndroidExplorer)
        {
            RefreshExplorer();
            return;
        }
        var node = RootNodes.Select(r => r.FindLoaded(Path.TrimEndingDirectorySeparator(directory))).FirstOrDefault(n => n is not null);
        if (node is null)
            return;
        if (expand)
            node.IsExpanded = true;
        node.Refresh(recursive: false);
    }

    // ───────────── Surveillance du disque ─────────────

    private int _watchVersion;

    /// <summary>
    /// Surveille le dossier et ses sous-dossiers. L'activation est faite hors du fil d'interface : sous Linux, elle
    /// pose une surveillance par sous-dossier, ce qui peut prendre plusieurs secondes sur un dossier lourd.
    /// </summary>
    private async void StartWatching(string folder)
    {
        StopWatching();
        var version = _watchVersion;
        FileSystemWatcher watcher;
        try
        {
            watcher = await Task.Run(() =>
            {
                var created = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    InternalBufferSize = 64 * 1024,
                };
                created.Created += OnDiskChanged;
                created.Deleted += OnDiskChanged;
                created.Changed += OnDiskChanged;
                created.Renamed += (s, e) =>
                {
                    OnDiskChanged(s, new FileSystemEventArgs(WatcherChangeTypes.Deleted, Path.GetDirectoryName(e.OldFullPath)!, e.OldName));
                    OnDiskChanged(s, e);
                };
                created.Error += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    // Débordement du tampon : on rafraîchit tout ce qui est affiché.
                    RefreshExplorer();
                    _ = CheckDocumentsOnDiskAsync();
                });
                try
                {
                    created.EnableRaisingEvents = true;
                }
                catch
                {
                    created.Dispose();
                    throw;
                }
                return created;
            });
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            if (version == _watchVersion)
                StatusMessage = $"Surveillance du dossier indisponible : {ex.Message}";
            return;
        }
        if (version != _watchVersion)
        {
            watcher.Dispose(); // dossier changé ou fermé entre-temps
            return;
        }
        _watcher = watcher;
    }

    private void StopWatching()
    {
        ++_watchVersion;
        _watcher?.Dispose();
        _watcher = null;
    }

    private void OnDiskChanged(object sender, FileSystemEventArgs e)
    {
        var name = Path.GetFileName(e.FullPath);
        if (name.EndsWith(".cubane-tmp", StringComparison.Ordinal))
            return;
        var parent = Path.GetDirectoryName(e.FullPath);
        lock (_pendingRefresh)
        {
            if (e.ChangeType != WatcherChangeTypes.Changed && parent is not null)
                _pendingRefresh.Add(parent);
            _pendingRefresh.Add("file:" + e.FullPath);
        }
        Dispatcher.UIThread.Post(ScheduleRefresh);
    }

    private void ScheduleRefresh()
    {
        _refreshTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, async (_, _) =>
        {
            _refreshTimer!.Stop();
            string[] items;
            lock (_pendingRefresh)
            {
                items = [.. _pendingRefresh];
                _pendingRefresh.Clear();
            }

            foreach (var dir in items.Where(i => !i.StartsWith("file:", StringComparison.Ordinal)))
                RefreshDirectory(dir, expand: false);

            var files = items.Where(i => i.StartsWith("file:", StringComparison.Ordinal)).Select(i => i[5..]).ToHashSet(StringComparer.Ordinal);
            foreach (var doc in Documents.Where(d => d.FilePath is not null && files.Contains(d.FilePath)).ToList())
                await doc.CheckDiskAsync();
        });
        _refreshTimer.Stop();
        _refreshTimer.Start();
    }

    // ───────────── Recherche de fichiers ─────────────

    partial void OnSearchQueryChanged(string value) => _ = RunSearchAsync(value);

    private async Task RunSearchAsync(string query)
    {
        _searchCts?.Cancel();
        SelectedSearchResult = null;
        if (SearchResults.Count > 0) SearchResults.Clear();
        IsSearchActive = !string.IsNullOrWhiteSpace(query);
        if (!IsSearchActive || RootFolder is null)
            return;

        using var cts = new CancellationTokenSource();
        _searchCts = cts;
        var root = RootFolder;
        try
        {
            await Task.Delay(150, cts.Token);
            var results = await Task.Run(() => FileSearch.FindByName(root, query, 200, cts.Token)
                .Select(path => Path.GetRelativePath(root, path)).ToList(), cts.Token);
            if (cts.IsCancellationRequested || root != RootFolder)
                return;
            using (_searchResults.DeferChanges())
                foreach (var result in results)
                    _searchResults.Add(result);
            SelectedSearchResult = SearchResults.FirstOrDefault();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_searchCts == cts) _searchCts = null;
        }
    }

    [RelayCommand]
    private async Task OpenSearchResult(string? relative)
    {
        relative ??= SelectedSearchResult;
        if (relative is null || RootFolder is null)
            return;
        await OpenFileAsync(Path.Combine(RootFolder, relative));
    }

    [RelayCommand]
    private void ClearSearch() => SearchQuery = string.Empty;

    // ───────────── Affichage ─────────────

    [RelayCommand]
    private void ToggleTerminal() => IsTerminalVisible = !IsTerminalVisible;

    partial void OnIsTerminalVisibleChanged(bool value)
    {
        StartDeferredTerminal();
        if (value)
            IsCodePanelVisible = true;
        Settings.TerminalVisible = value;
        SaveSettingsSoon();
    }

    [RelayCommand]
    private void ToggleWordWrap() => EditorOptions.WordWrap = !EditorOptions.WordWrap;

    [RelayCommand]
    private void ToggleLineNumbers() => EditorOptions.ShowLineNumbers = !EditorOptions.ShowLineNumbers;

    [RelayCommand]
    private void ZoomIn() => EditorOptions.FontSize = Math.Min(EditorOptions.MaxFontSize, EditorOptions.FontSize + 1);

    [RelayCommand]
    private void ZoomOut() => EditorOptions.FontSize = Math.Max(EditorOptions.MinFontSize, EditorOptions.FontSize - 1);

    [RelayCommand]
    private void ZoomReset() => EditorOptions.FontSize = 14;

    [RelayCommand]
    private void SetTheme(string theme)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        HolidayTheme.Select(Settings, theme, today);
        RefreshTheme(today);
        SaveSettingsSoon();
    }

    public void RefreshTheme(DateOnly today)
    {
        HolidayThemeName = HolidayTheme.DisplayName(today);
        var effective = HolidayTheme.Resolve(Settings, today);
        if (Theme == effective) return;
        Theme = App.ApplyTheme(effective);
        // Certaines icônes de fichiers ont une variante pour les thèmes clairs.
        foreach (var document in Documents)
            document.NotifyIconThemeChanged();
        foreach (var node in RootNodes)
            node.NotifyIconThemeChanged();
        // Les résultats de recherche sont de simples chemins : on les remplace pour recalculer leur icône.
        var selected = SelectedSearchResult;
        for (var i = 0; i < SearchResults.Count; i++)
            SearchResults[i] = SearchResults[i];
        SelectedSearchResult = selected;
    }

    [RelayCommand]
    private Task About() => _dialogs.ShowMessageAsync("À propos de Cubane",
        $"Cubane IDE {Cubane.Core.Versioning.ReleaseVersion.Current}\n\n" +
        "Crée par Adrien FIGUERES\n\n" +
        "Environnement de développement libre d'accès pour Windows et Linux.\n" +
        $"Préférences : {_store.FilePath}\n" +
        $"Runtime : {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription} — " +
        $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription}");

    // ───────────── Persistance ─────────────

    private DispatcherTimer? _saveTimer;

    /// <summary>Enregistre les préférences peu après le dernier changement, pour regrouper les écritures.</summary>
    public void SaveSettingsSoon()
    {
        _saveTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) =>
        {
            _saveTimer!.Stop();
            _ = PersistSettingsAsync();
        });
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private bool _exiting;

    /// <summary>Fige la liste des onglets à rouvrir : les fermetures liées à la sortie ne doivent pas la modifier.</summary>
    public void BeginExit()
    {
        CaptureSettings();
        _exiting = true;
    }

    public void CancelExit()
    {
        _exiting = false;
        // Refuser de quitter, c'est aussi remettre la mise à jour à plus tard.
        PendingUpdate = null;
    }

    private void CaptureSettings()
    {
        Settings.EditorFontSize = EditorOptions.FontSize;
        Settings.WordWrap = EditorOptions.WordWrap;
        Settings.ShowLineNumbers = EditorOptions.ShowLineNumbers;
        if (_exiting)
            return;
        Settings.OpenFiles = Documents.Where(d => d.FilePath is not null).Select(d => d.FilePath!).ToList();
        Settings.ActiveFile = ActiveDocument?.FilePath;
    }

    private async Task PersistSettingsAsync()
    {
        CaptureSettings();
        try
        {
            await _store.SaveAsync(Settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusMessage = $"Préférences non enregistrées : {ex.Message}";
        }
    }

    /// <summary>Enregistrement synchrone à la fermeture de la fenêtre.</summary>
    public void SaveSettingsNow()
    {
        _saveTimer?.Stop();
        CaptureSettings();
        try
        {
            _store.Save(Settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"Préférences non enregistrées : {ex}");
        }
    }

    public Cubane.App.Services.AgentCliUpdateService CliUpdates { get; }

    public async Task ShutdownAsync()
    {
        CliUpdates.Dispose();
        StopUpdateChecks();
        Agents.StopRemote();
        Agents.CancelAll();
        Commands.StopAllOnExit();
        StopWatching();
        await Terminal.DisposeAsync();
        await Languages.DisposeAsync();
    }
}
