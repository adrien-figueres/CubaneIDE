using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cubane.Core.Cloud;

/// <summary>Compte Linux du serveur.</summary>
internal sealed record ServiceAccount(int Uid, int Gid);

/// <summary>Ce qui change d'un hébergement à l'autre : permissions, enregistrement, arrêt et suppression.</summary>
internal abstract class CloudHostTarget(CloudSetupPaths paths, ICommandRunner runner)
{
    protected CloudSetupPaths Paths { get; } = paths;
    protected ICommandRunner Runner { get; } = runner;

    public abstract string Files { get; }
    /// <summary>Avant la version 1.000.02, le programme s'appelait Cubane.Remote : un retour arrière doit le retrouver.</summary>
    protected string Executable(string extension = "")
    {
        var former = Path.Combine(Paths.Server, "Cubane.Remote" + extension);
        return File.Exists(former) ? former : Path.Combine(Paths.Server, "Cubane.Cloud" + extension);
    }
    public abstract Task CheckAsync(CloudSetupPlan plan, CancellationToken ct);
    public abstract Task<bool> ExistsAsync(CancellationToken ct);
    public abstract Task StopAsync(CancellationToken ct);
    /// <summary>Enregistre puis démarre. Appelée aussi pour rétablir la version précédente.</summary>
    public abstract Task StartAsync(CloudInstallation installation, Action<string>? log, CancellationToken ct);
    public abstract Task RemoveAsync(CloudInstallation? installation, CancellationToken ct);
    /// <summary>Adresse d'écoute telle que le serveur la voit.</summary>
    public virtual void Adapt(CloudServerConfig config) { }
    /// <summary>Donne au serveur l'accès à ses fichiers privés, et à eux seuls.</summary>
    public abstract Task ProtectDataAsync(CloudInstallation installation, CancellationToken ct);

    /// <summary>Retire les droits donnés à une version antérieure sur les dossiers des utilisateurs.</summary>
    public virtual Task ForgetProfilesAsync(CloudInstallation installation, CancellationToken ct) => Task.CompletedTask;
    /// <summary>Le compte du serveur vient d'être créé par cette installation.</summary>
    public bool CreatedAccount { get; protected set; }
    public virtual Task RemoveAccountAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Boîte de dépôt des versions antérieures (ADR 0034).</summary>
    public static string Inbox(string profile) => Path.Combine(profile, "agents", "remote", "inbox");

    protected async Task<string> RunAsync(string error, CancellationToken ct, string program, params string[] arguments)
    {
        var result = await Runner.RunAsync(program, arguments, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0) throw new CloudSetupException($"{error}{Environment.NewLine}{Tail(result.Output)}".Trim());
        return result.Output;
    }

    protected static string Tail(string output) => string.Join(Environment.NewLine, output.Split('\n').TakeLast(12)).Trim();
}

internal sealed partial class WindowsServiceTarget(CloudSetupPaths paths, ICommandRunner runner) : CloudHostTarget(paths, runner)
{
    public const string Name = "CubaneRemote";
    /// <summary>Compte virtuel géré par Windows : aucun mot de passe, aucun droit en dehors de ceux donnés ici.</summary>
    private const string Account = @"NT SERVICE\" + Name;
    private const int NotStarted = 1062, NotFound = 1060;
    private const string System = "*S-1-5-18", Administrators = "*S-1-5-32-544";

