using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public class ConversationSectionsTests
{
    private static AgentSessionRecord Rec(string id, string? parent = null) =>
        new() { Id = id, ParentSessionId = parent, WorkingDirectory = "/projet", ProviderId = "claude-code" };

    [Fact]
    public async Task CreateAssignAndGroup_ChildrenFollowTheirRoot()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("sections.json"));
        var key = ConversationSectionStore.KeyFor("/projet", standalone: false);
        var bugs = store.Create(key, "  Bugs   urgents ");
        var ideas = store.Create(key, "Idées");
        store.Assign(key, "a", bugs.Id);
        await store.SaveAsync();

        var reloaded = new ConversationSectionStore(store.Path);
        var rows = AgentSessionHierarchy.Flatten([Rec("a"), Rec("b"), Rec("a1", "a"), Rec("c")]);
        var groups = reloaded.Group(key, rows);

        Assert.Equal("Bugs urgents", reloaded.SectionsOf(key)[0].Name);
        Assert.Equal(3, groups.Count);
        Assert.Null(groups[0].Section);
        Assert.Equal(["b", "c"], groups[0].Entries.Select(e => e.Session.Id));
        Assert.Equal(["a", "a1"], groups[1].Entries.Select(e => e.Session.Id));
        Assert.Equal(ideas.Id, groups[2].Section!.Id);
        Assert.Empty(groups[2].Entries); // section vide conservée
    }

    [Fact]
    public void Names_AreValidated()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var section = store.Create("/p", "Tests");
        Assert.NotNull(store.ValidateName("/p", "   "));
        Assert.NotNull(store.ValidateName("/p", "tests"));
        Assert.Null(store.ValidateName("/p", "tests", exceptId: section.Id));
        Assert.NotNull(store.ValidateName("/p", new string('x', ConversationSectionStore.MaxNameLength + 1)));
        Assert.Null(store.ValidateName("/autre", "Tests"));
        Assert.Throws<ArgumentException>(() => store.Create("/p", "TESTS"));
    }

    [Fact]
    public void DeleteSection_LeavesConversationsWithoutSection()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var s = store.Create("/p", "A");
        store.Assign("/p", "x", s.Id);
        store.Assign("/p", "y", s.Id);

        Assert.Equal(2, store.Delete("/p", s.Id));
        Assert.Null(store.SectionOf("/p", "x"));
        Assert.Empty(store.SectionsOf("/p"));
        Assert.Throws<ArgumentException>(() => store.Assign("/p", "x", s.Id));
    }

    [Fact]
    public void MoveRenameCollapseAndUnassign()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var a = store.Create("/p", "A");
        var b = store.Create("/p", "B");

        Assert.False(store.Move("/p", a.Id, -1));
        Assert.True(store.Move("/p", a.Id, +1));
        Assert.Equal(["B", "A"], store.SectionsOf("/p").Select(s => s.Name));
        Assert.True(store.Rename("/p", b.Id, "Bêta"));
        Assert.True(store.SetCollapsed("/p", b.Id, true));
        Assert.False(store.SetCollapsed("/p", b.Id, true));

        store.Assign("/p", "x", a.Id);
        store.Assign("/p", "x", null);
        Assert.Null(store.SectionOf("/p", "x"));
    }

    [Fact]
    public void ProjectKeys_IgnoreTrailingSeparator_AndStandaloneIsSeparate()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var folder = Path.Combine(temp.Path, "projet");
        store.Create(ConversationSectionStore.KeyFor(folder + Path.DirectorySeparatorChar, false), "A");

        Assert.Single(store.SectionsOf(ConversationSectionStore.KeyFor(folder, false)));
        Assert.Empty(store.SectionsOf(ConversationSectionStore.KeyFor(null, true)));
        Assert.Equal(ConversationSectionStore.StandaloneKey, ConversationSectionStore.KeyFor(folder, standalone: true));
        Assert.True(store.ForgetProject(ConversationSectionStore.KeyFor(folder, false)));
        Assert.Empty(store.SectionsOf(ConversationSectionStore.KeyFor(folder, false)));
    }

    [Fact]
    public void Prune_RemovesDeletedConversations()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var s = store.Create("/p", "A");
        store.Assign("/p", "garde", s.Id);
        store.Assign("/p", "partie", s.Id);

        Assert.True(store.Prune("/p", ["garde"]));
        Assert.False(store.Prune("/p", ["garde"]));
        Assert.NotNull(store.SectionOf("/p", "garde"));
        Assert.Null(store.SectionOf("/p", "partie"));
    }

    [Fact]
    public async Task CorruptFile_GivesEmptyOrganisationWithoutDeletingIt()
    {
        using var temp = new TempDirectory();
        var path = temp.File("sections.json");
        await File.WriteAllTextAsync(path, "{ illisible");

        var store = new ConversationSectionStore(path);

        Assert.Empty(store.SectionsOf("/p"));
        Assert.True(File.Exists(path));
    }
}
