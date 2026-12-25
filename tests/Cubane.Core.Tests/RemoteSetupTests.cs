using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Cubane.Core.Remote;

namespace Cubane.Core.Tests;

public sealed class RemoteSetupTests : IDisposable
{
    private const string Password = "un mot de passe long";
    private readonly string _root = Directory.CreateTempSubdirectory("cubane-setup-").FullName;
    private readonly FakeRunner _runner = new();
    private readonly FakePayload _payload = new();
    private readonly RemoteSetupPaths _paths;
    private readonly string _profile;
    private Action _probe = () => { };

    public RemoteSetupTests()
    {
        var install = Path.Combine(_root, "install");
        _paths = new(install, Path.Combine(_root, "data"), Path.Combine(_root, "unit"));
        _profile = Directory.CreateDirectory(Path.Combine(_root, "mon $profil")).FullName;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private RemoteInstaller Installer() => new(_payload, _paths, _runner) { Probe = (_, _) => { _probe(); return Task.CompletedTask; } };

    private RemoteSetupPlan Plan(RemoteHostKind kind = RemoteHostKind.Docker, bool network = false) => new()
    {
        Kind = kind, Network = network, Port = FreePort(), AdminPassword = Password
    };

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private RemoteServerConfig Config() => RemoteServerConfig.FromJson(File.ReadAllText(_paths.Config))!;

    [Fact]
    public void Le_mot_de_passe_est_verifie_sans_etre_enregistre()
    {
        var hash = RemotePassword.Hash(Password, 1000);
        Assert.DoesNotContain(Password, hash);
        Assert.True(RemotePassword.Verify(Password, hash));
        Assert.False(RemotePassword.Verify(Password + " ", hash));
        Assert.NotEqual(hash, RemotePassword.Hash(Password, 1000));
        foreach (var damaged in new[] { "", "a.b.c.d", "pbkdf2-sha256.1000.zz.zz", "pbkdf2-sha256.1000.AA." })
            Assert.False(RemotePassword.Verify(Password, damaged));
    }

    [Fact]
    public void Le_certificat_cree_couvre_les_noms_et_se_reimporte()
    {
        var now = DateTimeOffset.Now;
        var file = Path.Combine(_root, "c.pfx");
        File.WriteAllBytes(file, RemoteCertificates.CreateSelfSigned(["cubane.exemple.fr", "192.168.1.20"], now));
        var (server, _) = RemoteCertificates.Load(file);
        using (server)
        {
            Assert.True(server.MatchesHostname("cubane.exemple.fr"));
            Assert.True(server.MatchesHostname("192.168.1.20"));
            Assert.True(server.MatchesHostname("localhost"));
            Assert.False(server.MatchesHostname("autre.fr"));
            Assert.True((server.NotAfter - server.NotBefore).TotalDays < 825);
        }
        Assert.NotEmpty(RemoteCertificates.Import(file, null, null, now));
        Assert.Throws<RemoteSetupException>(() => RemoteCertificates.Import(file, null, null, now.AddYears(3)));
    }

    [Fact]
    public void Un_certificat_PEM_est_converti_avec_sa_cle()
    {
        var pfx = X509CertificateLoader.LoadPkcs12(RemoteCertificates.CreateSelfSigned(["pem.exemple.fr"], DateTimeOffset.Now), null,
            X509KeyStorageFlags.Exportable);
        var certificate = Path.Combine(_root, "cert.pem");
        var key = Path.Combine(_root, "key.pem");
        File.WriteAllText(certificate, pfx.ExportCertificatePem());
        File.WriteAllText(key, pfx.GetECDsaPrivateKey()!.ExportPkcs8PrivateKeyPem());

        var file = Path.Combine(_root, "converti.pfx");
        File.WriteAllBytes(file, RemoteCertificates.Import(certificate, key, null, DateTimeOffset.Now));
        var (server, chain) = RemoteCertificates.Load(file);
        Assert.Equal(pfx.Thumbprint, server.Thumbprint);
        Assert.Empty(chain);
        Assert.Throws<RemoteSetupException>(() => RemoteCertificates.Import(certificate, null, null, DateTimeOffset.Now));
    }

    [Fact]
    public void Seuls_les_noms_configures_sont_acceptes()
    {
        var local = new RemoteServerConfig { Hosts = ["cubane.fr"] };
        Assert.True(local.AcceptsHost("LOCALHOST"));
        Assert.False(local.AcceptsHost("cubane.fr"));
        Assert.False(local.AcceptsHost("192.168.1.20"));
        var network = new RemoteServerConfig { Network = true, Hosts = ["cubane.fr"] };
        Assert.True(network.AcceptsHost("Cubane.fr"));
        Assert.True(network.AcceptsHost("192.168.1.20"));
        Assert.True(network.AcceptsHost("[fe80::1]"));
        Assert.False(network.AcceptsHost("pirate.fr"));
    }

    [Fact]
    public void Un_port_occupe_est_refuse_sauf_par_l_installation_en_place()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var plan = Plan();
        plan.Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Assert.Contains("déjà utilisé", plan.CheckPort());
        Assert.Null(plan.CheckPort(plan.Port));
        plan.Port = 0;
        Assert.NotNull(plan.CheckPort());
    }

