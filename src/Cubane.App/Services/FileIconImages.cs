using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Svg.Skia;
using Cubane.Core.Appearance;
using Cubane.Core.Files.FileIcons;

namespace Cubane.App.Services;

/// <summary>
/// Images des icônes de fichiers et de dossiers (thème « Material Icon Theme », MIT, SVG dans Assets/FileIcons).
/// Le choix de l'icône est fait par <see cref="FileIconTheme"/> (Cubane.Core) ; les images sont chargées à la première
/// demande puis gardées en cache. Avec un thème clair, la variante claire d'une icône est préférée si elle existe.
/// </summary>
public static class FileIconImages
{
    private static readonly Dictionary<string, IImage?> Cache = new(StringComparer.Ordinal);

    private static bool Light => ThemeManager.Active?.Base == ThemeBase.Light;

    public static IImage? ForFile(string? path) => Get(FileIconTheme.Default.ForFile(path, Light));

    /// <summary>Convertit un chemin de fichier (absolu ou relatif) en son icône, pour les listes de chemins.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter FileConverter =
        new Avalonia.Data.Converters.FuncValueConverter<string?, IImage?>(ForFile);

    public static IImage? ForFolder(string? path, bool expanded, bool isRoot = false) =>
        Get(FileIconTheme.Default.ForFolder(path, expanded, isRoot, Light));

    /// <summary>Image d'une icône par son nom de fichier SVG ; null si elle est absente ou illisible.</summary>
    public static IImage? Get(string name)
    {
        if (Cache.TryGetValue(name, out var cached))
            return cached;
        IImage? image = null;
        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://Cubane/Assets/FileIcons/{name}.svg"));
            image = new SvgImage { Source = SvgSource.LoadFromStream(stream) };
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or InvalidOperationException or ArgumentException)
        {
            // Icône manquante : l'élément s'affiche sans icône plutôt que de faire échouer l'interface.
        }
        Cache[name] = image;
        return image;
    }
}
