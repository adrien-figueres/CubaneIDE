using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Cubane.Core.Office;

namespace Cubane.App.Views.Office;

/// <summary>Surface OpenGL de la scène. Avalonia appelle ses méthodes de rendu sur le fil de l'interface.</summary>
internal sealed class OfficeSceneControl : OpenGlControlBase
{
    private readonly OfficeScene _scene = new();
    private OfficeRenderer? _renderer;
    private OfficePalette? _palette;
    private bool _buildingChanged = true, _panelsChanged = true, _peopleChanged = true;

    public OfficeBoards Boards { get; } = new();
    public OfficeNavigator Camera { get; } = new();
    public OfficePlan? Plan { get; private set; }
    public float Time { get; set; }
    public Func<string, Vector3> ShirtColor { get; set; } = _ => new(0.5f);
    public bool IsReady { get; private set; }
    public string? Error { get; private set; }
    public event Action? Ready;
    public event Action<string>? Failed;
    /// <summary>Reçoit la prochaine image rendue (vérifications visuelles).</summary>
    public Action<int, int, byte[]>? CaptureNext { get; set; }

    public OfficeSceneControl() => ClipToBounds = true;

    public void Show(OfficePlan plan, OfficePalette palette, bool building)
    {
        Plan = plan;
        _palette = palette;
        _buildingChanged |= building;
        _panelsChanged = _peopleChanged = true;
        RequestNextFrameRendering();
    }

    public void Redraw(bool people)
    {
        _peopleChanged |= people;
        RequestNextFrameRendering();
    }

    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            _renderer = new OfficeRenderer(gl, GlVersion);
            _buildingChanged = _panelsChanged = _peopleChanged = true;
            Boards.Invalidate();
            Error = null;
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException) { Fail(e.Message); }
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _renderer?.Free();
        _renderer = null;
        IsReady = false;
    }

    protected override void OnOpenGlLost()
    {
        // Le contexte n'existe plus : ses objets ont disparu avec lui.
        _renderer = null;
        Fail("Le pilote graphique a interrompu l'affichage 3D.");
    }

    private void Fail(string message)
    {
        _renderer = null;
        IsReady = false;
        Error = message;
        Failed?.Invoke(message);
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_renderer is null || Plan is null || _palette is null) return;
        var size = PixelSize.FromSize(Bounds.Size, TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        if (size.Width < 2 || size.Height < 2) return;
        try
        {
            if (_buildingChanged)
            {
                _scene.Build(Plan, _palette);
                _renderer.SendBuilding(_scene);
            }
            if (_panelsChanged)
            {
                _scene.PlacePanels(Plan, Boards.Area);
                _renderer.SendPanels(_scene);
            }
            if (_peopleChanged || _buildingChanged)
            {
                _scene.Animate(Plan, Time, ShirtColor);
                _renderer.SendPeople(_scene);
            }
            _buildingChanged = _panelsChanged = _peopleChanged = false;
            // À l'ouverture, tous les écrans arrivent avec la première image ; ensuite, quelques-uns à la fois.
            _renderer.SendBoards(Boards, IsReady ? 3 : int.MaxValue);
            _renderer.Render(fb, size.Width, size.Height, Camera, _palette);
            if (CaptureNext is { } capture)
            {
                CaptureNext = null;
                var image = _renderer.Capture();
                capture(image.Width, image.Height, image.Rgba);
            }
            if (Boards.HasPending) RequestNextFrameRendering();
            if (!IsReady)
            {
                IsReady = true;
                Ready?.Invoke();
            }
        }
        catch (InvalidOperationException e) { Fail(e.Message); }
    }
}
