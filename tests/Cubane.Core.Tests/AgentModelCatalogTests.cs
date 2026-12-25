using Cubane.Core.Agents;
using Cubane.Core.Agents.ClaudeCode;

namespace Cubane.Core.Tests;

public class AgentModelCatalogTests
{
    private static readonly IReadOnlyList<ModelChoice> Claude = AgentModelCatalog.ClaudeCode;

    [Fact]
    public void ClaudeCode_StartsWithDefault_EndsWithCustom_AndListsAliasesThenVersions()
    {
        Assert.True(Claude[0].IsDefault);
        Assert.Null(Claude[0].Id);
        Assert.True(Claude[^1].IsCustom);
        var ids = Claude.Where(c => c.Id is not null).Select(c => c.Id!).ToList();
        Assert.Equal(["opus", "sonnet", "haiku", "fable"], ids.Take(4));
        Assert.Contains("claude-opus-5-6", ids);
        Assert.Contains("claude-sonnet-5-6", ids);
        Assert.Contains("claude-opus-5-5", ids);
        Assert.Contains("claude-fable-5-2", ids);
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(ids, id => Assert.Null(AgentModelCatalog.Validate(id)));
    }

    [Fact]
    public void For_Provider_DependsOnModelSelectionCapability()
    {
        Assert.Same(AgentModelCatalog.ClaudeCode, AgentModelCatalog.For(new ClaudeCodeProvider()));
        Assert.Empty(AgentModelCatalog.For(DetectedOnlyProvider.Gemini()));
    }

    [Fact]
    public void For_Codex_ListsModelsAnnouncedAtDetection()
    {
        var gpt = new ModelChoice("gpt-6.1-sol", "GPT-6.1-Sol", "x");
        var choices = AgentModelCatalog.For(new Cubane.Core.Agents.Codex.CodexProvider(), new ProviderDetection { Models = [gpt] });
        Assert.True(choices[0].IsDefault);
        Assert.Same(gpt, choices[1]);
        Assert.True(choices[^1].IsCustom);
        Assert.Equal(2, AgentModelCatalog.For(new Cubane.Core.Agents.Codex.CodexProvider()).Count);
        Assert.Equal("GPT-6.1-Sol", AgentModelCatalog.Describe(choices, "gpt-6.1-sol"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("  opus ", "opus")]
    public void Normalize_TrimsAndTurnsBlankIntoDefault(string? input, string? expected) =>
        Assert.Equal(expected, AgentModelCatalog.Normalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("sonnet")]
    [InlineData("claude-sonnet-5-5")]
    [InlineData("sonnet[1m]")]
    [InlineData("us.anthropic.claude-opus-5-5-v1:0")]
    [InlineData("vendor/model@2026")]
    public void Validate_AcceptsUsualIdentifiers(string? model) => Assert.Null(AgentModelCatalog.Validate(model));

    [Theory]
    [InlineData("--dangerously-skip-permissions")]
    [InlineData("opus extra")]
    [InlineData("opus;rm")]
    [InlineData("\"opus\"")]
    public void Validate_RejectsOptionsSpacesAndSpecialCharacters(string model) =>
        Assert.NotNull(AgentModelCatalog.Validate(model));

    [Fact]
    public void Validate_RejectsTooLongIdentifier() =>
        Assert.NotNull(AgentModelCatalog.Validate(new string('a', AgentModelCatalog.MaxLength + 1)));

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", null, false)]
    [InlineData("opus", "opus", false)]
    [InlineData("SONNET", "sonnet", false)]
    [InlineData("claude-opus-5-5", "claude-opus-5-5", false)]
    [InlineData("claude-opus-4-1", null, true)]
    public void Match_FindsAliasDefaultOrCustom(string? stored, string? expectedId, bool expectedCustom)
    {
        var choice = AgentModelCatalog.Match(Claude, stored);
        Assert.Equal(expectedId, choice.Id);
        Assert.Equal(expectedCustom, choice.IsCustom);
    }

    [Fact]
    public async Task ClaudeCode_RunTurn_RefusesInvalidModelWithoutStartingTheCli()
    {
        // Exécutable inexistant : si le processus était lancé, l'erreur serait différente.
        var detection = new ProviderDetection { Installed = true, ExecutablePath = "cubane-cli-inexistante" };
        var request = new AgentTurnRequest { WorkingDirectory = Path.GetTempPath(), Prompt = "x", Model = "--opus" };

        var events = new List<AgentEvent>();
        await foreach (var e in new ClaudeCodeProvider().RunTurnAsync(detection, request))
            events.Add(e);

        var error = Assert.IsType<AgentErrorEvent>(Assert.Single(events));
        Assert.Contains("--opus", error.Message);
    }

    [Theory]
    [InlineData(null, "Par défaut")]
    [InlineData("haiku", "Haiku (dernière version)")]
    [InlineData(" claude-opus-5-5 ", "Opus 5.5")]
    [InlineData("claude-opus-4-1", "claude-opus-4-1")]
    public void Describe_GivesShortLabel(string? stored, string expected) =>
        Assert.Equal(expected, AgentModelCatalog.Describe(Claude, stored));
}
