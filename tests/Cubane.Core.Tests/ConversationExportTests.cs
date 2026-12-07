using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Workspace;

namespace Cubane.Core.Tests;

public class ConversationExportTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 30, 10, 0, 0, TimeSpan.FromHours(1));

    private static AgentSessionRecord Sample()
    {
        var r = new AgentSessionRecord { Id = "s1", Title = "Corriger le build", ProviderId = "claude-code", WorkingDirectory = "/projet", Created = T, Updated = T };
        r.Events.Add(new UserPromptEvent("Corrige l'erreur\nde compilation") { Time = T });
        r.Events.Add(new ThinkingEvent("Je regarde le fichier") { Time = T });
        r.Events.Add(new ToolCallEvent("t1", "Bash", "dotnet build", "{}") { Time = T });
        r.Events.Add(new ToolResultEvent("t1", "error CS1002", IsError: true) { Time = T });
        r.Events.Add(new AssistantTextEvent("J'ai corrigé `Program.cs`.\n\n```cs\nvar x = 1;") { Time = T });
        r.Events.Add(new FilesChangedEvent([new FileChange("src/Program.cs", FileChangeKind.Modified), new FileChange("notes.md", FileChangeKind.Created)], false, []) { Time = T });
        r.Events.Add(new TurnCompletedEvent(false, "ok", 0.12, 5000, 3, [], null) { Usage = new TokenUsage(100, 400, 5000), Time = T });
        return r;
    }

    [Fact]
    public void Markdown_FullReport_ContainsWhatWasDone()
    {
        var md = ConversationExport.ToMarkdown("Rapport", [new ExportedConversation(Sample(), SectionName: "Bugs")], ConversationExportOptions.Full,
            _ => "Mon projet", T);

        Assert.StartsWith("# Rapport", md);
        Assert.Contains("## Synthèse", md);
        Assert.Contains("- Tours : 1", md);
        Assert.Contains("Coût estimé (équivalent API) : 0,12 $", md);
        Assert.Contains("Modifié `src/Program.cs`", md);
        Assert.Contains("Créé `notes.md`", md);
        Assert.Contains("## Corriger le build", md);
        Assert.Contains("Section : Bugs", md);
        Assert.Contains("Projet : Mon projet", md);
        Assert.Contains("> Corrige l'erreur\n> de compilation".ReplaceLineEndings(), md);
        Assert.Contains("**Bash** `dotnet build`", md);
        Assert.Contains("✗ échec de Bash", md);
        Assert.Contains("**Réponse de Claude Code**", md);
        // Bloc de code laissé ouvert par l'agent : refermé pour ne pas avaler la suite.
        Assert.Contains("var x = 1;" + Environment.NewLine + "```", md);
        Assert.DoesNotContain("Je regarde le fichier", md); // réflexion non incluse par défaut
    }

    [Fact]
    public void Markdown_ResponsesOnly_OmitsActions()
    {
        var md = ConversationExport.ToMarkdown("R", [new ExportedConversation(Sample())], ConversationExportOptions.ResponsesOnly, now: T);

        Assert.Contains("Corrige l'erreur", md);
        Assert.Contains("J'ai corrigé", md);
        Assert.DoesNotContain("dotnet build", md);
        Assert.DoesNotContain("Tour terminé", md);
    }

    [Fact]
    public void Markdown_ChildConversationIsNested()
    {
        var child = new AgentSessionRecord { Id = "c", Title = "Enfant", ParentSessionId = "s1", ProviderId = "codex", WorkingDirectory = "/projet" };
        var md = ConversationExport.ToMarkdown("R", [new(Sample()), new(child, Depth: 1)], ConversationExportOptions.Full, now: T);

        Assert.Contains("### ↳ Enfant", md);
        Assert.Contains("Aucun échange dans cette conversation", md);
        Assert.Contains("- Conversations : 2", md);
    }

    [Fact]
    public void Json_IsStructuredAndRedacted()
    {
        var r = Sample();
        r.Events.Add(new AssistantTextEvent("clé : sk-ant-api03-abcdefghijklmnopqrstuvwxyz0123456789ABCDEFGH"));

        var json = ConversationExport.Export(ConversationExportFormat.Json, "R", [new(r)], ConversationExportOptions.Full, now: T);
        using var doc = JsonDocument.Parse(json);

        var conv = doc.RootElement.GetProperty("conversations")[0];
        Assert.Equal("Corriger le build", conv.GetProperty("title").GetString());
        Assert.Equal(5500, conv.GetProperty("usage").GetProperty("total").GetInt64());
        Assert.DoesNotContain("abcdefghijklmnopqrstuvwxyz0123456789", json);
        Assert.DoesNotContain(conv.GetProperty("events").EnumerateArray(), e => e.GetProperty("kind").GetString() == "thinking");
    }

    [Theory]
    [InlineData("rapport.json", ConversationExportFormat.Json)]
    [InlineData("rapport.JSON", ConversationExportFormat.Json)]
    [InlineData("rapport.md", ConversationExportFormat.Markdown)]
    [InlineData("rapport.txt", ConversationExportFormat.Markdown)]
    public void Format_FollowsExtension(string path, ConversationExportFormat expected) =>
        Assert.Equal(expected, ConversationExport.FormatFor(path));

    [Fact]
    public void SuggestedFileName_IsSafe()
    {
        var name = ConversationExport.SuggestFileName("Fix: a/b\\c?*<>|\"", T);
        Assert.Equal("Fix a b c - 2026-11-30.md", name);
        Assert.Equal("conversation - 2026-11-30.json", ConversationExport.SuggestFileName("  ...  ", T, ".json"));
    }
}
