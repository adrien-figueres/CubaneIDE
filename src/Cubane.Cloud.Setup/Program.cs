using Avalonia;
using Cubane.Core.Cloud;

namespace Cubane.Cloud.Setup;

internal static class Program
{
    internal static CloudInstaller CreateInstaller() => new(new ZipPayload(kind => typeof(Program).Assembly.GetManifestResourceStream(
        kind == CloudHostKind.Docker ? "docker.zip" : "server.zip")))
    {
        UpdateProgram = OperatingSystem.IsWindows() ? WindowsRegistration.Installed : null
    };

    /// <summary>
    /// « --uninstall » ouvre directement la désinstallation (Applications installées de Windows). Sans fenêtre, pour la tâche
    /// planifiée : « --auto-update » cherche et télécharge la nouvelle version, dont l'assistant s'installe avec « --apply-update ».
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        if (OperatingSystem.IsWindows() && args is ["--auto-update" or "--apply-update"])
        {
            var updater = new CloudUpdater(CreateInstaller());
            // L'échec est déjà consigné dans update.json, que l'administration affiche.
            try { (args[0] == "--auto-update" ? updater.RunAsync(scheduled: true) : updater.ApplyAsync(WindowsRegistration.Add)).GetAwaiter().GetResult(); return 0; }
            catch (Exception ex) when (ex is CloudSetupException or IOException or UnauthorizedAccessException) { return 1; }
        }
        return AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace().StartWithClassicDesktopLifetime(args);
    }
}
