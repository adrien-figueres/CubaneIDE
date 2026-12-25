using System.Globalization;
using System.Text;
using Cubane.Core.Remote;

namespace Cubane.Remote;

/// <summary>Assistant d'installation en console : interactif, ou sans questions avec « --yes ».</summary>
internal static class SetupConsole
{
    private const string Help = """
        CubaneCloud : installation du serveur

          setup       Installer, mettre à jour ou modifier
          uninstall   Désinstaller (--purge supprime aussi les comptes, les copies et les réglages)
          status      Afficher l'installation en place

        Options de setup (une option absente est demandée, sauf avec --yes)
          --mode service|docker
          --access local|network
          --domain NOM               Nom de domaine, facultatif
          --port NUMÉRO              8765 par défaut
          --cert FICHIER             Certificat PFX ou PEM ; sinon un certificat est créé
          --key FICHIER              Clé du certificat PEM
          --cert-password-file FICHIER
          --user NOM                 Compte administrateur
          --password-file FICHIER    Mot de passe ; ou variable CUBANE_REMOTE_PASSWORD
          --yes                      Aucune question
        """;

    public static bool Handles(string[] args) => args.Length > 0 && args[0] is "setup" or "uninstall" or "status" or "help" or "--help" or "-h";

    public static async Task<int> RunAsync(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
        try
        {
            if (args[0] is "help" or "--help" or "-h") { Console.WriteLine(Help); return 0; }
            var options = Options.Parse(args.Skip(1));
            if (!Environment.IsPrivilegedProcess)
                throw new RemoteSetupException(OperatingSystem.IsWindows()
                    ? "Ouvrez une invite de commandes en administrateur, puis réessayez." : "Relancez cette commande avec sudo.");
            var installer = new RemoteInstaller(Payload());
            return args[0] switch
            {
                "setup" => await SetupAsync(installer, options, cancel.Token),
                "uninstall" => await UninstallAsync(installer, options, cancel.Token),
                _ => Status(installer)
            };
        }
        catch (OperationCanceledException) { Console.Error.WriteLine("Annulé. Rien n'a été modifié."); return 130; }
        catch (Exception ex) when (ex is RemoteSetupException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Erreur : " + ex.Message);
            return 1;
        }
    }

    // Archive : server/ et docker/ côte à côte.
    private static FolderPayload Payload()
    {
        var server = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        return new(server, Path.Combine(Path.GetDirectoryName(server) ?? server, "docker"));
    }

    private static int Status(RemoteInstaller installer)
    {
        if (installer.Current() is not { } current) { Console.WriteLine("CubaneCloud n'est pas installé."); return 3; }
        Console.WriteLine($"CubaneCloud {current.Version}, {ModeName(current.Kind)}");
        foreach (var url in current.ToPlan().Urls()) Console.WriteLine("  " + url);
        return 0;
    }

    private static async Task<int> UninstallAsync(RemoteInstaller installer, Options options, CancellationToken ct)
    {
        var purge = options.Has("--purge");
        if (!options.Yes)
        {
            if (!Confirm("Désinstaller CubaneCloud ? Les conversations restent sur les PC ; seules les copies du serveur peuvent être supprimées.", false, ct)) return 0;
            purge = purge || Confirm("Supprimer aussi les comptes, les copies de conversations, les réglages et le certificat ?", false, ct);
        }
        await installer.UninstallAsync(purge, new Steps(), ct);
        Console.WriteLine("CubaneCloud est désinstallé." + (purge ? "" : $" Réglages conservés dans {installer.DataDirectory}."));
        return 0;
    }

