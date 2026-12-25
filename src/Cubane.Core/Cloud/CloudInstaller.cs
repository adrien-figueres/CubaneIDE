using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cubane.Core.Files;

namespace Cubane.Core.Cloud;

/// <param name="Fingerprint">Empreinte SHA-256 à comparer dans le navigateur ; null en HTTP.</param>
/// <param name="Warning">Installation réussie, mais un point reste à régler.</param>
public sealed record CloudSetupResult(IReadOnlyList<string> Urls, string? Fingerprint, string? Warning);

/// <summary>Installe, met à jour et retire CubaneCloud. Un échec rétablit la version précédente ou ne laisse rien derrière lui.</summary>
public sealed class CloudInstaller(ICloudPayload payload, CloudSetupPaths? paths = null, ICommandRunner? runner = null)
{
    private const string FirewallRule = "Cubane Remote"; // nom d'origine, pour retrouver la règle existante
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly CloudSetupPaths _paths = paths ?? CloudSetupPaths.Default();
    private readonly ICommandRunner _runner = runner ?? new CommandRunner();

    /// <summary>Contrôle final ; remplacé dans les tests.</summary>
    internal Func<CloudInstallation, CancellationToken, Task>? Probe { get; init; }

    public static string Version =>
        typeof(CloudInstaller).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    public string DataDirectory => _paths.Data;
    internal CloudSetupPaths Paths => _paths;

    /// <summary>Copie installée de l'assistant Windows, que la tâche planifiée relance ; null hors de cet assistant.</summary>
    public string? UpdateProgram { get; init; }
    private CloudUpdateSchedule Schedule => new(_paths, _runner, UpdateProgram);
    public bool CanAutoUpdate(CloudHostKind kind) => Schedule.IsPossible(kind);

