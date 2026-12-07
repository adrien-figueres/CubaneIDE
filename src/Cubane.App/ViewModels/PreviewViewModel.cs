using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.Core.Projects;

namespace Cubane.App.ViewModels;

/// <summary>
/// Aperçu web intégré (ADR 0004). La vue porte le contrôle natif ; ce modèle garde l'adresse et relaie les demandes.
/// </summary>
public partial class PreviewViewModel : ObservableObject
{
    [ObservableProperty] private string _address = string.Empty;
    [ObservableProperty] private string? _errorMessage;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _canGoBack;
    [ObservableProperty] private bool _canGoForward;

    public bool HasError => ErrorMessage is not null;
    partial void OnErrorMessageChanged(string? value) => OnPropertyChanged(nameof(HasError));

    /// <summary>Demande de navigation vers une adresse validée.</summary>
    public event Action<Uri>? NavigateRequested;
    /// <summary>Précédent, suivant, recharger, arrêter : traités par la vue.</summary>
    public event Action<string>? ActionRequested;

    /// <summary>Normalise ce que l'utilisateur tape (voir <see cref="PreviewAddress.Normalize"/>).</summary>
    public static Uri? Normalize(string text) => PreviewAddress.Normalize(text);

    public void Open(string address)
    {
        Address = address;
        Go();
    }

    [RelayCommand]
    private void Go()
    {
        if (Normalize(Address) is not { } uri)
        {
            ErrorMessage = $"Adresse non valide : « {Address} »";
            return;
        }
        ErrorMessage = null;
        Address = uri.IsFile ? uri.LocalPath : uri.ToString();
        NavigateRequested?.Invoke(uri);
    }

    [RelayCommand] private void Back() => ActionRequested?.Invoke("back");
    [RelayCommand] private void Forward() => ActionRequested?.Invoke("forward");
    [RelayCommand] private void Reload() => ActionRequested?.Invoke("reload");

    [RelayCommand]
    private void OpenExternal()
    {
        if (Normalize(Address) is not { } uri)
            return;
        if (!PreviewAddress.CanOpenExternal(uri))
        {
            ErrorMessage = "Seules les adresses HTTP et HTTPS peuvent être ouvertes dans le navigateur externe.";
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Ouverture dans le navigateur impossible : {ex.Message}";
        }
    }
}