    private static async Task<int> SetupAsync(RemoteInstaller installer, Options options, CancellationToken ct)
    {
        var current = installer.Current();
        var plan = current?.ToPlan() ?? new RemoteSetupPlan();
        Console.WriteLine(current is null ? $"Installation de CubaneCloud {RemoteInstaller.Version}"
            : $"Mise à jour de CubaneCloud {current.Version} vers {RemoteInstaller.Version}");
        Console.WriteLine();
        var service = OperatingSystem.IsWindows() ? RemoteHostKind.WindowsService : RemoteHostKind.Systemd;

        if (options["--mode"] is { } mode)
            plan.Kind = mode switch { "service" => service, "docker" => RemoteHostKind.Docker, _ => throw new RemoteSetupException("--mode attend service ou docker.") };
        else if (!options.Yes && current is null)
            plan.Kind = Choose("Installation", ["Service du système (recommandé)", "Conteneur Docker"], 0, ct) == 0 ? service : RemoteHostKind.Docker;

        if (options["--access"] is { } access)
            plan.Network = access switch { "local" => false, "network" => true, _ => throw new RemoteSetupException("--access attend local ou network.") };
        else if (!options.Yes)
            plan.Network = Choose("Accès", ["Depuis ce serveur seulement (ou par tunnel SSH)", "Depuis les autres appareils, en HTTPS"], plan.Network ? 1 : 0, ct) == 1;
        if (plan.Network)
        {
            if (options["--domain"] is { } domain) plan.Domain = domain;
            else if (!options.Yes) Until(() => plan.Domain = Ask("Nom de domaine (Entrée si aucun)", plan.Domain ?? "", ct), plan.CheckAccess);
        }

        if (options["--port"] is { } port)
            plan.Port = int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw new RemoteSetupException("--port attend un nombre.");
        else if (!options.Yes)
            Until(() => plan.Port = int.TryParse(Ask("Port", plan.Port.ToString(CultureInfo.InvariantCulture), ct), out var value) ? value : 0,
                () => plan.CheckPort(current?.Port));

        if (options["--cert"] is { } certificate)
        {
            plan.Certificate = RemoteCertificateSource.Provided;
            (plan.CertificatePath, plan.CertificateKeyPath) = (Path.GetFullPath(certificate), options["--key"] is { } key ? Path.GetFullPath(key) : null);
            plan.CertificatePassword = Secret(options["--cert-password-file"]);
        }
        else if (!options.Yes && plan.Network)
        {
            var keep = plan.Certificate == RemoteCertificateSource.Keep;
            var choice = Choose("Certificat HTTPS", ["Créer un certificat (le navigateur affichera un avertissement)", "Utiliser mon certificat",
                .. keep ? new[] { "Conserver le certificat actuel" } : []], keep ? 2 : 0, ct);
            plan.Certificate = (RemoteCertificateSource)choice;
            if (choice == 1)
                Until(() =>
                {
                    plan.CertificatePath = Path.GetFullPath(Ask("Fichier du certificat (PFX ou PEM)", null, ct));
                    var keyPath = Ask("Fichier de la clé (Entrée pour un PFX)", "", ct);
                    plan.CertificateKeyPath = keyPath.Length == 0 ? null : Path.GetFullPath(keyPath);
                    plan.CertificatePassword = AskSecret("Mot de passe du certificat (Entrée si aucun)", ct);
                }, plan.CheckCertificate);
        }

        if (options["--user"] is { } user) plan.AdminUser = user;
        else if (!options.Yes) plan.AdminUser = Ask("Nom d'utilisateur administrateur", plan.AdminUser, ct);
        plan.AdminPassword = Secret(options["--password-file"]) ?? Environment.GetEnvironmentVariable("CUBANE_REMOTE_PASSWORD") ?? "";
        if (plan.AdminPassword.Length == 0 && !options.Yes)
            Until(() =>
            {
                plan.AdminPassword = AskSecret($"Mot de passe ({RemotePassword.MinimumLength} caractères au moins{(current is null ? "" : ", Entrée pour le conserver")})", ct);
                if (plan.AdminPassword.Length >= RemotePassword.MinimumLength && AskSecret("Confirmer le mot de passe", ct) != plan.AdminPassword)
                    plan.AdminPassword = "?";
            }, () => plan.AdminPassword == "?" ? "Les deux saisies sont différentes." : plan.CheckAdmin(current is not null));

        if (plan.Check(current) is { } problem) throw new RemoteSetupException(problem);
        Console.WriteLine();
        Console.WriteLine($"  Mode      {ModeName(plan.Kind)}");
        Console.WriteLine($"  Accès     {(plan.Network ? "autres appareils, HTTPS" : "ce serveur seulement")}, port {plan.Port}");
        Console.WriteLine($"  Compte    {plan.AdminUser}");
        Console.WriteLine();
        if (!options.Yes && !Confirm("Installer ?", true, ct)) return 0;

        var result = await installer.InstallAsync(plan, new Steps(), line => Console.WriteLine("    " + line), ct);
        Console.WriteLine();
        Console.WriteLine("CubaneCloud est installé et démarrera avec le système.");
        foreach (var url in result.Urls) Console.WriteLine("  " + url);
        if (result.Fingerprint is { } fingerprint) Console.WriteLine($"  Empreinte SHA-256 du certificat : {fingerprint}");
        if (plan.Network && !OperatingSystem.IsWindows())
            Console.WriteLine($"  Si un pare-feu est actif, ouvrez le port {plan.Port}/tcp, par exemple : sudo ufw allow {plan.Port}/tcp");
        Console.WriteLine("  Créez les utilisateurs dans Administration, puis connectez chaque PC depuis Cubane Desktop.");
        if (result.Warning is { } warning) Console.WriteLine("Attention : " + warning);
        return 0;
    }

