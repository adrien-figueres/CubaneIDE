using System.Globalization;

namespace Cubane.Core.Appearance;

/// <summary>Variante de base du thème Fluent sur laquelle s'appuie un thème Cubane.</summary>
public enum ThemeBase
{
    Dark,
    Light,
}

/// <summary>
/// Couleurs d'un thème, au format « #RRGGBB » ou « #AARRGGBB ». Les noms suivent les brosses <c>Cubane*Brush</c> de l'application.
/// </summary>
public sealed record ThemePalette
{
    /// <summary>Fond de la fenêtre et de la zone d'édition.</summary>
    public required string Editor { get; init; }
    /// <summary>Panneaux latéraux (explorateur, agents, terminal).</summary>
    public required string Panel { get; init; }
    /// <summary>Barre d'activité à gauche.</summary>
    public required string Rail { get; init; }
    /// <summary>Barre d'état et surfaces légèrement surélevées (bulles de l'utilisateur).</summary>
    public required string Status { get; init; }
    /// <summary>Fond des champs de saisie et listes déroulantes.</summary>
    public required string Input { get; init; }
    /// <summary>Fond des menus et fenêtres surgissantes.</summary>
    public required string Popup { get; init; }
    public required string Border { get; init; }
    /// <summary>Élément sélectionné ou survolé (lignes, onglets, boutons de la barre d'activité).</summary>
    public required string Selection { get; init; }
    public required string Accent { get; init; }
    /// <summary>Texte posé sur l'accent (boutons principaux).</summary>
    public required string AccentText { get; init; }
    public required string Text { get; init; }
    /// <summary>Texte atténué (aides, sections, horodatages).</summary>
    public required string Muted { get; init; }
    public required string Icon { get; init; }
    public required string IconActive { get; init; }
    /// <summary>Fond des bandeaux d'avertissement.</summary>
    public required string Warning { get; init; }
    /// <summary>Texte et bordures d'avertissement (alertes du panneau Agents, fichiers modifiés).</summary>
    public required string WarningText { get; init; }
    public required string Error { get; init; }
}

/// <summary>Formes d'un thème : rayons d'arrondi (en pixels) et épaisseur des bordures.</summary>
public sealed record ThemeShape
{
    /// <summary>Boutons, champs, listes déroulantes.</summary>
    public double ControlRadius { get; init; } = 6;
    /// <summary>Menus, fenêtres surgissantes, cadres.</summary>
    public double OverlayRadius { get; init; } = 8;
    /// <summary>Lignes de la barre latérale, éléments de liste, onglets.</summary>
    public double RowRadius { get; init; } = 6;
    /// <summary>Bulles de messages du panneau Agents.</summary>
    public double BubbleRadius { get; init; } = 10;
    public double BorderThickness { get; init; } = 1;
}

/// <summary>Un thème visuel : identifiant persistant, nom affiché, inspiration, variante de base, palette et formes.</summary>
public sealed record ThemeDefinition(
    string Id,
    string Name,
    string Description,
    ThemeBase Base,
    ThemePalette Palette,
    ThemeShape Shape);

/// <summary>
/// Catalogue des thèmes de Cubane et règles de lecture de la préférence <c>Theme</c> de <c>settings.json</c>.
/// Les anciennes valeurs « Dark », « Light » et « System » restent valides et gardent leur sens.
/// </summary>
public static class ThemeCatalog
{
    public const string DarkId = "Dark";
    public const string LightId = "Light";
    /// <summary>Suit la variante claire/sombre du système avec les thèmes Cubane.</summary>
    public const string SystemId = "System";
    public const string GraphiteId = "Graphite";
    public const string PorcelaineId = "Porcelaine";
    public const string ArgileId = "Argile";
    public const string ParcheminId = "Parchemin";
    public const string AuroraId = "Aurora";

    public static ThemeDefinition Aurora { get; } = new(
        AuroraId, "Aurore — Verre", "Verre de nuit, lumières cyan et irisées, surfaces translucides et reflets satinés.", ThemeBase.Dark,
        new ThemePalette
        {
            Editor = "#0C1426", Panel = "#111C32", Rail = "#0B1325", Status = "#1B2B46", Input = "#18263E", Popup = "#152139",
            Border = "#405675", Selection = "#294260", Accent = "#80E8F4", AccentText = "#081A25",
            Text = "#F0F6FF", Muted = "#B1C1D9", Icon = "#A5BDD8", IconActive = "#ECFCFF",
            Warning = "#49391F", WarningText = "#F4CB83", Error = "#FF9CAD",
        },
        new ThemeShape { ControlRadius = 12, OverlayRadius = 22, RowRadius = 10, BubbleRadius = 20 });

