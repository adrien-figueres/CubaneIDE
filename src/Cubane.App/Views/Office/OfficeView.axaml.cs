using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.Core.Office;

namespace Cubane.App.Views.Office;

/// <summary>
/// Bureau des agents en 3D. La vue est créée à l'ouverture et retirée à la fermeture : fermée, elle ne coûte rien.
/// Ouverte, elle ne redessine que si quelqu'un travaille ou si la caméra bouge.
/// </summary>
public partial class OfficeView : UserControl
{
    private static readonly TimeSpan PeopleInterval = TimeSpan.FromMilliseconds(33);
    private readonly DispatcherTimer _data = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly HashSet<PhysicalKey> _keys = [];
    private OfficeViewModel? _office;
    private TimeSpan _last;
    private bool _looping, _attached, _framed, _run;
    private Point? _pressed, _dragged;
    private bool _panning, _moved;

    public OfficeView()
    {
        InitializeComponent();
        Labels.Camera = Scene.Camera;
        Scene.ShirtColor = id => _office?.Workers.GetValueOrDefault(id) is { } worker ? OfficePalette.ToVector(worker.Color) : new(0.5f);
        Scene.Ready += UpdateNotice;
        Scene.Failed += _ => Dispatcher.UIThread.Post(UpdateNotice);
        _data.Tick += (_, _) => { _office?.Refresh(); Wake(); };
        Surface.PointerPressed += OnPressed;
        Surface.PointerMoved += OnMoved;
        Surface.PointerReleased += OnReleased;
        Surface.PointerWheelChanged += OnWheel;
        Surface.PointerCaptureLost += (_, _) => _pressed = _dragged = null;
        Surface.PointerExited += (_, _) => Hover(null);
        Surface.DoubleTapped += (_, e) => { if (Hit(e.GetPosition(Surface)) is { } id) { _office?.Select(id); _office?.VisitCommand.Execute(null); } };
        LostFocus += (_, _) => _keys.Clear();
        SizeChanged += (_, _) => { Arrange(); Frame(); Wake(); };
        UpdateMode();
    }

    private float Aspect => Bounds.Height > 1 ? (float)(Bounds.Width / Bounds.Height) : 1.6f;

