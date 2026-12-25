using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Cubane.Core.Remote;

/// <summary>Certificat HTTPS de CubaneCloud : créé sur place ou fourni par l'utilisateur, toujours enregistré en PFX.</summary>
public static class RemoteCertificates
{
    // Les navigateurs Apple refusent les certificats de serveur valables plus de 825 jours.
    private const int ValidityDays = 820;

    public static byte[] CreateSelfSigned(IEnumerable<string> hosts, DateTimeOffset now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=CubaneCloud", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        foreach (var host in hosts.Append("localhost").Append("127.0.0.1").Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (IPAddress.TryParse(host, out var address)) names.AddIpAddress(address);
            else names.AddDnsName(host);
        }
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(ValidityDays));
        return certificate.Export(X509ContentType.Pkcs12);
    }

    /// <summary>Lit un PFX, ou un certificat PEM (chaîne comprise) avec sa clé, et le convertit en PFX sans mot de passe.</summary>
    /// <exception cref="RemoteSetupException">Fichier illisible, clé absente ou certificat hors de sa période de validité.</exception>
    public static byte[] Import(string path, string? keyPath, string? password, DateTimeOffset now)
    {
        try
        {
            var chain = new X509Certificate2Collection();
            if (string.IsNullOrWhiteSpace(keyPath))
                chain = X509CertificateLoader.LoadPkcs12CollectionFromFile(path, password, X509KeyStorageFlags.Exportable);
            else
            {
                using var pem = string.IsNullOrEmpty(password)
                    ? X509Certificate2.CreateFromPemFile(path, keyPath)
                    : X509Certificate2.CreateFromEncryptedPemFile(path, password, keyPath);
                // Passage par PFX : Windows n'exporte pas toujours la clé d'un certificat PEM.
                var leaf = X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.Exportable);
                chain.ImportFromPemFile(path);
                foreach (var same in chain.Where(c => c.Thumbprint == leaf.Thumbprint).ToArray()) chain.Remove(same);
                chain.Insert(0, leaf);
            }
            var server = chain.FirstOrDefault(c => c.HasPrivateKey)
                         ?? throw new RemoteSetupException("Ce fichier ne contient pas la clé privée du certificat.");
            if (now < server.NotBefore || now > server.NotAfter)
                throw new RemoteSetupException($"Ce certificat est valable du {server.NotBefore:d} au {server.NotAfter:d}.");
            return chain.Export(X509ContentType.Pkcs12)!;
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new RemoteSetupException("Le certificat est illisible, ou son mot de passe est incorrect.", ex);
        }
    }

    /// <summary>Certificat du serveur, suivi des certificats intermédiaires.</summary>
    public static (X509Certificate2 Server, X509Certificate2Collection Chain) Load(string path)
    {
        X509Certificate2Collection chain;
        try { chain = X509CertificateLoader.LoadPkcs12CollectionFromFile(path, null); }
        catch (CryptographicException) when (OperatingSystem.IsWindows())
        {
            // Compte de service sans profil Windows chargé.
            chain = X509CertificateLoader.LoadPkcs12CollectionFromFile(path, null, X509KeyStorageFlags.MachineKeySet);
        }
        var server = chain.FirstOrDefault(c => c.HasPrivateKey)
                     ?? throw new InvalidOperationException("Le certificat du serveur n'a pas de clé privée.");
        chain.Remove(server);
        return (server, chain);
    }

    public static string Fingerprint(X509Certificate2 certificate) =>
        string.Join(':', certificate.GetCertHash(HashAlgorithmName.SHA256).Select(b => b.ToString("X2")));
}
