using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;
using Cubane.Core.Agents.Codex;

namespace Cubane.Core.Tests;

/// <summary>Images jointes aux messages (ADR 0017).</summary>
public class AgentImagesTests
{
    // PNG 1×1 valide.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static string WriteImage(TempDirectory dir, string name, byte[]? content = null)
    {
        var path = dir.File(name);
        File.WriteAllBytes(path, content ?? Png);
        return path;
    }

    // ───────────── Formats et limites ─────────────

    [Theory]
    [InlineData("a.png", "image/png")]
    [InlineData("a.JPG", "image/jpeg")]
    [InlineData("a.jpeg", "image/jpeg")]
    [InlineData("a.gif", "image/gif")]
    [InlineData("a.webp", "image/webp")]
    [InlineData("a.bmp", null)]
    [InlineData("a.txt", null)]
    public void MediaType_ByExtension(string path, string? expected) => Assert.Equal(expected, AgentImages.MediaType(path));

    [Fact]
    public void Validate_AcceptsSmallSupportedImage_RejectsOthers()
    {
        using var dir = new TempDirectory();
        Assert.Null(AgentImages.Validate(WriteImage(dir, "ok.png")));
        Assert.Contains("format", AgentImages.Validate(WriteImage(dir, "a.bmp"))!);
        Assert.Contains("introuvable", AgentImages.Validate(dir.File("absente.png"))!);
        Assert.Contains("vide", AgentImages.Validate(WriteImage(dir, "vide.png", []))!);
        Assert.Contains("trop lourde", AgentImages.Validate(WriteImage(dir, "lourde.png", new byte[AgentImages.MaxBytes + 1]))!);
    }

    // ───────────── Dossier des copies ─────────────

    [Fact]
    public async Task Store_CopiesImage_AndDeletesOnlyItsOwnFiles()
    {
        using var dir = new TempDirectory();
        var store = new AgentAttachmentStore(dir.File("attachments"));
        var original = WriteImage(dir, "capture.png");

        var copy = await store.ImportAsync(original);

        Assert.True(store.Owns(copy));
        Assert.False(store.Owns(original));
        Assert.Equal(Png, File.ReadAllBytes(copy));
        store.Delete([copy, original]);
        Assert.False(File.Exists(copy));
        Assert.True(File.Exists(original)); // fichier de l'utilisateur jamais supprimé
    }

    [Fact]
    public async Task Store_RefusesUnsupportedImage()
    {
        using var dir = new TempDirectory();
        var store = new AgentAttachmentStore(dir.File("attachments"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ImportAsync(WriteImage(dir, "a.bmp")));
    }

    [Fact]
    public async Task HistoryDelete_RemovesConversationImages_ButNotUserFiles()
    {
        using var dir = new TempDirectory();
        var history = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(dir.Path));
        Assert.Equal(AgentAttachmentStore.DefaultDirectory(dir.Path), history.Attachments.Directory);
        var copy = await history.Attachments.SaveAsync(Png, ".png");
        var userFile = WriteImage(dir, "utilisateur.png");
        var record = new AgentSessionRecord { ProviderId = "fake", WorkingDirectory = dir.Path };
        record.Events.Add(new UserPromptEvent("Regarde") { Images = [copy, userFile] });
        await history.SaveAsync(record);

        var reloaded = history.Load(record.Id)!;
        Assert.Equal([copy, userFile], reloaded.Events.OfType<UserPromptEvent>().Single().Images);

        history.Delete(record.Id);
        Assert.False(File.Exists(copy));
        Assert.True(File.Exists(userFile));
    }

    [Fact]
    public void OldHistoryPrompt_HasNoImages()
    {
        var e = JsonSerializer.Deserialize<AgentEvent>("""{"kind":"user","Text":"Bonjour"}""");
        Assert.Null(Assert.IsType<UserPromptEvent>(e).Images);
    }

    // ───────────── File d'attente ─────────────

    private static readonly ProviderDetection AnyDetection = new() { Installed = true };

