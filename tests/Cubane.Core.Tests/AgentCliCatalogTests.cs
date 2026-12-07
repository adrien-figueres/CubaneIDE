using Cubane.Core.Agents;
using Cubane.Core.Agents.Catalog;

namespace Cubane.Core.Tests;

public class AgentCliCatalogTests
{
    [Fact]
    public void BuiltInCatalogLoadsAndIsConsistent()
    {
        var catalog = AgentCliCatalog.BuiltIn;
        Assert.Equal(AgentCliCatalog.SupportedSchemaVersion, catalog.SchemaVersion);
        Assert.True(catalog.Entries.Count >= 17);
        Assert.Equal(catalog.Entries.Count, catalog.Entries.Select(e => e.Id).Distinct().Count());
        // Les fournisseurs déjà présents dans Cubane gardent leur identifiant (réglages AgentProviders).
        Assert.Equal(AgentCliIntegration.Conversation, catalog.Find("claude-code")!.Integration);
        Assert.Equal(AgentCliIntegration.Detection, catalog.Find("codex")!.Integration);
        Assert.Equal(AgentCliIntegration.Detection, catalog.Find("gemini")!.Integration);
        // Seul Claude Code est intégré : une détection n'est jamais présentée comme une intégration.
        Assert.Single(catalog.Entries, e => e.IsIntegrated);
        // Les méthodes Windows documentées restent distinctes des parcours éprouvés par Cubane.
        Assert.All(catalog.Entries.SelectMany(e => e.InstallMethods), m => Assert.False(m.IsValidatedOn("windows")));
        // Méthodes validées dans WSL (ADR 0010) ; les échecs de validation restent non proposés.
        Assert.True(catalog.Find("codex")!.InstallMethods.Single(m => m.Kind == InstallKind.Npm).IsValidatedOn("linux"));
        Assert.Equal("3.12", catalog.Find("aider")!.InstallMethods.Single(m => m.Kind == InstallKind.Uv).PythonVersion);
        Assert.Empty(AgentCliOperations.InstallableMethods(catalog.Find("cline")!, "linux"));
        Assert.Empty(AgentCliOperations.InstallableMethods(catalog.Find("mistral-vibe")!, "linux"));
        Assert.All(catalog.Entries, e => Assert.StartsWith("https://", e.DocsUrl));
    }

    private const string Minimal = """
        { "schemaVersion": 1, "catalogVersion": "t", "entries": [
          { "id": "outil", "name": "Outil", "publisher": "Éditeur", "docsUrl": "https://exemple.org/doc", "executables": ["outil"] } ] }
        """;

    [Fact]
    public void MinimalEntryGetsDefaults()
    {
        var e = AgentCliCatalog.Parse(Minimal).Entries.Single();
        Assert.Equal(["--version"], e.VersionArguments);
        Assert.Equal(AgentCliIntegration.Detection, e.Integration);
        Assert.Equal(PlatformSupport.Unverified, e.PlatformFor("linux").Status);
    }

