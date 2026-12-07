using Cubane.Core.Files;

namespace Cubane.Core.Tests;

public class FileSystemOperationsTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a:b")]
    [InlineData("a?")]
    [InlineData("fin.")]
    public void ValidateName_RejectsInvalidNames(string name)
    {
        Assert.NotNull(FileSystemOperations.ValidateName(name));
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData(".gitignore")]
    [InlineData("fichier sans extension")]
    [InlineData("données.json")]
    public void ValidateName_AcceptsValidNames(string name)
    {
        Assert.Null(FileSystemOperations.ValidateName(name));
    }

    [Fact]
    public void CreateFile_RefusesToOverwrite()
    {
        using var dir = new TempDirectory();
        FileSystemOperations.CreateFile(dir.Path, "a.txt");

        Assert.Throws<IOException>(() => FileSystemOperations.CreateFile(dir.Path, "a.txt"));
    }

    [Fact]
    public void RenameAndMove_WorkForFilesAndDirectories()
    {
        using var dir = new TempDirectory();
        var file = FileSystemOperations.CreateFile(dir.Path, "a.txt");
        var sub = FileSystemOperations.CreateDirectory(dir.Path, "sub");

        var renamed = FileSystemOperations.Rename(file, "b.txt");
        var moved = FileSystemOperations.Move(renamed, Path.Combine(sub, "b.txt"));
        var renamedDir = FileSystemOperations.Rename(sub, "dossier");

        Assert.False(File.Exists(file));
        Assert.Equal(Path.Combine(dir.Path, "sub", "b.txt"), moved);
        Assert.True(File.Exists(Path.Combine(renamedDir, "b.txt")));
    }

    [Fact]
    public void Rename_CaseOnly_Works()
    {
        using var dir = new TempDirectory();
        var sub = FileSystemOperations.CreateDirectory(dir.Path, "dossier");

        FileSystemOperations.Rename(sub, "Dossier");

        Assert.Equal("Dossier", Path.GetFileName(Directory.GetDirectories(dir.Path).Single()));
    }

    [Fact]
    public void Move_RefusesExistingTarget()
    {
        using var dir = new TempDirectory();
        var a = FileSystemOperations.CreateFile(dir.Path, "a.txt");
        FileSystemOperations.CreateFile(dir.Path, "b.txt");

        Assert.Throws<IOException>(() => FileSystemOperations.Rename(a, "b.txt"));
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void Move_DirectoryIntoItself_IsRejected()
    {
        using var dir = new TempDirectory();
        var parent = FileSystemOperations.CreateDirectory(dir.Path, "parent");
        var child = FileSystemOperations.CreateDirectory(parent, "enfant");

        Assert.Throws<IOException>(() => FileSystemOperations.Move(parent, Path.Combine(child, "parent")));
    }

    [Fact]
    public void Delete_RemovesDirectoryRecursively()
    {
        using var dir = new TempDirectory();
        var sub = FileSystemOperations.CreateDirectory(dir.Path, "sub");
        FileSystemOperations.CreateFile(sub, "x.txt");

        FileSystemOperations.Delete(sub);

        Assert.False(Directory.Exists(sub));
    }

    [Fact]
    public void IsSameOrChild_DoesNotMatchSiblingPrefix()
    {
        var root = Path.Combine(Path.GetTempPath(), "projet");
        Assert.True(FileSystemOperations.IsSameOrChild(Path.Combine(root, "src", "a.cs"), root));
        Assert.True(FileSystemOperations.IsSameOrChild(root, root));
        Assert.False(FileSystemOperations.IsSameOrChild(root + "-autre", root));
    }

    [Fact]
    public void FindByName_MatchesTermsAndSkipsExcludedDirectories()
    {
        using var dir = new TempDirectory();
        var src = FileSystemOperations.CreateDirectory(dir.Path, "src");
        FileSystemOperations.CreateFile(src, "MainWindow.cs");
        FileSystemOperations.CreateFile(src, "Other.cs");
        var modules = FileSystemOperations.CreateDirectory(dir.Path, "node_modules");
        FileSystemOperations.CreateFile(modules, "MainWindow.js");

        var results = FileSearch.FindByName(dir.Path, "src main").ToList();

        Assert.Single(results);
        Assert.EndsWith("MainWindow.cs", results[0]);
    }
}
