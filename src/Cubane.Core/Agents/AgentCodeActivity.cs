using System.Text.Json;
using Cubane.Core.Workspace;

namespace Cubane.Core.Agents;

public enum CodeActionKind { Read, Write, Create, Delete, Command, Search, Change }
public enum CodeActionState { Running, Completed, Failed, Unconfirmed, Observed }
public sealed record AgentCodeAction(CodeActionKind Operation, string? Path, string Summary, int Line = 1);
public sealed record CodeActivityRow(string Key, string Source, AgentCodeAction Action, CodeActionState State,
    DateTimeOffset Time, string? ParentId = null, string? Warning = null);

/// <summary>Normalise seulement les champs structurés connus, sans déduire les effets d'une commande shell.</summary>
public static class AgentCodeActions
{
    public static IReadOnlyList<AgentCodeAction> Describe(ToolCallEvent call)
    {
        try
        {
            using var json = JsonDocument.Parse(call.InputJson);
            var input = json.RootElement;
            if (input.ValueKind != JsonValueKind.Object) return [];
            if (Text(input, "type") == "file_change") return FileChanges(input);
            var operation = call.Name switch
            {
                "Read" => CodeActionKind.Read,
                "Edit" or "MultiEdit" or "NotebookEdit" => CodeActionKind.Write,
                "Write" => CodeActionKind.Write, // Write peut écraser un fichier : ne pas annoncer une création.
                "Bash" or "Commande" => CodeActionKind.Command,
                "Grep" or "Glob" => CodeActionKind.Search,
                _ => (CodeActionKind?)null,
            };
            if (operation is null) return [];
            var path = Text(input, "file_path") ?? Text(input, "notebook_path");
            var line = input.TryGetProperty("offset", out var offset) && offset.ValueKind == JsonValueKind.Number && offset.TryGetInt32(out var n) && n > 0 ? n : 1;
            if (path?.Length > 4096) path = null;
            return [new(operation.Value, path, Limit(call.Summary), line)];
        }
        catch (JsonException) { return []; }
    }

    public static IReadOnlyList<AgentCodeAction> FileChanges(JsonElement input)
    {
        if (!input.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array) return [];
        var actions = new List<AgentCodeAction>();
        foreach (var item in changes.EnumerateArray().Take(100))
        {
            var path = Text(item, "path");
            if (path is null || path.Length > 4096) continue;
            var kind = Text(item, "kind") switch { "add" => CodeActionKind.Create, "delete" => CodeActionKind.Delete, _ => CodeActionKind.Write };
            actions.Add(new(kind, path, path));
        }
        return actions;
    }

    private static string? Text(JsonElement element, string key) => element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static string Limit(string text) => text.Length <= 300 ? text : text[..300] + "…";
}

/// <summary>Réducteur incrémental par tour, reconstruit aussi depuis les historiques anciens.</summary>
public sealed class AgentCodeActivity
{
    public const int MaxRows = 200;
    private readonly List<CodeActivityRow> _rows = [];
    private readonly Dictionary<string, string?> _parents = new();
    public IReadOnlyList<CodeActivityRow> Rows => _rows;
    public bool Limited { get; private set; }
    public string? MonitorWarning { get; private set; }
    public string? ConflictWarning { get; private set; }
    public string? FinalSummary { get; private set; }

    public bool Apply(AgentEvent e)
    {
        switch (e)
        {
            case CodeActionProgressEvent progress:
                _rows.RemoveAll(row => row.Key.StartsWith($"cli:{progress.ToolCallId}:", StringComparison.Ordinal));
                for (var i = 0; i < progress.Actions.Count; i++) Put(new($"cli:{progress.ToolCallId}:{i}", "CLI", progress.Actions[i],
                    CodeActionState.Running, e.Time, _parents.GetValueOrDefault(progress.ToolCallId)));
                return progress.Actions.Count > 0;
            case ToolCallEvent call:
                if (_parents.Count < 2000) _parents[call.Id] = call.ParentToolUseId;
                var actions = AgentCodeActions.Describe(call);
                for (var i = 0; i < actions.Count; i++) Put(new($"cli:{call.Id}:{i}", "CLI", actions[i], CodeActionState.Running, e.Time, call.ParentToolUseId));
                return actions.Count > 0;
            case ToolResultEvent result:
                if (result.CodeActions is { } updated)
                {
                    _rows.RemoveAll(row => row.Key.StartsWith($"cli:{result.ToolCallId}:", StringComparison.Ordinal));
                    for (var i = 0; i < updated.Count; i++) Put(new($"cli:{result.ToolCallId}:{i}", "CLI", updated[i],
                        result.IsError ? CodeActionState.Failed : CodeActionState.Completed, e.Time, _parents.GetValueOrDefault(result.ToolCallId)));
                }
                var changed = false;
                for (var i = 0; i < _rows.Count; i++)
                    if (_rows[i].Key.StartsWith($"cli:{result.ToolCallId}:", StringComparison.Ordinal))
                    { _rows[i] = _rows[i] with { State = result.IsError ? CodeActionState.Failed : CodeActionState.Completed }; changed = true; }
                return changed || result.CodeActions is not null;
            case WorkspaceObservedEvent observation:
                if (observation.Warning is not null) MonitorWarning = observation.Warning;
                if (observation.Path is { } path)
                    Put(new("disk:" + path, "Disque", new(Kind(observation.Change), path, path), CodeActionState.Observed, e.Time,
                        Warning: observation.ConcurrentSessions.Count > 0 ? "Attribution incertaine : " + string.Join(", ", observation.ConcurrentSessions) : "Auteur non déterminé"));
                return true;
            case ConcurrentFileEvent conflict:
                ConflictWarning = "Ciblage simultané signalé pendant ce tour : " + conflict.Path + " · " + string.Join(", ", conflict.Sessions);
                Put(new("conflict:" + conflict.Path, "Concurrence", new(CodeActionKind.Write, conflict.Path, conflict.Path), CodeActionState.Unconfirmed,
                    e.Time, Warning: "Fichier également ciblé par : " + string.Join(", ", conflict.Sessions)));
                return true;
            case FilesChangedEvent files:
                FinalSummary = $"Bilan final : {files.Changes.Count} fichier(s) changé(s) dans le périmètre suivi." + (files.Truncated ? " Relevé partiel." : "");
                foreach (var file in files.Changes.Take(MaxRows))
                    Put(new("final:" + file.RelativePath, "Bilan", new(Kind(file.Kind), file.FullPath ?? file.RelativePath, file.RelativePath), CodeActionState.Observed, e.Time,
                        Warning: files.ConcurrentSessions.Count > 0 ? "Attribution incertaine" : "Changement constaté pendant le tour"));
                Limited |= files.Changes.Count > MaxRows;
                return true;
            default: return false;
        }
    }

    public void Finish()
    {
        for (var i = 0; i < _rows.Count; i++) if (_rows[i].State == CodeActionState.Running) _rows[i] = _rows[i] with { State = CodeActionState.Unconfirmed };
    }

    private void Put(CodeActivityRow row)
    {
        var index = _rows.FindIndex(r => r.Key == row.Key);
        if (index >= 0) { _rows[index] = row; return; }
        if (_rows.Count == MaxRows) { _rows.RemoveAt(0); Limited = true; }
        _rows.Add(row);
    }
    private static CodeActionKind Kind(FileChangeKind? kind) => kind switch
    { FileChangeKind.Created => CodeActionKind.Create, FileChangeKind.Deleted => CodeActionKind.Delete, null => CodeActionKind.Change, _ => CodeActionKind.Write };
}
