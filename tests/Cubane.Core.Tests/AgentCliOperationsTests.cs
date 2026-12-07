using System.Net;
using Cubane.Core.Agents.Catalog;
using SemanticVersion = Cubane.Core.Versioning.SemanticVersion;

namespace Cubane.Core.Tests;

public class AgentCliOperationsTests
{
    private static AgentCliEntry Entry(string methods) => AgentCliCatalog.Parse($$"""
        { "schemaVersion": 1, "entries": [ { "id": "outil", "name": "Outil", "publisher": "p", "docsUrl": "https://exemple.org/doc",
          "executables": ["outil"], "installMethods": [ {{methods}} ] } ] }
        """).Entries.Single();

    private static readonly AgentCliEntry Npm = Entry("""{ "kind": "npm", "package": "@editeur/outil", "validatedOn": ["linux"] }""");
    private static readonly Func<string, string?> AllManagers = name => "/usr/local/bin/" + name;

    [Fact]
    public void InstallPlanUsesStructuredArgumentsFromCatalog()
    {
        var r = AgentCliOperations.PlanInstall(Npm, Npm.InstallMethods[0], "linux", AllManagers);
        Assert.Null(r.Refusal);
        var plan = r.Plan!;
        Assert.Equal("/usr/local/bin/npm", plan.Manager);
        Assert.Equal(["install", "--global", "@editeur/outil"], plan.Arguments);
        Assert.Equal("npm install --global @editeur/outil", plan.DisplayCommand);
        var text = plan.Describe();
        Assert.Contains("registre npm", text);
        Assert.Contains("https://exemple.org/doc", text);
        Assert.Contains("droits administrateur", text);
        Assert.Contains("terminal externe", text);
    }

    [Fact]
    public void PinnedVersionAndOtherManagers()
    {
        Assert.Equal(["install", "--global", "@editeur/outil@1.2.0"],
            AgentCliOperations.PlanInstall(Npm, Npm.InstallMethods[0], "linux", AllManagers, "1.2.0").Plan!.Arguments);
        var uv = Entry("""{ "kind": "uv", "package": "outil-cli", "validatedOn": ["linux", "windows"] }""");
        Assert.Equal(["tool", "install", "outil-cli==0.9.1"], AgentCliOperations.PlanInstall(uv, uv.InstallMethods[0], "windows", AllManagers, "0.9.1").Plan!.Arguments);
        var pipx = Entry("""{ "kind": "pipx", "package": "outil-cli", "validatedOn": ["linux"] }""");
        Assert.Equal(["install", "outil-cli"], AgentCliOperations.PlanInstall(pipx, pipx.InstallMethods[0], "linux", AllManagers).Plan!.Arguments);
        Assert.Contains("invalide", AgentCliOperations.PlanInstall(Npm, Npm.InstallMethods[0], "linux", AllManagers, "1.0; rm").Refusal);
        var uv312 = Entry("""{ "kind": "uv", "package": "outil-cli", "pythonVersion": "3.12", "validatedOn": ["linux"] }""");
        Assert.Equal(["tool", "install", "--python", "3.12", "outil-cli"], AgentCliOperations.PlanInstall(uv312, uv312.InstallMethods[0], "linux", AllManagers).Plan!.Arguments);
        Assert.Equal(["tool", "install", "--python", "3.12", "outil-cli@latest"],
            AgentCliOperations.PlanUpdate(uv312, new CliInstallation { Path = "/x", Origin = InstallKind.Uv }, "linux", AllManagers).Plan!.Arguments);
        var pipx312 = Entry("""{ "kind": "pipx", "package": "outil-cli", "pythonVersion": "3.12", "validatedOn": ["linux"] }""");
        Assert.Equal(["install", "--python", "3.12", "--fetch-missing-python", "outil-cli"],
            AgentCliOperations.PlanInstall(pipx312, pipx312.InstallMethods[0], "linux", AllManagers).Plan!.Arguments);
        Assert.Throws<FormatException>(() => Entry("""{ "kind": "npm", "package": "x", "pythonVersion": "3.12" }"""));
        Assert.Throws<FormatException>(() => Entry("""{ "kind": "uv", "package": "x", "pythonVersion": "3.12; rm" }"""));
    }

    [Fact]
    public void UnvalidatedPlatformMissingManagerAndUnsupportedKindAreRefused()
    {
        Assert.Contains("pas encore validée", AgentCliOperations.PlanInstall(Npm, Npm.InstallMethods[0], "windows", AllManagers).Refusal);
        Assert.Contains("npm est introuvable", AgentCliOperations.PlanInstall(Npm, Npm.InstallMethods[0], "linux", _ => null).Refusal);
        var native = Entry("""{ "kind": "native", "docsUrl": "https://exemple.org/installer" }""");
        Assert.Contains("n'est pas lancée par Cubane", AgentCliOperations.PlanInstall(native, native.InstallMethods[0], "linux", AllManagers).Refusal);
        Assert.Empty(AgentCliOperations.InstallableMethods(Npm, "windows"));
        Assert.Single(AgentCliOperations.InstallableMethods(Npm, "linux"));
    }

