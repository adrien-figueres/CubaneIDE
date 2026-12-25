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
        Brush(d, "CubaneProjectGroupBrush", Mix(panel, input, 0.4));
        Brush(d, "CubaneRailBrush", C(p.Rail));
        Brush(d, "CubaneStatusBrush", status);
        Brush(d, "CubaneInputBrush", input);
        Brush(d, "CubaneComposerBrush", Mix(input, editor, 0.12));
        Brush(d, "CubaneComposerBorderBrush", Mix(input, text, dark ? 0.30 : 0.43));
        Brush(d, "CubaneComposerFocusBrush", Mix(accent, input, 0.25));
        Brush(d, "CubanePopupBrush", popup);
        Brush(d, "CubaneBorderBrush", border);
        Brush(d, "CubaneSeparatorBrush", Mix(panel, text, dark ? 0.44 : 0.56));
        // Contour des projets et traits de l'arbre : visibles sans concurrencer le texte.
        Brush(d, "CubaneTreeGuideBrush", Mix(panel, text, dark ? 0.26 : 0.30));
        Brush(d, "CubaneSelectedBrush", selection);
        Brush(d, "CubaneHoverBrush", hover);
        Brush(d, "CubaneAccentBrush", accent);
        Brush(d, "CubaneAccentTextBrush", accentText);
        Brush(d, "CubaneTextBrush", text);
        Brush(d, "CubaneMutedBrush", muted);
        Brush(d, "CubaneIconBrush", C(p.Icon));
        Brush(d, "CubaneIconActiveBrush", C(p.IconActive));
        // Repères de navigation : dossiers ambre, sections jade, adaptés au fond du thème.
        var amber = C(dark ? "#E4B75F" : "#8A570E");
        Brush(d, "CubaneProjectIconBrush", amber);
        var jade = C(dark ? "#75C4AE" : "#246D58");
        Brush(d, "CubaneSectionIconBrush", jade);
        ReliefIcons.Register(d, dark, accent, accentText, jade, amber);
        Brush(d, "CubaneRunningStatusBrush", C(dark ? "#193D60" : "#DBEDFF"));
        Brush(d, "CubaneRunningStatusTextBrush", C(dark ? "#A6D8FF" : "#104D80"));
        Brush(d, "CubaneDoneStatusBrush", C(dark ? "#153E35" : "#D7F4E9"));
        Brush(d, "CubaneDoneStatusTextBrush", C(dark ? "#93E4C6" : "#155C48"));
        Brush(d, "CubaneFailedStatusBrush", C(dark ? "#54252D" : "#FFE2E5"));
        Brush(d, "CubaneFailedStatusTextBrush", C(dark ? "#FFB9C1" : "#912237"));
        Brush(d, "CubaneCodeCommentBrush", C(dark ? "#9EAFBA" : "#505E67"));
        Brush(d, "CubaneCodeKeywordBrush", C(dark ? "#C7ADFF" : "#653494"));
        Brush(d, "CubaneCodeStringBrush", C(dark ? "#88DFBB" : "#155F49"));
        Brush(d, "CubaneCodeConstantBrush", C(dark ? "#FFBE83" : "#883B10"));
        Brush(d, "CubaneCodeNameBrush", C(dark ? "#89D5FF" : "#12568B"));
        Brush(d, "CubaneWarningBrush", C(p.Warning));
        Brush(d, "CubaneWarningTextBrush", C(p.WarningText));
        Brush(d, "CubaneErrorBrush", error);
        Brush(d, "CubaneErrorBackgroundBrush", Color.FromArgb(0x22, error.R, error.G, error.B));

        // Ressources de composition : chaque application du thème restaure aussi les valeurs neutres.
        Brush(d, "CubaneWindowBrush", editor);
        Brush(d, "CubaneConversationBrush", editor);
        Brush(d, "CubaneBubbleBrush", status);
        Brush(d, "CubaneAssistantBubbleBrush", Mix(input, panel, 0.15));
        Brush(d, "CubaneAssistantBubbleBorderBrush", Mix(input, text, dark ? 0.22 : 0.28));
        Brush(d, "CubaneCardBrush", editor);
        d["CubaneGlassVisible"] = false;
        d["CubaneHolidayVisible"] = theme.Id == ThemeCatalog.HolidaysId;
        d["CubaneSproutVisible"] = theme.Id != ThemeCatalog.HolidaysId;
        d["CubaneShellInset"] = new Thickness(0);
        d["CubaneSurfaceShadow"] = new BoxShadows();
        d["CubaneBubbleOutline"] = new Thickness(0);
        if (theme.Id == ThemeCatalog.AuroraId)
        {
            d["CubaneGlassVisible"] = true;
            d["CubaneShellInset"] = new Thickness(0);
            d["CubaneSurfaceShadow"] = BoxShadows.Parse("0 4 16 0 #20000000");
            d["CubaneBubbleOutline"] = new Thickness(1);
            Brush(d, "CubaneWindowBrush", C("#141E22"));
            Brush(d, "CubaneConversationBrush", Colors.Transparent);
            Brush(d, "CubanePanelBrush", C("#F219252A"));
            Brush(d, "CubaneStatusBrush", C("#223137"));
            Brush(d, "CubaneInputBrush", C("#F2233239"));
            Brush(d, "CubanePopupBrush", C("#203037"));
            Brush(d, "CubaneBorderBrush", C("#3C5057"));
            Brush(d, "CubaneBubbleBrush", C("#E22D4247"));
            Brush(d, "CubaneCardBrush", C("#E31D2B31"));
        }

        // Une teinte franche pour l’utilisateur, une surface neutre pour l’IA.
        // Les thèmes à accent monochrome utilisent le jade plutôt qu’un second gris.
        var chroma = Math.Max(accent.R, Math.Max(accent.G, accent.B)) - Math.Min(accent.R, Math.Min(accent.G, accent.B));
        Brush(d, "CubaneCompletionBrush", chroma < 30 ? jade : accent);
        var messageAccent = chroma < 30 ? C("#478B90") : accent;
        Brush(d, "CubaneNavigationBrush", Mix(panel, messageAccent, dark ? .10 : .07));
        Brush(d, "CubaneCurrentThreadBrush", Mix(panel, messageAccent, dark ? .29 : .17));
        static string Hex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        var userBubble = Mix(input, messageAccent, dark ? 0.33 : 0.22);
        var userText = text;
        if (ThemeCatalog.ContrastRatio(Hex(userText), Hex(userBubble)) < 4.5)
            userText = ThemeCatalog.ContrastRatio("#FFFFFF", Hex(userBubble)) >=
                ThemeCatalog.ContrastRatio("#000000", Hex(userBubble)) ? Colors.White : Colors.Black;
        Brush(d, "CubaneBubbleBrush", userBubble);
        Brush(d, "CubaneUserBubbleTextBrush", userText);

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

    private static Color C(string hex)
    {
        var (a, r, g, b) = ThemeCatalog.ParseColor(hex);
        return Color.FromArgb(a, r, g, b);
    }

    internal static Color Mix(Color from, Color to, double amount) => Color.FromArgb(
        from.A,
        (byte)Math.Round(from.R + (to.R - from.R) * amount),
        (byte)Math.Round(from.G + (to.G - from.G) * amount),
        (byte)Math.Round(from.B + (to.B - from.B) * amount));

    private static void Brush(ResourceDictionary d, string key, Color color) => d[key] = new SolidColorBrush(color);
}
