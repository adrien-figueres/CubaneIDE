using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Cubane.Core.Terminal;

namespace Cubane.Core.Agents.Codex;

/// <summary>
/// Intégration de Codex (OpenAI) via sa CLI officielle en mode non interactif (« codex exec --json »).
/// Chaque message lance un processus ; la conversation est poursuivie avec « codex exec resume &lt;id&gt; ».
/// Le message est transmis sur l'entrée standard (argument « - »), jamais dans la ligne de commande.
/// </summary>
public sealed class CodexProvider(Func<string?>? configuredExecutable = null) : IAgentProvider
{
    public const string ProviderId = "codex";

    /// <summary>La version installée sait reprendre une conversation (« codex exec resume »).</summary>
    public const string FeatureResume = "resume";

    public const string ModeReadOnly = "read-only";
    public const string ModeWorkspaceWrite = "workspace-write";
    public const string ModeApproveForMe = "approve-for-me";

    /// <summary>
    /// Modes proposés. « danger-full-access » et « --dangerously-bypass-approvals-and-sandbox » ne sont volontairement
    /// pas proposés : ils retirent le bac à sable. En mode non interactif, Codex refuse de lui-même les actions qui
    /// demanderaient une approbation.
    /// </summary>
    private static readonly PermissionModeInfo[] KnownModes =
    [
        new(ModeReadOnly, "Lecture seule", "Codex lit le projet et répond sans modifier de fichier ; ses commandes s'exécutent dans un bac à sable en lecture seule."),
        new(ModeWorkspaceWrite, "Modifier le projet", "Codex peut modifier les fichiers du dossier de travail et y lancer des commandes, dans un bac à sable (réseau coupé par défaut). Ce qui demanderait une approbation est refusé."),
        new(ModeApproveForMe, "Automatique (Codex décide)", "Les demandes d'approbation sont examinées automatiquement par Codex, avec le bac à sable « modifier le projet ». Vérifiez sa documentation avant usage.", IsDangerous: true),
    ];

    public string Id => ProviderId;
    public string DisplayName => "Codex (OpenAI)";
    public bool IsIntegrated => true;

    public AgentCapabilities Capabilities =>
        AgentCapabilities.Streaming | AgentCapabilities.Resume | AgentCapabilities.Interrupt | AgentCapabilities.PermissionModes
        | AgentCapabilities.ModelSelection | AgentCapabilities.AuthStatus;

    public string InstallHint =>
        "Installez la CLI Codex selon la documentation officielle d'OpenAI (par exemple « npm install -g @openai/codex »), puis cliquez sur « Vérifier ». " +
        "Vous pouvez aussi indiquer le chemin de l'exécutable dans les paramètres des agents.";

    public string UsageNotice =>
        "Codex utilise le compte avec lequel vous vous êtes connecté : compte ChatGPT (usage décompté des limites de votre abonnement) " +
        "ou clé API OpenAI (facturée à l'usage). Codex indique les jetons consommés mais pas de coût. Cubane ne stocke aucun identifiant.";

    public Task<ProviderDetection> DetectAsync(CancellationToken ct = default)
    {
        var configured = configuredExecutable?.Invoke();
        return Task.Run(() => DetectCoreAsync(configured, ct), ct);
    }

