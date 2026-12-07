using CommunityToolkit.Mvvm.Input;
using Cubane.App.Services;
using Cubane.Core.Files;

namespace Cubane.App.ViewModels;

public partial class MainWindowViewModel
{
    public bool CanConfigureFileAssociations => OperatingSystem.IsWindows();

    [RelayCommand]
    private async Task ConfigureFileAssociations()
    {
        if (!OperatingSystem.IsWindows())
            return;
        var extensions = await _dialogs.PromptAsync("Ouvrir les fichiers avec Cubane",
            "Inscrire Cubane dans « Ouvrir avec » pour ces extensions (séparées par des espaces).\n" +
            "Vous choisirez ensuite Cubane dans les applications par défaut de Windows.\n" +
            "Conservez Cubane.exe à son emplacement actuel ; relancez cette commande si vous le déplacez.",
            WindowsFileAssociations.SuggestedExtensions, value =>
            {
                try { WindowsFileAssociations.ParseExtensions(value); return null; }
                catch (ArgumentException ex) { return ex.Message; }
            });
        if (extensions is null)
            return;
        try
        {
            FileAssociationService.Register(extensions);
            StatusMessage = "Cubane est disponible dans « Ouvrir avec ». Choisissez vos extensions dans les paramètres Windows.";
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("Associations de fichiers", $"Inscription incomplète : {ex.Message}\nVous pouvez réessayer cette commande.");
            return;
        }
        try { FileAssociationService.OpenSettings(); }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("Cubane est inscrit", "Ouvrez Paramètres Windows > Applications > Applications par défaut, " +
                "puis recherchez Cubane ou une extension (.txt, .ini, .json…).\n" +
                $"Ouverture automatique des paramètres impossible : {ex.Message}");
        }
    }
}
