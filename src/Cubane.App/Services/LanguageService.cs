using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using Cubane.App.ViewModels;
using Cubane.Core.Lsp;
using Cubane.Core.Settings;

namespace Cubane.App.Services;

/// <summary>Une ligne du panneau « Problèmes ».</summary>
public sealed class ProblemItemViewModel(string path, string relativePath, LspDiagnostic diagnostic)
{
    public string Path { get; } = path;
    public LspDiagnostic Diagnostic { get; } = diagnostic;
    public int Line => Diagnostic.Range.Start.Line + 1;
    public int Column => Diagnostic.Range.Start.Character + 1;
    public string Message => Diagnostic.Message.ReplaceLineEndings(" ");
    public string Location => $"{relativePath}:{Line}:{Column}";
    public string Source => Diagnostic.Source ?? string.Empty;
    public string Icon => Diagnostic.Severity switch
    {
        DiagnosticSeverity.Error => "⛔",
        DiagnosticSeverity.Warning => "⚠",
        _ => "ℹ",
    };
    public bool IsError => Diagnostic.Severity == DiagnosticSeverity.Error;
    public bool IsWarning => Diagnostic.Severity == DiagnosticSeverity.Warning;

    /// <summary>Nom lu par les lecteurs d'écran pour la ligne de la liste.</summary>
    public override string ToString()
    {
        var kind = Diagnostic.Severity switch
        {
            DiagnosticSeverity.Error => "Erreur",
            DiagnosticSeverity.Warning => "Avertissement",
            DiagnosticSeverity.Information => "Information",
            _ => "Suggestion",
        };
        return $"{kind} : {Message} ({Location})";
    }
}

