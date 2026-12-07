namespace Cubane.Core.Workspace;

public enum ComparisonLineKind { Unchanged, Removed, Added }

public sealed record ComparisonLine(ComparisonLineKind Kind, int? BeforeLine, int? AfterLine, string Text);

/// <summary>Comparaison exacte des lignes ; mémoire et travail quadratique bornés.</summary>
public static class LineComparison
{
    public static IReadOnlyList<ComparisonLine> Compare(string before, string after)
    {
        // Garder les fins de ligne : CRLF/LF et absence de saut final sont de vraies différences.
        var a = Lines(before);
        var b = Lines(after);
        var result = new List<ComparisonLine>();
        int prefix = 0, suffix = 0;
        while (prefix < Math.Min(a.Length, b.Length) && a[prefix] == b[prefix])
        {
            result.Add(new(ComparisonLineKind.Unchanged, prefix + 1, prefix + 1, a[prefix]));
            prefix++;
        }
        while (suffix < Math.Min(a.Length, b.Length) - prefix && a[^(suffix + 1)] == b[^(suffix + 1)]) suffix++;
        int n = a.Length - prefix - suffix, m = b.Length - prefix - suffix;
        if ((long)(n + 1) * (m + 1) <= 2_000_000)
        {
            var lengths = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
                for (var j = m - 1; j >= 0; j--)
                    lengths[i, j] = a[prefix + i] == b[prefix + j]
                        ? lengths[i + 1, j + 1] + 1 : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
            int x = 0, y = 0;
            while (x < n || y < m)
            {
                if (x < n && y < m && a[prefix + x] == b[prefix + y])
                {
                    result.Add(new(ComparisonLineKind.Unchanged, prefix + x + 1, prefix + y + 1, a[prefix + x]));
                    x++; y++;
                }
                else if (x < n && (y == m || lengths[x + 1, y] >= lengths[x, y + 1]))
                {
                    result.Add(new(ComparisonLineKind.Removed, prefix + x + 1, null, a[prefix + x])); x++;
                }
                else
                {
                    result.Add(new(ComparisonLineKind.Added, null, prefix + y + 1, b[prefix + y])); y++;
                }
            }
        }
        else
        {
            // Gros bloc : remplacement complet du milieu, sans inventer des correspondances.
            for (var i = 0; i < n; i++) result.Add(new(ComparisonLineKind.Removed, prefix + i + 1, null, a[prefix + i]));
            for (var i = 0; i < m; i++) result.Add(new(ComparisonLineKind.Added, null, prefix + i + 1, b[prefix + i]));
        }
        for (var i = suffix; i > 0; i--)
            result.Add(new(ComparisonLineKind.Unchanged, a.Length - i + 1, b.Length - i + 1, a[^i]));
        return result;
    }

    private static string[] Lines(string text)
    {
        if (text.Length == 0) return [];
        var lines = new List<string>();
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('\r' or '\n')) continue;
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            lines.Add(text[start..(i + 1)]);
            start = i + 1;
        }
        if (start < text.Length) lines.Add(text[start..]);
        return lines.ToArray();
    }
}
