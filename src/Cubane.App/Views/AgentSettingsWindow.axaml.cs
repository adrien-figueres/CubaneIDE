using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.Core.Settings;
using Cubane.Core.Agents.Configuration;

namespace Cubane.App.Views;

/// <summary>Fenêtre modale « Paramètres des agents ».</summary>
public partial class AgentSettingsWindow : Window
{
    private bool _saved;

    public AgentSettingsWindow() => InitializeComponent();

    /// <summary>
    /// Ouvre la fenêtre et attend sa fermeture. Renvoie vrai si les réglages ont été enregistrés
    /// (l'appelant doit alors faire relire les réglages au panneau Agents).
    /// </summary>
    public static async Task<bool> ShowAsync(Window owner, AppSettings settings, Action saveSettings,
        Func<string, IReadOnlyList<string>>? runningSessions = null, string? projectDirectory = null,
        string? initialProviderId = null, Func<AgentConfigurationFile, string, string?>? writeGuard = null)
    {
        var window = new AgentSettingsWindow();
        var vm = new AgentSettingsViewModel(settings, SettingsStore.DefaultDirectory(), new DialogService(window), saveSettings, runningSessions)
        {
            OpenFolder = async path => await window.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path)),
        };
        vm.CloseRequested += saved =>
        {
            window._saved = saved;
            window.Close();
        };
        vm.Catalog.OpenUrl = async url => await window.Launcher.LaunchUriAsync(new Uri(url));
        vm.EditAgentFiles = async () => await new AgentConfigurationWindow(projectDirectory, initialProviderId, writeGuard).ShowDialog(window);
        window.DataContext = vm;
        window.Opened += async (_, _) => await vm.CheckAllAsync();
        window.Closed += (_, _) => vm.Catalog.Dispose();
        await window.ShowDialog(owner);
        return window._saved;
    }
}
