using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.Core.Settings;

namespace Cubane.App.ViewModels;

/// <summary>Couleur proposée en un clic.</summary>
public sealed record LabelColorSwatch(string Color, IBrush Brush, System.Windows.Input.ICommand Select);

/// <summary>
/// Choix d'une couleur de pastille : couleurs proposées, saisie « #RRGGBB », retour à la valeur par défaut
/// et aperçu avec un texte lisible.
/// </summary>
public partial class ColorChoiceViewModel : ObservableObject
{
    private readonly string _defaultColor;

    [ObservableProperty] private string _text = string.Empty;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private IBrush _previewBrush = Brushes.Gray;
    [ObservableProperty] private IBrush _previewTextBrush = Brushes.White;

    public ColorChoiceViewModel(string? stored, string defaultColor, string previewLabel)
    {
        _defaultColor = defaultColor;
        PreviewLabel = previewLabel;
        Swatches = AgentSettingsRules.LabelColorPresets
            .Select(c => new LabelColorSwatch(c, new ImmutableSolidColorBrush(Color.Parse(c)), new RelayCommand(() => Text = c)))
            .ToList();
        Text = AgentSettingsRules.NormalizeLabelColor(stored) ?? defaultColor;
    }

    public string PreviewLabel { get; }
    public IReadOnlyList<LabelColorSwatch> Swatches { get; }

    /// <summary>Couleur à enregistrer : null pour la couleur par défaut (elle suit alors les évolutions de Cubane).</summary>
    public string? ValueToSave => AgentSettingsRules.NormalizeLabelColor(Text) is { } color && color != _defaultColor ? color : null;

    partial void OnTextChanged(string value)
    {
        var color = AgentSettingsRules.NormalizeLabelColor(value);
        Error = color is null ? "Indiquez une couleur au format #RRGGBB (ex. #D97757)." : null;
        if (color is null) return;
        PreviewBrush = new ImmutableSolidColorBrush(Color.Parse(color));
        PreviewTextBrush = new ImmutableSolidColorBrush(Color.Parse(AgentSettingsRules.LabelTextColor(color)));
    }

    [RelayCommand]
    private void Reset() => Text = _defaultColor;
}
