using Avalonia.Interactivity;
using Avalonia.Threading;
using Cubane.Core.Agents.ClaudeCode;
using Cubane.Core.Settings;

namespace Cubane.App.Views;

public partial class MainWindow
{
    private ClaudeScheduler? _scheduler;
    private readonly DispatcherTimer _scheduleTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool _checkingTasks;

    private async Task CheckSchedulesAsync(bool show = false)
    {
        if (_vm is not { } vm || (_checkingTasks && !show)) return;
        try
        {
            _checkingTasks = true;
            if (_scheduler == null)
            {
                var provider = new ClaudeCodeProvider(() => vm.Settings.AgentExecutables.GetValueOrDefault(ClaudeCodeProvider.ProviderId));
                _scheduler = new ClaudeScheduler(SettingsStore.DefaultDirectory(),
                    (task, ct) => ClaudeScheduledTurn.RunAsync(provider, task, vm.Settings.IsAgentFolderTrusted, ct, vm.Agents.Quota));
                _scheduler.Error += message => vm.StatusMessage = message;
            }
            await _scheduler.InitializeAsync();
            await _scheduler.TickAsync();
            if (!_scheduleTimer.IsEnabled && IsVisible) _scheduleTimer.Start();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _scheduleTimer.Stop();
            vm.StatusMessage = $"Planification suspendue · {ex.Message}";
            if (show) await new Services.DialogService(this).ShowMessageAsync("Planificateur indisponible", vm.StatusMessage);
            return;
        }
        finally { _checkingTasks = false; }
        if (show)
            await new ClaudeTasksWindow(_scheduler, vm.Agents.CurrentSession?.Record.WorkingDirectory ?? vm.RootFolder,
                vm.Settings.IsAgentFolderTrusted).ShowDialog(this);
    }

    private async void OnClaudeTasksClick(object? sender, RoutedEventArgs e) => await CheckSchedulesAsync(true);
    private async void OnClaudeSkillsClick(object? sender, RoutedEventArgs e) => await OpenClaudeLibraryAsync(true);
    private async void OnClaudeArtifactsClick(object? sender, RoutedEventArgs e) => await OpenClaudeLibraryAsync(false);

    private async Task OpenClaudeLibraryAsync(bool skills)
    {
        if (_vm is not { } vm) return;
        var library = new ClaudeLibraryWindow(skills, vm.Agents.CurrentSession?.Record.WorkingDirectory ?? vm.RootFolder, GuardAgentFile);
        await library.ShowDialog(this);
        if (library.OpenPath is { } path) await vm.OpenFileAsync(path);
    }
}
