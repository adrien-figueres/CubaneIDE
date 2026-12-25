using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Cubane.Core.Files;

namespace Cubane.Core.Cloud;

/// <summary>Appairage de ce PC. Le mot de passe n'y figure jamais.</summary>
/// <param name="Fingerprint">Empreinte SHA-256 d'un certificat non reconnu que l'utilisateur a acceptée.</param>
public sealed record CloudAccount(string Server, string User, string Device, string Token, string? Fingerprint = null, bool CopyConversations = false)
{
    // Un enregistrement imprime tous ses champs : le jeton ne doit pas finir dans un journal.
    public override string ToString() => $"{User} sur {Server}";
}

/// <summary>Certificat inconnu : l'utilisateur doit comparer son empreinte avant d'aller plus loin.</summary>
public sealed class CloudUntrustedCertificateException(string fingerprint) : Exception("Le certificat du serveur n'est pas reconnu.")
{
    public string Fingerprint { get; } = fingerprint;
}

/// <summary>Fichier d'appairage du profil, distinct des préférences, qui peuvent être partagées ou jointes à un diagnostic.</summary>
public sealed class CloudAccountStore(string profile)
{
    private readonly string _path = Path.Combine(profile, "cloud-account.json");

    public CloudAccount? Load()
    {
        try { return JsonSerializer.Deserialize<CloudAccount>(File.ReadAllBytes(_path)) is { Server: not null, Token: not null } account ? account : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public async Task SaveAsync(CloudAccount account)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(account);
        // Sous Windows, le profil n'est lisible que par l'utilisateur. Ailleurs, les droits sont posés dès la création.
        if (OperatingSystem.IsWindows()) { await AtomicFile.WriteAllBytesAsync(_path, bytes).ConfigureAwait(false); return; }
        Directory.CreateDirectory(profile);
        var temp = _path + ".tmp";
        File.Delete(temp);
        await using (var stream = new FileStream(temp, new FileStreamOptions
        {
            Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        }))
            await stream.WriteAsync(bytes).ConfigureAwait(false);
        File.Move(temp, _path, overwrite: true);
    }

    public void Delete() => File.Delete(_path);
}

public static class CloudClient
{
    private sealed record PairAnswer(string? User, string? Device, string? Token);
    private sealed record ErrorAnswer(string? Message);

    /// <summary>Complète et contrôle l'adresse saisie. HTTP n'est admis que vers cette machine : le mot de passe passerait sinon en clair.</summary>
    public static Uri ParseServer(string text)
    {
        text = text.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
        {
            var local = Uri.TryCreate("http://" + text, UriKind.Absolute, out var guess) && guess.IsLoopback;
            text = (local ? "http://" : "https://") + text;
        }
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.Host.Length == 0 || uri.UserInfo.Length > 0)
            throw new CloudException("Adresse invalide. Exemple : cubane.exemple.fr ou 192.168.1.20:8765.");
        if (uri.Scheme == "http" && !uri.IsLoopback)
            throw new CloudException("Ce serveur doit être joint en HTTPS : votre mot de passe passerait en clair.");
        return new Uri(uri.GetLeftPart(UriPartial.Authority));
    }

    internal static string Fingerprint(X509Certificate certificate) => certificate.GetCertHashString(HashAlgorithmName.SHA256);

    internal static bool Trusts(X509Certificate? certificate, SslPolicyErrors errors, string? fingerprint) =>
        errors == SslPolicyErrors.None || certificate is not null && fingerprint is not null
        && string.Equals(Fingerprint(certificate), fingerprint, StringComparison.OrdinalIgnoreCase);

    /// <summary>Échange le nom et le mot de passe contre un jeton propre à ce PC.</summary>
    /// <param name="fingerprint">Certificat non reconnu que l'utilisateur vient d'accepter.</param>
    /// <exception cref="CloudUntrustedCertificateException">Certificat à faire vérifier ; rien n'a été envoyé.</exception>
    public static async Task<CloudAccount> PairAsync(string server, string user, string password, string device, string? fingerprint = null, CancellationToken ct = default)
    {
        var uri = ParseServer(server);
        string? unknown = null;
        // Une redirection pourrait emmener le mot de passe ailleurs.
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = (_, certificate, _, errors) =>
            {
                if (Trusts(certificate, errors, fingerprint)) return true;
                unknown = certificate is null ? null : Fingerprint(certificate);
                return false;
            }
        };
        using var http = new HttpClient(handler) { BaseAddress = uri, Timeout = TimeSpan.FromSeconds(20) };
        try
        {
            using var response = await http.PostAsJsonAsync("/api/pair", new { user, password, device }, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return await response.Content.ReadFromJsonAsync<PairAnswer>(ct).ConfigureAwait(false) is { User: { } name, Device: { } id, Token: { } token }
                    ? new(uri.ToString().TrimEnd('/'), name, id, token, fingerprint)
                    : throw new CloudException("Cette adresse ne répond pas comme un serveur CubaneCloud.");
            throw new CloudException(response.StatusCode switch
            {
                HttpStatusCode.Forbidden => "Nom d'utilisateur ou mot de passe incorrect, ou compte suspendu.",
                HttpStatusCode.TooManyRequests => "Trop d'essais. Réessayez dans une minute.",
                HttpStatusCode.BadRequest => (await ReadErrorAsync(response, ct).ConfigureAwait(false)) ?? "Le serveur a refusé la demande.",
                _ => "Cette adresse ne répond pas comme un serveur CubaneCloud."
            });
        }
        catch (HttpRequestException) when (unknown is not null) { throw new CloudUntrustedCertificateException(unknown); }
        catch (HttpRequestException ex) { throw new CloudException("Serveur injoignable : " + ex.Message); }
        catch (JsonException) { throw new CloudException("Cette adresse ne répond pas comme un serveur CubaneCloud."); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new CloudException("Le serveur ne répond pas."); }
    }

    /// <summary>Retire ce PC du serveur, avec ses copies. Rend faux si le serveur n'a pas pu être prévenu.</summary>
    public static async Task<bool> UnpairAsync(CloudAccount account, CancellationToken ct = default)
    {
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            ServerCertificateCustomValidationCallback = (_, certificate, _, errors) => Trusts(certificate, errors, account.Fingerprint)
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri(ParseServer(account.Server), "/api/link"));
        request.Headers.Authorization = new("Bearer", account.Token);
        try
        {
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            // 401 : déjà révoqué.
            return response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.Unauthorized;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested) { return false; }
    }

    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return (await response.Content.ReadFromJsonAsync<ErrorAnswer>(ct).ConfigureAwait(false))?.Message; }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { return null; }
    }
}
