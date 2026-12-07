using System.Text;
using Cubane.Core.Agents;
using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class ChangeRestoreTests
{
    private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);

    [Fact]
    public async Task WholeFile_PreservesExactBytes_AndUndoSurvivesRestart()
    {
        using var dir = new TempDirectory();
        var path = dir.File("code.cs");
        byte[] before = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("avant\r\nfin")];
        byte[] after = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("après\n")];
        File.WriteAllBytes(path, after);
        var store = new ChangeRestoreStore(dir.File("points"));
        var id = await store.CaptureAsync("session", dir.Path, path, before, after);
        var plan = await new ChangeRestoreStore(dir.File("points")).PrepareAsync(id);
        Assert.Equal(after, File.ReadAllBytes(path)); // préparer n'écrit rien
        var undo = await store.ApplyAsync(plan);
        Assert.Equal(before, File.ReadAllBytes(path));
        var reloaded = new ChangeRestoreStore(dir.File("points"));
        Assert.Equal(undo, Assert.Single(reloaded.Recoveries(id)).Id);
        await reloaded.ApplyAsync(await reloaded.PrepareAsync(undo));
        Assert.Equal(after, File.ReadAllBytes(path));
        await reloaded.MarkKeptAsync(id);
        Assert.NotNull(new ChangeRestoreStore(dir.File("points")).Load(id).KeptAt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreationAndDeletion_CanBeRestoredAndUndone(bool created)
    {
        using var dir = new TempDirectory();
        var path = dir.File("fichier");
        var original = Bytes("texte\r\n");
        if (created) File.WriteAllBytes(path, original);
        var store = new ChangeRestoreStore(null);
        var id = await store.CaptureAsync("session", dir.Path, path, created ? null : original, created ? original : null);
        var undo = await store.ApplyAsync(await store.PrepareAsync(id));
        Assert.Equal(!created, File.Exists(path));
        await store.ApplyAsync(await store.PrepareAsync(undo));
        Assert.Equal(created, File.Exists(path));
        if (created) Assert.Equal(original, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task CompleteRestore_RefusesSubsequentChangesAndConfirmationRace()
    {
        using var dir = new TempDirectory();
        var path = dir.File("code");
        var store = new ChangeRestoreStore(null);
        File.WriteAllText(path, "après\n");
        var id = await store.CaptureAsync("s", dir.Path, path, Bytes("avant\n"), Bytes("après\n"));
        var plan = await store.PrepareAsync(id);
        File.AppendAllText(path, "brouillon\n");
        await Assert.ThrowsAsync<IOException>(() => store.ApplyAsync(plan));
        await Assert.ThrowsAsync<IOException>(() => store.PrepareAsync(id));
        Assert.Equal("après\nbrouillon\n", File.ReadAllText(path));
        Assert.Empty(store.Recoveries(id));
    }

    [Theory]
    [InlineData("préface\na\nB\nc\nd\nE\nf\n", "préface\na\nb\nc\nd\nE\nf\n")]
    [InlineData("a\nB\nc\nd\nE\nf\nannexe\n", "a\nb\nc\nd\nE\nf\nannexe\n")]
    [InlineData("a\nB\nc\nd\nE\nF\n", "a\nb\nc\nd\nE\nF\n")]
    public async Task BlockRestore_PreservesDisjointLaterEdits(string current, string expected)
    {
        using var dir = new TempDirectory();
        var path = dir.File("code");
        var store = new ChangeRestoreStore(null);
        var before = "a\nb\nc\nd\ne\nf\n";
        var after = "a\nB\nc\nd\nE\nf\n";
        var id = await store.CaptureAsync("s", dir.Path, path, Bytes(before), Bytes(after));
        Assert.Equal(2, ChangeRestoreStore.Blocks(store.Load(id)).Count);
        File.WriteAllText(path, current);
        var undo = await store.ApplyAsync(await store.PrepareAsync(id, 0));
        Assert.Equal(expected, File.ReadAllText(path));
        await store.ApplyAsync(await store.PrepareAsync(undo));
        Assert.Equal(current, File.ReadAllText(path));
    }

    [Theory]
    [InlineData("a\nutilisateur\nc\n")]
    [InlineData("a\nc\n")]
    [InlineData("a\nB modifié\nc\n")]
    public async Task BlockRestore_RefusesOverlaps(string current)
    {
        using var dir = new TempDirectory();
        var path = dir.File("code");
        var store = new ChangeRestoreStore(null);
        var id = await store.CaptureAsync("s", dir.Path, path, Bytes("a\nb\nc\n"), Bytes("a\nB\nc\n"));
        File.WriteAllText(path, current);
        await Assert.ThrowsAsync<IOException>(() => store.PrepareAsync(id, 0));
        Assert.Equal(current, File.ReadAllText(path));
    }

    [Theory]
    [InlineData("a\nx\nb\n", "a\nb\n")]
    [InlineData("a\nb\n", "a\nx\nb\n")]
    [InlineData("fin", "fin\n")]
    [InlineData("a\r\nb\n", "a\nb\r\n")]
    public async Task BlocksRestoreInsertionsDeletionsAndLineEndings(string before, string after)
    {
        using var dir = new TempDirectory();
        var path = dir.File("code");
        var store = new ChangeRestoreStore(null);
        File.WriteAllText(path, after);
        var id = await store.CaptureAsync("s", dir.Path, path, Bytes(before), Bytes(after));
        foreach (var block in ChangeRestoreStore.Blocks(store.Load(id)))
            await store.ApplyAsync(await store.PrepareAsync(id, block.Index));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public async Task NoRestorationFromMaskedSecretsOrBinary_AndNoOverwriteOfRecreatedFile()
    {
        using var dir = new TempDirectory();
        var path = dir.File("code");
        var store = new ChangeRestoreStore(null);
        await Assert.ThrowsAsync<IOException>(() => store.CaptureAsync("s", dir.Path, path, Bytes("password=verysecret"), Bytes("ok")));
        await Assert.ThrowsAsync<IOException>(() => store.CaptureAsync("s", dir.Path, path, [0, 1, 0], Bytes("ok")));
        var id = await store.CaptureAsync("s", dir.Path, path, Bytes("ancien"), null);
        File.WriteAllText(path, "recréé par utilisateur");
        await Assert.ThrowsAsync<IOException>(() => store.PrepareAsync(id));
        Assert.Equal("recréé par utilisateur", File.ReadAllText(path));
    }

    [Fact]
    public async Task RejectsPathTraversalAndSymlinkSubstitution()
    {
        using var dir = new TempDirectory();
        Directory.CreateDirectory(dir.File("projet"));
        var path = dir.File("projet/code");
        var store = new ChangeRestoreStore(null);
        await Assert.ThrowsAsync<IOException>(() => store.CaptureAsync("s", dir.File("projet"), dir.File("externe"), Bytes("a"), Bytes("b")));
        Assert.Throws<ArgumentException>(() => store.Load("../secret"));
        if (OperatingSystem.IsWindows()) return; // Windows sans privilège de création de liens : couvert sous Linux.
        File.WriteAllText(path, "b");
        var id = await store.CaptureAsync("s", dir.File("projet"), path, Bytes("a"), Bytes("b"));
        File.WriteAllText(dir.File("externe"), "b");
        File.Delete(path); File.CreateSymbolicLink(path, dir.File("externe"));
        await Assert.ThrowsAsync<IOException>(() => store.PrepareAsync(id));
        Assert.Equal("b", File.ReadAllText(dir.File("externe")));
    }

    [Fact]
    public async Task HistoryDeletion_RemovesOnlyItsRestorePoints()
    {
        using var dir = new TempDirectory();
        var history = new AgentHistoryStore(dir.File("sessions"));
        var first = new AgentSessionRecord(); var second = new AgentSessionRecord();
        await history.SaveAsync(first); await history.SaveAsync(second);
        var id = await history.RestorePoints.CaptureAsync(first.Id, dir.Path, dir.File("a"), Bytes("a"), Bytes("b"));
        var other = await history.RestorePoints.CaptureAsync(second.Id, dir.Path, dir.File("b"), Bytes("a"), Bytes("b"));
        history.Delete(first.Id);
        Assert.Throws<FileNotFoundException>(() => history.RestorePoints.Load(id));
        Assert.NotNull(history.RestorePoints.Load(other));
    }
}