    [Fact]
    public void QueuedTurn_ImageOnly_HasContent_AndMergeKeepsAllImages()
    {
        var first = new QueuedTurn("Texte", "Texte", AnyDetection, null, null, [], Images: ["a.png"]);
        var imageOnly = new QueuedTurn("", "", AnyDetection, null, null, [], Images: ["b.png"]);
        Assert.True(imageOnly.HasContent);
        Assert.False(new QueuedTurn("", " ", AnyDetection, null, null, []).HasContent);
        Assert.StartsWith("[1 image]", imageOnly.Preview);

        var merged = QueuedTurn.Merge([first, imageOnly])!;
        Assert.Equal("Texte", merged.Prompt);
        Assert.Equal(["a.png", "b.png"], merged.ImageList);
        Assert.Equal(["a.png", "b.png", "c.png"], QueuedTurn.RestoreImages([first, imageOnly], ["c.png"]));
    }

    // ───────────── Claude Code ─────────────

    private static readonly ProviderDetection ClaudeWithImages = new()
    {
        Installed = true,
        ExecutablePath = "claude",
        Features = new HashSet<string> { ClaudeCodeProvider.FeatureStreamJsonInput, AgentFeatures.Images },
    };

    [Fact]
    public void Claude_WithoutImages_KeepsPlainTextInput()
    {
        var request = new AgentTurnRequest { WorkingDirectory = "/tmp", Prompt = "Bonjour" };
        Assert.DoesNotContain("--input-format", ClaudeCodeProvider.BuildArguments(request, ClaudeWithImages));
    }

    [Fact]
    public void Claude_WithImages_SendsStreamJsonUserMessage()
    {
        using var dir = new TempDirectory();
        var image = WriteImage(dir, "capture.png");
        var request = new AgentTurnRequest { WorkingDirectory = dir.Path, Prompt = "Que vois-tu ?", Images = [image] };

        var args = ClaudeCodeProvider.BuildArguments(request, ClaudeWithImages);
        var index = args.IndexOf("--input-format");
        Assert.True(index > 0);
        Assert.Equal("stream-json", args[index + 1]);

        var input = ClaudeCodeProvider.BuildStreamJsonInput(request);
        Assert.EndsWith("\n", input);
        Assert.Single(input.TrimEnd('\n').Split('\n')); // une seule ligne JSON
        using var json = JsonDocument.Parse(input);
        var root = json.RootElement;
        Assert.Equal("user", root.GetProperty("type").GetString());
        var content = root.GetProperty("message").GetProperty("content");
        Assert.Equal(2, content.GetArrayLength());
        Assert.Equal("image", content[0].GetProperty("type").GetString());
        var source = content[0].GetProperty("source");
        Assert.Equal("base64", source.GetProperty("type").GetString());
        Assert.Equal("image/png", source.GetProperty("media_type").GetString());
        Assert.Equal(Png, Convert.FromBase64String(source.GetProperty("data").GetString()!));
        Assert.Equal("text", content[1].GetProperty("type").GetString());
        Assert.Equal("Que vois-tu ?", content[1].GetProperty("text").GetString());
    }

    [Fact]
    public void Claude_ImageOnly_HasNoTextBlock_AndOldVersionKeepsTextInput()
    {
        using var dir = new TempDirectory();
        var request = new AgentTurnRequest { WorkingDirectory = dir.Path, Prompt = "", Images = [WriteImage(dir, "a.png")] };
        using var json = JsonDocument.Parse(ClaudeCodeProvider.BuildStreamJsonInput(request));
        Assert.Equal(1, json.RootElement.GetProperty("message").GetProperty("content").GetArrayLength());

        var oldVersion = new ProviderDetection { Installed = true, ExecutablePath = "claude" };
        Assert.DoesNotContain("--input-format", ClaudeCodeProvider.BuildArguments(request, oldVersion));
    }

    [Fact]
    public void Claude_MissingImage_Throws()
    {
        var request = new AgentTurnRequest { WorkingDirectory = "/tmp", Prompt = "x", Images = ["/nulle/part/absente.png"] };
        Assert.Throws<InvalidOperationException>(() => ClaudeCodeProvider.BuildStreamJsonInput(request));
    }

    // ───────────── Codex ─────────────

