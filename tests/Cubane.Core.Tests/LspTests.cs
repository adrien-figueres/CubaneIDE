using System.IO.Pipes;
using System.Text.Json.Nodes;
using Cubane.Core.Lsp;

namespace Cubane.Core.Tests;

public class LspTests
{
    /// <summary>Serveur factice branché sur des tubes anonymes, qui répond comme un serveur LSP minimal.</summary>
    private sealed class FakeServer : IAsyncDisposable
    {
        private readonly AnonymousPipeServerStream _toClient = new(PipeDirection.Out);
        private readonly AnonymousPipeServerStream _fromClient = new(PipeDirection.In);
        public Stream ClientReads { get; }
        public Stream ClientWrites { get; }
        public JsonRpcConnection Server { get; }
        public List<string> Received { get; } = [];
        public string? LastText;

        public FakeServer(bool advanced = false)
        {
            ClientReads = new AnonymousPipeClientStream(PipeDirection.In, _toClient.ClientSafePipeHandle);
            ClientWrites = new AnonymousPipeClientStream(PipeDirection.Out, _fromClient.ClientSafePipeHandle);
            Server = new JsonRpcConnection(_fromClient, _toClient);
            Server.RequestHandler = (method, p) =>
            {
                lock (Received) Received.Add(method);
                return method switch
                {
                    "initialize" => new JsonObject
                    {
                        ["capabilities"] = new JsonObject
                        {
                            ["completionProvider"] = new JsonObject { ["triggerCharacters"] = new JsonArray(".") },
                            ["definitionProvider"] = true,
                            ["documentFormattingProvider"] = true,
                            ["hoverProvider"] = false,
                            ["referencesProvider"] = advanced,
                            ["renameProvider"] = advanced,
                            ["documentSymbolProvider"] = advanced,
                            ["codeActionProvider"] = advanced ? new JsonObject { ["resolveProvider"] = true } : JsonValue.Create(false),
                        },
                        ["serverInfo"] = new JsonObject { ["name"] = "faux-serveur" },
                    },
                    "textDocument/completion" => new JsonObject
                    {
                        ["isIncomplete"] = false,
                        ["items"] = new JsonArray(
                            new JsonObject { ["label"] = "WriteLine", ["kind"] = 2, ["detail"] = "void Console.WriteLine()" },
                            new JsonObject { ["label"] = "Write", ["insertText"] = "Write" }),
                    },
                    "textDocument/definition" => new JsonArray(new JsonObject
                    {
                        ["targetUri"] = p!["textDocument"]!["uri"]!.GetValue<string>(),
                        ["targetSelectionRange"] = Range(3, 4, 3, 9),
                        ["targetRange"] = Range(3, 0, 5, 1),
                    }),
                    "textDocument/formatting" => new JsonArray(new JsonObject { ["range"] = Range(0, 0, 0, 3), ["newText"] = "int" }),
                    "textDocument/references" => new JsonArray(new JsonObject { ["uri"] = p!["textDocument"]!["uri"]!.GetValue<string>(), ["range"] = Range(1, 0, 1, 3) }),
                    "textDocument/documentSymbol" => new JsonArray(new JsonObject { ["name"] = "Classe", ["selectionRange"] = Range(0, 0, 0, 3),
                        ["children"] = new JsonArray(new JsonObject { ["name"] = "Méthode", ["selectionRange"] = Range(1, 0, 1, 3) }) }),
                    "textDocument/rename" => new JsonObject { ["changes"] = new JsonObject { [p!["textDocument"]!["uri"]!.GetValue<string>()] = new JsonArray(new JsonObject { ["range"] = Range(0, 0, 0, 3), ["newText"] = p["newName"]!.GetValue<string>() }) } },
                    "textDocument/codeAction" => new JsonArray(new JsonObject { ["title"] = "Corriger", ["data"] = new JsonObject { ["uri"] = p!["textDocument"]!["uri"]!.GetValue<string>() } }),
                    "codeAction/resolve" => new JsonObject { ["edit"] = new JsonObject { ["changes"] = new JsonObject { [p!["data"]!["uri"]!.GetValue<string>()] = new JsonArray(new JsonObject { ["range"] = Range(0, 0, 0, 3), ["newText"] = "fix" }) } } },
                    "shutdown" => null,
                    _ => null,
                };
            };
            Server.NotificationReceived += (method, p) =>
            {
                lock (Received) Received.Add(method);
                if (method is "textDocument/didOpen" or "textDocument/didChange")
                {
                    var uri = p!["textDocument"]!["uri"]!.GetValue<string>();
                    LastText = method == "textDocument/didOpen"
                        ? p["textDocument"]!["text"]!.GetValue<string>()
                        : p["contentChanges"]![0]!["text"]!.GetValue<string>();
                    _ = Server.NotifyAsync("textDocument/publishDiagnostics", new JsonObject
                    {
                        ["uri"] = uri,
                        ["diagnostics"] = new JsonArray(new JsonObject
                        {
                            ["range"] = Range(0, 0, 0, 3),
                            ["severity"] = 2,
                            ["message"] = $"longueur {LastText.Length}",
                            ["source"] = "faux",
                        }),
                    });
                }
            };
            Server.Start();
        }

