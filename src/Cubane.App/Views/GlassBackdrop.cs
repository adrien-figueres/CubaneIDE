using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Cubane.App.Views;

/// <summary>
/// Lumières diffuses derrière les surfaces de verre. Dégradés vectoriels statiques,
/// sans capture du bureau, flou hors écran ni animation continue.
/// </summary>
public sealed class GlassBackdrop : Control
{
    private static readonly IBrush Cyan = Halo("#284D8F82");
    private static readonly IBrush Violet = Halo("#208C7861");
    private static readonly IBrush Blue = Halo("#18507783");

    public GlassBackdrop() => IsHitTestVisible = false;

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        using (context.PushClip(new Rect(Bounds.Size)))
        {
            context.DrawEllipse(Cyan, null, new Point(w * .65, h * -.08), w * .68, h * .75);
            context.DrawEllipse(Violet, null, new Point(w * .06, h * .85), w * .60, h * .72);
            context.DrawEllipse(Blue, null, new Point(w * .96, h * .7), w * .44, h * .65);
        }
    }

    private static Color Fade(string value, byte alpha)
    {
        var color = Color.Parse(value);
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    private static RadialGradientBrush Halo(string color) => new()
    {
        GradientStops = new GradientStops
        {
            new(Color.Parse(color), 0),
            new(Fade(color, 12), .42),
            new(Fade(color, 3), .78),
            new(Fade(color, 0), 1),
        },
    };
}
