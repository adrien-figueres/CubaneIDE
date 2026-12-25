using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Cubane.Core.Cloud;
using Cubane.Core.Remote;
using Cubane.Remote.Setup;

internal static class Program
{
    // Parcourt l'assistant avec un faux moteur système : aucun service, conteneur ni réglage Windows n'est touché.
    // Exécuter uniquement avec Invoke-HiddenDesktop.ps1.
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["docker", var package]) return DockerAsync(package).GetAwaiter().GetResult();
        if (args is ["archive", var zip, var target])
        {
            // Extraction d'une archive telle que tools/Build-RemoteInstaller.ps1 l'intègre à l'installeur.
            new ZipPayload(_ => File.OpenRead(zip)).CopyTo(RemoteHostKind.WindowsService, target);
            Check(File.Exists(Path.Combine(target, "Cubane.Remote.exe")) && File.Exists(Path.Combine(target, "wwwroot", "index.html")), "Archive complète");
            Console.WriteLine("OK : archive extraite.");
            return 0;
        }
        var root = Directory.CreateTempSubdirectory("cubane-remote-setup-").FullName;
        Environment.SetEnvironmentVariable("CUBANE_CONFIG_DIR", Directory.CreateDirectory(Path.Combine(root, "profil")).FullName);
        try
        {
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            SynchronizationContext.SetSynchronizationContext(new AvaloniaSynchronizationContext());
            var paths = new RemoteSetupPaths(Path.Combine(root, "install"), Path.Combine(root, "data"), Path.Combine(root, "unit"));
            var installer = new RemoteInstaller(new Payload(), paths, new Runner());
            var vm = new SetupViewModel(installer);
            var window = new SetupWindow { DataContext = vm };
            window.Show();
            var output = Path.GetFullPath("artifacts/remote-setup");
            Directory.CreateDirectory(output);
            void Capture(string name)
            {
                for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(20); }
                window.Measure(new Size(1060, 720));
                window.Arrange(new Rect(0, 0, 1060, 720));
                Dispatcher.UIThread.RunJobs();
                using var bitmap = new RenderTargetBitmap(new PixelSize(1060, 720));
                bitmap.Render(window);
                bitmap.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
            }
            void Next(int expected, string context)
            {
                vm.ContinueCommand.Execute(null);
                Check(vm.Step == expected, $"{context} : étape {vm.Step}, erreur « {vm.Error} »");
            }

            Capture("1-bienvenue");
            Next(1, "Bienvenue");
            Capture("2-mode");
            vm.UseDocker = true;
            Dispatcher.UIThread.RunJobs();
            Next(2, "Mode");
            Check(vm.Network, "Accès réseau proposé");
            Capture("3-acces");
            using (var busy = new TcpListener(IPAddress.Loopback, 0))
            {
                busy.Start();
                Next(3, "Accès");
                vm.PortText = ((IPEndPoint)busy.LocalEndpoint).Port.ToString();
                Next(3, "Port occupé refusé");
                Capture("4-reseau");
            }
            vm.PortText = FreePort().ToString();
            Check(!vm.HasError, "Port libre accepté : " + vm.Error);
            Next(4, "Port");
            vm.OwnCertificate = true;
            Capture("5-securite");
            vm.OwnCertificate = false;
            Next(5, "Sécurité");
            (vm.AdminPassword, vm.AdminPasswordAgain) = ("un mot de passe long", "différent");
            Next(5, "Confirmation différente refusée");
            Capture("6-administrateur");
            vm.AdminPasswordAgain = vm.AdminPassword;
            Next(6, "Administrateur");
            Check(vm.Summary.Contains("Docker"), "Récapitulatif : " + vm.Summary);
            Check(!Directory.Exists(paths.Data), "Rien n'est écrit avant l'installation");
            Capture("7-installation");

            // Le faux moteur ne démarre aucun serveur : l'annulation doit tout retirer.
            vm.ContinueCommand.Execute(null);
            Wait(() => vm.Progress.Count >= 5 || !vm.IsBusy);
            Check(vm.IsBusy, "Installation en cours : " + vm.Error);
            Capture("7-en-cours");
            Check(!vm.CanClose && !vm.CanGoBack, "Fermeture bloquée pendant l'installation");
            vm.CancelCommand.Execute(null);
            Wait(() => !vm.IsBusy);
            Check(vm.Step == 6 && vm.HasError && installer.Current() is null && !Directory.Exists(paths.Docker), "Annulation complète");

            vm.Urls = ["https://studio:8765", "https://192.168.1.20:8765"];
            vm.Fingerprint = string.Join(':', Enumerable.Range(0, 32).Select(i => (i * 7 % 256).ToString("X2")));
            (vm.Error, vm.Step) = (null, 7);
            foreach (var step in vm.Steps) (step.IsDone, step.IsCurrent) = (true, false);
            Capture("8-termine");

            // Installation en place : mise à jour préremplie, puis page de désinstallation.
            Directory.CreateDirectory(paths.Data);
            File.WriteAllText(paths.State, JsonSerializer.Serialize(new
            {
                Kind = "WindowsService", Version = "0.1.0", Port = 8765, Network = true, AdminUser = "adrien",
                Profiles = new[] { new { Name = "PC", Path = root } }
            }));
            window.DataContext = vm = new SetupViewModel(installer);
            Check(vm is { IsUpdate: true, AdminUser: "adrien", KeepCertificate: true, UseDocker: false }, "Réglages repris");
            Capture("mise-a-jour");
            window.DataContext = vm = new SetupViewModel(installer, uninstall: true);
            Check(vm is { ShowUninstallChoice: true, ShowContinue: false }, "Désinstallation directe");
            Capture("desinstallation");
            Console.WriteLine("OK : parcours, erreurs, annulation, mise à jour et désinstallation. Captures : " + output);
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }

    // « docker <dossier du paquet> » : installe puis retire un vrai conteneur en HTTPS, et y relie un PC sur un profil temporaire.
    private static async Task<int> DockerAsync(string package)
    {
        var root = Directory.CreateTempSubdirectory("cubane-remote-docker-").FullName;
        var profile = Directory.CreateDirectory(Path.Combine(root, "profil")).FullName;
        const string password = "un mot de passe long";
        const string id = "0123456789abcdef0123456789abcdef";
        Directory.CreateDirectory(Path.Combine(profile, "agents", "sessions"));
        File.WriteAllText(Path.Combine(profile, "agents", "sessions", id + ".json"), JsonSerializer.Serialize(new
        {
            SchemaVersion = 1, Id = id, ProviderId = "codex", Title = "Essai", WorkingDirectory = @"D:\projet", Events = Array.Empty<object>()
        }));
        var installer = new RemoteInstaller(new FolderPayload(package, Path.Combine(package, "docker")),
            new(Path.Combine(root, "install"), Path.Combine(root, "data"), ""), new UnelevatedRunner());
        try
        {
            var plan = new RemoteSetupPlan
            {
                Kind = RemoteHostKind.Docker, Port = FreePort(), AdminPassword = password, Network = true
            };
            var steps = new Steps();
            var result = await installer.InstallAsync(plan, steps, Console.WriteLine);
            var address = $"https://127.0.0.1:{plan.Port}";
            // Le certificat vient d'être créé : l'appairage doit d'abord s'arrêter sur son empreinte, celle qu'affiche l'installeur.
            string? fingerprint = null;
            try { await CloudClient.PairAsync(address, "admin", password, "PC"); }
            catch (CloudUntrustedCertificateException ex) { fingerprint = ex.Fingerprint; }
            Check(fingerprint is not null && fingerprint == result.Fingerprint!.Replace(":", ""), "Empreinte annoncée : " + fingerprint);
            var refused = false;
            try { await CloudClient.PairAsync(address, "admin", password, "PC", new string('0', 64)); }
            catch (CloudUntrustedCertificateException) { refused = true; }
            Check(refused, "Autre empreinte refusée");
            var account = await CloudClient.PairAsync(address, "admin", password, "PC", fingerprint);
            await using var link = new CloudLink(profile, account);
            link.Start();
            await UntilAsync(() => link.State == CloudLinkState.Connected, "PC relié en HTTPS");

            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, certificate, _, _) => certificate!.GetCertHashString(System.Security.Cryptography.HashAlgorithmName.SHA256) == fingerprint
            };
            using var http = new HttpClient(handler) { BaseAddress = new Uri(address) };
            http.DefaultRequestHeaders.Add("Origin", address);
            Check((await http.GetAsync("/api/devices")).StatusCode == HttpStatusCode.Unauthorized, "Connexion exigée");
            using var login = new StringContent($$"""{"user":"admin","password":"{{password}}"}""", System.Text.Encoding.UTF8, "application/json");
            Check((await http.PostAsync("/api/login", login)).StatusCode == HttpStatusCode.NoContent, "Connexion");
            Check((await http.GetStringAsync($"/api/devices/{account.Device}/tree")).Contains("Essai"), "Conversation lue sur le PC");
            await installer.InstallAsync(installer.Current()!.ToPlan(), steps);
            await UntilAsync(() => link.State != CloudLinkState.Connected, "Coupure pendant la mise à jour", optional: true);
            await UntilAsync(() => link.State == CloudLinkState.Connected, "PC relié de nouveau après la mise à jour");
            Check((await http.GetStringAsync("/api/devices")).Contains(account.Device), "Compte, session et appareil conservés");
            Console.WriteLine("OK : Docker sous Windows, HTTPS, empreinte, PC relié et mise à jour.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            if (installer.Current() is not null) await installer.UninstallAsync(deleteData: true);
            Directory.Delete(root, true);
        }
    }

    /// <summary>L'installeur réserve ses données aux administrateurs ; l'essai, lancé sans élévation, doit garder son accès.</summary>
    private sealed class UnelevatedRunner : ICommandRunner
    {
        private readonly CommandRunner _runner = new();
        // Pare-feu : réservé aux administrateurs, et sans objet pour un essai sur cette machine.
        public Task<CommandResult> RunAsync(string program, IReadOnlyList<string> arguments, Action<string>? output = null, CancellationToken ct = default) =>
            Path.GetFileNameWithoutExtension(program) == "netsh" ? Task.FromResult(new CommandResult(0, "")) : _runner.RunAsync(program, Path.GetFileNameWithoutExtension(program) == "icacls"
                ? [.. arguments, "/grant", Environment.UserDomainName + "\\" + Environment.UserName + ":(OI)(CI)F"] : arguments, output, ct);
    }

    private sealed class Steps : IProgress<string> { public void Report(string value) => Console.WriteLine("• " + value); }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task UntilAsync(Func<bool> done, string message, bool optional = false)
    {
        var limit = DateTime.UtcNow.AddSeconds(optional ? 5 : 60);
        while (!done())
        {
            if (DateTime.UtcNow > limit) { Check(optional, message); return; }
            await Task.Delay(100);
        }
    }

    private static void Wait(Func<bool> done)
    {
        var limit = DateTime.UtcNow.AddSeconds(30);
        while (!done())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException();
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(20);
        }
    }

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class Payload : IRemotePayload
    {
        public bool Has(RemoteHostKind kind) => true;
        public void CopyTo(RemoteHostKind kind, string directory) => Directory.CreateDirectory(directory);
    }

    private sealed class Runner : ICommandRunner
    {
        public Task<CommandResult> RunAsync(string program, IReadOnlyList<string> arguments, Action<string>? output = null, CancellationToken ct = default)
        {
            output?.Invoke("#8 exporting layers");
            return Task.FromResult(new CommandResult(0, Path.GetFileNameWithoutExtension(program) == "stat" ? "1000:1000:test" : ""));
        }
    }
}
