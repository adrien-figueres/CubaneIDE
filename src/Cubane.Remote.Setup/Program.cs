using Avalonia;

namespace Cubane.Remote.Setup;

internal static class Program
{
    /// <summary>« --uninstall » ouvre directement la désinstallation (Applications installées de Windows).</summary>
    [STAThread]
    public static int Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
}
