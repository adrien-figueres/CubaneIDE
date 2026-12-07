using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cubane.Core.Appearance;

namespace Cubane.App.Views;

/// <summary>
/// Remplace la décoration native d'une fenêtre par celle de Cubane.
/// <list type="bullet">
/// <item>Cas normal (Windows, et Linux quand Avalonia sait étendre la zone cliente) : la zone cliente est étendue
/// sous la décoration système, dont on masque la barre de titre et les boutons ; la plateforme garde le redimensionnement
/// par les bords, l'ombre, l'Aero Snap et le comportement « agrandi » ; <see cref="CubaneTitleBar"/> joue le rôle de barre de titre.</item>
/// <item>Repli (plateforme incapable d'étendre la zone cliente) : fenêtre sans décoration, Cubane gère lui-même
/// le déplacement, le double-clic et le redimensionnement par les bords.</item>
/// </list>
/// </summary>
public static class CubaneWindowChrome
{
    private sealed class State
    {
        public bool Manual;
        public CubaneTitleBar? TitleBar;
    }

    private static readonly ConditionalWeakTable<Window, State> States = new();

    /// <summary>Active la décoration Cubane sur la fenêtre (appelé par <see cref="CubaneTitleBar"/>).</summary>
    public static void Attach(Window window, CubaneTitleBar titleBar)
    {
        if (States.TryGetValue(window, out var existing))
        {
            existing.TitleBar = titleBar;
            return;
        }
        var state = new State { TitleBar = titleBar };
        States.Add(window, state);

        window.ExtendClientAreaToDecorationsHint = true;
        window.ExtendClientAreaTitleBarHeightHint = titleBar.Height;
        // Pas de titre ni de boutons dessinés par Avalonia/le système : ceux de Cubane les remplacent.
        WindowDrawnDecorations.SetTitleBarDecorations(window, TitleBarDecorations.None);

        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty || e.Property == Window.OffScreenMarginProperty)
                UpdatePadding(window);
        };
        if (window.IsLoaded)
            CheckPlatformSupport(window, state);
        else
            window.Opened += (_, _) => CheckPlatformSupport(window, state);
    }

    /// <summary>Vrai quand Cubane gère lui-même déplacement et redimensionnement (repli sans décoration).</summary>
    public static bool IsManual(Window window) => States.TryGetValue(window, out var state) && state.Manual;

    public static ChromeWindowState ToChromeState(WindowState state) => state switch
    {
        WindowState.Minimized => ChromeWindowState.Minimized,
        WindowState.Maximized => ChromeWindowState.Maximized,
        WindowState.FullScreen => ChromeWindowState.FullScreen,
        _ => ChromeWindowState.Normal,
    };

    /// <summary>En mode repli, vrai si le pointeur est sur une zone de redimensionnement.</summary>
    public static bool IsOverResizeEdge(Window window, PointerEventArgs e) => EdgeAt(window, e) != ChromeResizeEdge.None;

    private static void CheckPlatformSupport(Window window, State state)
    {
        UpdatePadding(window);
        if (window.IsExtendedIntoWindowDecorations || state.Manual)
            return;

        // La plateforme ne sait pas étendre la zone cliente : on retire toute décoration système
        // et on prend en charge déplacement et redimensionnement.
        state.Manual = true;
        window.ExtendClientAreaToDecorationsHint = false;
        window.WindowDecorations = WindowDecorations.None;
        window.AddHandler(InputElement.PointerPressedEvent, OnManualPointerPressed, RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.PointerMovedEvent, OnManualPointerMoved, RoutingStrategies.Tunnel);
    }

    // Windows place les bords d'une fenêtre agrandie hors de l'écran : on décale le contenu d'autant
    // pour que la barre de titre et la barre d'état ne débordent pas.
    private static void UpdatePadding(Window window) =>
        window.Padding = window.WindowState == WindowState.Maximized ? window.OffScreenMargin : default;

    private static ChromeResizeEdge EdgeAt(Window window, PointerEventArgs e)
    {
        if (!IsManual(window) || !WindowChrome.CanResizeFromEdges(ToChromeState(window.WindowState), window.CanResize))
            return ChromeResizeEdge.None;
        var p = e.GetPosition(window);
        return WindowChrome.HitTestEdge(p.X, p.Y, window.Bounds.Width, window.Bounds.Height);
    }

    private static void OnManualPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Window window || !e.GetCurrentPoint(window).Properties.IsLeftButtonPressed)
            return;
        var edge = EdgeAt(window, e);
        if (edge == ChromeResizeEdge.None)
            return;
        window.BeginResizeDrag(ToWindowEdge(edge), e);
        e.Handled = true;
    }

    private static void OnManualPointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not Window window)
            return;
        window.Cursor = EdgeAt(window, e) switch
        {
            ChromeResizeEdge.North or ChromeResizeEdge.South => new Cursor(StandardCursorType.SizeNorthSouth),
            ChromeResizeEdge.East or ChromeResizeEdge.West => new Cursor(StandardCursorType.SizeWestEast),
            ChromeResizeEdge.NorthWest => new Cursor(StandardCursorType.TopLeftCorner),
            ChromeResizeEdge.NorthEast => new Cursor(StandardCursorType.TopRightCorner),
            ChromeResizeEdge.SouthWest => new Cursor(StandardCursorType.BottomLeftCorner),
            ChromeResizeEdge.SouthEast => new Cursor(StandardCursorType.BottomRightCorner),
            _ => null,
        };
    }

    private static WindowEdge ToWindowEdge(ChromeResizeEdge edge) => edge switch
    {
        ChromeResizeEdge.North => WindowEdge.North,
        ChromeResizeEdge.South => WindowEdge.South,
        ChromeResizeEdge.East => WindowEdge.East,
        ChromeResizeEdge.West => WindowEdge.West,
        ChromeResizeEdge.NorthEast => WindowEdge.NorthEast,
        ChromeResizeEdge.NorthWest => WindowEdge.NorthWest,
        ChromeResizeEdge.SouthEast => WindowEdge.SouthEast,
        _ => WindowEdge.SouthWest,
    };
}
