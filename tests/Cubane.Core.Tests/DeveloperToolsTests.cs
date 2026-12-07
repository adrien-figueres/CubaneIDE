using System.Text.Json.Nodes;
using Cubane.Core.Files;
using Cubane.Core.Agents;
using Cubane.Core.Lsp;
using Cubane.Core.Versioning;
using Cubane.Core.Debugging;

namespace Cubane.Core.Tests;

public class DeveloperToolsTests
{
    [Fact]
    public async Task ProjectSearchFindsUtf16PositionsAndIgnoresGeneratedAndBinaryFiles()
    {
        using var dir = new TempDirectory(); Directory.CreateDirectory(dir.File("node_modules"));
        File.WriteAllText(dir.File("a.cs"), "première\n😀 MonSymbole MonSymbole\n");
        File.WriteAllText(dir.File("node_modules/lib.js"), "MonSymbole");
        File.WriteAllBytes(dir.File("binaire"), [0, 0, 77]);
        var result = await ProjectTextSearch.SearchAsync(dir.Path, "monsymbole");
        Assert.Equal(2, result.Hits.Count); Assert.All(result.Hits, h => Assert.Equal(2, h.Line));
        Assert.Equal(4, result.Hits[0].Column);
        Assert.Empty((await ProjectTextSearch.SearchAsync(dir.Path, "monsymbole", true)).Hits);
        File.WriteAllText(dir.File("grand"), string.Join('\n', Enumerable.Repeat("MonSymbole", 600)));
        var limited = await ProjectTextSearch.SearchAsync(dir.Path, "MonSymbole"); Assert.True(limited.Partial); Assert.Equal(500, limited.Hits.Count);
        using var ct = new CancellationTokenSource(); ct.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProjectTextSearch.SearchAsync(dir.Path, "x", ct: ct.Token));
    }

    [Fact]
    public void StrictEditsRejectStaleAndOverlappingRanges_AndKeepUtf16AndOrdering()
    {
        Assert.Equal("😀 b\n", LspEditing.ApplyChecked("😀 a\n", [new(new(new(0, 3), new(0, 4)), "b")]));
        Assert.Throws<IOException>(() => LspEditing.ApplyChecked("abc", [new(new(new(0, 4), new(0, 4)), "x")]));
        Assert.Throws<IOException>(() => LspEditing.ApplyChecked("abc", [new(new(new(0, 0), new(0, 2)), "x"), new(new(new(0, 1), new(0, 3)), "y")]));
        var edits = LanguageClient.ParseWorkspaceEdit(JsonNode.Parse("""{"changes":{"file:///tmp/a.cs":[{"range":{"start":{"line":0,"character":0},"end":{"line":0,"character":1}},"newText":"b"}]}}"""));
        Assert.Single(edits); Assert.Single(edits[0].Edits);
        Assert.Throws<IOException>(() => LanguageClient.ParseWorkspaceEdit(JsonNode.Parse("""{"documentChanges":[{"kind":"delete","uri":"file:///tmp/a"}]}""")));
    }

    private static async Task Git(string root, params string[] args)
    {
        var result = await CliProcess.RunAsync("git", ["-C", root, .. args], TimeSpan.FromSeconds(15));
        Assert.True(result.ExitCode == 0, result.StandardError);
    }
    private static async Task Init(string root)
    {
        await Git(root, "init", "--initial-branch=main");
        await Git(root, "config", "user.name", "Cubane Tests"); await Git(root, "config", "user.email", "cubane@example.invalid");
        await Git(root, "config", "commit.gpgsign", "false"); await Git(root, "config", "core.hooksPath", Path.Combine(root, "no-hooks"));
    }
    [Fact]
    public async Task RealGitStagesUnstagesCommitsAndSwitchesWithoutShell()
    {
        using var dir = new TempDirectory(); await Init(dir.Path);
        File.WriteAllText(dir.File("fichier espace é.txt"), "premier\n");
        var git = new GitRepository(); var state = await git.StatusAsync(dir.Path);
        var file = Assert.Single(state.Files); Assert.Equal("??", file.Status); Assert.Contains("premier", await git.DiffAsync(state, file, false));
        await git.StageAsync(state, file, true); state = await git.StatusAsync(dir.Path);
        Assert.True(Assert.Single(state.Files).Staged);
        await git.StageAsync(state, state.Files[0], false); state = await git.StatusAsync(dir.Path);
        Assert.Equal("??", Assert.Single(state.Files).Status); Assert.True(File.Exists(dir.File(file.Path)));
        await git.StageAsync(state, state.Files[0], true); state = await git.StatusAsync(dir.Path);
        await git.CommitAsync(state, "Premier commit\n\nSans réseau.");
        state = await git.StatusAsync(dir.Path); Assert.Empty(state.Files);
        await git.SwitchAsync(state, "fonctionnalité", true); state = await git.StatusAsync(dir.Path); Assert.Equal("fonctionnalité", state.Branch);
        await git.SwitchAsync(state, "main", false); Assert.Equal("main", (await git.StatusAsync(dir.Path)).Branch);
    }
    [Fact]
    public async Task GitRefusesCommitIfReviewedIndexChanged_AndReportsConflicts()
    {
        using var dir = new TempDirectory(); await Init(dir.Path);
        File.WriteAllText(dir.File("a.txt"), "base\n"); await Git(dir.Path, "add", "a.txt"); await Git(dir.Path, "commit", "-m", "base");
        var git = new GitRepository();
        File.WriteAllText(dir.File("a.txt"), "version un\n"); var state = await git.StatusAsync(dir.Path);
        await git.StageAsync(state, state.Files[0], true); state = await git.StatusAsync(dir.Path);
        File.WriteAllText(dir.File("b.txt"), "deux"); await Git(dir.Path, "add", "b.txt");
        await Assert.ThrowsAsync<IOException>(() => git.CommitAsync(state, "ne pas créer"));
        await Git(dir.Path, "commit", "-m", "main");
        await Git(dir.Path, "switch", "-c", "autre"); File.WriteAllText(dir.File("a.txt"), "version autre\n"); await Git(dir.Path, "commit", "-am", "autre");
        await Git(dir.Path, "switch", "main"); File.WriteAllText(dir.File("a.txt"), "version main nouvelle\n"); await Git(dir.Path, "commit", "-am", "main nouvelle");
        var merge = await CliProcess.RunAsync("git", ["-C", dir.Path, "merge", "autre"], TimeSpan.FromSeconds(15)); Assert.NotEqual(0, merge.ExitCode);
        state = await git.StatusAsync(dir.Path); Assert.Contains(state.Files, f => f.Conflict);
        await Assert.ThrowsAsync<IOException>(() => git.CommitAsync(state, "conflit non résolu"));
    }
    [Fact]
    public void GitNulStatusPreservesSpecialNamesAndRenames()
    {
        var files = GitRepository.ParseStatus("R  nouveau nom\0ancien\nnom\0?? é.txt\0UU conflit\0");
        Assert.Equal(3, files.Count); Assert.Equal("ancien\nnom", files[0].OriginalPath); Assert.True(files[2].Conflict);
    }
    [Fact]
    public void DebugConfigurationDoesNotOverwriteAndExpandsOnlyWorkspaceStrings()
    {
        using var dir = new TempDirectory(); Assert.True(DebugConfigurations.CreateTemplate(dir.Path));
        var original = File.ReadAllText(DebugConfigurations.PathOf(dir.Path)); Assert.False(DebugConfigurations.CreateTemplate(dir.Path)); Assert.Equal(original, File.ReadAllText(DebugConfigurations.PathOf(dir.Path)));
        Assert.Throws<IOException>(() => DebugConfigurations.Load(dir.Path));
        var expanded = DebugConfigurations.Expand(new JsonObject { ["program"] = "${workspaceFolder}/a", ["nested"] = new JsonArray(4, "${workspaceFolder}") }, dir.Path);
        Assert.Equal(dir.Path + "/a", expanded["program"]!.GetValue<string>()); Assert.Equal(4, expanded["nested"]![0]!.GetValue<int>());
    }
}
