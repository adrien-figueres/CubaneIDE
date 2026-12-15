using Cubane.Core.Settings;

namespace Cubane.Core.Tests;

public class AgentSettingsTests
{
    [Fact]
    public void Load_Schema1File_MigratesFlatAgentSettingsToProviders()
    {
        using var dir = new TempDirectory();
        var exe = dir.File("claude.exe");
        File.WriteAllText(exe, "");
        var json = $$"""
        {
          "SchemaVersion": 1,
          "AgentProviderId": "claude-code",
          "AgentPermissionMode": "acceptEdits",
          "AgentModel": "sonnet",
          "AgentAllowedTools": "Read,  Grep,Read",
          "AgentExecutables": { "claude-code": {{System.Text.Json.JsonSerializer.Serialize(exe)}}, "codex": "  " },
          "TrustedAgentFolders": [ "C:/projets/a" ],
          "AgentHistoryMaxSessions": 42
        }
        """;
        File.WriteAllText(Path.Combine(dir.Path, "settings.json"), json);

        var settings = new SettingsStore(dir.Path).Load();

        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        var claude = settings.AgentProviders["claude-code"];
        Assert.Equal("acceptEdits", claude.PermissionMode);
        Assert.Equal("sonnet", claude.Model);
        Assert.Equal("Read, Grep", claude.AllowedTools);
        Assert.Equal(Path.GetFullPath(exe), claude.ExecutablePath);
        Assert.Null(settings.AgentProviders["codex"].ExecutablePath);
        // Les valeurs à plat restent lisibles par le panneau Agents.
        Assert.Equal("acceptEdits", settings.AgentPermissionMode);
        Assert.Equal(42, settings.AgentHistoryMaxSessions);
        Assert.Single(settings.TrustedAgentFolders);
    }

    [Fact]
    public async Task SaveThenLoad_KeepsProviderSettings()
    {
        using var dir = new TempDirectory();
        var store = new SettingsStore(dir.Path);
        var settings = new AppSettings();
        AgentSettingsRules.GetOrCreate(settings, "gemini").ExecutablePath = dir.File("gemini");
        AgentSettingsRules.GetOrCreate(settings, "claude-code").Model = "opus";

        await store.SaveAsync(settings);
        var loaded = new SettingsStore(dir.Path).Load();

        Assert.Equal(dir.File("gemini"), loaded.AgentProviders["gemini"].ExecutablePath);
        Assert.Equal("opus", loaded.AgentProviders["claude-code"].Model);
    }

    [Fact]
    public void Migrate_DropsBypassPermissions()
    {
        var settings = new AppSettings { AgentPermissionMode = "bypassPermissions" };
        AgentSettingsRules.MigrateFromSchema1(settings);
        Assert.Null(settings.AgentProviders["claude-code"].PermissionMode);
    }

    [Fact]
    public void SyncToLegacyThenFromLegacy_RoundTrips()
    {
        var settings = new AppSettings();
        var claude = AgentSettingsRules.GetOrCreate(settings, "claude-code");
        claude.PermissionMode = "plan";
        claude.Model = " haiku ";
        claude.AllowedTools = "Read,Bash(git log:*)";
        claude.ExecutablePath = "/opt/claude";
        AgentSettingsRules.GetOrCreate(settings, "codex").ExecutablePath = null;

        AgentSettingsRules.SyncToLegacy(settings);

        Assert.Equal("plan", settings.AgentPermissionMode);
        Assert.Equal("haiku", settings.AgentModel);
        Assert.Equal("Read, Bash(git log:*)", settings.AgentAllowedTools);
        Assert.Equal(["claude-code"], settings.AgentExecutables.Keys);

        // Le panneau Agents modifie les valeurs à plat : elles font foi à la réouverture.
        settings.AgentModel = "sonnet";
        settings.AgentExecutables.Clear();
        AgentSettingsRules.SyncFromLegacy(settings);
        Assert.Equal("sonnet", settings.AgentProviders["claude-code"].Model);
        Assert.Null(settings.AgentProviders["claude-code"].ExecutablePath);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("\"\"", null)]
    public void NormalizeExecutablePath_EmptyMeansAutoDetection(string? input, string? expected) =>
        Assert.Equal(expected, AgentSettingsRules.NormalizeExecutablePath(input));

    [Fact]
    public void NormalizeExecutablePath_TrimsQuotesAndExpandsHome()
    {
        using var dir = new TempDirectory();
        var path = dir.File("outil");
        Assert.Equal(path, AgentSettingsRules.NormalizeExecutablePath($"  \"{path}\" "));

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal(Path.GetFullPath(Path.Combine(home, "bin", "claude")), AgentSettingsRules.NormalizeExecutablePath("~/bin/claude"));
    }