        private static JsonObject Range(int l1, int c1, int l2, int c2) => new()
        {
            ["start"] = new JsonObject { ["line"] = l1, ["character"] = c1 },
            ["end"] = new JsonObject { ["line"] = l2, ["character"] = c2 },
        };

        public async ValueTask DisposeAsync()
        {
            await Server.DisposeAsync();
            _toClient.Dispose();
            _fromClient.Dispose();
        }
    }

    [Fact]
    public async Task AdvancedNavigationNegotiatesAndReceivesStructuredEdits()
    {
        await using var server = new FakeServer(advanced: true); using var dir = new TempDirectory();
        await using var client = await LanguageClient.ConnectAsync(server.ClientReads, server.ClientWrites, dir.Path, "csharp");
        var path = dir.File("a.cs"); await client.OpenAsync(path, "abc\ndef\n");
        Assert.True(client.Capabilities.References && client.Capabilities.Rename && client.Capabilities.Symbols && client.Capabilities.CodeActions);
        Assert.Equal(1, Assert.Single(await client.ReferencesAsync(path, new(0, 1))).Range.Start.Line);
        var symbols = await client.SymbolsAsync(path); Assert.Equal(2, symbols.Count); Assert.Contains("Méthode", symbols[1].Name);
        var renamed = Assert.Single(await client.RenameAsync(path, new(0, 1), "nouveau")); Assert.Equal("nouveau\ndef\n", LspEditing.ApplyChecked("abc\ndef\n", renamed.Edits));
        var action = Assert.Single(await client.CodeActionsAsync(path, new(new(0, 1), new(0, 1)), []));
        Assert.Equal("fix", Assert.Single((await client.ResolveEditsAsync(action))[0].Edits).NewText);
    }

    [Fact]
    public async Task Client_NegotiatesCapabilities_SyncsDocuments_AndReceivesDiagnostics()
    {
        await using var server = new FakeServer();
        using var dir = new TempDirectory();
        var file = dir.File("Program.cs");
        var client = await LanguageClient.ConnectAsync(server.ClientReads, server.ClientWrites, dir.Path, "csharp");

        Assert.True(client.Capabilities.Completion);
        Assert.True(client.Capabilities.Definition);
        Assert.True(client.Capabilities.Formatting);
        Assert.False(client.Capabilities.Hover);
        Assert.Equal(["."], client.Capabilities.CompletionTriggers);
        Assert.Equal("faux-serveur", client.ServerName);

        var diagnostics = new TaskCompletionSource<(string Path, IReadOnlyList<LspDiagnostic> List)>();
        client.DiagnosticsPublished += (p, d) => { if (d.Count > 0 && d[0].Message == "longueur 5") diagnostics.TrySetResult((p, d)); };

        await client.OpenAsync(file, "abc");
        await client.ChangeAsync(file, "abcde");
        var (path, list) = await diagnostics.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(Path.GetFullPath(file), path, ignoreCase: OperatingSystem.IsWindows());
        Assert.Equal(DiagnosticSeverity.Warning, list[0].Severity);
        Assert.Equal(new LspRange(new LspPosition(0, 0), new LspPosition(0, 3)), list[0].Range);
        Assert.Equal("abcde", server.LastText);
    }

