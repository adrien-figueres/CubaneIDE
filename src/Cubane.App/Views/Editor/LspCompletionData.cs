using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using Cubane.App.Services;
using Cubane.Core.Lsp;

namespace Cubane.App.Views.Editor;

/// <summary>Proposition de complétion d'un serveur de langage, affichée dans la fenêtre de complétion d'AvaloniaEdit.</summary>
public sealed class LspCompletionData(LspCompletionItem item) : ICompletionData
{
    public LspCompletionItem Item { get; } = item;

    public IImage? Image => null;

    /// <summary>Texte utilisé pour le filtrage par le préfixe saisi.</summary>
    public string Text => Item.Label;

    public object Content => Item.Label;

    public object? Description => string.IsNullOrWhiteSpace(Item.Detail) ? null : Item.Detail;

    public double Priority => 0;

    /// <summary>Nom lu par les lecteurs d'écran.</summary>
    public override string ToString() => string.IsNullOrWhiteSpace(Item.Detail) ? Item.Label : $"{Item.Label} — {Item.Detail}";

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        var document = textArea.Document;
        if (Item.TextEdit is { } edit)
        {
            // La plage du serveur commence au début du mot ; elle s'étend jusqu'au texte saisi depuis la requête.
            var start = Math.Min(LanguageService.ToOffset(document, edit.Range.Start), completionSegment.Offset);
            var end = Math.Max(completionSegment.EndOffset, LanguageService.ToOffset(document, edit.Range.End));
            document.Replace(start, end - start, edit.NewText);
        }
        else
        {
            document.Replace(completionSegment, Item.InsertText);
        }
    }
}