    [Theory]
    [InlineData("""{ "schemaVersion": 2, "entries": [] }""", "version de schéma 2")]
    [InlineData("pas du json", "JSON invalide")]
    [InlineData("""{ "schemaVersion": 1, "entries": [ { "id": "Mauvais Id", "name": "a", "publisher": "b", "docsUrl": "https://x.org", "executables": ["a"] } ] }""", "identifiant invalide")]
    [InlineData("""{ "schemaVersion": 1, "entries": [ { "id": "a", "name": "a", "publisher": "b", "docsUrl": "http://x.org", "executables": ["a"] } ] }""", "non https")]
    [InlineData("""{ "schemaVersion": 1, "entries": [ { "id": "a", "name": "a", "publisher": "b", "docsUrl": "https://x.org", "executables": ["a; rm -rf /"] } ] }""", "nom d'exécutable invalide")]
    [InlineData("""{ "schemaVersion": 1, "entries": [ { "id": "a", "name": "a", "publisher": "b", "docsUrl": "https://x.org", "executables": ["a"], "versionArguments": ["$(whoami)"] } ] }""", "argument de version invalide")]
    [InlineData("""{ "schemaVersion": 1, "entries": [ { "id": "a", "name": "a", "publisher": "b", "docsUrl": "https://x.org", "executables": ["a"], "installMethods": [ { "kind": "npm" } ] } ] }""", "paquet manquant")]
    [InlineData("""{ "schemaVersion": 1, "entries": [ { "id": "a", "name": "a", "publisher": "b", "docsUrl": "https://x.org", "executables": ["a"], "integration": "magique" } ] }""", "niveau d'intégration inconnu")]
    [InlineData("""{ "schemaVersion": 1, "entries": [ { "id": "a", "name": "a", "publisher": "b", "docsUrl": "https://x.org", "executables": ["a"] }, { "id": "a", "name": "a", "publisher": "b", "docsUrl": "https://x.org", "executables": ["a"] } ] }""", "en double")]
    public void InvalidCatalogIsRejected(string json, string expected)
    {
        var ex = Assert.Throws<FormatException>(() => AgentCliCatalog.Parse(json));
        Assert.Contains(expected, ex.Message);
    }

    [Theory]
    [InlineData("2.1.332 (Claude Code)", "2.1.332")]
    [InlineData("codex-cli 0.63.0", "0.63.0")]
    [InlineData("v1.4.0", "1.4.0")]
    [InlineData("aider 0.86.1", "0.86.1")]
    [InlineData("1.0.0-beta.3\nautre ligne 9.9.9", "1.0.0-beta.3")]
    [InlineData("build 1.2.3.4", null)]
    [InlineData("version inconnue", null)]
    [InlineData("1.2", null)]
    public void VersionIsExtractedWithoutGuessing(string output, string? expected)
    {
        Assert.Equal(expected, AgentCliDetector.ExtractVersion(output)?.ToString());
    }

    [Fact]
    public void VersionsCompareNumericallyNotAlphabetically()
    {
        var older = AgentCliDetector.ExtractVersion("2.1.9")!;
        var newer = AgentCliDetector.ExtractVersion("2.1.332")!;
        var pre = AgentCliDetector.ExtractVersion("2.1.332-beta.1")!;
        Assert.True(older.CompareTo(newer) < 0);
        Assert.True(pre.CompareTo(newer) < 0);
    }

    [Fact]
    public void FilterBySearchAndState()
    {
        var catalog = AgentCliCatalog.BuiltIn;
        var detections = new Dictionary<string, AgentCliDetection>
        {
            ["claude-code"] = new("claude-code", [new CliInstallation { Path = "/usr/bin/claude" }], DateTimeOffset.Now),
            ["codex"] = new("codex", [], DateTimeOffset.Now),
        };
        Assert.Equal(["claude-code"], AgentCliCatalogFilter.Apply(catalog.Entries, null, AgentCliFilter.Installed, detections).Select(e => e.Id));
        // Une fiche non détectée n'est pas comptée comme « non installée ».
        Assert.Equal(["codex"], AgentCliCatalogFilter.Apply(catalog.Entries, null, AgentCliFilter.NotInstalled, detections).Select(e => e.Id));
        Assert.Equal(["claude-code"], AgentCliCatalogFilter.Apply(catalog.Entries, null, AgentCliFilter.Integrated, detections).Select(e => e.Id));
        Assert.Empty(AgentCliCatalogFilter.Apply(catalog.Entries, null, AgentCliFilter.UpdateAvailable, detections));
        // Une mise à jour signalée pour un outil non installé (ancien résultat) n'est pas retenue.
        Assert.Equal(["claude-code"], AgentCliCatalogFilter.Apply(catalog.Entries, null, AgentCliFilter.UpdateAvailable, detections,
            new HashSet<string> { "claude-code", "codex" }).Select(e => e.Id));
        Assert.DoesNotContain(AgentCliCatalogFilter.Apply(catalog.Entries, null, AgentCliFilter.DetectionOnly, detections), e => e.IsIntegrated);
        // Recherche par éditeur, sans casse ni accents, et par exécutable.
        Assert.Contains(AgentCliCatalogFilter.Apply(catalog.Entries, "ANTHROPIC", AgentCliFilter.All, detections), e => e.Id == "claude-code");
        Assert.Equal(["continue"], AgentCliCatalogFilter.Apply(catalog.Entries, "cn", AgentCliFilter.All, detections)
            .Where(e => e.Executables.Contains("cn")).Select(e => e.Id));
        var withAccent = AgentCliCatalog.Parse(Minimal.Replace("\"Outil\"", "\"Équipe\""));
        Assert.Single(AgentCliCatalogFilter.Apply(withAccent.Entries, "equipe", AgentCliFilter.All, detections));
    }
}

