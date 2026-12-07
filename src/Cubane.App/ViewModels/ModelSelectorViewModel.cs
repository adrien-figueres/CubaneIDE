using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Cubane.Core.Agents;

namespace Cubane.App.ViewModels;

/// <summary>
/// Choix du modèle : liste d'alias proposés par le fournisseur, « Par défaut » ou « Autre… » avec saisie libre.
/// Utilisé par la saisie de la conversation et par la fenêtre « Paramètres des agents ».
/// </summary>
public partial class ModelSelectorViewModel : ObservableObject
{
    private bool _updating;

    [ObservableProperty] private ModelChoice? _selectedChoice;
    [ObservableProperty] private string? _customModel;

    public ObservableCollection<ModelChoice> Choices { get; } = [];

    /// <summary>Valeur transmise à la CLI (null = modèle par défaut).</summary>
    public string? Value => SelectedChoice is { IsCustom: true } ? AgentModelCatalog.Normalize(CustomModel) : SelectedChoice?.Id;

    public bool IsCustom => SelectedChoice?.IsCustom == true;
    public string? Error => IsCustom ? AgentModelCatalog.Validate(CustomModel) : null;
    public bool HasError => Error is not null;
    public string? Description => SelectedChoice?.Description;
    public bool IsAvailable => Choices.Count > 0;

    /// <summary>Libellé court affiché dans la saisie.</summary>
    public string Summary => AgentModelCatalog.Describe(Choices, Value);

    /// <summary>La valeur a changé par une action de l'utilisateur ; l'argument indique un choix dans la liste (pas une frappe).</summary>
    public event Action<bool>? ValueChanged;

    /// <summary>Remplace la liste proposée (changement de fournisseur) et sélectionne la valeur donnée, sans déclencher <see cref="ValueChanged"/>.</summary>
    public void Load(IReadOnlyList<ModelChoice> choices, string? value)
    {
        _updating = true;
        try
        {
            Choices.Clear();
            foreach (var c in choices)
                Choices.Add(c);
            var normalized = AgentModelCatalog.Normalize(value);
            var match = choices.Count == 0 ? null : AgentModelCatalog.Match(choices, normalized);
            CustomModel = match is { IsCustom: true } ? normalized : null;
            SelectedChoice = match;
        }
        finally
        {
            _updating = false;
        }
        Refresh();
    }

    /// <summary>Sélectionne une valeur (réglages relus), sans déclencher <see cref="ValueChanged"/>.</summary>
    public void SetValue(string? value) => Load(Choices.ToList(), value);

    partial void OnSelectedChoiceChanged(ModelChoice? value)
    {
        Refresh();
        if (!_updating && !(value?.IsCustom == true && AgentModelCatalog.Normalize(CustomModel) is null))
            ValueChanged?.Invoke(true);
    }

    partial void OnCustomModelChanged(string? value)
    {
        Refresh();
        if (!_updating && IsCustom && !HasError)
            ValueChanged?.Invoke(false);
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(IsAvailable));
        OnPropertyChanged(nameof(Summary));
    }
}
