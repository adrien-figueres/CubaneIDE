using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cubane.App.ViewModels;

/// <summary>Options d'affichage partagées par tous les éditeurs.</summary>
public partial class EditorOptions : ObservableObject
{
    public const double MinFontSize = 8;
    public const double MaxFontSize = 40;

    [ObservableProperty] private double _fontSize = 14;
    [ObservableProperty] private bool _wordWrap;
    [ObservableProperty] private bool _showLineNumbers = true;
    [ObservableProperty] private FontFamily _fontFamily = new("Cascadia Code, Consolas, DejaVu Sans Mono, monospace");
}
