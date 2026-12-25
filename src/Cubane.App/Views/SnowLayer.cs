using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;

namespace Cubane.App.Views;

/// <summary>Une seule translation du compositeur pour tout un plan de flocons.</summary>
internal sealed class SnowLayer(bool near) : Control
{
    private const int Period = 720;
    public bool IsRunning { get; private set; }

    public void SetRunning(bool running)
    {
        if (IsRunning == running) return;
        if (ElementComposition.GetElementVisual(this) is not { } visual)
        {
            IsRunning = false;
            return;
        }
        if (running)
        {
            var fall = visual.Compositor.CreateVector3KeyFrameAnimation();
            fall.Duration = TimeSpan.FromSeconds(near ? 29 : 53);
            fall.IterationBehavior = AnimationIterationBehavior.Forever;
            float wind = near ? 18 : -10;
            fall.InsertKeyFrame(0, Vector3.Zero);
            fall.InsertKeyFrame(.25f, new Vector3(wind, Period * .25f, 0));
            fall.InsertKeyFrame(.50f, new Vector3(0, Period * .50f, 0));
            fall.InsertKeyFrame(.75f, new Vector3(-wind, Period * .75f, 0));
            fall.InsertKeyFrame(1, new Vector3(0, Period, 0));
            visual.StartAnimation("Offset", fall);
        }
        else
        {
            visual.StopAnimation("Offset");
            visual.Offset = Vector3.Zero;
        }
        IsRunning = running;
    }

    public override void Render(DrawingContext context)
    {
        // Même motif au-dessus du panneau et dans le cadre pour boucler sans saut.
        // La graine fixe garde les flocons en place au redimensionnement.
        var random = new Random(near ? 26 : 2026);
        var snow = new SolidColorBrush(Color.Parse(near ? "#A5F0FAFF" : "#6CE4F3FA"));
        var step = near ? 120 : 80;
        for (int x = -step; x < Bounds.Width + 80; x += step)
        for (int y = 0; y < Period; y += step)
        {
            var left = x + random.NextDouble() * step;
            var top = y + random.NextDouble() * step;
            var r = (near ? 1.15 : .55) + random.NextDouble() * (near ? 1.15 : .65);
            for (double cy = top - 2 * Period; cy < Bounds.Height + 64; cy += Period)
                if (cy >= -Period - 64)
                    context.DrawEllipse(snow, null, new Point(left, cy), r, r);
        }
    }
}
