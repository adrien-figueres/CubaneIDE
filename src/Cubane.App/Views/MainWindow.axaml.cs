using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cubane.App.ViewModels;
using Cubane.Core.Settings;

namespace Cubane.App.Views;

public partial class MainWindow : Window
{
    private bool _closeConfirmed;
    private readonly DispatcherTimer _themeTimer = new();
    private MainWindowViewModel? _vm;
    private DeveloperToolsWindow? _developerTools;
    private Services.ConversationAttentionService? _attention;
    private Button? _readingNotice;
    private Vector _conversationScrollOffset;
    private bool _restoringConversationScroll;
    private int _conversationScrollVersion;
    private void CaptureConversationScroll()
    {
        if (!_restoringConversationScroll) _conversationScrollOffset = ConversationsScroll.Offset;
        _restoringConversationScroll = true;
        _conversationScrollVersion++;
    }
    private void RestoreConversationScroll()
    {
        var version = _conversationScrollVersion;
        Dispatcher.UIThread.Post(() =>
        {
            if (version != _conversationScrollVersion) return;
            ConversationsScroll.Offset = _conversationScrollOffset;
            _restoringConversationScroll = false;
        }, DispatcherPriority.Loaded);
    }
    public void OpenAgentFiles()
    {
        if (_vm is not null)
            new AgentConfigurationWindow(_vm.Agents.CurrentSession?.Record.WorkingDirectory ?? _vm.RootFolder, writeGuard: GuardAgentFile) { WindowState = WindowState.Maximized }.Show(this);
    }
    private void OnWorkspaceCodeClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        bool visible = EditorGrid.IsVisible;
        _vm.SideView = MainWindowViewModel.AgentsView;
        if (visible) _vm.ToggleCodePanelCommand.Execute(null);
        else _vm.IsCodePanelVisible = true;
    }

    private void OnWorkspaceTerminalClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        if (EditorGrid.IsVisible && _vm.IsTerminalVisible && _vm.IsTerminalTab)
        {
            _vm.IsTerminalVisible = false;
            return;
        }
        _vm.SideView = MainWindowViewModel.AgentsView;
        _vm.IsCodePanelVisible = true;
        _vm.ShowBottomTabCommand.Execute(MainWindowViewModel.TerminalTab);
    }

    private void UpdateWorkspaceButtons()
    {
        ThreadWorkspaceButton.Classes.Set("active", RightPanel.IsVisible && AgentPanel.IsVisible);
        CodeWorkspaceButton.Classes.Set("active", EditorGrid.IsVisible);
        TerminalWorkspaceButton.Classes.Set("active", EditorGrid.IsVisible && _vm is { IsTerminalVisible: true, IsTerminalTab: true });
    }

    private void OnThreadClick(object? sender, RoutedEventArgs e) => ShowConversation();

    private void ShowConversation()
    {
        if (_vm is null) return;
        _vm.SideView = MainWindowViewModel.AgentsView;
        _vm.IsCodePanelVisible = false;
        _vm.IsCodeExpanded = false;
        SelectRightTab(false);
        _ = _attention?.RefreshAsync();
    }

    private void OnAgentFilesClick(object? sender, RoutedEventArgs e) => OpenAgentFiles();
    private async void OnReminderSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (_attention is null) return;
        var result = await DialogWindow.ShowAsync(this, "Rappels des réponses", "Intervalle en minutes (60 = 1 heure, 0 = désactivé ; maximum 10 080). Les rappels apparaissent dans Cubane tant qu’une réponse n’a pas été ouverte.",
            ["Enregistrer", "Annuler"], 0, input: _attention.ReminderMinutes.ToString(),
            validate: text => int.TryParse(text, out var value) && value >= 0 && value <= 10080 ? null : "Saisissez un nombre de minutes entre 0 et 10 080.");
        if (result.Index == 0 && int.TryParse(result.Input, out var minutes)) await _attention.SetReminderMinutesAsync(minutes);
    }
    private void OnUsageClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null) return;
        var usage = _vm.Usage;
        var view = new UsageView { DataContext = usage };
        var layout = new Grid { RowDefinitions = new("Auto,*") };
        layout.Children.Add(new CubaneTitleBar());
        Grid.SetRow(view, 1); layout.Children.Add(view);
        var window = new Window { Title = "Consommation des agents", Width = 480, Height = 600, Content = layout, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        view.SessionChosen += () => { window.Close(); ShowConversation(); };
        window.Opened += (_, _) => usage.OpenView();
        window.Closed += (_, _) => usage.CloseView();
        window.Show(this);
    }

    public MainWindow()
    {
        InitializeComponent();
        _themeTimer.Tick += (_, _) => RefreshCalendarTheme();
        Opened += (_, _) => RefreshCalendarTheme();
        Closed += (_, _) => _themeTimer.Stop();
        _scheduleTimer.Tick += async (_, _) => await CheckSchedulesAsync();
        Opened += async (_, _) => await CheckSchedulesAsync();
        SizeChanged += (_, e) => { Classes.Set("compact", e.NewSize.Width < 980); Classes.Set("narrow", e.NewSize.Width < 780); };
        MainGrid.SizeChanged += (_, _) => UpdatePanelConstraints();
        CenterGrid.SizeChanged += (_, _) => UpdatePreviewConstraints();
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        ConversationsSidebar.AddHandler(KeyDownEvent, OnConversationSelectionKeyDown, RoutingStrategies.Tunnel);
        ConversationsScroll.AddHandler(PointerPressedEvent, OnConversationPointerPressed, RoutingStrategies.Tunnel);
        Closed += (_, _) => _attention?.Dispose();
        Closed += (_, _) => ApplyPendingUpdate();
        Activated += async (_, _) =>
        {
            RefreshCalendarTheme();
            if (_vm is not null)
                await _vm.CheckDocumentsOnDiskAsync();
            _ = _attention?.RefreshAsync();
        };
    }

    private void RefreshCalendarTheme()
    {
        _themeTimer.Stop();
        var now = DateTime.Now;
        _vm?.RefreshTheme(DateOnly.FromDateTime(now));
        _themeTimer.Interval = now.Date.AddDays(1) - now;
        _themeTimer.Start();
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.RecentFoldersChanged -= BuildRecentMenu;
            _vm.ProjectsRebuilding -= CaptureConversationScroll;
            _vm.ProjectsRebuilt -= RestoreConversationScroll;
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.AgentActivityRequested -= ShowAgentActivity;
            _vm.RecapRequested -= ShowRecap;
            _vm.UpdateRequested -= ShowUpdate;
        }
        _attention?.Dispose();
        BottomEditors.Children.Clear();
        _terminalView = null;
        _outputView = null;
        ReadingNoticeHost.Children.Clear();
        _vm = Vm;
        if (_vm is null)
            return;

        _vm.RecentFoldersChanged += BuildRecentMenu;
        _vm.ProjectsRebuilding += CaptureConversationScroll;
        _vm.ProjectsRebuilt += RestoreConversationScroll;
        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.AgentActivityRequested += ShowAgentActivity;
        _vm.RecapRequested += ShowRecap;
        _vm.UpdateRequested += ShowUpdate;
        _attention = new Services.ConversationAttentionService(_vm);
        _attention.IsConversationVisible = () => IsActive && AgentPanel.IsVisible && RightPanel.IsVisible && _vm.IsAgentsView;
        _readingNotice = new Button { IsVisible = false, Margin = new Thickness(0, 0, 12, 0) };
        _readingNotice.Click += (_, _) => ShowAgentActivity();
        ReadingNoticeHost.Children.Add(_readingNotice);
        _attention.Changed += (count, due, error) =>
        {
            var unread = count == 1 ? "1 réponse à lire" : $"{count} réponses à lire";
            _readingNotice.Content = due ? $"{unread} · {_attention.LastReminder?.ToLocalTime():HH:mm}" : unread;
            _readingNotice.IsVisible = count > 0;
            if (error is not null) _vm.StatusMessage = error;
        };
        _ = _attention.RefreshAsync();

        AgentPanel.DocumentsRequested += () => { ShowConversation(); SelectRightTab(true); };
        GeneratedDocumentsPanel.BackRequested += () => SelectRightTab(false);
        GeneratedDocumentsPanel.CountChanged += AgentPanel.SetDocumentCount;
        BuildRecentMenu();
        RestorePlacement(_vm.Settings.Window);
        UpdateTerminalRow();
        UpdateAgentColumn();
        UpdateSideColumn();
        _vm.AgentSessionRequested += () =>
        {
            ShowConversation();
            SelectRightTab(false);
            AgentPanel.FocusPrompt();
        };
        _vm.CopyToClipboard = async text =>
        {
            if (Clipboard is { } clipboard)
                await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text);
        };
        _vm.OpenFolderInSystem = async path => await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path));
        _vm.PreviewFocusRequested += () => Dispatcher.UIThread.Post(() => PreviewPanel.FocusAddress(), DispatcherPriority.Input);
        PreviewPanel.CloseRequested += () => _vm.IsPreviewVisible = false;
        ToolboxPanel.CloseRequested += () => _vm.IsToolboxVisible = false;
        _previewWidth = Math.Clamp(_vm.Settings.PreviewWidth, 240, 2000);
        UpdatePreviewColumn();
    }

    private void ShowAgentActivity()
    {
        if (_vm is null) return;
        _vm.SideView = MainWindowViewModel.AgentsView;
        foreach (var project in _vm.Projects.Where(p => p.Sessions.Any(s => s.IsUnread)))
        {
            project.IsExpanded = true;
            foreach (var section in project.Sections) section.IsCollapsed = false;
        }
        ConversationSearch.Focus();
    }

    /// <summary>Le panneau de droite montre la conversation ou, à la demande, les documents de la conversation.</summary>
    private void SelectRightTab(bool documents)
    {
        AgentPanel.IsVisible = !documents;
        GeneratedDocumentsPanel.IsVisible = documents;
        AgentPanel.SetAmbientVisible(!documents && RightPanel.IsVisible && _vm?.IsAgentsView == true);
        UpdateWorkspaceButtons();
        if (documents) _ = GeneratedDocumentsPanel.RefreshAsync();
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.IsCodePanelVisible) or nameof(MainWindowViewModel.IsCodeExpanded) or nameof(MainWindowViewModel.SideView))
            UpdateAgentColumn();
        if (e.PropertyName == nameof(MainWindowViewModel.SideView))
            UpdateOffice();
        if (e.PropertyName == nameof(MainWindowViewModel.ActiveDocument) && _vm?.ActiveDocument is not null)
        {
            _vm.SideView = MainWindowViewModel.AgentsView;
            UpdateAgentColumn();
        }
        if (e.PropertyName == nameof(MainWindowViewModel.IsSidePanelVisible))
            UpdateSideColumn();
        if (e.PropertyName == nameof(MainWindowViewModel.IsVisualPaneVisible))
            UpdatePreviewColumn();
        if (e.PropertyName is nameof(MainWindowViewModel.BottomTab) or nameof(MainWindowViewModel.IsTerminalVisible))
        {
            if (e.PropertyName == nameof(MainWindowViewModel.IsTerminalVisible)) UpdateTerminalRow();
            EnsureBottomView();
            UpdateWorkspaceButtons();
            if (_vm!.IsTerminalVisible && _vm.IsTerminalTab)
                _terminalView?.FocusInput();
        }
    }

    // La scène 3D occupe la carte graphique : elle est créée à l'ouverture du bureau et libérée à sa fermeture.
    private void UpdateOffice()
    {
        var shown = _vm?.IsOfficeView == true;
        if (shown && OfficeHost.Child is null) OfficeHost.Child = new Office.OfficeView { DataContext = _vm!.Office };
        else if (!shown) OfficeHost.Child = null;
    }

    private TerminalView? _terminalView;
    private OutputView? _outputView;

    // Les deux éditeurs de sortie AvaloniaEdit ne sont utiles qu'au premier affichage.
    private void EnsureBottomView()
    {
        if (_vm is not { IsTerminalVisible: true } || !EditorGrid.IsVisible) return;
        if (_vm.IsTerminalTab && _terminalView is null)
        {
            _terminalView = new TerminalView { DataContext = _vm.Terminal };
            BottomEditors.Children.Add(_terminalView);
        }
        if (_vm.IsOutputTab && _outputView is null)
        {
            _outputView = new OutputView { DataContext = _vm.Commands };
            BottomEditors.Children.Add(_outputView);
        }
        if (_terminalView is not null) _terminalView.IsVisible = _vm.IsTerminalTab;
        if (_outputView is not null) _outputView.IsVisible = _vm.IsOutputTab;
        BottomEditors.IsVisible = !_vm.IsProblemsTab;
    }

    // ───────────── Disposition de la fenêtre ─────────────

    // Colonnes de MainGrid : réserve sans rail, conversations, séparateur, fil, séparateur, code.
    private const int SideColumn = 1;
    private const int AgentColumn = 3;
    private const int CodeColumn = 5;

    private double _terminalHeight = 220;
    private double _agentPanelWidth = 420;
    private double _sidePanelWidth = 300;
    private bool _wasCodeExpanded;
    private bool _wasCodeVisible;

    private void UpdatePanelConstraints()
    {
        var width = MainGrid.Bounds.Width;
        if (width <= 0)
            return;
        var side = MainGrid.ColumnDefinitions[SideColumn];
        side.MaxWidth = Math.Max(220, width * 0.28);
        var sideWidth = _vm?.IsSidePanelVisible == true ? Math.Min(side.Width.Value, side.MaxWidth) : 0;
        var available = Math.Max(0, width - sideWidth - 8);
        // Le code garde au moins 60 % de l'espace de travail en vue partagée.
        MainGrid.ColumnDefinitions[AgentColumn].MaxWidth = _vm?.IsCodeSplitVisible == true && _vm.IsAgentsView ? available * 0.4 : double.PositiveInfinity;
    }

    private void UpdateSideColumn()
    {
        var column = MainGrid.ColumnDefinitions[SideColumn];
        if (_vm?.IsSidePanelVisible == true)
        {
            column.Width = new GridLength(Math.Max(220, _sidePanelWidth));
        }
        else
        {
            if (column.Width.Value > 0)
                _sidePanelWidth = column.Width.Value;
            column.Width = new GridLength(0);
        }
        UpdatePanelConstraints();
    }

    // Colonnes de CenterGrid : documents, séparateur, aperçu web.
    private double _previewWidth = 480;

    /// <summary>
    /// L'aperçu web ne prend jamais tout le panneau de code : les onglets des fichiers ouverts (et leur « ✕ »)
    /// gardent une largeur utilisable, et ses propres boutons restent dans la zone visible.
    /// </summary>
    private void UpdatePreviewConstraints()
    {
        var width = CenterGrid.Bounds.Width;
        if (width <= 0)
            return;
        var documents = Math.Min(220, width * 0.4);
        CenterGrid.ColumnDefinitions[2].MaxWidth = Math.Max(0, width - 4 - documents);
    }

    private void UpdatePreviewColumn()
    {
        var column = CenterGrid.ColumnDefinitions[2];
        if (_vm?.IsVisualPaneVisible == true)
        {
            column.Width = new GridLength(Math.Max(240, _previewWidth));
        }
        else
        {
            if (column.Width.Value > 0)
                _previewWidth = column.Width.Value;
            column.Width = new GridLength(0);
        }
    }

    private void OnProblemActivated(object? sender, TappedEventArgs e) => OpenSelectedProblem();

    private void OnProblemsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OpenSelectedProblem();
            e.Handled = true;
        }
    }

    private void OpenSelectedProblem()
    {
        if (ProblemsList.SelectedItem is Services.ProblemItemViewModel problem)
        {
            _vm?.OpenProblemCommand.Execute(problem);
            FocusActiveEditor();
        }
    }

    private void UpdateAgentColumn()
    {
        var conversation = MainGrid.ColumnDefinitions[AgentColumn];
        if (_wasCodeVisible && !_wasCodeExpanded && conversation.Width.IsAbsolute && conversation.Width.Value > 0)
            _agentPanelWidth = conversation.Width.Value;
        var expanded = _vm?.IsCodeExpanded == true;
        var visible = _vm?.IsCodePanelVisible == true;
        var auxiliary = _vm?.IsAgentsView == false;
        var split = visible && !expanded && !auxiliary;
        RightPanel.IsVisible = !expanded && !auxiliary;
        EditorGrid.IsVisible = visible && !auxiliary;
        EnsureBottomView();
        Grid.SetColumn(RightPanel, AgentColumn);
        Grid.SetColumnSpan(RightPanel, split ? 1 : 3);
        Grid.SetColumn(EditorGrid, split ? CodeColumn : AgentColumn);
        Grid.SetColumnSpan(EditorGrid, split ? 1 : 3);
        conversation.Width = split ? new GridLength(Math.Max(240, _agentPanelWidth)) : new GridLength(1, GridUnitType.Star);
        MainGrid.ColumnDefinitions[4].Width = new GridLength(split ? 4 : 0);
        MainGrid.ColumnDefinitions[CodeColumn].Width = split ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        UpdateWorkspaceButtons();
        _wasCodeExpanded = expanded;
        _wasCodeVisible = visible;
        AgentPanel.SetAmbientVisible(RightPanel.IsVisible && AgentPanel.IsVisible && !auxiliary);
        UpdatePanelConstraints();
    }

    private void UpdateTerminalRow()
    {
        var row = EditorGrid.RowDefinitions[2];
        if (_vm?.IsTerminalVisible == true)
        {
            row.Height = new GridLength(Math.Max(80, _terminalHeight));
        }
        else
        {
            if (row.Height.Value > 0)
                _terminalHeight = row.Height.Value;
            row.Height = new GridLength(0);
        }
    }

    private void RestorePlacement(WindowPlacement? placement)
    {
        if (placement is null)
            return;
        Width = Math.Max(MinWidth, placement.Width);
        Height = Math.Max(MinHeight, placement.Height);
        if (placement.X is { } x && placement.Y is { } y)
        {
            var position = new PixelPoint(x, y);
            // On ne restaure la position que si elle est visible sur un écran actuel.
            if (Screens.All.Any(s => s.WorkingArea.Contains(position + new PixelPoint(40, 40))))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = position;
            }
        }
        if (placement.Maximized)
            WindowState = WindowState.Maximized;
        _sidePanelWidth = Math.Clamp(placement.ExplorerWidth, 220, 800);
        _terminalHeight = Math.Clamp(placement.TerminalHeight, 80, 1200);
        _agentPanelWidth = Math.Clamp(placement.AgentPanelWidth, 240, 1200);
    }

    private WindowPlacement CapturePlacement()
    {
        var terminalRow = EditorGrid.RowDefinitions[2].Height.Value;
        var maximized = WindowState == WindowState.Maximized;
        var previous = _vm?.Settings.Window;
        return new WindowPlacement
        {
            // En plein écran, on garde la taille « normale » précédente.
            Width = maximized && previous is not null ? previous.Width : Bounds.Width,
            Height = maximized && previous is not null ? previous.Height : Bounds.Height,
            X = maximized ? previous?.X : Position.X,
            Y = maximized ? previous?.Y : Position.Y,
            Maximized = maximized,
            ExplorerWidth = MainGrid.ColumnDefinitions[SideColumn].ActualWidth > 0 ? MainGrid.ColumnDefinitions[SideColumn].ActualWidth : _sidePanelWidth,
            TerminalHeight = terminalRow > 0 ? terminalRow : _terminalHeight,
            AgentPanelWidth = _vm?.IsCodeSplitVisible == true && MainGrid.ColumnDefinitions[AgentColumn].ActualWidth > 0
                ? MainGrid.ColumnDefinitions[AgentColumn].ActualWidth : _agentPanelWidth,
            CodePanelWidth = previous?.CodePanelWidth ?? 640,
        };
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || _vm is null)
            return;

        e.Cancel = true;
        // Mémorise la session (onglets ouverts) avant que la confirmation ne ferme les onglets.
        _vm.Settings.Window = CapturePlacement();
        var previewColumn = CenterGrid.ColumnDefinitions[2].ActualWidth;
        _vm.Settings.PreviewWidth = previewColumn > 0 ? previewColumn : _previewWidth;
        _vm.BeginExit();

        if (_vm.Documents.Any(d => d.IsDirty) && !await _vm.CloseAllDocumentsAsync())
        {
            _vm.CancelExit();
            return;
        }

        if (_vm.Agents.HasRunning && !await new Services.DialogService(this).ConfirmAsync("Agents en cours",
                $"{_vm.Agents.RunningText}. Quitter Cubane arrêtera leur tour en cours (l'historique déjà reçu est conservé).",
                "Arrêter et quitter", destructive: true))
        {
            _vm.CancelExit();
            return;
        }

        if (_scheduler?.HasRunning == true && !await new Services.DialogService(this).ConfirmAsync("Tâches Claude en cours",
                "Quitter Cubane interrompra les tâches planifiées en cours.", "Arrêter et quitter", destructive: true))
        {
            _vm.CancelExit();
            return;
        }
        _scheduleTimer.Stop();
        if (_scheduler != null) await _scheduler.DisposeAsync();
        if (_cloud != null) await _cloud.DisposeAsync();
        _vm.SaveSettingsNow();
        await _vm.ShutdownAsync();
        _closeConfirmed = true;
        Close();
    }

    // ───────────── Menus ─────────────

    private void BuildRecentMenu()
    {
        if (_vm is null)
            return;
        Image FolderIcon()
        {
            var image = new Image { Classes = { "menuRelief" } };
            image[!Image.SourceProperty] = this.GetResourceObservable("ReliefFolder").ToBinding();
            return image;
        }
        var items = _vm.Settings.RecentFolders
            .Select(folder => new MenuItem
            {
                Header = folder.Replace("_", "__"),
                Command = _vm.OpenRecentFolderCommand,
                CommandParameter = folder,
                Icon = FolderIcon(),
            })
            .Cast<object>()
            .ToList();
        if (items.Count == 0)
            items.Add(new MenuItem { Header = "(aucun)", IsEnabled = false });
        RecentMenu.ItemsSource = items;
    }

    private void OnQuitClick(object? sender, RoutedEventArgs e) => Close();

    private void OnFindClick(object? sender, RoutedEventArgs e) => ActiveEditor()?.OpenSearch(replace: false);

    private void OnReplaceClick(object? sender, RoutedEventArgs e) => ActiveEditor()?.OpenSearch(replace: true);

    private void OnQuickOpenClick(object? sender, RoutedEventArgs e) => FocusQuickOpen();

    private void OnCompletionClick(object? sender, RoutedEventArgs e) => ActiveEditor()?.TriggerCompletion();

    private void OnGoToDefinitionClick(object? sender, RoutedEventArgs e) => ActiveEditor()?.GoToDefinition();

    private void OnFormatDocumentClick(object? sender, RoutedEventArgs e) => ActiveEditor()?.FormatDocument();
    private void OnReferencesClick(object? sender, RoutedEventArgs e) => ActiveEditor()?.FindReferences();
    private void OnSymbolsClick(object? sender, RoutedEventArgs e) => ActiveEditor()?.FindSymbols();
    private void OnRenameSymbolClick(object? sender, RoutedEventArgs e) => ActiveEditor()?.RenameSymbol();
    private void OnCodeActionsClick(object? sender, RoutedEventArgs e) => ActiveEditor()?.CorrectCode();
    private void OnProjectSearchClick(object? sender, RoutedEventArgs e) => OpenDeveloperTools(0);
    private void OnGitClick(object? sender, RoutedEventArgs e) => OpenDeveloperTools(1);
    private DeveloperToolsWindow? OpenDeveloperTools(int tab)
    {
        if (_vm?.RootFolder is not { } root) { if (_vm is not null) _vm.StatusMessage = "Ouvrez un dossier de projet pour utiliser ces outils."; return null; }
        if (_developerTools is not null && _developerTools.ProjectRoot != root) { _vm.StatusMessage = "Fermez les outils du projet précédent avant d’en ouvrir un autre."; _developerTools.Activate(); return null; }
        if (_developerTools is not null) { _developerTools.SelectTab(tab); return _developerTools; }
        _developerTools = new DeveloperToolsWindow(_vm, root, tab);
        _developerTools.Closed += (_, _) => _developerTools = null; _developerTools.Show(this); return _developerTools;
    }
    /// <summary>Récapitulatif des développements (jour ou semaine), dans une fenêtre non modale.</summary>
    private void ShowRecap(MainWindowViewModel.RecapRequest request)
    {
        RecapWindow? window = null;
        window = new RecapWindow(request.Scope, request.Build,
            async text =>
            {
                if (window?.Clipboard is { } clipboard)
                    await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text);
            },
            request.Save) { WindowState = WindowState.Maximized };
        window.Show(this);
    }

    private void OnAgentSettingsClick(object? sender, RoutedEventArgs e) => _ = OpenAgentSettingsAsync();

    /// <summary>Ouvre « Paramètres des agents » ; après enregistrement, le panneau Agents relit les réglages.</summary>
    public async Task OpenAgentSettingsAsync()
    {
        if (_vm is null)
            return;
        if (await AgentSettingsWindow.ShowAsync(this, _vm.Settings, _vm.SaveSettingsNow, _vm.Agents.RunningSessionTitles,
                _vm.Agents.CurrentSession?.Record.WorkingDirectory ?? _vm.RootFolder,
                _vm.Agents.SelectedProvider?.Provider.Id, GuardAgentFile))
        {
            await _vm.Agents.ReloadSettingsAsync();
            _vm.RefreshProjects(); // couleurs des pastilles d'agent sous les conversations
        }
    }

    private string? GuardAgentFile(Cubane.Core.Agents.Configuration.AgentConfigurationFile definition, string path)
    {
        if (_vm is null) return "La fenêtre principale n’est plus disponible.";
        if (_scheduler?.HasRunning == true && definition.ProviderId == "claude-code")
            return "Attendez la fin des tâches Claude en cours avant de modifier cette configuration.";
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (_vm.Documents.Any(d => d.IsDirty && string.Equals(d.FilePath, path, comparison)))
            return "Ce fichier a des modifications non enregistrées dans l’éditeur. Enregistrez-les ou fermez son onglet avant de continuer.";
        if (definition.Scope == Cubane.Core.Agents.Configuration.AgentFileScope.User)
        {
            if (_vm.Agents.RunningSessionTitles(definition.ProviderId).Count > 0)
                return "Un agent de ce fournisseur est en cours. Attendez la fin de son tour avant de modifier sa configuration utilisateur.";
        }
        else if (_vm.Agents.Activity.Overlapping(System.IO.Path.GetDirectoryName(path)!).Count > 0)
            return "Un agent travaille dans ce dossier. Attendez la fin de son tour avant de modifier ses instructions ou sa configuration.";
        return null;
    }

    private async void OnClaudeProjectDirectoryClick(object? sender, RoutedEventArgs e)
    {
        if (_vm is null || sender is not Control { DataContext: ProjectItemViewModel { IsProject: true } project }) return;
        try { await new ClaudeProjectDirectoryWindow(project.Path, GuardAgentFile).ShowDialog(this); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { await new Cubane.App.Services.DialogService(this).ShowMessageAsync("Dossier .claude indisponible", ex.Message); }
    }

    private EditorView? ActiveEditor() => DocumentTabs.GetVisualDescendants().OfType<EditorView>().FirstOrDefault();

    private void FocusQuickOpen()
    {
        if (_vm?.HasFolder != true)
            return;
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)) { OpenDeveloperTools(0); e.Handled = true; return; }
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (ctrl && e.Key == Key.P)
        {
            FocusQuickOpen();
            e.Handled = true;
        }
    }

    // ───────────── Recherche de fichiers ─────────────

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null)
            return;
        switch (e.Key)
        {
            case Key.Escape:
                _vm.ClearSearchCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Enter:
                _ = OpenSelectedSearchResultAsync();
                e.Handled = true;
                break;
            case Key.Down when _vm.SearchResults.Count > 0:
                SearchList.Focus();
                SearchList.SelectedIndex = Math.Min(SearchList.SelectedIndex + 1, _vm.SearchResults.Count - 1);
                e.Handled = true;
                break;
        }
    }

    private void OnSearchListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _ = OpenSelectedSearchResultAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _vm?.ClearSearchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnSearchResultActivated(object? sender, TappedEventArgs e) => _ = OpenSelectedSearchResultAsync();

    /// <summary>Ouvre le résultat choisi, referme la recherche et donne le focus à l'éditeur.</summary>
    private async Task OpenSelectedSearchResultAsync()
    {
        if (_vm is null || _vm.SelectedSearchResult is null)
            return;
        await _vm.OpenSearchResultCommand.ExecuteAsync(null);
        _vm.ClearSearchCommand.Execute(null);
        _vm.SideView = MainWindowViewModel.AgentsView;
        FocusActiveEditor();
    }

    private void FocusActiveEditor() =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => ActiveEditor()?.FocusEditor(), Avalonia.Threading.DispatcherPriority.Loaded);

    // ───────────── Explorateur ─────────────

    private void OnTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_vm?.SelectedNode is { IsDirectory: false } node)
            _vm.OpenNodeCommand.Execute(node);
    }

    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm?.SelectedNode is not { } node)
            return;
        switch (e.Key)
        {
            case Key.Enter:
                _vm.OpenNodeCommand.Execute(node);
                if (!node.IsDirectory)
                    FocusActiveEditor();
                e.Handled = true;
                break;
            case Key.F2:
                _vm.RenameCommand.Execute(node);
                e.Handled = true;
                break;
            case Key.Delete:
                _vm.DeleteCommand.Execute(node);
                e.Handled = true;
                break;
        }
    }

    // ───────────── Conversations (vue Projets et sessions) ─────────────

    private static Control? ConversationSelectionTarget(object? source) =>
        (source as Visual)?.GetSelfAndVisualAncestors().OfType<Control>()
            .FirstOrDefault(c => c.DataContext is ProjectSessionItemViewModel &&
                (c is Button && c.Classes.Contains("conversationlink") || c is CheckBox));

    private void OnConversationPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm is null || e.KeyModifiers != KeyModifiers.Shift ||
            e.GetCurrentPoint(ConversationsScroll).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            ConversationSelectionTarget(e.Source) is not { DataContext: ProjectSessionItemViewModel item } target)
            return;
        target.Focus();
        _vm.SelectConversationRange(item);
        e.Handled = true;
    }

    private void OnConversationSelectionKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null)
            return;
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Shift &&
            ConversationSelectionTarget(e.Source)?.DataContext is ProjectSessionItemViewModel item)
        {
            _vm.SelectConversationRange(item);
            e.Handled = true;
        }
        else if (_vm.IsConversationSelectionMode && e.KeyModifiers == KeyModifiers.None)
        {
            if (e.Key == Key.Escape)
            {
                _vm.CancelConversationSelectionCommand.Execute(null);
                ConversationSearch.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Delete && e.Source is Visual source &&
                     source.GetSelfAndVisualAncestors().OfType<Control>().Any(c => c is Button or CheckBox &&
                         c.DataContext is ProjectItemViewModel or ProjectSessionItemViewModel))
            {
                if (_vm.DeleteSelectedConversationsCommand.CanExecute(null))
                    _vm.DeleteSelectedConversationsCommand.Execute(null);
                e.Handled = true;
            }
        }
    }

    /// <summary>F2 et Suppr sur une conversation ayant le focus, comme dans son menu contextuel.</summary>
    private void OnConversationKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null || sender is not Control { DataContext: ProjectSessionItemViewModel item } || e.KeyModifiers != KeyModifiers.None)
            return;
        switch (e.Key)
        {
            case Key.F2:
                _vm.RenameProjectSessionCommand.Execute(item);
                e.Handled = true;
                break;
            case Key.Delete:
                _vm.DeleteProjectSessionCommand.Execute(item);
                e.Handled = true;
                break;
        }
    }

    // ───────────── Onglets ─────────────

    private void OnTabPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        // Clic du milieu : fermer l'onglet.
        if (e.InitialPressMouseButton == MouseButton.Middle && sender is Control { DataContext: DocumentViewModel doc })
        {
            _vm?.CloseDocumentCommand.Execute(doc);
            e.Handled = true;
        }
    }
}
