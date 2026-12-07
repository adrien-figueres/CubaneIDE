using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public class AgentSessionOperationsTests
{
    private static AgentSessionRecord Session(string id, string? parent = null, string folder = "/project") =>
        new() { Id = id, ParentSessionId = parent, WorkingDirectory = folder, ProviderId = "claude-code", Title = id };

    [Theory]
    [InlineData("  Revue   du\nmodule  ", "Revue du module")]
    [InlineData("Titre", "Titre")]
    public void NormalizeTitle_KeepsASingleLine(string input, string expected) =>
        Assert.Equal(expected, AgentSessionOperations.NormalizeTitle(input));

    [Fact]
    public void ValidateTitle_RejectsEmptyAndTooLongTitles()
    {
        Assert.NotNull(AgentSessionOperations.ValidateTitle("   \n "));
        Assert.NotNull(AgentSessionOperations.ValidateTitle(new string('a', AgentSessionOperations.MaxTitleLength + 1)));
        Assert.Null(AgentSessionOperations.ValidateTitle(new string('a', AgentSessionOperations.MaxTitleLength)));
    }

    [Fact]
    public async Task Rename_PersistsTitleKeepsEventsAndActivityDate()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var record = Session("a");
        record.Events.Add(new UserPromptEvent("Bonjour"));
        await store.SaveAsync(record);
        var updated = store.Load("a")!.Updated;

        var renamed = await AgentSessionOperations.RenameAsync(store, "a", "  Nouveau titre ");

        Assert.Equal("Nouveau titre", renamed!.Title);
        var reloaded = store.Load("a")!;
        Assert.Equal("Nouveau titre", reloaded.Title);
        Assert.Equal(updated, reloaded.Updated);
        Assert.Single(reloaded.Events);
    }

    [Fact]
    public async Task Rename_UsesTheLoadedRecordAndRejectsInvalidInput()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var live = Session("live");
        await store.SaveAsync(live);
        live.Events.Add(new UserPromptEvent("pas encore enregistré"));

        var renamed = await AgentSessionOperations.RenameAsync(store, "live", "Ouverte", live);

        Assert.Same(live, renamed);
        Assert.Equal("Ouverte", live.Title);
        Assert.Single(store.Load("live")!.Events);
        await Assert.ThrowsAsync<ArgumentException>(() => AgentSessionOperations.RenameAsync(store, "live", " "));
        await Assert.ThrowsAsync<ArgumentException>(() => AgentSessionOperations.RenameAsync(store, "autre", "X", live));
        Assert.Null(await AgentSessionOperations.RenameAsync(store, "absente", "X"));
    }

    [Fact]
    public void Descendants_FollowAllLevelsButIgnoreOtherProjectsAndSiblings()
    {
        var sessions = new[]
        {
            Session("root"), Session("child", "root"), Session("grandchild", "child"), Session("sibling"),
            Session("other-project", "root", "/other"), Session("child2", "root"),
        };
        Assert.Equal(new[] { "child", "grandchild", "child2" },
            AgentSessionHierarchy.Descendants(sessions, "root").Select(s => s.Id));
        Assert.Equal(new[] { "grandchild" }, AgentSessionHierarchy.Descendants(sessions, "child").Select(s => s.Id));
        Assert.Empty(AgentSessionHierarchy.Descendants(sessions, "sibling"));
        Assert.Empty(AgentSessionHierarchy.Descendants(sessions, "missing"));
    }

    [Fact]
    public void Descendants_StopAtCycles()
    {
        var sessions = new[] { Session("a", "b"), Session("b", "a") };
        var all = sessions.Select(s => s.Id).ToHashSet();
        foreach (var id in all)
            Assert.DoesNotContain(id, AgentSessionHierarchy.Descendants(sessions, id).Select(s => s.Id));
    }

    [Fact]
    public void PlanDeletion_KeepsOrIncludesChildrenAndBlocksRunningConversations()
    {
        var sessions = new[] { Session("root"), Session("child", "root"), Session("grandchild", "child") };

        var only = AgentSessionOperations.PlanDeletion(sessions, "root", includeDescendants: false);
        Assert.Equal(new[] { "root" }, only.ToDelete);
        Assert.Equal(2, only.Descendants.Count);
        Assert.True(only.CanDelete);

        var tree = AgentSessionOperations.PlanDeletion(sessions, "root", includeDescendants: true, id => id == "grandchild");
        Assert.Equal(new[] { "root", "child", "grandchild" }, tree.ToDelete);
        Assert.Equal("grandchild", Assert.Single(tree.Running).Id);
        Assert.False(tree.CanDelete);

        // Un enfant en cours n'empêche pas de supprimer seulement le parent.
        Assert.True(AgentSessionOperations.PlanDeletion(sessions, "root", false, id => id == "grandchild").CanDelete);
        Assert.False(AgentSessionOperations.PlanDeletion(sessions, "missing", true).CanDelete);
    }

    [Fact]
    public async Task Delete_WithDescendantsRemovesTheSubtreeOnly()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        foreach (var s in new[] { Session("root"), Session("child", "root"), Session("grandchild", "child"), Session("sibling") })
            await store.SaveAsync(s);

        var plan = AgentSessionOperations.PlanDeletion(store.List("/project"), "child", includeDescendants: true);
        var deleted = AgentSessionOperations.Delete(store, plan);

        Assert.Equal(new[] { "child", "grandchild" }, deleted);
        Assert.Equal(new[] { "root", "sibling" }, store.List("/project").Select(s => s.Id).Order());
    }

    [Fact]
    public async Task Delete_WithoutDescendantsPromotesChildren()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        foreach (var s in new[] { Session("root"), Session("child", "root"), Session("grandchild", "child") })
            await store.SaveAsync(s);

        AgentSessionOperations.Delete(store, AgentSessionOperations.PlanDeletion(store.List("/project"), "root", false));

        var rows = AgentSessionHierarchy.Flatten(store.List("/project"));
        Assert.Equal(new[] { "child", "grandchild" }, rows.Select(r => r.Session.Id));
        Assert.Equal(new[] { 0, 1 }, rows.Select(r => r.Depth));
    }

    [Fact]
    public void Delete_RefusesABlockedPlan()
    {
        using var dir = new TempDirectory();
        var store = new AgentHistoryStore(dir.Path);
        var plan = AgentSessionOperations.PlanDeletion([Session("a")], "a", false, _ => true);
        Assert.Throws<InvalidOperationException>(() => AgentSessionOperations.Delete(store, plan));
    }
}
