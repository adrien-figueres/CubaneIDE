namespace Cubane.Core.Files;

/// <summary>
/// Opérations sur fichiers et dossiers du projet. La confirmation des opérations destructrices
/// est de la responsabilité de l'interface ; ce service valide les noms et refuse d'écraser silencieusement.
/// </summary>
public static class FileSystemOperations
{
    /// <summary>Vérifie qu'un nom saisi est un nom simple (sans séparateur) valide sur Windows et Linux.</summary>
    public static string? ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Le nom ne peut pas être vide.";
        if (name is "." or "..")
            return "Ce nom est réservé.";
        if (name.IndexOfAny(['/', '\\']) >= 0)
            return "Le nom ne doit pas contenir de séparateur de dossier.";
        // Caractères interdits sous Windows ; on les refuse partout pour garder des projets portables.
        if (name.IndexOfAny(['<', '>', ':', '"', '|', '?', '*', '\0']) >= 0)
            return "Le nom contient un caractère non autorisé (< > : \" | ? *).";
        if (name.EndsWith(' ') || name.EndsWith('.'))
            return "Le nom ne doit pas se terminer par un espace ou un point.";
        return null;
    }

    public static string CreateFile(string directory, string name)
    {
        ThrowIfInvalid(name);
        var path = Path.Combine(directory, name);
        EnsureFree(path);
        using (File.Create(path)) { }
        return path;
    }

    public static string CreateDirectory(string parent, string name)
    {
        ThrowIfInvalid(name);
        var path = Path.Combine(parent, name);
        EnsureFree(path);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Renomme un fichier ou dossier dans son dossier courant.</summary>
    public static string Rename(string path, string newName)
    {
        ThrowIfInvalid(newName);
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path))
                     ?? throw new InvalidOperationException("Impossible de renommer une racine.");
        return Move(path, Path.Combine(parent, newName));
    }

    /// <summary>Déplace un fichier ou un dossier ; refuse d'écraser une cible existante.</summary>
    public static string Move(string source, string destination)
    {
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (string.Equals(source, destination, StringComparison.Ordinal))
            return destination;

        // Changement de casse seul sur un système insensible à la casse : passer par un nom intermédiaire.
        var caseOnly = (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
                       && string.Equals(source, destination, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly)
            EnsureFree(destination);

        if (Directory.Exists(source))
        {
            if (!caseOnly && IsSameOrChild(destination, source))
                throw new IOException("Impossible de déplacer un dossier dans lui-même.");
            if (caseOnly)
            {
                var temp = source + ".cubane-rename-" + Guid.NewGuid().ToString("N")[..8];
                Directory.Move(source, temp);
                Directory.Move(temp, destination);
            }
            else
            {
                Directory.Move(source, destination);
            }
        }
        else if (File.Exists(source))
        {
            File.Move(source, destination, overwrite: false);
        }
        else
        {
            throw new FileNotFoundException("Élément introuvable.", source);
        }

        return destination;
    }

    /// <summary>Suppression définitive. L'appelant doit avoir obtenu la confirmation de l'utilisateur.</summary>
    public static void Delete(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
        else if (File.Exists(path))
            File.Delete(path);
        else
            throw new FileNotFoundException("Élément introuvable.", path);
    }

    public static bool IsSameOrChild(string path, string root)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var p = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        return p.Equals(r, comparison)
               || p.StartsWith(r + Path.DirectorySeparatorChar, comparison);
    }

    private static void ThrowIfInvalid(string name)
    {
        var error = ValidateName(name);
        if (error is not null)
            throw new ArgumentException(error, nameof(name));
    }

    private static void EnsureFree(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
            throw new IOException($"« {Path.GetFileName(path)} » existe déjà.");
    }
}