public class AgentCliDetectorTests
{
    /// <summary>Système de fichiers simulé : chemins existants et liens symboliques.</summary>
    private sealed class FakeSystem(bool windows)
    {
        public HashSet<string> Files { get; } = new(windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        public Dictionary<string, string> Links { get; } = [];
        public Dictionary<string, string> Variables { get; } = [];
        public List<string> Launched { get; } = [];
        public Dictionary<string, CliProcess.Result> Results { get; } = [];
        public Exception? Throw { get; set; }

        public DetectorEnvironment Environment => new(
            windows,
            name => Variables.TryGetValue(name, out var v) ? v : null,
            Files.Contains,
            path => Links.TryGetValue(path, out var target) ? target : null,
            windows ? @"C:\Users\moi" : "/home/moi");

        public Task<CliProcess.Result> Run(string exe, IReadOnlyList<string> args, TimeSpan timeout, CancellationToken ct)
        {
            Launched.Add(exe + " " + string.Join(' ', args));
            if (Throw is not null)
                throw Throw;
            return Task.FromResult(Results.TryGetValue(exe, out var r) ? r : new CliProcess.Result(0, "1.0.0", "", false));
        }

        public AgentCliDetector Detector() => new(Environment, Run, TimeSpan.FromSeconds(1));
    }

    private static AgentCliEntry Entry(string json) =>
        AgentCliCatalog.Parse($$"""{ "schemaVersion": 1, "entries": [ {{json}} ] }""").Entries.Single();

    private static readonly AgentCliEntry Claude = AgentCliCatalog.BuiltIn.Find("claude-code")!;

    [Fact]
    public void AllPathMatchesAndDocumentedLocationsAreFound()
    {
        var fs = new FakeSystem(windows: false);
        fs.Variables["PATH"] = "/usr/local/bin:/usr/bin:/home/moi/.local/bin";
        fs.Files.UnionWith(["/usr/bin/claude", "/home/moi/.local/bin/claude", "/home/moi/.claude/local/claude"]);
        var candidates = fs.Detector().FindCandidates(Claude);
        Assert.Equal(["/usr/bin/claude", "/home/moi/.local/bin/claude", "/home/moi/.claude/local/claude"], candidates);
    }

    [Fact]
    public void WindowsUsesPathextButNotPowerShellShims()
    {
        var fs = new FakeSystem(windows: true);
        fs.Variables["PATH"] = @"C:\Outils;""C:\Program Files\nodejs""";
        fs.Variables["PATHEXT"] = ".COM;.EXE;.BAT;.CMD;.PS1";
        fs.Variables["APPDATA"] = @"C:\Users\moi\AppData\Roaming";
        fs.Files.UnionWith([@"C:\Users\moi\AppData\Roaming\npm\codex.cmd", @"C:\Users\moi\AppData\Roaming\npm\codex.ps1", @"C:\Outils\CODEX.EXE"]);
        var codex = AgentCliCatalog.BuiltIn.Find("codex")!;
        var candidates = fs.Detector().FindCandidates(codex);
        Assert.Equal([@"C:\Outils\codex.EXE", @"C:\Users\moi\AppData\Roaming\npm\codex.CMD"], candidates);
    }

