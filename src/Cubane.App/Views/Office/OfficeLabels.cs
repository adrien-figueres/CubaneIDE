using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Cubane.App.ViewModels;
using Cubane.Core.Office;

namespace Cubane.App.Views.Office;

/// <summary>
/// Étiquettes posées sur la scène : nom de la conversation et état écrit. Dessinées par Avalonia pour rester nettes ;
/// les plus utiles passent d'abord et une étiquette qui en recouvrirait une autre n'est pas affichée.
/// </summary>
internal sealed class OfficeLabels : Control
{
    private const double TitleWidth = 210;
    private static readonly Typeface Strong = new(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
    private readonly Dictionary<(string Text, bool Strong, double Size, IBrush Brush), FormattedText> _texts = [];
    private readonly List<(Rect Area, string Id)> _shown = [];

    public OfficeViewModel? Office { get; set; }
    public OfficeNavigator? Camera { get; set; }
    public string? HoveredId { get; set; }

    public OfficeLabels()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Services.ThemeManager.ThemeApplied += OnTheme;
        DetachedFromVisualTree += (_, _) => Services.ThemeManager.ThemeApplied -= OnTheme;
    }

    private void OnTheme(object? sender, EventArgs e) { _texts.Clear(); InvalidateVisual(); }

    /// <summary>Personne dont l'étiquette est sous ce point.</summary>
    public string? HitTestLabel(Point point) => _shown.Where(s => s.Area.Contains(point)).Select(s => s.Id).FirstOrDefault();

    public override void Render(DrawingContext context)
    {
        _shown.Clear();
        if (Office is not { } office || Camera is not { } camera || Bounds.Width < 10 || Bounds.Height < 10) return;
        if (_texts.Count > 600) _texts.Clear();
        var aspect = (float)(Bounds.Width / Bounds.Height);
        var above = camera.Mode == OfficeViewMode.Overview;
        var taken = new List<Rect>();
        var eye = new Vector2(camera.Eye.X, camera.Eye.Z);

        Point? At(Vector3 p) => camera.Project(p, aspect) is { } v && Math.Abs(v.X) < 1.1 && Math.Abs(v.Y) < 1.1
            ? new Point((v.X + 1) / 2 * Bounds.Width, (1 - v.Y) / 2 * Bounds.Height) : null;

        // Les noms des pièces d'abord : ils servent de repères. À pied, ce sont les enseignes au-dessus des portes.
        if (camera.Overhead > 0.6f)
            foreach (var room in office.Plan.Rooms)
            {
                var edge = room.North ? room.Area.MinZ : room.Area.MaxZ;
                if (At(new(room.Area.Center.X, 0.4f, edge + (room.North ? -0.9f : 0.9f))) is not { } p) continue;
                var name = Text(office.RoomNames.GetValueOrDefault(room.Key) ?? string.Empty, true, 13.5, "CubaneTextBrush", 190);
                var area = new Rect(p.X - name.Width / 2 - 10, p.Y - name.Height / 2 - 4, name.Width + 20, name.Height + 8);
                if (taken.Any(t => t.Intersects(area))) continue;
                taken.Add(area);
                context.DrawRectangle(Find("CubanePopupBrush"), new Pen(Find("CubaneBorderBrush")), area, 7, 7);
                context.DrawText(name, new Point(area.X + 10, area.Y + 4));
            }

        var candidates = new List<(int Rank, float Distance, OfficeSeat Seat, OfficeWorker Worker)>();
        foreach (var seat in office.Plan.Rooms.SelectMany(r => r.Seats))
        {
            if (seat.Agent is null || !office.Workers.TryGetValue(seat.Agent.Id, out var worker)) continue;
            var selected = office.Selected?.Id == worker.Id;
            var rank = selected ? 0 : HoveredId == worker.Id ? 1 : worker.IsWorking ? 2 : worker.IsWaiting ? 3 : 4;
            var distance = Vector3.Distance(camera.Eye, new(seat.Chair.X, 1, seat.Chair.Y));
            if (above ? rank == 4 && camera.Distance > 15 : distance > (rank < 4 ? 16 : 8) || !office.Plan.CanSee(eye, seat.Chair)) continue;
            candidates.Add((rank, distance, seat, worker));
        }
        foreach (var (rank, _, seat, worker) in candidates.OrderBy(c => c.Rank).ThenBy(c => c.Distance))
        {
            if (At(new(seat.Chair.X, worker.IsWaiting ? 1.86f : 1.62f, seat.Chair.Y)) is not { } p) continue;
            var title = Text(worker.Title, true, 12.5, "CubaneTextBrush", TitleWidth);
            var (fill, ink) = worker.State switch
            {
                OfficeAgentState.Working => ("CubaneRunningStatusBrush", "CubaneRunningStatusTextBrush"),
                OfficeAgentState.Waiting => ("CubaneWarningBrush", "CubaneWarningTextBrush"),
                _ => ("CubaneStatusBrush", "CubaneMutedBrush"),
            };
            var word = worker.State switch { OfficeAgentState.Working => "Au travail", OfficeAgentState.Waiting => "À lire", _ => "En pause" };
            var state = Text(worker.Helpers.Count > 0 ? $"{word} · {worker.Helpers.Count} sous-agent{(worker.Helpers.Count > 1 ? "s" : "")}" : word, true, 10.5, ink, TitleWidth);
            var width = Math.Max(title.Width, state.Width + 10) + 18;
            var height = title.Height + state.Height + 14;
            var area = new Rect(Math.Round(Math.Clamp(p.X - width / 2, 4, Math.Max(4, Bounds.Width - width - 4))), Math.Round(p.Y - height - 6), width, height);
            if (rank > 1 && taken.Any(t => t.Intersects(area)))
            {
                // Pas la place pour le nom : l'état seul reste visible.
                var small = new Rect(Math.Round(p.X - state.Width / 2 - 6), Math.Round(p.Y - state.Height - 6), state.Width + 12, state.Height + 4);
                if (rank > 3 || taken.Any(t => t.Intersects(small))) continue;
                taken.Add(small);
                _shown.Add((small, worker.Id));
                context.DrawRectangle(Find(fill), new Pen(Find("CubaneBorderBrush")), small, 6, 6);
                context.DrawText(state, new Point(small.X + 6, small.Y + 2));
                continue;
            }
            taken.Add(area);
            _shown.Add((area, worker.Id));
            context.DrawRectangle(Find("CubanePopupBrush"), new Pen(Find(rank <= 1 ? "CubaneAccentBrush" : "CubaneBorderBrush"), rank == 0 ? 2 : 1), area, 7, 7);
            context.DrawText(title, new Point(area.X + 9, area.Y + 4));
            var chip = new Rect(area.X + 8, area.Y + title.Height + 6, state.Width + 10, state.Height + 2);
            context.DrawRectangle(Find(fill), null, chip, 5, 5);
            context.DrawText(state, new Point(chip.X + 5, chip.Y + 1));
        }
    }

    private IBrush Find(string key) => this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Gray;

    private FormattedText Text(string text, bool strong, double size, string brush, double width)
    {
        var key = (text, strong, size, Find(brush));
        if (_texts.TryGetValue(key, out var known)) return known;
        var made = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, strong ? Strong : Typeface.Default, size, key.Item4)
        { MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        return _texts[key] = made;
    }
}