    [Fact]
    public async Task Client_CompletionDefinitionAndFormatting()
    {
        await using var server = new FakeServer();
        using var dir = new TempDirectory();
        var file = dir.File("Program.cs");
        var client = await LanguageClient.ConnectAsync(server.ClientReads, server.ClientWrites, dir.Path, "csharp");
        await client.OpenAsync(file, "var x = 1;");

        var items = await client.CompletionAsync(file, new LspPosition(0, 2));
        Assert.Equal(["WriteLine", "Write"], items.Select(i => i.Label));
        Assert.Equal("void Console.WriteLine()", items[0].Detail);

        var locations = await client.DefinitionAsync(file, new LspPosition(0, 2));
        var location = Assert.Single(locations);
        Assert.Equal(new LspPosition(3, 4), location.Range.Start);

        var edits = await client.FormatAsync(file, 4, true);
        Assert.Equal("int", Assert.Single(edits).NewText);

        Assert.Null(await client.HoverAsync(file, new LspPosition(0, 0))); // non annoncé : pas de requête
        lock (server.Received)
            Assert.DoesNotContain("textDocument/hover", server.Received);

        await client.DisposeAsync();
        lock (server.Received)
            Assert.Contains("shutdown", server.Received);
    }

    [Fact]
    public void Uris_RoundTrip_IncludingSpacesAndEncodedDriveColon()
    {
        using var dir = new TempDirectory();
        var file = Path.Combine(dir.Path, "dossier avec espaces", "é.cs");
        var uri = LspPaths.ToUri(file);
        Assert.StartsWith("file://", uri);
        Assert.Equal(file, LspPaths.FromUri(uri), ignoreCase: OperatingSystem.IsWindows());
        if (OperatingSystem.IsWindows())
        {
            var vscodeStyle = "file:///" + char.ToLowerInvariant(file[0]) + "%3A" + file[2..].Replace('\\', '/').Replace(" ", "%20");
            Assert.Equal(file, LspPaths.FromUri(vscodeStyle), ignoreCase: true);
        }
        Assert.Null(LspPaths.FromUri("untitled:Untitled-1"));
    }

    [Fact]
    public void Catalog_ResolvesByExtension_AndHonorsDisabledOverride()
    {
        Assert.Equal("csharp", LanguageServerCatalog.ForPath("a/B.cs")!.LanguageId);
        Assert.Equal("typescript", LanguageServerCatalog.ForPath("x.TSX")!.LanguageId);
        Assert.Null(LanguageServerCatalog.ForPath("notes.txt"));

        var cs = LanguageServerCatalog.ForPath("a.cs")!;
        Assert.Null(LanguageServerCatalog.Resolve(cs, new Dictionary<string, string> { ["csharp"] = "" }, out var reason));
        Assert.Contains("désactivé", reason);
        Assert.Null(LanguageServerCatalog.Resolve(cs, new Dictionary<string, string> { ["csharp"] = "outil-qui-n-existe-pas --stdio" }, out reason));
        Assert.Contains("introuvable", reason);

        Assert.Equal(["C:\\Program Files\\x\\srv.exe", "--stdio", "a b"],
            LanguageServerCatalog.SplitCommandLine("\"C:\\Program Files\\x\\srv.exe\" --stdio \"a b\""));
    }
}
