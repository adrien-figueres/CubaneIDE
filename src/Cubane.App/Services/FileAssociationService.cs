using System.Diagnostics;
using System.Runtime.InteropServices;
using Cubane.Core.Files;
using Microsoft.Win32;

namespace Cubane.App.Services;

internal static class FileAssociationService
{
    public static void Register(string extensions)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Cette intégration est disponible sous Windows uniquement.");
        var executable = Environment.ProcessPath;
        if (!string.Equals(Path.GetFileName(executable), "Cubane.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Lancez Cubane.exe depuis son dossier publié pour configurer les associations.");
        var values = WindowsFileAssociations.CreateRegistration(executable!, extensions);
        foreach (var value in values)
        {
            using var key = Registry.CurrentUser.CreateSubKey(value.Key, writable: true);
            key.SetValue(value.Name, value.Value, RegistryValueKind.String);
        }
        // Rafraîchir le cache de l'Explorateur sans modifier les préférences UserChoice.
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    public static void OpenSettings()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException();
        Process.Start(new ProcessStartInfo(WindowsFileAssociations.SettingsUri) { UseShellExecute = true });
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
}
