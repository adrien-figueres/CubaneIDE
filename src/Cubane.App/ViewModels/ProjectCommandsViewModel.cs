using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.App.Services;
using Cubane.Core.Projects;

namespace Cubane.App.ViewModels;

/// <summary>Une commande de projet dans la vue « Commandes ».</summary>
public partial class CommandItemViewModel(ProjectCommand command) : ObservableObject
{
    public ProjectCommand Command { get; } = command;
    public string Name => Command.Name;
    public string CommandLine => Command.CommandLine;
    public string Description => ProjectCommands.Describe(Command);
    public string ToolTip => $"{Command.CommandLine}\nDossier : {(string.IsNullOrEmpty(Command.WorkingDirectory) ? "(racine du projet)" : Command.WorkingDirectory)}\nSource : {Command.Source}";

    [ObservableProperty] private bool _isRunning;
    public CommandRun? Run { get; set; }

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(IsIdle));
    public bool IsIdle => !IsRunning;
}

/// <summary>Groupe de commandes (Compiler, Tester, Lancer, Autres).</summary>
public sealed class CommandGroupViewModel(string title, IEnumerable<CommandItemViewModel> items)
{
    public string Title { get; } = title;
    public ObservableCollection<CommandItemViewModel> Items { get; } = new(items);
}

/// <summary>
/// Commandes de projet (ADR 0004) : détection, fichier <c>.cubane/commands.json</c>, exécution et sortie.
/// Plusieurs commandes peuvent tourner en même temps ; leur sortie est réunie dans l'onglet « Sortie ».
/// </summary>
public partial class ProjectCommandsViewModel : ObservableObject
{
    private const int MaxOutputLength = 600_000;

    private readonly IDialogService _dialogs;
    private readonly List<CommandRun> _runs = [];
    private readonly StringBuilder _pending = new();
    private readonly object _pendingLock = new();
    private bool _flushScheduled;
    private string? _root;

    [ObservableProperty] private string? _configError;
    [ObservableProperty] private bool _hasConfigFile;
    [ObservableProperty] private string? _detectedUrl;
    [ObservableProperty] private string? _scriptsWarning;

    public ProjectCommandsViewModel(IDialogService dialogs) => _dialogs = dialogs;

    public ObservableCollection<CommandGroupViewModel> Groups { get; } = [];
    public ObservableCollection<ProjectScript> Scripts { get; } = [];
    public bool HasScripts => Scripts.Count > 0;
    public bool HasScriptsWarning => ScriptsWarning is not null;
    public TextDocument Output { get; } = new() { UndoStack = { SizeLimit = 0 } };

    public bool HasFolder => _root is not null;
    public bool HasNoFolder => _root is null;
    public bool HasCommands => Groups.Count > 0 || HasScripts;
    public bool ShowEmpty => _root is not null && !HasCommands;
    public bool HasConfigError => ConfigError is not null;
    public bool CanCreateConfig => _root is not null && !HasConfigFile;
    public bool HasRunning => _runs.Any(r => r.IsRunning);
    public string RunningText => _runs.Count(r => r.IsRunning) is var n && n > 1 ? $"{n} commandes en cours" : "1 commande en cours";
    public bool HasDetectedUrl => DetectedUrl is not null;

    /// <summary>Demande l'affichage de l'onglet « Sortie ».</summary>
    public event Action? OutputRequested;
    /// <summary>Demande d'ouvrir un fichier dans l'éditeur.</summary>
    public event Action<string>? OpenFileRequested;
    /// <summary>Demande de faire défiler la sortie jusqu'en bas.</summary>
    public event Action? OutputAppended;
    /// <summary>Demande d'ouvrir une adresse dans l'aperçu web.</summary>
    public event Action<string>? PreviewRequested;

    partial void OnConfigErrorChanged(string? value) => OnPropertyChanged(nameof(HasConfigError));
    partial void OnHasConfigFileChanged(bool value) => OnPropertyChanged(nameof(CanCreateConfig));
    partial void OnDetectedUrlChanged(string? value) => OnPropertyChanged(nameof(HasDetectedUrl));
    partial void OnScriptsWarningChanged(string? value) => OnPropertyChanged(nameof(HasScriptsWarning));