    /// <summary>Installation en place, ou null.</summary>
    public CloudInstallation? Current()
    {
        try { return JsonSerializer.Deserialize<CloudInstallation>(File.ReadAllText(_paths.State), Json); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (JsonException ex) { throw new CloudSetupException($"{_paths.State} est illisible.", ex); }
    }

    public bool Has(CloudHostKind kind) => payload.Has(kind);

    private CloudHostTarget Target(CloudHostKind kind) => kind switch
    {
        CloudHostKind.WindowsService => new WindowsServiceTarget(_paths, _runner),
        CloudHostKind.Systemd => new SystemdTarget(_paths, _runner),
        _ => new DockerTarget(_paths, _runner)
    };

    public async Task<CloudSetupResult> InstallAsync(CloudSetupPlan plan, IProgress<string>? steps = null,
        Action<string>? log = null, CancellationToken ct = default)
    {
        steps?.Report("Vérification des choix");
        var current = Current();
        if (current is not null && current.Kind != plan.Kind)
            throw new CloudSetupException("Pour changer de mode d'installation, désinstallez d'abord CubaneCloud.");
        if (plan.Check(current) is { } problem) throw new CloudSetupException(problem);
        if (!payload.Has(plan.Kind)) throw new CloudSetupException("Cet installeur ne contient pas ce mode d'installation.");
        var target = Target(plan.Kind);
        await target.CheckAsync(plan, ct).ConfigureAwait(false);

        var installation = new CloudInstallation(plan.Kind, Version, plan.Port, plan.Network,
            plan.Network && !string.IsNullOrWhiteSpace(plan.Domain) ? plan.Domain.Trim() : null, plan.AdminUser.Trim(),
            AutoUpdate: plan.AutoUpdate && CanAutoUpdate(plan.Kind));
        var config = Configure(plan, installation, out var certificate);
        target.Adapt(config);

        var files = target.Files;
        var staged = files + ".new";
        var previous = files + ".old";
        var backup = new Dictionary<string, byte[]?>();
        var replaced = false;
        var stopped = false;
        var existed = await target.ExistsAsync(ct).ConfigureAwait(false);
        try
        {
            steps?.Report("Copie des fichiers");
            Delete(staged);
            await Task.Run(() => payload.CopyTo(plan.Kind, staged), ct).ConfigureAwait(false);

            if (existed)
            {
                steps?.Report("Arrêt de la version actuelle");
                stopped = true;
                await target.StopAsync(ct).ConfigureAwait(false);
            }
            Delete(previous);
            if (Directory.Exists(files)) await MoveAsync(files, previous, ct).ConfigureAwait(false);
            replaced = true;
            await MoveAsync(staged, files, ct).ConfigureAwait(false);

            steps?.Report("Enregistrement de la configuration");
            CreateDataDirectory();
            foreach (var file in new[] { _paths.Config, _paths.Certificate, _paths.State })
                backup[file] = File.Exists(file) ? await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false) : null;
            // Protège le dossier avant d'y écrire le certificat et l'empreinte du mot de passe.
            await WritePrivateAsync(_paths.Config, System.Text.Encoding.UTF8.GetBytes(config.ToJson()), ct).ConfigureAwait(false);
            if (certificate is not null) await WritePrivateAsync(_paths.Certificate, certificate, ct).ConfigureAwait(false);

            steps?.Report(plan.Kind == CloudHostKind.Docker ? "Création de l'image et du conteneur" : "Démarrage du service");
            await target.StartAsync(installation, log, ct).ConfigureAwait(false);
            await SetFirewallAsync(installation, ct).ConfigureAwait(false);

            steps?.Report("Contrôle du serveur");
            await (Probe ?? ProbeAsync)(installation, ct).ConfigureAwait(false);
            await WritePrivateAsync(_paths.State, JsonSerializer.SerializeToUtf8Bytes(installation, Json), ct).ConfigureAwait(false);
            try { Delete(previous); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* repris à la prochaine mise à jour */ }
            // Le serveur ne lit plus les dossiers des utilisateurs : les droits d'une ancienne version n'ont plus lieu d'être.
            if (current is not null) await target.ForgetProfilesAsync(current, ct).ConfigureAwait(false);
            return new(plan.Urls(), Fingerprint(config), await ScheduleUpdatesAsync(installation, ct).ConfigureAwait(false));
        }
        catch (Exception failure)
        {
            steps?.Report("Retour à l'état précédent");
            var problems = await RollBackAsync(target, current, existed, stopped, replaced, backup).ConfigureAwait(false);
            if (failure is OperationCanceledException && problems is null) throw;
            var message = failure is CloudSetupException or OperationCanceledException ? failure.Message : "L'installation a échoué : " + failure.Message;
            throw new CloudSetupException(problems is null ? message : message + Environment.NewLine + problems, failure);
        }
    }

    public async Task UninstallAsync(bool deleteData, IProgress<string>? steps = null, CancellationToken ct = default)
    {
        var current = Current() ?? throw new CloudSetupException("CubaneCloud n'est pas installé par cet installeur.");
        await Schedule.RemoveAsync(ct).ConfigureAwait(false);
        steps?.Report("Arrêt et suppression du serveur");
        await Target(current.Kind).RemoveAsync(current, ct).ConfigureAwait(false);
        if (OperatingSystem.IsWindows()) await RemoveFirewallAsync(ct).ConfigureAwait(false);
        steps?.Report("Suppression des fichiers");
        Delete(_paths.Update);
        foreach (var folder in new[] { _paths.Server, _paths.Docker })
            foreach (var path in new[] { folder, folder + ".new", folder + ".old" }) Delete(path);
        // Sans données conservées, une nouvelle installation repart de zéro ; les PC des utilisateurs ne sont jamais touchés.
        if (deleteData)
        {
            Delete(_paths.Data);
            await Target(current.Kind).RemoveAccountAsync(ct).ConfigureAwait(false);
        }
        else File.Delete(_paths.State);
        if (Directory.Exists(_paths.Root) && !Directory.EnumerateFileSystemEntries(_paths.Root).Any()) Directory.Delete(_paths.Root);
    }

