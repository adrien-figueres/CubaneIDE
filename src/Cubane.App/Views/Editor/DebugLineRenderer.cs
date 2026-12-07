using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Rendering;
using Cubane.App.ViewModels;

namespace Cubane.App.Views.Editor;

public sealed class DebugLineRenderer(Func<DocumentViewModel?> document) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Background;
    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        var doc = document(); if (doc is null || !textView.VisualLinesValid) return;
        foreach (var visual in textView.VisualLines)
        {
            var line = visual.FirstDocumentLine.LineNumber;
            var current = doc.DebugLine == line; var breakpoint = doc.BreakpointLines.Contains(line);
            if (!current && !breakpoint) continue;
            var rect = new Rect(0, visual.VisualTop - textView.ScrollOffset.Y, textView.Bounds.Width, visual.Height);
            drawingContext.DrawRectangle(new SolidColorBrush(current ? Color.Parse("#50D6A53D") : Color.Parse("#28D66060")), null, rect);
            drawingContext.DrawRectangle(new SolidColorBrush(current ? Color.Parse("#D6A53D") : Color.Parse("#D66060")), null, new Rect(0, rect.Y, 3, rect.Height));
        }
    }
}
