using System.Diagnostics;
using System.Text.Json.Nodes;
using Cubane.Core.Agents;

namespace Cubane.Core.Lsp;

public enum DiagnosticSeverity
{
    Error = 1,
    Warning = 2,
    Information = 3,
    Hint = 4,
}

/// <summary>Position LSP : ligne et caractère (UTF-16), à partir de 0.</summary>
public readonly record struct LspPosition(int Line, int Character);

public readonly record struct LspRange(LspPosition Start, LspPosition End);

public sealed record LspDiagnostic(LspRange Range, DiagnosticSeverity Severity, string Message, string? Source, string? Code);

public sealed record LspLocation(string Path, LspRange Range);

public sealed record LspTextEdit(LspRange Range, string NewText);

public sealed record LspCompletionItem(string Label, string InsertText, string? Detail, int Kind, string? SortText, LspTextEdit? TextEdit);

/// <summary>Capacités annoncées par le serveur (seules celles-ci sont proposées dans l'éditeur).</summary>
public sealed record LspCapabilities(bool Completion, bool Definition, bool Formatting, bool Hover, IReadOnlyList<string> CompletionTriggers)
{
    public bool References { get; init; }
    public bool Rename { get; init; }
    public bool Symbols { get; init; }
    public bool CodeActions { get; init; }
    public bool ResolveCodeActions { get; init; }
}

/// <summary>
/// Client d'un serveur de langage pour un dossier de projet : démarrage, synchronisation complète des documents,
/// diagnostics, complétion, définition, mise en forme et survol.
/// </summary>
public sealed partial class LanguageClient : IAsyncDisposable
{
    private readonly JsonRpcConnection _rpc;
    private readonly Process? _process;
    private readonly Dictionary<string, int> _versions = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    private LanguageClient(JsonRpcConnection rpc, Process? process, string rootPath, string languageId)
    {
        _rpc = rpc;
        _process = process;
        RootPath = rootPath;
        LanguageId = languageId;
        _rpc.NotificationReceived += OnNotification;
        _rpc.RequestHandler = OnServerRequest;
        _rpc.Closed += e => Exited?.Invoke(e);
    }

    public string RootPath { get; }
    public string LanguageId { get; }
    public LspCapabilities Capabilities { get; private set; } = new(false, false, false, false, []);
    public string? ServerName { get; private set; }
    public bool IsRunning => !_rpc.IsClosed;

    /// <summary>Diagnostics publiés pour un fichier (chemin local).</summary>
    public event Action<string, IReadOnlyList<LspDiagnostic>>? DiagnosticsPublished;
    /// <summary>Message du serveur à afficher (window/showMessage, niveau erreur ou avertissement).</summary>
    public event Action<string>? ServerMessage;
    public event Action<Exception?>? Exited;

    /// <summary>Lance le serveur et effectue la négociation initiale.</summary>
    public static async Task<LanguageClient> StartAsync(string executable, IReadOnlyList<string> arguments, string rootPath, string languageId,
        CancellationToken ct = default)
    {
        var psi = CliProcess.CreateStartInfo(executable, arguments, rootPath);
        psi.StandardOutputEncoding = null;
        psi.StandardInputEncoding = null;
        var process = Process.Start(psi) ?? throw new InvalidOperationException($"Impossible de lancer {executable}.");
        // La sortie d'erreur du serveur est lue pour ne pas bloquer le processus, et ignorée.
        _ = Task.Run(async () =>
        {
            try { while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is not null) { } }
            catch (IOException) { }
        });
        var rpc = new JsonRpcConnection(process.StandardOutput.BaseStream, process.StandardInput.BaseStream);
        var client = new LanguageClient(rpc, process, rootPath, languageId);
        try
        {
            await client.InitializeAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return client;
    }

    /// <summary>Client sur des flux existants (tests).</summary>
    public static async Task<LanguageClient> ConnectAsync(Stream fromServer, Stream toServer, string rootPath, string languageId, CancellationToken ct = default)
    {
        var client = new LanguageClient(new JsonRpcConnection(fromServer, toServer), null, rootPath, languageId);
        await client.InitializeAsync(ct).ConfigureAwait(false);
        return client;
    }

