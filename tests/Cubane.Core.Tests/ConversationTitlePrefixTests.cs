using Cubane.Core.Agents;
using Cubane.Core.Projects;
using Cubane.Core.Settings;

namespace Cubane.Core.Tests;

public class ConversationTitlePrefixTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 1, 14, 5, 0, TimeSpan.Zero);
    private static ConversationPrefixContext Ctx(string? project = "Boutique", string? section = null) =>
        new(project, section, "claude-code", T.ToLocalTime());

    [Fact]
    public void Expand_ReplacesVariables()
    {
        var local = T.ToLocalTime();
        Assert.Equal("[Boutique]", ConversationTitlePrefix.Expand("[{projet}]", Ctx()));
        Assert.Equal($"{local:yyyy-MM-dd} Claude Code", ConversationTitlePrefix.Expand("{date} {agent}", Ctx()));
        Assert.Equal("S49 ·", ConversationTitlePrefix.Expand("{SEMAINE} ·", Ctx()));
        Assert.Equal("Front › Bugs:", ConversationTitlePrefix.Expand("{section}:", Ctx(section: "Front › Bugs")));
    }

    [Fact]
    public void Expand_EmptyVariable_LeavesNoOrphanBracketOrSeparator()
    {
        Assert.Equal(string.Empty, ConversationTitlePrefix.Expand("[{section}]", Ctx()));
        Assert.Equal(string.Empty, ConversationTitlePrefix.Expand("{projet} ·", Ctx(project: null)));
        Assert.Equal("API", ConversationTitlePrefix.Expand("[{section}] API", Ctx()));
    }

    [Fact]
    public void Expand_LongProjectName_IsBounded()
    {
        var expanded = ConversationTitlePrefix.Expand("{projet}", Ctx(project: new string('x', 200)));
        Assert.Equal(ConversationTitlePrefix.MaxExpandedLength, expanded.Length);
        Assert.EndsWith("…", expanded);
    }

    [Theory]
    [InlineData("[{projet}]", null)]
    [InlineData("", null)]
    [InlineData("JIRA-42", null)]
    [InlineData("{inconnue}", "Variable inconnue")]
    [InlineData("{projet", "non refermée")]
    [InlineData("projet}", "sans accolade ouvrante")]
    public void Validate(string template, string? expectedError)
    {
        var error = ConversationTitlePrefix.Validate(template);
        if (expectedError is null)
            Assert.Null(error);
        else
            Assert.Contains(expectedError, error);
    }

    [Fact]
    public void Validate_TooLong()
    {
        Assert.NotNull(ConversationTitlePrefix.Validate(new string('a', ConversationTitlePrefix.MaxTemplateLength + 1)));
    }

    [Fact]
    public void Apply_AddsSeparatorOnce()
    {
        Assert.Equal("[API] Corriger le build", ConversationTitlePrefix.Apply("[API]", "Corriger le build"));
        Assert.Equal("JIRA-Corriger", ConversationTitlePrefix.Apply("JIRA-", "Corriger"));
        Assert.Equal("[API] Corriger", ConversationTitlePrefix.Apply("[API]", "[API] Corriger"));
        Assert.Equal("Corriger", ConversationTitlePrefix.Apply("", "Corriger"));
        Assert.Equal("Corriger", ConversationTitlePrefix.Apply(null, "Corriger"));
    }

    [Fact]
    public void Apply_RespectsMaxTitleLength()
    {
        var title = ConversationTitlePrefix.Apply(new string('p', 60), new string('t', 100));
        Assert.Equal(AgentSessionOperations.MaxTitleLength, title.Length);
    }

    [Fact]
    public void TemplateFor_ProjectOverridesGeneral()
    {
        var settings = new AppSettings { ConversationTitlePrefix = "[{projet}]" };
        var a = Path.Combine(Path.GetTempPath(), "projA");
        var b = Path.Combine(Path.GetTempPath(), "projB");
        ConversationTitlePrefix.SetProjectTemplate(settings, a, "API ·");
        ConversationTitlePrefix.SetProjectTemplate(settings, b, "");

        Assert.Equal("API ·", ConversationTitlePrefix.TemplateFor(settings, a, standalone: false));
        Assert.Null(ConversationTitlePrefix.TemplateFor(settings, b, standalone: false)); // désactivé pour ce projet
        Assert.Equal("[{projet}]", ConversationTitlePrefix.TemplateFor(settings, Path.Combine(Path.GetTempPath(), "autre"), standalone: false));
        Assert.Equal("[{projet}]", ConversationTitlePrefix.TemplateFor(settings, a, standalone: true));
        Assert.Equal("", ConversationTitlePrefix.ProjectTemplate(settings, b));

        ConversationTitlePrefix.SetProjectTemplate(settings, a, null); // retour au modèle général
        Assert.False(ConversationTitlePrefix.HasProjectTemplate(settings, a));
        Assert.Throws<ArgumentException>(() => ConversationTitlePrefix.SetProjectTemplate(settings, a, "{x}"));
    }

    [Fact]
    public void ForgetProject_RemovesItsPrefix()
    {
        var settings = new AppSettings();
        var a = Path.Combine(Path.GetTempPath(), "projA");
        ConversationTitlePrefix.SetProjectTemplate(settings, a, "API");
        ProjectEntries.Forget(settings, a);
        Assert.Empty(settings.ProjectConversationPrefixes);
    }

    [Fact]
    public async Task Session_FirstPrompt_TitleIsPrefixed()
    {
        var provider = new FakePrefixProvider();
        var session = AgentSession.Create(provider, Path.GetTempPath(), history: null);
        session.TitlePrefix = "[API]";
        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "Corriger le build", null, null, []);
        Assert.Equal("[API] Corriger le build", session.Record.Title);

        session.TitlePrefix = "[Autre]";
        await session.RunTurnAsync(new ProviderDetection { Installed = true }, "Deuxième message", null, null, []);
        Assert.Equal("[API] Corriger le build", session.Record.Title); // titre déjà établi : inchangé
    }

    private sealed class FakePrefixProvider : IAgentProvider
    {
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
            yield return new TurnCompletedEvent(false, "ok", null, 1, 1, [], null);
        }
    }
}
