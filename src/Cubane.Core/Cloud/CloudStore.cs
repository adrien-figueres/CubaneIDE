using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cubane.Core.Files;
using Cubane.Core.Remote;

namespace Cubane.Core.Cloud;

/// <summary>Demande refusée, avec un message destiné à l'utilisateur.</summary>
public sealed class CloudException(string message) : Exception(message);

/// <param name="Stamp">Change avec le mot de passe, ce qui ferme les sessions ouvertes avec l'ancien.</param>
public sealed record CloudUser(string Id, string Name, string PasswordHash, bool IsAdmin, bool Suspended, string Stamp, DateTimeOffset Created, CloudLimit? Limit = null);

/// <param name="TokenHash">Empreinte du jeton remis à l'appareil ; le jeton lui-même n'est pas conservé.</param>
public sealed record CloudDevice(string Id, string UserId, string Name, string TokenHash, DateTimeOffset Created, DateTimeOffset? LastSeen);

/// <summary>Comptes et appareils de CubaneCloud, conservés dans un fichier du dossier de données (ADR 0036).</summary>
public sealed class CloudStore
{
    public const string FileName = "cloud.json";
    private const int MaxNameLength = 60;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    // Vérifiée quand le nom est inconnu : la durée de la réponse ne révèle pas quels comptes existent.
    private static readonly Lazy<string> UnknownUserHash = new(() => RemotePassword.Hash(Guid.NewGuid().ToString()));

    private sealed record State(int Version, CloudUser[] Users, CloudDevice[] Devices, string? InstalledHash = null);

    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly TimeProvider _clock;
    private State _state;

