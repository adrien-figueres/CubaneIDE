using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Cubane.App.Services;
using Cubane.Core.Lsp;

namespace Cubane.App.Views.Editor;

/// <summary>Soulignement ondulé des diagnostics du serveur de langage sous le texte concerné.</summary>
public sealed class DiagnosticRenderer(Func<DiagnosticSeverity, IBrush> brushFor) : IBackgroundRenderer
{
    private IReadOnlyList<LspDiagnostic> _diagnostics = [];

    public KnownLayer Layer => KnownLayer.Selection;

    public void SetDiagnostics(IReadOnlyList<LspDiagnostic> diagnostics) => _diagnostics = diagnostics;

    /// <summary>Segment couvert par un diagnostic ; une plage vide est étendue au caractère suivant (ou précédent en fin de ligne).</summary>
    public static TextSegment? SegmentOf(TextDocument document, LspDiagnostic diagnostic)
    {
        if (document.TextLength == 0)
            return null;
        var start = LanguageService.ToOffset(document, diagnostic.Range.Start);
        var end = LanguageService.ToOffset(document, diagnostic.Range.End);
        if (end <= start)
        {
            var line = document.GetLineByOffset(start);
            if (start < line.EndOffset)
                end = start + 1;
            else if (start > line.Offset)
                start--;
            else
                return null; // ligne vide : rien à souligner
            end = Math.Max(end, start + 1);
        }
        return new TextSegment { StartOffset = start, EndOffset = end };
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_diagnostics.Count == 0 || textView.Document is not { } document || !textView.VisualLinesValid)
            return;
        var visible = textView.VisualLines;
        if (visible.Count == 0)
            return;
        var firstOffset = visible[0].FirstDocumentLine.Offset;
        var lastOffset = visible[^1].LastDocumentLine.EndOffset;

        // Les moins graves d'abord : une erreur reste visible par-dessus un avertissement au même endroit.
        foreach (var diagnostic in _diagnostics.OrderByDescending(d => d.Severity))
        {
            if (SegmentOf(document, diagnostic) is not { } segment || segment.EndOffset < firstOffset || segment.StartOffset > lastOffset)
                continue;
            var pen = new Pen(brushFor(diagnostic.Severity), 1);
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                drawingContext.DrawGeometry(null, pen, Wave(rect));
        }
    }

    private static StreamGeometry Wave(Rect rect)
    {
        const double step = 2.5;
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        var y = rect.Bottom - 1;
        var x = rect.Left;
        context.BeginFigure(new Point(x, y), false);
        var up = true;
        while (x < rect.Right)
        {
            x = Math.Min(x + step, rect.Right);
            context.LineTo(new Point(x, up ? y - step : y));
            up = !up;
        }
        context.EndFigure(false);
        return geometry;
    }
}
