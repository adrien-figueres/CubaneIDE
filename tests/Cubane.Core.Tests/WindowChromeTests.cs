using Cubane.Core.Appearance;

namespace Cubane.Core.Tests;

public class WindowChromeTests
{
    [Theory]
    [InlineData(ChromeWindowState.Normal, ChromeWindowState.Maximized)]
    [InlineData(ChromeWindowState.Minimized, ChromeWindowState.Maximized)]
    [InlineData(ChromeWindowState.Maximized, ChromeWindowState.Normal)]
    [InlineData(ChromeWindowState.FullScreen, ChromeWindowState.Normal)]
    public void ToggleMaximize_AlternatesBetweenNormalAndMaximized(ChromeWindowState state, ChromeWindowState expected) =>
        Assert.Equal(expected, WindowChrome.ToggleMaximize(state));

    [Theory]
    [InlineData(ChromeWindowState.Normal, "Agrandir")]
    [InlineData(ChromeWindowState.Minimized, "Agrandir")]
    [InlineData(ChromeWindowState.Maximized, "Restaurer")]
    [InlineData(ChromeWindowState.FullScreen, "Restaurer")]
    public void MaximizeToolTip_IsFrenchAndFollowsState(ChromeWindowState state, string expected) =>
        Assert.Equal(expected, WindowChrome.MaximizeToolTip(state));

    [Theory]
    [InlineData(ChromeWindowState.Normal, true, true)]
    [InlineData(ChromeWindowState.Normal, false, false)]
    [InlineData(ChromeWindowState.Maximized, true, false)]
    [InlineData(ChromeWindowState.FullScreen, true, false)]
    [InlineData(ChromeWindowState.Minimized, true, false)]
    public void CanResizeFromEdges_OnlyWhenNormalAndResizable(ChromeWindowState state, bool canResize, bool expected) =>
        Assert.Equal(expected, WindowChrome.CanResizeFromEdges(state, canResize));

    [Theory]
    [InlineData(400, 300, ChromeResizeEdge.None)]
    [InlineData(400, 2, ChromeResizeEdge.North)]
    [InlineData(400, 598, ChromeResizeEdge.South)]
    [InlineData(2, 300, ChromeResizeEdge.West)]
    [InlineData(798, 300, ChromeResizeEdge.East)]
    [InlineData(1, 1, ChromeResizeEdge.NorthWest)]
    [InlineData(799, 1, ChromeResizeEdge.NorthEast)]
    [InlineData(1, 599, ChromeResizeEdge.SouthWest)]
    [InlineData(799, 599, ChromeResizeEdge.SouthEast)]
    // Les coins sont élargis : 10 px le long du bord supérieur reste un coin.
    [InlineData(10, 2, ChromeResizeEdge.NorthWest)]
    [InlineData(2, 10, ChromeResizeEdge.NorthWest)]
    [InlineData(790, 597, ChromeResizeEdge.SouthEast)]
    // Hors de la fenêtre.
    [InlineData(-1, 300, ChromeResizeEdge.None)]
    [InlineData(400, 601, ChromeResizeEdge.None)]
    public void HitTestEdge_FindsEdgesAndCorners(double x, double y, ChromeResizeEdge expected) =>
        Assert.Equal(expected, WindowChrome.HitTestEdge(x, y, 800, 600, 6));

    [Fact]
    public void HitTestEdge_EmptyWindowOrGrip_ReturnsNone()
    {
        Assert.Equal(ChromeResizeEdge.None, WindowChrome.HitTestEdge(0, 0, 0, 0));
        Assert.Equal(ChromeResizeEdge.None, WindowChrome.HitTestEdge(0, 0, 800, 600, 0));
    }

    [Theory]
    [InlineData("Cubane", "")]
    [InlineData(null, "")]
    [InlineData("  cubane ", "")]
    [InlineData("MonProjet — Cubane", "MonProjet")]
    [InlineData("Paramètres des agents — Cubane", "Paramètres des agents")]
    [InlineData("MonProjet - Cubane", "MonProjet")]
    [InlineData("Renommer", "Renommer")]
    [InlineData("Cubane — notes", "Cubane — notes")]
    public void DisplayTitle_DropsAppNameSuffix(string? title, string expected) =>
        Assert.Equal(expected, WindowChrome.DisplayTitle(title));
}
