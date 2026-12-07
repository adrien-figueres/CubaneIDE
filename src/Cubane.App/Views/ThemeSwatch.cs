using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Cubane.Core.Appearance;

namespace Cubane.App.Views;

/// <summary>
/// Pastille d'un thème pour les menus : disque coupé en deux, fond de l'éditeur à gauche et couleur d'accent à droite.
/// « Suivre le système » montre le fond de Cubane sombre et celui de Cubane clair. Couleurs lues dans <see cref="ThemeCatalog"/>.
/// </summary>
public sealed class ThemeSwatch : Control
{
    public static readonly StyledProperty<string?> ThemeIdProperty = AvaloniaProperty.Register<ThemeSwatch, string?>(nameof(ThemeId));

    static ThemeSwatch() => AffectsRender<ThemeSwatch>(ThemeIdProperty);

    public ThemeSwatch()
    {
        Width = 14;
        Height = 14;
    }

    public string? ThemeId
    {
        get => GetValue(ThemeIdProperty);
        set => SetValue(ThemeIdProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Colors() is not var (left, right))
            return;
        var size = Math.Min(Bounds.Width, Bounds.Height);
        var r = size / 2 - 0.75;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        context.DrawEllipse(new SolidColorBrush(left), null, center, r, r);
        // Moitié droite : demi-disque de la seconde couleur.
        var half = new StreamGeometry();
        using (var g = half.Open())
        {
            g.BeginFigure(new Point(center.X, center.Y - r), true);
            g.ArcTo(new Point(center.X, center.Y + r), new Size(r, r), 0, false, SweepDirection.Clockwise);
            g.EndFigure(true);
        }
        context.DrawGeometry(new SolidColorBrush(right), null, half);
        // Contour neutre, visible sur fond clair comme sur fond sombre.
        context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0x80, 0x80, 0x80)), 1), center, r, r);
    }

    private (Color Left, Color Right)? Colors()
    {
        if (ThemeId == ThemeCatalog.SystemId)
            return (Color.Parse(ThemeCatalog.CubaneDark.Palette.Editor), Color.Parse(ThemeCatalog.CubaneLight.Palette.Editor));
        return ThemeCatalog.All.FirstOrDefault(t => t.Id == ThemeId) is { } theme
            ? (Color.Parse(theme.Palette.Editor), Color.Parse(theme.Palette.Accent))
            : null;
    }
}
