using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Cubane.App.ViewModels;
using Cubane.Core.Agents;
using Cubane.Core.Files;
using Cubane.Core.Versioning;
using Cubane.Core.Debugging;

namespace Cubane.App.Views;

public sealed class DeveloperToolsWindow : Window
{
    private readonly MainWindowViewModel _vm;
    private readonly string _root;
    private readonly TabControl _tabs = new();
    private readonly TextBox _query = new() { PlaceholderText = "Texte à rechercher dans le projet", Name = "ProjectTextQuery" };
    private readonly CheckBox _case = new() { Content = "Respecter la casse" };
    private readonly ListBox _hits = new() { Name = "ProjectTextHits" };
    private readonly TextBlock _searchStatus = Label();
    private CancellationTokenSource? _search;
    private readonly GitRepository _git = new();
    private GitState? _gitState;
    private bool _gitBusy;
    private readonly ListBox _gitFiles = new() { Name = "GitFiles" };
    private readonly ComboBox _branches = new() { MinWidth = 160, Name = "GitBranches" };
    private readonly CheckBox _cached = new() { Content = "Comparer l’index (préparé pour le commit)" };
    private readonly TextBox _commit = new() { PlaceholderText = "Message du commit", Name = "GitCommitMessage" };
    private readonly TextBlock _gitStatus = Label();
    private readonly CodeDiffView _diff = new();
    private readonly ComboBox _configs = new() { MinWidth = 220, Name = "DebugConfigurations" };
    private readonly List<DebugBreakpoint> _points = [];
    private readonly ListBox _breakpoints = new() { Name = "DebugBreakpoints" };
    private readonly ComboBox _threads = new() { MinWidth = 180, Name = "DebugThreads" };
    private readonly ListBox _frames = new() { Name = "DebugFrames" };
    private readonly ComboBox _scopes = new() { MinWidth = 180, Name = "DebugScopes" };
    private readonly ListBox _variables = new() { Name = "DebugVariables" };
    private readonly AvaloniaEdit.TextEditor _console = Editor();
    private readonly TextBlock _debugStatus = Label();
    private readonly TextBlock _debugConfigInfo = Label();
    private DebugSession? _debug;
    private CancellationTokenSource? _debugStart;
    private bool _loadingDebug, _closing;
    private int _pauseVersion;
    public string ProjectRoot => _root;

