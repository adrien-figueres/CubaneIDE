using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Cubane.Core.Office;

namespace Cubane.App.Views.Office;

/// <summary>Ce qui est écrit sur un écran, ou sur une enseigne quand <see cref="State"/> est nul.</summary>
internal sealed record BoardContent(string Title, string Status, string Color, IReadOnlyList<string> Lines, OfficeAgentState? State);

/// <summary>
/// Planche d'images des écrans et des enseignes : le texte est dessiné par Avalonia, puis copié dans une texture.
/// Seules les cases dont le contenu change sont redessinées.
/// </summary>
internal sealed class OfficeBoards
{
    public const int CellWidth = 512, CellHeight = 320, Columns = 8, Rows = 8;
    public const int Width = CellWidth * Columns, Height = CellHeight * Rows;
    private static readonly Typeface Ui = new("Segoe UI, Inter, sans-serif", FontStyle.Normal, FontWeight.SemiBold);
    private static readonly Typeface Code = new("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace");

    private readonly Dictionary<string, (int Cell, BoardContent Content)> _cells = new(StringComparer.Ordinal);
    // Par case : un contenu remplacé avant l'envoi n'est dessiné qu'une fois.
    private readonly Dictionary<int, BoardContent> _pending = [];

    public static string RoomKey(string key) => "piece:" + key;
    public static string SeatKey(string id) => "poste:" + id;

    /// <summary>Remplace le contenu de la planche ; les premières entrées sont prioritaires quand la place manque.</summary>
    public void Update(IReadOnlyList<(string Key, BoardContent Content)> boards)
    {
        var wanted = boards.Take(Columns * Rows).ToList();
        var keys = wanted.Select(b => b.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in _cells.Keys.Where(k => !keys.Contains(k)).ToList()) _cells.Remove(gone);
        var free = new Queue<int>(Enumerable.Range(0, Columns * Rows).Except(_cells.Values.Select(c => c.Cell)));
        foreach (var (key, content) in wanted)
        {
            var known = _cells.TryGetValue(key, out var old);
            if (known && Same(old.Content, content)) continue;
            var cell = known ? old.Cell : free.Dequeue();
            _cells[key] = (cell, content);
            _pending[cell] = content;
        }
    }

    /// <summary>La texture a été recréée : tout est à renvoyer.</summary>
    public void Invalidate()
    {
        foreach (var (cell, content) in _cells.Values) _pending[cell] = content;
    }

    public bool HasPending => _pending.Count > 0;

    /// <summary>Dessine la prochaine case à envoyer.</summary>
    public (int X, int Y, byte[] Rgba) Take()
    {
        var (cell, content) = _pending.First();
        _pending.Remove(cell);
        return (cell % Columns * CellWidth, cell / Columns * CellHeight, Draw(content));
    }

    public Vector4? Area(string key)
    {
        if (!_cells.TryGetValue(key, out var found)) return null;
        float x = found.Cell % Columns * CellWidth, y = found.Cell / Columns * CellHeight;
        var height = found.Content.State is null ? CellHeight / 2 : CellHeight;
        return new((x + 1) / Width, (y + 1) / Height, (x + CellWidth - 1) / Width, (y + height - 1) / Height);
    }

    private static bool Same(BoardContent a, BoardContent b) =>
        a.Title == b.Title && a.Status == b.Status && a.Color == b.Color && a.State == b.State && a.Lines.SequenceEqual(b.Lines);

    private static byte[] Draw(BoardContent content)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(CellWidth, CellHeight));
        using (var dc = bitmap.CreateDrawingContext())
        {
            if (content.State is null) DrawSign(dc, content); else DrawScreen(dc, content);
        }
        var stride = CellWidth * 4;
        var bytes = new byte[stride * CellHeight];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(0, 0, CellWidth, CellHeight), handle.AddrOfPinnedObject(), bytes.Length, stride); }
        finally { handle.Free(); }
        if (bitmap.Format != PixelFormat.Rgba8888)
            for (var i = 0; i < bytes.Length; i += 4) (bytes[i], bytes[i + 2]) = (bytes[i + 2], bytes[i]);
        return bytes;
    }

    private static FormattedText Text(string text, Typeface face, double size, IBrush brush, double width, int lines) =>
        new(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, brush)
        { MaxTextWidth = width, MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis };

    private static void DrawSign(DrawingContext dc, BoardContent content)
    {
        dc.FillRectangle(new SolidColorBrush(Color.Parse("#22242B")), new Rect(0, 0, CellWidth, CellHeight));
        dc.FillRectangle(new SolidColorBrush(Color.Parse(content.Color)), new Rect(0, 0, 14, CellHeight / 2));
        var title = Text(content.Title, Ui, 52, Brushes.White, CellWidth - 60, 1);
        dc.DrawText(title, new Point(38, content.Status.Length > 0 ? 22 : 80 - title.Height / 2));
        if (content.Status.Length > 0)
            dc.DrawText(Text(content.Status, Ui, 28, new SolidColorBrush(Color.Parse("#BFC4CF")), CellWidth - 60, 1), new Point(38, 98));
    }

    private static void DrawScreen(DrawingContext dc, BoardContent content)
    {
        var idle = content.State == OfficeAgentState.Idle;
        dc.FillRectangle(new SolidColorBrush(Color.Parse(idle ? "#15161A" : "#1B1D24")), new Rect(0, 0, CellWidth, CellHeight));
        dc.FillRectangle(new SolidColorBrush(Color.Parse(content.Color), idle ? 0.45 : 1), new Rect(0, 0, CellWidth, 8));
        var ink = new SolidColorBrush(Colors.White, idle ? 0.55 : 0.96);
        var soft = new SolidColorBrush(Color.Parse("#AEB6C6"), idle ? 0.6 : 1);
        var title = Text(content.Title, Ui, 28, ink, CellWidth - 48, 2);
        dc.DrawText(title, new Point(24, 24));
        var y = 34 + title.Height;
        var status = content.State == OfficeAgentState.Waiting ? new SolidColorBrush(Color.Parse("#F2C579")) : soft;
        dc.DrawText(Text(content.Status, Ui, 20, status, CellWidth - 48, 1), new Point(24, y));
        y += 38;
        dc.FillRectangle(new SolidColorBrush(Colors.White, 0.12), new Rect(24, y, CellWidth - 48, 1.5));
        y += 12;
        // Les plus récentes d'abord, tant qu'il reste de la place.
        foreach (var line in content.Lines)
        {
            if (y > CellHeight - 30) break;
            dc.DrawText(Text(line, Code, 18, soft, CellWidth - 48, 1), new Point(24, y));
            y += 27;
        }
    }
}
