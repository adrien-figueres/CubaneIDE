using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class UnifiedDiffTests
{
    [Fact]
    public void KeepsPositionsAcrossHunksAndDistinguishesHeadersFromCode()
    {
        var lines = UnifiedDiff.Parse("diff --git a/a b/a\n--- a/a\n+++ b/a\n@@ -40,2 +50,3 @@ méthode\n contexte\n--- code\n+++ code\n+nouveau\n@@ -80 +91 @@\n-ancien\n+remplacement\n");
        Assert.Equal(3, lines.Count(l => l.Kind == ComparisonLineKind.Added));
        Assert.Contains(lines, l => l.Kind == ComparisonLineKind.Removed && l.BeforeLine == 41 && l.Text == "-- code\n");
        Assert.Contains(lines, l => l.Kind == ComparisonLineKind.Added && l.AfterLine == 51 && l.Text == "++ code\n");
        Assert.Contains(lines, l => l.Kind == ComparisonLineKind.Added && l.AfterLine == 91);
        Assert.All(lines.Take(4), l => { Assert.Null(l.BeforeLine); Assert.Null(l.AfterLine); });
    }

    [Theory]
    [InlineData("No newline at end of file")]
    [InlineData("Pas de saut de ligne à la fin du fichier")]
    public void KeepsMissingFinalNewlineOnEachSide(string marker)
    {
        var lines = UnifiedDiff.Parse($"@@ -1 +1 @@\n-ancien\n\\ {marker}\n+nouveau\n\\ {marker}\n");
        Assert.Equal("ancien", lines.Single(l => l.Kind == ComparisonLineKind.Removed).Text);
        Assert.Equal("nouveau", lines.Single(l => l.Kind == ComparisonLineKind.Added).Text);
    }

    [Fact]
    public void HandlesUntrackedBinaryAndEmptyDiffWithoutInventingChanges()
    {
        var lines = UnifiedDiff.Parse("Fichier non suivi :\na\nb");
        Assert.Equal(new[] { 1, 2 }, lines.Select(l => l.AfterLine!.Value));
        Assert.All(lines, l => Assert.Equal(ComparisonLineKind.Added, l.Kind));
        Assert.Empty(UnifiedDiff.Parse(""));
        Assert.All(UnifiedDiff.Parse("Binary files a/a and b/a differ\n"), l => { Assert.Null(l.AfterLine); Assert.Equal(ComparisonLineKind.Unchanged, l.Kind); });
    }

    [Fact]
    public void CombinedOrInvalidHeadersRemainUnnumberedAndDoNotThrow()
    {
        var lines = UnifiedDiff.Parse("@@@ -1 -2 +3 @@@\n++conflit\n@@ -9999999999999999999999 +1 @@\n+texte\n");
        Assert.All(lines, l => { Assert.Null(l.BeforeLine); Assert.Null(l.AfterLine); Assert.Equal(ComparisonLineKind.Unchanged, l.Kind); });
    }
}
