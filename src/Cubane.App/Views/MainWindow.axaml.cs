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
    private MainWindowViewModel? _vm;
    private DeveloperToolsWindow? _developerTools;

    public MainWindow()
    {
        InitializeComponent();
        MainGrid.SizeChanged += (_, _) => UpdatePanelConstraints();
        CenterGrid.SizeChanged += (_, _) => UpdatePreviewConstraints();
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        Activated += async (_, _) =>
        {
            if (_vm is not null)
                await _vm.CheckDocumentsOnDiskAsync();
        };
    }

    private MainWindowViewModel? Vm => DataContext as MainWindowViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.RecentFoldersChanged -= BuildRecentMenu;
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.AgentActivityRequested -= ShowAgentActivity;
            _vm.RecapRequested -= ShowRecap;
        }
        _vm = Vm;
        if (_vm is null)
            return;

        _vm.RecentFoldersChanged += BuildRecentMenu;
        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.AgentActivityRequested += ShowAgentActivity;
        _vm.RecapRequested += ShowRecap;
        var activityView = new AgentActivityView { DataContext = _vm.Agents };
        var activityFlyout = new Flyout
        {
            Content = activityView,
            Placement = PlacementMode.RightEdgeAlignedTop,
        };
        ActivityNotification.Flyout = activityFlyout;

        // Jauge de consommation : détail dans un panneau déroulant, recalculé à l'ouverture.
        var usageView = new UsageView { DataContext = _vm.Usage };
        var usageFlyout = new Flyout { Content = usageView, Placement = PlacementMode.RightEdgeAlignedTop };
        usageFlyout.Opened += (_, _) => _vm?.Usage.Refresh();
        usageView.SessionChosen += () => usageFlyout.Hide();
        UsageGauge.Flyout = usageFlyout;
        activityView.SessionSelected += session =>
        {
            activityFlyout.Hide();
            _vm?.Agents.OpenWorkSessionCommand.Execute(session);
        };
        BuildRecentMenu();
        RestorePlacement(_vm.Settings.Window);
        UpdateTerminalRow();
        UpdateAgentColumn();
        UpdateSideColumn();
        _vm.AgentSessionRequested += () =>
        {
            _vm.IsCodeExpanded = false;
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

    private void ShowAgentActivity() => ActivityNotification.Flyout?.ShowAt(ActivityNotification);

    private void OnConversationTab(object? sender, RoutedEventArgs e) => SelectRightTab(false);
    private void OnDocumentsTab(object? sender, RoutedEventArgs e) => SelectRightTab(true);

    private void SelectRightTab(bool documents)
    {
        AgentPanel.IsVisible = !documents;
        GeneratedDocumentsPanel.IsVisible = documents;
        ConversationTab.Classes.Set("active", !documents);
        GeneratedDocumentsTab.Classes.Set("active", documents);
        if (documents) _ = GeneratedDocumentsPanel.RefreshAsync();
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.IsCodePanelVisible) or nameof(MainWindowViewModel.IsCodeExpanded))
            UpdateAgentColumn();
        if (e.PropertyName == nameof(MainWindowViewModel.IsSidePanelVisible))
            UpdateSideColumn();
        if (e.PropertyName == nameof(MainWindowViewModel.IsVisualPaneVisible))
            UpdatePreviewColumn();
        if (e.PropertyName == nameof(MainWindowViewModel.BottomTab) && _vm!.IsTerminalTab)
            TerminalPanel.FocusInput();
        if (e.PropertyName == nameof(MainWindowViewModel.IsTerminalVisible))
        {
            UpdateTerminalRow();
            if (_vm!.IsTerminalVisible && _vm.IsTerminalTab)
                TerminalPanel.FocusInput();
        }
    }

    // ───────────── Disposition de la fenêtre ─────────────

    // Colonnes de MainGrid : barre d'activité, panneau latéral, séparateur, code, séparateur, conversation.
    private const int SideColumn = 1;
    private const int AgentColumn = 5;

    private double _terminalHeight = 220;
    private double _agentPanelWidth = 420;
    private double _sidePanelWidth = 260;
    private bool _wasCodeExpanded;
    private bool _wasCodeVisible;

    private void UpdatePanelConstraints()
    {
        var width = MainGrid.Bounds.Width;
        if (width <= 0)
            return;
        var side = MainGrid.ColumnDefinitions[SideColumn];
        side.MaxWidth = Math.Max(160, width * 0.25);
        var sideWidth = _vm?.IsSidePanelVisible == true ? Math.Min(side.Width.Value, side.MaxWidth) : 0;
        var available = Math.Max(0, width - 48 - sideWidth - 8);
        // Le code garde au moins 60 % de l'espace de travail en vue partagée.
        MainGrid.ColumnDefinitions[AgentColumn].MaxWidth = available * 0.4;
    }

    private void UpdateSideColumn()
    {
        var column = MainGrid.ColumnDefinitions[SideColumn];
        if (_vm?.IsSidePanelVisible == true)
        {
            column.Width = new GridLength(Math.Max(160, _sidePanelWidth));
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
        var column = MainGrid.ColumnDefinitions[AgentColumn];
        if (_wasCodeVisible && !_wasCodeExpanded && column.Width.IsAbsolute && column.Width.Value > 0)
            _agentPanelWidth = column.Width.Value;
        var expanded = _vm?.IsCodeExpanded == true;
        var visible = _vm?.IsCodePanelVisible == true;
        RightPanel.IsVisible = !expanded;
        Grid.SetColumn(RightPanel, visible ? AgentColumn : 3);
        Grid.SetColumnSpan(RightPanel, visible ? 1 : 3);
        MainGrid.ColumnDefinitions[3].Width = new GridLength(1, GridUnitType.Star);
        MainGrid.ColumnDefinitions[4].Width = new GridLength(visible && !expanded ? 4 : 0);
        column.Width = !visible || expanded ? new GridLength(0)
            : new GridLength(Math.Max(240, _agentPanelWidth));
        _wasCodeExpanded = expanded;
        _wasCodeVisible = visible;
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
        _sidePanelWidth = Math.Clamp(placement.ExplorerWidth, 160, 800);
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

        var emulators = _vm.Devices.LaunchedStillRunning();
        var stopEmulators = false;
        if (emulators.Count > 0)
        {
            var names = string.Join(", ", emulators.Select(n => n.Replace('_', ' ')));
            var choice = await new Services.DialogService(this).ChooseAsync("Émulateurs en cours",
                (emulators.Count == 1 ? $"L'émulateur « {names} », lancé depuis Cubane, tourne encore." : $"Ces émulateurs lancés depuis Cubane tournent encore : {names}.")
                + (emulators.Count == 1 ? "\nVoulez-vous l'arrêter en quittant Cubane ?" : "\nVoulez-vous les arrêter en quittant Cubane ?"),
                emulators.Count == 1 ? "Arrêter l'émulateur" : "Arrêter les émulateurs", "Les laisser ouverts", "Annuler");
            if (choice is not (0 or 1))
            {
                _vm.CancelExit();
                return;
            }
            stopEmulators = choice == 0;
        }

        _vm.SaveSettingsNow();
        if (stopEmulators)
            await _vm.Devices.StopLaunchedAsync();
        await _vm.ShutdownAsync();
        _closeConfirmed = true;
        Close();
    }

    // ───────────── Menus ─────────────

    private void BuildRecentMenu()
    {
        if (_vm is null)
            return;
        var folderIcon = this.TryFindResource("IconFolder", out var icon) ? icon as Avalonia.Media.Geometry : null;
        var items = _vm.Settings.RecentFolders
            .Select(folder => new MenuItem
            {
                Header = folder.Replace("_", "__"),
                Command = _vm.OpenRecentFolderCommand,
                CommandParameter = folder,
                Icon = folderIcon is null ? null : new Avalonia.Controls.Shapes.Path { Data = folderIcon, Classes = { "icon", "small" } },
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
    private void OnDebugClick(object? sender, RoutedEventArgs e) => OpenDeveloperTools(2);
    private void OnStartDebugClick(object? sender, RoutedEventArgs e) => _ = DeveloperKeyAsync("start");
    private DeveloperToolsWindow? OpenDeveloperTools(int tab)
    {
        if (_vm?.RootFolder is not { } root) { if (_vm is not null) _vm.StatusMessage = "Ouvrez un dossier de projet pour utiliser ces outils."; return null; }
        if (_developerTools is not null && _developerTools.ProjectRoot != root) { _vm.StatusMessage = "Fermez les outils du projet précédent avant d’en ouvrir un autre."; _developerTools.Activate(); return null; }
        if (_developerTools is not null) { _developerTools.SelectTab(tab); return _developerTools; }
        _developerTools = new DeveloperToolsWindow(_vm, root, tab);
        _developerTools.Closed += (_, _) => _developerTools = null; _developerTools.Show(this); return _developerTools;
    }
    private async Task DeveloperKeyAsync(string action)
    {
        var tools = OpenDeveloperTools(2); if (tools is null) return;
        try
        {
            if (action == "breakpoint") await tools.ToggleBreakpointAsync();
            else if (action == "start") await tools.StartOrContinueAsync();
            else if (action == "stop") await tools.StopDebugAsync();
            else await tools.ExecuteDebugAsync(action);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or TimeoutException)
        { if (_vm is not null) _vm.StatusMessage = "Débogage : " + ex.Message; }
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
            request.Save);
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
            await _vm.Agents.ReloadSettingsAsync();
    }

    private string? GuardAgentFile(Cubane.Core.Agents.Configuration.AgentConfigurationFile definition, string path)
    {
        if (_vm is null) return "La fenêtre principale n’est plus disponible.";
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
        var debugAction = e.Key switch
        {
            Key.F5 when e.KeyModifiers == KeyModifiers.Shift => "stop",
            Key.F5 when e.KeyModifiers == KeyModifiers.None => "start",
            Key.F9 when e.KeyModifiers == KeyModifiers.None => "breakpoint",
            Key.F10 when e.KeyModifiers == KeyModifiers.None => "next",
            Key.F11 when e.KeyModifiers == KeyModifiers.Shift => "stepOut",
            Key.F11 when e.KeyModifiers == KeyModifiers.None => "stepIn",
            _ => null,
        };
        if (debugAction is not null) { _ = DeveloperKeyAsync(debugAction); e.Handled = true; return; }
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
