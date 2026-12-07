using Cubane.Core.Projects;

namespace Cubane.Core.Tests;

public class ProjectScriptsTests
{
    [Fact]
    public void Scan_FindsAllThreeFormatsRecursivelyWithoutExecutingThem()
    {
        using var dir = new TempDirectory();
        Directory.CreateDirectory(dir.File("scripts imbriqués"));
        foreach (var name in new[] { "agent.PS1", "agent.bat", "scripts imbriqués/audit.sh", "ignore.txt" })
            File.WriteAllText(dir.File(name), "throw 'Ce fichier ne doit jamais être exécuté'");

        var result = ProjectScripts.Scan(dir.Path);

        Assert.Null(result.Warning);
        Assert.Equal(3, result.Scripts.Count);
        Assert.Contains(result.Scripts, s => s.RelativePath == Path.Combine("scripts imbriqués", "audit.sh"));
        Assert.All(result.Scripts, s => Assert.Equal(dir.File(s.RelativePath), s.FullPath));
        Assert.Equal(result.Scripts.OrderBy(s => s.RelativePath, StringComparer.OrdinalIgnoreCase), result.Scripts);
    }

    [Fact]
    public void Scan_RefreshesCreationsAndDeletionsAndDistinguishesSameNames()
    {
        using var dir = new TempDirectory();
        Assert.Empty(ProjectScripts.Scan(dir.Path).Scripts);
        Directory.CreateDirectory(dir.File("tools"));
        File.WriteAllText(dir.File("test.sh"), "");
        File.WriteAllText(dir.File("tools/test.sh"), "");
        Assert.Equal(2, ProjectScripts.Scan(dir.Path).Scripts.Count);
        File.Delete(dir.File("test.sh"));
        Assert.Equal(Path.Combine("tools", "test.sh"), Assert.Single(ProjectScripts.Scan(dir.Path).Scripts).RelativePath);
    }

    [Fact]
    public void Scan_ExcludesGeneratedDirectoriesButIncludesAgentDirectories()
    {
        using var dir = new TempDirectory();
        foreach (var folder in new[] { "node_modules", ".git", "bin", "obj", "dist", ".claude" })
        {
            Directory.CreateDirectory(dir.File(folder));
            File.WriteAllText(dir.File(folder + "/script.ps1"), "");
        }
        Assert.Equal(Path.Combine(".claude", "script.ps1"), Assert.Single(ProjectScripts.Scan(dir.Path).Scripts).RelativePath);
    }

    [Fact]
    public void Scan_LimitsResultsAndReportsTruncation()
    {
        using var dir = new TempDirectory();
        for (var i = 0; i <= ProjectScripts.MaxScripts; i++)
            File.WriteAllText(dir.File($"script-{i}.sh"), "");
        var result = ProjectScripts.Scan(dir.Path);
        Assert.Equal(ProjectScripts.MaxScripts, result.Scripts.Count);
        Assert.NotNull(result.Warning);
    }

    [Fact]
    public void Scan_MissingRootReportsIncompleteList()
    {
        using var dir = new TempDirectory();
        var result = ProjectScripts.Scan(dir.File("absent"));
        Assert.Empty(result.Scripts);
        Assert.NotNull(result.Warning);
    }

    [Fact]
    public void Scan_DoesNotFollowSymbolicLinksOnLinux()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var dir = new TempDirectory();
        using var outside = new TempDirectory();
        File.WriteAllText(outside.File("external.sh"), "");
        Directory.CreateSymbolicLink(dir.File("linked"), outside.Path);
        File.CreateSymbolicLink(dir.File("linked.sh"), outside.File("external.sh"));
        Assert.Empty(ProjectScripts.Scan(dir.Path).Scripts);
        Assert.Empty(ProjectScripts.Scan(dir.File("linked")).Scripts);
    }
}