    public DeveloperToolsWindow(MainWindowViewModel vm, string root, int tab = 0)
    {
        _vm = vm; _root = root; Title = "Outils du développeur — Cubane";
        Width = 1080; Height = 820; MinWidth = 640; MinHeight = 600; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Bind(BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));
        if (vm.Settings.DebugBreakpoints.TryGetValue(root, out var saved)) _points.AddRange(saved.Select(p => p with { Verified = false, Id = null, Message = null }));
        _tabs.Items.Add(new TabItem { Header = "Recherche dans le projet", Content = SearchPanel() });
        _tabs.Items.Add(new TabItem { Header = "Git", Content = GitPanel() });
        _tabs.Items.Add(new TabItem { Header = "Débogage", Content = DebugPanel() }); _tabs.SelectedIndex = tab;
        var body = new Grid { Margin = new Thickness(14), RowDefinitions = new RowDefinitions("Auto,*") };
        body.Children.Add(new TextBlock { Text = root, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 8) });
        Grid.SetRow(_tabs, 1); body.Children.Add(_tabs);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { new CubaneTitleBar() } }; Grid.SetRow(body, 1); layout.Children.Add(body); Content = layout;
        Opened += async (_, _) => { LoadDebug(); RefreshPoints(); await RefreshGitAsync(); };
        vm.Documents.CollectionChanged += OnDocumentsChanged;
        Closing += async (_, e) =>
        {
            if (_closing || _debug is null && _debugStart is null) return;
            e.Cancel = true; _closing = true; _debugStart?.Cancel(); await StopDebugAsync(); Close();
        };
        Closed += (_, _) => { _search?.Cancel(); _debugStart?.Cancel(); vm.Documents.CollectionChanged -= OnDocumentsChanged; ClearDebugLocation(); };
        KeyDown += async (_, e) =>
        {
            var action = e.Key switch
            {
                Avalonia.Input.Key.F5 when e.KeyModifiers == Avalonia.Input.KeyModifiers.Shift => "stop",
                Avalonia.Input.Key.F5 => "start", Avalonia.Input.Key.F9 => "point", Avalonia.Input.Key.F10 => "next",
                Avalonia.Input.Key.F11 when e.KeyModifiers == Avalonia.Input.KeyModifiers.Shift => "stepOut", Avalonia.Input.Key.F11 => "stepIn", _ => null,
            };
            if (action is null) return; e.Handled = true;
            await SafeDebugAsync(() => action == "start" ? StartOrContinueAsync() : action == "stop" ? StopDebugAsync() : action == "point" ? ToggleBreakpointAsync() : ExecuteDebugAsync(action));
        };
    }
    public void SelectTab(int tab) { _tabs.SelectedIndex = tab; Activate(); }
    private static TextBlock Label() => new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private static AvaloniaEdit.TextEditor Editor()
    {
        var editor = new AvaloniaEdit.TextEditor { IsReadOnly = true, FontSize = 12, ShowLineNumbers = true, FontFamily = new FontFamily("Cascadia Code, Consolas, DejaVu Sans Mono, monospace") };
        editor.Bind(BackgroundProperty, editor.GetResourceObservable("CubaneEditorBrush")); editor.Bind(ForegroundProperty, editor.GetResourceObservable("CubaneTextBrush")); return editor;
    }
    private static WrapPanel Row(params Control[] controls)
    { var row = new WrapPanel(); foreach (var control in controls) { control.Margin = new Thickness(0, 3, 8, 3); row.Children.Add(control); } return row; }
    private static Button Button(string text, Func<Task> action, TextBlock status, string? name = null)
    {
        var button = new Button { Content = text, Name = name };
        button.Click += async (_, _) => { try { await action(); } catch (Exception ex) when (Handled(ex)) { status.Text = "Action impossible : " + ex.Message; } };
        return button;
    }
    private static bool Handled(Exception ex) => ex is IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception or TimeoutException;
    private static Grid Rows(string definitions, params Control[] children)
    { var grid = new Grid { RowDefinitions = new RowDefinitions(definitions) }; for (var i = 0; i < children.Length; i++) { Grid.SetRow(children[i], i); grid.Children.Add(children[i]); } return grid; }

    private Control SearchPanel()
    {
        _hits.ItemTemplate = new FuncDataTemplate<TextSearchHit>((hit, _) => new TextBlock { Text = hit is null ? "" : $"{Path.GetRelativePath(_root, hit.Path)}:{hit.Line}:{hit.Column} · {hit.Preview}", TextWrapping = TextWrapping.Wrap });
        var search = Button("Rechercher", SearchAsync, _searchStatus, "SearchProjectText");
        _query.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; try { await SearchAsync(); } catch (Exception ex) when (Handled(ex)) { _searchStatus.Text = ex.Message; } } };
        _hits.DoubleTapped += async (_, _) => await OpenHitAsync();
        _hits.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; await OpenHitAsync(); } };
        return Rows("Auto,Auto,*,Auto", _query, Row(search, _case, Button("Ouvrir le résultat", OpenHitAsync, _searchStatus)), _hits, _searchStatus);
    }
    private async Task SearchAsync()
    {
        _search?.Cancel(); _search?.Dispose(); _search = new(); var token = _search.Token;
        _searchStatus.Text = "Recherche en cours…";
        var result = await ProjectTextSearch.SearchAsync(_root, _query.Text ?? "", _case.IsChecked == true, token);
        if (token.IsCancellationRequested) return;
        _hits.ItemsSource = result.Hits;
        _searchStatus.Text = $"{result.Hits.Count} résultat(s), {result.ScannedFiles} fichier(s) parcouru(s)." + (result.Partial ? " Recherche partielle (limite ou fichier inaccessible)." : "") + " Texte littéral sur disque, fichiers jusqu’à 512 Kio ; dossiers générés exclus.";
    }
    private Task OpenHitAsync() => _hits.SelectedItem is TextSearchHit hit ? _vm.GoToAsync(hit.Path, hit.Line, hit.Column) : Task.CompletedTask;

    private Control GitPanel()
    {
        _gitFiles.SelectionChanged += async (_, _) => await ShowDiffAsync();
        _cached.IsCheckedChanged += async (_, _) => await ShowDiffAsync();
        var top = Row(Button("Actualiser", RefreshGitAsync, _gitStatus, "RefreshGit"), _branches,
            Button("Changer de branche…", () => SwitchBranchAsync(false), _gitStatus), Button("Créer une branche…", () => SwitchBranchAsync(true), _gitStatus));
        var actions = Row(Button("Préparer le fichier", () => StageAsync(true), _gitStatus, "StageGitFile"), Button("Retirer de l’index", () => StageAsync(false), _gitStatus, "UnstageGitFile"),
            Button("Ouvrir le fichier / résoudre", async () => { if (_gitState is { } state && _gitFiles.SelectedItem is GitFile file) await _vm.OpenFileAsync(Path.GetFullPath(file.Path, state.Root)); }, _gitStatus), _cached);
        var commit = Row(_commit, Button("Créer le commit local", CommitAsync, _gitStatus, "CommitGit")); _commit.MinWidth = 260;
        return Rows("Auto,150,Auto,*,Auto,Auto", top, _gitFiles, actions, _diff, commit, _gitStatus);
    }
    public async Task RefreshGitAsync()
    {
        try
        {
            _gitState = await _git.StatusAsync(_root); _gitFiles.ItemsSource = _gitState.Files;
            _branches.ItemsSource = _gitState.Branches; _branches.SelectedItem = _gitState.Branch;
            _gitStatus.Text = $"Dépôt : {_gitState.Root}\nBranche : {_gitState.Branch} · {_gitState.Files.Count} changement(s), {_gitState.Files.Count(f => f.Staged)} fichier(s) dans l’index, {_gitState.Files.Count(f => f.Conflict)} conflit(s).";
        }
        catch (Exception ex) when (Handled(ex)) { _gitState = null; _gitFiles.ItemsSource = null; _diff.SetPatch(""); _gitStatus.Text = ex.Message; }
    }
    private async Task ShowDiffAsync()
    {
        if (_gitState is not { } state || _gitFiles.SelectedItem is not GitFile file) { _diff.SetPatch(""); return; }
        var cached = _cached.IsChecked == true;
        try { var diff = await _git.DiffAsync(state, file, cached); if (ReferenceEquals(_gitFiles.SelectedItem, file) && cached == (_cached.IsChecked == true)) _diff.SetPatch(SecretRedactor.RedactCode(diff)); }
        catch (Exception ex) when (Handled(ex)) { _gitStatus.Text = ex.Message; }
    }
    private string? WriteGuard(string? root = null)
    {
        if (_vm.Agents.Activity.Overlapping(root ?? _root).Count > 0) return "Un agent travaille dans ce dossier. Attendez la fin de son tour.";
        return null;
    }
    private async Task StageAsync(bool stage)
    {
        if (_gitBusy || _gitState is not { } state || _gitFiles.SelectedItem is not GitFile file) return;
        if (WriteGuard(state.Root) is { } warning) throw new IOException(warning);
        var path = Path.GetFullPath(file.Path, state.Root);
        if (stage && _vm.Documents.Any(d => d.IsDirty && SamePath(d.FilePath, path))) throw new IOException("Enregistrez ce fichier avant de préparer sa version disque.");
        _gitBusy = true; try { await _git.StageAsync(state, file, stage); await RefreshGitAsync(); } finally { _gitBusy = false; }
    }
    private async Task CommitAsync()
    {
        if (_gitBusy || _gitState is not { } state) return;
        if (WriteGuard(state.Root) is { } warning) throw new IOException(warning);
        _gitBusy = true;
        try { await _git.CommitAsync(state, _commit.Text ?? ""); _commit.Text = ""; await RefreshGitAsync(); }
        finally { _gitBusy = false; }
    }
    private async Task SwitchBranchAsync(bool create)
    {
        if (_gitBusy || _gitState is not { } state) return;
        if (WriteGuard(state.Root) is { } warning) throw new IOException(warning);
        if (_vm.Documents.Any(d => d.IsDirty && d.FilePath is { } path && FileSystemOperations.IsSameOrChild(path, state.Root))) throw new IOException("Enregistrez ou fermez vos tampons modifiés avant de changer de branche.");
        string? branch = _branches.SelectedItem as string;
        if (create)
        {
            var answer = await DialogWindow.ShowAsync(this, "Créer une branche", "Nom de la nouvelle branche :", ["Créer", "Annuler"], 0, input: "");
            if (answer.Index != 0) return; branch = answer.Input;
        }
        if (branch is null) return;
        if ((await DialogWindow.ShowAsync(this, "Changer de branche", $"Passer à « {branch} » dans {state.Root} ? Les fichiers suivis peuvent être modifiés par Git. Aucun forçage ne sera utilisé.", ["Changer de branche", "Annuler"], 1)).Index != 0) return;
        if (WriteGuard(state.Root) is { } changed) throw new IOException(changed);
        _gitBusy = true; try { await _git.SwitchAsync(state, branch, create); await _vm.CheckDocumentsOnDiskAsync(); await RefreshGitAsync(); } finally { _gitBusy = false; }
    }

    private Control DebugPanel()
    {
        _configs.ItemTemplate = new FuncDataTemplate<DebugConfiguration>((config, _) => new TextBlock { Text = config?.Name ?? "" });
        _configs.SelectionChanged += (_, _) =>
        {
            var text = _configs.SelectedItem is DebugConfiguration config ? $"Adaptateur : {config.Adapter} {string.Join(' ', config.Arguments)}\n{config.Request} : {DebugConfigurations.Expand(config.Configuration, _root).ToJsonString()}" : "";
            _debugConfigInfo.Text = SecretRedactor.Redact(text.Length > 1200 ? text[..1200] + "… (consultez Configuration pour le détail)" : text);
        };
        _frames.ItemTemplate = new FuncDataTemplate<DebugFrame>((frame, _) => new TextBlock
        {
            Text = frame is null ? "" : $"{frame.Name} · {(frame.Path is null ? "source non locale" : Path.GetRelativePath(_root, frame.Path))}:{frame.Line}", TextWrapping = TextWrapping.Wrap,
        });
        _breakpoints.ItemTemplate = new FuncDataTemplate<DebugBreakpoint>((point, _) => new TextBlock
        {
            Text = point is null ? "" : $"{(point.Verified ? "● Vérifié" : "○ Non vérifié")} · {Path.GetRelativePath(_root, point.Path)}:{point.Line} {point.Message}", TextWrapping = TextWrapping.Wrap,
        });
        _breakpoints.DoubleTapped += async (_, _) => await SafeDebugAsync(async () => { if (_breakpoints.SelectedItem is DebugBreakpoint point) await _vm.GoToAsync(point.Path, point.Line, 1); });
        _variables.ItemTemplate = new FuncDataTemplate<DebugVariable>((variable, _) => new TextBlock
        { Text = variable is null ? "" : $"{variable.Name} = {(variable.Value.Length > 500 ? variable.Value[..500] + "…" : variable.Value)} · {variable.Type}{(variable.Reference > 0 ? " ›" : "")}", TextWrapping = TextWrapping.Wrap });
        var setup = Row(_configs, Button("Actualiser", () => { LoadDebug(); return Task.CompletedTask; }, _debugStatus),
            Button("Configuration…", async () => { DebugConfigurations.CreateTemplate(_root); await _vm.OpenFileAsync(DebugConfigurations.PathOf(_root)); }, _debugStatus, "OpenDebugConfiguration"));
        var controls = Row(Button("Démarrer (F5)", StartDebugAsync, _debugStatus, "StartDebug"), Button("Continuer", () => ExecuteDebugAsync("continue"), _debugStatus),
            Button("Pause", () => ExecuteDebugAsync("pause"), _debugStatus), Button("Pas suivant (F10)", () => ExecuteDebugAsync("next"), _debugStatus),
            Button("Entrer (F11)", () => ExecuteDebugAsync("stepIn"), _debugStatus), Button("Sortir", () => ExecuteDebugAsync("stepOut"), _debugStatus), Button("Arrêter", StopDebugAsync, _debugStatus, "StopDebug"));
        var points = Rows("Auto,100", Row(Button("Point d’arrêt à la ligne active (F9)", ToggleBreakpointAsync, _debugStatus, "ToggleBreakpoint"),
            Button("Retirer le point sélectionné", RemoveBreakpointAsync, _debugStatus)), _breakpoints);
        var left = Rows("Auto,*", _threads, _frames);
        var right = Rows("Auto,*", Row(_scopes, Button("Revenir à la portée", LoadVariablesAsync, _debugStatus)), _variables);
        var inspection = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") }; inspection.Children.Add(left); Grid.SetColumn(right, 1); inspection.Children.Add(right);
        var outputTabs = new TabControl { Items = { new TabItem { Header = "Pile et variables", Content = inspection }, new TabItem { Header = "Console", Content = _console } } };
        _threads.SelectionChanged += async (_, _) => { if (!_loadingDebug) await SafeDebugAsync(LoadFramesAsync); };
        _frames.SelectionChanged += async (_, _) => await SafeDebugAsync(LoadScopesAsync);
        _scopes.SelectionChanged += async (_, _) => await SafeDebugAsync(LoadVariablesAsync);
        _variables.DoubleTapped += async (_, _) => await SafeDebugAsync(DrillVariableAsync);
        _frames.DoubleTapped += async (_, _) => await SafeDebugAsync(OpenFrameAsync);
        return Rows("Auto,Auto,Auto,Auto,*,Auto", setup, _debugConfigInfo, controls, points, outputTabs, _debugStatus);
    }
    private void LoadDebug()
    {
        try
        {
            var configs = DebugConfigurations.Load(_root); _configs.ItemsSource = configs; _configs.SelectedIndex = configs.Count > 0 ? 0 : -1;
            _debugStatus.Text = configs.Count == 0 ? "Adaptateur DAP stdio requis. Créez puis renseignez .cubane/debug.json dans Cubane. Aucun adaptateur n’est installé automatiquement." : "Configuration prête ; compilez votre programme si nécessaire avant Démarrer. Aucune compilation implicite. Les arguments dépendent de l’adaptateur installé.";
        }
        catch (Exception ex) when (Handled(ex)) { _configs.ItemsSource = null; _debugStatus.Text = ex.Message; }
    }
    public async Task ToggleBreakpointAsync()
    {
        if (_vm.ActiveDocument is not { FilePath: { } path } doc || !FileSystemOperations.IsSameOrChild(path, _root)) throw new IOException("Placez le curseur dans un fichier de ce projet.");
        var line = doc.CaretLine;
        var found = _points.FindIndex(p => SamePath(p.Path, path) && p.Line == line);
        if (found >= 0) _points.RemoveAt(found); else _points.Add(new(path, line));
        RefreshPoints(); await SendPointsAsync(path);
    }
    private async Task RemoveBreakpointAsync()
    {
        if (_breakpoints.SelectedItem is not DebugBreakpoint point) return;
        _points.Remove(point); RefreshPoints(); await SendPointsAsync(point.Path);
    }
    private async Task SendPointsAsync(string path)
    { if (_debug is { IsTerminated: false } debug && _debugStart is null) await debug.SetBreakpointsAsync(path, _points.Where(p => SamePath(p.Path, path)).Select(p => p.Line).ToList()); }
    private void RefreshPoints()
    {
        _breakpoints.ItemsSource = _points.OrderBy(p => p.Path).ThenBy(p => p.Line).ToList();
        _vm.Settings.DebugBreakpoints[_root] = _points.Select(p => new DebugBreakpoint(p.Path, p.Line)).ToList(); _vm.SaveSettingsNow();
        MarkBreakpoints();
    }
    public async Task StartDebugAsync()
    {
        if (_debug is { IsTerminated: false } || _debugStart is not null) return;
        if (_configs.SelectedItem is null) LoadDebug();
        if (_configs.SelectedItem is not DebugConfiguration config) throw new IOException("Renseignez une configuration avec un adaptateur DAP installé.");
        if (WriteGuard() is { } warning) throw new IOException(warning);
        if (_vm.Documents.Any(d => d.IsDirty && d.FilePath is { } path && FileSystemOperations.IsSameOrChild(path, _root))) throw new IOException("Enregistrez les fichiers avant de lancer le débogage.");
        await StopDebugAsync(); _debugStart = new(); _debug = new DebugSession(); var debug = _debug;
        debug.Output += text => Dispatcher.UIThread.Post(() => { _console.Document.Insert(_console.Document.TextLength, SecretRedactor.Redact(text)); if (_console.Document.TextLength > 120_000) _console.Document.Remove(0, _console.Document.TextLength - 100_000); });
        debug.BreakpointChanged += point => Dispatcher.UIThread.Post(() =>
        {
            var index = _points.FindIndex(p => point.Id is not null && p.Id == point.Id || SamePath(p.Path, point.Path) && p.Line == (point.RequestedLine ?? point.Line));
            if (index >= 0) { _points[index] = point with { Path = _points[index].Path }; RefreshPoints(); }
        });
        debug.StateChanged += () => Dispatcher.UIThread.Post(async () =>
        {
            if (!ReferenceEquals(_debug, debug)) return;
            _debugStatus.Text = debug.State;
            if (!debug.IsStopped) { _pauseVersion++; _frames.ItemsSource = null; _scopes.ItemsSource = null; _variables.ItemsSource = null; ClearDebugLocation(); }
            else await SafeDebugAsync(RefreshDebugAsync);
        });
        try { await debug.StartAsync(config, _root, _points.ToList(), _debugStart.Token); _debugStatus.Text = debug.State; if (debug.IsStopped) await RefreshDebugAsync(); }
        catch { await StopDebugAsync(); throw; }
        finally { _debugStart?.Dispose(); _debugStart = null; }
    }
    public Task StartOrContinueAsync() => _debug is { IsStopped: true, IsTerminated: false } ? ExecuteDebugAsync("continue") : StartDebugAsync();
    public async Task ExecuteDebugAsync(string command)
    {
        if (_debug is not { IsTerminated: false } debug) throw new IOException("Aucune session de débogage active.");
        if (command != "pause" && !debug.IsStopped) throw new IOException("Le programme doit être en pause.");
        var threads = await debug.ThreadsAsync(); var thread = (_threads.SelectedItem as DebugThread)?.Id ?? debug.ThreadId ?? threads.FirstOrDefault()?.Id;
        if (thread is null) throw new IOException("Aucun thread disponible.");
        await debug.ExecuteAsync(command, thread.Value);
    }
    public async Task StopDebugAsync()
    {
        _debugStart?.Cancel();
        var debug = _debug; _debug = null;
        if (debug is not null) await debug.DisposeAsync();
        for (var i = 0; i < _points.Count; i++) _points[i] = _points[i] with { Verified = false, Id = null, Message = null };
        RefreshPoints();
        _pauseVersion++; _frames.ItemsSource = null; _scopes.ItemsSource = null; _variables.ItemsSource = null; ClearDebugLocation();
        _debugStatus.Text = "Débogage arrêté.";
    }
    private async Task SafeDebugAsync(Func<Task> action)
    { try { await action(); } catch (Exception ex) when (Handled(ex)) { _debugStatus.Text = ex.Message; } }
    private async Task RefreshDebugAsync()
    {
        if (_debug is not { IsStopped: true } debug) return;
        var version = ++_pauseVersion; var threads = await debug.ThreadsAsync();
        if (!ReferenceEquals(_debug, debug) || !debug.IsStopped || version != _pauseVersion) return;
        _loadingDebug = true; _threads.ItemsSource = threads; _threads.SelectedItem = threads.FirstOrDefault(t => t.Id == debug.ThreadId) ?? threads.FirstOrDefault(); _loadingDebug = false;
        await LoadFramesAsync();
    }
    private async Task LoadFramesAsync()
    {
        if (_debug is not { IsStopped: true } debug || _threads.SelectedItem is not DebugThread thread) return;
        var version = _pauseVersion; var frames = await debug.StackAsync(thread.Id);
        if (version != _pauseVersion || !debug.IsStopped) return;
        if (!ReferenceEquals(_threads.SelectedItem, thread)) return;
        _frames.ItemsSource = frames; _frames.SelectedIndex = frames.Count > 0 ? 0 : -1;
    }
    private async Task LoadScopesAsync()
    {
        if (_debug is not { IsStopped: true } debug || _frames.SelectedItem is not DebugFrame frame) return;
        var version = _pauseVersion; var scopes = await debug.ScopesAsync(frame.Id);
        if (version != _pauseVersion || !debug.IsStopped) return;
        if (!ReferenceEquals(_frames.SelectedItem, frame)) return;
        _scopes.ItemsSource = scopes; _scopes.SelectedIndex = scopes.Count > 0 ? 0 : -1; await OpenFrameAsync();
    }
    private async Task LoadVariablesAsync()
    {
        if (_debug is not { IsStopped: true } debug || _scopes.SelectedItem is not DebugScope scope) return;
        var version = _pauseVersion; var variables = await debug.VariablesAsync(scope.Reference);
        if (version == _pauseVersion && debug.IsStopped && ReferenceEquals(_scopes.SelectedItem, scope)) _variables.ItemsSource = variables;
    }
    private async Task OpenFrameAsync()
    {
        if (_frames.SelectedItem is not DebugFrame { Path: { } path } frame || _debug is not { IsStopped: true } debug) return;
        var version = _pauseVersion;
        if (!File.Exists(path)) { _debugStatus.Text = "Source non locale ou introuvable ; la pile reste consultable."; return; }
        await _vm.GoToAsync(path, frame.Line, frame.Column);
        if (version != _pauseVersion || !debug.IsStopped || !ReferenceEquals(_frames.SelectedItem, frame)) return;
        ClearDebugLocation();
        var doc = _vm.Documents.FirstOrDefault(d => SamePath(d.FilePath, path)); if (doc is not null) doc.DebugLine = frame.Line;
    }
    private async Task DrillVariableAsync()
    {
        if (_debug is not { IsStopped: true } debug || _variables.SelectedItem is not DebugVariable variable) return;
        if (variable.Reference <= 0)
        {
            await DialogWindow.ShowAsync(this, variable.Name, variable.Value.Length > 30_000 ? variable.Value[..30_000] + "… (valeur tronquée)" : variable.Value, ["Fermer"], 0);
            return;
        }
        var version = _pauseVersion; var scope = _scopes.SelectedItem; var children = await debug.VariablesAsync(variable.Reference);
        if (version == _pauseVersion && debug.IsStopped && ReferenceEquals(_scopes.SelectedItem, scope) && ReferenceEquals(_variables.SelectedItem, variable)) _variables.ItemsSource = children;
    }
    private void ClearDebugLocation() { foreach (var doc in _vm.Documents) doc.DebugLine = null; }
    private void MarkBreakpoints() { foreach (var doc in _vm.Documents) doc.BreakpointLines = _points.Where(p => SamePath(p.Path, doc.FilePath)).Select(p => p.Line).ToList(); }
    private static bool SamePath(string? a, string? b) => string.Equals(a, b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    private void OnDocumentsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => MarkBreakpoints();
}
