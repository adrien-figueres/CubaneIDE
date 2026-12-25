using System.IO.Compression;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Tests;

public class ClaudeLibraryTests
{
    [Fact]
    public void SearchAndInstallLocalSkillWithDependenciesWithoutReplacingFiles()
    {
        using var root = new TempDirectory();
        var source = Directory.CreateDirectory(root.File("source/revue")).FullName;
        const string instructions = "---\ndescription: >\n  Relecture des modifications\n---\n# Revue";
        File.WriteAllText(Path.Combine(source, "SKILL.md"), instructions);
        File.WriteAllText(Path.Combine(source, "guide.md"), "Notes");
        var entry = Assert.Single(ClaudeLibrary.Search(root.Path, true, "Local").Items);
        Assert.True(entry.Matches("LOC rev"));
        Assert.False(entry.Matches("absent"));
        var package = new ClaudeLibrary().Prepare(entry);
        Assert.True(entry.Matches("relecture MODIFICATIONS"));
        Assert.Equal(instructions, package.Preview);
        Assert.Equal("Notes", package.ReadSource("guide.md"));
        Assert.False(Directory.Exists(root.File(".claude")));
        package.Install(root.Path);
        var target = root.File(".claude/skills/revue/guide.md");
        Assert.Equal("Notes", File.ReadAllText(target));
        File.WriteAllText(target, "Personnel");
        Assert.Throws<IOException>(() => package.Install(root.Path));
        Assert.Equal("Personnel", File.ReadAllText(target));
    }

    [Fact]
    public void ArtifactUsesPreviewedBytesAndSkipsGeneratedFolders()
    {
        using var root = new TempDirectory();
        Directory.CreateDirectory(root.File("node_modules"));
        File.WriteAllText(root.File("node_modules/bundle.js"), "");
        File.WriteAllText(root.File("page.html"), "<script>alert(1)</script>");
        var item = Assert.Single(ClaudeLibrary.Search(root.Path, false, "Projet").Items);
        var package = new ClaudeLibrary().Prepare(item);
        File.WriteAllText(item.Location, "Autre version");
        package.Install(root.Path);
        Assert.Equal("<script>alert(1)</script>", File.ReadAllText(root.File(".cubane/artifacts/page.html")));
        Assert.Throws<IOException>(() => package.Install(root.Path));
    }

    [Theory]
    [InlineData("../fuite.md")]
    [InlineData("scripts/../../sortie")]
    [InlineData("scripts\\sortie")]
    [InlineData("/chemin")]
    [InlineData("C:/chemin")]
    [InlineData("NUL.txt")]
    public void RejectsUnsafeNamesBeforeExtracting(string path)
    {
        var library = new ClaudeLibrary();
        var resource = Assert.Single(library.ReadCatalogue(Archive(path)).Items);
        Assert.Throws<InvalidOperationException>(() => library.Prepare(resource));
    }

    [Fact]
    public void OnlineCatalogueIncludesOnlyTheChosenSkill()
    {
        using var root = new TempDirectory();
        var library = new ClaudeLibrary();
        var entry = Assert.Single(library.ReadCatalogue(Archive("scripts/outil.py")).Items);
        var package = library.Prepare(entry);
        Assert.Equal(2, package.Paths.Count);
        package.Install(root.Path);
        Assert.True(File.Exists(root.File(".claude/skills/skill/scripts/outil.py")));
        Assert.False(File.Exists(root.File(".claude/skills/autre/outil.py")));
    }

    [Fact]
    public void RejectsLinkedDestination()
    {
        using var root = new TempDirectory();
        Directory.CreateDirectory(root.File("externe"));
        try { Directory.CreateSymbolicLink(root.File(".cubane"), root.File("externe")); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or PlatformNotSupportedException) { return; }
        File.WriteAllText(root.File("page.html"), "Bonjour");
        var item = Assert.Single(ClaudeLibrary.Search(root.Path, false, "Projet").Items);
        Assert.Throws<InvalidOperationException>(() => new ClaudeLibrary().Prepare(item).Install(root.Path));
        Assert.Empty(Directory.GetFileSystemEntries(root.File("externe")));
    }

    private static byte[] Archive(string file)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            foreach (var name in new[] { "skill/SKILL.md", "skill/" + file, "autre/outil.py" })
            {
                using var output = new StreamWriter(zip.CreateEntry("skills-main/skills/" + name).Open());
                output.Write("contenu");
            }
        }
        return stream.ToArray();
    }
}
