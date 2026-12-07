using System.Text;
using System.Text.Json;
using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public class AgentFilesTests
{
    [Fact]
    public async Task CopyRetainsNameAndContent_AndHistoryDeletionPreservesOriginal()
    {
        using var dir = new TempDirectory();
        var source = dir.File("notes é.txt");
        await File.WriteAllTextAsync(source, "Pièce jointe originale");
        var history = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(dir.Path));
        var file = await AgentFiles.ImportAsync(history.Attachments, source);
        Assert.Equal("notes é.txt", file.Name);
        Assert.Equal(file.Name, Path.GetFileName(file.Path));
        Assert.True(history.Attachments.Owns(file.Path));
        Assert.False(history.Attachments.Owns(source));
        await File.WriteAllTextAsync(source, "Source modifiée");
        Assert.Equal("Pièce jointe originale", await AgentFiles.ReadTextAsync(file.Path));
        var record = new AgentSessionRecord { ProviderId = "fake", WorkingDirectory = dir.Path };
        record.Events.Add(new UserPromptEvent("") { Files = [file, new(source, "original", 1)] });
        await history.SaveAsync(record);
        Assert.Equal(file, history.Load(record.Id)!.Events.OfType<UserPromptEvent>().Single().Files![0]);
        history.Delete(record.Id);
        Assert.False(File.Exists(file.Path));
        Assert.False(Directory.Exists(Path.GetDirectoryName(file.Path)));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task OversizedFileIsRejectedWithoutCopy()
    {
        using var dir = new TempDirectory();
        var store = new AgentAttachmentStore(dir.File("attachments"));
        var source = dir.File("large.bin");
        using (var stream = File.Create(source)) stream.SetLength(AgentFiles.MaxBytes + 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => AgentFiles.ImportAsync(store, source));
        Assert.False(Directory.Exists(store.Directory));
    }

    [Fact]
    public async Task TextIsDecodedExactly_BinaryAndLargeContentAreNotInlined()
    {
        using var dir = new TempDirectory();
        var path = dir.File("data");
        await File.WriteAllTextAsync(path, "été\r\ntexte", Encoding.Unicode);
        Assert.Equal("été\r\ntexte", await AgentFiles.ReadTextAsync(path));
        await File.WriteAllBytesAsync(path, [0x01, 0x02, 0x00]);
        Assert.Null(await AgentFiles.ReadTextAsync(path));
        await File.WriteAllBytesAsync(path, [0xff]);
        Assert.Null(await AgentFiles.ReadTextAsync(path));
        await File.WriteAllBytesAsync(path, new byte[AgentFiles.MaxTextBytes + 1]);
        Assert.Null(await AgentFiles.ReadTextAsync(path));
    }

    [Fact]
    public void QueueMergesAndRestoresFiles_AndOldHistoryStillLoads()
    {
        var detection = new ProviderDetection();
        AgentFileAttachment first = new("a", "a.txt", 1), second = new("b", "b.pdf", 2);
        var a = new QueuedTurn("", "", detection, null, null, [], Files: [first]);
        var b = new QueuedTurn("", "", detection, null, null, [], Files: [second]);
        Assert.True(a.HasContent);
        Assert.Contains("fichier", a.Preview);
        Assert.Equal([first, second], QueuedTurn.Merge([a, b])!.Files);
        Assert.Equal([first, second], QueuedTurn.RestoreFiles([a], [first, second]));
        Assert.Null(Assert.IsType<UserPromptEvent>(JsonSerializer.Deserialize<AgentEvent>("""{"kind":"user","Text":"Avant"}""")).Files);
    }

    [Fact]
    public async Task SessionSendsCopyText_AndBinaryDirectoryWithoutExposingOtherAttachments()
    {
        using var dir = new TempDirectory();
        var store = new AgentAttachmentStore(dir.File("attachments"));
        var source = dir.File("readme.txt");
        await File.WriteAllTextAsync(source, "Contexte exact");
        var text = await AgentFiles.ImportAsync(store, source);
        var binaryPath = dir.File("document.pdf");
        await File.WriteAllBytesAsync(binaryPath, [0x00, 0xff]);
        var binary = await AgentFiles.ImportAsync(store, binaryPath);
        var provider = new RecordingProvider();
        var session = AgentSession.Create(provider, dir.Path, null);
        await session.RunTurnAsync(new() { Features = new HashSet<string> { AgentFeatures.AdditionalDirectories } }, "Analyse", null, null, [], files: [text, binary]);
        var request = Assert.Single(provider.Requests);
        Assert.Contains("Contexte exact", request.Prompt);
        Assert.Contains(binary.Path, request.Prompt);
        Assert.Equal([Path.GetDirectoryName(binary.Path)!], request.AdditionalDirectories);
        Assert.DoesNotContain(store.Directory, request.AdditionalDirectories);
        var user = Assert.Single(session.Record.Events.OfType<UserPromptEvent>());
        Assert.Equal("Analyse", user.Text);
        Assert.Equal([text, binary], user.Files);
        File.Delete(binary.Path);
        await session.RunTurnAsync(new(), "", null, null, [], files: [binary]);
        Assert.Single(provider.Requests);
        Assert.Contains(session.Record.Events.OfType<AgentNoticeEvent>(), e => e.Message.Contains("non transmis"));
        Assert.Contains(session.Record.Events, e => e is AgentErrorEvent { Code: "empty_prompt" });
    }

    [Fact]
    public async Task BinaryWithoutDirectoryFeatureIsExplicitlyRejected_ButTextStillWorks()
    {
        using var dir = new TempDirectory();
        var binary = dir.File("binary.bin");
        await File.WriteAllBytesAsync(binary, [0, 1, 2]);
        var provider = new RecordingProvider();
        var session = AgentSession.Create(provider, dir.Path, null);
        await session.RunTurnAsync(new(), "", null, null, [], files: [new(binary, "binary.bin", 3)]);
        Assert.Empty(provider.Requests);
        Assert.Contains(session.Record.Events.OfType<AgentNoticeEvent>(), e => e.Message.Contains("non transmis"));
        var text = dir.File("hello.txt");
        await File.WriteAllTextAsync(text, "Bonjour");
        session.Enqueue(new("", "", new(), null, null, [], Files: [new(text, "hello.txt", 7)]));
        await session.RunQueueAsync();
        Assert.Contains("Bonjour", Assert.Single(provider.Requests).Prompt);
    }

    private sealed class RecordingProvider : IAgentProvider
    {
        public List<AgentTurnRequest> Requests { get; } = [];
        public string Id => "fake";
        public string DisplayName => "Fournisseur de test";
        public bool IsIntegrated => true;
        public AgentCapabilities Capabilities => AgentCapabilities.None;
        public string InstallHint => "";
        public string UsageNotice => "";
        public Task<ProviderDetection> DetectAsync(CancellationToken ct = default) => Task.FromResult(new ProviderDetection());
        public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) => null;
        public async IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            Requests.Add(request);
            yield return new TurnCompletedEvent(false, "ok", null, 1, 1, [], null);
        }
    }
}
