using Avalonia.Controls;
using Cubane.App.ViewModels;
using Cubane.App.Services;
using Cubane.Core.Lsp;

namespace Cubane.App.Views;

public partial class EditorView
{
    public void FindReferences() => _ = AdvancedAsync("references");
    public void FindSymbols() => _ = AdvancedAsync("symbols");
    public void RenameSymbol() => _ = AdvancedAsync("rename");
    public void CorrectCode() => _ = AdvancedAsync("actions");

    private async Task AdvancedAsync(string operation)
    {
        if (await ReadyAsync(true) is not { } ready || TopLevel.GetTopLevel(this) is not Window owner || owner.DataContext is not MainWindowViewModel vm) return;
        try
        {
            var client = ready.Client;
            var supported = operation switch { "references" => client.Capabilities.References, "symbols" => client.Capabilities.Symbols, "rename" => client.Capabilities.Rename, _ => client.Capabilities.CodeActions };
            if (!supported) { ready.Language.ReportStatus("Cette fonction n’est pas proposée par le serveur de langage installé."); return; }
            var text = ready.Doc.Document.Text; var position = LanguageService.ToLsp(ready.Doc.Document, Editor.TextArea.Caret.Offset);
            await client.ChangeAsync(ready.Path, text);
            if (operation is "references" or "symbols")
            {
                var symbols = operation == "symbols" ? await client.SymbolsAsync(ready.Path, NewRequest()) :
                    (await client.ReferencesAsync(ready.Path, position, NewRequest())).Select(l => new LspSymbol(Path.GetFileName(l.Path), l)).ToList();
                if (symbols.Count == 0) { ready.Language.ReportStatus("Aucun résultat fourni par le serveur."); return; }
                var index = await DialogWindow.ShowListAsync(owner, operation == "symbols" ? "Symboles du document" : "Références du symbole", $"{symbols.Count} résultat(s), au plus 1 000.",
                    symbols.Select(s => $"{s.Name} · {s.Location.Path}:{s.Location.Range.Start.Line + 1}").ToList(), "Ouvrir");
                if (index >= 0) await vm.GoToAsync(symbols[index].Location.Path, symbols[index].Location.Range.Start.Line + 1, symbols[index].Location.Range.Start.Character + 1);
                return;
            }
            IReadOnlyList<LspFileEdits> edits;
            if (operation == "rename")
            {
                var answer = await DialogWindow.ShowAsync(owner, "Renommer le symbole", "Nouveau nom (le serveur vérifie sa validité) :", ["Prévisualiser", "Annuler"], defaultIndex: 0, input: "",
                    validate: value => string.IsNullOrWhiteSpace(value) || value.Length > 256 ? "Saisissez un nom de 1 à 256 caractères." : null);
                if (answer.Index != 0 || answer.Input is null) return;
                if (ready.Doc.Document.Text != text) throw new IOException("Le document a changé pendant la saisie. Relancez le renommage.");
                edits = await client.RenameAsync(ready.Path, position, answer.Input, NewRequest());
            }
            else
            {
                var actions = await client.CodeActionsAsync(ready.Path, new(position, position), ready.Language.Problems.Where(p => p.Path == ready.Path).Select(p => p.Diagnostic).ToList(), NewRequest());
                if (actions.Count == 0) { ready.Language.ReportStatus("Aucune correction proposée à cet endroit."); return; }
                var index = await DialogWindow.ShowListAsync(owner, "Corrections et refactorisations", "Choisissez une action textuelle à prévisualiser.", actions.Select(a => a.Title).ToList(), "Prévisualiser");
                if (index < 0) return;
                edits = await client.ResolveEditsAsync(actions[index], NewRequest());
            }
            if (ready.Doc.Document.Text != text) throw new IOException("Le document a changé pendant la requête. Relancez l’action.");
            await WorkspaceEditPreviewWindow.ApplyAsync(owner, vm, client, edits);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException or JsonRpcException or ArgumentException or System.Text.Json.JsonException)
        { ready.Language.ReportStatus("Action impossible : " + ex.Message); }
    }
}
