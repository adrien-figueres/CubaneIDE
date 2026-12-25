using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.Json;
using Cubane.Core.Files;
using Cubane.Core.Updates;
using Cubane.Core.Versioning;

namespace Cubane.Core.Cloud;

/// <summary>Résultat de la dernière mise à jour lancée par la machine, lisible par le serveur. Ne contient aucun secret.</summary>
/// <param name="Error">Null après un succès.</param>
/// <param name="Installing">L'installation elle-même a échoué, et pas seulement le téléchargement.</param>
public sealed record CloudUpdateReport(string Version, DateTimeOffset Date, string? Error, bool Installing = false)
{
    public const string FileName = "update.json";

    public static CloudUpdateReport? Read(string path)
    {
        try { return JsonSerializer.Deserialize<CloudUpdateReport>(File.ReadAllText(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public async Task WriteAsync(string path)
    {
        await AtomicFile.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(this), CancellationToken.None).ConfigureAwait(false);
        // Le compte du serveur n'est pas propriétaire de ce fichier.
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
    }
}

/// <summary>
/// Passage nocturne qui installe les nouvelles versions : minuterie systemd ou tâche planifiée Windows. Le serveur, lui, garde un
/// compte sans droit sur ses propres fichiers.
/// </summary>
/// <param name="windowsProgram">Copie installée de l'assistant ; null si l'installation ne l'a pas posée.</param>
internal sealed class CloudUpdateSchedule(CloudSetupPaths paths, ICommandRunner runner, string? windowsProgram = null)
{
    public const string Name = "cubane-cloud-update";
    public const string WindowsTask = @"Cubane\Mise à jour de CubaneCloud";
    private string Folder => Path.GetDirectoryName(paths.Unit) ?? "";
    private string Service => Path.Combine(Folder, Name + ".service");
    private string Timer => Path.Combine(Folder, Name + ".timer");
    private static string Schtasks => Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    /// <summary>Docker Desktop n'est pas joignable depuis une tâche de Windows, et un Linux sans systemd n'a pas de minuterie.</summary>
    public bool IsPossible(CloudHostKind kind) => OperatingSystem.IsWindows()
        ? kind == CloudHostKind.WindowsService && windowsProgram is not null : Directory.Exists("/run/systemd/system");

    public async Task ApplyAsync(CloudInstallation installation, CancellationToken ct)
    {
        if (!installation.AutoUpdate) { await RemoveAsync(ct).ConfigureAwait(false); return; }
        if (OperatingSystem.IsWindows())
        {
            var file = Path.Combine(paths.Data, "update-task.xml");
            await File.WriteAllTextAsync(file, TaskXml(windowsProgram!), Encoding.Unicode, ct).ConfigureAwait(false);
            try { await RunAsync(ct, Schtasks, "/Create", "/TN", WindowsTask, "/XML", file, "/F").ConfigureAwait(false); }
            finally { File.Delete(file); }
            return;
        }
        await File.WriteAllTextAsync(Service, ServiceUnit(), ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Timer, TimerUnit, ct).ConfigureAwait(false);
        await RunAsync(ct, "systemctl", "daemon-reload").ConfigureAwait(false);
        await RunAsync(ct, "systemctl", "enable", "--now", Name + ".timer").ConfigureAwait(false);
    }

    public async Task RemoveAsync(CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            await runner.RunAsync(Schtasks, ["/Delete", "/TN", WindowsTask, "/F"], null, ct).ConfigureAwait(false);
            return;
        }
        if (!File.Exists(Timer)) return;
        await RunAsync(ct, "systemctl", "disable", "--now", Name + ".timer").ConfigureAwait(false);
        File.Delete(Timer);
        File.Delete(Service);
        await RunAsync(ct, "systemctl", "daemon-reload").ConfigureAwait(false);
    }

    private async Task RunAsync(CancellationToken ct, string program, params string[] arguments)
    {
        var result = await runner.RunAsync(program, arguments, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0) throw new CloudSetupException(result.Output.Length > 0 ? result.Output : $"{program} a échoué.");
    }

    internal string ServiceUnit() => string.Join('\n',
    [
        "# Généré par l'installeur de CubaneCloud ; remplacé à chaque mise à jour.",
        "[Unit]", "Description=Mise à jour de CubaneCloud", "After=network-online.target", "Wants=network-online.target", "",
        "[Service]", "Type=oneshot", "Environment=HOME=/root",
        .. Environment.GetEnvironmentVariable("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT") == "1" ? new[] { "Environment=DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1" } : [],
        $"ExecStart={paths.Server}/Cubane.Cloud update --scheduled", ""
    ]);

    // Horaire étalé : tous les serveurs ne demandent pas la même version au même instant.
    internal const string TimerUnit = "[Unit]\nDescription=Mise à jour nocturne de CubaneCloud\n\n[Timer]\nOnCalendar=*-*-* 03:00:00\n" +
                                      "RandomizedDelaySec=2h\nPersistent=true\n\n[Install]\nWantedBy=timers.target\n";

    internal static string TaskXml(string program) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>Installe la nuit les nouvelles versions de CubaneCloud.</Description></RegistrationInfo>
          <Triggers>
            <CalendarTrigger>
              <StartBoundary>2026-01-01T03:00:00</StartBoundary>
              <RandomDelay>PT2H</RandomDelay>
              <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>
            </CalendarTrigger>
          </Triggers>
          <Principals><Principal id="Author"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
          <Settings>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <StartWhenAvailable>true</StartWhenAvailable>
            <RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>
            <ExecutionTimeLimit>PT2H</ExecutionTimeLimit>
          </Settings>
          <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(program)}</Command><Arguments>--auto-update</Arguments></Exec></Actions>
        </Task>
        """;
}

/// <summary>
/// Installe la dernière version publiée en relançant son propre installeur, donc avec le même retour arrière qu'une mise à jour
/// faite à la main. S'exécute en administrateur, hors du serveur.
/// </summary>
public sealed class CloudUpdater(CloudInstaller installer, ReleaseFeed? feed = null, ICommandRunner? runner = null)
{
    private readonly ReleaseFeed _feed = feed ?? new();
    private readonly ICommandRunner _runner = runner ?? new CommandRunner();

    /// <summary>Lance l'installeur Windows téléchargé et rend la main : il remplace le programme en cours. Remplacé dans les tests.</summary>
    internal Action<string> Launch { get; init; } = package =>
        Process.Start(new ProcessStartInfo(package, ["--apply-update"]) { UseShellExecute = false })?.Dispose();

    /// <param name="scheduled">Passage automatique : respecte le réglage et n'insiste pas après une installation ratée.</param>
    /// <returns>Compte rendu destiné à l'utilisateur.</returns>
    public async Task<string> RunAsync(bool scheduled, IProgress<string>? steps = null, CancellationToken ct = default)
    {
        var current = installer.Current() ?? throw new CloudSetupException("CubaneCloud n'est pas installé.");
        if (scheduled && !current.AutoUpdate) return "Les mises à jour automatiques sont désactivées.";
        // Une version d'avant ce format est forcément plus ancienne.
        if (!ReleaseVersion.TryParse(current.Version, out var installed)) installed = default;
        var target = "";
        var installing = false;
        try
        {
            steps?.Report("Recherche d'une nouvelle version");
            if (await _feed.FindUpdateAsync(installed, ct).ConfigureAwait(false) is not { } release)
            {
                await new CloudUpdateReport(current.Version, DateTimeOffset.Now, null).WriteAsync(installer.Paths.UpdateReport).ConfigureAwait(false);
                return $"CubaneCloud {current.Version} : aucune version plus récente n'est publiée.";
            }
            target = release.Version.ToString();
            if (scheduled && CloudUpdateReport.Read(installer.Paths.UpdateReport) is { Error: not null, Installing: true } last && last.Version == target)
                return $"L'installation de la version {target} a déjà échoué. Lancez-la à la main.";

            steps?.Report($"Téléchargement de la version {target}");
            var work = installer.Paths.Update;
            if (Directory.Exists(work)) Directory.Delete(work, recursive: true);
            if (OperatingSystem.IsWindows())
            {
                var setup = await _feed.DownloadAsync(release, $"CubaneCloud-Setup-{release.FileVersion}.exe", work, null, ct).ConfigureAwait(false);
                installing = true;
                Launch(setup);
                return $"L'installation de la version {target} continue en arrière-plan.";
            }
            try
            {
                var name = $"cubane-cloud-{release.FileVersion}-linux-{(RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64")}";
                var archive = await _feed.DownloadAsync(release, name + ".tar.gz", work, null, ct).ConfigureAwait(false);
                await using (var stream = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress))
                    await TarFile.ExtractToDirectoryAsync(stream, work, overwriteFiles: false, ct).ConfigureAwait(false);
                steps?.Report($"Installation de la version {target}");
                installing = true;
                var result = await _runner.RunAsync("sh", [Path.Combine(work, name, "install.sh"), "setup", "--yes"], null, ct).ConfigureAwait(false);
                if (result.ExitCode != 0)
                    throw new CloudSetupException(result.Output.Split('\n').LastOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "L'installeur a échoué.");
            }
            finally
            {
                try { Directory.Delete(work, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            await new CloudUpdateReport(target, DateTimeOffset.Now, null).WriteAsync(installer.Paths.UpdateReport).ConfigureAwait(false);
            return $"CubaneCloud {target} est installé.";
        }
        catch (Exception ex) when (ex is UpdateException or CloudSetupException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            await new CloudUpdateReport(target, DateTimeOffset.Now, ex.Message, installing).WriteAsync(installer.Paths.UpdateReport).ConfigureAwait(false);
            throw new CloudSetupException(ex.Message, ex);
        }
    }

    /// <summary>Seconde moitié d'une mise à jour Windows, exécutée par le nouvel installeur : mêmes réglages, sans question.</summary>
    public async Task ApplyAsync(Action afterInstall, CancellationToken ct = default)
    {
        var version = CloudInstaller.Version;
        try
        {
            var current = installer.Current() ?? throw new CloudSetupException("CubaneCloud n'est pas installé.");
            await installer.InstallAsync(current.ToPlan(), null, null, ct).ConfigureAwait(false);
            afterInstall();
            await new CloudUpdateReport(version, DateTimeOffset.Now, null).WriteAsync(installer.Paths.UpdateReport).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CloudSetupException or IOException or UnauthorizedAccessException)
        {
            await new CloudUpdateReport(version, DateTimeOffset.Now, ex.Message, Installing: true).WriteAsync(installer.Paths.UpdateReport).ConfigureAwait(false);
            throw;
        }
    }
}
