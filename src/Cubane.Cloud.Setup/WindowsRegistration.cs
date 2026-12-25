using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Cubane.Core.Cloud;
using Microsoft.Win32;

namespace Cubane.Cloud.Setup;

/// <summary>Entrée « CubaneCloud » des Applications installées, avec une copie de l'installeur pour modifier ou désinstaller.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsRegistration
{
    private const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\CubaneRemote";
    private const int DelayUntilReboot = 4;
    private static string Root => CloudSetupPaths.Default().Root;
    public static string Installed => Path.Combine(Root, "Cubane.Cloud.Setup.exe");
    private static bool RunsInstalledCopy => string.Equals(Environment.ProcessPath, Installed, StringComparison.OrdinalIgnoreCase);

    public static void Add()
    {
        if (!RunsInstalledCopy) Copy();
        // Nom de l'assistant avant la version 1.000.02.
        File.Delete(Path.Combine(Root, "Cubane.Remote.Setup.exe"));
        using var key = Registry.LocalMachine.CreateSubKey(Key);
        key.SetValue("DisplayName", "CubaneCloud");
        key.SetValue("DisplayVersion", CloudInstaller.Version);
        key.SetValue("Publisher", "Cubane");
        key.SetValue("DisplayIcon", Installed);
        key.SetValue("InstallLocation", Root);
        key.SetValue("UninstallString", $"\"{Installed}\" --uninstall");
        key.SetValue("ModifyPath", $"\"{Installed}\"");
        key.SetValue("NoRepair", 1);
    }

    /// <summary>La tâche planifiée qui a lancé ce programme peut être encore en train de se fermer.</summary>
    private static void Copy()
    {
        for (var attempt = 1; ; attempt++)
            try { File.Copy(Environment.ProcessPath!, Installed, overwrite: true); return; }
            catch (IOException) when (attempt < 20) { Thread.Sleep(500); }
    }

    public static void Remove()
    {
        Registry.LocalMachine.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
        // Le programme en cours ne peut pas se supprimer : Windows le fera au prochain démarrage.
        if (RunsInstalledCopy) MoveFileEx(Installed, null, DelayUntilReboot);
        else File.Delete(Installed);
        if (!Directory.Exists(Root)) return;
        var left = Directory.EnumerateFileSystemEntries(Root).ToArray();
        if (left.Length == 0) Directory.Delete(Root);
        else if (RunsInstalledCopy && left.Length == 1) MoveFileEx(Root, null, DelayUntilReboot);
    }

    [DllImport("kernel32.dll", EntryPoint = "MoveFileExW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveFileEx(string source, string? target, int flags);
}