    private async Task<ProviderDetection> DetectCoreAsync(string? configured, CancellationToken ct)
    {
        var executable = FindExecutable(configured);
        if (executable is null)
            return ProviderDetection.NotInstalled;

        string version;
        try
        {
            var v = await CliProcess.RunAsync(executable, ["--version"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            if (v.ExitCode != 0)
            {
                var detail = (v.StandardError + "\n" + v.StandardOutput).Trim().Split('\n')[0].Trim();
                return new ProviderDetection { Installed = true, ExecutablePath = executable, VersionFailed = true,
                    Error = $"« {executable} --version » a échoué (code {v.ExitCode})" + (detail.Length > 0 ? $" : {detail}" : ".") };
            }
            version = ParseVersion(v.StandardOutput);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            return new ProviderDetection { Installed = true, ExecutablePath = executable, Error = $"Impossible de lancer {executable} : {ex.Message}" };
        }

        // Les options réellement disponibles sont lues dans l'aide de la version installée.
        var help = await CliProcess.RunAsync(executable, ["exec", "--help"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        var helpText = help.StandardOutput;
        if (help.ExitCode != 0 || !helpText.Contains("--json", StringComparison.Ordinal) || !helpText.Contains("--sandbox", StringComparison.Ordinal))
        {
            return new ProviderDetection
            {
                Installed = true, ExecutablePath = executable, Version = version,
                Error = "Cette version de Codex ne propose pas le mode non interactif avec flux JSON (« codex exec --json ») requis par Cubane. Mettez-la à jour.",
            };
        }

        var warnings = new List<string>();
        var features = new HashSet<string>(StringComparer.Ordinal);
        if (helpText.Contains("resume", StringComparison.Ordinal))
            features.Add(FeatureResume);
        else
            warnings.Add("Cette version de Codex ne sait pas reprendre une conversation : chaque message repartira sans le contexte des précédents. Mettez-la à jour.");

        if (helpText.Contains("--add-dir", StringComparison.Ordinal))
            features.Add(AgentFeatures.AdditionalDirectories);
        if (helpText.Contains("--image", StringComparison.Ordinal))
            features.Add(AgentFeatures.Images);

        var modes = KnownModes.Where(m => m.Id != ModeApproveForMe || helpText.Contains("--approve-for-me", StringComparison.Ordinal)).ToList();

        var models = await DetectModelsAsync(executable, ct).ConfigureAwait(false);
        if (models.Count == 0)
            warnings.Add("Codex n'a pas fourni la liste de ses modèles : choisissez « Par défaut » ou indiquez un identifiant avec « Autre… ».");

        var (auth, authDetail) = await DetectAuthAsync(executable, ct).ConfigureAwait(false);
        var keys = new[] { "OPENAI_API_KEY", "CODEX_API_KEY" }.Where(n => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(n))).ToList();
        if (keys.Count > 0)
            warnings.Add($"Variable(s) d'environnement définie(s) : {string.Join(", ", keys)}. Codex peut s'en servir à la place de votre compte ChatGPT, avec une facturation à l'usage.");

        return new ProviderDetection
        {
            Installed = true,
            ExecutablePath = executable,
            Version = version,
            Auth = auth,
            AuthDetail = authDetail,
            PermissionModes = modes,
            Warnings = warnings,
            Features = features,
            Models = models,
        };
    }

    /// <summary>« codex-cli 0.172.0 » → « 0.172.0 ».</summary>
    internal static string ParseVersion(string output)
    {
        var first = output.Trim().Split('\n')[0].Trim();
        return first.StartsWith("codex-cli ", StringComparison.OrdinalIgnoreCase) ? first["codex-cli ".Length..].Trim() : first;
    }

    private static async Task<IReadOnlyList<ModelChoice>> DetectModelsAsync(string executable, CancellationToken ct)
    {
        try
        {
            // « --bundled » : catalogue livré avec la CLI, sans accès réseau.
            var result = await CliProcess.RunAsync(executable, ["debug", "models", "--bundled"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            return result.ExitCode == 0 ? ParseModels(result.StandardOutput) : [];
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return [];
        }
    }

    /// <summary>
    /// Lit le catalogue de « codex debug models » : modèles visibles (<c>visibility</c> = « list »), triés par priorité.
    /// Les identifiants que Cubane ne pourrait pas transmettre tels quels sont écartés.
    /// </summary>
    internal static IReadOnlyList<ModelChoice> ParseModels(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
                return [];
            var list = new List<(int Priority, ModelChoice Choice)>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in models.EnumerateArray())
            {
                if (m.ValueKind != JsonValueKind.Object || Text(m, "slug") is not { Length: > 0 } slug
                    || Text(m, "visibility") is { } visibility && visibility != "list"
                    || AgentModelCatalog.Validate(slug) is not null || !seen.Add(slug))
                    continue;
                var label = Text(m, "display_name") is { Length: > 0 } name ? name : slug;
                var description = Text(m, "description") is { Length: > 0 } d ? $"{d} ({slug}, description fournie par Codex)" : slug;
                var priority = m.TryGetProperty("priority", out var p) && p.TryGetInt32(out var n) ? n : int.MaxValue;
                list.Add((priority, new ModelChoice(slug, label, description)));
            }
            return list.OrderBy(x => x.Priority).Select(x => x.Choice).ToList();
        }
        catch (JsonException)
        {
            return [];
        }

        static string? Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static async Task<(AuthState, string?)> DetectAuthAsync(string executable, CancellationToken ct)
    {
        try
        {
            var result = await CliProcess.RunAsync(executable, ["login", "status"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            return result.TimedOut ? (AuthState.Unknown, "État de connexion non disponible") : ParseLoginStatus(result.ExitCode, result.StandardOutput + "\n" + result.StandardError);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return (AuthState.Unknown, "État de connexion non disponible avec cette version");
        }
    }

    /// <summary>
    /// Interprète « codex login status » (code 0 = connecté). Seule la méthode est retenue : la sortie peut contenir
    /// un extrait de clé API, qui n'est jamais affiché ni conservé.
    /// </summary>
    internal static (AuthState State, string Detail) ParseLoginStatus(int exitCode, string output)
    {
        if (exitCode != 0)
            return (AuthState.LoggedOut, "Non connecté");
        if (output.Contains("ChatGPT", StringComparison.OrdinalIgnoreCase))
            return (AuthState.LoggedIn, "Connecté avec un compte ChatGPT (abonnement)");
        if (output.Contains("API key", StringComparison.OrdinalIgnoreCase))
            return (AuthState.LoggedIn, "Connecté avec une clé API OpenAI (facturation à l'usage)");
        if (output.Contains("access token", StringComparison.OrdinalIgnoreCase))
            return (AuthState.LoggedIn, "Connecté avec un jeton d'accès");
        return (AuthState.LoggedIn, "Connecté");
    }

    public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) =>
        detection.ExecutablePath is null ? null : (detection.ExecutablePath, ["login"]);

    public async IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (detection.ExecutablePath is null || !detection.IsUsable)
        {
            yield return new AgentErrorEvent(detection.Error ?? "Codex n'est pas installé ou n'a pas été détecté.", "not_installed");
            yield break;
        }
        if (AgentModelCatalog.Validate(request.Model) is { } modelError)
        {
            yield return new AgentErrorEvent($"Modèle « {request.Model!.Trim()} » refusé : {modelError}", "invalid_model");
            yield break;
        }
        if (request.ResumeSessionId is { } resumeId && !IsValidSessionId(resumeId))
        {
            yield return new AgentErrorEvent($"Identifiant de conversation Codex invalide : « {resumeId} ».", "invalid_session");
            yield break;
        }

        var mode = EffectiveMode(request.PermissionMode, detection);
        var arguments = BuildArguments(request, detection);
        var startInfo = CliProcess.CreateStartInfo(detection.ExecutablePath, arguments, request.WorkingDirectory);
        var completion = new TaskCompletionSource<(int ExitCode, string StandardError)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopwatch = Stopwatch.StartNew();
        var parser = new CodexStreamParser(AgentModelCatalog.Normalize(request.Model), mode, detection.Version, () => stopwatch.ElapsedMilliseconds);

        if (request.ResumeSessionId is not null && !detection.Features.Contains(FeatureResume))
            yield return new AgentNoticeEvent("Cette version de Codex ne sait pas reprendre la conversation : le message est envoyé sans le contexte précédent.");

        var lines = CliProcess.StreamLinesAsync(startInfo, PromptText(request), completion, ct).GetAsyncEnumerator(ct);
        await using (lines)
        {
            while (true)
            {
                bool hasLine;
                AgentErrorEvent? streamError = null;
                try
                {
                    hasLine = await lines.MoveNextAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
                {
                    hasLine = false;
                    streamError = new AgentErrorEvent($"Erreur d'exécution de Codex : {ex.Message}", "process_error");
                }
                if (streamError is not null)
                {
                    yield return streamError;
                    yield break;
                }
                if (!hasLine)
                    break;

                foreach (var e in parser.Parse(lines.Current))
                    yield return e;
            }
        }

        var (exitCode, stderr) = await completion.Task.ConfigureAwait(false);
        if (ct.IsCancellationRequested)
        {
            // Sortie d'erreur jointe : seule trace d'une CLI arrêtée alors qu'elle n'avait encore rien transmis.
            yield return new AgentNoticeEvent(TurnActivity.InterruptedNotice(stderr));
            yield break;
        }
        if (!parser.SawTurnEnd || (exitCode != 0 && !parser.SawTurnFailure))
        {
            var detail = string.IsNullOrWhiteSpace(stderr) ? "aucun message d'erreur" : LastLines(stderr, 20);
            yield return new AgentErrorEvent($"Codex s'est terminé avec le code {exitCode} : {detail}", "exit_code");
        }
    }

    /// <summary>Mode transmis : un mode connu et proposé par la version installée, sinon lecture seule.</summary>
    internal static string EffectiveMode(string? requested, ProviderDetection detection)
    {
        var available = detection.PermissionModes.Count > 0 ? detection.PermissionModes : KnownModes;
        return available.FirstOrDefault(m => m.Id == requested)?.Id ?? ModeReadOnly;
    }

    /// <summary>
    /// Nouvelle conversation : <c>exec [mode] --json --skip-git-repo-check [-m M] -</c>.
    /// Reprise : <c>exec [mode] resume --json --skip-git-repo-check [-m M] ID -</c> (le bac à sable se règle avant « resume »).
    /// « --skip-git-repo-check » : Cubane a déjà demandé l'autorisation du dossier, qui peut ne pas être un dépôt Git.
    /// </summary>
    internal static List<string> BuildArguments(AgentTurnRequest request, ProviderDetection detection)
    {
        var args = new List<string> { "exec" };
        var mode = EffectiveMode(request.PermissionMode, detection);
        if (mode == ModeApproveForMe)
            args.Add("--approve-for-me");
        else
            args.AddRange(["--sandbox", mode]);
        // Dossiers associés : options de « exec », placées avant « resume » comme le bac à sable.
        if (detection.Features.Contains(AgentFeatures.AdditionalDirectories))
            foreach (var folder in request.AdditionalDirectories)
                args.AddRange(["--add-dir", folder]);

        var resume = !string.IsNullOrWhiteSpace(request.ResumeSessionId) && detection.Features.Contains(FeatureResume);
        if (resume)
            args.Add("resume");
        args.AddRange(["--json", "--skip-git-repo-check"]);
        if (AgentModelCatalog.Normalize(request.Model) is { } model)
            args.AddRange(["--model", model]);
        // Images : « --image=CHEMIN », une par option. La forme « -i A B… » avalerait le « - » final (message sur l'entrée
        // standard). Option propre à « exec » comme à « exec resume », d'où sa place après « resume ».
        if (detection.Features.Contains(AgentFeatures.Images))
            foreach (var image in request.Images)
                args.Add("--image=" + image);
        if (resume)
            args.Add(request.ResumeSessionId!.Trim());
        args.Add("-");
        return args;
    }

    /// <summary>Texte transmis sur l'entrée standard ; une image envoyée seule est accompagnée d'une courte consigne.</summary>
    internal static string PromptText(AgentTurnRequest request) =>
        string.IsNullOrWhiteSpace(request.Prompt) && request.Images.Count > 0
            ? (request.Images.Count > 1 ? "Voici les images jointes." : "Voici l'image jointe.")
            : request.Prompt;

    /// <summary>Identifiant reçu de Codex (UUID en pratique) : caractères sûrs, jamais une option.</summary>
    internal static bool IsValidSessionId(string id)
    {
        var value = id.Trim();
        return value.Length is > 0 and <= 100 && !value.StartsWith('-')
            && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
    }

    private static string LastLines(string text, int count)
    {
        var lines = text.Trim().Split('\n');
        return string.Join('\n', lines.Skip(Math.Max(0, lines.Length - count))).Trim();
    }

    /// <summary>Cherche l'exécutable : chemin configuré, PATH, puis emplacements d'installation usuels.</summary>
    public static string? FindExecutable(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
            return File.Exists(configured) ? configured : null;

        var onPath = ShellResolver.FindOnPath("codex");
        if (onPath is not null)
            return onPath;

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] candidates = OperatingSystem.IsWindows()
            ? [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "codex.cmd")]
            : [Path.Combine(home, ".local", "bin", "codex"), Path.Combine(home, ".npm-global", "bin", "codex"), "/usr/local/bin/codex", "/opt/homebrew/bin/codex"];
        return candidates.FirstOrDefault(File.Exists);
    }
}
