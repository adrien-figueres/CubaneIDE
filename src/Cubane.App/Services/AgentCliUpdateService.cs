using Avalonia.Threading;
using Cubane.Core.Agents.Catalog;
using Cubane.Core.Settings;

namespace Cubane.App.Services;

/// <summary>
/// Recherche périodique facultative des mises à jour des CLI d'agents (§3.3.2, ADR 0010) : désactivée par défaut,
/// seulement pendant que Cubane est ouvert. Elle détecte, interroge les registres officiels et signale le résultat dans
/// la barre d'état ; elle n'installe jamais rien.
/// </summary>
public sealed class AgentCliUpdateService : IDisposable
{
    private readonly AppSettings _settings;
    private readonly string _configDirectory;
    private readonly Action _saveSettings;
    private readonly Action<string> _report;
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource? _running;

    public AgentCliUpdateService(AppSettings settings, string configDirectory, Action saveSettings, Action<string> report)
    {
        _settings = settings;
        _configDirectory = configDirectory;
        _saveSettings = saveSettings;
        _report = report;
        // Premier contrôle peu après le démarrage, puis toutes les 30 minutes : l'intervalle réglé décide si une recherche est due.
        _timer = new DispatcherTimer(TimeSpan.FromMinutes(2), DispatcherPriority.Background, async (_, _) => await TickAsync());
    }

    public void Start() => _timer.Start();

    private async Task TickAsync()
    {
        _timer.Interval = TimeSpan.FromMinutes(30);
        if (_running is not null || !AgentCliUpdateSchedule.IsDue(_settings.AgentCliUpdateCheckEnabled,
                _settings.AgentCliUpdateCheckIntervalHours, _settings.AgentCliUpdateCheckLastRun, DateTimeOffset.Now))
            return;
        _running = new CancellationTokenSource();
        try
        {
            var forced = (_settings.AgentProviders ?? []).ToDictionary(kv => kv.Key, kv => kv.Value.ExecutablePath, StringComparer.Ordinal);
            var store = new CliUpdateCheckStore(CliUpdateCheckStore.DefaultPath(_configDirectory));
            store.Load();
            var catalog = AgentCliCatalog.BuiltIn;
            var token = _running.Token;
            var results = await Task.Run(() => AgentCliUpdateSweep.RunAsync(catalog, new AgentCliDetector(), new AgentCliUpdateChecker(), store,
                id => forced.GetValueOrDefault(id), token), token);
            _settings.AgentCliUpdateCheckLastRun = DateTimeOffset.Now;
            _saveSettings();
            if (AgentCliUpdateSweep.Summary(results, catalog) is { } message)
                _report(message);
            else if (results.Any(r => r.State == CliVersionState.CheckFailed))
                _report("Recherche automatique des mises à jour des agents : vérification impossible pour au moins un outil (Paramètres des agents > Catalogue).");
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _running.Dispose();
            _running = null;
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _running?.Cancel();
    }
}