    [Theory]
    [InlineData("cubane.exemple.fr", true)]
    [InlineData("https://cubane.exemple.fr", false)]
    [InlineData("cubane.exemple.fr:8443", false)]
    [InlineData("a b", false)]
    [InlineData("", true)]
    public void Le_domaine_est_un_nom_seul(string domain, bool valid) =>
        Assert.Equal(valid, new RemoteSetupPlan { Network = true, Domain = domain }.CheckAccess() is null);

    [Fact]
    public void Un_mot_de_passe_court_est_refuse()
    {
        var plan = Plan();
        plan.AdminPassword = "court";
        Assert.NotNull(plan.CheckAdmin());
        plan.AdminPassword = "";
        Assert.NotNull(plan.CheckAdmin());
        Assert.Null(plan.CheckAdmin(hasPassword: true));
    }

    [Fact]
    public async Task Docker_ne_monte_que_les_donnees_du_serveur()
    {
        var plan = Plan();
        await Installer().InstallAsync(plan);

        var config = Config();
        Assert.True(config.Container);
        Assert.False(config.Network);
        Assert.Equal(8765, config.Port);
        Assert.True(RemotePassword.Verify(Password, config.AdminPasswordHash!));

        using var compose = JsonDocument.Parse(File.ReadAllText(Path.Combine(_paths.Data, "compose.json")));
        var service = compose.RootElement.GetProperty("services").GetProperty("cubane-remote");
        Assert.Equal($"127.0.0.1:{plan.Port}:8765", service.GetProperty("ports")[0].GetString());
        var writable = service.GetProperty("volumes").EnumerateArray().Where(v => !v.GetProperty("read_only").GetBoolean())
            .Select(v => v.GetProperty("target").GetString()).ToArray();
        Assert.Equal(["/data/keys"], writable);
        Assert.Equal(2, service.GetProperty("volumes").GetArrayLength());
    }

    [Fact]
    public async Task Le_service_Windows_utilise_un_compte_sans_mot_de_passe_et_un_droit_d_ecriture_limite()
    {
        _runner.On("sc", "query", new(1060, ""), once: true);
        _runner.On("sc", "query", new(1060, ""), once: true);
        await Installer().InstallAsync(Plan(RemoteHostKind.WindowsService, network: true));

        var create = _runner.Calls.Single(c => c.Contains("create"));
        Assert.Contains(@"NT SERVICE\CubaneRemote", create);
        Assert.Contains($"\"{Path.Combine(_paths.Server, "Cubane.Remote.exe")}\" --data \"{_paths.Data}\"", create);
        var modify = _runner.Calls.Where(c => c.Any(a => a.EndsWith("(CI)M"))).Select(c => c[1]).ToArray();
        Assert.Equal([_paths.Keys], modify);
        Assert.True(File.Exists(_paths.Certificate));
        Assert.True(Config().Network);
    }

    [Fact]
    public void L_unite_systemd_isole_le_service()
    {
        var target = new SystemdTarget(_paths, _runner);
        var unit = target.Unit(new(RemoteHostKind.Systemd, "1", 443, true, null, "admin"), new(1000, 1001), false);
        Assert.Contains("User=1000\nGroup=1001\n", unit);
        Assert.Contains("ProtectHome=true", unit);
        Assert.Contains("AmbientCapabilities=CAP_NET_BIND_SERVICE", unit);
        Assert.DoesNotContain("INVARIANT", unit);
        Assert.Contains("CapabilityBoundingSet=\n", target.Unit(new(RemoteHostKind.Systemd, "1", 8765, true, null, "admin"), new(1, 1), true));
    }

    /// <summary>Installation d'avant CubaneCloud, qui avait des droits sur le dossier de l'utilisateur.</summary>
    private void MakeLegacy(RemoteInstallation current) => File.WriteAllText(_paths.State, JsonSerializer.Serialize(
        current with { Profiles = [new("PC Studio", _profile)] },
        new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));

    [Fact]
    public async Task La_mise_a_jour_d_une_ancienne_version_retire_ses_droits_sur_le_profil()
    {
        _runner.On("sc", "query", new(1060, ""), once: true);
        _runner.On("sc", "query", new(1060, ""), once: true);
        var installer = Installer();
        await installer.InstallAsync(Plan(RemoteHostKind.WindowsService));
        MakeLegacy(installer.Current()!);
        _runner.Calls.Clear();
        _runner.On("sc", "query", new(0, "STATE : 1  STOPPED"));
        await installer.InstallAsync(installer.Current()!.ToPlan());
        Assert.Contains(_runner.Calls, c => c[0] == "icacls" && c[1] == _profile && c.Contains("/remove"));
        Assert.DoesNotContain(_runner.Calls, c => c[1] == _profile && c.Contains("/grant:r"));
        Assert.Null(installer.Current()!.Profiles);
    }

