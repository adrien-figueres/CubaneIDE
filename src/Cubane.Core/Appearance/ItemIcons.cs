using System.Globalization;

namespace Cubane.Core.Appearance;

/// <summary>Icône au trait du catalogue : chemin SVG (grille 24×24, tracé sans remplissage).</summary>
public sealed record ItemGlyph(string Id, string Label, string PathData);

/// <summary>
/// Icônes choisies par l'utilisateur pour les projets et les sections de la liste des conversations. Une icône est
/// enregistrée sous forme de texte : <c>glyph:&lt;id&gt;</c> pour une icône au trait du catalogue, sinon un émoji.
/// Une valeur vide (ou inconnue) laisse l'icône par défaut.
/// </summary>
public static class ItemIcons
{
    public const string GlyphPrefix = "glyph:";

    /// <summary>Nombre maximal de caractères visibles d'un émoji choisi (un émoji composé compte pour un).</summary>
    public const int MaxEmojiLength = 2;

    /// <summary>Icônes au trait proposées, dans le style des icônes de Cubane.</summary>
    public static IReadOnlyList<ItemGlyph> Glyphs { get; } =
    [
        new("folder", "Dossier", "M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"),
        new("code", "Code", "M9 7l-5 5 5 5 M15 7l5 5-5 5 M13.5 5l-3 14"),
        new("terminal", "Terminal", "M4 5h16a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1z M7 10l3 2.5-3 2.5 M12 15h5"),
        new("bug", "Bogue", "M8 9h8v7a4 4 0 0 1-8 0z M9 9V7a3 3 0 0 1 6 0v2 M4 13h4 M16 13h4 M4 19l4-2 M16 17l4 2 M4 7l4 3 M16 10l4-3 M12 9v11"),
        new("rocket", "Fusée", "M12 3c3 2 5 5.5 5 10l-2 3H9l-2-3c0-4.5 2-8 5-10z M12 8a1.5 1.5 0 1 1 0 3a1.5 1.5 0 1 1 0-3zM9 16l-3 3v-4l1.5-2 M15 16l3 3v-4l-1.5-2 M11 19.5h2"),
        new("star", "Étoile", "M12 3l2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1-4.4-4.3 6.1-.9z"),
        new("sparkle", "Idée", "M11 3l1.8 5.2L18 10l-5.2 1.8L11 17l-1.8-5.2L4 10l5.2-1.8z M18.5 15l.7 1.8 1.8.7-1.8.7-.7 1.8-.7-1.8-1.8-.7 1.8-.7z"),
        new("check", "Terminé", "M20 11v7a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h9 M9 10l3 3 9-9"),
        new("flag", "Drapeau", "M5 21V4 M5 4h11l-2 4 2 4H5"),
        new("bolt", "Éclair", "M13 3L5 14h6l-1 7 8-11h-6z"),
        new("flask", "Expérience", "M9 3h6 M10 3v6l-5 9a2 2 0 0 0 1.7 3h10.6a2 2 0 0 0 1.7-3l-5-9V3 M7.5 15h9"),
        new("book", "Documentation", "M4 5a2 2 0 0 1 2-2h13v15H6a2 2 0 0 0-2 2z M4 20a2 2 0 0 0 2 2h13v-4 M8 7h7 M8 11h5"),
        new("chat", "Discussion", "M5 5h14a1 1 0 0 1 1 1v9a1 1 0 0 1-1 1h-8l-4 3v-3H5a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1z"),
        new("globe", "Web", "M12 3a9 9 0 1 1 0 18a9 9 0 1 1 0-18z M3 12h18 M12 3c2.5 2.5 3.5 5.5 3.5 9s-1 6.5-3.5 9 M12 3c-2.5 2.5-3.5 5.5-3.5 9s1 6.5 3.5 9"),
        new("phone", "Mobile", "M8 2.5h8a1.5 1.5 0 0 1 1.5 1.5v16a1.5 1.5 0 0 1-1.5 1.5H8A1.5 1.5 0 0 1 6.5 20V4A1.5 1.5 0 0 1 8 2.5z M10.5 18.5h3"),
        new("database", "Données", "M4 6c0-1.7 3.6-3 8-3s8 1.3 8 3-3.6 3-8 3-8-1.3-8-3z M4 6v12c0 1.7 3.6 3 8 3s8-1.3 8-3V6 M4 12c0 1.7 3.6 3 8 3s8-1.3 8-3"),
        new("cloud", "Nuage", "M7 18a4 4 0 0 1-.5-8A6 6 0 0 1 18 9a4.5 4.5 0 0 1-.5 9z"),
        new("lock", "Sécurité", "M6 11h12v10H6z M8 11V7a4 4 0 0 1 8 0v4 M12 15v2"),
        new("gear", "Réglages", "M4 7h9 M17 7h3 M4 17h3 M11 17h9 M15 5v4 M9 15v4"),
        new("palette", "Design", "M12 3a9 9 0 1 0 0 18c1 0 1.5-.7 1.5-1.5 0-.4-.2-.8-.4-1.1-.3-.3-.4-.6-.4-1 0-.8.7-1.4 1.5-1.4H16a5 5 0 0 0 5-5c0-4.4-4-8-9-8z M7.5 11.5h.01 M10.5 7.5h.01 M15.5 8.5h.01"),
        new("chart", "Statistiques", "M4 20h16 M7 16v-5 M12 16V6 M17 16v-8"),
        new("box", "Paquet", "M12 3l8 4.5v9L12 21l-8-4.5v-9z M4 7.5l8 4.5 8-4.5 M12 12v9"),
        new("home", "Accueil", "M4 11l8-7 8 7 M6 9.5V20h12V9.5 M10 20v-5h4v5"),
        new("heart", "Favori", "M12 20s-7-4.4-7-10a4 4 0 0 1 7-2.6A4 4 0 0 1 19 10c0 5.6-7 10-7 10z"),
        new("clock", "En attente", "M12 3a9 9 0 1 1 0 18a9 9 0 1 1 0-18z M12 7v5l3 2"),
        new("archive", "Archives", "M3 5h18v4H3z M5 9v10h14V9 M10 13h4"),
    ];

