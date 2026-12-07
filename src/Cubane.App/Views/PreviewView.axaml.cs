using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cubane.App.ViewModels;

namespace Cubane.App.Views;

/// <summary>
/// Volet d'aperçu web. Le contrôle natif (WebView2 sous Windows, WebKitGTK sous Linux) n'est créé qu'à la première
/// navigation : un moteur absent n'empêche ni le démarrage de Cubane ni l'usage du reste de l'interface.
/// </summary>
public partial class PreviewView : UserControl
{
    private PreviewViewModel? _vm;
    private NativeWebView? _web;

    public PreviewView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.F5)
            {
                _vm?.ReloadCommand.Execute(null);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>Demande de fermeture du volet.</summary>
    public event Action? CloseRequested;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.NavigateRequested -= Navigate;
            _vm.ActionRequested -= OnAction;
        }
        _vm = DataContext as PreviewViewModel;
        if (_vm is not null)
        {
            _vm.NavigateRequested += Navigate;
            _vm.ActionRequested += OnAction;
        }
    }

    public void FocusAddress()
    {
        AddressBox.Focus();
        AddressBox.SelectAll();
    }

    private NativeWebView? EnsureWebView()
    {
        if (_web is not null)
            return _web;
        try
        {
            var web = new NativeWebView();
            web.NavigationStarted += (_, e) =>
            {
                if (e.Request is { } requested && !Cubane.Core.Projects.PreviewAddress.CanNavigate(requested))
                {
                    e.Cancel = true;
                    if (_vm is not null)
                        _vm.ErrorMessage = "Ce protocole n’est pas autorisé dans l’aperçu web.";
                    return;
                }
                if (_vm is null)
                    return;
                _vm.IsLoading = true;
                if (e.Request is { } uri)
                    _vm.Address = uri.IsFile ? uri.LocalPath : uri.ToString();
            };
            web.NavigationCompleted += (_, e) =>
            {
                if (_vm is null)
                    return;
                _vm.IsLoading = false;
                _vm.CanGoBack = web.CanGoBack;
                _vm.CanGoForward = web.CanGoForward;
                var local = Uri.TryCreate(_vm.Address, UriKind.Absolute, out var shown) && Cubane.Core.Projects.PreviewAddress.IsLocal(shown);
                _vm.ErrorMessage = e.IsSuccess ? null
                    : local ? $"La page n'a pas pu être chargée ({_vm.Address}). Le serveur local est-il lancé ?"
                    : $"La page n'a pas pu être chargée ({_vm.Address}).";
            };
            web.NewWindowRequested += (_, e) =>
            {
                // Les liens « nouvelle fenêtre » s'ouvrent dans le navigateur du système.
                e.Handled = true;
                if (e.Request is { } uri && Cubane.Core.Projects.PreviewAddress.CanOpenExternal(uri))
                {
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
                    }
                    catch (Exception) { /* sans navigateur par défaut : ignoré */ }
                }
            };
            Host.Children.Add(web);
            Placeholder.IsVisible = false;
            _web = web;
            return web;
        }
        catch (Exception ex)
        {
            ShowEngineError(ex);
            return null;
        }
    }

    private void Navigate(Uri uri)
    {
        try
        {
            EnsureWebView()?.Navigate(uri);
        }
        catch (Exception ex)
        {
            ShowEngineError(ex);
        }
    }

    private void OnAction(string action)
    {
        if (_web is null)
            return;
        try
        {
            switch (action)
            {
                case "back" when _web.CanGoBack:
                    _web.GoBack();
                    break;
                case "forward" when _web.CanGoForward:
                    _web.GoForward();
                    break;
                case "reload":
                    _web.Refresh();
                    break;
            }
        }
        catch (Exception ex)
        {
            ShowEngineError(ex);
        }
    }

    private void ShowEngineError(Exception ex)
    {
        if (_vm is null)
            return;
        var prerequisite = OperatingSystem.IsWindows()
            ? "Installez le runtime Microsoft Edge WebView2 (« Evergreen »)."
            : OperatingSystem.IsLinux()
                ? "Installez WebKitGTK 4.1 (paquet libwebkit2gtk-4.1-0 ou webkit2gtk4.1 selon la distribution)."
                : "Le moteur web du système est requis.";
        _vm.IsLoading = false;
        _vm.ErrorMessage = $"Moteur web indisponible : {ex.Message}\n{prerequisite} En attendant, « ↗ » ouvre la page dans le navigateur.";
    }

    private void OnAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _vm?.GoCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}
