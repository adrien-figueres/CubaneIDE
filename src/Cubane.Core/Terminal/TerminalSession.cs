using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Cubane.Core.Terminal;

/// <summary>
/// Terminal intégré du socle : un shell piloté par ses flux standard (sans pseudo-terminal).
/// Limites connues : pas de programmes plein écran (vim, top…), pas de couleurs, pas d'invite interactive
/// pour certains shells. Un backend pseudo-terminal (ConPTY sous Windows, forkpty sous Linux) est prévu ultérieurement.
/// </summary>
public sealed partial class TerminalSession : IAsyncDisposable
{
    private readonly ShellCommand _shell;
    private readonly string _workingDirectory;
    private Process? _process;
    private CancellationTokenSource? _readCts;

    public TerminalSession(ShellCommand shell, string workingDirectory)
    {
        _shell = shell;
        _workingDirectory = workingDirectory;
    }

    /// <summary>Texte reçu (stdout ou stderr), séquences ANSI retirées. Peut être levé depuis un thread d'arrière-plan.</summary>
    public event Action<string>? OutputReceived;

    /// <summary>Fin du shell avec son code de sortie. Peut être levé depuis un thread d'arrière-plan.</summary>
    public event Action<int>? Exited;

    public ShellCommand Shell => _shell;
    public bool IsRunning => _process is { HasExited: false };

    public void Start()
    {
        if (_process is not null)
            throw new InvalidOperationException("Le terminal est déjà démarré.");

        var psi = new ProcessStartInfo(_shell.Executable, _shell.Arguments)
        {
            WorkingDirectory = _workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        psi.Environment["TERM"] = "dumb";
        psi.Environment["NO_COLOR"] = "1";
        psi.Environment["CUBANE_TERMINAL"] = "1";

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.Exited += (_, _) =>
        {
            int code;
            try { code = process.ExitCode; } catch (InvalidOperationException) { code = -1; }
            Exited?.Invoke(code);
        };

        if (!process.Start())
            throw new InvalidOperationException($"Impossible de démarrer {_shell.Executable}.");

        _process = process;
        _readCts = new CancellationTokenSource();
        _ = PumpAsync(process.StandardOutput, _readCts.Token);
        _ = PumpAsync(process.StandardError, _readCts.Token);

        if (OperatingSystem.IsWindows() && _shell.DisplayName.Contains("PowerShell", StringComparison.Ordinal))
        {
            // Sortie en UTF-8 pour que les accents s'affichent correctement dans le terminal intégré.
            SendLine("[Console]::InputEncoding = [Console]::OutputEncoding = $OutputEncoding = New-Object System.Text.UTF8Encoding $false");
        }
    }

    public void SendLine(string line)
    {
        if (_process is not { HasExited: false } p)
            throw new InvalidOperationException("Le terminal n'est pas en cours d'exécution.");
        p.StandardInput.Write(line);
        p.StandardInput.Write('\n');
        p.StandardInput.Flush();
    }

    /// <summary>Arrête le shell et ses processus enfants.</summary>
    public void Kill()
    {
        try
        {
            if (_process is { HasExited: false } p)
                p.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    private async Task PumpAsync(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[4096];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (read == 0)
                    break;
                var text = StripAnsi(new string(buffer, 0, read));
                if (text.Length == 0)
                    continue;
                try
                {
                    OutputReceived?.Invoke(text);
                }
                catch (Exception ex)
                {
                    // Une erreur d'un abonné ne doit pas interrompre la lecture du shell.
                    System.Diagnostics.Trace.WriteLine($"Erreur du gestionnaire de sortie du terminal : {ex}");
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    /// <summary>Retire les séquences d'échappement ANSI/VT, non interprétées par le terminal du socle.</summary>
    public static string StripAnsi(string text) =>
        text.Contains('\u001b') ? AnsiRegex().Replace(text, string.Empty) : text;

    [GeneratedRegex(@"\u001b(\[[0-?]*[ -/]*[@-~]|\][^\u0007\u001b]*(\u0007|\u001b\\)|[@-Z\\-_])")]
    private static partial Regex AnsiRegex();

    public async ValueTask DisposeAsync()
    {
        _readCts?.Cancel();
        Kill();
        if (_process is not null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            _process.Dispose();
        }
        _readCts?.Dispose();
    }
}