    [Fact]
    public async Task MultipleInstallationsAreReportedWithVersionAndOrigin()
    {
        var fs = new FakeSystem(windows: false);
        fs.Variables["PATH"] = "/home/moi/.nvm/versions/node/v22/bin:/home/moi/.local/bin";
        fs.Files.UnionWith(["/home/moi/.nvm/versions/node/v22/bin/claude", "/home/moi/.local/bin/claude"]);
        fs.Results["/home/moi/.nvm/versions/node/v22/bin/claude"] = new(0, "2.0.10 (Claude Code)\n", "", false);
        fs.Results["/home/moi/.local/bin/claude"] = new(0, "2.1.332 (Claude Code)\n", "", false);

        var d = await fs.Detector().DetectAsync(Claude);

        Assert.True(d.Installed);
        Assert.True(d.HasMultiple);
        Assert.Equal(InstallKind.Npm, d.Installations[0].Origin);
        Assert.Equal("2.0.10", d.Installations[0].Version!.ToString());
        Assert.Equal(InstallKind.Native, d.Installations[1].Origin);
        Assert.Equal("2.1.332 (Claude Code)", d.Installations[1].VersionText);
        Assert.All(d.Installations, i => Assert.True(i.Identified));
        // Seule la commande de version est lancée : ni installation, ni connexion, ni session.
        Assert.All(fs.Launched, l => Assert.EndsWith(" --version", l));
    }

    [Fact]
    public async Task ForcedPathComesFirstAndMissingForcedPathIsExplained()
    {
        var fs = new FakeSystem(windows: false);
        fs.Variables["PATH"] = "/usr/bin";
        fs.Files.UnionWith(["/usr/bin/claude", "/opt/claude/claude"]);
        var d = await fs.Detector().DetectAsync(Claude, "/opt/claude/claude");
        Assert.Equal("/opt/claude/claude", d.Selected!.Path);
        Assert.True(d.Selected.IsForced);
        Assert.Equal(InstallKind.SystemPackage, d.Installations[1].Origin);

        var missing = await fs.Detector().DetectAsync(Claude, "/introuvable/claude");
        Assert.True(missing.Selected!.Missing);
        Assert.Contains("n'existe pas", missing.Selected.Error);
        Assert.True(missing.Installed); // /usr/bin/claude reste détecté, mais n'est pas celui qu'impose le réglage.
        Assert.DoesNotContain(fs.Launched, l => l.StartsWith("/introuvable"));
    }

    [Fact]
    public async Task SymlinkTargetGivesOrigin()
    {
        var fs = new FakeSystem(windows: false);
        fs.Variables["PATH"] = "/home/moi/.local/bin";
        fs.Files.Add("/home/moi/.local/bin/aider");
        fs.Links["/home/moi/.local/bin/aider"] = "/home/moi/.local/share/uv/tools/aider-chat/bin/aider";
        fs.Results["/home/moi/.local/bin/aider"] = new(0, "aider 0.86.1", "", false);
        var d = await fs.Detector().DetectAsync(AgentCliCatalog.BuiltIn.Find("aider")!);
        Assert.Equal(InstallKind.Uv, d.Selected!.Origin);
        Assert.Equal("/home/moi/.local/share/uv/tools/aider-chat/bin/aider", d.Selected.ResolvedPath);
    }

    [Fact]
    public async Task UnknownOriginIsNotGuessed()
    {
        var fs = new FakeSystem(windows: true);
        fs.Variables["PATH"] = @"D:\mes-outils";
        fs.Files.Add(@"D:\mes-outils\gemini.exe");
        var d = await fs.Detector().DetectAsync(AgentCliCatalog.BuiltIn.Find("gemini")!);
        Assert.Equal(InstallKind.Unknown, d.Selected!.Origin);
    }

