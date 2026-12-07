using System.Diagnostics;
using System.Text.RegularExpressions;
using Cubane.Core.Agents;

namespace Cubane.Core.Projects;

/// <summary>
/// Exécution d'une commande de projet via le shell du système, avec sortie en flux, arrêt de l'arbre de processus
/// et repérage des adresses de serveurs locaux. Les événements sont levés sur des threads d'arrière-plan.
/// </summary>
public sealed partial class CommandRun : IDisposable
{
    private readonly Process _process;
    private readonly Stopwatch _clock = new();
    private readonly HashSet<string> _urls = new(StringComparer.OrdinalIgnoreCase);
    private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stdoutEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stderrEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _stopRequested;

    private CommandRun(ProjectCommand command, string workingDirectory, Process process)
    {
        Command = command;
        WorkingDirectory = workingDirectory;
        _process = process;
    }

    public ProjectCommand Command { get; }
    public string WorkingDirectory { get; }
    public DateTimeOffset Started { get; } = DateTimeOffset.Now;
    public bool IsRunning => !_exit.Task.IsCompleted;
    public bool StopRequested => _stopRequested;
    public TimeSpan Elapsed => _clock.Elapsed;
    public Task<int> Completion => _exit.Task;

    /// <summary>Ligne de sortie (texte nettoyé des séquences de couleur, et vrai si elle vient de la sortie d'erreur).</summary>
    public event Action<string, bool>? Output;
    /// <summary>Adresse d'un serveur local repérée dans la sortie (une seule fois par adresse).</summary>
    public event Action<string>? UrlDetected;
    public event Action<int>? Exited;

    /// <summary>Lance la commande. Lève une exception si le shell ne peut pas démarrer ou si le dossier n'existe pas.</summary>
    public static CommandRun Start(ProjectCommand command, string projectRoot, Action<string, bool>? output = null, Action<string>? urlDetected = null)
    {
        var cwd = command.ResolveWorkingDirectory(projectRoot);
        if (!Directory.Exists(cwd))
            throw new DirectoryNotFoundException($"Dossier d'exécution introuvable : {cwd}");

        var (shell, arguments) = ShellCommand(command.CommandLine);
        var psi = CliProcess.CreateStartInfo(shell, [], cwd);
        if (OperatingSystem.IsWindows())
            psi.Arguments = arguments;
        else
        {
            // Éviter un second décodage de guillemets/backslashes par ProcessStartInfo.Arguments.
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(command.CommandLine);
        }
        psi.Environment.Remove("NO_COLOR"); // les outils peuvent colorer : les séquences sont retirées à l'affichage

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var run = new CommandRun(command, cwd, process);
        if (output is not null) run.Output += output;
        if (urlDetected is not null) run.UrlDetected += urlDetected;
        process.OutputDataReceived += (_, e) => run.OnLine(e.Data, false);
        process.ErrorDataReceived += (_, e) => run.OnLine(e.Data, true);
        process.Start();
        run._clock.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.StandardInput.Close();
        _ = run.WaitAsync();
        return run;
    }


    /// <summary>Shell et arguments pour une ligne de commande (cmd sous Windows, sh ailleurs).</summary>
    public static (string Shell, string Arguments) ShellCommand(string commandLine)
    {
        if (OperatingSystem.IsWindows())
        {
            // /S : cmd retire seulement les guillemets extérieurs ; chcp 65001 pour une sortie UTF-8.
            var comspec = Environment.GetEnvironmentVariable("ComSpec") is { Length: > 0 } c ? c : "cmd.exe";
            return (comspec, $"/D /S /C \"chcp 65001 >nul && {commandLine}\"");
        }
        return ("/bin/sh", "-c \"" + commandLine.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"");
    }

    private async Task WaitAsync()
    {
        await _process.WaitForExitAsync().ConfigureAwait(false);
        await Task.WhenAll(_stdoutEnded.Task, _stderrEnded.Task).ConfigureAwait(false);
        _clock.Stop();
        var code = _process.ExitCode;
        _exit.TrySetResult(code);
        Exited?.Invoke(code);
    }

    private void OnLine(string? line, bool isError)
    {
        if (line is null)
        {
            (isError ? _stderrEnded : _stdoutEnded).TrySetResult();
            return;
        }
        line = StripAnsi(line);
        Output?.Invoke(line, isError);
        foreach (var url in FindLocalUrls(line))
        {
            bool added;
            lock (_urls)
                added = _urls.Add(url);
            if (added)
                UrlDetected?.Invoke(url);
        }
    }

    /// <summary>Arrête la commande et tous ses processus enfants.</summary>
    public void Stop()
    {
        _stopRequested = true;
        try
        {
            if (_process.HasExited)
                return;
            // Sous Windows, Kill(entireProcessTree) laisse parfois survivre des petits-enfants (serveur lancé par
            // npm via cmd, par exemple) : taskkill /T parcourt l'arbre de façon plus fiable.
            if (OperatingSystem.IsWindows() && TaskKillTree(_process.Id))
                return;
            _process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private static bool TaskKillTree(int pid)
    {
        try
        {
            var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var exe = Path.Combine(system, "taskkill.exe");
            if (!File.Exists(exe))
                return false;
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add("/T");
            psi.ArgumentList.Add("/F");
            psi.ArgumentList.Add("/PID");
            psi.ArgumentList.Add(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
            using var p = Process.Start(psi);
            if (p is null)
                return false;
            p.WaitForExit(10_000);
            return p.HasExited && p.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        Stop();
        _process.Dispose();
    }

    [GeneratedRegex(@"\x1B(\[[0-9;?]*[ -/]*[@-~]|\][^\x07]*\x07|[@-Z\\-_])")]
    private static partial Regex Ansi();

    [GeneratedRegex(@"https?://(?:localhost|127\.0\.0\.1|0\.0\.0\.0|\[::1?\])(?::\d{2,5})?(?:/[^\s""'<>)\]]*)?", RegexOptions.IgnoreCase)]
    private static partial Regex LocalUrl();

    public static string StripAnsi(string text) => Ansi().Replace(text, string.Empty);

    /// <summary>Adresses de serveurs locaux dans un texte ; 0.0.0.0 et [::] deviennent localhost.</summary>
    public static IEnumerable<string> FindLocalUrls(string text)
    {
        foreach (Match m in LocalUrl().Matches(text))
        {
            var url = m.Value.TrimEnd('.', ',', ';', ':');
            url = url.Replace("://0.0.0.0", "://localhost", StringComparison.OrdinalIgnoreCase)
                     .Replace("://[::]", "://localhost", StringComparison.OrdinalIgnoreCase);
            yield return url;
        }
    }
}
