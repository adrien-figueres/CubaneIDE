using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cubane.App.Services;
using Cubane.Core.Devices;
using Cubane.Core.Settings;

namespace Cubane.App.ViewModels;

/// <summary>Un appareil virtuel (AVD) avec son état.</summary>
public partial class AvdItemViewModel(string name) : ObservableObject
{
    public string Name { get; } = name;
    public string DisplayName => Name.Replace('_', ' ');

    [ObservableProperty] private string? _serial;
    [ObservableProperty] private bool _isStarting;
    [ObservableProperty] private bool _isStopping;

    public bool IsRunning => Serial is not null;
    public bool CanLaunch => !IsRunning && !IsStarting;
    public bool CanStop => IsRunning && !IsStopping;
    public string StateText => IsStopping ? "arrêt…" : IsRunning ? $"en marche ({Serial})" : IsStarting ? "démarrage…" : "arrêté";

    partial void OnSerialChanged(string? value) => Notify();
    partial void OnIsStartingChanged(bool value) => Notify();
    partial void OnIsStoppingChanged(bool value) => Notify();

    private void Notify()
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(CanLaunch));
        OnPropertyChanged(nameof(CanStop));
        OnPropertyChanged(nameof(StateText));
    }
}

/// <summary>
/// Vue « Appareils Android » (ADR 0004) : les émulateurs s'affichent dans leur propre fenêtre ; Cubane les liste,
/// les lance et les arrête. L'état est relu périodiquement tant qu'un émulateur démarre ou s'arrête.
/// </summary>
public partial class AndroidDevicesViewModel : ObservableObject
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(4);

    private readonly AppSettings _settings;
    private readonly IDialogService _dialogs;
    private readonly Action _saveSettings;
    private readonly Dictionary<string, (Process Process, DateTime Since)> _starting = new(StringComparer.Ordinal);
    /// <summary>Émulateurs lancés depuis cette instance de Cubane (pour proposer de les arrêter à la fermeture).</summary>
    private readonly Dictionary<string, Process> _launched = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _poll;
    private AndroidStatus? _status;
    private bool _loaded;

    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _noSnapshotSave;

    public AndroidDevicesViewModel(AppSettings settings, IDialogService dialogs, Action saveSettings)
    {
        _settings = settings;
        _dialogs = dialogs;
        _saveSettings = saveSettings;
        _noSnapshotSave = settings.AndroidNoSnapshotSave;
        _poll = new DispatcherTimer(TimeSpan.FromSeconds(3), DispatcherPriority.Background, async (_, _) => await PollAsync());
    }

    public ObservableCollection<AvdItemViewModel> Avds { get; } = [];
    public ObservableCollection<string> PhysicalDevices { get; } = [];
    public ObservableCollection<string> Problems { get; } = [];

    public string SdkText => _status?.SdkPath is { } sdk ? $"SDK : {sdk}" : "SDK : non trouvé";
    public bool HasProblems => Problems.Count > 0;
    public bool HasPhysicalDevices => PhysicalDevices.Count > 0;
    public bool HasAvds => Avds.Count > 0;

    partial void OnNoSnapshotSaveChanged(bool value)
    {
        _settings.AndroidNoSnapshotSave = value;
        _saveSettings();
    }

    /// <summary>Premier affichage de la vue : lecture de l'état si ce n'est pas déjà fait.</summary>
    public void EnsureLoaded()
    {
        if (!_loaded)
            _ = RefreshAsync();
    }

    [RelayCommand]
    private Task Refresh() => RefreshAsync();

    private async Task RefreshAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        try
        {
            _status = await Task.Run(() => AndroidEmulators.GetStatusAsync(_settings.AndroidSdkPath));
            _loaded = true;
            Apply(_status);
        }
        catch (Exception ex)
        {
            Problems.Clear();
            Problems.Add($"Lecture de l'état impossible : {ex.Message}");
            OnPropertyChanged(nameof(HasProblems));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Apply(AndroidStatus status)
    {
        var running = status.Devices.Where(d => d.IsEmulator && d.AvdName is not null)
            .GroupBy(d => d.AvdName!).ToDictionary(g => g.Key, g => g.First().Serial);

        // Les AVD sont mis à jour en place pour ne pas perdre la sélection ni l'état « démarrage ».
        foreach (var stale in Avds.Where(a => !status.Avds.Contains(a.Name)).ToList())
            Avds.Remove(stale);
        foreach (var name in status.Avds)
        {
            var item = Avds.FirstOrDefault(a => a.Name == name);
            if (item is null)
                Avds.Add(item = new AvdItemViewModel(name));
            item.Serial = running.GetValueOrDefault(name);
            if (_starting.TryGetValue(name, out var s))
            {
                if (item.IsRunning || s.Process.HasExited || DateTime.UtcNow - s.Since > StartTimeout)
                    _starting.Remove(name);
            }
            item.IsStarting = _starting.ContainsKey(name);
            if (!item.IsRunning)
                item.IsStopping = false;
        }

        PhysicalDevices.Clear();
        foreach (var d in status.Devices.Where(d => !d.IsEmulator))
        {
            var state = d.IsOnline ? "connecté" : d.State == "unauthorized" ? "non autorisé (accepter le débogage USB sur l'appareil)" : d.State;
            PhysicalDevices.Add($"{d.Model ?? d.Serial} — {state}");
        }
        // Un émulateur hors ligne (en cours de démarrage) n'a pas encore de nom d'AVD : il n'est pas listé à part.

        Problems.Clear();
        foreach (var p in status.Problems)
            Problems.Add(p);

        OnPropertyChanged(nameof(SdkText));
        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(HasPhysicalDevices));
        OnPropertyChanged(nameof(HasAvds));
        UpdatePolling();
    }

    private void UpdatePolling()
    {
        var active = _starting.Count > 0 || Avds.Any(a => a.IsStopping);
        if (active && !_poll.IsEnabled)
            _poll.Start();
        else if (!active && _poll.IsEnabled)
            _poll.Stop();
    }

    private async Task PollAsync()
    {
        if (!IsBusy)
            await RefreshAsync();
    }

    [RelayCommand]
    private async Task Launch(AvdItemViewModel? item)
    {
        if (item is null || !item.CanLaunch)
            return;
        if (_status?.EmulatorPath is not { } emulator)
        {
            await _dialogs.ShowMessageAsync("Émulateur indisponible", string.Join("\n", Problems.DefaultIfEmpty("Outil « emulator » introuvable.")));
            return;
        }
        try
        {
            var process = AndroidEmulators.Launch(emulator, item.Name, NoSnapshotSave);
            _starting[item.Name] = (process, DateTime.UtcNow);
            _launched[item.Name] = process;
            item.IsStarting = true;
            UpdatePolling();
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("Lancement impossible", $"L'émulateur « {item.Name} » n'a pas pu être lancé :\n{ex.Message}");
        }
    }

    /// <summary>Noms des émulateurs lancés depuis Cubane dont le processus tourne encore.</summary>
    public IReadOnlyList<string> LaunchedStillRunning()
    {
        foreach (var name in _launched.Where(l => HasExited(l.Value)).Select(l => l.Key).ToList())
            _launched.Remove(name);
        return _launched.Keys.ToList();
    }

    private static bool HasExited(Process p)
    {
        try { return p.HasExited; }
        catch (InvalidOperationException) { return true; }
    }

    /// <summary>
    /// Arrête les émulateurs lancés depuis Cubane : « adb emu kill » (arrêt propre), puis fin du processus
    /// s'il tourne encore après quelques secondes.
    /// </summary>
    public async Task StopLaunchedAsync()
    {
        var names = LaunchedStillRunning();
        if (names.Count == 0)
            return;
        try
        {
            var status = await Task.Run(() => AndroidEmulators.GetStatusAsync(_settings.AndroidSdkPath));
            if (status.AdbPath is { } adb)
            {
                foreach (var device in status.Devices.Where(d => d.IsEmulator && d.AvdName is not null && names.Contains(d.AvdName)))
                    await AndroidEmulators.StopAsync(adb, device.Serial);
            }
        }
        catch (Exception) { /* on passe à l'arrêt forcé */ }

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(8);
        foreach (var name in names)
        {
            var process = _launched[name];
            var remaining = deadline - DateTime.UtcNow;
            if (remaining > TimeSpan.Zero && !HasExited(process))
            {
                using var cts = new CancellationTokenSource(remaining);
                try { await process.WaitForExitAsync(cts.Token); } catch (OperationCanceledException) { }
            }
            if (!HasExited(process))
            {
                try { process.Kill(entireProcessTree: true); } catch (Exception) { /* déjà arrêté */ }
            }
            _launched.Remove(name);
        }
    }

    [RelayCommand]
    private async Task Stop(AvdItemViewModel? item)
    {
        if (item?.Serial is not { } serial || _status?.AdbPath is not { } adb)
            return;
        item.IsStopping = true;
        UpdatePolling();
        if (!await AndroidEmulators.StopAsync(adb, serial))
        {
            item.IsStopping = false;
            await _dialogs.ShowMessageAsync("Arrêt impossible", $"« adb -s {serial} emu kill » a échoué. Fermez la fenêtre de l'émulateur.");
        }
    }
}