    [Fact]
    public async Task Une_ancienne_version_retablie_retrouve_son_profil()
    {
        var installer = Installer();
        await installer.InstallAsync(Plan());
        MakeLegacy(installer.Current()!);
        _probe = () => throw new RemoteSetupException("Le serveur ne répond pas.");
        await Assert.ThrowsAsync<RemoteSetupException>(() => installer.InstallAsync(installer.Current()!.ToPlan()));
        Assert.Contains("mon $$profil", File.ReadAllText(Path.Combine(_paths.Data, "compose.json")));
        Assert.NotNull(installer.Current()!.Profiles);
    }

    [Fact]
    public async Task Une_mise_a_jour_conserve_le_mot_de_passe_et_le_certificat()
    {
        var installer = Installer();
        await installer.InstallAsync(Plan(network: true));
        var certificate = File.ReadAllBytes(_paths.Certificate);
        var hash = Config().AdminPasswordHash;

        _payload.Version = "2";
        var update = installer.Current()!.ToPlan();
        await installer.InstallAsync(update);
        Assert.Equal(certificate, File.ReadAllBytes(_paths.Certificate));
        Assert.Equal(hash, Config().AdminPasswordHash);
        Assert.Equal("2", File.ReadAllText(Path.Combine(_paths.Docker, "version")));
        Assert.False(Directory.Exists(_paths.Docker + ".old"));
    }

    [Fact]
    public async Task Une_premiere_installation_ratee_ne_laisse_ni_programme_ni_configuration()
    {
        _probe = () => throw new RemoteSetupException("Le serveur ne répond pas.");
        var installer = Installer();
        var error = await Assert.ThrowsAsync<RemoteSetupException>(() => installer.InstallAsync(Plan()));
        Assert.Equal("Le serveur ne répond pas.", error.Message);
        Assert.Null(installer.Current());
        Assert.False(Directory.Exists(_paths.Docker));
        Assert.False(File.Exists(_paths.Config));
        Assert.Contains(_runner.Calls, c => c.Contains("down"));
    }

    [Fact]
    public async Task Une_mise_a_jour_ratee_retablit_la_version_precedente()
    {
        var installer = Installer();
        await installer.InstallAsync(Plan());
        var before = File.ReadAllText(_paths.Config);
        var state = installer.Current()!;

        _payload.Version = "2";
        _probe = () => throw new RemoteSetupException("Le serveur ne répond pas.");
        var update = state.ToPlan();
        update.AdminPassword = "un autre mot de passe";
        await Assert.ThrowsAsync<RemoteSetupException>(() => installer.InstallAsync(update));
        Assert.Equal("1", File.ReadAllText(Path.Combine(_paths.Docker, "version")));
        Assert.Equal(before, File.ReadAllText(_paths.Config));
        Assert.Equal(state.Port, installer.Current()!.Port);
        Assert.Contains("up", _runner.Calls[^1]);
    }

    [Fact]
    public async Task La_desinstallation_garde_les_reglages_sur_demande()
    {
        var installer = Installer();
        await installer.InstallAsync(Plan());
        await installer.UninstallAsync(deleteData: false);
        Assert.Null(installer.Current());
        Assert.True(File.Exists(_paths.Config));
        await installer.InstallAsync(Plan());
        await installer.UninstallAsync(deleteData: true);
        Assert.False(Directory.Exists(_paths.Data));
        Assert.False(Directory.Exists(_paths.Root));
        await Assert.ThrowsAsync<RemoteSetupException>(() => installer.UninstallAsync(true));
    }

    [Fact]
    public async Task Changer_de_mode_demande_une_desinstallation()
    {
        var installer = Installer();
        await installer.InstallAsync(Plan());
        var other = installer.Current()!.ToPlan();
        other.Kind = RemoteHostKind.WindowsService;
        Assert.Contains("désinstallez", (await Assert.ThrowsAsync<RemoteSetupException>(() => installer.InstallAsync(other))).Message);
    }

    private sealed class FakePayload : IRemotePayload
    {
        public string Version { get; set; } = "1";
        public bool Has(RemoteHostKind kind) => true;
        public void CopyTo(RemoteHostKind kind, string directory)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "version"), Version);
        }
    }

    private sealed class FakeRunner : ICommandRunner
    {
        private readonly List<(string Program, string Verb, CommandResult Result, bool Once)> _answers = [];
        public List<string[]> Calls { get; } = [];
        public void On(string program, string verb, CommandResult result, bool once = false) => _answers.Add((program, verb, result, once));

        public Task<CommandResult> RunAsync(string program, IReadOnlyList<string> arguments, Action<string>? output = null, CancellationToken ct = default)
        {
            var name = Path.GetFileNameWithoutExtension(program);
            Calls.Add([name, .. arguments]);
            var index = _answers.FindIndex(a => a.Program == name && arguments.Contains(a.Verb));
            if (index < 0) return Task.FromResult(new CommandResult(0, name switch { "stat" => "1000:1000", "id" => "990", _ => "" }));
            var answer = _answers[index];
            if (answer.Once) _answers.RemoveAt(index);
            return Task.FromResult(answer.Result);
        }
    }
}
