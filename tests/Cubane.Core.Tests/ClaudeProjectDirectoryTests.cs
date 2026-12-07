using Cubane.Core.Agents.Configuration;

namespace Cubane.Core.Tests;

public class ClaudeProjectDirectoryTests
{
    [Fact]
    public async Task BrowsingDoesNotCreateRoot_ExplicitCreationAndNestedEditingPreserveOtherFiles()
    {
        using var temp = new TempDirectory();
        var directory = new ClaudeProjectDirectory(temp.Path);
        Assert.False(directory.List(directory.Root).Exists);
        Assert.False(Directory.Exists(directory.Root));
        directory.CreateRoot();
        directory.CreateRoot(); // Idempotent, sans effacement.
        var rules = directory.CreateFolder(directory.Root, "rules");
        var skills = directory.CreateFolder(directory.Root, "skills");
        var skill = directory.CreateFolder(skills, "revue-code");
        var unrelated = Path.Combine(directory.Root, "settings.local.json");
        await File.WriteAllTextAsync(unrelated, "{\"custom\":true}");
        var file = directory.ChildPath(rules, "conventions.md");
        var definition = directory.DefinitionFor(file);
        Assert.Equal(".claude/rules/conventions.md", definition.RelativePath);
        var snapshot = await AgentConfigurationEditor.LoadAsync(definition, file);
        await AgentConfigurationEditor.SaveAsync(snapshot, "# Conventions\nPréserver les données.\n");
        Assert.Equal("{\"custom\":true}", await File.ReadAllTextAsync(unrelated));
        Assert.Equal(".claude/skills/revue-code/SKILL.md", directory.DefinitionFor(Path.Combine(skill, "SKILL.md")).RelativePath);
        var listing = directory.List(directory.Root);
        Assert.True(listing.Exists);
        Assert.Equal(3, listing.Entries.Count);
        Assert.True(listing.Entries[0].IsDirectory);
        Assert.Single(directory.List(rules).Entries);
        Assert.False(listing.Truncated);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../outside")]
    [InlineData("rules/nested")]
    [InlineData("rules\\nested")]
    [InlineData("CON.txt")]
    [InlineData("nul")]
    [InlineData("COM1")]
    [InlineData("LPT9.md")]
    [InlineData("invalid:")]
    [InlineData("end.")]
    [InlineData("line\nbreak")]
    public void ChildNamesArePortableAndCannotTraverseFolders(string name)
    {
        using var temp = new TempDirectory();
        var directory = new ClaudeProjectDirectory(temp.Path);
        Assert.Throws<InvalidOperationException>(() => directory.ChildPath(directory.Root, name));
        Assert.False(Directory.Exists(directory.Root));
    }

    [Fact]
    public void PathsOutsideClaudeAreRefusedIncludingPrefixLookalikes()
    {
        using var temp = new TempDirectory();
        var directory = new ClaudeProjectDirectory(temp.Path);
        Assert.Throws<InvalidOperationException>(() => directory.List(temp.Path));
        Assert.Throws<InvalidOperationException>(() => directory.DefinitionFor(temp.File(".claude-other/file.md")));
        Assert.Throws<InvalidOperationException>(() => directory.DefinitionFor(Path.Combine(directory.Root, "..", "README.md")));
    }

    [Fact]
    public async Task ExistingFilesAndFoldersAreNeverReplacedByCreation()
    {
        using var temp = new TempDirectory();
        var directory = new ClaudeProjectDirectory(temp.Path);
        await File.WriteAllTextAsync(directory.Root, "à conserver");
        Assert.Throws<InvalidOperationException>(() => directory.CreateRoot());
        Assert.Equal("à conserver", await File.ReadAllTextAsync(directory.Root));
        File.Delete(directory.Root);
        directory.CreateRoot();
        var existing = Path.Combine(directory.Root, "rules");
        await File.WriteAllTextAsync(existing, "à conserver aussi");
        Assert.Throws<IOException>(() => directory.CreateFolder(directory.Root, "rules"));
        Assert.Equal("à conserver aussi", await File.ReadAllTextAsync(existing));
        directory.CreateFolder(directory.Root, "skills");
        Assert.Throws<IOException>(() => directory.CreateFolder(directory.Root, "skills"));
    }

    [Fact]
    public void ListingIsBoundedAndNeverRecurses()
    {
        using var temp = new TempDirectory();
        var directory = new ClaudeProjectDirectory(temp.Path);
        directory.CreateRoot();
        for (var i = 0; i <= ClaudeProjectDirectory.MaxEntries; i++)
            File.WriteAllText(Path.Combine(directory.Root, $"{i}.md"), "");
        var listing = directory.List(directory.Root);
        Assert.True(listing.Truncated);
        Assert.Equal(ClaudeProjectDirectory.MaxEntries, listing.Entries.Count);
    }

    [Fact]
    public void DefinitionsKeepNativeSettingsValidation_AndOtherContentRemainsPlainText()
    {
        using var temp = new TempDirectory();
        var directory = new ClaudeProjectDirectory(temp.Path);
        var json = directory.DefinitionFor(Path.Combine(directory.Root, "settings.json"));
        Assert.Equal(AgentFileKind.Json, json.Kind);
        Assert.NotNull(AgentConfigurationEditor.Validate(json, "[]"));
        var script = directory.DefinitionFor(Path.Combine(directory.Root, "hooks", "check.sh"));
        Assert.Equal(AgentFileKind.Text, script.Kind);
        Assert.Empty(script.Template);
        Assert.Null(AgentConfigurationEditor.Validate(script, "#!/bin/sh\necho 'test'\n"));
    }

    [Fact]
    public void LinkedFoldersAreListedButNeverTraversed_WhenPlatformAllowsTheirCreation()
    {
        using var temp = new TempDirectory();
        var directory = new ClaudeProjectDirectory(temp.Path);
        directory.CreateRoot();
        var target = temp.File("external"); Directory.CreateDirectory(target);
        var link = Path.Combine(directory.Root, "linked");
        try { Directory.CreateSymbolicLink(link, target); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or PlatformNotSupportedException or IOException) { return; }
        Assert.True(Assert.Single(directory.List(directory.Root).Entries).IsLink);
        Assert.Throws<InvalidOperationException>(() => directory.List(link));
        Assert.Throws<InvalidOperationException>(() => directory.ChildPath(link, "file.md"));
        Assert.Empty(Directory.GetFileSystemEntries(target));
    }
}
