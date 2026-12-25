using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.App.Views;
using Cubane.Core.Updates;
using Cubane.Core.Versioning;

namespace Cubane.App.ViewModels;

/// <summary>Mises à jour de Cubane : contrôle au lancement puis régulier, pastille de la barre de titre, installation (ADR 0037).</summary>
public partial class MainWindowViewModel
{
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(4);
    private DispatcherTimer? _updateTimer;

    /// <summary>Remplacés dans les scénarios, qui n'interrogent jamais GitHub.</summary>
    public ReleaseFeed UpdateFeed { get; set; } = new();
    public DesktopUpdate DesktopUpdate { get; set; } = new(AppContext.BaseDirectory);
    public ReleaseVersion? InstalledVersion { get; set; } = ReleaseVersion.Current;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdateAvailable), nameof(UpdateToolTip))]
    private Release? _availableUpdate;
    [ObservableProperty] private bool _isUpdateBlinking;

    public bool IsUpdateAvailable => AvailableUpdate is not null;
    public string UpdateToolTip => $"Mise à jour disponible : Cubane {AvailableUpdate?.Version}";
    public bool IsUpdateCheckEnabled => Settings.UpdateCheckEnabled;
    public string UpdateDirectory => Path.Combine(ConfigurationDirectory, "updates");

    /// <summary>Fichier téléchargé et vérifié, installé à la fermeture de la fenêtre.</summary>
    public string? PendingUpdate { get; set; }
    public event Action? UpdateRequested;

    /// <summary>Premier contrôle, au lancement : une version jamais présentée ouvre sa fenêtre. Ensuite, seule la pastille l'annonce.</summary>
    public async Task StartUpdateChecksAsync()
    {
        if (_updateTimer is not null) return;
        _updateTimer = new DispatcherTimer(UpdateCheckInterval, DispatcherPriority.Background, async (_, _) =>
        {
            if (Settings.UpdateCheckEnabled) await LookForUpdateAsync();
        });
        _updateTimer.Start();
        if (!Settings.UpdateCheckEnabled) return;
        await LookForUpdateAsync();
        if (AvailableUpdate is not { } update || Settings.AnnouncedUpdate == update.Version.ToString()) return;
        ShowUpdate();
    }

    public void StopUpdateChecks() => _updateTimer?.Stop();

    /// <returns>Le message d'erreur, ou null. Un contrôle automatique raté reste silencieux : Cubane fonctionne hors ligne.</returns>
    public async Task<string?> LookForUpdateAsync()
    {
        try
        {
            var update = await UpdateFeed.FindUpdateAsync(InstalledVersion);
            var known = update?.Version == AvailableUpdate?.Version;
            // Même version : la description peut avoir été corrigée, mais elle ne s'annonce pas une seconde fois.
            AvailableUpdate = update;
            if (!known) IsUpdateBlinking = update is not null && ConversationBackdrop.SystemAllowsAnimation();
            return null;
        }
        catch (UpdateException ex)
        {
            System.Diagnostics.Trace.WriteLine($"Mise à jour non vérifiée : {ex}");
            return ex.Message;
        }
    }

    [RelayCommand]
    private void ShowUpdate()
    {
        if (AvailableUpdate is not { } update) return;
        IsUpdateBlinking = false;
        Settings.AnnouncedUpdate = update.Version.ToString();
        SaveSettingsSoon();
        UpdateRequested?.Invoke();
    }

    [RelayCommand]
    private async Task CheckForUpdateAsync()
    {
        StatusMessage = "Recherche d'une mise à jour…";
        var error = await LookForUpdateAsync();
        StatusMessage = "Prêt";
        if (error is null && AvailableUpdate is not null) ShowUpdate();
        else await _dialogs.ShowMessageAsync("Mise à jour de Cubane",
            error ?? $"Aucune version plus récente n'est publiée. Vous utilisez Cubane {InstalledVersion}.");
    }

    [RelayCommand]
    private void ToggleUpdateCheck()
    {
        Settings.UpdateCheckEnabled = !Settings.UpdateCheckEnabled;
        OnPropertyChanged(nameof(IsUpdateCheckEnabled));
        SaveSettingsSoon();
    }
}
