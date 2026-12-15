using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public sealed class AgentHistoryListingTests
{
    [Fact]
    public async Task SummariesMatchFullHistoryAndRespectUnfinishedRequests()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var record = new AgentSessionRecord
        {
            ProviderId = "codex", IsStandalone = true, Title = "Essai", WorkingDirectory = dir.Path,
            Events =
            [
                new UserPromptEvent("Question"), new AssistantTextEvent(new string('x', 90_000)),
                new TurnCompletedEvent(false, "Fin", 0.25, 1000, 1, [], null)
                    { Usage = new TokenUsage(100, 20, 10, 5), ContextTokens = 130, ContextWindow = 1000 },
                new AgentErrorEvent("Erreur tardive")
            ]
        };
        foreach (var next in new AgentEvent?[] { null, new UserPromptEvent("Suite"), new AssistantTextEvent("Réponse"),
                     new AgentErrorEvent("Erreur"), new AssistantTextEvent("Autre texte"),
                     new TurnCompletedEvent(true, null, null, 2, 1, [], null) })
        {
            if (next is not null) record.Events.Add(next);
            await store.SaveAsync(record, touch: false);
            var summary = Assert.Single(store.ListSummaries());
            var expected = ConversationSummary.From(store.Load(record.Id)!);
            Assert.Equal(expected.Outcome, summary.Outcome);
            Assert.Equal(expected.Usage.Turns, summary.Usage.Turns);
            Assert.Equal(expected.Usage with { Turns = summary.Usage.Turns }, summary.Usage);
            Assert.Same(summary, Assert.Single(store.ListSummaries()));
        }
    }

    [Fact]
    public async Task SummaryCacheDetectsExternalChangesAndDropsMissingOrBrokenFiles()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var record = new AgentSessionRecord { Title = "Avant" };
        await store.SaveAsync(record);
        Assert.Equal("Avant", Assert.Single(store.ListSummaries()).Usage.Title);
        record.Title = "Après modification externe";
        await new AgentHistoryStore(dir.Path).SaveAsync(record, touch: false);
        Assert.Equal(record.Title, Assert.Single(store.ListSummaries()).Usage.Title);
        File.WriteAllText(dir.File("illisible.json"), "{");
        store.Delete(record.Id);
        Assert.Empty(store.ListSummaries());
    }

    [Fact]
    public void List_ReadsHeadersWithoutDeserializingEventPayloads()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(Path.Combine(dir.Path, "future.json"),
            """{"Id":"future","Title":"Historique futur","WorkingDirectory":"/project","Events":[{"$type":"unknown-future-event","Text":"ignored"}]}""");
        var store = new AgentHistoryStore(dir.Path);
        var header = Assert.Single(store.List("/project"));
        Assert.Equal("Historique futur", header.Title);
        Assert.Empty(header.Events);
        Assert.Null(store.Load(header.Id));
    }

    [Fact]
    public async Task CachedHeaders_AreIsolatedFromCallersAndFullLoads()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var record = new AgentSessionRecord { AdditionalDirectories = ["/extra"] };
        record.Events.Add(new UserPromptEvent("Demande conservée"));
        await store.SaveAsync(record);
        var first = Assert.Single(store.List());
        first.Title = "Modifié par un appelant";
        first.AdditionalDirectories!.Clear();
        first.Events.Add(new UserPromptEvent("Faux événement"));
        var next = Assert.Single(store.List());
        Assert.Equal(record.Title, next.Title);
        Assert.Equal("/extra", Assert.Single(next.ExtraDirectories));
        Assert.Empty(next.Events);
        Assert.Equal("Demande conservée", Assert.IsType<UserPromptEvent>(Assert.Single(store.Load(record.Id)!.Events)).Text);
    }

    [Fact]
    public async Task CachedHeaders_TrackSaveExternalWriteAndDeletion()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var record = new AgentSessionRecord { Title = "Avant" };
        await store.SaveAsync(record);
        var originalUpdated = Assert.Single(store.List()).Updated;
        record.Title = "Après";
        await store.SaveAsync(record, touch: false);
        var saved = Assert.Single(store.List());
        Assert.Equal("Après", saved.Title);
        Assert.Equal(originalUpdated, saved.Updated);
        var path = Path.Combine(dir.Path, record.Id + ".json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        json["Title"] = "Titre externe plus long";
        File.WriteAllText(path, json.ToJsonString());
        Assert.Equal("Titre externe plus long", Assert.Single(store.List()).Title);
        store.Delete(record.Id);
        Assert.Empty(store.List());
    }

    [Fact]
    public async Task List_FiltersAndSortsWithoutLosingParentOrStandaloneMetadata()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var parent = new AgentSessionRecord { WorkingDirectory = "/project", Updated = DateTimeOffset.UtcNow.AddDays(-1) };
        var child = new AgentSessionRecord { WorkingDirectory = "/project", ParentSessionId = parent.Id, Updated = DateTimeOffset.UtcNow };
        var standalone = new AgentSessionRecord { WorkingDirectory = "/project", IsStandalone = true };
        foreach (var record in new[] { parent, child, standalone }) await store.SaveAsync(record, touch: false);
        Assert.Equal(new[] { child.Id, parent.Id }, store.List("/project").Select(r => r.Id));
        Assert.Equal(parent.Id, store.List("/project")[0].ParentSessionId);
        Assert.Equal(standalone.Id, Assert.Single(store.ListStandalone()).Id);
        File.WriteAllText(Path.Combine(dir.Path, "broken.json"), "{broken");
        Assert.Equal(3, store.List().Count);
    }
}
