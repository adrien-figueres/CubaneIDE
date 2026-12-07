using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Cubane.Core.Appearance;

namespace Cubane.App.Services;

/// <summary>
/// Applique à chaud un thème du <see cref="ThemeCatalog"/> : variante Fluent claire/sombre, brosses <c>Cubane*Brush</c>,
/// formes <c>Cubane*CornerRadius</c> et surcharge des principales ressources Fluent (accent, champs, menus, listes, arrondis).
/// Les ressources sont placées dans un dictionnaire fusionné de <see cref="Application.Resources"/>, consulté avant les styles :
/// elles remplacent les valeurs par défaut de <c>CubaneStyles.axaml</c> et du thème Fluent.
/// </summary>
public static class ThemeManager
{
    private static ResourceDictionary? _current;
    private static string _preference = ThemeCatalog.DarkId;
    private static bool _listeningToPlatform;

    /// <summary>Thème concret actuellement appliqué.</summary>
    public static ThemeDefinition? Active { get; private set; }

    public static event EventHandler? ThemeApplied;

    /// <summary>Applique la préférence (identifiant du catalogue ou ancienne valeur) et renvoie l'identifiant normalisé.</summary>
    public static string Apply(string? preference)
    {
        _preference = ThemeCatalog.Normalize(preference);
        if (Application.Current is not { } app)
            return _preference;

        if (!_listeningToPlatform && app.PlatformSettings is { } platform)
        {
            platform.ColorValuesChanged += (_, _) =>
            {
                if (_preference == ThemeCatalog.SystemId)
                    Apply(_preference);
            };
            _listeningToPlatform = true;
        }

        var systemIsDark = app.PlatformSettings?.GetColorValues().ThemeVariant != PlatformThemeVariant.Light;
        var theme = ThemeCatalog.Resolve(_preference, systemIsDark);
        var resources = BuildResources(theme);

        // Les ressources d'abord, la variante ensuite : un seul recalcul visible.
        if (_current is not null)
            app.Resources.MergedDictionaries.Remove(_current);
        app.Resources.MergedDictionaries.Add(resources);
        _current = resources;
        app.RequestedThemeVariant = theme.Base == ThemeBase.Light ? ThemeVariant.Light : ThemeVariant.Dark;

        Active = theme;
        ThemeApplied?.Invoke(null, EventArgs.Empty);
        return _preference;
    }

