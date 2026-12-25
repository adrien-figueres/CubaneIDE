using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Cubane.Core.Terminal;

namespace Cubane.Core.Agents.ClaudeCode;

/// <summary>
/// Intégration de Claude Code via sa CLI officielle en mode non interactif (« -p », flux JSON).
/// Chaque message lance un processus ; la conversation est poursuivie avec « --resume ».
/// </summary>
public sealed partial class ClaudeCodeProvider(Func<string?>? configuredExecutable = null) : IAgentProvider
{
    public const string ProviderId = "claude-code";

    /// <summary>La version installée accepte « --permission-prompts none » (refus automatique des demandes).</summary>
    public const string FeaturePermissionPrompts = "permission-prompts";
    /// <summary>Texte de la réponse diffusé au fil de sa rédaction (« --include-partial-messages »).</summary>
    public const string FeaturePartialMessages = "partial-messages";
    /// <summary>Consigne ajoutée au prompt système (« --append-system-prompt »).</summary>
    public const string FeatureAppendSystemPrompt = "append-system-prompt";
    /// <summary>
    /// Message transmis en flux JSON sur l'entrée standard (« --input-format stream-json ») : seul moyen de joindre des
    /// images en mode « -p » (blocs « image » en base64, ADR 0017).
    /// </summary>
    public const string FeatureStreamJsonInput = "input-stream-json";
    public const string FeatureSubAgentInput = "subagent-input";
    public const string FeatureSubAgentText = "forward-subagent-text";

    /// <summary>
    /// Consigne qui invite l'agent à tenir sa liste d'étapes avec les outils prévus, pour que Cubane l'affiche comme un
    /// plan (ADR 0012). Sans elle, l'agent écrit le plus souvent sa liste en Markdown dans sa réponse.
    /// </summary>
    public const string TaskListHint =
        "L'utilisateur suit ton travail dans Cubane, qui affiche ta liste de tâches comme un plan. Dès qu'une demande comporte " +
        "trois étapes ou plus (par exemple plusieurs fichiers à créer ou à modifier), même si elles sont simples ou " +
        "indépendantes, commence par créer une tâche par étape avec TaskCreate (ou TodoWrite s'il est le seul disponible), " +
        "puis passe chacune à in_progress puis à completed avec TaskUpdate au fil du travail. N'écris pas de liste de cases " +
        "à cocher dans ta réponse. Pour une question ou une action unique, ne crée pas de tâches.";

    /// <summary>
    /// Libellés connus des modes d'autorisation. Seuls ceux que la version installée annonce sont proposés.
    /// « bypassPermissions » n'est volontairement pas proposé : il désactive toute vérification.
    /// </summary>
    private static readonly PermissionModeInfo[] KnownModes =
    [
        new("plan", "Plan (lecture seule)", "Claude analyse et propose un plan sans modifier de fichier ni lancer de commande."),
        new("manual", "Demander (refus en l'absence de réponse)", "Les actions qui exigent une approbation sont refusées : Cubane ne sait pas encore répondre aux demandes en cours de tour. Les refus sont listés à la fin du tour."),
        new("default", "Par défaut", "Comportement par défaut de Claude Code ; les actions nécessitant une approbation sont refusées."),
        new("dontAsk", "Ne pas demander", "Seuls les outils préautorisés (réglages Claude Code ou liste ci-dessous) sont utilisés ; le reste est refusé."),
        new("acceptEdits", "Accepter les modifications de fichiers", "Claude peut modifier les fichiers du projet ; les commandes restent refusées sauf si elles sont autorisées."),
        new("auto", "Automatique (Claude Code décide)", "Claude Code évalue lui-même le risque de chaque action. Vérifiez sa documentation avant usage.", IsDangerous: true),
    ];

    public string Id => ProviderId;
    public string DisplayName => "Claude Code";
    public bool IsIntegrated => true;

    public AgentCapabilities Capabilities =>
        AgentCapabilities.Streaming | AgentCapabilities.Resume | AgentCapabilities.Interrupt | AgentCapabilities.PermissionModes
        | AgentCapabilities.ToolAllowList | AgentCapabilities.CostReport | AgentCapabilities.ModelSelection | AgentCapabilities.AuthStatus;

