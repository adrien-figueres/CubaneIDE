using System.Text;
using System.Text.Json;
using Cubane.Core.Agents;
using Cubane.Core.Agents.Catalog;
using SemanticVersion = Cubane.Core.Versioning.SemanticVersion;

namespace Cubane.Core.Tests;

/// <summary>Test ignoré sauf si CUBANE_VALIDATE_CLI=1 (lancé par tools/wsl-validate-cli.sh).</summary>
public sealed class CliValidationFactAttribute : FactAttribute
{
    public CliValidationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CUBANE_VALIDATE_CLI") != "1")
            Skip = "Validation réelle des installations : lancer tools/wsl-validate-cli.sh (installe de vrais outils).";
    }
}

/// <summary>
/// Validation réelle (ADR 0010) d'une méthode d'installation sur ce système, avec le code de Cubane.Core :
/// installation d'une version précédente → détection (chemin, version, origine) → recherche de mise à jour (réseau) →
/// mise à jour avec le gestionnaire détecté → nouvelle détection → nouvelle recherche (« À jour »).
/// Les commandes sont celles des plans de Cubane, lancées sans terminal (le terminal externe n'en est que l'hôte).
/// </summary>
public class CliInstallValidation
{
    private static readonly HttpClient Http = new();

    [CliValidationFact]
    public async Task InstallDetectUpdateRedetect()
    {
        var os = AgentCliCatalog.CurrentOs;
        var filter = (Environment.GetEnvironmentVariable("CUBANE_VALIDATE_CLI_IDS") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        var targets = AgentCliCatalog.BuiltIn.Entries
            .SelectMany(e => e.InstallMethods.Where(m => m.Kind is InstallKind.Npm or InstallKind.Uv or InstallKind.Pipx).Select(m => (Entry: e, Method: m)))
            .Where(t => filter.Count == 0 || filter.Contains($"{t.Entry.Id}:{t.Method.Kind.ToString().ToLowerInvariant()}"))
            .ToList();
        Assert.NotEmpty(targets);

        var report = new StringBuilder($"# Validation des installations — {DateTimeOffset.Now:yyyy-MM-dd HH:mm} — {os}\n\n");
        report.AppendLine("| Outil | Méthode | Résultat | Détails |").AppendLine("|---|---|---|---|");
        var failures = new List<string>();
        foreach (var (entry, method) in targets)
        {
            var log = new List<string>();
            string verdict;
            try
            {
                verdict = await ValidateAsync(entry, method with { ValidatedOn = [os] }, os, log) ? "validée" : "ÉCHEC";
            }
            catch (Exception ex)
            {
                log.Add("exception : " + ex.Message);
                verdict = "ÉCHEC";
            }
            if (verdict != "validée")
                failures.Add($"{entry.Id}:{method.Kind}");
            report.AppendLine($"| {entry.Id} | {method.Kind} ({method.Package}) | {verdict} | {string.Join(" ; ", log).Replace("|", "/").Replace("\n", " ")} |");
            await File.WriteAllTextAsync(Environment.GetEnvironmentVariable("CUBANE_VALIDATION_REPORT") ?? "rapport-validation.md", report.ToString());
        }
        // Le rapport sert à renseigner « validatedOn » dans le catalogue ; un échec n'empêche pas les autres validations.
        Assert.True(failures.Count < targets.Count, "Aucune méthode validée : " + string.Join(", ", failures));
    }

    private static async Task<bool> ValidateAsync(AgentCliEntry entry, InstallMethodInfo method, string os, List<string> log)
    {
        var detector = new AgentCliDetector();
        var checker = new AgentCliUpdateChecker();
        var validatedEntry = entry with { InstallMethods = entry.InstallMethods.Select(m => m.Kind == method.Kind ? method : m).ToList() };

        await UninstallAsync(method);
        var (older, latest) = await PreviousAndLatestAsync(method);
        log.Add($"versions publiées : {older} puis {latest}");

        var install = AgentCliOperations.PlanInstall(validatedEntry, method, os, version: older);
        if (install.Plan is null)
            return Fail(log, "plan d'installation refusé : " + install.Refusal);
        if (!await RunAsync(install.Plan, log))
            return false;

        var first = await detector.DetectAsync(validatedEntry);
        var installed = first.Installations.FirstOrDefault(i => i.Error is null && i.Origin == method.Kind);
        if (installed is null)
            return Fail(log, "non détecté après installation : " + Describe(first));
        log.Add($"détecté {installed.Path} « {installed.VersionText} » origine {installed.Origin}" + (installed.Identified ? "" : " (non identifié)"));
        if (installed.Version?.ToString() != older)
            return Fail(log, $"version détectée {installed.Version} au lieu de {older}");

        var check = await checker.CheckAsync(validatedEntry, installed);
        log.Add($"recherche : {check.State} ({check.LatestVersion})");
        if (check.State != CliVersionState.UpdateAvailable)
            return Fail(log, "mise à jour non signalée : " + check.Message);

        var update = AgentCliOperations.PlanUpdate(validatedEntry, installed, os);
        if (update.Plan is null)
            return Fail(log, "plan de mise à jour refusé : " + update.Refusal);
        if (!await RunAsync(update.Plan, log))
            return false;

        var second = await detector.DetectAsync(validatedEntry);
        var result = AgentCliOperations.Evaluate(update.Plan, first, second);
        log.Add($"après mise à jour : {result.Outcome} — {second.Installations.FirstOrDefault(i => i.Path == installed.Path)?.VersionText}");
        if (result.Outcome != CliOperationOutcome.Succeeded)
            return Fail(log, result.Message);

        var updated = second.Installations.First(i => i.Path == installed.Path);
        var again = await checker.CheckAsync(validatedEntry, updated);
        log.Add($"nouvelle recherche : {again.State}");
        return again.State == CliVersionState.UpToDate || Fail(log, again.Message);
    }

    private static bool Fail(List<string> log, string message)
    {
        log.Add(message);
        return false;
    }

    private static string Describe(AgentCliDetection d) =>
        d.Installations.Count == 0 ? "aucune installation" : string.Join(", ", d.Installations.Select(i => $"{i.Path} [{i.Origin}] {i.Error}"));

    private static async Task<bool> RunAsync(CliOperationPlan plan, List<string> log)
    {
        var r = await CliProcess.RunAsync(plan.Manager, plan.Arguments, TimeSpan.FromMinutes(10));
        log.Add($"« {plan.DisplayCommand} » → code {r.ExitCode}");
        if (r.ExitCode == 0 && !r.TimedOut)
            return true;
        var tail = (r.StandardError + r.StandardOutput).Trim();
        return Fail(log, tail.Length > 300 ? tail[^300..] : tail);
    }

    private static async Task UninstallAsync(InstallMethodInfo method)
    {
        IReadOnlyList<string> args = method.Kind switch
        {
            InstallKind.Npm => ["uninstall", "--global", method.Package!],
            InstallKind.Uv => ["tool", "uninstall", method.Package!],
            _ => ["uninstall", method.Package!],
        };
        var manager = Cubane.Core.Terminal.ShellResolver.FindOnPath(method.Kind switch { InstallKind.Npm => "npm", InstallKind.Uv => "uv", _ => "pipx" });
        if (manager is not null)
            await CliProcess.RunAsync(manager, args, TimeSpan.FromMinutes(5));
        // Même exécutable par un autre gestionnaire (aider par uv et par pipx) : on libère ~/.local/bin.
        if ((method.Kind is InstallKind.Uv or InstallKind.Pipx) && Cubane.Core.Terminal.ShellResolver.FindOnPath(method.Kind == InstallKind.Uv ? "pipx" : "uv") is { } other)
            await CliProcess.RunAsync(other, method.Kind == InstallKind.Uv ? ["uninstall", method.Package!] : ["tool", "uninstall", method.Package!], TimeSpan.FromMinutes(5));
    }

    /// <summary>Dernière version stable publiée et la version stable qui la précède.</summary>
    private static async Task<(string Older, string Latest)> PreviousAndLatestAsync(InstallMethodInfo method)
    {
        List<SemanticVersion> versions;
        string latestText;
        if (method.Kind == InstallKind.Npm)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, AgentCliUpdateChecker.MetadataUrl(InstallKind.Npm, method.Package!));
            request.Headers.Accept.ParseAdd("application/vnd.npm.install-v1+json");
            using var response = await Http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            latestText = doc.RootElement.GetProperty("dist-tags").GetProperty("latest").GetString()!;
            versions = doc.RootElement.GetProperty("versions").EnumerateObject().Select(p => p.Name).Select(Parse).OfType<SemanticVersion>().ToList();
        }
        else
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(AgentCliUpdateChecker.MetadataUrl(InstallKind.Uv, method.Package!)));
            latestText = AgentCliUpdateChecker.NormalizePep440(doc.RootElement.GetProperty("info").GetProperty("version").GetString()!);
            versions = doc.RootElement.GetProperty("releases").EnumerateObject()
                .Where(p => p.Value.GetArrayLength() > 0)
                .Select(p => Parse(AgentCliUpdateChecker.NormalizePep440(p.Name))).OfType<SemanticVersion>().ToList();
        }
        var latest = SemanticVersion.Parse(latestText);
        var older = versions.Where(v => !v.IsPrerelease && v.CompareTo(latest) < 0).Max()
            ?? throw new InvalidOperationException("aucune version stable antérieure publiée");
        return (older.ToString(), latest.ToString());
    }

    private static SemanticVersion? Parse(string text) => SemanticVersion.TryParse(text, out var v) ? v : null;
}