    /// <summary>Surface de rendu, pour les vérifications visuelles.</summary>
    internal OfficeSceneControl Renderer => Scene;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        ThemeManager.ThemeApplied += OnTheme;
        IncognitoMode.Current.PropertyChanged += OnIncognito;
        _data.Start();
        _office?.Refresh();
        Show(building: true);
        Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Input);
        // Sans contexte OpenGL, Avalonia n'appelle jamais le rendu : on finit par le dire.
        DispatcherTimer.RunOnce(UpdateNotice, TimeSpan.FromSeconds(4));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        _data.Stop();
        _keys.Clear();
        ThemeManager.ThemeApplied -= OnTheme;
        IncognitoMode.Current.PropertyChanged -= OnIncognito;
        Attach(null);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Attach(DataContext as OfficeViewModel);
    }

    private void Attach(OfficeViewModel? office)
    {
        if (_office is not null)
        {
            _office.Changed -= Show;
            _office.VisitRequested -= Visit;
            _office.PropertyChanged -= OnOfficeChanged;
        }
        _office = office;
        Labels.Office = office;
        if (office is null) return;
        office.Changed += Show;
        office.VisitRequested += Visit;
        office.PropertyChanged += OnOfficeChanged;
        if (_attached) { office.Refresh(); Show(building: true); }
    }

    private void OnOfficeChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(OfficeViewModel.Selected)) return;
        Arrange();
        Labels.InvalidateVisual();
    }
    private void OnTheme(object? sender, EventArgs e) => Show(building: true);
    private void OnIncognito(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => _office?.Refresh();

    /// <summary>Vue étroite : la fiche passe en bas, sur toute la largeur, et laisse voir la scène au-dessus.</summary>
    private void Arrange()
    {
        var narrow = Bounds.Width < 640;
        Card.Width = narrow ? double.NaN : 310;
        Card.HorizontalAlignment = narrow ? Avalonia.Layout.HorizontalAlignment.Stretch : Avalonia.Layout.HorizontalAlignment.Right;
        Card.VerticalAlignment = narrow ? Avalonia.Layout.VerticalAlignment.Bottom : Avalonia.Layout.VerticalAlignment.Top;
        Card.MaxHeight = narrow ? Math.Max(160, Bounds.Height * 0.48) : Math.Max(160, Bounds.Height - 24);
        Status.IsVisible = !(narrow && _office?.HasSelection == true);
    }

    // ───────────── Contenu ─────────────

    private void Show(bool building)
    {
        if (_office is not { } office || ThemeManager.Active is not { } theme) return;
        Scene.Camera.ReducedMotion = !office.AnimationsAllowed;
        Scene.Boards.Update(BuildBoards(office));
        Scene.Show(office.Plan, OfficePalette.From(theme), building);
        Frame();
        UpdateNotice();
        Labels.InvalidateVisual();
        Wake();
    }

    private static List<(string, BoardContent)> BuildBoards(OfficeViewModel office)
    {
        var boards = new List<(string, BoardContent)>();
        var accent = ThemeManager.Active!.Palette.Accent;
        foreach (var room in office.Plan.Rooms)
        {
            var count = room.Seats.Count(s => s.Agent is not null);
            var working = room.Seats.Count(s => s.Agent?.State == OfficeAgentState.Working);
            var status = working > 0 ? $"{working} au travail sur {count}" : count == 1 ? "1 agent" : $"{count} agents";
            boards.Add((OfficeBoards.RoomKey(room.Key), new(office.RoomNames.GetValueOrDefault(room.Key) ?? string.Empty, status, accent, [], null)));
        }
        foreach (var agent in office.Plan.Rooms.SelectMany(r => r.Seats).Select(s => s.Agent).OfType<OfficeAgent>()
                     .OrderBy(a => a.State switch { OfficeAgentState.Working => 0, OfficeAgentState.Waiting => 1, _ => 2 }).ThenByDescending(a => a.Updated))
            if (office.Workers.TryGetValue(agent.Id, out var w))
                boards.Add((OfficeBoards.SeatKey(agent.Id), new(w.Title, w.CurrentTodo ?? w.StateText, w.Color, w.RecentActions, w.State)));
        return boards;
    }

    /// <summary>Cadre le bâtiment à la première image utile : taille connue et pièces chargées.</summary>
    private void Frame()
    {
        if (_framed || _office is null || Bounds.Width < 10) return;
        Scene.Camera.Enter(_office.Plan, Aspect);
        _framed = !_office.IsEmpty;
    }

    private void UpdateNotice()
    {
        if (!_attached || _office is not { } office) return;
        var failed = Scene.Error is not null || !Scene.IsReady && _clock.Elapsed > TimeSpan.FromSeconds(3.5);
        Notice.IsVisible = failed || office.IsEmpty;
        NoticeTitle.Text = failed ? "La vue 3D n'est pas disponible" : "Personne au bureau";
        NoticeText.Text = failed
            ? (Scene.Error ?? "La carte graphique ne fournit pas OpenGL 3.3 ou OpenGL ES 3.") + " Les conversations restent accessibles dans la liste à gauche."
            : "Les conversations des quatorze derniers jours apparaissent ici, chacune à son poste, dans la pièce de son projet.";
    }

    // ───────────── Boucle d'animation ─────────────

    private bool IsWatched => _attached && IsEffectivelyVisible && TopLevel.GetTopLevel(this) is Window { WindowState: not WindowState.Minimized };

    private void Wake()
    {
        if (_looping || !IsWatched) return;
        _looping = true;
        _last = _clock.Elapsed;
        TopLevel.GetTopLevel(this)!.RequestAnimationFrame(_ => Step());
    }

    private void Step()
    {
        if (!IsWatched || _office is not { } office) { _looping = false; return; }
        var now = _clock.Elapsed;
        var seconds = (float)(now - _last).TotalSeconds;
        _last = now;
        var (move, turn) = ReadKeys();
        var camera = Scene.Camera;
        var driven = move != Vector2.Zero || turn != 0;
        camera.Update(seconds, move, turn, _run, office.Plan);
        var animated = office.AnimationsAllowed && office.Workers.Values.Any(w => w.State != OfficeAgentState.Idle || w.HasHelpers);
        if (animated) Scene.Time = (float)now.TotalSeconds;
        Scene.Redraw(people: animated);
        Labels.InvalidateVisual();

        if (driven || camera.IsMoving) TopLevel.GetTopLevel(this)!.RequestAnimationFrame(_ => Step());
        else if (animated) DispatcherTimer.RunOnce(() =>
        {
            // Un appui sur une touche pendant l'attente repart aussitôt au rythme de l'écran.
            if (_looping) Step();
        }, PeopleInterval);
        else _looping = false;
    }

    // ───────────── Clavier ─────────────

    // Touches physiques : ZQSD sur un clavier français et WASD ailleurs sont au même endroit.
    private (Vector2 Move, float Turn) ReadKeys()
    {
        float Axis(PhysicalKey plus, PhysicalKey minus) => (_keys.Contains(plus) ? 1 : 0) - (_keys.Contains(minus) ? 1 : 0);
        var forward = Axis(PhysicalKey.W, PhysicalKey.S) + Axis(PhysicalKey.ArrowUp, PhysicalKey.ArrowDown);
        return (new(Axis(PhysicalKey.D, PhysicalKey.A), Math.Clamp(forward, -1, 1)), Axis(PhysicalKey.ArrowRight, PhysicalKey.ArrowLeft));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // Un bouton ou la fiche garde ses propres touches ; les raccourcis de Cubane passent.
        if (e.Handled || _office is not { } office || (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0) return;
        _run = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.PhysicalKey)
        {
            case PhysicalKey.W or PhysicalKey.A or PhysicalKey.S or PhysicalKey.D
                or PhysicalKey.ArrowUp or PhysicalKey.ArrowDown or PhysicalKey.ArrowLeft or PhysicalKey.ArrowRight:
                _keys.Add(e.PhysicalKey);
                break;
            default:
                switch (e.Key)
                {
                    case Key.V: SetMode(Scene.Camera.Mode == OfficeViewMode.Walk ? OfficeViewMode.Overview : OfficeViewMode.Walk); break;
                    case Key.N: office.NextCommand.Execute(null); break;
                    case Key.Escape when office.HasSelection: office.CloseCardCommand.Execute(null); break;
                    case Key.Enter when office.HasSelection: office.OpenCommand.Execute(null); break;
                    case Key.Enter: office.Select(Ahead()); break;
                    default: return;
                }
                break;
        }
        e.Handled = true;
        Wake();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        _run = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (_keys.Remove(e.PhysicalKey)) e.Handled = true;
    }

    /// <summary>Personne en face, sinon la plus proche à portée de voix.</summary>
    private string? Ahead()
    {
        if (_office is not { } office) return null;
        var camera = Scene.Camera;
        if (office.Plan.Pick(camera.Eye, camera.Forward, camera.Mode == OfficeViewMode.Overview) is { } aimed) return aimed.Agent!.Id;
        if (camera.Mode == OfficeViewMode.Overview) return null;
        return office.Plan.Rooms.SelectMany(r => r.Seats).Where(s => s.Agent is not null && Vector2.Distance(s.Chair, camera.Position) < 3.5f && office.Plan.CanSee(camera.Position, s.Chair))
            .MinBy(s => Vector2.Distance(s.Chair, camera.Position))?.Agent!.Id;
    }

    // ───────────── Souris ─────────────

    private string? Hit(Point p)
    {
        if (_office is not { } office || Bounds.Width < 2) return null;
        if (Labels.HitTestLabel(p) is { } label) return label;
        var camera = Scene.Camera;
        var ray = camera.Ray((float)(p.X / Bounds.Width * 2 - 1), (float)(1 - p.Y / Bounds.Height * 2), Aspect);
        return office.Plan.Pick(camera.Eye, ray, camera.Mode == OfficeViewMode.Overview)?.Agent?.Id;
    }

    private void Hover(string? id)
    {
        if (Labels.HoveredId == id) return;
        Labels.HoveredId = id;
        Surface.Cursor = id is null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
        Labels.InvalidateVisual();
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        Focus();
        var point = e.GetCurrentPoint(Surface);
        _pressed = _dragged = point.Position;
        _moved = false;
        // Vue du dessus : le bouton gauche déplace le plan, le droit tourne autour. À pied : les deux tournent la tête.
        _panning = Scene.Camera.Mode == OfficeViewMode.Overview && point.Properties.IsLeftButtonPressed && !e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        e.Pointer.Capture(Surface);
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        var at = e.GetPosition(Surface);
        if (_dragged is not { } from || _pressed is not { } start || _office is not { } office)
        {
            Hover(Hit(at));
            return;
        }
        if (!_moved && Math.Abs(at.X - start.X) + Math.Abs(at.Y - start.Y) < 5) return;
        _moved = true;
        var delta = at - from;
        _dragged = at;
        if (_panning)
        {
            var scale = 2 * MathF.Tan(Scene.Camera.CurrentFieldOfView / 2) * Scene.Camera.Distance / (float)Bounds.Height;
            Scene.Camera.Pan((float)-delta.X * scale, (float)delta.Y * scale * 1.25f, office.Plan);
        }
        else Scene.Camera.Look((float)delta.X * 0.0042f, (float)delta.Y * 0.0036f);
        Scene.Redraw(people: false);
        Labels.InvalidateVisual();
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_pressed is not null && !_moved && e.InitialPressMouseButton == MouseButton.Left) _office?.Select(Hit(e.GetPosition(Surface)));
        _pressed = _dragged = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_office is null) return;
        Scene.Camera.Zoom((float)e.Delta.Y, _office.Plan);
        Scene.Redraw(people: false);
        Labels.InvalidateVisual();
        e.Handled = true;
    }

    // ───────────── Modes ─────────────

    private void OnOverviewClick(object? sender, RoutedEventArgs e) { SetMode(OfficeViewMode.Overview); Focus(); }
    private void OnWalkClick(object? sender, RoutedEventArgs e) { SetMode(OfficeViewMode.Walk); Focus(); }

    internal void SetMode(OfficeViewMode mode)
    {
        if (_office is not { } office) return;
        if (mode == OfficeViewMode.Overview && Scene.Camera.Mode == mode) Scene.Camera.Fit(office.Plan, Aspect); // second clic : tout recadrer
        else Scene.Camera.SetMode(mode, office.Plan);
        UpdateMode();
        Wake();
        Scene.Redraw(people: false);
    }

    private void UpdateMode()
    {
        var walk = Scene.Camera.Mode == OfficeViewMode.Walk;
        WalkButton.Classes.Set("active", walk);
        OverviewButton.Classes.Set("active", !walk);
        Hint.Text = walk
            ? "ZQSD ou flèches : marcher · Maj : courir · glisser : regarder · clic ou Entrée : choisir un agent"
            : "Glisser : déplacer · clic droit : tourner · molette : zoomer · clic : choisir · double-clic : s'approcher";
    }

    private void Visit(string id)
    {
        if (_office?.Plan.Find(id) is not { } found) return;
        Scene.Camera.GoTo(found.Seat, _office.Plan);
        Wake();
    }
}
