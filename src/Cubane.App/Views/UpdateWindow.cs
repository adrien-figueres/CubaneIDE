using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Cubane.App.ViewModels;
using Cubane.Core.Updates;

namespace Cubane.App.Views;

/// <summary>Nouvelle version de Cubane : nouveautés, téléchargement vérifié, puis installation après la fermeture de l'application.</summary>
public sealed class UpdateWindow : Window
{
    private readonly MainWindowViewModel _vm;
    private readonly Release _release;
    private readonly Action _restart;
    private readonly ProgressBar _progress = new() { Maximum = 1, IsVisible = false, Height = 6 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
    private readonly Button _install = new() { Name = "InstallUpdate", Classes = { "accent" }, IsDefault = true };
    private readonly Button _later = new() { Content = "Plus tard", IsCancel = true };
    private CancellationTokenSource? _download;

    private bool IsManual => _vm.DesktopUpdate.Kind == DesktopInstallKind.Manual;

    /// <param name="restart">Ferme Cubane ; l'installation suit si la fermeture n'est pas annulée.</param>
    public UpdateWindow(MainWindowViewModel vm, Release release, Action restart)
    {
        (_vm, _release, _restart) = (vm, release, restart);
        Title = "Mise à jour de Cubane";
        Width = 560; Height = 460; MinWidth = 420; MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Bind(BackgroundProperty, this.GetResourceObservable("CubaneEditorBrush"));

        var title = new TextBlock { Text = $"Cubane {release.Version} est disponible", FontSize = 19, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var current = new TextBlock { Classes = { "muted" }, Text = $"Vous utilisez la version {vm.InstalledVersion}.", Margin = new Thickness(0, 4, 0, 14) };
        var notes = new MarkdownView { Markdown = release.Notes.Trim() is { Length: > 0 } text ? text : "Aucune note pour cette version." };
        AutomationProperties.SetName(notes, "Nouveautés de la version");
        AutomationProperties.SetName(_progress, "Téléchargement de la mise à jour");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _install.Content = IsManual ? "Ouvrir la page de téléchargement" : "Installer et redémarrer";
        _status.Text = IsManual
            ? "Cette copie n'a pas été posée par l'installeur : Cubane ne peut pas la remplacer lui-même."
            : "Vos projets, conversations et réglages sont conservés.";

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8, LineSpacing = 8, Children = { _later, _install } };
        var body = new Grid { Margin = new Thickness(20), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto") };
        Add(title, 0, 0);
        Add(current, 1, null);
        Add(new ScrollViewer { Content = notes, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, 2, 0);
        Add(_status, 3, 14);
        Add(_progress, 4, 8);
        Add(buttons, 5, 14);
        void Add(Control control, int row, double? top)
        {
            Grid.SetRow(control, row);
            if (top is { } margin) control.Margin = new Thickness(0, margin, 0, 0);
            body.Children.Add(control);
        }
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        layout.Children.Add(new CubaneTitleBar { ShowMinimizeButton = false });
        Grid.SetRow(body, 1);
        layout.Children.Add(body);
        Content = layout;

        _install.Click += async (_, _) => await InstallAsync();
        _later.Click += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
        Opened += (_, _) => _install.Focus();
        // Fermer pendant le téléchargement l'abandonne ; la pastille reste affichée.
        Closed += (_, _) => _download?.Cancel();
    }

    private async Task InstallAsync()
    {
        if (IsManual)
        {
            await Launcher.LaunchUriAsync(_release.Page);
            Close();
            return;
        }
        var download = _download = new CancellationTokenSource();
        _install.IsEnabled = false;
        _later.Content = "Annuler";
        _progress.Value = 0;
        _progress.IsVisible = true;
        _status.Classes.Remove("error");
        _status.Text = "Téléchargement et vérification…";
        try
        {
            var progress = new Progress<double>(value => _progress.Value = value);
            var package = await Task.Run(() =>
            {
                // Les fichiers d'une mise à jour précédente ne servent plus.
                if (Directory.Exists(_vm.UpdateDirectory)) Directory.Delete(_vm.UpdateDirectory, recursive: true);
                return _vm.UpdateFeed.DownloadAsync(_release, _vm.DesktopUpdate.AssetName(_release), _vm.UpdateDirectory, progress, download.Token);
            }, download.Token);
            if (download.IsCancellationRequested) return;
            _vm.PendingUpdate = package;
            Close();
            _restart();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is UpdateException or IOException or UnauthorizedAccessException)
        {
            _status.Text = ex.Message;
            _progress.IsVisible = false;
            _install.Content = "Réessayer";
            _install.IsEnabled = true;
            _later.Content = "Plus tard";
        }
    }
}