    private int _refreshVersion;
    private bool _stale;

    /// <summary>
    /// Change de dossier de projet ; les commandes en cours continuent. L'analyse du dossier (scripts, commandes
    /// détectées) peut parcourir des dizaines de milliers d'entrées : sans <paramref name="load"/>, elle attend
    /// l'affichage de la vue Commandes (<see cref="EnsureLoaded"/>) au lieu de ralentir l'ouverture d'une conversation.
    /// </summary>
    public void SetRoot(string? root, bool load = true)
    {
        _root = root;
        if (load)
        {
            Refresh();
            return;
        }
        _stale = root is not null;
        ++_refreshVersion; // une analyse de l'ancien dossier encore en cours est ignorée
        Apply(root, [], null, null, []);
    }

    /// <summary>Analyse le dossier si elle a été reportée par <see cref="SetRoot"/>.</summary>
    public void EnsureLoaded()
    {
        if (_stale)
            Refresh();
    }

    [RelayCommand]
    public void Refresh() => _ = RefreshAsync();

    /// <summary>Analyse le dossier en arrière-plan ; seule la dernière demande est appliquée.</summary>
    public async Task RefreshAsync()
    {
        _stale = false;
        var version = ++_refreshVersion;
        var root = _root;
        if (root is null)
        {
            Apply(null, [], null, null, []);
            return;
        }
        var (scriptSet, set) = await Task.Run(() =>
        {
            var scripts = ProjectScripts.Scan(root);
            ProjectCommandSet commands;
            try
            {
                commands = ProjectCommands.Load(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                commands = new ProjectCommandSet([], ex.Message, false);
            }
            return (scripts, commands);
        });
        if (version != _refreshVersion)
            return;
        Apply(root, scriptSet.Scripts, scriptSet.Warning, set.ConfigError, set.Commands, set.HasConfigFile);
    }

    private void Apply(string? root, IReadOnlyList<ProjectScript> scripts, string? scriptsWarning, string? configError,
        IReadOnlyList<ProjectCommand> commands, bool hasConfigFile = false)
    {
        var running = Groups.SelectMany(g => g.Items).Where(i => i.IsRunning).ToList();
        Groups.Clear();
        Scripts.Clear();
        ScriptsWarning = null;
        ConfigError = null;
        HasConfigFile = false;
        if (root is not null)
        {
            foreach (var script in scripts)
                Scripts.Add(script);
            ScriptsWarning = scriptsWarning;
            var set = new ProjectCommandSet(commands, configError, hasConfigFile);
            ConfigError = set.ConfigError;
            HasConfigFile = set.HasConfigFile;
            foreach (var (group, title) in new[]
                     {
                         (CommandGroup.Build, "COMPILER"), (CommandGroup.Test, "TESTER"),
                         (CommandGroup.Run, "LANCER"), (CommandGroup.Other, "AUTRES"),
                     })
            {
                var items = set.Commands.Where(c => c.Group == group).Select(c =>
                {
                    var item = new CommandItemViewModel(c);
                    // Une commande toujours en cours reste rattachée à son élément.
                    if (running.FirstOrDefault(r => r.Name == c.Name && r.CommandLine == c.CommandLine) is { } previous)
                    {
                        item.Run = previous.Run;
                        item.IsRunning = true;
                    }
                    return item;
                }).ToList();
                if (items.Count > 0)
                    Groups.Add(new CommandGroupViewModel(title, items));
            }
        }
        OnPropertyChanged(nameof(HasFolder));
        OnPropertyChanged(nameof(HasNoFolder));
        OnPropertyChanged(nameof(HasCommands));
        OnPropertyChanged(nameof(HasScripts));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(CanCreateConfig));
    }

    [RelayCommand]
    private void OpenScript(ProjectScript? script)
    {
        if (script is not null && _root is not null && Scripts.Contains(script))
            OpenFileRequested?.Invoke(script.FullPath);
    }