    private async Task InitializeAsync(CancellationToken ct)
    {
        _rpc.Start();
        var rootUri = LspPaths.ToUri(RootPath);
        var parameters = new JsonObject
        {
            ["processId"] = Environment.ProcessId,
            ["clientInfo"] = new JsonObject { ["name"] = "Cubane" },
            ["locale"] = "fr",
            ["rootUri"] = rootUri,
            ["rootPath"] = RootPath,
            ["workspaceFolders"] = new JsonArray(new JsonObject { ["uri"] = rootUri, ["name"] = Path.GetFileName(RootPath) }),
            ["capabilities"] = new JsonObject
            {
                ["textDocument"] = new JsonObject
                {
                    ["synchronization"] = new JsonObject { ["didSave"] = true },
                    ["publishDiagnostics"] = new JsonObject { ["relatedInformation"] = false },
                    ["completion"] = new JsonObject
                    {
                        ["completionItem"] = new JsonObject { ["snippetSupport"] = false, ["documentationFormat"] = new JsonArray("plaintext") },
                    },
                    ["hover"] = new JsonObject { ["contentFormat"] = new JsonArray("plaintext", "markdown") },
                    ["definition"] = new JsonObject(),
                    ["formatting"] = new JsonObject(),
                    ["references"] = new JsonObject(),
                    ["rename"] = new JsonObject { ["prepareSupport"] = false },
                    ["documentSymbol"] = new JsonObject { ["hierarchicalDocumentSymbolSupport"] = true },
                    ["codeAction"] = new JsonObject { ["codeActionLiteralSupport"] = new JsonObject
                        { ["codeActionKind"] = new JsonObject { ["valueSet"] = new JsonArray("quickfix", "refactor") } },
                        ["resolveSupport"] = new JsonObject { ["properties"] = new JsonArray("edit") } },
                },
                ["workspace"] = new JsonObject { ["workspaceFolders"] = true, ["configuration"] = true,
                    ["workspaceEdit"] = new JsonObject { ["documentChanges"] = true } },
                ["window"] = new JsonObject { ["workDoneProgress"] = false },
            },
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        var result = await _rpc.RequestAsync("initialize", parameters, timeout.Token).ConfigureAwait(false);
        var caps = result?["capabilities"];
        Capabilities = new LspCapabilities(
            Completion: caps?["completionProvider"] is not null,
            Definition: IsEnabled(caps?["definitionProvider"]),
            Formatting: IsEnabled(caps?["documentFormattingProvider"]),
            Hover: IsEnabled(caps?["hoverProvider"]),
            CompletionTriggers: (caps?["completionProvider"]?["triggerCharacters"] as JsonArray)?.Select(n => n?.GetValue<string>() ?? "").Where(s => s.Length > 0).ToList() ?? [])
        {
            References = IsEnabled(caps?["referencesProvider"]), Rename = IsEnabled(caps?["renameProvider"]), Symbols = IsEnabled(caps?["documentSymbolProvider"]),
            CodeActions = IsEnabled(caps?["codeActionProvider"]), ResolveCodeActions = caps?["codeActionProvider"] is JsonObject actions && actions["resolveProvider"]?.GetValue<bool>() == true,
        };
        ServerName = result?["serverInfo"]?["name"]?.GetValue<string>();
        await _rpc.NotifyAsync("initialized", new JsonObject()).ConfigureAwait(false);
    }

    private static bool IsEnabled(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        _ => true,
    };

    // ───────────── Documents ─────────────

    public Task OpenAsync(string path, string text)
    {
        lock (_lock)
            _versions[path] = 1;
        return _rpc.NotifyAsync("textDocument/didOpen", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = LspPaths.ToUri(path), ["languageId"] = LanguageId, ["version"] = 1, ["text"] = text },
        });
    }

    public bool IsOpen(string path)
    {
        lock (_lock)
            return _versions.ContainsKey(path);
    }

    /// <summary>Envoie le texte complet du document (synchronisation complète).</summary>
    public Task ChangeAsync(string path, string text)
    {
        int version;
        lock (_lock)
        {
            if (!_versions.TryGetValue(path, out version))
                return Task.CompletedTask;
            _versions[path] = ++version;
        }
        return _rpc.NotifyAsync("textDocument/didChange", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = LspPaths.ToUri(path), ["version"] = version },
            ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = text }),
        });
    }

    public Task SaveAsync(string path) =>
        IsOpen(path) ? _rpc.NotifyAsync("textDocument/didSave", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = LspPaths.ToUri(path) } }) : Task.CompletedTask;

    public Task CloseAsync(string path)
    {
        lock (_lock)
        {
            if (!_versions.Remove(path))
                return Task.CompletedTask;
        }
        return _rpc.NotifyAsync("textDocument/didClose", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = LspPaths.ToUri(path) } });
    }

    // ───────────── Requêtes ─────────────

    private static JsonObject PositionParams(string path, LspPosition position) => new()
    {
        ["textDocument"] = new JsonObject { ["uri"] = LspPaths.ToUri(path) },
        ["position"] = new JsonObject { ["line"] = position.Line, ["character"] = position.Character },
    };

    public async Task<IReadOnlyList<LspCompletionItem>> CompletionAsync(string path, LspPosition position, CancellationToken ct = default)
    {
        if (!Capabilities.Completion)
            return [];
        var result = await _rpc.RequestAsync("textDocument/completion", PositionParams(path, position), ct).ConfigureAwait(false);
        var items = result switch
        {
            JsonArray a => a,
            JsonObject o => o["items"] as JsonArray,
            _ => null,
        };
        if (items is null)
            return [];
        var list = new List<LspCompletionItem>();
        foreach (var item in items.OfType<JsonObject>())
        {
            var label = item["label"]?.GetValue<string>() ?? string.Empty;
            if (label.Length == 0)
                continue;
            LspTextEdit? edit = null;
            if (item["textEdit"] is JsonObject te)
            {
                var range = te["range"] ?? te["replace"];
                if (range is not null)
                    edit = new LspTextEdit(ParseRange(range), te["newText"]?.GetValue<string>() ?? label);
            }
            list.Add(new LspCompletionItem(label,
                item["insertText"]?.GetValue<string>() ?? label,
                item["detail"]?.GetValue<string>(),
                item["kind"]?.GetValue<int>() ?? 0,
                item["sortText"]?.GetValue<string>(),
                edit));
        }
        return list;
    }

    public async Task<IReadOnlyList<LspLocation>> DefinitionAsync(string path, LspPosition position, CancellationToken ct = default)
    {
        if (!Capabilities.Definition)
            return [];
        var result = await _rpc.RequestAsync("textDocument/definition", PositionParams(path, position), ct).ConfigureAwait(false);
        var nodes = result switch
        {
            JsonArray a => a.OfType<JsonObject>().ToList(),
            JsonObject o => [o],
            _ => [],
        };
        var locations = new List<LspLocation>();
        foreach (var n in nodes)
        {
            // Location (uri, range) ou LocationLink (targetUri, targetSelectionRange).
            var uri = n["uri"]?.GetValue<string>() ?? n["targetUri"]?.GetValue<string>();
            var range = n["range"] ?? n["targetSelectionRange"] ?? n["targetRange"];
            if (uri is not null && range is not null && LspPaths.FromUri(uri) is { } local)
                locations.Add(new LspLocation(local, ParseRange(range)));
        }
        return locations;
    }

    public async Task<IReadOnlyList<LspTextEdit>> FormatAsync(string path, int tabSize, bool insertSpaces, CancellationToken ct = default)
    {
        if (!Capabilities.Formatting)
            return [];
        var result = await _rpc.RequestAsync("textDocument/formatting", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = LspPaths.ToUri(path) },
            ["options"] = new JsonObject { ["tabSize"] = tabSize, ["insertSpaces"] = insertSpaces },
        }, ct).ConfigureAwait(false);
        return result is JsonArray edits
            ? edits.OfType<JsonObject>().Select(e => new LspTextEdit(ParseRange(e["range"]!), e["newText"]?.GetValue<string>() ?? "")).ToList()
            : [];
    }

    public async Task<string?> HoverAsync(string path, LspPosition position, CancellationToken ct = default)
    {
        if (!Capabilities.Hover)
            return null;
        var result = await _rpc.RequestAsync("textDocument/hover", PositionParams(path, position), ct).ConfigureAwait(false);
        var text = result?["contents"] switch
        {
            JsonValue v => v.GetValue<string>(),
            JsonObject o => o["value"]?.GetValue<string>(),
            JsonArray a => string.Join("\n", a.Select(x => x is JsonObject xo ? xo["value"]?.GetValue<string>() : x?.GetValue<string>())),
            _ => null,
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    public static LspRange ParseRange(JsonNode range) => new(ParsePosition(range["start"]), ParsePosition(range["end"]));

    private static LspPosition ParsePosition(JsonNode? p) => new(p?["line"]?.GetValue<int>() ?? 0, p?["character"]?.GetValue<int>() ?? 0);

    // ───────────── Messages du serveur ─────────────

    private void OnNotification(string method, JsonNode? parameters)
    {
        switch (method)
        {
            case "textDocument/publishDiagnostics":
                var uri = parameters?["uri"]?.GetValue<string>();
                if (uri is null || LspPaths.FromUri(uri) is not { } path)
                    return;
                var diagnostics = (parameters?["diagnostics"] as JsonArray)?.OfType<JsonObject>().Select(d => new LspDiagnostic(
                    ParseRange(d["range"]!),
                    (DiagnosticSeverity)(d["severity"]?.GetValue<int>() ?? 1),
                    d["message"]?.GetValue<string>() ?? string.Empty,
                    d["source"]?.GetValue<string>(),
                    d["code"]?.ToString())).ToList() ?? [];
                DiagnosticsPublished?.Invoke(path, diagnostics);
                break;
            case "window/showMessage":
                if ((parameters?["type"]?.GetValue<int>() ?? 4) <= 2 && parameters?["message"]?.GetValue<string>() is { } message)
                    ServerMessage?.Invoke(message);
                break;
        }
    }

    private JsonNode? OnServerRequest(string method, JsonNode? parameters) => method switch
    {
        // Pas de configuration propre : une valeur nulle par élément demandé.
        "workspace/configuration" => new JsonArray(((parameters?["items"] as JsonArray)?.Select(_ => (JsonNode?)null) ?? []).ToArray()),
        "workspace/workspaceFolders" => new JsonArray(new JsonObject { ["uri"] = LspPaths.ToUri(RootPath), ["name"] = Path.GetFileName(RootPath) }),
        _ => null, // window/workDoneProgress/create, client/registerCapability… : acceptés sans effet
    };

    public async ValueTask DisposeAsync()
    {
        if (!_rpc.IsClosed)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await _rpc.RequestAsync("shutdown", null, cts.Token).ConfigureAwait(false);
                await _rpc.NotifyAsync("exit", null).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // serveur déjà arrêté ou ne répondant pas : arrêt forcé ci-dessous
            }
        }
        await _rpc.DisposeAsync().ConfigureAwait(false);
        if (_process is not null)
        {
            try
            {
                if (!_process.WaitForExit(2000))
                    _process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            _process.Dispose();
        }
    }
}

/// <summary>Conversion entre chemins locaux et URI <c>file://</c>.</summary>
public static class LspPaths
{
    public static string ToUri(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;

    public static string? FromUri(string uri)
    {
        // Certains serveurs encodent le deux-points du lecteur (file:///c%3A/...) : on le décode avant l'analyse.
        if (uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            uri = System.Text.RegularExpressions.Regex.Replace(uri, "^(file:///[A-Za-z])%3[Aa]", "$1:");
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || !u.IsFile)
            return null;
        return Path.GetFullPath(u.LocalPath);
    }
}