    public static ThemeDefinition CubaneDark { get; } = new(
        DarkId, "Cubane sombre", "Sombre neutre, surfaces zinc et accent ivoire, inspiré de shadcn/ui.", ThemeBase.Dark,
        new ThemePalette
        {
            Editor = "#09090B", Panel = "#101012", Rail = "#101012", Status = "#18181B", Input = "#18181B", Popup = "#18181B",
            Border = "#27272A", Selection = "#27272A", Accent = "#FAFAFA", AccentText = "#18181B",
            Text = "#FAFAFA", Muted = "#A1A1AA", Icon = "#A1A1AA", IconActive = "#FAFAFA",
            Warning = "#5C4413", WarningText = "#E0B252", Error = "#E06C6C",
        },
        new ThemeShape { ControlRadius = 6, OverlayRadius = 10, RowRadius = 6, BubbleRadius = 14 });

    public static ThemeDefinition CubaneLight { get; } = new(
        LightId, "Cubane clair", "Clair neutre, surfaces blanches et accent zinc, inspiré de shadcn/ui.", ThemeBase.Light,
        new ThemePalette
        {
            Editor = "#FFFFFF", Panel = "#FAFAFA", Rail = "#FAFAFA", Status = "#F4F4F5", Input = "#FFFFFF", Popup = "#FFFFFF",
            Border = "#E4E4E7", Selection = "#F4F4F5", Accent = "#18181B", AccentText = "#FAFAFA",
            Text = "#18181B", Muted = "#71717A", Icon = "#71717A", IconActive = "#18181B",
            Warning = "#FCEBC0", WarningText = "#8A5A00", Error = "#B3261E",
        },
        new ThemeShape { ControlRadius = 6, OverlayRadius = 10, RowRadius = 6, BubbleRadius = 14 });

    public static ThemeDefinition Graphite { get; } = new(
        GraphiteId, "Graphite", "Sombre neutre, gris sans teinte et formes très arrondies, dans l'esprit des assistants conversationnels grand public.", ThemeBase.Dark,
        new ThemePalette
        {
            Editor = "#212121", Panel = "#181818", Rail = "#121212", Status = "#2F2F2F", Input = "#2F2F2F", Popup = "#2A2A2A",
            Border = "#383838", Selection = "#2F2F2F", Accent = "#ECECEC", AccentText = "#121212",
            Text = "#ECECEC", Muted = "#A3A3A3", Icon = "#9B9B9B", IconActive = "#FFFFFF",
            Warning = "#4D3F1A", WarningText = "#E5B85C", Error = "#F28B82",
        },
        new ThemeShape { ControlRadius = 10, OverlayRadius = 14, RowRadius = 10, BubbleRadius = 18 });

    public static ThemeDefinition Porcelaine { get; } = new(
        PorcelaineId, "Porcelaine", "Clair neutre, blanc et gris doux, formes très arrondies, dans l'esprit des assistants conversationnels grand public.", ThemeBase.Light,
        new ThemePalette
        {
            Editor = "#FFFFFF", Panel = "#F9F9F9", Rail = "#F1F1F1", Status = "#F1F1F1", Input = "#FFFFFF", Popup = "#FFFFFF",
            Border = "#E3E3E3", Selection = "#ECECEC", Accent = "#0D0D0D", AccentText = "#FFFFFF",
            Text = "#0D0D0D", Muted = "#5D5D5D", Icon = "#6B6B6B", IconActive = "#0D0D0D",
            Warning = "#FFF1C2", WarningText = "#855700", Error = "#C62828",
        },
        new ThemeShape { ControlRadius = 10, OverlayRadius = 14, RowRadius = 10, BubbleRadius = 18 });

