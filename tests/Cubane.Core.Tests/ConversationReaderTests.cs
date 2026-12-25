using System.Text.Json;
using Cubane.Core.Agents;

namespace Cubane.Core.Tests;

public sealed class ConversationReaderTests
{
    [Fact]
    public async Task ReusesCubaneSectionsAndParentageWithinTheSelectedProfile()
    {
        var root = Path.Combine(Path.GetTempPath(), "cubane-remote-" + Guid.NewGuid().ToString("N"));
        var profile = Path.Combine(root, "first");
        var other = Path.Combine(root, "other");
        Directory.CreateDirectory(profile);
        Directory.CreateDirectory(other);
        try
        {
            var history = new AgentHistoryStore(AgentHistoryStore.DefaultDirectory(profile));
            var parent = new AgentSessionRecord
            {
                Title = "Projet parent", WorkingDirectory = Path.Combine(root, "project"), ProviderId = "codex",
                Events = [new UserPromptEvent("Demande"), new ToolCallEvent("1", "outil", "étape", "{}"), new AssistantTextEvent("Réponse")]
            };
            var child = AgentSessionHierarchy.CreateChild(parent);
            await history.SaveAsync(parent);
            await history.SaveAsync(child);
            var organization = new
            {
                Projects = new Dictionary<string, object>
                {
                    [parent.WorkingDirectory] = new
                    {
                        Sections = new[]
                        {
                            new ConversationSection { Id = "section", Name = "Section" },
                            new ConversationSection { Id = "sub", Name = "Sous-section", ParentId = "section" }
                        },
                        Assignments = new Dictionary<string, string> { [parent.Id] = "sub" }
                    }
                }
            };
            await File.WriteAllTextAsync(ConversationSectionStore.DefaultPath(profile), JsonSerializer.Serialize(organization));
            var reader = new ConversationReader(profile);
            var nodes = reader.ReadTree();
            var parentNode = Assert.Single(nodes, node => node.ConversationId == parent.Id);
            var childNode = Assert.Single(nodes, node => node.ConversationId == child.Id);
            var section = Assert.Single(nodes, node => node.Title == "Sous-section");
            Assert.Equal(section.Key, parentNode.Parent);
            Assert.Equal(parentNode.Key, childNode.Parent);
            Assert.Empty(new ConversationReader(other).ReadTree());
            Assert.Null(new ConversationReader(other).ReadConversation(parent.Id, 0, 40));
            Assert.Equal("Réponse", Assert.Single(reader.ReadConversation(parent.Id, 0, 1)!.Messages).Text);
            Assert.Equal("Demande", Assert.Single(reader.ReadConversation(parent.Id, 1, 1)!.Messages).Text);
            Assert.Null(reader.ReadConversation("../settings", 0, 40));
            Assert.Null(reader.Revision("../settings"));
            var revision = reader.Revision(parent.Id);
            Assert.NotNull(revision);
            parent.Events.Add(new AssistantTextEvent("Suite"));
            await history.SaveAsync(parent);
            Assert.NotEqual(revision, reader.Revision(parent.Id));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
