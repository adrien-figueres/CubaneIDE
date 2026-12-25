using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cubane.Core.Files;

namespace Cubane.Core.Remote;

/// <param name="Fingerprint">Empreinte SHA-256 à comparer dans le navigateur ; null en HTTP.</param>
/// <param name="Warning">Installation réussie, mais un point reste à régler.</param>
public sealed record RemoteSetupResult(IReadOnlyList<string> Urls, string? Fingerprint, string? Warning);

/// <summary>Installe, met à jour et retire CubaneCloud. Un échec rétablit la version précédente ou ne laisse rien derrière lui.</summary>
public sealed class RemoteInstaller(IRemotePayload payload, RemoteSetupPaths? paths = null, ICommandRunner? runner = null)
{
    private const string FirewallRule = "Cubane Remote"; // nom d'origine, pour retrouver la règle existante
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly RemoteSetupPaths _paths = paths ?? RemoteSetupPaths.Default();
    private readonly ICommandRunner _runner = runner ?? new CommandRunner();

    /// <summary>Contrôle final ; remplacé dans les tests.</summary>
    internal Func<RemoteInstallation, CancellationToken, Task>? Probe { get; init; }

    public static string Version =>
        typeof(RemoteInstaller).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    public string DataDirectory => _paths.Data;

    /// <summary>Installation en place, ou null.</summary>
    public RemoteInstallation? Current()
    {
        try { return JsonSerializer.Deserialize<RemoteInstallation>(File.ReadAllText(_paths.State), Json); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (JsonException ex) { throw new RemoteSetupException($"{_paths.State} est illisible.", ex); }
    }

    public bool Has(RemoteHostKind kind) => payload.Has(kind);

    private RemoteHostTarget Target(RemoteHostKind kind) => kind switch
    {
        RemoteHostKind.WindowsService => new WindowsServiceTarget(_paths, _runner),
        RemoteHostKind.Systemd => new SystemdTarget(_paths, _runner),
        _ => new DockerTarget(_paths, _runner)
    };

    public async Task<RemoteSetupResult> InstallAsync(RemoteSetupPlan plan, IProgress<string>? steps = null,
        Action<string>? log = null, CancellationToken ct = default)
    {
        steps?.Report("Vérification des choix");
        var current = Current();
        if (current is not null && current.Kind != plan.Kind)
            throw new RemoteSetupException("Pour changer de mode d'installation, désinstallez d'abord CubaneCloud.");
        if (plan.Check(current) is { } problem) throw new RemoteSetupException(problem);
        if (!payload.Has(plan.Kind)) throw new RemoteSetupException("Cet installeur ne contient pas ce mode d'installation.");
        var target = Target(plan.Kind);
        await target.CheckAsync(plan, ct).ConfigureAwait(false);

        var installation = new RemoteInstallation(plan.Kind, Version, plan.Port, plan.Network,
            plan.Network && !string.IsNullOrWhiteSpace(plan.Domain) ? plan.Domain.Trim() : null, plan.AdminUser.Trim());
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

            steps?.Report(plan.Kind == RemoteHostKind.Docker ? "Création de l'image et du conteneur" : "Démarrage du service");
            await target.StartAsync(installation, log, ct).ConfigureAwait(false);
            await SetFirewallAsync(installation, ct).ConfigureAwait(false);

            steps?.Report("Contrôle du serveur");
            await (Probe ?? ProbeAsync)(installation, ct).ConfigureAwait(false);
            await WritePrivateAsync(_paths.State, JsonSerializer.SerializeToUtf8Bytes(installation, Json), ct).ConfigureAwait(false);
            try { Delete(previous); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* repris à la prochaine mise à jour */ }
            // Le serveur ne lit plus les dossiers des utilisateurs : les droits d'une ancienne version n'ont plus lieu d'être.
            if (current is not null) await target.ForgetProfilesAsync(current, ct).ConfigureAwait(false);
            return new(plan.Urls(), Fingerprint(config), null);
        }
        catch (Exception failure)
        {
            steps?.Report("Retour à l'état précédent");
            var problems = await RollBackAsync(target, current, existed, stopped, replaced, backup).ConfigureAwait(false);
            if (failure is OperationCanceledException && problems is null) throw;
            var message = failure is RemoteSetupException or OperationCanceledException ? failure.Message : "L'installation a échoué : " + failure.Message;
            throw new RemoteSetupException(problems is null ? message : message + Environment.NewLine + problems, failure);
        }
    }