    private static string ModeName(RemoteHostKind kind) => kind switch
    {
        RemoteHostKind.WindowsService => "service Windows", RemoteHostKind.Systemd => "service Linux (systemd)", _ => "conteneur Docker"
    };

    private static string? Secret(string? file) => file is null ? null : File.ReadAllText(file).TrimEnd('\r', '\n');

    private static void Until(Action ask, Func<string?> check)
    {
        while (true)
        {
            ask();
            if (check() is not { } error) return;
            Console.WriteLine("  " + error);
        }
    }

    private static string Ask(string label, string? fallback, CancellationToken ct)
    {
        while (true)
        {
            Console.Write(string.IsNullOrEmpty(fallback) ? $"{label} : " : $"{label} [{fallback}] : ");
            var answer = Console.ReadLine();
            ct.ThrowIfCancellationRequested();
            if (answer is null) throw new RemoteSetupException("Aucune réponse. Utilisez --yes et les options pour une installation sans questions.");
            if (answer.Trim() is { Length: > 0 } text) return text;
            if (fallback is not null) return fallback;
        }
    }

    private static int Choose(string label, string[] choices, int fallback, CancellationToken ct)
    {
        Console.WriteLine(label);
        for (var i = 0; i < choices.Length; i++) Console.WriteLine($"  {i + 1}. {choices[i]}");
        while (true)
            if (int.TryParse(Ask("Votre choix", (fallback + 1).ToString(CultureInfo.InvariantCulture), ct), out var choice) && choice >= 1 && choice <= choices.Length)
                return choice - 1;
    }

    private static bool Confirm(string question, bool fallback, CancellationToken ct) =>
        Ask($"{question} (o/n)", fallback ? "o" : "n", ct).StartsWith("o", StringComparison.OrdinalIgnoreCase);

    private static string AskSecret(string label, CancellationToken ct)
    {
        Console.Write(label + " : ");
        if (Console.IsInputRedirected) { var line = Console.ReadLine() ?? ""; Console.WriteLine(); return line; }
        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            ct.ThrowIfCancellationRequested();
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Backspace) { if (text.Length > 0) text.Length--; }
            else if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
        }
        Console.WriteLine();
        return text.ToString();
    }

    // Progress<T> passe par le pool de threads et mélangerait l'ordre des lignes.
    private sealed class Steps : IProgress<string> { public void Report(string value) => Console.WriteLine("  • " + value); }

    private sealed class Options
    {
        private static readonly string[] Flags = ["--yes", "--purge"];
        private static readonly string[] Values = ["--mode", "--access", "--domain", "--port", "--cert", "--key",
            "--cert-password-file", "--user", "--password-file"];
        private readonly List<(string Name, string Value)> _items = [];

        public static Options Parse(IEnumerable<string> args)
        {
            var options = new Options();
            var queue = new Queue<string>(args);
            while (queue.TryDequeue(out var name))
            {
                if (Flags.Contains(name)) options._items.Add((name, ""));
                else if (!Values.Contains(name)) throw new RemoteSetupException($"Option inconnue : {name}. Voir « help ».");
                else if (queue.TryDequeue(out var value)) options._items.Add((name, value));
                else throw new RemoteSetupException($"Valeur attendue après {name}.");
            }
            return options;
        }

        public bool Yes => Has("--yes");
        public bool Has(string name) => _items.Any(i => i.Name == name);
        public string? this[string name] => _items.LastOrDefault(i => i.Name == name).Value;
    }
}
