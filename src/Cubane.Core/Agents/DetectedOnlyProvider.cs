using System.Runtime.CompilerServices;
using Cubane.Core.Terminal;

namespace Cubane.Core.Agents;

/// <summary>
/// CLI détectée mais pas encore intégrée (Codex, Gemini…). Cubane affiche sa présence et sa version,
/// et indique clairement que les sessions ne sont pas disponibles plutôt que de les simuler.
/// </summary>
public sealed class DetectedOnlyProvider(string id, string displayName, string command, string installHint, Func<string?>? configuredExecutable = null)
    : IAgentProvider
{
    public string Id => id;
    public string DisplayName => displayName;
    public bool IsIntegrated => false;
    public AgentCapabilities Capabilities => AgentCapabilities.None;
    public string InstallHint => installHint;

    public string UsageNotice =>
        $"L'intégration de {displayName} n'est pas encore disponible dans Cubane. La CLI reste utilisable dans le terminal ; " +
        "ses conditions d'usage, limites et éventuels coûts dépendent de votre compte chez le fournisseur.";

    public static DetectedOnlyProvider Codex(Func<string?>? configured = null) =>
        new("codex", "Codex (OpenAI)", "codex", "Installez la CLI Codex selon la documentation officielle d'OpenAI.", configured);

    public static DetectedOnlyProvider Gemini(Func<string?>? configured = null) =>
        new("gemini", "Gemini CLI (Google)", "gemini", "Installez Gemini CLI selon la documentation officielle de Google.", configured);

    public Task<ProviderDetection> DetectAsync(CancellationToken ct = default)
    {
        var configured = configuredExecutable?.Invoke();
        return Task.Run(() => DetectCoreAsync(configured, ct), ct);
    }

    private async Task<ProviderDetection> DetectCoreAsync(string? configured, CancellationToken ct)
    {
        var executable = !string.IsNullOrWhiteSpace(configured) ? (File.Exists(configured) ? configured : null) : ShellResolver.FindOnPath(command);
        if (executable is null)
            return ProviderDetection.NotInstalled;

        try
        {
            var result = await CliProcess.RunAsync(executable, ["--version"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                // La sortie d'une commande en échec est un message d'erreur, jamais une version.
                var detail = (result.StandardError + "\n" + result.StandardOutput).Trim().Split('\n')[0].Trim();
                return new ProviderDetection
                {
                    Installed = true,
                    ExecutablePath = executable,
                    VersionFailed = true,
                    Error = $"« {executable} --version » a échoué (code {result.ExitCode})" + (detail.Length > 0 ? $" : {detail}" : "."),
                };
            }

            var version = result.StandardOutput.Trim().Split('\n')[0].Trim();
            return new ProviderDetection
            {
                Installed = true,
                ExecutablePath = executable,
                Version = version.Length > 0 ? version : null,
                Error = $"{displayName} est installé mais son intégration n'est pas encore disponible dans Cubane.",
            };
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            return new ProviderDetection { Installed = true, ExecutablePath = executable, Error = $"Impossible de lancer {executable} : {ex.Message}" };
        }
    }

    public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) => null;

    public async IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        yield return new AgentErrorEvent($"Les sessions {displayName} ne sont pas encore prises en charge par Cubane.", "not_integrated");
    }
}