    public override string Files => Paths.Server;
    private static string Tool(string name) => OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, name + ".exe") : name;
    private string Command => $"\"{Executable(".exe")}\" --data \"{Paths.Data}\"";

    public override Task CheckAsync(CloudSetupPlan plan, CancellationToken ct) => Task.CompletedTask;

    public override async Task<bool> ExistsAsync(CancellationToken ct) =>
        (await Runner.RunAsync(Tool("sc"), ["query", Name], null, ct).ConfigureAwait(false)).ExitCode != NotFound;

    public override async Task StopAsync(CancellationToken ct)
    {
        var stop = await Runner.RunAsync(Tool("sc"), ["stop", Name], null, ct).ConfigureAwait(false);
        if (stop.ExitCode is NotStarted or NotFound) return;
        for (var attempt = 0; attempt < 60; attempt++)
        {
            var query = await Runner.RunAsync(Tool("sc"), ["query", Name], null, ct).ConfigureAwait(false);
            if (query.ExitCode == NotFound || Stopped().IsMatch(query.Output)) return;
            await Task.Delay(500, ct).ConfigureAwait(false);
        }
        throw new CloudSetupException("Le service CubaneCloud ne s'est pas arrêté.");
    }

    public override async Task StartAsync(CloudInstallation installation, Action<string>? log, CancellationToken ct)
    {
        var verb = await ExistsAsync(ct).ConfigureAwait(false) ? "config" : "create";
        await RunAsync("Le service Windows n'a pas pu être enregistré.", ct, Tool("sc"), verb, Name,
            "binPath=", Command, "start=", "auto", "obj=", Account, "DisplayName=", "CubaneCloud").ConfigureAwait(false);
        await RunAsync("Le service Windows n'a pas pu être décrit.", ct, Tool("sc"), "description", Name,
            "Serveur central de Cubane : comptes, appareils et accès à distance.").ConfigureAwait(false);
        await RunAsync("Le redémarrage automatique n'a pas pu être réglé.", ct, Tool("sc"), "failure", Name,
            "reset=", "86400", "actions=", "restart/5000/restart/30000/restart/60000").ConfigureAwait(false);

        // Le compte virtuel n'existe qu'une fois le service créé.
        await ProtectDataAsync(installation, ct).ConfigureAwait(false);
        await GrantAsync(Paths.Server, "RX", ct).ConfigureAwait(false);
        foreach (var profile in installation.Profiles ?? [])
        {
            await GrantAsync(profile.Path, "RX", ct).ConfigureAwait(false);
            await GrantAsync(Directory.CreateDirectory(Inbox(profile.Path)).FullName, "M", ct).ConfigureAwait(false);
        }
        await RunAsync("Le service CubaneCloud n'a pas démarré.", ct, Tool("sc"), "start", Name).ConfigureAwait(false);
    }

    public override async Task ProtectDataAsync(CloudInstallation installation, CancellationToken ct)
    {
        await RunAsync("Les données du serveur n'ont pas pu être protégées.", ct, Tool("icacls"), Paths.Data, "/inheritance:r",
            "/grant:r", System + ":(OI)(CI)F", "/grant:r", Administrators + ":(OI)(CI)F", "/Q").ConfigureAwait(false);
        await GrantAsync(Paths.Data, "RX", ct).ConfigureAwait(false);
        await GrantAsync(Paths.Keys, "M", ct).ConfigureAwait(false);
    }

    private Task GrantAsync(string folder, string right, CancellationToken ct) =>
        RunAsync($"L'accès du service au dossier {folder} n'a pas pu être réglé.", ct, Tool("icacls"), folder,
            "/grant:r", $"{Account}:(OI)(CI){right}", "/Q");

    public override async Task RemoveAsync(CloudInstallation? installation, CancellationToken ct)
    {
        await StopAsync(ct).ConfigureAwait(false);
        // Avant la suppression du service, tant que son nom de compte est connu de Windows.
        if (installation is not null) await ForgetProfilesAsync(installation, ct).ConfigureAwait(false);
        if (await ExistsAsync(ct).ConfigureAwait(false))
            await RunAsync("Le service Windows n'a pas pu être supprimé.", ct, Tool("sc"), "delete", Name).ConfigureAwait(false);
    }

    public override async Task ForgetProfilesAsync(CloudInstallation installation, CancellationToken ct)
    {
        foreach (var profile in installation.Profiles ?? [])
            foreach (var folder in new[] { Inbox(profile.Path), profile.Path }.Where(Directory.Exists))
                await Runner.RunAsync(Tool("icacls"), [folder, "/remove", Account, "/Q"], null, ct).ConfigureAwait(false);
    }

    [GeneratedRegex(@":\s*1\s+STOPPED")]
    private static partial Regex Stopped();
}

internal abstract class LinuxAwareTarget(CloudSetupPaths paths, ICommandRunner runner) : CloudHostTarget(paths, runner)
{
    private const string AccountName = "cubane-cloud";

