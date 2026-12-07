using System.Text;
using System.Text.RegularExpressions;

namespace Cubane.Core.Text;

/// <summary>Styles d'un fragment de texte en ligne.</summary>
[Flags]
public enum MdStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Code = 4,
    Strike = 8,
}

/// <summary>
/// Fragment en ligne : texte avec ses styles, et adresse s'il s'agit d'un lien. Un saut de ligne est un fragment « \n ».
/// </summary>
public sealed record MdInline(string Text, MdStyle Style = MdStyle.None, string? Url = null)
{
    public bool IsLineBreak => Text == "\n" && Style == MdStyle.None && Url is null;
}

public abstract record MdBlock;
public sealed record MdParagraph(IReadOnlyList<MdInline> Inlines) : MdBlock;
public sealed record MdHeading(int Level, IReadOnlyList<MdInline> Inlines) : MdBlock;
public sealed record MdCodeBlock(string? Language, string Code) : MdBlock;
public sealed record MdListItem(IReadOnlyList<MdBlock> Blocks, bool? Checked = null);
public sealed record MdList(bool Ordered, int Start, IReadOnlyList<MdListItem> Items) : MdBlock;
public sealed record MdQuote(IReadOnlyList<MdBlock> Blocks) : MdBlock;
public sealed record MdRule : MdBlock;
public sealed record MdTable(IReadOnlyList<IReadOnlyList<MdInline>> Header, IReadOnlyList<IReadOnlyList<IReadOnlyList<MdInline>>> Rows) : MdBlock;

/// <summary>
/// Analyseur Markdown volontairement restreint (sous-ensemble courant de CommonMark et GFM) pour afficher les réponses
/// des agents : titres, paragraphes, listes (imbriquées, cases à cocher), citations, blocs de code, règles, tableaux,
/// gras, italique, barré, code en ligne et liens. Il ne produit jamais de HTML et n'exécute rien ; un texte
/// non reconnu reste du texte. Les fins de ligne d'un paragraphe sont conservées (sorties de CLI souvent mises en forme ligne à ligne).
/// </summary>
public static partial class Markdown
{
    /// <summary>Profondeur maximale d'imbrication (listes et citations) : au-delà, le contenu reste du texte.</summary>
    public const int MaxDepth = 12;

