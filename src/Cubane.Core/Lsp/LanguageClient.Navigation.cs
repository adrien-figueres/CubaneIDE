using System.Text.Json.Nodes;

namespace Cubane.Core.Lsp;

public sealed record LspSymbol(string Name, LspLocation Location);
public sealed record LspFileEdits(string Path, int? Version, IReadOnlyList<LspTextEdit> Edits);
public sealed record LspCodeAction(string Title, JsonObject Data);

public sealed partial class LanguageClient
{
    public int? VersionOf(string path) { lock (_lock) return _versions.TryGetValue(path, out var version) ? version : null; }
    public async Task<IReadOnlyList<LspLocation>> ReferencesAsync(string path, LspPosition position, CancellationToken ct = default)
    {
        if (!Capabilities.References) return [];
        var parameters = PositionParams(path, position); parameters["context"] = new JsonObject { ["includeDeclaration"] = true };
        var result = await _rpc.RequestAsync("textDocument/references", parameters, ct);
        return result is JsonArray array ? array.OfType<JsonObject>().Where(o => o["uri"] is not null && o["range"] is not null)
            .Select(o => new LspLocation(LspPaths.FromUri(o["uri"]!.GetValue<string>())!, ParseRange(o["range"]!))).Where(l => l.Path is not null).Take(1000).ToList() : [];
    }
    public async Task<IReadOnlyList<LspSymbol>> SymbolsAsync(string path, CancellationToken ct = default)
    {
        if (!Capabilities.Symbols) return [];
        var result = await _rpc.RequestAsync("textDocument/documentSymbol", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = LspPaths.ToUri(path) } }, ct);
        var symbols = new List<LspSymbol>();
        void Read(JsonArray array, string prefix, int depth)
        {
            if (depth > 32) return;
            foreach (var item in array.OfType<JsonObject>())
            {
                if (symbols.Count >= 1000) return;
                var name = prefix + (item["name"]?.GetValue<string>() ?? "?");
                var range = item["selectionRange"] ?? item["range"] ?? item["location"]?["range"];
                var target = item["location"]?["uri"] is JsonValue uri ? LspPaths.FromUri(uri.GetValue<string>()) : path;
                if (range is not null && target is not null) symbols.Add(new(name, new(target, ParseRange(range))));
                if (item["children"] is JsonArray children) Read(children, name + " › ", depth + 1);
            }
        }
        if (result is JsonArray array) Read(array, "", 0);
        return symbols;
    }
    public async Task<IReadOnlyList<LspFileEdits>> RenameAsync(string path, LspPosition position, string name, CancellationToken ct = default)
    {
        if (!Capabilities.Rename) throw new InvalidOperationException("Le serveur ne propose pas de renommage.");
        var parameters = PositionParams(path, position); parameters["newName"] = name;
        return ParseWorkspaceEdit(await _rpc.RequestAsync("textDocument/rename", parameters, ct));
    }
    public async Task<IReadOnlyList<LspCodeAction>> CodeActionsAsync(string path, LspRange range, IReadOnlyList<LspDiagnostic> diagnostics, CancellationToken ct = default)
    {
        if (!Capabilities.CodeActions) return [];
        JsonObject Position(LspPosition p) => new() { ["line"] = p.Line, ["character"] = p.Character };
        var result = await _rpc.RequestAsync("textDocument/codeAction", new JsonObject
        {
            ["textDocument"] = new JsonObject { ["uri"] = LspPaths.ToUri(path) },
            ["range"] = new JsonObject { ["start"] = Position(range.Start), ["end"] = Position(range.End) },
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray(diagnostics.Take(100).Select(d => (JsonNode)new JsonObject
                { ["range"] = new JsonObject { ["start"] = Position(d.Range.Start), ["end"] = Position(d.Range.End) }, ["message"] = d.Message,
                    ["severity"] = (int)d.Severity, ["code"] = d.Code, ["source"] = d.Source }).ToArray()) },
        }, ct);
        return result is JsonArray array ? array.OfType<JsonObject>().Take(100).Select(o => new LspCodeAction(o["title"]?.GetValue<string>() ?? "Action", (JsonObject)o.DeepClone())).ToList() : [];
    }
    public async Task<IReadOnlyList<LspFileEdits>> ResolveEditsAsync(LspCodeAction action, CancellationToken ct = default)
    {
        var data = action.Data;
        if (data["edit"] is null && data["data"] is not null && Capabilities.ResolveCodeActions)
            data = await _rpc.RequestAsync("codeAction/resolve", data.DeepClone(), ct) as JsonObject ?? data;
        if (data["command"] is not null) throw new InvalidOperationException("Cette action nécessite une commande serveur ; seules les corrections textuelles sont prises en charge.");
        if (data["disabled"] is not null) throw new InvalidOperationException("Cette action est désactivée par le serveur.");
        return ParseWorkspaceEdit(data["edit"]);
    }
    public static IReadOnlyList<LspFileEdits> ParseWorkspaceEdit(JsonNode? edit)
    {
        var result = new List<LspFileEdits>();
        IReadOnlyList<LspTextEdit> Read(JsonArray edits) => edits.OfType<JsonObject>().Select(e => new LspTextEdit(ParseRange(e["range"] ?? throw new IOException("Plage LSP absente.")), e["newText"]?.GetValue<string>() ?? "")).ToList();
        if (edit?["changes"] is JsonObject changes)
            foreach (var pair in changes) if (pair.Value is JsonArray edits)
                result.Add(new(LspPaths.FromUri(pair.Key) ?? throw new IOException("URI non locale."), null, Read(edits)));
        if (edit?["documentChanges"] is JsonArray documents)
            foreach (var document in documents.OfType<JsonObject>())
            {
                if (document["kind"] is not null) throw new IOException("Les créations, déplacements et suppressions de fichiers LSP ne sont pas pris en charge.");
                var path = LspPaths.FromUri(document["textDocument"]?["uri"]?.GetValue<string>() ?? "") ?? throw new IOException("URI LSP non locale.");
                result.Add(new(path, document["textDocument"]?["version"]?.GetValue<int>(), Read(document["edits"] as JsonArray ?? [])));
            }
        if (result.Count > 200 || result.Sum(r => r.Edits.Count) > 10_000) throw new IOException("Modification LSP trop volumineuse.");
        return result;
    }
}
