namespace Cubane.App.Services;

/// <summary>Dialogues modaux utilisés par les view models (abstraits pour rester testables).</summary>
public interface IDialogService
{
    Task ShowMessageAsync(string title, string message);

    /// <summary>Consultation d'un texte long dans une surface défilante.</summary>
    Task ShowTextPreviewAsync(string title, string text) => ShowMessageAsync(title, text);

    /// <summary>Demande une confirmation ; <paramref name="destructive"/> met en évidence une action irréversible.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false);

    /// <summary>Propose plusieurs choix ; renvoie l'index du bouton choisi, ou -1 si la fenêtre est fermée.</summary>
    Task<int> ChooseAsync(string title, string message, params string[] buttons);

    /// <summary>Saisie d'un texte, validée par <paramref name="validate"/> (message d'erreur ou null).</summary>
    /// <param name="emojis">Émojis proposés sous la saisie (insérés à la position du curseur) ; null : aucun.</param>
    Task<string?> PromptAsync(string title, string message, string initialValue = "", Func<string, string?>? validate = null,
        IReadOnlyList<string>? emojis = null);

    /// <summary>Choix d'un élément dans une liste ; renvoie son index, ou -1 si l'utilisateur annule.</summary>
    Task<int> PickAsync(string title, string message, IReadOnlyList<string> items, string confirmText = "OK");

    /// <summary>
    /// Choix d'une icône (<see cref="Cubane.Core.Appearance.ItemIcons"/>) : icône au trait du catalogue ou émoji.
    /// Renvoie la valeur choisie, une chaîne vide pour revenir à l'icône par défaut, ou null si l'utilisateur annule.
    /// </summary>
    /// <param name="defaultPathData">Tracé de l'icône par défaut, montré sur le bouton « Icône par défaut ».</param>
    Task<string?> PickIconAsync(string title, string message, string? current, string defaultPathData);

    Task<string?> PickFolderAsync(string title);
    Task<IReadOnlyList<string>> PickFilesAsync(string title);
    /// <param name="fileTypes">Types proposés (nom, extension avec le point), le premier par défaut ; null : aucun filtre.</param>
    Task<string?> PickSaveFileAsync(string title, string? suggestedName, string? startFolder,
        IReadOnlyList<(string Name, string Extension)>? fileTypes = null);
}