    public async Task UninstallAsync(bool deleteData, IProgress<string>? steps = null, CancellationToken ct = default)
    {
        var current = Current() ?? throw new RemoteSetupException("CubaneCloud n'est pas installé par cet installeur.");
        steps?.Report("Arrêt et suppression du serveur");
        await Target(current.Kind).RemoveAsync(current, ct).ConfigureAwait(false);
        if (OperatingSystem.IsWindows()) await RemoveFirewallAsync(ct).ConfigureAwait(false);
        steps?.Report("Suppression des fichiers");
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

    private RemoteServerConfig Configure(RemoteSetupPlan plan, RemoteInstallation installation, out byte[]? certificate)
    {
        var before = File.Exists(_paths.Config) ? RemoteServerConfig.FromJson(File.ReadAllText(_paths.Config)) : null;
        var hash = plan.AdminPassword.Length > 0 ? RemotePassword.Hash(plan.AdminPassword) : before?.AdminPasswordHash;
        if (string.IsNullOrEmpty(hash)) throw new RemoteSetupException("Choisissez un mot de passe administrateur.");
        certificate = null;
        var hosts = plan.Hosts();
        if (plan.Network)
        {
            var now = DateTimeOffset.Now;
            if (plan.Certificate == RemoteCertificateSource.Provided)
                certificate = RemoteCertificates.Import(plan.CertificatePath!, plan.CertificateKeyPath, plan.CertificatePassword, now);
            else if (plan.Certificate == RemoteCertificateSource.Generated || !File.Exists(_paths.Certificate) || ExpiresSoon(now))
                certificate = RemoteCertificates.CreateSelfSigned(hosts, now);
        }
        return new()
        {
            Port = installation.Port, Network = plan.Network, Certificate = plan.Network ? Path.GetFileName(_paths.Certificate) : null,
            Hosts = [.. hosts], AdminUser = installation.AdminUser, AdminPasswordHash = hash
        };
    }

    /// <summary>Un certificat créé ici est renouvelé par une mise à jour ; un certificat fourni ne l'est que par l'utilisateur.</summary>
    private bool ExpiresSoon(DateTimeOffset now)
    {
        var (server, _) = RemoteCertificates.Load(_paths.Certificate);
        using (server) return server.Subject is "CN=CubaneCloud" or "CN=Cubane Remote" && server.NotAfter < now.AddDays(90);
    }

    private string? Fingerprint(RemoteServerConfig config)
    {
        if (config.Certificate is null) return null;
        var (server, _) = RemoteCertificates.Load(_paths.Certificate);
        using (server) return RemoteCertificates.Fingerprint(server);
    }

    private void CreateDataDirectory()
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(_paths.Data);
        else Directory.CreateDirectory(_paths.Data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.CreateDirectory(_paths.Keys);
        if (!OperatingSystem.IsWindows()) return;
        var acl = _runner.RunAsync(Path.Combine(Environment.SystemDirectory, "icacls.exe"),
            [_paths.Data, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "/grant:r", "*S-1-5-32-544:(OI)(CI)F", "/Q"]).GetAwaiter().GetResult();
        if (acl.ExitCode != 0) throw new RemoteSetupException("Les données du serveur n'ont pas pu être protégées.");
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
    private async Task ProbeAsync(RemoteInstallation installation, CancellationToken ct)
    {
        string? expected = null;
        if (installation.Network)
        {
            var (server, _) = RemoteCertificates.Load(_paths.Certificate);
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
                throw new RemoteSetupException("Le serveur ne répond pas. " + installation.Kind switch
                {
                    RemoteHostKind.Docker => "Consultez « docker logs » du conteneur cubane-remote.",
                    RemoteHostKind.Systemd => "Consultez « journalctl -u cubane-remote ».",
                    _ => "Consultez le journal Application de Windows."
                });
            await Task.Delay(500, ct).ConfigureAwait(false);
        }
    }

    // Le pare-feu Linux varie d'un système à l'autre : l'assistant indique quoi ouvrir sans y toucher.
    private async Task SetFirewallAsync(RemoteInstallation installation, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return;
        await RemoveFirewallAsync(ct).ConfigureAwait(false);
        if (!installation.Network) return;
        var result = await _runner.RunAsync(Netsh, ["advfirewall", "firewall", "add", "rule", "name=" + FirewallRule, "dir=in",
            "action=allow", "protocol=TCP", "localport=" + installation.Port, "profile=private,domain"], null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0) throw new RemoteSetupException("Le pare-feu Windows n'a pas pu être ouvert pour les réseaux privés.");
    }

    private static string Netsh => Path.Combine(Environment.SystemDirectory, "netsh.exe");
    private Task RemoveFirewallAsync(CancellationToken ct) =>
        _runner.RunAsync(Netsh, ["advfirewall", "firewall", "delete", "rule", "name=" + FirewallRule], null, ct);

    /// <returns>Null si l'état précédent est rétabli, sinon ce qu'il reste à faire.</returns>
    private async Task<string?> RollBackAsync(RemoteHostTarget target, RemoteInstallation? current, bool existed, bool stopped,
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