    public static ThemeDefinition Argile { get; } = new(
        ArgileId, "Argile", "Sombre chaud, tons pierre et accent terre cuite, dans l'esprit des outils d'agents en terminal.", ThemeBase.Dark,
        new ThemePalette
        {
            Editor = "#262624", Panel = "#1F1E1D", Rail = "#1A1918", Status = "#30302E", Input = "#30302E", Popup = "#2B2A28",
            Border = "#3E3D3A", Selection = "#363532", Accent = "#D97757", AccentText = "#1A1918",
            Text = "#EEEBE2", Muted = "#A8A397", Icon = "#9C978B", IconActive = "#F5F2EA",
            Warning = "#5A4519", WarningText = "#E3B35F", Error = "#EF6A86",
        },
        new ThemeShape { ControlRadius = 8, OverlayRadius = 10, RowRadius = 8, BubbleRadius = 12 });

    public static ThemeDefinition Parchemin { get; } = new(
        ParcheminId, "Parchemin", "Clair chaud, crème et accent terre cuite, variante claire d'Argile.", ThemeBase.Light,
        new ThemePalette
        {
            Editor = "#FAF9F5", Panel = "#F3F1EA", Rail = "#ECE9E0", Status = "#E9E6DC", Input = "#FFFFFF", Popup = "#FFFFFF",
            Border = "#DDD9CC", Selection = "#E6E2D6", Accent = "#B5532F", AccentText = "#FFFFFF",
            Text = "#29261B", Muted = "#6B6658", Icon = "#7A7466", IconActive = "#29261B",
            Warning = "#F8E6B8", WarningText = "#7F5200", Error = "#B42347",
        },
        new ThemeShape { ControlRadius = 8, OverlayRadius = 10, RowRadius = 8, BubbleRadius = 12 });

    /// <summary>Thèmes concrets, dans l'ordre des menus.</summary>
    public static IReadOnlyList<ThemeDefinition> All { get; } = [CubaneDark, CubaneLight, Aurora, Graphite, Porcelaine, Argile, Parchemin];

    /// <summary>Choix proposés à l'utilisateur : thèmes concrets puis « Suivre le système ».</summary>
    public static IReadOnlyList<(string Id, string Name)> Choices { get; } =
        [.. All.Select(t => (t.Id, t.Name)), (SystemId, "Suivre le système")];

    // Valeurs anciennes ou saisies à la main tolérées dans settings.json.
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Sombre"] = DarkId,
        ["Cubane"] = DarkId,
        ["Clair"] = LightId,
        ["Default"] = SystemId,
        ["Système"] = SystemId,
        ["Systeme"] = SystemId,
        ["Auto"] = SystemId,
        ["Argile clair"] = ParcheminId,
    };

    /// <summary>
    /// Ramène une valeur lue dans les préférences à un identifiant connu (casse ignorée, alias acceptés) ;
    /// une valeur vide ou inconnue donne le thème par défaut.
    /// </summary>
    public static string Normalize(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return DarkId;
        var trimmed = id.Trim();
        if (string.Equals(trimmed, SystemId, StringComparison.OrdinalIgnoreCase))
            return SystemId;
        if (All.FirstOrDefault(t => string.Equals(t.Id, trimmed, StringComparison.OrdinalIgnoreCase)) is { } known)
            return known.Id;
        return Aliases.TryGetValue(trimmed, out var alias) ? alias : DarkId;
    }

    /// <summary>Thème concret à appliquer pour une préférence ; « Suivre le système » choisit selon <paramref name="systemIsDark"/>.</summary>
    public static ThemeDefinition Resolve(string? id, bool systemIsDark)
    {
        var normalized = Normalize(id);
        if (normalized == SystemId)
            return systemIsDark ? CubaneDark : CubaneLight;
        return All.First(t => t.Id == normalized);
    }

    /// <summary>Lit « #RRGGBB » ou « #AARRGGBB » en (a, r, g, b).</summary>
    public static (byte A, byte R, byte G, byte B) ParseColor(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        var s = hex.StartsWith('#') ? hex[1..] : hex;
        if (s.Length is not (6 or 8) || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            throw new FormatException($"Couleur invalide : « {hex} ».");
        if (s.Length == 6)
            value |= 0xFF000000;
        return ((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <summary>Rapport de contraste WCAG 2 entre deux couleurs opaques (1 à 21).</summary>
    public static double ContrastRatio(string foreground, string background)
    {
        var l1 = RelativeLuminance(foreground);
        var l2 = RelativeLuminance(background);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    public static double RelativeLuminance(string color)
    {
        var (_, r, g, b) = ParseColor(color);
        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);

        static double Channel(byte c)
        {
            var v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
    }
}
