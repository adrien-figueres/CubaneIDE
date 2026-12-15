using Cubane.Core.Files;

namespace Cubane.Core.Tests;

public class GeneratedDocumentsTests
{
    [Fact]
    public void Scan_FindsReports_ExcludesBuildDependencies_AndRefreshes()
    {
        using var dir = new TempDirectory();
        Directory.CreateDirectory(dir.File("reports"));
        Directory.CreateDirectory(dir.File("node_modules"));
        File.WriteAllText(dir.File("reports/audit.HTML"), "<h1>Audit</h1>");
        File.WriteAllText(dir.File("README.md"), "# Projet");
        File.WriteAllText(dir.File("node_modules/ignored.md"), "Ignored");
        File.WriteAllText(dir.File("code.cs"), "class Code {}");
        File.SetLastWriteTimeUtc(dir.File("reports/audit.HTML"), DateTime.UtcNow.AddMinutes(2));
        var scan = GeneratedDocuments.Scan([dir.File(".")]);
        Assert.False(scan.IsPartial);
        Assert.Equal(2, scan.Documents.Count);
        Assert.EndsWith("audit.HTML", scan.Documents[0].Path);
        File.Delete(dir.File("reports/audit.HTML"));
        File.WriteAllText(dir.File("new.markdown"), "# Nouveau");
        scan = GeneratedDocuments.Scan([dir.File(".")]);
        Assert.Equal(2, scan.Documents.Count);
        Assert.DoesNotContain(scan.Documents, d => d.Path.EndsWith("audit.HTML"));
        Assert.Contains(scan.Documents, d => d.Path.EndsWith("new.markdown"));
    }

    [Fact]
    public void TextReportsOpenAsTextOnly()
    {
        foreach (var name in new[] { "notes.TXT", "data.csv", "data.tsv", "guide.rst", "guide.adoc" })
        {
            Assert.True(GeneratedDocuments.Supports(name));
            Assert.True(GeneratedDocuments.IsTextDocument(name));
        }
        Assert.False(GeneratedDocuments.IsTextDocument("rapport.html"));
        Assert.False(GeneratedDocuments.Supports("archive.bin"));
    }

    [Fact]
    public void Scan_LimitsAndOverlappingRoots_AreExplicit()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(dir.File("a.md"), "a");
        File.WriteAllText(dir.File("b.md"), "b");
        Assert.True(GeneratedDocuments.Scan([dir.File(".")], maxEntries: 1).IsPartial);
        Assert.True(GeneratedDocuments.Scan([dir.File(".")], maxDocuments: 1).IsPartial);
        Assert.Equal(2, GeneratedDocuments.Scan([dir.File("."), dir.File(".")]).Documents.Count);
    }

    [Fact]
    public async Task Read_ReflectsNewContent_AndRejectsLargeOrBinaryFiles()
    {
        using var dir = new TempDirectory();
        var path = dir.File("audit.md");
        File.WriteAllText(path, "# Avant");
        Assert.Equal("# Avant", await GeneratedDocuments.ReadAsync(path));
        File.WriteAllText(path, "# Après");
        Assert.Equal("# Après", await GeneratedDocuments.ReadAsync(path));
        File.WriteAllBytes(path, new byte[GeneratedDocuments.MaxBytes + 1]);
        await Assert.ThrowsAsync<IOException>(() => GeneratedDocuments.ReadAsync(path));
        File.WriteAllBytes(path, [0, 0, 0, 0, 0, 0, 0, 0]);
        await Assert.ThrowsAsync<IOException>(() => GeneratedDocuments.ReadAsync(path));
    }

    [Fact]
    public void Html_IsInsideSandbox_AndCannotEscapeAttribute()
    {
        var html = GeneratedDocuments.IsolatedHtml("\"><script>alert(1)</script><img src='https://test.invalid'>");
        Assert.Contains("sandbox=\"\"", html);
        Assert.Contains("default-src 'none'", html);
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
    }
    [Fact]
    public void DescribeAge_IsReadable()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("à l'instant", GeneratedDocuments.DescribeAge(now.AddSeconds(-20), now));
        Assert.Equal("à l'instant", GeneratedDocuments.DescribeAge(now.AddSeconds(5), now));
        Assert.Equal("il y a 5 min", GeneratedDocuments.DescribeAge(now.AddMinutes(-5), now));
        Assert.Equal("il y a 3 h", GeneratedDocuments.DescribeAge(now.AddHours(-3), now));
        Assert.Equal("hier", GeneratedDocuments.DescribeAge(now.AddHours(-30), now));
        Assert.Equal("il y a 4 jours", GeneratedDocuments.DescribeAge(now.AddDays(-4), now));
        Assert.Matches(@"^\d{2}/\d{2}/2026$", GeneratedDocuments.DescribeAge(now.AddDays(-20), now));
    }
}