    [Fact]
    public void Codex_Images_UseEqualsFormBeforeStdinMarker_AlsoOnResume()
    {
        var detection = new ProviderDetection
        {
            Installed = true,
            ExecutablePath = "codex",
            Features = new HashSet<string> { CodexProvider.FeatureResume, AgentFeatures.Images },
        };
        var request = new AgentTurnRequest { WorkingDirectory = "/tmp", Prompt = "", Images = ["/img/a.png", "/img/b.png"] };

        Assert.Equal(["exec", "--sandbox", "read-only", "--json", "--skip-git-repo-check", "--image=/img/a.png", "--image=/img/b.png", "-"],
            CodexProvider.BuildArguments(request, detection));

        var resumed = CodexProvider.BuildArguments(request with { ResumeSessionId = "0199a213-81c0-7800-8aa1-bbab2a035a53" }, detection);
        Assert.Equal(["exec", "--sandbox", "read-only", "resume", "--json", "--skip-git-repo-check", "--image=/img/a.png", "--image=/img/b.png",
            "0199a213-81c0-7800-8aa1-bbab2a035a53", "-"], resumed);

        Assert.Equal("Voici les images jointes.", CodexProvider.PromptText(request));
        Assert.Equal("Bonjour", CodexProvider.PromptText(request with { Prompt = "Bonjour" }));
    }

    [Fact]
    public void Codex_WithoutImageFeature_AddsNoImageOption()
    {
        var detection = new ProviderDetection { Installed = true, ExecutablePath = "codex" };
        var request = new AgentTurnRequest { WorkingDirectory = "/tmp", Prompt = "x", Images = ["/img/a.png"] };
        Assert.DoesNotContain(CodexProvider.BuildArguments(request, detection), a => a.StartsWith("--image", StringComparison.Ordinal));
    }

    // ───────────── Session ─────────────

    private sealed class RecordingProvider : IAgentProvider
    {
        public List<AgentTurnRequest> Requests { get; } = [];
        public string Id => "fake";
        public string DisplayName => "Fake";
        public bool IsIntegrated => true;
        public AgentCapabilities Capabilities => AgentCapabilities.None;
        public string InstallHint => string.Empty;
        public string UsageNotice => string.Empty;
        public Task<ProviderDetection> DetectAsync(CancellationToken ct = default) => Task.FromResult(new ProviderDetection { Installed = true });
        public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) => null;

        public async IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.Yield();
            Requests.Add(request);
            yield return new TurnCompletedEvent(false, "ok", null, 1, 1, [], null);
        }
    }

    [Fact]
    public async Task Session_ImageOnlyMessage_IsSentAndRecorded()
    {
        using var dir = new TempDirectory();
        var image = WriteImage(dir, "a.png");
        var provider = new RecordingProvider();
        var session = AgentSession.Create(provider, dir.Path, null);
        var detection = new ProviderDetection { Installed = true, Features = new HashSet<string> { AgentFeatures.Images } };

        await session.RunTurnAsync(detection, "", null, null, [], images: [image]);

        Assert.Equal([image], Assert.Single(provider.Requests).Images);
        Assert.Equal([image], session.Record.Events.OfType<UserPromptEvent>().Single().Images);
        Assert.Equal("Image", session.Record.Title);
    }

    [Fact]
    public async Task Session_ProviderWithoutImages_SendsTextOnly_WithNotice()
    {
        using var dir = new TempDirectory();
        var provider = new RecordingProvider();
        var session = AgentSession.Create(provider, dir.Path, null);

        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "Bonjour", null, null, [], images: [WriteImage(dir, "a.png")]);

        Assert.Empty(Assert.Single(provider.Requests).Images);
        Assert.Contains(session.Record.Events.OfType<AgentNoticeEvent>(), n => n.Message.Contains("images", StringComparison.Ordinal)
                                                                               || n.Message.Contains("image", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Session_ImageOnly_AllImagesMissing_DoesNotCallProvider()
    {
        using var dir = new TempDirectory();
        var provider = new RecordingProvider();
        var session = AgentSession.Create(provider, dir.Path, null);
        var detection = new ProviderDetection { Installed = true, Features = new HashSet<string> { AgentFeatures.Images } };

        await session.RunTurnAsync(detection, "", null, null, [], images: [dir.File("absente.png")]);

        Assert.Empty(provider.Requests);
        Assert.Contains(session.Record.Events, e => e is AgentErrorEvent { Code: "empty_prompt" });
        Assert.False(session.IsBusy);
    }
}
