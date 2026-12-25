using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Cubane.App.Services;
using Cubane.App.ViewModels;
using Cubane.App.Views;
using Cubane.Core.Appearance;
using Cubane.Core.Settings;

namespace Cubane.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var splash = new SplashWindow();
            desktop.MainWindow = splash;
            var handedOver = false;
            var cancelled = false;
            splash.Closed += (_, _) =>
            {
                cancelled = true;
                if (!handedOver)
                    desktop.Shutdown();
            };
            splash.Opened += async (_, _) =>
            {
                MainWindow? window = null;
                MainWindowViewModel? vm = null;
                try
                {
                    var store = new SettingsStore();
                    var loadingSettings = Task.Run(store.Load);
                    // Laisser le premier rendu et l'animation parvenir au compositeur
                    // avant de construire les contrôles de la fenêtre principale.
                    await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                    await splash.StartAnimationAsync();
                    var settings = await loadingSettings;
                    if (cancelled)
                        return;
                    ApplyTheme(HolidayTheme.Resolve(settings, DateOnly.FromDateTime(DateTime.Today)));
                    splash.SetStatus("Préparation de votre espace…");
                    window = new MainWindow { ShowActivated = false };
                    var dialogs = new DialogService(window);
                    vm = new MainWindowViewModel(store, settings, dialogs);
                    window.DataContext = vm;
                    desktop.MainWindow = window;
                    window.Show();
                    splash.SetStatus("Restauration de la session…");
                    await vm.RestoreSessionAsync(desktop.Args ?? []);
                    if (store.LastLoadError is not null)
                        vm.StatusMessage = store.LastLoadError;
                }
                catch (Exception ex)
                {
                    if (vm is not null && window?.IsVisible == true)
                        vm.StatusMessage = $"Démarrage incomplet : {ex.Message}";
                    else
                    {
                        desktop.MainWindow = splash;
                        splash.ShowFailure(ex.Message);
                        return;
                    }
                }
                if (cancelled)
                    return;
                handedOver = true;
                splash.Close();
                window?.Activate();
                try { if (window is not null) await window.StartCloudAsync(); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { if (vm is not null) vm.StatusMessage = $"CubaneCloud indisponible : {ex.Message}"; }
                if (vm is not null && window?.IsVisible == true) await vm.StartUpdateChecksAsync();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Applique à chaud un thème du catalogue (anciennes valeurs Dark/Light/System acceptées) et renvoie son identifiant normalisé.</summary>
    public static string ApplyTheme(string? theme) => ThemeManager.Apply(theme);
}