/// <summary>
/// Pont entre les documents ouverts et les serveurs de langage (ADR 0004) : synchronisation du texte,
/// diagnostics, liste des problèmes et état affiché dans la barre d'état. Tout est manipulé sur le thread de l'interface.
/// </summary>
public sealed class LanguageService : IAsyncDisposable
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly AppSettings _settings;
    private readonly Func<string?> _rootFolder;
    private readonly LanguageServerManager _manager;
    private readonly Dictionary<DocumentViewModel, Tracked> _tracked = [];
    private readonly Dictionary<string, IReadOnlyList<LspDiagnostic>> _diagnostics = new(PathComparer);

    private sealed class Tracked
    {
        public required string Path;
        public required string Root;
        public Task<LanguageClient?>? Client;
        public DispatcherTimer? Debounce;
        public EventHandler? TextChanged;
        public Action? Saved;
        public PropertyChangedEventHandler? PropertyChanged;
    }

    public LanguageService(AppSettings settings, Func<string?> rootFolder)
    {
        _settings = settings;
        _rootFolder = rootFolder;
        _manager = new LanguageServerManager(() => _settings.LanguageServers);
        _manager.ClientStarted += client =>
        {
            client.DiagnosticsPublished += (path, list) => { Dispatcher.UIThread.Post(() => SetDiagnostics(path, list)); };
            client.Exited += _ => Dispatcher.UIThread.Post(() => ClearDiagnostics(client.RootPath));
        };
        _manager.StateChanged += (_, _) => Dispatcher.UIThread.Post(() => StateChanged?.Invoke());
    }

    public ObservableCollection<ProblemItemViewModel> Problems { get; } = [];

    /// <summary>Les diagnostics d'un fichier ont changé (chemin complet).</summary>
    public event Action<string>? DiagnosticsChanged;
    /// <summary>L'état d'un serveur a changé (barre d'état).</summary>
    public event Action? StateChanged;
    /// <summary>Demande d'ouvrir un fichier à une position (aller à la définition).</summary>
    public event Action<string, int, int>? NavigateRequested;
    /// <summary>Message à afficher dans la barre d'état (pas de serveur, aucun résultat…).</summary>
    public event Action<string>? StatusMessageRequested;

    public void ReportStatus(string message) => StatusMessageRequested?.Invoke(message);

    /// <summary>Explication courte quand aucun serveur n'est prêt pour ce document.</summary>
    public string NoServerMessage(DocumentViewModel doc) =>
        StatusFor(doc) is { } status ? $"Service de langage indisponible — {status.Text}" : "Aucun serveur de langage pour ce type de fichier";

    public int ErrorCount => Problems.Count(p => p.IsError);
    public int WarningCount => Problems.Count(p => p.IsWarning);

    // ───────────── Documents ─────────────

    public void Attach(DocumentViewModel doc)
    {
        doc.Language = this;
        PropertyChangedEventHandler handler = (_, e) =>
        {
            if (e.PropertyName == nameof(DocumentViewModel.FilePath))
            {
                Detach(doc);
                Attach(doc);
            }
        };
        if (!_settings.LanguageServersEnabled || !doc.IsEditable || doc.FilePath is not { } path
            || LanguageServerCatalog.ForPath(path) is null)
        {
            // Rien à synchroniser, mais un « Enregistrer sous » peut donner un fichier d'un langage pris en charge.
            _tracked[doc] = new Tracked { Path = doc.FilePath ?? string.Empty, Root = string.Empty, PropertyChanged = handler };
            doc.PropertyChanged += handler;
            return;
        }

        var root = RootFor(path);
        var tracked = new Tracked { Path = Path.GetFullPath(path), Root = root, PropertyChanged = handler };
        // Enregistré avant l'ouverture : si le serveur est déjà prêt, OpenAsync se termine sans attendre
        // et doit trouver le document suivi, sinon le didOpen serait abandonné.
        _tracked[doc] = tracked;
        tracked.Client = OpenAsync(doc, tracked);
        tracked.TextChanged = (_, _) =>
        {
            tracked.Debounce ??= new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, async (s, _) =>
            {
                ((DispatcherTimer)s!).Stop();
                await SendChangeAsync(doc, tracked);
            });
            tracked.Debounce.Stop();
            tracked.Debounce.Start();
        };
        tracked.Saved = () => _ = NotifyAsync(tracked, c => c.SaveAsync(tracked.Path));
        doc.Document.TextChanged += tracked.TextChanged;
        doc.Saved += tracked.Saved;
        doc.PropertyChanged += handler;
    }

    /// <summary>Détache les documents suivis qui ne font plus partie de la liste (après un <c>Clear</c>, sans OldItems).</summary>
    public void DetachAllExcept(IEnumerable<DocumentViewModel> remaining)
    {
        var keep = remaining.ToHashSet();
        foreach (var doc in _tracked.Keys.Where(d => !keep.Contains(d)).ToList())
            Detach(doc);
    }

    public void Detach(DocumentViewModel doc)
    {
        if (!_tracked.Remove(doc, out var tracked))
            return;
        doc.PropertyChanged -= tracked.PropertyChanged;
        if (tracked.TextChanged is not null)
            doc.Document.TextChanged -= tracked.TextChanged;
        if (tracked.Saved is not null)
            doc.Saved -= tracked.Saved;
        tracked.Debounce?.Stop();
        if (tracked.Client is not null)
        {
            _ = NotifyAsync(tracked, c => c.CloseAsync(tracked.Path));
            // Les diagnostics d'un fichier fermé ne sont plus tenus à jour par tous les serveurs : on les retire.
            SetDiagnostics(tracked.Path, []);
        }
    }

    private string RootFor(string path)
    {
        var root = _rootFolder();
        var full = Path.GetFullPath(path);
        if (root is not null && full.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            return Path.TrimEndingDirectorySeparator(root);
        return Path.GetDirectoryName(full)!;
    }

    private async Task<LanguageClient?> OpenAsync(DocumentViewModel doc, Tracked tracked)
    {
        var client = await _manager.GetClientAsync(tracked.Root, tracked.Path);
        if (client is null || !_tracked.ContainsKey(doc))
            return client;
        try
        {
            await client.OpenAsync(tracked.Path, doc.Document.Text);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            return null;
        }
        return client;
    }

    private async Task SendChangeAsync(DocumentViewModel doc, Tracked tracked)
    {
        var text = doc.Document.Text;
        await NotifyAsync(tracked, c => c.ChangeAsync(tracked.Path, text));
    }

    private static async Task NotifyAsync(Tracked tracked, Func<LanguageClient, Task> action)
    {
        try
        {
            if (tracked.Client is not null && await tracked.Client is { IsRunning: true } client)
                await action(client);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            // Serveur arrêté : l'état est signalé par le gestionnaire.
        }
    }

    /// <summary>Client prêt pour ce document, ou null (pas de serveur, ou démarrage en cours).</summary>
    public async Task<LanguageClient?> GetClientAsync(DocumentViewModel doc)
    {
        if (!_tracked.TryGetValue(doc, out var tracked) || tracked.Client is null)
            return null;
        var client = await tracked.Client;
        if (client is null || !client.IsRunning)
            return null;
        // Les requêtes doivent porter sur le texte affiché : on envoie la modification en attente.
        if (tracked.Debounce?.IsEnabled == true)
        {
            tracked.Debounce.Stop();
            await SendChangeAsync(doc, tracked);
        }
        return client;
    }

    public string? PathOf(DocumentViewModel doc) => _tracked.TryGetValue(doc, out var t) && t.Client is not null ? t.Path : null;

    public void RequestNavigate(string path, int line, int column) => NavigateRequested?.Invoke(path, line, column);

    // ───────────── Diagnostics ─────────────

    public IReadOnlyList<LspDiagnostic> GetDiagnostics(string? path) =>
        path is not null && _diagnostics.TryGetValue(Path.GetFullPath(path), out var list) ? list : [];

    private void SetDiagnostics(string path, IReadOnlyList<LspDiagnostic> list)
    {
        path = Path.GetFullPath(path);
        if (list.Count == 0 && !_diagnostics.ContainsKey(path))
            return;
        if (list.Count == 0)
            _diagnostics.Remove(path);
        else
            _diagnostics[path] = list;

        for (var i = Problems.Count - 1; i >= 0; i--)
        {
            if (PathComparer.Equals(Problems[i].Path, path))
                Problems.RemoveAt(i);
        }
        var root = _rootFolder();
        var relative = root is not null ? Path.GetRelativePath(root, path) : Path.GetFileName(path);
        if (relative.StartsWith("..", StringComparison.Ordinal))
            relative = path;
        foreach (var d in list.OrderBy(d => d.Severity).ThenBy(d => d.Range.Start.Line))
            Problems.Add(new ProblemItemViewModel(path, relative, d));
        DiagnosticsChanged?.Invoke(path);
    }

    private void ClearDiagnostics(string root)
    {
        foreach (var path in _diagnostics.Keys.Where(p => p.StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList())
            SetDiagnostics(path, []);
    }

    // ───────────── État ─────────────

    /// <summary>Texte et info-bulle de la barre d'état pour le document actif (null si son langage n'a pas de serveur connu).</summary>
    public (string Text, string ToolTip)? StatusFor(DocumentViewModel? doc)
    {
        if (doc?.FilePath is not { } path || LanguageServerCatalog.ForPath(path) is not { } definition)
            return null;
        if (!_settings.LanguageServersEnabled)
            return ($"{definition.DisplayName} : services désactivés", "Les serveurs de langage sont désactivés (réglage LanguageServersEnabled).");
        var (state, detail) = _manager.GetState(RootFor(path), definition.LanguageId);
        return state switch
        {
            LanguageServerState.Running => ($"{definition.DisplayName} ✓", $"Serveur de langage actif : {detail}"),
            LanguageServerState.Starting => ($"{definition.DisplayName} : démarrage…", $"Démarrage de {detail}"),
            LanguageServerState.Missing => ($"{definition.DisplayName} : pas de serveur", $"Serveur de langage {detail}.\n" +
                "Un autre serveur peut être indiqué dans le réglage « LanguageServers » (settings.json)."),
            LanguageServerState.Failed => ($"{definition.DisplayName} : échec", $"Le serveur de langage n'a pas démarré : {detail}"),
            LanguageServerState.Stopped => ($"{definition.DisplayName} : arrêté", "Le serveur de langage s'est arrêté. Utilisez « Redémarrer les serveurs de langage »."),
            _ => ($"{definition.DisplayName}", "Serveur de langage non démarré"),
        };
    }

    /// <summary>Arrête les serveurs puis rouvre les documents suivis (réglages modifiés, serveur bloqué).</summary>
    public async Task RestartAsync(IEnumerable<DocumentViewModel> documents)
    {
        foreach (var doc in _tracked.Keys.ToList())
            Detach(doc);
        foreach (var path in _diagnostics.Keys.ToList())
            SetDiagnostics(path, []);
        await _manager.RestartAllAsync();
        foreach (var doc in documents)
            Attach(doc);
        StateChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var doc in _tracked.Keys.ToList())
            Detach(doc);
        await _manager.DisposeAsync();
    }

    // ───────────── Conversions de positions ─────────────

    public static LspPosition ToLsp(TextDocument document, int offset)
    {
        var location = document.GetLocation(Math.Clamp(offset, 0, document.TextLength));
        return new LspPosition(location.Line - 1, location.Column - 1);
    }

    public static int ToOffset(TextDocument document, LspPosition position)
    {
        if (document.LineCount == 0)
            return 0;
        var lineNumber = Math.Clamp(position.Line + 1, 1, document.LineCount);
        var line = document.GetLineByNumber(lineNumber);
        if (position.Line + 1 > document.LineCount)
            return line.EndOffset;
        return line.Offset + Math.Clamp(position.Character, 0, line.Length);
    }
}