    [RelayCommand]
    private async Task RunCommand(CommandItemViewModel? item)
    {
        if (item is null || _root is null || item.IsRunning)
            return;
        CommandRun run;
        try
        {
            run = CommandRun.Start(item.Command, _root);
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("Commande impossible", $"« {item.Name} » n'a pas pu démarrer :\n{ex.Message}");
            return;
        }
        _runs.Add(run);
        item.Run = run;
        item.IsRunning = true;
        var label = item.Name;
        Enqueue($"\n━━ ▶ {label} : {item.CommandLine}\n   dans {run.WorkingDirectory} — {DateTime.Now:HH:mm:ss}\n");
        run.Output += (line, _) => Enqueue(_runs.Count(r => r.IsRunning) > 1 ? $"[{label}] {line}\n" : line + "\n");
        string? runUrl = null;
        run.UrlDetected += url => Dispatcher.UIThread.Post(() => DetectedUrl = runUrl = url);
        run.Exited += code => Dispatcher.UIThread.Post(() =>
        {
            var elapsed = run.Elapsed;
            var duration = elapsed.TotalMinutes >= 1 ? $"{(int)elapsed.TotalMinutes} min {elapsed.Seconds} s" : $"{elapsed.TotalSeconds:0.0} s";
            var verdict = run.StopRequested ? "arrêtée" : code == 0 ? "terminée" : $"en échec (code {code})";
            Enqueue($"━━ ■ {label} {verdict} en {duration}\n");
            _runs.Remove(run);
            // Le serveur s'est arrêté : son adresse n'est plus proposée à l'ouverture.
            if (runUrl is not null && DetectedUrl == runUrl)
                DetectedUrl = null;
            foreach (var i in Groups.SelectMany(g => g.Items).Where(i => i.Run == run))
            {
                i.IsRunning = false;
                i.Run = null;
            }
            run.Dispose();
            NotifyRunning();
        });
        NotifyRunning();
        OutputRequested?.Invoke();
    }

    [RelayCommand]
    private void StopCommand(CommandItemViewModel? item) => item?.Run?.Stop();

    [RelayCommand]
    private void StopAll()
    {
        foreach (var run in _runs.ToList())
            run.Stop();
    }

    [RelayCommand]
    private void ClearOutput()
    {
        lock (_pendingLock)
            _pending.Clear();
        Output.Text = string.Empty;
    }

    [RelayCommand]
    private void OpenDetectedUrl()
    {
        if (DetectedUrl is { } url)
            PreviewRequested?.Invoke(url);
    }

    [RelayCommand]
    private void DismissDetectedUrl() => DetectedUrl = null;

    /// <summary>Crée <c>.cubane/commands.json</c> avec les commandes détectées, sans jamais écraser un fichier existant.</summary>
    [RelayCommand]
    private async Task CreateConfig()
    {
        if (_root is null)
            return;
        var path = ProjectCommands.ConfigPath(_root);
        try
        {
            if (!ProjectCommands.CreateConfig(_root, ProjectCommands.Detect(_root)))
            {
                await _dialogs.ShowMessageAsync("Fichier existant", $"« {path} » existe déjà : il n'a pas été modifié.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Création impossible", $"Impossible de créer « {path} » :\n{ex.Message}");
            return;
        }
        Refresh();
        if (File.Exists(path))
            OpenFileRequested?.Invoke(path);
    }

    [RelayCommand]
    private void OpenConfig()
    {
        if (_root is not null && File.Exists(ProjectCommands.ConfigPath(_root)))
            OpenFileRequested?.Invoke(ProjectCommands.ConfigPath(_root));
    }

    public void StopAllOnExit() => StopAll();

    private void NotifyRunning()
    {
        OnPropertyChanged(nameof(HasRunning));
        OnPropertyChanged(nameof(RunningText));
    }

    private void Enqueue(string text)
    {
        lock (_pendingLock)
        {
            _pending.Append(text);
            if (_flushScheduled)
                return;
            _flushScheduled = true;
        }
        Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
    }

    private void Flush()
    {
        string text;
        lock (_pendingLock)
        {
            text = _pending.ToString();
            _pending.Clear();
            _flushScheduled = false;
        }
        if (text.Length == 0)
            return;
        Output.Insert(Output.TextLength, text);
        if (Output.TextLength > MaxOutputLength)
            Output.Remove(0, Output.TextLength - MaxOutputLength * 3 / 4);
        OutputAppended?.Invoke();
    }
}