    public static IReadOnlyList<MdBlock> Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return [];
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n');
        return ParseBlocks(lines, 0);
    }

    // ───────────── Blocs ─────────────

    [GeneratedRegex(@"^ {0,3}(`{3,}|~{3,})\s*([^`\s]*)")]
    private static partial Regex FenceOpen();
    [GeneratedRegex(@"^ {0,3}(#{1,6})(?:[ \t]+(.*?))?(?:[ \t]+#+)?[ \t]*$")]
    private static partial Regex Heading();
    [GeneratedRegex(@"^ {0,3}([-*_])(?:[ \t]*\1){2,}[ \t]*$")]
    private static partial Regex Rule();
    [GeneratedRegex(@"^( *)([-*+]|(\d{1,9})[.)])( +|$)(.*)$")]
    private static partial Regex ListMarker();
    [GeneratedRegex(@"^ {0,3}> ?(.*)$")]
    private static partial Regex Quote();
    [GeneratedRegex(@"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$")]
    private static partial Regex TableSeparator();
    [GeneratedRegex(@"^\[([ xX])\][ \t]+(.*)$")]
    private static partial Regex TaskBox();

    private static List<MdBlock> ParseBlocks(IReadOnlyList<string> lines, int depth)
    {
        var blocks = new List<MdBlock>();
        var i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }

            // Bloc de code délimité.
            if (FenceOpen().Match(line) is { Success: true } fence)
            {
                var marker = fence.Groups[1].Value;
                var indent = line.Length - line.TrimStart(' ').Length;
                var code = new List<string>();
                i++;
                while (i < lines.Count && !IsFenceClose(lines[i], marker))
                {
                    code.Add(RemoveIndent(lines[i], indent));
                    i++;
                }
                i++; // fermeture (ou fin du texte : le bloc reste ouvert jusqu'au bout)
                var language = fence.Groups[2].Value;
                blocks.Add(new MdCodeBlock(language.Length > 0 ? language : null, string.Join("\n", code)));
                continue;
            }

            // Bloc de code indenté (4 espaces), seulement en début de bloc.
            if (line.StartsWith("    ", StringComparison.Ordinal) && !ListMarker().IsMatch(line))
            {
                var code = new List<string>();
                while (i < lines.Count && (lines[i].StartsWith("    ", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(lines[i])))
                {
                    code.Add(lines[i].Length >= 4 ? lines[i][4..] : string.Empty);
                    i++;
                }
                while (code.Count > 0 && string.IsNullOrWhiteSpace(code[^1]))
                    code.RemoveAt(code.Count - 1);
                blocks.Add(new MdCodeBlock(null, string.Join("\n", code)));
                continue;
            }

            if (Heading().Match(line) is { Success: true } heading)
            {
                blocks.Add(new MdHeading(heading.Groups[1].Length, ParseInlines(heading.Groups[2].Value)));
                i++;
                continue;
            }

            if (Rule().IsMatch(line))
            {
                blocks.Add(new MdRule());
                i++;
                continue;
            }

            if (depth < MaxDepth && Quote().IsMatch(line))
            {
                var inner = new List<string>();
                while (i < lines.Count && Quote().Match(lines[i]) is { Success: true } q)
                {
                    inner.Add(q.Groups[1].Value);
                    i++;
                }
                blocks.Add(new MdQuote(ParseBlocks(inner, depth + 1)));
                continue;
            }

            if (depth < MaxDepth && ListMarker().Match(line) is { Success: true } list && line.Length - line.TrimStart(' ').Length <= 3)
            {
                blocks.Add(ParseList(lines, ref i, depth));
                continue;
            }

            if (line.Contains('|') && i + 1 < lines.Count && lines[i + 1].Contains('-') && TableSeparator().IsMatch(lines[i + 1]))
            {
                var header = SplitRow(line);
                var rows = new List<IReadOnlyList<IReadOnlyList<MdInline>>>();
                i += 2;
                while (i < lines.Count && lines[i].Contains('|') && !string.IsNullOrWhiteSpace(lines[i]))
                {
                    var cells = SplitRow(lines[i]);
                    while (cells.Count < header.Count)
                        cells.Add(string.Empty);
                    rows.Add(cells.Take(header.Count).Select(c => (IReadOnlyList<MdInline>)ParseInlines(c)).ToList());
                    i++;
                }
                blocks.Add(new MdTable(header.Select(c => (IReadOnlyList<MdInline>)ParseInlines(c)).ToList(), rows));
                continue;
            }

            // Paragraphe : jusqu'à une ligne vide ou au début d'un autre bloc.
            var paragraph = new List<string> { line.Trim() };
            i++;
            while (i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]) && !StartsBlock(lines[i]))
            {
                paragraph.Add(lines[i].Trim());
                i++;
            }
            // Titre « souligné » (Setext).
            if (paragraph.Count >= 2 && paragraph[^1].Length > 0 && paragraph[^1].All(c => c == '=') )
            {
                blocks.Add(new MdHeading(1, ParseInlines(string.Join("\n", paragraph.Take(paragraph.Count - 1)))));
                continue;
            }
            blocks.Add(new MdParagraph(ParseInlines(string.Join("\n", paragraph))));
        }
        return blocks;
    }

    private static bool StartsBlock(string line) =>
        FenceOpen().IsMatch(line) || Heading().IsMatch(line) || Rule().IsMatch(line) || Quote().IsMatch(line)
        || (ListMarker().Match(line) is { Success: true } m && line.Length - line.TrimStart(' ').Length <= 3
            && (m.Groups[3].Length == 0 || m.Groups[3].Value == "1") && m.Groups[5].Value.Length > 0);

    private static bool IsFenceClose(string line, string marker)
    {
        var trimmed = line.Trim();
        return trimmed.Length >= marker.Length && trimmed.All(c => c == marker[0]) && line.Length - line.TrimStart(' ').Length <= 3;
    }

    private static string RemoveIndent(string line, int indent)
    {
        var n = 0;
        while (n < indent && n < line.Length && line[n] == ' ')
            n++;
        return line[n..];
    }

    private static MdList ParseList(IReadOnlyList<string> lines, ref int i, int depth)
    {
        var first = ListMarker().Match(lines[i]);
        var ordered = first.Groups[3].Success;
        var start = ordered && int.TryParse(first.Groups[3].Value, out var s) ? s : 1;
        var bulletChar = first.Groups[2].Value[^1];
        var items = new List<MdListItem>();

        while (i < lines.Count && ListMarker().Match(lines[i]) is { Success: true } m
               && m.Groups[3].Success == ordered && m.Groups[2].Value[^1] == bulletChar
               && m.Groups[1].Length <= 3)
        {
            // Retrait du contenu : marqueur + espaces (au plus 4 espaces comptés après le marqueur).
            var contentIndent = m.Groups[1].Length + m.Groups[2].Length + Math.Clamp(m.Groups[4].Length, 1, 4);
            var content = new List<string> { m.Groups[5].Value };
            i++;
            var sawBlank = false;
            while (i < lines.Count)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    sawBlank = true;
                    content.Add(string.Empty);
                    i++;
                    continue;
                }
                var indent = line.Length - line.TrimStart(' ').Length;
                if (indent >= contentIndent)
                {
                    content.Add(line[Math.Min(contentIndent, line.Length)..]);
                    sawBlank = false;
                    i++;
                    continue;
                }
                // Suite paresseuse d'un paragraphe (ligne non indentée qui ne commence pas un bloc).
                if (!sawBlank && !StartsBlock(line) && !ListMarker().IsMatch(line))
                {
                    content.Add(line.Trim());
                    i++;
                    continue;
                }
                break;
            }
            while (content.Count > 0 && string.IsNullOrWhiteSpace(content[^1]))
                content.RemoveAt(content.Count - 1);
            // Les lignes vides avalées appartiennent à l'élément suivant éventuel : on recule pour les laisser.
            bool? isChecked = null;
            if (TaskBox().Match(content[0]) is { Success: true } task)
            {
                isChecked = task.Groups[1].Value != " ";
                content[0] = task.Groups[2].Value;
            }
            items.Add(new MdListItem(ParseBlocks(content, depth + 1), isChecked));
            // Lignes vides entre deux éléments : on continue si un élément suivant de la même liste suit.
            while (i < lines.Count && string.IsNullOrWhiteSpace(lines[i]) && i + 1 < lines.Count && ListMarker().IsMatch(lines[i + 1]))
                i++;
        }
        return new MdList(ordered, start, items);
    }

    private static List<string> SplitRow(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.StartsWith('|'))
            trimmed = trimmed[1..];
        if (trimmed.EndsWith('|') && !trimmed.EndsWith("\\|", StringComparison.Ordinal))
            trimmed = trimmed[..^1];
        var cells = new List<string>();
        var current = new StringBuilder();
        var inCode = false;
        for (var k = 0; k < trimmed.Length; k++)
        {
            var c = trimmed[k];
            if (c == '\\' && k + 1 < trimmed.Length && trimmed[k + 1] == '|')
            {
                current.Append('|');
                k++;
            }
            else if (c == '`')
            {
                inCode = !inCode;
                current.Append(c);
            }
            else if (c == '|' && !inCode)
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        cells.Add(current.ToString().Trim());
        return cells;
    }

    // ───────────── En ligne ─────────────

    [GeneratedRegex(@"^https?://[^\s<>()\[\]]*[^\s<>()\[\].,;:!?'""*_~]")]
    private static partial Regex BareUrl();

    /// <summary>Découpe un texte en fragments stylés.</summary>
    public static IReadOnlyList<MdInline> ParseInlines(string text)
    {
        var result = new List<MdInline>();
        ParseInlines(text, MdStyle.None, null, result, 0);
        return Merge(result);
    }

    private static void ParseInlines(string text, MdStyle style, string? url, List<MdInline> output, int depth)
    {
        var buffer = new StringBuilder();
        void Flush()
        {
            if (buffer.Length > 0)
            {
                output.Add(new MdInline(buffer.ToString(), style, url));
                buffer.Clear();
            }
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];

            if (c == '\n')
            {
                // Deux espaces ou une barre oblique inverse en fin de ligne : même rendu (saut de ligne conservé).
                if (buffer.Length > 0 && buffer[^1] == '\\')
                    buffer.Length--;
                Flush();
                output.Add(new MdInline("\n"));
                i++;
                continue;
            }

            if (c == '\\' && i + 1 < text.Length && IsEscapable(text[i + 1]))
            {
                buffer.Append(text[i + 1]);
                i += 2;
                continue;
            }

            if (c == '`')
            {
                var ticks = CountRun(text, i, '`');
                var close = FindRun(text, i + ticks, '`', ticks);
                if (close >= 0)
                {
                    Flush();
                    var code = text[(i + ticks)..close].Replace('\n', ' ');
                    if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0)
                        code = code[1..^1];
                    output.Add(new MdInline(code, style | MdStyle.Code, url));
                    i = close + ticks;
                    continue;
                }
                buffer.Append(text, i, ticks);
                i += ticks;
                continue;
            }

            if (depth < MaxDepth && (c == '*' || c == '_' || c == '~'))
            {
                var run = CountRun(text, i, c);
                // « _ » au milieu d'un mot (snake_case) n'est pas un délimiteur.
                var leftIsWord = i > 0 && char.IsLetterOrDigit(text[i - 1]);
                var nextIndex = i + run;
                var rightIsSpace = nextIndex >= text.Length || char.IsWhiteSpace(text[nextIndex]);
                if (!rightIsSpace && !(c == '_' && leftIsWord) && (c != '~' || run == 2))
                {
                    var width = c == '~' ? 2 : Math.Min(run, 3);
                    foreach (var w in width == 3 ? new[] { 3, 2, 1 } : width == 2 ? new[] { 2, 1 } : new[] { 1 })
                    {
                        if (c == '~' && w != 2)
                            continue;
                        var close = FindClosingDelimiter(text, i + w, c, w);
                        if (close < 0)
                            continue;
                        Flush();
                        var added = c == '~' ? MdStyle.Strike : w switch
                        {
                            3 => MdStyle.Bold | MdStyle.Italic,
                            2 => MdStyle.Bold,
                            _ => MdStyle.Italic,
                        };
                        ParseInlines(text[(i + w)..close], style | added, url, output, depth + 1);
                        i = close + w;
                        goto next;
                    }
                }
                buffer.Append(text, i, run);
                i += run;
                continue;
            }

            if (c == '[' && url is null && TryParseLink(text, i, out var label, out var target, out var end))
            {
                Flush();
                if (IsSafeUrl(target))
                    ParseInlines(label, style, target, output, depth + 1);
                else
                    ParseInlines(label, style, null, output, depth + 1); // adresse non sûre : on garde le texte seul
                i = end;
                continue;
            }

            if (c == '<' && url is null)
            {
                var close = text.IndexOf('>', i + 1);
                if (close > i && text[(i + 1)..close] is var inner && IsSafeUrl(inner) && !inner.Contains(' '))
                {
                    Flush();
                    output.Add(new MdInline(inner, style, inner));
                    i = close + 1;
                    continue;
                }
            }

            if ((c == 'h' || c == 'H') && url is null && (i == 0 || !char.IsLetterOrDigit(text[i - 1]))
                && BareUrl().Match(text[i..]) is { Success: true } bare)
            {
                Flush();
                output.Add(new MdInline(bare.Value, style, bare.Value));
                i += bare.Length;
                continue;
            }

            buffer.Append(c);
            i++;
            next:;
        }
        Flush();
    }

    private static bool IsEscapable(char c) => "\\`*_{}[]()#+-.!|~<>".Contains(c);

    private static int CountRun(string text, int start, char c)
    {
        var n = 0;
        while (start + n < text.Length && text[start + n] == c)
            n++;
        return n;
    }

    /// <summary>Position d'une suite d'exactement <paramref name="length"/> caractères <paramref name="c"/>.</summary>
    private static int FindRun(string text, int from, char c, int length)
    {
        for (var k = from; k < text.Length; k++)
        {
            if (text[k] != c)
                continue;
            var run = CountRun(text, k, c);
            if (run == length)
                return k;
            k += run - 1;
        }
        return -1;
    }

    private static int FindClosingDelimiter(string text, int from, char c, int width)
    {
        for (var k = from; k < text.Length; k++)
        {
            if (text[k] == '`')
            {
                // On ne ferme pas un style à l'intérieur d'un code en ligne.
                var ticks = CountRun(text, k, '`');
                var close = FindRun(text, k + ticks, '`', ticks);
                if (close >= 0)
                {
                    k = close + ticks - 1;
                    continue;
                }
            }
            if (text[k] == '\\')
            {
                k++;
                continue;
            }
            if (text[k] != c)
                continue;
            var run = CountRun(text, k, c);
            var leftIsSpace = char.IsWhiteSpace(text[k - 1]);
            var rightIsWord = k + run < text.Length && char.IsLetterOrDigit(text[k + run]);
            if (k > from && !leftIsSpace && run >= width && !(c == '_' && rightIsWord))
            {
                // Pour « *a **b** c* », la fermeture simple ne doit pas consommer un « ** » intérieur.
                if (width == 1 && run == 2 && FindRun(text, k + 2, c, 2) > 0)
                {
                    k += run - 1;
                    continue;
                }
                return k + (run - width);
            }
            k += run - 1;
        }
        return -1;
    }

    private static bool TryParseLink(string text, int start, out string label, out string url, out int end)
    {
        label = url = string.Empty;
        end = start;
        var depth = 0;
        var k = start;
        for (; k < text.Length; k++)
        {
            if (text[k] == '\\')
            {
                k++;
                continue;
            }
            if (text[k] == '[')
                depth++;
            else if (text[k] == ']' && --depth == 0)
                break;
        }
        if (k >= text.Length - 1 || text[k + 1] != '(')
            return false;
        var close = text.IndexOf(')', k + 2);
        if (close < 0)
            return false;
        var target = text[(k + 2)..close].Trim();
        // Titre facultatif : [texte](adresse "titre")
        var space = target.IndexOf(' ');
        if (space > 0)
            target = target[..space];
        if (target.StartsWith('<') && target.EndsWith('>'))
            target = target[1..^1];
        label = text[(start + 1)..k];
        url = target;
        end = close + 1;
        return true;
    }

    /// <summary>Seules les adresses web et de messagerie sont rendues cliquables (jamais de schéma exécutable ou local).</summary>
    public static bool IsSafeUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeMailto);

    private static List<MdInline> Merge(List<MdInline> inlines)
    {
        var merged = new List<MdInline>();
        foreach (var inline in inlines)
        {
            if (inline.Text.Length == 0)
                continue;
            if (merged.Count > 0 && !inline.IsLineBreak && !merged[^1].IsLineBreak
                && merged[^1].Style == inline.Style && merged[^1].Url == inline.Url)
                merged[^1] = merged[^1] with { Text = merged[^1].Text + inline.Text };
            else
                merged.Add(inline);
        }
        return merged;
    }

    /// <summary>Texte brut d'une suite de fragments (pour l'accessibilité et la copie).</summary>
    public static string ToPlainText(IEnumerable<MdInline> inlines) => string.Concat(inlines.Select(i => i.Text));
}
