using Cubane.Core.Text.Syntax;

namespace Cubane.Core.Tests;

public class CodePreviewTests
{
    [Theory]
    [InlineData("cs", "public class Test {}")]
    [InlineData("py", "def test(): return 42")]
    [InlineData("js", "const value = 42;")]
    [InlineData("json", "{\"value\": 42}")]
    public async Task MapsFencesToOriginalText(string language, string code)
    {
        var source = "\r\n" + code + "\n";
        var spans = await CodePreview.AnalyzeAsync(source, language);
        Assert.NotEmpty(spans);
        int end = 2;
        foreach (var span in spans)
        {
            Assert.InRange(span.Start, end, source.Length - span.Length);
            end = span.Start + span.Length;
        }
    }

    [Fact]
    public async Task KeepsMultilineStateAndFallsBackToPlainText()
    {
        var spans = await CodePreview.AnalyzeAsync("/* abc\r\nxyz */", "c#");
        Assert.Contains(spans, s => s.Start == 8 && s.Role == "Comment");
        Assert.Empty(await CodePreview.AnalyzeAsync("hello", "unknown-language-123"));
        Assert.Empty(await CodePreview.AnalyzeAsync(new string('x', 32769), "js"));
    }
}