    /// <summary>Le serveur tourne déjà : une planification impossible se signale, sans annuler l'installation.</summary>
    private async Task<string?> ScheduleUpdatesAsync(CloudInstallation installation, CancellationToken ct)
    {
        try
        {
            // Sous Linux, l'image Docker ne contient rien d'exécutable par l'hôte : le programme de mise à jour est posé à côté.
            if (installation is { Kind: CloudHostKind.Docker, AutoUpdate: true } && OperatingSystem.IsLinux() && payload.Has(CloudHostKind.Systemd))
            {
                var staged = _paths.Server + ".new";
                Delete(staged);
                await Task.Run(() => payload.CopyTo(CloudHostKind.Systemd, staged), ct).ConfigureAwait(false);
                Delete(_paths.Server);
                await MoveAsync(staged, _paths.Server, ct).ConfigureAwait(false);
            }
            await Schedule.ApplyAsync(installation, ct).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CloudSetupException)
        {
            return "Les mises à jour automatiques n'ont pas pu être programmées : " + ex.Message;
        }
    }

    private CloudServerConfig Configure(CloudSetupPlan plan, CloudInstallation installation, out byte[]? certificate)
    {
        var before = File.Exists(_paths.Config) ? CloudServerConfig.FromJson(File.ReadAllText(_paths.Config)) : null;
        var hash = plan.AdminPassword.Length > 0 ? CloudPassword.Hash(plan.AdminPassword) : before?.AdminPasswordHash;
        if (string.IsNullOrEmpty(hash)) throw new CloudSetupException("Choisissez un mot de passe administrateur.");
        certificate = null;
        var hosts = plan.Hosts();
        if (plan.Network)
        {
            var now = DateTimeOffset.Now;
            if (plan.Certificate == CloudCertificateSource.Provided)
                certificate = CloudCertificates.Import(plan.CertificatePath!, plan.CertificateKeyPath, plan.CertificatePassword, now);
            else if (plan.Certificate == CloudCertificateSource.Generated || !File.Exists(_paths.Certificate) || ExpiresSoon(now))
                certificate = CloudCertificates.CreateSelfSigned(hosts, now);
        }
        return new()
        {
            Port = installation.Port, Network = plan.Network, Certificate = plan.Network ? Path.GetFileName(_paths.Certificate) : null,
            Hosts = [.. hosts], AdminUser = installation.AdminUser, AdminPasswordHash = hash,
            AutoUpdate = installation.AutoUpdate
        };
    }

    /// <summary>Un certificat créé ici est renouvelé par une mise à jour ; un certificat fourni ne l'est que par l'utilisateur.</summary>
    private bool ExpiresSoon(DateTimeOffset now)
    {
        var (server, _) = CloudCertificates.Load(_paths.Certificate);
        using (server) return server.Subject is "CN=CubaneCloud" or "CN=Cubane Remote" && server.NotAfter < now.AddDays(90);
    }

    private string? Fingerprint(CloudServerConfig config)
    {
        if (config.Certificate is null) return null;
        var (server, _) = CloudCertificates.Load(_paths.Certificate);
        using (server) return CloudCertificates.Fingerprint(server);
    }

    private void CreateDataDirectory()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(_paths.Data);
        else Directory.CreateDirectory(_paths.Data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.CreateDirectory(_paths.Keys);
        if (!OperatingSystem.IsWindows()) return;
        var acl = _runner.RunAsync(Path.Combine(Environment.SystemDirectory, "icacls.exe"),
            [_paths.Data, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "/grant:r", "*S-1-5-32-544:(OI)(CI)F", "/Q"]).GetAwaiter().GetResult();
        if (acl.ExitCode != 0) throw new CloudSetupException("Les données du serveur n'ont pas pu être protégées.");
    }

