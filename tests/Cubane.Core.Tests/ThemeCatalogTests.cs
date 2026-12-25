using Cubane.Core.Appearance;
using Cubane.Core.Settings;

namespace Cubane.Core.Tests;

public class ThemeCatalogTests
{
    [Theory]
    [InlineData("Dark", "Dark")]
    [InlineData("Light", "Light")]
    [InlineData("System", "System")]
    [InlineData("dark", "Dark")]
    [InlineData(" LIGHT ", "Light")]
    [InlineData("graphite", "Graphite")]
    [InlineData(" holidays2026 ", "Holidays")]
    [InlineData(" holidays ", "Holidays")]
    [InlineData("Argile", "Argile")]
    [InlineData("Sombre", "Dark")]
    [InlineData("Clair", "Light")]
    [InlineData("Default", "System")]
    [InlineData("Argile clair", "Parchemin")]
    [InlineData("Inconnu", "Dark")]
    [InlineData("", "Dark")]
    [InlineData(null, "Dark")]
    public void Normalize_AcceptsLegacyValuesAndFallsBackToDefault(string? input, string expected) =>
        Assert.Equal(expected, ThemeCatalog.Normalize(input));

    [Fact]
    public void Resolve_SystemFollowsPlatformVariant()
    {
        Assert.Same(ThemeCatalog.CubaneDark, ThemeCatalog.Resolve("System", systemIsDark: true));
        Assert.Same(ThemeCatalog.CubaneLight, ThemeCatalog.Resolve("System", systemIsDark: false));
        Assert.Same(ThemeCatalog.Graphite, ThemeCatalog.Resolve("Graphite", systemIsDark: false));
    }

    [Fact]
    public void DefaultSettingValue_IsAKnownTheme() =>
        Assert.Equal(new AppSettings().Theme, ThemeCatalog.Normalize(new AppSettings().Theme));

    [Fact]
    public void Catalog_IdsAreUniqueAndChoicesEndWithSystem()
    {
        Assert.Equal(ThemeCatalog.All.Count, ThemeCatalog.All.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(ThemeCatalog.All.Count + 1, ThemeCatalog.Choices.Count);
        Assert.Equal(ThemeCatalog.SystemId, ThemeCatalog.Choices[^1].Id);
        Assert.Contains(ThemeCatalog.All, t => t.Base == ThemeBase.Dark);
        Assert.Contains(ThemeCatalog.All, t => t.Base == ThemeBase.Light);
    }

    public static TheoryData<string> ThemeIds()
    {
        var data = new TheoryData<string>();
        foreach (var t in ThemeCatalog.All)
            data.Add(t.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(ThemeIds))]
    public void EveryTheme_HasValidColorsAndReadableContrast(string id)
    {
        var theme = ThemeCatalog.Resolve(id, systemIsDark: true);
        var p = theme.Palette;
        foreach (var property in typeof(ThemePalette).GetProperties())
            ThemeCatalog.ParseColor((string)property.GetValue(p)!); // ne lève pas

        // Texte principal : AA (4,5:1) sur toutes les surfaces où il apparaît.
        foreach (var surface in new[] { p.Editor, p.Panel, p.Status, p.Input, p.Popup, p.Selection })
            Assert.True(ThemeCatalog.ContrastRatio(p.Text, surface) >= 4.5, $"{id} : texte sur {surface}");
        // Texte atténué : AA sur les panneaux et l'éditeur.
        foreach (var surface in new[] { p.Editor, p.Panel })
            Assert.True(ThemeCatalog.ContrastRatio(p.Muted, surface) >= 4.5, $"{id} : texte atténué sur {surface}");
        // Texte d'avertissement : AA sur les panneaux (alertes du panneau Agents).
        Assert.True(ThemeCatalog.ContrastRatio(p.WarningText, p.Panel) >= 4.5, $"{id} : avertissement sur le panneau");
        // Texte d'erreur (messages de validation, bouton destructif) : AA sur les panneaux, l'éditeur et les fenêtres surgissantes.
        foreach (var surface in new[] { p.Editor, p.Panel, p.Popup })
            Assert.True(ThemeCatalog.ContrastRatio(p.Error, surface) >= 4.5, $"{id} : erreur sur {surface}");
        // Une erreur ne doit pas se confondre avec l'accent (bordure du champ actif, bouton principal) : teintes éloignées d'au moins 25°.
        if (Saturation(p.Accent) > 0.25)
            Assert.True(HueDistance(p.Error, p.Accent) >= 25, $"{id} : erreur trop proche de l'accent ({HueDistance(p.Error, p.Accent):F0}°)");
        // Texte des boutons principaux et icônes actives.
        Assert.True(ThemeCatalog.ContrastRatio(p.AccentText, p.Accent) >= 4.5, $"{id} : texte sur l'accent");
        Assert.True(ThemeCatalog.ContrastRatio(p.IconActive, p.Selection) >= 4.5, $"{id} : icône active");
        Assert.True(ThemeCatalog.ContrastRatio(p.Icon, p.Rail) >= 3, $"{id} : icônes de la barre d'activité");

        // La variante de base correspond bien à la luminosité du fond.
        var darkBackground = ThemeCatalog.RelativeLuminance(p.Editor) < 0.2;
        Assert.Equal(theme.Base == ThemeBase.Dark, darkBackground);
        Assert.True(theme.Shape.ControlRadius >= 0 && theme.Shape.BorderThickness >= 0);
    }

    [Theory]
    [InlineData(ThemeCatalog.DarkId)]
    [InlineData(ThemeCatalog.LightId)]
    [InlineData(ThemeCatalog.HolidaysId)]
    public void CubaneThemes_KeepComposerAndShortcutsReadable(string id)
    {
        var p = ThemeCatalog.Resolve(id, systemIsDark: true).Palette;
        foreach (var surface in new[] { p.Editor, p.Input, p.Rail })
        {
            Assert.True(ThemeCatalog.ContrastRatio(p.Muted, surface) >= 4.5, $"Texte secondaire sur {surface}");
            Assert.True(ThemeCatalog.ContrastRatio(p.Accent, surface) >= 3, $"Icônes et focus sur {surface}");
        }
    }

    [Theory]
    [InlineData("#FFFFFF", 255, 255, 255, 255)]
    [InlineData("#80102030", 128, 16, 32, 48)]
    [InlineData("0a0b0c", 255, 10, 11, 12)]
    public void ParseColor_ReadsHex(string hex, int a, int r, int g, int b) =>
        Assert.Equal(((byte)a, (byte)r, (byte)g, (byte)b), ThemeCatalog.ParseColor(hex));

    [Theory]
    [InlineData("#FFF")]
    [InlineData("#GGGGGG")]
    public void ParseColor_RejectsInvalid(string hex) => Assert.Throws<FormatException>(() => ThemeCatalog.ParseColor(hex));

    [Fact]
    public void ContrastRatio_BlackOnWhiteIs21() =>
        Assert.Equal(21, ThemeCatalog.ContrastRatio("#000000", "#FFFFFF"), 3);

    private static double Hue(string color)
    {
        var (_, r, g, b) = ThemeCatalog.ParseColor(color);
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        if (d == 0)
            return 0;
        var h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return (h * 60 + 360) % 360;
    }

    private static double Saturation(string color)
    {
        var (_, r, g, b) = ThemeCatalog.ParseColor(color);
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        return max == 0 ? 0 : (max - min) / max;
    }

    private static double HueDistance(string a, string b)
    {
        var d = Math.Abs(Hue(a) - Hue(b));
        return Math.Min(d, 360 - d);
    }
}
