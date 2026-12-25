using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Cubane.Core.Updates;

/// <summary>Façon dont cette copie de Cubane peut être remplacée.</summary>
public enum DesktopInstallKind
{
    /// <summary>Posée par l'installeur Windows, qui sait la remplacer.</summary>
    Installer,
    /// <summary>Archive Linux décompressée dans un dossier modifiable.</summary>
    Archive,
    /// <summary>Compilée sur place, ou dossier protégé : la nouvelle version s'installe à la main.</summary>
    Manual,
}

/// <summary>Mise à jour de Cubane Desktop : fichier à prendre, puis remplacement une fois l'application fermée.</summary>
public sealed class DesktopUpdate(string applicationDirectory)
{
    private const string LinuxExecutable = "Cubane";
    private readonly string _directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(applicationDirectory));

    public DesktopInstallKind Kind { get; } = Detect(applicationDirectory);

    private static DesktopInstallKind Detect(string directory)
    {
        if (OperatingSystem.IsWindows())
            return File.Exists(Path.Combine(directory, "unins000.exe")) ? DesktopInstallKind.Installer : DesktopInstallKind.Manual;
        // Une version autonome contient le moteur .NET ; un dossier de compilation ne doit pas être écrasé par une release.
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64
            || !File.Exists(Path.Combine(directory, LinuxExecutable)) || !File.Exists(Path.Combine(directory, "libcoreclr.so")))
            return DesktopInstallKind.Manual;
        try
        {
            var probe = Path.Combine(directory, ".cubane-" + Guid.NewGuid().ToString("N"));
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return DesktopInstallKind.Archive;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return DesktopInstallKind.Manual; }
    }

    public string AssetName(Release release) => Kind == DesktopInstallKind.Archive
        ? $"cubane-{release.FileVersion}-linux-x64.tar.gz" : $"Cubane-Setup-{release.FileVersion}.exe";

    /// <summary>
    /// À appeler une fois la fenêtre principale fermée : lance l'installeur, qui rouvrira Cubane, ou remplace les fichiers
    /// puis relance l'application.
    /// </summary>
    public void ApplyAndRestart(string package)
    {
        if (Kind == DesktopInstallKind.Installer)
        {
            Process.Start(new ProcessStartInfo(package, InstallerArguments(package)) { UseShellExecute = true })?.Dispose();
            return;
        }
        if (Kind != DesktopInstallKind.Archive) throw new UpdateException("Cette copie de Cubane se met à jour à la main.");
        ReplaceFiles(package, _directory);
        File.Delete(package);
        Process.Start(new ProcessStartInfo(Path.Combine(_directory, LinuxExecutable)) { UseShellExecute = false, WorkingDirectory = _directory })?.Dispose();
    }

    /// <summary>
    /// Installation silencieuse au même endroit et avec les mêmes droits : Inno Setup relit les choix de la première.
    /// « /RELANCER » est lu par installer\Cubane.iss.
    /// </summary>
    internal static string[] InstallerArguments(string package) =>
        ["/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-", "/RELANCER=1", "/LOG=" + Path.ChangeExtension(package, ".log")];

    /// <summary>
    /// Remplace les fichiers livrés, un par un et par renommage : le programme en cours garde les siens ouverts, et ce que
    /// l'utilisateur a ajouté dans le dossier n'est pas touché. Un échec remet les fichiers précédents.
    /// </summary>
    internal static void ReplaceFiles(string archive, string directory)
    {
        var work = Path.Combine(directory, ".cubane-mise-a-jour");
        var (staged, saved) = (Path.Combine(work, "nouveau"), Path.Combine(work, "ancien"));
        if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
        var replaced = new Stack<(string Target, string? Backup)>();
        try
        {
            Directory.CreateDirectory(staged);
            using (var stream = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress))
                TarFile.ExtractToDirectory(stream, staged, overwriteFiles: false);
            // L'archive contient un seul dossier, au nom de la version.
            if (Directory.GetDirectories(staged) is not [var root] || !File.Exists(Path.Combine(root, LinuxExecutable)))
                throw new UpdateException("L'archive téléchargée ne contient pas Cubane.");
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToArray())
            {
                var relative = Path.GetRelativePath(root, file);
                var target = Path.Combine(directory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string? backup = null;
                if (File.Exists(target))
                {
                    backup = Path.Combine(saved, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Move(target, backup);
                }
                replaced.Push((target, backup));
                File.Move(file, target);
            }
        }
        catch (Exception ex)
        {
            foreach (var (target, backup) in replaced)
            {
                // Un dossier peut occuper la place : File.Delete échouerait et interromprait la remise en état.
                if (File.Exists(target)) File.Delete(target);
                if (backup is not null) File.Move(backup, target);
            }
            if (ex is UpdateException) throw;
            throw new UpdateException("Les fichiers de Cubane n'ont pas pu être remplacés : " + ex.Message, ex);
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
