using System.Text;
using Cubane.Core.Agents.Configuration;

namespace Cubane.Core.Tests;

public class AgentConfigurationTests
{
    private static AgentConfigurationFile Definition(string provider, string relative, AgentFileScope scope = AgentFileScope.Project) =>
        AgentConfigurationCatalog.Files.Single(f => f.ProviderId == provider && f.RelativePath == relative && f.Scope == scope);

    [Fact]
    public void CatalogUsesDocumentedFileNames_AndSeparatesProjectFromUserScope()
    {
        using var dir = new TempDirectory();
        foreach (var file in AgentConfigurationCatalog.Files)
        {
            var path = file.ResolvePath(dir.File("project"), dir.File("home"), _ => null);
            Assert.StartsWith(file.Scope == AgentFileScope.Project ? dir.File("project") : dir.File("home"), path);
            Assert.True(Uri.TryCreate(file.DocumentationUrl, UriKind.Absolute, out var url));
            Assert.Equal("https", url.Scheme);
            Assert.NotEmpty(file.Purpose);
            Assert.Null(AgentConfigurationEditor.Validate(file, file.Template));
        }
        Assert.EndsWith("CLAUDE.md", Definition("claude-code", "CLAUDE.md").ResolvePath(dir.Path, dir.Path));
        Assert.Throws<InvalidOperationException>(() => Definition("codex", "AGENTS.md").ResolvePath(null, dir.Path));
        Assert.False(Directory.Exists(dir.File("project"))); // Consultation sans création.
    }

    [Theory]
    [InlineData("claude-code", "CLAUDE_CONFIG_DIR", "CLAUDE.md", false)]
    [InlineData("codex", "CODEX_HOME", "AGENTS.md", false)]
    [InlineData("gemini", "GEMINI_CLI_HOME", "GEMINI.md", true)]
    public void UserRootsRespectEnvironment_AndGeminiAddsItsDotDirectory(string provider, string variable, string name, bool addDotGemini)
    {
        using var dir = new TempDirectory();
        var root = dir.File("custom-profile");
        var file = Definition(provider, name, AgentFileScope.User);
        var expected = Path.Combine(addDotGemini ? Path.Combine(root, ".gemini") : root, name);
        Assert.Equal(expected, file.ResolvePath(null, dir.File("home"), key => key == variable ? root : null));
        Assert.Throws<InvalidOperationException>(() => file.ResolvePath(null, dir.Path, key => key == variable ? "relative-profile" : null));
    }