    /// <summary>Compte système sans mot de passe ni dossier personnel, créé au besoin. Une version antérieure utilisait celui du profil.</summary>
    protected async Task<ServiceAccount> AccountAsync(CloudInstallation installation, CancellationToken ct)
    {
        if (installation.Profiles is { Length: > 0 } profiles)
        {
            var fields = (await RunAsync($"Le propriétaire de {profiles[0].Path} est inconnu.", ct, "stat", "-c", "%u:%g", "--", profiles[0].Path)
                .ConfigureAwait(false)).Trim().Split(':');
            return new(Number(fields[0]), Number(fields[1]));
        }
        const string error = "Le compte système du serveur n'a pas pu être créé.";
        if ((await Runner.RunAsync("id", ["-u", AccountName], null, ct).ConfigureAwait(false)).ExitCode != 0)
        {
            await RunAsync(error, ct, "useradd", "--system", "--user-group", "--no-create-home", "--home-dir", "/nonexistent",
                "--shell", "/bin/false", AccountName).ConfigureAwait(false);
            CreatedAccount = true;
        }
        return new(Number(await RunAsync(error, ct, "id", "-u", AccountName).ConfigureAwait(false)),
            Number(await RunAsync(error, ct, "id", "-g", AccountName).ConfigureAwait(false)));
    }

    private static int Number(string text) => int.Parse(text.Trim(), CultureInfo.InvariantCulture);

    public override async Task RemoveAccountAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) await Runner.RunAsync("userdel", [AccountName], null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Le dossier reste à root, donc le compte du service ne peut pas y placer de lien ; ses fichiers ne sont lisibles que
    /// par ce compte.
    /// </summary>
    public override async Task ProtectDataAsync(CloudInstallation installation, CancellationToken ct)
    {
        var owner = await AccountAsync(installation, ct).ConfigureAwait(false);
        var account = $"{owner.Uid}:{owner.Gid}";
        const string error = "Les données du serveur n'ont pas pu être protégées.";
        await RunAsync(error, ct, "chmod", "711", Paths.Data).ConfigureAwait(false);
        await RunAsync(error, ct, "chmod", "700", Paths.Keys).ConfigureAwait(false);
        string[] files = [Paths.Config, .. File.Exists(Paths.Certificate) ? new[] { Paths.Certificate } : []];
        await RunAsync(error, ct, "chmod", ["600", .. files]).ConfigureAwait(false);
        await RunAsync(error, ct, "chown", ["-h", account, .. files]).ConfigureAwait(false);
        // Contenu compris : une version antérieure le possédait sous un autre compte. « -h » et « -P » ne suivent aucun lien.
        await RunAsync(error, ct, "chown", "-R", "-P", "-h", account, Paths.Keys).ConfigureAwait(false);
    }
}

internal sealed class SystemdTarget(CloudSetupPaths paths, ICommandRunner runner) : LinuxAwareTarget(paths, runner)
{
    public const string Name = "cubane-remote.service";
    public override string Files => Paths.Server;

    public override Task CheckAsync(CloudSetupPlan plan, CancellationToken ct) => Directory.Exists("/run/systemd/system")
        ? Task.CompletedTask : throw new CloudSetupException("systemd ne fonctionne pas sur ce système. Choisissez Docker.");

    public override Task<bool> ExistsAsync(CancellationToken ct) => Task.FromResult(File.Exists(Paths.Unit));

    public override async Task StopAsync(CancellationToken ct)
    {
        if (File.Exists(Paths.Unit))
            await RunAsync("Le service CubaneCloud ne s'est pas arrêté.", ct, "systemctl", "stop", Name).ConfigureAwait(false);
    }

    public override async Task StartAsync(CloudInstallation installation, Action<string>? log, CancellationToken ct)
    {
        var owner = await AccountAsync(installation, ct).ConfigureAwait(false);
        await ProtectDataAsync(installation, ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Paths.Unit, Unit(installation, owner,
            Environment.GetEnvironmentVariable("DOTNET_SYSTEM_GLOBALIZATION_INVARIANT") == "1"), ct).ConfigureAwait(false);
        await RunAsync("systemd n'a pas pu lire le service.", ct, "systemctl", "daemon-reload").ConfigureAwait(false);
        await RunAsync("Le démarrage automatique n'a pas pu être activé.", ct, "systemctl", "enable", Name).ConfigureAwait(false);
        await RunAsync("Le service CubaneCloud n'a pas démarré.", ct, "systemctl", "restart", Name).ConfigureAwait(false);
    }