    public string InstallHint =>
        "Installez Claude Code selon la documentation officielle d'Anthropic (installateur natif ou npm), puis cliquez sur « Vérifier ». " +
        "Vous pouvez aussi indiquer le chemin de l'exécutable dans les préférences (AgentExecutables).";

    public string UsageNotice =>
        "Claude Code utilise le compte avec lequel vous vous êtes connecté : abonnement Claude (usage décompté de vos limites) " +
        "ou compte API Anthropic (facturé à l'usage). Le coût affiché par Claude Code est une estimation en équivalent API. " +
        "Cubane ne stocke aucun identifiant.";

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

        var warnings = new List<string>();
        string? version;
        try
        {
            var v = await CliProcess.RunAsync(executable, ["--version"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            version = v.ExitCode == 0 ? v.StandardOutput.Trim().Split('\n')[0].Replace("(Claude Code)", string.Empty).Trim() : null;
            if (version is null)
                return new ProviderDetection { Installed = true, ExecutablePath = executable, VersionFailed = true,
                    Error = $"« {executable} --version » a échoué (code {v.ExitCode}) : {v.StandardError.Trim()}" };
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        {
            return new ProviderDetection { Installed = true, ExecutablePath = executable, Error = $"Impossible de lancer {executable} : {ex.Message}" };
        }

        // Les options réellement disponibles sont lues dans l'aide de la version installée.
        var help = await CliProcess.RunAsync(executable, ["--help"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        var helpText = help.StandardOutput;
        if (!helpText.Contains("stream-json", StringComparison.Ordinal) || !helpText.Contains("--print", StringComparison.Ordinal))
        {
            return new ProviderDetection
            {
                Installed = true, ExecutablePath = executable, Version = version,
                Error = "Cette version de Claude Code ne propose pas le mode non interactif avec flux JSON requis par Cubane. Mettez-la à jour.",
            };
        }

        var modes = ParsePermissionModes(helpText);
        var features = new HashSet<string>(StringComparer.Ordinal);
        if (helpText.Contains("--settings ", StringComparison.Ordinal))
            features.Add(FeatureSubAgentInput);
        if (helpText.Contains("--forward-subagent-text", StringComparison.Ordinal))
            features.Add(FeatureSubAgentText);
        if (helpText.Contains("--permission-prompts", StringComparison.Ordinal))
            features.Add(FeaturePermissionPrompts);
        else
            warnings.Add("Cette version ne permet pas de refuser explicitement les demandes d'autorisation ; une action en attente d'approbation pourrait bloquer le tour (utilisez le bouton Arrêter).");

        if (helpText.Contains("--append-system-prompt", StringComparison.Ordinal))
            features.Add(FeatureAppendSystemPrompt);
        if (helpText.Contains("--include-partial-messages", StringComparison.Ordinal))
            features.Add(FeaturePartialMessages);
        if (helpText.Contains("--add-dir", StringComparison.Ordinal))
            features.Add(AgentFeatures.AdditionalDirectories);
        if (helpText.Contains("--input-format", StringComparison.Ordinal))
        {
            features.Add(FeatureStreamJsonInput);
            features.Add(AgentFeatures.Images);
        }

        var (auth, authDetail) = await DetectAuthAsync(executable, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")))
            warnings.Add("La variable ANTHROPIC_API_KEY est définie : Claude Code peut l'utiliser à la place de votre abonnement, avec une facturation à l'usage.");
        var authVariables = CliProcess.PresentAuthAffectingVariables();
        if (authVariables.Count > 0)
            warnings.Add($"Variables d'environnement qui modifient l'authentification ou le serveur utilisé par Claude Code : {string.Join(", ", authVariables)}. " +
                         (CliProcess.LaunchedFromClaudeSession
                             ? "Cubane semble avoir été lancé depuis une session Claude qui les a définies : lancez Cubane normalement (menu Démarrer, raccourci ou terminal ordinaire)."
                             : "Vérifiez qu'elles sont voulues."));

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
        };
    }

    internal static IReadOnlyList<PermissionModeInfo> ParsePermissionModes(string helpText)
    {
        var match = PermissionModeChoicesRegex().Match(helpText);
        if (!match.Success)
            return [KnownModes[0]];
        var available = Regex.Matches(match.Groups[1].Value, "\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var modes = KnownModes.Where(m => available.Contains(m.Id)).ToList();
        // Les anciennes versions appellent « default » le mode qui devient « manual » ; on ne garde qu'un des deux.
        if (modes.Any(m => m.Id == "manual"))
            modes.RemoveAll(m => m.Id == "default");
        return modes;
    }

    private static async Task<(AuthState, string?)> DetectAuthAsync(string executable, CancellationToken ct)
    {
        try
        {
            var result = await CliProcess.RunAsync(executable, ["auth", "status", "--json"], TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
            using var json = JsonDocument.Parse(result.StandardOutput);
            var root = json.RootElement;
            var loggedIn = root.TryGetProperty("loggedIn", out var li) && li.ValueKind == JsonValueKind.True;
            var method = root.TryGetProperty("authMethod", out var m) ? m.GetString() : null;
            var provider = root.TryGetProperty("apiProvider", out var p) ? p.GetString() : null;
            var detail = loggedIn ? DescribeAuth(method, provider) : "Non connecté";
            return (loggedIn ? AuthState.LoggedIn : AuthState.LoggedOut, detail);
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Versions sans « auth status » : l'état sera connu au premier message.
            return (AuthState.Unknown, "État de connexion non disponible avec cette version");
        }
    }

    private static string DescribeAuth(string? method, string? provider)
    {
        var text = method switch
        {
            "claude.ai" or "claudeai" or "oauth" => "Connecté avec un compte Claude (abonnement)",
            "console" or "api_key" or "apiKey" => "Connecté avec un compte API Anthropic (facturation à l'usage)",
            null or "" => "Connecté",
            _ => $"Connecté ({method})",
        };
        return provider is null or "firstParty" ? text : $"{text} — fournisseur {provider}";
    }

    public (string Executable, IReadOnlyList<string> Arguments)? GetLoginCommand(ProviderDetection detection) =>
        detection.ExecutablePath is null ? null : (detection.ExecutablePath, ["auth", "login"]);

    public async IAsyncEnumerable<AgentEvent> RunTurnAsync(ProviderDetection detection, AgentTurnRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (detection.ExecutablePath is null || !detection.IsUsable)
        {
            yield return new AgentErrorEvent(detection.Error ?? "Claude Code n'est pas installé ou n'a pas été détecté.", "not_installed");
            yield break;
        }
        if (AgentModelCatalog.Validate(request.Model) is { } modelError)
        {
            yield return new AgentErrorEvent($"Modèle « {request.Model!.Trim()} » refusé : {modelError}", "invalid_model");
            yield break;
        }

        // Avec des images, le message part en flux JSON (blocs image en base64) ; sinon en texte brut, comme avant.
        string stdin;
        if (UsesStreamJsonInput(request, detection))
        {
            string? imageError = null;
            try
            {
                stdin = BuildStreamJsonInput(request);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                stdin = string.Empty;
                imageError = ex.Message;
            }
            if (imageError is not null)
            {
                yield return new AgentErrorEvent($"Image jointe illisible : {imageError}", "image");
                yield break;
            }
        }
        else
            stdin = request.Prompt;

        // Résumé de la réflexion : option absente de l'aide, d'où un repli si la version installée la refuse.
        var summaries = !ThinkingDisplayRejected.ContainsKey(VersionKey(detection));
        var sawResult = false;
        int exitCode;
        string stderr;
        while (true)
        {
            var startInfo = CliProcess.CreateStartInfo(detection.ExecutablePath, BuildArguments(request, detection, summaries), request.WorkingDirectory);
            // Outils de liste de tâches (TaskCreate/TaskUpdate), absents par défaut en mode « -p » ; une valeur déjà
            // définie par l'utilisateur est respectée, et une version qui ignore la variable n'en est pas affectée.
            if (!startInfo.Environment.ContainsKey(EnableTodoToolsVariable))
                startInfo.Environment[EnableTodoToolsVariable] = "1";
            var completion = new TaskCompletionSource<(int ExitCode, string StandardError)>(TaskCreationOptions.RunContinuationsAsynchronously);
            var lineCount = 0;

            // Le processus démarre au premier MoveNextAsync ; ses erreurs de lancement sont traitées dans la boucle.
            var lines = CliProcess.StreamLinesAsync(startInfo, stdin, completion, ct).GetAsyncEnumerator(ct);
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
                        streamError = new AgentErrorEvent($"Erreur d'exécution de Claude Code : {ex.Message}", "process_error");
                    }
                    if (streamError is not null)
                    {
                        yield return streamError;
                        yield break;
                    }
                    if (!hasLine)
                        break;

                    lineCount++;
                    foreach (var e in ClaudeCodeStreamParser.Parse(lines.Current, request.SubAgentInbox))
                    {
                        request.SubAgentInbox?.Observe(e);
                        if (e is TurnCompletedEvent)
                            sawResult = true;
                        yield return e;
                    }
                }
            }

            (exitCode, stderr) = await completion.Task.ConfigureAwait(false);
            if (ct.IsCancellationRequested)
            {
                // Sortie d'erreur jointe : seule trace d'une CLI arrêtée alors qu'elle n'avait encore rien transmis.
                yield return new AgentNoticeEvent(TurnActivity.InterruptedNotice(stderr));
                yield break;
            }
            // Option refusée avant tout travail (aucune sortie) : on relance le même tour sans elle, une seule fois.
            if (summaries && lineCount == 0 && IsThinkingDisplayRejection(exitCode, stderr))
            {
                ThinkingDisplayRejected[VersionKey(detection)] = true;
                summaries = false;
                yield return new AgentNoticeEvent(
                    "Cette version de Claude Code refuse l'option « --thinking-display » : le tour est relancé sans elle " +
                    "et la réflexion de l'agent ne sera pas affichée.");
                continue;
            }
            break;
        }

        if (!sawResult || (exitCode != 0 && !string.IsNullOrWhiteSpace(stderr)))
        {
            var detail = string.IsNullOrWhiteSpace(stderr) ? "aucun message d'erreur" : stderr.Trim();
            yield return new AgentErrorEvent($"Claude Code s'est terminé avec le code {exitCode} : {detail}", "exit_code");
        }
    }

    /// <summary>
    /// Variable qui rend disponibles les outils de liste de tâches en mode non interactif (constatée sur Claude Code
    /// 2.1.332, non documentée). L'agent reste libre de s'en servir ou non.
    /// </summary>
    public const string EnableTodoToolsVariable = "CLAUDE_CODE_ENABLE_TODO_TOOLS";

    /// <summary>
    /// Option qui fait transmettre un résumé de la réflexion (sinon les blocs « thinking » arrivent vides en mode
    /// « -p »). Absente de « --help » sur la version 2.1.332 : on ne peut pas la détecter, d'où le repli.
    /// </summary>
    public const string ThinkingDisplayOption = "--thinking-display";

    /// <summary>Exécutables (chemin et version) qui ont refusé <see cref="ThinkingDisplayOption"/>.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> ThinkingDisplayRejected = new(StringComparer.OrdinalIgnoreCase);

    private static string VersionKey(ProviderDetection detection) => $"{detection.ExecutablePath}|{detection.Version}";

    /// <summary>Message d'une CLI qui ne connaît pas l'option (« error: unknown option '--thinking-display' »…).</summary>
    internal static bool IsThinkingDisplayRejection(int exitCode, string stderr) =>
        exitCode != 0 && stderr.Contains(ThinkingDisplayOption, StringComparison.Ordinal)
        && (stderr.Contains("unknown option", StringComparison.OrdinalIgnoreCase)
            || stderr.Contains("invalid", StringComparison.OrdinalIgnoreCase)
            || stderr.Contains("unrecognized", StringComparison.OrdinalIgnoreCase)
            || stderr.Contains("not allowed", StringComparison.OrdinalIgnoreCase));

    /// <summary>Le message part en flux JSON : il y a des images et la version installée accepte ce format.</summary>
    internal static bool UsesStreamJsonInput(AgentTurnRequest request, ProviderDetection detection) =>
        request.Images.Count > 0 && detection.Features.Contains(FeatureStreamJsonInput);

    /// <summary>
    /// Message de l'utilisateur au format d'entrée « stream-json » : une ligne JSON avec les images (base64) puis le texte.
    /// Lève une exception si une image est illisible ou refusée par <see cref="AgentImages.Validate"/>.
    /// </summary>
    internal static string BuildStreamJsonInput(AgentTurnRequest request)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("type", "user");
            json.WriteStartObject("message");
            json.WriteString("role", "user");
            json.WriteStartArray("content");
            foreach (var image in request.Images)
            {
                if (AgentImages.Validate(image) is { } error)
                    throw new InvalidOperationException($"{Path.GetFileName(image)} : {error}");
                json.WriteStartObject();
                json.WriteString("type", "image");
                json.WriteStartObject("source");
                json.WriteString("type", "base64");
                json.WriteString("media_type", AgentImages.MediaType(image));
                json.WriteBase64String("data", File.ReadAllBytes(image));
                json.WriteEndObject();
                json.WriteEndObject();
            }
            if (!string.IsNullOrWhiteSpace(request.Prompt))
            {
                json.WriteStartObject();
                json.WriteString("type", "text");
                json.WriteString("text", request.Prompt);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
            json.WriteNull("parent_tool_use_id");
            json.WriteString("session_id", "default");
            json.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    internal static List<string> BuildArguments(AgentTurnRequest request, ProviderDetection detection, bool thinkingSummaries = false)
    {
        var args = new List<string> { "-p", "--output-format", "stream-json", "--verbose" };
        if (request.SubAgentInbox is { } inbox)
            args.AddRange(["--settings", inbox.Settings]);
        if (detection.Features.Contains(FeatureSubAgentText))
            args.Add("--forward-subagent-text");
        if (UsesStreamJsonInput(request, detection))
            args.AddRange(["--input-format", "stream-json"]);
        if (!string.IsNullOrWhiteSpace(request.PermissionMode))
            args.AddRange(["--permission-mode", request.PermissionMode]);
        if (detection.Features.Contains(FeaturePermissionPrompts))
            args.AddRange(["--permission-prompts", "none"]);
        if (detection.Features.Contains(FeaturePartialMessages))
            args.Add("--include-partial-messages");
        if (request.TaskListHint && detection.Features.Contains(FeatureAppendSystemPrompt))
            args.AddRange(["--append-system-prompt", TaskListHint]);
        if (thinkingSummaries)
            args.AddRange([ThinkingDisplayOption, "summarized"]);
        if (AgentModelCatalog.Normalize(request.Model) is { } model)
            args.AddRange(["--model", model]);
        if (!string.IsNullOrWhiteSpace(request.ResumeSessionId))
            args.AddRange(["--resume", request.ResumeSessionId]);
        // Une option par dossier : « --add-dir » accepte plusieurs valeurs, la répétition évite toute ambiguïté.
        if (detection.Features.Contains(AgentFeatures.AdditionalDirectories))
            foreach (var folder in request.AdditionalDirectories)
                args.AddRange(["--add-dir", folder]);
        if (request.AllowedTools.Count > 0)
            args.AddRange(["--allowedTools", string.Join(",", request.AllowedTools)]);
        return args;
    }

    /// <summary>Cherche l'exécutable : chemin configuré, PATH, puis emplacements d'installation usuels.</summary>
    public static string? FindExecutable(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
            return File.Exists(configured) ? configured : null;

        var onPath = ShellResolver.FindOnPath("claude");
        if (onPath is not null)
            return onPath;

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var exe = OperatingSystem.IsWindows() ? "claude.exe" : "claude";
        string[] candidates =
        [
            Path.Combine(home, ".local", "bin", exe),
            Path.Combine(home, ".claude", "local", exe),
            OperatingSystem.IsWindows()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "claude.cmd")
                : "/usr/local/bin/claude",
        ];
        return candidates.FirstOrDefault(File.Exists);
    }

    [GeneratedRegex(@"--permission-mode\b.*?\(choices:\s*(.*?)\)", RegexOptions.Singleline)]
    private static partial Regex PermissionModeChoicesRegex();
}