    [Fact]
    public async Task MissingFileIsNotCreatedUntilSave_AndCreationCannotOverwriteAnAppearedFile()
    {
        using var dir = new TempDirectory();
        var path = dir.File(".claude/settings.json");
        var file = Definition("claude-code", ".claude/settings.json");
        var snapshot = await AgentConfigurationEditor.LoadAsync(file, path);
        Assert.False(snapshot.Exists);
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        var saved = await AgentConfigurationEditor.SaveAsync(snapshot, "{\n}\n");
        Assert.True(saved.Exists);
        var original = await File.ReadAllBytesAsync(path);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AgentConfigurationEditor.SaveAsync(snapshot, "{\"other\":1}", true));
        Assert.Equal(original, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task ExistingFileRequiresConfirmation_PreservesEncodingUnknownKeysAndLineEndings()
    {
        using var dir = new TempDirectory();
        var path = dir.File("settings.json");
        await File.WriteAllTextAsync(path, "{\r\n  \"custom\": \"été\"\r\n}\r\n", new UTF8Encoding(true));
        var snapshot = await AgentConfigurationEditor.LoadAsync(Definition("claude-code", "settings.json", AgentFileScope.User), path);
        Assert.DoesNotContain("\r", snapshot.Content);
        var draft = snapshot.Content.Replace("été", "hiver");
        await Assert.ThrowsAsync<InvalidOperationException>(() => AgentConfigurationEditor.SaveAsync(snapshot, draft));
        var saved = await AgentConfigurationEditor.SaveAsync(snapshot, draft, true);
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(new byte[] { 0xef, 0xbb, 0xbf }, bytes[..3]);
        Assert.Equal("{\r\n  \"custom\": \"hiver\"\r\n}\r\n", Encoding.UTF8.GetString(bytes[3..]));
        Assert.Equal(draft, saved.Content);
        Assert.Empty(Directory.GetFiles(dir.Path, "*.cubane-tmp"));
    }

    [Fact]
    public async Task ConflictUsesContentHash_EvenWhenSizeAndDateStayUnchanged()
    {
        using var dir = new TempDirectory();
        var path = dir.File("AGENTS.md");
        await File.WriteAllTextAsync(path, "avant");
        var time = File.GetLastWriteTimeUtc(path);
        var snapshot = await AgentConfigurationEditor.LoadAsync(Definition("codex", "AGENTS.md"), path);
        await File.WriteAllTextAsync(path, "apres");
        File.SetLastWriteTimeUtc(path, time);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AgentConfigurationEditor.SaveAsync(snapshot, "mon brouillon", true));
        Assert.Equal("apres", await File.ReadAllTextAsync(path));
        File.Delete(path);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AgentConfigurationEditor.SaveAsync(snapshot, "mon brouillon", true));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{ broken }")]
    [InlineData("null")]
    public async Task InvalidJsonCannotReplaceExistingContent(string invalid)
    {
        using var dir = new TempDirectory();
        var path = dir.File("settings.json");
        await File.WriteAllTextAsync(path, "{}");
        var snapshot = await AgentConfigurationEditor.LoadAsync(Definition("gemini", "settings.json", AgentFileScope.User), path);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AgentConfigurationEditor.SaveAsync(snapshot, invalid, true));
        Assert.Equal("{}", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task JsonCommentsAndUnknownKeysAreNotRegeneratedOrDropped()
    {
        using var dir = new TempDirectory();
        var path = dir.File("settings.json");
        var snapshot = await AgentConfigurationEditor.LoadAsync(Definition("gemini", "settings.json", AgentFileScope.User), path);
        const string text = "{\n  // commentaire\n  \"unknown_future_key\": true\n}\n";
        await AgentConfigurationEditor.SaveAsync(snapshot, text);
        var loaded = await AgentConfigurationEditor.LoadAsync(snapshot.Definition, path);
        Assert.Equal(text, loaded.Content);
    }

    [Theory]
    [InlineData("{ // commentaire\n\"model\":\"exemple\" }")]
    [InlineData("{\"model\":\"exemple\",}")]
    public void ClaudeSettingsRequireStrictJson(string text) =>
        Assert.NotNull(AgentConfigurationEditor.Validate(Definition("claude-code", "settings.json", AgentFileScope.User), text));

    [Fact]
    public async Task BinaryDirectoryAndOversizedContentAreRefused()
    {
        using var dir = new TempDirectory();
        var path = dir.File("CLAUDE.md");
        var file = Definition("claude-code", "CLAUDE.md");
        await File.WriteAllBytesAsync(path, [0, 0, 0, 0]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AgentConfigurationEditor.LoadAsync(file, path));
        using (var stream = File.Create(path)) stream.SetLength(AgentConfigurationEditor.MaxBytes + 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AgentConfigurationEditor.LoadAsync(file, path));
        Assert.NotNull(AgentConfigurationEditor.Validate(file, new string('a', AgentConfigurationEditor.MaxBytes + 1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => AgentConfigurationEditor.LoadAsync(file, dir.Path));
    }

    [Fact]
    public async Task SymlinkIsRefusedWithoutModifyingTarget_WhenPlatformAllowsItsCreation()
    {
        using var dir = new TempDirectory();
        var target = dir.File("original.md");
        await File.WriteAllTextAsync(target, "à préserver");
        var link = dir.File("CLAUDE.md");
        try { File.CreateSymbolicLink(link, target); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or PlatformNotSupportedException or IOException) { return; }
        await Assert.ThrowsAsync<InvalidOperationException>(() => AgentConfigurationEditor.LoadAsync(Definition("claude-code", "CLAUDE.md"), link));
        Assert.Equal("à préserver", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public void GuidedInstructionsUseOnlyFilledSectionsAndNeverInventCommands()
    {
        var content = AgentConfigurationEditor.BuildInstructions([("Contexte", " Boutique "), ("Tests", ""), ("Contraintes", "Préserver les données")]);
        Assert.Contains("## Contexte\n\nBoutique", content);
        Assert.Contains("## Contraintes\n\nPréserver les données", content);
        Assert.DoesNotContain("Tests", content);
        Assert.DoesNotContain("dotnet", content);
    }

    [Fact]
    public void InstructionShortcuts_OwnPrimaryAlways_OthersOnlyWhenPresent()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "cubane-shortcuts"));
        string P(string rel) => Path.GetFullPath(Path.Combine(root, rel));
        var present = new HashSet<string> { P("AGENTS.md"), P("CLAUDE.local.md") };

        var claude = AgentConfigurationCatalog.InstructionShortcuts("claude-code", root, present.Contains);
        Assert.Equal(["CLAUDE.md", "CLAUDE.local.md", "AGENTS.md"], claude.Select(s => s.Name));
        Assert.False(claude[0].Exists);
        Assert.True(claude[1].Exists);
        Assert.Equal("codex", claude[2].File.ProviderId);

        var codex = AgentConfigurationCatalog.InstructionShortcuts("codex", root, present.Contains);
        Assert.Equal(["AGENTS.md", "CLAUDE.local.md"], codex.Select(s => s.Name));
        Assert.True(codex[0].Exists);

        Assert.Empty(AgentConfigurationCatalog.InstructionShortcuts("claude-code", null, _ => true));
    }
}