    [Fact]
    public void ValidateExecutablePath_ReportsMissingFileAndFolder()
    {
        using var dir = new TempDirectory();
        var exe = dir.File("claude");
        File.WriteAllText(exe, "");

        Assert.Null(AgentSettingsRules.ValidateExecutablePath(null));
        Assert.Null(AgentSettingsRules.ValidateExecutablePath(exe));
        Assert.NotNull(AgentSettingsRules.ValidateExecutablePath(dir.File("absent")));
        Assert.NotNull(AgentSettingsRules.ValidateExecutablePath(dir.Path));
    }

    [Theory]
    [InlineData("100", null, 100)]
    [InlineData(" 0 ", null, 0)]
    [InlineData("-1", "entre", -1)]
    [InlineData("abc", "entier", 0)]
    [InlineData("100000", "entre", 100000)]
    public void ValidateHistoryMaxSessions(string text, string? errorFragment, int expected)
    {
        var error = AgentSettingsRules.ValidateHistoryMaxSessions(text, out var value);
        if (errorFragment is null)
        {
            Assert.Null(error);
            Assert.Equal(expected, value);
        }
        else
        {
            Assert.Contains(errorFragment, error);
        }
    }

    [Fact]
    public void NormalizeAllowedTools_SplitsDedupesAndJoins()
    {
        Assert.Null(AgentSettingsRules.NormalizeAllowedTools(" , \n"));
        Assert.Equal("Read, Edit", AgentSettingsRules.NormalizeAllowedTools("Read\nEdit,Read"));
    }

    [Fact]
    public void RemoveTrustedFolder_IgnoresTrailingSeparator()
    {
        var folder = Path.Combine(Path.GetTempPath(), "projet");
        var settings = new AppSettings { TrustedAgentFolders = [folder + Path.DirectorySeparatorChar, "autre"] };

        Assert.True(AgentSettingsRules.RemoveTrustedFolder(settings, folder));
        Assert.Equal(["autre"], settings.TrustedAgentFolders);
        Assert.False(AgentSettingsRules.RemoveTrustedFolder(settings, folder));
    }

    [Theory]
    [InlineData("#d97757", "#D97757")]
    [InlineData(" 10a37f ", "#10A37F")]
    [InlineData("#abc", "#AABBCC")]
    [InlineData("", null)]
    [InlineData("#12345", null)]
    [InlineData("vert", null)]
    public void NormalizeLabelColor_AcceptsHexForms(string input, string? expected) =>
        Assert.Equal(expected, AgentSettingsRules.NormalizeLabelColor(input));

    [Fact]
    public void LabelColorOf_UsesStoredValidColorElseProviderDefault()
    {
        var settings = new AppSettings();
        Assert.Equal(AgentSettingsRules.DefaultLabelColor("codex"), AgentSettingsRules.LabelColorOf(settings, "codex"));
        AgentSettingsRules.GetOrCreate(settings, "codex").LabelColor = "#123456";
        Assert.Equal("#123456", AgentSettingsRules.LabelColorOf(settings, "codex"));
        AgentSettingsRules.GetOrCreate(settings, "codex").LabelColor = "invalide";
        Assert.Equal(AgentSettingsRules.DefaultLabelColor("codex"), AgentSettingsRules.LabelColorOf(settings, "codex"));
        Assert.Equal(AgentSettingsRules.DefaultLabelColor(null), AgentSettingsRules.LabelColorOf(settings, null));
    }

    [Theory]
    [InlineData("#FFFFFF", "#1A1A1A")]
    [InlineData("#E0A100", "#1A1A1A")]
    [InlineData("#000000", "#FFFFFF")]
    [InlineData("#4B3BA8", "#FFFFFF")]
    public void LabelTextColor_PicksReadableText(string background, string expected) =>
        Assert.Equal(expected, AgentSettingsRules.LabelTextColor(background));

    [Fact]
    public void AgeColorOf_UsesStoredValidColorElseDefault()
    {
        var settings = new AppSettings();
        Assert.Equal(AgentSettingsRules.DefaultAgeColor, AgentSettingsRules.AgeColorOf(settings));
        settings.ConversationAgeColor = "2ba3b8";
        Assert.Equal("#2BA3B8", AgentSettingsRules.AgeColorOf(settings));
        settings.ConversationAgeColor = "#zz0000";
        Assert.Equal(AgentSettingsRules.DefaultAgeColor, AgentSettingsRules.AgeColorOf(settings));
    }
}
