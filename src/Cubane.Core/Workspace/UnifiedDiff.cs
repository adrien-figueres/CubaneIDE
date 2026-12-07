using System.Text.RegularExpressions;

namespace Cubane.Core.Workspace;

/// <summary>Présentation d'un patch Git unifié ; métadonnées conservées sans numéros inventés.</summary>
public static partial class UnifiedDiff
{
    [GeneratedRegex(@"^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@", RegexOptions.CultureInvariant)]
    private static partial Regex HunkHeader();

    public static IReadOnlyList<ComparisonLine> Parse(string patch)
    {
        const string untracked = "Fichier non suivi :\n";
        if (patch.StartsWith(untracked, StringComparison.Ordinal)) return LineComparison.Compare("", patch[untracked.Length..]);
        var result = new List<ComparisonLine>(); int before = 0, after = 0; bool inHunk = false;
        foreach (var raw in patch.Split('\n'))
        {
            var text = raw.TrimEnd('\r');
            var match = HunkHeader().Match(text);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var oldLine) && int.TryParse(match.Groups[2].Value, out var newLine))
            {
                before = oldLine; after = newLine; inHunk = true;
                result.Add(new(ComparisonLineKind.Unchanged, null, null, text)); continue;
            }
            if (text.StartsWith("diff --", StringComparison.Ordinal) || text.StartsWith("@@", StringComparison.Ordinal)) inHunk = false;
            if (inHunk && text.Length > 0)
            {
                if (text[0] == '-') { result.Add(new(ComparisonLineKind.Removed, before++, null, text[1..] + "\n")); continue; }
                if (text[0] == '+') { result.Add(new(ComparisonLineKind.Added, null, after++, text[1..] + "\n")); continue; }
                if (text[0] == ' ') { result.Add(new(ComparisonLineKind.Unchanged, before++, after++, text[1..] + "\n")); continue; }
                // Le libellé de ce marqueur peut être traduit par Git.
                if (text.StartsWith("\\ ", StringComparison.Ordinal) && result.Count > 0)
                { result[^1] = result[^1] with { Text = result[^1].Text.TrimEnd('\n') }; continue; }
            }
            if (text.Length > 0) result.Add(new(ComparisonLineKind.Unchanged, null, null, text));
        }
        return result;
    }
}
