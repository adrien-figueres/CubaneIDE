using Avalonia.Controls;
using Avalonia.Interactivity;
using Cubane.App.Services;
using Cubane.Core.Settings;

namespace Cubane.App.Views;

public partial class MainWindow
{
    private CloudService? _cloud;

    /// <summary>Ouvre la connexion au serveur appairé, ou la propose une fois au premier lancement.</summary>
    public async Task StartCloudAsync()
    {
        if (_cloud is not null || _vm is not { } vm) return;
        _cloud = new CloudService(SettingsStore.DefaultDirectory(), vm.Agents.Quota);
        _cloud.Changed += ShowCloudState;
        await _cloud.StartAsync();
        if (_cloud.Account is not null || vm.Settings.CloudPromptShown) return;
        vm.Settings.CloudPromptShown = true;
        await new CloudWindow(_cloud, firstRun: true).ShowDialog(this);
    }

    private void ShowCloudState()
    {
        CloudStatus.IsVisible = _cloud?.Account is not null;
        if (_cloud?.Account is not { } account) return;
        CloudStatus.Content = $"CubaneCloud : {_cloud.StateText}" + (_cloud.Quota is { } quota
            ? $" · {(quota.IsReached ? "limite atteinte, " : quota.IsWarning ? "limite proche, " : "")}{quota.Text}" : "");
        ToolTip.SetTip(CloudStatus, $"{account.User} sur {account.Server}\nAgents exécutés sur ce PC\n" +
                                    (account.CopyConversations ? "Conversations copiées sur le serveur" : "Aucune copie des conversations sur le serveur"));
    }

    private async void OnCloudClick(object? sender, RoutedEventArgs e)
    {
        if (_cloud is null) await StartCloudAsync();
        if (_cloud is not null) await new CloudWindow(_cloud, firstRun: false).ShowDialog(this);
    }
}
