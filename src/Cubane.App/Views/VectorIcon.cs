using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace Cubane.App.Views;

/// <summary>Icône au trait, indépendante des glyphes disponibles dans une police.</summary>
public sealed class VectorIcon : UserControl
{
    public static readonly StyledProperty<string> SymbolProperty = AvaloniaProperty.Register<VectorIcon, string>(nameof(Symbol), "⋯");
    public string Symbol { get => GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }
    private readonly Path _path;
    private static readonly Dictionary<string, Geometry> Shapes = new()
    {
        ["✕"] = Geometry.Parse("M6 6l12 12 M18 6L6 18"),
        ["⋯"] = Geometry.Parse("M5 11a1 1 0 1 1 0 2a1 1 0 1 1 0-2 M12 11a1 1 0 1 1 0 2a1 1 0 1 1 0-2 M19 11a1 1 0 1 1 0 2a1 1 0 1 1 0-2"),
        ["›"] = Geometry.Parse("M9 6l6 6-6 6"),
        ["⌄"] = Geometry.Parse("M6 9l6 6 6-6"),
        ["←"] = Geometry.Parse("M20 12H4 M10 6l-6 6 6 6"),
        ["→"] = Geometry.Parse("M4 12h16 M14 6l6 6-6 6"),
        ["↓"] = Geometry.Parse("M12 4v16 M6 14l6 6 6-6"),
        ["↑"] = Geometry.Parse("M12 20V4 M6 10l6-6 6 6"),
        ["↗"] = Geometry.Parse("M6 18L18 6 M6 6h12v12"),
        ["⟳"] = Geometry.Parse("M20 11a8 8 0 1 0-2.3 5.7 M20 4v7h-7"),
        ["▶"] = Geometry.Parse("M7 4l13 8-13 8z"),
        ["◀"] = Geometry.Parse("M17 4L4 12l13 8z"),
        ["■"] = Geometry.Parse("M6 6h12v12H6z"),
        ["○"] = Geometry.Parse("M12 3a9 9 0 1 1 0 18a9 9 0 1 1 0-18"),
        ["◐"] = Geometry.Parse("M12 3a9 9 0 1 1-9 9 M12 7v5l4 2"),
        ["+"] = Geometry.Parse("M12 5v14 M5 12h14"),
        ["✓"] = Geometry.Parse("M5 12l4 4L19 6"),
        ["⚠"] = Geometry.Parse("M12 3L2 21h20z M12 9v5 M12 17v.1"),
        ["⛔"] = Geometry.Parse("M8 3h8l5 5v8l-5 5H8l-5-5V8z M8 8l8 8 M16 8l-8 8"),
        ["ℹ"] = Geometry.Parse("M12 3a9 9 0 1 1 0 18a9 9 0 1 1 0-18 M12 11v6 M12 7v.1"),
        ["+ 🗋"] = Geometry.Parse("M13 3H5v18h14V9z M13 3v6h6 M8 15h8 M12 11v8"),
        ["+ 🗀"] = Geometry.Parse("M3 7V5h7l2 2h9v13H3z M8 14h8 M12 10v8"),
    };

    public VectorIcon()
    {
        Width = Height = 16;
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Center;
        _path = new Path { Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
            StrokeThickness = 1.7, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        _path.Bind(Path.StrokeProperty, this.GetObservable(ForegroundProperty));
        Content = _path;
        Update();
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SymbolProperty && _path is not null) Update();
    }
    private void Update() => _path.Data = Shapes.GetValueOrDefault(Symbol switch { "▾" => "⌄", "▸" => "›", _ => Symbol }) ?? Shapes["⋯"];

    public static Control Label(string symbol, string text) => new StackPanel
    {
        Orientation = Orientation.Horizontal, Spacing = 6,
        Children = { new VectorIcon { Symbol = symbol }, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } },
    };
}
