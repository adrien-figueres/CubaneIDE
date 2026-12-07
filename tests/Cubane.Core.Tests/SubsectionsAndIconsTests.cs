using Cubane.Core.Agents;
using Cubane.Core.Appearance;
using Cubane.Core.Projects;
using Cubane.Core.Settings;

namespace Cubane.Core.Tests;

public class SubsectionsAndIconsTests
{
    private static AgentSessionRecord Rec(string id, string? parent = null) =>
        new() { Id = id, ParentSessionId = parent, WorkingDirectory = "/p", ProviderId = "claude-code" };

    [Fact]
    public async Task Subsections_AreGroupedInTreeOrder_AndSurviveReload()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var front = store.Create("/p", "Front");
        var back = store.Create("/p", "Back");
        var bugs = store.Create("/p", "Bugs", front.Id);
        store.Assign("/p", "a", bugs.Id);
        store.Assign("/p", "b", front.Id);
        await store.SaveAsync();

        var reloaded = new ConversationSectionStore(store.Path);
        var groups = reloaded.Group("/p", AgentSessionHierarchy.Flatten([Rec("a"), Rec("b"), Rec("a1", "a")]));

        Assert.Equal([null, "Front", "Bugs", "Back"], groups.Select(g => g.Section?.Name));
        Assert.Equal([0, 0, 1, 0], groups.Select(g => g.Depth));
        Assert.Equal(["a", "a1"], groups[2].Entries.Select(e => e.Session.Id));
        Assert.Equal("Front › Bugs", reloaded.PathOf("/p", bugs.Id));
        Assert.Equal(front.Id, reloaded.ParentOf("/p", bugs.Id));
        Assert.Equal([front.Id, bugs.Id], reloaded.SubtreeIds("/p", front.Id));
        Assert.Equal(back.Id, groups[3].Section!.Id);
    }

    [Fact]
    public void Names_AreUniqueAmongSiblingsOnly()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var front = store.Create("/p", "Front");
        var back = store.Create("/p", "Back");
        var tests = store.Create("/p", "Tests", front.Id);

        Assert.Null(store.ValidateName("/p", "tests", parentId: back.Id));
        Assert.NotNull(store.ValidateName("/p", "TESTS", parentId: front.Id));
        Assert.Null(store.ValidateName("/p", "Tests")); // premier niveau : pas de « Tests »
        store.Create("/p", "Tests", back.Id);
        Assert.Null(store.ValidateName("/p", "Tests", exceptId: tests.Id));
        Assert.NotNull(store.ValidateName("/p", "Front", exceptId: back.Id));
    }

    [Fact]
    public void Depth_IsLimited()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var level0 = store.Create("/p", "A");
        var level1 = store.Create("/p", "B", level0.Id);
        var level2 = store.Create("/p", "C", level1.Id);

        Assert.Equal(ConversationSectionStore.MaxDepth - 1, store.DepthOf("/p", level2.Id));
        Assert.False(store.CanHaveSubsections("/p", level2.Id));
        Assert.True(store.CanHaveSubsections("/p", level1.Id));
        Assert.Throws<InvalidOperationException>(() => store.Create("/p", "D", level2.Id));
        Assert.Throws<ArgumentException>(() => store.Create("/p", "D", "inconnue"));
    }

    [Fact]
    public void Delete_MovesSubsectionsAndConversationsUpOneLevel()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var front = store.Create("/p", "Front");
        var ui = store.Create("/p", "UI", front.Id);
        var buttons = store.Create("/p", "Boutons", ui.Id);
        store.Assign("/p", "x", ui.Id);

        Assert.Equal(1, store.Delete("/p", ui.Id));
        Assert.Equal(front.Id, store.SectionOf("/p", "x")!.Id);
        Assert.Equal(front.Id, store.ParentOf("/p", buttons.Id));
        Assert.Equal(1, store.DepthOf("/p", buttons.Id));

        Assert.Equal(1, store.Delete("/p", front.Id));
        Assert.Null(store.SectionOf("/p", "x"));
        Assert.Equal(0, store.DepthOf("/p", buttons.Id));
    }

    [Fact]
    public void Move_SwapsOnlyWithSiblings()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var a = store.Create("/p", "A");
        var a1 = store.Create("/p", "A1", a.Id);
        var b = store.Create("/p", "B");
        var a2 = store.Create("/p", "A2", a.Id);

        Assert.False(store.CanMove("/p", a1.Id, -1));
        Assert.True(store.Move("/p", a2.Id, -1));
        Assert.Equal(["A", "A2", "A1", "B"], store.Tree("/p").Select(n => n.Section.Name));
        Assert.True(store.Move("/p", b.Id, -1));
        Assert.Equal(["B", "A", "A2", "A1"], store.Tree("/p").Select(n => n.Section.Name));
        Assert.False(store.Move("/p", b.Id, -1));
    }

    [Fact]
    public void SetParent_RejectsCyclesDepthAndDuplicates()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var a = store.Create("/p", "A");
        var b = store.Create("/p", "B", a.Id);
        var c = store.Create("/p", "C");
        var d = store.Create("/p", "D", c.Id);
        store.Create("/p", "B", c.Id);

        Assert.NotNull(store.ValidateParent("/p", a.Id, b.Id)); // dans sa propre sous-section
        Assert.NotNull(store.ValidateParent("/p", a.Id, a.Id));
        Assert.NotNull(store.ValidateParent("/p", c.Id, b.Id)); // trop profond (C › D sous A › B)
        Assert.NotNull(store.ValidateParent("/p", b.Id, c.Id)); // « B » existe déjà dans C
        Assert.NotNull(store.ValidateParent("/p", b.Id, a.Id)); // déjà là

        store.SetParent("/p", d.Id, a.Id);
        Assert.Equal(a.Id, store.ParentOf("/p", d.Id));
        store.SetParent("/p", d.Id, null);
        Assert.Equal(0, store.DepthOf("/p", d.Id));
        Assert.Throws<ArgumentException>(() => store.SetParent("/p", a.Id, b.Id));
    }

    [Fact]
    public void Tree_ToleratesMissingParentsAndCycles()
    {
        using var temp = new TempDirectory();
        var path = temp.File("s.json");
        File.WriteAllText(path, """
            { "SchemaVersion": 1, "Projects": { "/p": { "Sections": [
              { "Id": "x", "Name": "X", "ParentId": "y" },
              { "Id": "y", "Name": "Y", "ParentId": "x" },
              { "Id": "z", "Name": "Z", "ParentId": "disparue" }
            ], "Assignments": {} } } }
            """);
        var store = new ConversationSectionStore(path);

        var tree = store.Tree("/p");
        Assert.Equal(3, tree.Count);
        Assert.Contains(tree, n => n.Section.Id == "z" && n.Depth == 0 && n.ParentId is null);
        Assert.Equal(3, store.Group("/p", []).Count - 1);
    }

    [Fact]
    public void SectionIcon_IsValidatedAndStored()
    {
        using var temp = new TempDirectory();
        var store = new ConversationSectionStore(temp.File("s.json"));
        var s = store.Create("/p", "A");

        Assert.True(store.SetIcon("/p", s.Id, " 🚀 "));
        Assert.Equal("🚀", store.SectionsOf("/p")[0].Icon);
        Assert.False(store.SetIcon("/p", s.Id, "🚀"));
        Assert.True(store.SetIcon("/p", s.Id, ItemIcons.GlyphValue("bug")));
        Assert.Throws<ArgumentException>(() => store.SetIcon("/p", s.Id, "glyph:inconnue"));
        Assert.Throws<ArgumentException>(() => store.SetIcon("/p", s.Id, "trop long"));
        Assert.True(store.SetIcon("/p", s.Id, ""));
        Assert.Null(store.SectionsOf("/p")[0].Icon);
    }

    [Fact]
    public void ItemIcons_DistinguishGlyphsAndEmojis()
    {
        Assert.Equal(ItemIcons.Glyphs.Count, ItemIcons.Glyphs.Select(g => g.Id).Distinct().Count());
        Assert.All(ItemIcons.SuggestedEmojis, e => Assert.Null(ItemIcons.Validate(e)));
        Assert.Equal("bug", ItemIcons.FindGlyph("glyph:bug")!.Id);
        Assert.Null(ItemIcons.EmojiOf("glyph:bug"));
        Assert.Equal("👨‍👩‍👧", ItemIcons.EmojiOf("👨‍👩‍👧"));
        Assert.Null(ItemIcons.Validate("👨‍👩‍👧"));
        Assert.Null(ItemIcons.Validate(null));
        Assert.NotNull(ItemIcons.Validate("abc"));
    }

    [Fact]
    public void ProjectIcon_IsStoredByFolderAndForgotten()
    {
        var settings = new AppSettings();
        var folder = Path.Combine(Path.GetTempPath(), "cubane-projet-icone");

        Assert.Null(ProjectEntries.Icon(settings, folder));
        Assert.True(ProjectEntries.SetIcon(settings, folder + Path.DirectorySeparatorChar, "🎨"));
        Assert.Equal("🎨", ProjectEntries.Icon(settings, folder));
        Assert.False(ProjectEntries.SetIcon(settings, folder, "🎨"));
        Assert.Throws<ArgumentException>(() => ProjectEntries.SetIcon(settings, folder, "glyph:nope"));
        Assert.True(ProjectEntries.SetIcon(settings, folder, null));
        Assert.Empty(settings.ProjectIcons);

        ProjectEntries.SetIcon(settings, folder, ItemIcons.GlyphValue("rocket"));
        ProjectEntries.Forget(settings, folder);
        Assert.Empty(settings.ProjectIcons);
    }
}
