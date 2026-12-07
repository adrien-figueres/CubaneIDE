using System.Text;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.Core.Terminal;

namespace Cubane.App.ViewModels;

/// <summary>Terminal intégré : un shell lancé dans le dossier du projet.</summary>
public partial class TerminalViewModel : ObservableObject, IAsyncDisposable
{
    private const int MaxOutputLength = 400_000;

    private readonly List<string> _history = [];
    private readonly StringBuilder _pending = new();
    private readonly object _pendingLock = new();
    private int _historyIndex;
    private bool _flushScheduled;
    private TerminalSession? _session;
    private ShellCommand? _shell;
    private string _workingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [ObservableProperty] private string _input = string.Empty;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _header = "Terminal";

    public TextDocument Output { get; } = new() { UndoStack = { SizeLimit = 0 } };

    /// <summary>Demande à la vue de faire défiler la sortie jusqu'en bas.</summary>
    public event Action? OutputAppended;

    public async Task StartAsync(ShellCommand shell, string workingDirectory)
    {
        await StopAsync();
        _shell = shell;
        _workingDirectory = Directory.Exists(workingDirectory)
            ? workingDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var session = new TerminalSession(shell, _workingDirectory);
        session.OutputReceived += Enqueue;
        session.Exited += code => Dispatcher.UIThread.Post(() =>
        {
            if (_session != session)
                return;
            IsRunning = false;
            Append($"\n[Processus terminé, code {code}. Utilisez « Redémarrer » pour relancer le shell.]\n");
        });

        Header = $"Terminal — {shell.DisplayName}";
        Append($"[{shell.DisplayName} dans {_workingDirectory}]\n" +
               "[Terminal simplifié sans pseudo-terminal : les programmes plein écran et interactifs ne sont pas encore pris en charge.]\n");
        try
        {
            session.Start();
            _session = session;
            IsRunning = true;
        }
        catch (Exception ex)
        {
            Append($"[Impossible de démarrer {shell.Executable} : {ex.Message}]\n" +
                   "[Configurez le shell dans les préférences (TerminalShell dans settings.json).]\n");
            await session.DisposeAsync();
        }
    }

    [RelayCommand]
    private void Send()
    {
        var line = Input;
        Input = string.Empty;
        if (_session is not { IsRunning: true })
        {
            Append("[Le shell n'est pas démarré.]\n");
            return;
        }

        if (!string.IsNullOrWhiteSpace(line) && (_history.Count == 0 || _history[^1] != line))
            _history.Add(line);
        _historyIndex = _history.Count;

        Append($"> {line}\n");
        try
        {
            _session.SendLine(line);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            Append($"[Envoi impossible : {ex.Message}]\n");
        }
    }

    public void HistoryPrevious()
    {
        if (_history.Count == 0)
            return;
        _historyIndex = Math.Max(0, _historyIndex - 1);
        Input = _history[_historyIndex];
    }

    public void HistoryNext()
    {
        if (_history.Count == 0)
            return;
        _historyIndex = Math.Min(_history.Count, _historyIndex + 1);
        Input = _historyIndex < _history.Count ? _history[_historyIndex] : string.Empty;
    }

    [RelayCommand]
    private void Clear() => Output.Text = string.Empty;

    [RelayCommand]
    private async Task Restart()
    {
        if (_shell is not null)
            await StartAsync(_shell, _workingDirectory);
    }

    /// <summary>Arrête le shell et tous ses processus enfants (équivalent d'un Ctrl+C brutal).</summary>
    [RelayCommand]
    private void Kill()
    {
        _session?.Kill();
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
        // Appelé depuis un thread d'arrière-plan : on poste vers le thread d'interface. Les sorties reçues
        // d'ici l'exécution s'accumulent dans _pending, ce qui regroupe les mises à jour.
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
        Append(text.Replace("\r\n", "\n"));
    }

    private void Append(string text)
    {
        if (text.Length == 0)
            return;
        Output.Insert(Output.TextLength, text);
        if (Output.TextLength > MaxOutputLength)
            Output.Remove(0, Output.TextLength - MaxOutputLength * 3 / 4);
        OutputAppended?.Invoke();
    }

    private async Task StopAsync()
    {
        var session = _session;
        _session = null;
        IsRunning = false;
        if (session is not null)
            await session.DisposeAsync();
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
