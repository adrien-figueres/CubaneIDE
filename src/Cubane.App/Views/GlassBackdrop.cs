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
    private static readonly IBrush Cyan = Halo("#4439D9E5");
    private static readonly IBrush Violet = Halo("#506D4BC7");
    private static readonly IBrush Blue = Halo("#282C7AC9");

    public GlassBackdrop() => IsHitTestVisible = false;

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        using (context.PushClip(new Rect(Bounds.Size)))
        {
            context.DrawEllipse(Cyan, null, new Point(w * .28, h * .12), w * .53, h * .67);
            context.DrawEllipse(Violet, null, new Point(w * .95, h * .7), w * .55, h * .86);
            context.DrawEllipse(Blue, null, new Point(w * .48, h * 1.05), w * .48, h * .6);
        }
    }

    private static RadialGradientBrush Halo(string color) => new()
    {
        GradientStops = new GradientStops
        {
            new(Color.Parse(color), 0),
            new(Colors.Transparent, 1),
        },
    };
}
