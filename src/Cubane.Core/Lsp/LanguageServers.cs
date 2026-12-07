using Cubane.Core.Terminal;

namespace Cubane.Core.Lsp;

/// <summary>Serveur de langage connu : langage LSP, extensions, commande par défaut et aide à l'installation.</summary>
public sealed record LanguageServerDefinition(
    string LanguageId,
    string DisplayName,
    IReadOnlyList<string> Extensions,
    IReadOnlyList<string> DefaultCommands,
    string InstallHint);

/// <summary>État du serveur d'un langage pour un projet.</summary>
public enum LanguageServerState
{
    NotStarted,
    Starting,
    Running,
    Missing,
    Failed,
    Stopped,
}

/// <summary>Catalogue des serveurs connus et résolution de la commande à lancer (réglages de l'utilisateur prioritaires).</summary>
public static class LanguageServerCatalog
{
    public static IReadOnlyList<LanguageServerDefinition> Defaults { get; } =
    [
        new("csharp", "C#", [".cs"], ["csharp-ls"], "dotnet tool install --global csharp-ls"),
        new("typescript", "TypeScript", [".ts", ".tsx", ".mts", ".cts"], ["typescript-language-server --stdio"],
            "npm install -g typescript typescript-language-server"),
        new("javascript", "JavaScript", [".js", ".jsx", ".mjs", ".cjs"], ["typescript-language-server --stdio"],
            "npm install -g typescript typescript-language-server"),
        new("python", "Python", [".py", ".pyi"], ["pyright-langserver --stdio", "pylsp"], "npm install -g pyright  (ou : pip install python-lsp-server)"),
        new("rust", "Rust", [".rs"], ["rust-analyzer"], "rustup component add rust-analyzer"),
        new("go", "Go", [".go"], ["gopls"], "go install golang.org/x/tools/gopls@latest"),
        new("cpp", "C/C++", [".c", ".h", ".cpp", ".hpp", ".cc", ".cxx", ".hh"], ["clangd"], "installer clangd (LLVM)"),
        new("java", "Java", [".java"], ["jdtls"], "installer Eclipse JDT Language Server (jdtls)"),
        new("kotlin", "Kotlin", [".kt", ".kts"], ["kotlin-language-server"], "installer kotlin-language-server"),
    ];

    public static LanguageServerDefinition? ForPath(string path)
    {
        var ext = Path.GetExtension(path);
        return Defaults.FirstOrDefault(d => d.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Commande à lancer : réglage de l'utilisateur pour ce langage (chaîne vide = désactivé), sinon la première
    /// commande par défaut trouvée dans le PATH. Null si aucune n'est disponible.
    /// </summary>
    public static (string Executable, IReadOnlyList<string> Arguments)? Resolve(LanguageServerDefinition definition,
        IReadOnlyDictionary<string, string>? overrides, out string? reason)
    {
        reason = null;
        if (overrides is not null && overrides.TryGetValue(definition.LanguageId, out var configured))
        {
            if (string.IsNullOrWhiteSpace(configured))
            {
                reason = "désactivé dans les réglages";
                return null;
            }
            var parts = SplitCommandLine(configured);
            var exe = File.Exists(parts[0]) ? parts[0] : ShellResolver.FindOnPath(parts[0]);
            if (exe is null)
            {
                reason = $"« {parts[0]} » introuvable (réglage LanguageServers)";
                return null;
            }
            return (exe, parts.Skip(1).ToList());
        }

        foreach (var command in definition.DefaultCommands)
        {
            var parts = SplitCommandLine(command);
            if (ShellResolver.FindOnPath(parts[0]) is { } exe)
                return (exe, parts.Skip(1).ToList());
        }
        reason = $"aucun serveur trouvé ({string.Join(" ou ", definition.DefaultCommands.Select(c => SplitCommandLine(c)[0]))}). Installation : {definition.InstallHint}";
        return null;
    }

    /// <summary>Découpe une ligne de commande en respectant les guillemets doubles.</summary>
    public static IReadOnlyList<string> SplitCommandLine(string commandLine)
    {
        var parts = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        var hasToken = false;
        foreach (var c in commandLine.Trim())
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasToken)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
            }
            else
            {
                current.Append(c);
                hasToken = true;
            }
        }
        if (hasToken)
            parts.Add(current.ToString());
        if (parts.Count == 0)
            parts.Add(string.Empty);
        return parts;
    }
}

