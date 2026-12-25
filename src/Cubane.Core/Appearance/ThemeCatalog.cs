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
    public const string HolidaysId = "Holidays";
    internal const string LegacyHolidaysId = "Holidays2026";

    public static ThemeDefinition Holidays { get; } = new(
        HolidaysId, "Fêtes", "Noël et Nouvel An sous la neige, vert sapin et or champagne.", ThemeBase.Dark,
        new ThemePalette
        {
            Editor = "#0D2329", Panel = "#142F34", Rail = "#0B1D21", Status = "#203B40", Input = "#1C393D", Popup = "#183338",
            Border = "#3C595B", Selection = "#375451", Accent = "#F5CB82", AccentText = "#30220F",
            Text = "#F6F7EF", Muted = "#B7CDCA", Icon = "#BDD3CF", IconActive = "#FFF6DF",
            Warning = "#51401D", WarningText = "#FFDC96", Error = "#FF98A2",
        },
        new ThemeShape { ControlRadius = 9, OverlayRadius = 14, RowRadius = 8, BubbleRadius = 16 });

    public static ThemeDefinition Aurora { get; } = new(
        AuroraId, "Aurore — Verre", "Verre fumé, reflets jade et lumière douce sur des surfaces satinées.", ThemeBase.Dark,
        new ThemePalette
        {
            Editor = "#141E22", Panel = "#19252A", Rail = "#121C20", Status = "#223137", Input = "#233239", Popup = "#203037",
            Border = "#3C5057", Selection = "#31464A", Accent = "#B8D5CC", AccentText = "#152B28",
            Text = "#E5EEEA", Muted = "#A2B6B0", Icon = "#A2B6B0", IconActive = "#E5EEEA",
            Warning = "#49391F", WarningText = "#F4CB83", Error = "#FF9CAD",
        },
        new ThemeShape { ControlRadius = 8, OverlayRadius = 12, RowRadius = 8, BubbleRadius = 16 });

    public static ThemeDefinition CubaneDark { get; } = new(
        DarkId, "Cubane sombre", "Encre prune et touches d’abricot.", ThemeBase.Dark,
        new ThemePalette
        {
            Editor = "#201E26", Panel = "#292630", Rail = "#19181F", Status = "#37323E", Input = "#36323E", Popup = "#312E39",
            Border = "#4B4653", Selection = "#554345", Accent = "#FFBA82", AccentText = "#352013",
            Text = "#FBF4EF", Muted = "#C9C0C9", Icon = "#D0C4CB", IconActive = "#FFF6ED",
            Warning = "#5C4413", WarningText = "#F2C579", Error = "#FF90AB",
        },
        new ThemeShape { ControlRadius = 9, OverlayRadius = 14, RowRadius = 8, BubbleRadius = 16 });

    public static ThemeDefinition CubaneLight { get; } = new(
        LightId, "Cubane clair", "Papier crème et touches de terre cuite.", ThemeBase.Light,
        new ThemePalette
        {
            Editor = "#FBF7F0", Panel = "#F3EDE4", Rail = "#EDE6DC", Status = "#F0E7DC", Input = "#FFFFFF", Popup = "#FFFFFF",
            Border = "#DDD2C5", Selection = "#F2DACA", Accent = "#99411C", AccentText = "#FFFFFF",
            Text = "#352C2A", Muted = "#695953", Icon = "#6B554C", IconActive = "#412D25",
            Warning = "#FCEBC0", WarningText = "#704900", Error = "#AC1949",
        },
        new ThemeShape { ControlRadius = 9, OverlayRadius = 14, RowRadius = 8, BubbleRadius = 16 });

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
        PorcelaineId, "Porcelaine", "Gris perle et nuances sauge, surfaces mates et formes douces.", ThemeBase.Light,
        new ThemePalette
        {
            Editor = "#E5E7E6", Panel = "#D8DCDA", Rail = "#D1D6D3", Status = "#D1D6D3", Input = "#ECEFEC", Popup = "#E6EAE7",
            Border = "#BEC6C1", Selection = "#C8D0CB", Accent = "#0D0D0D", AccentText = "#FFFFFF",
            Text = "#252D29", Muted = "#515D55", Icon = "#515D55", IconActive = "#0D0D0D",
            Warning = "#FFF1C2", WarningText = "#6D4700", Error = "#A52323",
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
            Editor = "#E9E1D2", Panel = "#DDD4C3", Rail = "#D4CAB7", Status = "#D4CAB7", Input = "#F1EBDD", Popup = "#EBE4D7",
            Border = "#C8BDA7", Selection = "#CEC2AC", Accent = "#B5532F", AccentText = "#FFFFFF",
            Text = "#29261B", Muted = "#5D5749", Icon = "#665E4E", IconActive = "#29261B",
            Warning = "#F8E6B8", WarningText = "#694200", Error = "#98203E",
        },
        new ThemeShape { ControlRadius = 8, OverlayRadius = 10, RowRadius = 8, BubbleRadius = 12 });

    /// <summary>Thèmes concrets, dans l'ordre des menus.</summary>
    public static IReadOnlyList<ThemeDefinition> All { get; } = [CubaneDark, CubaneLight, Holidays, Aurora, Graphite, Porcelaine, Argile, Parchemin];

    /// <summary>Choix proposés à l'utilisateur : thèmes concrets puis « Suivre le système ».</summary>
    public static IReadOnlyList<(string Id, string Name)> Choices { get; } =
        [.. All.Select(t => (t.Id, t.Name)), (SystemId, "Suivre le système")];

    // Valeurs anciennes ou saisies à la main tolérées dans settings.json.
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        [LegacyHolidaysId] = HolidaysId,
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