    private static ResourceDictionary BuildResources(ThemeDefinition theme)
    {
        var p = theme.Palette;
        var s = theme.Shape;
        var d = new ResourceDictionary();

        var editor = C(p.Editor);
        var panel = C(p.Panel);
        var status = C(p.Status);
        var input = C(p.Input);
        var popup = C(p.Popup);
        var border = C(p.Border);
        var selection = C(p.Selection);
        var accent = C(p.Accent);
        var accentText = C(p.AccentText);
        var text = C(p.Text);
        var muted = C(p.Muted);
        var error = C(p.Error);
        var dark = theme.Base == ThemeBase.Dark;
        // Survol : légèrement au-delà de la sélection, dans le sens du contraste.
        var hover = Mix(selection, dark ? Colors.White : Colors.Black, 0.04);
        var pressed = Mix(selection, dark ? Colors.White : Colors.Black, 0.08);
        var accentHover = Mix(accent, dark ? Colors.Black : Colors.White, 0.12);
        var accentPressed = Mix(accent, dark ? Colors.Black : Colors.White, 0.22);
        var disabledText = Mix(muted, editor, 0.45);

        // Brosses de Cubane
        Brush(d, "CubaneEditorBrush", editor);
        Brush(d, "CubanePanelBrush", panel);
        Brush(d, "CubaneRailBrush", C(p.Rail));
        Brush(d, "CubaneStatusBrush", status);
        Brush(d, "CubaneInputBrush", input);
        Brush(d, "CubanePopupBrush", popup);
        Brush(d, "CubaneBorderBrush", border);
        Brush(d, "CubaneSelectedBrush", selection);
        Brush(d, "CubaneHoverBrush", hover);
        Brush(d, "CubaneAccentBrush", accent);
        Brush(d, "CubaneAccentTextBrush", accentText);
        Brush(d, "CubaneTextBrush", text);
        Brush(d, "CubaneMutedBrush", muted);
        Brush(d, "CubaneIconBrush", C(p.Icon));
        Brush(d, "CubaneIconActiveBrush", C(p.IconActive));
        Brush(d, "CubaneWarningBrush", C(p.Warning));
        Brush(d, "CubaneWarningTextBrush", C(p.WarningText));
        Brush(d, "CubaneErrorBrush", error);
        Brush(d, "CubaneErrorBackgroundBrush", Color.FromArgb(0x22, error.R, error.G, error.B));

        // Ressources de composition : chaque application du thème restaure aussi les valeurs neutres.
        Brush(d, "CubaneWindowBrush", editor);
        Brush(d, "CubaneConversationBrush", editor);
        Brush(d, "CubaneBubbleBrush", status);
        Brush(d, "CubaneCardBrush", editor);
        d["CubaneGlassVisible"] = false;
        d["CubaneShellInset"] = new Thickness(0);
        d["CubaneSurfaceShadow"] = new BoxShadows();
        d["CubaneBubbleOutline"] = new Thickness(0);
        if (theme.Id == ThemeCatalog.AuroraId)
        {
            d["CubaneGlassVisible"] = true;
            d["CubaneShellInset"] = new Thickness(8);
            d["CubaneSurfaceShadow"] = BoxShadows.Parse("0 12 32 0 #55030918, 0 0 24 0 #147CDDEC");
            d["CubaneBubbleOutline"] = new Thickness(1);
            d["CubaneWindowBrush"] = Gradient("#101D34", "#0B1122", "#1C1937");
            Brush(d, "CubaneConversationBrush", Colors.Transparent);
            d["CubanePanelBrush"] = Gradient("#D91B2B46", "#E6101B30", "#DC211D3C");
            d["CubaneRailBrush"] = Gradient("#E015243B", "#E60D162A", "#E41C1933");
            d["CubaneStatusBrush"] = Gradient("#C82C405E", "#C81C2B46", "#C82B284A");
            d["CubaneInputBrush"] = Gradient("#EF22354F", "#EB18263E", "#EF2A2848");
            // Menus opaques : pas de texte d'arrière-plan visible sous leurs libellés.
            d["CubanePopupBrush"] = Gradient("#20314A", "#152139", "#26223E");
            d["CubaneBorderBrush"] = Gradient("#807ABACD", "#344C6685", "#706F69A8");
            d["CubaneBubbleBrush"] = Gradient("#E3324E68", "#E3263855", "#E33D335E");
            d["CubaneCardBrush"] = Gradient("#A52A4059", "#B518273E", "#B52C2848");
        }

        // Formes
        d["CubaneControlCornerRadius"] = new CornerRadius(s.ControlRadius);
        d["CubaneOverlayCornerRadius"] = new CornerRadius(s.OverlayRadius);
        d["CubaneRowCornerRadius"] = new CornerRadius(s.RowRadius);
        d["CubaneBubbleCornerRadius"] = new CornerRadius(s.BubbleRadius);
        d["CubaneBorderThickness"] = new Thickness(s.BorderThickness);
        d["ControlCornerRadius"] = new CornerRadius(s.ControlRadius);
        d["OverlayCornerRadius"] = new CornerRadius(s.OverlayRadius);

        // Accent Fluent (cases à cocher, barres de progression, focus…)
        d["SystemAccentColor"] = accent;
        d["SystemAccentColorLight1"] = Mix(accent, Colors.White, 0.15);
        d["SystemAccentColorLight2"] = Mix(accent, Colors.White, 0.30);
        d["SystemAccentColorLight3"] = Mix(accent, Colors.White, 0.45);
        d["SystemAccentColorDark1"] = Mix(accent, Colors.Black, 0.15);
        d["SystemAccentColorDark2"] = Mix(accent, Colors.Black, 0.30);
        d["SystemAccentColorDark3"] = Mix(accent, Colors.Black, 0.45);
        foreach (var key in new[] { "SystemControlHighlightAccentBrush", "SystemControlBackgroundAccentBrush", "SystemControlForegroundAccentBrush" })
            Brush(d, key, accent);

        // Fenêtre et texte
        Brush(d, "SystemControlBackgroundAltHighBrush", editor);
        d["SystemRegionColor"] = editor;
        Brush(d, "SystemRegionBrush", editor);
        Brush(d, "SystemControlForegroundBaseHighBrush", text);
        Brush(d, "SystemControlForegroundBaseMediumBrush", muted);
        Brush(d, "SystemControlDisabledBaseMediumLowBrush", disabledText);

        // Boutons
        Brush(d, "ButtonBackground", status);
        Brush(d, "ButtonBackgroundPointerOver", hover);
        Brush(d, "ButtonBackgroundPressed", pressed);
        Brush(d, "ButtonBackgroundDisabled", status);
        Brush(d, "ButtonForeground", text);
        Brush(d, "ButtonForegroundPointerOver", text);
        Brush(d, "ButtonForegroundPressed", text);
        Brush(d, "ButtonForegroundDisabled", disabledText);
        Brush(d, "ButtonBorderBrush", border);
        Brush(d, "ButtonBorderBrushPointerOver", border);
        Brush(d, "ButtonBorderBrushPressed", border);
        Brush(d, "ButtonBorderBrushDisabled", border);
        Brush(d, "AccentButtonBackground", accent);
        Brush(d, "AccentButtonBackgroundPointerOver", accentHover);
        Brush(d, "AccentButtonBackgroundPressed", accentPressed);
        Brush(d, "AccentButtonForeground", accentText);
        Brush(d, "AccentButtonForegroundPointerOver", accentText);
        Brush(d, "AccentButtonForegroundPressed", accentText);
        Brush(d, "AccentButtonBorderBrush", accent);
        Brush(d, "AccentButtonBorderBrushPointerOver", accentHover);
        Brush(d, "AccentButtonBorderBrushPressed", accentPressed);
        // Désactivé : accent estompé vers le fond, pour qu'on voie qu'il n'est pas cliquable.
        var accentDisabled = Mix(accent, panel, 0.6);
        Brush(d, "AccentButtonBackgroundDisabled", accentDisabled);
        Brush(d, "AccentButtonBorderBrushDisabled", accentDisabled);
        Brush(d, "AccentButtonForegroundDisabled", Mix(accentText, accentDisabled, 0.45));

        // Champs de saisie
        Brush(d, "TextControlBackground", input);
        Brush(d, "TextControlBackgroundPointerOver", input);
        Brush(d, "TextControlBackgroundFocused", input);
        Brush(d, "TextControlBackgroundDisabled", panel);
        Brush(d, "TextControlForeground", text);
        Brush(d, "TextControlForegroundPointerOver", text);
        Brush(d, "TextControlForegroundFocused", text);
        Brush(d, "TextControlForegroundDisabled", disabledText);
        Brush(d, "TextControlBorderBrush", border);
        Brush(d, "TextControlBorderBrushPointerOver", Mix(border, text, 0.25));
        Brush(d, "TextControlBorderBrushFocused", accent);
        Brush(d, "TextControlPlaceholderForeground", muted);
        Brush(d, "TextControlPlaceholderForegroundPointerOver", muted);
        Brush(d, "TextControlPlaceholderForegroundFocused", muted);
        // Un accent neutre peut être presque blanc : associer explicitement le texte à son fond de sélection.
        Brush(d, "TextControlSelectionHighlightColor", accent);

        // Listes déroulantes
        Brush(d, "ComboBoxBackground", input);
        Brush(d, "ComboBoxBackgroundPointerOver", hover);
        Brush(d, "ComboBoxBackgroundPressed", pressed);
        Brush(d, "ComboBoxBackgroundDisabled", panel);
        Brush(d, "ComboBoxBorderBrush", border);
        Brush(d, "ComboBoxBorderBrushPointerOver", Mix(border, text, 0.25));
        Brush(d, "ComboBoxForeground", text);
        Brush(d, "ComboBoxDropDownBackground", popup);
        Brush(d, "ComboBoxDropDownBorderBrush", border);
        Brush(d, "ComboBoxItemBackgroundPointerOver", hover);
        Brush(d, "ComboBoxItemBackgroundSelected", selection);
        Brush(d, "ComboBoxItemBackgroundSelectedPointerOver", hover);

        // Menus, info-bulles, fenêtres surgissantes
        Brush(d, "MenuFlyoutPresenterBackground", popup);
        Brush(d, "MenuFlyoutPresenterBorderBrush", border);
        Brush(d, "MenuFlyoutItemBackgroundPointerOver", hover);
        Brush(d, "MenuFlyoutItemBackgroundPressed", pressed);
        Brush(d, "MenuFlyoutSubItemBackgroundPointerOver", hover);
        Brush(d, "MenuFlyoutSubItemBackgroundSubMenuOpened", selection);
        Brush(d, "MenuFlyoutItemForeground", text);
        Brush(d, "MenuFlyoutItemKeyboardAcceleratorTextForeground", muted);
        Brush(d, "MenuFlyoutSeparatorBackground", border);
        Brush(d, "FlyoutPresenterBackground", popup);
        Brush(d, "FlyoutBorderThemeBrush", border);
        Brush(d, "ToolTipBackground", popup);
        Brush(d, "ToolTipForeground", text);
        Brush(d, "ToolTipBorderBrush", border);

        // Listes et arborescence
        foreach (var key in new[] { "SystemControlHighlightListLowBrush", "ListBoxItemBackgroundPointerOver", "TreeViewItemBackgroundPointerOver" })
            Brush(d, key, hover);
        foreach (var key in new[]
                 {
                     "SystemControlHighlightListAccentLowBrush", "SystemControlHighlightListAccentMediumBrush", "ListBoxItemBackgroundSelected",
                     "ListBoxItemBackgroundSelectedPointerOver", "TreeViewItemBackgroundSelected", "TreeViewItemBackgroundSelectedPointerOver",
                 })
            Brush(d, key, selection);
        Brush(d, "SystemControlHighlightListMediumBrush", pressed);
        Brush(d, "SystemControlHighlightListAccentHighBrush", pressed);
        foreach (var key in new[] { "ListBoxItemForegroundSelected", "TreeViewItemForegroundSelected", "TreeViewItemForeground" })
            Brush(d, key, text);

        // Onglets
        Brush(d, "TabItemHeaderSelectedPipeFill", accent);
        Brush(d, "TabItemHeaderForegroundSelected", text);
        Brush(d, "TabItemHeaderForegroundUnselected", muted);
        Brush(d, "TabItemHeaderForegroundUnselectedPointerOver", text);
        Brush(d, "TabItemHeaderBackgroundUnselectedPointerOver", hover);

        // Expandeurs
        Brush(d, "ExpanderHeaderBackground", status);
        Brush(d, "ExpanderHeaderBackgroundPointerOver", hover);
        Brush(d, "ExpanderHeaderBackgroundPressed", pressed);
        Brush(d, "ExpanderHeaderBorderBrush", border);
        Brush(d, "ExpanderHeaderBorderBrushPointerOver", border);
        Brush(d, "ExpanderHeaderBorderBrushPressed", border);
        Brush(d, "ExpanderContentBackground", panel);
        Brush(d, "ExpanderContentBorderBrush", border);
        Brush(d, "ExpanderHeaderForeground", text);
        Brush(d, "ExpanderHeaderForegroundPointerOver", text);

        // Cases à cocher : le glyphe doit rester lisible sur l'accent (qui peut être blanc ou noir).
        foreach (var key in new[] { "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver", "CheckBoxCheckGlyphForegroundCheckedPressed" })
            Brush(d, key, accentText);
        Brush(d, "CheckBoxCheckBackgroundFillChecked", accent);
        Brush(d, "CheckBoxCheckBackgroundFillCheckedPointerOver", accentHover);
        Brush(d, "CheckBoxCheckBackgroundFillCheckedPressed", accentPressed);
        Brush(d, "CheckBoxCheckBackgroundStrokeChecked", accent);
        Brush(d, "CheckBoxCheckBackgroundStrokeCheckedPointerOver", accentHover);

        if (theme.Id == ThemeCatalog.AuroraId)
        {
            // Les contrôles Fluent partagent les mêmes reflets que les surfaces Cubane.
            foreach (var key in new[] { "MenuFlyoutPresenterBackground", "FlyoutPresenterBackground", "ToolTipBackground", "ComboBoxDropDownBackground" })
                d[key] = d["CubanePopupBrush"];
            foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "ComboBoxBackground", "ButtonBackground", "ExpanderHeaderBackground" })
                d[key] = d["CubaneInputBrush"];
        }
        return d;
    }

    private static LinearGradientBrush Gradient(string start, string middle, string end) => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = new GradientStops
        {
            new(C(start), 0), new(C(middle), 0.55), new(C(end), 1),
        },
    };

    private static Color C(string hex)
    {
        var (a, r, g, b) = ThemeCatalog.ParseColor(hex);
        return Color.FromArgb(a, r, g, b);
    }

    private static Color Mix(Color from, Color to, double amount) => Color.FromArgb(
        from.A,
        (byte)Math.Round(from.R + (to.R - from.R) * amount),
        (byte)Math.Round(from.G + (to.G - from.G) * amount),
        (byte)Math.Round(from.B + (to.B - from.B) * amount));

    private static void Brush(ResourceDictionary d, string key, Color color) => d[key] = new SolidColorBrush(color);
}
