using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace Cubane.Core.Cloud;

public sealed record CommandResult(int ExitCode, string Output);

public interface ICommandRunner
{
    /// <summary>Lance un programme sans interpréteur de commandes et attend sa fin.</summary>
    Task<CommandResult> RunAsync(string program, IReadOnlyList<string> arguments, Action<string>? output = null, CancellationToken ct = default);
}

public sealed class CommandRunner : ICommandRunner
{
    public async Task<CommandResult> RunAsync(string program, IReadOnlyList<string> arguments, Action<string>? output = null, CancellationToken ct = default)
    {
        var start = new ProcessStartInfo(Resolve(program))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = OperatingSystem.IsWindows() ? Environment.SystemDirectory : "/"
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        var text = new StringBuilder();
        void Read(object _, DataReceivedEventArgs e)
        {
            if (e.Data is null) return;
            lock (text) text.AppendLine(e.Data);
            output?.Invoke(e.Data);
        }
        process.OutputDataReceived += Read;
        process.ErrorDataReceived += Read;
        try { process.Start(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception)
        {
            throw new CloudSetupException($"{program} n'a pas pu être lancé.", ex);
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try { await process.WaitForExitAsync(ct).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        lock (text) return new(process.ExitCode, text.ToString().Trim());
    }

    /// <summary>
    /// Chemin complet du programme : l'installeur est lancé en administrateur, souvent depuis Téléchargements, et ne doit
    /// jamais exécuter un « docker.exe » posé à côté de lui.
    /// </summary>
    internal static string Resolve(string program)
    {
        if (Path.IsPathFullyQualified(program)) return program;
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(Path.IsPathFullyQualified);
        if (OperatingSystem.IsWindows()) folders = folders.Prepend(Environment.SystemDirectory);
        var name = OperatingSystem.IsWindows() ? program + ".exe" : program;
        return folders.Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists)
               ?? throw new CloudSetupException($"{program} est introuvable sur cet ordinateur.");
    }
}

/// <summary>Fichiers à installer : le serveur autonome pour un service, sa version portable pour l'image Docker.</summary>
public interface ICloudPayload
{
    bool Has(CloudHostKind kind);
    void CopyTo(CloudHostKind kind, string directory);
}

/// <summary>Fichiers déjà extraits à côté du programme (archive Linux).</summary>
public sealed class FolderPayload(string server, string docker) : ICloudPayload
{
    private string Source(CloudHostKind kind) => kind == CloudHostKind.Docker ? docker : server;
    public bool Has(CloudHostKind kind) => Directory.Exists(Source(kind));

    public void CopyTo(CloudHostKind kind, string directory)
    {
        var source = Source(kind);
        foreach (var folder in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories).Prepend(source))
            Directory.CreateDirectory(Path.Combine(directory, Path.GetRelativePath(source, folder)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(directory, Path.GetRelativePath(source, file)), overwrite: true);
    }
}

/// <summary>Archives intégrées à l'installeur Windows.</summary>
public sealed class ZipPayload(Func<CloudHostKind, Stream?> open) : ICloudPayload
{
    public bool Has(CloudHostKind kind) { using var stream = open(kind); return stream is not null; }

    public void CopyTo(CloudHostKind kind, string directory)
    {
        using var stream = open(kind) ?? throw new CloudSetupException("Cet installeur est incomplet. Téléchargez-le de nouveau.");
        ZipFile.ExtractToDirectory(stream, directory, overwriteFiles: true);
    }
}

/// <summary>Emplacements de l'installation, remplaçables dans les tests.</summary>
public sealed record CloudSetupPaths(string Root, string Data, string Unit)
{
    public string Server => Path.Combine(Root, "server");
    public string Docker => Path.Combine(Root, "docker");
    public string State => Path.Combine(Data, "setup.json");
    public string Config => Path.Combine(Data, CloudServerConfig.FileName);
    public string Certificate => Path.Combine(Data, "certificate.pfx");
    public string Keys => Path.Combine(Data, "keys");
    /// <summary>Paquet téléchargé, dans un dossier où seul un administrateur peut écrire.</summary>
    public string Update => Path.Combine(Root, "update");
    /// <summary>Résultat de la dernière mise à jour automatique, lu par l'administration.</summary>
    public string UpdateReport => Path.Combine(Data, CloudUpdateReport.FileName);

    /// <summary>
    /// Sous Windows, les données restent sous Program Files : contrairement à ProgramData, aucun compte ordinaire ne peut
    /// y préparer un dossier piégé avant l'installation.
    /// </summary>
    public static CloudSetupPaths Default()
    {
        if (!OperatingSystem.IsWindows())
            return new("/opt/cubane-remote", "/var/lib/cubane-remote", "/etc/systemd/system/cubane-remote.service");
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Cubane Remote");
        return new(root, Path.Combine(root, "data"), "");
    }
}

/// <summary>Installation en place, relue pour préremplir une mise à jour. Ne contient aucun secret.</summary>
/// <param name="AutoUpdate">Vrai aussi pour une installation antérieure à ce réglage.</param>
/// <param name="Profiles">Seulement pour une version antérieure à CubaneCloud : sert à la rétablir ou à retirer ses droits.</param>
public sealed record CloudInstallation(
    CloudHostKind Kind, string Version, int Port, bool Network, string? Domain, string AdminUser, CloudProfile[]? Profiles = null,
    bool AutoUpdate = true)
{
    public CloudSetupPlan ToPlan() => new()
    {
        Kind = Kind, Port = Port, Network = Network, Domain = Domain, AdminUser = AdminUser, AutoUpdate = AutoUpdate,
        Certificate = Network ? CloudCertificateSource.Keep : CloudCertificateSource.Generated
    };
}
