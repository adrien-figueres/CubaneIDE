using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Cubane.Core.Remote;

/// <summary>Échec d'installation dont le message est destiné à l'utilisateur.</summary>
public sealed class RemoteSetupException(string message, Exception? inner = null) : Exception(message, inner);

public enum RemoteHostKind { WindowsService, Systemd, Docker }

public enum RemoteCertificateSource { Generated, Provided, Keep }

/// <summary>Dossier lu directement par les versions antérieures à CubaneCloud (ADR 0034).</summary>
public sealed record RemoteProfile(string Name, string Path);

/// <summary>Choix de l'assistant, communs aux versions graphique et console. Chaque contrôle rend un message, ou null si tout va bien.</summary>
public sealed partial class RemoteSetupPlan
{
    public RemoteHostKind Kind { get; set; } = OperatingSystem.IsWindows() ? RemoteHostKind.WindowsService : RemoteHostKind.Systemd;
    public bool Network { get; set; }
    /// <summary>Nom de domaine facultatif, ajouté aux adresses acceptées.</summary>
    public string? Domain { get; set; }
    public int Port { get; set; } = RemoteServerConfig.DefaultPort;
    public RemoteCertificateSource Certificate { get; set; } = RemoteCertificateSource.Generated;
    public string? CertificatePath { get; set; }
    public string? CertificateKeyPath { get; set; }
    public string? CertificatePassword { get; set; }
    public string AdminUser { get; set; } = "admin";
    /// <summary>Vide lors d'une mise à jour : le mot de passe actuel est conservé.</summary>
    public string AdminPassword { get; set; } = "";

    public string? CheckAccess()
    {
        if (!Network || string.IsNullOrWhiteSpace(Domain)) return null;
        return DomainPattern().IsMatch(Domain.Trim()) ? null : "Indiquez seulement le nom de domaine, par exemple cubane.exemple.fr.";
    }

    /// <param name="currentPort">Port de l'installation en place : c'est elle qui l'occupe.</param>
    public string? CheckPort(int? currentPort = null)
    {
        if (Port is < 1 or > 65535) return "Le port doit être compris entre 1 et 65535.";
        if (Port == currentPort || IsPortFree(Port)) return null;
        var free = Enumerable.Range(Port + 1, 50).FirstOrDefault(p => p <= 65535 && IsPortFree(p));
        return "Ce port est déjà utilisé par un autre programme." + (free > 0 ? $" Le port {free} est libre." : "");
    }

    public string? CheckCertificate()
    {
        if (!Network || Certificate != RemoteCertificateSource.Provided) return null;
        if (string.IsNullOrWhiteSpace(CertificatePath) || !File.Exists(CertificatePath)) return "Choisissez le fichier du certificat.";
        if (!string.IsNullOrWhiteSpace(CertificateKeyPath) && !File.Exists(CertificateKeyPath)) return "Le fichier de la clé est introuvable.";
        try { RemoteCertificates.Import(CertificatePath, CertificateKeyPath, CertificatePassword, DateTimeOffset.Now); }
        catch (RemoteSetupException ex) { return ex.Message; }
        return null;
    }

    public string? CheckAdmin(bool hasPassword = false)
    {
        if (string.IsNullOrWhiteSpace(AdminUser) || AdminUser.Length > 60 || AdminUser.Any(char.IsControl))
            return "Choisissez un nom d'utilisateur.";
        if (AdminPassword.Length == 0 && hasPassword) return null;
        return AdminPassword.Length < RemotePassword.MinimumLength
            ? $"Le mot de passe doit compter au moins {RemotePassword.MinimumLength} caractères." : null;
    }

    public string? Check(RemoteInstallation? current) =>
        CheckAccess() ?? CheckPort(current?.Port) ?? CheckCertificate() ?? CheckAdmin(current is not null);

    /// <summary>Noms et adresses par lesquels ce serveur peut être joint.</summary>
    public IReadOnlyList<string> Hosts()
    {
        if (!Network) return [];
        var machine = Environment.MachineName.ToLowerInvariant();
        IEnumerable<string> hosts = [machine, machine + ".local", .. LocalAddresses()];
        if (!string.IsNullOrWhiteSpace(Domain)) hosts = hosts.Prepend(Domain.Trim().ToLowerInvariant());
        return hosts.Where(h => IPAddress.TryParse(h, out _) || DomainPattern().IsMatch(h)).Distinct().ToArray();
    }

    /// <summary>Adresses à ouvrir dans le navigateur, la plus utile en premier.</summary>
    public IReadOnlyList<string> Urls() => Network
        ? Hosts().Where(h => !h.EndsWith(".local", StringComparison.Ordinal)).Select(h => $"https://{h}:{Port}").ToArray()
        : [$"http://127.0.0.1:{Port}"];

    private static bool IsPortFree(int port)
    {
        if (IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port)) return false;
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            return true;
        }
        // Port réservé par le système, ou port privilégié pour un compte ordinaire : seul le second cas est acceptable.
        catch (SocketException ex) { return ex.SocketErrorCode == SocketError.AccessDenied && !OperatingSystem.IsWindows(); }
    }

    private static IEnumerable<string> LocalAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Count > 0)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
            .Select(a => a.Address.ToString());

    [GeneratedRegex(@"\A(?=.{1,253}\z)[a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(\.[a-zA-Z0-9]([a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*\z")]
    private static partial Regex DomainPattern();
}