    /// <summary>Émojis proposés par le sélecteur (tout autre émoji peut être saisi ou collé).</summary>
    public static IReadOnlyList<string> SuggestedEmojis { get; } =
    [
        "🚀", "⭐", "🔥", "💡", "🎯", "✅", "🛠️", "⚙️", "🧪", "🐛",
        "📦", "📁", "📚", "📝", "📊", "🔒", "🌐", "📱", "💻", "🖥️",
        "🎨", "🎮", "🎵", "🤖", "🧠", "💬", "🏠", "💼", "🌱", "❤️",
        "🟥", "🟧", "🟨", "🟩", "🟦", "🟪", "⚫", "⚪", "📌", "🗂️",
    ];

    public static string GlyphValue(string glyphId) => GlyphPrefix + glyphId;

    /// <summary>Icône au trait désignée par la valeur, ou null (émoji, valeur vide ou icône inconnue).</summary>
    public static ItemGlyph? FindGlyph(string? value) =>
        value is not null && value.StartsWith(GlyphPrefix, StringComparison.Ordinal)
            ? Glyphs.FirstOrDefault(g => g.Id == value[GlyphPrefix.Length..])
            : null;

    /// <summary>Émoji désigné par la valeur, ou null (icône au trait ou valeur vide).</summary>
    public static string? EmojiOf(string? value)
    {
        var normalized = Normalize(value);
        return normalized is null || normalized.StartsWith(GlyphPrefix, StringComparison.Ordinal) ? null : normalized;
    }

    /// <summary>Valeur à enregistrer : espaces retirés, null si vide (icône par défaut).</summary>
    public static string? Normalize(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>Message d'erreur, ou null si la valeur convient (vide, icône du catalogue ou émoji court).</summary>
    public static string? Validate(string? value)
    {
        var normalized = Normalize(value);
        if (normalized is null)
            return null;
        if (normalized.StartsWith(GlyphPrefix, StringComparison.Ordinal))
            return FindGlyph(normalized) is null ? "Cette icône n'existe pas dans le catalogue." : null;
        if (new StringInfo(normalized).LengthInTextElements > MaxEmojiLength)
            return $"Saisissez un émoji (ou au plus {MaxEmojiLength} caractères).";
        if (normalized.Any(char.IsControl))
            return "L'icône ne doit pas contenir de caractère de contrôle.";
        return null;
    }
}
