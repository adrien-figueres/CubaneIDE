using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;

namespace Cubane.Core.Agents;

/// <summary>Exécution de processus CLI : capture simple ou lecture ligne à ligne avec interruption.</summary>
public static class CliProcess
{
    /// <summary>
    /// Variables propres à une session Claude hôte (application de bureau, CLI, SDK) dont Cubane aurait hérité
    /// s'il a été lancé depuis cette session. Elles identifient la session parente ou contiennent ses jetons internes :
    /// on ne les transmet jamais aux CLI lancées par Cubane.
    /// </summary>
    private static readonly string[] HostSessionVariables =
    [
        "CLAUDECODE", "CLAUDE_CODE_ENTRYPOINT", "CLAUDE_PID", "CLAUDE_CODE_SESSION_ID", "CLAUDE_CODE_HOST_SESSION_ID",
        "CLAUDE_CODE_CHILD_SESSION", "CLAUDE_CODE_CHILD_NOTES_DIR", "CLAUDE_CODE_SESSION_ATTENDED", "CLAUDE_CODE_MESSAGING_SOCKET",
        "CLAUDE_CODE_MESSAGING_TOKEN", "CLAUDE_CODE_SDK_HAS_HOST_AUTH_REFRESH", "CLAUDE_CODE_EXECPATH",
        "CLAUDE_CODE_DESKTOP_APP_VERSION", "CLAUDE_AGENT_SDK_VERSION", "CLAUDE_AGENT_SDK_MCP_NO_PREFIX",
        "CLAUDE_CODE_ACCOUNT_UUID", "CLAUDE_CODE_ORGANIZATION_UUID", "CLAUDE_CODE_USER_EMAIL",
        "CLAUDE_CODE_TERMINAL_MCP_TOOLS", "CLAUDE_CODE_STARTUP_FAILURE_RESULTS", "CLAUDE_CODE_EMIT_STARTUP_TIMING",
        "CLAUDE_CODE_EMIT_TOOL_USE_SUMMARIES", "CLAUDE_CODE_EAGER_FLUSH", "CLAUDE_CODE_REPORT_FINDINGS",
        "CLAUDE_CODE_HOST_SHORT_TEMP_DIRS",
    ];

    /// <summary>
    /// Réglages légitimes en soi, mais qui changent l'authentification ou la destination des requêtes.
    /// Ils sont conservés (l'utilisateur a pu les définir) et signalés par un avertissement.
    /// </summary>
    public static readonly string[] AuthAffectingVariables = ["CLAUDE_CODE_SIMPLE", "ANTHROPIC_BASE_URL", "ANTHROPIC_AUTH_TOKEN"];

    /// <summary>Vrai si Cubane semble avoir été lancé depuis une session Claude (son environnement en porte les marqueurs).</summary>
    public static bool LaunchedFromClaudeSession =>
        HostSessionVariables.Any(v => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v)));

    /// <summary>Variables de <see cref="AuthAffectingVariables"/> présentes dans l'environnement (noms seulement).</summary>
    public static IReadOnlyList<string> PresentAuthAffectingVariables() =>
        AuthAffectingVariables.Where(v => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v))).ToList();

    public sealed record Result(int ExitCode, string StandardOutput, string StandardError, bool TimedOut);

    public static ProcessStartInfo CreateStartInfo(string executable, IEnumerable<string> arguments, string? workingDirectory = null)
    {
        var psi = new ProcessStartInfo(executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        if (workingDirectory is not null)
            psi.WorkingDirectory = workingDirectory;
        foreach (var argument in arguments)
            psi.ArgumentList.Add(argument);
        foreach (var name in HostSessionVariables)
            psi.Environment.Remove(name);
        psi.Environment["NO_COLOR"] = "1";
        return psi;
    }

    /// <summary>Lance une commande courte (version, état…) et capture ses sorties.</summary>
    public static async Task<Result> RunAsync(string executable, IEnumerable<string> arguments, TimeSpan timeout, CancellationToken ct = default)
    {
        using var process = new Process { StartInfo = CreateStartInfo(executable, arguments) };
        process.Start();
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            if (ct.IsCancellationRequested)
                throw;
            return new Result(-1, string.Empty, string.Empty, TimedOut: true);
        }
        return new Result(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false), false);
    }

    /// <summary>
    /// Lance un processus, écrit <paramref name="stdin"/> puis ferme l'entrée, et renvoie les lignes de sortie standard.
    /// À la fin, <paramref name="completion"/> reçoit le code de sortie et la fin de la sortie d'erreur.
    /// L'annulation arrête le processus et ses enfants.
    /// </summary>
    public static async IAsyncEnumerable<string> StreamLinesAsync(
        ProcessStartInfo startInfo,
        string? stdin,
        TaskCompletionSource<(int ExitCode, string StandardError)> completion,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var process = new Process { StartInfo = startInfo };
        process.Start();

        var stderr = new StringBuilder();
        var stderrTask = Task.Run(async () =>
        {
            var buffer = new char[2048];
            int read;
            while ((read = await process.StandardError.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                lock (stderr)
                {
                    stderr.Append(buffer, 0, read);
                    if (stderr.Length > 16_000)
                        stderr.Remove(0, stderr.Length - 16_000);
                }
            }
        }, CancellationToken.None);

        try
        {
            if (stdin is not null)
                await process.StandardInput.WriteAsync(stdin).ConfigureAwait(false);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // Le processus s'est arrêté avant de lire l'entrée : l'erreur sera rapportée par son code de sortie.
        }

        var lines = Channel.CreateUnbounded<string>();
        var readTask = Task.Run(async () =>
        {
            try
            {
                string? line;
                while ((line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false)) is not null)
                    await lines.Writer.WriteAsync(line).ConfigureAwait(false);
            }
            finally
            {
                lines.Writer.TryComplete();
            }
        }, CancellationToken.None);

        using var registration = ct.Register(() => Kill(process));

        await foreach (var line in lines.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
            yield return line;

        await readTask.ConfigureAwait(false);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        await stderrTask.ConfigureAwait(false);
        string errorText;
        lock (stderr)
            errorText = stderr.ToString();
        completion.TrySetResult((process.ExitCode, errorText));
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
