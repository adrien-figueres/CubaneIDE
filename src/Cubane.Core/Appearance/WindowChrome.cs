namespace Cubane.Core.Appearance;

/// <summary>État d'une fenêtre tel que la décoration Cubane le voit (indépendant de la bibliothèque d'interface).</summary>
public enum ChromeWindowState
{
    Normal,
    Minimized,
    Maximized,
    FullScreen,
}

/// <summary>Bord ou coin de fenêtre saisi pour un redimensionnement.</summary>
public enum ChromeResizeEdge
{
    None,
    North,
    South,
    East,
    West,
    NorthEast,
    NorthWest,
    SouthEast,
    SouthWest,
}

/// <summary>
/// Logique de la décoration de fenêtre propre à Cubane (barre de titre dessinée par l'application) :
/// libellés des boutons, bascule agrandir/restaurer, zones de redimensionnement et composition du titre.
/// </summary>
public static class WindowChrome
{
    /// <summary>Nom affiché de l'application.</summary>
    public const string AppName = "Cubane";

    /// <summary>Épaisseur (en pixels indépendants) des zones de redimensionnement dessinées par Cubane.</summary>
    public const double DefaultGripThickness = 6;

    public const string MinimizeToolTip = "Réduire";
    public const string CloseToolTip = "Fermer";

    /// <summary>Infobulle du bouton agrandir/restaurer selon l'état courant.</summary>
    public static string MaximizeToolTip(ChromeWindowState state) =>
        IsEnlarged(state) ? "Restaurer" : "Agrandir";

    /// <summary>Vrai si la fenêtre occupe déjà tout l'écran (agrandie ou plein écran).</summary>
    public static bool IsEnlarged(ChromeWindowState state) =>
        state is ChromeWindowState.Maximized or ChromeWindowState.FullScreen;

    /// <summary>État visé par le bouton agrandir/restaurer ou par un double-clic sur la barre de titre.</summary>
    public static ChromeWindowState ToggleMaximize(ChromeWindowState state) =>
        IsEnlarged(state) ? ChromeWindowState.Normal : ChromeWindowState.Maximized;

    /// <summary>On ne redimensionne par les bords qu'une fenêtre redimensionnable à l'état normal.</summary>
    public static bool CanResizeFromEdges(ChromeWindowState state, bool canResize) =>
        canResize && state == ChromeWindowState.Normal;

    /// <summary>
    /// Détermine le bord ou coin sous le pointeur (coordonnées relatives à la fenêtre).
    /// Les coins sont un peu plus larges que les bords pour être faciles à saisir.
    /// </summary>
    public static ChromeResizeEdge HitTestEdge(double x, double y, double width, double height, double grip = DefaultGripThickness)
    {
        if (width <= 0 || height <= 0 || grip <= 0 || x < 0 || y < 0 || x > width || y > height)
            return ChromeResizeEdge.None;

        var corner = grip * 2;
        var left = x < grip;
        var right = x > width - grip;
        var top = y < grip;
        var bottom = y > height - grip;
        var nearLeft = x < corner;
        var nearRight = x > width - corner;
        var nearTop = y < corner;
        var nearBottom = y > height - corner;

        if ((top && nearLeft) || (left && nearTop))
            return ChromeResizeEdge.NorthWest;
        if ((top && nearRight) || (right && nearTop))
            return ChromeResizeEdge.NorthEast;
        if ((bottom && nearLeft) || (left && nearBottom))
            return ChromeResizeEdge.SouthWest;
        if ((bottom && nearRight) || (right && nearBottom))
            return ChromeResizeEdge.SouthEast;
        if (top)
            return ChromeResizeEdge.North;
        if (bottom)
            return ChromeResizeEdge.South;
        if (left)
            return ChromeResizeEdge.West;
        if (right)
            return ChromeResizeEdge.East;
        return ChromeResizeEdge.None;
    }

    /// <summary>
    /// Texte affiché dans la barre de titre : le titre de la fenêtre sans le suffixe « — Cubane »
    /// (le nom de l'application est déjà affiché à côté de l'icône). Vide si le titre se réduit au nom de l'application.
    /// </summary>
    public static string DisplayTitle(string? windowTitle)
    {
        var title = (windowTitle ?? string.Empty).Trim();
        if (string.Equals(title, AppName, StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        foreach (var separator in new[] { " — ", " - ", " – " })
        {
            var suffix = separator + AppName;
            if (title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return title[..^suffix.Length].TrimEnd();
        }
        return title;
    }
}