    internal string Unit(CloudInstallation installation, ServiceAccount owner, bool invariantGlobalization)
    {
        var unit = new StringBuilder();
        void Line(string text) => unit.Append(text).Append('\n');
        Line("# Généré par l'installeur de CubaneCloud ; remplacé à chaque mise à jour.");
        Line("[Unit]");
        Line("Description=CubaneCloud");
        Line("After=network-online.target");
        Line("Wants=network-online.target");
        Line("");
        Line("[Service]");
        Line($"User={owner.Uid}");
        Line($"Group={owner.Gid}");
        Line($"WorkingDirectory={Paths.Server}");
        Line($"ExecStart={Executable()} --data {Paths.Data}");
        if (invariantGlobalization) Line("Environment=DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1");
        Line("Restart=on-failure");
        Line("RestartSec=5");
        Line("NoNewPrivileges=true");
        Line("PrivateTmp=true");
        Line("PrivateDevices=true");
        Line("ProtectSystem=strict");
        Line(installation.Profiles is null ? "ProtectHome=true" : "ProtectHome=read-only");
        Line("ProtectKernelTunables=true");
        Line("ProtectControlGroups=true");
        Line("UMask=0077");
        if (installation.Port < 1024)
        {
            Line("AmbientCapabilities=CAP_NET_BIND_SERVICE");
            Line("CapabilityBoundingSet=CAP_NET_BIND_SERVICE");
        }
        else Line("CapabilityBoundingSet=");
        Line($"ReadWritePaths={Quote(Paths.Keys)}");
        // « - » : le service démarre même si le dossier a été supprimé depuis.
        foreach (var profile in installation.Profiles ?? []) Line($"ReadWritePaths={Quote("-" + Inbox(profile.Path))}");
        Line("");
        Line("[Install]");
        Line("WantedBy=multi-user.target");
        return unit.ToString();
    }

    private static string Quote(string path) => "\"" + path.Replace("\\", "\\\\").Replace("%", "%%") + "\"";

    public override async Task RemoveAsync(CloudInstallation? installation, CancellationToken ct)
    {
        if (!File.Exists(Paths.Unit)) return;
        await RunAsync("Le service CubaneCloud n'a pas pu être désactivé.", ct, "systemctl", "disable", "--now", Name).ConfigureAwait(false);
        File.Delete(Paths.Unit);
        await RunAsync("systemd n'a pas pu être actualisé.", ct, "systemctl", "daemon-reload").ConfigureAwait(false);
    }
}

internal sealed partial class DockerTarget(CloudSetupPaths paths, ICommandRunner runner) : LinuxAwareTarget(paths, runner)
{
    private const string Project = "cubane-remote";
    private const int InnerPort = 8765;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public override string Files => Paths.Docker;
    // JSON est un sous-ensemble de YAML : les chemins sont échappés sans règle particulière. Rangé avec les données,
    // le fichier survit au remplacement du dossier de l'image.
    private string Compose => Path.Combine(Paths.Data, "compose.json");
    private string[] Command(params string[] arguments) => ["compose", "-p", Project, "-f", Compose, .. arguments];

    public override async Task CheckAsync(CloudSetupPlan plan, CancellationToken ct)
    {
        var info = await Runner.RunAsync("docker", ["info", "--format", "{{.OSType}}"], null, ct).ConfigureAwait(false);
        if (info.ExitCode != 0) throw new CloudSetupException("Docker ne répond pas. Démarrez-le, puis réessayez.");
        if (info.Output.Contains("windows", StringComparison.OrdinalIgnoreCase))
            throw new CloudSetupException("Docker utilise les conteneurs Windows. Passez aux conteneurs Linux.");
        await RunAsync("Docker Compose est absent. Installez son extension « compose ».", ct, "docker", "compose", "version").ConfigureAwait(false);
    }

    public override Task<bool> ExistsAsync(CancellationToken ct) => Task.FromResult(File.Exists(Compose));

    public override async Task StopAsync(CancellationToken ct)
    {
        if (File.Exists(Compose))
            await RunAsync("Le conteneur CubaneCloud ne s'est pas arrêté.", ct, "docker", Command("stop")).ConfigureAwait(false);
    }

