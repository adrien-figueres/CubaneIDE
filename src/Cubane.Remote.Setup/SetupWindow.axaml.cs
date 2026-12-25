using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Cubane.Remote.Setup;

public sealed partial class SetupWindow : Window
{
    public static readonly IValueConverter NumberBrush =
        new FuncValueConverter<bool, IBrush>(current => new SolidColorBrush(Color.Parse(current ? "#2B1812" : "#E3D8DF")));

    public SetupWindow() => InitializeComponent();

    private SetupViewModel? Model => DataContext as SetupViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is not { } model) return;
        model.CloseRequested += Close;
        NewCertificate.IsChecked = model is { KeepCertificate: false, OwnCertificate: false };
    }

    // Fermer au milieu d'une installation la laisserait incomplète ; « Annuler » rétablit l'état précédent.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (Model?.CanClose == false) e.Cancel = true;
        base.OnClosing(e);
    }

    private void Drag(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e);
    }

    private void CloseClick(object? sender, RoutedEventArgs e) => Close();

    private async void BrowseCertificate(object? sender, RoutedEventArgs e)
    {
        var key = (sender as Control)?.Tag as string == "key";
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = key ? "Clé du certificat" : "Certificat" });
        if (Model is not { } model || files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        if (key) model.CertificateKeyPath = path; else model.CertificatePath = path;
    }

    private void OpenUrl(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not string url) return;
        // Par l'Explorateur : le navigateur ne doit pas hériter des droits d'administrateur de l'installeur.
        if (OperatingSystem.IsWindows())
            Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), [url])?.Dispose();
        else Process.Start("xdg-open", [url])?.Dispose();
    }
}
