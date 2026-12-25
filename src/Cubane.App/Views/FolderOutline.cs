using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Cubane.App.Views;

/// <summary>
/// Contour d'un projet en forme de dossier : un onglet (titre) en haut à gauche, prolongé d'un seul trait par le corps
/// qui contient les conversations. Sans corps (projet replié), seul l'onglet est tracé.
/// </summary>
public sealed class FolderOutline : Control
{
    public static readonly StyledProperty<Control?> TabProperty = AvaloniaProperty.Register<FolderOutline, Control?>(nameof(Tab));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<FolderOutline, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<FolderOutline, IBrush?>(nameof(Stroke));
    public static readonly StyledProperty<double> RadiusProperty = AvaloniaProperty.Register<FolderOutline, double>(nameof(Radius), 8);

    static FolderOutline()
    {
        AffectsRender<FolderOutline>(TabProperty, FillProperty, StrokeProperty, RadiusProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<FolderOutline>(false);
    }

    /// <summary>Élément dont les dimensions définissent l'onglet ; il doit partager le coin supérieur gauche du contour.</summary>
    public Control? Tab { get => GetValue(TabProperty); set => SetValue(TabProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double Radius { get => GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != TabProperty) return;
        if (change.OldValue is Control previous) previous.PropertyChanged -= OnTabChanged;
        if (change.NewValue is Control current) current.PropertyChanged += OnTabChanged;
    }

    private void OnTabChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == BoundsProperty) InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (Tab is not { } tab || tab.Bounds.Width < 1 || Bounds.Width < 2) return;
        // Demi-pixel : le trait d'un pixel reste net.
        double right = Bounds.Width - .5, bottom = Bounds.Height - .5;
        double tabRight = Math.Min(tab.Bounds.Width, Bounds.Width) - .5, tabBottom = Math.Min(tab.Bounds.Height, Bounds.Height) - .5;
        var pen = new Pen(Stroke);
        if (bottom - tabBottom < 2 * Radius)
        {
            context.DrawRectangle(Fill, pen, new Rect(new Point(.5, .5), new Point(tabRight, tabBottom)), Radius, Radius);
            return;
        }

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            var r = Radius;
            // Un titre très long laisse peu de place à droite : le raccord se resserre au lieu de déborder.
            var notch = Math.Clamp((right - tabRight) / 2, 0, r);
            void Corner(double x, double y, double radius, SweepDirection direction = SweepDirection.Clockwise) =>
                g.ArcTo(new Point(x, y), new Size(radius, radius), 0, false, direction);

            g.BeginFigure(new Point(.5, .5 + r), true);
            Corner(.5 + r, .5, r);
            g.LineTo(new Point(tabRight - r, .5));
            Corner(tabRight, .5 + r, r);
            g.LineTo(new Point(tabRight, tabBottom - notch));
            Corner(tabRight + notch, tabBottom, notch, SweepDirection.CounterClockwise);
            g.LineTo(new Point(right - notch, tabBottom));
            Corner(right, tabBottom + notch, notch);
            g.LineTo(new Point(right, bottom - r));
            Corner(right - r, bottom, r);
            g.LineTo(new Point(.5 + r, bottom));
            Corner(.5, bottom - r, r);
            g.EndFigure(true);
        }
        context.DrawGeometry(Fill, pen, geometry);
    }
}

/// <summary>Traits verticaux reliant une ligne de l'arbre à ses parents (sections et conversations), sur toute sa hauteur.</summary>
public sealed class TreeGuides : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> OffsetsProperty =
        AvaloniaProperty.Register<TreeGuides, IReadOnlyList<double>?>(nameof(Offsets));
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<TreeGuides, IBrush?>(nameof(Stroke));

    static TreeGuides()
    {
        AffectsRender<TreeGuides>(OffsetsProperty, StrokeProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<TreeGuides>(false);
    }

    /// <summary>Abscisse de chaque trait, depuis le bord gauche de la liste.</summary>
    public IReadOnlyList<double>? Offsets { get => GetValue(OffsetsProperty); set => SetValue(OffsetsProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Offsets is not { Count: > 0 } offsets || Stroke is not { } stroke) return;
        foreach (var x in offsets)
            context.FillRectangle(stroke, new Rect(x, 0, 1, Bounds.Height));
    }
}
