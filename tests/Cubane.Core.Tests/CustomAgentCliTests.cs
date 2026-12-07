using System.Text.Json;
using Cubane.Core.Agents.Catalog;
using Cubane.Core.Settings;

namespace Cubane.Core.Tests;

public class CustomAgentCliTests
{
    private static CustomAgentCli Cli(string name = "Mon agent", string path = "/opt/agent/bin/mon-agent", params string[] args) => new()
    {
        Id = "custom-mon-agent",
        Name = name,
        ExecutablePath = path,
        VersionArguments = args.Length == 0 ? ["--version"] : [.. args],
    };

    private static readonly Func<string, bool> Exists = p => p.StartsWith("/opt/", StringComparison.Ordinal);

    [Fact]
    public void ValidCustomCli()
    {
        Assert.Empty(CustomAgentCliRules.Validate(Cli(), [], Exists));
        Assert.Empty(CustomAgentCliRules.Validate(Cli(args: ["version", "--short"]), [], Exists));
    }

    [Theory]
    [InlineData("", "/opt/a", "--version", null, "nom est obligatoire")]
    [InlineData("A", "mon-agent", "--version", null, "chemin complet")]
    [InlineData("A", "/introuvable/a", "--version", null, "n'existe pas")]
    [InlineData("A", "/opt/a", "--version; rm -rf ~", null, "Arguments de version invalides")]
    [InlineData("A", "/opt/a", "$(whoami)", null, "Arguments de version invalides")]
    [InlineData("A", "/opt/a", "--version", "http://exemple.org", "https")]
    public void InvalidCustomCli(string name, string path, string args, string? docs, string expected)
    {
        var cli = Cli(name, path);
        cli.VersionArguments = [.. args.Split(' ')];
        cli.DocsUrl = docs;
        Assert.Contains(CustomAgentCliRules.Validate(cli, [], Exists), e => e.Contains(expected));
    }

    [Fact]
    public void DuplicateNameIsRefused()
    {
        var other = Cli();
        other.Id = "custom-autre";
        Assert.Contains(CustomAgentCliRules.Validate(Cli("MON AGENT"), [other], Exists), e => e.Contains("déjà ce nom"));
    }

    [Fact]
    public void IdsAreStableAndNeverCollideWithCatalog()
    {
        Assert.Equal("custom-equipe-ia", CustomAgentCliRules.NewId("  Équipe IA ", []));
        Assert.Equal("custom-equipe-ia-2", CustomAgentCliRules.NewId("Équipe IA", ["custom-equipe-ia"]));
        Assert.Equal("custom-cli", CustomAgentCliRules.NewId("@@@", []));
        Assert.DoesNotContain(AgentCliCatalog.BuiltIn.Entries, e => e.Id.StartsWith(CustomAgentCliRules.IdPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public void CustomEntryIsDetectionOnlyWithoutInstallOrOfficialStatus()
    {
        var e = CustomAgentCliRules.ToEntry(Cli());
        Assert.True(e.IsCustom);
        Assert.False(e.IsIntegrated);
        Assert.Empty(e.InstallMethods);
        Assert.Equal(["mon-agent"], e.Executables);
        Assert.Contains("non vérifiée", e.Publisher);
        Assert.Empty(AgentCliOperations.InstallableMethods(e, "linux"));
    }

    [Fact]
    public async Task CustomEntryIsDetectedAtItsPath()
    {
        var env = new DetectorEnvironment(false, n => n == "PATH" ? "/usr/bin" : null, p => p == "/opt/agent/bin/mon-agent", _ => null, "/home/moi");
        var detector = new AgentCliDetector(env, (exe, args, t, ct) => Task.FromResult(new Cubane.Core.Agents.CliProcess.Result(0, "mon-agent 3.1.0", "", false)));
        var e = CustomAgentCliRules.ToEntry(Cli());
        var d = await detector.DetectAsync(e, e.CustomExecutablePath);
        Assert.Equal("/opt/agent/bin/mon-agent", d.Selected!.Path);
        Assert.Equal("3.1.0", d.Selected.Version!.ToString());
    }

    [Fact]
    public void SettingsRoundTrip()
    {
        var settings = new AppSettings();
        settings.CustomAgentClis.Add(Cli());
        var json = JsonSerializer.Serialize(settings);
        var back = JsonSerializer.Deserialize<AppSettings>(json)!;
        Assert.Equal("/opt/agent/bin/mon-agent", back.CustomAgentClis.Single().ExecutablePath);
        Assert.False(back.AgentCliUpdateCheckEnabled); // désactivée par défaut
    }
}

public class AgentCliUpdateScheduleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.FromHours(1));

    [Fact]
    public void DisabledByDefaultNeverDue() => Assert.False(AgentCliUpdateSchedule.IsDue(false, 24, null, Now));

    [Theory]
    [InlineData(null, 24, true)]
    [InlineData(-23.0, 24, false)]
    [InlineData(-24.0, 24, true)]
    [InlineData(-100.0, 168, false)]
    [InlineData(-169.0, 168, true)]
    [InlineData(2.0, 24, true)]     // horloge reculée : la date enregistrée est dans le futur
    [InlineData(-2.0, 1, false)]    // intervalle trop court ramené à 24 h
    public void DueAfterInterval(double? hoursFromNow, int interval, bool expected)
    {
        DateTimeOffset? last = hoursFromNow is { } h ? Now.AddHours(h) : null;
        Assert.Equal(expected, AgentCliUpdateSchedule.IsDue(true, interval, last, Now));
    }

    [Fact]
    public void IntervalIsClamped()
    {
        Assert.Equal(24, AgentCliUpdateSchedule.NormalizeInterval(0));
        Assert.Equal(720, AgentCliUpdateSchedule.NormalizeInterval(10_000));
        Assert.Contains("Aucune", AgentCliUpdateSchedule.LastRunText(null));
    }
}

public class AgentCliUpdateSweepTests
{
    private sealed class Handler(string body) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task SweepChecksOnlyInstalledToolsAndInstallsNothing()
    {
        var catalog = AgentCliCatalog.BuiltIn;
        var env = new DetectorEnvironment(false, n => n == "PATH" ? "/home/moi/.nvm/bin" : null,
            p => p == "/home/moi/.nvm/bin/codex", _ => null, "/home/moi");
        var launched = new List<string>();
        var detector = new AgentCliDetector(env, (exe, args, t, ct) =>
        {
            launched.Add(exe + " " + string.Join(' ', args));
            return Task.FromResult(new Cubane.Core.Agents.CliProcess.Result(0, "codex-cli 0.60.0", "", false));
        });
        var handler = new Handler("""{ "dist-tags": { "latest": "0.63.0" } }""");
        using var dir = new TempDirectory();
        var store = new CliUpdateCheckStore(dir.File("checks.json"));
        store.Load();

        var results = await AgentCliUpdateSweep.RunAsync(catalog, detector, new AgentCliUpdateChecker(new HttpClient(handler)), store, _ => null);

        var codex = Assert.Single(results);
        Assert.Equal(CliVersionState.UpdateAvailable, codex.State);
        Assert.Equal(1, handler.Calls);
        Assert.All(launched, l => Assert.EndsWith("--version", l));
        Assert.Contains("Codex", AgentCliUpdateSweep.Summary(results, catalog));
        Assert.Contains("Rien n'a été installé", AgentCliUpdateSweep.Summary(results, catalog));
        Assert.Null(AgentCliUpdateSweep.Summary([], catalog));
        Assert.NotNull(store.Get("codex", "/home/moi/.nvm/bin/codex"));
    }
}