    /// <exception cref="InvalidDataException">Fichier illisible. Repartir de zéro rouvrirait la création du premier administrateur.</exception>
    public CloudStore(string directory, TimeProvider? clock = null)
    {
        _path = Path.Combine(directory, FileName);
        _clock = clock ?? TimeProvider.System;
        try
        {
            _state = JsonSerializer.Deserialize<State>(File.ReadAllBytes(_path)) is { Version: 1, Users: not null, Devices: not null } state
                ? state : throw new InvalidDataException($"{_path} n'est pas pris en charge par cette version.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { _state = new(1, [], []); }
        catch (JsonException ex) { throw new InvalidDataException($"{_path} est illisible.", ex); }
    }

    public IReadOnlyList<CloudUser> Users { get { lock (_gate) return _state.Users; } }
    public IReadOnlyList<CloudDevice> Devices { get { lock (_gate) return _state.Devices; } }
    public bool NeedsFirstAdmin => Users.Count == 0;

    public CloudUser? FindUser(string id) => Users.FirstOrDefault(u => u.Id == id);
    public IReadOnlyList<CloudDevice> DevicesOf(string userId) => Devices.Where(d => d.UserId == userId).ToArray();

    /// <summary>Crée le premier compte. Refusé dès qu'un compte existe, même si deux demandes arrivent ensemble.</summary>
    public CloudUser CreateFirstAdmin(string name, string password) => AddUser(name, password, isAdmin: true, first: true);

    public CloudUser CreateUser(string name, string password, bool isAdmin) => AddUser(name, password, isAdmin, first: false);

    /// <summary>
    /// Reprend le compte saisi dans l'installeur. Chaque nouveau mot de passe n'est appliqué qu'une fois : relancer
    /// l'installeur permet de retrouver l'accès sans annuler un changement fait ensuite dans le backoffice.
    /// </summary>
    public void ApplyInstalledAdmin(string name, string passwordHash)
    {
        name = CheckName(name, "Le nom de l'administrateur est invalide.");
        lock (_gate)
            if (_state.InstalledHash == passwordHash) return;
        Change(state =>
        {
            var user = state.Users.FirstOrDefault(u => SameName(u.Name, name))
                       ?? new CloudUser(NewId(), name, "", true, false, "", _clock.GetUtcNow());
            user = user with { PasswordHash = passwordHash, IsAdmin = true, Suspended = false, Stamp = NewId() };
            return state with { Users = [.. state.Users.Where(u => u.Id != user.Id), user], InstalledHash = passwordHash };
        });
    }

    private CloudUser AddUser(string name, string password, bool isAdmin, bool first)
    {
        name = CheckName(name, "Choisissez un nom d'utilisateur.");
        CheckPassword(password);
        var user = new CloudUser(NewId(), name, RemotePassword.Hash(password), isAdmin, false, NewId(), _clock.GetUtcNow());
        Change(state =>
        {
            if (first && state.Users.Length > 0) throw new CloudException("Le premier administrateur existe déjà.");
            if (state.Users.Any(u => SameName(u.Name, name))) throw new CloudException($"Le nom « {name} » est déjà utilisé.");
            return state with { Users = [.. state.Users, user] };
        });
        return user;
    }

    /// <returns>Le compte, ou null si le nom ou le mot de passe est faux ou si le compte est suspendu.</returns>
    public CloudUser? SignIn(string name, string password)
    {
        var user = Users.FirstOrDefault(u => SameName(u.Name, name.Trim()));
        var valid = RemotePassword.Verify(password, user?.PasswordHash ?? UnknownUserHash.Value);
        // Relu après le calcul : le compte a pu être suspendu ou son mot de passe changé entre-temps.
        return valid && user is not null && FindUser(user.Id) is { Suspended: false } current && current.Stamp == user.Stamp ? current : null;
    }

    public void SetPassword(string userId, string password)
    {
        CheckPassword(password);
        var hash = RemotePassword.Hash(password);
        ChangeUser(userId, user => user with { PasswordHash = hash, Stamp = NewId() });
    }

    public void SetSuspended(string userId, bool suspended) => ChangeUser(userId, user => user with { Suspended = suspended });

    public void SetAdmin(string userId, bool isAdmin) => ChangeUser(userId, user => user with { IsAdmin = isAdmin });

    /// <param name="limit">Null : aucune limite.</param>
    public void SetLimit(string userId, CloudLimit? limit)
    {
        if (limit is { IsValid: false }) throw new CloudException("Limite invalide : indiquez un nombre positif.");
        ChangeUser(userId, user => user with { Limit = limit });
    }

    /// <summary>Supprime le compte et ses appareils.</summary>
    public void DeleteUser(string userId) => Change(state =>
    {
        if (state.Users.All(u => u.Id != userId)) throw new CloudException("Utilisateur introuvable.");
        return KeepAdmin(state with
        {
            Users = [.. state.Users.Where(u => u.Id != userId)], Devices = [.. state.Devices.Where(d => d.UserId != userId)]
        });
    });

    /// <summary>Appaire un appareil. Le jeton n'est rendu qu'ici.</summary>
    public (CloudDevice Device, string Token) AddDevice(string userId, string name)
    {
        name = CheckName(name, "Donnez un nom à l'appareil.");
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var device = new CloudDevice(NewId(), userId, name, HashToken(secret), _clock.GetUtcNow(), null);
        Change(state => state.Users.Any(u => u.Id == userId && !u.Suspended)
            ? state with { Devices = [.. state.Devices, device] }
            : throw new CloudException("Utilisateur introuvable ou suspendu."));
        return (device, device.Id + "." + secret);
    }

    /// <returns>L'appareil, ou null si le jeton est faux ou révoqué, ou si son utilisateur est suspendu.</returns>
    public CloudDevice? FindByToken(string token)
    {
        if (token.Split('.') is not [var id, var secret]) return null;
        lock (_gate)
            return _state.Devices.FirstOrDefault(d => d.Id == id) is { } device
                && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(device.TokenHash), Encoding.ASCII.GetBytes(HashToken(secret)))
                && _state.Users.Any(u => u.Id == device.UserId && !u.Suspended) ? device : null;
    }

    public void RemoveDevice(string deviceId) => Change(state => state.Devices.Any(d => d.Id == deviceId)
        ? state with { Devices = [.. state.Devices.Where(d => d.Id != deviceId)] }
        : throw new CloudException("Appareil introuvable."));

    /// <summary>Note le passage d'un appareil ; sans effet s'il vient d'être révoqué.</summary>
    public void Seen(string deviceId) => Change(state => state with
    {
        Devices = [.. state.Devices.Select(d => d.Id == deviceId ? d with { LastSeen = _clock.GetUtcNow() } : d)]
    });

    private void ChangeUser(string userId, Func<CloudUser, CloudUser> change) => Change(state =>
        state.Users.Any(u => u.Id == userId)
            ? KeepAdmin(state with { Users = [.. state.Users.Select(u => u.Id == userId ? change(u) : u)] })
            : throw new CloudException("Utilisateur introuvable."));

    private static State KeepAdmin(State state) => state.Users.Any(u => u is { IsAdmin: true, Suspended: false })
        ? state : throw new CloudException("Il doit rester au moins un administrateur actif.");

    /// <summary>N'adopte le nouvel état qu'une fois enregistré.</summary>
    private void Change(Func<State, State> change)
    {
        lock (_gate)
        {
            var next = change(_state);
            AtomicFile.WriteAllBytesAsync(_path, JsonSerializer.SerializeToUtf8Bytes(next, Json)).GetAwaiter().GetResult();
            _state = next;
        }
    }

    private static string CheckName(string name, string message)
    {
        name = name.Trim();
        return name.Length is > 0 and <= MaxNameLength && !name.Any(char.IsControl) ? name : throw new CloudException(message);
    }

    private static void CheckPassword(string password)
    {
        if (password.Length < RemotePassword.MinimumLength)
            throw new CloudException($"Le mot de passe doit compter au moins {RemotePassword.MinimumLength} caractères.");
    }

    private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string NewId() => Guid.NewGuid().ToString("N");
    // Jeton aléatoire de 256 bits : une empreinte simple suffit, contrairement à un mot de passe.
    private static string HashToken(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
