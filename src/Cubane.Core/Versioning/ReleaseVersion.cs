using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Cubane.Core.Versioning;

/// <summary>
/// Version de Cubane et de CubaneCloud : <c>M.mmm.BB</c>, par exemple <c>1.000.01</c>. Les zéros font partie de l'écriture,
/// ce que <see cref="SemanticVersion"/> refuse à juste titre pour les autres logiciels. L'ancien format (<c>01.000.01</c>)
/// reste lu : c'est celui de la première version publiée.
/// </summary>
public readonly partial record struct ReleaseVersion(int Major, int Minor, int Build) : IComparable<ReleaseVersion>
{
    /// <summary>Version du programme en cours ; null si elle ne suit pas le format.</summary>
    public static ReleaseVersion? Current { get; } = TryParse(
        typeof(ReleaseVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0], out var version)
        ? version : null;

    /// <summary>Accepte un « v » initial, comme dans les tags.</summary>
    public static bool TryParse(string? text, out ReleaseVersion version)
    {
        version = default;
        if (Pattern().Match(text ?? "") is not { Success: true } match) return false;
        int Part(int group) => int.Parse(match.Groups[group].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);
        version = new(Part(1), Part(2), Part(3));
        return true;
    }

    public int CompareTo(ReleaseVersion other) => (Major, Minor, Build).CompareTo((other.Major, other.Minor, other.Build));
    public static bool operator <(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) > 0;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor:000}.{Build:00}");

    [GeneratedRegex(@"\Av?0?([0-9])\.([0-9]{3})\.([0-9]{2})\z")]
    private static partial Regex Pattern();
}
