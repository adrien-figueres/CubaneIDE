namespace Cubane.Core.Projects;

/// <summary>Interprétation de ce que l'utilisateur tape dans la barre d'adresse de l'aperçu web (ADR 0004).</summary>
public static class PreviewAddress
{
    /// <summary>Seuls les protocoles web peuvent être transmis aux associations du système.</summary>
    public static bool CanOpenExternal(Uri uri) => uri.IsAbsoluteUri && uri.Scheme is "http" or "https";

    public static bool CanNavigate(Uri uri) => uri.IsAbsoluteUri &&
        (uri.Scheme is "http" or "https" or "file" || uri.AbsoluteUri == "about:blank");

    /// <summary>
    /// Chemin de fichier existant, adresse http(s)/file complète, ou hôte sans schéma (« localhost:5173 » en http,
    /// « example.org » en https). Null si le texte n'est pas une adresse utilisable (schéma inconnu, syntaxe invalide).
    /// </summary>
    public static Uri? Normalize(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;
        if (Path.IsPathFullyQualified(text) && (File.Exists(text) || Directory.Exists(text)))
            return new Uri(text);
        if (text.Contains("://", StringComparison.Ordinal))
        {
            // Schéma explicite : on ne le réinterprète pas (« http://[ » ne doit pas devenir « https://http//[ »).
            return Uri.TryCreate(text, UriKind.Absolute, out var explicitUri) && explicitUri.Scheme is "http" or "https" or "file"
                ? explicitUri
                : null;
        }
        if (text.Any(char.IsWhiteSpace))
            return null;

        var host = HostOf(text);
        if (host.Length == 0)
            return null;
        var scheme = IsLocalHost(host) ? "http://" : "https://";
        return Uri.TryCreate(scheme + text, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri : null;
    }

    private static readonly string[] HtmlExtensions = [".html", ".htm", ".xhtml"];

    /// <summary>Fichier que l'aperçu web sait afficher comme une page (HTML), d'après son extension.</summary>
    public static bool IsHtmlFile(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && HtmlExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Vrai pour une adresse de la machine (localhost, 127.x, 0.0.0.0, [::1], *.localhost).</summary>
    public static bool IsLocal(Uri uri) => uri.IsFile || IsLocalHost(uri.Host);

    private static string HostOf(string text)
    {
        if (text.StartsWith('['))
        {
            var end = text.IndexOf(']');
            return end > 0 ? text[..(end + 1)] : string.Empty;
        }
        return text.Split('/', ':', '?', '#')[0];
    }

    private static bool IsLocalHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.StartsWith("127.", StringComparison.Ordinal)
        || host is "0.0.0.0" or "[::1]" or "::1" or "[::]"
        || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
}