/// <summary>
/// Serveurs de langage d'une session de Cubane : un client par (dossier de projet, langage), démarré à la demande.
/// Les clients qui échouent ne sont pas relancés en boucle : l'état est mémorisé jusqu'au prochain redémarrage demandé.
/// </summary>
public sealed class LanguageServerManager : IAsyncDisposable
{
    private readonly Func<IReadOnlyDictionary<string, string>?> _overrides;
    private readonly Dictionary<string, Task<LanguageClient?>> _clients = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (LanguageServerState State, string? Detail)> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    public LanguageServerManager(Func<IReadOnlyDictionary<string, string>?> overrides) => _overrides = overrides;

    /// <summary>Un client vient de démarrer (pour s'abonner à ses diagnostics).</summary>
    public event Action<LanguageClient>? ClientStarted;
    /// <summary>L'état d'un serveur a changé (dossier, langage).</summary>
    public event Action<string, string>? StateChanged;

    private static string Key(string root, string languageId) => languageId + "|" + Path.TrimEndingDirectorySeparator(root);

    public (LanguageServerState State, string? Detail) GetState(string root, string languageId)
    {
        lock (_lock)
            return _states.TryGetValue(Key(root, languageId), out var s) ? s : (LanguageServerState.NotStarted, null);
    }

    private void SetState(string root, string languageId, LanguageServerState state, string? detail)
    {
        lock (_lock)
            _states[Key(root, languageId)] = (state, detail);
        StateChanged?.Invoke(root, languageId);
    }

    /// <summary>Client pour un fichier du projet (démarré au besoin), ou null si aucun serveur n'est disponible.</summary>
    public Task<LanguageClient?> GetClientAsync(string root, string filePath)
    {
        if (LanguageServerCatalog.ForPath(filePath) is not { } definition)
            return Task.FromResult<LanguageClient?>(null);
        var key = Key(root, definition.LanguageId);
        lock (_lock)
        {
            if (_clients.TryGetValue(key, out var existing))
                return existing;
            var task = StartAsync(root, definition);
            _clients[key] = task;
            return task;
        }
    }

    private async Task<LanguageClient?> StartAsync(string root, LanguageServerDefinition definition)
    {
        var command = LanguageServerCatalog.Resolve(definition, _overrides(), out var reason);
        if (command is null)
        {
            SetState(root, definition.LanguageId, LanguageServerState.Missing, reason);
            return null;
        }
        SetState(root, definition.LanguageId, LanguageServerState.Starting, Path.GetFileName(command.Value.Executable));
        try
        {
            var client = await LanguageClient.StartAsync(command.Value.Executable, command.Value.Arguments, root, definition.LanguageId).ConfigureAwait(false);
            client.Exited += _ => SetState(root, definition.LanguageId, LanguageServerState.Stopped, "le serveur s'est arrêté");
            SetState(root, definition.LanguageId, LanguageServerState.Running, client.ServerName ?? Path.GetFileName(command.Value.Executable));
            ClientStarted?.Invoke(client);
            return client;
        }
        catch (Exception ex)
        {
            SetState(root, definition.LanguageId, LanguageServerState.Failed, ex.Message);
            return null;
        }
    }

    /// <summary>Arrête et oublie tous les serveurs (changement de réglages ou de dossier).</summary>
    public async Task RestartAllAsync()
    {
        List<Task<LanguageClient?>> clients;
        lock (_lock)
        {
            clients = _clients.Values.ToList();
            _clients.Clear();
            _states.Clear();
        }
        foreach (var task in clients)
        {
            try
            {
                if (await task.ConfigureAwait(false) is { } client)
                    await client.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception) { }
        }
    }

    public async ValueTask DisposeAsync() => await RestartAllAsync().ConfigureAwait(false);
}