    [Fact]
    public async Task ErrorsAndTimeoutsStayPerInstallation()
    {
        var fs = new FakeSystem(windows: false);
        fs.Variables["PATH"] = "/a:/b:/c";
        fs.Files.UnionWith(["/a/codex", "/b/codex", "/c/codex"]);
        fs.Results["/a/codex"] = new(-1, "", "", TimedOut: true);
        fs.Results["/b/codex"] = new(2, "", "erreur", false);
        fs.Results["/c/codex"] = new(0, "codex-cli 0.63.0", "", false);
        var d = await fs.Detector().DetectAsync(AgentCliCatalog.BuiltIn.Find("codex")!);
        // L'installation utilisable passe devant celles en erreur ; les erreurs restent consultables.
        Assert.Equal("/c/codex", d.Selected!.Path);
        Assert.Contains(d.Installations, i => i.Path == "/a/codex" && i.Error!.Contains("n'a pas répondu"));
        Assert.Contains(d.Installations, i => i.Path == "/b/codex" && i.Error!.Contains("code 2"));
    }

    [Fact]
    public async Task LaunchFailureIsReportedNotThrown()
    {
        var fs = new FakeSystem(windows: false) { Throw = new System.ComponentModel.Win32Exception("Permission refusée") };
        fs.Variables["PATH"] = "/x";
        fs.Files.Add("/x/codex");
        var d = await fs.Detector().DetectAsync(AgentCliCatalog.BuiltIn.Find("codex")!);
        Assert.Contains("Permission refusée", d.Selected!.Error);
    }

    [Fact]
    public async Task FailingVersionCommandOutputIsNotTakenForAVersion()
    {
        var fs = new FakeSystem(windows: false);
        fs.Variables["PATH"] = "/x";
        fs.Files.Add("/x/codex");
        fs.Results["/x/codex"] = new(127, "", "node: error while loading shared libraries: libatomic.so.1 2.0.1", false);
        var s = (await fs.Detector().DetectAsync(AgentCliCatalog.BuiltIn.Find("codex")!)).Selected!;
        Assert.Null(s.VersionText);
        Assert.Null(s.Version);
        Assert.StartsWith("La commande de version a échoué (code 127) : node: error", s.Error);
    }

    [Fact]
    public async Task AmbiguousNameIsNotConfirmedWithoutIdentification()
    {
        var fs = new FakeSystem(windows: false);
        fs.Variables["PATH"] = "/usr/bin";
        fs.Files.Add("/usr/bin/goose");
        fs.Results["/usr/bin/goose"] = new(0, "goose version v3.20.0", "", false);
        var d = await fs.Detector().DetectAsync(AgentCliCatalog.BuiltIn.Find("goose")!);
        Assert.False(d.Selected!.Identified);
        Assert.Equal("3.20.0", d.Selected.Version!.ToString());

        var identified = Entry("""{ "id": "x", "name": "X", "publisher": "p", "docsUrl": "https://x.org", "executables": ["goose"], "ambiguousName": true, "identifyPattern": "agent x" }""");
        fs.Results["/usr/bin/goose"] = new(0, "Agent X 1.0.0", "", false);
        Assert.True((await fs.Detector().DetectAsync(identified)).Selected!.Identified);
    }

    [Fact]
    public async Task NothingFoundMeansNotInstalled()
    {
        var fs = new FakeSystem(windows: false);
        fs.Variables["PATH"] = "/usr/bin";
        var d = await fs.Detector().DetectAsync(Claude);
        Assert.False(d.Installed);
        Assert.Null(d.Selected);
        Assert.Empty(fs.Launched);
    }

    [Fact]
    public void ExpandHandlesHomeAndVariables()
    {
        var win = new FakeSystem(windows: true);
        win.Variables["USERPROFILE"] = @"C:\Users\moi";
        Assert.Equal(@"C:\Users\moi\.local\bin", win.Detector().Expand(@"%USERPROFILE%\.local\bin"));
        Assert.Equal(@"%INCONNUE%\x", win.Detector().Expand(@"%INCONNUE%\x"));
        var linux = new FakeSystem(windows: false);
        Assert.Equal("/home/moi/.claude/local", linux.Detector().Expand("~/.claude/local"));
    }
}
