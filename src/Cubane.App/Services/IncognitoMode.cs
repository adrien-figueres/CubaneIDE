using CommunityToolkit.Mvvm.ComponentModel;
using Cubane.App.ViewModels;
using Cubane.Core.Privacy;

namespace Cubane.App.Services;

/// <summary>
/// État global du mode incognito, lié par les vues (<see cref="Views.IncognitoConverter"/>) : quand il change, chaque
/// nom affiché est recalculé sans reconstruire les listes. Les masques sont tirés à nouveau à chaque lancement.
/// </summary>
public sealed partial class IncognitoMode : ObservableObject
{
    public static IncognitoMode Current { get; } = new();

    private IncognitoMode() { }

    [ObservableProperty] private bool _isEnabled;

    public IncognitoMasker Masker { get; } = new([AgentPanelViewModel.StandaloneLabel, "Nouvelle session", "…", "Fichier non enregistré"]);

    /// <summary>Nom tel qu'il doit être affiché : masqué si le mode est actif.</summary>
    public string Display(string? name) => IsEnabled ? Masker.Mask(name) : name ?? string.Empty;
}
