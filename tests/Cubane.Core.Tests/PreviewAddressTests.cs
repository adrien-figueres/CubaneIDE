using Cubane.Core.Projects;

namespace Cubane.Core.Tests;

public class PreviewAddressTests
{
    [Theory]
    [InlineData("localhost:5173", "http://localhost:5173/")]
    [InlineData("127.0.0.1:8080/app", "http://127.0.0.1:8080/app")]
    [InlineData("example.org", "https://example.org/")]
    [InlineData("  http://localhost:3000/x  ", "http://localhost:3000/x")]
    [InlineData("https://example.org/a?b=1", "https://example.org/a?b=1")]
    [InlineData("[::1]:5000", "http://[::1]:5000/")]
    public void Normalize_AcceptsUsualForms(string text, string expected) =>
        Assert.Equal(expected, PreviewAddress.Normalize(text)!.ToString());

    [Theory]
    [InlineData("")]
    [InlineData("http://[")]
    [InlineData("ftp://example.org")]
    [InlineData("javascript://alert(1)")]
    [InlineData("pas une adresse")]
    [InlineData(":5173")]
    public void Normalize_RejectsInvalidOrUnsupported(string text) => Assert.Null(PreviewAddress.Normalize(text));

    [Fact]
    public void Normalize_ExistingFile_BecomesFileUri()
    {
        using var dir = new TempDirectory();
        var file = dir.File("index.html");
        System.IO.File.WriteAllText(file, "<p>ok</p>");
        var uri = PreviewAddress.Normalize(file)!;
        Assert.True(uri.IsFile);
        Assert.True(PreviewAddress.IsLocal(uri));
        Assert.False(PreviewAddress.IsLocal(new Uri("https://example.org")));
        Assert.True(PreviewAddress.IsLocal(new Uri("http://app.localhost:3000")));
    }

    [Theory]
    [InlineData("/projet/index.html", true)]
    [InlineData("/projet/INDEX.HTM", true)]
    [InlineData(@"C:\site\page.xhtml", true)]
    [InlineData("/projet/package.json", false)]
    [InlineData("/projet/README.md", false)]
    [InlineData("/projet/html", false)]
    [InlineData("/projet/page.html.bak", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyHtmlFilesAreOfferedToTheWebPreview(string? path, bool expected) =>
        Assert.Equal(expected, PreviewAddress.IsHtmlFile(path));
}