    public override void Adapt(CloudServerConfig config)
    {
        config.Container = true;
        config.Port = InnerPort;
    }

    public override async Task StartAsync(CloudInstallation installation, Action<string>? log, CancellationToken ct)
    {
        var owner = OperatingSystem.IsWindows() ? null : await AccountAsync(installation, ct).ConfigureAwait(false);
        await ProtectDataAsync(installation, ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(Compose, ComposeFile(installation, owner), ct).ConfigureAwait(false);
        var up = await Runner.RunAsync("docker", Command("up", "-d", "--build", "--force-recreate"),
            line => { if (Stage().IsMatch(line)) log?.Invoke(line.Trim()); }, ct).ConfigureAwait(false);
        if (up.ExitCode != 0) throw new CloudSetupException("Le conteneur n'a pas pu être créé." + Environment.NewLine
            + Tail(string.Join('\n', up.Output.Split('\n').Where(line => !line.Contains("sha256:")))));
    }

    /// <summary>« #6 [cubane-remote 2/3] … » : les étapes, sans la progression de chaque téléchargement.</summary>
    [GeneratedRegex(@"^\s*#\d+ \[")]
    private static partial Regex Stage();

    internal string ComposeFile(CloudInstallation installation, ServiceAccount? owner)
    {
        // Compose remplace les $variables : « $$ » désigne un vrai dollar.
        static object Mount(string source, string target, bool readOnly) => new Dictionary<string, object>
        {
            ["type"] = "bind", ["source"] = source.Replace("$", "$$"), ["target"] = target, ["read_only"] = readOnly,
            ["bind"] = new Dictionary<string, object> { ["create_host_path"] = false }
        };
        var volumes = new List<object> { Mount(Paths.Data, "/data", true), Mount(Paths.Keys, "/data/keys", false) };
        foreach (var (i, profile) in (installation.Profiles ?? []).Index())
        {
            volumes.Add(Mount(profile.Path, "/profiles/" + i, true));
            volumes.Add(Mount(Inbox(profile.Path), $"/profiles/{i}/agents/remote/inbox", false));
        }
        var service = new Dictionary<string, object>
        {
            ["build"] = new Dictionary<string, object> { ["context"] = Paths.Docker.Replace("$", "$$") },
            ["image"] = "cubane-remote:local",
            ["ports"] = new[] { (installation.Network ? "" : "127.0.0.1:") + $"{installation.Port}:{InnerPort}" },
            ["volumes"] = volumes, ["read_only"] = true, ["tmpfs"] = new[] { "/tmp" },
            ["cap_drop"] = new[] { "ALL" }, ["security_opt"] = new[] { "no-new-privileges:true" },
            ["restart"] = "unless-stopped"
        };
        if (owner is not null) service["user"] = $"{owner.Uid}:{owner.Gid}";
        return JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["services"] = new Dictionary<string, object> { [Project] = service }
        }, Json);
    }

    public override Task ProtectDataAsync(CloudInstallation installation, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return base.ProtectDataAsync(installation, ct);
        // Docker Desktop lit les dossiers partagés sous le compte Windows de la personne connectée.
        var user = Environment.UserDomainName + "\\" + Environment.UserName;
        return RunAsync("Les données du serveur n'ont pas pu être protégées.", ct, Path.Combine(Environment.SystemDirectory, "icacls.exe"),
            Paths.Data, "/inheritance:r", "/grant:r", "*S-1-5-18:(OI)(CI)F", "/grant:r", "*S-1-5-32-544:(OI)(CI)F",
            "/grant:r", user + ":(OI)(CI)M", "/Q");
    }

    public override async Task RemoveAsync(CloudInstallation? installation, CancellationToken ct)
    {
        if (!File.Exists(Compose)) return;
        await RunAsync("Le conteneur n'a pas pu être supprimé. Vérifiez que Docker est démarré.", ct, "docker",
            Command("down", "--rmi", "local")).ConfigureAwait(false);
        await Runner.RunAsync("docker", ["image", "rm", "cubane-remote:local"], null, ct).ConfigureAwait(false);
        File.Delete(Compose);
    }
}
