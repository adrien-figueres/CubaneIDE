using Avalonia;
using Avalonia.Media;

namespace Cubane.App.Views;

/// <summary>Décor de l’accueil de fin d’année. Le centre reste libre pour la saisie.</summary>
internal static class WinterScene
{
    private static readonly Geometry Fir = Geometry.Parse(
        "M0 0 Q-6 19 -16 29 L-9 28 Q-15 41 -23 47 L-14 46 Q-21 60 -30 67 " +
        "L-20 65 Q-26 78 -36 84 Q-22 90 -4 88 L-4 100 H4 V88 Q22 90 36 84 " +
        "Q26 78 20 65 L30 67 Q21 60 14 46 L23 47 Q15 41 9 28 L16 29 Q6 19 0 0Z");
    private static readonly Geometry Frost = Geometry.Parse(
        "M0 0 Q-6 19 -16 29 Q-6 27 0 21 Q6 27 16 29 Q6 19 0 0Z " +
        "M-23 47 Q-16 46 -7 39 Q0 46 12 42 Q1 42 -6 33 Q-14 43 -23 47Z " +
        "M30 67 Q20 64 10 54 Q2 62 -13 60 Q0 66 10 60 Q19 67 30 67Z");
    private static readonly Geometry Star = Geometry.Parse("M0 -9 L2 -2 L8 0 L2 2 L0 9 L-2 2 L-8 0 L-2 -2 Z");

    public static void Draw(DrawingContext context, double width, double height, Color gold)
    {
        if (height < 510) return;
        if (width >= 630 && height >= 700)
        {
            Burst(.84, .21, 48, 16);
            Burst(.75, .145, 24, 10);
        }

        // Réduire le paysage si les raccourcis occupent le bas de la fenêtre.
        var scale = Math.Min(1.48, Math.Min((height - 420) / 230, width / 540));
        var pine = Brush.Parse("#275A55");
        var shade = Brush.Parse("#173F40");
        var frost = Brush.Parse("#9FCAC6");
        var star = new SolidColorBrush(gold);
        var ruby = Brush.Parse("#F4786B");
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(0, height)))
        {
            double w = width / scale;
            Drift("#25464B", -68, -14, -58);
            Tree(12, -38, 72, pine);
            Tree(106, -24, 51, pine);
            Tree(w - 109, -21, 52, pine);
            Tree(w - 35, -30, 95, pine);
            Drift("#3E6469", -48, 10, -50);
            Tree(w - 67, -24, 74, shade);
            Tree(w - 15, -20, 54, shade);
            Tree(59, -26, 100, shade, decorated: true);
            Drift("#67888B", -29, 22, -24);

            void Drift(string color, double left, double middle, double right)
            {
                var bank = new StreamGeometry();
                using (var path = bank.Open())
                {
                    path.BeginFigure(new Point(-180, 130), true);
                    path.LineTo(new Point(-180, left));
                    path.CubicBezierTo(new Point(w * .25, left), new Point(w * .28, middle), new Point(w * .53, middle));
                    path.CubicBezierTo(new Point(w * .78, middle), new Point(w * .78, right), new Point(w + 180, right));
                    path.LineTo(new Point(w + 180, 130));
                    path.EndFigure(true);
                }
                context.DrawGeometry(Brush.Parse(color), null, bank);
            }
        }

        void Tree(double x, double y, double size, IBrush brush, bool decorated = false)
        {
            using var transform = context.PushTransform(Matrix.CreateScale(size / 100, size / 100) * Matrix.CreateTranslation(x, y - size));
            context.DrawGeometry(brush, null, Fir);
            context.DrawGeometry(frost, null, Frost);
            if (!decorated) return;
            context.DrawGeometry(star, null, Star);
            foreach (var (dx, dy) in new[] { (-6, 32), (7, 37), (-14, 53), (2, 50), (18, 68), (-5, 74), (-23, 80) })
                context.DrawEllipse(star, null, new Point(dx, dy), 1.7, 1.7);
            foreach (var (dx, dy) in new[] { (1, 26), (12, 49), (-13, 65), (8, 80) })
                context.DrawEllipse(ruby, null, new Point(dx, dy), 2.4, 2.4);
        }

        void Burst(double x, double y, double radius, int count)
        {
            var light = new SolidColorBrush(gold, .65);
            var ray = new Pen(light, 1.3, lineCap: PenLineCap.Round);
            for (int i = 0; i < count; i++)
            {
                var angle = i * Math.Tau / count;
                var length = radius * (i % 2 == 0 ? 1 : .72);
                Point At(double t) => new(width * x + Math.Cos(angle) * length * t,
                                         height * y + Math.Sin(angle) * length * t);
                context.DrawLine(ray, At(.33), At(.76));
                context.DrawEllipse(light, null, At(1), 1.4, 1.4);
            }
        }
    }
}
