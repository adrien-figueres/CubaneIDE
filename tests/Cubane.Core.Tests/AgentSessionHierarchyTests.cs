using System.Text.Json;
using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public class AgentSessionHierarchyTests
{
    private static AgentSessionRecord Session(string id, string? parent = null, string folder = "/project") =>
        new() { Id = id, ParentSessionId = parent, WorkingDirectory = folder, ProviderId = "claude-code" };

    [Fact]
    public void Navigation_UsesCreationOrderEvenAfterActivityOrRename()
    {
        var first = Session("first"); first.Created = DateTimeOffset.UtcNow.AddDays(-2);
        var second = Session("second"); second.Created = first.Created.AddHours(1);
        var child = Session("child", "first"); child.Created = second.Created.AddHours(1);
        var last = Session("last"); last.Created = child.Created.AddHours(1);
        AgentSessionRecord[] records = [last, child, second, first];
        Assert.Equal(new[] { "first", "child", "second", "last" }, AgentSessionHierarchy.ForNavigation(records).Select(r => r.Session.Id));
        first.Updated = DateTimeOffset.UtcNow; first.Title = "Titre modifié";
        second.Updated = DateTimeOffset.UtcNow.AddHours(2);
        Assert.Equal(new[] { "first", "child", "second", "last" }, AgentSessionHierarchy.ForNavigation(records.Reverse()).Select(r => r.Session.Id));
    }

    [Fact]
    public void Navigation_ResolvesEqualCreationTimesDeterministically()
    {
        var a = Session("a"); var b = Session("b"); b.Created = a.Created;
        Assert.Equal(new[] { "a", "b" }, AgentSessionHierarchy.ForNavigation([b, a]).Select(r => r.Session.Id));
    }

    [Fact]
    public void Flatten_KeepsSiblingsInActivityOrderAndChildrenUnderParents()
    {
        var rows = AgentSessionHierarchy.Flatten([Session("child-new", "root"), Session("other"),
            Session("grandchild", "child-old"), Session("root"), Session("child-old", "root")]);
        Assert.Equal(new[] { "other", "root", "child-new", "child-old", "grandchild" }, rows.Select(r => r.Session.Id));
        Assert.Equal(new[] { 0, 0, 1, 1, 2 }, rows.Select(r => r.Depth));
    }

    [Fact]
    public void Flatten_PromotesOrphansAndRejectsCrossProjectParentsWithoutChangingHistory()
    {
        var orphan = Session("orphan", "deleted");
        var crossProject = Session("cross", "root", "/other");
        var rows = AgentSessionHierarchy.Flatten([orphan, crossProject, Session("root")]);
        Assert.All(rows, row => { Assert.Null(row.ParentId); Assert.Equal(0, row.Depth); });
        Assert.Equal("deleted", orphan.ParentSessionId);
        Assert.Equal("root", crossProject.ParentSessionId);
    }

    [Fact]
    public void Flatten_BreaksCyclesAndKeepsEverySessionExactlyOnce()
    {
        var rows = AgentSessionHierarchy.Flatten([Session("a", "b"), Session("b", "a"), Session("c", "b"), Session("self", "self")]);
        Assert.Equal(4, rows.Count);
        Assert.Equal(4, rows.Select(r => r.Session.Id).Distinct().Count());
        var seen = new HashSet<string>();
        foreach (var row in rows)
        {
            if (row.ParentId is not null) Assert.Contains(row.ParentId, seen);
            seen.Add(row.Session.Id);
        }
    }

    [Fact]
    public void Flatten_HandlesDeepTreesWithoutRecursiveTraversal()
    {
        var records = Enumerable.Range(0, 4000).Select(i => Session(i.ToString(), i == 0 ? null : (i - 1).ToString()));
        var rows = AgentSessionHierarchy.Flatten(records);
        Assert.Equal(4000, rows.Count);
        Assert.Equal(3999, rows[^1].Depth);
    }

    [Fact]
    public void CreateChild_DoesNotCopyTranscriptOrCliResumeId()
    {
        var parent = Session("parent");
        parent.ProviderSessionId = "remote-session";
        parent.Events.Add(new UserPromptEvent("Message du parent"));
        var child = AgentSessionHierarchy.CreateChild(parent);
        Assert.Equal(parent.Id, child.ParentSessionId);
        Assert.Equal(parent.ProviderId, child.ProviderId);
        Assert.Equal(parent.WorkingDirectory, child.WorkingDirectory);
        Assert.NotEqual(parent.Id, child.Id);
        Assert.Null(child.ProviderSessionId);
        Assert.Empty(child.Events);
    }

    [Fact]
    public void ParentLink_RoundTripsAndOlderHistoryRemainsReadable()
    {
        var child = Session("child", "parent");
        var restored = JsonSerializer.Deserialize<AgentSessionRecord>(JsonSerializer.Serialize(child))!;
        Assert.Equal("parent", restored.ParentSessionId);
        Assert.Null(JsonSerializer.Deserialize<AgentSessionRecord>("{\"Id\":\"legacy\"}")!.ParentSessionId);
    }

    [Fact]
    public async Task ReloadAndDeleteParent_KeepChildHistoryAccessible()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var parent = Session("parent");
        var child = AgentSessionHierarchy.CreateChild(parent);
        await store.SaveAsync(parent);
        await store.SaveAsync(child);
        var reloaded = new AgentHistoryStore(dir.Path);
        Assert.Equal(parent.Id, reloaded.Load(child.Id)!.ParentSessionId);
        Assert.Equal(1, AgentSessionHierarchy.Flatten(reloaded.List("/project")).Single(s => s.Session.Id == child.Id).Depth);
        reloaded.Delete(parent.Id);
        var remaining = Assert.Single(AgentSessionHierarchy.Flatten(reloaded.List("/project")));
        Assert.Equal(child.Id, remaining.Session.Id);
        Assert.Null(remaining.ParentId);
        Assert.NotNull(reloaded.Load(child.Id));
    }
}
