using System.Text;

namespace Cubane.Core.Lsp;

/// <summary>
/// Logique d'édition indépendante de l'interface : conversion de positions LSP (lignes à partir de 0, colonnes
/// en unités UTF-16, comme les chaînes .NET), application de modifications et repérage du mot en cours de saisie.
/// </summary>
public static class LspEditing
{
    /// <summary>Refuse les plages périmées, inversées ou chevauchantes au lieu de les ramener silencieusement aux limites.</summary>
    public static string ApplyChecked(string text, IReadOnlyList<LspTextEdit> edits)
    {
        var starts = LineStarts(text);
        int Offset(LspPosition position)
        {
            if (position.Line < 0 || position.Line >= starts.Length || position.Character < 0) throw new IOException("Plage LSP hors du document.");
            var value = ToOffset(text, starts, position);
            if (value - starts[position.Line] != position.Character) throw new IOException("Colonne LSP hors de la ligne.");
            return value;
        }
        var ranges = edits.Select(e => (Start: Offset(e.Range.Start), End: Offset(e.Range.End))).OrderBy(e => e.Start).ThenBy(e => e.End).ToList();
        var previousEnd = -1;
        foreach (var range in ranges)
        {
            if (range.End < range.Start || range.Start < previousEnd) throw new IOException("Modifications LSP inversées ou chevauchantes.");
            previousEnd = range.End;
        }
        return Apply(text, edits);
    }
    /// <summary>Débuts de ligne d'un texte (\n, \r\n et \r reconnus).</summary>
    public static int[] LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                starts.Add(i + 1);
            }
            else if (text[i] == '\n')
            {
                starts.Add(i + 1);
            }
        }
        return [.. starts];
    }

    /// <summary>Position dans le texte ; une ligne ou colonne hors limites est ramenée à la fin de ligne ou de texte.</summary>
    public static int ToOffset(string text, int[] lineStarts, LspPosition position)
    {
        if (position.Line < 0)
            return 0;
        if (position.Line >= lineStarts.Length)
            return text.Length;
        var start = lineStarts[position.Line];
        var end = position.Line + 1 < lineStarts.Length ? lineStarts[position.Line + 1] : text.Length;
        // Fin de ligne sans le saut de ligne.
        while (end > start && (text[end - 1] == '\n' || text[end - 1] == '\r'))
            end--;
        return start + Math.Clamp(position.Character, 0, end - start);
    }

    /// <summary>
    /// Ordre d'application : de la fin vers le début, pour que les positions des modifications restantes
    /// restent valides. À position égale, l'ordre d'origine est conservé (insertions successives au même endroit).
    /// </summary>
    public static IReadOnlyList<LspTextEdit> SortForApplication(IEnumerable<LspTextEdit> edits) =>
        edits.Select((e, i) => (Edit: e, Index: i))
            .OrderByDescending(x => x.Edit.Range.Start.Line)
            .ThenByDescending(x => x.Edit.Range.Start.Character)
            .ThenByDescending(x => x.Index)
            .Select(x => x.Edit)
            .ToList();

    /// <summary>Applique une liste de modifications (positions relatives au texte d'origine, sans chevauchement).</summary>
    public static string Apply(string text, IEnumerable<LspTextEdit> edits)
    {
        var starts = LineStarts(text);
        var builder = new StringBuilder(text);
        foreach (var edit in SortForApplication(edits))
        {
            var start = ToOffset(text, starts, edit.Range.Start);
            var end = Math.Max(start, ToOffset(text, starts, edit.Range.End));
            builder.Remove(start, end - start).Insert(start, edit.NewText);
        }
        return builder.ToString();
    }

    public static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '$';

    /// <summary>Début du mot qui se termine à <paramref name="offset"/> (le préfixe saisi, qui filtre la complétion).</summary>
    public static int WordStart(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        var start = offset;
        while (start > 0 && IsWordChar(text[start - 1]))
            start--;
        return start;
    }
}
