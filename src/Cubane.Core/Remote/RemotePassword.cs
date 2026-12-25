using System.Globalization;
using System.Security.Cryptography;

namespace Cubane.Core.Remote;

/// <summary>Empreinte du mot de passe administrateur de CubaneCloud (PBKDF2-SHA256). Le mot de passe n'est jamais enregistré.</summary>
public static class RemotePassword
{
    public const int MinimumLength = 12;
    private const string Scheme = "pbkdf2-sha256";
    private const int Iterations = 600_000;

    public static string Hash(string password) => Hash(password, Iterations);

    internal static string Hash(string password, int iterations)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
        return string.Join('.', Scheme, iterations.ToString(CultureInfo.InvariantCulture),
            Convert.ToHexString(salt), Convert.ToHexString(hash));
    }

    public static bool Verify(string password, string stored)
    {
        var parts = stored.Split('.');
        if (parts.Length != 4 || parts[0] != Scheme
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var iterations) || iterations < 1)
            return false;
        try
        {
            var expected = Convert.FromHexString(parts[3]);
            if (expected.Length != 32) return false;
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromHexString(parts[2]), iterations, HashAlgorithmName.SHA256, 32);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }
}
