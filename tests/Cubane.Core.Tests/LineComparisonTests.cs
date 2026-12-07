using Cubane.Core.Agents;
using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class LineComparisonTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("", "nouveau\n")]
    [InlineData("supprimé\n", "")]
    [InlineData("un\ndeux\ntrois\n", "un\nnouveau\ntrois\n")]
    [InlineData("a\r\nb\r\n", "a\nb")]
    [InlineData("x\nx\ny", "x\ny\nx\n")]
    [InlineData("a\rb\r", "a\rb\rc")]
    public void Comparison_ReconstructsBothStatesAndNumbers(string before, string after)
    {
        var lines = LineComparison.Compare(before, after);
        Assert.Equal(before, string.Concat(lines.Where(l => l.Kind != ComparisonLineKind.Added).Select(l => l.Text)));
        Assert.Equal(after, string.Concat(lines.Where(l => l.Kind != ComparisonLineKind.Removed).Select(l => l.Text)));
        Assert.Equal(Enumerable.Range(1, lines.Count(l => l.BeforeLine.HasValue)), lines.Where(l => l.BeforeLine.HasValue).Select(l => l.BeforeLine!.Value));
        Assert.Equal(Enumerable.Range(1, lines.Count(l => l.AfterLine.HasValue)), lines.Where(l => l.AfterLine.HasValue).Select(l => l.AfterLine!.Value));
    }

    [Fact]
    public void Comparison_KeepsDistantUnchangedLinesAndPositions()
    {
        var lines = LineComparison.Compare("a\nb\nc\nd\ne\n", "a\nB\nc\nD\ne\n");
        Assert.Equal([2, 4], lines.Where(l => l.Kind == ComparisonLineKind.Added).Select(l => l.AfterLine!.Value));
        Assert.Equal([1, 3, 5], lines.Where(l => l.Kind == ComparisonLineKind.Unchanged).Select(l => l.BeforeLine!.Value));
    }

    [Fact]
    public void LargeComparison_FallsBackWithoutLosingContent()
    {
        var before = string.Concat(Enumerable.Range(0, 2000).Select(i => $"avant {i}\n"));
        var after = string.Concat(Enumerable.Range(0, 2000).Select(i => $"après {i}\n"));
        Comparison_ReconstructsBothStatesAndNumbers(before, after);
    }

    [Fact]
    public void ContentCapture_DetectsSameSizeAndTimestamp_AndRetainsDeletedAndCreatedContent()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("modifie.cs"), "avant\n");
        File.WriteAllText(dir.File("supprime.cs"), "supprimé\n");
        var stamp = File.GetLastWriteTimeUtc(dir.File("modifie.cs"));
        var before = ProjectSnapshot.Capture(dir.Path, captureContent: true);
        File.WriteAllText(dir.File("modifie.cs"), "après\n"); // six octets dans les deux cas
        File.SetLastWriteTimeUtc(dir.File("modifie.cs"), stamp);
        File.Delete(dir.File("supprime.cs"));
        File.WriteAllText(dir.File("nouveau.cs"), "créé\n");
        var changes = ProjectSnapshot.Diff(before, ProjectSnapshot.Capture(dir.Path, captureContent: true));
        Assert.Equal(3, changes.Count);
        var modified = changes.Single(c => c.Kind == FileChangeKind.Modified);
        Assert.Equal("avant\n", modified.BeforeText);
        Assert.Equal("après\n", modified.AfterText);
        Assert.Equal("supprimé\n", changes.Single(c => c.Kind == FileChangeKind.Deleted).BeforeText);
        Assert.Equal("créé\n", changes.Single(c => c.Kind == FileChangeKind.Created).AfterText);
    }

    [Fact]
    public void ContentCapture_ReportsBinarySizeAndBudgetLimits()
    {
        using var dir = new TempDirectory();
        var before = ProjectSnapshot.Capture(dir.Path, captureContent: true);
        File.WriteAllBytes(dir.File("binary"), [0, 1, 2]);
        File.WriteAllText(dir.File("large"), new string('x', ProjectSnapshot.MaxContentBytes + 1));
        File.WriteAllText(dir.File("text"), "texte");
        var after = ProjectSnapshot.Capture(dir.Path, captureContent: true, contentBudgetBytes: 0);
        var changes = ProjectSnapshot.Diff(before, after);
        Assert.Contains("binaire", changes.Single(c => c.RelativePath == "binary").ComparisonNote);
        Assert.Contains("512 Kio", changes.Single(c => c.RelativePath == "large").ComparisonNote);
        Assert.Contains("Budget", changes.Single(c => c.RelativePath == "text").ComparisonNote);
        Assert.All(changes, c => Assert.Null(c.AfterText));
    }

    [Fact]
    public void PartialBeforeSnapshot_DoesNotInventCreations()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("a"), "a");
        File.WriteAllText(dir.File("b"), "b");
        var partial = ProjectSnapshot.Capture(dir.Path, maxFiles: 1, captureContent: true);
        Assert.Empty(ProjectSnapshot.Diff(partial, ProjectSnapshot.Capture(dir.Path, captureContent: true)));
    }

    [Fact]
    public void Redaction_PreservesLineNumbersIncludingPrivateKeys()
    {
        using var dir = new TempDirectory();
        var before = ProjectSnapshot.Capture(dir.Path, captureContent: true);
        var text = "password=supersecret\r\n-----BEGIN PRIVATE KEY-----\r\nsecretdata\r\n-----END PRIVATE KEY-----\r\nfin\n";
        File.WriteAllText(dir.File("secret.txt"), text);
        var change = Assert.Single(ProjectSnapshot.Diff(before, ProjectSnapshot.Capture(dir.Path, captureContent: true)));
        Assert.DoesNotContain("supersecret", change.AfterText);
        Assert.DoesNotContain("secretdata", change.AfterText);
        Assert.Equal(text.Count(c => c == '\n'), change.AfterText!.Count(c => c == '\n'));
        Assert.Equal(text.Count(c => c == '\r'), change.AfterText!.Count(c => c == '\r'));
        Assert.Contains("masqués", change.ComparisonNote);
    }

    [Fact]
    public async Task History_PreservesMaskedComparisonAndLegacyEvents()
    {
        using var dir = new TempDirectory();
        var text = SecretRedactor.RedactCode("password=supersecret\r\nfin\n");
        Assert.Equal(text, SecretRedactor.Redact(text));
        var store = new AgentHistoryStore(dir.File("history"));
        var record = new AgentSessionRecord();
        record.Events.Add(new FilesChangedEvent([new FileChange("a", FileChangeKind.Created) { BeforeText = "", AfterText = text }], false, []));
        record.Events.Add(new FilesChangedEvent([new FileChange("ancien", FileChangeKind.Modified)], false, []));
        await store.SaveAsync(record);
        var loaded = store.Load(record.Id)!;
        Assert.Equal(text, Assert.IsType<FilesChangedEvent>(loaded.Events[0]).Changes[0].AfterText);
        Assert.Null(Assert.IsType<FilesChangedEvent>(loaded.Events[1]).Changes[0].BeforeText);
    }
}