    [Fact]
    public void DocumentedWindowsMethodShowsUntestedNoticeAndChecksPrerequisites()
    {
        var entry = Entry("""{ "kind": "npm", "package": "@editeur/outil", "documentedOn": ["windows"] }""");
        var method = Assert.Single(AgentCliOperations.InstallableMethods(entry, "windows"));
        Assert.False(method.IsValidatedOn("windows"));
        var plan = AgentCliOperations.PlanInstall(entry, method, "windows", AllManagers).Plan!;
        Assert.Equal(["install", "--global", "@editeur/outil"], plan.Arguments);
        Assert.Contains("n'a pas encore été testé", plan.Describe());
        Assert.Contains("npm est introuvable", AgentCliOperations.PlanInstall(entry, method, "windows", _ => null).Refusal);
        Assert.Empty(AgentCliOperations.InstallableMethods(entry, "linux"));
        var update = AgentCliOperations.PlanUpdate(entry, new CliInstallation { Path = "C:/npm/outil.cmd", Origin = InstallKind.Npm },
            "windows", AllManagers).Plan!;
        Assert.Contains("n'a pas encore été testé", update.Describe());
        var unsupported = entry with { Platforms = [new("windows", PlatformSupport.Unsupported, null)] };
        Assert.Empty(AgentCliOperations.InstallableMethods(unsupported, "windows"));
        Assert.Null(AgentCliOperations.PlanInstall(unsupported, method, "windows", AllManagers).Plan);
        Assert.Throws<FormatException>(() => Entry("""{ "kind": "npm", "package": "outil", "documentedOn": ["autre"] }"""));
        Assert.Throws<FormatException>(() => Entry("""{ "kind": "native", "documentedOn": ["windows"] }"""));
    }

    [Theory]
    [InlineData("claude-code", "@anthropic-ai/claude-code")]
    [InlineData("codex", "@openai/codex")]
    [InlineData("gemini", "@google/gemini-cli")]
    public void MainAgentsCanBeDownloadedOnWindowsWithoutClaimingValidation(string id, string package)
    {
        var entry = AgentCliCatalog.BuiltIn.Find(id)!;
        var method = Assert.Single(AgentCliOperations.InstallableMethods(entry, "windows"));
        Assert.False(method.IsValidatedOn("windows"));
        Assert.Equal(package, AgentCliOperations.PlanInstall(entry, method, "windows", AllManagers).Plan!.Package);
    }

    [Fact]
    public void BadPackageInCatalogIsRefusedBeforeAnyCommand()
    {
        var bad = Entry("""{ "kind": "npm", "package": "Outil Malin", "validatedOn": ["linux"] }""");
        Assert.Contains("paquet invalide", AgentCliOperations.PlanInstall(bad, bad.InstallMethods[0], "linux", AllManagers).Refusal);
    }

    [Fact]
    public void UpdateUsesTheManagerOfTheSelectedInstallation()
    {
        var both = Entry("""
            { "kind": "npm", "package": "outil", "validatedOn": ["linux"] }, { "kind": "uv", "package": "outil-py", "validatedOn": ["linux"] }
            """);
        var viaUv = new CliInstallation { Path = "/home/moi/.local/bin/outil", Origin = InstallKind.Uv };
        Assert.Equal(["tool", "install", "outil-py@latest"], AgentCliOperations.PlanUpdate(both, viaUv, "linux", AllManagers).Plan!.Arguments);
        var viaNpm = viaUv with { Origin = InstallKind.Npm };
        Assert.Equal(["install", "--global", "outil@latest"], AgentCliOperations.PlanUpdate(both, viaNpm, "linux", AllManagers).Plan!.Arguments);
    }

    [Theory]
    [InlineData(InstallKind.Unknown, "Origine de l'installation inconnue")]
    [InlineData(InstallKind.Native, "installateur officiel")]
    [InlineData(InstallKind.Homebrew, "ne décrit pas")]
    public void UpdateNeverSwitchesManagerImplicitly(InstallKind origin, string expected)
    {
        var installation = new CliInstallation { Path = "/x/outil", Origin = origin };
        var r = AgentCliOperations.PlanUpdate(Npm, installation, "linux", AllManagers);
        Assert.Null(r.Plan);
        Assert.Contains(expected, r.Refusal);
    }

