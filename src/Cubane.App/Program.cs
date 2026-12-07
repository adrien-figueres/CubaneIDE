using Avalonia;

namespace Cubane.App;

internal static class Program
{
    /// <summary>
    /// Point d'entrée. Argument facultatif : un dossier ou un fichier à ouvrir
    /// (prévu pour les associations de fichiers, qui ne sont jamais modifiées sans action de l'utilisateur).
    /// </summary>
    [STAThread]
    public static int Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // Utilisé aussi par le concepteur visuel.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
