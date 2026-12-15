using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Cubane.App.Services;
using Cubane.Core.Agents.Configuration;

namespace Cubane.App.Views;

/// <summary>Parcours du .claude du projet, sans lancement des fichiers ou de la CLI.</summary>
public sealed class ClaudeProjectDirectoryWindow : Window
{
    private readonly ClaudeProjectDirectory _directory;
    private readonly DialogService _dialogs;
    private readonly Func<AgentConfigurationFile, string, string?>? _writeGuard;
    private readonly ListBox _entries = new() { Name = "ClaudeDirectoryEntries" };
    private readonly SelectableTextBlock _path = new() { Name = "ClaudeDirectoryPath", TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly TextBlock _status = new() { Name = "ClaudeDirectoryStatus", TextWrapping = TextWrapping.Wrap };
    private readonly Button _createRoot = new() { Name = "CreateClaudeDirectory", Content = "Créer .claude" };
    private readonly Button _newFolder = new() { Name = "NewClaudeFolder", Content = "Nouveau dossier…" };
    private readonly Button _newFile = new() { Name = "NewClaudeFile", Content = "Nouveau fichier…" };
    private readonly Button _open = new() { Name = "OpenClaudeEntry", Content = "Ouvrir / Modifier" };
    private readonly Button _up = new() { Name = "ClaudeDirectoryUp", Content = "Dossier parent" };
    private readonly Button _refresh = new() { Name = "RefreshClaudeDirectory", Content = "Actualiser" };
    private string _current;
    private bool _busy;

    public ClaudeProjectDirectoryWindow(string projectDirectory, Func<AgentConfigurationFile, string, string?>? writeGuard = null)
    {
        _directory = new(projectDirectory); _current = _directory.Root;
        _writeGuard = writeGuard; _dialogs = new(this);
        Title = "Dossier .claude du projet — Cubane";
        Width = 900; Height = 650; MinWidth = 580; MinHeight = 440;
        ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Bind(BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));
        _entries.ItemTemplate = new FuncDataTemplate<ClaudeDirectoryEntry>((entry, _) => new TextBlock { Text = entry?.Label, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(4), });
        AutomationPropertiesHelper.SetName(_entries, "Fichiers et sous-dossiers du .claude du projet");
        var header = new StackPanel { Spacing = 8, Children =
        {
            new TextBlock { Text = "Dossier .claude du projet", FontSize = 18, FontWeight = FontWeight.SemiBold },
            _path,
            new TextBlock { Text = "Parcourez les fichiers existants ou créez vos dossiers et fichiers. Les dossiers rules, skills, commands et agents servent notamment aux règles, compétences, commandes et sous-agents de Claude Code.", TextWrapping = TextWrapping.Wrap, FontSize = 12 },
        } };
        var actions = new WrapPanel();
        foreach (var button in new[] { _createRoot, _up, _newFolder, _newFile, _open, _refresh })
        { button.Margin = new(0,0,8,6); actions.Children.Add(button); }
        header.Children.Add(actions);
        var docs = new Button { Content = VectorIcon.Label("↗", "Documentation officielle de .claude") };
        docs.Click += async (_, _) =>
        {
            try { await Launcher.LaunchUriAsync(new Uri(ClaudeProjectDirectory.DocumentationUrl)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { await _dialogs.ShowMessageAsync("Documentation indisponible", ex.Message); }
        };
        var close = new Button { Content = "Fermer", HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();
        var footer = new Grid { ColumnDefinitions = new("*,Auto"), Children = { docs } };
        Grid.SetColumn(close, 1); footer.Children.Add(close);
        var body = new Grid { Margin = new(16), RowDefinitions = new("Auto,*,Auto,Auto"), RowSpacing = 10, Children = { header } };
        Grid.SetRow(_entries, 1); body.Children.Add(_entries);
        Grid.SetRow(_status, 2); body.Children.Add(_status);
        Grid.SetRow(footer, 3); body.Children.Add(footer);
        var layout = new Grid { RowDefinitions = new("Auto,*"), Children = { new CubaneTitleBar { ShowMinimizeButton = false } } };
        Grid.SetRow(body, 1); layout.Children.Add(body); Content = layout;
        _createRoot.Click += async (_, _) => await RunAsync(async () =>
        {
            await CheckGuardAsync(_directory.Root);
            _directory.CreateRoot();
            _current = _directory.Root;
        });
        _newFolder.Click += async (_, _) => await RunAsync(async () =>
        {
            var parent = _current;
            var name = await _dialogs.PromptAsync("Nouveau dossier dans .claude", $"Créer un sous-dossier dans :\n{parent}\n\nNom du dossier :", "rules", ValidateChild);
            if (name is null) return;
            var path = _directory.ChildPath(parent, name);
            await CheckGuardAsync(path);
            _directory.CreateFolder(parent, name);
        });
        _newFile.Click += async (_, _) => await RunAsync(async () =>
        {
            var parent = _current;
            var name = await _dialogs.PromptAsync("Nouveau fichier dans .claude", $"Préparer un fichier dans :\n{parent}\n\nLe fichier sera créé à son enregistrement. Nom du fichier :", "instructions.md", ValidateChild);
            if (name is null) return;
            var path = _directory.ChildPath(parent, name);
            await CheckGuardAsync(path);
            await EditAsync(path);
        });
        _open.Click += async (_, _) => await OpenSelectedAsync();
        _entries.DoubleTapped += async (_, _) => await OpenSelectedAsync();
        _entries.SelectionChanged += (_, _) => UpdateControls();
        _refresh.Click += async (_, _) => await RefreshAsync();
        _up.Click += async (_, _) =>
        {
            if (_current == _directory.Root) return;
            _current = System.IO.Path.GetDirectoryName(_current)!;
            await RefreshAsync();
        };
        _entries.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await OpenSelectedAsync(); } };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Closing += (_, e) => { if (_busy) e.Cancel = true; };
        Opened += async (_, _) => await RefreshAsync();
    }

    private string? ValidateChild(string name)
    {
        try
        {
            var path = _directory.ChildPath(_current, name);
            return File.Exists(path) || Directory.Exists(path) ? "Un élément de ce nom existe déjà." : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { return ex.Message; }
    }

    private async Task CheckGuardAsync(string path)
    {
        var definition = new AgentConfigurationFile("claude-code", "Claude Code", ".claude", AgentFileScope.Project, AgentFileKind.Text, "Dossier du projet", ClaudeProjectDirectory.DocumentationUrl);
        if (_writeGuard?.Invoke(definition, path) is { } blocked)
        { await _dialogs.ShowMessageAsync("Modification impossible", blocked); throw new OperationCanceledException(); }
    }

    private async Task EditAsync(string path)
    {
        var definition = _directory.DefinitionFor(path);
        string? Guard(AgentConfigurationFile file, string target)
        {
            _directory.ValidatePath(target, allowDirectory: false);
            return _writeGuard?.Invoke(file, target);
        }
        await new AgentConfigurationWindow(_directory.ProjectDirectory, "claude-code", Guard, definition).ShowDialog(this);
    }

    private async Task OpenSelectedAsync()
    {
        if (_busy || _entries.SelectedItem is not ClaudeDirectoryEntry entry) return;
        await RunAsync(async () =>
        {
            _directory.ValidatePath(entry.Path, allowDirectory: entry.IsDirectory);
            if (entry.IsDirectory) _current = entry.Path;
            else await EditAsync(entry.Path);
        });
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true; UpdateControls();
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { await _dialogs.ShowMessageAsync("Dossier .claude", ex.Message); }
        finally { _busy = false; await RefreshAsync(); }
    }

    private async Task RefreshAsync()
    {
        _busy = true; UpdateControls();
        var selected = (_entries.SelectedItem as ClaudeDirectoryEntry)?.Path;
        try
        {
            var current = _current;
            var result = await Task.Run(() => _directory.List(current));
            _path.Text = current;
            _entries.ItemsSource = result.Entries;
            _entries.SelectedItem = result.Entries.FirstOrDefault(e => e.Path == selected);
            _status.Text = !result.Exists ? (current == _directory.Root
                ? "Dossier absent. Utilisez « Créer .claude » pour créer celui du projet."
                : "Ce sous-dossier a disparu. Revenez au dossier parent ou actualisez la liste.")
                : result.Truncated ? "Affichage limité aux 1 000 premiers éléments de ce dossier."
                : result.Entries.Count == 0 ? "Dossier vide. Créez un dossier ou préparez un fichier." : $"{result.Entries.Count} élément(s). Double-cliquez sur un dossier pour le parcourir ou sur un fichier pour l’éditer.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { _entries.ItemsSource = Array.Empty<ClaudeDirectoryEntry>(); _status.Text = ex.Message; }
        finally { _busy = false; UpdateControls(); }
    }

    private void UpdateControls()
    {
        var exists = Directory.Exists(_current);
        _createRoot.IsEnabled = !_busy && !Directory.Exists(_directory.Root);
        _newFolder.IsEnabled = _newFile.IsEnabled = !_busy && exists;
        _open.IsEnabled = !_busy && _entries.SelectedItem is ClaudeDirectoryEntry { IsLink: false };
        _up.IsEnabled = !_busy && _current != _directory.Root;
        _refresh.IsEnabled = !_busy; _entries.IsEnabled = !_busy;
    }
}
