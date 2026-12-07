using System.Text;
using Cubane.Core.Files.FileIcons;

namespace Cubane.Core.Tests;

public class FileIconThemeTests
{
    private static readonly FileIconTheme Theme = FileIconTheme.Default;

    [Theory]
    [InlineData("src/App.cs", "csharp")]
    [InlineData("Views/MainWindow.XAML", "xaml")]
    [InlineData("index.html", "html")]
    [InlineData("site.scss", "sass")]
    [InlineData("app.py", "python")]
    [InlineData("main.rs", "rust")]
    [InlineData("Cubane.App.csproj", "visualstudio")]
    [InlineData("README.md", "readme")]
    [InlineData("notes.md", "markdown")]
    [InlineData("package.json", "nodejs")]
    [InlineData("Dockerfile", "docker")]
    [InlineData(".gitignore", "git")]
    [InlineData("types.d.ts", "typescript-def")]
    [InlineData("composant.spec.ts", "test-ts")]
    [InlineData("archive.extension-inconnue", "file")]
    [InlineData("sans-extension", "file")]
    [InlineData(null, "file")]
    public void ForFile_FollowsNameThenLongestExtension(string? path, string expected) =>
        Assert.Equal(expected, Theme.ForFile(path));

    [Fact]
    public void ForFile_UsesTheLightVariantOnlyForLightThemes()
    {
        Assert.Equal("toml", Theme.ForFile("reglages.toml"));
        Assert.Equal("toml_light", Theme.ForFile("reglages.toml", light: true));
        Assert.Equal("csharp", Theme.ForFile("App.cs", light: true));
    }

    [Fact]
    public void ForFolder_UsesNamedAndExpandedIcons()
    {
        Assert.Equal("folder-src", Theme.ForFolder("/projet/src", expanded: false));
        Assert.Equal("folder-src-open", Theme.ForFolder("/projet/SRC/", expanded: true));
        Assert.Equal("folder-git", Theme.ForFolder("/projet/.git", expanded: false));
        Assert.Equal("folder", Theme.ForFolder("/projet/divers", expanded: false));
        Assert.Equal("folder-open", Theme.ForFolder("/projet/divers", expanded: true));
        Assert.Equal("folder-root", Theme.ForFolder("/projet", expanded: false, isRoot: true));
        Assert.Equal("folder-root-open", Theme.ForFolder("/projet", expanded: true, isRoot: true));
    }

    [Fact]
    public void Default_IconsAllExistAmongTheBundledSvgFiles()
    {
        // Les SVG sont copiés dans Cubane.App ; chaque icône citée par les correspondances doit y être.
        var folder = Path.Combine(RepoRoot(), "src", "Cubane.App", "Assets", "FileIcons");
        var json = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Cubane.Core", "Files", "FileIcons", "material-icons.json"));
        var names = System.Text.RegularExpressions.Regex.Matches(json, "\"([^\"]+)\":\"([^\"]+)\"")
            .Where(m => m.Groups[1].Value != "source")
            .Select(m => m.Groups[2].Value).ToHashSet();
        var missing = names.Where(n => !File.Exists(Path.Combine(folder, n + ".svg"))).ToList();
        Assert.Empty(missing);
        Assert.True(File.Exists(Path.Combine(folder, "LICENSE")));
    }

    [Fact]
    public void Load_IgnoresCaseOfMappingKeys()
    {
        var theme = FileIconTheme.Load(new MemoryStream(Encoding.UTF8.GetBytes(
            """{"file":"f","fileExtensions":{"CS":"csharp"},"fileNames":{"Makefile":"make"},"folderNames":{},"folderNamesExpanded":{}}""")));
        Assert.Equal("csharp", theme.ForFile("a.cs"));
        Assert.Equal("make", theme.ForFile("MAKEFILE"));
        Assert.Equal("f", theme.ForFile("a.txt"));
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "Cubane.Core")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }
}
