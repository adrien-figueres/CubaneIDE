using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Cubane.Core.Privacy;

/// <summary>
/// Mode incognito : remplace les noms (projets, sections, conversations, dossiers) par une suite de
/// <see cref="MaskLength"/> lettres tirées au hasard. Un même nom reçoit toujours le même masque pendant la vie
/// de l'instance (les éléments restent distinguables), deux noms différents reçoivent deux masques différents, et
/// les masques sont tirés à nouveau à chaque instance : ils ne permettent pas de retrouver le nom.
/// Seul l'affichage est concerné : les noms enregistrés ne sont jamais modifiés.
/// </summary>
public sealed class IncognitoMasker
{
    public const int MaskLength = 20;
    private const string Letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private readonly Dictionary<string, string> _masks = new(StringComparer.Ordinal);
    private readonly HashSet<string> _used = new(StringComparer.Ordinal);
    private readonly HashSet<string> _preserved;
    private readonly Func<string> _draw;
    private readonly Lock _lock = new();

    /// <param name="preserved">Libellés de l'application à ne jamais masquer (par exemple « Hors projet »).</param>
    /// <param name="draw">Tirage d'un masque (tests) ; par défaut, générateur cryptographique.</param>
    public IncognitoMasker(IEnumerable<string>? preserved = null, Func<string>? draw = null)
    {
        _preserved = new HashSet<string>(preserved ?? [], StringComparer.Ordinal);
        _draw = draw ?? (() => RandomNumberGenerator.GetString(Letters, MaskLength));
    }

    /// <summary>Masque d'un nom ; un texte vide ou un libellé préservé est rendu tel quel.</summary>
    public string Mask(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return name ?? string.Empty;
        var key = name.Trim();
        if (_preserved.Contains(key))
            return name;
        lock (_lock)
        {
            if (_masks.TryGetValue(key, out var mask))
                return mask;
            // Plusieurs tirages au cas (très improbable) où le masque serait déjà pris ou égal à un nom réel.
            for (var attempt = 0; attempt < 100; attempt++)
            {
                mask = _draw();
                if (_used.Add(mask) && !_masks.ContainsKey(mask))
                    break;
            }
            _masks[key] = mask!;
            return mask!;
        }
    }

    /// <summary>
    /// Masque chaque élément d'un chemin (dossiers et nom de fichier, extension comprise) en conservant les séparateurs,
    /// la racine (« C: », « / ») et les éléments « . », « .. » et « … ». Un même dossier reçoit le même masque partout.
    /// </summary>
    public string MaskPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return path ?? string.Empty;
        return Regex.Replace(path, @"[^/\\]+", m =>
            m.Value is "." or ".." or "…" || Regex.IsMatch(m.Value, "^[A-Za-z]:$") ? m.Value : Mask(m.Value));
    }

    /// <summary>
    /// Remplace, dans un texte composé (info-bulle, libellé « titre — date »…), chaque occurrence des noms donnés par
    /// leur masque. Les noms les plus longs sont remplacés en premier et en une seule passe, pour qu'un nom contenu
    /// dans un autre ne laisse pas de fragment visible.
    /// </summary>
    public string MaskWithin(string? text, IEnumerable<string?> names)
    {
        if (string.IsNullOrEmpty(text))
            return text ?? string.Empty;
        var targets = names
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!.Trim())
            .Where(n => !_preserved.Contains(n))
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(n => n.Length)
            .ToList();
        if (targets.Count == 0)
            return text;
        var pattern = string.Join("|", targets.Select(Regex.Escape));
        return Regex.Replace(text, pattern, m => Mask(m.Value), RegexOptions.CultureInvariant);
    }
}