    private static async Task WritePrivateAsync(string path, byte[] bytes, CancellationToken ct)
    {
        if (OperatingSystem.IsWindows()) { await AtomicFile.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false); return; }
        var temp = path + ".tmp";
        File.Delete(temp);
        await using (var stream = new FileStream(temp, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        }))
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Attend la réponse du serveur.</summary>
    private async Task ProbeAsync(CloudInstallation installation, CancellationToken ct)
    {
        string? expected = null;
        if (installation.Network)
        {
            var (server, _) = CloudCertificates.Load(_paths.Certificate);
            using (server) expected = server.Thumbprint;
        }
        using var handler = new HttpClientHandler
        {
            UseProxy = false,
            // Le nom ne correspond pas à 127.0.0.1 ; c'est l'identité exacte du certificat installé qui compte ici.
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) => certificate?.Thumbprint == expected
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        var url = $"{(installation.Network ? "https" : "http")}://127.0.0.1:{installation.Port}/health";
        var limit = DateTime.UtcNow.AddSeconds(45);
        while (true)
        {
            try
            {
                using var health = JsonDocument.Parse(await http.GetStringAsync(url, ct).ConfigureAwait(false));
                if (health.RootElement.TryGetProperty("status", out _)) return;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException ||
                                       ex is OperationCanceledException && !ct.IsCancellationRequested) { }
            if (DateTime.UtcNow > limit)
                throw new CloudSetupException("Le serveur ne répond pas. " + installation.Kind switch
                {
                    CloudHostKind.Docker => "Consultez « docker logs » du conteneur cubane-remote.",
                    CloudHostKind.Systemd => "Consultez « journalctl -u cubane-remote ».",
                    _ => "Consultez le journal Application de Windows."
                });
            await Task.Delay(500, ct).ConfigureAwait(false);
        }
    }

    // Le pare-feu Linux varie d'un système à l'autre : l'assistant indique quoi ouvrir sans y toucher.
    private async Task SetFirewallAsync(CloudInstallation installation, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return;
        await RemoveFirewallAsync(ct).ConfigureAwait(false);
        if (!installation.Network) return;
        var result = await _runner.RunAsync(Netsh, ["advfirewall", "firewall", "add", "rule", "name=" + FirewallRule, "dir=in",
            "action=allow", "protocol=TCP", "localport=" + installation.Port, "profile=private,domain"], null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0) throw new CloudSetupException("Le pare-feu Windows n'a pas pu être ouvert pour les réseaux privés.");
    }

    private static string Netsh => Path.Combine(Environment.SystemDirectory, "netsh.exe");
    private Task RemoveFirewallAsync(CancellationToken ct) =>
        _runner.RunAsync(Netsh, ["advfirewall", "firewall", "delete", "rule", "name=" + FirewallRule], null, ct);

    /// <returns>Null si l'état précédent est rétabli, sinon ce qu'il reste à faire.</returns>
    private async Task<string?> RollBackAsync(CloudHostTarget target, CloudInstallation? current, bool existed, bool stopped,
        bool replaced, Dictionary<string, byte[]?> backup)
    {
        // L'annulation demandée par l'utilisateur ne doit pas interrompre la remise en état.
        var ct = CancellationToken.None;
        var files = target.Files;
        try
        {
            if (!existed)
            {
                await target.RemoveAsync(current, ct).ConfigureAwait(false);
                if (target.CreatedAccount) await target.RemoveAccountAsync(ct).ConfigureAwait(false);
            }
            else if (replaced) await target.StopAsync(ct).ConfigureAwait(false);
            if (replaced)
            {
                if (Directory.Exists(files + ".old"))
                {
                    Delete(files);
                    await MoveAsync(files + ".old", files, ct).ConfigureAwait(false);
                }
                else if (!existed) Delete(files);
            }
            Delete(files + ".new");
            foreach (var (path, bytes) in backup)
                if (bytes is null) File.Delete(path);
                else await WritePrivateAsync(path, bytes, ct).ConfigureAwait(false);
            if (existed && stopped && current is not null)
            {
                await target.StartAsync(current, null, ct).ConfigureAwait(false);
                await SetFirewallAsync(current, ct).ConfigureAwait(false);
            }
            else if (!existed && OperatingSystem.IsWindows()) await RemoveFirewallAsync(ct).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex)
        {
            return "La remise en état est incomplète : " + ex.Message;
        }
    }

    /// <summary>Un antivirus ou l'arrêt du service peut retenir un fichier un court instant.</summary>
    private static async Task MoveAsync(string source, string target, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { Directory.Move(source, target); return; }
            catch (Exception ex) when (attempt < 20 && ex is IOException or UnauthorizedAccessException && attempt < 20)
            {
                await Task.Delay(500, ct).ConfigureAwait(false);
            }
        }
    }

    private static void Delete(string directory)
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
