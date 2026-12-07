using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class ChangeFileTreeTests
{
    private static readonly FileChange[] Files =
    [
        new("src/Services/Client.cs", FileChangeKind.Modified),
        new("src/Views/Client.cs", FileChangeKind.Created),
        new("tests/ClientTests.cs", FileChangeKind.Deleted),
        new("README.md", FileChangeKind.Modified),
    ];

    [Fact]
    public void GroupsDirectoriesBeforeFilesAndKeepsSameNamedFilesDistinct()
    {
        var tree = ChangeFileTree.Build(Files);
        Assert.Equal(new[] { "src", "tests", "README.md" }, tree.Select(n => n.Name));
        var src = tree[0]; Assert.Equal(2, src.FileCount);
        Assert.Equal(new[] { "Services", "Views" }, src.Children.Select(n => n.Name));
        Assert.Same(Files[0], src.Children[0].Children[0].File);
        Assert.Same(Files[1], src.Children[1].Children[0].File);
    }

    [Fact]
    public void SearchPreservesOnlyMatchingAncestorsAndCounts()
    {
        var tree = ChangeFileTree.Build(Files, " SERVICES/ ");
        var root = Assert.Single(tree); Assert.Equal("src", root.Name); Assert.Equal(1, root.FileCount);
        Assert.Same(Files[0], Assert.Single(Assert.Single(root.Children).Children).File);
    }

    [Fact]
    public void SearchAndKindAreCombinedWithoutChangingOriginalRecords()
    {
        var tree = ChangeFileTree.Build(Files, "Client.cs", FileChangeKind.Created);
        Assert.Same(Files[1], Assert.Single(Assert.Single(Assert.Single(tree).Children).Children).File);
        Assert.Empty(ChangeFileTree.Build(Files, "absent"));
        Assert.Equal(4, Files.Length);
    }

    [Fact]
    public void WindowsHistorySeparatorsAreGroupedWithoutDiskAccess()
    {
        var file = new FileChange("dossier\\sous-dossier\\absent.cs", FileChangeKind.Deleted);
        var root = Assert.Single(ChangeFileTree.Build([file]));
        Assert.Equal("dossier", root.Name);
        Assert.Equal("dossier/sous-dossier", Assert.Single(root.Children).RelativePath);
        Assert.Same(file, Assert.Single(root.Children[0].Children).File);
        Assert.Single(ChangeFileTree.Build([file], "dossier/sous-dossier"));
    }
}