    private static AgentCliDetection Detection(params (string Path, string? Version)[] installs) =>
        new("outil", installs.Select(i => new CliInstallation
        {
            Path = i.Path,
            VersionText = i.Version,
            Version = i.Version is null ? null : SemanticVersion.Parse(i.Version),
        }).ToList(), DateTimeOffset.Now);

    [Fact]
    public void ResultIsCheckedByNewDetection()
    {
        var install = AgentCliOperations.PlanInstall(Npm, Npm.InstallMethods[0], "linux", AllManagers).Plan!;
        Assert.Equal(CliOperationOutcome.NotFound, AgentCliOperations.Evaluate(install, Detection(), Detection()).Outcome);
        Assert.Contains("redémarrez Cubane", AgentCliOperations.Evaluate(install, null, Detection()).Message);
        Assert.Equal(CliOperationOutcome.Succeeded, AgentCliOperations.Evaluate(install, Detection(), Detection(("/b/outil", "1.0.0"))).Outcome);

        var update = AgentCliOperations.PlanUpdate(Npm, new CliInstallation { Path = "/b/outil", Origin = InstallKind.Npm }, "linux", AllManagers).Plan!;
        Assert.Equal(CliOperationOutcome.Unchanged,
            AgentCliOperations.Evaluate(update, Detection(("/b/outil", "1.0.0")), Detection(("/b/outil", "1.0.0"))).Outcome);
        var ok = AgentCliOperations.Evaluate(update, Detection(("/b/outil", "1.0.0")), Detection(("/b/outil", "1.1.0")));
        Assert.Equal(CliOperationOutcome.Succeeded, ok.Outcome);
        Assert.Contains("1.0.0 → 1.1.0", ok.Message);
    }

    [Fact]
    public void ConcurrentOperationsOnSameToolAreRefused()
    {
        using var first = AgentCliOperations.TryBegin("outil-concurrent");
        Assert.NotNull(first);
        Assert.Null(AgentCliOperations.TryBegin("outil-concurrent"));
        Assert.True(AgentCliOperations.IsBusy("outil-concurrent"));
        first!.Dispose();
        using var again = AgentCliOperations.TryBegin("outil-concurrent");
        Assert.NotNull(again);
    }
}

public class AgentCliUpdateCheckerTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body) };

    private static AgentCliEntry Entry => AgentCliCatalog.Parse("""
        { "schemaVersion": 1, "entries": [ { "id": "outil", "name": "Outil", "publisher": "p", "docsUrl": "https://exemple.org/doc",
          "executables": ["outil"], "installMethods": [ { "kind": "npm", "package": "@editeur/outil" }, { "kind": "uv", "package": "outil-py" } ] } ] }
        """).Entries.Single();

    private static CliInstallation Local(string? version, InstallKind origin = InstallKind.Npm) => new()
    {
        Path = "/b/outil",
        Origin = origin,
        VersionText = version ?? "build maison",
        Version = version is null ? null : SemanticVersion.Parse(version),
    };

    private static (AgentCliUpdateChecker, FakeHandler) Checker(string body, HttpStatusCode code = HttpStatusCode.OK)
    {
        var handler = new FakeHandler(_ => Json(body, code));
        return (new AgentCliUpdateChecker(new HttpClient(handler)), handler);
    }

    private const string NpmLatest = """{ "name": "@editeur/outil", "dist-tags": { "latest": "2.0.0", "next": "3.0.0-beta.1" } }""";

    [Theory]
    [InlineData("1.9.5", CliVersionState.UpdateAvailable)]
    [InlineData("2.0.0", CliVersionState.UpToDate)]
    [InlineData("2.1.0", CliVersionState.UpToDate)]          // plus récente : pas d'invitation à rétrograder
    [InlineData("2.0.0-beta.2", CliVersionState.UpdateAvailable)] // préversion antérieure à la version stable
    [InlineData("2.0.1-rc.1", CliVersionState.UpToDate)]      // préversion postérieure
    [InlineData(null, CliVersionState.LocalUnknown)]
    public async Task ScenariosOfCahierDesCharges(string? local, CliVersionState expected)
    {
        var (checker, _) = Checker(NpmLatest);
        var r = await checker.CheckAsync(Entry, Local(local));
        Assert.Equal(expected, r.State);
        Assert.Equal("2.0.0", r.LatestVersion);
        Assert.Equal("latest", r.Channel);
        if (local == "2.1.0")
            Assert.Contains("aucune rétrogradation", r.Message);
    }

    [Fact]
    public async Task OnlyThePackageNameIsSentToTheOfficialRegistry()
    {
        var (checker, handler) = Checker(NpmLatest);
        await checker.CheckAsync(Entry, Local("1.0.0"));
        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://registry.npmjs.org/@editeur%2Foutil", request.RequestUri!.AbsoluteUri);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Null(request.Content);
    }

    [Fact]
    public async Task PyPiIsUsedForUvAndPipx()
    {
        var (checker, handler) = Checker("""{ "info": { "version": "0.86" } }""");
        var r = await checker.CheckAsync(Entry, Local("0.85.0", InstallKind.Uv));
        Assert.Equal("https://pypi.org/pypi/outil-py/json", handler.Requests.Single().RequestUri!.AbsoluteUri);
        Assert.Equal(CliVersionState.UpdateAvailable, r.State);
        Assert.Equal("0.86.0", r.LatestVersion);
    }

    [Theory]
    [InlineData("pas du json", HttpStatusCode.OK)]
    [InlineData("{}", HttpStatusCode.OK)]
    [InlineData("{}", HttpStatusCode.ServiceUnavailable)]
    [InlineData("""{ "dist-tags": { "latest": "pas-une-version" } }""", HttpStatusCode.OK)]
    public async Task FailuresNeverSayUpToDate(string body, HttpStatusCode code)
    {
        var (checker, _) = Checker(body, code);
        var r = await checker.CheckAsync(Entry, Local("2.0.0"));
        Assert.Equal(CliVersionState.CheckFailed, r.State);
    }

    [Fact]
    public async Task NetworkErrorAndTimeoutAreCheckFailed()
    {
        var failing = new AgentCliUpdateChecker(new HttpClient(new FakeHandler(_ => throw new HttpRequestException("réseau injoignable"))));
        var r = await failing.CheckAsync(Entry, Local("2.0.0"));
        Assert.Equal(CliVersionState.CheckFailed, r.State);
        Assert.Contains("réseau injoignable", r.Message);

        var slow = new AgentCliUpdateChecker(new HttpClient(new SlowHandler()), TimeSpan.FromMilliseconds(50));
        Assert.Equal(CliVersionState.CheckFailed, (await slow.CheckAsync(Entry, Local("2.0.0"))).State);
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return Json(NpmLatest);
        }
    }

    [Theory]
    [InlineData(InstallKind.Unknown, "origine de l'installation inconnue")]
    [InlineData(InstallKind.Native, "installateur officiel")]
    [InlineData(InstallKind.Homebrew, "n'interroge pas encore")]
    public async Task UnsupportedOriginsAreNotQueried(InstallKind origin, string expected)
    {
        var (checker, handler) = Checker(NpmLatest);
        var r = await checker.CheckAsync(Entry, Local("1.0.0", origin));
        Assert.Equal(CliVersionState.NotSupported, r.State);
        Assert.Contains(expected, r.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task StoreKeepsLastGoodResultAsStaleAfterFailure()
    {
        using var dir = new TempDirectory();
        var store = new CliUpdateCheckStore(dir.File("agents/cli-update-checks.json"));
        store.Load();
        var good = new CliUpdateCheck
        {
            EntryId = "outil", InstallationPath = "/b/outil", State = CliVersionState.UpToDate, Message = "À jour", LatestVersion = "2.0.0",
            CheckedAt = DateTimeOffset.Now.AddDays(-1),
        };
        await store.RecordAsync(good);
        var failed = await store.RecordAsync(good with { State = CliVersionState.CheckFailed, Message = "réseau", CheckedAt = DateTimeOffset.Now });
        Assert.Equal(CliVersionState.CheckFailed, failed.State);
        Assert.Equal(CliVersionState.UpToDate, failed.Previous!.State);
        // Deux échecs de suite : on garde toujours le dernier bon résultat.
        var failedAgain = await store.RecordAsync(failed with { Previous = null });
        Assert.Equal("2.0.0", failedAgain.Previous!.LatestVersion);

        var reloaded = new CliUpdateCheckStore(store.Path);
        reloaded.Load();
        Assert.Null(reloaded.LoadError);
        Assert.Equal(CliVersionState.CheckFailed, reloaded.Get("outil", "/b/outil")!.State);
        Assert.Equal(CliVersionState.UpToDate, reloaded.Latest("outil")!.Previous!.State);
    }

    [Fact]
    public async Task UnreadableStoreIsNeverOverwritten()
    {
        using var dir = new TempDirectory();
        var path = dir.File("checks.json");
        File.WriteAllText(path, "{ cassé");
        var store = new CliUpdateCheckStore(path);
        store.Load();
        Assert.NotNull(store.LoadError);
        await store.RecordAsync(new CliUpdateCheck { EntryId = "a", InstallationPath = "p", State = CliVersionState.UpToDate, Message = "m" });
        Assert.Equal("{ cassé", File.ReadAllText(path));
    }
}
